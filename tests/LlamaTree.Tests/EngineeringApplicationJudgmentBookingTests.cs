using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// The booking sample's expected answers (tests/fixtures/booking/expected/truth-table.json) judged from end to end:
/// one scenario for each case, the evidence an HTTP driver would deliver for what each variant is known to answer,
/// and what the host makes of it. The evidence is built by hand from the table and no service is started: driving
/// the real sample is another ticket's (A4). What is held here is that every seeded fault comes to the judgment the
/// table says, for the reason it says, and that a reply that reads well never stands in for what was stored.
/// </summary>
public class EngineeringApplicationJudgmentBookingTests
{
    private static readonly BookingTruth Truth = BookingTruth.Read();

    private const string BookStatus = "book/status", BookCode = "book/json.code", BookId = "book/capture.id", AfterStatus = "after/status", AfterCount = "after/json.count", AfterFound = "after/json.bookings";

    /// <summary>
    /// The scenario for one case: the booking is asked for, and the bookings are read again. The contained case is
    /// what the bug fix is for; the others are behaviour the fix has to keep. Where the reply gives the booking an
    /// id, it is kept and exactly as many of the bookings read again have to have it as the table says.
    /// </summary>
    private static AppPinned Scenario(string id)
    {
        var c = Truth.Of(id);
        var expect = new JsonObject { ["status"] = c.Expect.Status };
        if (c.Expect.Code != null) expect["json"] = new JsonObject { ["code"] = c.Expect.Code };
        var book = new JsonObject { ["id"] = "book", ["action"] = "postJson", ["path"] = "/bookings", ["body"] = new JsonObject { ["start"] = c.Start, ["end"] = c.End }, ["expect"] = expect };
        var read = new JsonObject { ["count"] = c.Expect.Count };
        if (c.Expect.Found is { } found)
        {
            book["capture"] = new JsonObject { ["id"] = "id" };
            read["bookings"] = new JsonObject { ["type"] = "array", ["count"] = found, ["where"] = new JsonObject { ["id"] = new JsonObject { ["captured"] = "id" } } };
        }
        return Pinned(new JsonObject
        {
            ["schema"] = 1, ["id"] = "booking." + id, ["version"] = 1, ["intent"] = id == "contained" ? AppIntent.BugFix : AppIntent.Refactor, ["required"] = true,
            ["profile"] = Profile, ["driver"] = "http", ["fixture"] = BookingSample.Seed, ["timeoutSeconds"] = 30,
            ["steps"] = new JsonArray(book, new JsonObject { ["id"] = "after", ["action"] = "getJson", ["path"] = "/bookings", ["expect"] = new JsonObject { ["status"] = 200, ["json"] = read } }),
        });
    }

    private static readonly IReadOnlyDictionary<string, AppPinned> Scenarios = Truth.Cases.ToDictionary(c => c.Id, c => Scenario(c.Id));

    private static string TreeOf(string variant) => Sha("tree of " + variant)[7..47];

    /// <summary>A variant as the candidate that is asked about: the commit it is in the sample's repository.</summary>
    private static AppTarget Candidate(string variant) => AppJudging.Candidate(Truth.Commits[variant], TreeOf(variant)) with { Base = Truth.Commits["base"] };

    private static AppTarget Start() => new(Run, "baseline", "b1", CheckPurpose.Baseline, Truth.Commits["base"], TreeOf("base"), Truth.Commits["base"], null, null, Builds(Truth.Commits["base"]));

    /// <summary>
    /// What an HTTP driver delivers for one case when the service answers <paramref name="seen"/>: the reply's
    /// status and code, the id it gave (where it accepted), and the bookings read again, of which as many carry
    /// that id as were found. The driver's own word for each thing is the table's.
    /// </summary>
    private static AppEvidence Driven(string id, AppTarget target, string go, BookingSeen seen)
    {
        var (pinned, want) = (Scenarios[id], Truth.Of(id).Expect);
        var bookings = new JsonArray([.. Enumerable.Range(0, seen.Count).Select(i => (JsonNode)new JsonObject { ["id"] = i < (seen.Found ?? 0) ? "b-new" : "b-seed-" + i })]);
        var saw = new Dictionary<string, (string Actual, bool Held)>
        {
            [BookStatus] = (Canonical.Text(JsonValue.Create(seen.Status)), seen.Status == want.Status),
            [BookCode] = (seen.Code == null ? "null" : Canonical.Text(JsonValue.Create(seen.Code)), seen.Code == want.Code),
            [BookId] = (seen.Status == 201 ? "\"b-new\"" : "null", seen.Status == 201),
            [AfterStatus] = ("200", true),
            [AfterCount] = (Canonical.Text(JsonValue.Create(seen.Count)), seen.Count == want.Count),
            [AfterFound] = (Canonical.Text(bookings), seen.Found == want.Found),
        };
        var honest = Seen(pinned, target, $"{id}-{go}");
        return honest with { Assertions = [.. honest.Assertions.Select(a => a with { Actual = saw[a.Step + "/" + a.Id].Actual, Outcome = saw[a.Step + "/" + a.Id].Held ? AssertionOutcome.Held : AssertionOutcome.Failed })] };
    }

    /// <summary>Two goes of their own at every case, for what <paramref name="variant"/> is known to answer.</summary>
    private static IEnumerable<AppEvidence> Driven(string variant, AppTarget target, string go) =>
        Truth.Cases.SelectMany(c => new[] { Driven(c.Id, target, go + "-1", Truth.Known(variant, c.Id)), Driven(c.Id, target, go + "-2", Truth.Known(variant, c.Id)) });

    private static AppJudgment Judged(AppTarget target, IEnumerable<AppEvidence> seen, IEnumerable<AppEvidence>? before = null) =>
        AppJudge.Judge(new AppJudgeRequest(true, [.. Scenarios.Values.Select(s => new AppAsked(s))], target, [.. seen.Select(e => AppObservation.Of(e))], Start(), [.. (before ?? Driven("base", Start(), "base")).Select(e => AppObservation.Of(e))]));

    /// <summary>What the table says fails for a case answered as <paramref name="seen"/>, by the names evidence uses, worked out without the judge.</summary>
    private static IReadOnlyList<string> Wrong(string id, BookingSeen seen)
    {
        var want = Truth.Of(id).Expect;
        var wrong = new List<string>();
        if (seen.Status != want.Status) wrong.Add(BookStatus);
        if (want.Code != null && seen.Code != want.Code) wrong.Add(BookCode);
        if (seen.Count != want.Count) wrong.Add(AfterCount);
        if (want.Found != null && seen.Found != want.Found) wrong.Add(AfterFound);
        return wrong;
    }

    [Fact]
    public void The_scenarios_made_from_the_table_are_ones_the_http_driver_can_be_given()
    {
        Assert.Equal(["adjacent", "contained", "invalid", "same"], Scenarios.Keys.Order());
        Assert.Equal([BookStatus, BookCode, AfterStatus, AfterCount], AppActions.Expected(Scenarios["contained"].Spec).Select(x => x.Step + "/" + x.Id));
        Assert.Equal([BookId, BookStatus, AfterStatus, AfterFound, AfterCount], AppActions.Expected(Scenarios["adjacent"].Spec).Select(x => x.Step + "/" + x.Id));
        // The control: on the correction every case holds, and on the starting commit the contained case is the one that doesn't.
        Assert.All(Truth.Cases, c => Assert.Empty(Wrong(c.Id, Truth.Known("correction", c.Id))));
        Assert.Equal(["contained"], Truth.Cases.Where(c => Wrong(c.Id, Truth.Known("base", c.Id)).Count > 0).Select(c => c.Id));
    }

    [Theory]
    [InlineData("tests-only")]
    [InlineData("correction")]
    [InlineData("target-moved")]
    [InlineData("message-only")]
    [InlineData("stored-twice")]
    [InlineData("stored-nothing")]
    public void Every_variant_comes_to_what_the_table_says_of_it_case_by_case(string variant)
    {
        var target = Candidate(variant);

        var judgment = Judged(target, Driven(variant, target, "go"));

        Assert.Empty(judgment.Unplaced);
        var failing = new List<string>();
        foreach (var c in Truth.Cases)
        {
            var result = judgment.Of("booking." + c.Id)!;
            var wrong = Wrong(c.Id, Truth.Known(variant, c.Id));
            Assert.True(result.State == (wrong.Count == 0 ? AppFact.Passed : AppFact.Failed), $"{variant} {c.Id}: {result.Explanation}");
            Assert.Equal(wrong.Order(), result.Findings.Where(f => f.Kind != AppFindingKind.Corrected).Select(f => f.Name).Order());
            Assert.Equal(2, result.Attempts.Count);
            Assert.Empty(result.Rejected);
            Assert.Equal(AppEvidenceQuality.Complete, result.Quality);
            if (wrong.Count == 0)
            {
                Assert.Equal(AppRepairCode.NothingFailed, result.Repair.Code);
                continue;
            }
            failing.Add(result.Id);
            // Seen twice, on the build asked about: the contained case is what the fix is for, and any other held on the starting commit, so it is new.
            Assert.Equal((true, AppRepairCode.Eligible), (result.Repair.Eligible, result.Repair.Code));
            Assert.All(result.Findings.Where(f => f.Kind != AppFindingKind.Corrected), f => Assert.Equal(c.Id == "contained" ? AppFindingKind.Existing : AppFindingKind.New, f.Kind));
            Assert.Contains(result.Fact.Assertion!, wrong);
            Assert.NotNull(result.Key);
        }
        // The contained case was seen to fail on the starting commit, so where it holds now the fix is shown.
        if (!failing.Contains("booking.contained"))
            Assert.Equal([BookStatus, BookCode, AfterCount], judgment.Of("booking.contained")!.Findings.Where(f => f.Kind == AppFindingKind.Corrected).Select(f => f.Name));
        var decision = Decide(judgment);
        Assert.Equal(failing.Count == 0 ? AppFact.Passed : AppFact.Failed, decision.App);
        Assert.Equal(failing.Count == 0 ? "App passed: 4 required scenarios held" : "App failed: " + string.Join(", ", failing.Order(StringComparer.Ordinal)), decision.AppText);
        Assert.Equal(failing.Count == 0 ? NextAction.None : NextAction.Repair, decision.Next);
        Assert.Equal(failing.Count > 0, decision.Withholds(Withholding.Offer));
    }

    [Fact]
    public void A_reply_that_says_overlap_while_the_booking_is_stored_fails_on_what_was_stored()
    {
        // Misleading success: 409 and "overlap", as it should be, and two bookings where one is expected.
        var target = Candidate("message-only");

        var result = Judged(target, Driven("message-only", target, "go")).Of("booking.contained")!;

        Assert.Equal(AppFact.Failed, result.State);
        Assert.All(result.Attempts, a => Assert.Equal([(BookStatus, AppCompare.Held), (BookCode, AppCompare.Held), (AfterStatus, AppCompare.Held), (AfterCount, AppCompare.Failed)], a.Assertions.Select(c => (c.Name, c.Result))));
        Assert.Equal((AfterCount, "1", "2"), (result.Fact.Assertion, result.Fact.Expected, result.Fact.Actual));
        Assert.Contains("At after/json.count the approved scenario expects 1 and 2 was seen, in 2 goes", result.Explanation);
        // The same answers with a driver that takes the reply's word for it and calls the count held: the count is compared here all the same.
        var trusting = Driven("message-only", target, "go").Select(e => e with { Assertions = [.. e.Assertions.Select(a => a with { Outcome = AssertionOutcome.Held })] });
        var overruled = Judged(target, trusting).Of("booking.contained")!;
        Assert.Equal((AppFact.Failed, AfterCount), (overruled.State, overruled.Fact.Assertion));
        Assert.Contains(AppReason.OutcomeDisagrees, Codes(overruled));
    }

    [Fact]
    public void A_booking_answered_well_and_stored_twice_or_not_at_all_fails_on_what_is_read_again()
    {
        foreach (var (variant, count, found) in new[] { ("stored-twice", "3", 2), ("stored-nothing", "1", 0) })
        {
            var target = Candidate(variant);

            var result = Judged(target, Driven(variant, target, "go")).Of("booking.adjacent")!;

            Assert.Equal(AppFact.Failed, result.State);
            // The reply was the right one, and its id was kept.
            Assert.All(result.Attempts, a => Assert.Equal([AppCompare.Held, AppCompare.Held], a.Assertions.Where(c => c.Step == "book").Select(c => c.Result)));
            Assert.Equal([AfterFound, AfterCount], result.Findings.Select(f => f.Name));
            Assert.Equal((AfterCount, "2", count), (result.Findings[1].Name, result.Findings[1].Expected, result.Findings[1].Actual));
            Assert.Equal(found, JsonNode.Parse(result.Findings[0].Actual!)!.AsArray().Count(b => (string)b!["id"]! == "b-new"));
            // It held on the starting commit: new with this change, and the change's to put right.
            Assert.All(result.Findings, f => Assert.Equal(AppFindingKind.New, f.Kind));
            Assert.True(result.Repair.Eligible);
        }
    }

    [Fact]
    public void An_earlier_build_that_still_answers_proves_nothing_of_the_build_that_was_wanted()
    {
        // Stale process: the correction is wanted, and the starting commit's build answers, accepting the overlap.
        var wanted = Candidate("correction");
        var answered = Truth.Cases.Select(c => Driven(c.Id, wanted, "go-1", Truth.Known("base", c.Id)) with { Observed = new AppObserved(Sha("process of the earlier build"), Builds(Truth.Commits["base"])[Profile]) }).ToList();

        var judgment = Judged(wanted, answered);

        Assert.All(judgment.Scenarios, s =>
        {
            Assert.Equal(AppFact.Inconclusive, s.State);
            Assert.Equal([AppReason.KnownWrongBuild], Codes(s));
            Assert.Empty(s.Findings.Where(f => f.Kind != AppFindingKind.Corrected));
            Assert.Equal((false, AppRepairCode.WrongBuild), (s.Repair.Eligible, s.Repair.Code));
        });
        var decision = Decide(judgment);
        Assert.Equal((AppFact.Inconclusive, NextAction.Recheck), (decision.App, decision.Next));
        Assert.True(decision.Withholds(Withholding.Verified));
        // The instance that answered gave no build the host could observe: unproven, and no pass either.
        var unproven = Judged(wanted, Truth.Cases.Select(c => Driven(c.Id, wanted, "go-1", Truth.Known("correction", c.Id)) with { Observed = new AppObserved(null, null) }));
        Assert.All(unproven.Scenarios, s => Assert.Equal((AppFact.Inconclusive, AppReason.TargetUnproven), (s.State, Assert.Single(Codes(s)))));
        // And a new go, answered by the build that was wanted, is judged for itself, with the earlier one kept beside it.
        var again = Judged(wanted, [.. answered, .. Driven("correction", wanted, "again")]);
        Assert.All(again.Scenarios, s => Assert.Equal((AppFact.Passed, 3), (s.State, s.Attempts.Count)));
    }

    [Fact]
    public void A_correction_that_passes_alone_and_fails_combined_keeps_both_results()
    {
        // Cross-change: the correction alone refuses the overlap; merged with the second change it is accepted again.
        var alone = Candidate("correction");
        var combined = new AppTarget(Run, TaskId, AttemptId, CheckPurpose.Landing, Truth.Commits["combined"], TreeOf("combined"), Truth.Commits["base"], Truth.Commits["target-moved"], "landing-1", Builds(Truth.Commits["combined"]));
        var (seenAlone, seenCombined) = (Driven("correction", alone, "go").ToList(), Driven("combined", combined, "land").ToList());

        var candidate = Judged(alone, seenAlone);
        var landing = Judged(combined, seenCombined);

        Assert.All(candidate.Scenarios, s => Assert.Equal(AppFact.Passed, s.State));
        var contained = landing.Of("booking.contained")!;
        Assert.Equal(AppFact.Failed, contained.State);
        Assert.Equal((BookStatus, "409", "201"), (contained.Fact.Assertion, contained.Fact.Expected, contained.Fact.Actual));
        Assert.Contains("failed on the landing " + Truth.Commits["combined"][..12], contained.Explanation);
        Assert.Equal(["booking.adjacent", "booking.invalid", "booking.same"], landing.Scenarios.Where(s => s.State == AppFact.Passed).Select(s => s.Id));
        var decision = Decide(landing);
        Assert.True(decision.Withholds(Withholding.Offer));
        Assert.Equal("App failed: booking.contained", decision.AppText);

        // Both are kept: everything delivered, given to either question, comes to the same two answers, and neither takes anything from the other.
        var all = seenAlone.Concat(seenCombined).ToList();
        Assert.All(Judged(alone, all).Scenarios, s => Assert.Equal((AppFact.Passed, 2, 2), (s.State, s.Attempts.Count, s.Rejected.Count)));
        Assert.Equal((AppFact.Failed, 2, 2), (Judged(combined, all).Of("booking.contained")!.State, Judged(combined, all).Of("booking.contained")!.Attempts.Count, Judged(combined, all).Of("booking.contained")!.Rejected.Count));
        // The target moving again makes what was seen of the combination evidence of something else.
        var moved = combined with { Target = Truth.Commits["correction"] };
        Assert.All(Judged(moved, seenCombined).Scenarios, s => Assert.Equal(AppFact.Stale, s.State));
    }
}
