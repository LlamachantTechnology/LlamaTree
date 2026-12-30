using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppSpecs;

namespace LlamaTree.Tests;

/// <summary>
/// What the tests of judging application evidence share: the plan's booking scenario pinned and approved, something
/// to ask about (a candidate, and the commit the run started from), and evidence built by hand as a driver would
/// deliver it. No process is started anywhere here: what is judged is only ever what was delivered.
/// </summary>
internal static class AppJudging
{
    public const string Run = "run1", TaskId = "t3", AttemptId = "a5", Profile = "booking-api-v1", Scenario = "booking.overlap";

    /// <summary>The four things the plan's booking scenario expects, as evidence names them.</summary>
    public const string Status = "contained/status", Code = "contained/json.code", Read = "unchanged/status", Count = "unchanged/json.count";

    public static string Hex(char digit) => new(digit, 40);

    /// <summary>A digest that stands for <paramref name="of"/>, the same every time.</summary>
    public static string Sha(string of) => Canonical.Digest("test", JsonValue.Create(of));

    public static readonly string Starts = Hex('b'), StartsTree = Hex('1'), Result = Hex('c'), ResultTree = Hex('2');

    public static readonly DateTime At = new(2030, 1, 15, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>The scenario, pinned against the trusted profiles and approved by the owner.</summary>
    public static AppPinned Pinned(JsonObject scenario)
    {
        var pinned = Ok(Trusted().Pin(Ok(AppActions.Read(scenario.ToJsonString()))));
        return pinned with { Spec = pinned.Spec.Approve(AppAuthorityRole.Owner, "approval-1") };
    }

    /// <summary>The plan's booking scenario with <paramref name="change"/> made to it first, pinned and approved.</summary>
    public static AppPinned Pinned(Action<JsonObject>? change = null) => Pinned(JsonNode.Parse(Booking(change))!.AsObject());

    /// <summary>The same scenario for another kind of work.</summary>
    public static AppPinned Pinned(string intent) => Pinned(s => s["intent"] = intent);

    /// <summary>What is built from <paramref name="commit"/>, for every profile the tests use.</summary>
    public static IReadOnlyDictionary<string, string> Builds(string commit) => new Dictionary<string, string>
    {
        [Profile] = Sha("build of " + commit), ["booking-page-v1"] = Sha("page of " + commit), ["booking-window-v1"] = Sha("window of " + commit),
    };

    /// <summary>The candidate that is asked about.</summary>
    public static AppTarget Candidate(string? commit = null, string? tree = null) =>
        new(Run, TaskId, AttemptId, CheckPurpose.Candidate, commit ?? Result, tree ?? ResultTree, Starts, null, null, Builds(commit ?? Result));

    /// <summary>The commit the run started from, as it is asked about.</summary>
    public static AppTarget Starting() => new(Run, "baseline", "b1", CheckPurpose.Baseline, Starts, StartsTree, Starts, null, null, Builds(Starts));

    /// <summary>
    /// What an honest driver delivers for one go (<paramref name="go"/>) at <paramref name="target"/>: everything
    /// the scenario expects, in order, seen as expected, but for what <paramref name="saw"/> says was seen
    /// otherwise (by "step/assertion", as canonical JSON). The build that answered is the one asked about, a
    /// process of this go's own answered, and everything was put away.
    /// </summary>
    public static AppEvidence Seen(AppPinned pinned, AppTarget target, string go, params (string Name, string Actual)[] saw)
    {
        var spec = pinned.Spec;
        var otherwise = saw.ToDictionary(s => s.Name, s => s.Actual);
        var n = 0;
        var assertions = AppActions.Expected(spec).Select(x =>
        {
            var actual = otherwise.GetValueOrDefault(x.Step + "/" + x.Id) ?? x.Expected;
            return new AppAssertion(x.Step, x.Id, ++n, actual == x.Expected ? AssertionOutcome.Held : AssertionOutcome.Failed, x.Expected, actual);
        }).ToList();
        Assert.All(otherwise.Keys, name => Assert.Contains(assertions, a => a.Step + "/" + a.Id == name));
        return new AppEvidence("evidence-" + go, target.RunId, target.TaskId, target.AttemptId, go, target.Purpose, target.Commit, target.Tree, target.Base, target.Target, target.LandingId,
            spec.Id, spec.Version, spec.Digest, pinned.Environment, spec.Profile, spec.ProfileVersion!.Value, spec.Driver, spec.DriverVersion!.Value,
            new AppObserved(Sha("process of " + go), target.Builds![spec.Profile]), assertions, AppCompletion.Complete, AppCleanup.Complete, [], At);
    }

    /// <summary>The evidence with one thing it reports changed.</summary>
    public static AppEvidence With(this AppEvidence e, string name, Func<AppAssertion, AppAssertion> change) =>
        e with { Assertions = [.. e.Assertions.Select(a => a.Step + "/" + a.Id == name ? change(a) : a)] };

    /// <summary>The evidence without one thing the scenario expects.</summary>
    public static AppEvidence Without(this AppEvidence e, string name) => e with { Assertions = [.. e.Assertions.Where(a => a.Step + "/" + a.Id != name)] };

    /// <summary>What one scenario comes to for <paramref name="target"/>. <paramref name="before"/>: what was delivered for the commit the run started from; null where that commit wasn't asked about at all.</summary>
    public static AppJudgment Judge(AppPinned pinned, AppTarget target, IEnumerable<AppEvidence> seen, IEnumerable<AppEvidence>? before = null, string collection = AppCollection.Disclosed) =>
        AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(pinned, collection)], target, [.. seen.Select(e => AppObservation.Of(e))],
            before == null ? null : Starting(), before == null ? null : [.. before.Select(e => AppObservation.Of(e))]));

    /// <summary>The one scenario of a judgment.</summary>
    public static AppScenarioResult Only(AppJudgment judgment) => Assert.Single(judgment.Scenarios);

    /// <summary>The codes of every reason given, each once.</summary>
    public static IReadOnlyList<string> Codes(AppScenarioResult result) => [.. result.Reasons.Select(r => r.Code).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>What a decision makes of the judgment, with a result here that is verified and nothing on a host.</summary>
    public static FactsDecision Decide(AppJudgment judgment, params LocalException[] exceptions) =>
        FactsDecision.Of(new EngineeringFacts(new LocalResult(ResultLabel.Verified, exceptions), judgment.Verdict, HostedState.NotLinked, null));

    /// <summary>Everything a judgment says, as one text: two judgments that say the same are the same text.</summary>
    public static string Said(AppJudgment judgment) => string.Join("\n", judgment.Scenarios.Select(s =>
        string.Join(" | ", s.Id, s.State, s.Quality, s.Key ?? "no key", s.Repair.Code, s.Repair.Eligible, string.Join(",", s.Repair.Assertions),
            string.Join(",", s.Findings.Select(f => $"{f.Name}:{f.Kind}:{f.Actual}:{f.Seen}")), string.Join(",", s.Attempts.Select(a => a.InvocationId + "=" + a.Outcome)),
            string.Join(",", s.Rejected.Select(r => r.EvidenceId + "=" + r.Code)), s.Fact.ToString(), s.Explanation)));
}
