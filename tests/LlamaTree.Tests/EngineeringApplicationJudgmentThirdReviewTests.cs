using System.Reflection;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What the third review of judging application evidence found (third review of A7 of LT-244-P56-01): when an
/// application "does not run", what a crashing candidate comes to with and without a starting commit, what the
/// kind of work owes there, what is no longer seen, a driver that can't say what was not there, one bad delivery,
/// who makes a host's go, one machine under both commits, and a key that stays the same.
/// </summary>
public class EngineeringApplicationJudgmentThirdReviewTests
{
    private static readonly AppPinned Feature = Pinned(AppIntent.Feature), BugFix = Pinned(AppIntent.BugFix), Refactor = Pinned(AppIntent.Refactor);

    /// <summary>Asked with exactly the goes the test lists, each at the place in the host's count the test gives it.</summary>
    private static AppJudgment Asked(AppPinned pinned, AppTarget target, IEnumerable<AppEvidence> seen, AppTarget? starting = null, IEnumerable<AppEvidence>? before = null, bool fresh = false) =>
        Ask(new AppJudgeRequest(true, [new AppAsked(pinned, fresh)], target with { Goes = target.Goes ?? [] }, [.. seen.Select(Delivered)],
            starting == null ? null : starting with { Goes = starting.Goes ?? [] }, starting == null ? null : [.. (before ?? []).Select(Delivered)]));

    private static (bool Eligible, string Code, bool Retry) Repair(AppScenarioResult result) => (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry);

    private static IEnumerable<(string Name, string Kind, int Seen)> Found(AppScenarioResult result) => result.Findings.Select(f => (f.Name, f.Kind, f.Seen));

    // ---- J-1: when an application "does not run" ----

    [Fact]
    public void An_application_does_not_run_only_by_its_last_goes_with_the_starting_commit_seen_to_run_since()
    {
        var down = Candidate().Troubled(Feature, "go-1", AppHostTrouble.NotReady, 1).Troubled(Feature, "go-2", AppHostTrouble.NotReady, 2);

        // The starting commit ran only before any of them: nothing shows the machine working since, so this is no finding, and what settles it is a go at the starting commit.
        var earlier = Starting().Go(Feature, "base-1", 0);
        var early = Only(Asked(Feature, down, [], earlier, [Seen(Feature, earlier, "base-1")]));
        Assert.True(early.State == AppFact.Inconclusive, early.Explanation);
        Assert.Equal((false, AppRepairCode.Baseline, false), Repair(early));
        Assert.Empty(early.Findings);
        Assert.Null(early.Key);
        Assert.Contains("on the commit the run started from", early.Repair.Why);

        // It ran after the first of them: the machine worked then, the application didn't. A finding.
        foreach (var place in new long[] { 2, 3 })
        {
            var target = place == 2 ? Candidate().Troubled(Feature, "go-1", AppHostTrouble.NotReady, 1).Troubled(Feature, "go-2", AppHostTrouble.NotReady, 3) : down;
            var since = Starting().Go(Feature, "base-1", place);
            var result = Only(Asked(Feature, target, [], since, [Seen(Feature, since, "base-1")]));
            Assert.True(result.State == AppFact.Failed, result.Explanation);
            Assert.Equal((true, AppRepairCode.Eligible, false), Repair(result));
            Assert.Equal([("application/notReady", AppFindingKind.New, 2)], Found(result));
        }

        // Not ready in the first go and in the sixth, with four goes between in which the driver had nothing to run with: the last goes are not the same trouble twice.
        var apart = Candidate().Troubled(Feature, "go-1", AppHostTrouble.NotReady, 1).Hosting(Feature, "go-2", "go-3", "go-4", "go-5").Troubled(Feature, "go-6", AppHostTrouble.NotReady);
        var after = Starting().Go(Feature, "base-1", 7);
        var flaky = Only(Asked(Feature, apart, new[] { "go-2", "go-3", "go-4", "go-5" }.Select(go => Seen(Feature, apart, go) with { Completion = AppCompletion.Unavailable }), after, [Seen(Feature, after, "base-1")]));
        Assert.True(flaky.State == AppFact.Inconclusive, flaky.Explanation);
        Assert.DoesNotContain(AppReason.DoesNotRun, Codes(flaky));
        Assert.Empty(flaky.Findings);
        Assert.False(flaky.Repair.Eligible);

        // A go at the result that went to the scenario's end, and failed something there, shows the application running: that failure is what there is.
        var ran = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1).Troubled(Feature, "go-2", AppHostTrouble.Ended, 2).Go(Feature, "go-3", 3);
        var since4 = Starting().Go(Feature, "base-1", 4);
        var runs = Only(Asked(Feature, ran, [Seen(Feature, ran, "go-3", (Count, "2"))], since4, [Seen(Feature, since4, "base-1")]));
        Assert.Equal(AppFact.Failed, runs.State);
        Assert.Equal([(Count, AppFindingKind.New, 1)], Found(runs));
        Assert.DoesNotContain(AppReason.DoesNotRun, Codes(runs));
        Assert.Equal((false, AppRepairCode.Repeat, true), Repair(runs));

        // The last goes, one after the other in the host's count: an earlier go that went wrong another way doesn't break them, a later one does.
        var trailing = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1).Troubled(Feature, "go-2", AppHostTrouble.NotReady, 2).Troubled(Feature, "go-3", AppHostTrouble.Ended, 3).Troubled(Feature, "go-4", AppHostTrouble.Ended, 4);
        var since5 = Starting().Go(Feature, "base-1", 5);
        Assert.Equal([("application/ended", AppFindingKind.New, 2)], Found(Only(Asked(Feature, trailing, [], since5, [Seen(Feature, since5, "base-1")]))));
        var broken = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1).Troubled(Feature, "go-2", AppHostTrouble.Ended, 2).Troubled(Feature, "go-3", AppHostTrouble.NotReady, 3);
        var notSame = Only(Asked(Feature, broken, [], since4, [Seen(Feature, since4, "base-1")]));
        Assert.True(notSame.State == AppFact.Inconclusive, notSame.Explanation);
        Assert.Empty(notSame.Findings);
        Assert.Equal((false, AppRepairCode.Infrastructure, true), Repair(notSame));
    }

    // ---- J-2: a crashing candidate neither passes nor is run again for ever ----

    [Fact]
    public void A_pass_beside_goes_in_which_the_application_went_down_is_for_a_person_whatever_the_kind_of_work()
    {
        // Five goes in which the application ended under its driver, and one that held: a feature, with no starting commit asked about.
        var target = Candidate();
        for (var i = 1; i <= 5; i++) target = target.Troubled(Feature, "go-" + i, AppHostTrouble.Ended, i);
        target = target.Go(Feature, "go-6", 6);
        foreach (var starting in new[] { null, Starting().Go(Feature, "base-1", 7) })
        {
            var result = Only(Asked(Feature, target, [Seen(Feature, target, "go-6")], starting, starting == null ? null : [Seen(Feature, starting, "base-1")]));
            Assert.True(result.State == AppFact.Inconclusive, result.Explanation);
            Assert.Contains(AppReason.Contradictory, Codes(result));
            Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(result));
        }
        // Once is enough to not agree with a pass.
        var once = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1).Go(Feature, "go-2", 2);
        Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(Only(Asked(Feature, once, [Seen(Feature, once, "go-2")]))));
        // Not a go that never became ready and delivered nothing: the application was never there to be seen in it, and the whole go after it stands.
        var never = Candidate().Troubled(Feature, "go-1", AppHostTrouble.NotReady, 1).Go(Feature, "go-2", 2);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, never, [Seen(Feature, never, "go-2")])).State);
        // A go that didn't go whole in some other way says nothing of the application: the pass stands.
        var other = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Other, 1).Go(Feature, "go-2", 2);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, other, [Seen(Feature, other, "go-2")])).State);
    }

    [Fact]
    public void An_application_that_never_runs_is_asked_of_the_starting_commit_and_then_of_a_person_never_run_again_for_ever()
    {
        var down = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1).Troubled(Feature, "go-2", AppHostTrouble.Ended, 2).Troubled(Feature, "go-3", AppHostTrouble.Ended, 3);

        // No starting commit was asked about: whether it ran before is what is needed, and running the result again is not.
        var unasked = Only(Asked(Feature, down, []));
        Assert.True(unasked.State == AppFact.Inconclusive, unasked.Explanation);
        Assert.Equal((false, AppRepairCode.Baseline, false), Repair(unasked));
        Assert.Contains("on the commit the run started from", unasked.Repair.Why);

        // The starting commit ran once, before, and ended once: it shows it both ways, and that is a person's, not one more go's.
        var mixed = Starting().Go(Feature, "base-1", 0).Troubled(Feature, "base-2", AppHostTrouble.Ended, 4);
        Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(Only(Asked(Feature, down, [], mixed, [Seen(Feature, mixed, "base-1")]))));
        // It ended once there and never ran: the same.
        var once = Starting().Troubled(Feature, "base-1", AppHostTrouble.Ended, 4);
        Assert.Equal((false, AppRepairCode.Baseline, false), Repair(Only(Asked(Feature, down, [], once, []))));

        // Trouble that is never twice the same, or is none of the application's: run again while that may help, and after four goes with none whole it is for a person.
        Assert.Equal(4, AppJudge.Patience);
        var since = Starting().Go(Feature, "base-1", 9);
        AppEvidence[] held = [Seen(Feature, since, "base-1")];
        var varied = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1).Troubled(Feature, "go-2", AppHostTrouble.NotReady, 2).Troubled(Feature, "go-3", AppHostTrouble.Ended, 3);
        Assert.Equal((false, AppRepairCode.Infrastructure, true), Repair(Only(Asked(Feature, varied, [], since, held))));
        var fourth = Only(Asked(Feature, varied.Troubled(Feature, "go-4", AppHostTrouble.Other, 4), [], since, held));
        Assert.True(fourth.State == AppFact.Inconclusive, fourth.Explanation);
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(fourth));
        Assert.Contains(AppReason.NeverWhole, Codes(fourth));
        Assert.Contains("4 goes", fourth.Explanation);
        var others = Candidate();
        for (var i = 1; i <= 9; i++) others = others.Troubled(Feature, "go-" + i, AppHostTrouble.Other, i);
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(Only(Asked(Feature, others, [], since, held))));
        // Goes that were started and delivered nothing are goes that didn't go whole.
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(Only(Asked(Feature, Candidate().Hosting(Feature, "go-1", "go-2", "go-3", "go-4"), []))));
        // One whole go among them, and it is not that.
        var whole = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Other, 1).Troubled(Feature, "go-2", AppHostTrouble.Other, 2).Troubled(Feature, "go-3", AppHostTrouble.Other, 3).Go(Feature, "go-4", 4);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, whole, [Seen(Feature, whole, "go-4")])).State);
        // The same of the starting commit: four goes there and none whole, and what is waited for never comes.
        var passed = Candidate().Go(Refactor, "go-1", 1);
        var never = Starting();
        for (var i = 1; i <= 4; i++) never = never.Troubled(Refactor, "base-" + i, AppHostTrouble.Other, 1 + i);
        var waiting = Only(Asked(Refactor, passed, [Seen(Refactor, passed, "go-1")], never, []));
        Assert.NotEqual(AppFact.Passed, waiting.State);
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(waiting));
    }

    // ---- an application that ended while its driver ran: the driver can end it itself ----

    [Fact]
    public void An_application_that_ended_while_its_driver_ran_is_never_by_that_a_failure_of_the_change()
    {
        const string under = AppHostTrouble.EndedUnderDriver;
        Assert.DoesNotContain(under, AppHostTrouble.All);
        // The starting commit ran after the goes that went wrong: with any word that counts, this is the change's failure.
        var before = Starting().Go(Feature, "base-1", 9);
        AppEvidence[] held = [Seen(Feature, before, "base-1")];
        static AppTarget Goes(AppPinned pinned, int goes, string trouble) => Enumerable.Range(1, goes).Aggregate(Candidate(), (t, i) => t.Troubled(pinned, "go-" + i, trouble, i));
        var ended = Only(Asked(Feature, Goes(Feature, 2, AppHostTrouble.Ended), [], before, held));
        Assert.Equal((AppFact.Failed, true), (ended.State, ended.Repair.Eligible));
        Assert.Contains("the application ended with no driver running", ended.Explanation);

        // Under the driver it is nothing against the change, in go after go: no finding, no key, and it is run again.
        foreach (var goes in new[] { 1, 2, 3 })
        {
            var twice = Only(Asked(Feature, Goes(Feature, goes, under), [], before, held));
            Assert.True(twice.State == AppFact.Inconclusive, $"{goes}: {twice.State}");
            Assert.Empty(twice.Findings);
            Assert.DoesNotContain(AppReason.DoesNotRun, Codes(twice));
            Assert.Equal((false, AppRepairCode.Infrastructure, true, null), (twice.Repair.Eligible, twice.Repair.Code, twice.Repair.Retry, twice.Key));
            Assert.Contains("ended while its driver was running", twice.Explanation);
        }
        // Nor beside an end with no driver running: two words are not one thing seen twice.
        var two = Only(Asked(Feature, Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1).Troubled(Feature, "go-2", under, 2), [], before, held));
        Assert.Equal((AppFact.Inconclusive, false), (two.State, two.Repair.Eligible));
        Assert.Empty(two.Findings);
        // And a bug fix owes nothing by it where the starting commit shows the same.
        var same = Enumerable.Range(1, 2).Aggregate(Starting(), (t, i) => t.Troubled(BugFix, "base-" + i, under, i));
        var owed = Only(Asked(BugFix, Enumerable.Range(1, 2).Aggregate(Candidate(), (t, i) => t.Troubled(BugFix, "go-" + i, under, i + 2)), [], same, []));
        Assert.Equal((AppFact.Inconclusive, false), (owed.State, owed.Repair.Eligible));
        Assert.Empty(owed.Findings);

        // A go that held beside one in which the application ended under its driver: two things that don't agree, for a person, and no pass.
        foreach (var first in new[] { true, false })
        {
            var mixed = first ? Candidate().Go(Feature, "go-1", 1).Troubled(Feature, "go-2", under, 2) : Candidate().Troubled(Feature, "go-2", under, 1).Go(Feature, "go-1", 2);
            var beside = Only(Asked(Feature, mixed, [Seen(Feature, mixed, "go-1")], before, held));
            Assert.True(beside.State == AppFact.Inconclusive, $"{first}: {beside.State}");
            Assert.Contains(AppReason.Contradictory, Codes(beside));
            Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(beside));
        }

        // After four goes with none whole it is a person's, with what was seen each time said for itself.
        var four = Only(Asked(Feature, Goes(Feature, AppJudge.Patience, under), [], before, held));
        Assert.Equal(AppFact.Inconclusive, four.State);
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(four));
        Assert.Contains(AppReason.EndedUnderDriver, Codes(four));
        Assert.DoesNotContain(AppReason.NeverWhole, Codes(four));
        Assert.Empty(four.Findings);
        Assert.Contains("ended each time while its driver was running", four.Explanation);
        // Four goes that went wrong in other ways too are only four goes with none whole.
        var other = Only(Asked(Feature, Goes(Feature, 3, under).Troubled(Feature, "go-4", AppHostTrouble.Other, 4), [], before, held));
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(other));
        Assert.Contains(AppReason.NeverWhole, Codes(other));
        Assert.DoesNotContain(AppReason.EndedUnderDriver, Codes(other));
    }

    // ---- J-3: what the kind of work owes where the application didn't run before either ----

    [Fact]
    public void An_application_that_did_not_run_before_either_is_owed_by_a_bug_fix_and_by_a_feature_only_for_a_scenario_of_its_own()
    {
        AppScenarioResult Both(AppPinned pinned, bool fresh = false)
        {
            var before = Starting().Troubled(pinned, "base-1", AppHostTrouble.Ended, 1).Troubled(pinned, "base-2", AppHostTrouble.Ended, 2);
            var target = Candidate().Troubled(pinned, "go-1", AppHostTrouble.Ended, 3).Troubled(pinned, "go-2", AppHostTrouble.Ended, 4);
            return Only(Asked(pinned, target, [], before, [], fresh));
        }

        // A bug fix: the application going down is the bug, and it still does. The change owes it, as it owes an assertion that failed before and fails still.
        var bug = Both(BugFix);
        Assert.True(bug.State == AppFact.Failed, bug.Explanation);
        Assert.Equal((true, AppRepairCode.Eligible, false), Repair(bug));
        Assert.Equal([("application/ended", AppFindingKind.Existing, 2)], Found(bug));
        Assert.Equal("application/ended", bug.Fact.Assertion);

        // A refactor: nothing new came with it.
        var refactor = Both(Refactor);
        Assert.Equal((AppFact.Inconclusive, AppReason.PreexistingFailure), (refactor.State, Assert.Single(Codes(refactor))));
        Assert.Equal((false, AppRepairCode.ExistingDefect, false), Repair(refactor));

        // A feature: the same, unless the scenario was written for this change, which then has to make it run.
        var feature = Both(Feature);
        Assert.Equal((AppFact.Inconclusive, AppReason.PreexistingFailure), (feature.State, Assert.Single(Codes(feature))));
        Assert.Equal((false, AppRepairCode.ExistingDefect, false), Repair(feature));
        var own = Both(Feature, fresh: true);
        Assert.True(own.State == AppFact.Failed, own.Explanation);
        Assert.Equal((true, AppRepairCode.Eligible, false), Repair(own));
    }

    // ---- J-4: what is no longer seen ----

    private static readonly AppPinned Capturing = Pinned(o => { o["intent"] = AppIntent.Feature; o["steps"]![0]!["capture"] = new JsonObject { ["id"] = "id" }; });
    private const string Kept = "contained/capture.id";

    [Fact]
    public void What_the_starting_commit_showed_and_the_result_no_longer_shows_in_go_after_go_is_a_failure()
    {
        var before = Starting().Go(Capturing, "base-1", 1);
        static AppEvidence Had(AppTarget at, string go) => Seen(Capturing, at, go, (Kept, "\"b-1\"")).With(Kept, a => a with { Outcome = AssertionOutcome.Held });
        AppEvidence[] held = [Had(before, "base-1")];
        Assert.Equal(AppFact.Passed, Only(Asked(Capturing, Candidate().Go(Capturing, "go-1", 2), [Had(Candidate(), "go-1")])).State);
        var target = Candidate().Go(Capturing, "go-1", 2).Go(Capturing, "go-2", 3).Go(Capturing, "go-3", 4).Go(Capturing, "go-4", 5);

        // The field a step keeps is gone from the reply: null, or said not to be there.
        foreach (var absent in new[] { false, true })
        {
            AppEvidence Gone(string go) => Seen(Capturing, target, go, (Kept, "null")).With(Kept, a => a with { Outcome = AssertionOutcome.Failed, Absent = absent });
            var twice = Only(Asked(Capturing, target with { Goes = [.. target.Goes!.Take(2)] }, [Gone("go-1"), Gone("go-2")], before, held));
            Assert.True(twice.State == AppFact.Failed, twice.Explanation);
            Assert.Equal([(Kept, AppFindingKind.New, 2)], Found(twice));
            Assert.Equal((true, AppRepairCode.Eligible, false), Repair(twice));
            // A reply that came and lacks what the step keeps of it is the failure it is, whatever the starting commit showed: it needs no "no longer seen".
            Assert.Equal(Kept, twice.Fact.Assertion);
            Assert.NotNull(twice.Key);
            // Seen once, it is seen again like any failure.
            var once = Only(Asked(Capturing, target with { Goes = [.. target.Goes!.Take(1)] }, [Gone("go-1")], before, held));
            Assert.Equal((AppFact.Failed, AppRepairCode.Repeat, true), (once.State, once.Repair.Code, once.Repair.Retry));
            // And with no starting commit asked about: a failure of a feature's scenario all the same.
            var two = Only(Asked(Capturing, target with { Goes = [.. target.Goes!.Take(2)] }, [Gone("go-1"), Gone("go-2")]));
            Assert.Equal((AppFact.Failed, true), (two.State, two.Repair.Eligible));
            // It was seen on the result and then no longer: goes that don't agree.
            var first = Only(Asked(Capturing, target with { Goes = [.. target.Goes!.Take(3)] }, [Had(target, "go-1"), Gone("go-2"), Gone("go-3")], before, held));
            Assert.Equal(AppFact.Inconclusive, first.State);
            Assert.Contains(AppReason.Contradictory, Codes(first));
        }

        // A step that got no reply in go after go, where it was answered before the change.
        var base2 = Starting().Go(Feature, "base-1", 1);
        var goes = Candidate().Go(Feature, "go-1", 2).Go(Feature, "go-2", 3);
        AppEvidence Silent(string go) => Seen(Feature, goes, go, (Status, "null"), (Code, "null")).With(Status, a => a with { Outcome = AssertionOutcome.Failed }).With(Code, a => a with { Outcome = AssertionOutcome.Failed });
        var silent = Only(Asked(Feature, goes, [Silent("go-1"), Silent("go-2")], base2, [Seen(Feature, base2, "base-1")]));
        Assert.True(silent.State == AppFact.Failed, silent.Explanation);
        Assert.Equal([(Status, AppFindingKind.New, 2), (Code, AppFindingKind.New, 2)], Found(silent));
        Assert.True(silent.Repair.Eligible);

        // A page whose count is written as no count is.
        var page = Pinned(AppSpecs.Page());
        (string, string)[] all = [("book/visible.1", "1"), ("again/visible.1", "1"), ("again/visible.2", "1"), ("again/absent.1", "0"), ("look/visible.1", "1")];
        var pageBase = Starting().Go(page, "base-1", 1);
        var pageGoes = Candidate().Go(page, "go-1", 2).Go(page, "go-2", 3);
        static AppEvidence Honest(AppEvidence e) => e with { Assertions = [.. e.Assertions.Select(a => a with { Outcome = AssertionOutcome.Held })] };
        AppEvidence Odd(string go) => Honest(Seen(page, pageGoes, go, [.. all.Select(a => a.Item1 == "look/visible.1" ? (a.Item1, "\"1\"") : a)]));
        var odd = Only(Asked(page, pageGoes, [Odd("go-1"), Odd("go-2")], pageBase, [Honest(Seen(page, pageBase, "base-1", all))]));
        Assert.True(odd.State == AppFact.Failed, odd.Explanation);
        Assert.Equal([("look/visible.1", AppFindingKind.New, 2)], Found(odd));
    }

    [Fact]
    public void A_text_longer_than_evidence_keeps_is_compared_by_its_beginning_its_length_and_its_digest()
    {
        var whole = new string('x', 5000);
        static string Json(string text) => JsonValue.Create(text)!.ToJsonString();
        static AppCut Of(string text) => new(text.Length, "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))));
        var (kept, cut) = (Json(whole[..3998]), Of(whole));
        string At(string id, string expected, string? actual = null, AppCut? of = null, string driver = AppDriverName.Http) => AppJudge.Compare(driver, id, expected, actual ?? kept, says: true, cut: of ?? cut);

        // A text expected exactly holds exactly when it is as long as the whole was and has its digest.
        Assert.Equal(AppCompare.Held, At("json.code", Json(whole)));
        Assert.Equal(AppCompare.Held, At("json.code", new JsonObject { ["equals"] = whole }.ToJsonString()));
        Assert.Equal(AppCompare.Held, At("value.BookingResult", Json(whole), driver: AppDriverName.Desktop));
        Assert.Equal(AppCompare.Held, AppJudge.Compare(AppDriverName.Http, "json.code", """{"captured":"note"}""", kept, new Dictionary<string, string> { ["note"] = Json(whole) }, says: true, cut: cut));
        // As long and another text; another length; the beginning that was kept is not how it begins; and only the beginning, which is not the text.
        Assert.Equal(AppCompare.Failed, At("json.code", Json(whole[..4999] + "y")));
        Assert.Equal(AppCompare.Failed, At("json.code", Json(whole + "x")));
        Assert.Equal(AppCompare.Failed, At("json.code", Json(whole), Json(new string('y', 3998))));
        Assert.Equal(AppCompare.Failed, At("json.code", Json(whole[..3998])));
        Assert.Equal(AppCompare.Failed, At("json.code", Json(whole), of: cut with { Sha256 = Of("another").Sha256 }));
        // Anything else expected is settled by its being a text.
        Assert.Equal(AppCompare.Held, At("json.code", """{"type":"string"}"""));
        foreach (var other in new[] { """{"type":"number"}""", """{"absent":true}""", "null", "7", "true", """{"items":[],"order":"any"}""" })
            Assert.True(At("json.code", other) == AppCompare.Failed, other);
        // What refers to something no step kept is not compared, cut or not.
        Assert.Equal(AppCompare.NotComparable, At("json.code", """{"captured":"none"}"""));
        // What a step keeps is a text, and a text that was cut is one: kept, as its beginning with how long it was and its digest. A page's count is no text at all.
        Assert.Equal(AppCompare.Held, At("capture.id", """{"field":"id"}"""));
        // Given back later, it is the same exactly when it was cut the same: as long, with the same digest.
        var keptAs = new Dictionary<string, string> { ["id"] = kept };
        Assert.Equal(AppCompare.Held, AppJudge.Compare(AppDriverName.Http, "json.id", """{"captured":"id"}""", kept, keptAs, says: true, cut: cut, cuts: new Dictionary<string, AppCut> { ["id"] = cut }));
        Assert.Equal(AppCompare.Failed, AppJudge.Compare(AppDriverName.Http, "json.id", """{"captured":"id"}""", kept, keptAs, says: true, cut: cut with { Characters = 5001 }, cuts: new Dictionary<string, AppCut> { ["id"] = cut }));
        Assert.Equal(AppCompare.Failed, AppJudge.Compare(AppDriverName.Http, "json.id", """{"captured":"id"}""", "\"short\"", keptAs, says: true, cuts: new Dictionary<string, AppCut> { ["id"] = cut }));
        Assert.Equal(AppCompare.NotComparable, At("visible.1", """{"role":"alert"}""", driver: AppDriverName.Browser));

        // A whole delivery with such a text is read like any other (the record keeps it), and the thing is compared, not left out.
        var target = Candidate().Go(Feature, "go-1", 2).Go(Feature, "go-2", 3).Go(Feature, "go-3", 4);
        AppEvidence Long(string go) => Seen(Feature, target, go).With(Count, a => a with { Actual = kept, Cut = cut, Outcome = AssertionOutcome.Failed });
        var read = AppObservation.Read(Long("go-1").ToJson().ToJsonString(), "go-1", Scenario);
        Assert.Null(read.Problem);
        Assert.Equal(cut, read.Evidence!.Assertions.Single(a => a.Step + "/" + a.Id == Count).Cut);
        AppJudgment Judged(params AppObservation[] seen) => Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], target, seen));
        var one = Only(Judged(read));
        Assert.Empty(one.Rejected);
        Assert.Equal(AppCompare.Failed, Assert.Single(one.Attempts).Assertions.Single(c => c.Name == Count).Result);
        // A text where a count is expected, in two goes: a failure like any other, shown as the beginning it is with how long the whole was.
        var two = Only(Judged(read, Delivered(Long("go-2"))));
        Assert.True(two.State == AppFact.Failed, two.Explanation);
        Assert.Equal([(Count, AppFindingKind.New, 2)], Found(two));
        Assert.Contains("5000 characters", two.Findings[0].Actual);
        Assert.Contains("5000 characters", two.Explanation);
        Assert.True(two.Repair.Eligible);
        // Where a text is all that is expected, it holds, and the go passes.
        var texts = Pinned(s => { s["intent"] = AppIntent.Feature; s["steps"]![1]!["expect"]!["json"]!["count"] = JsonNode.Parse("""{ "type": "string" }"""); });
        var passed = Only(Ask(new AppJudgeRequest(true, [new AppAsked(texts)], Candidate().Go(texts, "go-1", 2),
            [Delivered(Seen(texts, Candidate(), "go-1").With(Count, a => a with { Actual = kept, Cut = cut, Outcome = AssertionOutcome.Held }))])));
        Assert.True(passed.State == AppFact.Passed, passed.Explanation);

        // A text that fits what evidence keeps of one thing (AppEvidence.MaxValue, as it is written) is kept whole, uncut, and read.
        var fits = AppObservation.Read(Seen(Feature, target, "go-2").With(Count, a => a with { Actual = Json(whole), Outcome = AssertionOutcome.Failed }).ToJson().ToJsonString(), "go-2", Scenario);
        Assert.Null(fits.Problem);
        Assert.Equal(Json(whole), fits.Evidence!.Assertions.Single(a => a.Step + "/" + a.Id == Count).Actual);
        // A text longer than that which isn't said to be cut is refused, as it was, and nothing reads it another way: a bad delivery, which counts against its own go
        // and, calling nothing failed, against no other: the pass of the whole go before it stands, as one after it would.
        var raw = Seen(Feature, target, "go-2").With(Count, a => a with { Actual = Json(new string('x', AppEvidence.MaxValue)), Outcome = AssertionOutcome.Held }).ToJson().ToJsonString();
        var refused = AppObservation.Read(raw, "go-2", Scenario);
        Assert.Null(refused.Evidence);
        Assert.NotNull(refused.Problem);
        var after = Only(Judged(Delivered(Seen(Feature, target, "go-1")), refused));
        Assert.Equal(AppFact.Passed, after.State);
        Assert.Equal([AppReason.Unreadable], Codes(after));
        Assert.Equal(AppFact.Inconclusive, Only(Judged(refused)).State);
        Assert.Equal(AppFact.Passed, Only(Judged(Delivered(Seen(Feature, target, "go-1")), refused, Delivered(Seen(Feature, target, "go-3")))).State);
        // Where its driver called that thing failed, a pass after it is two things that don't agree: what a refused delivery said failed doesn't go away with it.
        var failing = JsonNode.Parse(raw)!;
        failing["assertions"]!.AsArray().Single(a => a!["step"]!.GetValue<string>() + "/" + a["id"]!.GetValue<string>() == Count)!["outcome"] = AssertionOutcome.Failed;
        var saidFailed = AppObservation.Read(failing.ToJsonString(), "go-2", Scenario);
        Assert.Null(saidFailed.Evidence);
        Assert.Equal([Count], saidFailed.Said);
        Assert.Contains(AppReason.Contradictory, Codes(Only(Judged(Delivered(Seen(Feature, target, "go-1")), saidFailed, Delivered(Seen(Feature, target, "go-3"))))));
        // Nothing of the stand-in is left: an observation says nothing of lengths of its own.
        Assert.Null(typeof(AppObservation).GetProperty("TooLong"));
    }

    // ---- J-5: a driver that can't say what was not there ----

    [Fact]
    public void A_null_from_a_driver_that_does_not_say_it_tells_missing_from_null_is_neither_where_the_scenario_tells_them_apart()
    {
        // The comparison: by default nothing was said, and then a null is not known to be either.
        foreach (var expects in new[] { """{"absent":true}""", "null", """{"type":"null"}""" })
            foreach (var marked in new[] { false, true })
            {
                Assert.True(AppJudge.Compare(AppDriverName.Http, "json.code", expects, "null", absent: marked) == AppCompare.NotComparable, $"{expects} marked {marked}, nothing said");
                Assert.True(AppJudge.Compare(AppDriverName.Http, "header.retry-after", expects, "null", absent: marked) == AppCompare.NotComparable, $"header {expects} marked {marked}, nothing said");
                Assert.True(AppJudge.Compare(AppDriverName.Desktop, "value.BookingResult", expects, "null", absent: marked) == AppCompare.NotComparable, $"desktop {expects} marked {marked}, nothing said");
            }
        // Said, each is what the evidence says it was.
        Assert.Equal(AppCompare.Held, AppJudge.Compare(AppDriverName.Http, "json.code", """{"absent":true}""", "null", absent: true, says: true));
        Assert.Equal(AppCompare.Failed, AppJudge.Compare(AppDriverName.Http, "json.code", """{"absent":true}""", "null", says: true));
        Assert.Equal(AppCompare.Held, AppJudge.Compare(AppDriverName.Http, "json.code", "null", "null", says: true));
        Assert.Equal(AppCompare.Failed, AppJudge.Compare(AppDriverName.Http, "json.code", "null", "null", absent: true, says: true));
        // Where nothing and null come to the same, and where something is there, nothing needs saying.
        Assert.Equal(AppCompare.Failed, AppJudge.Compare(AppDriverName.Http, "json.code", "\"overlap\"", "null"));
        Assert.Equal(AppCompare.Failed, AppJudge.Compare(AppDriverName.Http, "json.code", """{"absent":true}""", "\"overlap\""));
        Assert.Equal(AppCompare.Held, AppJudge.Compare(AppDriverName.Http, "json.code", "\"overlap\"", "\"overlap\""));
        // Where there is always something, nothing was seen, said or not.
        foreach (var says in new[] { false, true })
        {
            Assert.Equal(AppCompare.NotObserved, AppJudge.Compare(AppDriverName.Http, "status", "409", "null", absent: true, says: says));
            Assert.Equal(AppCompare.NotObserved, AppJudge.Compare(AppDriverName.Http, "capture.id", """{"field":"id"}""", "null", absent: true, says: says));
            Assert.Equal(AppCompare.NotObserved, AppJudge.Compare(AppDriverName.Browser, "absent.1", """{"role":"alert"}""", "null", absent: true, says: says));
        }

        // A whole go: the field is truly not there, and the driver writes null and calls it held, twice. Not a failure a writer is given, and not a pass.
        foreach (var expects in new[] { """{ "absent": true }""", "null", """{ "type": "null" }""" })
        {
            var pinned = Pinned(s =>
            {
                s["intent"] = AppIntent.Feature;
                s["steps"]![1]!["expect"]!["json"]!["count"] = JsonNode.Parse(expects);
            });
            var target = Candidate().Hosting(pinned, "go-1", "go-2");
            AppEvidence Old(string go) => Seen(pinned, target, go, (Count, "null")).With(Count, a => a with { Outcome = AssertionOutcome.Held });
            var result = Only(Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], target, [Unmarked(Old("go-1")), Unmarked(Old("go-2"))])));
            Assert.True(result.State == AppFact.Inconclusive, $"{expects}: {result.State} {result.Explanation}");
            Assert.Contains(AppReason.NotComparable, Codes(result));
            Assert.Empty(result.Findings);
            Assert.False(result.Repair.Eligible);
            Assert.Contains("doesn't say that it tells", result.Explanation);
            // The marker itself from a driver that doesn't say it can use it is not whole evidence: the record refuses it.
            var marked = Only(Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], target, [Unmarked(Old("go-1").With(Count, a => a with { Absent = true }))])));
            Assert.Equal((AppFact.Inconclusive, AppReason.Unreadable), (marked.State, Assert.Single(marked.Rejected).Code));
            // What the driver can say is the evidence's own word, read from the evidence and from nowhere else: nobody who passes a delivery on can say it for the driver.
            Assert.Null(typeof(AppObservation).GetProperty("Says"));
            Assert.DoesNotContain(typeof(AppObservation).GetMethods(), m => m.GetParameters().Any(p => p.Name == "says"));
            // From a driver that says it can, each is what it says.
            var said = Only(Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], target, [Delivered(Old("go-1").With(Count, a => a with { Absent = expects.Contains("absent") }))])));
            Assert.True(said.State == AppFact.Passed, $"{expects}, said: {said.State} {said.Explanation}");
        }
    }

    // ---- J-6: one bad delivery ----

    [Fact]
    public void A_bad_delivery_counts_against_the_go_that_delivered_it_and_a_later_whole_go_settles_it()
    {
        var target = Candidate().Hosting(Feature, "go-1", "go-2", "go-3");
        var whole = Seen(Feature, target, "go-1").ToJson().ToJsonString();
        AppJudgment Raw(params AppObservation[] delivered) => Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], target, delivered));
        var cut = AppObservation.Read(whole[..(whole.Length / 2)], "go-1", Scenario);
        var surplus = Delivered(Seen(Feature, target, "go-1") with { Assertions = [.. Seen(Feature, target, "go-1").Assertions, new AppAssertion("contained", "json.extra", 50, AssertionOutcome.Held, "1", "1")] });
        var disputed = Delivered(Seen(Feature, target, "go-1").With(Count, a => a with { Outcome = AssertionOutcome.Failed }));
        AppObservation[] twice = [Delivered(Seen(Feature, target, "go-1")), Delivered(Seen(Feature, target, "go-1", (Count, "2")))];

        foreach (var (what, bad) in new (string, AppObservation[])[] { ("cut short", [cut]), ("surplus", [surplus]), ("disputed", [disputed]), ("twice", twice) })
        {
            // The go that delivered it shows nothing, and by itself is run again.
            var alone = Only(Raw(bad));
            Assert.True(alone.State == AppFact.Inconclusive, $"{what}: {alone.State}");
            Assert.Equal((false, true), (alone.Repair.Eligible, alone.Repair.Retry));
            // A later go that went whole and held: that is the pass it is. What was delivered badly is still shown.
            // Not where one of the bad deliveries said something failed: a pass after that is two things that don't agree, for a person.
            var then = Only(Raw([.. bad, Delivered(Seen(Feature, target, "go-2"))]));
            Assert.True(then.State == (what == "twice" ? AppFact.Inconclusive : AppFact.Passed), $"{what}, then a whole go: {then.State} {then.Explanation}");
            Assert.Equal(what == "twice", Codes(then).Contains(AppReason.Contradictory));
            Assert.Equal(what == "disputed" ? 0 : bad.Length, then.Rejected.Count);
            // A pass before it is not gone by until a later go settles it: the bad delivery is the later word of that machine.
            var late = bad.Select(o => o.Evidence == null ? AppObservation.Read(whole[..(whole.Length / 2)], "go-2", Scenario) : AppObservation.Of(o.Evidence with { InvocationId = "go-2", EvidenceId = o.Evidence.EvidenceId + "-late", Observed = new AppObserved(Started("go-2"), Built(Result, "go-2")) }, "go-2")).ToArray();
            var before = Only(Raw([Delivered(Seen(Feature, target, "go-1")), .. late]));
            // (Where it said something failed, it stands against the pass whichever came first: a person's, and not run again.)
            // Not what can't be read at all, or is read and not gone by, and calls nothing failed: that says nothing of the machine, and the pass before it stands as the pass after it does.
            if (what is "cut short" or "surplus")
            {
                Assert.True(before.State == AppFact.Passed, $"{what}, after a pass: {before.State} {before.Explanation}");
                Assert.Equal("go-2", Assert.Single(before.Rejected).InvocationId);
                continue;
            }
            Assert.True(before.State == AppFact.Inconclusive, $"{what}, after a pass: {before.State} {before.Explanation}");
            Assert.Contains(what == "twice" ? AppReason.Contradictory : AppReason.Unsuperseded, Codes(before));
            Assert.Contains("go-2", before.Explanation);
            Assert.Equal(what != "twice", before.Repair.Retry);
            var settled = Only(Raw([Delivered(Seen(Feature, target, "go-1")), .. late, Delivered(Seen(Feature, target, "go-3"))]));
            Assert.True(settled.State == (what == "twice" ? AppFact.Inconclusive : AppFact.Passed), $"{what}, settled: {settled.State} {settled.Explanation}");
        }

        // Something that can't be read and that nobody says the scenario or the go of is reported, and counts against nothing.
        var nobodys = new AppObservation(null, FactProblem.Invalid, "It is cut short.");
        var judgment = Raw(nobodys, Delivered(Seen(Feature, target, "go-1")));
        Assert.Equal(AppFact.Passed, Only(judgment).State);
        Assert.Equal(AppReason.Unreadable, Assert.Single(judgment.Unplaced).Code);
        // The same placed at a scenario by the host and at no go the host lists: said there, and against no go.
        var noGo = Only(Raw(AppObservation.Read(whole[..(whole.Length / 2)], "go-9", Scenario), Delivered(Seen(Feature, target, "go-1"))));
        Assert.Equal((AppFact.Passed, AppReason.Unreadable), (noGo.State, Assert.Single(noGo.Rejected).Code));
    }

    // ---- J-7: who makes a host's go ----

    [Fact]
    public void A_hosts_go_is_made_by_vouching_and_in_no_other_way()
    {
        var type = typeof(AppHostGo);
        Assert.True(type.IsSealed);
        // Nothing outside it can make one, and none is made from another by changing a part of it.
        Assert.All(type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), c => Assert.True(c.IsPrivate, c.ToString()));
        Assert.Null(type.GetMethod("<Clone>$", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        Assert.All(type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), p => Assert.True(p.SetMethod == null, p.Name));
        var makers = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(m => m.ReturnType == type).ToList();
        Assert.Equal(typeof(IAppVouched), Assert.Single(Assert.Single(makers).GetParameters()).ParameterType);

        Assert.Null(AppHostGo.Of(null));
        var vouched = Vouching(Feature, Candidate(), "go-1", 3) with { Trouble = AppHostTrouble.Ended, Cleanup = AppCleanup.Uncertain, Process = null };
        var go = AppHostGo.Of(vouched)!;
        Assert.Equal((vouched.InvocationId, vouched.RunId, vouched.TaskId, vouched.AttemptId, vouched.Purpose, vouched.Commit, vouched.Tree, vouched.Profile, vouched.Identity),
            (go.InvocationId, go.RunId, go.TaskId, go.AttemptId, go.Purpose, go.Commit, go.Tree, go.Profile, go.Identity));
        Assert.Equal((vouched.Build, vouched.Process, vouched.Sequence, vouched.Cleanup, vouched.Trouble), (go.Observed.Build, go.Observed.Process, go.Sequence, go.Cleanup, go.Trouble));
        // Two entries for one go are two entries: the host listing a go twice is still seen.
        Assert.NotSame(AppHostGo.Of(vouched), AppHostGo.Of(vouched));
    }

    // ---- J-8: one machine under both commits ----

    [Fact]
    public void A_go_the_host_could_not_put_away_holds_back_a_pass_and_a_failure_at_either_commit_until_a_later_go_settles_it()
    {
        // The starting commit's go that was left is the last word of the machine: the result's pass before it is not gone by, whatever the kind of work.
        var passed = Candidate().Go(Feature, "go-1", 3);
        var left = Starting().Go(Feature, "base-1", 1).Go(Feature, "base-2", 5, v => v with { Cleanup = AppCleanup.Failed });
        var result = Only(Asked(Feature, passed, [Seen(Feature, passed, "go-1")], left, [Seen(Feature, left, "base-1")]));
        Assert.True(result.State == AppFact.Inconclusive, result.Explanation);
        Assert.Equal([AppReason.Unsuperseded], Codes(result));
        Assert.Contains("base-2", result.Explanation);
        Assert.True(result.Repair.Retry);
        // Left before the result's go, which went whole after it: settled.
        var earlier = Starting().Go(Feature, "base-1", 1).Go(Feature, "base-2", 2, v => v with { Cleanup = AppCleanup.Failed });
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, passed, [Seen(Feature, passed, "go-1")], earlier, [Seen(Feature, earlier, "base-1")])).State);
        // A whole go at the starting commit settles what was left at the result, too: it is one machine.
        var unclean = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2, v => v with { Cleanup = AppCleanup.Uncertain });
        var since = Starting().Go(Feature, "base-1", 3);
        Assert.Equal(AppFact.Inconclusive, Only(Asked(Feature, unclean, [Seen(Feature, unclean, "go-1")])).State);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, unclean, [Seen(Feature, unclean, "go-1")], since, [Seen(Feature, since, "base-1")])).State);

        // A failure is held back the same way: the machine that voids a pass doesn't make a finding.
        var failing = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2).Go(Feature, "go-3", 3, v => v with { Cleanup = AppCleanup.Failed });
        AppEvidence[] fails = [Seen(Feature, failing, "go-1", (Count, "2")), Seen(Feature, failing, "go-2", (Count, "2"))];
        var held = Only(Asked(Feature, failing, fails));
        Assert.True(held.State == AppFact.Inconclusive, held.Explanation);
        Assert.Contains(AppReason.Unsuperseded, Codes(held));
        Assert.Equal((false, true, null), (held.Repair.Eligible, held.Repair.Retry, held.Key));
        Assert.NotEqual(NextAction.Repair, Decide(Asked(Feature, failing, fails)).Next);
        // What was seen to fail is still shown.
        Assert.Equal([(Count, AppFindingKind.New, 2)], Found(held));
        // A later whole go that fails the same settles it, and the failure is what it was.
        var again = failing.Go(Feature, "go-4", 4);
        var settled = Only(Asked(Feature, again, [.. fails, Seen(Feature, again, "go-4", (Count, "2"))]));
        Assert.Equal((AppFact.Failed, true), (settled.State, settled.Repair.Eligible));
        // Left before the goes that failed: they came after it, whole, and stand.
        var first = Candidate().Go(Feature, "go-0", 0, v => v with { Cleanup = AppCleanup.Failed }).Go(Feature, "go-1", 1).Go(Feature, "go-2", 2);
        Assert.Equal((AppFact.Failed, true), (Only(Asked(Feature, first, fails)).State, Only(Asked(Feature, first, fails)).Repair.Eligible));
    }

    // ---- J-9: a key that stays the same ----

    [Fact]
    public void A_failures_key_is_the_same_whatever_the_starting_commit_showed_and_names_the_commit_apart()
    {
        var target = Candidate().Go(Feature, "go-1", 2).Go(Feature, "go-2", 3);
        AppEvidence[] fails = [Seen(Feature, target, "go-1", (Count, "2")), Seen(Feature, target, "go-2", (Count, "2"))];
        var before = Starting().Go(Feature, "base-1", 1);
        AppScenarioResult[] same =
        [
            Only(Asked(Feature, target, fails, null, null, fresh: true)),
            Only(Asked(Feature, target, fails, before, [Seen(Feature, before, "base-1")], fresh: true)),
            Only(Asked(Feature, target, fails, before, [], fresh: true)),
            Only(Asked(Feature, target, fails, before, [Seen(Feature, before, "base-1") with { Completion = AppCompletion.Incomplete }], fresh: true)),
            Only(Asked(Feature, target, fails, before, [Seen(Feature, before, "base-1", (Count, "2"))], fresh: true)),
        ];
        Assert.All(same, r => Assert.Equal(AppFact.Failed, r.State));
        // One failure, one key: what the starting commit showed is said beside it, and is no part of it.
        Assert.Single(same.Select(r => r.Key).Distinct());
        Assert.Single(same.Select(r => r.StableKey).Distinct());
        Assert.True(Canonical.IsDigest(same[0].StableKey), same[0].StableKey);
        Assert.NotEqual(same[0].Key, same[0].StableKey);
        Assert.Equal(same[0].Key, same[0].Fact.Key);
        Assert.Contains("starting commit not looked at", same[0].KeyParts);
        Assert.Contains($"starting commit {Starts} passed", same[1].KeyParts);
        Assert.Contains($"starting commit {Starts} failed", same[4].KeyParts);
        Assert.All(same, r => Assert.Contains("result " + Result, r.KeyParts));
        Assert.All(same, r => Assert.Contains(Count, r.KeyParts));
        // An exception recorded for it covers it whatever the starting commit showed since.
        var exception = new LocalException(same[0].Key!, "The count is fixed in the next change.");
        Assert.False(Decide(Asked(Feature, target, fails, before, [Seen(Feature, before, "base-1", (Count, "2"))], fresh: true), exception).Withholds(Withholding.Offer));

        // The same failure on another commit: the key an exception names by default is another, and the stable one is the same.
        var moved = Candidate(Hex('d'), Hex('3')).Go(Feature, "go-1", 2).Go(Feature, "go-2", 3);
        var there = Only(Asked(Feature, moved, [Seen(Feature, moved, "go-1", (Count, "2")), Seen(Feature, moved, "go-2", (Count, "2"))]));
        Assert.Equal(same[0].StableKey, there.StableKey);
        Assert.NotEqual(same[0].Key, there.Key);
        Assert.True(Decide(Asked(Feature, moved, [Seen(Feature, moved, "go-1", (Count, "2")), Seen(Feature, moved, "go-2", (Count, "2"))]), exception).Withholds(Withholding.Offer));
        // One more thing failing, another identity, another version: another failure, by both keys.
        var more = Only(Asked(Feature, target, [Seen(Feature, target, "go-1", (Count, "2"), (Code, "\"x\"")), Seen(Feature, target, "go-2", (Count, "2"), (Code, "\"x\""))]));
        Assert.NotEqual(same[0].StableKey, more.StableKey);
        Assert.NotEqual(same[0].Key, more.Key);
        AppScenarioResult Failing(AppPinned pinned)
        {
            var at = Candidate().Go(pinned, "go-1", 2).Go(pinned, "go-2", 3);
            return Only(Asked(pinned, at, [Seen(pinned, at, "go-1", (Count, "2")), Seen(pinned, at, "go-2", (Count, "2"))]));
        }
        var elsewhere = Failing(Feature with { Environment = Sha("other environment"), Identity = AppPinned.IdentityOf(Feature.Spec.Digest, Sha("other environment")) });
        var second = Failing(Pinned(s => { s["intent"] = AppIntent.Feature; s["version"] = 2; }));
        Assert.Equal((AppFact.Failed, AppFact.Failed), (elsewhere.State, second.State));
        Assert.Equal(3, new[] { same[0].StableKey, elsewhere.StableKey, second.StableKey }.Distinct().Count());
        Assert.Equal(3, new[] { same[0].Key, elsewhere.Key, second.Key }.Distinct().Count());
    }
}
