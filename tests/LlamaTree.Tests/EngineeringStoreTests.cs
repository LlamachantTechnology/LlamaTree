using LlamaTree.Platform;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// Engineering runs kept on disk and opened again: a change that can't be saved isn't made, a run comes back as it was
/// saved, what was under way when LlamaTree closed is held and not started twice, a result handed in just before is
/// still in, and a file from a newer LlamaTree or a damaged one costs nothing that was kept.
/// </summary>
public class EngineeringStoreTests
{
    private static readonly DateTime T0 = new(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);

    private static EngineeringScheduler Scheduler(int from = 0)
    {
        var (n, h) = (from, from);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    private static EngineeringRun NewRun(string id = "run1") => new()
    {
        RunId = id, LeadSessionId = "lead", BaseCommit = "base",
        Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true }],
    };

    private static PlanProposal Plan(params string[] keys) => new()
    {
        Tasks = [.. keys.Select(k => new PlannedTask { Key = k, Title = "Do " + k, AllowedRoleIds = ["writer"], WriteScopes = [k + "/"], Acceptance = [k + " works"] })],
    };

    private static EngineeringTask Of(EngineeringRun run, string key) => run.Tasks.Single(t => t.Key == key);

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    /// <summary>The run as LlamaTree finds it when it starts again: read from disk, and told it was restarted.</summary>
    private static async Task<EngineeringCoordinator> ReopenAsync(EngineeringStore store, int ids)
    {
        var (runs, problems) = store.Load();
        Assert.Empty(problems);
        var coordinator = new EngineeringCoordinator(Assert.Single(runs), Scheduler(ids), save: store.SaveAsync);
        Ok(await coordinator.SendAsync(new Restarted()));
        return coordinator;
    }

    [Fact]
    public async Task A_run_comes_back_as_it_was_saved()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        Assert.Empty(store.Load().Runs);   // no folder yet: nothing, and no error

        await using (var coordinator = new EngineeringCoordinator(NewRun(), Scheduler(), save: store.SaveAsync))
        {
            Ok(await coordinator.SendAsync(new SubmitPlan("p1", 0, Plan("a", "b"))));
            var a = coordinator.Run.Attempt(Of(coordinator.Run, "a").CurrentAttemptId)!;
            Ok(await coordinator.SendAsync(new Acknowledge(a.AttemptId)));
            Ok(await coordinator.SendAsync(new AskQuestion("q1", a.WorkerId, a.AttemptId, "Half days too?")));
        }

        var run = Assert.Single(store.Load().Runs);
        Assert.Equal(("run1", 1, 3, RunPhase.Active), (run.RunId, run.PlanRevision, run.Version, run.Phase));
        Assert.Equal(["a", "b", "", "", ""], run.Tasks.Select(t => t.Key));
        Assert.Equal([WorkStatus.Blocked, WorkStatus.Reserved], run.Tasks.Take(2).Select(t => t.Status));
        Assert.Equal("Half days too?", Assert.Single(run.Questions).Text);
        Assert.Equal(2, run.Operations.Count(o => o.Kind == EngineeringOperation.Launch && o.State == EngineeringOperation.PendingState));
        Assert.Equal("t1", run.Receipt(EngineeringScheduler.Lead, "p1")!.Result.TaskIds!["a"]);   // kept as the lead's, which a worker's "p1" would not be
        // Kept in its own folder, and nothing of it beside the workflows' files.
        Assert.True(File.Exists(Path.Combine(temp.Path, "engineering", "run1", "run.json")));
        Assert.Equal(["engineering"], Directory.EnumerateFileSystemEntries(temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task What_was_under_way_when_llamatree_closed_is_held_and_not_started_twice()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        // LlamaTree closes with the intent to start a's session on disk: started or not, nobody can say.
        await using (var first = new EngineeringCoordinator(NewRun(), Scheduler(), save: store.SaveAsync))
            Ok(await first.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));

        await using var coordinator = await ReopenAsync(store, 100);
        var run = coordinator.Run;
        var (task, was) = (Of(run, "a"), Assert.Single(run.Attempts));

        // Not started a second time by itself: the start isn't pending any more, and the task is held for someone to look.
        Assert.DoesNotContain(run.Operations, o => o.State == EngineeringOperation.PendingState);
        Assert.Equal((WorkStatus.Interrupted, AttemptStatus.Interrupted), (task.Status, was.Status));
        Assert.Equal("LlamaTree closed while it was under way.", task.Note);
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(run));
        // And if that first session did start and now hands in, it isn't taken: its attempt is over.
        Assert.Equal("superseded", (await coordinator.SendAsync(new SubmitResult("s1", was.WorkerId, task.Id, was.AttemptId, was.HandoffId, "done"))).Code);

        // Looked into and released: one new go, with one start.
        Ok(await coordinator.SendAsync(new Release(task.Id, DecisionBinding.Of(coordinator.Run, coordinator.Run.TaskOf(task.Id)!))));
        run = coordinator.Run;
        Assert.Equal(2, run.Attempts.Count);
        Assert.Equal(run.Attempt(Of(run, "a").CurrentAttemptId)!.AttemptId, Assert.Single(run.Operations, o => o.State == EngineeringOperation.PendingState).AttemptId);
        // A second restart on top changes nothing that was settled, and what it holds is on disk.
        Assert.Equal(2, Assert.Single(store.Load().Runs).Attempts.Count);
    }

    [Fact]
    public async Task A_result_handed_in_just_before_llamatree_closed_is_still_in()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        SubmitResult sent;
        EngineeringResult answered;
        await using (var first = new EngineeringCoordinator(NewRun(), Scheduler(), save: store.SaveAsync))
        {
            Ok(await first.SendAsync(new SubmitPlan("p1", 0, Plan("a", "b"))));
            var a = first.Run.Attempt(Of(first.Run, "a").CurrentAttemptId)!;
            sent = new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done");
            answered = Ok(await first.SendAsync(sent));
        }

        await using var coordinator = await ReopenAsync(store, 100);

        // a's result survived the restart; b, which hadn't handed in, is held.
        Assert.Equal([WorkStatus.Submitted, WorkStatus.Interrupted], coordinator.Run.Tasks.Take(2).Select(t => t.Status));
        // The worker never heard back and sends it again: the same answer, and nothing new.
        var again = Ok(await coordinator.SendAsync(sent));
        Assert.Equal((answered.Version, answered.AttemptId), (again.Version, again.AttemptId));
        Assert.Equal(2, coordinator.Run.Attempts.Count);
        // The app can now record what it produced.
        Ok(await WriterHandIn.RecordAsync(coordinator, sent.AttemptId, "commit-a"));
        Assert.Equal(WorkStatus.Accepted, Of(coordinator.Run, "a").Status);
    }

    [Fact]
    public async Task A_save_that_fails_stops_the_change_and_keeps_the_last_one_that_worked()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        await using var coordinator = new EngineeringCoordinator(NewRun(), Scheduler(), save: store.SaveAsync);
        Ok(await coordinator.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
        var a = coordinator.Run.Attempt(Of(coordinator.Run, "a").CurrentAttemptId)!;
        var path = store.PathOf("run1");
        var kept = File.ReadAllText(path);

        // The file can't be replaced while something else holds it open.
        EngineeringResult refused;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            refused = await coordinator.SendAsync(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done"));

        // Windows refuses it always. Elsewhere it depends on how the file is held (.NET keeps to its own locks within
        // one process, the system doesn't): either the save was refused whole, or it went through.
        if (OperatingSystem.IsWindows()) Assert.False(refused.Ok);
        if (!refused.Ok)
        {
            Assert.Equal("not_saved", refused.Code);
            Assert.Equal(WorkStatus.Reserved, Of(coordinator.Run, "a").Status);
            Assert.Equal(kept, File.ReadAllText(path));
            // Sent again once the disk allows it, it's taken: the failure left nothing behind.
            Ok(await coordinator.SendAsync(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done")));
        }
        Assert.Equal(WorkStatus.Submitted, Of(Assert.Single(store.Load().Runs), "a").Status);
        // The one before is beside it, in case this one is ever damaged.
        Assert.True(File.Exists(JsonFile.BackupPath(path)));
    }

    [Fact]
    public async Task A_save_that_fails_just_before_the_change_is_published_lets_no_success_out()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        var fail = false;
        var published = new List<int>();
        await using var coordinator = new EngineeringCoordinator(NewRun(), Scheduler(), save: run => fail ? throw new IOException("disk full") : store.SaveAsync(run));
        coordinator.Committed += run => published.Add(run.Version);
        Ok(await coordinator.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
        var a = coordinator.Run.Attempt(Of(coordinator.Run, "a").CurrentAttemptId)!;
        var before = coordinator.Run;

        fail = true;
        var refused = await coordinator.SendAsync(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done"));

        // Refused, nobody was told it happened, the run is the very one it was, and nothing was noted to be done for it.
        Assert.Equal((false, "not_saved"), (refused.Ok, refused.Code));
        Assert.Equal([1], published);
        Assert.Same(before, coordinator.Run);
        Assert.DoesNotContain(coordinator.Run.Operations, o => o.Kind == EngineeringOperation.Capture);
        Assert.Equal([EngineeringRun.ReceiptKey(EngineeringScheduler.Lead, "p1")], coordinator.Run.Receipts.Keys);   // the plan's, and none for what wasn't kept
        Assert.Equal(WorkStatus.Reserved, Of(Assert.Single(store.Load().Runs), "a").Status);

        // The same request once the disk allows it is taken as new: the failure left no answer behind to be given again.
        fail = false;
        Ok(await coordinator.SendAsync(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done")));
        Assert.Equal([1, 2], published);
        Assert.Single(coordinator.Run.Operations, o => o.Kind == EngineeringOperation.Capture && o.State == EngineeringOperation.PendingState);
    }

    [Fact]
    public async Task Opened_twice_over_what_is_still_to_be_done_is_there_once()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        await using (var first = new EngineeringCoordinator(NewRun(), Scheduler(), save: store.SaveAsync))
        {
            Ok(await first.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
            var a = first.Run.Attempt(Of(first.Run, "a").CurrentAttemptId)!;
            Ok(await first.SendAsync(new OperationDone(first.Run.Operations.Single(o => o.Kind == EngineeringOperation.Launch).OperationId, "session-a")));
            Ok(await first.SendAsync(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done")));
        }

        // LlamaTree closes and opens twice with a's result handed in and not yet recorded.
        await using (await ReopenAsync(store, 100)) { }
        await using var coordinator = await ReopenAsync(store, 200);

        var pending = Assert.Single(coordinator.Run.Operations, o => o.State == EngineeringOperation.PendingState);
        var task = Of(coordinator.Run, "a");
        Assert.Equal((EngineeringOperation.Capture, task.CurrentAttemptId, task.Id, 1), (pending.Kind, pending.AttemptId, pending.TaskId, pending.PlanRevision));
        Assert.Equal(WorkStatus.Submitted, task.Status);
        Assert.Single(coordinator.Run.Attempts);
    }

    [Fact]
    public async Task A_request_sent_again_is_answered_as_before_with_nothing_saved_and_nobody_told()
    {
        var (saves, told) = (0, 0);
        await using var coordinator = new EngineeringCoordinator(NewRun(), Scheduler(), save: _ => { saves++; return Task.CompletedTask; });
        coordinator.Committed += _ => told++;
        var first = Ok(await coordinator.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
        var run = coordinator.Run;

        var again = Ok(await coordinator.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));

        Assert.Equal((1, 1), (saves, told));
        Assert.Same(run, coordinator.Run);
        Assert.Equal((first.Version, true, false), (again.Version, again.Replayed, first.Replayed));
        Assert.Equal(first.TaskIds, again.TaskIds);
        // A positive control: a request that is new is saved and told as ever.
        Ok(await coordinator.SendAsync(new Pause()));
        Assert.Equal((2, 2), (saves, told));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_go_at_landing_left_unfinished_when_llamatree_closed_is_failed_with_the_reason_before_anything_is_offered(bool finished)
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        var (s, run) = EngineeringLandingTests.Verified();
        await using (var coordinator = new EngineeringCoordinator(run, s, save: store.SaveAsync))
        {
            // One go was prepared and kept; the branch moved, and a second was begun.
            Ok(await coordinator.SendAsync(new OfferLanding("l1", "candidate", "main", "tip1")));
            Ok(await coordinator.SendAsync(new RecordLanding(EngineeringLandingTests.Made("l1", "tip1"), [EngineeringLandingTests.Checked("l1")])));
            Ok(await coordinator.SendAsync(new OfferLanding("l2", "candidate", "main", "tip2")));
            // LlamaTree closes with it still out; or, beside that, once it was kept too.
            if (finished) Ok(await coordinator.SendAsync(new RecordLanding(EngineeringLandingTests.Made("l2", "tip2"), [EngineeringLandingTests.Checked("l2")])));
        }

        var (found, problems) = store.Load();
        Assert.Empty(problems);
        var loaded = Assert.Single(found);
        // As it is read, before anyone has told it that LlamaTree started again: nothing of the first go is offered either way.
        Assert.DoesNotContain("landed-l1", EngineeringBoard.Page(loaded)["take"]!["landing"]!.ToJsonString());
        Assert.Equal(finished, EngineeringBoard.Page(loaded)["take"]!["withheld"] == null);

        var reopened = await ReopenAsync(store, 100);
        var now = reopened.Run;
        var page = EngineeringBoard.Page(now);
        var record = EngineeringRecord.Build(now, _ => null, T0);
        var surfaces = new[] { page.ToJsonString(), EngineeringBoard.Panel(now).ToJsonString(), LlamaTree.Panels.EngineeringTools.View(now, "lead").ToJsonString(), record.ToJsonString(), EngineeringRecord.Text(record) };
        Assert.All(surfaces, t => Assert.DoesNotContain(EngineeringBoard.Take("landed-l1"), t));
        if (finished)
        {
            Assert.Equal(EngineeringLanding.Done, now.Landings[^1].State);
            Assert.All(surfaces, t => Assert.Contains(EngineeringBoard.Take("landed-l2"), t));
            Assert.Null(page["take"]!["withheld"]);
        }
        else
        {
            Assert.Equal((EngineeringLanding.Failed, null), (now.Landings[^1].State, now.Landings[^1].Commit));
            Assert.Contains("LlamaTree closed", now.Landings[^1].Note);
            Assert.Null(page["take"]!["command"]);
            Assert.NotNull(page["take"]!["withheld"]);
            Assert.Contains("LlamaTree closed", page["take"]!["landing"]!["note"]!.GetValue<string>());
            // And a result that comes in for it after all is late.
            Assert.Equal("late_landing", (await reopened.SendAsync(new RecordLanding(EngineeringLandingTests.Made("l2", "tip2"), []))).Code);
        }
        // Told once more that it started again, nothing more changes.
        var version = reopened.Run.Landings.Count;
        Ok(await reopened.SendAsync(new Restarted()));
        Assert.Equal((version, now.Landings[^1].State), (reopened.Run.Landings.Count, reopened.Run.Landings[^1].State));
        await reopened.DisposeAsync();
    }

    [Fact]
    public async Task A_run_a_newer_llamatree_saved_while_this_one_was_opening_it_is_held_and_left_exactly_as_it_is()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        var (_, run) = EngineeringLandingTests.Verified();
        store.Save(run);
        var path = store.PathOf("run1");
        // Read by this LlamaTree; then a newer one writes it in its own format, before this one has saved anything.
        var written = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        written["schemaVersion"] = EngineeringRun.CurrentSchema + 1;
        var theirs = written.ToJsonString();
        var attached = 0;
        var runs = new EngineeringRuns(temp.Path, attach: _ => attached++, save: r =>
        {
            File.WriteAllText(path, theirs);
            return store.SaveAsync(r);
        });

        Assert.Contains("newer LlamaTree", Assert.Single(await runs.OpenAsync()));
        Assert.Contains("newer LlamaTree", runs.HeldOf("run1"));
        Assert.Contains("newer LlamaTree", await runs.RecoverAsync("run1"));
        Assert.Equal((0, false), (attached, (await runs.Of("run1")!.SendAsync(new Pause())).Ok));
        Assert.Equal(theirs, File.ReadAllText(path));   // theirs, to the letter
        Assert.Equal("run1", Assert.Single(runs.All).RunId);   // and still known here, as held
    }

    [Fact]
    public void A_run_from_a_newer_llamatree_is_left_exactly_as_it_is()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        store.Save(NewRun("mine"));
        var path = store.PathOf("theirs");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var newer = """{ "schemaVersion": 99, "runId": "theirs", "tasks": [ { "shape": "something this version has never heard of" } ] }""";
        File.WriteAllText(path, newer);

        var (runs, problems) = store.Load();

        Assert.Equal("mine", Assert.Single(runs).RunId);
        Assert.Contains("theirs", Assert.Single(problems));
        Assert.Contains("newer LlamaTree", problems[0]);
        // Not opened, not moved aside, and not saved over, whoever tries.
        var ex = Assert.Throws<InvalidOperationException>(() => store.Save(NewRun("theirs")));
        Assert.Contains("newer LlamaTree", ex.Message);
        Assert.Equal(newer, File.ReadAllText(path));
        Assert.Equal(["run.json"], Directory.EnumerateFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName));
    }

    [Fact]
    public void A_damaged_run_file_is_set_aside_and_the_one_before_it_used()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        var run = NewRun();
        run.Goal = "first";
        store.Save(run);
        run.Goal = "second";
        store.Save(run);   // "first" is now the backup
        var path = store.PathOf("run1");
        File.WriteAllText(path, "{ \"runId\": \"run1\", \"tasks\": [ cut short");

        var (runs, problems) = store.Load();

        Assert.Empty(problems);
        Assert.Equal("first", Assert.Single(runs).Goal);
        Assert.Contains(Directory.EnumerateFiles(Path.GetDirectoryName(path)!), f => Path.GetFileName(f).StartsWith("run.json.corrupt-"));
        // Other things in the folder aren't runs, and a name that isn't an id is nobody's.
        Directory.CreateDirectory(Path.Combine(temp.Path, "engineering", "not a run!"));
        Directory.CreateDirectory(Path.Combine(temp.Path, "engineering", "empty"));
        Assert.Single(store.Load().Runs);
        Assert.Throws<ArgumentException>(() => store.Save(NewRun("../outside")));
    }

    [Fact]
    public void An_artifact_is_kept_whole_under_an_id_and_read_only_by_it()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);

        var id = store.WriteArtifact("run1", "12 tests passed\n0 failed\n");
        var big = store.WriteArtifact("run1", new string('x', EngineeringStore.MaxArtifact + 500));

        Assert.Equal("12 tests passed\n0 failed\n", store.ReadArtifact("run1", id));
        Assert.Contains("[cut here: the first", store.ReadArtifact("run1", big));
        Assert.Null(store.ReadArtifact("run1", "no-such"));
        Assert.Null(store.ReadArtifact("run2", id));                       // another run's isn't this one's
        Assert.Null(store.ReadArtifact("run1", "../run.json"));            // an id is an id, not a path
        Assert.Throws<ArgumentException>(() => store.ReadArtifact("..", id));
        Assert.DoesNotContain(Directory.EnumerateFiles(Path.Combine(temp.Path, "engineering", "run1", "artifacts")), f => f.EndsWith(".tmp"));
    }
}
