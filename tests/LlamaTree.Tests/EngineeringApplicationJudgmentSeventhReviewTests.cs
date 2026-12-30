using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What the lead asked of judging application evidence after its eighth round (round 9 of A7 of LT-244-P56-01): the
/// store's mask as it is written now (with how long the text is), a text a worker wrote to look like a mask, the
/// session's word for a go whose putting away is not yet known, and a delivery that can't be read and calls
/// nothing failed, which counts the same whether it came before the pass or after it.
/// </summary>
public class EngineeringApplicationJudgmentSeventhReviewTests
{
    private static readonly AppPinned Feature = Pinned(AppIntent.Feature);

    private static AppJudgment Asked(AppPinned pinned, AppTarget target, IEnumerable<AppObservation> seen) =>
        Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], target with { Goes = target.Goes ?? [] }, [.. seen]));

    private static IEnumerable<AppObservation> D(params AppEvidence[] e) => e.Select(Delivered);

    private static (bool Eligible, string Code, bool Retry) Repair(AppScenarioResult result) => (result.Repair.Eligible, result.Repair.Code, result.Repair.Retry);

    private static AppPinned Secretive() => Pinned(o =>
    {
        o["intent"] = AppIntent.Feature;
        o["steps"]![1]!["expect"]!["json"] = new JsonObject { ["count"] = 1, ["token"] = "tok-ABCDEFGH-1", ["password"] = "tok-ABCDEFGH-1", ["note"] = "plain", ["memo"] = "plain" };
    });

    private const string Token = "unchanged/json.token", Password = "unchanged/json.password", Note = "unchanged/json.note", Memo = "unchanged/json.memo";

    // ---- 1: the mask, with how long the text is ----

    [Fact]
    public void A_masked_text_has_one_number_wherever_it_stands_in_a_scenario_and_how_long_it_is_tells_no_two_texts_to_be_one()
    {
        var p = Secretive();
        var t = Candidate().Go(p, "go-1", 1).Go(p, "go-2", 2);
        // Two texts of one length under two names that say a secret, and the first of them again under a name that says nothing.
        AppEvidence E(string go) => Seen(p, t, go, (Token, "\"seen-token-XYZ\""), (Password, "\"seen-token-ABC\""), (Note, "\"seen-token-XYZ\""));
        var r = Only(Asked(p, t, D(E("go-1"), E("go-2"))));
        AppFinding At(string name) => r.Findings.Single(f => f.Name == name);
        // What is expected under both names is one text: one number and one length, in the store's own words.
        Assert.Matches(@"^""\(not shown #[123], 14 characters\)""$", At(Token).Expected);
        Assert.Equal(At(Token).Expected, At(Password).Expected);
        // What was seen: the same text has the same number and the same length under the name that says a secret and under the one that says nothing,
        Assert.Matches(@"^""\(not shown #[123], 14 characters\)""$", At(Token).Actual!);
        Assert.Equal(At(Token).Actual, At(Note).Actual);
        // and another text of that very length has another number: the length shown makes no two texts one, and none of them the expected one.
        Assert.Matches(@"^""\(not shown #[123], 14 characters\)""$", At(Password).Actual!);
        Assert.Equal(3, new[] { At(Token).Expected, At(Token).Actual, At(Password).Actual }.Distinct().Count());
        Assert.DoesNotContain("seen-token", r.Explanation + string.Join(" ", r.Findings.Select(f => f.Actual)) + string.Join(" ", r.Attempts.SelectMany(a => a.Assertions).Select(c => c.Actual)));
        // In every go the same.
        foreach (var name in new[] { Token, Password, Note })
            Assert.All(r.Attempts.SelectMany(a => a.Assertions).Where(c => c.Step + "/" + c.Id == name), c => Assert.Equal(At(name).Actual, c.Actual));
    }

    [Fact]
    public void A_text_a_worker_wrote_to_look_like_a_mask_is_shown_as_written_and_never_as_a_mask()
    {
        var p = Secretive();
        var t = Candidate().Go(p, "go-1", 1).Go(p, "go-2", 2);
        // Under a name that says nothing, a worker writes what the mask of the expected token would be: as if it had seen the very text that is expected.
        const string alike = "(not shown #1, 14 characters)";
        AppEvidence E(string go) => Seen(p, t, go, (Note, $"\"{alike}\""), (Memo, $"{{\"{alike}\":[\"{alike}\"]}}"));
        var r = Only(Asked(p, t, D(E("go-1"), E("go-2"))));
        Assert.Equal("\"(as written: (not shown #1, 14 characters)\"", r.Findings.Single(f => f.Name == Note).Actual);
        // In whatever it stands: a name of a member, a member of a list.
        Assert.Equal("{\"(as written: (not shown #1, 14 characters)\":[\"(as written: (not shown #1, 14 characters)\"]}", r.Findings.Single(f => f.Name == Memo).Actual);
        // And what a worker names its evidence and what it says of itself is its text too: the id of a delivery that is not gone by is shown as written.
        var named = Seen(Feature, Candidate().Go(Feature, "go-1", 1), "go-1") with { EvidenceId = alike };
        var surplus = named with { Assertions = [.. named.Assertions, new AppAssertion("contained", "json.extra", 50, AssertionOutcome.Held, "1", "1")] };
        var refused = Only(Asked(Feature, Candidate().Go(Feature, "go-1", 1), D(surplus)));
        Assert.Equal("(as written: (not shown #1, 14 characters)", Assert.Single(refused.Rejected).EvidenceId);
        Assert.Equal("(as written: (not shown #1)", AppJudge.Show("(not shown #1)"));
        Assert.Equal("plain", AppJudge.Show("plain"));
    }

    // ---- 2: a go whose putting away is not yet known ----

    [Fact]
    public void A_go_the_session_says_is_not_yet_put_away_is_not_known_to_be_put_away_and_is_said_so()
    {
        // The session's own word for a go it vouches for before its stop. It is written here as the session writes it: the judge reads the word and no constant.
        const string notYet = "notYet";
        var t = Candidate().Go(Feature, "go-1", 1);
        var pass = D(Seen(Feature, t, "go-1"));
        // After a pass: the pass is not gone by until a later go settles it, and the scenario is run again.
        var unstopped = Only(Asked(Feature, t.Go(Feature, "go-2", 2, v => v with { Cleanup = notYet }), pass));
        Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.Infrastructure, true)), (unstopped.State, Repair(unstopped)));
        Assert.Contains(AppReason.Unsuperseded, Codes(unstopped));
        // Itself: a pass on such a go is no pass yet, and what is said of it is that it is not yet known, not that something was left.
        var self = Candidate().Go(Feature, "go-1", 1, v => v with { Cleanup = notYet });
        var own = Only(Asked(Feature, self, D(Seen(Feature, self, "go-1"))));
        Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.Infrastructure, true)), (own.State, Repair(own)));
        var why = Assert.Single(Assert.Single(own.Attempts).Reasons, r => r.Code == AppReason.FailedCleanup).Why;
        Assert.Contains("not yet", why);
        Assert.DoesNotContain("still there", why);
        // Also where the host saw trouble in it: the word says what is not known, whatever else is said.
        var troubled = t.Go(Feature, "go-2", 2, v => v with { Cleanup = notYet, Trouble = AppHostTrouble.Other, Process = null });
        Assert.NotEqual(AppFact.Passed, Only(Asked(Feature, troubled, pass)).State);
        // A later go that went whole and was put away settles it.
        var later = t.Go(Feature, "go-2", 2, v => v with { Cleanup = notYet }).Go(Feature, "go-3", 3);
        Assert.Equal(AppFact.Passed, Only(Asked(Feature, later, [.. pass, Delivered(Seen(Feature, later, "go-3"))])).State);
    }

    // ---- 3: what can't be read and calls nothing failed, before a pass and after it ----

    [Fact]
    public void A_delivery_that_cant_be_read_and_calls_nothing_failed_counts_the_same_before_a_pass_and_after_it()
    {
        var t = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2);
        var whole = Seen(Feature, t, "go-1").ToJson().ToJsonString();
        foreach (var (what, text) in new[] { ("no JSON", "{ not json"), ("cut short", whole[..(whole.Length / 2)]) })
        {
            AppObservation Unread(string go) => AppObservation.Read(text, go, Scenario);
            Assert.Null(Unread("go-1").Said);
            var after = Only(Asked(Feature, t, [Unread("go-1"), Delivered(Seen(Feature, t, "go-2"))]));
            var before = Only(Asked(Feature, t, [Delivered(Seen(Feature, t, "go-1")), Unread("go-2")]));
            // One whole go that held, and another go whose delivery says nothing: a pass, whichever of the two came first.
            Assert.True(after.State == AppFact.Passed, $"{what}, pass after: {after.State} {after.Explanation}");
            Assert.True(before.State == AppFact.Passed, $"{what}, pass before: {before.State} {before.Explanation}");
            // What could not be read is shown both ways, against its go.
            Assert.Equal(("go-1", AppReason.Unreadable), (Assert.Single(after.Rejected).InvocationId, after.Rejected[0].Code));
            Assert.Equal(("go-2", AppReason.Unreadable), (Assert.Single(before.Rejected).InvocationId, before.Rejected[0].Code));
            // The pass is never the go's own: a go that delivered a pass and something that can't be read is unclean, and needs one whole go that is not that one,
            var same = Only(Asked(Feature, Candidate().Go(Feature, "go-1", 1), [Delivered(Seen(Feature, t, "go-1")), Unread("go-1")]));
            Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.Infrastructure, true)), (same.State, Repair(same)));
            Assert.Contains(AppReason.Unsuperseded, Codes(same));
            // which may have come before it or after it.
            foreach (var first in new[] { true, false })
            {
                var (spoilt, clean) = first ? ("go-1", "go-2") : ("go-2", "go-1");
                var other = Only(Asked(Feature, t, [Delivered(Seen(Feature, t, spoilt)), Unread(spoilt), Delivered(Seen(Feature, t, clean))]));
                Assert.True(other.State == AppFact.Passed, $"{what}, spoilt {spoilt}: {other.State} {other.Explanation}");
            }
            // By itself it shows nothing, and its go is run again.
            var alone = Only(Asked(Feature, Candidate().Go(Feature, "go-1", 1), [Unread("go-1")]));
            Assert.Equal((AppFact.Inconclusive, false, true), (alone.State, alone.Repair.Eligible, alone.Repair.Retry));
        }
        // A go the host could not put away is another matter, as before: what it left may be in the way of whatever comes after, and only a later go settles it.
        var left = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2, v => v with { Cleanup = AppCleanup.Uncertain });
        Assert.Contains(AppReason.Unsuperseded, Codes(Only(Asked(Feature, left, D(Seen(Feature, left, "go-1"))))));
        // And so is a delivery that calls something failed: against a pass whichever came first, for a person.
        foreach (var first in new[] { true, false })
        {
            var (spoilt, clean) = first ? ("go-1", "go-2") : ("go-2", "go-1");
            var failed = Seen(Feature, t, spoilt, (Count, "2")).ToJson().ToJsonString();
            var disagree = Only(Asked(Feature, t, [AppObservation.Read(failed[..^2], spoilt, Scenario), Delivered(Seen(Feature, t, clean))]));
            Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.Contradictory, false)), (disagree.State, Repair(disagree)));
        }
    }

    // ---- round 10: go after go that says nothing, after the pass ----

    /// <summary>One go that held (at <paramref name="pass"/> in the host's count) among <paramref name="silent"/> goes that each deliver what can't be read and calls nothing failed.</summary>
    private static AppScenarioResult Silent(int silent, int pass, bool again = false)
    {
        var t = Candidate();
        var seen = new List<AppObservation>();
        for (var i = 1; i <= silent + 1 + (again ? 1 : 0); i++)
        {
            t = t.Go(Feature, $"go-{i:00}", i);
            seen.Add(i == pass || again && i == silent + 2 ? Delivered(Seen(Feature, t, $"go-{i:00}")) : AppObservation.Read("{ not json", $"go-{i:00}", Scenario));
        }
        return Only(Asked(Feature, t, seen));
    }

    [Fact]
    public void Go_after_go_that_says_nothing_readable_after_the_last_whole_go_is_a_persons_and_the_pass_is_shown()
    {
        // One, two, three such goes after the pass: the pass stands, and they are shown.
        for (var n = 1; n < AppJudge.Patience; n++)
            Assert.Equal((AppFact.Passed, n), (Silent(n, pass: 1).State, Silent(n, pass: 1).Rejected.Count));
        // At Patience, with no whole go since: a driver that fails in a way it can't say would look like this. For a person, and nothing is run again by itself.
        var silent = Silent(AppJudge.Patience, pass: 1);
        Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.NeedsPerson, false)), (silent.State, Repair(silent)));
        var why = Assert.Single(silent.Reasons, r => r.Code == "saidNothingSince").Why;
        Assert.Contains("go-01", why);
        Assert.Contains(AppJudge.Patience.ToString(), why);
        // The pass is shown as the pass it was, and nothing is called failed.
        Assert.Equal(AppFact.Passed, Assert.Single(silent.Attempts).Outcome);
        Assert.Empty(silent.Findings);
        Assert.Equal(AppJudge.Patience, silent.Rejected.Count);
        Assert.DoesNotContain(AppReason.Unsuperseded, Codes(silent));
        // More of them: the same.
        Assert.Equal((false, AppRepairCode.NeedsPerson, false), Repair(Silent(AppJudge.Patience + 2, pass: 1)));
        // Only those after the last whole go count: as many before the pass are goes that came to nothing, and the pass after them stands,
        Assert.Equal(AppFact.Passed, Silent(AppJudge.Patience, pass: AppJudge.Patience + 1).State);
        Assert.Equal(AppFact.Passed, Silent(AppJudge.Patience + 2, pass: 4).State);
        // and a whole go after them that held starts the count again.
        Assert.Equal(AppFact.Passed, Silent(AppJudge.Patience, pass: 1, again: true).State);
    }

    // ---- round 10: what could be read and is not gone by, before a pass and after it ----

    [Fact]
    public void A_delivery_that_is_read_and_not_gone_by_and_calls_nothing_failed_counts_the_same_before_a_pass_and_after_it()
    {
        var t = Candidate().Go(Feature, "go-1", 1).Go(Feature, "go-2", 2);
        AppObservation[] Bad(string what, string go)
        {
            var e = Seen(Feature, t, go);
            return what switch
            {
                "a thing too many" => [Delivered(e with { Assertions = [.. e.Assertions, new AppAssertion("contained", "json.extra", 50, AssertionOutcome.Held, "1", "1")] })],
                "another order" => [Delivered(e.With(Read, a => a with { Ordinal = 1 }).With(Count, a => a with { Ordinal = 2 }).With(Status, a => a with { Ordinal = 3 }).With(Code, a => a with { Ordinal = 4 }))],
                _ => [Delivered(e), Delivered(e with { EvidenceId = e.EvidenceId + "-again" })],
            };
        }
        foreach (var (what, code) in new[] { ("a thing too many", AppReason.UnexpectedAssertion), ("another order", AppReason.WrongOrder), ("two results", AppReason.DuplicateResult) })
        {
            var after = Only(Asked(Feature, t, [.. Bad(what, "go-1"), Delivered(Seen(Feature, t, "go-2"))]));
            var before = Only(Asked(Feature, t, [Delivered(Seen(Feature, t, "go-1")), .. Bad(what, "go-2")]));
            Assert.True(after.State == AppFact.Passed, $"{what}, pass after: {after.State} {after.Explanation}");
            Assert.True(before.State == AppFact.Passed, $"{what}, pass before: {before.State} {before.Explanation}");
            Assert.All(before.Rejected, r => Assert.Equal(("go-2", code), (r.InvocationId, r.Code)));
            Assert.NotEmpty(before.Rejected);
            // By itself its go shows nothing and is run again; and such a go is not the whole go a pass needs.
            var alone = Only(Asked(Feature, Candidate().Go(Feature, "go-1", 1), Bad(what, "go-1")));
            Assert.Equal((AppFact.Inconclusive, false, true), (alone.State, alone.Repair.Eligible, alone.Repair.Retry));
        }
        // Where one of two results of a go called something failed, that stands against a pass whichever came first, as it did: for a person.
        foreach (var first in new[] { true, false })
        {
            var (spoilt, clean) = first ? ("go-1", "go-2") : ("go-2", "go-1");
            var disagree = Only(Asked(Feature, t, [Delivered(Seen(Feature, t, spoilt)), Delivered(Seen(Feature, t, spoilt, (Count, "2"))), Delivered(Seen(Feature, t, clean))]));
            Assert.Equal((AppFact.Inconclusive, (false, AppRepairCode.Contradictory, false)), (disagree.State, Repair(disagree)));
        }
    }

    // ---- round 10: what is said of why ----

    [Fact]
    public void What_a_worker_wrote_to_look_like_a_mask_is_marked_in_what_is_said_of_why_and_a_mask_there_stays_a_mask()
    {
        const string alike = "(not shown #1, 14 characters)";
        // Why a delivery can't be read is said by whoever read it, of a worker's text and with what of it that reader quotes: it stands in why the delivery is not gone by.
        var t = Candidate().Go(Feature, "go-1", 1);
        var foreign = Only(Asked(Feature, t, [new AppObservation(null, FactProblem.Invalid, $"It begins with {alike} and is no evidence.", Scenario, "go-1")]));
        var all = string.Join(" ", foreign.Rejected.Select(r => r.Why).Concat(foreign.Reasons.Select(r => r.Why)));
        Assert.Contains("(as written: " + alike, all);
        Assert.DoesNotContain("with " + alike, all);
        // A mask the judgment itself put there is a mask, in the same texts: what was seen under a name that says a secret, in a delivery of two that differ.
        var p = Secretive();
        var two = Candidate().Go(p, "go-1", 1).Go(p, "go-2", 2);
        var r = Only(Asked(p, two, D(Seen(p, two, "go-1", (Token, "\"seen-token-XYZ\"")), Seen(p, two, "go-2", (Token, "\"seen-token-XYZ\"")))));
        var mask = r.Findings.Single(f => f.Name == Token).Actual!.Trim('"');
        Assert.StartsWith("(not shown #", mask);
        var said = string.Join(" ", r.Reasons.Select(x => x.Why).Append(r.Explanation));
        Assert.Contains(mask, said);
        Assert.DoesNotContain("(as written", said);
        // And where a worker wrote the very text of a mask the judgment gave out, under a name of its own, it is still marked.
        var forged = Only(Asked(p, two, [.. D(Seen(p, two, "go-1", (Token, "\"seen-token-XYZ\"")), Seen(p, two, "go-2", (Token, "\"seen-token-XYZ\""))),
            new AppObservation(null, FactProblem.Invalid, $"It begins with {mask} and is no evidence.", Scenario, "go-2")]));
        Assert.Contains("(as written: " + mask, string.Join(" ", forged.Rejected.Select(x => x.Why)));
    }
}
