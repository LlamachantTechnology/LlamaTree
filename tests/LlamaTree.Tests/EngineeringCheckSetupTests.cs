using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// What the person sets for a new run, and what they can read of its checks afterwards, as the window and the host
/// pass it between them: each check row is a check of its own whatever its command says; the limits chosen are the
/// limits the run is held to; every time a file was broken on purpose keeps its own output; and a log is read only
/// as a log of the run it is asked of, a piece at a time, said to be gone or cut short when it is.
/// </summary>
public class EngineeringCheckSetupTests
{
    private static JsonElement Json(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement;
    private static readonly string[] Installed = ["claude", "codex"];

    private static EngineeringStart Started(params object[] checkSteps) => EngineeringBoard.Start(Json(new { goal = "Do it.", writer = "claude", checkSteps }), Installed);

    private static string Refused(params object[] checkSteps) => Assert.ThrowsAny<ArgumentException>(() => Started(checkSteps)).Message;

    private static string Fixture(string path, [CallerFilePath] string here = "") => File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", path));

    /// <summary>A profile with the preview on, its runs opened as LlamaTree opens them, and the tools an agent calls them through.</summary>
    private sealed class Profile : IDisposable
    {
        public readonly TempFolder Data = new();
        public EngineeringRuns Runs = null!;
        public PanelMcp Mcp = null!;
        private static int calls;

        /// <param name="kept">The runs that are on disk when LlamaTree opens them, made with the store their output is kept in.</param>
        public static async Task<Profile> OpenAsync(int? maxSessions = null, Func<EngineeringStore, EngineeringRun[]>? kept = null)
        {
            var p = new Profile();
            File.WriteAllText(p.Data.File(EngineeringFeature.FileName), maxSessions is { } n ? $$"""{ "preview": true, "maxSessions": {{n}} }""" : """{ "preview": true }""");
            var store = new EngineeringStore(p.Data.Path);
            foreach (var run in kept?.Invoke(store) ?? []) store.Save(run);
            p.Runs = new EngineeringRuns(p.Data.Path);
            Assert.Empty(await p.Runs.OpenAsync());
            p.Mcp = new PanelMcp(new PanelStore(p.Data.File("panels.json")), engineering: p.Runs);
            return p;
        }

        /// <summary>A tool call from <paramref name="session"/>: whether it was refused, and what it answered.</summary>
        public async Task<(bool Refused, string Text)> CallAsync(string session, string tool, object args)
        {
            var message = new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref calls), ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonSerializer.SerializeToNode(args) },
            };
            var reply = (await Mcp.HandleAsync(session, JsonDocument.Parse(message.ToJsonString()).RootElement, default))!;
            return (reply["result"]!["isError"]!.GetValue<bool>(), reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
        }

        /// <summary>What the window is answered when it asks to read <paramref name="artifact"/> of <paramref name="run"/>, as AppHost answers "engineering.read".</summary>
        public JsonNode Window(string run, string artifact, int? cursor = null) =>
            JsonSerializer.SerializeToNode(AppHost.EngineeringRead(Runs, Json(cursor is { } c ? new { run, artifact, cursor = c } : new { run, artifact })), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        public void Dispose() => Data.Dispose();
    }

    // ---------------------------------------------------------------- check rows

    [Fact]
    public async Task Two_rows_with_the_same_command_are_two_checks_each_with_its_own_id_and_settings_through_to_the_kept_run()
    {
        object a = new { id = "row-a", line = "npm test", kind = "tests", counted = "junit", value = "reports/a.xml", min = 3 };
        object b = new { id = "row-b", line = "npm test", kind = "tests", counted = "trx", value = "out/*.trx", min = 7 };
        object c = new { line = "npm test", kind = "command" };

        var start = Started(a, b, c);
        var steps = start.Checks.Single().Steps;
        Assert.Equal(["npm test", "npm test", "npm test"], steps.Select(EngineeringBoard.Line));
        Assert.Equal(("row-a", TestReports.JUnit, "reports/a.xml", 3, true), (steps[0].Id, steps[0].Report, steps[0].ReportPath, steps[0].MinTests, steps[0].Tests));
        Assert.Equal(("row-b", TestReports.Trx, "out/*.trx", 7, true), (steps[1].Id, steps[1].Report, steps[1].ReportPath, steps[1].MinTests, steps[1].Tests));
        // A row the window gave no id is given one here: every check of a run has one, and no two the same.
        Assert.False(string.IsNullOrEmpty(steps[2].Id));
        Assert.False(steps[2].Tests);
        Assert.Equal(3, steps.Select(s => s.Id).Distinct().Count());

        // Moved: each row's settings go with it, by its id and not by where it stands or what it says.
        var moved = Started(b, c, a).Checks.Single().Steps;
        Assert.Equal(("row-b", TestReports.Trx, "out/*.trx", 7), (moved[0].Id, moved[0].Report, moved[0].ReportPath, moved[0].MinTests));
        Assert.Equal(("row-a", TestReports.JUnit, "reports/a.xml", 3), (moved[2].Id, moved[2].Report, moved[2].ReportPath, moved[2].MinTests));
        // Its command edited: it is still that row, with its settings.
        var edited = Started(new { id = "row-a", line = "npm run test:unit", kind = "tests", counted = "junit", value = "reports/a.xml", min = 3 }, b).Checks.Single().Steps;
        Assert.Equal(("row-a", "npm run test:unit", "reports/a.xml", 3), (edited[0].Id, EngineeringBoard.Line(edited[0]), edited[0].ReportPath, edited[0].MinTests));

        // What the dialog is shown for each row says which row it is of.
        var shown = EngineeringBoard.Describe(Json(new { checkSteps = new[] { a, b, c } }));
        Assert.Equal(["row-a", "row-b", null], shown.Select(s => s!["id"]?.GetValue<string>()));
        Assert.Contains("JUnit report it writes at reports/a.xml", shown[0]!["text"]!.GetValue<string>());
        Assert.Contains("at least 3 tests", shown[0]!["text"]!.GetValue<string>());
        Assert.Contains("TRX report it writes at out/*.trx", shown[1]!["text"]!.GetValue<string>());
        Assert.Contains("at least 7 tests", shown[1]!["text"]!.GetValue<string>());
        Assert.StartsWith("Command:", shown[2]!["text"]!.GetValue<string>());

        // Two rows under one id are refused, not merged; the same two under ids of their own are taken (above).
        Assert.Contains("under one id", Refused(a, new { id = "row-a", line = "npm test", kind = "command" }));
        Assert.Contains("isn't an id", Refused(new { id = "../x", line = "dotnet build" }));

        // Started and kept: the run on disk has both rows, each as it was set, and its record names them apart.
        using var repo = new TempRepo();
        repo.Commit(("a.txt", "1\n"));
        using var profile = await Profile.OpenAsync();
        var run = await profile.Runs.StartAsync("lead", repo.Root, start);
        var kept = Assert.Single(new EngineeringStore(profile.Data.Path).Load().Runs).Checks.Single().Steps;
        Assert.Equal(steps.Select(s => (s.Id, s.Report, s.ReportPath, s.MinTests, s.Tests)), kept.Select(s => (s.Id, s.Report, s.ReportPath, s.MinTests, s.Tests)));
        var commands = profile.Runs.RecordOf(run, DateTime.UtcNow)["checks"]![0]!["commands"]!.AsArray();
        Assert.Equal(["row-a", "row-b", steps[2].Id], commands.Select(x => x!["id"]?.GetValue<string>()));
        Assert.Equal(["reports/a.xml", "out/*.trx", null], commands.Select(x => x!["reportAt"]?.GetValue<string>()));
        // And the page the window is sent lists each row with its id and how it is judged.
        var rows = profile.Runs.PageOf(run)["checkRows"]!.AsArray();
        Assert.Equal(["row-a", "row-b", steps[2].Id], rows.Select(x => x!["id"]?.GetValue<string>()));
        Assert.Equal([3, 7, null], rows.Select(x => x!["atLeast"]?.GetValue<int>()));
    }

    [Fact]
    public void Settings_that_dont_fit_together_are_said_and_never_dropped()
    {
        // A command that also says how its tests are known: before, the report was dropped without a word.
        object both = new { id = "r1", line = "npm test", kind = "command", counted = "junit", value = "reports/a.xml", min = 5 };
        Assert.Contains("is set as a Command, and also", Refused(both));
        var shown = EngineeringBoard.Describe(Json(new { checkSteps = new[] { both } }))[0]!;
        Assert.Contains("is set as a Command, and also", shown["error"]!.GetValue<string>());
        Assert.Contains("JUnit report at reports/a.xml", shown["error"]!.GetValue<string>());
        Assert.True(shown["conflict"]!.GetValue<bool>());
        // Each half of it is fine by itself.
        Assert.False(Started(new { id = "r1", line = "npm test", kind = "command" }).Checks.Single().Steps[0].Tests);
        Assert.Equal("reports/a.xml", Started(new { id = "r1", line = "npm test", kind = "tests", counted = "junit", value = "reports/a.xml", min = 5 }).Checks.Single().Steps[0].ReportPath);
        Assert.Null(EngineeringBoard.Describe(Json(new { checkSteps = new object[] { new { id = "r1", line = "npm test", kind = "command" } } }))[0]!["error"]);

        // A command asked for a fewest number of tests.
        Assert.Contains("is set as a Command, and also", Refused(new { line = "dotnet build", kind = "command", min = 4 }));
        // A place or a pattern with nothing saying which it is.
        Assert.Contains("doesn't say which", Refused(new { line = "dotnet test", kind = "tests", counted = "", value = "TestResults/*.trx" }));
        Assert.Equal(TestReports.Trx, Started(new { line = "dotnet test", kind = "tests", counted = "trx", value = "TestResults/*.trx" }).Checks.Single().Steps[0].Report);
        // Left to LlamaTree and yet set.
        Assert.Contains("Say what", Refused(new { line = "dotnet test", counted = "trx", value = "TestResults/*.trx" }));
        // A way of knowing tests, or a kind, that LlamaTree doesn't have.
        Assert.Contains("isn't a way LlamaTree knows", Refused(new { line = "dotnet test", kind = "tests", counted = "xunit", value = "x.xml" }));
        Assert.Contains("isn't a kind of check", Refused(new { line = "dotnet test", kind = "test" }));
        // A fewest number that can't be meant isn't made into one that can.
        Assert.Contains("between 1 and", Refused(new { line = "dotnet test", kind = "tests", min = 0 }));
        Assert.Contains("between 1 and", Refused(new { line = "dotnet test", kind = "tests", min = 2_000_000 }));
        Assert.Equal(1_000_000, Started(new { line = "dotnet test", kind = "tests", min = 1_000_000 }).Checks.Single().Steps[0].MinTests);
    }

    [Fact]
    public void A_report_by_name_is_suggested_with_the_arguments_it_would_add_and_nothing_of_the_persons_is_moved()
    {
        JsonNode Shown(object step) => EngineeringBoard.Describe(Json(new { checkSteps = new[] { step } }))[0]!;
        static string[] Added(JsonNode s) => [.. s["suggest"]!["add"]!.AsArray().Select(a => a!.GetValue<string>())];

        // dotnet test, read by number unless told otherwise: a TRX report is offered, with what would be added.
        var plain = Shown(new { id = "r1", line = "dotnet test My.sln -c Release --filter \"Name~Fast one\"" });
        Assert.Equal(("trx", "TestResults/llamatree/*.trx"), (plain["suggest"]!["report"]!.GetValue<string>(), plain["suggest"]!["path"]!.GetValue<string>()));
        Assert.Equal(["--logger", "trx", "--results-directory", "TestResults/llamatree"], Added(plain));
        Assert.Equal("dotnet test My.sln -c Release --filter \"Name~Fast one\" --logger trx --results-directory TestResults/llamatree", plain["suggest"]!["line"]!.GetValue<string>());
        Assert.Contains("by name", plain["suggest"]!["text"]!.GetValue<string>());
        // Only a preview: the row as it was sent is judged as it was sent.
        Assert.Contains("counted from what it prints", plain["text"]!.GetValue<string>());

        // What follows a bare -- is the test host's, so the arguments go before it; the person's own stay in their order.
        var split = Shown(new { line = "dotnet test -v q -- RunConfiguration.Parallel=false" });
        Assert.Equal("dotnet test -v q --logger trx --results-directory TestResults/llamatree -- RunConfiguration.Parallel=false", split["suggest"]!["line"]!.GetValue<string>());
        var theirs = EngineeringBoard.Step("dotnet test -v q -- RunConfiguration.Parallel=false", 1).Arguments;
        var after = EngineeringBoard.Step(split["suggest"]!["line"]!.GetValue<string>(), 1).Arguments;
        Assert.Equal(theirs, after.Where(x => !Added(split).Contains(x)));

        // What the person already wrote is used, not doubled: a logger of theirs and a folder of theirs.
        var logged = Shown(new { line = "dotnet test --logger \"trx;LogFileName=mine.trx\" --results-directory out/results" });
        Assert.Empty(Added(logged));
        Assert.Equal("out/results/mine.trx", logged["suggest"]!["path"]!.GetValue<string>());
        var folder = Shown(new { line = "dotnet test --results-directory out" });
        Assert.Equal(["--logger", "trx"], Added(folder));
        Assert.Equal("out/*.trx", folder["suggest"]!["path"]!.GetValue<string>());
        // A folder LlamaTree can't look in (outside the copy) gets no suggestion rather than a wrong one.
        Assert.Null(Shown(new { line = "dotnet test --results-directory ../out" })["suggest"]);

        // pytest writes JUnit.
        var py = Shown(new { line = "uv run pytest -q tests" });
        Assert.Equal(("junit", "test-results/llamatree-junit.xml", "uv run pytest -q tests --junitxml=test-results/llamatree-junit.xml"),
            (py["suggest"]!["report"]!.GetValue<string>(), py["suggest"]!["path"]!.GetValue<string>(), py["suggest"]!["line"]!.GetValue<string>()));
        Assert.Equal("reports/mine.xml", Shown(new { line = "pytest --junitxml=reports/mine.xml" })["suggest"]!["path"]!.GetValue<string>());

        // Taken as offered, it is a check known by name; and then nothing more is suggested for it.
        var taken = new { id = "r1", line = plain["suggest"]!["line"]!.GetValue<string>(), kind = "tests", counted = plain["suggest"]!["report"]!.GetValue<string>(), value = plain["suggest"]!["path"]!.GetValue<string>() };
        var step = Started(taken).Checks.Single().Steps[0];
        Assert.Equal((TestReports.Trx, "TestResults/llamatree/*.trx", "r1"), (step.Report, step.ReportPath, step.Id));
        Assert.Null(Shown(taken)["suggest"]);
        // Nothing is suggested for a plain command, nor for one LlamaTree knows no report arguments for.
        Assert.Null(Shown(new { line = "dotnet test", kind = "command" })["suggest"]);
        Assert.Null(Shown(new { line = "dotnet build" })["suggest"]);

        // A command that looks like tests and can't be read: the person is asked which it is, in so many words, and either answer is taken.
        var unclear = Shown(new { id = "r9", line = "npm test" });
        Assert.True(unclear["needsPurpose"]!.GetValue<bool>());
        Assert.StartsWith("Say what", unclear["error"]!.GetValue<string>());
        Assert.Null(unclear["suggest"]);
        Assert.False(Shown(new { id = "r9", line = "npm test", kind = "command" })["needsPurpose"]!.GetValue<bool>());
        Assert.False(Shown(new { id = "r9", line = "npm test", kind = "tests", counted = "junit", value = "junit.xml" })["needsPurpose"]!.GetValue<bool>());
        Assert.False(Shown(new { line = "dotnet build" })["needsPurpose"]!.GetValue<bool>());
    }

    // ---------------------------------------------------------------- what the dialog sends, and the limits chosen

    [Fact]
    public async Task What_the_dialog_sends_is_what_the_run_starts_with()
    {
        // The message is the one tests/web/engineering-checks.test.js has the dialog's own function build from the same form.
        var message = JsonDocument.Parse(Fixture("web/engineering-start.fixture.json")).RootElement.GetProperty("message");
        var start = EngineeringBoard.Start(message, Installed);

        Assert.Equal("Raise the limit.", start.Goal);
        Assert.Equal([("developer", "codex", 3), ("reviewer", "claude", 1)], start.Roles.Select(r => (r.Id, r.Command, r.Max)));
        Assert.Equal((2, 30), (start.Limits!.MaxActive, start.Limits.TaskMinutes));
        Assert.Equal(["Leave docs alone.", "No new packages."], start.Constraints);
        Assert.True(start.WorkersChoose);
        var profile = start.Checks.Single();
        Assert.Equal(["test database"], profile.Resources);
        Assert.Equal([("r-1", "npm test", true, 3, 420), ("r-2", "dotnet build", false, 1, 420), ("r-3", "npm test", true, 1, 420)], profile.Steps.Select(s => (s.Id!, EngineeringBoard.Line(s), s.Tests, s.MinTests, s.TimeoutSeconds)));
        Assert.Equal((TestReports.JUnit, "reports/a.xml", null), (profile.Steps[0].Report, profile.Steps[0].ReportPath, profile.Steps[0].NamePattern));
        Assert.Equal((null, @"^ok \d+ - (.+)$"), (profile.Steps[2].Report, profile.Steps[2].NamePattern));

        // And the run started from it holds exactly that, in what is kept and in what the window and the lead are shown.
        using var repo = new TempRepo();
        repo.Commit(("a.txt", "1\n"));
        using var p = await Profile.OpenAsync();
        var run = await p.Runs.StartAsync(message.GetProperty("id").GetString()!, repo.Root, start);
        var kept = Assert.Single(new EngineeringStore(p.Data.Path).Load().Runs);
        Assert.Equal((2, 30, false), (kept.Limits.MaxActive, kept.Limits.TaskMinutes, kept.AutoAssign));
        Assert.Equal(["Leave docs alone.", "No new packages."], kept.Constraints);
        var page = p.Runs.PageOf(run);
        Assert.Equal((3, 2, 2, 30), (page["concurrency"]!["writerPool"]!.GetValue<int>(), page["concurrency"]!["atOnce"]!.GetValue<int>(), page["concurrency"]!["effective"]!.GetValue<int>(), page["taskMinutes"]!.GetValue<int>()));
        Assert.Equal(["Leave docs alone.", "No new packages."], page["constraints"]!.AsArray().Select(c => c!.GetValue<string>()));
    }

    [Fact]
    public async Task Three_writers_under_a_lower_cap_are_kept_as_chosen_and_no_more_than_the_cap_are_given_work()
    {
        using var repo = new TempRepo();
        repo.Commit(("a.txt", "1\n"));
        using var p = await Profile.OpenAsync(maxSessions: 6);
        static PlanProposal Three() => new()
        {
            Tasks = [.. new[] { "x", "y", "z" }.Select(k => new PlannedTask { Key = k, Title = "Change " + k, AllowedRoleIds = ["developer"], WriteScopes = [k + ".txt"], Acceptance = [k + " is raised"] })],
        };
        async Task<EngineeringCoordinator> StartAsync(string lead, int writers, int? atOnce)
        {
            object message = atOnce is { } cap ? new { goal = "Raise them.", writer = "codex", writers, atOnce = cap, taskMinutes = 20, checks = "dotnet build" } : new { goal = "Raise them.", writer = "codex", writers, checks = "dotnet build" };
            var coordinator = p.Runs.Of((await p.Runs.StartAsync(lead, repo.Root, EngineeringBoard.Start(Json(message), Installed))).RunId)!;
            Assert.True((await coordinator.SendAsync(new SubmitPlan("p", 0, Three()))).Ok);
            return coordinator;
        }
        JsonNode Concurrency(EngineeringCoordinator c) => p.Runs.PageOf(c.Run)["concurrency"]!;

        // Three may write, two at once: two tasks are given out, and the third waits, saying why.
        var capped = await StartAsync("lead-1", writers: 3, atOnce: 2);
        Assert.Equal((3, 2, 20), (capped.Run.Roles.Single().Max, capped.Run.Limits.MaxActive, capped.Run.Limits.TaskMinutes));
        Assert.Equal((3, 2, 2, 6), (Concurrency(capped)["writerPool"]!.GetValue<int>(), Concurrency(capped)["atOnce"]!.GetValue<int>(), Concurrency(capped)["effective"]!.GetValue<int>(), Concurrency(capped)["profileCapacity"]!.GetValue<int>()));
        Assert.Equal(2, EngineeringScheduler.Active(capped.Run));
        Assert.Contains("the run may use 2 at once", Assert.Single(capped.Run.Tasks, t => t.Kind == TaskKind.Implementation && t.Status == WorkStatus.Ready).Note);
        var kept = new EngineeringStore(p.Data.Path).Load().Runs.Single(r => r.RunId == capped.Run.RunId);
        Assert.Equal((3, 2, 20), (kept.Roles.Single().Max, kept.Limits.MaxActive, kept.Limits.TaskMinutes));
        // The lead is told the same numbers.
        var lead = EngineeringTools.View(capped.Run, "lead-1")["limits"]!;
        Assert.Equal((2, 3, 2, 20), (lead["sessionsAtOnce"]!.GetValue<int>(), lead["writerPool"]!.GetValue<int>(), lead["writersAtOnce"]!.GetValue<int>(), lead["minutesPerTask"]!.GetValue<int>()));
        Assert.True((await capped.SendAsync(new Cancel())).Ok);

        // The same three with room for all of them: all three are given out. The cap was what held the third back.
        var open = await StartAsync("lead-2", writers: 3, atOnce: 3);
        Assert.Equal((3, 3, 3), (Concurrency(open)["writerPool"]!.GetValue<int>(), Concurrency(open)["atOnce"]!.GetValue<int>(), Concurrency(open)["effective"]!.GetValue<int>()));
        Assert.Equal(3, EngineeringScheduler.Active(open.Run));
        Assert.True((await open.SendAsync(new Cancel())).Ok);

        // One writer under a cap of four works one at a time: the lower of the two, whichever it is.
        var single = await StartAsync("lead-3", writers: 1, atOnce: 4);
        Assert.Equal((1, 4, 1), (Concurrency(single)["writerPool"]!.GetValue<int>(), Concurrency(single)["atOnce"]!.GetValue<int>(), Concurrency(single)["effective"]!.GetValue<int>()));
        Assert.Equal(1, EngineeringScheduler.Active(single.Run));
        Assert.True((await single.SendAsync(new Cancel())).Ok);

        // A window that says nothing of the cap gets the run's own (two), and is shown that it did: three writers, two at once.
        var unsaid = await StartAsync("lead-4", writers: 3, atOnce: null);
        Assert.Equal((3, 2, 2), (Concurrency(unsaid)["writerPool"]!.GetValue<int>(), Concurrency(unsaid)["atOnce"]!.GetValue<int>(), Concurrency(unsaid)["effective"]!.GetValue<int>()));

        // What the dialog is told before a run is started: every limit it must say, and how much of the profile's room is taken.
        var limits = JsonSerializer.SerializeToNode(AppHost.EngineeringMessage(p.Runs), new JsonSerializerOptions(JsonSerializerDefaults.Web))!["limits"]!;
        Assert.Equal((EngineeringBoard.MaxWriters, EngineeringBoard.MaxAtOnce, 6, 2), (limits["writers"]!.GetValue<int>(), limits["atOnce"]!.GetValue<int>(), limits["sessions"]!.GetValue<int>(), limits["sessionsBusy"]!.GetValue<int>()));
        Assert.Equal((EngineeringBoard.MaxConstraints, EngineeringBoard.MaxConstraint, EngineeringBoard.MaxChecks), (limits["constraints"]!.GetValue<int>(), limits["constraint"]!.GetValue<int>(), limits["checks"]!.GetValue<int>()));
        Assert.Equal((EngineeringBoard.MinTaskMinutes, EngineeringBoard.MaxTaskMinutes), (limits["taskMinutesMin"]!.GetValue<int>(), limits["taskMinutesMax"]!.GetValue<int>()));
    }

    [Fact]
    public void The_constraint_limits_the_dialog_states_are_the_ones_the_host_holds_to()
    {
        EngineeringStart With(string constraints) => EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", checks = "dotnet build", constraints }), Installed);
        var most = string.Join("\n", Enumerable.Range(1, EngineeringBoard.MaxConstraints).Select(i => "Rule " + i));
        Assert.Equal(EngineeringBoard.MaxConstraints, With(most).Constraints!.Count);
        Assert.Contains($"up to {EngineeringBoard.MaxConstraints} constraints", Assert.Throws<ArgumentException>(() => With(most + "\nOne more")).Message);
        Assert.Equal(EngineeringBoard.MaxConstraint, With(new string('x', EngineeringBoard.MaxConstraint)).Constraints!.Single().Length);
        Assert.Contains($"up to {EngineeringBoard.MaxConstraint} characters, and line 2", Assert.Throws<ArgumentException>(() => With("short\n" + new string('x', EngineeringBoard.MaxConstraint + 1))).Message);
    }

    // ---------------------------------------------------------------- logs

    private static EngineeringRun Kept(string id, string lead, string worker)
    {
        var run = new EngineeringRun
        {
            RunId = id, LeadSessionId = lead, Goal = "Raise it.", BaseCommit = "base0000000000", RepoIdentity = "C:/repo", StartedAt = DateTime.UtcNow, PlanRevision = 1,
            Roles = [new EngineeringRole { Id = "developer", Title = "Developer", Command = "codex", Writes = true }],
            Checks = [new CheckProfile { Id = "checks", Name = "Checks", Steps = [EngineeringBoard.Step("dotnet build", 60), EngineeringBoard.Step("dotnet test", 60)] }],
            Workers = [new EngineeringWorker { Id = "w1", RoleId = "developer", SessionId = worker }],
        };
        return run;
    }

    private static EngineeringProbe Probe(int n, string file, string commit, string outcome, string? log, bool? noticed) => new()
    {
        Id = "p" + n + commit[..4], Number = n, File = file, Commit = commit, Outcome = outcome, LogRef = log, Note = log == null ? "The checks' output couldn't be kept: the disk is full." : null,
        Steps = [new ProbeStep { Step = 0, Command = "dotnet build", Ran = true, Outcome = StepOutcome.Passed, Noticed = false }, new ProbeStep { Step = 1, Command = "dotnet test", Ran = true, Outcome = noticed == true ? StepOutcome.Failed : StepOutcome.Passed, Noticed = noticed }],
    };

    /// <summary>Text of <paramref name="length"/> characters in which every place is told from every other: a piece put in the wrong place shows.</summary>
    private static string Long(string name, int length) =>
        string.Concat(Enumerable.Range(0, length / 40 + 1).Select(i => $"{name} line {i:000000} of what the checks printed\n".PadLeft(40, '.')))[..length];

    [Fact]
    public async Task Every_log_of_a_run_is_read_by_the_window_a_piece_at_a_time_and_nothing_else_is()
    {
        var texts = new Dictionary<string, string>
        {
            ["preflight"] = Long("preflight", 500), ["preflightProbe"] = Long("preflight-probe", 700),
            ["result"] = Long("result", 150_000), ["first"] = Long("first-probe", 130_001), ["second"] = Long("second-probe", 60_000),
            ["landing"] = Long("landing", 900), ["landingProbe"] = Long("landing-probe", 1100),
        };
        var refs = new Dictionary<string, string>();
        var (names, unshown, foreign) = ("", "", "");
        // Two runs in one profile, as they are on disk when LlamaTree starts. The first has every kind of log; the second has one of its own.
        using var p = await Profile.OpenAsync(null, files =>
        {
            var (mine, theirs) = (Kept("run1", "lead", "worker-1"), Kept("run2", "lead-2", "worker-2"));
            foreach (var (name, text) in texts) refs[name] = files.WriteArtifact("run1", text);
            names = files.WriteArtifact("run1", "+\tsuite.A\n");
            unshown = files.WriteArtifact("run1", "kept for the run, and shown to nobody");
            foreign = files.WriteArtifact("run2", Long("theirs", 300));
            mine.Preflight = new EngineeringPreflight
            {
                Id = "pre1", PlanRevision = 1, At = DateTime.UtcNow,
                Checks = [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed, LogRef = refs["preflight"], Broke = "lib.cs", Noticed = true, BrokenLogRef = refs["preflightProbe"], Probes = [Probe(1, "lib.cs", "base0000000000", CheckOutcome.Failed, refs["preflightProbe"], true)] }],
            };
            mine.Evidence =
            [
                new EngineeringEvidence
                {
                    EvidenceId = "e1", ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "cand1111111111", PlanRevision = 1, Outcome = CheckOutcome.Passed, LogRef = refs["result"], At = DateTime.UtcNow, AttemptId = "a-verify",
                    Steps = [new StepEvidence { Step = 0, Command = "dotnet build", Ran = true, ExitCode = 0 }, new StepEvidence { Step = 1, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 1, NamesRef = names }],
                    Broke = "aaa.cs, then lib.cs", BrokenLogRef = refs["second"],
                    Probes = [Probe(1, "aaa.cs", "cand1111111111", CheckOutcome.Passed, refs["first"], false), Probe(2, "lib.cs", "cand1111111111", CheckOutcome.Failed, refs["second"], true)],
                },
                new EngineeringEvidence
                {
                    EvidenceId = "e2", ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "merged22222222", PlanRevision = 1, Outcome = CheckOutcome.Passed, LogRef = refs["landing"], At = DateTime.UtcNow, AttemptId = "landing:l1",
                    Broke = "lib.cs", BrokenLogRef = refs["landingProbe"], Probes = [Probe(1, "lib.cs", "merged22222222", CheckOutcome.Failed, refs["landingProbe"], true)],
                },
            ];
            theirs.Evidence = [new EngineeringEvidence { EvidenceId = "x1", ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "other333333333", PlanRevision = 1, Outcome = CheckOutcome.Passed, LogRef = foreign, At = DateTime.UtcNow, AttemptId = "a-verify" }];
            return [mine, theirs];
        });
        {

            string Whole(string run, string artifact)
            {
                var (read, pages) = ("", 0);
                for (int? cursor = 0; cursor != null; pages++)
                {
                    Assert.True(pages < 20);
                    var page = p.Window(run, artifact, cursor);
                    var text = page["text"]!.GetValue<string>();
                    Assert.True(text.Length <= 60_000, "a piece for the window is at most 60,000 characters");
                    Assert.Equal("kept", page["state"]!.GetValue<string>());
                    read += text;
                    cursor = page["next"]?.GetValue<int>();
                    // Every piece but the last is a full one.
                    Assert.True(cursor == null || text.Length == 60_000);
                }
                return read;
            }

            // Every log of the run, each by its own reference, each whole and each its own.
            foreach (var (name, reference) in refs) Assert.Equal(texts[name], Whole("run1", reference));
            // The long ones took as many pieces as they are long: 150,000 is three, 130,001 is three, 60,000 exactly is one.
            Assert.Equal((60_000, 60_000), (p.Window("run1", refs["result"])["next"]!.GetValue<int>(), p.Window("run1", refs["first"])["next"]!.GetValue<int>()));
            Assert.Equal((120_000, 10_001), (p.Window("run1", refs["first"], 60_000)["next"]!.GetValue<int>(), p.Window("run1", refs["first"], 120_000)["text"]!.GetValue<string>().Length));
            Assert.Null(p.Window("run1", refs["second"])["next"]);
            // Both tries of the one check are there to be opened, and neither is the other.
            Assert.StartsWith("first-probe line 000000", p.Window("run1", refs["first"])["text"]!.GetValue<string>());
            Assert.Contains("second-probe line 000000", p.Window("run1", refs["second"])["text"]!.GetValue<string>());
            Assert.Contains("aaa.cs", p.Window("run1", refs["first"])["what"]!.GetValue<string>());
            Assert.Contains("try 1 of 2", p.Window("run1", refs["first"])["what"]!.GetValue<string>());
            Assert.Contains("try 2 of 2", p.Window("run1", refs["second"])["what"]!.GetValue<string>());
            // The page lists the same references, with what each is.
            var listed = p.Runs.PageOf(p.Runs.Of("run1")!.Run)["logs"]!.AsArray();
            Assert.Equal(refs.Values.Order(), listed.Select(l => l!["ref"]!.GetValue<string>()).Order());
            Assert.Equal(["preflight", "preflightProbe", "result", "resultProbe", "resultProbe", "landing", "landingProbe"], listed.Select(l => l!["kind"]!.GetValue<string>()));
            var tries = p.Runs.PageOf(p.Runs.Of("run1")!.Run)["evidence"]![0]!["probes"]!.AsArray();
            Assert.Equal([("aaa.cs", refs["first"], "passed"), ("lib.cs", refs["second"], "failed")], tries.Select(t => (t!["file"]!.GetValue<string>(), t["output"]!.GetValue<string>(), t["outcome"]!.GetValue<string>())));

            // Another run's log, by its own reference: refused through this run, and read through its own.
            string No(string run, string artifact) => Assert.Throws<ArgumentException>(() => p.Window(run, artifact)).Message;
            Assert.Contains("isn't a log of this run", No("run1", foreign));
            Assert.Equal(300, p.Window("run2", foreign)["text"]!.GetValue<string>().Length);
            Assert.Contains("isn't a log of this run", No("run2", refs["result"]));
            // What the run keeps that isn't a check's output: the list of tests by name, and something it never showed.
            Assert.Contains("isn't a log of this run", No("run1", names));
            Assert.Contains("isn't a log of this run", No("run1", unshown));
            Assert.Equal("+\tsuite.A\n", new EngineeringStore(p.Data.Path).ReadArtifact("run1", names));   // it is there: it just isn't a log
            // A worker's session, an attempt, a path, nothing at all.
            foreach (var other in new[] { "worker-1", "w1", "a-verify", "e1", "../run", "..\\run2\\artifacts\\" + foreign, "" }) Assert.Contains("isn't a log of this run", No("run1", other));
            Assert.Contains("isn't here any more", No("run9", refs["result"]));
        }
    }

    [Fact]
    public async Task The_lead_reads_the_checks_logs_and_both_tries_with_a_file_broken_in_small_pieces_and_nobody_else_reads_any()
    {
        var texts = new Dictionary<string, string> { ["result"] = Long("result", 20_000), ["first"] = Long("first-probe", 12_001), ["second"] = Long("second-probe", 6_000), ["preflight"] = Long("preflight", 400), ["landing"] = Long("landing", 7_000), ["landingProbe"] = Long("landing-probe", 100) };
        var refs = new Dictionary<string, string>();
        var (names, foreign) = ("", "");
        using var p = await Profile.OpenAsync(null, files =>
        {
            var (mine, theirs) = (Kept("run1", "lead", "worker-1"), Kept("run2", "lead-2", "worker-2"));
            foreach (var (name, text) in texts) refs[name] = files.WriteArtifact("run1", text);
            names = files.WriteArtifact("run1", "+\tsuite.A\n");
            foreign = files.WriteArtifact("run2", Long("theirs", 300));
            mine.Preflight = new EngineeringPreflight { Id = "pre1", PlanRevision = 1, At = DateTime.UtcNow, Checks = [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed, LogRef = refs["preflight"] }] };
            mine.Evidence =
            [
                new EngineeringEvidence
                {
                    EvidenceId = "e1", ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "cand1111111111", PlanRevision = 1, Outcome = CheckOutcome.Passed, LogRef = refs["result"], At = DateTime.UtcNow, AttemptId = "a-verify",
                    Steps = [new StepEvidence { Step = 1, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 1, NamesRef = names }],
                    Probes = [Probe(1, "aaa.cs", "cand1111111111", CheckOutcome.Passed, refs["first"], false), Probe(2, "lib.cs", "cand1111111111", CheckOutcome.Failed, refs["second"], true)],
                },
                new EngineeringEvidence
                {
                    EvidenceId = "e2", ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "merged22222222", PlanRevision = 1, Outcome = CheckOutcome.Passed, LogRef = refs["landing"], At = DateTime.UtcNow, AttemptId = "landing:l1",
                    Probes = [Probe(1, "lib.cs", "merged22222222", CheckOutcome.Failed, refs["landingProbe"], true)],
                },
            ];
            theirs.Evidence = [new EngineeringEvidence { EvidenceId = "x1", ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "other333333333", PlanRevision = 1, Outcome = CheckOutcome.Passed, LogRef = foreign, At = DateTime.UtcNow, AttemptId = "a-verify" }];
            return [mine, theirs];
        });

        async Task<(string Text, int Pages)> WholeAsync(string session, string artifact)
        {
            var (read, pages) = ("", 0);
            for (int? cursor = 0; cursor != null; pages++)
            {
                Assert.True(pages < 20);
                var (refused, answer) = await p.CallAsync(session, "engineering_read", new { artifactId = artifact, cursor });
                Assert.False(refused, answer);
                var page = JsonNode.Parse(answer)!;
                var text = page["text"]!.GetValue<string>();
                Assert.True(text.Length <= 6_000, "a piece for the lead is at most 6,000 characters");
                read += text;
                cursor = page["nextCursor"]?.GetValue<int>();
                Assert.True(cursor == null || text.Length == 6_000);
            }
            return (read, pages);
        }

        // The lead is shown where each try's output is, under the go it belongs to.
        var status = JsonNode.Parse((await p.CallAsync("lead", "engineering_status", new { })).Text)!;
        var shown = status["evidence"]![0]!["probes"]!.AsArray();
        Assert.Equal([("aaa.cs", refs["first"]), ("lib.cs", refs["second"])], shown.Select(t => (t!["file"]!.GetValue<string>(), t["output"]!.GetValue<string>())));
        // Each read whole, in pieces of 6,000: 20,000 is four, 12,001 is three, 6,000 exactly is one.
        Assert.Equal((texts["result"], 4), await WholeAsync("lead", refs["result"]));
        Assert.Equal((texts["first"], 3), await WholeAsync("lead", refs["first"]));
        Assert.Equal((texts["second"], 1), await WholeAsync("lead", refs["second"]));
        Assert.Equal((texts["landing"], 2), await WholeAsync("lead", refs["landing"]));
        Assert.Equal((texts["landingProbe"], 1), await WholeAsync("lead", refs["landingProbe"]));

        async Task<string> NoAsync(string session, object args)
        {
            var (refused, answer) = await p.CallAsync(session, "engineering_read", args);
            Assert.True(refused, answer);
            return answer;
        }
        // A worker of the run reads none of them, whatever it names; the lead reads the same ones (above).
        foreach (var log in new[] { refs["result"], refs["first"], refs["second"], refs["landing"] }) Assert.StartsWith("not_yours:", await NoAsync("worker-1", new { artifactId = log }));
        // Another run's lead, and another run's log.
        Assert.StartsWith("not_yours:", await NoAsync("lead-2", new { artifactId = refs["result"] }));
        Assert.StartsWith("not_yours:", await NoAsync("lead", new { artifactId = foreign }));
        Assert.Equal(300, (await WholeAsync("lead-2", foreign)).Text.Length);   // its own lead reads it
        Assert.StartsWith("wrong_run:", await NoAsync("lead", new { artifactId = foreign, runId = "run2" }));
        // What isn't a check's output, and what the lead isn't shown: the checks as tried before the work came in are the window's to read.
        Assert.StartsWith("not_yours:", await NoAsync("lead", new { artifactId = names }));
        Assert.StartsWith("not_yours:", await NoAsync("lead", new { artifactId = refs["preflight"] }));
        Assert.Equal(texts["preflight"], p.Window("run1", refs["preflight"])["text"]!.GetValue<string>());
        Assert.StartsWith("not_yours:", await NoAsync("lead", new { artifactId = "worker-1" }));

        // The tool says which logs it reads, by name, where an agent reads it.
        var described = JsonNode.Parse("[" + EngineeringTools.ToolsJson + "]")!.AsArray().Single(t => t!["name"]!.GetValue<string>() == "engineering_read")!["description"]!.GetValue<string>();
        foreach (var said in new[] { "evidence", "output", "probes", "with a file broken on purpose", "what would land", "Not ", "the commit the run started from", "by name", "worker", "6,000" }) Assert.Contains(said, described);
    }

    [Fact]
    public async Task Output_that_is_gone_cut_short_or_was_never_kept_is_said_to_be_that_and_no_other_gos_output_stands_in()
    {
        var (first, second, cut) = ("", "", "");
        using var p = await Profile.OpenAsync(null, files =>
        {
            var mine = Kept("run1", "lead", "worker-1");
            first = files.WriteArtifact("run1", "what the checks printed with aaa.cs broken\n");
            second = files.WriteArtifact("run1", "what the checks printed with lib.cs broken\n");
            cut = files.WriteArtifact("run1", Long("result", 5_000), max: 2_000);
            mine.Evidence =
            [
                new EngineeringEvidence
                {
                    EvidenceId = "e1", ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "cand1111111111", PlanRevision = 1, Outcome = CheckOutcome.Passed, LogRef = cut, At = DateTime.UtcNow, AttemptId = "a-verify",
                    Broke = "aaa.cs, then lib.cs", BrokenLogRef = second,
                    Probes = [Probe(1, "aaa.cs", "cand1111111111", CheckOutcome.Passed, first, false), Probe(2, "lib.cs", "cand1111111111", CheckOutcome.Failed, second, true), Probe(3, "zzz.cs", "cand1111111111", CheckOutcome.Incomplete, null, null)],
                },
            ];
            return [mine];
        });
        var run = p.Runs.Of("run1")!.Run;
        JsonNode Lead(string answer) => JsonNode.Parse(answer)!;

        // Whole: nothing is said of it.
        var whole = p.Window("run1", second);
        Assert.Equal(("kept", false, null), (whole["state"]!.GetValue<string>(), whole["cut"]!.GetValue<bool>(), whole["note"]?.GetValue<string>()));
        Assert.Null(Lead((await p.CallAsync("lead", "engineering_read", new { artifactId = second })).Text)["cut"]);

        // Cut short when it was kept: said with every piece, to the window and to the lead, with how much there was.
        var shortened = p.Window("run1", cut);
        Assert.Equal(("kept", true), (shortened["state"]!.GetValue<string>(), shortened["cut"]!.GetValue<bool>()));
        Assert.Contains("cut short when it was kept", shortened["note"]!.GetValue<string>());
        Assert.Contains("the rest was never kept", shortened["note"]!.GetValue<string>());
        Assert.Contains("[cut here:", shortened["text"]!.GetValue<string>());
        var told = Lead((await p.CallAsync("lead", "engineering_read", new { artifactId = cut })).Text);
        Assert.True(told["cut"]!.GetValue<bool>());
        Assert.Contains("cut short when it was kept", told["note"]!.GetValue<string>());

        // Gone from the disk: said to be gone, by name, with nothing in it. Before, the window was told only that it "isn't kept".
        File.Delete(Path.Combine(p.Data.Path, EngineeringStore.FolderName, "run1", EngineeringStore.ArtifactFolder, first + ".txt"));
        var gone = p.Window("run1", first);
        Assert.Equal(("expired", ""), (gone["state"]!.GetValue<string>(), gone["text"]!.GetValue<string>()));
        Assert.Null(gone["next"]);
        Assert.Contains("no longer kept", gone["note"]!.GetValue<string>());
        Assert.Contains("aaa.cs", gone["note"]!.GetValue<string>());
        Assert.Contains("Nothing else is shown in its place", gone["note"]!.GetValue<string>());
        Assert.DoesNotContain("lib.cs broken", gone.ToJsonString());
        var (refused, answer) = await p.CallAsync("lead", "engineering_read", new { artifactId = first });
        Assert.True(refused);
        Assert.StartsWith("gone:", answer);
        Assert.Contains("aaa.cs", answer);
        Assert.DoesNotContain("lib.cs broken", answer);
        // The other try is still its own, and still there.
        Assert.Contains("lib.cs broken", p.Window("run1", second)["text"]!.GetValue<string>());

        // Never kept: the page says so where the button would be, and has no reference to ask by.
        var tries = p.Runs.PageOf(run)["evidence"]![0]!["probes"]!.AsArray();
        Assert.Equal([first, second, null], tries.Select(t => t!["output"]?.GetValue<string>()));
        Assert.Contains("wasn't kept", tries[2]!["text"]!.GetValue<string>());
        Assert.Contains("the disk is full", tries[2]!["text"]!.GetValue<string>());

        // The record names each try and says where its output stands; it gives a digest only of output that is there.
        var record = p.Runs.RecordOf(run, DateTime.UtcNow);
        var go = record["goes"]![0]!;
        Assert.Equal("cut", go["outputState"]!.GetValue<string>());
        var written = go["probes"]!.AsArray();
        Assert.Equal([(1, "aaa.cs", "passed", "expired"), (2, "lib.cs", "failed", "kept"), (3, "zzz.cs", "incomplete", "missing")],
            written.Select(t => (t!["try"]!.GetValue<int>(), t["file"]!.GetValue<string>(), t["outcome"]!.GetValue<string>(), t["outputState"]!.GetValue<string>())));
        Assert.Equal([false, true, false], written.Select(t => t!["output"] != null));
        Assert.Equal(["cand1111111111", "cand1111111111", "cand1111111111"], written.Select(t => t!["commit"]!.GetValue<string>()));
        Assert.Equal([false, true], written[1]!["steps"]!.AsArray().Select(s => s!["noticed"]!.GetValue<bool>()));
        var readable = EngineeringRecord.Text(record);
        Assert.Contains("Try 1 of 3: with aaa.cs broken on purpose", readable);
        Assert.Contains("Its output is no longer kept.", readable);
        Assert.Contains("Try 2 of 3: with lib.cs broken on purpose", readable);
        Assert.Contains("Try 3 of 3: with zzz.cs broken on purpose", readable);
        Assert.Contains("was cut short when it was kept", readable);
    }

    [Fact]
    public void A_run_kept_before_each_try_was_noted_still_shows_the_one_it_knows()
    {
        var run = Kept("old", "lead", "worker-1");
        run.Evidence.Add(new EngineeringEvidence
        {
            EvidenceId = "e1", ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "cand1111111111", PlanRevision = 1, Outcome = CheckOutcome.Passed, LogRef = "log-plain", At = DateTime.UtcNow,
            Broke = "aaa.cs, then lib.cs", BrokenLogRef = "log-second", NoticedSteps = [false, true],
        });
        run.Preflight = new EngineeringPreflight { Checks = [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed, LogRef = "log-pre", Broke = "lib.cs", Noticed = true, BrokenLogRef = "log-pre-broken" }] };

        var page = EngineeringBoard.Page(run);
        Assert.Equal(("aaa.cs, then lib.cs", "log-second"), (page["evidence"]![0]!["broke"]!.GetValue<string>(), page["evidence"]![0]!["brokeOutput"]!.GetValue<string>()));
        var one = Assert.Single(page["evidence"]![0]!["probes"]!.AsArray())!;
        Assert.Equal(("aaa.cs, then lib.cs", "log-second"), (one["file"]!.GetValue<string>(), one["output"]!.GetValue<string>()));
        Assert.Contains("kept only what the checks printed for the second", one["text"]!.GetValue<string>());
        Assert.Equal(["log-pre", "log-pre-broken", "log-plain", "log-second"], EngineeringLogs.Of(run).Select(l => l.Ref));
        // Kept and read again, it is as it was: nothing is made up for it.
        var again = JsonSerializer.Deserialize<EngineeringRun>(JsonSerializer.Serialize(run, EngineeringRun.Json), EngineeringRun.Json)!;
        Assert.Null(again.Evidence[0].Probes);
        Assert.Null(again.Preflight!.Checks[0].Probes);
    }
}
