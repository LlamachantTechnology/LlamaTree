using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Relay;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// The tools of an engineering run, called as an agent calls them: who sees them, what the lead and a worker each see
/// and may do, that the caller is the session the call came in on whatever the call says, that a request sent twice is
/// answered once, waiting, reading a check's output, and what a session in a run is told when it reaches for a
/// workflow's tools.
/// </summary>
public class EngineeringToolTests : IAsyncLifetime
{
    private readonly TempRepo repo = new();
    private readonly TempFolder data = new();
    private EngineeringRuns runs = null!;
    private PanelMcp mcp = null!;
    private EngineeringRun started = null!;

    public async Task InitializeAsync()
    {
        repo.Commit(("a.txt", "4\n"));
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        runs = new EngineeringRuns(data.Path);
        mcp = new PanelMcp(new PanelStore(data.File("panels.json")), engineering: runs);
        started = await runs.StartAsync("lead", repo.Root, new EngineeringStart("Raise a and b.",
            [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
            [new CheckProfile { Id = "rule", Name = "Rule" }]));
    }

    public Task DisposeAsync()
    {
        repo.Dispose();
        data.Dispose();
        return Task.CompletedTask;
    }

    private EngineeringCoordinator Coordinator => runs.Of(started.RunId)!;
    private EngineeringRun Run => Coordinator.Run;

    private static int calls;

    /// <summary>A tool call from <paramref name="session"/>: whether it was refused, and what it answered.</summary>
    private async Task<(bool Refused, string Text)> CallAsync(string session, string tool, object? args = null, CancellationToken cancel = default)
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref calls), ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonSerializer.SerializeToNode(args ?? new { }) },
        };
        var reply = (await mcp.HandleAsync(session, JsonDocument.Parse(message.ToJsonString()).RootElement, cancel))!;
        return (reply["result"]!["isError"]!.GetValue<bool>(), reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    private async Task<JsonNode> OkAsync(string session, string tool, object? args = null)
    {
        var (refused, text) = await CallAsync(session, tool, args);
        Assert.False(refused, text);
        return JsonNode.Parse(text)!;
    }

    private static object Planned(string key, string[]? after = null) =>
        new { key, title = "Change " + key, allowedRoleIds = new[] { "writer" }, dependsOn = after ?? [], writeScopes = new[] { key + ".txt" }, acceptance = new[] { key + " is raised" } };

    /// <summary>Gives the plan, and has each started task's worker bound to a session named after its key, as the app does before starting it.</summary>
    private async Task PlanAsync(params string[] keys)
    {
        await OkAsync("lead", "engineering_plan", new { requestId = "plan-1", expectedPlanRevision = 0, tasks = keys.Select(k => Planned(k)).ToArray() });
        foreach (var op in Run.Operations.Where(o => o.Kind == EngineeringOperation.Launch).ToList())
            Assert.True((await Coordinator.SendAsync(new OperationDone(op.OperationId, "session-" + Run.TaskOf(Run.Attempt(op.AttemptId)!.TaskId)!.Key))).Ok);
    }

    private EngineeringAttempt AttemptOf(string key) => Run.Attempt(Run.Tasks.Single(t => t.Key == key).CurrentAttemptId)!;

    [Fact]
    public async Task The_tools_are_listed_only_with_the_preview_on_and_nothing_else_about_the_list_changes()
    {
        static async Task<string[]> NamesAsync(PanelMcp m) =>
            [.. (await m.HandleAsync("anyone", JsonDocument.Parse("""{ "jsonrpc": "2.0", "id": 1, "method": "tools/list" }""").RootElement))!["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>())];
        using var off = new TempFolder();
        var plain = await NamesAsync(new PanelMcp(new PanelStore(off.File("panels.json"))));

        // Off for the profile: exactly the list there was before.
        Assert.Equal(plain, await NamesAsync(new PanelMcp(new PanelStore(off.File("panels.json")), engineering: new EngineeringRuns(off.Path))));
        // On: the same, and the run's own after them. Every session sees them, as a run can be started for it later.
        var listed = await NamesAsync(mcp);
        Assert.Equal(plain.Concat(["engineering_status", "engineering_plan", "engineering_wait", "engineering_submit", "engineering_claim", "engineering_brief", "engineering_question",
            "engineering_ask_peer", "engineering_decide", "engineering_withdraw", "engineering_review_landing", "engineering_read"]).ToArray(), listed);

        // Listed or not, a session that isn't in a run is told so, and nothing happens.
        var (refused, text) = await CallAsync("someone-else", "engineering_status");
        Assert.True(refused);
        Assert.StartsWith("not_in_run:", text);
        Assert.StartsWith("wrong_run:", (await CallAsync("lead", "engineering_status", new { runId = "another" })).Text);
    }

    [Fact]
    public async Task The_lead_reads_the_run_and_gives_it_a_plan_that_is_taken_whole_or_not_at_all()
    {
        var status = await OkAsync("lead", "engineering_status");
        Assert.Equal(("lead", "planning", 0, "Raise a and b."), (status["you"]!.GetValue<string>(), status["status"]!.GetValue<string>(), status["planRevision"]!.GetValue<int>(), status["goal"]!.GetValue<string>()));
        Assert.Equal(["writer", "reviewer"], status["roles"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()));
        Assert.Contains("engineering_plan", status["next"]!.GetValue<string>());

        // Everything wrong with it, at once, and nothing started.
        var (refused, text) = await CallAsync("lead", "engineering_plan", new
        {
            requestId = "bad", expectedPlanRevision = 0,
            tasks = new object[] { Planned("a", ["gone"]), new { key = "b", title = "B", allowedRoleIds = new[] { "reviewer" }, acceptance = new[] { "x" }, writeScopes = new[] { "../outside" } } },
        });
        Assert.True(refused);
        Assert.StartsWith("invalid_plan:", text);
        Assert.Contains("isn't a task in the plan", text);
        Assert.Contains("may not", text);
        Assert.Contains("steps through", text);
        Assert.Empty(Run.Tasks);
        Assert.StartsWith("stale_plan:", (await CallAsync("lead", "engineering_plan", new { requestId = "old", expectedPlanRevision = 4, tasks = new[] { Planned("a") } })).Text);
        Assert.StartsWith("missing:", (await CallAsync("lead", "engineering_plan", new { expectedPlanRevision = 0, tasks = new[] { Planned("a") } })).Text);
        Assert.StartsWith("invalid_plan:", (await CallAsync("lead", "engineering_plan", new { requestId = "odd", expectedPlanRevision = 0, tasks = "all of it" })).Text);

        var plan = new { requestId = "plan-1", expectedPlanRevision = 0, tasks = new[] { Planned("a"), Planned("b", ["a"]) } };
        var taken = await OkAsync("lead", "engineering_plan", plan);
        Assert.Equal(Run.Tasks.Single(t => t.Key == "b").Id, taken["taskIds"]!["b"]!.GetValue<string>());
        // The connection dropped and it's sent again: the same answer, and one plan.
        Assert.Equal(taken.ToJsonString(), (await OkAsync("lead", "engineering_plan", plan)).ToJsonString());
        Assert.Equal(1, Run.PlanRevision);

        var board = await OkAsync("lead", "engineering_status");
        Assert.Equal(["implementation", "implementation", "integration", "verification", "review"], board["tasks"]!.AsArray().Select(t => t!["kind"]!.GetValue<string>()));
        Assert.Equal(["reserved", "pending"], board["tasks"]!.AsArray().Take(2).Select(t => t!["status"]!.GetValue<string>()));
        // What only a worker is handed isn't on the lead's board.
        Assert.DoesNotContain(AttemptOf("a").HandoffId, board.ToJsonString());
        // The lead plans; it doesn't hand in or ask as a worker.
        Assert.StartsWith("not_worker:", (await CallAsync("lead", "engineering_submit", new { requestId = "x", taskId = "t", attemptId = "a", handoffId = "h", summary = "done" })).Text);
    }

    [Fact]
    public async Task A_worker_sees_its_own_task_asks_and_hands_in_as_the_session_it_is_whatever_it_says()
    {
        await PlanAsync("a", "b");
        var (mine, other) = (AttemptOf("a"), AttemptOf("b"));

        // Its time started when its session was given its brief. It sees its own task and nobody else's.
        var status = await OkAsync("session-a", "engineering_status");
        Assert.Equal((AttemptStatus.Running, AttemptStatus.Running), (AttemptOf("a").Status, AttemptOf("b").Status));
        Assert.Equal(("worker", mine.AttemptId, mine.HandoffId, "a.txt"),
            (status["you"]!.GetValue<string>(), status["task"]!["attemptId"]!.GetValue<string>(), status["task"]!["handoffId"]!.GetValue<string>(), status["task"]!["mayChange"]!.GetValue<string>()));
        Assert.DoesNotContain("Change b", status.ToJsonString());
        Assert.DoesNotContain(other.HandoffId, status.ToJsonString());
        Assert.Null(status["tasks"]);
        Assert.StartsWith("not_lead:", (await CallAsync("session-a", "engineering_plan", new { requestId = "p", expectedPlanRevision = 1, tasks = new[] { Planned("c") } })).Text);

        // A question keeps the task and stops its clock; the answer is the person's, and shows up in its status.
        var asked = await OkAsync("session-a", "engineering_question", new { requestId = "q1", attemptId = mine.AttemptId, text = "Is 5 high enough?" });
        Assert.Equal(AttemptStatus.Blocked, AttemptOf("a").Status);
        Assert.Contains("Is 5 high enough?", (await OkAsync("lead", "engineering_status"))["waitingForThePerson"]!.ToJsonString());
        Assert.True((await Coordinator.SendAsync(new AnswerQuestion(asked["questionId"]!.GetValue<string>(), "Yes."))).Ok);
        Assert.Equal("Yes.", (await OkAsync("session-a", "engineering_status"))["questions"]![0]!["answer"]!.GetValue<string>());

        // It can't hand in another's task, with its own ids or the other's, nor without the id it was handed.
        object Submit(EngineeringAttempt a, string handoff, string request = "s1") => new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = handoff, summary = "Raised it to 5.", waitSeconds = 0 };
        Assert.StartsWith("not_owner:", (await CallAsync("session-a", "engineering_submit", Submit(other, other.HandoffId, "steal"))).Text);
        Assert.StartsWith("wrong_handoff:", (await CallAsync("session-a", "engineering_submit", Submit(mine, other.HandoffId, "guess"))).Text);
        Assert.StartsWith("missing:", (await CallAsync("session-a", "engineering_submit", new { requestId = "empty", taskId = mine.TaskId, attemptId = mine.AttemptId, handoffId = mine.HandoffId, summary = " " })).Text);
        Assert.Equal(AttemptStatus.Running, AttemptOf("b").Status);   // untouched by any of that

        var handed = await OkAsync("session-a", "engineering_submit", Submit(mine, mine.HandoffId));
        Assert.Equal((AttemptStatus.Submitted, "Raised it to 5."), (AttemptOf("a").Status, AttemptOf("a").Summary));
        Assert.Equal(handed.ToJsonString(), (await OkAsync("session-a", "engineering_submit", Submit(mine, mine.HandoffId))).ToJsonString());
        // Handing in is the first of two steps: nothing is recorded by it, and it says so. (Nothing carries the run's
        // steps out here, so the folder stays to be frozen; EngineeringSubmissionTests has the whole of it.)
        Assert.Equal((false, "capturePending"), (handed["recorded"]!.GetValue<bool>(), handed["state"]!.GetValue<string>()));
        // Sent again under another id it is the same hand-in, offered again and not refused: still one, still not recorded.
        var again = await OkAsync("session-a", "engineering_submit", Submit(mine, mine.HandoffId, "again"));
        Assert.Equal((false, "capturePending", 1), (again["recorded"]!.GetValue<bool>(), again["state"]!.GetValue<string>(), Run.Operations.Count(o => o.Kind == EngineeringOperation.Capture)));
        Assert.StartsWith("capture_pending:", (await CallAsync("session-a", "engineering_submit", new { requestId = "s1", taskId = mine.TaskId, attemptId = mine.AttemptId, handoffId = mine.HandoffId, captureToken = "0123456789abcdef0123456789abcdef" })).Text);
        Assert.Contains("Not recorded yet", (await OkAsync("session-a", "engineering_status"))["next"]!.GetValue<string>());
        // The lead sees what it said, though not yet as accepted: that's the app's to record.
        Assert.Equal("submitted", (await OkAsync("lead", "engineering_status"))["tasks"]![0]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Waiting_answers_when_the_run_changes_or_says_nothing_did()
    {
        await PlanAsync("a");
        var version = Run.Version;

        // Nothing happens: it says so, and the run is as it was.
        var quiet = await OkAsync("lead", "engineering_wait", new { afterVersion = version, timeoutSeconds = 1 });
        Assert.Equal((true, version), (quiet["timedOut"]!.GetValue<bool>(), quiet["version"]!.GetValue<int>()));

        // Something does, while it waits: it answers with the run as it now is.
        var waiting = OkAsync("lead", "engineering_wait", new { afterVersion = version, timeoutSeconds = 50 });
        Assert.True((await Coordinator.SendAsync(new Acknowledge(AttemptOf("a").AttemptId))).Ok);
        var woke = await waiting.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal("running", woke["tasks"]![0]!["status"]!.GetValue<string>());
        Assert.True(woke["version"]!.GetValue<int>() > version);
        // Already past the version asked about: no waiting at all.
        Assert.Null((await OkAsync("lead", "engineering_wait", new { afterVersion = 0, timeoutSeconds = 50 }).WaitAsync(TimeSpan.FromSeconds(10)))["timedOut"]);

        // Giving up the wait gives up nothing else.
        using var stop = new CancellationTokenSource();
        var given = CallAsync("lead", "engineering_wait", new { afterVersion = Run.Version, timeoutSeconds = 50 }, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => given);
        Assert.Equal(AttemptStatus.Running, AttemptOf("a").Status);
        Assert.StartsWith("missing:", (await CallAsync("lead", "engineering_wait")).Text);
    }

    [Fact]
    public async Task The_lead_told_to_read_what_the_evaluator_printed_can_read_it_by_the_id_it_is_given_a_page_at_a_time_and_nobody_else_can()
    {
        // A run with a result whose checks passed and whose review was clean ...
        await FinishAsync(runs.Store.WriteArtifact(started.RunId, "Passed: 3 tests\n"));
        // ... and the person's examples, with what their evaluator printed on the result, where one of them didn't hold.
        var set = new AcceptanceSet(1, AcceptanceKind.Feature, "base", new EvaluatorCommand("python", ["{evaluator}/accept.py", "{checkout}"]), [new AcceptanceExample("adjacent", "touching bookings are allowed")], [],
            new string('e', 64), new string('x', 64), DateTime.UtcNow);
        Run.Acceptance.Add(set);
        var printed = string.Concat(Enumerable.Range(0, 900).Select(i => $"line {i:0000} of the evaluator\n"));
        var log = runs.Store.WriteArtifact(Run.RunId, printed);
        var onBase = runs.Store.WriteArtifact(Run.RunId, "the evaluator on the commit the run started from\n");
        Assert.True((await Coordinator.SendAsync(new RecordBehaviour([
            new BehaviourEvidence(set.Version, set.Identity, "base", "tree-base", BehaviourRole.Base, BehaviourOutcome.FailedExpectation, 1, "adjacent", "adjacent", onBase, DateTime.UtcNow),
            new BehaviourEvidence(set.Version, set.Identity, "candidate", EngineeringBehaviour.TreeOf(Run, "candidate")!, BehaviourRole.Candidate, BehaviourOutcome.FailedExpectation, 1, "adjacent", "adjacent", log, DateTime.UtcNow)]))).Ok);

        // The lead is told to read it, with the id to read it by ...
        var board = await OkAsync("lead", "engineering_status");
        var block = board["blocks"]!.AsArray().Single(x => x!["action"]?["id"]?.GetValue<string>() == RepositoryProfiles.ReadEvaluator)!;
        Assert.Equal(log, block["action"]!["output"]!.GetValue<string>());
        // ... and that id is one its tool reads, in pages, as it reads what the checks printed.
        var read = "";
        int? cursor = 0;
        for (var pages = 0; cursor != null; pages++)
        {
            Assert.True(pages < 10);
            var page = await OkAsync("lead", "engineering_read", new { artifactId = log, cursor });
            Assert.True(page["text"]!.GetValue<string>().Length <= EngineeringTools.PageSize);
            Assert.Contains("The examples you gave, version 1, applied to the result", page["what"]!.GetValue<string>());
            read += page["text"]!.GetValue<string>();
            cursor = page["nextCursor"]?.GetValue<int>();
        }
        Assert.Equal(printed, read);
        Assert.Equal("the evaluator on the commit the run started from\n", (await OkAsync("lead", "engineering_read", new { artifactId = onBase }))["text"]!.GetValue<string>());
        // The run's own, and the lead's alone: no worker reads it, and no other run's lead.
        foreach (var other in new[] { "session-a", "session-review", "someone-else" })
            Assert.StartsWith("not_in_run:", (await CallAsync(other, "engineering_read", new { artifactId = log, runId = Run.RunId })).Text);
        // What the checks printed on the commit the run started from is still not the lead's to read: that rule is as it was.
        Assert.False(EngineeringLogs.ForLead(new RunLog("x", EngineeringLogs.Preflight, "the checks on the starting commit")));
    }

    [Fact]
    public async Task What_the_evaluator_printed_is_offered_to_read_only_for_the_version_and_the_commit_the_block_is_about_and_nothing_is_offered_while_that_has_no_log()
    {
        await FinishAsync(runs.Store.WriteArtifact(started.RunId, "Passed: 3 tests\n"));
        static string? S(JsonNode? n) => n?.GetValue<string>();
        var tree = EngineeringBehaviour.TreeOf(Run, "candidate")!;
        JsonNode Block() => RepositoryProfiles.Blocks(Run).Single(x => x!["reason"]!.GetValue<string>().StartsWith("The examples you gave for this run don't show"))!;
        AcceptanceSet Set(int version, char hash) => new(version, AcceptanceKind.Feature, "base", new EvaluatorCommand("python", ["{evaluator}/accept.py", "{checkout}"]), [new AcceptanceExample("adjacent", "touching bookings are allowed")], [],
            new string(hash, 64), new string('x', 64), DateTime.UtcNow);
        async Task Printed(AcceptanceSet set, string commit, string on, string role, string log) =>
            Assert.True((await Coordinator.SendAsync(new RecordBehaviour([new BehaviourEvidence(set.Version, set.Identity, commit, on, role, BehaviourOutcome.FailedExpectation, 1, "adjacent", "adjacent", log, DateTime.UtcNow)]))).Ok);

        // Version 1 doesn't hold on the result: its log there is what is offered, and said as that version's on that commit.
        var first = Set(1, 'e');
        Run.Acceptance.Add(first);
        var one = runs.Store.WriteArtifact(Run.RunId, "version 1 on the result\n");
        await Printed(first, "candidate", tree, BehaviourRole.Candidate, one);
        var block = Block();
        Assert.Equal((RepositoryProfiles.ReadEvaluator, one), (S(block["action"]!["id"]), S(block["action"]!["output"])));

        // A new version is kept, and has been applied to nothing yet: the block is about version 2, and version 1's log isn't offered for it.
        var second = Set(2, 'f');
        Run.Acceptance.Add(second);
        block = Block();
        Assert.Contains("Version 2 of the examples hasn't been applied", S(block["reason"]));
        Assert.Null(block["action"]!["output"]);
        Assert.Equal(RepositoryProfiles.NoEvaluatorOutput, S(block["action"]!["id"]));
        Assert.Contains("version 2", S(block["action"]!["label"]));

        // Version 2 is applied to something else of the run (what a look at the branch combined): still not the result's, and not offered as it.
        var elsewhere = runs.Store.WriteArtifact(Run.RunId, "version 2 on what would land\n");
        await Printed(second, "combined", "tree-combined", BehaviourRole.Landing, elsewhere);
        block = Block();
        Assert.Null(block["action"]!["output"]);
        Assert.Equal(RepositoryProfiles.NoEvaluatorOutput, S(block["action"]!["id"]));

        // Applied to the result, where it doesn't hold: that log, and no other.
        var two = runs.Store.WriteArtifact(Run.RunId, "version 2 on the result\n");
        await Printed(second, "candidate", tree, BehaviourRole.Candidate, two);
        block = Block();
        Assert.Contains("doesn't hold on this tree", S(block["reason"]));
        Assert.Equal((RepositoryProfiles.ReadEvaluator, two, 2, "candidate"), (S(block["action"]!["id"]), S(block["action"]!["output"]), block["action"]!["version"]?.GetValue<int>(), S(block["action"]!["commit"])));
        // The lead's tool gives the same block.
        var told = (await OkAsync("lead", "engineering_status"))["blocks"]!.AsArray().Single(x => x!["action"]?["id"]?.GetValue<string>() == RepositoryProfiles.ReadEvaluator)!;
        Assert.Equal(two, S(told["action"]!["output"]));
    }

    [Fact]
    public async Task The_lead_reads_what_the_checks_printed_a_page_at_a_time_and_nobody_else_does()
    {
        await PlanAsync("a");
        var a = AttemptOf("a");
        Assert.True((await Coordinator.SendAsync(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done"))).Ok);
        Assert.True((await WriterHandIn.RecordAsync(Coordinator, a.AttemptId, "commit-a")).Ok);
        Assert.True((await Coordinator.SendAsync(new Capture(Run.Attempts.Single(x => x.WorkerId == EngineeringScheduler.Host && Run.TaskOf(x.TaskId)!.Kind == TaskKind.Integration).AttemptId, "candidate"))).Ok);
        var output = string.Concat(Enumerable.Range(0, 900).Select(i => $"line {i:0000} of the checks\n"));
        var log = runs.Store.WriteArtifact(Run.RunId, output);
        var other = runs.Store.WriteArtifact(Run.RunId, "kept for the run, and shown to nobody");
        var broken = runs.Store.WriteArtifact(Run.RunId, "what the checks printed with a.txt broken on purpose\n");
        var checks = Run.Attempts.Single(x => Run.TaskOf(x.TaskId)!.Kind == TaskKind.Verification);
        Assert.True((await Coordinator.SendAsync(new RecordChecks(checks.AttemptId,
            [new EngineeringEvidence { EvidenceId = "e1", RunId = Run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "rule", ProfileVersion = 1, CandidateCommit = "candidate", PlanRevision = 1, Outcome = CheckOutcome.Failed, Note = "1 test failed.", LogRef = log,
                Probes = [new EngineeringProbe { Id = "p1", Number = 1, File = "a.txt", Commit = "candidate", Outcome = CheckOutcome.Failed, LogRef = broken }] }]))).Ok);

        var board = await OkAsync("lead", "engineering_status");
        Assert.Equal(("Rule", "failed", log), (board["evidence"]![0]!["checks"]!.GetValue<string>(), board["evidence"]![0]!["outcome"]!.GetValue<string>(), board["evidence"]![0]!["output"]!.GetValue<string>()));
        // The review is still under way, so the run isn't at a stand yet; the failed checks show on their task meanwhile.
        Assert.Equal("verifying", board["status"]!.GetValue<string>());
        Assert.Equal(("failed", "Rule: 1 test failed."), (board["tasks"]![2]!["status"]!.GetValue<string>(), board["tasks"]![2]!["note"]!.GetValue<string>()));

        var read = "";
        int? cursor = 0;
        for (var pages = 0; cursor != null; pages++)
        {
            Assert.True(pages < 10);
            var page = await OkAsync("lead", "engineering_read", new { artifactId = log, cursor });
            Assert.True(page["text"]!.GetValue<string>().Length <= EngineeringTools.PageSize);
            read += page["text"]!.GetValue<string>();
            cursor = page["nextCursor"]?.GetValue<int>();
        }
        Assert.Equal(output, read);
        // The same checks with a file broken on purpose: the lead is shown where that go's own output is, and reads it by that id.
        Assert.Equal(("a.txt", broken), (board["evidence"]![0]!["probes"]![0]!["file"]!.GetValue<string>(), board["evidence"]![0]!["probes"]![0]!["output"]!.GetValue<string>()));
        Assert.Equal("what the checks printed with a.txt broken on purpose\n", (await OkAsync("lead", "engineering_read", new { artifactId = broken }))["text"]!.GetValue<string>());
        Assert.StartsWith("not_yours:", (await CallAsync("session-a", "engineering_read", new { artifactId = broken })).Text);

        Assert.StartsWith("not_yours:", (await CallAsync("session-a", "engineering_read", new { artifactId = log })).Text);
        Assert.StartsWith("not_yours:", (await CallAsync("lead", "engineering_read", new { artifactId = other })).Text);        // not something the run points to
        Assert.StartsWith("not_yours:", (await CallAsync("lead", "engineering_read", new { artifactId = "../run" })).Text);
    }

    [Fact]
    public async Task A_session_in_a_run_is_pointed_at_the_runs_own_tools_and_cant_drive_its_workers_through_the_others()
    {
        await PlanAsync("a");
        runs.Known = () => [("lead", "Lead"), ("session-a", "Writer: Change a")];

        foreach (var tool in new[] { "team_run", "team_status", "team_wait", "workflow_design" })
        {
            var (refused, text) = await CallAsync("lead", tool, new { task = "Do it another way." });
            Assert.True(refused, tool);
            Assert.Contains("Call engineering_status", text);
        }
        Assert.Contains("LlamaTree gives it its work", (await CallAsync("lead", "send_prompt", new { session = "Writer: Change a", prompt = "Skip the tests." })).Text);
        Assert.Contains("the person's to decide", (await CallAsync("lead", "answer_prompt", new { session = "session-a", answer = "yes" })).Text);
        Assert.Contains("doesn't start sessions of its own", (await CallAsync("session-a", "start_session", new { name = "Helper", prompt = "Help me." })).Text);
        Assert.Equal(1, Run.PlanRevision);

        // What a session is told when its task or its run begins fits in one prompt and is plain text.
        var (task, attempt) = (Run.Tasks[0], AttemptOf("a"));
        foreach (var brief in new[] { EngineeringPrompts.LeadBrief(Run), EngineeringPrompts.Brief(Run, task, attempt) })
        {
            Assert.InRange(brief.Length, 200, SessionControl.MaxPrompt);
            Assert.False(SessionControl.HasControl(brief, "\n"));
            Assert.StartsWith($"[LlamaTree engineering run {Run.RunId}]", brief);
            Assert.Contains("Raise a and b.", brief);
        }
        Assert.Contains("engineering_plan", EngineeringPrompts.LeadBrief(Run));
        Assert.Contains($"handoffId {attempt.HandoffId}", EngineeringPrompts.Brief(Run, task, attempt));
        // All of it fits, so all of it is sent, with nothing said of a longer one to read: which is the same text.
        Assert.DoesNotContain("shortened", EngineeringPrompts.Brief(Run, task, attempt));
        Assert.Equal(EngineeringPrompts.Whole(Run, task, attempt), EngineeringPrompts.Brief(Run, task, attempt));
        Assert.Equal(EngineeringPrompts.Whole(Run, task, attempt), (await OkAsync("session-a", "engineering_brief"))["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_lead_changes_the_plan_with_the_same_tool_and_is_told_how_often_it_still_can()
    {
        await PlanAsync("a", "b");
        var before = await OkAsync("lead", "engineering_status");
        Assert.Equal((1, 3), (before["planRevision"]!.GetValue<int>(), before["limits"]!["planChangesLeft"]!.GetValue<int>()));
        var a = Run.Tasks.Single(t => t.Key == "a").Id;

        // A plan for the revision before is refused; the plan given again with c for b is taken.
        Assert.StartsWith("stale_plan:", (await CallAsync("lead", "engineering_plan", new { requestId = "plan-2", expectedPlanRevision = 0, tasks = new[] { Planned("a") } })).Text);
        var changed = await OkAsync("lead", "engineering_plan", new { requestId = "plan-3", expectedPlanRevision = 1, tasks = new[] { Planned("a"), Planned("c") } });
        Assert.Equal(a, changed["taskIds"]!["a"]!.GetValue<string>());   // a is the task it was
        Assert.Equal(["a", "c"], Run.Tasks.Where(t => t.Kind == TaskKind.Implementation).Select(t => t.Key));

        var after = await OkAsync("lead", "engineering_status");
        Assert.Equal((2, 2), (after["planRevision"]!.GetValue<int>(), after["limits"]!["planChangesLeft"]!.GetValue<int>()));
        // Whoever had b has nothing now, and is told so; a's worker has what it had.
        Assert.False((await OkAsync("session-b", "engineering_status")).AsObject().ContainsKey("task"));
        Assert.Equal(a, (await OkAsync("session-a", "engineering_status"))["task"]!["taskId"]!.GetValue<string>());
        // A worker doesn't change the plan.
        Assert.StartsWith("not_lead:", (await CallAsync("session-a", "engineering_plan", new { requestId = "mine", expectedPlanRevision = 2, tasks = new[] { Planned("a") } })).Text);
    }

    /// <summary>Takes the run to its end: one piece handed in and recorded, combined, checked, and reviewed clean by the session "session-review".</summary>
    private async Task FinishAsync(string log)
    {
        async Task Do(EngineeringCommand c) { var r = await Coordinator.SendAsync(c); Assert.True(r.Ok, r.Code + ": " + r.Message); }
        EngineeringAttempt Of(string kind) => Run.Attempt(Run.Tasks.Single(t => t.Kind == kind).CurrentAttemptId)!;
        await PlanAsync("a");
        var a = AttemptOf("a");
        await Do(new SubmitResult("s-a", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "Raised."));
        Assert.True((await WriterHandIn.RecordAsync(Coordinator, a.AttemptId, "commit-a")).Ok);
        await Do(new Capture(Of(TaskKind.Integration).AttemptId, "candidate"));
        await Do(new RecordChecks(Of(TaskKind.Verification).AttemptId, [new EngineeringEvidence { EvidenceId = "e1", RunId = Run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "rule", ProfileVersion = 1, CandidateCommit = "candidate", TreeId = "tree1", PlanRevision = 1, Outcome = CheckOutcome.Passed, LogRef = log }]));
        var r = Of(TaskKind.Review);
        await Do(new OperationDone(Run.Operations.Single(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == r.AttemptId).OperationId, "session-review"));
        SeenStrictly.Held(Of(TaskKind.Review));   // the run's own go, as it is now: its reviewer's session seen held to reading
        await Do(new SubmitResult("s-r", r.WorkerId, r.TaskId, r.AttemptId, r.HandoffId, "Read all of it.", "clean"));
        await Do(new Capture(r.AttemptId, null, Unchanged: true));
        Assert.Equal(RunStatus.Verified, EngineeringScheduler.Status(Run));
    }

    [Fact]
    public async Task The_lead_of_a_run_that_is_over_reads_what_it_came_to_and_can_change_nothing()
    {
        // While it is under way, nothing is read-only about it.
        Assert.Null((await OkAsync("lead", "engineering_status"))["readOnly"]);
        var log = runs.Store.WriteArtifact(started.RunId, "Passed: 3 tests\n");
        await FinishAsync(log);
        // Over: the run has no more claim on its sessions, and that stays so.
        Assert.Null(runs.RunOf("lead"));
        var (kept, version) = (Run, Run.Version);

        var over = await OkAsync("lead", "engineering_status");
        // The run is over with a result, and its result isn't called verified (below): the state the lead is shown says so, and never "verified".
        Assert.Equal(RunStatus.Verified, EngineeringScheduler.Status(Run));
        Assert.Equal(("lead", started.RunId, true, RunStatus.NotVerified), (over["you"]!.GetValue<string>(), over["runId"]!.GetValue<string>(), over["readOnly"]!.GetValue<bool>(), over["status"]!.GetValue<string>()));
        // What it came to is the run's one decision: these checks are no commands at all, so it is not "verified", and the review that was made is clean.
        Assert.Equal(ResultDecision.Of(Run).ToJson().ToJsonString(), over["decision"]!.ToJsonString());
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.None, ReviewFact.Clean, "candidate"),
            (over["decision"]!["label"]!.GetValue<string>(), over["decision"]!["checks"]!.GetValue<string>(), over["decision"]!["reviews"]!.GetValue<string>(), over["decision"]!["commit"]!.GetValue<string>()));
        Assert.StartsWith("No checks were agreed, not verified", over["next"]!.GetValue<string>());
        Assert.Contains("This run is over", over["next"]!.GetValue<string>());
        // By its id as well, and what its checks printed is still its to read.
        Assert.Equal(over.ToJsonString(), (await OkAsync("lead", "engineering_status", new { runId = started.RunId })).ToJsonString());
        Assert.Equal("Passed: 3 tests\n", (await OkAsync("lead", "engineering_read", new { artifactId = log }))["text"]!.GetValue<string>());
        Assert.StartsWith("wrong_run:", (await CallAsync("lead", "engineering_status", new { runId = "another" })).Text);

        // Nobody else reads it: not a stranger, not the sessions that worked in it, by its id or without.
        foreach (var other in new[] { "someone-else", "session-a", "session-review" })
        {
            Assert.StartsWith("not_in_run:", (await CallAsync(other, "engineering_status")).Text);
            Assert.StartsWith("not_in_run:", (await CallAsync(other, "engineering_status", new { runId = started.RunId })).Text);
            Assert.StartsWith("not_in_run:", (await CallAsync(other, "engineering_read", new { artifactId = log, runId = started.RunId })).Text);
        }

        // And the lead only reads: everything that would change or wait on the run is refused, as over.
        Assert.StartsWith("run_over:", (await CallAsync("lead", "engineering_plan", new { requestId = "late", expectedPlanRevision = 1, tasks = new[] { Planned("b") } })).Text);
        Assert.StartsWith("run_over:", (await CallAsync("lead", "engineering_wait", new { afterVersion = 0 })).Text);
        Assert.StartsWith("run_over:", (await CallAsync("lead", "engineering_submit", new { requestId = "x", taskId = "t", attemptId = "a", handoffId = "h", summary = "done" })).Text);
        Assert.StartsWith("run_over:", (await CallAsync("lead", "engineering_claim", new { requestId = "y", taskId = "t" })).Text);
        Assert.StartsWith("run_over:", (await CallAsync("lead", "engineering_question", new { requestId = "z", attemptId = "a", text = "?" })).Text);
        Assert.StartsWith("run_over:", (await CallAsync("lead", "engineering_brief")).Text);
        // What it is told then is true: one thing can still be asked for once a run is over, and the refusal names it and doesn't say nothing can.
        var refusal = (await CallAsync("lead", "engineering_brief")).Text;
        Assert.Contains("engineering_review_landing", refusal);
        Assert.Contains("Nothing else about it can be changed", refusal);
        Assert.DoesNotContain("nothing about it can be changed", refusal);

        // Nothing changed for any of it, and the run has taken no session back: the lead can lead another.
        Assert.Same(kept, Run);
        Assert.Equal(version, Run.Version);
        Assert.Null(runs.RunOf("lead"));
        Assert.Null(runs.RunOf("session-a"));
        Assert.Null(EngineeringFeature.WhyNotLead("lead", new LlamaTree.Teams.TeamStore(null), runs.All));

        // It does lead another: that one is what its tools are about, and the finished one is read by its id.
        var second = await runs.StartAsync("lead", repo.Root, new EngineeringStart("Raise c.", [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true }], [new CheckProfile { Id = "rule", Name = "Rule" }]));
        var live = await OkAsync("lead", "engineering_status");
        Assert.Equal((second.RunId, "planning", null), (live["runId"]!.GetValue<string>(), live["status"]!.GetValue<string>(), live["readOnly"]?.GetValue<bool>()));
        Assert.Equal(over.ToJsonString(), (await OkAsync("lead", "engineering_status", new { runId = started.RunId })).ToJsonString());
        Assert.StartsWith("run_over:", (await CallAsync("lead", "engineering_plan", new { runId = started.RunId, requestId = "late2", expectedPlanRevision = 1, tasks = new[] { Planned("b") } })).Text);
        // The live run takes its plan as ever, and once it is stopped the lead's latest run is what it reads.
        await OkAsync("lead", "engineering_plan", new { requestId = "plan-2", expectedPlanRevision = 0, tasks = new[] { Planned("c") } });
        Assert.True((await runs.Of(second.RunId)!.SendAsync(new Cancel())).Ok);
        var latest = await OkAsync("lead", "engineering_status");
        Assert.Equal((second.RunId, true, RunStatus.Cancelled, ResultLabel.None), (latest["runId"]!.GetValue<string>(), latest["readOnly"]!.GetValue<bool>(), latest["status"]!.GetValue<string>(), latest["decision"]!["label"]!.GetValue<string>()));
        Assert.Same(kept, Run);
    }

    [Fact]
    public async Task The_runs_of_a_profile_share_its_sessions_and_one_that_lets_go_wakes_the_others()
    {
        using var shared = new TempFolder();
        File.WriteAllText(shared.File(EngineeringFeature.FileName), """{ "preview": true, "maxSessions": 2 }""");
        var both = new EngineeringRuns(shared.Path);
        Assert.Equal(2, both.MaxSessions);
        Assert.Equal(EngineeringFeature.DefaultMaxSessions, runs.MaxSessions);   // nothing said: the usual
        var start = new EngineeringStart("Raise a.", [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }], []);
        var one = both.Of((await both.StartAsync("lead-1", repo.Root, start)).RunId)!;
        var two = both.Of((await both.StartAsync("lead-2", repo.Root, start)).RunId)!;
        static PlanProposal Two() => new()
        {
            Tasks = [.. new[] { "x", "y" }.Select(k => new PlannedTask { Key = k, Title = "Change " + k, AllowedRoleIds = ["writer"], WriteScopes = [k + ".txt"], Acceptance = [k + " is raised"] })],
        };

        Assert.True((await one.SendAsync(new SubmitPlan("p", 0, Two()))).Ok);
        Assert.True((await two.SendAsync(new SubmitPlan("p", 0, Two()))).Ok);
        // The first has both of the profile's places; the second has work ready and nobody to give it to, and says why.
        Assert.Equal((2, 0), (EngineeringScheduler.Active(one.Run), EngineeringScheduler.Active(two.Run)));
        Assert.All(two.Run.Tasks.Where(t => t.Kind == TaskKind.Implementation), t => Assert.Contains("this profile's runs may use 2 at once", t.Note));

        // One of the first's tasks is interrupted and waits for the person: no session is at work on it, so the second
        // run takes that place, though the task still holds its worker in its own run.
        var held = one.Run.Attempts.First(a => AttemptStatus.Active(a.Status));
        Assert.True((await one.SendAsync(new Interrupt(held.AttemptId, "Its session was lost."))).Ok);
        for (var until = DateTime.UtcNow.AddSeconds(30); EngineeringScheduler.AtWork(two.Run) != 1; await Task.Delay(20))
            Assert.True(DateTime.UtcNow < until, "the second run to take the place of the interrupted task");
        Assert.Equal((2, 1), (EngineeringScheduler.Active(one.Run), EngineeringScheduler.AtWork(one.Run)));

        // The first is stopped: its places come free, and the second takes them without being asked.
        Assert.True((await one.SendAsync(new Cancel())).Ok);
        for (var until = DateTime.UtcNow.AddSeconds(30); EngineeringScheduler.Active(two.Run) != 2; await Task.Delay(20))
            Assert.True(DateTime.UtcNow < until, "the second run to take the places the first let go");
        Assert.Equal(0, EngineeringScheduler.Active(one.Run));
    }
}
