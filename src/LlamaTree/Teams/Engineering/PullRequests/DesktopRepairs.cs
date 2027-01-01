using System.Text.Json;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using static LlamaTree.Teams.Engineering.WorkflowRequests;

namespace LlamaTree.Teams.Engineering.PullRequests;

internal sealed partial class DesktopPull
{
    private ProjectAutomation? automation;
    private GitHubPublication? activeApi;
    private sealed record Request(string Name, string Producer, string[] Files, string Expected, RepairAllowance Limit, string Policy);
    private sealed record Reproduced(Request Request, PrReproduction Proof);
    private sealed record LocalRepair(RepairOrder Order, Reproduced Evidence);
    private sealed record Permission(RepairGrant Grant, Request Request, string Subject);

    internal static string Grade(string selected, string overall) => (selected, overall) switch
    {
        (PrCheckState.Failed, HostedFact.Failing) => HostedFact.Failing,
        (PrCheckState.Passed, HostedFact.Passing) => HostedFact.Passing,
        (PrCheckState.Passed or PrCheckState.Pending or PrCheckState.Rerunning, HostedFact.Pending) => HostedFact.Pending,
        _ => HostedFact.Unknown
    };

    private static PrCheckFact Check(PrChecksDecision decision, string name, string producer)
    {
        var matches = decision.Checks.Where(c => c.Name == name && (producer == "" || c.Producer == producer)).ToArray();
        if (!decision.Current || matches.Length != 1 || matches[0].NameDigest == null)
            throw new ArgumentException("Choose one current check with an unambiguous name and producer.");
        return matches[0];
    }

    private async Task<RepairReading> Reading(PrBinding b, Reproduced repro, CancellationToken ct)
    {
        var (s, o, decision) = await Fresh(b, ct);
        var request = repro.Request;
        var check = Check(decision, request.Name, request.Producer);
        if (repro.Proof.Head != s.Head || repro.Proof.Base != s.Base || repro.Proof.Check != check.Key ||
            s.Threads.Any(t => t.Resolved != true && t.Outdated != true))
            throw new ArgumentException("Resolve current review feedback or reproduce the new failure.");
        var sorted = PullRequestTriage.Sort(new(decision, o, Profiles: [new(repro.Proof.Profile, request.Name, request.Producer)],
            Reproductions: [repro.Proof]));
        return new(b.Link, s, decision, sorted, null, request.Policy, 1, request.Files);
    }

    internal static CheckProfile ReproductionProfile(EngineeringRun parent, RepairAllowance allowance, string? reserved = null)
    {
        // Like RepairStart, charge a fresh child once. Checking the same child again
        // must still work after the last allowed attempt was reserved.
        RepairOrder.CheckBudget(parent, allowance, reserved);
        if (parent.Checks is not [var profile]) throw new ArgumentException("Choose a run with one approved check profile.");
        return profile;
    }

    private async Task<LocalRepair> Reproduce(PrBinding b, Request request, int attempt, CancellationToken ct,
        EngineeringRun? original = null)
    {
        var parent = original ?? Run;
        var profile = ReproductionProfile(parent, request.Limit, original == null ? null : Run.Repair!.Intent.IntentId);
        var (snapshot, _, decision) = await Fresh(b, ct);
        var match = Check(decision, request.Name, request.Producer);
        if (Grade(match.State, decision.State) != HostedFact.Failing || snapshot.Head != b.Head || snapshot.Base != b.Base ||
            Journal.Read().State.Watch(b.Link.Fingerprint) is not { State: WatchState.Watching, Held: null, PersonOnly: false } w ||
            w.Policy != request.Policy || !PrPolicy.Repairs(w.Policy))
            throw new ArgumentException("Refresh the failing check and approve a repair policy.");
        var pins = original == null ? await Fetch(b, ct) : Run.Repair!.Pins;
        var runner = new CheckRunner(store);
        async Task<string> Test(string commit)
        {
            await CheckAsync();
            var result = await runner.RunAsync(Repo, parent, profile, commit, ct: ct);
            return result.Outcome switch
            {
                CheckOutcome.Passed => PrLocalOutcome.Passed,
                CheckOutcome.Failed => PrLocalOutcome.Failed,
                _ => PrLocalOutcome.Unavailable
            };
        }
        var proof = new PrReproduction(match.Key, profile.Id, b.Head, b.Base, await Test(b.Head), await Test(b.Base));
        var saved = new Reproduced(request, proof);
        var current = await Reading(b, saved, ct);
        var failure = current.Triage.Failures.SingleOrDefault(f => f.Check == match.Key && f.Eligible);
        if (failure?.Ref == null) throw new ArgumentException("No current reproduced failure with a passing control. Keep the investigation local.");
        return new(RepairOrder.Propose(parent, Repo, parent.LeadSessionId, pins, current, failure.Ref, request.Files,
            request.Expected, request.Limit, attempt), saved);
    }

    // Reproduce the frozen finding even after a restart. The name entered here selects
    // a current job, never the authority to substitute it for the one that began the repair.
    private async Task<object> InspectRepair(EngineeringRuns runs, JsonElement msg, bool check, CancellationToken ct)
    {
        if (Run.Repair is not { } order || order.Intent.ChildRunId != Run.RunId ||
            runs.Of(order.Intent.ParentRunId)?.Run is not { } parent || parent.RepoIdentity != Repo ||
            parent.References?.Link != order.Intent.Link || Run.References?.Link != order.Intent.Link ||
            runs.HeldOf(parent.RunId) != null || order.Profile == null)
            throw new ArgumentException("Open a repair child with its original run and current check.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(order.Allowance.Minutes));
        var token = timeout.Token;
        var b = await CurrentBinding(token);
        if (b.Head != order.Intent.Head || b.Base != order.Intent.Base)
            throw new ArgumentException("The pull request moved. Start a new repair.");
        var (_, _, decision) = await Fresh(b, token);
        var current = Check(decision, Field(msg, "check"), "");
        var request = new Request(current.Name, current.Producer, [.. order.Intent.Scope], order.Expected,
            order.Allowance, order.Intent.Policy);
        var reproduced = await Reproduce(b, request, order.Intent.Attempt, token, parent);
        if (!order.Matches(reproduced.Order.Intent))
            throw new ArgumentException("The failing check no longer matches the original repair.");
        Task<RepairReading> Latest() => Reading(b, reproduced.Evidence, token);
        var repairs = new LinkedRepairs(runs, git);
        if (!check) return await repairs.AssessAsync(order.Intent.ChildRunId, Latest, token);
        await repairs.CheckCombinationAsync(order.Intent.ChildRunId, Latest, token);
        return new { message = "Inspect the combined result and any independent review before assessing publication." };
    }

    private async Task<AutomationObservation> Observe(PrBinding b, Request request, GitHubPublication api, CancellationToken ct)
    {
        var access = await api.ReadAsync(b.Link, ct);
        var (s, _, decision) = await Fresh(b, ct);
        var test = Check(decision, request.Name, request.Producer);
        if (access.Pulls is not [var pull] || pull.Head != s.Head || pull.Base != s.Base || access.Head != s.Head ||
            access.Base != s.Base || pull.Link != b.Link)
            throw new ArgumentException("The target changed.");
        return new(access.Actor, pull.Actor, EngineeringApplications.Digest(test.Producer), RepairOrder.ConfigurationOf(Run),
            access.Generation ?? throw new ArgumentException(GrantUse.Unavailable), s.Head, s.Base, Grade(test.State, decision.State), EngineeringApplications.Digest(new { test.NameDigest, test.WorkflowId }), request.Files,
            true, access.Allowed && access.CanWrite && !access.Protected,
            s.Threads.Any(t => t.Resolved != true && t.Outdated != true) ||
            s.Approvals.Any(a => a.Commit == s.Head && a.State == PrReviewState.ChangesRequested));
    }

    private ProjectAutomation Controller(EngineeringRuns runs, PrBinding b, Request request, GitHubPublication api)
    {
        Reproduced? local = null;
        var host = new LinkedAutomationHost(runs, new LinkedRepairs(runs, git), ct => Observe(b, request, api, ct),
            async (reservation, ct) =>
            {
                var prepared = await Reproduce(await Resolve(b.Link, ct), request, reservation.Attempt, ct);
                local = prepared.Evidence;
                return prepared.Order;
            }, ct => Reading(b, local ?? throw new ArgumentException("Reproduce the failure first."), ct),
            async (child, ct) =>
            {
                var now = await Resolve(b.Link, ct);
                return Publisher(runs, child, await Target(child, now, request.Files, ct), api);
            }, provider: api);
        var key = new AppSessionStore(Path.Combine(store.DataFolder, "app-sessions", Run.RunId),
            Path.Combine(store.DataFolder, "app-host")).Key();
        return new(store.DataFolder, Journal, b.Link, key, host, time);
    }

    private async Task<object> PrepareRepair(EngineeringRuns runs, JsonElement msg, PrBinding b,
        Func<string, object, object, WorkflowPreview> show, CancellationToken ct)
    {
        var policy = Journal.Read().State.Watch(b.Link.Fingerprint)?.Policy;
        if (Run.Repair != null || b.Fork || policy == null || !PrPolicy.Repairs(policy) ||
            !long.TryParse(Field(msg, "tokens", 14), out long tokens))
            throw new ArgumentException("Select a repair policy and token limit for the original run.");
        var (_, _, decision) = await Fresh(b, ct);
        var check = Check(decision, Field(msg, "check"), "");
        var request = new Request(check.Name, check.Producer, Scope(msg), Field(msg, "expected", 1000),
            new(Minutes(msg), tokens, 1), policy);
        RepairOrder.CheckBudget(Run, request.Limit);
        if (Field(msg, "action") == "repair")
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(request.Limit.Minutes));
            var local = await Reproduce(b, request, 1, timeout.Token);
            return show("repair", new { b.BaseRepository, b.Head, b.Base, request.Files, request.Expected, request.Limit,
                check.Name, check.ProducerShown, local.Evidence.Proof }, local);
        }
        if (policy != PrPolicy.PublishRepairs || !int.TryParse(Field(msg, "cap", 3), out int cap) || cap is < 1 or > 100)
            throw new ArgumentException("Choose the publication policy and a cumulative repair cap.");
        using var api = Api(b);
        var seen = await Observe(b, request, api, ct);
        var grant = new RepairGrant(b.Link.Fingerprint, policy, seen.Account, b.Head, b.Base, seen.Generation,
            [seen.Author], [seen.Producer], request.Files, [seen.Profile], request.Limit, cap, time.GetUtcNow().UtcDateTime.AddHours(1));
        var service = Controller(runs, b, request, api);
        return show("grant", new { b.BaseRepository, b.Link.Number, b.Link.HeadRef, b.Link.BaseRef, grant, request.Expected,
            check.Name, check.ProducerShown, previous = service.Status().Spent,
            note = "May run code, use AI sessions and push reviewed repairs for one hour. No replies or CI retries." },
            new Permission(grant, request, service.Subject(grant)));
    }

    private async Task<object> ConfirmRepair(EngineeringRuns runs, object value, CancellationToken ct)
    {
        var b = await CurrentBinding(ct);
        if (value is LocalRepair local)
        {
            var child = await new LinkedRepairs(runs, git).StartAsync(local.Order, () => Reading(b, local.Evidence, ct), ct);
            return new { message = "Repair started locally. Review the child before publishing.", child.RunId };
        }
        if (value is not Permission permission) throw new ArgumentException("Review the current repair proposal.");
        var api = Api(b);
        try
        {
            if (!GrantUse.Supported(api)) throw new ArgumentException(GrantUse.Unavailable);
            var by = JournalPerson.AtControls("Approve repair grant", ProjectAutomation.GrantAct, permission.Subject, time);
            var service = Controller(runs, b, permission.Request, api);
            service.Approve(permission.Grant, await Observe(b, permission.Request, api, ct), by);
            activeApi?.Dispose();
            activeApi = api;
            automation = service;
            _ = Work(service, ct);
            return Status();
        }
        catch { if (activeApi != api) api.Dispose(); throw; }
    }

    private async Task Work(ProjectAutomation service, CancellationToken ct)
    {
        try
        {
            while (Enabled && !ct.IsCancellationRequested && automation == service)
            {
                var status = await service.TickAsync(ct);
                if (status.NeedsPerson || status.State is "current" or "stopped") break;
                await Task.Delay(TimeSpan.FromMinutes(1), time, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (Run.References?.Link is { } link)
                Run.Workflows.Reading = new(link, HostedFact.Unknown, "Automatic work paused.", "Publishing is blocked.", "Review this project.");
        }
    }
}
