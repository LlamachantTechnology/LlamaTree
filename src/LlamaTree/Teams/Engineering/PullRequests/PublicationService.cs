using System.Diagnostics;
using System.Text.Json;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

internal sealed record PublicationTarget(PrBinding Binding, string Remote, IReadOnlyList<string> Scope,
    PullRequestPins? Pins, PullRequestCombination? Combination, CandidateTerms? Terms = null, TimeSpan? CheckLimit = null);

internal sealed record PublishedPull(PrLink Link, string Head, string Base, bool Draft, string Actor, string? BodyDigest);

// One fresh, complete reading from the authenticated host. Read both refs
// independently of the PR. A null head means authoritative absence. Generation
// is null without evidence of branch continuity. A PR id or SHA cannot supply it.
// Pulls lists every match for this head/base pair, including an existing draft.
// Throw on a partial, stale or ambiguous page instead of reporting absence.
internal sealed record PublicationReading(PrLink Link, string Repository, string Actor, string? Generation,
    string? Head, string Base, bool CanWrite, bool Protected, bool Allowed, IReadOnlyList<PublishedPull> Pulls,
    IReadOnlyList<string> Feedback, PrChecksDecision? Checks, DateTimeOffset At, PrTestMerge? Merge);

internal interface IPublicationHost
{
    Task<PublicationReading> ReadAsync(PrLink link, CancellationToken ct);
    Task<HostDelivery> CreateDraftAsync(PrLink link, DraftText text, CancellationToken ct);
}

// Only a provider that can bind the actual write to both identities can
// implement this. A normal Git process may use a different key or helper.
internal interface IBoundPushHost : IPublicationHost
{
    Task<HostDelivery> PushBoundAsync(ProcessStartInfo command, string account, string generation, CancellationToken ct);
}

internal sealed record DraftText(string Title, string Body)
{
    public string Digest => PublicationService.Hash("draft", new { Title, Body });
}

internal sealed record PublicationTest(string Id, string Profile, int Version, string Outcome, int? Tests);
internal sealed record PublicationPreview(ActionIntent Intent, string Repository, string Base, string Tree,
    IReadOnlyList<string> Parents, string Diff, IReadOnlyList<PublicationTest> Tests, string? Application,
    IReadOnlyList<string> Feedback, IReadOnlyList<string> Exceptions, bool MayStartWorkflow,
    PrChecksDecision? OldChecks, DraftText? Draft);

internal sealed record PublicationResult(string Status, string Message, bool Current = false, bool RemotePassed = false,
    bool Stop = true, RemoteReceipt? Receipt = null, PrLink? MatchedDraft = null)
{
    public bool Confirmed => Status == DispatchStatus.Confirmed && Receipt != null;
}

internal static class PublicationGit
{
    internal static async Task<HostDelivery> RunAsync(ProcessStartInfo info, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(MaySend.Life);
        ct = timeout.Token;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Git did not start.");
        // Neither the environment nor either stream may be recorded.
        var drain = Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Stream.Null),
            process.StandardError.BaseStream.CopyToAsync(Stream.Null));
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            await process.WaitForExitAsync();
            throw;
        }
        finally { await drain; }
        return process.ExitCode == 0 ? HostDelivery.Sent : HostDelivery.Unknown;
    }
}

/// <summary>
/// Publishes a verified local candidate. Branch delivery, a matching PR, and
/// current hosted checks are three different facts. No state implies the next.
/// </summary>
internal sealed class PublicationService(EngineeringStore store, PullRequestHeadsOptions options,
    Func<EngineeringRun> current, PublicationTarget target, IPublicationHost host,
    Func<ProcessStartInfo, CancellationToken, Task<HostDelivery>>? launch = null, Func<string, EngineeringRun?>? parent = null)
{
    private PrLink Link => target.Binding.Link;
    private bool New => Link.Number == null;
    private string Pair => ActionIntent.PullName(Link.BaseRepositoryId, Link.BaseRef, Link.HeadRepositoryId!, Link.HeadRef);
    private TimeSpan Limit => target.CheckLimit ?? TimeSpan.FromMinutes(30);
    private const string Unconfirmed = "Branch published, PR not confirmed.";

    internal static string Hash(string kind, object? value) =>
        Canonical.Digest("publication." + kind, JsonSerializer.SerializeToNode(value));

    private static void Need(bool holds, string message)
    {
        if (!holds) throw new ArgumentException(message);
    }

    private RemoteActionQueue Queue()
    {
        Need(EngineeringFeature.Enabled(store.DataFolder), "Engineering Runs preview is off.");
        return new(LinkedRepairs.JournalFor(store, current().RepoIdentity), Link);
    }

    private bool Same(PublishedPull p) =>
        p.Link is { Problem: null, Number: not null } && p.Link.Host == Link.Host &&
        p.Link.HeadRepositoryId == Link.HeadRepositoryId && p.Link.BaseRepositoryId == Link.BaseRepositoryId &&
        p.Link.HeadRef == Link.HeadRef && p.Link.BaseRef == Link.BaseRef &&
        (New || p.Link.Number == Link.Number && p.Link.NodeId == Link.NodeId);

    private async Task<PublicationReading> Read(CancellationToken ct)
    {
        var seen = await host.ReadAsync(Link, ct);
        var age = options.Time.GetUtcNow() - seen.At;
        Need(seen.Link == Link && seen.Repository == target.Binding.BaseRepository && FactRules.Id(seen.Actor) &&
            (seen.Generation == null || FactRules.Id(seen.Generation)) && GitIds.Full(seen.Base) && (seen.Head == null || GitIds.Full(seen.Head)) &&
            age >= TimeSpan.Zero && age <= MaySend.Life, "Read this repository and both branches again.");
        return seen;
    }

    private void Validate(EngineeringRun run, PublicationReading seen, bool draft, string commit)
    {
        var binding = target.Binding;
        Need(Link.Problem == null && Link.Host == binding.Address.Host && !binding.Fork &&
            Link.HeadRepositoryId == Link.BaseRepositoryId && binding.HeadRepository == binding.BaseRepository &&
            binding.BaseRepository == $"{binding.Address.Owner}/{binding.Address.Repo}" &&
            (New || binding.Address.Number == Link.Number) && Link.HeadRef != Link.BaseRef &&
            Link.HeadRef.StartsWith("refs/heads/", StringComparison.Ordinal) && Link.BaseRef.StartsWith("refs/heads/", StringComparison.Ordinal) &&
            PullRequestRefs.RefProblem(Link.HeadRef) == null && PullRequestRefs.RefProblem(Link.BaseRef) == null,
            "Only a feature branch of the same repository can be published.");
        Need(seen.CanWrite && !seen.Protected && seen.Allowed && seen.Base == binding.Base &&
            seen.Head == (draft ? commit : New ? null : binding.Head), "The branch, target or permission changed.");
        Need(New ? seen.Pulls.Count == 0 : seen.Pulls is [var pull] && Same(pull) && pull.Head == seen.Head && pull.Base == seen.Base,
            "The pull request changed or a matching pair already exists.");
        Need(run.References?.Link == Link.Fingerprint && (run.Repair?.Intent.ParentRunId ?? run.RunId) == Link.RunId &&
            run.BaseCommit == (New ? binding.Base : binding.Head) && run.BaseCommit != commit && target.Scope.Count > 0 &&
            Limit > TimeSpan.Zero && Limit <= TimeSpan.FromDays(1), "The linked run, scope or check budget changed.");
    }

    private string Local(EngineeringRun run, JournalState state)
    {
        var result = ResultDecision.Of(run);
        var landing = run.Landings.LastOrDefault();
        Need(run.Demo == null && result.Reviews == ReviewFact.Clean && GitIds.Full(result.Commit) && GitIds.Full(result.Tree) &&
            EngineeringApplications.CanPublish(run, landing), "The current candidate needs passing checks and a clean independent review.");
        if (run.Repair is { } order)
        {
            Need(!New && parent?.Invoke(order.Intent.ParentRunId) is { } original && original.RunId == order.Intent.ParentRunId &&
                original.RepoIdentity == run.RepoIdentity && original.Phase != RunPhase.Cancelled && original.References?.Link == Link.Fingerprint &&
                order.Inherited(original, run) && LinkedRepairs.Recorded(store, run) && state.Repair(order.Intent.IntentId)?.Outcome == RepairOutcome.Repaired &&
                landing?.RepairRequest == order.Intent.Request && order.Intent.Scope.SequenceEqual(target.Scope) &&
                order.Intent.Link == Link.Fingerprint && order.Intent.Base == target.Binding.Base && order.Intent.Head == target.Binding.Head,
                "Check this repair and its current combination before publication.");
        }
        else Need(run.References?.Parent == null, "The repair order is missing.");
        if (landing != null)
            Need(landing.Result == result.Commit && landing.Tip == target.Binding.Base &&
                landing.Branch == Link.BaseRef["refs/heads/".Length..] && landing.Reviews == ReviewFact.Clean &&
                landing.MovedTo == null && landing.MovedOn == null && landing.Unread == null &&
                (landing.Commit == result.Commit || landing.Combined == CombinedReviewState.Valid &&
                    EngineeringCombined.Unverified(run, landing) == null), "The combined result needs fresh checks and review.");
        return Hash("decision", new { run.RunId, run.RepoIdentity, run.PlanRevision, run.BaseCommit,
            result, Take = EngineeringApplications.TakeKey(run, landing), landing = landing?.Id, Link = run.References?.Link,
            Application = EngineeringApplications.Binding(run), Repair = run.Repair?.Intent.Fingerprint });
    }

    private async Task<MaySend> Permit(EngineeringRun run, PublicationReading seen, string commit, string tree, CancellationToken ct)
    {
        var repo = run.RepoIdentity;
        var binding = target.Binding;
        if (New) return await MaySend.NewBranchAsync(options, repo, target.Remote, binding, run.RunId,
            commit, target.Scope, target.Terms, ct);
        var pins = target.Pins ?? throw new ArgumentException("Fetch and pin the pull request first.");
        var combo = target.Combination ?? throw new ArgumentException("Prepare the target combination first.");
        Need(pins.RunId == run.RunId && pins.Source.Remote == target.Remote && combo.Testable &&
            combo.CandidateTree == tree && (combo.State == CombinationState.UpToDate
                ? await PullRequestCombinations.HoldsAsync(options, repo, binding.Base, commit, ct)
                : run.Landings.LastOrDefault() is { } landing && landing.Tree == combo.Tree && landing.Tip == combo.Target &&
                    combo.Commit != null && await PullRequestHeads.TreeAsync(options, repo, combo.Commit, ct) == combo.Tree),
            "The reviewed result does not match the pinned target combination.");
        // The host link belongs to the parent. G6 keeps its own copy of the
        // exact pins under the child's run, where the candidate was checked.
        var local = binding with { Link = Link with { RunId = run.RunId } };
        var permit = await PullRequestCombinations.BeforePublicationAsync(options, repo, pins, combo, commit,
            target.Scope, local, new(binding.Head, seen.Base, seen.Merge, true), target.Terms, ct);
        return permit.Permit ?? throw new ArgumentException(permit.Why);
    }

    private PublicationPreview Show(EngineeringRun run, PublicationReading seen, string operation, string id, string decision,
        string diff, IReadOnlyList<string> parents)
    {
        var result = ResultDecision.Of(run);
        string commit = result.Commit!, tree = result.Tree!;
        bool draft = operation == ActionOperation.CreateDraft;
        PublicationTest[] tests = [.. run.Evidence.Where(e => result.Evidence.Contains(e.EvidenceId))
            .Select(e => new PublicationTest(e.EvidenceId, e.ProfileId, e.ProfileVersion, e.Outcome, e.Tests))];
        string? app = EngineeringApplications.Current(run) is { } assessment
            ? string.Join(", ", assessment.Scenarios.Select(s => $"{s.Id} ({s.State})")) : null;
        // Deliberately allow only fixed copy, checked ids and counts in the public body.
        var text = draft ? new DraftText($"Reviewed change {GitIds.Short(commit)}",
            $"Local checks and independent review passed for {commit}.\n\n" +
            $"Check reports: {tests.Length}. Application scenarios: {EngineeringApplications.Current(run)?.Scenarios.Count ?? 0}.\n\n" +
            "See the hosted checks for CI results.") : null;
        var expected = new RemoteExpectation(RemoteWhat.Ref, Link.HeadRef, seen.Head);
        var destination = new ActionDestination(Link.Host, Link.HeadRepositoryId!, Link.HeadRef, null,
            draft ? Link.BaseRepositoryId : null, draft ? Link.BaseRef : null);
        var fingerprint = Hash("preview", new { decision, destination, target.Remote, target.Scope, Combination = target.Combination?.Fingerprint,
            seen.Repository, seen.Actor, seen.Generation, seen.Head, seen.Base, seen.Merge, seen.Feedback, seen.Checks?.Binding,
            commit, tree, parents, diff, tests, app, text, Limit.Ticks });
        // Keep the original G3 decision and snapshot keys as history. C
        // can only acquire a hosted status from a separate reading of C.
        List<string> decisions = [decision, Link.Fingerprint, Hash("actor", seen.Actor), Hash("base", seen.Base),
            Hash("generation", seen.Generation), Hash("limit", Limit.Ticks)];
        if (seen.Checks is { } checks && checks.IsOf(Link) && checks.Head == seen.Head && checks.Base == seen.Base)
        {
            decisions.Add(checks.Binding);
            if (checks.Snapshot != null) decisions.Add(checks.Snapshot);
        }
        var intent = new ActionIntent(id, operation, destination, [expected, draft ? new(RemoteWhat.PullRequest, Pair, null)
            : new(RemoteWhat.Ref, Link.BaseRef, seen.Base)], commit, text?.Digest, new(AuthorizationKind.Confirmation, fingerprint),
            decisions, DispatchStatus.Prepared, null);
        if (intent.Problem is { } why) throw new ArgumentException(why);
        return new(intent, seen.Repository, seen.Base, tree, parents, diff, tests, app, [.. seen.Feedback],
            [.. result.Exceptions.Select(e => e.Reason)], true, seen.Checks, text);
    }

    public async Task<PublicationPreview> PreviewAsync(string operation, string id, CancellationToken ct = default) =>
        (await Prepare(operation, id, ct)).Preview;

    private async Task<(PublicationPreview Preview, MaySend Permit)> Prepare(string operation, string id, CancellationToken ct)
    {
        var queue = Queue();
        var run = current();
        var state = queue.State();
        bool draft = operation == ActionOperation.CreateDraft;
        Need(operation == ActionOperation.Push || draft && New && id == Link.PendingOperation, "Choose a push or this pending draft.");
        Need(state.Watch(Link.Fingerprint) is { State: WatchState.Watching, Policy: PrPolicy.PublishRepairs },
            "Publication is off for this link.");
        var decision = Local(run, state);
        var result = ResultDecision.Of(run);
        var seen = await Read(ct);
        Validate(run, seen, draft, result.Commit!);
        if (draft)
            Need(state.Actions.Any(a => a.Operation == ActionOperation.Push && a.Status == DispatchStatus.Confirmed &&
                a.Commit == seen.Head && a.Destination.Ref == Link.HeadRef && state.Note(a.OperationId)?.Link == Link.Fingerprint &&
                a.Decisions.Contains(decision)), "Confirm publication of this branch before opening a draft.");
        var permit = await Permit(run, seen, result.Commit!, result.Tree!, ct);
        if ((await PullRequestHeads.CommitAsync(options, run.RepoIdentity, result.Commit!, ct)).Commit is not { } header ||
            header.Tree != result.Tree || await PullRequestCombinations.EmptyTreeAsync(options, run.RepoIdentity, ct) is not { } empty ||
            await PullRequestCombinations.DiffAsync(options, run.RepoIdentity, empty, run.BaseCommit, result.Commit!, ct, patch: true)
                is not { Length: > 0 } diff)
            throw new ArgumentException("The complete change cannot be shown. Keep the local patch.");
        return (Show(run, seen, operation, id, decision, diff, header.Parents), permit);
    }

    public Task<PublicationResult> SendAsync(PublicationPreview shown, JournalPerson? by, CancellationToken ct = default) =>
        Deliver(shown, by, null, ct);

    internal async Task<PublicationResult> PublishApprovedAsync(GrantUse grant, CancellationToken ct)
    {
        Need(GrantUse.Supported(host), GrantUse.Unavailable);
        if (current().Repair == null) throw new ArgumentException("Only a reviewed repair child may use a stored grant.");
        return await Deliver(await PreviewAsync(ActionOperation.Push, grant.Id, ct), null, grant, ct);
    }

    private async Task<PublicationResult> Deliver(PublicationPreview shown, JournalPerson? by, GrantUse? grant, CancellationToken ct)
    {
        var action = grant?.Bind(shown.Intent, target.Scope) ?? shown.Intent;
        var id = action.OperationId;
        PushCommand? command = null;
        try
        {
            var queue = Queue();
            Need(action.Operation is ActionOperation.Push or ActionOperation.CreateDraft, "Choose a publication operation.");
            if (queue.Find(id) is { } prior)
            {
                Need(prior.Payload == action.Payload, "This id belongs to another preview.");
                if (prior.Status != DispatchStatus.Prepared) return await RecoverAsync(id, ct);
            }

            await queue.DispatchAsync(action, by, async () =>
            {
                var (fresh, permit) = await Prepare(action.Operation, id, ct);
                Need(fresh.Intent.Payload == shown.Intent.Payload && Hash("shown", fresh) == Hash("shown", shown),
                    "The preview changed. Review it again.");
                var run = current();
                var decision = Local(run, queue.State());
                ProcessStartInfo? info = null;
                if (fresh.Draft == null)
                {
                    command = await permit.PushAsync(ct) ?? throw new ArgumentException("Keep the patch locally. A safe push could not be prepared.");
                    info = new("git") { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                    command.Apply(info);
                }

                // Read last, after preparing Git. Never send a payload taken
                // from an editable preview or an imported record.
                var last = await Read(ct);
                var live = current();
                Validate(live, last, fresh.Draft != null, action.Commit!);
                Need(EngineeringFeature.Enabled(store.DataFolder) && Local(live, queue.State()) == decision &&
                    Show(live, last, action.Operation, id, decision, fresh.Diff, fresh.Parents).Intent.Payload == shown.Intent.Payload,
                    "The decision, branch or permission changed before dispatch.");
                if (fresh.Draft is { } draft) return () => host.CreateDraftAsync(Link, draft, ct);
                return () =>
                {
                    if (!permit.StillGood()) return Task.FromResult(HostDelivery.Unknown);
                    if (grant == null) return (launch ?? PublicationGit.RunAsync)(info!, ct);
                    return ((IBoundPushHost)host).PushBoundAsync(info!, grant.Account, grant.Generation, ct);
                };
            }, ct, grant);
        }
        catch (ArgumentException ex) { return new(DispatchStatus.Denied, ex.Message); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException or HttpRequestException)
        {
            return new(DispatchStatus.Unknown, "Check the saved operation and read the host again.");
        }
        finally { command?.Dispose(); }
        return await RecoverAsync(id, ct);
    }

    public async Task<PublicationResult> RecoverAsync(string id, CancellationToken ct = default)
    {
        var queue = Queue();
        var kept = queue.Find(id) ?? throw new ArgumentException("No such operation on this link.");
        var draft = kept.Operation == ActionOperation.CreateDraft;
        Need((draft || kept.Operation == ActionOperation.Push) && kept.Destination.Ref == Link.HeadRef &&
            kept.Decisions.Contains(Link.Fingerprint), "Read the operation on its original branch.");
        string missing = draft ? Unconfirmed : "Delivery is unconfirmed. Read the branch before doing anything else.";
        if (kept.Status is not (DispatchStatus.Confirmed or DispatchStatus.Dispatched or DispatchStatus.Unknown))
            return new(kept.Status, missing);
        PublicationReading seen;
        try { seen = await Read(ct); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException or HttpRequestException or ArgumentException)
        {
            var saved = queue.Reconcile(kept, null);
            return new(saved.Status, saved.Receipt != null ? "The receipt is historical. Read both branches again." : missing, Receipt: saved.Receipt);
        }
        bool head = seen.Head == kept.Commit;
        bool sameBase = kept.Decisions.Contains(Hash("base", seen.Base));
        var pull = seen.Pulls is [var one] && Same(one) && one.Head == kept.Commit && one.Base == seen.Base ? one : null;
        var match = pull != null && (!draft || pull.Draft && pull.BodyDigest == kept.BodyDigest &&
            kept.Decisions.Contains(Hash("actor", pull.Actor)));
        var at = seen.At.UtcDateTime;
        RemoteReceipt? receipt = !head ? null : draft
            ? match && sameBase ? new(RemoteWhat.PullRequest, Pair, pull!.Link.NodeId!, at) : null
            : new(RemoteWhat.Ref, Link.HeadRef, kept.Commit!, at);
        var settled = queue.Reconcile(kept, receipt);
        if (settled.Receipt == null) return new(settled.Status, missing);
        PublicationResult Result(string message, bool current = false, bool passed = false, bool stop = true) =>
            new(settled.Status, message, current, passed, stop, settled.Receipt,
                draft && head && sameBase && match && settled.Receipt.Value == pull!.Link.NodeId
                    ? Link.Confirm(pull.Link.Number!.Value, pull.Link.NodeId!) : null);
        if (!head || !sameBase || !New && !kept.Decisions.Contains(Hash("generation", seen.Generation)))
            return Result("Delivery was recorded. The feature branch or target changed. Check the combination again.");
        if (!match || draft && settled.Receipt.Value != pull!.Link.NodeId) return Result(Unconfirmed);
        if (!seen.Allowed || !seen.CanWrite || seen.Protected || !kept.Decisions.Contains(Hash("actor", seen.Actor)))
            return Result("The account, permissions or policy changed. Review the published branch.");
        var checks = seen.Checks;
        bool known = checks != null && checks.Current && checks.IsOf(pull!.Link) && checks.Head == seen.Head && checks.Base == seen.Base;
        if (known && checks!.State == HostedFact.Passing)
            return Result("The host reports passing checks on the published commit.", true, true);
        if (known && checks!.State == HostedFact.Failing)
            return Result("The host reports failing checks on the published commit.", true);
        var absent = known ? checks!.Required.Where(r => !r.Holds).Select(r => r.Shown).ToArray() : [];
        var wait = seen.At.UtcDateTime - settled.Receipt.ObservedAt;
        bool stop = wait < TimeSpan.Zero || wait >= Limit || !kept.Decisions.Contains(Hash("limit", Limit.Ticks));
        return Result((stop ? "Check limit reached. " : "") + "Waiting for hosted checks on this commit" +
            (absent.Length == 0 ? "." : " including " + string.Join(", ", absent) + "."), true, stop: stop);
    }
}
