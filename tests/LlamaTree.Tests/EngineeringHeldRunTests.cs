using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// A run that is held (read when LlamaTree started again, and then not saved) shows its workers that it is held and
/// nothing they could act on: no task to take, no token to confirm a hand-in with. And no tool of theirs does any
/// work for it before saying so: a confirmation reads no folder. Beside it, the same run opened with a save that
/// works shows each worker what it can do, and does it.
/// </summary>
public class EngineeringHeldRunTests
{
    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_held_run_shows_its_workers_nothing_to_act_on_and_reads_no_folder_for_a_confirmation_it_will_refuse(bool held)
    {
        using var repo = new TempRepo();
        using var data = new TempFolder();
        repo.Commit(("a.txt", "4\n"), ("b.txt", "4\n"));
        var @base = repo.Git("rev-parse", "HEAD").Trim();
        repo.Commit(("b.txt", "5\n"));
        var (frozen, tree) = (repo.Git("rev-parse", "HEAD").Trim(), repo.Git("rev-parse", "HEAD^{tree}").Trim());
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        var store = new EngineeringStore(data.Path);

        // As LlamaTree closed: the workers take their own tasks; one has handed a in and is free, with c ready for it to
        // take; the other's hand-in of b is frozen and kept, and waits for it to confirm.
        var (n, h, at) = (0, 0, DateTime.UtcNow);
        var s = new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = @base, RepoIdentity = repo.Root, AutoAssign = false, Limits = new EngineeringLimits { MaxActive = 2, LaunchMinutes = 600 },
            Checks = [new CheckProfile { Id = "tests", Name = "Tests" }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }],
        };
        PlannedTask Planned(string key, params string[] after) => new() { Key = key, Title = "Change " + key, AllowedRoleIds = ["writer"], DependsOn = [.. after], WriteScopes = [key + ".txt"], Acceptance = [key + " is raised"] };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [Planned("a"), Planned("b"), Planned("c", "a")] }), at));
        foreach (var op in run.Operations.Where(o => o.Kind == EngineeringOperation.Launch).ToList())
            Ok(s.Apply(run, new OperationDone(op.OperationId, "session-" + run.TaskOf(run.Attempt(op.AttemptId)!.TaskId)!.Key), at));
        EngineeringAttempt Now(string key) => run.Attempt(run.Tasks.Single(t => t.Key == key).CurrentAttemptId)!;
        var (a, b) = (Now("a"), Now("b"));
        foreach (var go in new[] { a, b })
        {
            Ok(s.Apply(run, new Acknowledge(go.AttemptId), at));
            Ok(s.Apply(run, new SubmitResult("s1", go.WorkerId, go.TaskId, go.AttemptId, go.HandoffId, "Raised it."), at));
        }
        Ok(WriterHandIn.Record(s, run, a.AttemptId, @base, at));
        b.Worktree = repo.Root;
        repo.Git("update-ref", CandidateBuilder.RefOf("run1", b.AttemptId), frozen);
        Ok(s.Apply(run, new Freeze(b.AttemptId, frozen, tree), at));
        var token = EngineeringScheduler.CaptureToken(Now("b"))!;
        Assert.Equal((WorkStatus.Ready, AttemptStatus.Submitted), (run.Tasks.Single(t => t.Key == "c").Status, Now("b").Status));
        store.Save(run);
        var kept = File.ReadAllText(store.PathOf("run1"));
        // Its folder has something in it that was written after it was frozen: reading the folder would take that in.
        repo.Write("late.txt", "written after the folder was frozen " + Guid.NewGuid().ToString("N") + "\n");
        string Objects() => repo.Git("count-objects", "-v");
        var before = Objects();

        var runs = new EngineeringRuns(data.Path, save: r => held ? Task.FromException(new IOException("The disk is full.")) : store.SaveAsync(r));
        var problems = await runs.OpenAsync();
        var mcp = new PanelMcp(new PanelStore(data.File("panels.json")), engineering: runs);
        var calls = 0;
        async Task<(bool Refused, string Text)> CallAsync(string session, string tool, object args)
        {
            var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++calls, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonSerializer.SerializeToNode(args) } };
            var reply = (await mcp.HandleAsync(session, JsonDocument.Parse(message.ToJsonString()).RootElement, default))!;
            return (reply["result"]!["isError"]!.GetValue<bool>(), reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
        }
        var free = (await CallAsync("session-a", "engineering_status", new { })).Text;
        var waiting = (await CallAsync("session-b", "engineering_status", new { })).Text;
        var c = runs.Of("run1")!.Run.Tasks.Single(t => t.Key == "c");
        object confirm = new { requestId = "s1", taskId = b.TaskId, attemptId = b.AttemptId, handoffId = b.HandoffId, captureToken = token };

        if (!held)
        {
            // Opened as any run: the free worker is shown what it may take, and the other the token; each can act on it.
            Assert.Empty(problems);
            Assert.Equal(c.Id, JsonNode.Parse(free)!["ready"]![0]!["taskId"]!.GetValue<string>());
            Assert.Equal(token, JsonNode.Parse(waiting)!["task"]!["handIn"]!["captureToken"]!.GetValue<string>());
            var done = await CallAsync("session-b", "engineering_submit", confirm);
            Assert.False(done.Refused, done.Text);
            Assert.Equal((true, frozen), (JsonNode.Parse(done.Text)!["recorded"]!.GetValue<bool>(), JsonNode.Parse(done.Text)!["outputCommit"]!.GetValue<string>()));
            Assert.Equal(["late.txt"], JsonNode.Parse(done.Text)!["writtenSinceFrozen"]!.AsArray().Select(f => f!.GetValue<string>()));
            Assert.NotEqual(before, Objects());   // the folder was read for it: this is what the other case must not do
            var took = await CallAsync("session-a", "engineering_claim", new { requestId = "c1", taskId = c.Id, expectedTaskVersion = c.TaskVersion });
            Assert.False(took.Refused, took.Text);
            return;
        }

        Assert.Contains("The disk is full.", Assert.Single(problems));
        // Each worker is told the run is held, and shown nothing it could act on: no task to take, no token, no ids to hand in with.
        foreach (var shown in new[] { free, waiting })
        {
            var view = JsonNode.Parse(shown)!;
            Assert.Contains("The disk is full.", view["held"]!.GetValue<string>());
            Assert.Contains("held", view["next"]!.GetValue<string>());
            Assert.True(view["ready"] == null && view["task"] == null && !shown.Contains(token) && !shown.Contains(b.HandoffId) && !shown.Contains("engineering_claim"),
                "A worker of a held run was still shown something to act on: " + shown);
        }
        // What it tries all the same is refused as held, by that name, before anything is done for it: no folder is read.
        var refused = await CallAsync("session-b", "engineering_submit", confirm);
        Assert.True(refused.Refused && refused.Text.StartsWith(EngineeringCoordinator.Quarantined + ":", StringComparison.Ordinal), "A confirmation in a held run was answered: " + refused.Text);
        Assert.True(before == Objects(), $"A confirmation in a held run read the worker's folder before it was refused. Objects in the repository before:\n{before}\nand after:\n{Objects()}");
        foreach (var (session, tool, args) in new (string, string, object)[]
        {
            ("session-a", "engineering_claim", new { requestId = "c1", taskId = c.Id, expectedTaskVersion = c.TaskVersion }),
            ("session-b", "engineering_question", new { requestId = "q1", attemptId = b.AttemptId, text = "May I?" }),
            ("session-b", "engineering_submit", new { requestId = "s2", taskId = b.TaskId, attemptId = b.AttemptId, handoffId = b.HandoffId, summary = "Again." }),
            // Asking another task's owner, answering one and taking one back are refused the same way, before anything is looked up.
            ("session-b", "engineering_ask_peer", new { requestId = "k1", task = "c", question = "Which?" }),
            ("session-b", "engineering_decide", new { requestId = "q0", decision = "This." }),
            ("session-b", "engineering_withdraw", new { requestId = "q0" }),
            ("lead", "engineering_plan", new { requestId = "p2", expectedPlanRevision = 1, tasks = Array.Empty<object>() }),
        })
            Assert.StartsWith(EngineeringCoordinator.Quarantined + ":", (await CallAsync(session, tool, args)).Text);
        Assert.Equal(kept, File.ReadAllText(store.PathOf("run1")));   // the run on disk: exactly as it was kept
        // The lead is still shown the board, and that it is held.
        Assert.Contains("The disk is full.", JsonNode.Parse((await CallAsync("lead", "engineering_status", new { })).Text)!["held"]!.GetValue<string>());
    }
}
