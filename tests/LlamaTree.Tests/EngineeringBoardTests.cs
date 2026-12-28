using System.Text.Json;
using LlamaTree.Panels;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// A run as the person is shown it and what they chose for a new one: a check's command taken apart with no shell in
/// between, the start form read strictly, which decisions the window offers, and a Run panel the panels accept.
/// </summary>
public class EngineeringBoardTests
{
    private static JsonElement Json(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement;
    private static readonly string[] Installed = ["claude", "codex"];

    [Fact]
    public void A_checks_command_is_a_program_and_its_arguments_and_never_a_line_for_a_shell()
    {
        var step = EngineeringBoard.Step("  dotnet test \"my tests/All Tests.csproj\"  --filter  Name~Fast ", 90);
        Assert.Equal(("dotnet", 90), (step.Executable, step.TimeoutSeconds));
        Assert.Equal(["test", "my tests/All Tests.csproj", "--filter", "Name~Fast"], step.Arguments);
        Assert.Equal("dotnet test \"my tests/All Tests.csproj\" --filter Name~Fast", EngineeringBoard.Line(step));
        Assert.Equal(["", "x"], EngineeringBoard.Step("tool \"\" x", 1).Arguments);   // an empty argument stays one

        // A test runner LlamaTree can read is held to having run tests; anything else passes by its exit code.
        Assert.All(new[] { "dotnet test", "dotnet.exe test My.sln -c Release", "pytest -q", "python -m pytest tests", "cargo test", "npx vitest run" }, l => Assert.True(EngineeringBoard.Step(l, 1).Tests, l));
        Assert.All(new[] { "dotnet build", "python setup.py", "npm test", "make test" }, l => Assert.False(EngineeringBoard.Step(l, 1).Tests, l));
        var count = new System.Text.RegularExpressions.Regex(EngineeringBoard.Step("dotnet test", 1).CountPattern!);
        Assert.Equal("30", count.Match("Passed!  - Failed:     0, Passed:    30, Skipped:     2, Total:    32, Duration: 1 s").Groups[1].Value);
        Assert.Equal("12", count.Match("Test summary: total: 12, failed: 0, succeeded: 12, skipped: 0, duration: 1.2s").Groups[1].Value);
        Assert.DoesNotMatch(count, "No test is available in C:\\x\\Tests.dll. Make sure that test discoverer & executors are registered.");

        foreach (var line in new[] { "npm test && npm run lint", "dotnet test | tee out.txt", "make > log", "a ; b" })
            Assert.Contains("only a shell understands", Assert.Throws<ArgumentException>(() => EngineeringBoard.Step(line, 1)).Message);
        Assert.Contains("isn't closed", Assert.Throws<ArgumentException>(() => EngineeringBoard.Step("dotnet \"test", 1)).Message);
        Assert.Throws<ArgumentException>(() => EngineeringBoard.Step("   ", 1));
    }

    [Fact]
    public void What_the_window_sends_for_a_new_run_is_read_strictly()
    {
        var start = EngineeringBoard.Start(Json(new { goal = " Raise it. ", writer = "codex", writers = EngineeringBoard.MaxWriters, reviewer = "claude", checks = "dotnet build\n\n dotnet test \n", checkMinutes = 3, constraints = "Leave docs alone." }), Installed);
        Assert.Equal("Raise it.", start.Goal);
        Assert.Equal([("developer", "codex", true, false, EngineeringBoard.MaxWriters), ("reviewer", "claude", false, true, 1)], start.Roles.Select(r => (r.Id, r.Command, r.Writes, r.Reviews, r.Max)));
        Assert.Equal(["dotnet build", "dotnet test"], start.Checks.Single().Steps.Select(EngineeringBoard.Line));
        Assert.All(start.Checks.Single().Steps, s => Assert.Equal(180, s.TimeoutSeconds));
        Assert.Equal(["Leave docs alone."], start.Constraints);
        // Each check is given an id of its own, also when only lines were sent: no two the same, none empty.
        Assert.Equal(2, start.Checks.Single().Steps.Select(s => s.Id).Where(id => !string.IsNullOrEmpty(id)).Distinct().Count());
        // How many work at once and how long a task may take are the run's limits as sent; left out, they are the run's own.
        Assert.Equal((2, 45), (start.Limits!.MaxActive, start.Limits.TaskMinutes));
        var limited = EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", writers = 3, atOnce = 3, taskMinutes = 30, checks = "x" }), Installed);
        Assert.Equal((3, 3, 30), (limited.Roles.Single().Max, limited.Limits!.MaxActive, limited.Limits.TaskMinutes));
        // Past either end of its range a limit is refused, and not made into the nearest number that would do: the person
        // asked for something else (EngineeringCheckSetupTests has each limit and each way of being wrong).
        Assert.Contains("At once in this run is a whole number from 1 to 4, and this says 99", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", atOnce = 99, checks = "x" }), Installed)).Message);
        Assert.Contains("Minutes a task may take is a whole number from 5 to 240, and this says 1", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", taskMinutes = 1, checks = "x" }), Installed)).Message);
        Assert.Contains("How many may write is a whole number from 1 to 3, and this says 9", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", writers = 9, checks = "x" }), Installed)).Message);
        var ends = EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", atOnce = EngineeringBoard.MaxAtOnce, taskMinutes = EngineeringBoard.MinTaskMinutes, checks = "x" }), Installed);
        Assert.Equal((EngineeringBoard.MaxAtOnce, EngineeringBoard.MinTaskMinutes), (ends.Limits!.MaxActive, ends.Limits.TaskMinutes));
        // No reviewer is a choice; no writer, goal or check isn't.
        Assert.Single(EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", reviewer = "", checks = "x" }), Installed).Roles);

        Assert.Contains("what the run is to do", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = " ", writer = "claude", checks = "x" }), Installed)).Message);
        Assert.Contains("at least one check", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", checks = "\n" }), Installed)).Message);
        Assert.Contains("Pick the AI that writes", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "g", writer = "rm -rf", checks = "x" }), Installed)).Message);
        Assert.Contains("isn't installed", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", reviewer = "grok", checks = "x" }), Installed)).Message);
        Assert.Contains("only a shell", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "g", writer = "claude", checks = "a && b" }), Installed)).Message);
    }

    [Fact]
    public async Task The_window_is_offered_exactly_the_decisions_the_run_would_take_and_its_panel_is_one_the_panels_accept()
    {
        using var data = new TempFolder();
        var run = new EngineeringRun
        {
            RunId = "r1", LeadSessionId = "lead", Goal = "Raise a.\nAnd keep b.", BaseCommit = "base", RepoIdentity = "C:/repo", StartedAt = DateTime.UtcNow,
            Roles = [new EngineeringRole { Id = "developer", Title = "Developer", Command = "codex", Writes = true }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
            Checks = [new CheckProfile { Id = "checks", Name = "Checks", Steps = [EngineeringBoard.Step("dotnet test", 60)] }],
        };
        var coordinator = new EngineeringCoordinator(run, new EngineeringScheduler(), save: _ => Task.CompletedTask);
        EngineeringRun Now() => coordinator.Run;
        async Task Ok(EngineeringCommand c) { var r = await coordinator.SendAsync(c); Assert.True(r.Ok, r.Message); }
        System.Text.Json.Nodes.JsonNode Task_(string kind) => EngineeringBoard.Page(Now())["tasks"]!.AsArray().Single(t => t!["kind"]!.GetValue<string>() == kind)!;
        void Shows()
        {
            using var doc = JsonDocument.Parse(EngineeringBoard.Panel(Now()).ToJsonString());
            new PanelStore(data.File("panels.json")).Show("lead", doc.RootElement);   // throws if the panels wouldn't take it
        }

        Shows();
        Assert.Equal(("waiting for the lead's plan", false), (EngineeringBoard.Place(Now()), EngineeringBoard.NeedsPerson(Now())));
        // The page says how many may write, how many of the run's sessions work at once, and what that comes to; and each check as it was set.
        var first = EngineeringBoard.Page(Now());
        Assert.Equal((1, 2, 1, 45), (first["concurrency"]!["writerPool"]!.GetValue<int>(), first["concurrency"]!["atOnce"]!.GetValue<int>(), first["concurrency"]!["effective"]!.GetValue<int>(), first["taskMinutes"]!.GetValue<int>()));
        Assert.Equal(("dotnet test", true, 1), (first["checkRows"]![0]!["line"]!.GetValue<string>(), first["checkRows"]![0]!["tests"]!.GetValue<bool>(), first["checkRows"]![0]!["atLeast"]!.GetValue<int>()));
        Assert.Empty(first["logs"]!.AsArray());
        await Ok(new SubmitPlan("p", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Change a", AllowedRoleIds = ["developer"], WriteScopes = ["a.txt"], Acceptance = ["a is raised"] }] }));
        var a = Now().Attempt(Now().Tasks[0].CurrentAttemptId)!;
        await Ok(new OperationDone(Now().Operations.Single(o => o.Kind == EngineeringOperation.Launch).OperationId, "w1"));
        await Ok(new Acknowledge(a.AttemptId));

        // A question: the page gets it with its id; the run needs the person though it isn't stopped.
        await Ok(new AskQuestion("q", a.WorkerId, a.AttemptId, "How high?"));
        var page = EngineeringBoard.Page(Now());
        Assert.Equal(("How high?", "Change a", true), (page["questions"]![0]!["text"]!.GetValue<string>(), page["questions"]![0]!["task"]!.GetValue<string>(), page["needsYou"]!.GetValue<bool>()));
        Assert.Equal("w1", page["tasks"]![0]!["session"]!.GetValue<string>());
        Shows();
        await Ok(new AnswerQuestion(page["questions"]![0]!["id"]!.GetValue<string>(), "5"));
        Assert.False(EngineeringBoard.NeedsPerson(Now()));

        // It fails for good: the one thing offered is giving it out again, and taking that works.
        await Ok(new Fail(a.AttemptId, "It gave up."));
        Assert.Equal(("retry", false), (Task_("implementation")["again"]!.GetValue<string>(), Task_("implementation")["canAccept"]!.GetValue<bool>()));
        Assert.Equal("waiting for you to decide", EngineeringBoard.Place(Now()));
        Shows();
        await Ok(new Retry(Now().Tasks[0].Id, DecisionBinding.Of(Now(), Now().Tasks[0])));
        Assert.Null(Task_("implementation")["again"]);

        // Through to failed checks: accepting as it is is offered there, and nowhere else.
        a = Now().Attempt(Now().Tasks[0].CurrentAttemptId)!;
        await Ok(new OperationDone(Now().Operations.Last(o => o.Kind == EngineeringOperation.Launch).OperationId, "w1"));
        await Ok(new SubmitResult("s", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "Raised."));
        Assert.True((await WriterHandIn.RecordAsync(coordinator, a.AttemptId, "commit-a")).Ok);
        await Ok(new Capture(Now().Attempts.Single(x => Now().TaskOf(x.TaskId)!.Kind == TaskKind.Integration).AttemptId, "candidate"));
        await Ok(new RecordChecks(Now().Attempts.Single(x => Now().TaskOf(x.TaskId)!.Kind == TaskKind.Verification).AttemptId,
            [new EngineeringEvidence { EvidenceId = "e", RunId = Now().RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "candidate", PlanRevision = 1, Outcome = CheckOutcome.Failed, Note = "1 test failed.", LogRef = "log1", At = DateTime.UtcNow }]));
        Assert.Equal(("retry", true), (Task_("verification")["again"]!.GetValue<string>(), Task_("verification")["canAccept"]!.GetValue<bool>()));
        Assert.Equal(1, EngineeringBoard.Page(Now())["tasks"]!.AsArray().Count(t => t!["canAccept"]!.GetValue<bool>()));
        Assert.Equal("log1", EngineeringBoard.Page(Now())["evidence"]![0]!["output"]!.GetValue<string>());
        // The go's output is the run's one log so far, by the same reference; no file was broken for it, so it has no tries.
        Assert.Equal(("log1", EngineeringLogs.Result), (EngineeringBoard.Page(Now())["logs"]![0]!["ref"]!.GetValue<string>(), EngineeringBoard.Page(Now())["logs"]![0]!["kind"]!.GetValue<string>()));
        Assert.Empty(EngineeringBoard.Page(Now())["evidence"]![0]!["probes"]!.AsArray());
        Shows();
        // A decision is sent with what the page showed the task as, and is taken for exactly that.
        await Ok(new AcceptException(Task_("verification")["id"]!.GetValue<string>(), "Known flaky test.", DecisionBinding.Read(JsonDocument.Parse(new System.Text.Json.Nodes.JsonObject { ["seen"] = Task_("verification")["seen"]!.DeepClone() }.ToJsonString()).RootElement)));
        Assert.Equal(("Known flaky test.", false), (Task_("verification")["exception"]!.GetValue<string>(), Task_("verification")["canAccept"]!.GetValue<bool>()));

        // Stopped: nothing is offered any more.
        await Ok(new Cancel());
        Assert.False(EngineeringBoard.NeedsPerson(Now()));
        Assert.All(EngineeringBoard.Page(Now())["tasks"]!.AsArray(), t => Assert.True(t!["again"] == null && !t["canAccept"]!.GetValue<bool>()));
        Assert.Equal("stopped", EngineeringBoard.Place(Now()));

        // The window shows a lead its latest run that wasn't stopped: stopping the newest brings the one before it back.
        var older = new EngineeringRun { RunId = "old", LeadSessionId = "lead", StartedAt = DateTime.UtcNow.AddHours(-1) };
        var newer = new EngineeringRun { RunId = "new", LeadSessionId = "lead", StartedAt = DateTime.UtcNow };
        Assert.Equal("new", EngineeringBoard.Shown([older, newer, new EngineeringRun { RunId = "theirs", LeadSessionId = "other", StartedAt = DateTime.UtcNow.AddHours(1) }], "lead")!.RunId);
        newer.Phase = RunPhase.Cancelled;
        Assert.Equal("old", EngineeringBoard.Shown([older, newer], "lead")!.RunId);
        Assert.Null(EngineeringBoard.Shown([Now()], "lead"));
    }
}
