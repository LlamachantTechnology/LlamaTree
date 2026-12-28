using System.Text.Json;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// What kind of repository a run would work in, told from the files at its top, and the checks LlamaTree would
/// suggest for it; and for any checks, before a run is started with them, exactly what would be run, where and with
/// what access, and everything that would stand in the way of a result, each with the one thing to do about it.
/// Nothing here runs a command or changes a file: it reads names of files, and one package.json.
/// </summary>
/// <remarks>
/// The kinds are the ones whose test runners LlamaTree already reads (<see cref="CheckStep.Recognised"/>): .NET,
/// Node, Python and Rust. The suggestion to have tests known by name is <see cref="EngineeringBoard.Suggest"/>'s,
/// used here as it is; which files are source code is <see cref="ProbeChoice"/>'s to say.
/// </remarks>
internal static class RepositoryProfiles
{
    /// <summary>The actions a block names, by the id the window and the lead's tool know them by, and as a person reads them.</summary>
    public const string GenerateReport = "generate-report", SplitBuildAndTest = "split-build-test", InspectMissingCase = "inspect-missing-case", ReviewBranchResult = "review-current-branch-result",
        CheckAgainstBranch = "check-against-branch", SayWhatItIs = "say-what-it-is", ClearSettings = "clear-settings", CorrectCommand = "correct-command", InstallTool = "install-tool", Decide = "decide", ReadEvaluator = "read-evaluator-output", NoEvaluatorOutput = "no-evaluator-output";

    /// <summary>The most folders looked into below the top for a project file: a repository's own layout, not its dependencies.</summary>
    private const int MaxFolders = 400;

    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules", "bin", "obj", "target", "dist", "build", ".venv", "venv", "__pycache__", ".tox", "packages" };

    /// <summary>Files named <paramref name="endings"/> at the top of <paramref name="folder"/> or up to two folders down, from the top with forward slashes; never inside a folder of dependencies or build output.</summary>
    private static List<string> Find(string folder, params string[] endings)
    {
        var found = new List<string>();
        var (queue, seen) = (new Queue<(string Path, int Depth)>([(folder, 0)]), 0);
        while (queue.Count > 0 && seen++ < MaxFolders)
        {
            var (at, depth) = queue.Dequeue();
            try
            {
                found.AddRange(Directory.EnumerateFiles(at).Where(f => endings.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')));
                if (depth < 2) foreach (var sub in Directory.EnumerateDirectories(at).Where(d => !Skipped.Contains(Path.GetFileName(d))).Order(StringComparer.Ordinal)) queue.Enqueue((sub, depth + 1));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a folder that can't be read holds nothing to go by */ }
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    private static JsonObject Row(string line, string kind, string why)
    {
        var row = new JsonObject { ["line"] = line, ["kind"] = kind, ["counted"] = "", ["value"] = "", ["why"] = why };
        // Tests known by name where LlamaTree knows the arguments that write a report: taken as the suggestion gives them.
        if (kind == "tests" && EngineeringBoard.Suggest(EngineeringBoard.Step(line, 600)) is { } suggest)
            (row["line"], row["counted"], row["value"]) = (suggest["line"]!.GetValue<string>(), suggest["report"]!.GetValue<string>(), suggest["path"]!.GetValue<string>());
        return row;
    }

    /// <summary>
    /// The kinds of repository <paramref name="folder"/> looks to be, each with what it was told by and the checks
    /// suggested for it, as rows the start dialog can take as they are. A suggestion only: nothing is set unless the
    /// person takes it, and they can change every row. An empty list when nothing is recognised, with that said.
    /// </summary>
    public static JsonObject Detect(string folder)
    {
        var kinds = new JsonArray();
        void Kind(string id, string name, IEnumerable<string> because, IEnumerable<JsonObject> checks, params string[] notes) => kinds.Add(new JsonObject
        {
            ["id"] = id, ["name"] = name, ["because"] = new JsonArray([.. because.Take(5).Select(b => (JsonNode)b)]), ["checks"] = new JsonArray([.. checks]), ["notes"] = new JsonArray([.. notes.Select(n => (JsonNode)n)]),
        });
        bool Top(string name) => File.Exists(Path.Combine(folder, name));

        if (Find(folder, ".sln", ".slnx", ".csproj", ".fsproj", ".vbproj") is { Count: > 0 } dotnet)
        {
            // One solution at the top is what "dotnet build" finds by itself; otherwise the command has to name what to build.
            var solutions = dotnet.Where(f => !f.Contains('/') && (f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))).ToList();
            var topProjects = dotnet.Where(f => !f.Contains('/') && !solutions.Contains(f)).ToList();
            var named = solutions.Count == 1 || (solutions.Count == 0 && topProjects.Count == 1) ? "" : " " + Quote(solutions.FirstOrDefault() ?? dotnet[0]);
            Kind("dotnet", ".NET", dotnet,
                [Row("dotnet build" + named, "command", "Builds first, as a step of its own: a build that fails is then told apart from a test that fails."), Row("dotnet test" + named + " --no-build", "tests", "Runs the tests against exactly what the step before built, and writes a TRX report so each test is known by name.")],
                named.Length > 0 ? $"There is more than one solution or project to choose from: the commands name {named.Trim()}, which you can change." : "The copy the checks run in has no bin or obj folders: the build step makes them there.");
        }
        if (Top("package.json"))
        {
            var script = TestScript(Path.Combine(folder, "package.json"));
            var manager = Top("pnpm-lock.yaml") ? "pnpm" : Top("yarn.lock") ? "yarn" : "npm";
            var install = manager switch { "pnpm" => "pnpm install --frozen-lockfile", "yarn" => "yarn install --frozen-lockfile", _ => Top("package-lock.json") ? "npm ci" : "npm install" };
            var own = script != null && script.Split(' ', StringSplitOptions.RemoveEmptyEntries) is ["node", ..] words && words.Contains("--test");
            var rows = new List<JsonObject>();
            if (HasDependencies(Path.Combine(folder, "package.json"))) rows.Add(Row(install, "command", "The copy the checks run in has no node_modules folder: this installs what package.json asks for, from the network."));
            rows.Add(own ? Row(script!, "tests", "The test script of package.json, run directly: Node's own runner says how many tests passed.")
                : Row(script == null ? "node --test" : manager + " test", script == null ? "tests" : "", script == null ? "package.json has no test script: this is Node's own runner, which finds files named as tests." : "The test script of package.json. LlamaTree can't read from it which tests ran: say how they are known, or that it is a plain command."));
            Kind("node", "Node", ["package.json", .. new[] { "package-lock.json", "pnpm-lock.yaml", "yarn.lock" }.Where(Top)], rows,
                script == null ? "package.json has no test script." : $"package.json's test script is: {EngineeringBoard.Clip(script, 200)}");
        }
        var python = new[] { "pyproject.toml", "setup.py", "setup.cfg", "pytest.ini", "tox.ini", "requirements.txt" }.Where(Top).ToList();
        if (python.Count > 0)
            Kind("python", "Python", python, [Row("python -m pytest", "tests", "Runs pytest and writes a JUnit report so each test is known by name.")],
                "The copy the checks run in has no virtual environment of its own: the command uses the Python that is on the path, with what is installed for it.");
        if (Top("Cargo.toml"))
            Kind("rust", "Rust", ["Cargo.toml"], [Row("cargo test", "tests", "Runs the tests; cargo says how many passed, and not which.")], "The copy the checks run in has no target folder: cargo builds there.");

        return new JsonObject
        {
            ["kinds"] = kinds,
            ["text"] = kinds.Count == 0 ? "LlamaTree doesn't recognise what kind of repository this is from the files at its top (it knows .NET, Node, Python and Rust), so it suggests no checks: give the commands yourself."
                : $"This looks like {string.Join(" and ", kinds.Select(k => "a " + k!["name"]!.GetValue<string>()))} repository, going by {string.Join(", ", kinds.SelectMany(k => k!["because"]!.AsArray()).Select(b => b!.GetValue<string>()).Take(6))}. The checks below are suggestions: nothing is set unless you take them.",
            ["access"] = CheckAccess.Text,
        };
    }

    private static string Quote(string part) => part.Any(char.IsWhiteSpace) ? $"\"{part}\"" : part;

    /// <summary>The "test" script of a package.json, unless it is npm's placeholder; null when there is none or the file can't be read.</summary>
    private static string? TestScript(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("scripts", out var scripts) && scripts.ValueKind == JsonValueKind.Object
                && scripts.TryGetProperty("test", out var test) && test.ValueKind == JsonValueKind.String && test.GetString()!.Trim() is { Length: > 0 } script && !script.Contains("no test specified", StringComparison.OrdinalIgnoreCase)
                // One command, as a check is: a script that chains several is left to npm to run.
                && !script.Any(c => c is '&' or '|' or ';' or '>' or '<' or '"' or '\'' or '$') ? script : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static bool HasDependencies(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return new[] { "dependencies", "devDependencies" }.Any(n => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(n, out var d) && d.ValueKind == JsonValueKind.Object && d.EnumerateObject().Any());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    private static JsonObject Block(string reason, bool stops, string id, string label, Action<JsonObject>? more = null)
    {
        var action = new JsonObject { ["id"] = id, ["label"] = label };
        more?.Invoke(action);
        return new JsonObject { ["reason"] = reason, ["stops"] = stops, ["action"] = action };
    }

    /// <summary>
    /// For <c>dotnet test</c> that builds as it goes: the same work as two commands, the build and then the tests of
    /// exactly that build. The person's own arguments stay with the command they belong to (what to build and how, with
    /// both; what the tests are told, with the tests). Null for any other command, and for one that doesn't build.
    /// </summary>
    public static (string Build, string Test)? Split(CheckStep step)
    {
        if (!Path.GetFileNameWithoutExtension(step.Executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase) || step.Arguments.Count == 0 || !step.Arguments[0].Equals("test", StringComparison.OrdinalIgnoreCase)) return null;
        var end = step.Arguments.IndexOf("--") is >= 0 and var dashes ? dashes : step.Arguments.Count;
        var own = step.Arguments.Skip(1).Take(end - 1).ToList();
        if (own.Any(a => a.Equals("--no-build", StringComparison.OrdinalIgnoreCase))) return null;
        // What says what to build and how goes to both: the project or solution, and the options the two commands share.
        var shared = new List<string>();
        string[] withValue = ["-c", "--configuration", "-f", "--framework", "-r", "--runtime", "--arch", "-a", "--os", "-v", "--verbosity"];
        for (var i = 0; i < own.Count; i++)
        {
            var a = own[i];
            if (i == 0 && !a.StartsWith('-') && !a.StartsWith('/')) shared.Add(a);
            else if (withValue.Contains(a, StringComparer.OrdinalIgnoreCase) && i + 1 < own.Count) { shared.Add(a); shared.Add(own[++i]); }
            else if (a.StartsWith("-p:", StringComparison.OrdinalIgnoreCase) || a.StartsWith("/p:", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--property:", StringComparison.OrdinalIgnoreCase) || a.Equals("--nologo", StringComparison.OrdinalIgnoreCase)) shared.Add(a);
        }
        return (EngineeringBoard.Line(new CheckStep { Executable = step.Executable, Arguments = ["build", .. shared] }),
            EngineeringBoard.Line(new CheckStep { Executable = step.Executable, Arguments = ["test", .. own.Take(own.Count > 0 && shared.Count > 0 && shared[0] == own[0] ? 1 : 0), "--no-build", .. own.Skip(own.Count > 0 && shared.Count > 0 && shared[0] == own[0] ? 1 : 0), .. step.Arguments.Skip(end)] }));
    }

    /// <summary>
    /// The checks the window is showing, before a run is started with them: for each row what
    /// <see cref="EngineeringBoard.Describe"/> says of it, and with it the command in its parts exactly as it would be
    /// started, where its program is found on this computer, and everything that would stand in the way
    /// (<c>blocks</c>): each with why, whether it stops a result or only limits what can be known, and one action.
    /// The access every command has is the same, and is said once with the repository's kind (<see cref="Detect"/>).
    /// </summary>
    public static JsonArray Preview(JsonElement msg)
    {
        var rows = EngineeringBoard.Describe(msg);
        foreach (var row in rows)
        {
            var one = row!.AsObject();
            var blocks = new JsonArray();
            one["blocks"] = blocks;
            CheckStep? step = null;
            try { step = EngineeringBoard.Step(one["line"]!.GetValue<string>(), 60); } catch (ArgumentException) { /* said below, as the row's error */ }
            if (step != null)
            {
                (one["executable"], one["arguments"]) = (step.Executable, new JsonArray([.. step.Arguments.Select(a => (JsonNode)a)]));
                one["foundAt"] = CheckRunner.Where(step.Executable);
            }
            if (one["error"]?.GetValue<string>() is { } error)
            {
                blocks.Add(one["conflict"]!.GetValue<bool>() ? Block(error, true, ClearSettings, "Clear what doesn't fit")
                    : one["needsPurpose"]!.GetValue<bool>() ? Block(error, true, SayWhatItIs, "Say what it is") : Block(error, true, CorrectCommand, "Correct the command"));
                continue;
            }
            if (one["needsPurpose"]!.GetValue<bool>())
                blocks.Add(Block("This looks like it runs tests, and LlamaTree can't read from it whether any ran. Until you say which it is, the run can't be started with it.", true, SayWhatItIs, "Say what it is"));
            if (step == null) continue;
            if (one["foundAt"] == null)
                blocks.Add(Block($"\"{step.Executable}\" isn't found on the path here. The check couldn't be run, and a result whose checks couldn't be run isn't passed or failed: it is incomplete, and yours to decide on.", true, InstallTool, $"Install {step.Executable}, or correct the command"));
            var tests = one["tests"]?.GetValue<bool>() == true;
            // Known by number only where a report would give names: the suggestion there already is, offered as the action.
            if (tests && one["suggest"] is JsonObject suggest)
                blocks.Add(Block("Its tests would be known by how many ran, not which: a test swapped for another isn't noticed, and where the work changes its own tests a number alone isn't a pass.", false,
                    GenerateReport, suggest["report"]!.GetValue<string>() == TestReports.Trx ? "Generate TRX" : "Generate JUnit report", a => a["suggest"] = suggest.DeepClone()));
            if (Split(step) is { } split)
                blocks.Add(Block("It builds and tests in one command: when the build fails no test runs, and all the go shows is that the command failed. As two checks a build that fails is told apart from a test that fails, and the tests run against exactly what the build step made.", false,
                    SplitBuildAndTest, "Split build and test", a => a["lines"] = new JsonArray(split.Build, split.Test)));
        }
        return rows;
    }

    /// <summary>
    /// Everything that stands between a run's result and its being verified and offered to take, as the run is now:
    /// each with why, and the one thing to do about it. Read off the run and where it is shown; the same for the
    /// window, the lead's tool and the record. Empty while the run is under way with nothing for the person to do,
    /// and for a verified result that is offered.
    /// </summary>
    public static JsonArray Blocks(EngineeringRun run, RunSight? sight = null)
    {
        var blocks = new JsonArray();
        // A run that is held is shown as it was kept, and nothing about it is offered to be decided or taken.
        if (sight?.Held != null) return blocks;
        var decision = ResultDecision.Of(run);
        var result = EngineeringBoard.Result(run);
        // The latest go at the checks on what is the candidate now.
        var candidate = run.CandidateTask()?.OutputCommit;
        if (candidate != null && run.Evidence.LastOrDefault(e => e.CandidateCommit == candidate && e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) != true) is { } latest && latest.Outcome != CheckOutcome.Passed && result == null)
        {
            if (latest.Missing is { Count: > 0 } gone)
                blocks.Add(Block(latest.Note ?? "The checks ended well without tests that ran on the commit the run started from.", true, InspectMissingCase, "Inspect missing case", a =>
                    (a["evidence"], a["output"], a["tests"]) = (latest.EvidenceId, latest.LogRef, new JsonArray([.. gone.Select(t => (JsonNode)t)]))));
            else if (EngineeringBoard.NeedsPerson(run))
                blocks.Add(Block(latest.Note ?? "The checks didn't pass.", true, Decide, "Have it mended, or accept it as it is", a => (a["evidence"], a["output"]) = (latest.EvidenceId, latest.LogRef)));
        }
        if (result == null) return blocks;
        foreach (var r in decision.Review)
        {
            if (r.State == ReviewFact.Findings) blocks.Add(Block("A reviewer found something in the result, and it wasn't mended or accepted: the result isn't verified.", true, Decide, "Have it mended, or accept it as it is", a => a["task"] = r.TaskId));
            if (r.State == ReviewFact.GuardMissing) blocks.Add(Block("A review found nothing, by a session started without the guard its role requires: it isn't counted as clean, so the result isn't verified.", true, Decide, "Accept it as it is, with your reason", a => a["task"] = r.TaskId));
        }
        if (run.Acceptance.Count > 0 && decision.Behaviour != OriginState.Shown && decision.Behaviour != OriginState.NotApplicable)
        {
            // What there is to read is what the evaluator printed for the version and the commit this is about, and
            // nothing else: never an earlier version's, or what it printed on another commit of the run. Where that
            // has no log (the version isn't applied there yet, or wasn't run), no action is offered, and that is said.
            var reason = $"The examples you gave for this run don't show that the result does what was asked ({decision.BehaviourText}){(decision.BehaviourWhy != null ? ": " + decision.BehaviourWhy : ".")}";
            if (EngineeringBehaviour.About(run) is { LogRef: { } log } about)
                blocks.Add(Block(reason, true, ReadEvaluator, "Read what the evaluator printed", a => (a["output"], a["version"], a["commit"], a["on"]) = (log, about.Version, about.Commit, about.Role)));
            else
                blocks.Add(Block(reason, true, NoEvaluatorOutput, $"Nothing the evaluator printed for version {run.Acceptance[^1].Version} of the examples is kept to read", a => a["version"] = run.Acceptance[^1].Version));
        }
        // A result whose tests are known by number only is still a result: said, with what would make the next run's known by name.
        if (run.Evidence.LastOrDefault(e => e.CandidateCommit == result.Value.Commit && e.CountOnly == true) is { } counted
            && run.Checks.SelectMany(c => c.Steps).Where(s => s.Tests && s.Report == null && s.NamePattern == null).Select(EngineeringBoard.Suggest).FirstOrDefault(s => s != null) is { } suggest)
            blocks.Add(Block("The result's tests are known by how many ran, not which. A run's checks are fixed when it starts: for the next run, have the command write a report.", false,
                GenerateReport, suggest["report"]!.GetValue<string>() == TestReports.Trx ? "Generate TRX" : "Generate JUnit report", a => (a["suggest"], a["evidence"]) = (suggest.DeepClone(), counted.EvidenceId)));

        if (!RunStatus.Over(EngineeringScheduler.Status(run)) || EngineeringBoard.Offer(run, sight) is not { } offer) return blocks;
        var last = offer.Latest;
        if (last is { Missing.Count: > 0 })
            blocks.Add(Block(last.Note ?? "What would land ran without tests that ran before.", true, InspectMissingCase, "Inspect missing case", a =>
                (a["landing"], a["output"], a["tests"]) = (last.Id, run.Evidence.LastOrDefault(e => e.AttemptId == "landing:" + last.Id)?.LogRef, new JsonArray([.. last.Missing.Select(t => (JsonNode)t)]))));
        else if (offer.Withheld != null)
            blocks.Add(Block(offer.Withheld, true, CheckAgainstBranch, "Check it against my branch as it is now"));
        // What would land is the result combined with a branch that moved: checked, and read by nobody as a whole until this is asked for.
        if (EngineeringBoard.ReviewCombined(run, sight) is { } review && last is { Reviewed: not true } && offer.Withheld == null)
            blocks.Add(Block(review["can"]!.GetValue<bool>()
                    ? "What would land is the result combined with your branch as it has become. It was checked; nobody has read the two together, so it is checked and not verified. You can take it as it is, called what it is."
                    : "What would land is the result combined with your branch as it has become, and it can't be given to a reviewer now: " + review["whyNot"]?.GetValue<string>(),
                false, ReviewBranchResult, "Review current branch result", a => (a["landing"], a["can"]) = (review["landing"]!.GetValue<string>(), review["can"]!.GetValue<bool>())));
        return blocks;
    }

    /// <summary>The blocks as lines for the record's text and the lead: why, then what to do.</summary>
    public static IEnumerable<string> Lines(JsonArray? blocks) =>
        (blocks ?? []).Select(b => $"{b!["reason"]!.GetValue<string>().TrimEnd()} {(b["stops"]!.GetValue<bool>() ? "To do" : "You can")}: {b["action"]!["label"]!.GetValue<string>()}.");
}
