using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What the eighth review of judging application evidence found (round 11 of A7 of LT-244-P56-01): a bug fix passed
/// by a starting commit that merely did not start, what to do next said in no one value, a count of rounds shared by
/// every scenario, a go that never became ready standing against a pass for good, a failure after troubled goes never
/// given its second go, a pass that rests on goes set aside looking like any pass, a mask masked again, look-alike
/// masks, a text scan run on JSON that parsed, and evidence that was built by hand.
/// </summary>
public class EngineeringApplicationJudgmentEighthReviewTests
{
    private static readonly AppPinned Feature = Pinned(AppIntent.Feature), BugFix = Pinned(AppIntent.BugFix), Refactor = Pinned(AppIntent.Refactor);

    private static AppJudgment Asked(AppPinned pinned, AppTarget target, IEnumerable<AppObservation> seen, AppTarget? starting = null, IEnumerable<AppObservation>? before = null, bool fresh = false,
        int rounds = 0, Func<AppJudgeRequest, AppJudgeRequest>? with = null)
    {
        var request = new AppJudgeRequest(true, [new AppAsked(pinned, fresh, rounds)], target with { Goes = target.Goes ?? [] }, [.. seen],
            starting == null ? null : starting with { Goes = starting.Goes ?? [] }, starting == null ? null : [.. before ?? []]);
        return Ask(with == null ? request : with(request));
    }

    private static IEnumerable<AppObservation> D(params AppEvidence[] e) => e.Select(Delivered);

    private static (bool Eligible, string Code, bool Retry) Repair(AppScenarioResult result) => (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry);

    private static readonly (bool, string, bool) Person = (false, AppRepairCode.NeedsPerson, false), Disagree = (false, AppRepairCode.Contradictory, false);

    private static AppGoSetAside Owner(string go, string decision = "decision-7", string why = "looked at it") => new(go, AppAuthorityRole.Owner, decision, why);

    private static AppObservation Junk(string go) => AppObservation.Read("{ not json", go, Scenario);

    // ---- 1: a bug fix whose starting commit did not start ----

    [Fact]
    public void A_bug_fix_whose_starting_commit_only_did_not_start_is_a_persons_and_passes_by_the_owners_recorded_decision_alone()
    {
        foreach (var trouble in new[] { AppHostTrouble.NotReady, AppHostTrouble.Ended })
        {
            var b = Starting().Troubled(BugFix, "base-1", trouble, 1).Troubled(BugFix, "base-2", trouble, 2);
            var t = Candidate().Go(BugFix, "go-1", 5);
            var seen = D(Seen(BugFix, t, "go-1")).ToList();
            // Nothing that is expected was ever seen to fail there: an old commit that can't start for a reason of its own would look just so.
            var r = Only(Asked(BugFix, t, seen, b, []));
            Assert.Equal((AppFact.Inconclusive, Person, AppNext.AskPerson), (r.State, Repair(r), r.Next));
            Assert.Contains(AppReason.BugNotRun, Codes(r));
            Assert.Contains("base-1", Assert.Single(r.Reasons, x => x.Code == AppReason.BugNotRun).Why);
            // What held on the result is shown as it was.
            Assert.Equal(AppFact.Passed, Assert.Single(r.Attempts).Outcome);
            Assert.NotNull(r.Fact.Why);
            // However often whoever asks comes back.
            Assert.Equal(AppNext.AskPerson, Only(Asked(BugFix, t, seen, b, [], rounds: 100)).Next);

            // The person the run is for says it is the bug, by a decision the run recorded, of this scenario at this starting commit: then it is a pass, and says so.
            var by = new AppStartDidNotRun(Scenario, BugFix.Identity, b.Commit, AppAuthorityRole.Owner, "decision-9", "the old build needs a library that is gone, which is the bug");
            var ok = Only(Asked(BugFix, t, seen, b, [], with: q => q with { StartDidNotRun = [by] }));
            Assert.Equal((AppFact.Passed, AppNext.Nothing), (ok.State, ok.Next));
            Assert.Contains("decision-9", ok.Fact.Why);
            Assert.Contains("decision-9", ok.Summary);
            Assert.Contains("did not start", ok.Summary);
            Assert.Contains(AppReason.BugNotRun, Codes(ok));
            Assert.Contains("decision-9", ok.Explanation);
            // Nobody else's word does it, nor one with no decision, nor one of another scenario, of the scenario with something else to run with, or of another commit: and that it was tried is said.
            foreach (var (what, not) in new[]
            {
                ("a test designer", by with { Role = AppAuthorityRole.TestDesigner }), ("no decision", by with { DecisionId = "" }), ("a decision with a blank", by with { DecisionId = "decision 9" }),
                ("another scenario", by with { Scenario = "booking.other" }), ("another identity", by with { Identity = Feature.Identity }), ("another commit", by with { Commit = Result }),
            })
            {
                var no = Only(Asked(BugFix, t, seen, b, [], with: q => q with { StartDidNotRun = [not] }));
                Assert.True((AppFact.Inconclusive, Person, AppNext.AskPerson) == (no.State, Repair(no), no.Next), $"{what}: {no.State} {no.Repair.Code} {no.Next}");
            }
            var tried = Only(Asked(BugFix, t, seen, b, [], with: q => q with { StartDidNotRun = [by with { Role = "writer" }] }));
            Assert.Contains("only that person", string.Join(" ", tried.Reasons.Where(x => x.Code == AppReason.BugNotRun).Select(x => x.Why)));
            // A decision is of a bug fix whose starting commit did not start, and changes nothing anywhere else.
            var failing = Candidate().Go(BugFix, "go-1", 5).Go(BugFix, "go-2", 6);
            var still = Only(Asked(BugFix, failing, D(Seen(BugFix, failing, "go-1", (Count, "2")), Seen(BugFix, failing, "go-2", (Count, "2"))), b, [], with: q => q with { StartDidNotRun = [by] }));
            Assert.Equal(AppFact.Failed, still.State);
            Assert.Null(still.Rests);

            // A feature is held to the result alone, and a refactor's scenario describes nothing that was there to keep: as they were.
            var feature = Only(Asked(Feature, Candidate().Go(Feature, "go-1", 5), D(Seen(Feature, Candidate(), "go-1")), Starting().Troubled(Feature, "base-1", trouble, 1).Troubled(Feature, "base-2", trouble, 2), []));
            Assert.Equal((AppFact.Passed, AppNext.Nothing), (feature.State, feature.Next));
            Assert.Null(feature.Fact.Why);
            var refactor = Only(Asked(Refactor, Candidate().Go(Refactor, "go-1", 5), D(Seen(Refactor, Candidate(), "go-1")), Starting().Troubled(Refactor, "base-1", trouble, 1).Troubled(Refactor, "base-2", trouble, 2), []));
            Assert.Contains(AppReason.BaselineFailing, Codes(refactor));

            // One such go is no "did not run before" (two, one after the other, are): the starting commit is run again.
            var once = Starting().Troubled(BugFix, "base-1", trouble, 1);
            var one = Only(Asked(BugFix, t, seen, once, []));
            Assert.DoesNotContain(AppReason.BugNotRun, Codes(one));
            Assert.Equal((AppFact.Inconclusive, AppNext.RunStarting), (one.State, one.Next));
            var oneRefactor = Only(Asked(Refactor, Candidate().Go(Refactor, "go-1", 5), D(Seen(Refactor, Candidate(), "go-1")), Starting().Troubled(Refactor, "base-1", trouble, 1), []));
            Assert.DoesNotContain(AppReason.BaselineFailing, Codes(oneRefactor));
            Assert.Equal(AppNext.RunStarting, oneRefactor.Next);
            // Nor does a person's decision make one go two.
            Assert.NotEqual(AppFact.Passed, Only(Asked(BugFix, t, seen, once, [], with: q => q with { StartDidNotRun = [by] })).State);
        }
        // A bug fix whose scenario was seen to fail before, and holds now, is the pass it was: nobody is asked.
        var was = Starting().Go(BugFix, "base-1", 1).Go(BugFix, "base-2", 2);
        var now = Candidate().Go(BugFix, "go-1", 5);
        var shown = Only(Asked(BugFix, now, D(Seen(BugFix, now, "go-1")), was, D(Seen(BugFix, was, "base-1", (Count, "2")), Seen(BugFix, was, "base-2", (Count, "2")))));
        Assert.Equal((AppFact.Passed, AppNext.Nothing), (shown.State, shown.Next));
        Assert.Null(shown.Fact.Why);
        Assert.Equal("Everything it expects was seen.", shown.Summary);
    }

    // ---- 2: what to do next, in one value ----

    [Fact]
    public void What_is_done_next_is_one_value_that_tells_running_the_result_running_the_starting_commit_waiting_a_person_nothing_more_and_a_repair_apart()
    {
        var all = new List<AppScenarioResult>();
        AppScenarioResult Next(string expected, AppScenarioResult r)
        {
            all.Add(r);
            Assert.True(r.Next == expected, $"expected {expected}: {r.Next} ({r.State}, {r.Repair.Code}, retry {r.Repair.Retry}) {r.Explanation}");
            return r;
        }
        var one = Candidate().Go(Feature, "go-1", 1);
        var two = one.Go(Feature, "go-2", 2);
        Next(AppNext.Nothing, Only(Asked(Feature, one, D(Seen(Feature, one, "go-1")))));
        Next(AppNext.RunResult, Only(Asked(Feature, one, D(Seen(Feature, one, "go-1", (Count, "2"))))));
        Next(AppNext.Repair, Only(Asked(Feature, two, D(Seen(Feature, two, "go-1", (Count, "2")), Seen(Feature, two, "go-2", (Count, "2"))))));
        Next(AppNext.AskPerson, Only(Asked(Feature, two, D(Seen(Feature, two, "go-1", (Count, "2")), Seen(Feature, two, "go-2")))));
        // Nothing was started yet: a go at the result. A go the host lists and nothing delivered of it yet: that is waited for.
        Next(AppNext.RunResult, Only(Asked(Feature, Candidate(), [])));
        Next(AppNext.Wait, Only(Asked(Feature, one, [])));

        // "The starting commit first" and "nothing more to run" had one repair code and one Retry between them.
        var down = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1).Troubled(Feature, "go-2", AppHostTrouble.Ended, 2);
        var ask = Next(AppNext.RunStarting, Only(Asked(Feature, down, [])));
        var bug = Candidate().Go(BugFix, "go-1", 3);
        var held = Starting().Go(BugFix, "base-1", 1);
        var final = Next(AppNext.Nothing, Only(Asked(BugFix, bug, D(Seen(BugFix, bug, "go-1")), held, D(Seen(BugFix, held, "base-1")))));
        Assert.Equal((Repair(ask), AppReason.BugNotShown), (Repair(final), Assert.Single(Codes(final))));
        Next(AppNext.RunStarting, Only(Asked(BugFix, bug, D(Seen(BugFix, bug, "go-1")))));
        // What fails as it failed before, for a refactor: nothing more.
        var before = Starting().Go(Refactor, "base-1", 1).Go(Refactor, "base-2", 2);
        var after = Candidate().Go(Refactor, "go-1", 3).Go(Refactor, "go-2", 4);
        Next(AppNext.Nothing, Only(Asked(Refactor, after, D(Seen(Refactor, after, "go-1", (Count, "2")), Seen(Refactor, after, "go-2", (Count, "2"))), before, D(Seen(Refactor, before, "base-1", (Count, "2")), Seen(Refactor, before, "base-2", (Count, "2"))))));
        // A scenario nothing is judged of is for whoever set it up.
        Next(AppNext.AskPerson, Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], one, [], Approved: []))));

        // Every answer that asks for another go is bounded by the count of whoever asks, the one for this scenario; and what asks for none is what it was.
        foreach (var (wants, again) in new (string, Func<int, AppScenarioResult>)[]
        {
            (AppNext.RunResult, n => Only(Asked(Feature, one, D(Seen(Feature, one, "go-1", (Count, "2"))), rounds: n))),
            (AppNext.RunResult, n => Only(Asked(Feature, Candidate(), [], rounds: n))),
            (AppNext.Wait, n => Only(Asked(Feature, one, [], rounds: n))),
            (AppNext.RunStarting, n => Only(Asked(Feature, down, [], rounds: n))),
            (AppNext.RunStarting, n => Only(Asked(BugFix, bug, D(Seen(BugFix, bug, "go-1")), rounds: n))),
            (AppNext.RunStarting, n => Only(Asked(Refactor, after, D(Seen(Refactor, after, "go-1", (Count, "2")), Seen(Refactor, after, "go-2", (Count, "2"))), rounds: n))),
        })
        {
            Next(wants, again(AppJudge.MostRounds - 1));
            var ended = Next(AppNext.AskPerson, again(AppJudge.MostRounds));
            Assert.Equal(Person, Repair(ended));
            Assert.NotEqual(AppFact.Pending, ended.State);
        }
        Next(AppNext.Nothing, Only(Asked(BugFix, bug, D(Seen(BugFix, bug, "go-1")), held, D(Seen(BugFix, held, "base-1")), rounds: 100)));
        Next(AppNext.Nothing, Only(Asked(Feature, one, D(Seen(Feature, one, "go-1")), rounds: 100)));
        Next(AppNext.Repair, Only(Asked(Feature, two, D(Seen(Feature, two, "go-1", (Count, "2")), Seen(Feature, two, "go-2", (Count, "2"))), rounds: 100)));

        // Goes that were each stopped: run again, and at Patience a person's. Never "cancelled" for ever.
        AppScenarioResult Stopped(int n)
        {
            var u = Candidate();
            var seen = new List<AppEvidence>();
            for (var i = 1; i <= n; i++) { u = u.Go(Feature, $"go-{i}", i); seen.Add(Seen(Feature, u, $"go-{i}") with { Completion = AppCompletion.Interrupted }); }
            return Only(Asked(Feature, u, D([.. seen])));
        }
        Next(AppNext.RunResult, Stopped(1));
        Next(AppNext.RunResult, Stopped(AppJudge.Patience - 1));
        Assert.Equal(Person, Repair(Next(AppNext.AskPerson, Stopped(AppJudge.Patience))));
        Assert.Equal(Person, Repair(Next(AppNext.AskPerson, Stopped(AppJudge.Patience + 2))));

        Assert.All(all, r => Assert.Contains(r.Next, AppNext.All));
        // Retry never says more than the value does.
        Assert.All(all, r => Assert.True(!r.Repair.Retry || r.Next is AppNext.RunResult or AppNext.RunStarting, $"{r.Next} with retry"));
        Assert.All(all, r => Assert.Equal(r.Repair.Eligible, r.Next == AppNext.Repair));
    }

    [Fact]
    public void The_count_of_rounds_is_each_scenarios_own()
    {
        var other = Pinned(o => { o["id"] = "booking.other"; o["intent"] = AppIntent.Feature; });
        var both = Candidate().Go(Feature, "go-1", 1).Go(other, "o-1", 2);
        // A run that takes its scenarios one after another has spent its rounds on the first: the second failed once in its first go, and is run again as any is.
        var j = Ask(new AppJudgeRequest(true, [new AppAsked(Feature, Rounds: AppJudge.MostRounds), new AppAsked(other)], both,
            [.. D(Seen(Feature, both, "go-1", (Count, "2")), Seen(other, both, "o-1", (Count, "2")))], Approved: Approving(Feature, other)));
        Assert.Equal((AppNext.AskPerson, AppRepairCode.NeedsPerson), (j.Of(Scenario)!.Next, j.Of(Scenario)!.Repair.Code));
        Assert.Equal((AppNext.RunResult, AppRepairCode.Repeat), (j.Of("booking.other")!.Next, j.Of("booking.other")!.Repair.Code));
        // The request has no count of its own any more: there is nothing one number could be the count of.
        Assert.Null(typeof(AppJudgeRequest).GetProperty("Rounds"));
    }

    // ---- 3: evidence that was built by hand ----

    [Fact]
    public void Evidence_that_no_delivery_would_be_read_as_is_refused_and_nothing_of_it_is_shown_or_thrown()
    {
        var p = Pinned(o => { o["id"] = "zeta.masks"; o["intent"] = AppIntent.Feature; o["steps"]![1]!["expect"]!["json"] = new JsonObject { ["count"] = 1, ["token"] = "abcdefg", ["note"] = "plain" }; });
        var t = Candidate().Go(p, "go-1", 1).Go(p, "go-2", 2);
        foreach (var (what, actual) in new[] { ("a member twice", "{\"password\":\"hunter2\",\"password\":\"hunter3\"}"), ("a lone surrogate", "\"a\ud800b\""), ("a number too large", "1e99999"), ("a number too large inside", "{\"n\":1e99999,\"password\":\"hunter2\"}") })
            foreach (var name in new[] { "unchanged/json.note", "unchanged/json.token" })
            {
                var r = Only(Ask(new AppJudgeRequest(true, [new AppAsked(p)], t, [Delivered(Seen(p, t, "go-1", (name, actual))), Delivered(Seen(p, t, "go-2", (name, actual)))])));
                Assert.True(r.State == AppFact.Inconclusive, $"{what} at {name}: {r.State}");
                Assert.Equal([AppReason.Unreadable, AppReason.Unreadable], r.Rejected.Select(x => x.Code));
                Assert.Empty(r.Attempts);
                Assert.DoesNotContain("hunter", r.Explanation + string.Join(" ", r.Findings.Select(f => f.Actual)) + string.Join(" ", r.Rejected.Select(x => x.Why)));
                Assert.DoesNotContain(r.Findings, f => f.Kind is AppFindingKind.New or AppFindingKind.Existing);
            }
        // What a delivery would be read as is gone by as it was.
        var whole = Only(Ask(new AppJudgeRequest(true, [new AppAsked(p)], t, [Delivered(Seen(p, t, "go-1")), Delivered(Seen(p, t, "go-2"))])));
        Assert.Equal(AppFact.Passed, whole.State);
    }

    // ---- 4: a go that never became ready, and a failure after troubled goes ----

    [Fact]
    public void A_go_that_never_became_ready_and_delivered_nothing_is_trouble_with_what_runs_the_test_once_a_later_go_went_whole()
    {
        AppTarget Troubles(string trouble, int n) => Enumerable.Range(1, n).Aggregate(Candidate(), (t, i) => t.Troubled(Feature, $"go-{i}", trouble, i));
        foreach (var n in new[] { 1, 3 })
        {
            var t = Troubles(AppHostTrouble.NotReady, n).Go(Feature, "go-9", n + 1);
            var pass = Only(Asked(Feature, t, D(Seen(Feature, t, "go-9"))));
            Assert.True((AppFact.Passed, AppNext.Nothing) == (pass.State, pass.Next), $"{n} notReady, then a pass: {pass.State} {pass.Explanation}");
            // It is still said.
            Assert.Contains(AppReason.Trouble, Codes(pass));
            // And a failure after it is the failure it is: seen once, run again; seen twice, a repair.
            var once = Only(Asked(Feature, t, D(Seen(Feature, t, "go-9", (Count, "2")))));
            Assert.Equal((AppFact.Failed, AppRepairCode.Repeat, AppNext.RunResult), (once.State, once.Repair.Code, once.Next));
        }
        // What the host saw after the application was ready stands beside a pass, as it did: two things that don't agree.
        foreach (var trouble in new[] { AppHostTrouble.Ended, AppHostTrouble.EndedUnderDriver, AppHostTrouble.Unresponsive })
        {
            var t = Troubles(trouble, 1).Go(Feature, "go-9", 2);
            var r = Only(Asked(Feature, t, D(Seen(Feature, t, "go-9"))));
            Assert.True((AppFact.Inconclusive, Disagree, AppNext.AskPerson) == (r.State, Repair(r), r.Next), $"{trouble}: {r.State} {r.Repair.Code}");
        }
        // After the pass, with no whole go since, a go that never became ready is not yet known to be that: the two don't agree until a later go went whole.
        var late = Candidate().Go(Feature, "go-1", 1).Troubled(Feature, "go-2", AppHostTrouble.NotReady, 2);
        Assert.Equal(Disagree, Repair(Only(Asked(Feature, late, D(Seen(Feature, late, "go-1"))))));
        var settled = late.Go(Feature, "go-3", 3);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, settled, D(Seen(Feature, settled, "go-1"), Seen(Feature, settled, "go-3")))).State);
        // And one for which something was delivered all the same said something: that stands.
        var spoke = Troubles(AppHostTrouble.NotReady, 1).Go(Feature, "go-9", 2);
        Assert.Equal(Disagree, Repair(Only(Asked(Feature, spoke, [Junk("go-1"), Delivered(Seen(Feature, spoke, "go-9"))]))));
    }

    [Fact]
    public void A_failure_after_goes_that_came_to_nothing_is_given_its_second_go_before_patience_ends_it()
    {
        var t = Enumerable.Range(1, 3).Aggregate(Candidate(), (x, i) => x.Troubled(Feature, $"go-{i}", AppHostTrouble.Other, i)).Go(Feature, "go-4", 4);
        // Three goes with trouble of the host's own, and then one that went whole and failed: that is one failure, seen once.
        var once = Only(Asked(Feature, t, D(Seen(Feature, t, "go-4", (Count, "2")))));
        Assert.Equal((AppFact.Failed, (false, AppRepairCode.Repeat, true), AppNext.RunResult), (once.State, Repair(once), once.Next));
        Assert.DoesNotContain(AppReason.NeverWhole, Codes(once));
        // Seen again: a repair.
        var t5 = t.Go(Feature, "go-5", 5);
        var twice = Only(Asked(Feature, t5, D(Seen(Feature, t5, "go-4", (Count, "2")), Seen(Feature, t5, "go-5", (Count, "2")))));
        Assert.Equal((true, AppNext.Repair), (twice.Repair.Eligible, twice.Next));
        // What is counted is the goes since that brought nothing whole: Patience of those after the failure, and it is a person's.
        AppScenarioResult Since(int n)
        {
            var more = Enumerable.Range(5, n).Aggregate(t, (x, i) => x.Troubled(Feature, $"go-{i}", AppHostTrouble.Other, i));
            return Only(Asked(Feature, more, D(Seen(Feature, more, "go-4", (Count, "2")))));
        }
        Assert.Equal(AppNext.RunResult, Since(AppJudge.Patience - 1).Next);
        Assert.Equal((Person, AppNext.AskPerson), (Repair(Since(AppJudge.Patience)), Since(AppJudge.Patience).Next));
        // And the count of whoever asks bounds it whatever the goes show.
        Assert.Equal(AppNext.AskPerson, Only(Asked(Feature, t, D(Seen(Feature, t, "go-4", (Count, "2"))), rounds: AppJudge.MostRounds)).Next);
    }

    // ---- 5: what a person set aside ----

    [Fact]
    public void A_judgment_that_rests_on_goes_set_aside_says_so_where_a_decision_is_made_whatever_it_comes_to()
    {
        var t = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2).Go(Feature, "go-3", 3);
        var seen = D(Seen(Feature, t, "go-1", (Count, "2")), Seen(Feature, t, "go-2", (Count, "2")), Seen(Feature, t, "go-3")).ToList();
        Assert.Null(Only(Asked(Feature, t, seen)).Rests);
        // Two failures set aside, and what is left is a pass: it is a pass by a person's decision, and is not to look like any other.
        var pass = Only(Asked(Feature, t, seen, with: q => q with { SetAside = [Owner("go-1"), Owner("go-2")] }));
        Assert.Equal(AppFact.Passed, pass.State);
        foreach (var said in new[] { pass.Fact.Why, pass.Summary, pass.Rests })
        {
            Assert.NotNull(said);
            Assert.Contains("2 goes set aside by the owner's decision decision-7", said);
            Assert.Contains("go-1, go-2", said);
        }
        // For anything else too: one failure set aside, and the other is a failure seen once.
        var failed = Only(Asked(Feature, t with { Goes = [.. t.Goes!.Take(2)] }, seen.Take(2), with: q => q with { SetAside = [Owner("go-1")] }));
        Assert.Equal((AppFact.Failed, AppRepairCode.Repeat), (failed.State, failed.Repair.Code));
        Assert.Contains("1 go set aside by the owner's decision decision-7", failed.Fact.Why);
        Assert.Contains("1 go set aside by the owner's decision decision-7", failed.Summary);
        // The same go set aside by the owner and named by someone who is not: it is set aside, and that is all that is said.
        var both = Only(Asked(Feature, t, seen, with: q => q with { SetAside = [new AppGoSetAside("go-1", "writer", "decision-9", "x"), Owner("go-1"), Owner("go-2")] }));
        Assert.Equal(AppFact.Passed, both.State);
        Assert.DoesNotContain(both.Reasons, x => x.Code == AppReason.SetAside && x.Why.Contains("was to be set aside"));
        // Someone who is not, alone: said, and nothing is set aside.
        var notOwner = Only(Asked(Feature, t, seen, with: q => q with { SetAside = [new AppGoSetAside("go-1", "writer", "decision-9", "x")] }));
        Assert.Null(notOwner.Rests);
        Assert.Contains(notOwner.Reasons, x => x.Code == AppReason.SetAside && x.Why.Contains("was to be set aside"));
    }

    [Fact]
    public void Several_decisions_that_set_one_go_aside_are_a_set_and_say_the_same_in_whatever_order()
    {
        var t = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2);
        var seen = new List<AppObservation> { Delivered(Seen(Feature, t, "go-1", (Count, "2"))), Delivered(Seen(Feature, t, "go-2")) };
        AppGoSetAside[] decisions = [Owner("go-1", "decision-7", "first reason"), Owner("go-1", "decision-8", "second reason"), new AppGoSetAside("go-1", "writer", "decision-9", "w")];
        var one = Asked(Feature, t, seen, with: q => q with { SetAside = decisions });
        var other = Asked(Feature, t with { Goes = [.. t.Goes!.Reverse()] }, Enumerable.Reverse(seen), with: q => q with { SetAside = [.. decisions.Reverse()] });
        Assert.Equal(Said(one), Said(other));
        Assert.Equal((Only(one).Summary, Only(one).Rests, Only(one).Fact), (Only(other).Summary, Only(other).Rests, Only(other).Fact));
        Assert.Contains("decision-7", Only(one).Rests);
        Assert.Contains("decision-8", Only(one).Rests);
        var why = string.Join(" ", Only(one).Reasons.Where(x => x.Code == AppReason.SetAside).Select(x => x.Why));
        Assert.Contains("first reason", why);
        Assert.Contains("second reason", why);
    }

    [Fact]
    public void Setting_a_go_aside_doesnt_make_its_process_one_that_never_was_and_a_go_of_another_scenario_is_not_set_aside_here()
    {
        // go-2 was answered by the process that answered go-1: no new go from a new fixture. Setting go-1 aside changes nothing of that.
        var v = Candidate().Go(Feature, "go-1", 1).Reusing(Feature, "go-2", "go-1");
        var reuse = D(Seen(Feature, v, "go-1", (Count, "2")), Seen(Feature, v, "go-2") with { Observed = new AppObserved(Started("go-1"), Built(v.Commit, "go-1")) }).ToList();
        Assert.Contains(AppReason.ReusedProcess, Codes(Only(Asked(Feature, v, reuse))));
        var aside = Only(Asked(Feature, v, reuse, with: q => q with { SetAside = [Owner("go-1")] }));
        Assert.NotEqual(AppFact.Passed, aside.State);
        Assert.Contains(AppReason.ReusedProcess, Codes(aside));
        Assert.Contains("go-1", Assert.Single(aside.Attempts).Reasons.Single(x => x.Code == AppReason.ReusedProcess).Why);

        // Another scenario's go that left something holds this one's pass back. It is not a go of this scenario: setting it aside is asked where its own scenario
        // is judged, changes nothing here, and that is said (it was passed over without a word).
        var other = Pinned(o => { o["id"] = "booking.other"; o["intent"] = AppIntent.Feature; });
        var w = Candidate().Go(Feature, "go-1", 1);
        w = w with { Goes = [.. w.Goes!, Hosted(other, w, "other-1", 2, x => x with { Cleanup = AppCleanup.Failed })] };
        var held = Only(Asked(Feature, w, D(Seen(Feature, w, "go-1")), with: q => q with { SetAside = [Owner("other-1")] }));
        Assert.Contains(AppReason.Unsuperseded, Codes(held));
        Assert.NotEqual(AppFact.Passed, held.State);
        var said = Assert.Single(held.Reasons, x => x.Code == AppReason.SetAside).Why;
        Assert.Contains("other-1", said);
        Assert.Contains("another scenario", said);
        Assert.Null(held.Rests);
    }

    // ---- 6: masks ----

    [Fact]
    public void What_is_expected_and_what_was_seen_never_show_as_one_text_where_they_differ_and_a_mask_is_never_masked_again()
    {
        AppPinned Make() => Pinned(o => { o["id"] = "zeta.masks"; o["intent"] = AppIntent.Feature; o["steps"]![1]!["expect"]!["json"] = new JsonObject { ["count"] = 1, ["token"] = "abcdefg", ["note"] = "plain" }; });
        string J(string s) => Canonical.Text(JsonValue.Create(s));
        const string token = "unchanged/json.token", note = "unchanged/json.note";
        var p = Make();
        var t = Candidate().Go(p, "go-1", 1).Go(p, "go-2", 2);
        // The application answers, as its token, the very text that is the mask of the token that is expected.
        var r = Only(Asked(p, t, D(Seen(p, t, "go-1", (token, J("(not shown #1, 7 characters)"))), Seen(p, t, "go-2", (token, J("(not shown #1, 7 characters)"))))));
        var f = r.Findings.Single(x => x.Name == token);
        Assert.Equal("\"(not shown #1, 7 characters)\"", f.Expected);
        Assert.Equal("\"(not shown #2, 28 characters, has blanks)\"", f.Actual);
        Assert.All(r.Attempts.SelectMany(a => a.Assertions).Where(c => c.Name == token), c => Assert.Equal((f.Expected, f.Actual), (c.Expected, c.Actual)));
        // And under a name that says nothing, beside a token that is masked: the same text is what someone wrote, wherever it stands.
        var beside = Only(Asked(p, t, D(Seen(p, t, "go-1", (token, J("zzzzzzz")), (note, J("(not shown #1, 7 characters)"))), Seen(p, t, "go-2", (token, J("zzzzzzz")), (note, J("(not shown #1, 7 characters)"))))));
        Assert.Equal("\"(not shown #1, 7 characters)\"", beside.Findings.Single(x => x.Name == token).Expected);
        Assert.Equal("\"(not shown #2, 7 characters)\"", beside.Findings.Single(x => x.Name == token).Actual);
        Assert.Equal("\"(as written: (not shown #1, 7 characters)\"", beside.Findings.Single(x => x.Name == note).Actual);
        // By value still, on the texts as they were delivered: what is masked under the token is masked under the plain name by the same number.
        var byValue = Only(Asked(p, t, D(Seen(p, t, "go-1", (token, J("zzzzzzz")), (note, J("zzzzzzz"))), Seen(p, t, "go-2", (token, J("zzzzzzz")), (note, J("zzzzzzz"))))));
        Assert.Equal(byValue.Findings.Single(x => x.Name == token).Actual, byValue.Findings.Single(x => x.Name == note).Actual);
        Assert.DoesNotContain("zzzzzzz", byValue.Explanation);
    }

    [Fact]
    public void A_text_written_to_look_like_a_mask_in_other_letters_is_marked_as_written_like_one_in_the_same_letters()
    {
        var p = Pinned(o => { o["id"] = "zeta.masks"; o["intent"] = AppIntent.Feature; o["steps"]![1]!["expect"]!["json"] = new JsonObject { ["count"] = 1, ["token"] = "abcdefg", ["note"] = "plain" }; });
        string J(string s) => Canonical.Text(JsonValue.Create(s));
        var t = Candidate().Go(p, "go-1", 1).Go(p, "go-2", 2);
        // A Cyrillic о, a capital, a bracket of full width, a Greek omicron: each reads as "(not shown" to whoever looks.
        foreach (var alike in new[] { "(n\u043Et shown #1, 7 characters)", "(Not Shown #1, 7 characters)", "\uFF08not shown #1, 7 characters)", "(n\u03BFt sh\u043Ewn #1, 7 characters)" })
        {
            var r = Only(Asked(p, t, D(Seen(p, t, "go-1", ("unchanged/json.note", J(alike))), Seen(p, t, "go-2", ("unchanged/json.note", J(alike))))));
            var actual = r.Findings.Single(x => x.Name == "unchanged/json.note").Actual!;
            Assert.True(actual == "\"(as written: " + alike + "\"", $"{alike}: {actual}");
            Assert.Contains("(as written: " + alike, r.Explanation);
            Assert.Equal("(as written: " + alike, AppJudge.Show(alike));
        }
        // A blank that is no space between the words is written out by whatever shows it, or the text is marked: it is never left looking like a mask.
        var blank = AppJudge.Show("(not\u00A0shown #1, 7 characters)");
        Assert.True(blank.StartsWith("(as written: ", StringComparison.Ordinal) || !blank.Contains('\u00A0'), blank);
        // What only holds the words somewhere else is as it was.
        Assert.Equal("it was not shown to anyone", AppJudge.Show("it was not shown to anyone"));

        // In what is said of why, where nobody marked it where it was put in: why a driver is not on this machine is the word of whoever looked.
        foreach (var alike in new[] { "(not shown #1, 7 characters)", "(n\u043Et shown #1, 7 characters)" })
        {
            var why = $"The driver said {alike} and nothing else.";
            var r = Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate(), [],
                Availability: [new AppRequirement(Scenario, Feature.Spec.Version, Feature.Spec.Digest, true, Feature.Spec.Driver, AppAvailable.Unavailable, why)])));
            var said = Assert.Single(r.Reasons, x => x.Code == AppReason.UnsupportedEnvironment).Why;
            Assert.Contains("(as written: " + alike, said);
            Assert.Contains("(as written: " + alike, r.Explanation);
            Assert.Contains("(as written: " + alike, r.Summary);
        }
    }

    // ---- 9: what a delivery that can't be read calls failed ----

    [Fact]
    public void A_delivery_is_looked_through_as_text_only_where_it_is_not_one_whole_JSON_and_what_it_calls_failed_is_named_by_what_stands_beside_it()
    {
        var t = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2);
        var fail = Seen(Feature, t, "go-1", (Count, "2")).ToJson().ToJsonString();
        var ok = Seen(Feature, t, "go-1").ToJson().ToJsonString();
        var pass = Delivered(Seen(Feature, t, "go-2"));
        AppObservation Read(string text) => AppObservation.Read(text, "go-1", Scenario);
        // A delivery that is whole JSON is judged by its own members. One with a member nobody knows is no evidence, and what stands in that member is not the
        // driver's word for anything it saw: it calls nothing failed, and the pass of another go stands.
        foreach (var unknown in new[] { "\"note\":{\"outcome\":\"failed\"},", "\"note\":\"\\\"outcome\\\":\\\"failed\\\"\",", "\"note\":[{\"step\":\"unchanged\",\"id\":\"json.count\",\"outcome\":\"failed\"}]," })
        {
            var o = Read(ok.Replace("\"schema\":1,", "\"schema\":1," + unknown));
            Assert.Null(o.Evidence);
            Assert.True(o.Said == null, $"{unknown}: {string.Join(",", o.Said ?? [])}");
            var r = Only(Asked(Feature, t, [o, pass]));
            Assert.Equal((AppFact.Passed, AppReason.Unreadable), (r.State, Assert.Single(r.Rejected).Code));
        }
        // Its own list of what it saw still says what it says: also in a list at the top, and beside a member nobody knows.
        Assert.Equal([Count], Read(fail.Replace("\"schema\":1,", "\"schema\":1,\"x\":1,")).Said);
        Assert.Equal([Count], Read("[" + fail + "]").Said);
        // What is not one whole JSON is looked through as the text it is. What it calls failed is named by the step and id in the same braces,
        Assert.Equal([Count], Read(fail[..^40]).Said);
        // and by nothing where none stand there: an error line after a passing delivery that quotes the words names no thing the delivery saw.
        Assert.Equal([AppObservation.SomethingFailed], Read(ok + "\nerror: never saw \"outcome\":\"failed\" anywhere").Said);
        Assert.Equal([AppObservation.SomethingFailed], Read("driver crashed: expected \"outcome\": \"failed\" for the negative case, got held").Said);
        Assert.Equal([AppObservation.SomethingFailed], Read(ok + " {\"outcome\":\"failed\"}").Said);
        Assert.Null(Read(ok + "x").Said);
        Assert.Null(Read(ok[..^40]).Said);
        // It still stands against a pass, for a person: it is not known to be no failure.
        Assert.Equal(Disagree, Repair(Only(Asked(Feature, t, [Read(ok + "\nerror: never saw \"outcome\":\"failed\" anywhere"), pass]))));
    }

    // ---- what is said ----

    [Fact]
    public void Go_after_go_that_says_nothing_names_the_last_whole_go_as_what_it_came_to_and_where()
    {
        var tb = Candidate().Go(BugFix, "go-1", 1);
        var b = Starting().Go(BugFix, "base-1", 2).Go(BugFix, "base-2", 3);
        var before = new List<AppObservation> { Delivered(Seen(BugFix, b, "base-1", (Count, "2"))), Delivered(Seen(BugFix, b, "base-2", (Count, "2"))) };
        for (var i = 1; i <= AppJudge.Patience; i++) { b = b.Go(BugFix, $"bq-{i}", 3 + i); before.Add(Junk($"bq-{i}")); }
        var r = Only(Asked(BugFix, tb, D(Seen(BugFix, tb, "go-1")), b, before));
        var why = Assert.Single(r.Reasons, x => x.Code == AppReason.SaidNothingSince).Why;
        Assert.Contains("base-2", why);
        Assert.Contains("the commit the run started from", why);
        Assert.DoesNotContain("everything held in it", why);
        Assert.Equal(AppNext.AskPerson, r.Next);
    }

    // ---- from the review of the HTTP driver: a reply that lacks what the scenario keeps of it ----

    [Fact]
    public void A_reply_that_came_whole_and_lacks_what_the_scenario_keeps_of_it_is_a_failure_and_a_step_that_got_no_reply_is_not()
    {
        var capturing = Pinned(o => { o["intent"] = AppIntent.Feature; o["steps"]![0]!["capture"] = new JsonObject { ["id"] = "id" }; });
        const string kept = "contained/capture.id";
        var t = Candidate().Go(capturing, "go-1", 1).Go(capturing, "go-2", 2);
        // The step was answered (its status is there) and the driver says what it was to keep was not in the reply: no id, an id that is null, a body that is no JSON.
        foreach (var absent in new[] { true, false })
        {
            AppEvidence Lacks(string go) => Seen(capturing, t, go, (kept, "null")).With(kept, a => a with { Outcome = AssertionOutcome.Failed, Absent = absent });
            var once = Only(Asked(capturing, t with { Goes = [.. t.Goes!.Take(1)] }, D(Lacks("go-1"))));
            Assert.True((AppFact.Failed, AppRepairCode.Repeat, AppNext.RunResult) == (once.State, once.Repair.Code, once.Next), $"absent {absent}: {once.State} {once.Repair.Code} {once.Explanation}");
            Assert.Equal(AppCompare.Failed, Assert.Single(once.Attempts).Assertions.Single(c => c.Name == kept).Result);
            var twice = Only(Asked(capturing, t, D(Lacks("go-1"), Lacks("go-2"))));
            Assert.Equal((AppFact.Failed, true, AppNext.Repair), (twice.State, twice.Repair.Eligible, twice.Next));
            Assert.Contains(twice.Findings, f => f.Name == kept && f.Kind == AppFindingKind.New && f.Seen == 2);
            Assert.Contains(kept, twice.Repair.Assertions);
        }
        // Something that is no text and no number is the failure it was.
        AppEvidence Odd(string go) => Seen(capturing, t, go, (kept, "{\"v\":\"b-2\"}")).With(kept, a => a with { Outcome = AssertionOutcome.Failed });
        Assert.True(Only(Asked(capturing, t, D(Odd("go-1"), Odd("go-2")))).Repair.Eligible);

        // "Not observed" is for a step that got no whole reply or was not sent, and is said by the delivery: by the driver's own word for the thing,
        AppEvidence Unseen(string go) => Seen(capturing, t, go, (kept, "null")).With(kept, a => a with { Outcome = AssertionOutcome.NotObserved });
        // by a step with no status (no reply came),
        AppEvidence Silent(string go) => Seen(capturing, t, go, (kept, "null"), (Status, "null")).With(kept, a => a with { Outcome = AssertionOutcome.Failed }).With(Status, a => a with { Outcome = AssertionOutcome.Failed });
        // or by a status the driver says it did not see.
        AppEvidence Unanswered(string go) => Seen(capturing, t, go, (kept, "null")).With(kept, a => a with { Outcome = AssertionOutcome.Failed }).With(Status, a => a with { Outcome = AssertionOutcome.NotObserved, Actual = "null" });
        foreach (var (what, made) in new (string, Func<string, AppEvidence>)[] { ("the driver's word", Unseen), ("no status", Silent), ("a status not seen", Unanswered) })
        {
            var r = Only(Asked(capturing, t, D(made("go-1"), made("go-2"))));
            Assert.True(r.State == AppFact.Inconclusive && !r.Repair.Eligible, $"{what}: {r.State} {r.Repair.Code}");
            Assert.DoesNotContain(r.Findings, f => f.Name == kept);
            Assert.All(r.Attempts, a => Assert.Equal(AppCompare.NotObserved, a.Assertions.Single(c => c.Name == kept).Result));
        }
    }

    // ---- from the review of the HTTP driver: what was read and is wrong, in a go that then did not go to its end ----

    [Fact]
    public void What_a_go_read_and_found_wrong_before_it_was_cut_short_is_a_failure_to_be_seen_again_and_what_it_found_right_is_no_pass()
    {
        var t = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2);
        AppEvidence Cut(string go, string completion = AppCompletion.Incomplete) => Seen(Feature, t, go, (Status, "201")) with { Completion = completion };
        // A status that was read and is wrong, in a go whose reply then did not come whole: the failure it is, seen once.
        var once = Only(Asked(Feature, t with { Goes = [.. t.Goes!.Take(1)] }, D(Cut("go-1"))));
        Assert.True((AppFact.Failed, (false, AppRepairCode.Repeat, true), AppNext.RunResult) == (once.State, Repair(once), once.Next), $"{once.State} {once.Repair.Code} {once.Explanation}");
        Assert.Equal(AppCompare.Failed, Assert.Single(once.Attempts).Assertions.Single(c => c.Name == Status).Result);
        Assert.False(once.Attempts[0].Whole);
        // A second go that shows the same, cut short or whole: a finding, and a repair.
        foreach (var second in new[] { Cut("go-2"), Seen(Feature, t, "go-2", (Status, "201")) })
        {
            var twice = Only(Asked(Feature, t, D(Cut("go-1"), second)));
            Assert.Equal((AppFact.Failed, true, AppNext.Repair), (twice.State, twice.Repair.Eligible, twice.Next));
            Assert.Contains(twice.Findings, f => f.Name == Status && f.Kind == AppFindingKind.New && f.Seen == 2);
        }
        // What such a go found right is no pass: it did not go to its end.
        var held = Only(Asked(Feature, t with { Goes = [.. t.Goes!.Take(1)] }, D(Seen(Feature, t, "go-1") with { Completion = AppCompletion.Incomplete })));
        Assert.NotEqual(AppFact.Passed, held.State);
        Assert.Equal(AppNext.RunResult, held.Next);
        // Beside a whole go that held, it is two things that don't agree.
        Assert.Equal(Disagree, Repair(Only(Asked(Feature, t, D(Cut("go-1"), Seen(Feature, t, "go-2"))))));
        // A go that was stopped, and one in which the host itself saw the application not run as it should, are as they were: what they saw differ is shown, and is no failure.
        var stopped = Only(Asked(Feature, t with { Goes = [.. t.Goes!.Take(1)] }, D(Cut("go-1", AppCompletion.Interrupted))));
        Assert.NotEqual(AppFact.Failed, stopped.State);
        Assert.Equal(AppCompare.Unconfirmed, Assert.Single(stopped.Attempts).Assertions.Single(c => c.Name == Status).Result);
        var down = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1);
        var fell = Only(Asked(Feature, down, D(Seen(Feature, down, "go-1", (Status, "201")) with { Completion = AppCompletion.Incomplete })));
        Assert.NotEqual(AppFact.Failed, fell.State);
        Assert.Equal(AppCompare.Unconfirmed, Assert.Single(fell.Attempts).Assertions.Single(c => c.Name == Status).Result);
    }
}
