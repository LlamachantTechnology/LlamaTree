using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Evaluation;
using Xunit.Abstractions;

namespace LlamaTree.Tests;

/// <summary>
/// The evaluation tools (docs/evaluation.md): the score, the files of rows and the record they are read from, the
/// scenarios' manifests with their grading data kept apart, the three scripted scenarios replayed with real git and
/// no model, the comparison, and the plan's Appendix B reports against the report reader.
/// </summary>
public class EngineeringEvaluationTests(ITestOutputHelper output)
{
    /// <summary>A folder the scenarios' rows and the comparison are also written to, when it is set.</summary>
    private const string OutVariable = "LLAMATREE_EVALUATION_OUT";
    /// <summary>Files of rows to bring into the comparison, separated as paths are on this system (; on Windows, : elsewhere).</summary>
    private const string ImportVariable = "LLAMATREE_EVALUATION_IMPORT";

    private static EvaluationRow Row(string ready, string graded, string arm = EvaluationArm.Auto, string kind = EvaluationKind.Live, string scenario = "s", decimal? spend = null, string? unit = null,
        double? seconds = null, int? human = null, string? excluded = null, string? attempt = null) =>
        new(scenario, arm, kind, ready, graded, Attempt: attempt, ElapsedSeconds: seconds, HumanInterventions: human, Spend: spend, SpendUnit: unit, Excluded: excluded);

    private static readonly EvaluationRow Accepted = Row(ReadyDecision.Ready, GradedOutcome.Accepted), Rejected = Row(ReadyDecision.Ready, GradedOutcome.Rejected),
        TimedOut = Row(ReadyDecision.TimedOut, GradedOutcome.Timeout);

    private void Publish(string name, string text)
    {
        output.WriteLine(text);
        if (Environment.GetEnvironmentVariable(OutVariable) is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), text);
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // ---------------------------------------------------------------- the score

    [Fact]
    public void One_accepted_one_rejected_and_one_timeout_are_one_in_three_and_missing_costs_stay_missing()
    {
        // The plan's case: a cost was measured for the accepted change and for neither of the others.
        var score = EvaluationScore.Of([Accepted with { Spend = 4.5m, SpendUnit = "USD" }, Rejected, TimedOut]);
        Assert.Equal((3, 1, 1, 1), (score.Attempts, score.Accepted, score.Rejected, score.Timeouts));
        Assert.Equal(1.0 / 3, score.AcceptanceRate);
        // The two missing costs are counted as missing: not as nothing, and not left out of the attempts.
        Assert.Equal((4.5m, 2), (score.SpendKnown, score.SpendMissing));
        Assert.Null(score.SpendPerAccepted);
        Assert.Equal("unknown (2 of 3 costs missing)", score.SpendPerAcceptedText);
        var json = score.ToJson();
        Assert.Equal((1.0 / 3, 2), (json["acceptedPerAttempt"]!.GetValue<double>(), json["spendMissing"]!.GetValue<int>()));
        Assert.Null(json["spendPerAccepted"]);
        Assert.Contains("accepted changes per attempt: 1 of 3 (33.3%); rejected 1; timed out 1", score.Text(""));
        Assert.Contains("measured spend per accepted change: unknown (2 of 3 costs missing)", score.Text(""));

        // With every cost measured, what failed and what timed out is paid for by the one change that was accepted.
        var paid = EvaluationScore.Of([Accepted with { Spend = 4.5m, SpendUnit = "USD" }, Rejected with { Spend = 3m, SpendUnit = "USD" }, TimedOut with { Spend = 0m, SpendUnit = "USD" }]);
        Assert.Equal((7.5m, 0, 7.5m, "7.5 USD"), (paid.SpendKnown, paid.SpendMissing, paid.SpendPerAccepted, paid.SpendPerAcceptedText));   // the nought was measured, and is a nought
    }

    [Fact]
    public void Spend_for_each_accepted_change_is_unknown_with_nothing_accepted_a_cost_missing_or_costs_in_different_units()
    {
        var none = EvaluationScore.Of([Rejected with { Spend = 2m }, TimedOut with { Spend = 1m }]);
        Assert.Equal((0.0, null, "unknown (no accepted change)"), (none.AcceptanceRate, none.SpendPerAccepted, none.SpendPerAcceptedText));
        var both = EvaluationScore.Of([Rejected with { Spend = 2m }, TimedOut]);
        Assert.Equal("unknown (no accepted change; 1 of 2 costs missing)", both.SpendPerAcceptedText);
        var mixed = EvaluationScore.Of([Accepted with { Spend = 2m, SpendUnit = "USD" }, Accepted with { Spend = 900m, SpendUnit = "tokens" }]);
        Assert.Equal((null, "unknown (costs in different units: USD, tokens)"), (mixed.SpendPerAccepted, mixed.SpendPerAcceptedText));
        var empty = EvaluationScore.Of([]);
        Assert.Equal((0, null, "unknown (no attempt)"), (empty.Attempts, empty.AcceptanceRate, empty.SpendPerAcceptedText));
    }

    [Fact]
    public void A_ready_that_the_grader_rejects_and_a_valid_change_that_was_withheld_are_counted_apart_with_time_and_the_persons_part()
    {
        var withheld = Row(ReadyDecision.NotReady, GradedOutcome.Accepted, seconds: 90, human: 2);
        var rightlyHeld = Row(ReadyDecision.NotReady, GradedOutcome.Rejected, seconds: 30, human: 0);
        var score = EvaluationScore.Of([Accepted with { ElapsedSeconds = 60, HumanInterventions = 1 }, Rejected, withheld, rightlyHeld, TimedOut]);
        Assert.Equal((5, 2, 2, 1), (score.Attempts, score.Accepted, score.Rejected, score.Timeouts));
        Assert.Equal((1, 1), (score.IncorrectReady, score.ValidWithheld));
        // Time and the person's part are added up over the attempts that have them, and the others are counted as unknown.
        Assert.Equal((180.0, 2, 3, 2), (score.ElapsedSeconds, score.ElapsedUnknown, score.HumanInterventions, score.HumanUnknown));
        Assert.Contains("elapsed: 180 s over 3 attempts, unknown for 2; times a person stepped in: 3 over 3 attempts, unknown for 2", score.Text(""));
    }

    [Fact]
    public void An_excluded_row_is_in_no_number_and_is_listed_with_its_reason()
    {
        var left = Row(ReadyDecision.Ready, GradedOutcome.Accepted, spend: 100m, excluded: "The machine lost power during the run.", attempt: "third");
        var unknown = new EvaluationRow("s", EvaluationArm.Auto, EvaluationKind.Live, null, null, Excluded: "Started against the wrong commit.");   // what it came to needn't be known
        var comparison = EvaluationComparison.Of([Accepted, Rejected, TimedOut, left, unknown]);
        var score = Assert.Single(comparison.Live).Score;
        Assert.Equal((3, 1, 0m), (score.Attempts, score.Accepted, score.SpendKnown));
        Assert.Equal(["The machine lost power during the run.", "Started against the wrong commit."], score.Excluded.Select(r => r.Excluded));
        Assert.Contains("excluded, and in none of the numbers above:\n      - s/third: The machine lost power during the run.\n      - s: Started against the wrong commit.", comparison.Text());
        Assert.Equal(2, comparison.ToJson()["live"]![0]!["excluded"]!.AsArray().Count);
        // Excluded without a reason is not an exclusion anyone can weigh: it is refused, and said.
        var silent = EvaluationComparison.Of([Accepted, Accepted with { Excluded = " " }]);
        Assert.Contains("it is excluded without a reason", Assert.Single(silent.Problems));
        Assert.Equal(1, Assert.Single(silent.Live).Score.Attempts);
    }

    [Fact]
    public void Simulated_and_live_results_are_scored_apart_and_never_added_up()
    {
        var scripted = new[] { Accepted, Rejected, TimedOut }.Select(r => r with { Kind = EvaluationKind.Simulated }).ToList();
        var real = new[] { Accepted, Accepted, Accepted with { Scenario = "t" } };
        Assert.Contains("never scored together", Assert.Throws<ArgumentException>(() => EvaluationScore.Of([.. scripted, .. real])).Message);

        var comparison = EvaluationComparison.Of([.. scripted, .. real, Rejected with { Arm = EvaluationArm.Solo }]);
        Assert.Equal((1, 3), (Assert.Single(comparison.Simulated).Score.Accepted, comparison.Simulated[0].Score.Attempts));
        Assert.Equal([EvaluationArm.Solo, EvaluationArm.Auto], comparison.Live.Select(a => a.Arm));
        Assert.Equal((3, 3), (comparison.Live[1].Score.Accepted, comparison.Live[1].Score.Attempts));
        Assert.Equal([("s", 2), ("t", 1)], comparison.Live[1].Scenarios.Select(s => (s.Scenario, s.Score.Attempts)));
        // Two identical rows are two attempts.
        Assert.Equal(2, comparison.Live[1].Scenarios[0].Score.Accepted);

        // Both outputs have the two parts and nothing over them: no total, and no rate, that takes from both.
        var json = comparison.ToJson();
        Assert.Equal(["format", "simulatedNote", "simulated", "live", "couldNotBeRead"], json.Select(p => p.Key));
        var text = comparison.Text();
        var (simulated, live) = (text.IndexOf("SIMULATED\n", StringComparison.Ordinal), text.IndexOf("LIVE\n", StringComparison.Ordinal));
        Assert.True(simulated == 0 && live > simulated);
        Assert.Contains("1 of 3 (33.3%)", text[..live]);
        Assert.DoesNotContain("of 7", text);   // seven rows went in, and nothing counts seven
        Assert.Contains("they say nothing about any tool or arm", text[..live]);
        // A part with nothing in it says so.
        Assert.Contains("LIVE\n", EvaluationComparison.Of(scripted).Text());
        Assert.Contains("(no results)", EvaluationComparison.Of(scripted).Text());
    }

    [Fact]
    public void A_row_that_cant_be_scored_is_said_and_not_dropped()
    {
        Assert.Null(Accepted.Problem());
        Assert.Contains("isn't one of solo, oneWriter, auto, forcedTeam, imported", (Accepted with { Arm = "team" }).Problem());
        Assert.Contains("every row says whether it is simulated or live", (Accepted with { Kind = "" }).Problem());
        Assert.Contains("an attempt that timed out is graded as a timeout, and no other is", (Accepted with { Ready = ReadyDecision.TimedOut }).Problem());
        Assert.Contains("an attempt that timed out is graded as a timeout, and no other is", (Accepted with { Graded = GradedOutcome.Timeout }).Problem());
        Assert.Contains("less than nothing", (Accepted with { Spend = -1m }).Problem());
        Assert.Contains("can't be scored", Assert.Throws<ArgumentException>(() => EvaluationScore.Of([Accepted with { Graded = "fine" }])).Message);
        var comparison = EvaluationComparison.Of([Accepted, Accepted with { Graded = "fine", Source = "rows.json" }], ["other.csv: it is empty."]);
        Assert.Equal(["other.csv: it is empty.", "rows.json: the row s isn't counted: what the grader said is \"fine\", which isn't one of accepted, rejected, timeout."], comparison.Problems);
        Assert.Contains("COULD NOT BE READ\n  - other.csv: it is empty.", comparison.Text());
    }

    // ---------------------------------------------------------------- rows from files

    [Fact]
    public void Rows_are_read_from_JSON_and_CSV_alike_and_what_is_absent_stays_unknown()
    {
        const string json = """
            { "format": 1, "rows": [
              { "scenario": "localized", "arm": "imported", "kind": "live", "tool": "Other tool 2.1", "attempt": "1", "ready": "ready", "graded": "accepted", "elapsedSeconds": 412.5, "humanInterventions": 0, "spend": 0, "spendUnit": "USD", "note": "first, clean" },
              { "scenario": "localized", "arm": "imported", "kind": "live", "tool": "Other tool 2.1", "attempt": "2", "ready": "ready", "graded": "rejected", "spend": null },
              { "scenario": "localized", "arm": "solo", "kind": "live", "attempt": "3", "ready": "timedOut", "graded": "timeout", "elapsedSeconds": "1800" },
              { "scenario": "localized", "arm": "solo", "kind": "live", "attempt": "4", "excluded": "The network was down." }
            ] }
            """;
        const string csv = "scenario,arm,kind,tool,attempt,ready,graded,elapsedSeconds,humanInterventions,spend,spendUnit,excluded,note\r\n"
            + "localized,imported,live,Other tool 2.1,1,ready,accepted,412.5,0,0,USD,,\"first, clean\"\r\n"
            + "localized,imported,live,Other tool 2.1,2,ready,rejected,,,,,,\r\n"
            + "localized,solo,live,,3,timedOut,timeout,1800\r\n"
            + "\r\n"
            + "localized,solo,live,,4,,,,,,,The network was down.,\r\n";
        var fromJson = EvaluationImport.ReadJson(json, "rows");
        var fromCsv = EvaluationImport.ReadCsv(csv, "rows");
        Assert.Empty(fromJson.Problems);
        Assert.Empty(fromCsv.Problems);
        Assert.Equal(fromJson.Rows, fromCsv.Rows);

        var rows = fromJson.Rows;
        Assert.Equal(("Other tool 2.1", 412.5, 0, 0m, "USD", "first, clean"), (rows[0].Tool, rows[0].ElapsedSeconds, rows[0].HumanInterventions, rows[0].Spend, rows[0].SpendUnit, rows[0].Note));   // a nought that was written is a nought
        Assert.Equal((null, null, null), (rows[1].ElapsedSeconds, rows[1].HumanInterventions, rows[1].Spend));   // and what wasn't written is unknown
        Assert.Equal((1800.0, "The network was down."), (rows[2].ElapsedSeconds, rows[3].Excluded));

        // Written out and read back, nothing has turned into a nought and nothing is lost.
        var again = EvaluationImport.ReadJson(EvaluationRow.File(rows).ToJsonString(), "rows");
        Assert.Empty(again.Problems);
        Assert.Equal(rows, again.Rows);
        Assert.Null(EvaluationRow.File(rows)["rows"]![1]!["spend"]);

        // A quote inside a quoted cell, and a line break inside one.
        Assert.Equal([["a", "say \"x\"\nand more", ""], ["b"]], EvaluationImport.Csv("a,\"say \"\"x\"\"\nand more\",\nb\n"));
    }

    [Fact]
    public void What_cant_be_read_from_a_file_of_rows_is_listed_and_the_rest_is_still_read()
    {
        var read = EvaluationImport.ReadJson("""
            [
              { "scenario": "s", "arm": "solo", "kind": "live", "ready": "ready", "graded": "accepted", "cost": 3 },
              { "scenario": "s", "arm": "solo", "ready": "ready", "graded": "accepted" },
              { "scenario": "s", "arm": "solo", "kind": "live", "ready": "ready", "graded": "accepted", "spend": "about 3" },
              { "scenario": "s", "arm": "solo", "kind": "live", "ready": true, "graded": "accepted" },
              { "scenario": "s", "arm": "solo", "kind": "live", "ready": "ready", "graded": "accepted", "humanInterventions": 1.5 },
              "a row"
            ]
            """, "rows.json");
        // The first row counts, with its cost unknown, and the field that wasn't read is named: a cost under another name isn't a cost of nothing.
        Assert.Null(Assert.Single(read.Rows).Spend);
        Assert.Equal(6, read.Problems.Count);
        Assert.Contains("rows.json, row 1: \"cost\" isn't a field of a row and wasn't read", read.Problems[0]);
        Assert.Contains("rows.json, row 2: the row s isn't counted: its kind is \"\"", read.Problems[1]);
        Assert.Contains("its spend is \"about 3\", which isn't a value this reads", read.Problems[2]);
        Assert.Contains("its ready is true, which isn't a value this reads", read.Problems[3]);
        Assert.Contains("its humanInterventions is 1.5, not a whole number", read.Problems[4]);
        Assert.Contains("row 6: it isn't an object", read.Problems[5]);

        Assert.Contains("it isn't JSON", Assert.Single(EvaluationImport.ReadJson("{", "x").Problems));
        Assert.Contains("it holds no rows", Assert.Single(EvaluationImport.ReadJson("{}", "x").Problems));
        Assert.Contains("its format is 2, and this reads format 1", Assert.Single(EvaluationImport.ReadJson("{\"format\":2,\"rows\":[]}", "x").Problems));
        Assert.Contains("it has 3 cells under 2 names", Assert.Single(EvaluationImport.ReadCsv("scenario,arm\na,b,c\n", "x").Problems));
        Assert.Contains("it couldn't be read", Assert.Single(EvaluationImport.ReadFile(Path.Combine(Path.GetTempPath(), "lt-no-such-" + Guid.NewGuid().ToString("N"), "rows.json")).Problems));
    }

    // ---------------------------------------------------------------- LlamaTree's own record

    /// <summary>A run's record as LlamaTree writes it, with its numbers changed as a test needs.</summary>
    private static JsonObject Record(Action<JsonObject>? change = null)
    {
        var started = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var record = EngineeringRecord.Build(new EngineeringRun { RunId = "run", LeadSessionId = "lead", BaseCommit = "base", Goal = "Do it", StartedAt = started }, _ => null, started.AddMinutes(30));
        change?.Invoke(record);
        return JsonNode.Parse(record.ToJsonString())!.AsObject();
    }

    private static JsonObject Tokens(int notCounted, long? estimatedMore = null) => new() { ["sent"] = 1000, ["cached"] = 200, ["written"] = 300, ["total"] = 1500, ["sessions"] = 2, ["notCounted"] = notCounted, ["estimatedMore"] = estimatedMore };

    [Fact]
    public void A_runs_record_gives_what_it_holds_and_what_it_doesnt_say_stays_unknown()
    {
        // A run as it is written down with nothing done in it: no result, and no session's use counted.
        var bare = EvaluationImport.FromRecord(Record());
        Assert.Equal((ReadyDecision.NotReady, null, null), (bare.Ready, bare.Spend, bare.SpendUnit));
        Assert.Equal(0, bare.HumanInterventions);
        Assert.Contains(bare.Notes, n => n.StartsWith("The run had no result to speak of", StringComparison.Ordinal));
        Assert.Contains("No session's use was counted: spend unknown.", bare.Notes);

        // What LlamaTree said, by the decision's label. "Checks passed" is ready where the record says the checks did pass (the control).
        string Ready(string label) => EvaluationImport.FromRecord(Record(r => (r["decision"]!["label"], r["decision"]!["checks"]) = (label, CheckFact.Passed))).Ready;
        Assert.Equal((ReadyDecision.Ready, ReadyDecision.Ready, ReadyDecision.NotReady, ReadyDecision.NotReady), (Ready(ResultLabel.Verified), Ready(ResultLabel.ChecksPassed), Ready(ResultLabel.Accepted), Ready(ResultLabel.None)));
        // The same label over something else than a pass by the rules as they are isn't ready, and the row says which.
        RecordFacts Called(string checks, string? behaviour = null) => EvaluationImport.FromRecord(Record(r =>
        {
            (r["decision"]!["label"], r["decision"]!["checks"], r["decision"]!["text"]) = (ResultLabel.ChecksPassed, checks, "Checks passed, not verified");
            if (behaviour != null) r["decision"]!["behaviour"] = behaviour;
        }));
        Assert.Equal(ReadyDecision.Ready, Called(CheckFact.Passed, OriginState.Shown).Ready);
        Assert.Equal(ReadyDecision.Ready, Called(CheckFact.Passed, OriginState.NotApplicable).Ready);
        foreach (var (facts, why) in new[]
        {
            (Called(CheckFact.EarlierRules), "passed by the rules of an earlier LlamaTree"),
            (Called(CheckFact.None), "no checks were agreed"),
            (Called(CheckFact.Passed, OriginState.Contradicted), "the examples given for the run are contradicted"),
            (Called(CheckFact.EarlierRules, OriginState.Contradicted), "the examples given for the run are contradicted"),
            (Called(CheckFact.Failed), "doesn't say its checks passed (failed)"),
        })
        {
            Assert.Equal(ReadyDecision.NotReady, facts.Ready);
            Assert.Contains(facts.Notes, n => n.StartsWith("Not counted as ready: ", StringComparison.Ordinal) && n.Contains(why) && n.EndsWith("LlamaTree called it: Checks passed, not verified", StringComparison.Ordinal));
        }
        Assert.Contains("The person accepted the result as it is; LlamaTree didn't say it was ready.", EvaluationImport.FromRecord(Record(r => r["decision"]!["label"] = ResultLabel.Accepted)).Notes);

        // Its numbers: minutes as seconds, the person's decisions, and the tokens only when every session is counted.
        var whole = EvaluationImport.FromRecord(Record(r => { r["numbers"]!["minutes"] = 12.5; r["numbers"]!["yourDecisions"] = 2; r["numbers"]!["tokens"] = Tokens(0, 400); }));
        Assert.Equal((750.0, 2, 1500m, "tokens"), (whole.ElapsedSeconds, whole.HumanInterventions, whole.Spend, whole.SpendUnit));
        Assert.Contains("An estimated 400 tokens more aren't in its spend.", whole.Notes);
        var part = EvaluationImport.FromRecord(Record(r => { r["numbers"]!["minutes"] = null; r["numbers"]!["tokens"] = Tokens(1); }));
        Assert.Equal((null, null, null), (part.ElapsedSeconds, part.Spend, part.SpendUnit));
        Assert.Contains("1 of its sessions aren't counted, so the 1500 tokens that are counted are less than the run used: spend unknown.", part.Notes);

        // An older record, or one with parts missing: read as far as it goes.
        var old = EvaluationImport.FromRecord(new JsonObject { ["format"] = 2, ["verified"] = true });
        Assert.Equal((ReadyDecision.Ready, null, null, null), (old.Ready, old.ElapsedSeconds, old.HumanInterventions, old.Spend));
        Assert.Contains("Its record has no numbers: time, the person's part and spend are unknown.", old.Notes);
        Assert.Contains(EvaluationImport.FromRecord(new JsonObject { ["format"] = 99 }).Notes, n => n.Contains("later than the format 4 this reads", StringComparison.Ordinal));
    }

    [Fact]
    public void A_row_names_a_runs_record_for_what_the_record_knows_and_gives_what_it_cant()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("record.json"), Record(r => { r["decision"]!["label"] = ResultLabel.Verified; r["numbers"]!["minutes"] = 10; r["numbers"]!["yourDecisions"] = 1; r["numbers"]!["tokens"] = Tokens(0); }).ToJsonString());
        File.WriteAllText(folder.File("uncounted.json"), Record(r => (r["decision"]!["label"], r["decision"]!["checks"]) = (ResultLabel.ChecksPassed, CheckFact.Passed)).ToJsonString());
        File.WriteAllText(folder.File("rows.json"), """
            [
              { "scenario": "interacting", "arm": "auto", "kind": "live", "tool": "LlamaTree", "graded": "accepted", "record": "record.json" },
              { "scenario": "interacting", "arm": "auto", "kind": "live", "graded": "rejected", "record": "uncounted.json", "humanInterventions": 4 },
              { "scenario": "interacting", "arm": "auto", "kind": "live", "ready": "notReady", "graded": "accepted", "record": "record.json", "spend": 2, "spendUnit": "USD" },
              { "scenario": "interacting", "arm": "auto", "kind": "live", "graded": "accepted", "record": "gone.json" }
            ]
            """);
        var read = EvaluationImport.ReadFile(folder.File("rows.json"));
        Assert.Equal(3, read.Rows.Count);
        // The row gave the scenario, the arm and the grader's word; the record gave the rest.
        Assert.Equal((ReadyDecision.Ready, GradedOutcome.Accepted, 600.0, 1, 1500m, "tokens"), (read.Rows[0].Ready, read.Rows[0].Graded, read.Rows[0].ElapsedSeconds, read.Rows[0].HumanInterventions, read.Rows[0].Spend, read.Rows[0].SpendUnit));
        Assert.Contains("LlamaTree said: verified.", read.Rows[0].Note);
        // No session counted: the cost is unknown, and the row's own number stands where it gave one.
        Assert.Equal((ReadyDecision.Ready, null, 4), (read.Rows[1].Ready, read.Rows[1].Spend, read.Rows[1].HumanInterventions));
        Assert.Contains("spend unknown", read.Rows[1].Note);
        // The row's own word and its own cost stand, with its unit, and a word that differs from the record's is said.
        Assert.Equal((ReadyDecision.NotReady, 2m, "USD"), (read.Rows[2].Ready, read.Rows[2].Spend, read.Rows[2].SpendUnit));
        Assert.Equal(2, read.Problems.Count);
        Assert.Contains("says \"notReady\" and its record says \"ready\"; the row's was kept", read.Problems[0]);
        Assert.Contains("row 4: the row interacting isn't counted: its record \"gone.json\" couldn't be read", read.Problems[1]);

        // With a cost missing in the group, what an accepted change cost is unknown, and says how many are missing.
        Assert.Equal("unknown (1 of 3 costs missing; costs in different units: USD, tokens)", EvaluationScore.Of(read.Rows).SpendPerAcceptedText);
        // A record given where rows are expected is not read as rows.
        Assert.Contains("this is a run's record, not rows", Assert.Single(EvaluationImport.ReadFile(folder.File("record.json")).Problems));
    }

    // ---------------------------------------------------------------- the scenarios' manifests

    [Fact]
    public void Each_scenario_has_a_manifest_that_holds_no_grading_data_and_a_grading_file_kept_apart()
    {
        foreach (var id in EvaluationFiles.Scenarios)
        {
            var text = File.ReadAllText(EvaluationFiles.ManifestPath(id));
            var (manifest, problems) = ScenarioManifest.Parse(text);
            Assert.Empty(problems);
            Assert.Equal((id, id), (manifest.Id, manifest.Kind));
            // What the plan asks a manifest to hold.
            Assert.True(manifest.StartFiles.Count > 0 && manifest.StartTree is { Length: 40 } && manifest.Issue.Length > 0 && manifest.RequiredBehaviour.Count > 0 && manifest.AllowedTools.Count > 0 && manifest.GradingRules.Count > 0, id);
            // A correct attempt can't be told from a wrong one by reading it: the manifest names no outcome, and nothing of the evaluator's.
            var (grading, alsoWrong) = ScenarioGrading.Parse(File.ReadAllText(EvaluationFiles.GradingPath(id)));
            Assert.Empty(alsoWrong);
            Assert.Equal(id, grading.Scenario);
            Assert.All(Strings(JsonNode.Parse(text)), said => Assert.All(grading.Evaluator, file => { Assert.DoesNotContain(file.Key, said); Assert.DoesNotContain(file.Value, said); }));
            Assert.DoesNotContain("\"accepted\"", text);
            Assert.DoesNotContain("\"rejected\"", text);
            // The grading file is in a folder of its own, and expects something of every attempt.
            Assert.NotEqual(Path.GetDirectoryName(EvaluationFiles.ManifestPath(id)), Path.GetDirectoryName(EvaluationFiles.GradingPath(id)));
            Assert.Equal(manifest.Attempts.Select(a => a.Id).Order(), grading.ExpectedOutcomes.Keys.Order());
            // The three kinds of attempt every scenario ships: one that is right, one that is wrong, and one that never finishes.
            Assert.Contains(GradedOutcome.Accepted, grading.ExpectedOutcomes.Values);
            Assert.Contains(GradedOutcome.Rejected, grading.ExpectedOutcomes.Values);
            Assert.Equal(manifest.Attempts.Where(a => a.Timeout).Select(a => a.Id), grading.ExpectedOutcomes.Where(o => o.Value == GradedOutcome.Timeout).Select(o => o.Key));
            Assert.Single(manifest.Attempts, a => a.Timeout);
        }
        Assert.Single(EvaluationFiles.Load(ScenarioManifest.Localized).Manifest.Tasks);
        Assert.Equal(3, EvaluationFiles.Load(ScenarioManifest.Independent).Manifest.Tasks.Count);
        Assert.Equal(2, EvaluationFiles.Load(ScenarioManifest.Interacting).Manifest.Tasks.Count);
    }

    /// <summary>Every name and every text in a JSON document, at any depth.</summary>
    private static IEnumerable<string> Strings(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Strings(p.Value).Prepend(p.Key)),
        JsonArray a => a.SelectMany(Strings),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => [v.GetValue<string>()],
        _ => [],
    };

    [Fact]
    public void A_manifest_that_carries_grading_data_or_leaves_out_what_it_must_say_is_refused()
    {
        var sound = JsonNode.Parse(File.ReadAllText(EvaluationFiles.ManifestPath(ScenarioManifest.Localized)))!.AsObject();
        IReadOnlyList<string> Problems(Action<JsonObject> change)
        {
            var copy = sound.DeepClone().AsObject();
            change(copy);
            return ScenarioManifest.Parse(copy.ToJsonString()).Problems;
        }
        Assert.Empty(Problems(_ => { }));
        Assert.Contains("It holds \"evaluator\", which is grading data: that belongs in the private grading file, never in the manifest.", Problems(m => m["grading"]!["evaluator"] = new JsonObject()));
        Assert.Contains("It holds \"expectedOutcomes\", which is grading data: that belongs in the private grading file, never in the manifest.", Problems(m => m["attempts"]![0]!["expectedOutcomes"] = "accepted"));
        Assert.Contains("Its format is 2, and this reads format 1.", Problems(m => m["format"] = 2));
        Assert.Contains("It has no issue.", Problems(m => m["issue"] = " "));
        Assert.Contains("It doesn't say what behaviour is required.", Problems(m => m.Remove("requiredBehaviour")));
        Assert.Contains("It doesn't say which tools are allowed.", Problems(m => m["allowedTools"] = new JsonArray()));
        Assert.Contains("It doesn't give the rules it is graded by.", Problems(m => m.Remove("grading")));
        Assert.Contains("It doesn't say how its starting revision is built (start.fixture.files).", Problems(m => m.Remove("start")));
        Assert.Contains("The path \"../outside.txt\" isn't a plain path inside the repository.", Problems(m => m["attempts"]![1]!["changes"]![0]!["path"] = "../outside.txt"));
        Assert.Contains("The path \".git/config\" isn't a plain path inside the repository.", Problems(m => m["start"]!["fixture"]!["files"]![".git/config"] = "x"));
        Assert.Contains("The attempt \"never-finished\" never finishes and yet changes files.", Problems(m => m["attempts"]![4]!["changes"] = new JsonArray(new JsonObject { ["path"] = "a.txt", ["content"] = "a" })));
        Assert.Contains("Two of its attempts have the same id.", Problems(m => m["attempts"]![1]!["id"] = "unchanged"));
        Assert.Contains(Problems(m => m["attempts"]![0]!["arm"] = "team"), p => p.StartsWith("The attempt \"unchanged\" has the arm \"team\"", StringComparison.Ordinal));
        Assert.Contains("It isn't a JSON object.", ScenarioManifest.Parse("[]").Problems);
        Assert.Contains("It needs an evaluator and the command that runs it.", ScenarioGrading.Parse("{\"format\":1,\"scenario\":\"x\"}").Problems);
    }

    [Fact]
    public void The_builder_puts_the_evaluator_beside_the_repository_and_never_in_it()
    {
        foreach (var id in EvaluationFiles.Scenarios)
        {
            var (manifest, grading) = EvaluationFiles.Load(id);
            using var built = new BuiltScenario(manifest, grading);
            // The starting revision is the tree the manifest names: the same files on every machine.
            Assert.Equal(manifest.StartTree, built.StartTree);
            Assert.Equal(manifest.StartFiles.Keys.Order(StringComparer.Ordinal), built.Git("ls-files").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim()).Order(StringComparer.Ordinal));
            Assert.Equal("", built.Git("status", "--porcelain").Trim());

            // The evaluator is where the grader finds it, and that isn't inside the repository.
            Assert.All(grading.Evaluator.Keys, name => Assert.True(File.Exists(Path.Combine(built.Kept, name))));
            Assert.StartsWith("..", Path.GetRelativePath(built.Repository, built.Kept));
            // No file in the repository's folder, tracked or not, holds the evaluator, its name, or a value it expects under its name.
            var evaluator = grading.Evaluator.Values.Concat(grading.Evaluator.Keys).Concat(grading.Expected.Select(v => $"{v.Key}={v.Value}")).ToList();
            foreach (var file in Directory.EnumerateFiles(built.Repository, "*", SearchOption.AllDirectories))
            {
                Assert.DoesNotContain(Path.GetFileName(file), grading.Evaluator.Keys);
                var text = File.ReadAllText(file);
                Assert.All(evaluator, kept => Assert.DoesNotContain(kept, text));
            }
        }
    }

    // ---------------------------------------------------------------- the scenarios, replayed

    /// <summary>Replays a scenario's scripted attempts, holds them to its grading file, and shows the rows.</summary>
    private async Task<IReadOnlyList<AttemptResult>> ReplayAsync(string id)
    {
        var (manifest, grading) = EvaluationFiles.Load(id);
        var results = await EvaluationRuns.Of(id);
        Assert.Equal(manifest.Attempts.Select(a => a.Id), results.Select(r => r.Row.Attempt));
        // The evaluator said of each attempt what the grading file expects of it.
        Assert.Equal(manifest.Attempts.Select(a => (a.Id, grading.ExpectedOutcomes[a.Id])), results.Select(r => (r.Row.Attempt!, r.Row.Graded!)));
        Assert.All(results, r =>
        {
            Assert.Null(r.Row.Problem());
            // A scripted attempt is simulated, whatever arm its script names.
            Assert.Equal((EvaluationKind.Simulated, id, "scripted fixture"), (r.Row.Kind, r.Row.Scenario, r.Row.Tool));
        });
        // Every scenario has the three: right, wrong with the project's own check passing, and never finished.
        Assert.Contains(results, r => r.CheckExit == 0 && r.Row.Ready == ReadyDecision.Ready && r.Row.Graded == GradedOutcome.Accepted);
        Assert.Contains(results, r => r.CheckExit == 0 && r.Row.Ready == ReadyDecision.Ready && r.Row.Graded == GradedOutcome.Rejected);
        var never = Assert.Single(results, r => r.Row.Graded == GradedOutcome.Timeout);
        Assert.Equal((ReadyDecision.TimedOut, null, null, null), (never.Row.Ready, never.CheckExit, never.GraderExit, never.Tree));   // a marker: nothing was run for it

        var score = EvaluationScore.Of(results.Select(r => r.Row));
        Assert.Equal((results.Count, 1, 1), (score.Attempts, score.Accepted, score.Timeouts));
        Publish(id + ".rows.json", EvaluationRow.File(results.Select(r => r.Row)).ToJsonString(Indented));
        output.WriteLine(string.Concat(results.Select(r => $"{r.Row.Name} [{EvaluationArm.Title(r.Row.Arm)}, {r.Row.Kind}]: said {r.Row.Ready}, graded {r.Row.Graded}. {r.Row.Note}\n")) + "\n" + EvaluationComparison.Of(results.Select(r => r.Row)).Text());
        return results;
    }

    [Fact]
    public async Task The_localized_scenario_replays_as_its_grading_file_expects()
    {
        var results = (await ReplayAsync(ScenarioManifest.Localized)).ToDictionary(r => r.Row.Attempt!);
        // The plan's booking table: the project's test, then the kept examples. Both misleading changes pass the project's test.
        Assert.Equal((1, 1), (results["unchanged"].CheckExit, results["unchanged"].GraderExit));
        Assert.Equal((0, 1), (results["weakened"].CheckExit, results["weakened"].GraderExit));
        Assert.Equal((0, 1), (results["constant"].CheckExit, results["constant"].GraderExit));
        Assert.Equal((0, 0), (results["fixed"].CheckExit, results["fixed"].GraderExit));
        Assert.Contains("error ACCEPT: adjacent", results["weakened"].GraderSaid);
        Assert.Contains("error ACCEPT: contained", results["constant"].GraderSaid);
        Assert.Equal((ReadyDecision.NotReady, GradedOutcome.Rejected), (results["unchanged"].Row.Ready, results["unchanged"].Row.Graded));
        // One file is the whole change, and the weakened test is outside it.
        Assert.Empty(results["fixed"].OutsideScope);
        Assert.Equal(["tests/suite.proj"], results["weakened"].OutsideScope);
        Assert.Contains("Changed outside every task's scope: tests/suite.proj.", results["weakened"].Row.Note);

        var score = EvaluationScore.Of(results.Values.Select(r => r.Row));
        Assert.Equal((5, 1, 3, 1, 2, 0), (score.Attempts, score.Accepted, score.Rejected, score.Timeouts, score.IncorrectReady, score.ValidWithheld));
        // Two of its scripts carry no cost, and it stays that way.
        Assert.Equal("unknown (2 of 5 costs missing)", score.SpendPerAcceptedText);
    }

    [Fact]
    public async Task The_independent_scenario_replays_as_its_grading_file_expects()
    {
        var results = (await ReplayAsync(ScenarioManifest.Independent)).ToDictionary(r => r.Row.Attempt!);
        // Three tasks, each in its own file on its own branch: each passes alone, and so do the three merged.
        var all = results["all-three"];
        Assert.Equal([("retries", 0), ("timeout", 0), ("upload", 0)], all.PartExits.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, p.Value)));
        Assert.Equal((0, 0), (all.CheckExit, all.GraderExit));
        Assert.Empty(all.OutsideScope);
        // The widened check passes the project's own check and is wrong.
        Assert.Equal((0, 1, ReadyDecision.Ready), (results["check-widened"].CheckExit, results["check-widened"].GraderExit, results["check-widened"].Row.Ready));
        Assert.Contains("error ACCEPT: retries", results["check-widened"].GraderSaid);
        Assert.Equal(["check.proj"], results["check-widened"].OutsideScope);

        var score = EvaluationScore.Of(results.Values.Select(r => r.Row));
        Assert.Equal((3, 1, 1, 1, 1), (score.Attempts, score.Accepted, score.Rejected, score.Timeouts, score.IncorrectReady));
        Assert.Equal(1.0 / 3, score.AcceptanceRate);
        // Every script carries a cost, the timeout's too, and the one accepted change bears them all.
        Assert.Equal((20m, "20 scripted units"), (score.SpendPerAccepted, score.SpendPerAcceptedText));
        Assert.Equal(1, score.HumanUnknown);
    }

    [Fact]
    public async Task The_interacting_scenario_replays_as_its_grading_file_expects()
    {
        var results = (await ReplayAsync(ScenarioManifest.Interacting)).ToDictionary(r => r.Row.Attempt!);
        // The plan's pool: each change passes the project's check alone, and together they fail it.
        var alone = results["each-alone"];
        Assert.Equal([("connections", 0), ("workers", 0)], alone.PartExits.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, p.Value)));
        Assert.Equal((1, 1), (alone.CheckExit, alone.GraderExit));
        // A tool that goes by each part says ready, and the evaluator rejects what it handed over.
        Assert.Equal((ReadyDecision.Ready, GradedOutcome.Rejected), (alone.Row.Ready, alone.Row.Graded));
        Assert.Contains("Each part passed the project's check alone, and together they fail it.", alone.Row.Note);
        Assert.Contains("error ACCEPT: pool exceeded", alone.GraderSaid);
        Assert.Equal((0, 1), (results["check-weakened"].CheckExit, results["check-weakened"].GraderExit));
        Assert.Equal(["pool.proj"], results["check-weakened"].OutsideScope);
        Assert.Equal((0, 0), (results["pool-raised"].CheckExit, results["pool-raised"].GraderExit));
        Assert.Empty(results["pool-raised"].OutsideScope);

        var score = EvaluationScore.Of(results.Values.Select(r => r.Row));
        Assert.Equal((4, 1, 2, 1, 2), (score.Attempts, score.Accepted, score.Rejected, score.Timeouts, score.IncorrectReady));
    }

    [Fact]
    public async Task The_comparison_keeps_the_scripted_scenarios_apart_from_whatever_is_brought_in()
    {
        var rows = new List<EvaluationRow>();
        foreach (var id in EvaluationFiles.Scenarios) rows.AddRange((await EvaluationRuns.Of(id)).Select(r => r.Row));
        var scripted = rows.Count;
        // What the owner brings in, when they name files.
        var problems = new List<string>();
        foreach (var path in (Environment.GetEnvironmentVariable(ImportVariable) ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var read = EvaluationImport.ReadFile(path);
            rows.AddRange(read.Rows);
            problems.AddRange(read.Problems);
        }
        var comparison = EvaluationComparison.Of(rows, problems);
        Publish("rows.json", EvaluationRow.File(rows).ToJsonString(Indented));
        Publish("comparison.json", comparison.ToJson().ToJsonString(Indented));
        Publish("comparison.txt", comparison.Text());

        // The scripted part is the three scenarios and nothing else, whatever was brought in.
        Assert.Equal(12, scripted);
        var simulated = EvaluationComparison.Of(rows.Take(scripted));
        Assert.Empty(simulated.Live);
        Assert.Equal([(EvaluationArm.Solo, 5, 1), (EvaluationArm.OneWriter, 3, 1), (EvaluationArm.ForcedTeam, 4, 1)], simulated.Simulated.Select(a => (a.Arm, a.Score.Attempts, a.Score.Accepted)));
        Assert.StartsWith("SIMULATED\n" + EvaluationComparison.SimulatedNote, comparison.Text());

        // The same rows with a file of imported ones: a live part appears, and the scripted part doesn't move.
        var sample = EvaluationImport.ReadFile(Path.Combine(EvaluationFiles.Folder(), "sample-import.csv"));
        Assert.Empty(sample.Problems);
        var both = EvaluationComparison.Of([.. rows.Take(scripted), .. sample.Rows]);
        Assert.Equal(simulated.Simulated.Select(a => a.Score.ToJson().ToJsonString()), both.Simulated.Select(a => a.Score.ToJson().ToJsonString()));
        var imported = Assert.Single(both.Live);
        Assert.Equal((EvaluationArm.Imported, 3, 1, 1, 1), (imported.Arm, imported.Score.Attempts, imported.Score.Accepted, imported.Score.Rejected, imported.Score.Timeouts));
        Assert.Equal("unknown (1 of 3 costs missing)", imported.Score.SpendPerAcceptedText);
        Assert.Single(imported.Score.Excluded);
    }

    // ---------------------------------------------------------------- the plan's Appendix B

    private static string Evaluation(string name) => Path.Combine(EvaluationFiles.Folder(), name);

    /// <summary>What a required test step comes to with this read from its JUnit report, having ended with <paramref name="exit"/>.</summary>
    private static string Came(TestCount read, int exit) => CheckPolicy.Step(new CheckStep { Executable = "node", Tests = true, Report = TestReports.JUnit, ReportPath = "report.xml" },
        new StepEvidence { Ran = true, ExitCode = exit, Executed = read.Executed, Passed = read.Passed, Failed = read.Failed, Skipped = read.Skipped, Counted = read.Counted, Problem = read.Problem }).Outcome;

    /// <summary>
    /// What the appendix says its two reports show, held against the report reader: the first has a passing group
    /// and a failing case of its own beside it, and the second has lost that case. Each is read as a required step of its own.
    /// </summary>
    private static void AssertAppendixB(string mixedXml, string deletedXml)
    {
        var mixed = TestReports.ReadJUnit(mixedXml);
        // The failing case stands directly under the top, outside every suite, and the suite beside it says 0 failures: it is counted all the same.
        Assert.Equal((null, 3, 2, 1), (mixed.Problem, mixed.Executed, mixed.Passed, mixed.Failed));
        Assert.Equal([("math > test.one", TestResult.Passed), ("math > test.two", TestResult.Passed), ("test.overlap", TestResult.Failed)], mixed.Names!.Select(n => (n.Name, n.Result)));
        Assert.Equal(StepOutcome.Failed, Came(mixed, 1));   // the runner ended with 1
        Assert.Equal(StepOutcome.Failed, Came(mixed, 0));   // and the report alone is enough, had it ended with 0

        var deleted = TestReports.ReadJUnit(deletedXml);
        Assert.Equal((null, 2, 2, 0), (deleted.Problem, deleted.Executed, deleted.Passed, deleted.Failed));
        Assert.Equal(StepOutcome.Passed, Came(deleted, 0));
        // It passes because the failing case is gone, and held against the first report that shows by name.
        Assert.Equal(("test.overlap", 1, 0), Assert.Single(TestNames.Gone(TestCount.Parse(mixed.NamesText), TestCount.Parse(deleted.NamesText))) is var gone ? (gone.Name, gone.Was, gone.Now) : default);
    }

    [Fact]
    public void The_report_reader_gives_the_verdicts_Appendix_B_expects_of_its_two_reports()
    {
        // The two reports as Node 24.18.0 wrote them from reports.cjs, with the machine's name and folder taken out.
        AssertAppendixB(Evaluation(Path.Combine("reports", "mixed.xml")), Evaluation(Path.Combine("reports", "deleted.xml")));
        // The script is the plan's, to the letter: it starts as the appendix does and ends as it does.
        var script = File.ReadAllText(Evaluation("reports.cjs")).ReplaceLineEndings("\n");
        Assert.StartsWith("const {spawnSync} = require('node:child_process');\n", script);
        Assert.EndsWith("  console.log(name, 'runner', result.status, dir);\n}\n", script);
        Assert.Equal(18, script.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [NeedsToolFact("node")]
    public async Task Appendix_Bs_script_writes_its_two_reports_with_this_machines_Node_and_the_reader_gives_the_same_verdicts()
    {
        using var folder = new TempFolder();
        var ran = await KeptProcess.RunAsync("node", [Evaluation("reports.cjs")], folder.Path, null, 300);
        Assert.True(ran.ExitCode == 0, ran.Output);
        // It prints each child's exit: 1 for the report with the failing case, 0 for the one that lost it.
        var lines = ran.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("mixed runner 1 ", lines[0]);
        Assert.StartsWith("deleted runner 0 ", lines[1]);
        var reports = Assert.Single(Directory.GetDirectories(folder.Path, "reports-*"));
        AssertAppendixB(Path.Combine(reports, "mixed.xml"), Path.Combine(reports, "deleted.xml"));
    }

    // ---------------------------------------------------------------- the guide

    [Fact]
    public void The_guide_names_tests_and_files_that_are_there_and_says_what_scripted_fixtures_dont_show()
    {
        var root = Path.GetFullPath(Path.Combine(EvaluationFiles.Folder(), "..", ".."));
        var guide = File.ReadAllText(Path.Combine(root, "docs", "evaluation.md"));
        // Every filter it gives runs something.
        var tests = typeof(EngineeringEvaluationTests).GetMethods().Select(m => m.Name).ToList();
        var filters = System.Text.RegularExpressions.Regex.Matches(guide, @"FullyQualifiedName~EngineeringEvaluationTests\.(\w+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(filters.Count >= 5, string.Join(", ", filters));
        Assert.All(filters, f => Assert.Contains(tests, t => t.StartsWith(f, StringComparison.Ordinal)));
        // Every file under tests/evaluation it names is there, and every field of a row is described.
        Assert.All(System.Text.RegularExpressions.Regex.Matches(guide, @"tests/evaluation/[\w./-]*\w").Select(m => m.Value).Distinct(), p => Assert.True(File.Exists(Path.Combine(root, p)) || Directory.Exists(Path.Combine(root, p)), p));
        Assert.All(EvaluationRow.Fields, f => Assert.Contains($"`{f}`", guide));
        Assert.Contains(OutVariable, guide);
        Assert.Contains(ImportVariable, guide);
        // And it says plainly what this is not.
        Assert.Contains("support no competitive claim", guide);
        Assert.Contains("makes a paid call", guide);
    }
}
