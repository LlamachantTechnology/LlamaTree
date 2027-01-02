using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What the sixth review of judging application evidence found (round 8 of A7 of LT-244-P56-01): waiting that goes
/// that go whole never end, a run's history counted against a new commit, "does not run" beside a go the host
/// vouches went whole, a starting commit that shows a thing both ways, a failure said in a delivery that can't be
/// read or that came after the pass, the one table of the kind of work on both paths, what the numbers of masked
/// texts give away, a go read before it was stopped, and deliveries of goes the host doesn't list.
/// </summary>
public class EngineeringApplicationJudgmentSixthReviewTests
{
    private static readonly AppPinned Feature = Pinned(AppIntent.Feature), BugFix = Pinned(AppIntent.BugFix), Refactor = Pinned(AppIntent.Refactor);

    /// <summary>Asked with exactly the goes the test lists, each at the place in the host's count the test gives it.</summary>
    private static AppJudgment Asked(AppPinned pinned, AppTarget target, IEnumerable<AppObservation> seen, AppTarget? starting = null, IEnumerable<AppObservation>? before = null, bool fresh = false,
        Func<AppJudgeRequest, AppJudgeRequest>? with = null, int rounds = 0)
    {
        var request = new AppJudgeRequest(true, [new AppAsked(pinned, fresh, rounds)], target with { Goes = target.Goes ?? [] }, [.. seen],
            starting == null ? null : starting with { Goes = starting.Goes ?? [] }, starting == null ? null : [.. before ?? []]);
        return Ask(with == null ? request : with(request));
    }

    private static IEnumerable<AppObservation> D(params AppEvidence[] e) => e.Select(Delivered);

    private static (bool Eligible, string Code, bool Retry) Repair(AppScenarioResult result) => (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry);

    private static readonly (bool, string, bool) Person = (false, AppRepairCode.NeedsPerson, false), Disagree = (false, AppRepairCode.Contradictory, false);

    /// <summary>A go in which only <paramref name="name"/> was looked at, and it was not as expected: everything else is said not to have been looked at.</summary>
    private static AppEvidence Only1(AppPinned pinned, AppTarget target, string go, string name, string actual)
    {
        var e = Seen(pinned, target, go, (name, actual));
        return e with { Assertions = [.. e.Assertions.Select(a => a.Step + "/" + a.Id == name ? a : a with { Outcome = AssertionOutcome.NotObserved, Actual = "null" })] };
    }

    // ---- J1: nothing is waited for for ever, however the goes went ----

    [Fact]
    public void Whatever_is_waited_for_is_waited_for_four_goes_and_no_longer_also_where_every_one_of_them_went_whole()
    {
        // A refactor's failure waits for the starting commit to show the thing held. Go after go there goes whole, fails earlier, and says it didn't look.
        AppScenarioResult Blind(int n)
        {
            var t = Candidate().Go(Refactor, "go-1", 1).Go(Refactor, "go-2", 2);
            var b = Starting();
            var before = new List<AppObservation>();
            for (var i = 1; i <= n; i++)
            {
                b = b.Go(Refactor, $"base-{i:00}", 2 + i);
                before.Add(Delivered(Seen(Refactor, b, $"base-{i:00}", (Code, "\"other\"")).With(Count, a => a with { Outcome = AssertionOutcome.NotObserved, Actual = "null" })));
            }
            return Only(Asked(Refactor, t, D(Seen(Refactor, t, "go-1", (Count, "2")), Seen(Refactor, t, "go-2", (Count, "2"))), b, before));
        }
        Assert.Equal((false, AppRepairCode.Baseline, true), Repair(Blind(1)));
        Assert.Equal((false, AppRepairCode.Baseline, true), Repair(Blind(AppJudge.Patience - 1)));
        foreach (var n in new[] { AppJudge.Patience, 12, 40 })
        {
            var blind = Blind(n);
            Assert.True(Repair(blind) == Person, $"{n} goes: {blind.Repair.Code}, retry {blind.Repair.Retry}");
            Assert.Equal(AppFact.Failed, blind.State);
            Assert.Contains(AppReason.NotShownBefore, Codes(blind));
            // The words say which: it went to its end there, and the thing was never looked at.
            Assert.Contains(Count, blind.Reasons.Single(r => r.Code == AppReason.NotShownBefore).Why);
            Assert.Contains("looked at", blind.Reasons.Single(r => r.Code == AppReason.NotShownBefore).Why);
        }

        // A failure seen once waits to be seen again. Each go after it goes whole and fails at another thing, and didn't look at the first: each is a go that came to something.
        AppScenarioResult Wandering(int n)
        {
            string[] things = [Count, Read, Code, Status];
            var t = Candidate();
            var seen = new List<AppEvidence>();
            for (var i = 0; i < n; i++)
            {
                t = t.Go(Feature, $"go-{i + 1}", i + 1);
                seen.Add(Only1(Feature, t, $"go-{i + 1}", things[i], things[i] == Code ? "\"other\"" : "599"));
            }
            return Only(Asked(Feature, t, D([.. seen])));
        }
        Assert.Equal((false, AppRepairCode.Repeat, true), Repair(Wandering(1)));
        Assert.Equal((false, AppRepairCode.Repeat, true), Repair(Wandering(3)));
        var wandering = Wandering(4);
        Assert.Equal(Person, Repair(wandering));
        Assert.Equal(AppFact.Failed, wandering.State);

        // What is run again and never comes to a go the host lists at what is asked about is bounded by how often it was already run again: the caller's count.
        var old = new AppTarget(Run, TaskId, "a4", CheckPurpose.Candidate, Hex('d'), Hex('3'), Starts, null, null);
        IEnumerable<AppObservation> stale = [Delivered(Seen(Feature, old.Go(Feature, "old-1", 1), "old-1"))];
        Assert.Equal((false, AppRepairCode.Stale, true), Repair(Only(Asked(Feature, Candidate(), stale, rounds: AppJudge.MostRounds - 1))));
        var rounds = Only(Asked(Feature, Candidate(), stale, rounds: AppJudge.MostRounds));
        Assert.Equal(Person, Repair(rounds));
        Assert.Contains(AppReason.NeverWhole, Codes(rounds));
        // And a pass is a pass after however many rounds.
        var passed = Candidate().Go(Feature, "go-1", 1);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, passed, D(Seen(Feature, passed, "go-1")), rounds: 100)).State);
    }

    // ---- J2: a run's history ----

    [Fact]
    public void Goes_and_deliveries_of_an_earlier_go_at_the_task_or_an_earlier_commit_never_count_against_what_is_asked_about_now()
    {
        var old = new AppTarget(Run, TaskId, "a4", CheckPurpose.Candidate, Hex('d'), Hex('3'), Starts, null, null);
        foreach (var n in new[] { 2, 4, 6, 30 })
        {
            var oldGoes = Enumerable.Range(1, n).Select(i => Hosted(Feature, old, $"old-{i}", i)).ToList();
            var oldSeen = Enumerable.Range(1, n).Select(i => Delivered(Seen(Feature, old, $"old-{i}", (Count, "2")))).ToList();
            // Nothing run yet at the new commit: it is to be run, and that is all.
            var nothing = Only(Asked(Feature, Candidate() with { Goes = [.. oldGoes] }, oldSeen));
            Assert.True(Repair(nothing) == (false, AppRepairCode.Stale, true), $"{n} earlier goes, nothing run: {nothing.Repair.Code}");
            Assert.DoesNotContain(AppReason.NeverWhole, Codes(nothing));
            // The first go at the new commit fails whole, once: it is to be seen again, whatever was listed or delivered of before.
            var first = (Candidate() with { Goes = [.. oldGoes] }).Go(Feature, "go-1", 100);
            AppObservation fails = Delivered(Seen(Feature, first, "go-1", (Count, "2")));
            foreach (var (what, result) in new[]
            {
                ("listed and delivered", Only(Asked(Feature, first, [.. oldSeen, fails]))),
                ("listed", Only(Asked(Feature, first, [fails]))),
                ("delivered", Only(Asked(Feature, Candidate().Go(Feature, "go-1", 100), [.. oldSeen, fails]))),
            })
                Assert.True(Repair(result) == (false, AppRepairCode.Repeat, true), $"{n} earlier goes {what}: {result.Repair.Code}");
        }

        // One go is one go, with whatever was delivered for it: three goes that didn't go whole, each with a delivery that is not gone by, are three.
        var three = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Other, 1).Troubled(Feature, "go-2", AppHostTrouble.Other, 2).Troubled(Feature, "go-3", AppHostTrouble.Other, 3);
        var bad = new[] { "go-1", "go-2", "go-3" }.Select(go => AppObservation.Read("{ not json", go, Scenario)).ToList();
        Assert.Equal((false, AppRepairCode.Infrastructure, true), Repair(Only(Asked(Feature, three, bad))));
        Assert.Equal(Person, Repair(Only(Asked(Feature, three.Troubled(Feature, "go-4", AppHostTrouble.Other, 4), bad))));
    }

    // ---- J3: "does not run" beside a go the host vouches went whole ----

    [Fact]
    public void The_application_is_never_said_not_to_run_beside_a_go_the_host_itself_vouches_went_whole_whatever_was_delivered_for_it()
    {
        var b = Starting().Go(Feature, "base-1", 10);
        var held = D(Seen(Feature, b, "base-1"));
        var t = Candidate().Go(Feature, "go-1", 1).Troubled(Feature, "go-2", AppHostTrouble.Ended, 2).Troubled(Feature, "go-3", AppHostTrouble.Ended, 3);
        var e = Seen(Feature, t, "go-1");
        var deliveries = new (string What, IEnumerable<AppObservation> Seen)[]
        {
            ("unreadable", [AppObservation.Read("{ not json", "go-1", Scenario)]),
            ("one thing too many", D(e with { Assertions = [.. e.Assertions, new AppAssertion("unchanged", "json.extra", 99, AssertionOutcome.Held, "1", "1")] })),
            ("nothing delivered", []),
            ("unreliable by the driver's word", D(e with { Completion = AppCompletion.Unreliable })),
            ("failed whole", D(Seen(Feature, t, "go-1", (Count, "2")))),
        };
        foreach (var (what, seen) in deliveries)
        {
            var result = Only(Asked(Feature, t, seen, b, held));
            Assert.True(result.State == AppFact.Inconclusive && Repair(result) == Disagree, $"{what}: {result.State} {result.Repair.Code} eligible {result.Repair.Eligible}");
            Assert.Contains(AppReason.Contradictory, Codes(result));
            Assert.DoesNotContain(AppReason.DoesNotRun, Codes(result));
            Assert.DoesNotContain(result.Findings, f => f.Step == "application");
            Assert.Null(result.Key);
            // The words name the go that ran and those that didn't.
            var why = result.Reasons.Last(r => r.Code == AppReason.Contradictory).Why;
            Assert.True(why.Contains("go-1") && why.Contains("go-2") && why.Contains("go-3"), why);
        }
        // With no such go it is said as before.
        var down = Candidate().Troubled(Feature, "go-2", AppHostTrouble.Ended, 2).Troubled(Feature, "go-3", AppHostTrouble.Ended, 3);
        Assert.Equal((AppFact.Failed, true), (Only(Asked(Feature, down, [], b, held)).State, Only(Asked(Feature, down, [], b, held)).Repair.Eligible));
    }

    // ---- J4: a starting commit that shows a thing both ways ----

    [Fact]
    public void What_the_starting_commit_both_showed_and_didnt_show_is_for_a_person_and_never_new_with_the_change()
    {
        // A thing that held in one whole go at the starting commit and failed in another.
        foreach (var (name, p, fresh) in new[] { ("feature", Feature, false), ("feature, written for the run", Feature, true), ("bug fix", BugFix, false), ("refactor", Refactor, false) })
        {
            var t = Candidate().Go(p, "go-1", 5).Go(p, "go-2", 6);
            var c = Starting().Go(p, "base-1", 1).Go(p, "base-2", 2);
            var result = Only(Asked(p, t, D(Seen(p, t, "go-1", (Count, "2")), Seen(p, t, "go-2", (Count, "2"))), c, D(Seen(p, c, "base-1"), Seen(p, c, "base-2", (Count, "2"))), fresh));
            Assert.True(result.State == AppFact.Inconclusive && Repair(result) == Disagree, $"{name}: {result.State} {result.Repair.Code} eligible {result.Repair.Eligible} retry {result.Repair.Retry}");
            Assert.Equal([(Count, AppFindingKind.Unsettled)], result.Findings.Select(f => (f.Name, f.Kind)));
            Assert.DoesNotContain("nothing shows", result.Explanation);
            Assert.DoesNotContain("new with this change", result.Explanation);
            Assert.Contains("held in one go and failed in another on the commit the run started from", result.Explanation);
            Assert.Null(result.Key);
        }
        // However many goes at the starting commit go on showing it both ways: it is a person's from the first two, and never waited for.
        foreach (var n in new[] { 2, 4, 12, 40 })
        {
            var t = Candidate().Go(Refactor, "go-1", 1).Go(Refactor, "go-2", 2);
            var c = Starting();
            var flaky = new List<AppObservation>();
            for (var i = 1; i <= n; i++)
            {
                c = c.Go(Refactor, $"base-{i:00}", 2 + i);
                flaky.Add(Delivered(i % 2 == 1 ? Seen(Refactor, c, $"base-{i:00}") : Seen(Refactor, c, $"base-{i:00}", (Count, "2"))));
            }
            Assert.Equal(Disagree, Repair(Only(Asked(Refactor, t, D(Seen(Refactor, t, "go-1", (Count, "2")), Seen(Refactor, t, "go-2", (Count, "2"))), c, flaky))));
        }

        // The application: seen by the host not to run on the result, and on the starting commit seen to run in one go and not to run in another.
        var down = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 2).Troubled(Feature, "go-2", AppHostTrouble.Ended, 3);
        var between = Starting().Go(Feature, "base-1", 1).Troubled(Feature, "base-2", AppHostTrouble.Ended, 4).Go(Feature, "base-3", 5);
        var first = Starting().Troubled(Feature, "base-1", AppHostTrouble.Ended, 4).Troubled(Feature, "base-2", AppHostTrouble.Ended, 5).Go(Feature, "base-3", 6);
        var last = Starting().Go(Feature, "base-1", 4).Troubled(Feature, "base-2", AppHostTrouble.Ended, 5);
        foreach (var (what, starting, ran) in new[] { ("between two that ran", between, new[] { "base-1", "base-3" }), ("before one that ran", first, ["base-3"]), ("after one that ran", last, ["base-1"]) })
        {
            var result = Only(Asked(Feature, down, [], starting, D([.. ran.Select(go => Seen(Feature, starting, go))])));
            Assert.True(result.State == AppFact.Inconclusive && Repair(result) == Disagree, $"{what}: {result.State} {result.Repair.Code} eligible {result.Repair.Eligible}");
            Assert.DoesNotContain(AppReason.DoesNotRun, Codes(result));
            Assert.Empty(result.Findings);
            Assert.DoesNotContain("nothing of the kind", result.Explanation);
            Assert.DoesNotContain("new with this change", result.Explanation);
            Assert.Contains("base-2", result.Reasons.Last(r => r.Code == AppReason.Contradictory).Why);
        }
        // In turn, for ever: a person's at once.
        var turns = Starting();
        var turned = new List<AppEvidence>();
        for (var i = 1; i <= 20; i++)
        {
            if (i % 2 == 1) { turns = turns.Go(Feature, $"base-{i:00}", 3 + i); turned.Add(Seen(Feature, turns, $"base-{i:00}")); }
            else turns = turns.Troubled(Feature, $"base-{i:00}", AppHostTrouble.Ended, 3 + i);
        }
        Assert.Equal(Disagree, Repair(Only(Asked(Feature, down, [], turns, D([.. turned])))));
    }

    // ---- J5: a failure that was said, whenever and however badly ----

    [Fact]
    public void A_failure_a_delivery_said_stands_against_a_pass_whichever_came_first_and_however_the_delivery_was_spoilt()
    {
        var t = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2);
        var fail = Seen(Feature, t, "go-1", (Count, "2")).ToJson().ToJsonString();
        var pass = Delivered(Seen(Feature, t, "go-2"));
        var spoilt = new (string What, string Text)[]
        {
            ("its last 40 characters lost", fail[..^40]),
            ("one character after its end", fail + "x"),
            ("the outcome in other capitals", fail.Replace("\"outcome\":\"failed\"", "\"outcome\":\"Failed\"")),
            ("twice in one text", fail + fail),
            ("a member nobody knows", fail.Replace("\"schema\":1,", "\"schema\":1,\"verdict\":\"failed\",")),
        };
        foreach (var (what, text) in spoilt)
        {
            var delivery = AppObservation.Read(text, "go-1", Scenario);
            Assert.Null(delivery.Evidence);
            var result = Only(Asked(Feature, t, [delivery, pass]));
            Assert.True(result.State == AppFact.Inconclusive && Repair(result) == Disagree, $"{what}: {result.State} {result.Repair.Code}");
            // The other way round too: the pass first, the spoilt delivery of a later go after it.
            var later = AppObservation.Read(text.Replace("go-1", "go-2"), "go-2", Scenario);
            var turned = Only(Asked(Feature, t, [Delivered(Seen(Feature, t, "go-1")), later]));
            Assert.True(turned.State == AppFact.Inconclusive && Repair(turned) == Disagree, $"{what}, after the pass: {turned.State} {turned.Repair.Code}");
        }

        // A go that says it ended before its end and saw something differ: before the pass or after it, the same.
        var cutFirst = Seen(Feature, t, "go-1", (Count, "2")) with { Completion = AppCompletion.Incomplete };
        var cutLast = Seen(Feature, t, "go-2", (Count, "2")) with { Completion = AppCompletion.Incomplete };
        var before = Only(Asked(Feature, t, D(cutFirst, Seen(Feature, t, "go-2"))));
        var after = Only(Asked(Feature, t, D(Seen(Feature, t, "go-1"), cutLast)));
        Assert.Equal((AppFact.Inconclusive, Disagree), (before.State, Repair(before)));
        Assert.Equal((AppFact.Inconclusive, Disagree), (after.State, Repair(after)));

        // What can't be read and says nothing of a failure says nothing. Its go came to nothing, and holds back no pass of a whole go that is not that one:
        // before it or after it, the same.
        var nothing = AppObservation.Read("{ not json", "go-1", Scenario);
        Assert.Null(nothing.Said);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, t, [nothing, pass])).State);
        var stands = Only(Asked(Feature, t, [Delivered(Seen(Feature, t, "go-1")), AppObservation.Read("{ not json", "go-2", Scenario)]));
        Assert.Equal((AppFact.Passed, AppReason.Unreadable), (stands.State, Assert.Single(stands.Rejected).Code));
        var three = t.Go(Feature, "go-3", 3);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, three, [Delivered(Seen(Feature, three, "go-1")), AppObservation.Read("{ not json", "go-2", Scenario), Delivered(Seen(Feature, three, "go-3"))])).State);
    }

    [Fact]
    public void The_person_the_run_is_for_can_set_a_go_aside_and_nobody_else_can()
    {
        // One delivery that is no evidence and names a failure, and then pass after pass: for a person, for good.
        var t = Candidate().Go(Feature, "go-0", 1).Go(Feature, "go-1", 2).Go(Feature, "go-2", 3);
        var planted = AppObservation.Read(Seen(Feature, t, "go-0", (Count, "2")).ToJson().ToJsonString().Replace("\"schema\":1,", "\"schema\":1,\"x\":1,"), "go-0", Scenario);
        IEnumerable<AppObservation> seen = [planted, Delivered(Seen(Feature, t, "go-1")), Delivered(Seen(Feature, t, "go-2"))];
        Assert.Equal(Disagree, Repair(Only(Asked(Feature, t, seen))));

        // The person sets that go aside: nothing of it counts, and that it was set aside, by which decision, is said.
        var owner = new AppGoSetAside("go-0", AppAuthorityRole.Owner, "decision-7", "The delivery was written by a driver that has since been replaced.");
        var aside = Only(Asked(Feature, t, seen, with: r => r with { SetAside = [owner] }));
        Assert.Equal(AppFact.Passed, aside.State);
        Assert.Empty(aside.Findings);
        Assert.Contains(aside.Rejected, r => r.InvocationId == "go-0" && r.Code == AppReason.SetAside);
        Assert.Contains("decision-7", aside.Explanation);

        // Anyone else's word sets nothing aside, and that it was tried is said.
        foreach (var other in new[] { owner with { Role = AppAuthorityRole.TestDesigner }, owner with { Role = AppActorRole.Writer }, owner with { Role = "" }, owner with { DecisionId = "" } })
        {
            var refused = Only(Asked(Feature, t, seen, with: r => r with { SetAside = [other] }));
            Assert.Equal(Disagree, Repair(refused));
            Assert.Contains(AppReason.SetAside, Codes(refused));
        }
        // A go set aside is no go: it counts toward nothing, also not toward how often something was run.
        var four = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Other, 1).Troubled(Feature, "go-2", AppHostTrouble.Other, 2).Troubled(Feature, "go-3", AppHostTrouble.Other, 3).Troubled(Feature, "go-4", AppHostTrouble.Other, 4);
        Assert.Equal(Person, Repair(Only(Asked(Feature, four, []))));
        Assert.Equal((false, AppRepairCode.Infrastructure, true), Repair(Only(Asked(Feature, four, [], with: r => r with { SetAside = [owner with { InvocationId = "go-4" }] }))));
    }

    // ---- J6: the kind of work, one table, both ways of failing ----

    [Fact]
    public void What_the_kind_of_work_asks_of_the_starting_commit_is_one_table_whether_a_thing_fails_or_the_application_doesnt_run()
    {
        const string passed = AppFact.Passed, failed = AppFact.Failed, open = AppFact.Inconclusive;
        var (pass, repair, defect, baseline) = ((passed, AppRepairCode.NothingFailed, false, false), (failed, AppRepairCode.Eligible, true, false), (open, AppRepairCode.ExistingDefect, false, false), (open, AppRepairCode.Baseline, false, false));
        var kinds = new (string Name, AppPinned P, bool New)[] { ("feature", Feature, false), ("feature, written for the run", Feature, true), ("refactor", Refactor, false), ("bug fix", BugFix, false) };
        // Each row: the result / the starting commit; then feature, feature written for the run, refactor, bug fix. The same on both paths, but for one cell:
        // a bug fix that holds where the starting commit did not start is a person's (nothing that is expected was seen to fail there), and one whose thing failed there is a pass.
        var person = (open, AppRepairCode.NeedsPerson, false, false);
        var table = new Dictionary<string, (string, string, bool, bool)[]>
        {
            ["holds/holds"] = [pass, pass, pass, baseline],
            ["holds/fails"] = [pass, pass, baseline, pass],
            ["fails/fails the same"] = [defect, repair, defect, repair],
            ["fails/holds"] = [repair, repair, repair, repair],
        };
        // Failing in another way before: a thing that fails where another failed before held before, so it is new; an application that
        // doesn't run in one way where it didn't run in another before didn't run before either, and is the change's only where the change owes that it runs.
        var differently = new Dictionary<string, (string, string, bool, bool)[]> { ["thing"] = [repair, repair, repair, repair], ["application"] = [defect, repair, defect, repair] };
        foreach (var path in new[] { "thing", "application" })
            foreach (var (cell, expected) in table.Append(new("fails/fails differently", differently[path])))
                for (var k = 0; k < kinds.Length; k++)
                {
                    var (name, p, fresh) = kinds[k];
                    var (t, b) = (Candidate(), Starting());
                    var (after, before) = (new List<AppEvidence>(), new List<AppEvidence>());
                    var starting = cell.Split('/')[1];
                    for (var i = 1; i <= 2; i++)
                    {
                        if (cell.StartsWith("holds")) { t = t.Go(p, $"go-{i}", i); after.Add(Seen(p, t, $"go-{i}")); }
                        else if (path == "thing") { t = t.Go(p, $"go-{i}", i); after.Add(Seen(p, t, $"go-{i}", (Count, "2"))); }
                        else t = t.Troubled(p, $"go-{i}", AppHostTrouble.Ended, i);
                    }
                    for (var i = 1; i <= 2; i++)
                    {
                        if (starting == "holds") { b = b.Go(p, $"base-{i}", 2 + i); before.Add(Seen(p, b, $"base-{i}")); }
                        else if (path == "thing") { b = b.Go(p, $"base-{i}", 2 + i); before.Add(Seen(p, b, $"base-{i}", starting == "fails differently" ? (Code, "\"other\"") : (Count, "2"))); }
                        else b = b.Troubled(p, $"base-{i}", starting == "fails differently" ? AppHostTrouble.NotReady : AppHostTrouble.Ended, 2 + i);
                    }
                    var r = Only(Asked(p, t, D([.. after]), b, D([.. before]), fresh));
                    var want = path == "application" && cell == "holds/fails" && name == "bug fix" ? person : expected[k];
                    Assert.True((r.State, r.Repair.Code, r.Repair.Eligible, r.Repair.Retry) == want,
                        $"{path}, {cell}, {name}: {r.State} {r.Repair.Code} eligible {r.Repair.Eligible} retry {r.Repair.Retry} [{string.Join(",", Codes(r))}]; expected {want}");
                }
    }

    // ---- J7: what the numbers of masked texts give away ----

    [Fact]
    public void Masked_texts_are_numbered_for_each_scenario_by_itself_and_a_text_masked_anywhere_in_it_is_masked_everywhere_in_it()
    {
        AppPinned Secretive(string id) => Pinned(o =>
        {
            o["id"] = id; o["intent"] = AppIntent.Feature;
            o["steps"]![1]!["expect"]!["json"] = new JsonObject { ["count"] = 1, ["token"] = "tok-ABCDEFGH-1", ["note"] = "plain" };
        });
        const string token = "unchanged/json.token", note = "unchanged/json.note";
        var p = Secretive("zeta.secrets");
        var t = Candidate().Go(p, "go-1", 1).Go(p, "go-2", 2);
        // What is seen under an ordinary name is the very text that is masked under a name that says a secret: it is masked there too, by the same number.
        AppEvidence E(string go) => Seen(p, t, go, (token, "\"seen-token-XYZ\""), (note, "\"seen-token-XYZ\""));
        var r = Only(Asked(p, t, D(E("go-1"), E("go-2"))));
        var (atToken, atNote) = (r.Findings.Single(f => f.Name == token), r.Findings.Single(f => f.Name == note));
        Assert.DoesNotContain("seen-token-XYZ", r.Explanation + string.Join(" ", r.Findings.Select(f => f.Actual)) + string.Join(" ", r.Attempts.SelectMany(a => a.Assertions).Select(c => c.Actual)));
        Assert.Equal(atToken.Actual, atNote.Actual);
        Assert.StartsWith("\"(not shown #", atNote.Actual);
        Assert.Equal("\"plain\"", atNote.Expected);

        // Beside a scenario that is held back, with masked texts of its own and judged first: the disclosed one's numbers are what they are alone.
        var held = Secretive("held.secrets");
        Assert.Equal(AppCollection.Withheld, AppCollection.Of(held.Spec.Id));
        var th = Candidate().Go(held, "h-1", 1).Go(held, "h-2", 2).Go(p, "go-1", 3).Go(p, "go-2", 4);
        AppEvidence H(string go) => Seen(held, th, go, (token, $"\"held-{go}\""), (note, "\"held-note\""));
        AppEvidence Z(string go) => Seen(p, th, go, (token, "\"seen-token-XYZ\""));
        var both = Ask(new AppJudgeRequest(true, [new AppAsked(held), new AppAsked(p)], th, [.. D(H("h-1"), H("h-2"), Z("go-1"), Z("go-2"))]));
        var alone = Ask(new AppJudgeRequest(true, [new AppAsked(p)], th, [.. D(Z("go-1"), Z("go-2"))]));
        string Shown(AppJudgment j) => string.Join(" | ", j.Of("zeta.secrets")!.Findings.Select(f => $"{f.Name}: {f.Expected} / {f.Actual}"));
        Assert.Equal(Shown(alone), Shown(both));
        Assert.Contains("#1", Shown(both));
    }

    // ---- J8: a go read before it was stopped ----

    [Fact]
    public void A_go_that_went_whole_and_of_which_the_host_doesnt_yet_say_how_it_was_put_away_is_not_known_to_have_left_nothing()
    {
        var t = Candidate().Go(Feature, "go-1", 1);
        var pass = D(Seen(Feature, t, "go-1"));
        // The session vouches for a go as its driver ends, before it is stopped, and says "notRun" of how it was put away then: that is not yet known.
        var unstopped = Only(Asked(Feature, t.Go(Feature, "go-2", 2, v => v with { Cleanup = AppCleanup.NotRun }), pass));
        Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.Infrastructure, true)), (unstopped.State, Repair(unstopped)));
        Assert.Contains(AppReason.Unsuperseded, Codes(unstopped));
        // Itself too: a pass on a go that is not yet known to be put away is no pass yet.
        var self = Candidate().Go(Feature, "go-1", 1, v => v with { Cleanup = AppCleanup.NotRun });
        Assert.NotEqual(AppFact.Passed, Only(Asked(Feature, self, D(Seen(Feature, self, "go-1")))).State);
        // A go in which the application never came up, with nothing to put away, left nothing: as before.
        var never = t.Go(Feature, "go-2", 2, v => v with { Cleanup = AppCleanup.NotRun, Trouble = AppHostTrouble.Other, Process = null });
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, never, pass)).State);
    }

    // ---- J9: what is delivered of goes the host doesn't list ----

    [Fact]
    public void Deliveries_of_goes_the_host_doesnt_list_are_waited_out_four_times_and_then_said_to_a_person()
    {
        AppScenarioResult Unlisted(int n, bool said)
        {
            var listed = Candidate().Hosting(Feature, [.. Enumerable.Range(1, n).Select(i => $"go-{i:00}")]);
            var seen = Enumerable.Range(1, n).Select(i => Delivered(Seen(Feature, listed, $"go-{i:00}", (Count, "2")))).ToList();
            return Only(AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(Feature)], said ? Candidate() with { Goes = [] } : Candidate(), seen, Approved: Approving(Feature))));
        }
        // The host lists no go at all, or says nothing of its goes: what is delivered says it is of what is asked about, and nothing says a go of the host's delivered it.
        Assert.Equal((false, AppRepairCode.Pending, false), Repair(Unlisted(1, said: true)));
        Assert.Equal((false, AppRepairCode.Infrastructure, true), Repair(Unlisted(3, said: false)));
        foreach (var said in new[] { true, false })
            foreach (var n in new[] { AppJudge.Patience, 20 })
            {
                var result = Unlisted(n, said);
                Assert.True(Repair(result) == Person, $"{n} deliveries, goes {(said ? "none" : "not said")}: {result.Repair.Code} retry {result.Repair.Retry}");
                Assert.Contains(AppReason.NotListed, Codes(result));
                Assert.Empty(result.Findings);
            }
        // The same delivery four times over is one.
        var one = Candidate().Hosting(Feature, "go-01");
        var same = Enumerable.Repeat(Delivered(Seen(Feature, one, "go-01", (Count, "2"))), 6).ToList();
        Assert.Equal((false, AppRepairCode.Pending, false), Repair(Only(AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate() with { Goes = [] }, same, Approved: Approving(Feature))))));
    }
}
