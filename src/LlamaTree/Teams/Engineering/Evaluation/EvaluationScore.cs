using System.Text;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering.Evaluation;

/// <summary>
/// What a group of attempts came to. Every attempt that isn't excluded is in <see cref="Attempts"/>, the ones that
/// failed and the ones that never finished too: accepted changes are counted against all of them. What wasn't
/// measured is counted as not measured (<see cref="ElapsedUnknown"/>, <see cref="HumanUnknown"/>,
/// <see cref="SpendMissing"/>) and never as nothing.
/// </summary>
internal sealed record EvaluationScore
{
    public string Kind { get; init; } = "";
    public int Attempts { get; init; }
    public int Accepted { get; init; }
    public int Rejected { get; init; }
    public int Timeouts { get; init; }
    /// <summary>The tool said ready and the grader rejected the change.</summary>
    public int IncorrectReady { get; init; }
    /// <summary>The tool said not ready and the grader accepted the change.</summary>
    public int ValidWithheld { get; init; }
    /// <summary>Seconds added up over the attempts whose time is known.</summary>
    public double ElapsedSeconds { get; init; }
    public int ElapsedUnknown { get; init; }
    /// <summary>Times a person stepped in, added up over the attempts where that was counted.</summary>
    public int HumanInterventions { get; init; }
    public int HumanUnknown { get; init; }
    /// <summary>What the attempts with a measured cost cost together, failed ones and timeouts included.</summary>
    public decimal SpendKnown { get; init; }
    /// <summary>How many attempts have no measured cost.</summary>
    public int SpendMissing { get; init; }
    /// <summary>The units the measured costs are in. More than one: they can't be added up.</summary>
    public IReadOnlyList<string> SpendUnits { get; init; } = [];
    /// <summary>The rows left out, each with its reason. They are in none of the numbers above.</summary>
    public IReadOnlyList<EvaluationRow> Excluded { get; init; } = [];

    /// <summary>Accepted changes for each attempt; null when there was no attempt.</summary>
    public double? AcceptanceRate => Attempts == 0 ? null : (double)Accepted / Attempts;

    /// <summary>
    /// What an accepted change cost, with everything spent on the attempts that failed: null (unknown) when nothing
    /// was accepted, when any attempt's cost is missing, or when the costs are in different units.
    /// </summary>
    public decimal? SpendPerAccepted => Accepted > 0 && SpendMissing == 0 && SpendUnits.Count <= 1 ? SpendKnown / Accepted : null;

    /// <summary><see cref="SpendPerAccepted"/> in words: the number with its unit, or "unknown" and why, with how many costs are missing.</summary>
    public string SpendPerAcceptedText => SpendPerAccepted is { } each ? (EvaluationRow.Number(each) + " " + SpendUnits.FirstOrDefault()).TrimEnd()
        : "unknown (" + string.Join("; ", new[]
        {
            Attempts == 0 ? "no attempt" : Accepted == 0 ? "no accepted change" : null,
            SpendMissing > 0 ? $"{SpendMissing} of {Attempts} costs missing" : null,
            SpendUnits.Count > 1 ? "costs in different units: " + string.Join(", ", SpendUnits) : null,
        }.Where(w => w != null)) + ")";

    /// <summary>
    /// The score of rows of one kind. Rows of both kinds are refused: a scripted fixture and a real run are never
    /// added up. A row that can't be scored (<see cref="EvaluationRow.Problem"/>) is refused too, so that none is dropped unseen.
    /// </summary>
    public static EvaluationScore Of(IEnumerable<EvaluationRow> rows)
    {
        var all = rows.ToList();
        if (all.Select(r => r.Kind).Distinct().ToList() is { Count: > 1 } kinds) throw new ArgumentException($"Rows of different kinds ({string.Join(", ", kinds)}) are never scored together.", nameof(rows));
        if (all.FirstOrDefault(r => r.Problem() != null) is { } bad) throw new ArgumentException($"The row {bad.Name} can't be scored: {bad.Problem()}.", nameof(rows));
        var counted = all.Where(r => r.Excluded == null).ToList();
        return new EvaluationScore
        {
            Kind = all.FirstOrDefault()?.Kind ?? "",
            Attempts = counted.Count,
            Accepted = counted.Count(r => r.Graded == GradedOutcome.Accepted),
            Rejected = counted.Count(r => r.Graded == GradedOutcome.Rejected),
            Timeouts = counted.Count(r => r.Graded == GradedOutcome.Timeout),
            IncorrectReady = counted.Count(r => r.Ready == ReadyDecision.Ready && r.Graded == GradedOutcome.Rejected),
            ValidWithheld = counted.Count(r => r.Ready == ReadyDecision.NotReady && r.Graded == GradedOutcome.Accepted),
            ElapsedSeconds = counted.Sum(r => r.ElapsedSeconds ?? 0), ElapsedUnknown = counted.Count(r => r.ElapsedSeconds == null),
            HumanInterventions = counted.Sum(r => r.HumanInterventions ?? 0), HumanUnknown = counted.Count(r => r.HumanInterventions == null),
            SpendKnown = counted.Sum(r => r.Spend ?? 0), SpendMissing = counted.Count(r => r.Spend == null),
            SpendUnits = [.. counted.Where(r => r.Spend != null).Select(r => r.SpendUnit ?? "").Distinct().Order(StringComparer.Ordinal)],
            Excluded = [.. all.Where(r => r.Excluded != null)],
        };
    }

    public JsonObject ToJson() => new()
    {
        ["attempts"] = Attempts, ["accepted"] = Accepted, ["rejected"] = Rejected, ["timeouts"] = Timeouts,
        ["acceptedPerAttempt"] = AcceptanceRate, ["incorrectReady"] = IncorrectReady, ["validWithheld"] = ValidWithheld,
        ["elapsedSeconds"] = ElapsedSeconds, ["elapsedUnknown"] = ElapsedUnknown, ["humanInterventions"] = HumanInterventions, ["humanUnknown"] = HumanUnknown,
        // Null is "unknown", and the text beside it says why: never a nought standing in for a cost nobody measured.
        ["spendMeasured"] = SpendKnown, ["spendMissing"] = SpendMissing, ["spendUnits"] = new JsonArray([.. SpendUnits.Select(u => (JsonNode)u)]),
        ["spendPerAccepted"] = SpendPerAccepted, ["spendPerAcceptedText"] = SpendPerAcceptedText,
        ["excluded"] = new JsonArray([.. Excluded.Select(r => (JsonNode)new JsonObject { ["scenario"] = r.Scenario, ["attempt"] = r.Attempt, ["arm"] = r.Arm, ["reason"] = r.Excluded })]),
    };

    /// <summary>The score on lines of its own, each beginning with <paramref name="indent"/>.</summary>
    public string Text(string indent)
    {
        var rate = AcceptanceRate is { } r ? $" ({(r * 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}%)" : "";
        string Unknown(int n) => n > 0 ? $", unknown for {n}" : "";
        return $"{indent}accepted changes per attempt: {Accepted} of {Attempts}{rate}; rejected {Rejected}; timed out {Timeouts}\n"
            + $"{indent}said ready and the grader rejected: {IncorrectReady}; said not ready and the grader accepted: {ValidWithheld}\n"
            + $"{indent}elapsed: {EvaluationRow.Number(ElapsedSeconds)} s over {Attempts - ElapsedUnknown} attempts{Unknown(ElapsedUnknown)}; times a person stepped in: {HumanInterventions} over {Attempts - HumanUnknown} attempts{Unknown(HumanUnknown)}\n"
            + $"{indent}measured spend per accepted change: {SpendPerAcceptedText}\n";
    }
}

/// <summary>One arm's score within one kind of result, as a whole and scenario by scenario.</summary>
internal sealed record ArmScore(string Arm, EvaluationScore Score, IReadOnlyList<(string Scenario, EvaluationScore Score)> Scenarios);

/// <summary>
/// The arms side by side, in two parts that never meet: results of scripted fixtures, and results of real runs.
/// There is no line, and no number, that takes from both. Rows that couldn't be read are listed, not dropped.
/// </summary>
internal sealed record EvaluationComparison(IReadOnlyList<ArmScore> Simulated, IReadOnlyList<ArmScore> Live, IReadOnlyList<string> Problems)
{
    public const int Format = 1;

    /// <summary>What every output says of the scripted part, so that nobody reads a claim into it.</summary>
    public const string SimulatedNote = "Scripted fixtures: no model wrote these attempts, and the arm of each is a label its script carries. They show that the tools work; they say nothing about any tool or arm.";

    /// <param name="problems">What couldn't be read where the rows came from; rows here that can't be scored are added to it and left out.</param>
    public static EvaluationComparison Of(IEnumerable<EvaluationRow> rows, IEnumerable<string>? problems = null)
    {
        var all = rows.ToList();
        var (good, bad) = (all.Where(r => r.Problem() == null).ToList(), all.Where(r => r.Problem() != null).ToList());
        IReadOnlyList<ArmScore> Part(string kind) => [.. EvaluationArm.All.Select(arm => (arm, of: good.Where(r => r.Kind == kind && r.Arm == arm).ToList())).Where(a => a.of.Count > 0)
            .Select(a => new ArmScore(a.arm, EvaluationScore.Of(a.of), [.. a.of.GroupBy(r => r.Scenario).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, EvaluationScore.Of(g)))]))];
        return new EvaluationComparison(Part(EvaluationKind.Simulated), Part(EvaluationKind.Live),
            [.. problems ?? [], .. bad.Select(r => $"{r.Source ?? "A row"}: the row {r.Name} isn't counted: {r.Problem()}.")]);
    }

    public JsonObject ToJson()
    {
        static JsonArray Part(IReadOnlyList<ArmScore> arms) => new([.. arms.Select(a =>
        {
            var arm = a.Score.ToJson();
            (arm["arm"], arm["scenarios"]) = (a.Arm, new JsonArray([.. a.Scenarios.Select(s => { var one = s.Score.ToJson(); one["scenario"] = s.Scenario; return (JsonNode)one; })]));
            return (JsonNode)arm;
        })]);
        return new JsonObject
        {
            ["format"] = Format, ["simulatedNote"] = SimulatedNote,
            [EvaluationKind.Simulated] = Part(Simulated), [EvaluationKind.Live] = Part(Live),
            ["couldNotBeRead"] = new JsonArray([.. Problems.Select(p => (JsonNode)p)]),
        };
    }

    public string Text()
    {
        var text = new StringBuilder();
        void Part(string title, string about, IReadOnlyList<ArmScore> arms)
        {
            text.Append($"{title}\n{about}\n\n");
            if (arms.Count == 0) text.Append("  (no results)\n\n");
            foreach (var a in arms)
            {
                text.Append($"  {EvaluationArm.Title(a.Arm)}\n{a.Score.Text("    ")}");
                if (a.Scenarios.Count > 1) foreach (var (scenario, score) in a.Scenarios) text.Append($"    in {scenario}:\n{score.Text("      ")}");
                if (a.Score.Excluded.Count > 0) text.Append("    excluded, and in none of the numbers above:\n" + string.Concat(a.Score.Excluded.Select(r => $"      - {r.Name}: {r.Excluded}\n")));
                text.Append('\n');
            }
        }
        Part("SIMULATED", SimulatedNote, Simulated);
        Part("LIVE", "Results of real runs, brought in from files. Nothing above is counted here, and nothing here above.", Live);
        if (Problems.Count > 0) text.Append("COULD NOT BE READ\n" + string.Concat(Problems.Select(p => $"  - {p}\n")));
        return text.ToString();
    }
}
