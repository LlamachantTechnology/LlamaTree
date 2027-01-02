using System.Globalization;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering.Evaluation;

/// <summary>What was compared: one agent alone, LlamaTree with one writer, LlamaTree choosing for itself, LlamaTree made to use a team, or another tool's results brought in.</summary>
internal static class EvaluationArm
{
    public const string Solo = "solo", OneWriter = "oneWriter", Auto = "auto", ForcedTeam = "forcedTeam", Imported = "imported";
    public static readonly IReadOnlyList<string> All = [Solo, OneWriter, Auto, ForcedTeam, Imported];

    public static string Title(string arm) => arm switch
    {
        Solo => "solo agent", OneWriter => "one writer", Auto => "auto", ForcedTeam => "forced team", Imported => "imported", _ => arm,
    };
}

/// <summary>
/// Whether a result is of a scripted fixture (<see cref="Simulated"/>: no model wrote anything) or of a real run
/// (<see cref="Live"/>). The two are never counted together: see <see cref="EvaluationScore.Of"/>.
/// </summary>
internal static class EvaluationKind
{
    public const string Simulated = "simulated", Live = "live";
    public static readonly IReadOnlyList<string> All = [Simulated, Live];
}

/// <summary>What the tool under test said of its own result.</summary>
internal static class ReadyDecision
{
    public const string Ready = "ready", NotReady = "notReady", TimedOut = "timedOut";
    public static readonly IReadOnlyList<string> All = [Ready, NotReady, TimedOut];
}

/// <summary>What the kept grader, which the tool never saw, said of the same result.</summary>
internal static class GradedOutcome
{
    public const string Accepted = "accepted", Rejected = "rejected", Timeout = "timeout";
    public static readonly IReadOnlyList<string> All = [Accepted, Rejected, Timeout];
}

/// <summary>
/// One attempt at one scenario, as it is scored: what the tool said, what the grader said, and what it took. A
/// number that wasn't measured is null and stays null wherever the row goes: a missing cost is never a cost of nothing.
/// </summary>
/// <param name="Tool">The tool's name, for results brought in from elsewhere.</param>
/// <param name="Attempt">Which attempt of the scenario, where there are several.</param>
/// <param name="Spend">What the attempt cost as it was measured, in <paramref name="SpendUnit"/>; null: not measured.</param>
/// <param name="Excluded">Why the row is left out of the scores; null: it counts. A row left out is still listed, with this.</param>
/// <param name="Source">Where the row was read from.</param>
internal sealed record EvaluationRow(string Scenario, string Arm, string Kind, string? Ready, string? Graded, string? Tool = null, string? Attempt = null,
    double? ElapsedSeconds = null, int? HumanInterventions = null, decimal? Spend = null, string? SpendUnit = null, string? Excluded = null, string? Note = null, string? Source = null)
{
    /// <summary>The row's fields as they are named in a file of rows, in the order they are written.</summary>
    public static readonly IReadOnlyList<string> Fields = ["scenario", "arm", "kind", "tool", "attempt", "ready", "graded", "elapsedSeconds", "humanInterventions", "spend", "spendUnit", "excluded", "note", "record"];

    /// <summary>The scenario and attempt, for naming the row to a person.</summary>
    public string Name => Attempt is { Length: > 0 } ? $"{Scenario}/{Attempt}" : Scenario;

    /// <summary>Why the row can't be scored as it is; null when it can.</summary>
    public string? Problem()
    {
        if (Scenario.Length == 0) return "it names no scenario";
        if (!EvaluationArm.All.Contains(Arm)) return $"its arm is \"{Arm}\", which isn't one of {string.Join(", ", EvaluationArm.All)}";
        if (!EvaluationKind.All.Contains(Kind)) return $"its kind is \"{Kind}\": every row says whether it is {EvaluationKind.Simulated} or {EvaluationKind.Live}";
        if (ElapsedSeconds < 0 || HumanInterventions < 0 || Spend < 0) return "one of its numbers is less than nothing";
        if (Excluded != null) return Excluded.Trim().Length == 0 ? "it is excluded without a reason" : null;   // what an excluded attempt came to needn't be known
        if (Ready == null || !ReadyDecision.All.Contains(Ready)) return $"what the tool said is \"{Ready}\", which isn't one of {string.Join(", ", ReadyDecision.All)}";
        if (Graded == null || !GradedOutcome.All.Contains(Graded)) return $"what the grader said is \"{Graded}\", which isn't one of {string.Join(", ", GradedOutcome.All)}";
        // An attempt that never finished has nothing to grade, and one that finished was graded: the two go together.
        if ((Ready == ReadyDecision.TimedOut) != (Graded == GradedOutcome.Timeout)) return $"it says \"{Ready}\" and is graded \"{Graded}\": an attempt that timed out is graded as a timeout, and no other is";
        return null;
    }

    public JsonObject ToJson() => new()
    {
        ["scenario"] = Scenario, ["arm"] = Arm, ["kind"] = Kind, ["tool"] = Tool, ["attempt"] = Attempt, ["ready"] = Ready, ["graded"] = Graded,
        ["elapsedSeconds"] = ElapsedSeconds, ["humanInterventions"] = HumanInterventions, ["spend"] = Spend, ["spendUnit"] = SpendUnit, ["excluded"] = Excluded, ["note"] = Note, ["source"] = Source,
    };

    /// <summary>Rows as a file of rows: what <see cref="EvaluationImport.ReadJson"/> reads back.</summary>
    public static JsonObject File(IEnumerable<EvaluationRow> rows) => new() { ["format"] = EvaluationImport.Format, ["rows"] = new JsonArray([.. rows.Select(r => (JsonNode)r.ToJson())]) };

    /// <summary>A JSON number, however the node came to be (read from text, or made in code as a whole number); null for anything else.</summary>
    internal static double? Num(JsonNode? node) => node is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number && double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

    internal static string Number(double n) => n.ToString("0.###", CultureInfo.InvariantCulture);
    internal static string Number(decimal n) => n.ToString("0.####", CultureInfo.InvariantCulture);
}
