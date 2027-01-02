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

    /// <summary>
    /// What the host built from <paramref name="commit"/> for the go <paramref name="go"/>. Every go is a session
    /// of its own with a build of its own, and two builds of one commit don't come to one digest: so no two goes
    /// here have the same.
    /// </summary>
    public static string Built(string commit, string go) => Sha($"build of {commit} for {go}");

    /// <summary>The process the host started for <paramref name="go"/>.</summary>
    public static string Started(string go) => Sha("process of " + go);

    /// <summary>What the host says of the go <paramref name="go"/> it started at <paramref name="target"/> for <paramref name="pinned"/>, as its <paramref name="sequence"/>th.</summary>
    public static AppHostGo Hosted(AppPinned pinned, AppTarget target, string go, long sequence, Func<Vouched, Vouched>? change = null) =>
        AppHostGo.Of((change ?? (v => v))(Vouching(pinned, target, go, sequence)))!;

    /// <summary>The host's go <paramref name="go"/> had the host vouched for it otherwise: an entry is made only of what a host vouches for, so one is changed by vouching again.</summary>
    public static AppHostGo Changed(this AppHostGo go, Func<Vouched, Vouched> change) =>
        AppHostGo.Of(change(new Vouched(go.InvocationId, "session-" + go.InvocationId, go.RunId, go.TaskId, go.AttemptId, go.Purpose, go.Commit, go.Tree, go.Profile, go.Identity, go.Observed.Build, go.Observed.Process, go.Cleanup, go.Sequence, go.Trouble)))!;

    /// <summary>The target with one more go, <paramref name="go"/>, at the place <paramref name="sequence"/> in the host's one count of its goes.</summary>
    public static AppTarget Go(this AppTarget target, AppPinned pinned, string go, long sequence, Func<Vouched, Vouched>? change = null) =>
        target with { Goes = [.. target.Goes ?? [], Hosted(pinned, target, go, sequence, change)] };

    /// <summary>The place after the last of the goes of <paramref name="target"/>.</summary>
    private static long Next(AppTarget target) => (target.Goes is { Count: > 0 } goes ? goes.Max(g => g.Sequence) : 0) + 1;

    /// <summary>A go as a session host vouches for it, for the tests: a value of the tests' own, which nothing but a test makes.</summary>
    public sealed record Vouched(string InvocationId, string SessionId, string RunId, string TaskId, string AttemptId, string Purpose, string Commit, string Tree, string Profile, string Identity,
        string? Build, string? Process, string Cleanup, long Sequence, string? Trouble = null) : IAppVouched;

    /// <summary>The go <paramref name="go"/> at <paramref name="target"/> for <paramref name="pinned"/> as the host vouches for it: built, started, driven and put away.</summary>
    public static Vouched Vouching(AppPinned pinned, AppTarget target, string go, long sequence) =>
        new(go, "session-" + go, target.RunId, target.TaskId, target.AttemptId, target.Purpose, target.Commit, target.Tree, pinned.Spec.Profile, pinned.Identity, Built(target.Commit, go), Started(go), AppCleanup.Complete, sequence);

    /// <summary>The target with one more go, <paramref name="go"/>, in which the host itself saw the application not run as it should (<paramref name="trouble"/>, an <see cref="AppHostTrouble"/>); what it started was put away.</summary>
    public static AppTarget Troubled(this AppTarget target, AppPinned pinned, string go, string trouble, long? sequence = null) =>
        target.Go(pinned, go, sequence ?? Next(target), v => v with { Trouble = trouble });

    /// <summary>What was delivered, as the go that delivered it: the caller says which go that was. What the driver can say is the evidence's own to say (<see cref="Seen"/> says it tells a field that isn't there from one that is null).</summary>
    public static AppObservation Delivered(AppEvidence e) => AppObservation.Of(e, e.InvocationId);

    /// <summary>The same from a driver that says nothing of what it is able to say: the evidence says none of it.</summary>
    public static AppObservation Unmarked(AppEvidence e) => AppObservation.Of(e with { Says = [] }, e.InvocationId);

    /// <summary>The target with <paramref name="goes"/> started by the host for <paramref name="pinned"/>, in that order, after any it has.</summary>
    public static AppTarget Hosting(this AppTarget target, AppPinned pinned, params string[] goes) =>
        target with { Goes = [.. target.Goes ?? [], .. goes.Select((go, i) => Hosted(pinned, target, go, Next(target) + i))] };

    /// <summary>The target with one more go, <paramref name="go"/>, which the host says was answered by what answered <paramref name="of"/>: nothing new was built or started for it.</summary>
    public static AppTarget Reusing(this AppTarget target, AppPinned pinned, string go, string of) =>
        target.Go(pinned, go, Next(target), v => v with { Process = Started(of), Build = Built(target.Commit, of) });

    /// <summary>The candidate that is asked about.</summary>
    public static AppTarget Candidate(string? commit = null, string? tree = null) =>
        new(Run, TaskId, AttemptId, CheckPurpose.Candidate, commit ?? Result, tree ?? ResultTree, Starts, null, null);

    /// <summary>The commit the run started from, as it is asked about.</summary>
    public static AppTarget Starting() => new(Run, "baseline", "b1", CheckPurpose.Baseline, Starts, StartsTree, Starts, null, null);

    /// <summary>
    /// What an honest driver delivers for one go (<paramref name="go"/>) at <paramref name="target"/>: everything
    /// the scenario expects, in order, seen as expected, but for what <paramref name="saw"/> says was seen
    /// otherwise (by "step/assertion", as canonical JSON). What answered is what the host built and started for
    /// this very go (<see cref="Hosted"/>), and everything was put away.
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
            new AppObserved(Started(go), Built(target.Commit, go)), assertions, AppCompletion.Complete, AppCleanup.Complete, [], At) { Says = [AppSays.Absent] };
    }

    /// <summary>The evidence with one thing it reports changed.</summary>
    public static AppEvidence With(this AppEvidence e, string name, Func<AppAssertion, AppAssertion> change) =>
        e with { Assertions = [.. e.Assertions.Select(a => a.Step + "/" + a.Id == name ? change(a) : a)] };

    /// <summary>The evidence without one thing the scenario expects.</summary>
    public static AppEvidence Without(this AppEvidence e, string name) => e with { Assertions = [.. e.Assertions.Where(a => a.Step + "/" + a.Id != name)] };

    /// <summary>What one scenario comes to for <paramref name="target"/>. <paramref name="before"/>: what was delivered for the commit the run started from; null where that commit wasn't asked about at all.</summary>
    public static AppJudgment Judge(AppPinned pinned, AppTarget target, IEnumerable<AppEvidence> seen, IEnumerable<AppEvidence>? before = null) =>
        Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], target, [.. seen.Select(e => Delivered(e))],
            before == null ? null : Starting(), before == null ? null : [.. before.Select(e => Delivered(e))]));

    /// <summary>
    /// What <paramref name="request"/> comes to, with what the tests leave unsaid said as a host would say it:
    /// where no go is listed for what is asked about (or for the starting commit), every go something was
    /// delivered for is one the host started for the scenario it is of, each with a build and a process of its own
    /// (<see cref="Hosted"/>), in the order of their ids, those at the starting commit before those at what is asked
    /// about in the host's one count of its goes; and where the run's approved scenarios are not said, each
    /// scenario asked about is one the run approved exactly as it is (<see cref="Approving"/>). A test that is about
    /// what the host or the run says, says it itself.
    /// </summary>
    public static AppJudgment Ask(AppJudgeRequest request)
    {
        AppTarget Said(AppTarget target, IReadOnlyList<AppObservation>? delivered, long after) => target.Goes != null ? target : target with
        {
            Goes =
            [
                .. (delivered ?? []).Select(o => (Go: o.Invocation ?? o.Evidence?.InvocationId, Scenario: o.Scenario ?? o.Evidence?.Scenario)).Where(o => o.Go != null).Distinct()
                    .OrderBy(o => o.Go, StringComparer.Ordinal).ThenBy(o => o.Scenario, StringComparer.Ordinal)
                    .Select((o, i) => request.Scenarios.FirstOrDefault(a => a.Scenario.Spec.Id == o.Scenario) is { } asked ? Hosted(asked.Scenario, target, o.Go!, after + i + 1) : null).OfType<AppHostGo>(),
            ],
        };
        var starting = request.Starting == null ? null : Said(request.Starting, request.Baseline, 0);
        var last = starting?.Goes is { Count: > 0 } goes ? goes.Max(g => g?.Sequence ?? 0) : 0;
        return AppJudge.Judge(request with { Approved = request.Approved ?? Approving([.. request.Scenarios.Select(a => a.Scenario)]), Target = Said(request.Target, request.Observations, last), Starting = starting });
    }

    /// <summary>The run's references to <paramref name="scenarios"/>, each approved as it is and none of them voided.</summary>
    public static IReadOnlyList<AppHeld> Approving(params AppPinned[] scenarios) => [.. scenarios.Select(p => new AppHeld(p.Spec.Id, p.Spec.Version, p.Spec.Digest, p.Spec.Required, false, p.Identity))];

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
