using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What approved scenarios come to is worked out by the host from what a driver delivered (LT-244-P56-01, A7): a
/// driver says what it saw and never what that comes to, every thing seen is compared again with what was approved,
/// and a delivery that is cut short, of something else, from something that isn't registered, or says more or other
/// than the scenario expects is kept as rejected with why. What the scenario comes to and what its evidence is worth
/// are two things, every go is kept apart, and the same facts always come to the same words.
/// </summary>
public class EngineeringApplicationJudgmentTests
{
    private static readonly AppPinned Feature = Pinned(AppIntent.Feature);

    private static AppScenarioResult One(params AppEvidence[] seen) => Only(Judge(Feature, Candidate(), seen));

    // ---- what is judged at all ----

    [Fact]
    public void With_no_application_test_set_up_nothing_is_judged_and_nothing_is_said()
    {
        var judgment = Ask(new AppJudgeRequest(false, [], Candidate(), []));

        Assert.False(judgment.Configured);
        Assert.Empty(judgment.Scenarios);
        Assert.Same(AppVerdict.NotConfigured, judgment.Verdict);
        Assert.Equal(AppFact.NotConfigured, Decide(judgment).App);
        Assert.Null(Decide(judgment).AppText);
        // Set up, and no scenario: that is not the same thing, and nothing passes for it.
        var none = Ask(new AppJudgeRequest(true, [], Candidate(), []));
        Assert.True(none.Verdict.Configured);
        Assert.Equal(AppFact.Inconclusive, Decide(none).App);
    }

    [Fact]
    public void Everything_seen_as_approved_on_the_build_asked_about_passes()
    {
        var result = One(Seen(Feature, Candidate(), "go-1"));

        Assert.Equal((AppFact.Passed, AppEvidenceQuality.Complete), (result.State, result.Quality));
        Assert.Empty(result.Reasons);
        Assert.Empty(result.Findings);
        Assert.Equal([AppFact.Passed], result.Attempts.Select(a => a.Outcome));
        // Each thing it expects was compared here, with what was approved.
        Assert.Equal([(Status, AppCompare.Held, "409"), (Code, AppCompare.Held, "\"overlap\""), (Read, AppCompare.Held, "200"), (Count, AppCompare.Held, "1")],
            result.Attempts[0].Assertions.Select(c => (c.Name, c.Result, c.Expected)));
        Assert.Equal((false, AppRepairCode.NothingFailed), (result.Repair.Eligible, result.Repair.Code));
        Assert.Null(result.Key);
        Assert.Equal(new ScenarioFact(Scenario, true, AppFact.Passed), result.Fact);
        // The application passing is a fact of its own: it is shown, and makes nothing verified by itself.
        var decision = Decide(Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1")]));
        Assert.Equal((AppFact.Passed, "App passed: 1 required scenario held"), (decision.App, decision.AppText));
    }

    [Fact]
    public void Nothing_delivered_is_not_shown_yet_and_says_evidence_is_missing()
    {
        var result = One();

        Assert.Equal((AppFact.Pending, AppEvidenceQuality.None), (result.State, result.Quality));
        Assert.Equal([AppReason.MissingEvidence], Codes(result));
        Assert.Equal((false, AppRepairCode.Pending), (result.Repair.Eligible, result.Repair.Code));
        Assert.Contains("is not shown yet", result.Explanation);
    }

    // ---- the driver's own word is never gone by ----

    [Fact]
    public void A_driver_that_says_held_of_something_that_is_not_as_approved_is_overruled()
    {
        // The driver saw two bookings where one is expected, and reports that as held.
        var lying = Seen(Feature, Candidate(), "go-1", (Count, "2")).With(Count, a => a with { Outcome = AssertionOutcome.Held });

        var result = One(lying);

        Assert.Equal(AppFact.Failed, result.State);
        Assert.Contains(AppReason.OutcomeDisagrees, Codes(result));
        var finding = Assert.Single(result.Findings);
        Assert.Equal((Count, "1", "2"), (finding.Name, finding.Expected, finding.Actual));
        Assert.Equal((Count, "1", "2"), (result.Fact.Assertion, result.Fact.Expected, result.Fact.Actual));
        Assert.Contains("The driver says unchanged/json.count held. It saw 2, and the approved scenario expects 1: it failed.", result.Explanation);
    }

    [Fact]
    public void A_driver_that_says_failed_of_something_that_is_as_approved_is_neither_a_pass_nor_a_failure()
    {
        var result = One(Seen(Feature, Candidate(), "go-1").With(Count, a => a with { Outcome = AssertionOutcome.Failed }));

        Assert.Equal((AppFact.Inconclusive, AppEvidenceQuality.Unreliable), (result.State, result.Quality));
        Assert.Equal([AppReason.OutcomeDisagrees], Codes(result));
        Assert.Equal(AppCompare.Disputed, result.Attempts[0].Assertions.Single(c => c.Name == Count).Result);
        Assert.False(result.Repair.Eligible);
        // It counts against its own go: a pass before it is held back, and a later go that went whole and passed settles it.
        var target = Candidate().Hosting(Feature, "go-1", "go-2");
        var after = Only(Judge(Feature, target, [Seen(Feature, target, "go-1"), Seen(Feature, target, "go-2").With(Count, a => a with { Outcome = AssertionOutcome.Failed })]));
        Assert.Equal((AppFact.Inconclusive, true), (after.State, after.Repair.Retry));
        Assert.Contains(AppReason.Unsuperseded, Codes(after));
        Assert.Equal(AppFact.Passed, Only(Judge(Feature, target, [Seen(Feature, target, "go-1").With(Count, a => a with { Outcome = AssertionOutcome.Failed }), Seen(Feature, target, "go-2")])).State);
    }

    [Fact]
    public void A_driver_that_reports_another_expectation_than_the_approved_one_is_not_gone_by()
    {
        // It was held to two bookings, which nobody approved, and saw two: by its own account everything held.
        var loose = Seen(Feature, Candidate(), "go-1").With(Count, a => a with { Expected = "2", Actual = "2", Outcome = AssertionOutcome.Held });

        var result = One(loose);

        Assert.Equal(AppFact.Inconclusive, result.State);
        Assert.Empty(result.Attempts);
        var rejected = Assert.Single(result.Rejected);
        Assert.Equal(("evidence-go-1", AppReason.ExpectedDiffers), (rejected.EvidenceId, rejected.Code));
        Assert.Contains("unchanged/json.count", rejected.Why);
        Assert.Contains("something else was expected at unchanged/json.count than the approved scenario says", result.Explanation);
    }

    // ---- everything the scenario expects, once, in order, and nothing else ----

    [Fact]
    public void An_assertion_left_out_is_never_a_pass()
    {
        var result = One(Seen(Feature, Candidate(), "go-1").Without(Count));

        Assert.Equal((AppFact.Inconclusive, AppEvidenceQuality.Unreliable), (result.State, result.Quality));
        Assert.Equal([AppReason.MissingAssertion], Codes(result));
        Assert.Contains("unchanged/json.count is not reported.", result.Explanation);
        Assert.Equal(AppCompare.Missing, result.Attempts[0].Assertions.Single(c => c.Name == Count).Result);
        Assert.Equal((false, AppRepairCode.Infrastructure, true), (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry));
        // One the driver says it didn't look at is no better.
        var unlooked = One(Seen(Feature, Candidate(), "go-1").With(Count, a => a with { Outcome = AssertionOutcome.NotObserved, Actual = "null" }));
        Assert.Equal(AppFact.Inconclusive, unlooked.State);
        Assert.Contains("unchanged/json.count wasn't looked at.", unlooked.Explanation);
    }

    [Fact]
    public void An_assertion_nobody_approved_is_refused_with_everything_else_the_go_says()
    {
        var e = Seen(Feature, Candidate(), "go-1");
        var added = e with { Assertions = [.. e.Assertions, new AppAssertion("unchanged", "json.verdict", 5, AssertionOutcome.Held, "\"passed\"", "\"passed\"")] };

        var result = One(added);

        Assert.Equal(AppFact.Inconclusive, result.State);
        Assert.Empty(result.Attempts);
        Assert.Equal(AppReason.UnexpectedAssertion, Assert.Single(result.Rejected).Code);
        Assert.Contains("It reports unchanged/json.verdict, which the approved scenario doesn't expect.", result.Explanation);
    }

    [Fact]
    public void Steps_done_in_another_order_than_the_approved_one_are_refused()
    {
        // The bookings were counted before the booking was asked for: what was seen is of another sequence.
        var e = Seen(Feature, Candidate(), "go-1");
        var swapped = e.With(Read, a => a with { Ordinal = 1 }).With(Count, a => a with { Ordinal = 2 }).With(Status, a => a with { Ordinal = 3 }).With(Code, a => a with { Ordinal = 4 });

        var result = One(swapped);

        Assert.Equal(AppFact.Inconclusive, result.State);
        Assert.Equal(AppReason.WrongOrder, Assert.Single(result.Rejected).Code);
        // The order things are kept or delivered in is not the order they were done in, and changes nothing.
        var kept = One(e with { Assertions = [.. e.Assertions.Reverse()] });
        Assert.Equal(AppFact.Passed, kept.State);
    }

    [Fact]
    public void A_result_delivered_twice_is_one_and_two_different_results_of_one_go_are_none()
    {
        var e = Seen(Feature, Candidate(), "go-1");

        // The same delivery again, also when it is said to have been observed at another moment.
        var again = One(e, e with { ObservedAt = At.AddMinutes(5) });
        Assert.Equal(AppFact.Passed, again.State);
        Assert.Single(again.Attempts);

        // One go that came with a pass and with a failure: neither is picked.
        var both = One(e, Seen(Feature, Candidate(), "go-1", (Count, "2")));
        Assert.Equal(AppFact.Inconclusive, both.State);
        Assert.Empty(both.Attempts);
        Assert.Equal([AppReason.DuplicateResult, AppReason.DuplicateResult], both.Rejected.Select(r => r.Code));

        // One evidence id under two goes is the same trouble.
        var shared = One(e, Seen(Feature, Candidate(), "go-2") with { EvidenceId = e.EvidenceId });
        Assert.Equal(AppFact.Inconclusive, shared.State);
        Assert.All(shared.Rejected, r => Assert.Equal(AppReason.DuplicateResult, r.Code));

        // And one thing reported twice inside one result is no evidence at all.
        var twice = One(e with { Assertions = [.. e.Assertions, e.Assertions[0] with { Ordinal = 9 }] });
        Assert.Equal(AppFact.Inconclusive, twice.State);
        Assert.Equal(AppReason.Unreadable, Assert.Single(twice.Rejected).Code);
    }

    [Fact]
    public void What_is_cut_short_has_something_after_it_or_is_of_an_unknown_version_is_no_evidence()
    {
        var good = Seen(Feature, Candidate(), "go-1");
        var json = good.ToJson().ToJsonString();
        JsonObject Node() => good.ToJson();
        string Changed(Action<JsonObject> change)
        {
            var node = Node();
            change(node);
            return node.ToJsonString();
        }
        (string Delivered, string Problem)[] table =
        [
            (json[..^25], FactProblem.NotJson),                                                 // the framing is incomplete
            (json + "{}", FactProblem.NotJson),                                                 // something follows the end
            (json + " passed", FactProblem.NotJson),
            ("", FactProblem.NotJson),
            (Changed(n => n["schema"] = 2), FactProblem.Newer),                                 // a version this LlamaTree doesn't know
            (Changed(n => n["schema"] = 0), FactProblem.Version),                               // a version there never was
            ("{\"completion\":\"complete\"," + json[1..], FactProblem.Duplicate),               // a property twice
            (Changed(n => n["assertions"]!.AsArray().Add(n["assertions"]![0]!.DeepClone())), FactProblem.Invalid),   // an id twice
            (Changed(n => n["verdict"] = "passed"), FactProblem.Unknown),                       // a driver has nowhere to say "passed"
            (Changed(n => n.Remove("cleanup")), FactProblem.Missing),
        ];
        foreach (var ((delivered, problem), i) in table.Select((t, i) => (t, i)))
        {
            // Known to the host as this scenario's go: the scenario can't be judged, and is never a pass.
            var placed = AppObservation.Read(delivered, "go-1", Scenario);
            Assert.True(placed.Evidence == null && placed.Problem == problem, $"Row {i}: {placed.Problem}: {placed.Why}");
            var result = Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate(), [placed])));
            Assert.True(result.State == AppFact.Inconclusive, $"Row {i}: {result.State}");
            Assert.Equal(AppReason.Unreadable, Assert.Single(result.Rejected).Code);

            // Of nobody knows which scenario, beside a whole go that passed: it is reported, and it counts against no scenario and no go.
            var loose = Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate(), [AppObservation.Read(delivered, "go-1"), Delivered(Seen(Feature, Candidate(), "go-2"))]));
            Assert.True(Only(loose).State == AppFact.Passed, $"Row {i}: {Only(loose).State}");
            Assert.Empty(Only(loose).Reasons);
            Assert.Equal(AppReason.Unreadable, Assert.Single(loose.Unplaced).Code);
        }
        // The control: the same text unchanged is read and passes.
        Assert.Equal(AppFact.Passed, Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate(), [AppObservation.Read(json, "go-1", Scenario)]))).State);
    }

    // ---- of exactly what was asked about ----

    [Fact]
    public void A_pass_reported_for_something_else_than_was_asked_about_says_nothing_of_it()
    {
        var other = Hex('9');
        (Func<AppEvidence, AppEvidence> Change, string State, string Code, string Moved)[] table =
        [
            (e => e with { RunId = "run2" }, AppFact.Pending, AppReason.Foreign, AppStale.Run),
            (e => e with { TaskId = "t4" }, AppFact.Pending, AppReason.Foreign, AppStale.Task),
            (e => e with { Purpose = CheckPurpose.Diagnostic }, AppFact.Pending, AppReason.Foreign, AppStale.Purpose),
            (e => e with { AttemptId = "a4" }, AppFact.Stale, AppReason.Stale, AppStale.Attempt),
            (e => e with { Commit = other }, AppFact.Stale, AppReason.Stale, AppStale.Commit),
            (e => e with { Tree = other }, AppFact.Stale, AppReason.Stale, AppStale.Tree),
            (e => e with { Base = other }, AppFact.Stale, AppReason.Stale, AppStale.Base),
            (e => e with { Target = other }, AppFact.Stale, AppReason.Stale, AppStale.Target),
            (e => e with { ScenarioVersion = 2 }, AppFact.Stale, AppReason.Stale, AppStale.Scenario),
            (e => e with { Spec = Sha("another scenario") }, AppFact.Stale, AppReason.Stale, AppStale.Spec),
            (e => e with { Driver = "browser" }, AppFact.Inconclusive, AppReason.NotRegistered, AppStale.Driver),
            (e => e with { DriverVersion = 2 }, AppFact.Inconclusive, AppReason.NotRegistered, AppStale.Driver),
            (e => e with { Profile = "booking-page-v1" }, AppFact.Inconclusive, AppReason.NotRegistered, AppStale.Profile),
            (e => e with { ProfileVersion = 2 }, AppFact.Inconclusive, AppReason.NotRegistered, AppStale.Profile),
            (e => e with { Environment = Sha("another environment") }, AppFact.Inconclusive, AppReason.NotRegistered, AppStale.Environment),
        ];
        foreach (var ((change, state, code, moved), i) in table.Select((t, i) => (t, i)))
        {
            // By its own account everything held.
            var result = One(change(Seen(Feature, Candidate(), "go-1")));
            Assert.True(result.State == state, $"Row {i} ({moved}): {result.State}");
            Assert.Empty(result.Attempts);
            var rejected = Assert.Single(result.Rejected);
            Assert.True(rejected.Code == code && rejected.Moved.Contains(moved), $"Row {i} ({moved}): {rejected.Code} {string.Join(",", rejected.Moved)}");
            Assert.Contains(rejected.Why, result.Explanation);
            Assert.False(result.Repair.Eligible);
            Assert.NotEqual(AppFact.Passed, Decide(Judge(Feature, Candidate(), [change(Seen(Feature, Candidate(), "go-1"))])).App);
        }
    }

    [Fact]
    public void A_go_the_host_did_not_start_and_a_result_under_another_scenarios_name_are_not_this_scenarios()
    {
        var e = Seen(Feature, Candidate(), "go-9");

        // The host says which goes it started: a result of any other is not of this.
        var started = Candidate().Hosting(Feature, "go-1", "go-2");
        var unknown = Only(Judge(Feature, started, [e]));
        Assert.Equal((AppFact.Pending, AppReason.Foreign), (unknown.State, Assert.Single(unknown.Rejected).Code));

        // The host started the go for this scenario, and what came back says it is of another.
        var renamed = Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate(), [AppObservation.Of(e with { Scenario = "invoices.total" }, "go-9", Scenario)]));
        Assert.Equal((AppFact.Pending, AppReason.Foreign), (Only(renamed).State, Assert.Single(Only(renamed).Rejected).Code));
        var relabelled = Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate(), [AppObservation.Of(e, "go-1", Scenario)]));
        Assert.Equal((AppFact.Pending, AppReason.Foreign), (Only(relabelled).State, Assert.Single(Only(relabelled).Rejected).Code));

        // A result of a scenario nobody asked about is kept apart, and the one asked about is still missing.
        var stray = Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate(), [Delivered(e with { Scenario = "invoices.total" })]));
        Assert.Equal(AppFact.Pending, Only(stray).State);
        Assert.Equal(AppReason.Foreign, Assert.Single(stray.Unplaced).Code);
    }

    // ---- the build that answered ----

    [Fact]
    public void Another_build_answering_blocks_and_is_never_a_defect_of_the_build_asked_about()
    {
        // An earlier build still answers: it accepts the overlap, which the build asked about may well not.
        var stale = Seen(Feature, Candidate(), "go-1", (Status, "201"), (Count, "2")) with { Observed = new AppObserved(Sha("an older process"), Built(Starts, "go-0")) };

        var result = One(stale);

        Assert.Equal((AppFact.Inconclusive, AppEvidenceQuality.Unreliable), (result.State, result.Quality));
        Assert.Equal([AppReason.KnownWrongBuild], Codes(result));
        Assert.True(result.Attempts[0].WrongBuild);
        // Nothing it saw is compared, so nothing it saw is a failure of the build asked about.
        Assert.Empty(result.Findings);
        Assert.All(result.Attempts[0].Assertions, c => Assert.Equal(AppCompare.NotCounted, c.Result));
        Assert.Equal((false, AppRepairCode.WrongBuild, true), (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry));
        Assert.Null(result.Fact.Assertion);
        Assert.Contains("another build of the application answered", result.Explanation);
        var decision = Decide(Judge(Feature, Candidate(), [stale]));
        Assert.Equal((AppFact.Inconclusive, NextAction.Recheck), (decision.App, decision.Next));
        // The same with everything seen as expected: no pass comes of another build either.
        Assert.Equal(AppFact.Inconclusive, One(Seen(Feature, Candidate(), "go-1") with { Observed = new AppObserved(Sha("an older process"), Built(Starts, "go-0")) }).State);
    }

    [Fact]
    public void A_build_or_a_process_that_was_not_observed_proves_nothing()
    {
        var e = Seen(Feature, Candidate(), "go-1");
        AppEvidence[] unproven = [e with { Observed = e.Observed with { Build = null } }, e with { Observed = e.Observed with { Process = null } }];
        foreach (var one in unproven)
        {
            var result = One(one);
            Assert.Equal(AppFact.Inconclusive, result.State);
            Assert.Equal([AppReason.TargetUnproven], Codes(result));
        }
        // Nor where the host itself didn't see what it built or which process it started for the go.
        foreach (var unseen in new[] { new AppObserved(e.Observed.Process, null), new AppObserved(null, e.Observed.Build) })
        {
            var blind = Candidate() with { Goes = [Hosted(Feature, Candidate(), "go-1", 1, v => v with { Process = unseen.Process, Build = unseen.Build })] };
            Assert.Equal((AppFact.Inconclusive, AppReason.TargetUnproven), (Only(Judge(Feature, blind, [e])).State, Assert.Single(Codes(Only(Judge(Feature, blind, [e]))))));
        }
    }

    // ---- a known failure and what is missing, both kept ----

    [Fact]
    public void A_mismatch_on_the_right_build_survives_what_else_is_missing()
    {
        // The booking was accepted (201), nothing more is reported, and what the go started is still running.
        var cut = Seen(Feature, Candidate(), "go-1", (Status, "201")).Without(Read).Without(Count) with { Cleanup = AppCleanup.Failed };

        var result = One(cut);

        // The mismatch is kept and shown. It is not gone by as a failure yet: the go that saw it left something behind, and a later whole go has to see it again.
        Assert.Equal((AppFact.Inconclusive, AppEvidenceQuality.Unreliable), (result.State, result.Quality));
        Assert.Equal([AppReason.FailedCleanup, AppReason.MissingAssertion, AppReason.Unsuperseded], Codes(result));
        Assert.Equal((false, true), (result.Repair.Eligible, result.Repair.Retry));
        var finding = Assert.Single(result.Findings);
        Assert.Equal((Status, "409", "201"), (finding.Name, finding.Expected, finding.Actual));
        Assert.Contains("unchanged/status is not reported.", result.Explanation);
        Assert.Contains("Something it started is known to be still there.", result.Explanation);
    }

    [Fact]
    public void What_was_started_not_being_put_away_keeps_a_pass_back()
    {
        foreach (var cleanup in new[] { AppCleanup.Failed, AppCleanup.Uncertain, AppCleanup.NotRun })
        {
            var result = One(Seen(Feature, Candidate(), "go-1") with { Cleanup = cleanup });
            Assert.Equal(AppFact.Inconclusive, result.State);
            Assert.Equal([AppReason.FailedCleanup], Codes(result));
            Assert.Equal((false, AppRepairCode.Infrastructure), (result.Repair.Eligible, result.Repair.Code));
        }
    }

    [Fact]
    public void What_a_go_needed_not_being_there_a_go_stopped_and_a_go_that_cant_be_relied_on_are_each_said()
    {
        var none = Seen(Feature, Candidate(), "go-1");
        var nothing = none with { Assertions = [.. none.Assertions.Select(a => a with { Outcome = AssertionOutcome.NotObserved, Actual = "null" })] };

        var unavailable = One(nothing with { Completion = AppCompletion.Unavailable, Cleanup = AppCleanup.NotRun, Observed = new AppObserved(null, null) });
        Assert.Equal((AppFact.Inconclusive, AppReason.UnsupportedEnvironment), (unavailable.State, Assert.Single(Codes(unavailable))));
        Assert.Equal(AppRepairCode.Infrastructure, unavailable.Repair.Code);

        var stopped = One(nothing with { Completion = AppCompletion.Interrupted });
        Assert.Equal(AppFact.Cancelled, stopped.State);
        Assert.Contains(AppReason.Interrupted, Codes(stopped));
        Assert.Equal((false, AppRepairCode.Cancelled, false), (stopped.Repair.Eligible, stopped.Repair.Code, stopped.Repair.Retry));

        var unreliable = One(none with { Completion = AppCompletion.Unreliable });
        Assert.Equal((AppFact.Inconclusive, AppReason.Unreliable), (unreliable.State, Assert.Single(Codes(unreliable))));
    }

    [Fact]
    public void A_required_scenario_this_machine_has_no_driver_for_stays_required_and_is_said_as_unsupported()
    {
        var unavailable = AppRequirement.Of([Feature.Spec], new Dictionary<string, int>());

        var judgment = Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate(), [], Availability: unavailable));

        var result = Only(judgment);
        Assert.True(result.Required);
        Assert.Equal((AppFact.Inconclusive, AppReason.UnsupportedEnvironment), (result.State, Assert.Single(Codes(result))));
        Assert.Equal((false, AppRepairCode.DriverUnavailable, false), (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry));
        Assert.Contains("The http driver is not installed on this machine", result.Explanation);
        Assert.True(Decide(judgment).Withholds(Withholding.Verified));
    }

    // ---- goes are kept apart ----

    [Fact]
    public void Passing_and_failing_on_one_build_is_for_a_person_and_no_go_is_picked()
    {
        var (passes, fails) = (Seen(Feature, Candidate(), "go-1"), Seen(Feature, Candidate(), "go-2", (Count, "2")));
        AppEvidence[][] orders = [[passes, fails], [fails, passes], [passes, fails, Seen(Feature, Candidate(), "go-3")], [Seen(Feature, Candidate(), "go-3"), fails, passes]];
        foreach (var order in orders)
        {
            var result = One(order);
            Assert.Equal((AppFact.Inconclusive, AppEvidenceQuality.Unreliable), (result.State, result.Quality));
            Assert.Contains(AppReason.Contradictory, Codes(result));
            Assert.Equal(order.Length, result.Attempts.Count);
            Assert.Equal((false, AppRepairCode.Contradictory, false), (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry));
            Assert.Contains("unchanged/json.count held in one go and failed in another on the result", result.Explanation);
            Assert.Contains("Neither go is picked", result.Explanation);
            Assert.Null(result.Key);
        }
        Assert.Equal(Said(Judge(Feature, Candidate(), orders[0])), Said(Judge(Feature, Candidate(), orders[1])));
    }

    [Fact]
    public void A_failure_may_be_given_to_repair_only_once_two_goes_of_their_own_saw_it()
    {
        var once = One(Seen(Feature, Candidate(), "go-1", (Count, "2")));
        Assert.Equal(AppFact.Failed, once.State);
        Assert.Equal((false, AppRepairCode.Repeat, true), (once.Repair.Eligible, once.Repair.Code, once.Repair.Retry));
        Assert.False(once.Fact.Eligible);
        Assert.Equal(NextAction.Review, Decide(Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1", (Count, "2"))])).Next);

        AppEvidence[] two = [Seen(Feature, Candidate(), "go-1", (Count, "2")), Seen(Feature, Candidate(), "go-2", (Count, "2"))];
        var twice = One(two);
        Assert.Equal((AppFact.Failed, AppEvidenceQuality.Complete), (twice.State, twice.Quality));
        Assert.Equal((true, AppRepairCode.Eligible), (twice.Repair.Eligible, twice.Repair.Code));
        Assert.Equal([Count], twice.Repair.Assertions);
        Assert.Equal(2, Assert.Single(twice.Findings).Seen);
        Assert.True(twice.Fact.Eligible);
        Assert.Equal(NextAction.Repair, Decide(Judge(Feature, Candidate(), two)).Next);

        // The second go was answered by the process that answered the first: no new go from a new fixture, and the two are one.
        var reused = Only(Judge(Feature, Candidate().Hosting(Feature, "go-1").Reusing(Feature, "go-2", "go-1"), [two[0], two[1] with { Observed = two[0].Observed }]));
        Assert.Equal(AppFact.Failed, reused.State);
        Assert.Contains(AppReason.ReusedProcess, Codes(reused));
        Assert.Equal((false, AppRepairCode.Repeat), (reused.Repair.Eligible, reused.Repair.Code));
    }

    [Fact]
    public void A_go_that_could_not_run_may_be_followed_by_a_new_go_and_both_are_kept()
    {
        var first = Seen(Feature, Candidate(), "go-1");
        var busy = first with
        {
            Assertions = [.. first.Assertions.Select(a => a with { Outcome = AssertionOutcome.NotObserved, Actual = "null" })],
            Completion = AppCompletion.Unavailable, Cleanup = AppCleanup.NotRun, Observed = new AppObserved(null, null),
        };

        var result = One(busy, Seen(Feature, Candidate(), "go-2"));

        Assert.Equal((AppFact.Passed, AppEvidenceQuality.Complete), (result.State, result.Quality));
        Assert.Equal([("go-1", AppFact.Inconclusive), ("go-2", AppFact.Passed)], result.Attempts.Select(a => (a.InvocationId, a.Outcome)));
        Assert.Equal([AppReason.UnsupportedEnvironment], Codes(result));

        // A pass that the first go's own process answered is no new go, and is no pass.
        var cleanup = first with { Cleanup = AppCleanup.Uncertain };
        var same = Only(Judge(Feature, Candidate().Hosting(Feature, "go-1").Reusing(Feature, "go-2", "go-1"), [cleanup, Seen(Feature, Candidate(), "go-2") with { Observed = first.Observed }]));
        Assert.Equal(AppFact.Inconclusive, same.State);
        Assert.Contains(AppReason.ReusedProcess, Codes(same));
    }

    [Fact]
    public void A_changed_candidate_is_new_evidence_and_what_came_before_is_kept()
    {
        var (earlier, later) = (Candidate(), Candidate(Hex('d'), Hex('3')));
        AppEvidence[] failed = [Seen(Feature, earlier, "go-1", (Count, "2")), Seen(Feature, earlier, "go-2", (Count, "2"))];

        // Asked about the new commit with only what was seen of the old one: nothing is taken over.
        var moved = Only(Judge(Feature, later, failed));
        Assert.Equal((AppFact.Stale, AppEvidenceQuality.None), (moved.State, moved.Quality));
        Assert.Empty(moved.Findings);
        Assert.Equal([AppReason.Stale, AppReason.Stale], moved.Rejected.Select(r => r.Code));
        Assert.Equal((false, AppRepairCode.Stale), (moved.Repair.Eligible, moved.Repair.Code));

        // With a go at the new commit it is judged by that, and the earlier goes are still there to be shown.
        var now = Only(Judge(Feature, later, [.. failed, Seen(Feature, later, "go-3")]));
        Assert.Equal(AppFact.Passed, now.State);
        Assert.Equal(["go-3"], now.Attempts.Select(a => a.InvocationId));
        Assert.Equal(["evidence-go-1", "evidence-go-2"], now.Rejected.Select(r => r.EvidenceId));

        // And what was seen of the earlier commit is still what it was, when that is what is asked about.
        Assert.Equal(AppFact.Failed, Only(Judge(Feature, earlier, [.. failed, Seen(Feature, later, "go-3")])).State);
    }

    // ---- the same facts, the same words ----

    [Fact]
    public void The_order_things_are_declared_and_delivered_in_changes_nothing()
    {
        var second = Pinned(s =>
        {
            s["id"] = "booking.adjacent";
            s["intent"] = AppIntent.Feature;
        });
        // The same scenario with what it expects of the reply written in another order.
        var written = Pinned(s =>
        {
            s["intent"] = AppIntent.Feature;
            s["steps"]![0]!["expect"] = JsonNode.Parse("""{ "json": { "code": "overlap" }, "status": 409 }""");
        });
        Assert.Equal(Feature.Identity, written.Identity);
        AppEvidence[] seen =
        [
            Seen(Feature, Candidate(), "go-1", (Status, "201"), (Count, "2")), Seen(Feature, Candidate(), "go-2", (Status, "201"), (Count, "2")),
            Seen(second, Candidate(), "go-3"), Seen(Feature, Candidate(Hex('d'), Hex('3')), "go-4"),
        ];
        AppJudgment Judged(IEnumerable<AppAsked> scenarios, IEnumerable<AppEvidence> delivered) =>
            Ask(new AppJudgeRequest(true, [.. scenarios], Candidate(), [.. delivered.Select(e => Delivered(e))]));

        var said = Said(Judged([new AppAsked(Feature), new AppAsked(second)], seen));

        Assert.Equal(said, Said(Judged([new AppAsked(second), new AppAsked(written)], seen.Reverse())));
        Assert.Equal(said, Said(Judged([new AppAsked(Feature), new AppAsked(second)], [seen[2], seen[0], seen[3], seen[1], seen[0]])));
        // What each go reports, in whatever order it is kept.
        Assert.Equal(said, Said(Judged([new AppAsked(second), new AppAsked(Feature)], seen.Select(e => e with { Assertions = [.. e.Assertions.OrderByDescending(a => a.Id, StringComparer.Ordinal)] }))));
        // And the decision made of it is the same too.
        Assert.Equal(Decide(Judged([new AppAsked(Feature), new AppAsked(second)], seen)).ToJson().ToJsonString(), Decide(Judged([new AppAsked(second), new AppAsked(Feature)], seen.Reverse())).ToJson().ToJsonString());
        Assert.Contains("booking.adjacent | passed", said);
        Assert.Contains("booking.overlap | failed", said);
    }

    [Fact]
    public void Two_scenarios_under_one_name_are_not_judged()
    {
        var judgment = Ask(new AppJudgeRequest(true, [new AppAsked(Feature), new AppAsked(Pinned(AppIntent.Refactor))], Candidate(), [Delivered(Seen(Feature, Candidate(), "go-1"))]));

        var result = Only(judgment);
        Assert.Equal((AppFact.Inconclusive, AppReason.DuplicateScenario), (result.State, Assert.Single(Codes(result))));
        Assert.False(result.Repair.Eligible);
    }

    [Fact]
    public void A_scenario_that_is_not_pinned_and_approved_has_no_evidence_that_can_be_of_it()
    {
        var unapproved = Feature with { Spec = Feature.Spec with { Authority = null } };

        var result = Only(Judge(unapproved, Candidate(), [Seen(Feature, Candidate(), "go-1")]));

        Assert.Equal((AppFact.Inconclusive, AppReason.NotApproved), (result.State, Assert.Single(Codes(result))));
        // Nor is anything judged of a target that is said by a short name.
        var shortly = Only(Judge(Feature, Candidate() with { Commit = "cccccccc" }, [Seen(Feature, Candidate(), "go-1")]));
        Assert.Equal((AppFact.Inconclusive, AppReason.TargetNotSaid), (shortly.State, Assert.Single(Codes(shortly))));
    }

    // ---- what a repair and an exception are given ----

    [Fact]
    public void An_optional_scenario_that_fails_warns_and_is_never_given_to_repair()
    {
        var optional = Pinned(s =>
        {
            s["intent"] = AppIntent.Feature;
            s["required"] = false;
        });
        AppEvidence[] two = [Seen(optional, Candidate(), "go-1", (Count, "2")), Seen(optional, Candidate(), "go-2", (Count, "2"))];

        var judgment = Judge(optional, Candidate(), two);

        var result = Only(judgment);
        Assert.Equal((AppFact.Failed, false, AppRepairCode.Optional), (result.State, result.Repair.Eligible, result.Repair.Code));
        Assert.False(result.Fact.Required);
        Assert.Equal(AppFact.NoneRequired, Decide(judgment).App);
    }

    [Fact]
    public void A_failures_key_is_of_the_scenario_everything_that_failed_and_the_commit_and_not_of_what_the_starting_commit_showed()
    {
        AppEvidence[] two = [Seen(Feature, Candidate(), "go-2", (Count, "2")), Seen(Feature, Candidate(), "go-1", (Count, "2"))];
        var judgment = Judge(Feature, Candidate(), two);
        var result = Only(judgment);

        // A digest of everything it is a judgment of: bounded however much failed, with the parts kept beside it to read.
        Assert.True(Canonical.IsDigest(result.Key), result.Key);
        Assert.Equal(result.Key, result.Fact.Key);
        Assert.Equal(
        [
            "scenario booking.overlap", "version 1", "specification " + Feature.Spec.Digest, "identity " + Feature.Identity, "unchanged/json.count",
            "result " + Result, "starting commit not looked at",
        ], result.KeyParts);
        // The same failure delivered in another order, or seen in one more go, is the same judgment.
        Assert.Equal(result.Key, Only(Judge(Feature, Candidate(), two.Reverse())).Key);
        Assert.Equal(result.Key, Only(Judge(Feature, Candidate(), [.. two, Seen(Feature, Candidate(), "go-3", (Count, "2"))])).Key);

        // An exception recorded for this very judgment covers it, and it is called an exception.
        var accepted = Decide(judgment, new LocalException(result.Key, "The count is fixed in the next change."));
        Assert.Equal(ResultLabel.Accepted, accepted.Label);
        Assert.False(accepted.Withholds(Withholding.Offer));

        // Every failing thing is in it, not the first alone: one more thing failing behind the same first one is another judgment.
        var first = Only(Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1", (Status, "201")), Seen(Feature, Candidate(), "go-2", (Status, "201"))]));
        var both = Judge(Feature, Candidate(), [Seen(Feature, Candidate(), "go-1", (Status, "201"), (Count, "2")), Seen(Feature, Candidate(), "go-2", (Status, "201"), (Count, "2"))]);
        Assert.Equal((Status, Status), (first.Fact.Assertion, Only(both).Fact.Assertion));
        Assert.NotEqual(first.Key, Only(both).Key);
        Assert.True(Decide(both, new LocalException(first.Key, "The status is known.")).Withholds(Withholding.Offer));

        // Another commit and another version of the scenario are each another judgment.
        var later = Candidate(Hex('d'), Hex('3'));
        var moved = Judge(Feature, later, [Seen(Feature, later, "go-1", (Count, "2")), Seen(Feature, later, "go-2", (Count, "2"))]);
        var second = Pinned(s => { s["intent"] = AppIntent.Feature; s["version"] = 2; });
        var reversioned = Only(Judge(second, Candidate(), [Seen(second, Candidate(), "go-1", (Count, "2")), Seen(second, Candidate(), "go-2", (Count, "2"))]));
        Assert.Equal(5, new[] { result.Key, first.Key, Only(both).Key, Only(moved).Key, reversioned.Key }.Distinct().Count());
        // The commit is apart from the failure itself: the same failure on another commit has the same stable key.
        Assert.Equal(result.StableKey, Only(moved).StableKey);
        Assert.Equal(4, new[] { result.StableKey, first.StableKey, Only(both).StableKey, reversioned.StableKey }.Distinct().Count());
        var old = Decide(moved, new LocalException(result.Key, "The count is fixed in the next change."));
        Assert.Equal(ResultLabel.ChecksPassed, old.Label);
        Assert.True(old.Withholds(Withholding.Offer));

        // What the starting commit showed is no part of it: a starting commit run later, or one that shows something else then, leaves an exception standing.
        // It is said beside the key, for whoever wants to bind an exception to it as well.
        AppEvidence[] failedBefore = [Seen(Feature, Starting(), "base-1", (Count, "2")), Seen(Feature, Starting(), "base-2", (Count, "2"))];
        // (The scenario is one written for this run: a failure that was there before is the change's then, and has a key.)
        AppJudgment Fresh(params AppEvidence[] before) => Ask(new AppJudgeRequest(true, [new AppAsked(Feature, true)], Candidate(), [.. two.Select(Delivered)], Starting(), [.. before.Select(Delivered)]));
        var existing = Fresh(failedBefore);
        var regression = Fresh(Seen(Feature, Starting(), "base-1"));
        Assert.Equal((AppFindingKind.Existing, AppFindingKind.New), (Assert.Single(Only(existing).Findings).Kind, Assert.Single(Only(regression).Findings).Kind));
        Assert.Single(new[] { result.Key, Only(existing).Key, Only(regression).Key }.Distinct());
        Assert.Single(new[] { result.StableKey, Only(existing).StableKey, Only(regression).StableKey }.Distinct());
        Assert.Contains($"starting commit {Starts} failed", Only(existing).KeyParts);
        Assert.Contains($"starting commit {Starts} passed", Only(regression).KeyParts);
        Assert.False(Decide(existing, new LocalException(Only(existing).Key, "It was there before this change.")).Withholds(Withholding.Offer));
        Assert.False(Decide(regression, new LocalException(Only(existing).Key, "It was there before this change.")).Withholds(Withholding.Offer));

        // However many things fail, and whatever they are called, the key is no longer.
        Assert.Equal(result.Key!.Length, Only(both).Key!.Length);
    }

    [Fact]
    public void A_scenario_that_is_held_back_is_said_to_whoever_writes_without_what_it_expects()
    {
        // A case held back is known by its name, as everywhere (AppCollection): nobody says of a scenario which collection it is in.
        var held = Pinned(s => { s["intent"] = AppIntent.Feature; s["id"] = "held.booking.overlap"; });
        Assert.Equal(AppCollection.Withheld, AppCollection.Of(held.Spec.Id));
        AppEvidence[] two = [Seen(held, Candidate(), "go-1", (Status, "201"), (Count, "2")), Seen(held, Candidate(), "go-2", (Status, "201"), (Count, "2"))];
        var judgment = Judge(held, Candidate(), two);
        var result = Only(judgment);
        Assert.Equal((AppCollection.Withheld, true), (result.Collection, result.Withheld));

        // The owner, a test designer and the host are given all of it.
        foreach (var role in new[] { AppActorRole.Owner, AppActorRole.TestDesigner, AppActorRole.Host })
            Assert.Equal(result.Fact, Assert.Single(judgment.For(role).Scenarios));
        Assert.Equal((Status, "409", "201"), (result.Fact.Assertion, result.Fact.Expected, result.Fact.Actual));

        // Whoever writes the change is given the state, how much failed and whether a repair may be given: under a name that says nothing.
        var redacted = Assert.Single(judgment.For(AppActorRole.Writer).Scenarios);
        Assert.Equal(result.Redacted, redacted);
        Assert.False(AppCollection.Given(result.Id, AppActorRole.Writer));
        Assert.Equal((AppFact.Failed, true, true), (redacted.State, redacted.Required, redacted.Eligible));
        Assert.Equal((null, null, null, null), (redacted.Assertion, redacted.Expected, redacted.Actual, redacted.Key));
        Assert.StartsWith("withheld-", redacted.Id);
        Assert.Equal("2 of the things it expects were not seen as expected, 2 of them not known to fail before this change. What it expects is held back from whoever writes the change.", redacted.Why);
        var told = redacted + "\n" + judgment.Explain(AppActorRole.Writer);
        foreach (var hidden in new[] { "held.", "booking", "overlap", "contained", "unchanged", "status", "json", "409", "201", "count", result.Key! })
            Assert.DoesNotContain(hidden, told);
        Assert.Equal($"A scenario that is held back ({redacted.Id}, required) failed. {redacted.Why}", judgment.Explain(AppActorRole.Writer));
        Assert.Equal(result.Explanation, judgment.Explain(AppActorRole.Owner));

        // The same scenario openly kept is given to whoever writes as it is.
        AppEvidence[] openly = [Seen(Feature, Candidate(), "go-1", (Status, "201"), (Count, "2")), Seen(Feature, Candidate(), "go-2", (Status, "201"), (Count, "2"))];
        var open = Judge(Feature, Candidate(), openly);
        Assert.Equal(Only(open).Fact, Assert.Single(open.For(AppActorRole.Writer).Scenarios));
        Assert.Equal(Only(open).Explanation, open.Explain(AppActorRole.Writer));
    }

    // ---- how what was seen is compared ----

    [Fact]
    public void What_each_driver_saw_is_compared_here_in_one_way()
    {
        (string Driver, string Id, string Expected, string Actual, string Result)[] table =
        [
            // A reply: by the one comparison there is.
            (AppDriverName.Http, "status", "409", "409", AppCompare.Held),
            (AppDriverName.Http, "status", "409", "\"409\"", AppCompare.Failed),
            // A reply always has a status, a page always has a number of matches: "null" there is nothing seen, never something seen that differs.
            (AppDriverName.Http, "status", "409", "null", AppCompare.NotObserved),
            (AppDriverName.Browser, "visible.1", """{"role":"alert"}""", "null", AppCompare.NotObserved),
            (AppDriverName.Browser, "absent.1", """{"role":"alert"}""", "null", AppCompare.NotObserved),
            (AppDriverName.Http, "json.count", "1", "1.0", AppCompare.Held),
            (AppDriverName.Http, "json.code", "\"overlap\"", "null", AppCompare.Failed),
            (AppDriverName.Http, "json.items", """{"items":[1,2],"order":"any"}""", "[2,1]", AppCompare.Held),
            (AppDriverName.Http, "json.items", """{"items":[1,2],"order":"exact"}""", "[2,1]", AppCompare.Failed),
            (AppDriverName.Http, "header.content-type", "\"application/json\"", "\"application/json\"", AppCompare.Held),
            // "null" that was seen, from a driver that says it tells the two apart (as every row here is), is a field that is there as null: it holds where null is expected, and fails where nothing is.
            (AppDriverName.Http, "json.code", """{"absent":true}""", "null", AppCompare.Failed),
            (AppDriverName.Http, "json.code", "null", "null", AppCompare.Held),
            (AppDriverName.Http, "json.code", """{"type":"null"}""", "null", AppCompare.Held),
            (AppDriverName.Http, "json.code", """{"absent":true}""", "\"overlap\"", AppCompare.Failed),
            // What a step keeps: a text or a number.
            (AppDriverName.Http, "capture.id", """{"field":"id"}""", "\"b-1\"", AppCompare.Held),
            (AppDriverName.Http, "capture.id", """{"field":"id"}""", "7", AppCompare.Held),
            (AppDriverName.Http, "capture.id", """{"field":"id"}""", "null", AppCompare.NotObserved),
            (AppDriverName.Http, "capture.id", """{"field":"id"}""", "[1]", AppCompare.Failed),
            // A page: how many things matched.
            (AppDriverName.Browser, "visible.1", """{"contains":"overlap","role":"status"}""", "1", AppCompare.Held),
            // Visible, with no count said, is exactly one thing: three alerts are not the alert.
            (AppDriverName.Browser, "visible.1", """{"contains":"overlap","role":"status"}""", "3", AppCompare.Failed),
            (AppDriverName.Browser, "visible.1", """{"contains":"overlap","role":"status"}""", "1.0", AppCompare.Held),
            (AppDriverName.Browser, "visible.2", """{"count":2,"role":"listitem"}""", "2.0", AppCompare.Held),
            (AppDriverName.Browser, "visible.2", """{"count":2,"role":"listitem"}""", "1.5", AppCompare.NotComparable),
            (AppDriverName.Browser, "visible.1", """{"contains":"overlap","role":"status"}""", "0", AppCompare.Failed),
            (AppDriverName.Browser, "visible.2", """{"count":1,"role":"listitem"}""", "1", AppCompare.Held),
            (AppDriverName.Browser, "visible.2", """{"count":1,"role":"listitem"}""", "2", AppCompare.Failed),
            (AppDriverName.Browser, "absent.1", """{"role":"alert"}""", "0", AppCompare.Held),
            (AppDriverName.Browser, "absent.1", """{"role":"alert"}""", "1", AppCompare.Failed),
            (AppDriverName.Browser, "visible.1", """{"role":"alert"}""", "true", AppCompare.NotComparable),
            (AppDriverName.Browser, "visible.1", """{"role":"alert"}""", "\"overlap\"", AppCompare.NotComparable),
            // A window: a control's value, and whether it is there to see.
            (AppDriverName.Desktop, "value.BookingResult", "\"overlap\"", "\"overlap\"", AppCompare.Held),
            (AppDriverName.Desktop, "value.BookingResult", "\"overlap\"", "\"Overlap\"", AppCompare.Failed),
            (AppDriverName.Desktop, "visible.BookingList", "true", "true", AppCompare.Held),
            (AppDriverName.Desktop, "hidden.BookingError", "true", "false", AppCompare.Failed),
        ];
        foreach (var ((driver, id, expected, actual, result), i) in table.Select((t, i) => (t, i)))
            Assert.True(AppJudge.Compare(driver, id, expected, actual, says: true) == result, $"Row {i}: {driver} {id} {expected} against {actual} is {AppJudge.Compare(driver, id, expected, actual, says: true)}");

        // What was looked for and was not there (the evidence says so itself) is compared as nothing being there.
        (string Driver, string Id, string Expected, string Result)[] notThere =
        [
            (AppDriverName.Http, "json.code", """{"absent":true}""", AppCompare.Held),
            (AppDriverName.Http, "json.code", "null", AppCompare.Failed),
            (AppDriverName.Http, "json.code", """{"type":"null"}""", AppCompare.Failed),
            (AppDriverName.Http, "json.code", "\"overlap\"", AppCompare.Failed),
            (AppDriverName.Http, "header.retry-after", """{"absent":true}""", AppCompare.Held),
            (AppDriverName.Desktop, "value.BookingResult", """{"absent":true}""", AppCompare.Held),
            // Where there is always something, nothing was seen, whatever is said of it.
            (AppDriverName.Http, "status", "409", AppCompare.NotObserved),
            (AppDriverName.Http, "capture.id", """{"field":"id"}""", AppCompare.NotObserved),
            (AppDriverName.Browser, "absent.1", """{"role":"alert"}""", AppCompare.NotObserved),
        ];
        foreach (var (driver, id, expected, result) in notThere)
            Assert.True(AppJudge.Compare(driver, id, expected, "null", absent: true, says: true) == result, $"{driver} {id} {expected} against nothing there is {AppJudge.Compare(driver, id, expected, "null", absent: true, says: true)}");
    }

    [Fact]
    public void A_field_that_is_not_there_and_one_that_is_null_are_each_judged_as_what_the_evidence_says_it_was()
    {
        // Evidence says which it was: looked for and not there ("absent"), or there as null. Each is compared as what it is,
        // so a scenario that expects one of the two holds for that one and fails for the other, like anything else.
        (string Expects, bool Absent)[] ways = [("""{ "absent": true }""", true), ("null", false), ("""{ "type": "null" }""", false)];
        foreach (var (expects, wantsAbsent) in ways)
        {
            var pinned = Pinned(s =>
            {
                s["intent"] = AppIntent.Feature;
                s["steps"]![0]!["expect"] = JsonNode.Parse($$"""{ "status": 201, "json": { "code": {{expects}} } }""");
            });
            AppEvidence Go(string go, bool absent, string outcome = AssertionOutcome.Held) =>
                Seen(pinned, Candidate(), go, (Code, "null")).With(Code, a => a with { Outcome = outcome, Absent = absent });

            // Nothing is in the way of judging it, before a go or after one.
            Assert.Equal((AppFact.Pending, AppRepairCode.Pending), (Only(Judge(pinned, Candidate(), [])).State, Only(Judge(pinned, Candidate(), [])).Repair.Code));
            var holds = Only(Judge(pinned, Candidate(), [Go("go-1", wantsAbsent)]));
            Assert.True(holds.State == AppFact.Passed, $"{expects}, as expected: {holds.State} {holds.Explanation}");
            // The other of the two fails, whatever the driver calls it, and after two goes it is a writer's.
            var fails = Only(Judge(pinned, Candidate(), [Go("go-1", !wantsAbsent), Go("go-2", !wantsAbsent)]));
            Assert.True(fails.State == AppFact.Failed, $"{expects}, the other: {fails.State} {fails.Explanation}");
            Assert.Equal((Code, true), (fails.Fact.Assertion, fails.Repair.Eligible));
            // And it is shown as what it was: "absent" is not "null".
            var finding = Assert.Single(fails.Findings);
            Assert.Equal(wantsAbsent ? "null" : "absent", finding.Actual);
            Assert.Contains(wantsAbsent ? "and null was seen" : "and absent was seen", fails.Explanation);
            Assert.Contains(fails.Attempts[0].Assertions, c => c.Name == Code && c.Actual == (wantsAbsent ? "null" : "absent") && c.Result == AppCompare.Failed);
            // One go that says it wasn't there and one that says it was null are two goes that don't agree.
            var both = Only(Judge(pinned, Candidate(), [Go("go-1", true), Go("go-2", false)]));
            Assert.Equal(AppFact.Inconclusive, both.State);
            Assert.Contains(AppReason.Contradictory, Codes(both));
            // From a driver that doesn't say it tells the two apart (the evidence's own word) a null is neither, whatever it calls it: no pass, and no failure for a writer.
            var unsaid = Only(Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], Candidate(), [Unmarked(Go("go-1", false)), Unmarked(Go("go-2", false))])));
            Assert.True(unsaid.State == AppFact.Inconclusive, $"{expects}, nothing said: {unsaid.State}");
            Assert.Contains(AppReason.NotComparable, Codes(unsaid));
            Assert.Empty(unsaid.Findings);
            Assert.All(unsaid.Attempts, a => Assert.Equal(AppCompare.NotComparable, a.Assertions.Single(c => c.Name == Code).Result));
            // And "absent" from such a driver is not whole evidence: the record refuses it, and nothing of that delivery is gone by.
            var marked = Only(Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], Candidate(), [Unmarked(Go("go-1", true))])));
            Assert.Equal((AppFact.Inconclusive, AppReason.Unreadable), (marked.State, Assert.Single(marked.Rejected).Code));
            Assert.Empty(marked.Attempts);
            // Something that is there where nothing or null is expected fails as before.
            var there = Only(Judge(pinned, Candidate(), [Seen(pinned, Candidate(), "go-1", (Code, "\"overlap\"")), Seen(pinned, Candidate(), "go-2", (Code, "\"overlap\""))]));
            Assert.Equal((AppFact.Failed, Code, true), (there.State, there.Fact.Assertion, there.Repair.Eligible));
        }

        var absent = Pinned(s =>
        {
            s["intent"] = AppIntent.Feature;
            s["steps"]![0]!["expect"] = JsonNode.Parse("""{ "status": 201, "json": { "code": { "absent": true } } }""");
        });
        var said = Seen(absent, Candidate(), "go-1", (Code, "null")).With(Code, a => a with { Absent = true });
        // It is part of what the evidence says: the same delivery without it is another delivery, and one go with both is one go with two results.
        Assert.NotEqual(said.Fingerprint, said.With(Code, a => a with { Absent = false }).Fingerprint);
        var twice = Only(Judge(absent, Candidate(), [said, said.With(Code, a => a with { Absent = false, Outcome = AssertionOutcome.Failed })]));
        Assert.Equal(AppFact.Inconclusive, twice.State);
        Assert.All(twice.Rejected, r => Assert.Equal(AppReason.DuplicateResult, r.Code));
        // Not there, and something seen all the same, is not whole evidence: nothing of it is gone by.
        var both2 = Only(Judge(absent, Candidate(), [Seen(absent, Candidate(), "go-1", (Code, "\"overlap\"")).With(Code, a => a with { Absent = true })]));
        Assert.Equal((AppFact.Inconclusive, AppReason.Unreadable), (both2.State, Assert.Single(both2.Rejected).Code));
        Assert.Empty(both2.Attempts);
        // A reply with no status is still no reply, whatever is said of it: nothing of that step was seen.
        var silent = Only(Judge(absent, Candidate(), [said.With(Status, a => a with { Actual = "null", Outcome = AssertionOutcome.Failed, Absent = true })]));
        Assert.Equal(AppFact.Inconclusive, silent.State);
        Assert.Contains(AppReason.MissingAssertion, Codes(silent));
        Assert.Empty(silent.Findings);
    }

    [Fact]
    public void A_page_and_a_window_are_judged_by_what_their_own_drivers_saw()
    {
        var page = Pinned(AppSpecs.Page());
        var window = Pinned(AppSpecs.Window());
        // Every count and value as the scenario wants it.
        var onPage = Seen(page, Candidate(), "go-1", ("book/visible.1", "1"), ("again/visible.1", "1"), ("again/visible.2", "1"), ("again/absent.1", "0"), ("look/visible.1", "1"));
        var honest = onPage with { Assertions = [.. onPage.Assertions.Select(a => a with { Outcome = AssertionOutcome.Held })] };
        Assert.Equal(AppFact.Pending, Only(Judge(page, Candidate(), [honest])).State);   // a bug fix: the starting commit is still to be seen
        Assert.Equal([AppFact.Passed], Only(Judge(page, Candidate(), [honest])).Attempts.Select(a => a.Outcome));
        // Two rows after reloading, where one is expected.
        var two = Only(Judge(page, Candidate(), [honest.With("again/visible.2", a => a with { Actual = "2" })]));
        Assert.Equal((AppFact.Failed, "again/visible.2", "2"), (two.State, two.Fact.Assertion, two.Fact.Actual));

        Assert.Equal([AppFact.Passed], Only(Judge(window, Candidate(), [Seen(window, Candidate(), "go-1")])).Attempts.Select(a => a.Outcome));
        var shown = Only(Judge(window, Candidate(), [Seen(window, Candidate(), "go-1", ("again/hidden.BookingError", "false"))]));
        Assert.Equal((AppFact.Failed, "again/hidden.BookingError"), (shown.State, shown.Fact.Assertion));
        // What a page showed is never evidence of a window's scenario.
        var crossed = Only(Judge(window, Candidate(), [honest with { Scenario = window.Spec.Id, Spec = window.Spec.Digest }]));
        Assert.Empty(crossed.Attempts);
        Assert.NotEqual(AppFact.Passed, crossed.State);
    }

    // ---- in words ----

    [Fact]
    public void Every_judgment_and_what_a_repair_may_be_given_is_explained_in_the_same_words_each_time()
    {
        const string head = "booking.overlap version 1 (feature, required)";
        var short12 = Result[..12];

        // A pass: what it rests on.
        Assert.Equal($"{head} passed on the candidate {short12}. All 4 things it expects were seen on the build that was asked about and compared here with what was approved, in 1 go that went to the end and put away what was started. Nothing failed: there is nothing to repair.",
            One(Seen(Feature, Candidate(), "go-1")).Explanation);

        // A failure seen once, then twice: what failed, with what was expected and seen, and why a repair may or may not be given.
        const string failure = "At unchanged/json.count the approved scenario expects 1 and 2 was seen";
        Assert.Equal($"{head} failed on the candidate {short12}. {failure}, in 1 go: what the commit the run started from shows of it is not known: it was not asked about. No repair is started yet: the failure was seen in one go. It has to be seen again, in a new go from a new fixture, before a writer is given it.",
            One(Seen(Feature, Candidate(), "go-1", (Count, "2"))).Explanation);
        AppEvidence[] two = [Seen(Feature, Candidate(), "go-1", (Count, "2")), Seen(Feature, Candidate(), "go-2", (Count, "2"))];
        Assert.Equal($"{head} failed on the candidate {short12}. {failure}, in 2 goes: what the commit the run started from shows of it is not known: it was not asked about. A bounded repair may be given it: unchanged/json.count failed on the build that was asked about, in two goes of their own, and the change owes it.",
            One(two).Explanation);
        Assert.Contains("The app doesn't do what the required scenario booking.overlap expects: at unchanged/json.count, expected 1 and saw 2. 1 of 1 failures not known before this change (unchanged/json.count). A bounded repair may be given it: unchanged/json.count failed on the build that was asked about, in two goes of their own, and the change owes it.",
            Decide(Judge(Feature, Candidate(), two)).Notes);

        // Another build answering: which, and that nothing is decided.
        var stale = Seen(Feature, Candidate(), "go-1", (Count, "2")) with { Observed = new AppObserved(Sha("an older process"), Built(Starts, "go-0")) };
        Assert.Equal($"{head} couldn't be judged on the candidate {short12}. In the go go-1 on the result: The build that answered ({Built(Starts, "go-0")[..19]}) is not the one the host built for this go ({Built(Result, "go-1")[..19]}): another build of the application answered. Nothing it showed counts for or against the build asked about, and nothing is decided until that one is run. No repair is started: another build answered, which shows nothing of the one asked about. The scenario is to be run again, in a new go, against the build that was asked about.",
            One(stale).Explanation);

        // Goes that don't agree: neither is picked.
        Assert.Equal($"{head} couldn't be judged on the candidate {short12}. unchanged/json.count held in one go and failed in another on the result, on the same build and the same scenario. Neither go is picked: a person has to look at why they differ. No repair is started: the goes don't agree, and a person has to look at why before anyone is asked to change the code.",
            One(Seen(Feature, Candidate(), "go-1"), two[1]).Explanation);

        // A refactor: what is new and what was there before, each for itself.
        var refactor = Pinned(AppIntent.Refactor);
        var judged = Only(Judge(refactor, Candidate(), [Seen(refactor, Candidate(), "go-1", (Status, "201"), (Count, "2")), Seen(refactor, Candidate(), "go-2", (Status, "201"), (Count, "2"))],
            [Seen(refactor, Starting(), "base-1", (Status, "201")), Seen(refactor, Starting(), "base-2", (Status, "201"))]));
        Assert.Equal($"booking.overlap version 1 (refactor, required) failed on the candidate {short12}. "
            + "At contained/status the approved scenario expects 409 and 201 was seen, in 2 goes: it failed on the commit the run started from too (201 was seen there). "
            + "At unchanged/json.count the approved scenario expects 1 and 2 was seen, in 2 goes: new with this change: it held on the commit the run started from. "
            + "A bounded repair may be given it: unchanged/json.count failed on the build that was asked about, in two goes of their own, and the change owes it.", judged.Explanation);
        Assert.Equal("1 of 2 failures not known before this change (unchanged/json.count). " + judged.Repair.Why, judged.Fact.Why);
    }
}
