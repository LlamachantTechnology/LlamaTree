using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Relay;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// Engineering runs: a run is never left waiting on LlamaTree itself with nothing under way, and a failed check is sent
/// back to be mended only on the strength of what that very go at the checks found. Each test here is about a way a
/// run came to rest for good, or had a writer mend the wrong thing, in the preview as first proposed (#244).
/// </summary>
public class EngineeringStrandedRunTests
{
    private static readonly DateTime T0 = new(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);

    // ---------------------------------------------------------------- the rules alone: no session, file or clock

    private static EngineeringScheduler Scheduler()
    {
        var (n, h) = (0, 0);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    private static PlannedTask Planned(string key, int priority = 0) => new()
    {
        Key = key, Title = "Do " + key, AllowedRoleIds = ["writer"], DependsOn = [], WriteScopes = [key + "/"], Acceptance = [key + " works"], Priority = priority,
    };

    private static PlanProposal Plan(params PlannedTask[] tasks) => new() { Tasks = [.. tasks] };

    private static EngineeringTask Kind(EngineeringRun run, string kind) => run.Tasks.Single(t => t.Kind == kind);
    private static EngineeringAttempt Now(EngineeringRun run, EngineeringTask task) => run.Attempt(task.CurrentAttemptId)!;

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static int request;
    private static string Id() => "r" + Interlocked.Increment(ref request);

    /// <summary>What the "Tests" checks came to on the candidate a go at them was given, stamped as <see cref="CheckRunner"/> stamps it: with the plan the checks began under.</summary>
    private static EngineeringEvidence Evidence(EngineeringRun began, EngineeringAttempt checks, string outcome = CheckOutcome.Passed, string? note = null) => new()
    {
        EvidenceId = Id(), RunId = began.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "tests", ProfileVersion = 2, CandidateCommit = checks.InputCommits[0], TreeId = "tree-of-" + checks.InputCommits[0],
        PlanRevision = began.PlanRevision, EnvironmentId = "here", Outcome = outcome, Note = note,
    };

    /// <summary>
    /// The same, for checks that must run tests and did, each test known by name, held against a starting commit that
    /// passed: what a result has to have, with a clean review, to be called verified. (Passing checks with no step in
    /// them, as <see cref="Evidence"/> has for the tests of the run's course, show nothing of the result and verify none.)
    /// </summary>
    private static EngineeringEvidence Tested(EngineeringRun run, EngineeringAttempt checks)
    {
        run.Checks[0].Steps = [new CheckStep { Id = "c1", Executable = "dotnet", Arguments = ["test"], Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/*.trx" }];
        run.Preflight = new EngineeringPreflight { Id = "pre1", Checks = [new PreflightCheck { ProfileId = "tests", ProfileVersion = 2, Outcome = CheckOutcome.Passed }] };
        var evidence = Evidence(run, checks);
        evidence.BaselineId = "pre1";
        evidence.Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 3, Failed = 0, Counted = Counting.Report, NamesRef = "names1", Outcome = StepOutcome.Passed, Origin = SeenStrictly.Origin() }];
        return evidence;
    }

    /// <summary>A run of two pieces, taken as far as its candidate: the checks are running and the review is given out.</summary>
    /// <param name="fixes">How many times the candidate is sent back to be mended by itself.</param>
    private static (EngineeringScheduler, EngineeringRun) AtCandidate(int fixes = 0)
    {
        var s = Scheduler();
        var run = new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base",
            Limits = new EngineeringLimits { MaxActive = 2, FixRounds = fixes },
            Checks = [new CheckProfile { Id = "tests", Name = "Tests", Version = 2 }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true }],
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("b"))), T0));
        foreach (var key in new[] { "a", "b" })
        {
            var (t, a) = (run.Tasks.Single(x => x.Key == key), Now(run, run.Tasks.Single(x => x.Key == key)));
            Ok(s.Apply(run, new Acknowledge(a.AttemptId), T0));
            Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0));
            Ok(WriterHandIn.Record(s, run, a.AttemptId, "commit-" + key, T0));
        }
        Ok(s.Apply(run, new Capture(Now(run, Kind(run, TaskKind.Integration)).AttemptId, "candidate"), T0));
        Assert.Equal(AttemptStatus.Running, Now(run, Kind(run, TaskKind.Verification)).Status);
        return (s, run);
    }

    private static void Review(EngineeringScheduler s, EngineeringRun run, string verdict)
    {
        var (review, r) = (Kind(run, TaskKind.Review), Now(run, Kind(run, TaskKind.Review)));
        SeenStrictly.Held(r);
        Ok(s.Apply(run, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all.", verdict), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null), T0));
    }

    [Fact]
    public void A_result_of_checks_that_began_before_the_plan_was_reordered_still_counts()
    {
        var (s, run) = AtCandidate();
        var go = Now(run, Kind(run, TaskKind.Verification));
        var evidence = Evidence(run, go);   // the checks are under way, begun under the plan as it stands

        // Meanwhile the lead gives the same plan with one priority changed. Every piece is in: nothing waits to be
        // reordered, and the candidate is what it was. Taken or refused as no change, as the coordinator would keep it.
        var reordered = run.Copy();
        if (s.Apply(reordered, new SubmitPlan("p2", run.PlanRevision, Plan(Planned("a"), Planned("b", priority: 5))), T0).Ok) run = reordered;
        Assert.Equal((go.AttemptId, AttemptStatus.Running), (Kind(run, TaskKind.Verification).CurrentAttemptId, Now(run, Kind(run, TaskKind.Verification)).Status));

        // The checks finish, passing, on the very candidate they were given.
        var recorded = s.Apply(run, new RecordChecks(go.AttemptId, [evidence]), T0);
        Assert.True(recorded.Ok, $"The checks passed on the very candidate, and their result was refused ({recorded.Code}): {recorded.Message}");
        Review(s, run, "clean");
        Assert.Equal(RunStatus.Verified, EngineeringScheduler.Status(run));
    }

    [Fact]
    public void Checks_that_couldnt_be_run_arent_sent_to_a_writer_to_mend()
    {
        var (s, run) = AtCandidate(fixes: 2);
        Review(s, run, "clean");
        var go = Now(run, Kind(run, TaskKind.Verification));

        // Nothing was found wrong with the candidate: a tool the checks need isn't on this machine.
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [Evidence(run, go, CheckOutcome.Incomplete, "\"dotnet\" isn't installed here, or isn't on the path.")]), T0));

        // Not a pass, and not the candidate's doing either: the person's to settle, with no mending round spent on it.
        Assert.False(run.Tasks.Any(t => t.Kind == TaskKind.Fix), "A writer was asked to mend the candidate because a tool was missing: " + run.Tasks.LastOrDefault(t => t.Kind == TaskKind.Fix)?.Acceptance.FirstOrDefault());
        Assert.Equal((0, RunStatus.NeedsDecision), (run.FixRound, EngineeringScheduler.Status(run)));
    }

    [Fact]
    public void A_go_at_the_checks_that_left_no_result_isnt_decided_by_an_earlier_one()
    {
        var (s, run) = AtCandidate(fixes: 2);
        var checks = Kind(run, TaskKind.Verification);

        // The checks fail while the review is still out, so nothing is mended yet; the person has them run again.
        Ok(s.Apply(run, new RecordChecks(Now(run, checks).AttemptId, [Evidence(run, Now(run, checks), CheckOutcome.Failed, "\"dotnet test\" failed (exit code 1).")]), T0));
        Assert.Equal(0, run.FixRound);
        Ok(s.Apply(run, new Retry(checks.Id, DecisionBinding.Of(run, checks)), T0));
        var second = Now(run, checks);
        Review(s, run, "clean");

        // The second go ends with nothing recorded: LlamaTree's own trouble, which says nothing about the candidate.
        Ok(s.Apply(run, new Fail(second.AttemptId, "LlamaTree couldn't carry out a step for it: there is not enough space on the disk."), T0));

        Assert.False(run.Tasks.Any(t => t.Kind == TaskKind.Fix), "A writer was asked to mend the candidate for: " + run.Tasks.LastOrDefault(t => t.Kind == TaskKind.Fix)?.Acceptance.FirstOrDefault());
        Assert.Equal((0, RunStatus.NeedsDecision), (run.FixRound, EngineeringScheduler.Status(run)));
    }

    [Fact]
    public void A_run_kept_with_a_task_waiting_on_nothing_is_given_a_way_on_when_LlamaTree_reopens()
    {
        // As an earlier build could leave it: the checks marked as carried out, with their result never kept.
        var (s, run) = AtCandidate();
        var checks = Kind(run, TaskKind.Verification);
        foreach (var op in run.Operations.Where(o => o.AttemptId == checks.CurrentAttemptId)) op.State = EngineeringOperation.Done;

        Ok(s.Apply(run, new Restarted(), T0));

        Assert.Equal(WorkStatus.Failed, checks.Status);
        Assert.Contains("couldn't record", checks.Note);
        Assert.Equal("retry", EngineeringBoard.Again(run, checks));   // the person can have them run again
        // And what was properly under way, with its step still noted, is left to be carried out.
        var (s2, run2) = AtCandidate();
        Ok(s2.Apply(run2, new Restarted(), T0));
        Assert.Equal(AttemptStatus.Running, Now(run2, Kind(run2, TaskKind.Verification)).Status);
    }

    // ---------------------------------------------------------------- a run that can't be saved when it is opened again

    /// <summary>
    /// LlamaTree starts again and can't save that it has (or, beside it, can): the run is held as it was kept, with its
    /// sessions still its own, nothing to decide and nothing given out, until saving works; then it is opened as any
    /// run is, and what carries out its work is attached to it once, however many asked.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_run_whose_reopening_cant_be_saved_is_held_with_its_sessions_still_its_own_until_it_can_be(bool fails)
    {
        using var data = new TempFolder();
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        var store = new EngineeringStore(data.Path);
        // As LlamaTree closed: one task at work in a session, the other failed and waiting for the person.
        var s = Scheduler();
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Limits = new EngineeringLimits { MaxActive = 2, FixRounds = 0 },
            Checks = [new CheckProfile { Id = "tests", Name = "Tests", Version = 2 }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }],
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("b"))), T0));
        foreach (var op in run.Operations.Where(o => o.Kind == EngineeringOperation.Launch).ToList())
            Ok(s.Apply(run, new OperationDone(op.OperationId, "session-" + run.TaskOf(run.Attempt(op.AttemptId)!.TaskId)!.Key), T0));
        var (a, b) = (run.Tasks.Single(t => t.Key == "a"), run.Tasks.Single(t => t.Key == "b"));
        Ok(s.Apply(run, new Acknowledge(Now(run, a).AttemptId), T0));
        Ok(s.Apply(run, new Acknowledge(Now(run, b).AttemptId), T0));
        Ok(s.Apply(run, new Fail(Now(run, b).AttemptId, "Its session ended."), T0));
        Assert.Equal((WorkStatus.Running, WorkStatus.Failed), (a.Status, b.Status));
        store.Save(run);
        var kept = File.ReadAllText(store.PathOf("run1"));

        var refuse = fails;
        var attached = new ConcurrentQueue<string>();
        var runs = new EngineeringRuns(data.Path, attach: c => attached.Enqueue(c.Run.RunId),
            save: r => refuse ? Task.FromException(new IOException("The disk is full.")) : store.SaveAsync(r));
        var problems = await runs.OpenAsync();
        var coordinator = runs.Of("run1")!;
        JsonNode Row(JsonObject page, string id) => page["tasks"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == id)!;

        if (!fails)
        {
            // The same run with a save that works: opened, what was at work held for the person, and each control there.
            Assert.Empty(problems);
            Assert.Null(runs.HeldOf("run1"));
            Assert.Equal(["run1"], attached);
            var open = runs.PageOf(coordinator.Run);
            Assert.Null(open["quarantined"]);
            Assert.Equal(("release", "retry"), (Row(open, a.Id)["again"]!.GetValue<string>(), Row(open, b.Id)["again"]!.GetValue<string>()));
            Ok(await coordinator.SendAsync(new Pause()));
            return;
        }

        // Said, where the app's log and the person will see it.
        Assert.Contains("The disk is full.", Assert.Single(problems));
        Assert.Contains("The disk is full.", runs.HeldOf("run1"));
        Assert.Empty(attached);   // nothing carries out its work
        // Its sessions are still its own: not free for another team, and not anyone's to drive.
        Assert.Equal(("run1", "run1"), (runs.RunOf("session-a")?.RunId, runs.RunOf("lead")?.RunId));
        Assert.True(runs.Working("session-a"));
        Assert.NotNull(runs.Refusal("someone", "send_prompt", "session-a"));
        Assert.Contains("leading an engineering run", runs.WhyNotWorkflow("lead"));
        // Shown with the problem and with nothing to press: what it shows of its tasks is as it was kept, which nobody has looked at.
        var page = runs.PageOf(coordinator.Run);
        Assert.Contains("The disk is full.", page["quarantined"]!.GetValue<string>());
        Assert.All(page["tasks"]!.AsArray(), t => Assert.Equal((null, false), (t!["again"]?.GetValue<string>(), t["canAccept"]!.GetValue<bool>())));
        Assert.Equal((false, false), (page["canFix"]!.GetValue<bool>(), page["needsYou"]!.GetValue<bool>()));
        Assert.Null(page["take"]);
        var panel = runs.PanelOf(coordinator.Run);
        Assert.Contains("The disk is full.", panel.ToJsonString());
        Assert.Equal("Held", panel["badge"]!["text"]!.GetValue<string>());

        // Nothing is given out and nothing decided, also once the disk is well: not until the run has been opened properly.
        refuse = false;
        var free = coordinator.Run.Workers.First(w => w.SessionId == "session-b");
        foreach (var command in new EngineeringCommand[] { new Pause(), new Cancel(), new Tick(), new Retry(b.Id, DecisionBinding.Of(coordinator.Run, coordinator.Run.TaskOf(b.Id)!)), new ClaimTask("c1", free.Id, b.Id) })
            Assert.Equal((false, EngineeringCoordinator.Quarantined), ((await coordinator.SendAsync(command)).Ok, (await coordinator.SendAsync(command)).Code));
        var mcp = new PanelMcp(new PanelStore(data.File("panels.json")), engineering: runs);
        async Task<(bool Refused, string Text)> CallAsync(string session, string tool, object args)
        {
            var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonSerializer.SerializeToNode(args) } };
            var reply = (await mcp.HandleAsync(session, JsonDocument.Parse(message.ToJsonString()).RootElement, default))!;
            return (reply["result"]!["isError"]!.GetValue<bool>(), reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
        }
        var told = JsonNode.Parse((await CallAsync("lead", "engineering_status", new { })).Text)!;
        Assert.Contains("The disk is full.", told["held"]!.GetValue<string>());
        Assert.Contains("held", told["next"]!.GetValue<string>());
        var at = Now(coordinator.Run, coordinator.Run.TaskOf(a.Id)!);
        var handIn = await CallAsync("session-a", "engineering_submit", new { requestId = "s1", taskId = a.Id, attemptId = at.AttemptId, handoffId = at.HandoffId, summary = "Done." });
        Assert.True(handIn.Refused);
        Assert.StartsWith(EngineeringCoordinator.Quarantined, handIn.Text);
        Assert.Equal(kept, File.ReadAllText(store.PathOf("run1")));   // the run on disk: exactly as it was kept
        Assert.Equal(AttemptStatus.Running, Now(coordinator.Run, coordinator.Run.TaskOf(a.Id)!).Status);

        // Tried again while saving still fails: held still, and said why.
        refuse = true;
        Assert.Contains("The disk is full.", await runs.RecoverAsync("run1"));
        Assert.Empty(attached);
        Assert.NotNull(runs.HeldOf("run1"));

        // Saving works again, and it is tried from several sides at once (the person, and the clock): opened once.
        refuse = false;
        var tries = await Task.WhenAll(Task.Run(() => runs.RecoverAsync("run1")), Task.Run(() => runs.RecoverAsync("run1")), Task.Run(async () => { await runs.TickAsync(T0); return (string?)null; }));
        Assert.All(tries, Assert.Null);
        Assert.Null(await runs.RecoverAsync("run1"));
        Assert.Equal(["run1"], attached);
        Assert.Null(runs.HeldOf("run1"));
        // And it is as any run opened again: what was at work is held for the person, who has each control back.
        var opened = runs.PageOf(coordinator.Run);
        Assert.Null(opened["quarantined"]);
        Assert.Equal(("release", "retry"), (Row(opened, a.Id)["again"]!.GetValue<string>(), Row(opened, b.Id)["again"]!.GetValue<string>()));
        Assert.Equal(AttemptStatus.Interrupted, Now(coordinator.Run, coordinator.Run.TaskOf(a.Id)!).Status);
        Ok(await coordinator.SendAsync(new Pause()));
    }

    // ---------------------------------------------------------------- what the person is given to take

    [Fact]
    public void A_verified_result_is_taken_by_its_full_id_and_only_as_it_is()
    {
        var (s, run) = AtCandidate();
        Assert.Null(EngineeringBoard.Result(run));   // nothing to take while it's being checked
        var go = Now(run, Kind(run, TaskKind.Verification));
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [Tested(run, go)]), T0));
        Review(s, run, "clean");
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(run).Label);

        var result = EngineeringBoard.Result(run)!.Value;
        Assert.Equal(("candidate", "tree-of-candidate"), (result.Commit, result.Tree));
        Assert.Empty(result.Accepted);
        // A plain merge would combine it with whatever the branch has become, which nobody checked.
        Assert.Equal("git merge --ff-only candidate", EngineeringBoard.Take(result.Commit));
        var page = EngineeringBoard.Page(run);
        Assert.Equal(("git merge --ff-only candidate", "tree-of-candidate"), (page["take"]!["command"]!.GetValue<string>(), page["take"]!["tree"]!.GetValue<string>()));
        var panel = EngineeringBoard.Panel(run).ToJsonString();
        Assert.Contains("Verified.", panel);
        Assert.Contains("git merge --ff-only candidate", panel);
        Assert.Contains("tree-of-candidate", panel);
    }

    [Fact]
    public void A_runs_record_says_what_was_checked_and_a_tree_can_be_held_against_it()
    {
        var (s, run) = AtCandidate();
        var go = Now(run, Kind(run, TaskKind.Verification));
        var passed = Tested(run, go);
        passed.LogRef = "log1";
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [passed]), T0));
        Review(s, run, "clean");
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(run).Label);
        Ok(s.Apply(run, new OfferLanding("l1", "candidate", "main", "tip"), T0));
        Ok(s.Apply(run, new RecordLanding(new EngineeringLanding { Id = "l1", Tip = "tip", Result = "candidate", Commit = "landed", Tree = "tree-landed", Outcome = LandingOutcome.Passed, Note = "Passes.", At = T0 },
            [new EngineeringEvidence { EvidenceId = Id(), RunId = run.RunId, Purpose = CheckPurpose.Landing, ProfileId = "tests", ProfileVersion = 2, CandidateCommit = "landed", TreeId = "tree-landed", PlanRevision = run.PlanRevision, Outcome = CheckOutcome.Passed, Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 3, Failed = 0, Counted = Counting.Report, NamesRef = "names2", Outcome = StepOutcome.Passed }] }]), T0));
        // While that is the one to take, the record holds its tree, and says what it is called as a label. (Called verified here as a review of it would have had it.)
        run.Landings[0].Label = ResultLabel.Verified;
        var offered = System.Text.Json.Nodes.JsonNode.Parse(EngineeringRecord.Build(run, _ => null, T0).ToJsonString())!;
        Assert.Equal((true, ResultLabel.Verified, null), (offered["landings"]![0]!["current"]!.GetValue<bool>(), offered["landings"]![0]!["label"]?.GetValue<string>(), offered["landings"]![0]!["wasCalled"]?.GetValue<string>()));
        Assert.Null(EngineeringRecord.Holds(offered, "tree-landed"));
        Assert.Contains("  - Called verified.\n", EngineeringRecord.Text(offered.AsObject()));
        Ok(s.Apply(run, new OfferLanding("l2", "candidate", "main", "tip2"), T0));
        Ok(s.Apply(run, new RecordLanding(new EngineeringLanding { Id = "l2", Tip = "tip2", Result = "candidate", Commit = "landed2", Tree = "tree-bad", Outcome = LandingOutcome.NotPassed, Note = "Fails.", At = T0 }, []), T0));

        var record = EngineeringRecord.Build(run, reference => reference == "log1" ? "sum 10\n" : null, T0);
        Assert.Equal((true, "candidate", "tree-of-candidate", "base"),
            (record["verified"]!.GetValue<bool>(), record["result"]!["commit"]!.GetValue<string>(), record["result"]!["tree"]!.GetValue<string>(), record["startedFrom"]!.GetValue<string>()));
        Assert.StartsWith("sha256:", record["goes"]![0]!["output"]!.GetValue<string>());
        Assert.Equal("clean", record["reviews"]![0]!["verdict"]!.GetValue<string>());

        // Read back as someone else would have it: only trees it says were checked and passed are held.
        var read = System.Text.Json.Nodes.JsonNode.Parse(record.ToJsonString())!;
        Assert.Null(EngineeringRecord.Holds(read, "tree-of-candidate"));
        // What an earlier check against the branch passed on isn't what the record offers any more (a later one failed):
        // it is history, said as that, and not held as a tree to have. Nor is what it was called then a label now.
        Assert.Equal(EngineeringRecord.Historical, EngineeringRecord.Holds(read, "tree-landed"));
        Assert.Equal((false, null, ResultLabel.Verified), (read["landings"]![0]!["current"]!.GetValue<bool>(), read["landings"]![0]!["label"]?.GetValue<string>(), read["landings"]![0]!["wasCalled"]?.GetValue<string>()));
        Assert.DoesNotContain("\"label\":\"verified\"", read["landings"]!.ToJsonString());
        Assert.Contains("It was called verified at the time, which says nothing of what to take now.", EngineeringRecord.Text(record));
        Assert.DoesNotContain("Called verified.", EngineeringRecord.Text(record));
        Assert.NotNull(EngineeringRecord.Holds(read, "tree-bad"));
        Assert.NotNull(EngineeringRecord.Holds(read, "some-other-tree"));

        // The last check against the branch found the combination doesn't pass: the record gives no command, the result's
        // own included (that is what the check ruled out), and says why.
        var text = EngineeringRecord.Text(record);
        Assert.DoesNotContain("git merge --ff-only", text);
        Assert.DoesNotContain("git merge --ff-only", record.ToJsonString());
        Assert.Null(record["result"]!["take"]);
        Assert.Contains("Fails.", record["result"]!["takeWithheld"]!.GetValue<string>());
        Assert.Contains("Fails.", text);
        Assert.Contains("git rev-parse <branch>^{tree}", text);
        Assert.Contains("tree-of-candidate", text);
    }

    [Fact]
    public void A_result_accepted_as_it_is_can_be_taken_too_and_isnt_called_verified()
    {
        var (s, run) = AtCandidate();
        var checks = Kind(run, TaskKind.Verification);
        Ok(s.Apply(run, new RecordChecks(Now(run, checks).AttemptId, [Evidence(run, Now(run, checks), CheckOutcome.Failed, "1 test failed.")]), T0));
        Review(s, run, "clean");
        Assert.Null(EngineeringBoard.Result(run));   // a failed check nobody has accepted is nothing to take
        Ok(s.Apply(run, new AcceptException(checks.Id, "Known flaky test.", DecisionBinding.Of(run, checks)), T0));
        Assert.Equal(RunStatus.AcceptedWithException, EngineeringScheduler.Status(run));

        var result = EngineeringBoard.Result(run)!.Value;
        Assert.Equal("candidate", result.Commit);
        Assert.Contains("Known flaky test.", Assert.Single(result.Accepted));
        var panel = EngineeringBoard.Panel(run).ToJsonString();
        Assert.Contains("Not verified: accepted as it is.", panel);
        Assert.Contains("Known flaky test.", panel);
        Assert.Contains("git merge --ff-only candidate", panel);
        Assert.Single(EngineeringBoard.Page(run)["take"]!["accepted"]!.AsArray());
        // Its record says so too, and its tree isn't held as verified.
        var record = EngineeringRecord.Build(run, _ => null, T0);
        Assert.False(record["verified"]!.GetValue<bool>());
        Assert.Contains("accepted as it is and not verified", EngineeringRecord.Holds(record, record["result"]!["tree"]!.GetValue<string>()));
    }

    // ---------------------------------------------------------------- carried out: real Git, real checks, the agents played

    /// <summary>The workers' sessions: nothing runs, the test does what an agent would.</summary>
    private sealed class Sessions : IWorkerSessions
    {
        public readonly ConcurrentQueue<string> Started = new();
        public readonly ConcurrentQueue<string> Stopped = new();
        private int n;

        public async Task<string> StartAsync(string lead, string name, string command, string brief, string directory, SessionWork work, Func<string, Task> bound)
        {
            var id = "s" + Interlocked.Increment(ref n);
            await bound(id);
            Started.Enqueue(id);
            return id;
        }

        public void Stop(string lead, string session) => Stopped.Enqueue(session);
        public bool Running(string session) => Started.Contains(session) && !Stopped.Contains(session);
        public void Prompt(string session, string text) { }
    }

    /// <summary>A run in a repository of its own, whose saves can be made to fail once: as a file another program holds open for a moment makes one fail.</summary>
    private sealed class Fixture : IAsyncDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly TempFolder Data = new();
        public readonly Sessions Sessions = new();
        public EngineeringCoordinator Coordinator;
        public EngineeringDispatch Dispatch;
        private readonly EngineeringStore store;
        private Func<EngineeringRun, bool>? failOnce, failFrom, failWhile;
        private volatile bool failing;
        private int failed;

        /// <param name="check">The run's one check, when it isn't to be the rule that a + b stays at 10 or less.</param>
        public readonly ConcurrentQueue<string?> Told = new();

        public Fixture(CheckStep? check = null)
        {
            Repo.Commit(("a.txt", "4\n"), ("b.txt", "4\n"),
                ("rule.cmd", "@echo off\r\nset /p A=<a.txt\r\nset /p B=<b.txt\r\nset /a S=A+B\r\necho sum %S%\r\nif %S% GTR 10 exit /b 1\r\n"),
                ("rule.sh", "S=$(( $(cat a.txt) + $(cat b.txt) ))\necho \"sum $S\"\n[ \"$S\" -le 10 ] || exit 1\n"));
            store = new EngineeringStore(Data.Path);
            var run = new EngineeringRun
            {
                RunId = "run1", LeadSessionId = "lead", RepoIdentity = Repo.Root, BaseCommit = Repo.Git("rev-parse", "HEAD").Trim(), Goal = "Raise a and b, keeping a + b at 10 or less.",
                Limits = new EngineeringLimits { FixRounds = 0 },
                Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
                Checks = [new CheckProfile
                {
                    Id = "rule", Name = "Rule",
                    Steps = [check ?? (OperatingSystem.IsWindows() ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\rule.cmd"] } : new CheckStep { Executable = "sh", Arguments = ["rule.sh"] })],
                }],
            };
            store.Save(run);
            Coordinator = new EngineeringCoordinator(run, new EngineeringScheduler(), save: next =>
            {
                if (Volatile.Read(ref failWhile)?.Invoke(next) == true) { Interlocked.Increment(ref failed); throw new IOException("There is not enough space on the disk."); }
                if (failing || Volatile.Read(ref failFrom)?.Invoke(next) == true) failing = true;
                else if (!(Volatile.Read(ref failOnce) is { } so && so(next) && Interlocked.CompareExchange(ref failOnce, null, so) == so)) return store.SaveAsync(next);
                Interlocked.Increment(ref failed);
                throw new IOException("The process cannot access the file because it is being used by another process.");
            });
            Dispatch = new EngineeringDispatch(Coordinator, Sessions, new GitWorkspaces(), new TeamSnapshots(), new CheckRunner(store), Told.Enqueue);
            Dispatch.Attach();
        }

        /// <summary>
        /// LlamaTree closes and starts again, with a disk it can write to: the run is read back as it was last saved,
        /// what was under way is held (<see cref="Restarted"/>), and what was noted to be done is carried out.
        /// </summary>
        public async Task ReopenAsync()
        {
            await Coordinator.DisposeAsync();
            var (runs, problems) = store.Load();
            Assert.True(problems.Count == 0 && runs.Count == 1, string.Join(" ", problems));
            Coordinator = new EngineeringCoordinator(runs[0], new EngineeringScheduler(), save: store.SaveAsync);
            var held = await Coordinator.SendAsync(new Restarted());
            Assert.True(held.Ok, held.Message);
            Dispatch = new EngineeringDispatch(Coordinator, Sessions, new GitWorkspaces(), new TeamSnapshots(), new CheckRunner(store));
            Dispatch.Attach();
        }

        public EngineeringRun Run => Coordinator.Run;
        public EngineeringTask Task(string key) => Run.Tasks.Single(t => t.Key == key);
        public EngineeringTask Kind(string kind) => Run.Tasks.Last(t => t.Kind == kind);

        /// <summary>The first save of a run that <paramref name="so"/> is true of fails, once; every save after it works.</summary>
        public void FailTheSaveWhere(Func<EngineeringRun, bool> so) => Volatile.Write(ref failOnce, so);

        /// <summary>From the first save of a run that <paramref name="so"/> is true of, no save works, until LlamaTree is reopened.</summary>
        public void FailSavesFrom(Func<EngineeringRun, bool> so) => Volatile.Write(ref failFrom, so);

        /// <summary>Every save of a run that <paramref name="so"/> is true of fails, for as long as it is.</summary>
        public void FailSavesWhile(Func<EngineeringRun, bool> so) => Volatile.Write(ref failWhile, so);

        public int SavesFailed => Volatile.Read(ref failed);

        /// <summary>
        /// A task that waits on LlamaTree itself (a result handed in and not yet recorded, or the app's own combining or
        /// checking) with nothing noted to be done for it: nothing will ever move it, and the person is offered nothing.
        /// </summary>
        public EngineeringTask? Stranded()
        {
            var run = Run;
            return run.Tasks.FirstOrDefault(t => run.Attempt(t.CurrentAttemptId) is { } a
                // A hand-in that is frozen waits for its worker to confirm it, not for LlamaTree.
                && ((a.Status == AttemptStatus.Submitted && !AttemptStatus.Frozen(a)) || (a.Status == AttemptStatus.Running && a.WorkerId == EngineeringScheduler.Host))
                && !run.Operations.Any(o => o.AttemptId == a.AttemptId && o.State == EngineeringOperation.PendingState));
        }

        /// <summary>The plan is given, and each writer does its piece in its own folder, without committing.</summary>
        public async Task WritersStartAsync()
        {
            var planned = await Coordinator.SendAsync(new SubmitPlan("p1", 0, new PlanProposal
            {
                Tasks = [.. new[] { "a", "b" }.Select(k => new PlannedTask { Key = k, Title = "Change " + k, AllowedRoleIds = ["writer"], WriteScopes = [k + ".txt"], Acceptance = [k + " is raised"] })],
            }));
            Assert.True(planned.Ok, planned.Message);
            await UntilAsync(() => Sessions.Started.Count == 2, "both writers' sessions");
            foreach (var key in new[] { "a", "b" })
                File.WriteAllText(Path.Combine(Run.Attempt(Task(key).CurrentAttemptId)!.Worktree!, key + ".txt"), "5\n");
        }

        /// <summary>The writer with the task hands in, as its agent would through the run's tool: both steps, one after the other.</summary>
        public async Task HandInAsync(string key)
        {
            await OfferAsync(key);
            await ConfirmAsync(key);
        }

        /// <summary>The first step of handing in: LlamaTree is then to freeze the writer's folder.</summary>
        public async Task OfferAsync(string key)
        {
            var a = Run.Attempt(Task(key).CurrentAttemptId)!;
            // Through what carries out the run's work, as the tool sends it: the writer's folder is read inside this call.
            var r = await Dispatch.HandInAsync(new SubmitResult(Guid.NewGuid().ToString("N"), a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "Done."));
            Assert.True(r.Ok, r.Message);
        }

        /// <summary>
        /// The second step, once the folder is frozen: the writer confirms exactly what was frozen, and that is
        /// recorded. Told that it couldn't be saved, it sends the same confirmation again, as an agent would.
        /// </summary>
        public async Task ConfirmAsync(string key)
        {
            var id = Task(key).CurrentAttemptId!;
            await UntilAsync(() => !AttemptStatus.CapturePending(Run.Attempt(id)!), "the folder that was handed in to be frozen");
            if (Run.Attempt(id) is not { } a || !AttemptStatus.Frozen(a)) return;
            var confirm = new ConfirmResult(Guid.NewGuid().ToString("N"), a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, EngineeringScheduler.CaptureToken(a)!);
            for (var again = 0; ; again++)
            {
                var r = await Coordinator.SendAsync(confirm);
                if (r.Code == "not_saved" && again < 5) continue;
                Assert.True(r.Ok, r.Message);
                return;
            }
        }

        public async Task WritersHandInAsync()
        {
            await WritersStartAsync();
            await HandInAsync("a");
            await HandInAsync("b");
        }

        /// <summary>Waits until LlamaTree has nothing under way and either <paramref name="so"/> is so or a task is stranded. No fixed sleeps.</summary>
        public Task AtRestAsync(Func<bool> so, string what) => UntilAsync(() => Dispatch.Idle && (so() || Stranded() != null), what);

        public async Task UntilAsync(Func<bool> so, string what)
        {
            for (var until = DateTime.UtcNow.AddMinutes(1); !so(); await System.Threading.Tasks.Task.Delay(20))
                if (DateTime.UtcNow > until)
                    throw new TimeoutException($"Waited a minute for: {what}. Tasks: {string.Join(", ", Run.Tasks.Select(t => $"{t.Kind}/{t.Key}={t.Status} {t.Note}"))}");
        }

        public async ValueTask DisposeAsync()
        {
            await UntilAsync(() => Dispatch.Idle, "the run to come to rest");
            await Coordinator.DisposeAsync();
            foreach (var worktree in Directory.EnumerateDirectories(Path.GetDirectoryName(Repo.Root)!, Path.GetFileName(Repo.Root) + "-eng-*"))
                try { FileSystemFixtures.DeleteTree(worktree); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Repo.Dispose();
            Data.Dispose();
        }
    }

    private static string Left(Fixture f) =>
        f.Stranded() is { } t ? $"\"{t.Title}\" is left {t.Status} for good: LlamaTree has nothing more noted to do for it, and the run shows \"{EngineeringScheduler.Status(f.Run)}\"." : "";

    [Fact]
    public async Task A_handed_in_task_whose_record_couldnt_be_saved_once_isnt_left_handed_in_for_good()
    {
        await using var f = new Fixture();
        // What LlamaTree itself keeps of a hand-in is that its folder is frozen: that is the save that fails once here.
        f.FailTheSaveWhere(run => run.Tasks.Any(t => t.Key == "a" && run.Attempt(t.CurrentAttemptId)?.FrozenCommit != null));
        await f.WritersHandInAsync();

        await f.AtRestAsync(() => f.Task("a").Status is WorkStatus.Accepted or WorkStatus.Failed or WorkStatus.Interrupted, "the first piece to be recorded, or held for the person");

        Assert.Equal(1, f.SavesFailed);
        Assert.True(f.Stranded() == null, Left(f));
    }

    [Fact]
    public async Task A_combined_candidate_that_couldnt_be_saved_once_isnt_left_being_combined_for_good()
    {
        await using var f = new Fixture();
        f.FailTheSaveWhere(run => run.Tasks.Any(t => t.Kind == TaskKind.Integration && t.Status == WorkStatus.Accepted));
        await f.WritersHandInAsync();

        await f.AtRestAsync(() => f.Kind(TaskKind.Integration).Status is WorkStatus.Accepted or WorkStatus.Failed or WorkStatus.Interrupted, "the pieces to be combined, or the combining held for the person");

        Assert.Equal(1, f.SavesFailed);
        Assert.True(f.Stranded() == null, Left(f));
    }

    [Fact]
    public async Task The_checks_result_that_couldnt_be_saved_once_doesnt_leave_them_running_for_good()
    {
        await using var f = new Fixture();
        f.FailTheSaveWhere(run => run.Tasks.Any(t => t.Kind == TaskKind.Verification && t.Status is WorkStatus.Accepted or WorkStatus.Failed));
        await f.WritersHandInAsync();

        await f.AtRestAsync(() => f.Kind(TaskKind.Verification).Status is WorkStatus.Accepted or WorkStatus.Failed or WorkStatus.Interrupted, "the checks to come to something, or be held for the person");

        Assert.Equal(1, f.SavesFailed);
        Assert.True(f.Stranded() == null, Left(f));
    }

    [Fact]
    public async Task The_person_is_told_while_a_run_cant_be_saved_and_told_no_more_once_it_can()
    {
        await using var f = new Fixture();
        var failing = true;
        f.FailSavesWhile(run => Volatile.Read(ref failing) && run.Tasks.Any(t => t.Key == "a" && run.Attempt(t.CurrentAttemptId)?.FrozenCommit != null));
        await f.WritersStartAsync();
        await f.OfferAsync("a");

        await f.UntilAsync(() => f.Told.Any(t => t != null), "the person to be told the run can't be saved");
        Assert.Contains("can't save this run", f.Told.First(t => t != null));
        Assert.Equal(WorkStatus.Submitted, f.Task("a").Status);   // nothing was lost, and nothing pretended

        Volatile.Write(ref failing, false);   // the disk is writable again
        await f.ConfirmAsync("a");
        await f.UntilAsync(() => f.Task("a").Status == WorkStatus.Accepted && f.Told.Last() == null, "the piece to be recorded and the notice withdrawn");
    }

    [Fact]
    public async Task Checks_nobody_is_waiting_for_any_more_are_stopped()
    {
        // A check that takes far longer than the test waits for anything.
        var slow = OperatingSystem.IsWindows()
            ? new CheckStep { Executable = "ping", Arguments = ["-n", "600", "127.0.0.1"], TimeoutSeconds = 900 }
            : new CheckStep { Executable = "sleep", Arguments = ["600"], TimeoutSeconds = 900 };
        await using var f = new Fixture(slow);
        await f.WritersHandInAsync();
        await f.UntilAsync(() => f.Run.Attempt(f.Kind(TaskKind.Verification).CurrentAttemptId)?.Status == AttemptStatus.Running, "the checks to begin");

        var stopped = await f.Coordinator.SendAsync(new Cancel());
        Assert.True(stopped.Ok, stopped.Message);

        // The run is stopped, so the check is too: LlamaTree comes to rest long before the check would have ended.
        await f.UntilAsync(() => f.Dispatch.Idle, "the check to be stopped with the run");
        Assert.DoesNotContain(f.Run.Evidence, e => e.Outcome == CheckOutcome.Passed);
    }

    [Fact]
    public async Task What_was_handed_in_is_recorded_when_LlamaTree_reopens_though_it_closed_half_way_through_recording_it()
    {
        await using var f = new Fixture();
        // From the moment the first piece's folder is noted as frozen, nothing can be saved, and LlamaTree is then
        // closed: its folder has been kept as a commit by then, and the run's file still says it's handed in and to be frozen.
        f.FailSavesFrom(run => run.Tasks.Any(t => t.Key == "a" && run.Attempt(t.CurrentAttemptId)?.FrozenCommit != null));
        await f.WritersStartAsync();
        await f.OfferAsync("a");
        await f.UntilAsync(() => f.SavesFailed > 0, "the first piece's record to fail to save");
        Assert.Equal(WorkStatus.Submitted, f.Task("a").Status);

        await f.ReopenAsync();
        // The commit kept before it closed is offered again, and the writer confirms it.
        await f.ConfirmAsync("a");

        await f.UntilAsync(() => f.Dispatch.Idle && f.Task("a").Status != WorkStatus.Submitted, "the first piece to be recorded, or held for the person");
        var a = f.Task("a");
        Assert.True(a.Status == WorkStatus.Accepted, $"What was handed in before LlamaTree closed wasn't recorded when it reopened: \"{a.Title}\" is {a.Status}. {a.Note}");
    }

    // ---------------------------------------------------------------- the checks themselves

    /// <summary>A script that says one thing and ends with an exit code, as a .cmd and as a .sh: whichever this system runs (see <see cref="Step"/>).</summary>
    private static (string Path, string Content)[] Script(string name, string says, int exit) =>
    [
        (name + ".cmd", $"@echo off\r\necho {says}\r\nexit /b {exit}\r\n"),
        (name + ".sh", $"echo '{says}'\nexit {exit}\n"),
    ];

    private static CheckStep Step(string name) => OperatingSystem.IsWindows()
        ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\" + name + ".cmd"] }
        : new CheckStep { Executable = "sh", Arguments = [name + ".sh"] };

    [Fact]
    public async Task A_failure_unlike_the_one_the_run_started_with_isnt_called_one_that_was_there_before()
    {
        using var repo = new TempRepo();
        using var data = new TempFolder();
        // Where the run starts: it builds, and one old test fails.
        repo.Commit([.. Script("build", "Build succeeded.", 0), .. Script("test", "Failed Legacy.RoundsHalfUp", 1)]);
        var start = repo.Git("rev-parse", "HEAD").Trim();
        // What the run made: the build itself is broken now, so the tests are never reached.
        repo.Commit(Script("build", "error CS1002 in Program.cs line 7", 2));
        var candidate = repo.Git("rev-parse", "HEAD").Trim();
        var profile = new CheckProfile { Id = "checks", Name = "Checks", Steps = [Step("build"), Step("test")] };

        var evidence = await new CheckRunner(new EngineeringStore(data.Path)).RunAsync(repo.Root, new EngineeringRun { RunId = "run1", PlanRevision = 1 }, profile, candidate, start);

        // Not a pass either way. What it's called decides whether it's mended by itself, and what the person is told when asked to accept it.
        Assert.NotEqual(CheckOutcome.Passed, evidence.Outcome);
        Assert.True(evidence.Outcome != CheckOutcome.ExistingFailure, "A build that broke was filed as a failure that was there before the run: " + evidence.Note);
        Assert.DoesNotContain("fails the same way", evidence.Note);
    }
}
