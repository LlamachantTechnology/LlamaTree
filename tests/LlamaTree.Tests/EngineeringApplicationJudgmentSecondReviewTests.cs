using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What the second review of judging application evidence found (second review of A7 of LT-244-P56-01): a go the
/// host couldn't put away keeps a pass back whatever was delivered for it, a host's go is one the host vouches for
/// and is of this run, task, go and purpose, a scenario is judged only under the identity the run recorded, an
/// application that runs on the starting commit and not on the result is a failure of the result by the host's own
/// word, a failure's key is of one identity, and which go delivered something is the caller's to say.
/// </summary>
public class EngineeringApplicationJudgmentSecondReviewTests
{
    private static readonly AppPinned Feature = Pinned(AppIntent.Feature), BugFix = Pinned(AppIntent.BugFix), Refactor = Pinned(AppIntent.Refactor);

    private static AppJudgment Asked(AppPinned pinned, AppTarget target, IEnumerable<AppEvidence> seen, AppTarget? starting = null, IEnumerable<AppEvidence>? before = null) =>
        Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], target, [.. seen.Select(Delivered)], starting, starting == null ? null : [.. (before ?? []).Select(Delivered)]));

    // ---- a go the host couldn't put away ----

    [Fact]
    public void A_go_the_host_could_not_put_away_keeps_a_pass_back_whatever_was_or_was_not_delivered_for_it()
    {
        var two = Candidate().Hosting(Feature, "go-1", "go-2");
        var pass = Seen(Feature, two, "go-1");
        foreach (var cleanup in new[] { AppCleanup.Failed, AppCleanup.Uncertain, AppCleanup.NotRun })
        {
            // The later go left something, the host doesn't know what answered it, and nothing was delivered for it.
            var left = two with { Goes = [two.Goes![0], two.Goes[1].Changed(v => v with { Cleanup = cleanup, Process = null, Build = null })] };
            var silent = Only(Judge(Feature, left, [pass]));
            // ("Nothing was started" of a go the host says went whole is a go read before it was stopped: how it was put away is not known yet.)
            // A go in which the application never came up and nothing was started left nothing, where nothing was delivered for it either.
            var never = two with { Goes = [two.Goes![0], two.Goes[1].Changed(v => v with { Cleanup = AppCleanup.NotRun, Process = null, Build = null, Trouble = AppHostTrouble.Other })] };
            Assert.Equal(AppFact.Passed, Only(Judge(Feature, never, [pass])).State);
            Assert.True(silent.State == AppFact.Inconclusive, $"{cleanup}, nothing delivered: {silent.State}");
            Assert.Equal([AppReason.Unsuperseded], Codes(silent));
            Assert.Contains("go-2", silent.Explanation);
            Assert.Equal((false, true), (silent.Repair.Eligible, silent.Repair.Retry));
            Assert.True(Decide(Judge(Feature, left, [pass])).Withholds(Withholding.Verified));
            // The same where something was delivered for it and proves nothing.
            var unproven = Only(Judge(Feature, left, [pass, Seen(Feature, left, "go-2") with { Observed = new AppObserved(null, null) }]));
            Assert.True(unproven.State == AppFact.Inconclusive, $"{cleanup}, unproven: {unproven.State}");
            Assert.Contains(AppReason.Unsuperseded, Codes(unproven));
        }
        // A go with the same place in the host's count is not a later one.
        var tie = two with { Goes = [two.Goes![0].Changed(v => v with { Sequence = -5, Cleanup = AppCleanup.Uncertain }), two.Goes[1].Changed(v => v with { Sequence = -5 })] };
        Assert.Equal(AppFact.Inconclusive, Only(Judge(Feature, tie, [pass, Seen(Feature, tie, "go-2")])).State);

        // Only a later go that went whole and came to something releases it: one that went to its end and didn't look at everything settles nothing.
        var three = two.Hosting(Feature, "go-3");
        var stale = Seen(Feature, three, "go-2") with { Observed = new AppObserved(Started("go-2"), Sha("some other build")) };
        var partial = Only(Judge(Feature, three, [pass, stale, Seen(Feature, three, "go-3").Without(Count)]));
        Assert.Equal([("go-1", AppFact.Passed, true), ("go-2", AppFact.Inconclusive, false), ("go-3", AppFact.Inconclusive, true)], partial.Attempts.Select(a => (a.InvocationId, a.Outcome, a.Whole)));
        Assert.Equal(AppFact.Inconclusive, partial.State);
        Assert.Contains(AppReason.Unsuperseded, Codes(partial));
        // And one that did, does: also where the go before it delivered nothing.
        Assert.Equal(AppFact.Passed, Only(Judge(Feature, three, [pass, stale, Seen(Feature, three, "go-3")])).State);
        var quiet = three with { Goes = [three.Goes![0], three.Goes[1].Changed(v => v with { Cleanup = AppCleanup.Failed }), three.Goes[2]] };
        Assert.Equal(AppFact.Inconclusive, Only(Judge(Feature, quiet, [pass])).State);
        Assert.Equal(AppFact.Passed, Only(Judge(Feature, quiet, [pass, Seen(Feature, quiet, "go-3")])).State);
    }

    // ---- a host's go is of this run, task, go and purpose ----

    [Fact]
    public void A_go_the_host_started_for_another_run_task_go_or_purpose_counts_for_nothing()
    {
        var entry = Hosted(Feature, Candidate(), "go-1", 1);
        AppEvidence[] fails = [Seen(Feature, Candidate(), "go-1", (Count, "2"))];
        AppHostGo[] elsewhere =
        [
            entry.Changed(v => v with { RunId = "run2" }),
            entry.Changed(v => v with { TaskId = "t4" }),
            entry.Changed(v => v with { AttemptId = "a6" }),
            entry.Changed(v => v with { Purpose = CheckPurpose.Diagnostic }),
            entry.Changed(v => v with { Purpose = CheckPurpose.Baseline }),
        ];
        foreach (var listed in elsewhere)
        {
            var result = Only(Judge(Feature, Candidate() with { Goes = [listed] }, fails));
            Assert.Equal((AppFact.Inconclusive, AppReason.NotTheHosts), (result.State, Assert.Single(result.Rejected).Code));
            Assert.Empty(result.Attempts);
            Assert.Empty(result.Findings);
        }
        // A go a person asked for only to look at something is no evidence, even where looking is all that is asked about.
        var looking = Candidate() with { Purpose = CheckPurpose.Diagnostic };
        var looked = Only(Judge(Feature, looking.Hosting(Feature, "go-1", "go-2"), [Seen(Feature, looking, "go-1", (Count, "2")), Seen(Feature, looking, "go-2", (Count, "2"))]));
        Assert.NotEqual(AppFact.Failed, looked.State);
        Assert.Empty(looked.Attempts);
        Assert.False(looked.Repair.Eligible);
        Assert.Contains("only to look", looked.Explanation);
    }

    // ---- the identity the run recorded ----

    [Fact]
    public void A_scenario_is_judged_only_under_the_identity_the_run_recorded_for_it()
    {
        var target = Candidate().Hosting(Feature, "go-1");
        var seen = Seen(Feature, target, "go-1");
        var exact = Assert.Single(Approving(Feature));
        Assert.Equal(Feature.Identity, exact.Identity);
        AppScenarioResult With(AppPinned pinned, AppHeld held, AppTarget? at = null, AppEvidence? e = null) =>
            Only(AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(pinned)], at ?? target, [Delivered(e ?? seen)], Approved: [held])));

        Assert.Equal(AppFact.Passed, With(Feature, exact).State);
        // The run recorded nothing of what it was approved to run with: an approval kept before that was noted is not good for judging on.
        var none = With(Feature, exact with { Identity = null });
        Assert.Equal((AppFact.Inconclusive, AppReason.NotApproved), (none.State, Assert.Single(Codes(none))));
        Assert.Contains("recorded nothing of what it was approved to run with", none.Explanation);
        Assert.Empty(none.Attempts);
        // The same scenario, version and digest with another profile, driver or fixture than the run recorded: host goes, deliveries and all.
        var elsewhere = Feature with { Environment = Sha("other environment"), Identity = AppPinned.IdentityOf(Feature.Spec.Digest, Sha("other environment")) };
        var there = Candidate().Hosting(elsewhere, "go-1");
        var other = With(elsewhere, exact, there, Seen(elsewhere, there, "go-1"));
        Assert.Equal((AppFact.Inconclusive, AppReason.NotApproved), (other.State, Assert.Single(Codes(other))));
        Assert.Contains("approved to run with something else", other.Explanation);
        Assert.Empty(other.Attempts);
        // An identity that is not the one of what the scenario is pinned with is nobody's.
        var forged = Feature with { Environment = Sha("other environment") };
        var claimed = With(forged, exact, target, Seen(forged, target, "go-1"));
        Assert.Equal((AppFact.Inconclusive, AppReason.NotApproved), (claimed.State, Assert.Single(Codes(claimed))));
    }

    // ---- an application that doesn't run ----

    [Fact]
    public void An_application_that_runs_on_the_starting_commit_and_not_on_the_result_is_a_failure_of_the_result()
    {
        // The starting commit ran after the goes that went wrong: the machine was as it should be then.
        var before = Starting().Go(Feature, "base-1", 9);
        AppEvidence[] held = [Seen(Feature, before, "base-1")];
        // The host saw the application end under its driver in go after go; the driver saw a 500 and then nothing.
        var target = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended).Troubled(Feature, "go-2", AppHostTrouble.Ended);
        AppEvidence Cut(string go) => Seen(Feature, target, go, (Status, "500")) with { Completion = AppCompletion.Incomplete };

        var judgment = Asked(Feature, target, [Cut("go-1"), Cut("go-2")], before, held);
        var result = Only(judgment);

        Assert.Equal(AppFact.Failed, result.State);
        Assert.Contains(AppReason.DoesNotRun, Codes(result));
        Assert.Equal((true, AppRepairCode.Eligible, false), (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry));
        Assert.Equal(["application/ended"], result.Repair.Assertions);
        var finding = result.Findings.Single(f => f.Kind == AppFindingKind.New);
        Assert.Equal(("application/ended", 2), (finding.Name, finding.Seen));
        Assert.Equal("application/ended", result.Fact.Assertion);
        Assert.Contains("application/ended", result.KeyParts);
        Assert.Contains("the application ended with no driver running", result.Explanation);
        Assert.Equal(NextAction.Repair, Decide(judgment).Next);
        // The same with nothing delivered at all: it is the host's word, and needs nobody else's.
        var quiet = Only(Asked(Feature, target, [], before, held));
        Assert.Equal((AppFact.Failed, true, result.Key), (quiet.State, quiet.Repair.Eligible, quiet.Key));
        // Never becoming ready, and no longer answering, are each their own way of not running, and their own key.
        var unready = Candidate().Troubled(Feature, "go-1", AppHostTrouble.NotReady).Troubled(Feature, "go-2", AppHostTrouble.NotReady);
        var never = Only(Asked(Feature, unready, [], before, held));
        Assert.Equal((AppFact.Failed, "application/notReady"), (never.State, never.Fact.Assertion));
        Assert.NotEqual(result.Key, never.Key);
        // It is another judgment than an assertion that fails.
        AppEvidence[] fails = [Seen(Feature, Candidate(), "go-1", (Status, "500")), Seen(Feature, Candidate(), "go-2", (Status, "500"))];
        Assert.NotEqual(result.Key, Only(Asked(Feature, Candidate(), fails, before, held)).Key);
        // A bug fix's starting commit runs to its end and fails there, as it should: the application runs there all the same.
        var bugBefore = Starting().Go(BugFix, "base-1", 9);
        var bugTarget = Candidate().Troubled(BugFix, "go-1", AppHostTrouble.Ended).Troubled(BugFix, "go-2", AppHostTrouble.Ended);
        Assert.Equal(AppFact.Failed, Only(Asked(BugFix, bugTarget, [], bugBefore, [Seen(BugFix, bugBefore, "base-1", (Status, "201"), (Code, "null"), (Count, "2"))])).State);
        // An optional scenario warns, as ever.
        var optional = Pinned(s => { s["intent"] = AppIntent.Feature; s["required"] = false; });
        var optionalTarget = Candidate().Troubled(optional, "go-1", AppHostTrouble.Ended).Troubled(optional, "go-2", AppHostTrouble.Ended);
        var warned = Only(Asked(optional, optionalTarget, [], Starting().Go(optional, "base-1", 9), [Seen(optional, Starting(), "base-1")]));
        Assert.Equal((AppFact.Failed, false, AppRepairCode.Optional), (warned.State, warned.Repair.Eligible, warned.Repair.Code));
    }

    [Fact]
    public void Not_running_is_a_finding_only_by_the_hosts_word_in_goes_of_their_own_where_the_starting_commit_runs()
    {
        var before = Starting().Go(Feature, "base-1", 9);
        AppEvidence[] held = [Seen(Feature, before, "base-1")];
        var twice = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended).Troubled(Feature, "go-2", AppHostTrouble.Ended);
        void Not(AppScenarioResult result, string what, bool retry = true)
        {
            Assert.True(result.State != AppFact.Failed, $"{what}: {result.State}");
            Assert.DoesNotContain(AppReason.DoesNotRun, Codes(result));
            Assert.Equal((false, retry, null), (result.Repair.Eligible, result.Repair.Retry, result.Key));
        }

        // Once is not go after go.
        Not(Only(Asked(Feature, Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended), [], before, held)), "once");
        // Two goes that went wrong in two ways are not one thing seen twice.
        Not(Only(Asked(Feature, Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended).Troubled(Feature, "go-2", AppHostTrouble.NotReady), [], before, held)), "two ways");
        // The delivery's word alone: three goes cut short or never started by the driver's account, and the host saw nothing go wrong.
        var plain = Candidate().Hosting(Feature, "go-1", "go-2", "go-3");
        // (A status that was read and is wrong is the failure it is, at that status: it is never "the application does not run".)
        var read = Only(Asked(Feature, plain, new[] { "go-1", "go-2", "go-3" }.Select(go => Seen(Feature, plain, go, (Status, "500")) with { Completion = AppCompletion.Incomplete }), before, held));
        Assert.DoesNotContain(AppReason.DoesNotRun, Codes(read));
        Assert.Equal((AppFact.Failed, Status), (read.State, read.Fact.Assertion));
        Not(Only(Asked(Feature, plain, new[] { "go-1", "go-2", "go-3" }.Select(go => Seen(Feature, plain, go, (Status, "500")) with { Completion = AppCompletion.Interrupted }), before, held)), "the driver's word", retry: false);
        Not(Only(Asked(Feature, plain, new[] { "go-1", "go-2", "go-3" }.Select(go => Seen(Feature, plain, go) with { Completion = AppCompletion.Unavailable, Assertions = [], Cleanup = AppCleanup.NotRun }), before, held)), "the driver's word for never started");
        // Nothing shows the starting commit running: not asked about, not run, or cut short itself. The result is not run again for that: the starting commit is what is asked next.
        Not(Only(Asked(Feature, twice, [])), "no starting commit", retry: false);
        Not(Only(Asked(Feature, twice, [], before, [])), "starting commit not run", retry: false);
        Not(Only(Asked(Feature, twice, [], before, [Seen(Feature, before, "base-1") with { Completion = AppCompletion.Incomplete }])), "starting commit cut short", retry: false);
        // A go of another task's, or one only looked at, is not a go at this.
        var foreign = Candidate() with { Goes = [.. twice.Goes!.Select(g => g.Changed(v => v with { TaskId = "t4" }))] };
        // Nothing is a go at this then, and nothing was seen: it is still to be run, which is not for running again.
        Not(Only(Asked(Feature, foreign, [], before, held)), "another task's goes", retry: false);

        // The starting commit goes wrong the same way: nothing new came with this change, and nothing is run again.
        var same = Starting().Troubled(Feature, "base-1", AppHostTrouble.Ended).Troubled(Feature, "base-2", AppHostTrouble.Ended);
        var old = Only(Asked(Feature, twice, [], same, []));
        Assert.Equal((AppFact.Inconclusive, AppReason.PreexistingFailure), (old.State, Assert.Single(Codes(old))));
        Assert.Equal((false, AppRepairCode.ExistingDefect, false), (old.Repair.Eligible, old.Repair.Code, old.Repair.Retry));
        Assert.Contains("on the commit the run started from too", old.Explanation);

        // A go that held beside goes in which the application went down is two things that don't agree: for a person, and no pass.
        var mixed = Candidate().Hosting(Feature, "go-1").Troubled(Feature, "go-2", AppHostTrouble.Ended).Troubled(Feature, "go-3", AppHostTrouble.Ended);
        var flaky = Only(Asked(Feature, mixed, [Seen(Feature, mixed, "go-1")], before, held));
        Assert.Equal(AppFact.Inconclusive, flaky.State);
        Assert.Contains(AppReason.Contradictory, Codes(flaky));
        Assert.Equal((false, AppRepairCode.Contradictory), (flaky.Repair.Eligible, flaky.Repair.Code));
        // A refactor is held to the same: the application ran before the change and doesn't after it.
        var refBefore = Starting().Go(Refactor, "base-1", 9);
        var refTarget = Candidate().Troubled(Refactor, "go-1", AppHostTrouble.NotReady).Troubled(Refactor, "go-2", AppHostTrouble.NotReady);
        var refactored = Only(Asked(Refactor, refTarget, [], refBefore, [Seen(Refactor, refBefore, "base-1")]));
        Assert.Equal((AppFact.Failed, true, "application/notReady"), (refactored.State, refactored.Repair.Eligible, refactored.Fact.Assertion));
    }

    // ---- the key, and which go delivered what ----

    [Fact]
    public void A_failures_key_is_of_one_identity_and_of_what_failed_not_of_what_was_seen_there()
    {
        var elsewhere = Feature with { Environment = Sha("other environment"), Identity = AppPinned.IdentityOf(Feature.Spec.Digest, Sha("other environment")) };
        AppScenarioResult Failing(AppPinned pinned, string status) =>
            Only(Judge(pinned, Candidate(), [Seen(pinned, Candidate(), "go-1", (Status, status)), Seen(pinned, Candidate(), "go-2", (Status, status))]));

        var (here, there) = (Failing(Feature, "500"), Failing(elsewhere, "500"));

        Assert.Equal((AppFact.Failed, AppFact.Failed), (here.State, there.State));
        // The same scenario, version, digest, commit and failure with another profile, driver or fixture is another judgment: an exception for one doesn't cover the other.
        Assert.NotEqual(here.Key, there.Key);
        Assert.Contains("identity " + Feature.Identity, here.KeyParts);
        Assert.Contains("identity " + elsewhere.Identity, there.KeyParts);
        // What was seen at the thing that failed is no part of it: 404 for 500 at the same name is the same failure, by design.
        Assert.Equal(here.Key, Failing(Feature, "404").Key);
    }

    [Fact]
    public void Which_go_delivered_something_is_the_callers_to_say_and_never_read_from_the_delivery()
    {
        var target = Candidate().Hosting(Feature, "go-1", "go-2");
        var seen = Seen(Feature, target, "go-1");
        AppScenarioResult Given(AppObservation delivered) =>
            Only(AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(Feature)], target, [delivered], Approved: Approving(Feature))));

        Assert.Equal(AppFact.Passed, Given(AppObservation.Of(seen, "go-1")).State);
        // Nobody says which go delivered it: it doesn't pick a host's go by the id it carries itself.
        foreach (var unsaid in new[] { null, "" })
        {
            var result = Given(new AppObservation(seen, null, null, Scenario, unsaid));
            Assert.Empty(result.Attempts);
            Assert.NotEqual(AppFact.Passed, result.State);
            Assert.Contains("doesn't say which go delivered it", Assert.Single(result.Rejected).Why);
        }
        // It names another of the host's goes than the one that delivered it, with that go's own build and process.
        var asOther = seen with { InvocationId = "go-2", Observed = new AppObserved(Started("go-2"), Built(Result, "go-2")) };
        var crossed = Given(AppObservation.Of(asOther, "go-1"));
        Assert.Empty(crossed.Attempts);
        Assert.Equal(AppReason.Foreign, Assert.Single(crossed.Rejected).Code);
        Assert.Contains("the go it was delivered by is go-1", crossed.Rejected[0].Why);
    }
}
