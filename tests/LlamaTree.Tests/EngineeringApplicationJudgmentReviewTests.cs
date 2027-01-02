using System.Globalization;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What the review of judging application evidence found (review of A7 of LT-244-P56-01): an outage is never the
/// application failing, the starting commit is the one the result was made from, a pass waits where a go beside it
/// met something else, what an application answered is shown bounded and can't act, only what the run approved is
/// judged, and what a delivery that is not gone by saw is shown without being anything a repair is given for.
/// </summary>
public class EngineeringApplicationJudgmentReviewTests
{
    private static readonly AppPinned BugFix = Pinned(AppIntent.BugFix), Refactor = Pinned(AppIntent.Refactor), Feature = Pinned(AppIntent.Feature);

    /// <summary>The overlap accepted and kept: what the starting commit of the booking sample does.</summary>
    private static readonly (string, string)[] Accepted = [(Status, "201"), (Code, "null"), (Count, "2")];

    /// <summary>The application fell over: nothing came back for anything, the driver calls every thing failed, the go ended early and may have left something behind.</summary>
    private static AppEvidence Fallen(AppPinned pinned, AppTarget target, string go)
    {
        var whole = Seen(pinned, target, go);
        return whole with { Assertions = [.. whole.Assertions.Select(a => a with { Outcome = AssertionOutcome.Failed, Actual = "null" })], Completion = AppCompletion.Incomplete, Cleanup = AppCleanup.Uncertain };
    }

    private static AppJudgment Asked(AppPinned pinned, AppTarget target, IEnumerable<AppEvidence> seen, AppTarget starting, IEnumerable<AppEvidence> before) =>
        Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], target, [.. seen.Select(e => Delivered(e))], starting, [.. before.Select(e => Delivered(e))]));

    // ---- an outage is not the application failing ----

    [Fact]
    public void An_outage_on_the_result_is_no_failure_of_the_change_however_often_it_is_seen()
    {
        var judgment = Judge(Feature, Candidate(), [Fallen(Feature, Candidate(), "go-1"), Fallen(Feature, Candidate(), "go-2")]);
        var result = Only(judgment);

        Assert.Equal((AppFact.Inconclusive, AppEvidenceQuality.Unreliable), (result.State, result.Quality));
        Assert.Empty(result.Findings);
        Assert.All(result.Attempts, a => Assert.DoesNotContain(a.Assertions, c => c.Result == AppCompare.Failed));
        Assert.Equal((false, AppRepairCode.Infrastructure, true), (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry));
        Assert.Null(result.Key);
        Assert.NotEqual(NextAction.Repair, Decide(judgment).Next);

        // However often: after four goes with none of them whole it is still no failure, and it is a person's to look at, never run again by itself for ever.
        string[] four = ["go-1", "go-2", "go-3", "go-4"];
        var often = Only(Judge(Feature, Candidate(), four.Select(go => Fallen(Feature, Candidate(), go))));
        Assert.Equal((AppFact.Inconclusive, null), (often.State, often.Key));
        Assert.Empty(often.Findings);
        Assert.Contains(AppReason.NeverWhole, Codes(often));
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), (often.Repair.Eligible, often.Repair.Code, often.Repair.Retry));
        Assert.NotEqual(NextAction.Repair, Decide(Judge(Feature, Candidate(), four.Select(go => Fallen(Feature, Candidate(), go)))).Next);

        // Something that does differ, seen in a go that was stopped: shown, and not yet a failure of the application.
        // (In a go that was cut short by its own word it is read, and counts: see the eighth review's tests.)
        AppEvidence[] cut = [Seen(Feature, Candidate(), "go-1", (Status, "201")) with { Completion = AppCompletion.Interrupted }, Seen(Feature, Candidate(), "go-2", (Status, "201")) with { Completion = AppCompletion.Interrupted }];
        var unfinished = Only(Judge(Feature, Candidate(), cut));
        Assert.NotEqual(AppFact.Failed, unfinished.State);
        Assert.All(unfinished.Attempts, a => Assert.Equal(AppCompare.Unconfirmed, a.Assertions.Single(c => c.Name == Status).Result));
        Assert.Equal((Status, AppFindingKind.Unconfirmed), (Assert.Single(unfinished.Findings).Name, unfinished.Findings[0].Kind));
        Assert.Equal((null, false, null), (unfinished.Fact.Assertion, unfinished.Repair.Eligible, unfinished.Key));
        // The same in a go that went to its end is the failure it looks like.
        Assert.Equal(AppFact.Failed, Only(Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1", (Status, "201"))])).State);
    }

    [Fact]
    public void No_reply_to_a_step_is_nothing_seen_of_that_step_whatever_the_driver_calls_it()
    {
        // The first request got no reply at all (no status), in a go that says it went to its end: nothing of that step is a mismatch.
        var whole = Seen(Feature, Candidate(), "go-1");
        var silent = whole with { Assertions = [.. whole.Assertions.Select(a => a.Step == "contained" ? a with { Outcome = AssertionOutcome.Failed, Actual = "null" } : a)] };

        var result = Only(Judge(Feature, Candidate(), [silent, silent with { EvidenceId = "evidence-go-2", InvocationId = "go-2", Observed = new AppObserved(Started("go-2"), Built(Result, "go-2")) }]));

        Assert.Equal(AppFact.Inconclusive, result.State);
        Assert.Empty(result.Findings);
        Assert.Equal([AppCompare.NotObserved, AppCompare.NotObserved, AppCompare.Held, AppCompare.Held], result.Attempts[0].Assertions.Select(c => c.Result));
        Assert.Equal([AppReason.MissingAssertion], Codes(result));
        Assert.False(result.Repair.Eligible);
        // A reply that came, without the field that is expected in it, is something seen: that fails.
        var bare = Only(Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1", (Code, "null"))]));
        Assert.Equal((AppFact.Failed, Code), (bare.State, bare.Fact.Assertion));
    }

    [Fact]
    public void A_bug_is_seen_on_the_starting_commit_only_by_a_whole_go_that_saw_something_differ()
    {
        var holds = Seen(BugFix, Candidate(), "go-1");

        var fallen = Only(Judge(BugFix, Candidate(), [holds], [Fallen(BugFix, Starting(), "base-1"), Fallen(BugFix, Starting(), "base-2")]));

        Assert.Equal(AppFact.Inconclusive, fallen.State);
        Assert.Contains(AppReason.BugNotSeen, Codes(fallen));
        Assert.Equal((AppFact.Inconclusive, 0), (fallen.Baseline!.State, fallen.Baseline.Failing.Count));
        Assert.True(Decide(Judge(BugFix, Candidate(), [holds], [Fallen(BugFix, Starting(), "base-1")])).Withholds(Withholding.Verified));
        // Seen to the end, with a status and a count that are not the ones expected: that is the bug.
        Assert.Equal(AppFact.Passed, Only(Judge(BugFix, Candidate(), [holds], [Seen(BugFix, Starting(), "base-1", Accepted)])).State);
    }

    // ---- the starting commit is the one the result was made from ----

    [Fact]
    public void What_some_other_commit_showed_says_nothing_of_the_one_the_result_was_made_from()
    {
        var holds = Seen(BugFix, Candidate(), "go-1");
        AppTarget[] others =
        [
            new(Run, "baseline", "b1", CheckPurpose.Baseline, Hex('e'), Hex('4'), Hex('e'), null, null),   // another commit than the result's base
            Starting() with { Purpose = CheckPurpose.Diagnostic },                                         // not asked about as the starting commit
            Starting() with { RunId = "run2" },                                                            // another run's
        ];
        foreach (var other in others)
        {
            Assert.Null(other.Problem);
            // The failure a bug fix needs, seen twice and whole: of something that is not this result's starting commit.
            var result = Only(Asked(BugFix, Candidate(), [holds], other, [Seen(BugFix, other, "base-1", Accepted), Seen(BugFix, other, "base-2", Accepted)]));
            Assert.Equal((AppFact.Pending, AppRepairCode.Baseline), (result.State, result.Repair.Code));
            Assert.Contains(AppReason.BaselineMissing, Codes(result));
            Assert.Null(result.Baseline);
            Assert.Contains("is not the commit the result was made from", result.Explanation);

            // Nor does holding there show that a refactor's failure is new.
            AppEvidence[] fails = [Seen(Refactor, Candidate(), "go-1", (Count, "2")), Seen(Refactor, Candidate(), "go-2", (Count, "2"))];
            var refactored = Only(Asked(Refactor, Candidate(), fails, other, [Seen(Refactor, other, "base-1")]));
            Assert.Equal((AppFact.Failed, false, AppRepairCode.Baseline), (refactored.State, refactored.Repair.Eligible, refactored.Repair.Code));
        }
        // The commit the result names as its base, asked about as the starting commit of this run: that is the one.
        Assert.Equal(Candidate().Base, Starting().Commit);
        Assert.Equal(AppFact.Passed, Only(Asked(BugFix, Candidate(), [holds], Starting(), [Seen(BugFix, Starting(), "base-1", Accepted)])).State);
    }

    // ---- a pass beside a go that met something else ----

    [Fact]
    public void A_pass_beside_a_go_another_build_answered_or_one_not_put_away_waits_for_a_later_whole_go()
    {
        var target = Candidate().Hosting(Feature, "go-1", "go-2");
        var older = new AppObserved(Sha("an older process"), Built(Starts, "go-0"));
        static AppJudgment Both(AppTarget target, AppEvidence a, AppEvidence b) => Judge(Feature, target, [a, b]);

        // Another build answered first, and a later go by the host was whole: that one stands.
        var then = Only(Both(target, Seen(Feature, target, "go-1") with { Observed = older }, Seen(Feature, target, "go-2")));
        Assert.Equal((AppFact.Passed, AppEvidenceQuality.Complete), (then.State, then.Quality));

        // A pass, and then another build answered: something is wrong on this machine since, and no later whole go says otherwise.
        var (pass, stale) = (Seen(Feature, target, "go-1"), Seen(Feature, target, "go-2") with { Observed = older });
        var since = Both(target, pass, stale);
        Assert.Equal((AppFact.Inconclusive, AppEvidenceQuality.Unreliable), (Only(since).State, Only(since).Quality));
        Assert.Equal([AppReason.KnownWrongBuild, AppReason.Unsuperseded], Codes(Only(since)));
        Assert.Equal((false, AppRepairCode.WrongBuild, true), (Only(since).Repair.Eligible, Only(since).Repair.Code, Only(since).Repair.Retry));
        Assert.Contains("no later go by the host", Only(since).Explanation);
        Assert.True(Decide(since).Withholds(Withholding.Verified));
        // Later is the host's count of its goes, never the order anything was delivered in.
        Assert.Equal(Said(since), Said(Both(target, stale, pass)));
        Assert.Equal(Said(Both(target, Seen(Feature, target, "go-1") with { Observed = older }, Seen(Feature, target, "go-2"))), Said(Both(target, Seen(Feature, target, "go-2"), Seen(Feature, target, "go-1") with { Observed = older })));

        // The same for a go that left something running, by the driver's word or by the host's.
        var left = Only(Both(target, pass, Seen(Feature, target, "go-2") with { Cleanup = AppCleanup.Failed }));
        Assert.Equal((AppFact.Inconclusive, AppReason.FailedCleanup, AppReason.Unsuperseded), (left.State, Codes(left)[0], Codes(left)[1]));
        var hostLeft = target with { Goes = [target.Goes![0], target.Goes[1].Changed(v => v with { Cleanup = AppCleanup.Uncertain })] };
        Assert.Equal(AppFact.Inconclusive, Only(Both(hostLeft, pass, Seen(Feature, target, "go-2"))).State);
        Assert.Equal(AppFact.Passed, Only(Both(target, Seen(Feature, target, "go-1") with { Cleanup = AppCleanup.Failed }, Seen(Feature, target, "go-2"))).State);

        // What comes after has to be a whole go itself: one cut short settles nothing, and one that went to its end does.
        var three = target.Hosting(Feature, "go-3");
        AppJudgment Third(AppEvidence third) => Judge(Feature, three, [pass, stale, third]);
        Assert.Equal(AppFact.Inconclusive, Only(Third(Seen(Feature, three, "go-3") with { Completion = AppCompletion.Incomplete })).State);
        Assert.Equal(AppFact.Inconclusive, Only(Third(Seen(Feature, three, "go-3") with { Cleanup = AppCleanup.Uncertain })).State);
        Assert.Equal(AppFact.Passed, Only(Third(Seen(Feature, three, "go-3"))).State);
        // (A whole go that fails where the first one held is two goes that differ, which is for a person: still no pass.)
        Assert.Contains(AppReason.Contradictory, Codes(Only(Third(Seen(Feature, three, "go-3", (Count, "2"))))));
    }

    // ---- what an application answered is data ----

    [Fact]
    public void What_an_application_answered_is_shown_bounded_and_can_not_act_on_whoever_reads_it()
    {
        // As long as a delivery may bring a text without saying it is cut: evidence with a longer one is no evidence, however it was made.
        var huge = Canonical.Text(JsonValue.Create(new string('x', 3_000) + "one"));
        var other = Canonical.Text(JsonValue.Create(new string('x', 3_000) + "two"));
        var turned = Canonical.Text(JsonValue.Create("ab\u202Edc\u2066"));

        var judgment = Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1", (Code, huge), (Count, turned)), Seen(Feature, Candidate(), "go-2", (Code, other), (Count, turned))]);
        var result = Only(judgment);

        Assert.Equal(AppFact.Failed, result.State);
        var (code, count) = (result.Findings.Single(f => f.Name == Code), result.Findings.Single(f => f.Name == Count));
        // Cut, with how long it was and a digest of all of it: two long answers that begin alike are still two.
        Assert.True(code.Actual!.Length < 1_000, code.Actual.Length.ToString());
        Assert.Contains("3005 characters", code.Actual);
        Assert.Equal(2, code.Actual.Split("sha256:").Length - 1);
        Assert.Equal(2, code.Seen);
        // Nothing that turns the direction of reading, or acts on a terminal, is left to act.
        Assert.Contains("\\u202E", count.Actual);
        var everything = string.Join("\n", result.Explanation, result.Summary, result.Fact.ToString(), string.Join("\n", result.Reasons.Select(r => r.Why)), string.Join("\n", Decide(judgment).Notes),
            string.Join("\n", result.Attempts.SelectMany(a => a.Assertions).Select(c => c.Actual + c.Expected)));
        Assert.DoesNotContain('\u202E', everything);
        Assert.DoesNotContain('\u2066', everything);
        Assert.True(everything.Length < 30_000, everything.Length.ToString());

        // Many goes that each saw something else long: what is said of them stays bounded.
        var many = Only(Judge(Feature, Candidate(), Enumerable.Range(1, 40).Select(i => Seen(Feature, Candidate(), $"go-{i:00}", (Code, Canonical.Text(JsonValue.Create(new string('y', 3_000) + i)))))));
        Assert.True(many.Explanation.Length <= 8_100, many.Explanation.Length.ToString());
        Assert.True(many.Findings.Single().Actual!.Length < 2_000);
        Assert.Equal(40, many.Findings.Single().Seen);

        // Why something can't be read is somebody else's text as well.
        var unreadable = Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate(), [new AppObservation(null, FactProblem.Invalid, new string('z', 50_000) + "\u202E", Scenario, "go-1")])));
        Assert.True(Assert.Single(unreadable.Rejected).Why.Length < 1_500);
        Assert.True(unreadable.Explanation.Length <= 8_100);
    }

    // ---- only what the run approved ----

    [Fact]
    public void Only_a_scenario_that_is_exactly_one_the_run_approved_is_judged_whatever_the_caller_holds()
    {
        var target = Candidate().Hosting(Feature, "go-1");
        var seen = Seen(Feature, target, "go-1");
        AppScenarioResult With(IReadOnlyList<AppHeld>? approved) =>
            Only(AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(Feature)], target, [Delivered(seen)], Approved: approved)));
        var exact = Assert.Single(Approving(Feature));

        Assert.Equal(AppFact.Passed, With([exact]).State);
        (IReadOnlyList<AppHeld>? Approved, string Says)[] not =
        [
            (null, "The run doesn't say which scenarios it approved"),
            ([], "is not a scenario the run approved"),
            ([exact with { Id = "booking.other" }], "is not a scenario the run approved"),
            ([exact with { Version = 2 }], "The run approved version 2"),
            ([exact with { Digest = Sha("another content under the same name and number") }], "other content"),
            ([exact with { Required = false }], "other content"),
            ([exact with { Voided = true }], "no longer counts"),
            ([exact, exact with { Version = 2 }], "more than once"),
        ];
        foreach (var (approved, says) in not)
        {
            var result = With(approved);
            Assert.Equal((AppFact.Inconclusive, AppReason.NotApproved), (result.State, Assert.Single(Codes(result))));
            Assert.Empty(result.Attempts);
            Assert.Contains(says, result.Explanation);
            Assert.Equal((false, false), (result.Repair.Eligible, result.Repair.Retry));
        }
        // What the run holds the result to is the run's word: a caller's copy that says optional doesn't make a required scenario optional.
        var optional = Pinned(s => { s["intent"] = AppIntent.Feature; s["required"] = false; });
        var loosened = Only(AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(optional)], target, [], Approved: [exact])));
        Assert.Equal((AppFact.Inconclusive, true), (loosened.State, loosened.Required));
    }

    [Fact]
    public void What_the_run_approved_is_read_from_its_references_with_what_no_longer_counts()
    {
        var mine = ScenarioRef.Of(Feature.Spec).Ref!;
        mine.Identity = Feature.Identity;
        var theirs = ScenarioRef.Of(Pinned(s => s["id"] = "booking.second").Spec).Ref!;
        theirs.By = "worker:w-gone";
        var run = new EngineeringRun { References = new RunReferences { Scenarios = [mine, theirs] } };

        var approved = AppHeld.Of(run);

        // What each was approved to run with is the run's own word, and one kept without it has none.
        Assert.Equal([new AppHeld(Scenario, 1, Feature.Spec.Digest, true, false, Feature.Identity), new AppHeld("booking.second", 1, theirs.Digest, true, true, null)], approved);
        Assert.Empty(AppHeld.Of(new EngineeringRun()));
    }

    // ---- smaller things ----

    [Fact]
    public void What_a_delivery_that_is_not_gone_by_saw_differ_is_shown_and_is_nothing_a_repair_is_given_for()
    {
        AppEvidence Padded(string go)
        {
            var e = Seen(Feature, Candidate(), go, (Count, "2"));
            return e with { Assertions = [.. e.Assertions, new AppAssertion("unchanged", "json.extra", e.Assertions.Count + 1, AssertionOutcome.Held, "1", "1")] };
        }

        var judgment = Judge(Feature, Candidate(), [Padded("go-1"), Padded("go-2")]);
        var result = Only(judgment);

        // Still refused: a pass can't be had from a driver that reports things of its own.
        Assert.Equal(AppFact.Inconclusive, result.State);
        Assert.All(result.Rejected, r => Assert.Equal(AppReason.UnexpectedAssertion, r.Code));
        Assert.Empty(result.Attempts);
        // And what it saw of the things that are expected was compared here all the same, so that nobody has to guess what is behind it.
        var finding = Assert.Single(result.Findings);
        Assert.Equal((Count, AppFindingKind.Unconfirmed, "1", "2"), (finding.Name, finding.Kind, finding.Expected, finding.Actual));
        Assert.Equal((false, null, null), (result.Repair.Eligible, result.Fact.Assertion, result.Key));
        Assert.Empty(result.Repair.Assertions);
        Assert.Contains("unchanged/json.count", result.Explanation);
        Assert.Contains("in a delivery that is not gone by", result.Explanation);
        Assert.NotEqual(NextAction.Repair, Decide(judgment).Next);
        // Beside one whole go that saw the same, the failure is that go's, seen once.
        var beside = Only(Judge(Feature, Candidate(), [Padded("go-1"), Seen(Feature, Candidate(), "go-2", (Count, "2"))]));
        Assert.Equal((AppFindingKind.New, 1, false), (Assert.Single(beside.Findings).Kind, beside.Findings[0].Seen, beside.Repair.Eligible));
    }

    [Fact]
    public void What_is_said_is_the_same_whatever_culture_the_machine_is_set_to()
    {
        var held = Pinned(s => { s["intent"] = AppIntent.Feature; s["id"] = "held.booking.overlap"; });
        string Everything()
        {
            var open = Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1", (Count, "2")), Seen(Feature, Candidate(), "go-2", (Count, "2"))]);
            var kept = Judge(held, Candidate(), [Seen(held, Candidate(), "go-1", (Count, "2")), Seen(held, Candidate(), "go-2", (Count, "2"))]);
            var passed = Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1")]);
            return string.Join("\n", Said(open), Said(passed), kept.Explain(AppActorRole.Writer), Only(kept).Redacted.ToString(), string.Join("|", Only(open).KeyParts));
        }
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var invariant = Everything();
            foreach (var name in new[] { "ar-SA", "fa-IR", "th-TH", "de-DE", "tr-TR" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(name);
                Assert.Equal(invariant, Everything());
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
}
