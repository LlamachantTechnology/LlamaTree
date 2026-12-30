using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What the fourth review of judging application evidence found (fourth review of A7 of LT-244-P56-01): a go that
/// reached the scenario's end and was no pass, what refers to something a step kept that wasn't kept, sequences
/// that never end, a contradiction beside another failure, one question of the kind of work on every path, a pass
/// after a delivery that said a failure, a go in which nothing was started, an application that stopped answering
/// under its driver, and what is shown of a value under a name that says it is a secret.
/// </summary>
public class EngineeringApplicationJudgmentFourthReviewTests
{
    private static readonly AppPinned Feature = Pinned(AppIntent.Feature), BugFix = Pinned(AppIntent.BugFix), Refactor = Pinned(AppIntent.Refactor);
    private static readonly AppPinned Other = Pinned(o => { o["id"] = "booking.other"; o["intent"] = AppIntent.Feature; });

    /// <summary>Asked with exactly the goes the test lists, each at the place in the host's count the test gives it.</summary>
    private static AppJudgment Asked(AppPinned pinned, AppTarget target, IEnumerable<AppObservation> seen, AppTarget? starting = null, IEnumerable<AppObservation>? before = null, bool fresh = false, int rounds = 0) =>
        Ask(new AppJudgeRequest(true, [new AppAsked(pinned, fresh, rounds)], target with { Goes = target.Goes ?? [] }, [.. seen],
            starting == null ? null : starting with { Goes = starting.Goes ?? [] }, starting == null ? null : [.. before ?? []]));

    private static IEnumerable<AppObservation> D(params AppEvidence[] e) => e.Select(Delivered);

    private static (bool Eligible, string Code, bool Retry) Repair(AppScenarioResult result) => (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry);

    private static IEnumerable<(string Name, string Kind, int Seen)> Found(AppScenarioResult result) => result.Findings.Select(f => (f.Name, f.Kind, f.Seen));

    /// <summary>The target with <paramref name="goes"/> more goes of <paramref name="pinned"/>, named <paramref name="name"/>-NN, from <paramref name="first"/> on in the host's count, each changed by <paramref name="change"/>.</summary>
    private static AppTarget More(AppTarget target, AppPinned pinned, string name, int goes, long first, Func<AppJudging.Vouched, AppJudging.Vouched>? change = null) =>
        Enumerable.Range(0, goes).Aggregate(target, (t, i) => t.Go(pinned, $"{name}-{i + 1:00}", first + i, change));

    // ---- 1: a go that reached the scenario's end ----

    [Fact]
    public void Nothing_is_said_not_to_run_beside_a_go_the_host_vouches_went_whole_or_while_an_earlier_go_was_left()
    {
        var before = Starting().Go(Feature, "base-1", 4);
        var held = D(Seen(Feature, before, "base-1"));
        AppTarget Then(AppTarget first) => first.Troubled(Feature, "go-2", AppHostTrouble.Ended, 2).Troubled(Feature, "go-3", AppHostTrouble.Ended, 3);
        // The control: with no go before them, two goes that ended and a starting commit that ran since are the change's failure.
        Assert.Equal((true, AppRepairCode.Eligible, false), Repair(Only(Asked(Feature, Then(Candidate()), [], before, held))));

        void Not(string what, AppScenarioResult result)
        {
            Assert.True(result.State == AppFact.Inconclusive, $"{what}: {result.State}");
            Assert.DoesNotContain(AppReason.DoesNotRun, Codes(result));
            Assert.DoesNotContain(result.Findings, f => f.Step == "application");
            Assert.Equal((false, null), (result.Repair.Eligible, result.Key));
        }
        var plain = Then(Candidate().Go(Feature, "go-1", 1));
        // Everything held to the scenario's end, and the go was no pass: the application ran.
        Not("the driver says cleanup failed", Only(Asked(Feature, plain, D(Seen(Feature, plain, "go-1") with { Cleanup = AppCleanup.Failed }), before, held)));
        var unsure = Then(Candidate().Go(Feature, "go-1", 1, v => v with { Cleanup = AppCleanup.Uncertain }));
        Not("the host is unsure of cleanup", Only(Asked(Feature, unsure, D(Seen(Feature, unsure, "go-1")), before, held)));
        var partly = Only(Asked(Feature, plain, D(Seen(Feature, plain, "go-1").With(Count, a => a with { Outcome = AssertionOutcome.NotObserved, Actual = "null" })), before, held));
        Not("one thing not looked at", partly);
        // The host vouches that go went as a go does, and nothing was left: it saw the application run, and then saw it not run. Two things that don't agree, and no go more.
        Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(partly));
        // The same with nothing delivered for that go at all: it is the host's word that counts, and never a delivery's.
        Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(Only(Asked(Feature, plain, [], before, held))));
        // A go that passed beside them is two things that don't agree.
        var passed = Only(Asked(Feature, plain, D(Seen(Feature, plain, "go-1")), before, held));
        Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(passed));
        // An earlier go at that commit that the host left something of, with nothing delivered: what holds the port may be that.
        var left = Then(Candidate().Go(Feature, "go-1", 1, v => v with { Cleanup = AppCleanup.Failed, Trouble = AppHostTrouble.Other }));
        Not("an earlier go was left", Only(Asked(Feature, left, [], before, held)));
        // Another scenario's go at that commit that was left counts the same: it is the same machine and the same build.
        var others = Then(Candidate() with { Goes = [Hosted(Other, Candidate(), "other-1", 1, v => v with { Cleanup = AppCleanup.Failed })] });
        Not("another scenario's go was left", Only(Asked(Feature, others, [], before, held)));
    }

    // ---- 2: what refers to something a step kept ----

    private static AppPinned Chained() => Pinned(new JsonObject
    {
        ["schema"] = 1, ["id"] = "booking.chain", ["version"] = 1, ["intent"] = AppIntent.Feature, ["required"] = true,
        ["profile"] = Profile, ["driver"] = "http", ["fixture"] = BookingSample.Seed, ["timeoutSeconds"] = 30,
        ["steps"] = new JsonArray(
            new JsonObject { ["id"] = "book", ["action"] = "postJson", ["path"] = "/bookings", ["body"] = new JsonObject { ["start"] = "2030-01-15T13:00:00Z", ["end"] = "2030-01-15T14:00:00Z" }, ["expect"] = new JsonObject { ["status"] = 201 }, ["capture"] = new JsonObject { ["id"] = "id" } },
            new JsonObject { ["id"] = "after", ["action"] = "getJson", ["path"] = "/bookings/last", ["expect"] = new JsonObject { ["status"] = 200, ["json"] = new JsonObject { ["id"] = new JsonObject { ["captured"] = "id" } } } }),
    });

    private static string Json(string text) => JsonValue.Create(text)!.ToJsonString();

    private static AppCut CutOf(string text) => new(text.Length, "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))));

    [Fact]
    public void What_refers_to_something_a_step_kept_is_not_compared_where_it_was_not_kept_and_a_cut_text_is_kept_as_what_it_was()
    {
        const string kept = "book/capture.id", given = "after/json.id";
        var chain = Chained();
        var target = Candidate().Go(chain, "go-1", 2).Go(chain, "go-2", 3);
        var whole = new string('t', 5000);
        var (begin, cut) = (Json(whole[..3998]), CutOf(whole));
        AppEvidence Saw(string go, string id, string back, AppCut? idCut = null, AppCut? backCut = null, string idSaid = AssertionOutcome.Held, string backSaid = AssertionOutcome.Held) =>
            Seen(chain, target, go, (kept, id), (given, back)).With(kept, a => a with { Cut = idCut, Outcome = idSaid }).With(given, a => a with { Cut = backCut, Outcome = backSaid });
        string At(AppScenarioResult result, string name) => result.Attempts[0].Assertions.Single(c => c.Name == name).Result;

        // The comparison itself: a name nothing was kept under is not compared, never failed.
        Assert.Equal(AppCompare.NotComparable, AppJudge.Compare(AppDriverName.Http, "json.id", """{"captured":"id"}""", "\"b-7\"", says: true));
        Assert.Equal(AppCompare.NotComparable, AppJudge.Compare(AppDriverName.Http, "json.id", """{"captured":"id"}""", "\"b-7\"", new Dictionary<string, string>(), says: true));
        Assert.Equal(AppCompare.NotComparable, AppJudge.Compare(AppDriverName.Http, "json.items", """{"type":"array","count":1,"where":{"id":{"captured":"id"}}}""", """[{"id":"b-7"}]""", says: true));
        Assert.Equal(AppCompare.Held, AppJudge.Compare(AppDriverName.Http, "json.id", """{"captured":"id"}""", "\"b-7\"", new Dictionary<string, string> { ["id"] = "\"b-7\"" }, says: true));
        Assert.Equal(AppCompare.Failed, AppJudge.Compare(AppDriverName.Http, "json.id", """{"captured":"id"}""", "\"b-8\"", new Dictionary<string, string> { ["id"] = "\"b-7\"" }, says: true));

        // A long id kept and given back the very same, both cut by an honest driver: both hold, and the go passes.
        var same = Only(Asked(chain, target, D(Saw("go-1", begin, begin, cut, cut))));
        Assert.True(same.State == AppFact.Passed, same.Explanation);
        Assert.Equal((AppCompare.Held, AppCompare.Held), (At(same, kept), At(same, given)));
        // Another long text given back, as long or not: that fails, like any other text.
        var another = CutOf(new string('t', 4999) + "u");
        var differs = Only(Asked(chain, target, D(Saw("go-1", begin, begin, cut, another, backSaid: AssertionOutcome.Failed), Saw("go-2", begin, begin, cut, another, backSaid: AssertionOutcome.Failed))));
        Assert.Equal((AppFact.Failed, AppCompare.Failed), (differs.State, At(differs, given)));
        Assert.Equal([(given, AppFindingKind.New, 2)], Found(differs));
        var shorter = Only(Asked(chain, target, D(Saw("go-1", begin, "\"b-7\"", cut, backSaid: AssertionOutcome.Failed))));
        Assert.Equal(AppCompare.Failed, At(shorter, given));

        // There was no first reply: what the second gives back is compared with nothing. Not a failure, in however many goes.
        // The first reply came and had no id: that is the failure, at what was to be kept, and what refers to it is not one more.
        foreach (var silent in new[] { false, true })
        {
            AppEvidence None(string go) => silent
                ? Saw(go, "null", "\"b-7\"", idSaid: AssertionOutcome.Failed).With("book/status", a => a with { Actual = "null", Outcome = AssertionOutcome.Failed })
                : Saw(go, "null", "\"b-7\"", idSaid: AssertionOutcome.Failed);
            var none = Only(Asked(chain, target, D(None("go-1"), None("go-2"))));
            Assert.True(none.State == (silent ? AppFact.Inconclusive : AppFact.Failed), $"{silent}: {none.State} {none.Explanation}");
            Assert.Contains(At(none, given), new[] { AppCompare.NotComparable, AppCompare.NotObserved });
            if (silent)
            {
                Assert.Empty(none.Findings);
                Assert.Equal((false, null), (none.Repair.Eligible, none.Key));
            }
            else Assert.Equal([(kept, AppFindingKind.New, 2)], Found(none));
            Assert.DoesNotContain(AppReason.OutcomeDisagrees, Codes(none));
        }
        // Something kept that is no text and no number is the failure there; what refers to it is not one more.
        var list = Only(Asked(chain, target, D(Saw("go-1", "[1]", "\"b-7\"", idSaid: AssertionOutcome.Failed), Saw("go-2", "[1]", "\"b-7\"", idSaid: AssertionOutcome.Failed))));
        Assert.Equal([(kept, AppFindingKind.New, 2)], Found(list));
        Assert.Equal(AppCompare.NotComparable, At(list, given));
    }

    // ---- 3: nothing is run for ever ----

    [Fact]
    public void Go_after_go_at_one_thing_with_no_answer_is_a_persons_whatever_was_waited_for_and_however_the_goes_went()
    {
        (bool, string, bool) person = (false, AppRepairCode.NeedsPerson, false);
        // The count is of every go the host started at exactly what is waited for, the first among them: four, and the answer is a person's.
        // One whole go that failed, and then goes that show nothing: the failure is not seen again, and is not asked for again for ever.
        // What is counted for a failure seen once is the goes since it that brought nothing whole: four of those.
        foreach (var kind in new[] { "other", "nothing" })
        {
            AppScenarioResult After(int goes)
            {
                var t = More(Candidate().Go(Feature, "go-00", 1), Feature, "go", goes, 2, kind == "nothing" ? null : v => v with { Trouble = AppHostTrouble.Other });
                return Only(Asked(Feature, t, D(Seen(Feature, t, "go-00", (Count, "2")))));
            }
            Assert.Equal((false, AppRepairCode.Repeat, true), Repair(After(AppJudge.Patience - 1)));
            var stuck = After(AppJudge.Patience);
            Assert.True(Repair(stuck) == person, $"{kind}: {Repair(stuck)}");
            Assert.Contains(AppReason.NeverWhole, Codes(stuck));
            Assert.Equal([(Count, AppFindingKind.New, 1)], Found(stuck));
            Assert.Equal(person, Repair(After(40)));
        }
        // Where the goes after it are goes in which the host saw the application not run, twice the same: the host saw it run and saw it not run, and that is a person's at once.
        var fell = Candidate().Go(Feature, "go-00", 1).Troubled(Feature, "go-01", AppHostTrouble.Ended, 2).Troubled(Feature, "go-02", AppHostTrouble.Ended, 3);
        Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(Only(Asked(Feature, fell, D(Seen(Feature, fell, "go-00", (Count, "2")))))));
        // A pass, and then goes that deliver what can't be read, or that the host can't put away.
        foreach (var unreadable in new[] { true, false })
        {
            AppScenarioResult After(int goes)
            {
                var t = More(Candidate().Go(Feature, "go-00", 1), Feature, "go", goes, 2, unreadable ? null : v => v with { Cleanup = AppCleanup.Uncertain });
                return Only(Asked(Feature, t, [Delivered(Seen(Feature, t, "go-00")), .. unreadable ? Enumerable.Range(1, goes).Select(i => AppObservation.Read("{ not json", $"go-{i:00}", Scenario)) : []]));
            }
            // What can't be read and calls nothing failed holds nothing back by itself, before a pass or after it: the pass of the whole go that is not one of those stands.
            // But go after go of them after the pass, with no whole go since, is a driver that may fail in a way it can't say: at Patience that is a person's.
            if (unreadable)
            {
                foreach (var n in new[] { 1, 2, AppJudge.Patience - 1 }) Assert.Equal((AppFact.Passed, n), (After(n).State, After(n).Rejected.Count));
                var silent = After(AppJudge.Patience);
                Assert.Equal((AppFact.Inconclusive, person), (silent.State, Repair(silent)));
                Assert.Contains("saidNothingSince", Codes(silent));
                continue;
            }
            Assert.Equal((false, AppRepairCode.Infrastructure, true), Repair(After(AppJudge.Patience - 2)));
            Assert.True(Repair(After(AppJudge.Patience - 1)) == person, $"{unreadable}: {Repair(After(AppJudge.Patience - 1))}");
            Assert.NotEqual(AppFact.Passed, After(AppJudge.Patience).State);
        }
        // The starting commit ran once, before the result stopped running, and never whole again.
        foreach (var troubled in new[] { true, false })
        {
            AppScenarioResult After(int goes)
            {
                var down = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 2).Troubled(Feature, "go-2", AppHostTrouble.Ended, 3);
                var b = More(Starting().Go(Feature, "base-00", 1), Feature, "base", goes, 4, troubled ? v => v with { Trouble = AppHostTrouble.Other } : null);
                return Only(Asked(Feature, down, [], b, D(Seen(Feature, b, "base-00"))));
            }
            Assert.Equal((false, AppRepairCode.Baseline, false), Repair(After(1)));
            Assert.True(Repair(After(AppJudge.Patience)) == person, $"{troubled}: {Repair(After(AppJudge.Patience))}");
        }
        // A refactor's failure waits for the starting commit, which never goes whole; or which is not the commit the result was made from. Goes that are goes
        // at something else are no part of the count (a run's history is not counted against what is asked about now): there only the caller's own count bounds it.
        var twice = Candidate().Go(Refactor, "go-1", 1).Go(Refactor, "go-2", 2);
        var fails = D(Seen(Refactor, twice, "go-1", (Count, "2")), Seen(Refactor, twice, "go-2", (Count, "2"))).ToList();
        Assert.Equal((false, AppRepairCode.Baseline, true), Repair(Only(Asked(Refactor, twice, fails, Starting(), []))));
        Assert.Equal((false, AppRepairCode.Baseline, true), Repair(Only(Asked(Refactor, twice, fails, More(Starting(), Refactor, "base", AppJudge.Patience - 1, 3, v => v with { Trouble = AppHostTrouble.Other }), []))));
        Assert.Equal(person, Repair(Only(Asked(Refactor, twice, fails, More(Starting(), Refactor, "base", AppJudge.Patience, 3, v => v with { Trouble = AppHostTrouble.Other }), []))));
        var elsewhere = More(Starting(), Refactor, "base", AppJudge.Patience, 3, v => v with { TaskId = "t4" });
        Assert.Equal((false, AppRepairCode.Baseline, true), Repair(Only(Asked(Refactor, twice, fails, elsewhere, []))));
        Assert.Equal(person, Repair(Only(Asked(Refactor, twice, fails, elsewhere, [], rounds: AppJudge.MostRounds))));
        Assert.Equal((false, AppRepairCode.Baseline, true), Repair(Only(Asked(Refactor, twice, fails, Starting() with { Commit = Hex('e') }, []))));
        var unbound = Only(Asked(Refactor, twice, fails, More(Starting() with { Commit = Hex('e') }, Refactor, "base", AppJudge.Patience, 3), []));
        Assert.Equal(person, Repair(unbound));
        Assert.Contains(AppReason.BaselineMissing, Codes(unbound));
        // What there is, is of something that has changed since, delivery after delivery.
        var older = Candidate(Hex('d'), Hex('3'));
        AppScenarioResult Stale(int deliveries) => Only(Asked(Feature, Candidate(), D([.. Enumerable.Range(1, deliveries).Select(i => Seen(Feature, older, $"old-{i:00}"))])));
        Assert.Equal((AppFact.Stale, (false, AppRepairCode.Stale, true)), (Stale(1).State, Repair(Stale(1))));
        // That too is of another commit, and never counts against this one: the caller's count of how often it ran this again is what ends it.
        Assert.Equal((false, AppRepairCode.Stale, true), Repair(Stale(40)));
        Assert.Equal(person, Repair(Only(Asked(Feature, Candidate(), D(Seen(Feature, older, "old-01")), rounds: AppJudge.MostRounds))));
    }

    [Fact]
    public void A_go_at_something_else_that_was_not_put_away_holds_a_scenario_back_only_where_it_shows_something_of_it_and_never_for_ever()
    {
        // Each round this scenario goes whole and passes, and then another scenario's go is left in a way the host isn't sure of: nothing says anything of it is in this one's way.
        AppScenarioResult Rounds(int rounds, Func<AppJudging.Vouched, int, AppJudging.Vouched> left)
        {
            var t = Candidate();
            var seen = new List<AppEvidence>();
            for (var i = 0; i < rounds; i++)
            {
                t = t.Go(Feature, $"go-{i:00}", 2 * i + 1);
                seen.Add(Seen(Feature, t, $"go-{i:00}"));
                var at = i;
                t = t with { Goes = [.. t.Goes!, Hosted(Other, t, $"other-{i:00}", 2 * i + 2, v => left(v, at))] };
            }
            return Only(Asked(Feature, t, D([.. seen])));
        }
        foreach (var rounds in new[] { 1, 3, 10 })
            Assert.True(Rounds(rounds, (v, _) => v with { Cleanup = AppCleanup.Uncertain }).State == AppFact.Passed, $"{rounds} rounds");
        // Where the host says something of it was left, or it was answered by the process that answered this scenario's go, it holds a pass back until this scenario's next whole go.
        var known = Rounds(1, (v, _) => v with { Cleanup = AppCleanup.Failed });
        Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.Infrastructure, true)), (known.State, Repair(known)));
        Assert.Contains(AppReason.Unsuperseded, Codes(known));
        var shared = Rounds(1, (v, i) => v with { Cleanup = AppCleanup.Uncertain, Process = Started($"go-{i:00}") });
        Assert.Equal(AppFact.Inconclusive, shared.State);
        // And not for ever: after as many whole goes, each followed by one, it is a person's.
        Assert.Equal((false, AppRepairCode.Infrastructure, true), Repair(Rounds(AppJudge.Patience - 1, (v, _) => v with { Cleanup = AppCleanup.Failed })));
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(Rounds(AppJudge.Patience, (v, _) => v with { Cleanup = AppCleanup.Failed })));
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(Rounds(10, (v, _) => v with { Cleanup = AppCleanup.Failed })));

        // A go only to look, and a go of another run, are goes at something else the same way.
        var look = Candidate().Go(Feature, "go-1", 1);
        look = look with { Goes = [.. look.Goes!, Hosted(Feature, look, "look-1", 2, v => v with { Purpose = CheckPurpose.Diagnostic, Cleanup = AppCleanup.Uncertain })] };
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, look, D(Seen(Feature, look, "go-1")))).State);
        var elsewhere = Candidate().Go(Feature, "go-1", 1);
        elsewhere = elsewhere with { Goes = [.. elsewhere.Goes!, Hosted(Feature, elsewhere, "elsewhere-1", 2, v => v with { RunId = "another-run", Cleanup = AppCleanup.Failed })] };
        Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.Infrastructure, true)), (Only(Asked(Feature, elsewhere, D(Seen(Feature, elsewhere, "go-1")))).State, Repair(Only(Asked(Feature, elsewhere, D(Seen(Feature, elsewhere, "go-1")))))));
        var again = elsewhere.Go(Feature, "go-2", 3);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, again, D(Seen(Feature, again, "go-1"), Seen(Feature, again, "go-2")))).State);

        // A go in which nothing was started left nothing: only what the host could not put away, or isn't sure of, is unclean.
        var nothing = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2, v => v with { Cleanup = AppCleanup.NotRun, Trouble = AppHostTrouble.Other, Process = null, Build = null });
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, nothing, D(Seen(Feature, nothing, "go-1")))).State);
        foreach (var cleanup in new[] { AppCleanup.Failed, AppCleanup.Uncertain, "Complete", "" })
        {
            var unclean = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2, v => v with { Cleanup = cleanup, Trouble = AppHostTrouble.Other });
            Assert.True(Only(Asked(Feature, unclean, D(Seen(Feature, unclean, "go-1")))).State == AppFact.Inconclusive, cleanup);
        }
    }

    // ---- 4: a contradiction is for a person whichever path made the failure ----

    [Fact]
    public void Goes_that_dont_agree_are_for_a_person_also_beside_something_no_longer_seen()
    {
        var capturing = Pinned(o => { o["intent"] = AppIntent.Feature; o["steps"]![0]!["capture"] = new JsonObject { ["id"] = "id" }; });
        const string kept = "contained/capture.id";
        var b = Starting().Go(capturing, "base-1", 1);
        var t = Candidate().Go(capturing, "go-1", 2).Go(capturing, "go-2", 3);
        AppEvidence Had(AppTarget at, string go) => Seen(capturing, at, go, (kept, "\"b-1\"")).With(kept, a => a with { Outcome = AssertionOutcome.Held });
        AppEvidence Gone(string go, params (string, string)[] saw) => Seen(capturing, t, go, [(kept, "null"), .. saw]).With(kept, a => a with { Outcome = AssertionOutcome.Failed });
        // The control: gone twice, and nothing else differs.
        Assert.Equal((true, AppRepairCode.Eligible, false), Repair(Only(Asked(capturing, t, D(Gone("go-1"), Gone("go-2")), b, D(Had(b, "base-1"))))));

        var result = Only(Asked(capturing, t, D(Gone("go-1"), Gone("go-2", (Count, "2"))), b, D(Had(b, "base-1"))));

        Assert.Equal(AppFact.Inconclusive, result.State);
        Assert.Contains(AppReason.Contradictory, Codes(result));
        Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(result));
        Assert.Null(result.Key);
    }

    // ---- 5: one question of the kind of work, on every path ----

    [Fact]
    public void What_failed_before_as_after_is_the_changes_only_for_a_bug_fix_and_for_a_scenario_written_for_it()
    {
        AppScenarioResult Both(AppPinned pinned, bool fresh = false, params (string, string)[] more)
        {
            var b = Starting().Go(pinned, "base-1", 1).Go(pinned, "base-2", 2);
            var t = Candidate().Go(pinned, "go-1", 3).Go(pinned, "go-2", 4);
            return Only(Asked(pinned, t, D(Seen(pinned, t, "go-1", [(Count, "2"), .. more]), Seen(pinned, t, "go-2", [(Count, "2"), .. more])),
                b, D(Seen(pinned, b, "base-1", (Count, "2")), Seen(pinned, b, "base-2", (Count, "2"))), fresh));
        }
        // A feature whose scenario was there before, and a refactor: nothing new came with the change, as where the application didn't run before either.
        foreach (var pinned in new[] { Feature, Refactor })
        {
            var old = Both(pinned);
            Assert.True(old.State == AppFact.Inconclusive, $"{pinned.Spec.Intent}: {old.State}");
            Assert.Equal([AppReason.PreexistingFailure], Codes(old));
            Assert.Equal((false, AppRepairCode.ExistingDefect, false), Repair(old));
            Assert.Equal([(Count, AppFindingKind.Existing, 2)], Found(old));
            Assert.Null(old.Key);
        }
        // A bug fix owes it, and so does a feature for a scenario written for this run.
        foreach (var owed in new[] { Both(BugFix), Both(Feature, fresh: true) })
        {
            Assert.Equal(AppFact.Failed, owed.State);
            Assert.Equal((true, AppRepairCode.Eligible, false), Repair(owed));
            Assert.Equal([Count], owed.Repair.Assertions);
        }
        // Beside something new, a feature is given what is new, and what was there before is shown as that.
        var mixed = Both(Feature, false, (Code, "\"x\""));
        Assert.Equal(AppFact.Failed, mixed.State);
        Assert.Equal([(Code, AppFindingKind.New, 2), (Count, AppFindingKind.Existing, 2)], Found(mixed));
        Assert.Equal([Code], mixed.Repair.Assertions);
    }

    // ---- 6: a pass after a delivery that said a failure ----

    [Fact]
    public void A_pass_after_a_go_whose_delivery_said_a_failure_is_for_a_person_however_that_delivery_was_dropped()
    {
        var t = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2);
        var (fail, pass) = (Seen(Feature, t, "go-1", (Count, "2")), Seen(Feature, t, "go-2"));
        var second = Seen(Feature, t, "go-1", (Count, "3")) with { EvidenceId = "evidence-go-1-again" };
        var extra = fail with { Assertions = [.. fail.Assertions, new AppAssertion("unchanged", "json.extra", 99, AssertionOutcome.Held, "1", "1")] };
        var verdict = fail.ToJson();
        verdict["verdict"] = "failed";
        (string What, AppObservation[] Bad)[] dropped =
        [
            ("a second, different delivery", [.. D(fail, second)]),
            ("one thing too many", [.. D(extra)]),
            ("cut short by its own word", [.. D(fail with { Completion = AppCompletion.Incomplete })]),
            ("not whole evidence, and readable enough to say what failed", [AppObservation.Read(verdict.ToJsonString(), "go-1", Scenario)]),
        ];
        foreach (var (what, bad) in dropped)
        {
            var result = Only(Asked(Feature, t, [.. bad, Delivered(pass)]));
            Assert.True(result.State == AppFact.Inconclusive, $"{what}: {result.State} {result.Explanation}");
            Assert.Contains(AppReason.Contradictory, Codes(result));
            Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(result));
            // What a go read and found wrong before it was cut short is read: beside a pass it is a thing that held in one go and failed in another,
            // and by itself the failure it is, seen once and run again.
            var read = what == "cut short by its own word";
            // What it said failed is still shown, as something that counts for nothing by itself.
            if (!read) Assert.Contains(result.Findings, f => f.Name == Count && f.Kind == AppFindingKind.Unconfirmed);
            // By itself it is no failure, and the go is run again.
            var alone = Only(Asked(Feature, t, bad));
            Assert.True(alone.State == (read ? AppFact.Failed : AppFact.Inconclusive) && !alone.Repair.Eligible && alone.Repair.Retry, $"{what}, alone: {alone.State} {alone.Repair.Code}");
        }
        // What can't be read at all said nothing anyone knows: its go is unclean, and a later whole go settles it. (Whether it said a failure is not known here.)
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, t, [AppObservation.Read("{", "go-1", Scenario), Delivered(pass)])).State);
        // A bad delivery that said no failure is settled by a later whole go as before.
        var fine = Seen(Feature, t, "go-1");
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, t, [.. D(fine with { Assertions = [.. fine.Assertions, new AppAssertion("unchanged", "json.extra", 99, AssertionOutcome.Held, "1", "1")] }), Delivered(pass)])).State);
    }

    // ---- 8: an application that stopped answering while its driver ran ----

    [Fact]
    public void An_application_that_stopped_answering_under_its_driver_is_never_by_that_a_failure_of_the_change()
    {
        Assert.Equal([AppHostTrouble.Ended, AppHostTrouble.NotReady], AppHostTrouble.All);
        var before = Starting().Go(Feature, "base-1", 9);
        var held = D(Seen(Feature, before, "base-1"));
        AppScenarioResult Goes(int goes, string trouble) => Only(Asked(Feature, More(Candidate(), Feature, "go", goes, 1, v => v with { Trouble = trouble }), [], before, held));
        // The control: never ready, twice, with the starting commit run since.
        Assert.Equal((AppFact.Failed, (true, AppRepairCode.Eligible, false)), (Goes(2, AppHostTrouble.NotReady).State, Repair(Goes(2, AppHostTrouble.NotReady))));

        foreach (var goes in new[] { 2, 3 })
        {
            var result = Goes(goes, AppHostTrouble.Unresponsive);
            Assert.True(result.State == AppFact.Inconclusive, $"{goes}: {result.State}");
            Assert.Empty(result.Findings);
            Assert.DoesNotContain(AppReason.DoesNotRun, Codes(result));
            Assert.Equal((false, AppRepairCode.Infrastructure, true), Repair(result));
            Assert.Null(result.Key);
        }
        var four = Goes(AppJudge.Patience, AppHostTrouble.Unresponsive);
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(four));
        Assert.Contains(AppReason.UnresponsiveUnderDriver, Codes(four));
        Assert.DoesNotContain(AppReason.NeverWhole, Codes(four));
        Assert.Contains("stopped answering each time while its driver was running", four.Explanation);
        // Beside a go that held: two things that don't agree.
        var mixed = Candidate().Go(Feature, "go-1", 1).Troubled(Feature, "go-2", AppHostTrouble.Unresponsive, 2);
        Assert.Equal((false, AppRepairCode.Contradictory, false), Repair(Only(Asked(Feature, mixed, D(Seen(Feature, mixed, "go-1")), before, held))));
    }

    [Fact]
    public void An_end_under_the_driver_as_the_session_host_itself_vouches_for_it_is_no_failure_of_the_change()
    {
        // The session host's own values, under its own check value: goes that did not end whole, as it says them once their sessions are stopped.
        var folder = Path.Combine(Path.GetTempPath(), "lt-judge-" + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            var host = new AppSessions(Path.Combine(folder, "sessions"), Path.Combine(folder, "host"));
            var (t, b) = (Candidate(), Starting().Go(Feature, "base-1", 9));
            AppHostGo Ended(string go, long sequence, string trouble)
            {
                var said = host.Vouch(new AppGoObserved(go, "session-" + go, t.Commit, Built(t.Commit, go), "", "")
                {
                    Tree = t.Tree, Profile = Feature.Spec.Profile, Identity = Feature.Identity, Cleanup = AppCleanup.Complete, Purpose = t.Purpose,
                    RunId = t.RunId, TaskId = t.TaskId, AttemptId = t.AttemptId, Sequence = sequence, Whole = false, Trouble = trouble,
                });
                // Not to be had as a go that went whole, and not at all once a part of it is changed.
                Assert.Null(host.Vouched(said));
                Assert.Null(AppVouchedGo.Of(host, said with { Trouble = trouble == AppHostTrouble.Ended ? AppHostTrouble.EndedUnderDriver : AppHostTrouble.Ended }, whole: false));
                var vouched = AppVouchedGo.Of(host, said, whole: false);
                Assert.NotNull(vouched);
                return AppHostGo.Of(vouched)!;
            }
            AppScenarioResult Judged(int goes, string trouble) => Only(Asked(Feature, t with { Goes = [.. Enumerable.Range(1, goes).Select(i => Ended($"go-{i}", i, trouble))] }, [], b, D(Seen(Feature, b, "base-1"))));

            // The session's word for an end while the driver ran is the judge's: no failure of the change, however often, and a person's after four.
            Assert.Equal("endedUnderDriver", AppHostTrouble.EndedUnderDriver);
            var twice = Judged(2, AppHostTrouble.EndedUnderDriver);
            Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.Infrastructure, true)), (twice.State, Repair(twice)));
            Assert.Empty(twice.Findings);
            var four = Judged(AppJudge.Patience, AppHostTrouble.EndedUnderDriver);
            Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(four));
            Assert.Contains(AppReason.EndedUnderDriver, Codes(four));
            // The same host's word for an end with no driver running is one: the application doesn't run with this change.
            var alone = Judged(2, AppHostTrouble.Ended);
            Assert.Equal((AppFact.Failed, true), (alone.State, alone.Repair.Eligible));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---- 9: smaller things ----

    [Fact]
    public void Goes_one_after_the_other_are_so_among_all_the_hosts_goes_at_that_commit()
    {
        var before = Starting().Go(Feature, "base-1", 9);
        var held = D(Seen(Feature, before, "base-1"));
        // Another scenario's go ran between the two that ended: not two in a row.
        var t = Candidate().Troubled(Feature, "go-1", AppHostTrouble.Ended, 1);
        t = t with { Goes = [.. t.Goes!, Hosted(Other, t, "other-1", 2)] };
        t = t.Troubled(Feature, "go-3", AppHostTrouble.Ended, 3);
        var apart = Only(Asked(Feature, t, [], before, held));
        Assert.Equal((AppFact.Inconclusive, false), (apart.State, apart.Repair.Eligible));
        Assert.Empty(apart.Findings);
        // One more that ended, right after: two in a row.
        var row = Only(Asked(Feature, t.Troubled(Feature, "go-4", AppHostTrouble.Ended, 4), [], before, held));
        Assert.Equal((AppFact.Failed, true), (row.State, row.Repair.Eligible));
    }

    [Fact]
    public void A_list_of_the_hosts_goes_with_nothing_in_one_place_is_refused_in_words()
    {
        var t = Candidate().Go(Feature, "go-1", 1);
        foreach (var starting in new[] { false, true })
        {
            var broken = t with { Goes = [.. t.Goes!, AppHostGo.Of(null)!] };
            var result = Only(starting
                ? Asked(Feature, t, D(Seen(Feature, t, "go-1")), Starting() with { Goes = [AppHostGo.Of(null)!] }, [])
                : Asked(Feature, broken, D(Seen(Feature, t, "go-1"))));
            Assert.Equal((AppFact.Inconclusive, AppReason.TargetNotSaid), (result.State, Assert.Single(Codes(result))));
            Assert.Empty(result.Attempts);
        }
    }

    [Fact]
    public void What_is_under_a_name_that_says_it_is_a_secret_is_not_shown_by_a_judgment()
    {
        const string token = "unchanged/json.token";
        var pinned = Pinned(s => { s["intent"] = AppIntent.Feature; s["steps"]![1]!["expect"]!["json"]!["token"] = "expected-s3cr3t"; });
        var t = Candidate().Go(pinned, "go-1", 1).Go(pinned, "go-2", 2);

        var result = Only(Asked(pinned, t, D(Seen(pinned, t, "go-1", (token, "\"seen-s3cr3t\"")), Seen(pinned, t, "go-2", (token, "\"seen-s3cr3t\"")))));

        Assert.Equal([(token, AppFindingKind.New, 2)], Found(result));
        var said = string.Join(" ", [result.Explanation, result.Summary, result.Findings[0].Expected, result.Findings[0].Actual, result.Fact.Expected, result.Fact.Actual,
            .. result.Reasons.Select(r => r.Why), .. result.Attempts.SelectMany(a => a.Assertions).SelectMany(c => new[] { c.Expected, c.Actual })]);
        Assert.DoesNotContain("s3cr3t", said);
        // In its place stands the store's own mask (a text, written as the store writes it), numbered within the one judgment: the same text by the same number wherever it stands in it,
        // so that what was expected and what was seen are told equal or different, and neither is read.
        var (expected, actual) = (result.Findings[0].Expected, result.Findings[0].Actual!);
        Assert.Matches(@"^""\(not shown #[12], 15 characters\)""$", expected);
        Assert.Matches(@"^""\(not shown #[12], 11 characters\)""$", actual);
        Assert.NotEqual(expected, actual);
        Assert.All(result.Attempts.SelectMany(a => a.Assertions).Where(c => c.Step + "/" + c.Id == token), c => Assert.Equal((expected, actual), (c.Expected, c.Actual)));
        Assert.Equal(2, result.Attempts.SelectMany(a => a.Assertions).Count(c => c.Step + "/" + c.Id == token));
        // Seen as it is expected, it carries the number of what is expected.
        var same = Only(Asked(pinned, t, D(Seen(pinned, t, "go-1", (token, "\"expected-s3cr3t\"")))));
        var held = same.Attempts.SelectMany(a => a.Assertions).Single(c => c.Step + "/" + c.Id == token);
        Assert.Equal(("\"(not shown #1, 15 characters)\"", "\"(not shown #1, 15 characters)\""), (held.Expected, held.Actual));
        // Only a text is masked, as in the store: a number under such a name is shown as written, and so is what a matcher says without saying a value.
        var typed = Pinned(s => { s["intent"] = AppIntent.Feature; s["steps"]![1]!["expect"]!["json"]!["token"] = new JsonObject { ["type"] = "string" }; });
        var counted = Only(Asked(typed, Candidate().Go(typed, "go-1", 1), D(Seen(typed, Candidate().Go(typed, "go-1", 1), "go-1", (token, "7")))));
        var number = counted.Attempts.SelectMany(a => a.Assertions).Single(c => c.Step + "/" + c.Id == token);
        Assert.Equal(("""{"type":"string"}""", "7"), (number.Expected, number.Actual));
        // What is under a name that says nothing is shown as it was.
        var plain = Only(Asked(pinned, t, D(Seen(pinned, t, "go-1", (Count, "2")), Seen(pinned, t, "go-2", (Count, "2")))));
        Assert.Equal("2", plain.Findings[0].Actual);
    }
}
