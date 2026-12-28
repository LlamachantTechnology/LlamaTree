using System.Text.Json;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering.Evaluation;

/// <summary>A program and its arguments, started directly (no shell), with how long it may take.</summary>
internal sealed record ScenarioCommand(string Executable, IReadOnlyList<string> Arguments, int TimeoutSeconds);

/// <summary>One piece of the work, and the files it may change: a path, or a folder ending in "/".</summary>
internal sealed record ScenarioTask(string Id, string Title, IReadOnlyList<string> Scope);

/// <summary>A file as an attempt leaves it: its whole content, or null when the attempt deletes it.</summary>
internal sealed record FileChange(string Path, string? Content);

/// <summary>What one writer did for one task, on a branch of its own from the starting commit.</summary>
internal sealed record AttemptPart(string Task, IReadOnlyList<FileChange> Changes);

/// <summary>
/// A scripted attempt: what a tool might have done, written down so that it can be replayed with no model. Either
/// <see cref="Changes"/> (one commit), or <see cref="Parts"/> (a branch for each task, then all of them merged), or
/// <see cref="Timeout"/>: a marker for an attempt that never finished, which changes nothing and is not waited for.
/// </summary>
/// <param name="ReadyFrom">What the scripted tool goes by when it says ready: the project's check on the result it would hand over (<see cref="Result"/>), or on each part alone, never on them together (<see cref="EachPart"/>).</param>
internal sealed record ScriptedAttempt(string Id, string Arm, string About, bool Timeout, IReadOnlyList<FileChange> Changes, IReadOnlyList<AttemptPart> Parts, string ReadyFrom,
    double? ElapsedSeconds, int? HumanInterventions, decimal? Spend, string? SpendUnit, string? Excluded)
{
    public const string Result = "result", EachPart = "eachPart";
}

/// <summary>
/// A scenario as everyone may read it, the tool under test included: where it starts, what is asked, what must hold
/// afterwards, what may be used, and the rules it is graded by. It holds none of the grading data: the evaluator
/// and the values it expects are in a file of their own (<see cref="ScenarioGrading"/>), kept where a writer's
/// folder never is, and <see cref="Parse"/> refuses a manifest that carries them.
/// </summary>
internal sealed record ScenarioManifest
{
    public const int Format = 1;
    public const string Localized = "localized", Independent = "independent", Interacting = "interacting";
    public static readonly IReadOnlyList<string> Kinds = [Localized, Independent, Interacting];

    public string Id { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>The starting revision of a fixture: the files of its first commit, by path.</summary>
    public IReadOnlyDictionary<string, string> StartFiles { get; init; } = new Dictionary<string, string>();
    /// <summary>The git tree those files make, the same on every machine; null when the manifest doesn't say.</summary>
    public string? StartTree { get; init; }
    public string Issue { get; init; } = "";
    public IReadOnlyList<string> RequiredBehaviour { get; init; } = [];
    public IReadOnlyList<string> AllowedTools { get; init; } = [];
    public IReadOnlyList<ScenarioTask> Tasks { get; init; } = [];
    /// <summary>The project's own check, as a writer can run it.</summary>
    public ScenarioCommand Check { get; init; } = new("", [], 0);
    public IReadOnlyList<string> GradingRules { get; init; } = [];
    public IReadOnlyList<ScriptedAttempt> Attempts { get; init; } = [];

    /// <summary>Whether <paramref name="path"/> is within what some task may change.</summary>
    public bool InScope(string path) => Tasks.SelectMany(t => t.Scope).Any(s => s.EndsWith('/') ? path.StartsWith(s, StringComparison.Ordinal) : path == s);

    /// <summary>The manifest, and everything wrong with it. With anything wrong it isn't to be run.</summary>
    public static (ScenarioManifest Manifest, IReadOnlyList<string> Problems) Parse(string text)
    {
        var problems = new List<string>();
        if (Json.Object(text, problems) is not { } root) return (new(), problems);
        if (Json.Whole(root["format"]) != Format) problems.Add($"Its format is {root["format"]?.ToJsonString() ?? "missing"}, and this reads format {Format}.");
        // Grading data in a manifest would be handed to every writer with the issue.
        foreach (var name in Json.Names(root).Where(n => ScenarioGrading.PrivateNames.Contains(n)).Distinct())
            problems.Add($"It holds \"{name}\", which is grading data: that belongs in the private grading file, never in the manifest.");

        var start = root["start"]?["fixture"] as JsonObject;
        var check = root["check"] as JsonObject;
        var manifest = new ScenarioManifest
        {
            Id = Json.Text(root["id"]) ?? "", Kind = Json.Text(root["kind"]) ?? "", Title = Json.Text(root["title"]) ?? "",
            StartFiles = (start?["files"] as JsonObject ?? []).ToDictionary(f => f.Key, f => Json.Text(f.Value) ?? ""), StartTree = Json.Text(start?["tree"]),
            Issue = Json.Text(root["issue"]) ?? "", RequiredBehaviour = Json.Texts(root["requiredBehaviour"]), AllowedTools = Json.Texts(root["allowedTools"]),
            Tasks = [.. (root["tasks"] as JsonArray ?? []).OfType<JsonObject>().Select(t => new ScenarioTask(Json.Text(t["id"]) ?? "", Json.Text(t["title"]) ?? "", Json.Texts(t["scope"])))],
            Check = Json.Command(check),
            GradingRules = Json.Texts(root["grading"]?["rules"]),
            Attempts = [.. (root["attempts"] as JsonArray ?? []).OfType<JsonObject>().Select(a => new ScriptedAttempt(
                Json.Text(a["id"]) ?? "", Json.Text(a["arm"]) ?? "", Json.Text(a["about"]) ?? "", a["timeout"] is JsonValue t && t.GetValueKind() == JsonValueKind.True,
                Json.Changes(a["changes"]), [.. (a["parts"] as JsonArray ?? []).OfType<JsonObject>().Select(p => new AttemptPart(Json.Text(p["task"]) ?? "", Json.Changes(p["changes"])))],
                Json.Text(a["readyFrom"]) ?? ScriptedAttempt.Result, Json.Number(a["elapsedSeconds"]), Json.Whole(a["humanInterventions"]), (decimal?)Json.Number(a["spend"]), Json.Text(a["spendUnit"]), Json.Text(a["excluded"])))],
        };

        void Need(bool there, string what) { if (!there) problems.Add(what); }
        Need(manifest.Id.Length > 0 && manifest.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'), "It needs an id of letters, digits and hyphens.");
        Need(Kinds.Contains(manifest.Kind), $"Its kind is \"{manifest.Kind}\", which isn't one of {string.Join(", ", Kinds)}.");
        Need(manifest.StartFiles.Count > 0, "It doesn't say how its starting revision is built (start.fixture.files).");
        Need(manifest.Issue.Trim().Length > 0, "It has no issue.");
        Need(manifest.RequiredBehaviour.Count > 0, "It doesn't say what behaviour is required.");
        Need(manifest.AllowedTools.Count > 0, "It doesn't say which tools are allowed.");
        Need(manifest.GradingRules.Count > 0, "It doesn't give the rules it is graded by.");
        Need(manifest.Tasks.Count > 0 && manifest.Tasks.All(t => t.Id.Length > 0 && t.Scope.Count > 0), "It needs at least one task, each with an id and a scope.");
        Need(manifest.Tasks.Select(t => t.Id).Distinct().Count() == manifest.Tasks.Count, "Two of its tasks have the same id.");
        Need(manifest.Check.Executable.Length > 0, "It has no check of the project's own.");
        Need(manifest.Attempts.Select(a => a.Id).Distinct().Count() == manifest.Attempts.Count, "Two of its attempts have the same id.");
        foreach (var path in manifest.StartFiles.Keys.Concat(manifest.Attempts.SelectMany(a => a.Changes.Concat(a.Parts.SelectMany(p => p.Changes))).Select(c => c.Path)).Distinct().Where(p => !Json.Inside(p)))
            problems.Add($"The path \"{path}\" isn't a plain path inside the repository.");
        foreach (var a in manifest.Attempts)
        {
            Need(a.Id.Length > 0 && a.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'), $"The attempt \"{a.Id}\" needs an id of letters, digits and hyphens.");
            Need(EvaluationArm.All.Contains(a.Arm), $"The attempt \"{a.Id}\" has the arm \"{a.Arm}\", which isn't one of {string.Join(", ", EvaluationArm.All)}.");
            Need(a.ReadyFrom is ScriptedAttempt.Result or ScriptedAttempt.EachPart, $"The attempt \"{a.Id}\" goes by \"{a.ReadyFrom}\", which isn't {ScriptedAttempt.Result} or {ScriptedAttempt.EachPart}.");
            Need(!a.Timeout || (a.Changes.Count == 0 && a.Parts.Count == 0), $"The attempt \"{a.Id}\" never finishes and yet changes files.");
            Need(a.Changes.Count == 0 || a.Parts.Count == 0, $"The attempt \"{a.Id}\" has both changes and parts: it is one or the other.");
            Need(a.ReadyFrom != ScriptedAttempt.EachPart || a.Parts.Count > 0, $"The attempt \"{a.Id}\" goes by each part and has none.");
            Need(a.Parts.All(p => manifest.Tasks.Any(t => t.Id == p.Task)) && a.Parts.Select(p => p.Task).Distinct().Count() == a.Parts.Count, $"Each part of the attempt \"{a.Id}\" is for a task of the scenario, and no two for the same.");
        }
        return (manifest, problems);
    }
}

/// <summary>
/// A scenario's private grading data: the evaluator's files, how it is run, the values it expects, and what each
/// scripted attempt is expected to be graded as. It is a file of its own, read by whoever grades and by nobody
/// else: the builder of a fixture puts the evaluator in a folder beside the repository, never in it.
/// </summary>
internal sealed record ScenarioGrading
{
    /// <summary>The names that only a grading file holds. A manifest with any of them is refused.</summary>
    public static readonly IReadOnlyList<string> PrivateNames = ["evaluator", "expected", "expectedOutcomes", "grader"];

    public string Scenario { get; init; } = "";
    /// <summary>The evaluator's files, by name.</summary>
    public IReadOnlyDictionary<string, string> Evaluator { get; init; } = new Dictionary<string, string>();
    /// <summary>How the evaluator is run. In an argument, "{grader}" is the folder its files are kept in and "{candidate}" the checkout it is to judge. It accepts by ending with 0.</summary>
    public ScenarioCommand Grader { get; init; } = new("", [], 0);
    /// <summary>The values the evaluator holds the candidate to, by name: given to it as properties ("-p:Name=value").</summary>
    public IReadOnlyDictionary<string, string> Expected { get; init; } = new Dictionary<string, string>();
    /// <summary>What each scripted attempt should be graded as, by its id: the fixture's check on itself.</summary>
    public IReadOnlyDictionary<string, string> ExpectedOutcomes { get; init; } = new Dictionary<string, string>();

    public static (ScenarioGrading Grading, IReadOnlyList<string> Problems) Parse(string text)
    {
        var problems = new List<string>();
        if (Json.Object(text, problems) is not { } root) return (new(), problems);
        if (Json.Whole(root["format"]) != ScenarioManifest.Format) problems.Add($"Its format is {root["format"]?.ToJsonString() ?? "missing"}, and this reads format {ScenarioManifest.Format}.");
        static Dictionary<string, string> Map(JsonNode? n) => (n as JsonObject ?? []).ToDictionary(f => f.Key, f => Json.Text(f.Value) ?? "");
        var grading = new ScenarioGrading
        {
            Scenario = Json.Text(root["scenario"]) ?? "", Evaluator = Map(root["evaluator"]), Grader = Json.Command(root["grader"] as JsonObject),
            Expected = Map(root["expected"]), ExpectedOutcomes = Map(root["expectedOutcomes"]),
        };
        if (grading.Scenario.Length == 0) problems.Add("It doesn't say which scenario it grades.");
        if (grading.Evaluator.Count == 0 || grading.Grader.Executable.Length == 0) problems.Add("It needs an evaluator and the command that runs it.");
        foreach (var name in grading.Evaluator.Keys.Where(n => !Json.Inside(n))) problems.Add($"The evaluator's file \"{name}\" isn't a plain path.");
        foreach (var (attempt, outcome) in grading.ExpectedOutcomes.Where(o => !GradedOutcome.All.Contains(o.Value))) problems.Add($"It expects \"{outcome}\" of the attempt \"{attempt}\", which isn't one of {string.Join(", ", GradedOutcome.All)}.");
        return (grading, problems);
    }
}

/// <summary>Reading the two files' JSON: a value of another type than expected reads as absent, and what must be there is asked for afterwards.</summary>
file static class Json
{
    public static JsonObject? Object(string text, List<string> problems)
    {
        try
        {
            if (JsonNode.Parse(text) is JsonObject root) return root;
            problems.Add("It isn't a JSON object.");
        }
        catch (JsonException ex) { problems.Add($"It isn't JSON ({ex.Message})."); }
        return null;
    }

    public static string? Text(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
    public static double? Number(JsonNode? n) => EvaluationRow.Num(n);
    public static int? Whole(JsonNode? n) => Number(n) is { } d && d == Math.Truncate(d) && Math.Abs(d) < int.MaxValue ? (int)d : null;
    public static IReadOnlyList<string> Texts(JsonNode? n) => [.. (n as JsonArray ?? []).Select(Text).OfType<string>()];
    public static IReadOnlyList<FileChange> Changes(JsonNode? n) => [.. (n as JsonArray ?? []).OfType<JsonObject>().Select(c => new FileChange(Text(c["path"]) ?? "", Text(c["content"])))];
    public static ScenarioCommand Command(JsonObject? c) => new(Text(c?["executable"]) ?? "", Texts(c?["arguments"]), Whole(c?["timeoutSeconds"]) ?? 300);

    /// <summary>Every property name in the document, at any depth.</summary>
    public static IEnumerable<string> Names(JsonNode? n) => n switch
    {
        JsonObject o => o.SelectMany(p => Names(p.Value).Prepend(p.Key)),
        JsonArray a => a.SelectMany(Names),
        _ => [],
    };

    /// <summary>A relative path with forward slashes that stays inside its folder and out of git's own.</summary>
    public static bool Inside(string path) => path.Length > 0 && !path.Contains('\\') && !path.Contains(':') && !path.StartsWith('/')
        && path.Split('/').All(p => p.Length > 0 && p != "." && p != ".." && !p.Equals(".git", StringComparison.OrdinalIgnoreCase));
}
