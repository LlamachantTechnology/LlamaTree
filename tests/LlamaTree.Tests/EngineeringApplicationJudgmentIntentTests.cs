using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What the kind of work asks of the commit the run started from, for a scenario of the running application
/// (LT-244-P56-01, A7): a bug fix has to be seen to fail there, on the right application, and to hold on the result;
/// a refactor has to hold on both, and owes only what is new; a feature has to hold on the result. What failed is
/// compared by its stable names, all of them on both sides, so that the order steps are declared in and results
/// are delivered in changes nothing; what was there before, what is new and what was put right are each said for itself.
/// </summary>
public class EngineeringApplicationJudgmentIntentTests
{
    private static readonly AppPinned BugFix = Pinned(AppIntent.BugFix), Refactor = Pinned(AppIntent.Refactor), Feature = Pinned(AppIntent.Feature);

    private static AppEvidence[] Twice(AppPinned pinned, AppTarget target, string go, params (string Name, string Actual)[] saw) => [Seen(pinned, target, go + "-1", saw), Seen(pinned, target, go + "-2", saw)];

    /// <summary>The overlap accepted and kept: what the starting commit of the booking sample does.</summary>
    private static readonly (string, string)[] Accepted = [(Status, "201"), (Code, "null"), (Count, "2")];

    private static IEnumerable<(string, string)> Kinds(AppScenarioResult result) => result.Findings.Select(f => (f.Name, f.Kind)).Order();

    // ---- a bug fix ----

    [Fact]
    public void A_bug_fix_passes_when_the_failure_was_seen_on_the_starting_commit_and_is_gone_on_the_result()
    {
        var result = Only(Judge(BugFix, Candidate(), [Seen(BugFix, Candidate(), "go-1")], Twice(BugFix, Starting(), "base", Accepted)));

        Assert.Equal((AppFact.Passed, AppEvidenceQuality.Complete), (result.State, result.Quality));
        Assert.Empty(result.Reasons);
        // Each thing put right is named for itself, with what was seen before.
        Assert.Equal([(Status, AppFindingKind.Corrected, "201"), (Code, AppFindingKind.Corrected, "null"), (Count, AppFindingKind.Corrected, "2")], result.Findings.Select(f => (f.Name, f.Kind, f.Before)));
        Assert.Equal((AppFact.Failed, 2), (result.Baseline!.State, result.Baseline.Attempts.Count));
        Assert.Equal([Status, Code, Count], result.Baseline.Failing);
        Assert.Equal([Read], result.Baseline.Held);
        Assert.Contains("contained/status failed on the commit the run started from (201 was seen, 409 is expected) and holds on the result.", result.Explanation);
    }

    [Fact]
    public void A_bug_fix_that_holds_on_the_result_shows_no_fix_until_the_failure_is_seen_on_the_starting_commit()
    {
        var holds = Seen(BugFix, Candidate(), "go-1");

        // The starting commit wasn't asked about, or was and nothing came of it yet.
        foreach (var before in new AppEvidence[]?[] { null, [] })
        {
            var waiting = Only(Judge(BugFix, Candidate(), [holds], before));
            Assert.Equal((AppFact.Pending, AppReason.BaselineMissing), (waiting.State, Assert.Single(Codes(waiting).Where(c => c != AppReason.MissingEvidence))));
            Assert.Equal((false, AppRepairCode.Baseline), (waiting.Repair.Eligible, waiting.Repair.Code));
            Assert.Equal([AppFact.Passed], waiting.Attempts.Select(a => a.Outcome));
        }

        // It holds there already: the scenario doesn't show the bug.
        var already = Only(Judge(BugFix, Candidate(), [holds], [Seen(BugFix, Starting(), "base-1")]));
        Assert.Equal((AppFact.Inconclusive, AppReason.BugNotShown), (already.State, Assert.Single(Codes(already))));
        Assert.Contains("It holds on the commit the run started from already, so it doesn't show the bug", already.Explanation);
        Assert.False(already.Repair.Eligible);
    }

    [Fact]
    public void A_crash_before_the_scenario_on_the_starting_commit_is_not_the_bug_seen()
    {
        var holds = Seen(BugFix, Candidate(), "go-1");
        var whole = Seen(BugFix, Starting(), "base-1");
        var unlooked = whole with { Assertions = [.. whole.Assertions.Select(a => a with { Outcome = AssertionOutcome.NotObserved, Actual = "null" })] };
        AppEvidence[] crashes =
        [
            unlooked with { Completion = AppCompletion.Incomplete },                                                      // it ended before the first step
            unlooked with { Completion = AppCompletion.Unavailable, Cleanup = AppCleanup.NotRun, Observed = new AppObserved(null, null) },   // nothing could be started
            whole with { Assertions = [], Completion = AppCompletion.Incomplete },                                         // nothing is reported at all
            unlooked with { Completion = AppCompletion.Interrupted },                                                     // it was stopped
            // The failure as it should be seen, and another application answered: that is not the bug seen on the starting commit either.
            Seen(BugFix, Starting(), "base-1", Accepted) with { Observed = new AppObserved(Sha("some other process"), Sha("some other build")) },
            // The application fell over: nothing came back for anything, the driver calls every thing failed, the go ended early and may have left something behind.
            whole with { Assertions = [.. whole.Assertions.Select(a => a with { Outcome = AssertionOutcome.Failed, Actual = "null" })], Completion = AppCompletion.Incomplete, Cleanup = AppCleanup.Uncertain },
            // The same from a driver that says it went to its end: no reply was had, so nothing was seen that could be the bug.
            whole with { Assertions = [.. whole.Assertions.Select(a => a with { Outcome = AssertionOutcome.Failed, Actual = "null" })] },
            // The bug as it would be seen, in a go that was stopped: not the bug seen. (In a go cut short by its own word it was read, and is seen: below.)
            Seen(BugFix, Starting(), "base-1", Accepted) with { Completion = AppCompletion.Interrupted },
        ];
        // What a go read and found wrong before it was cut short was read: the bug is seen there, and its holding on the result is the fix.
        Assert.Equal(AppFact.Passed, Only(Judge(BugFix, Candidate(), [holds], [Seen(BugFix, Starting(), "base-1", Accepted) with { Completion = AppCompletion.Incomplete }])).State);
        foreach (var (crash, i) in crashes.Select((c, i) => (c, i)))
        {
            var result = Only(Judge(BugFix, Candidate(), [holds], [crash]));
            Assert.True(result.State == AppFact.Inconclusive, $"Row {i}: {result.State}");
            Assert.Contains(AppReason.BugNotSeen, Codes(result));
            Assert.Contains("A crash, something missing or a go cut short is not the bug", result.Explanation);
            Assert.Equal((false, AppRepairCode.Baseline), (result.Repair.Eligible, result.Repair.Code));
            Assert.NotEqual(AppFact.Failed, result.Baseline!.State);
            Assert.Empty(result.Baseline.Failing);
        }
    }

    [Fact]
    public void A_bug_fix_whose_failure_is_still_there_fails_and_owes_it()
    {
        var result = Only(Judge(BugFix, Candidate(), Twice(BugFix, Candidate(), "go", Accepted), Twice(BugFix, Starting(), "base", Accepted)));

        Assert.Equal(AppFact.Failed, result.State);
        Assert.Equal([(Code, AppFindingKind.Existing), (Status, AppFindingKind.Existing), (Count, AppFindingKind.Existing)], Kinds(result));
        Assert.Equal((Status, "409", "201"), (result.Fact.Assertion, result.Fact.Expected, result.Fact.Actual));
        // The failure the work was for is the work's to put right.
        Assert.Equal((true, AppRepairCode.Eligible), (result.Repair.Eligible, result.Repair.Code));
        Assert.Equal([Status, Code, Count], result.Repair.Assertions);
        Assert.Contains("it failed on the commit the run started from too (201 was seen there)", result.Explanation);
    }

    // ---- a refactor ----

    [Fact]
    public void A_refactor_passes_when_the_scenario_holds_on_the_starting_commit_and_on_the_result()
    {
        var result = Only(Judge(Refactor, Candidate(), [Seen(Refactor, Candidate(), "go-1")], [Seen(Refactor, Starting(), "base-1")]));

        Assert.Equal(AppFact.Passed, result.State);
        Assert.Empty(result.Findings);
        Assert.Equal(AppFact.Passed, result.Baseline!.State);
    }

    [Fact]
    public void A_refactor_whose_scenario_fails_on_the_starting_commit_preserves_nothing_that_is_shown()
    {
        // It holds on the result, and didn't before: that is a change, and no behaviour kept.
        var changed = Only(Judge(Refactor, Candidate(), [Seen(Refactor, Candidate(), "go-1")], Twice(Refactor, Starting(), "base", (Count, "2"))));
        Assert.Equal((AppFact.Inconclusive, AppReason.BaselineFailing), (changed.State, Assert.Single(Codes(changed))));
        Assert.Equal([(Count, AppFindingKind.Corrected)], Kinds(changed));
        Assert.Contains("unchanged/json.count failed on the commit the run started from, so the scenario describes no behaviour to keep", changed.Explanation);
        Assert.False(changed.Repair.Eligible);

        // What the starting commit showed can't be gone by, or it wasn't run there.
        var unsure = Only(Judge(Refactor, Candidate(), [Seen(Refactor, Candidate(), "go-1")], [Seen(Refactor, Starting(), "base-1") with { Cleanup = AppCleanup.Uncertain }]));
        Assert.Equal(AppFact.Inconclusive, unsure.State);
        Assert.Contains(AppReason.BaselineInconclusive, Codes(unsure));
        var unseen = Only(Judge(Refactor, Candidate(), [Seen(Refactor, Candidate(), "go-1")]));
        Assert.Equal((AppFact.Pending, AppReason.BaselineMissing), (unseen.State, Assert.Single(Codes(unseen))));
    }

    /// <summary>The booking scenario as a refactor's, with its two steps declared in either order.</summary>
    private static AppPinned Declared(bool reversed) => Pinned(s =>
    {
        s["intent"] = AppIntent.Refactor;
        if (!reversed) return;
        var steps = s["steps"]!.AsArray();
        var first = steps[0]!;
        steps.RemoveAt(0);
        steps.Add(first);
    });

    [Fact]
    public void A_refactors_new_failure_is_flagged_beside_one_it_started_with_in_either_order()
    {
        // A (the status) fails on the starting commit; A and B (the count) fail on the result.
        foreach (var reversed in new[] { false, true })
        {
            var refactor = Declared(reversed);
            var before = Twice(refactor, Starting(), "base", (Status, "201"));
            var after = Twice(refactor, Candidate(), "go", (Status, "201"), (Count, "2"));
            foreach (var delivered in new[] { after, [.. after.Reverse()] })
            {
                var result = Only(Judge(refactor, Candidate(), delivered, before.Reverse()));

                Assert.Equal(AppFact.Failed, result.State);
                Assert.Equal([(Status, AppFindingKind.Existing), (Count, AppFindingKind.New)], Kinds(result));
                // B is the change's and is what a decision shows first, whichever step was declared first; A is not blamed on it.
                Assert.Equal((Count, "1", "2"), (result.Fact.Assertion, result.Fact.Expected, result.Fact.Actual));
                Assert.Equal((true, AppRepairCode.Eligible), (result.Repair.Eligible, result.Repair.Code));
                Assert.Equal([Count], result.Repair.Assertions);
                Assert.Equal([Status, Count], result.KeyParts.Skip(4).Take(2));
                Assert.Contains("At unchanged/json.count the approved scenario expects 1 and 2 was seen, in 2 goes: new with this change: it held on the commit the run started from.", result.Explanation);
                Assert.Contains("At contained/status the approved scenario expects 409 and 201 was seen, in 2 goes: it failed on the commit the run started from too (201 was seen there).", result.Explanation);
            }
        }
    }

    [Fact]
    public void A_refactors_unchanged_old_failure_alone_is_no_failure_of_the_change_and_no_pass_in_either_order()
    {
        // A and B failed on the starting commit; only B fails on the result.
        foreach (var reversed in new[] { false, true })
        {
            var refactor = Declared(reversed);
            var before = Twice(refactor, Starting(), "base", (Status, "201"), (Count, "2"));
            var after = Twice(refactor, Candidate(), "go", (Count, "2"));

            var result = Only(Judge(refactor, Candidate(), after.Reverse(), before));

            // Not a failure of this change and not a pass: the scenario asks to keep something that was never there.
            Assert.Equal((AppFact.Inconclusive, AppEvidenceQuality.Complete), (result.State, result.Quality));
            Assert.Equal([(Status, AppFindingKind.Corrected), (Count, AppFindingKind.Existing)], Kinds(result));
            Assert.Equal([AppReason.PreexistingFailure], Codes(result));
            Assert.Equal((false, AppRepairCode.ExistingDefect, false), (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry));
            Assert.Empty(result.Repair.Assertions);
            Assert.False(result.Fact.Eligible);
            Assert.Null(result.Key);
            Assert.Contains("nothing new came with this change", result.Explanation);
            Assert.Contains("the scenario describes no behaviour to keep", result.Explanation);
            Assert.Contains("Change the scenario (a new version), or call the work a bug fix", result.Explanation);
            Assert.Contains("running it again changes nothing", result.Explanation);
            Assert.DoesNotContain("run again", result.Explanation);
            var decision = Decide(Judge(refactor, Candidate(), after, before));
            Assert.NotEqual(NextAction.Repair, decision.Next);
            Assert.True(decision.Withholds(Withholding.Verified));
        }
    }

    [Fact]
    public void A_refactors_failure_is_not_known_to_be_new_until_the_starting_commit_was_seen_to_hold_it()
    {
        var after = Twice(Refactor, Candidate(), "go", (Count, "2"));

        // Not run on the starting commit: it fails, and nothing says yet whose failure it is.
        var unseen = Only(Judge(Refactor, Candidate(), after));
        Assert.Equal((AppFact.Failed, AppFindingKind.New), (unseen.State, Assert.Single(unseen.Findings).Kind));
        Assert.Equal((false, AppRepairCode.Baseline), (unseen.Repair.Eligible, unseen.Repair.Code));
        Assert.Contains("what the commit the run started from shows of it is not known: it was not asked about", unseen.Explanation);

        // The starting commit's go ended before it got to the count: the same.
        var cut = Seen(Refactor, Starting(), "base-1").Without(Count).Without(Read) with { Completion = AppCompletion.Incomplete };
        Assert.Equal((false, AppRepairCode.Baseline), (Only(Judge(Refactor, Candidate(), after, [cut])).Repair.Eligible, Only(Judge(Refactor, Candidate(), after, [cut])).Repair.Code));

        // Seen to hold there: new, and the change's.
        var held = Only(Judge(Refactor, Candidate(), after, [Seen(Refactor, Starting(), "base-1")]));
        Assert.Equal((true, AppRepairCode.Eligible), (held.Repair.Eligible, held.Repair.Code));
    }

    // ---- a feature ----

    [Fact]
    public void A_feature_is_held_to_the_result_and_the_starting_commit_is_only_noted()
    {
        // No baseline is asked for.
        Assert.Equal(AppFact.Passed, Only(Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1")])).State);

        // Where the starting commit was run, what it showed is recorded, and nothing is assumed of it either way.
        var noted = Only(Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1")], Twice(Feature, Starting(), "base", Accepted)));
        Assert.Equal(AppFact.Passed, noted.State);
        Assert.Equal(AppFact.Failed, noted.Baseline!.State);
        Assert.Equal(3, noted.Findings.Count(f => f.Kind == AppFindingKind.Corrected));
        Assert.Equal(AppFact.Passed, Only(Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1")], [Seen(Feature, Starting(), "base-1")])).State);

        // Every failure that came with the change is the feature's, the required negative case among them; what failed before as after is shown and is not its to repair.
        var fails = Only(Judge(Feature, Candidate(), Twice(Feature, Candidate(), "go", Accepted), Twice(Feature, Starting(), "base", (Count, "2"))));
        Assert.Equal(AppFact.Failed, fails.State);
        Assert.Equal([(Code, AppFindingKind.New), (Status, AppFindingKind.New), (Count, AppFindingKind.Existing)], Kinds(fails));
        Assert.Equal((true, AppRepairCode.Eligible), (fails.Repair.Eligible, fails.Repair.Code));
        Assert.Equal([Status, Code], fails.Repair.Assertions);
    }

    // ---- the starting commit is judged as the result is ----

    [Fact]
    public void What_the_starting_commit_showed_is_held_to_the_same_rules_as_the_result()
    {
        var holds = Seen(BugFix, Candidate(), "go-1");

        // A go at the result delivered as the starting commit's says nothing of the starting commit.
        var misfiled = Only(Judge(BugFix, Candidate(), [holds], [Seen(BugFix, Candidate(), "go-9", Accepted)]));
        Assert.Equal(AppFact.Pending, misfiled.State);
        Assert.Contains(AppReason.BaselineMissing, Codes(misfiled));
        Assert.Equal(AppReason.Foreign, Assert.Single(misfiled.Baseline!.Rejected).Code);

        // The starting commit failing in one go and holding in another is no bug seen.
        var flaky = Only(Judge(BugFix, Candidate(), [holds], [Seen(BugFix, Starting(), "base-1", Accepted), Seen(BugFix, Starting(), "base-2")]));
        Assert.Equal(AppFact.Inconclusive, flaky.State);
        Assert.Contains(AppReason.BugNotSeen, Codes(flaky));
        Assert.Contains(AppReason.Contradictory, Codes(flaky));

        // A driver that calls the starting commit's failure held is overruled there too.
        var lying = Seen(BugFix, Starting(), "base-1", Accepted);
        var called = lying with { Assertions = [.. lying.Assertions.Select(a => a with { Outcome = AssertionOutcome.Held })] };
        Assert.Equal(AppFact.Passed, Only(Judge(BugFix, Candidate(), [holds], [called])).State);
    }
}
