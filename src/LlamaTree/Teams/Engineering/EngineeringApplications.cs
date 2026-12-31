using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering;

// Submitted only by the local start control. The catalog and executable paths never come from the request.
internal sealed record ApplicationDefinition(string Json, bool New = false, bool Withheld = false, string? ExpectedIdentity = null);
internal sealed record ApplicationStart(IReadOnlyList<ApplicationDefinition> Scenarios)
{
    public static ApplicationStart? Read(JsonElement msg)
    {
        if (!msg.TryGetProperty("applications", out var given) || given.ValueKind == JsonValueKind.Null) return null;
        if (given.ValueKind != JsonValueKind.Array || given.GetArrayLength() is 0 or > RunReferences.MaxScenarios)
            throw new ArgumentException("Choose the application scenarios to approve for this run.");
        return new([.. given.EnumerateArray().Select(item =>
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("scenario", out var spec) || spec.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("An application requirement needs the scenario you approved.");
            return new ApplicationDefinition(spec.GetRawText(), item.TryGetProperty("new", out var fresh) && fresh.ValueKind == JsonValueKind.True,
                item.TryGetProperty("withheld", out var held) && held.ValueKind == JsonValueKind.True);
        })]);
    }
}

internal sealed record ApplicationGo(string Id, string Reservation, string Scenario, string Identity, AppTarget Target,
    AppGoObserved? Observed = null, AppEvidenceRef? Evidence = null, string? EvidenceFile = null, string? EvidenceDigest = null,
    string? TraceFile = null, string? TraceDigest = null, string? End = null);
internal sealed record ApplicationFinding(string Id, string Identity, bool Required, string State, string Next, string? Key,
    string Why, AppEvidenceSummary Summary, bool ReproducedNew);
internal sealed record ApplicationAssessment(string Configuration, int Revision, AppTarget Target, IReadOnlyList<ApplicationFinding> Scenarios,
    IReadOnlyList<string> Proof, string? Problem = null, string? Seal = null)
{
    public bool Passed => Problem == null && Scenarios.Count != 0 && Scenarios.All(s => !s.Required || s.State == AppFact.Passed);
    public bool Repair => Problem == null && Scenarios.Any(s => s.Required && s.State == AppFact.Failed && s.Next == AppNext.Repair && s.ReproducedNew)
        && Scenarios.All(s => !s.Required || s.State == AppFact.Passed || s.Next == AppNext.Repair);
    public string Why => Problem ?? string.Join(" ", Scenarios.Select(s => s.Why));
}

internal sealed class ApplicationHistory
{
    public List<string> New { get; set; } = [];
    public List<ApplicationGo> Goes { get; set; } = [];
    public AppAnchor? Anchor { get; set; }
    public List<ApplicationAssessment> Results { get; set; } = [];
    public List<AppGoSetAside> SetAside { get; set; } = [];
    public List<AppStartDidNotRun> DidNotRun { get; set; } = [];
    public Dictionary<string, int> Rounds { get; set; } = [];
}

internal sealed record ApplicationProgress(string Configuration, ApplicationGo? Go, AppAnchor? Anchor, string? Round = null) : EngineeringCommand;
internal sealed record ApplicationChoice(string RequestId, string Seen, string Scenario, string? Invocation, string Reason) : EngineeringCommand(RequestId);

/// <summary>Shared by the scheduler, the decision shown to a person and the last check before a take.</summary>
internal static class EngineeringApplications
{
    internal const int Policy = 1;
    public const string Missing = "The required application checks haven't been shown on this result. Check it again.";
    public static bool Configured(EngineeringRun run) => run.Applications != null || run.References?.Scenarios.Count > 0;
    internal static string Digest(object value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, EngineeringRun.Json)));

    public static string? Configuration(EngineeringRun run) => !Configured(run) ? null :
        Digest(new { Policy, run.RunId, run.BaseCommit, Approved = AppHeld.Of(run), run.References?.Scenarios,
            run.Applications?.New, run.Applications?.SetAside, run.Applications?.DidNotRun });

    private static EngineeringTask? Checks(EngineeringRun run) => run.Tasks.FirstOrDefault(t => t.Kind == TaskKind.Verification);
    public static ApplicationAssessment? Current(EngineeringRun run) =>
        run.Applications?.Results.LastOrDefault(r => r.Target.Purpose == CheckPurpose.Candidate && r.Target.AttemptId == Checks(run)?.CurrentAttemptId);

    public static string? Binding(EngineeringRun run)
    {
        if (!Configured(run)) return null;
        var result = Current(run);
        return Digest(new { Configuration = Configuration(run), result, Current = FitsCandidate(run, result) });
    }

    public static bool Fits(EngineeringRun run, ApplicationAssessment? result, AppTarget target)
    {
        if (result == null || result.Configuration != Configuration(run) || result.Revision != run.PlanRevision ||
            target != result.Target || target.Problem != null || run.ApplicationChecks is not { } checks || !checks.Authentic(run, result)) return false;
        if (result.Problem != null) return true; // A signed refusal can be shown. It never passes or asks for repair.
        var approved = AppHeld.Of(run);
        return approved.Count > 0 && approved.Count == result.Scenarios.Count && approved.All(a => !a.Voided &&
            result.Scenarios.Count(s => s.Id == a.Id && s.Identity == a.Identity && s.Required == a.Required && s.Summary.Version == a.Version) == 1);
    }

    private static bool FitsCandidate(EngineeringRun run, ApplicationAssessment? result) =>
        result != null && Checks(run) is { CurrentAttemptId: { } attempt } task && run.CandidateTask()?.OutputCommit is { } commit &&
        EngineeringBehaviour.TreeOf(run, commit) is { } tree &&
        Fits(run, result, new(run.RunId, task.Id, attempt, CheckPurpose.Candidate, commit, tree, run.BaseCommit, null, null));

    public static bool Passed(EngineeringRun run) => !Configured(run) || Current(run) is { Passed: true } result && FitsCandidate(run, result);

    public static bool Accepted(EngineeringRun run)
    {
        if (!Configured(run)) return true;
        if (run.Tasks.Any(t => t.Exception != null && t.Kind is TaskKind.Verification or TaskKind.Review && t.ExceptionFor?.Application != Binding(run))) return false;
        return Passed(run) || Checks(run) is { Exception: not null, ExceptionFor.Application: not null } && FitsCandidate(run, Current(run));
    }

    public static AppTarget LandingTarget(EngineeringRun run, EngineeringLanding l) =>
        new(run.RunId, "landing", "landing-" + l.Id, CheckPurpose.Landing, l.Commit ?? "", l.Tree ?? "", run.BaseCommit, l.Tip, l.Id);

    public static string? Withheld(EngineeringRun run, EngineeringLanding? l)
    {
        if (!Configured(run)) return null;
        if (!Accepted(run)) return Missing;
        if (l == null) return null;
        if (l.ApplicationBinding != Binding(run)) return "The application requirements or their evidence changed. Check the branch again.";
        if (l.Outcome == LandingOutcome.AsItIs && l.Tip == run.BaseCommit && l.Commit == l.Result) return null;
        return l.Application is { Passed: true } app && Fits(run, app, LandingTarget(run, l)) ? null : "Application checks on this combination did not pass. " + (l.Application?.Why ?? Missing);
    }

    // Only the application and result gates. The sender must also obtain a separate current permission.
    public static bool CanPublish(EngineeringRun run, EngineeringLanding? l) =>
        ResultDecision.Of(run).Label == ResultLabel.Verified && Passed(run) && run.Landings.LastOrDefault() == l &&
        (l == null || l.Takeable && l.Label == ResultLabel.Verified) && EngineeringBoard.Offer(run)?.Command != null;

    public static string? TakeKey(EngineeringRun run, EngineeringLanding? l) =>
        run.Landings.LastOrDefault() == l && EngineeringBoard.Offer(run) is { Command: not null } offer
            ? Digest(new { run.RunId, run.PlanRevision, offer.Commit, offer.Tree, l?.Id, l?.Tip, l?.Branch, l?.Application, Binding = Binding(run) }) : null;

    public static bool CanConfirm(EngineeringRun run, string key, string? tip, string? branch)
    {
        var l = run.Landings.LastOrDefault();
        return tip != null && tip == (l?.Tip ?? run.BaseCommit) && (l == null || branch == l.Branch) && key == TakeKey(run, l);
    }

    public static JsonObject? Choices(EngineeringRun run)
    {
        if (run.Applications == null || run.Phase != RunPhase.Active || Checks(run)?.Status != WorkStatus.Failed ||
            Current(run) is not { } result || !FitsCandidate(run, result)) return null;
        var choices = new JsonArray();
        foreach (var s in result.Scenarios.Where(s => s.Required && s.State != AppFact.Passed))
        {
            if (s.Summary.Reasons.Any(reason => reason.Code == AppReason.BugNotRun))
                choices.Add(new JsonObject { ["scenario"] = s.Id, ["label"] = "Count failure to start on the baseline as the bug" });
            foreach (var go in run.Applications.Goes.Where(g => g.Identity == s.Identity && (g.Target == result.Target || g.Target.Purpose == CheckPurpose.Baseline)
                && g.Observed != null && !run.Applications.SetAside.Any(skip => skip.InvocationId == g.Id)))
                choices.Add(new JsonObject { ["scenario"] = s.Id, ["invocation"] = go.Id, ["label"] = "Set aside " + go.Target.Purpose + " go " + go.Id });
        }
        return choices.Count == 0 ? null : new JsonObject { ["binding"] = Binding(run), ["choices"] = choices };
    }

    public static EngineeringResult Choose(EngineeringRun run, ApplicationChoice command)
    {
        var approved = EngineeringReferences.Approved(run).FirstOrDefault(s => s.Id == command.Scenario);
        if (run.Applications is not { } state || run.Phase != RunPhase.Active || command.Seen != Binding(run) ||
            approved?.Identity is not { } identity || !FactRules.Id(command.RequestId) || !FactRules.Words(command.Reason) || command.Reason.Length > EngineeringBoard.MaxReason ||
            Choices(run)?["choices"]?.AsArray().Any(c => (string?)c!["scenario"] == command.Scenario && (string?)c["invocation"] == command.Invocation) != true ||
            Checks(run)?.Status != WorkStatus.Failed)
            return EngineeringResult.Refused("stale_application", "Look at the current application check and give a reason for the decision.");
        if (command.Invocation is { } id)
        {
            if (!state.Goes.Any(g => g.Id == id && g.Identity == identity) || state.SetAside.Any(s => s.InvocationId == id))
                return EngineeringResult.Refused("unknown_go", "That go does not belong to the current application check.");
            state.SetAside.Add(new(id, AppAuthorityRole.Owner, command.RequestId, command.Reason));
        }
        else state.DidNotRun.Add(new(approved.Id, identity, run.BaseCommit, AppAuthorityRole.Owner, command.RequestId, command.Reason));
        return new();
    }

    public static IEnumerable<AppEvidenceSummary> Summaries(EngineeringRun run) =>
        (run.Applications?.Results ?? []).SelectMany(r => r.Scenarios.Select(s =>
            run.ApplicationChecks?.Recheck(run, s.Summary) ?? s.Summary with { Proof = AppEvidenceRecord.Unknown }));
}
