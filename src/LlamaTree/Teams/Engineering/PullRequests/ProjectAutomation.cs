using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

// Files are repository-relative literals or a directory followed by /**.
// The profile is a local digest of all approved profile ids and versions.
internal sealed record RepairGrant(string Link, string Policy, string Account, string Head, string Base, string Generation,
    string[] Authors, string[] Producers, string[] Files, string[] Profiles, RepairAllowance Allowance, int Cap, DateTime Expires,
    bool Comments = false, int RetryMinutes = 0);

// Host facts only. Failure identifies equivalent findings independent of the run,
// attempt and commit. Never accept any of these values from an agent or a PR body.
internal sealed record AutomationObservation(string Account, string Author, string Producer, string Profile, string Generation,
    string Head, string Base, string Checks, string Failure, string[] Paths, bool Trusted, bool Allowed, bool Conflict);

internal sealed record AutomationReservation(string Id, string Head, string Base, string[] Scope, RepairAllowance Allowance, int Attempt,
    AutomationObservation Observation, string Policy);
internal sealed record AutomationCandidate(string Commit, string[] Paths, bool Reviewed, bool Changed);

internal interface IAutomationHost
{
    bool CanBindPush { get; }
    Task<AutomationObservation> ObserveAsync(CancellationToken ct);
    Task<AutomationCandidate> RepairAsync(AutomationReservation reservation, CancellationToken ct);
    Task<PublicationResult> PublishAsync(GrantUse permit, CancellationToken ct);
    Task<PublicationResult> ReconcileAsync(string id, CancellationToken ct);
}

internal sealed record AutomationStatus(string State, string? Head, string Reason, string Next, bool NeedsPerson, int Active,
    int Spent, int Remaining, bool Comments, DateTime? LastObserved, string? Change, int RetryMinutes);

// This capability is never read from disk, a message or a record. The queue
// checks it inside the project turn immediately before journal dispatch.
internal sealed class GrantUse(string id, string commit, string reference, string[] scope, string account, string generation,
    Func<ActionIntent, Func<JournalAnswer>, JournalAnswer> dispatch)
{
    private int used;
    internal static bool Supported(IPublicationHost? provider) => provider is IBoundPushHost;
    internal const string Unavailable = "Unattended pushes are off. The Git account may differ from the API account. " +
        "A branch deleted and recreated at the same commit cannot be distinguished. Check your Git credentials and branch before confirming each push.";
    internal string Account => account;
    internal string Generation => generation;
    internal string Id => id;
    internal string Commit => commit;
    internal ActionAuthorization Authorization => new(AuthorizationKind.Grant, reference);

    internal ActionIntent Bind(ActionIntent preview, IReadOnlyList<string> paths)
    {
        if (preview.Operation != ActionOperation.Push || preview.OperationId != Id || preview.Commit != Commit ||
            !paths.Order(StringComparer.Ordinal).SequenceEqual(scope.Order(StringComparer.Ordinal)) ||
            !preview.Decisions.Contains(PublicationService.Hash("actor", account)) ||
            !preview.Decisions.Contains(PublicationService.Hash("generation", generation)))
            throw new ArgumentException("Only this repair, account and feature branch were approved.");
        return preview with { Authorization = Authorization, Decisions = [.. preview.Decisions, preview.Authorization.Reference] };
    }

    internal JournalAnswer Dispatch(ActionIntent intent, Func<JournalAnswer> send)
    {
        if (Interlocked.Exchange(ref used, 1) != 0 || intent.Authorization != Authorization ||
            intent.Operation != ActionOperation.Push || intent.Commit != commit || intent.OperationId != id)
            throw new ArgumentException("This grant cannot send that operation.");
        return dispatch(intent, send);
    }
}

/// <summary>
/// One bounded turn per observed failure. Never hold a file lock over a host
/// call or a child run. A stopped or interrupted child keeps its reservation.
/// </summary>
internal sealed class ProjectAutomation
{
    internal const string GrantAct = "approveRepairGrant";
    private sealed record Saved
    {
        public long Revision { get; init; }
        public RepairGrant? Grant { get; init; }
        public string? Reference { get; init; }
        public string? Head { get; init; }
        public string? Work { get; init; }
        public string? Pending { get; init; }
        public string? Candidate { get; init; }
        public string[] Incidents { get; init; } = [];
        public string[] Retries { get; init; } = [];
        public DateTime? Observed { get; init; }
        public string State { get; init; } = "observe";
        public string Reason { get; init; } = "Observation only.";
        public string? Change { get; init; }
    }

    private static readonly ConcurrentDictionary<string, CancellationTokenSource> Active = new();
    private readonly string dataFolder, path;
    private readonly EngineeringJournal journal;
    private readonly PrLink link;
    private readonly IAutomationHost host;
    private readonly TimeProvider time;
    private readonly byte[] key;
    private readonly JournalFiles files;

    public ProjectAutomation(string dataFolder, EngineeringJournal journal, PrLink link, byte[] installationKey,
        IAutomationHost host, TimeProvider? time = null, JournalFiles? files = null)
    {
        this.files = files ?? new JournalFiles();
        if (installationKey.Length < 32 || link.Problem != null || link.NodeId == null)
            throw new ArgumentException("An installation and an explicitly linked pull request are required.");
        (this.dataFolder, this.journal, this.link, this.host, this.time) = (dataFolder, journal, link, host, time ?? TimeProvider.System);
        var project = Path.GetFullPath(journal.Folder);
        var pull = PublicationService.Hash("budget", new { link.Host, link.BaseRepositoryId, link.NodeId });
        path = Path.Combine(project, "policy-" + pull[7..] + ".json");
        key = HMACSHA256.HashData(installationKey, Encoding.UTF8.GetBytes("LlamaTree.prPolicy.v1\n" + path));
    }

    private DateTime Now => time.GetUtcNow().UtcDateTime;
    private bool Enabled => EngineeringFeature.Enabled(dataFolder);
    private IDisposable Lock()
    {
        files.MakeFolder(journal.Folder);
        // A cancelled worker also takes this lock to record its exit. Give that writer the same
        // bounded turn as a journal writer, using real elapsed time even with a fixed policy clock.
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            if (files.Lock(path + ".lock") is { } held) return held;
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started) >= TimeSpan.FromSeconds(5))
                throw new IOException("Another window is changing this grant.");
            Thread.Sleep(15);
        }
    }

    private Saved Read()
    {
        if (files.Read(path) is not { } bytes) return new();
        if (bytes.Length <= 32 || !CryptographicOperations.FixedTimeEquals(bytes.AsSpan(0, 32), HMACSHA256.HashData(key, bytes.AsSpan(32))))
            throw new IOException("This approval cannot be verified on this installation.");
        return JsonSerializer.Deserialize<Saved>(bytes.AsSpan(32)) ?? throw new IOException("No saved policy.");
    }

    private Saved Save(Saved value)
    {
        var next = value with { Revision = checked(value.Revision + 1) };
        var data = JsonSerializer.SerializeToUtf8Bytes(next);
        var temp = path + ".new";
        files.Write(temp, [.. HMACSHA256.HashData(key, data), .. data]);
        files.Replace(temp, path, null);
        return next;
    }

    private JournalState Journal() => new RemoteActionQueue(journal, link).State();
    private WatchEntry? Watch() => Journal().Watch(link.Fingerprint);
    private bool Watching(string policy) => Enabled && Watch() is { State: WatchState.Watching, PersonOnly: false, Held: null } w &&
        w.Policy == policy && PrPolicy.Repairs(policy);

    private static bool Names(string[] items) => items.Length is > 0 and <= 100 && items.All(FactRules.Id) &&
        items.Distinct(StringComparer.Ordinal).Count() == items.Length;
    private static bool Pattern(string p) => p.EndsWith("/**", StringComparison.Ordinal)
        ? FactRules.Path(p[..^3]) && !p[..^3].Contains('*') : FactRules.Path(p) && !p.Contains('*');
    private static bool Scoped(RepairGrant g, string file) => !RepairOrder.Protected(file) &&
        g.Files.Any(p => p.EndsWith("/**", StringComparison.Ordinal) ? file.StartsWith(p[..^2], StringComparison.Ordinal) : file == p);

    private bool Blocked(RepairGrant? grant) => grant?.Policy == PrPolicy.PublishRepairs && !host.CanBindPush;

    private bool Fits(RepairGrant g, string head, AutomationObservation o) =>
        !Blocked(g) && g.Link == link.Fingerprint && g.Expires > Now && o.Trusted && o.Allowed && !o.Conflict && o.Account == g.Account &&
        o.Head == head && o.Base == g.Base && o.Generation == g.Generation && g.Authors.Contains(o.Author) &&
        g.Producers.Contains(o.Producer) && g.Profiles.Contains(o.Profile) && o.Paths.All(p => Scoped(g, p)) &&
        o.Checks is HostedFact.Pending or HostedFact.Passing or HostedFact.Failing or "failed";

    private string Subject(RepairGrant grant, Saved before) => PublicationService.Hash("grant", new
        { grant, before.Revision, before.Head, Spent = before.Incidents.Length, Retries = before.Retries.Length });
    public string Subject(RepairGrant grant)
    {
        using var turn = Lock();
        return Subject(grant, Read());
    }

    public void Approve(RepairGrant grant, AutomationObservation observed, JournalPerson? by)
    {
        using var turn = Lock();
        if (Blocked(grant)) throw new ArgumentException(GrantUse.Unavailable);
        var before = Read();
        if (by?.Act != GrantAct || by.Subject != Subject(grant, before) || by.At > Now ||
            Now - by.At > EngineeringJournal.PersonActFor || !Watching(grant.Policy) ||
            before.Work != null || before.Pending != null || link.BaseRepositoryId != link.HeadRepositoryId ||
            !GitIds.Full(grant.Head) || !GitIds.Full(grant.Base) || !FactRules.Id(grant.Account) || !FactRules.Id(grant.Generation) ||
            !Names(grant.Authors) || !Names(grant.Producers) || !Names(grant.Profiles) ||
            grant.Files.Length is 0 or > 100 || !grant.Files.All(Pattern) ||
            grant.Cap is < 1 or > 100 || grant.RetryMinutes is < 0 or > RunBudget.MaxMinutes ||
            grant.Allowance is not { Minutes: >= RunBudget.MinMinutes and <= RunBudget.MaxMinutes,
                Tokens: >= RunBudget.MinTokens and <= RunBudget.MaxTokens, Sessions: >= 1 and <= 32, Attempts: 1 } ||
            grant.Policy != PrPolicy.PublishRepairs && (grant.Comments || grant.RetryMinutes != 0) ||
            grant.Expires.Kind != DateTimeKind.Utc || !Fits(grant, grant.Head, observed))
            throw new ArgumentException("Confirm a current, bounded grant for the watched branch and account.");
        Save(before with { State = "ready", Grant = grant, Reference = by.Subject, Head = grant.Head,
            Observed = Now, Reason = "The person approved scoped repair work." });
    }

    public void Stop(JournalPerson by)
    {
        // The journal fence wins even if the policy file is busy or unreadable.
        var answer = journal.EndWatch(link.Fingerprint, "Automatic work stopped.", by);
        if (!answer.Ok) throw new ArgumentException(answer.Message);
        if (Active.TryGetValue(path, out var owned)) owned.Cancel();
        using var turn = Lock();
        Save(Pause(Read(), "The person stopped automatic work.", "stopped") with { Work = null });
    }

    private static Saved Pause(Saved s, string why, string state = "paused") =>
        s with { State = state, Reason = why, Reference = null };

    private AutomationStatus Report(Saved s)
    {
        var n = s.Incidents.Length;
        var grant = s.Grant;
        var needs = s.State is "paused" or "stopped" or "limit" or "local" or "reconcile";
        var next = s.State switch
        {
            "reconcile" => "Read the outstanding operation.",
            "waiting" => "Wait for hosted checks.",
            "working" => "Wait for the active child.",
            "stopped" => "Leave stopped or approve a new grant.",
            _ when needs => "Review the result and policy.",
            _ => "Observe the next change."
        };
        bool valid = !needs && s.Reference != null && grant?.Expires > Now;
        return new(s.State, s.Head, s.Reason, next, needs, s.Work == null ? 0 : 1, n, Math.Max(0, (grant?.Cap ?? 0) - n),
            valid && grant!.Comments, s.Observed, s.Change, valid ? grant!.RetryMinutes : 0);
    }

    public AutomationStatus Status()
    {
        using var turn = Lock();
        var s = Read();
        if (!Enabled || Watch() is not { State: WatchState.Watching, Policy: not PrPolicy.Off })
            return Report(Pause(s, "Observation is off.", "stopped"));
        if (s.Pending == null && Blocked(s.Grant)) return Report(Pause(s, GrantUse.Unavailable));
        if (s.Pending == null && s.Reference != null && s.Grant is { } grant &&
            (grant.Expires <= Now || !Watching(grant.Policy)))
            return Report(Pause(s, "The grant expired or the watch changed. Approve the current policy."));
        return Report(s);
    }

    public RetryCost? ReserveRetry(AutomationObservation seen, string run, int attempt)
    {
        using var turn = Lock();
        var s = Read();
        var id = PublicationService.Hash("retry", new { run, attempt });
        if (s.Reference == null || s.Grant is not { Policy: PrPolicy.PublishRepairs, RetryMinutes: > 0 } g ||
            !Watching(g.Policy) || !Fits(g, s.Head!, seen) || seen.Checks is not (HostedFact.Failing or "failed") ||
            !FactRules.Id(run) || attempt <= 0 || s.Retries.Contains(id) || s.Retries.Length >= g.Cap) return null;
        Save(s with { Retries = [.. s.Retries, id] });
        return new(id, g.RetryMinutes, g.Expires);
    }

    private static bool Unavailable(Exception ex) => ex is IOException or ArgumentException or UnauthorizedAccessException
        or JsonException or HttpRequestException or TimeoutException or OperationCanceledException;

    public async Task<AutomationStatus> TickAsync(CancellationToken ct = default)
    {
        try { return await Step(ct); }
        catch (Exception ex) when (Unavailable(ex))
        {
            return Report(Pause(new(), "The local policy or watch is unavailable. Check it before continuing."));
        }
    }

    private async Task<AutomationStatus> Step(CancellationToken ct)
    {
        Saved before;
        using (Lock()) before = Read();
        if (!Enabled) return Report(Pause(before, "Engineering Runs preview is off.", "stopped"));
        if (before.Pending != null)
        {
            if (Active.ContainsKey(path)) return Report(before);
            // No prepared intent means dispatch was never authorized. Clear the reservation
            // under the same lock that guards Dispatch, without refunding the repair.
            if (Journal().Action(before.Pending) == null)
                return Finish(before.Pending, new(DispatchStatus.Denied, "No send was recorded."));
            return Finish(before.Pending, await host.ReconcileAsync(before.Pending, ct));
        }
        var watch = Watch();
        if (watch is not { State: WatchState.Watching, Policy: not PrPolicy.Off })
            return Report(Pause(before, "Observation is off.", "stopped"));
        if (Blocked(before.Grant)) return Report(Pause(before, GrantUse.Unavailable));
        if (before.Work != null) return Active.ContainsKey(path) ? Report(before) :
            Report(Pause(before, "Check the reserved local child before continuing."));
        if (before.State is "paused" or "limit" or "local" or "stopped") return Report(before);

        AutomationObservation seen;
        try { seen = await host.ObserveAsync(ct); }
        catch (Exception ex) when (Unavailable(ex))
        {
            using var turn = Lock();
            var s = Read();
            return Report(s.Revision == before.Revision && s.Grant != null
                ? Save(Pause(s, "Refresh failed. Check permissions and trust.")) : Pause(s, "Observation unavailable."));
        }
        if (watch.Policy == PrPolicy.Observe)
            return Report(new() { Head = seen.Head, Observed = Now, Reason = "Observe only. No automatic changes." });

        AutomationReservation reservation;
        using var owned = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using (Lock())
        {
            var s = Read();
            if (s.Revision != before.Revision) return Report(s);
            s = s with { Observed = Now };
            if (s.Reference == null || s.Grant is not { } grant || !Watching(grant.Policy) || !Fits(grant, s.Head!, seen))
                return Report(Save(Pause(s, "The head, target, trust, account, check producer, scope or policy changed.")));
            if (seen.Checks is HostedFact.Pending or HostedFact.Passing)
                return Report(Save(s with { State = seen.Checks == HostedFact.Pending ? "waiting" : "current",
                    Reason = seen.Checks == HostedFact.Pending ? "CI has not finished." : "Hosted checks passed." }));
            if (s.Incidents.Length >= grant.Cap) return Report(Save(Pause(s, "The cumulative repair limit was reached.", "limit")));
            if (string.IsNullOrWhiteSpace(seen.Failure) || seen.Paths.Length == 0)
                return Report(Save(Pause(s, "No reproducible scoped change was identified.")));
            var incident = PublicationService.Hash("incident", new { seen.Producer, seen.Profile, seen.Failure });
            int attempt = 1 + s.Incidents.Count(i => i == incident);
            if (attempt > 2) return Report(Save(Pause(s, "The same failure recurred after two attempts.", "limit")));
            reservation = new(Guid.NewGuid().ToString("N"), seen.Head, seen.Base, [.. seen.Paths], grant.Allowance, attempt, seen, grant.Policy);
            owned.CancelAfter(TimeSpan.FromMinutes(grant.Allowance.Minutes));
            if (!Active.TryAdd(path, owned)) return Report(s);
            try
            {
                Save(s with { State = "working", Work = reservation.Id, Incidents = [.. s.Incidents, incident],
                    Reason = "A scoped failure was reserved for repair and independent review." });
            }
            catch { Active.TryRemove(path, out _); throw; }
        }

        try
        {
            var result = await host.RepairAsync(reservation, owned.Token);
            owned.Token.ThrowIfCancellationRequested();
            var now = await host.ObserveAsync(owned.Token);
            GrantUse permit;
            using (Lock())
            {
                var s = Read();
                if (s.Work != reservation.Id || s.Reference == null) return Report(s);
                var grant = s.Grant!;
                s = s with { Work = null };
                if (!Watching(grant.Policy) || !Fits(grant, reservation.Head, now) || now.Failure != seen.Failure ||
                    now.Checks != seen.Checks || !now.Paths.SequenceEqual(reservation.Scope) ||
                    !result.Reviewed || !result.Changed || !GitIds.Full(result.Commit) || result.Commit == reservation.Head ||
                    result.Paths.Length == 0 || !result.Paths.All(p => reservation.Scope.Contains(p) && Scoped(grant, p)))
                    return Report(Save(Pause(s, "No reviewed, meaningful change remains within the grant.")));
                s = s with { Change = result.Commit };
                if (grant.Policy == PrPolicy.RepairLocally)
                    return Report(Save(Pause(s, "Keep the reviewed work locally.", "local")));
                Save(s with { Pending = reservation.Id, Candidate = result.Commit, State = "reconcile",
                    Reason = "Read back the branch before advancing the grant." });
                permit = new(reservation.Id, result.Commit, s.Reference!, reservation.Scope, grant.Account, grant.Generation, Dispatch);
            }
            var delivery = await host.PublishAsync(permit, owned.Token);
            return Finish(reservation.Id, delivery);
        }
        catch (Exception ex) when (Unavailable(ex))
        {
            using var turn = Lock();
            var s = Read();
            if (s.Work == reservation.Id) s = Save(Pause(s with { Work = null }, "The repair was interrupted. Keep its work."));
            return Report(s);
        }
        finally { Active.TryRemove(path, out _); }
    }

    private JournalAnswer Dispatch(ActionIntent action, Func<JournalAnswer> send)
    {
        using var turn = Lock();
        var s = Read();
        if (!host.CanBindPush || s.Grant is not { Policy: PrPolicy.PublishRepairs } g || !Watching(g.Policy) || g.Expires <= Now ||
            s.Reference != action.Authorization.Reference || s.Pending != action.OperationId || s.Candidate != action.Commit ||
            action.Destination != new ActionDestination(link.Host, link.BaseRepositoryId, link.HeadRef, null) ||
            !action.Expected.Contains(new RemoteExpectation(RemoteWhat.Ref, link.HeadRef, s.Head)) ||
            !action.Expected.Contains(new RemoteExpectation(RemoteWhat.Ref, link.BaseRef, g.Base)))
            throw new ArgumentException("The stored grant no longer authorizes this branch update.");
        return send();
    }

    private AutomationStatus Finish(string id, PublicationResult result)
    {
        using var turn = Lock();
        var s = Read();
        if (s.Pending != id) return Report(s);
        var state = Journal();
        var action = state.Action(id);
        if (action?.Status is DispatchStatus.Unknown or DispatchStatus.Dispatched) return Report(s);
        var ended = s with { Pending = null, Candidate = null };
        if (s.Reference == null) return Report(Save(ended));
        if (!result.Current || !result.Confirmed || action is not { Operation: ActionOperation.Push, Status: DispatchStatus.Confirmed } ||
            state.Note(id)?.Link != link.Fingerprint || action.Authorization != new ActionAuthorization(AuthorizationKind.Grant, s.Reference) ||
            action.Receipt != result.Receipt || action.Commit != s.Candidate || action.Receipt?.Value != s.Candidate ||
            !Watching(s.Grant!.Policy) || Now >= s.Grant.Expires)
            return Report(Save(Pause(ended, "Publication is not current. Inspect the receipt and both branches.")));
        return Report(Save(ended with { Head = s.Candidate, State = "waiting", Reason = "The branch was confirmed. Wait for CI." }));
    }
}
