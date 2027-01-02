using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;

namespace LlamaTree.Tests;

/// <summary>
/// What kind of repository a run would work in and the checks suggested for it; the preview of exactly what a check
/// would run, where and with what access, before a run is started; and everything that stands in the way of a
/// result, each with why and the one thing to do about it. Nothing here starts a command of the repository's.
/// </summary>
public class EngineeringProfileTests
{
    private static JsonElement Message(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement;
    private static string? S(JsonNode? n) => n?.GetValue<string>();

    private static JsonObject Kind(JsonObject found, string id) => found["kinds"]!.AsArray().Single(k => S(k!["id"]) == id)!.AsObject();
    private static string[] Lines(JsonObject kind) => [.. kind["checks"]!.AsArray().Select(c => S(c!["line"])!)];

    [Fact]
    public void A_repository_is_recognised_from_the_files_at_its_top_and_its_suggested_checks_are_rows_the_dialog_can_take()
    {
        using var folder = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(folder.File(path))!);
            File.WriteAllText(folder.File(path), text);
        }

        // Nothing it knows: said, and nothing is suggested.
        Write("notes.txt", "x");
        var none = RepositoryProfiles.Detect(folder.Path);
        Assert.Empty(none["kinds"]!.AsArray());
        Assert.Contains("doesn't recognise what kind of repository this is", S(none["text"]));
        Assert.Equal(CheckAccess.Text, S(none["access"]));

        // .NET: one solution at the top. The build is a step of its own, and the tests are known by name from a TRX report.
        Write("App.sln", "");
        Write(Path.Combine("src", "App", "App.csproj"), "<Project />");
        Write(Path.Combine("node_modules", "dep", "package.json"), "{}");   // somebody's dependency: not this repository's kind
        Write(Path.Combine("src", "App", "obj", "x.csproj"), "<Project />");
        var dotnet = Kind(RepositoryProfiles.Detect(folder.Path), "dotnet");
        Assert.Equal(["dotnet build", "dotnet test --no-build --logger trx --results-directory TestResults/llamatree"], Lines(dotnet));
        Assert.Equal(["command  ", "tests trx TestResults/llamatree/*.trx"], dotnet["checks"]!.AsArray().Select(c => $"{S(c!["kind"])} {S(c["counted"])} {S(c["value"])}"));
        Assert.Equal(["App.sln", "src/App/App.csproj"], dotnet["because"]!.AsArray().Select(b => S(b)!));
        // Every suggested row is one the host takes as it is: none of them would be refused at the start.
        foreach (var kind in new[] { dotnet })
            foreach (var row in kind["checks"]!.AsArray())
                Assert.NotNull(EngineeringBoard.Typed(S(row!["line"])!, 600, S(row["kind"])!, S(row["counted"])!, S(row["value"])!, 1));
        // Two solutions: the commands name one, and say that it was a choice.
        Write("Other.sln", "");
        Assert.Equal(["dotnet build App.sln", "dotnet test App.sln --no-build --logger trx --results-directory TestResults/llamatree"], Lines(Kind(RepositoryProfiles.Detect(folder.Path), "dotnet")));

        // Node, with Node's own runner as the test script and dependencies under a lock file: installed first, since the copy has none.
        Write("package.json", """{ "scripts": { "test": "node --test tests/" }, "devDependencies": { "x": "1.0.0" } }""");
        Write("package-lock.json", "{}");
        var node = Kind(RepositoryProfiles.Detect(folder.Path), "node");
        Assert.Equal(["npm ci", "node --test tests/"], Lines(node));
        Assert.Equal("tests", S(node["checks"]![1]!["kind"]));
        // A test script LlamaTree can't read: suggested as it is run, and left for the person to say what it is.
        Write("package.json", """{ "scripts": { "test": "mocha" } }""");
        node = Kind(RepositoryProfiles.Detect(folder.Path), "node");
        Assert.Equal(["npm test"], Lines(node));
        Assert.Equal("", S(node["checks"]![0]!["kind"]));
        Assert.True(RepositoryProfiles.Preview(Message(new { checkSteps = new[] { new { id = "r1", line = "npm test", kind = "", counted = "", value = "", min = 1 } } }))[0]!["needsPurpose"]!.GetValue<bool>());
        // No test script, or npm's placeholder: Node's own runner.
        Write("package.json", """{ "scripts": { "test": "echo \"Error: no test specified\" && exit 1" } }""");
        Assert.Equal(["node --test"], Lines(Kind(RepositoryProfiles.Detect(folder.Path), "node")));

        // Python: pytest with a JUnit report, so each test is known by name.
        Write("pyproject.toml", "");
        var python = Kind(RepositoryProfiles.Detect(folder.Path), "python");
        Assert.Equal(["python -m pytest --junitxml=test-results/llamatree-junit.xml"], Lines(python));
        Assert.Equal((TestReports.JUnit, "test-results/llamatree-junit.xml"), (S(python["checks"]![0]!["counted"]), S(python["checks"]![0]!["value"])));
        Assert.Contains("a .NET and a Node and a Python repository", S(RepositoryProfiles.Detect(folder.Path)["text"]));
        // Looking changed nothing.
        Assert.False(Directory.Exists(folder.File("TestResults")));
    }

    [Fact]
    public void Before_a_run_each_check_is_shown_as_it_would_be_started_with_every_block_and_the_one_thing_to_do_about_it()
    {
        JsonArray Preview(params object[] rows) => RepositoryProfiles.Preview(Message(new { checkSteps = rows }));
        static object Row(string id, string line, string kind = "", string counted = "", string value = "") => new { id, line, kind, counted, value, min = 1 };
        static string[] Actions(JsonNode row) => [.. row["blocks"]!.AsArray().Select(b => $"{S(b!["action"]!["id"])}: {S(b["action"]!["label"])} ({(b["stops"]!.GetValue<bool>() ? "stops" : "limits")})")];

        var rows = Preview(Row("a", "dotnet test tests/App.Tests -c Release --filter Category=Fast -- RunConfiguration.MaxCpuCount=1"), Row("b", "dotnet test --no-build", "tests", TestReports.Trx, "out/*.trx"),
            Row("c", "python -m pytest"), Row("d", "llamatree-no-such-tool --version", "command"), Row("e", "npm test"), Row("f", "dotnet build", "command", TestReports.Trx, "x.trx"), Row("g", "git \"--version"));

        // The command in its parts, exactly as it would be started, and where its program is found here.
        Assert.Equal(("dotnet", "test|tests/App.Tests|-c|Release|--filter|Category=Fast|--|RunConfiguration.MaxCpuCount=1"), (S(rows[0]!["executable"]), string.Join('|', rows[0]!["arguments"]!.AsArray().Select(a => S(a)))));
        Assert.NotNull(rows[0]!["foundAt"]);

        // "Generate TRX" carries the suggestion there already was, and "Split build and test" the two commands: what to build goes to both, what the tests are told stays with the tests.
        Assert.Equal(["generate-report: Generate TRX (limits)", "split-build-test: Split build and test (limits)"], Actions(rows[0]!));
        var generate = rows[0]!["blocks"]![0]!;
        Assert.Equal(rows[0]!["suggest"]!.ToJsonString(), generate["action"]!["suggest"]!.ToJsonString());
        Assert.Contains("known by how many ran, not which", S(generate["reason"]));
        Assert.Equal(["dotnet build tests/App.Tests -c Release", "dotnet test tests/App.Tests --no-build -c Release --filter Category=Fast -- RunConfiguration.MaxCpuCount=1"], rows[0]!["blocks"]![1]!["action"]!["lines"]!.AsArray().Select(l => S(l)!));
        // Both lines are checks the host takes.
        foreach (var line in rows[0]!["blocks"]![1]!["action"]!["lines"]!.AsArray()) Assert.NotNull(EngineeringBoard.Step(S(line)!, 60));

        // Already split and already known from a report: nothing stands in the way.
        Assert.Empty(Actions(rows[1]!));
        // Python may or may not be installed where this runs: when it isn't, that is said too, before the suggestion.
        Assert.Equal([.. CheckRunner.Where("python") == null ? new[] { "install-tool: Install python, or correct the command (stops)" } : [], "generate-report: Generate JUnit report (limits)"], Actions(rows[2]!));
        // A program that isn't here stops a result, and is said before the run rather than found by it.
        Assert.Equal(["install-tool: Install llamatree-no-such-tool, or correct the command (stops)"], Actions(rows[3]!));
        Assert.Null(rows[3]!["foundAt"]);
        Assert.Contains("isn't passed or failed: it is incomplete", S(rows[3]!["blocks"]![0]!["reason"]));
        // What the row itself has wrong: each with its own action, and nothing else offered over it.
        Assert.Equal(["say-what-it-is: Say what it is (stops)"], Actions(rows[4]!));
        Assert.Equal(["clear-settings: Clear what doesn't fit (stops)"], Actions(rows[5]!));
        Assert.Equal(["correct-command: Correct the command (stops)"], Actions(rows[6]!));
        Assert.All(rows, r => Assert.All(r!["blocks"]!.AsArray(), b => Assert.False(string.IsNullOrWhiteSpace(S(b!["reason"])))));

        // A command that isn't "dotnet test", or that doesn't build, has nothing to split.
        Assert.Null(RepositoryProfiles.Split(EngineeringBoard.Step("dotnet build", 60)));
        Assert.Null(RepositoryProfiles.Split(EngineeringBoard.Step("npm test", 60)));
        Assert.Equal(("dotnet build", "dotnet test --no-build"), RepositoryProfiles.Split(EngineeringBoard.Step("dotnet test", 60)));
    }

    [Fact]
    public void With_the_preview_off_the_repositorys_kind_isnt_looked_at_and_with_it_on_it_is()
    {
        using var data = new TempFolder();
        using var repo = new TempFolder();
        File.WriteAllText(repo.File("Cargo.toml"), "");
        var runs = new EngineeringRuns(data.Path);
        Assert.Equal("Engineering runs are a preview that's off for this profile.", Assert.Throws<ArgumentException>(() => AppHost.EngineeringProfile(runs, repo.Path)).Message);
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        var found = JsonNode.Parse(JsonSerializer.Serialize(JsonNode.Parse(((JsonObject)AppHost.EngineeringProfile(runs, repo.Path)).ToJsonString())))!;
        Assert.Equal("rust", S(found["kinds"]![0]!["id"]));
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": false }""");
        Assert.Throws<ArgumentException>(() => AppHost.EngineeringProfile(runs, repo.Path));
    }

    [Fact]
    public async Task A_test_that_went_missing_is_a_block_with_inspect_missing_case_and_a_combined_result_nobody_read_one_with_review_current_branch_result()
    {
        // ---- The work takes a test out of the report: the checks end well without it, and that is what stands in the way.
        var start = EngineeringExamplesRunTests.Start(null) with { Limits = new EngineeringLimits { FixRounds = 0 } };
        await using (var b = await Bench.StartAsync(start, EngineeringExamplesRunTests.Project("&lt;", EngineeringExamplesRunTests.Asserts)))
        {
            await b.OkAsync("lead", "engineering_plan", new
            {
                requestId = "plan-1", expectedPlanRevision = 0,
                tasks = new[] { new { key = "fix", title = "Tidy the report", allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = new[] { "report.junit.src", "notes.txt" }, acceptance = new[] { "tidy" } } },
            });
            await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
            EngineeringExamplesRunTests.Write(b.Attempt("fix"), "report.junit.src", EngineeringReliabilityTests.Junit(cFails: false).Replace("<testcase name=\"C\" classname=\"suite\"></testcase>", "").Replace("tests=\"3\"", "tests=\"2\""));
            await b.HandInAsync(b.Task("fix"), "hand-1");
            await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Failed && b.Dispatch.Idle, "the checks to fail");
            var gone = b.Run.Evidence[^1];
            Assert.True(gone.Outcome == CheckOutcome.FewerTests, gone.Note);
            var shown = await b.AgreeAsync("a test went missing", EngineeringScheduler.Status(b.Run));
            var block = Assert.Single(shown.Page["blocks"]!.AsArray(), x => S(x!["action"]!["id"]) == RepositoryProfiles.InspectMissingCase)!;
            Assert.Equal(("Inspect missing case", true, gone.EvidenceId, gone.LogRef, gone.Note), (S(block["action"]!["label"]), block["stops"]!.GetValue<bool>(), S(block["action"]!["evidence"]), S(block["action"]!["output"]), S(block["reason"])));
            Assert.Contains(block["action"]!["tests"]!.AsArray(), t => S(t)!.Contains('C'));
            // The log it points at is one the page says can be read.
            Assert.Contains(shown.Page["logs"]!.AsArray(), l => S(l!["ref"]) == gone.LogRef);
        }

        // ---- A verified result, then the branch moves: what would land was checked and read by nobody as a whole.
        var (v, made) = await EngineeringRecordTests.VerifiedAsync();
        await using var bench = v;
        Assert.Empty((await v.AgreeAsync("verified", RunStatus.Verified)).Page["blocks"]!.AsArray());
        v.Repo.Commit(("moved.txt", "1\n"));
        await v.LandAsync();
        var landed = await v.AgreeAsync("the branch moved", RunStatus.Verified, landing: EngineeringBoard.Take(v.Run.Landings[^1].Commit!));
        var review = Assert.Single(landed.Page["blocks"]!.AsArray())!;
        Assert.Equal((RepositoryProfiles.ReviewBranchResult, "Review current branch result", false, v.Run.Landings[^1].Id, true),
            (S(review["action"]!["id"]), S(review["action"]!["label"]), review["stops"]!.GetValue<bool>(), S(review["action"]!["landing"]), review["action"]!["can"]!.GetValue<bool>()));
        Assert.Contains("nobody has read the two together", S(review["reason"]));
        Assert.Contains("## What stood in the way, and what there was to do", landed.Text);
        // Asked for and found clean, it no longer stands in the way.
        var task = await v.Runs.ReviewLandingAsync(v.RunId, v.Repo.Root);
        await v.UntilAsync(() => v.Run.TaskOf(task) is { } t && v.Run.Attempt(t.CurrentAttemptId) is { SessionId: not null, Status: AttemptStatus.Running } && v.Dispatch.Idle, "the review of what would land to start");
        var a = v.Run.Attempt(v.Run.TaskOf(task)!.CurrentAttemptId)!;
        await v.OkAsync(a.SessionId!, "engineering_submit", new { requestId = "combined-1", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Read the two together.", verdict = EngineeringScheduler.Clean });
        await v.UntilAsync(() => v.Run.Landings[^1].Reviewed == true && v.Dispatch.Idle, "the review of what would land to be recorded");
        Assert.Empty((await v.AgreeAsync("what would land, reviewed", RunStatus.Verified, landing: EngineeringBoard.Take(v.Run.Landings[^1].Commit!))).Page["blocks"]!.AsArray());
        Assert.Equal(made, v.Run.CandidateTask()!.OutputCommit);
    }
}
