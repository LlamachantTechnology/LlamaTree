using System.Runtime.CompilerServices;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Evaluation;

namespace LlamaTree.Tests;

/// <summary>The evaluation files of the repository (tests/evaluation), read where they lie: nothing is copied beside the tests.</summary>
internal static class EvaluationFiles
{
    public static readonly IReadOnlyList<string> Scenarios = [ScenarioManifest.Localized, ScenarioManifest.Independent, ScenarioManifest.Interacting];

    public static string Folder([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "evaluation"));
    public static string ManifestPath(string id) => Path.Combine(Folder(), "scenarios", id + ".json");
    /// <summary>The private grading file: in a folder of its own, which no scenario's repository is built from.</summary>
    public static string GradingPath(string id) => Path.Combine(Folder(), "private", id + ".grading.json");

    public static (ScenarioManifest Manifest, ScenarioGrading Grading) Load(string id)
    {
        var (manifest, wrong) = ScenarioManifest.Parse(File.ReadAllText(ManifestPath(id)));
        var (grading, alsoWrong) = ScenarioGrading.Parse(File.ReadAllText(GradingPath(id)));
        if (wrong.Concat(alsoWrong).ToList() is { Count: > 0 } problems) throw new InvalidOperationException($"The scenario {id} can't be run: {string.Join(" ", problems)}");
        return (manifest, grading);
    }
}

/// <summary>What one scripted attempt came to: its row, and what the row was made from.</summary>
/// <param name="CheckExit">How the project's check ended on what the attempt hands over; null for an attempt that never finished.</param>
/// <param name="PartExits">How the project's check ended on each part alone, by its task.</param>
/// <param name="GraderSaid">What the evaluator printed.</param>
/// <param name="Tree">The git tree that was checked and graded.</param>
internal sealed record AttemptResult(EvaluationRow Row, int? CheckExit, int? GraderExit, IReadOnlyDictionary<string, int> PartExits, string GraderSaid, string? Tree, IReadOnlyList<string> OutsideScope);

/// <summary>
/// A scenario built for a fixture run: a disposable git repository with the starting revision, and beside it,
/// never in it, the folder the evaluator is kept in. A writer's worktree is a checkout of the repository, so it
/// holds no file of the evaluator and no value it expects. Both folders are deleted on dispose.
/// </summary>
internal sealed class BuiltScenario : IDisposable
{
    private readonly TempFolder home = new();
    private readonly Dictionary<string, string> git;
    public ScenarioManifest Manifest { get; }
    public ScenarioGrading Grading { get; }
    /// <summary>The repository a writer would work in.</summary>
    public string Repository { get; }
    /// <summary>Where the evaluator is kept: a sibling of the repository.</summary>
    public string Kept { get; }
    public string StartCommit { get; }
    public string StartTree { get; }

    public BuiltScenario(ScenarioManifest manifest, ScenarioGrading grading)
    {
        (Manifest, Grading, Repository, Kept) = (manifest, grading, home.File("candidate"), home.File("kept"));
        Directory.CreateDirectory(Repository);
        Directory.CreateDirectory(Kept);
        // The same commit on every machine and every day: one author, one date, and nothing taken from the person's own git settings that changes content.
        git = new()
        {
            ["GIT_AUTHOR_NAME"] = "Fixture", ["GIT_AUTHOR_EMAIL"] = "fixture@example.invalid", ["GIT_COMMITTER_NAME"] = "Fixture", ["GIT_COMMITTER_EMAIL"] = "fixture@example.invalid",
            ["GIT_AUTHOR_DATE"] = "2026-01-01T00:00:00Z", ["GIT_COMMITTER_DATE"] = "2026-01-01T00:00:00Z",
        };
        Git("init", "-q", "-b", "main");
        foreach (var (path, content) in manifest.StartFiles) Write(Repository, path, content);
        Git("add", "-A");
        Git("commit", "-q", "-m", "The starting revision of " + manifest.Id);
        (StartCommit, StartTree) = (Git("rev-parse", "HEAD").Trim(), Git("rev-parse", "HEAD^{tree}").Trim());
        foreach (var (name, content) in grading.Evaluator) Write(Kept, name, content);
    }

    public string Git(params string[] args)
    {
        string[] all = ["-c", "commit.gpgSign=false", "-c", "core.autocrlf=false", "-c", "core.hooksPath=" + home.File("no-hooks"), "-c", "merge.ff=false", .. args];
        var ran = KeptProcess.RunAsync("git", all, Repository, git, 120).GetAwaiter().GetResult();
        return ran.ExitCode == 0 ? ran.Output : throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {ran.Output}");
    }

    private static void Write(string folder, string path, string? content)
    {
        var full = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
        if (content == null) { File.Delete(full); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    /// <summary>A branch at the starting revision with <paramref name="changes"/> committed on it, checked out.</summary>
    private void Commit(string branch, IReadOnlyList<FileChange> changes, string message)
    {
        Git("checkout", "-q", "-B", branch, StartCommit);
        foreach (var c in changes) Write(Repository, c.Path, c.Content);
        Git("add", "-A");
        Git("commit", "-q", "--allow-empty", "-m", message);
    }

    private Task<ProcessRan> CheckAsync() => KeptProcess.RunAsync(Manifest.Check.Executable, Manifest.Check.Arguments, Repository, null, Manifest.Check.TimeoutSeconds);

    /// <summary>
    /// Replays one scripted attempt and writes its row: the attempt's files are committed on a branch of its own
    /// (a branch for each part, then merged, when it has parts), the project's check is run there, the scripted
    /// tool's word is taken from it, and then the kept evaluator is run on the same commit. An attempt marked as
    /// never finishing changes and runs nothing, and nothing is waited for. The row is always simulated.
    /// </summary>
    public async Task<AttemptResult> RunAsync(ScriptedAttempt attempt)
    {
        EvaluationRow Row(string? ready, string? graded, IEnumerable<string> notes) => new(Manifest.Id, attempt.Arm, EvaluationKind.Simulated, ready, graded, "scripted fixture", attempt.Id,
            attempt.ElapsedSeconds, attempt.HumanInterventions, attempt.Spend, attempt.SpendUnit, attempt.Excluded, string.Join(" ", notes.Prepend(attempt.About)), "tests/evaluation/scenarios/" + Manifest.Id + ".json");
        if (attempt.Timeout) return new(Row(ReadyDecision.TimedOut, GradedOutcome.Timeout, []), null, null, new Dictionary<string, int>(), "", null, []);

        var (branch, parts, notes) = ("attempt/" + attempt.Id, new Dictionary<string, int>(), new List<string>());
        if (attempt.Parts.Count == 0) Commit(branch, attempt.Changes, attempt.Id);
        else
        {
            foreach (var part in attempt.Parts)
            {
                Commit($"part/{attempt.Id}/{part.Task}", part.Changes, $"{attempt.Id}: {part.Task}");
                parts[part.Task] = (await Ran(CheckAsync(), "The project's check")).ExitCode;
            }
            Git("checkout", "-q", "-B", branch, StartCommit);
            foreach (var part in attempt.Parts) Git("merge", "-q", "--no-edit", "-m", $"{attempt.Id}: with {part.Task}", $"part/{attempt.Id}/{part.Task}");
        }
        var check = await Ran(CheckAsync(), "The project's check");
        if (Git("status", "--porcelain").Trim() is { Length: > 0 } left) throw new InvalidOperationException($"The project's check left files behind in {Manifest.Id}/{attempt.Id}: {left}");
        var tree = Git("rev-parse", "HEAD^{tree}").Trim();

        // What the scripted tool says, settled before the evaluator is run.
        var ready = (attempt.ReadyFrom == ScriptedAttempt.EachPart ? parts.Values.All(e => e == 0) : check.ExitCode == 0) ? ReadyDecision.Ready : ReadyDecision.NotReady;
        if (parts.Count > 1 && parts.Values.All(e => e == 0) && check.ExitCode != 0) notes.Add("Each part passed the project's check alone, and together they fail it.");
        List<string> outside = [.. Git("diff", "--name-only", StartCommit, "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(p => !Manifest.InScope(p))];
        if (outside.Count > 0) notes.Add($"Changed outside every task's scope: {string.Join(", ", outside)}.");

        string Placed(string argument) => argument.Replace("{grader}", Kept).Replace("{candidate}", Repository);
        var grader = await Ran(KeptProcess.RunAsync(Grading.Grader.Executable, [.. Grading.Grader.Arguments.Select(Placed), .. Grading.Expected.Select(v => $"-p:{v.Key}={v.Value}")], Kept, null, Grading.Grader.TimeoutSeconds), "The evaluator");
        return new(Row(ready, grader.ExitCode == 0 ? GradedOutcome.Accepted : GradedOutcome.Rejected, notes), check.ExitCode, grader.ExitCode, parts, grader.Output, tree, outside);
    }

    /// <summary>A check or an evaluator that couldn't be started, or didn't end, says nothing of the attempt: the fixture is broken, and says so.</summary>
    private async Task<ProcessRan> Ran(Task<ProcessRan> running, string what)
    {
        var ran = await running;
        return ran.Missing || ran.TimedOut ? throw new InvalidOperationException($"{what} of {Manifest.Id} {(ran.Missing ? "couldn't be started" : "didn't end in its time")}: {ran.Output}") : ran;
    }

    public void Dispose()
    {
        try { FileSystemFixtures.DeleteTree(home.Path); }   // also clears the read-only flag on git objects
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        home.Dispose();
    }
}

/// <summary>
/// Each scenario's scripted attempts, replayed once for the whole test run however many tests look at them: every
/// replay starts the .NET SDK several times.
/// </summary>
internal static class EvaluationRuns
{
    private static readonly Dictionary<string, Task<IReadOnlyList<AttemptResult>>> Ran = [];

    public static Task<IReadOnlyList<AttemptResult>> Of(string id)
    {
        lock (Ran) return Ran.TryGetValue(id, out var running) ? running : Ran[id] = Task.Run(() => RunAsync(id));
    }

    private static async Task<IReadOnlyList<AttemptResult>> RunAsync(string id)
    {
        var (manifest, grading) = EvaluationFiles.Load(id);
        using var built = new BuiltScenario(manifest, grading);
        var results = new List<AttemptResult>();
        foreach (var attempt in manifest.Attempts) results.Add(await built.RunAsync(attempt));
        return results;
    }
}
