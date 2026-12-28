using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// Engineering runs, before any agent is involved: a plan is checked against what the person agreed to; tasks become
/// ready as what they depend on is accepted and are handed out in a settled order; one worker has a task at a time,
/// whoever asks and however often; and a run that's paused, stopped or overdue starts nothing it shouldn't. No session,
/// file or clock: the scheduler is given a run and a time, and the coordinator takes commands from many at once.
/// </summary>
public class EngineeringSchedulerTests
{
    private static readonly DateTime T0 = new(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>A scheduler whose ids count up (t1, t2…), so a run is the same every time.</summary>
    private static EngineeringScheduler Scheduler()
    {
        var (n, h) = (0, 0);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    /// <summary>A run with a writer role (up to two sessions) and one reviewer, two sessions at once, starting from the commit "base".</summary>
    /// <param name="fixes">How many times the candidate is sent back to be mended by itself. None unless a test is about that.</param>
    private static EngineeringRun NewRun(int active = 2, bool auto = true, int fixes = 0) => new()
    {
        RunId = "run", LeadSessionId = "lead", BaseCommit = "base", AutoAssign = auto,
        Limits = new EngineeringLimits { MaxActive = active, FixRounds = fixes },
        Checks = [new CheckProfile { Id = "tests", Name = "Tests", Version = 2 }],
        Roles =
        [
            new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 },
            new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true },
        ],
    };

    private static PlannedTask Planned(string key, string[]? after = null, string[]? scopes = null, int priority = 0, string role = "writer") => new()
    {
        Key = key, Title = "Do " + key, AllowedRoleIds = [role], DependsOn = [.. after ?? []], WriteScopes = [.. scopes ?? [key + "/"]],
        Acceptance = [key + " works"], Priority = priority,
    };

    private static PlanProposal Plan(params PlannedTask[] tasks) => new() { Tasks = [.. tasks] };

    private static EngineeringTask Of(EngineeringRun run, string key) => run.Tasks.Single(t => t.Key == key);
    private static EngineeringTask Kind(EngineeringRun run, string kind) => run.Tasks.Single(t => t.Kind == kind);
    private static EngineeringAttempt Now(EngineeringRun run, EngineeringTask task) => run.Attempt(task.CurrentAttemptId)!;

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    /// <summary>What the "Tests" checks came to on the candidate a go at the checks was given.</summary>
    private static EngineeringEvidence Evidence(EngineeringRun run, EngineeringAttempt checks, string outcome = CheckOutcome.Passed, string? note = null) => new()
    {
        EvidenceId = Id(), RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "tests", ProfileVersion = 2, CandidateCommit = checks.InputCommits[0], TreeId = "tree-of-" + checks.InputCommits[0],
        PlanRevision = run.PlanRevision, EnvironmentId = "here", Outcome = outcome, Note = note,
    };

    private static int request;
    private static string Id() => "r" + Interlocked.Increment(ref request);

    /// <summary>The worker with the task reads its brief, hands in, and the app records the commit: the task is accepted.</summary>
    private static void Finish(EngineeringScheduler s, EngineeringRun run, string key, string commit)
    {
        var (t, a) = (Of(run, key), Now(run, Of(run, key)));
        Ok(s.Apply(run, new Acknowledge(a.AttemptId), T0));
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0));
        Ok(WriterHandIn.Record(s, run, a.AttemptId, commit, T0));
    }

    // ---------------------------------------------------------------- the plan

    [Fact]
    public void An_accepted_plan_is_ordered_by_what_depends_on_what_and_gets_the_apps_own_tasks()
    {
        var (s, run) = (Scheduler(), NewRun());

        // "tests" is given first but needs "rule": it comes after it. A label stays a label; the ids are the app's.
        var r = Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("tests", ["rule"]), Planned("rule"), Planned("wording"))), T0));

        Assert.Equal(["rule", "tests", "wording", "", "", ""], run.Tasks.Select(t => t.Key));
        Assert.Equal(Of(run, "rule").Id, r.TaskIds!["rule"]);
        Assert.DoesNotContain(run.Tasks, t => t.Id is "rule" or "tests");
        Assert.Equal(1, run.PlanRevision);
        Assert.Equal(RunPhase.Active, run.Phase);

        // Combined: what nothing else builds on ("rule" is inside "tests"). Checked and reviewed: the combined result.
        var combine = Kind(run, TaskKind.Integration);
        Assert.Equal([Of(run, "tests").Id, Of(run, "wording").Id], combine.DependsOn);
        Assert.Equal([combine.Id], Kind(run, TaskKind.Verification).DependsOn);
        Assert.Equal([combine.Id], Kind(run, TaskKind.Review).DependsOn);
        Assert.Equal(["reviewer"], Kind(run, TaskKind.Review).AllowedRoleIds);
    }

    private static readonly (string Expected, PlannedTask[] Tasks)[] Bad =
    [
        ("no tasks", []),
        ("Two tasks have the key \"A\"", [Planned("a"), Planned("A")]),
        ("depends on itself", [Planned("a", ["a"])]),
        ("isn't a task in the plan", [Planned("a", ["gone"])]),
        ("in a circle", [Planned("a", ["b"]), Planned("b", ["a"]), Planned("c")]),
        ("isn't in this run", [Planned("a", role: "admin")]),
        ("may not", [Planned("a", role: "reviewer")]),
        ("needs what it's accepted by", [new PlannedTask { Key = "a", Title = "A", AllowedRoleIds = ["writer"] }]),
        ("needs what it's accepted by", [new PlannedTask { Key = "a", Title = "A", AllowedRoleIds = ["writer"], Acceptance = ["  "] }]),
        ("needs a title", [new PlannedTask { Key = "a", AllowedRoleIds = ["writer"], Acceptance = ["x"] }]),
        ("has no key", [new PlannedTask { Title = "A", AllowedRoleIds = ["writer"], Acceptance = ["x"] }]),
        ("names nobody", [new PlannedTask { Key = "a", Title = "A", Acceptance = ["x"] }]),
        ("LlamaTree adds the combining", [new PlannedTask { Key = "a", Kind = "verification", Title = "A", AllowedRoleIds = ["writer"], Acceptance = ["x"] }]),
        ("isn't a path from the repository's top", [Planned("a", scopes: ["C:/Windows/"])]),
        ("steps through", [Planned("a", scopes: ["src/../../secrets"])]),
        ("allows 12", [.. Enumerable.Range(0, 13).Select(i => Planned("t" + i))]),
    ];

    public static TheoryData<int> BadPlans => [.. Enumerable.Range(0, Bad.Length)];

    [Theory]
    [MemberData(nameof(BadPlans))]
    public void A_plan_that_cant_run_is_refused_whole_with_what_is_wrong(int which)
    {
        var (expected, tasks) = Bad[which];
        var (s, run) = (Scheduler(), NewRun());

        var r = s.Apply(run, new SubmitPlan("p1", 0, Plan(tasks)), T0);

        Assert.False(r.Ok);
        Assert.Equal("invalid_plan", r.Code);
        Assert.Contains(r.Errors!, e => e.Contains(expected));
        Assert.Empty(run.Tasks);
        Assert.Equal(RunPhase.Planning, run.Phase);
    }

    [Fact]
    public void A_plan_made_for_another_revision_is_refused()
    {
        var (s, run) = (Scheduler(), NewRun());

        Assert.Equal("stale_plan", s.Apply(run, new SubmitPlan("p0", 3, Plan(Planned("a"))), T0).Code);
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        Assert.Equal("stale_plan", s.Apply(run, new SubmitPlan("p2", 0, Plan(Planned("b"))), T0).Code);
        Assert.Equal("a", run.Tasks[0].Key);
    }

    [Theory]
    [InlineData("src/Leave/", "src/Leave/")]
    [InlineData(@"src\Leave\", "src/Leave/")]
    [InlineData(" docs/guide.md ", "docs/guide.md")]
    [InlineData("/etc/passwd", null)]
    [InlineData("~/notes", null)]
    [InlineData("C:\\repo\\src", null)]
    [InlineData("src/../other", null)]
    [InlineData("./src", null)]
    [InlineData("src//x", null)]
    [InlineData(".git/hooks/", null)]
    [InlineData("src/.GIT/x", null)]
    [InlineData("src/name./x", null)]
    [InlineData("src/*.cs", null)]
    [InlineData("", null)]
    public void A_write_scope_is_a_path_inside_the_repository(string raw, string? kept) =>
        Assert.Equal(kept, PlanValidator.Scope(raw, out _));

    [Theory]
    [InlineData("src/", "src/Leave/", true)]
    [InlineData("src/Leave/", "src/", true)]
    [InlineData("src/a.cs", "src/a.cs", true)]
    [InlineData("SRC/", "src/x.cs", true)]        // a file system that ignores case would make these one
    [InlineData("src", "src/x.cs", true)]         // named without its "/", it's still the folder
    [InlineData("src/", "srcs/", false)]
    [InlineData("src/a.cs", "src/a.cs.bak", false)]
    [InlineData("Domain/", "Tests/", false)]
    public void Two_scopes_overlap_when_one_holds_the_other(string a, string b, bool overlap)
    {
        Assert.Equal(overlap, PlanValidator.Overlap([a], [b]));
        Assert.True(PlanValidator.Overlap([], [b]));   // none given: anywhere
    }

    // ---------------------------------------------------------------- who gets what

    [Fact]
    public void A_task_starts_from_what_it_depends_on_while_an_unrelated_one_waits_for_the_person()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("b"), Planned("c", ["a"]))), T0));

        // Two places: a and b start, each with a worker of its own, from the run's base. c waits for a.
        var (a, b, c) = (Of(run, "a"), Of(run, "b"), Of(run, "c"));
        Assert.Equal([WorkStatus.Reserved, WorkStatus.Reserved, WorkStatus.Pending], new[] { a.Status, b.Status, c.Status });
        Assert.NotEqual(Now(run, a).WorkerId, Now(run, b).WorkerId);
        Assert.Equal(["base"], Now(run, a).InputCommits);
        Assert.Equal(2, run.Operations.Count(o => o.Kind == EngineeringOperation.Launch));

        // b asks the person something. It keeps its task and its worker.
        Ok(s.Apply(run, new Acknowledge(Now(run, b).AttemptId), T0));
        var q = Ok(s.Apply(run, new AskQuestion(Id(), Now(run, b).WorkerId, Now(run, b).AttemptId, "Half days too?"), T0));
        Assert.Equal(WorkStatus.Blocked, b.Status);

        // a is accepted: c starts, from a's commit, with a's worker, though b still waits.
        var first = Now(run, a).WorkerId;
        Finish(s, run, "a", "commit-a");
        Assert.Equal(WorkStatus.Reserved, c.Status);
        Assert.Equal(["commit-a"], Now(run, c).InputCommits);
        Assert.Equal(first, Now(run, c).WorkerId);
        Assert.Equal(WorkStatus.Blocked, b.Status);
        Assert.Equal(RunStatus.Active, EngineeringScheduler.Status(run));   // a question alone doesn't hold the run

        // c finishes before b is answered. Only then is the whole run waiting for the person.
        Finish(s, run, "c", "commit-c");
        Assert.Equal(WorkStatus.Accepted, c.Status);
        Assert.Equal(RunStatus.WaitingForUser, EngineeringScheduler.Status(run));

        Ok(s.Apply(run, new AnswerQuestion(q.QuestionId!, "Yes."), T0));
        Assert.Equal(WorkStatus.Running, b.Status);
        Assert.Equal(RunStatus.Active, EngineeringScheduler.Status(run));
    }

    [Fact]
    public async Task Two_that_claim_one_task_at_the_same_moment_one_gets_it()
    {
        // Workers take tasks themselves here, and both are free once a is accepted.
        var (s, run) = (Scheduler(), NewRun(auto: false));
        run.Workers = [new EngineeringWorker { Id = "w1", RoleId = "writer", SessionId = "s1" }, new EngineeringWorker { Id = "w2", RoleId = "writer", SessionId = "s2" }];
        var saved = 0;
        await using var coordinator = new EngineeringCoordinator(run, s, save: _ => { Interlocked.Increment(ref saved); return Task.CompletedTask; });
        Ok(await coordinator.SendAsync(new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("c", ["a"])))));
        var a = Of(coordinator.Run, "a");
        var mine = Ok(await coordinator.SendAsync(new ClaimTask("c0", "w1", a.Id, a.TaskVersion)));
        var attempt = coordinator.Run.Attempt(mine.AttemptId)!;
        Ok(await coordinator.SendAsync(new SubmitResult("s0", "w1", a.Id, attempt.AttemptId, attempt.HandoffId, "done")));
        Ok(await WriterHandIn.RecordAsync(coordinator, attempt.AttemptId, "commit-a"));
        var c = Of(coordinator.Run, "c");
        Assert.Equal(WorkStatus.Ready, c.Status);
        var before = saved;

        // Both ask at once, from their own threads, against the same version of the task.
        using var go = new Barrier(2);
        var answers = await Task.WhenAll(new[] { "w1", "w2" }.Select(w => Task.Run(() =>
        {
            go.SignalAndWait();
            return coordinator.SendAsync(new ClaimTask("claim-" + w, w, c.Id, c.TaskVersion));
        })));

        var won = Assert.Single(answers, r => r.Ok);
        var lost = Assert.Single(answers, r => !r.Ok);
        Assert.Equal("already_claimed", lost.Code);
        Assert.Equal(won.OwnerId, lost.OwnerId);   // the loser is told who has it
        var after = coordinator.Run;
        Assert.Single(after.Attempts, x => x.TaskId == c.Id);
        Assert.Equal(won.OwnerId, after.Attempt(Of(after, "c").CurrentAttemptId)!.WorkerId);
        Assert.Equal(["commit-a"], after.Attempt(won.AttemptId)!.InputCommits);
        Assert.Equal(before + 1, saved);   // only the one that changed the run was kept
    }

    [Fact]
    public void The_same_request_sent_again_gets_the_same_answer_and_changes_nothing()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        var (t, a) = (Of(run, "a"), Now(run, Of(run, "a")));
        var send = new SubmitResult("s1", a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done");

        var first = Ok(s.Apply(run, send, T0));
        var version = run.Version;
        var again = s.Apply(run, send with { }, T0.AddMinutes(5));   // a connection dropped: the worker asks again

        Assert.Same(first, again);
        Assert.Equal(version, run.Version);
        Assert.Single(run.Attempts);

        // The id of one request isn't another's.
        Assert.Equal("request_reused", s.Apply(run, send with { Summary = "something else" }, T0).Code);
        Assert.Equal("done", a.Summary);
    }

    [Fact]
    public void Tasks_that_may_change_the_same_files_dont_run_at_the_same_time()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a", scopes: ["src/"]), Planned("b", scopes: ["src/Leave/"]), Planned("c", scopes: ["docs/"]))), T0));

        // b is passed over, with the reason shown, and c behind it starts.
        Assert.Equal([WorkStatus.Reserved, WorkStatus.Ready, WorkStatus.Reserved], run.Tasks.Take(3).Select(t => t.Status));
        Assert.Contains("\"Do a\"", Of(run, "b").Note);

        Finish(s, run, "a", "commit-a");
        Assert.Equal(WorkStatus.Reserved, Of(run, "b").Status);
        Assert.Null(Of(run, "b").Note);
    }

    [Fact]
    public void With_one_place_the_most_pressing_goes_first_then_the_plans_own_order()
    {
        var (s, run) = (Scheduler(), NewRun(active: 1));
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("low"), Planned("also-low"), Planned("urgent", priority: 5))), T0));

        // Why the others aren't started is on each of them, for the board.
        Assert.Contains("may use 1 at once", Of(run, "low").Note);
        var order = new List<string>();
        while (run.Tasks.FirstOrDefault(t => t.Kind == TaskKind.Implementation && t.Status == WorkStatus.Reserved) is { } next)
        {
            Assert.Single(run.Tasks, t => WorkStatus.Held(t.Status));   // never two at once
            order.Add(next.Key);
            Finish(s, run, next.Key, "commit-" + next.Key);
        }

        Assert.Equal(["urgent", "low", "also-low"], order);
    }

    [Fact]
    public void A_result_is_taken_only_from_the_worker_it_was_given_to_with_its_handoff_id()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("b"))), T0));
        var (t, a, other) = (Of(run, "a"), Now(run, Of(run, "a")), Now(run, Of(run, "b")));

        Assert.Equal("not_owner", s.Apply(run, new SubmitResult(Id(), other.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0).Code);
        Assert.Equal("wrong_handoff", s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, other.HandoffId, "done"), T0).Code);
        Assert.Equal("wrong_task", s.Apply(run, new SubmitResult(Id(), a.WorkerId, Of(run, "b").Id, a.AttemptId, a.HandoffId, "done"), T0).Code);
        Assert.Equal("empty", s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, " "), T0).Code);
        Assert.Equal(WorkStatus.Reserved, t.Status);

        // Handed in before the brief was seen to be read: that counts as both. Handing in isn't being accepted.
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0));
        Assert.Equal(WorkStatus.Submitted, t.Status);
        // Sent again under another id while its folder is still to be frozen: the same hand-in, offered again and not
        // refused. Nothing is handed in twice, and what was said first stands.
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "more"), T0));
        Assert.Equal((WorkStatus.Submitted, "done", 1), (t.Status, a.Summary, run.Operations.Count(o => o.Kind == EngineeringOperation.Capture)));
        // Nothing can start from a result with no commit.
        Assert.Equal("no_output", WriterHandIn.Record(s, run, a.AttemptId, null, T0).Code);
        Assert.Equal("not_submitted", WriterHandIn.Record(s, run, other.AttemptId, "x", T0).Code);
    }

    // ---------------------------------------------------------------- when things go wrong

    [Fact]
    public void An_overdue_worker_is_looked_into_once_and_its_task_goes_to_nobody_else()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        var (t, a) = (Of(run, "a"), Now(run, Of(run, "a")));
        Ok(s.Apply(run, new Acknowledge(a.AttemptId), T0));

        Ok(s.Apply(run, new Tick(), T0.AddMinutes(44)));
        Assert.DoesNotContain(run.Operations, o => o.Kind == EngineeringOperation.Reconcile);

        Ok(s.Apply(run, new Tick(), T0.AddMinutes(46)));
        Ok(s.Apply(run, new Tick(), T0.AddMinutes(90)));
        Assert.Single(run.Operations, o => o.Kind == EngineeringOperation.Reconcile && o.AttemptId == a.AttemptId);
        // It may still be writing: the task is still its own, and it can still hand in.
        Assert.Equal(WorkStatus.Running, t.Status);
        Assert.Single(run.Attempts);
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "late, but done"), T0.AddMinutes(91)));
    }

    [Fact]
    public void Time_spent_waiting_for_the_person_isnt_the_workers()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        var a = Now(run, Of(run, "a"));
        Ok(s.Apply(run, new Acknowledge(a.AttemptId), T0));
        var q = Ok(s.Apply(run, new AskQuestion(Id(), a.WorkerId, a.AttemptId, "Which?"), T0.AddMinutes(10)));

        Ok(s.Apply(run, new Tick(), T0.AddHours(8)));   // the person was away all day
        Assert.DoesNotContain(run.Operations, o => o.Kind == EngineeringOperation.Reconcile);

        Ok(s.Apply(run, new AnswerQuestion(q.QuestionId!, "That one."), T0.AddHours(8)));
        Assert.Equal(T0.AddHours(8).AddMinutes(35), a.Deadline);   // the 35 minutes it had left
        Assert.Equal("question_closed", s.Apply(run, new AnswerQuestion(q.QuestionId!, "Again."), T0).Code);
    }

    [Fact]
    public void A_lost_worker_keeps_its_task_until_someone_has_looked_then_another_go_starts()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("b", ["a"]))), T0));
        var (t, a) = (Of(run, "a"), Now(run, Of(run, "a")));
        Ok(s.Apply(run, new Acknowledge(a.AttemptId), T0));

        Ok(s.Apply(run, new Interrupt(a.AttemptId, "Its session closed."), T0));
        Assert.Equal(WorkStatus.Interrupted, t.Status);
        Assert.Single(run.Attempts);   // not given out again by itself
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(run));
        Assert.Equal("superseded", s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0).Code);

        Ok(s.Apply(run, new Release(t.Id, DecisionBinding.Of(run, t)), T0));
        var second = Now(run, t);
        Assert.Equal((2, WorkStatus.Reserved), (second.Number, t.Status));
        Assert.NotEqual(a.HandoffId, second.HandoffId);
        // The first go's hand-off is worth nothing now, even to the same worker.
        Assert.Equal("superseded", s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0).Code);
    }

    [Fact]
    public void A_passing_failure_is_tried_again_once_and_any_other_waits_for_the_person()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        var t = Of(run, "a");

        Ok(s.Apply(run, new Fail(Now(run, t).AttemptId, "The agent's service was busy.", Transient: true), T0));
        Assert.Equal((2, WorkStatus.Reserved), (Now(run, t).Number, t.Status));

        Ok(s.Apply(run, new Fail(Now(run, t).AttemptId, "The agent's service was busy.", Transient: true), T0));
        Assert.Equal(WorkStatus.Failed, t.Status);
        Assert.Equal("The agent's service was busy.", t.Note);
        Assert.Equal(2, run.Attempts.Count);
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(run));

        Assert.Equal("not_interrupted", s.Apply(run, new Release(t.Id), T0).Code);
        Ok(s.Apply(run, new Retry(t.Id, DecisionBinding.Of(run, t)), T0));
        Assert.Equal((3, WorkStatus.Reserved), (Now(run, t).Number, t.Status));
    }

    [Fact]
    public void A_paused_run_starts_nothing_new_and_a_stopped_one_takes_nothing_more()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("b", ["a"]), Planned("c"))), T0));
        var c = Now(run, Of(run, "c"));

        // Paused: what's under way goes on and is accepted, and b, now ready, isn't started.
        Ok(s.Apply(run, new Pause(), T0));
        Finish(s, run, "a", "commit-a");
        Assert.Equal(WorkStatus.Ready, Of(run, "b").Status);
        Assert.Equal(RunStatus.Paused, EngineeringScheduler.Status(run));
        Ok(s.Apply(run, new Resume(), T0));
        Assert.Equal(WorkStatus.Reserved, Of(run, "b").Status);

        // Stopped: both workers are to be stopped, accepted work is kept, and a late result is refused.
        Ok(s.Apply(run, new Cancel(), T0));
        Assert.Equal(2, run.Operations.Count(o => o.Kind == EngineeringOperation.Stop && o.State == EngineeringOperation.PendingState));
        Assert.DoesNotContain(run.Operations, o => o.Kind == EngineeringOperation.Launch && o.State == EngineeringOperation.PendingState);
        Assert.Equal([WorkStatus.Accepted, WorkStatus.Cancelled, WorkStatus.Cancelled], run.Tasks.Take(3).Select(t => t.Status));
        Assert.Equal(AttemptStatus.Revoked, c.Status);
        Assert.Equal("cancelled", s.Apply(run, new SubmitResult(Id(), c.WorkerId, c.TaskId, c.AttemptId, c.HandoffId, "done"), T0).Code);
        Assert.Equal("cancelled", s.Apply(run, new Retry(Of(run, "b").Id), T0).Code);
        Assert.Equal(RunStatus.Cancelled, EngineeringScheduler.Status(run));
    }

    // ---------------------------------------------------------------- the whole run

    [Theory]
    [InlineData("clean", RunStatus.Verified)]
    [InlineData("findings", RunStatus.NeedsDecision)]
    public void A_run_ends_when_the_pieces_are_combined_checked_and_reviewed_and_a_reviewers_finding_isnt_overruled(string verdict, string ends)
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("b"))), T0));
        Finish(s, run, "a", "commit-a");
        Finish(s, run, "b", "commit-b");

        // Combining is the app's: it starts by itself, from both pieces, with nobody's session.
        var combine = Kind(run, TaskKind.Integration);
        Assert.Equal(WorkStatus.Running, combine.Status);
        Assert.Equal(EngineeringScheduler.Host, Now(run, combine).WorkerId);
        Assert.Equal(["commit-a", "commit-b"], Now(run, combine).InputCommits);
        Assert.Single(run.Operations, o => o.Kind == EngineeringOperation.Integrate);
        Assert.Equal(RunStatus.Verifying, EngineeringScheduler.Status(run));
        Ok(s.Apply(run, new Capture(Now(run, combine).AttemptId, "candidate"), T0));

        // The checks and the review both read the candidate, at the same time.
        var (check, review) = (Kind(run, TaskKind.Verification), Kind(run, TaskKind.Review));
        Assert.Equal(["candidate"], Now(run, check).InputCommits);
        Assert.Equal(["candidate"], Now(run, review).InputCommits);
        Assert.Equal("reviewer", Now(run, review).RoleId);
        // The checks aren't done by being said to be: only their evidence, all of it passing, accepts them.
        Assert.Equal("evidence_required", s.Apply(run, new Capture(Now(run, check).AttemptId, null), T0).Code);
        Ok(s.Apply(run, new RecordChecks(Now(run, check).AttemptId, [Evidence(run, Now(run, check))]), T0));
        Assert.Equal(WorkStatus.Accepted, check.Status);

        // A review that gives no verdict isn't in, whatever it says.
        var r = Now(run, review);
        Assert.Equal("verdict_required", s.Apply(run, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Looks fine."), T0).Code);
        Ok(s.Apply(run, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all.", verdict), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null), T0));

        Assert.All(run.Tasks, t => Assert.Equal(WorkStatus.Accepted, t.Status));
        Assert.Equal(ends, EngineeringScheduler.Status(run));
    }

    /// <summary>A run of one piece, taken as far as its candidate: the checks and the review are under way.</summary>
    private static (EngineeringScheduler, EngineeringRun, EngineeringTask Checks, EngineeringTask Review) AtCandidate(int fixes = 0)
    {
        var (s, run) = (Scheduler(), NewRun(fixes: fixes));
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        Finish(s, run, "a", "commit-a");
        Ok(s.Apply(run, new Capture(Now(run, Kind(run, TaskKind.Integration)).AttemptId, "commit-a"), T0));
        return (s, run, Kind(run, TaskKind.Verification), Kind(run, TaskKind.Review));
    }

    private static void Review(EngineeringScheduler s, EngineeringRun run, string verdict)
    {
        var (review, r) = (Kind(run, TaskKind.Review), Now(run, Kind(run, TaskKind.Review)));
        Ok(s.Apply(run, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all.", verdict), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null), T0));
    }

    [Theory]
    [InlineData(CheckOutcome.Failed)]
    [InlineData(CheckOutcome.ExistingFailure)]   // there before the run, and still not passing
    [InlineData(CheckOutcome.Incomplete)]        // nothing ran, a tool was missing: not a pass
    public void A_candidate_whose_checks_dont_pass_isnt_verified_however_clean_the_review(string outcome)
    {
        var (s, run, checks, _) = AtCandidate();
        Review(s, run, "clean");

        Ok(s.Apply(run, new RecordChecks(Now(run, checks).AttemptId, [Evidence(run, Now(run, checks), outcome, "2 of 40 tests failed.")]), T0));

        Assert.Equal(WorkStatus.Failed, checks.Status);
        Assert.Equal("Tests: 2 of 40 tests failed.", checks.Note);
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(run));
        Assert.Equal(outcome, Assert.Single(run.Evidence).Outcome);   // kept, whatever it came to
    }

    [Fact]
    public void Results_for_another_candidate_plan_or_version_of_the_checks_say_nothing_about_this_one()
    {
        var (s, run, checks, _) = AtCandidate();
        var a = Now(run, checks);
        EngineeringEvidence Changed(Action<EngineeringEvidence> change)
        {
            var e = Evidence(run, a);
            change(e);
            return e;
        }

        foreach (var stale in new[]
                 {
                     Changed(e => e.CandidateCommit = "an-earlier-candidate"), Changed(e => e.PlanRevision = 0),
                     Changed(e => e.ProfileVersion = 1), Changed(e => e.ProfileId = "something-nobody-approved"),
                 })
            Assert.Equal("stale_evidence", s.Apply(run, new RecordChecks(a.AttemptId, [Evidence(run, a), stale]), T0).Code);
        Assert.Empty(run.Evidence);
        Assert.Equal(WorkStatus.Running, checks.Status);

        // Passing evidence says what it's about, and only that.
        var good = Evidence(run, a);
        var profile = run.Checks[0];
        Assert.True(good.Covers("tree-of-commit-a", 1, profile, "here"));
        Assert.False(good.Covers("another-tree", 1, profile, "here"));
        Assert.False(good.Covers("tree-of-commit-a", 2, profile, "here"));
        Assert.False(good.Covers("tree-of-commit-a", 1, profile, "another-machine"));
        Assert.False(good.Covers("tree-of-commit-a", 1, new CheckProfile { Id = "tests", Version = 3 }, "here"));

        // A set of checks that wasn't run leaves the candidate unverified, as does a run that agreed none.
        run.Checks.Add(new CheckProfile { Id = "lint", Name = "Lint" });
        Ok(s.Apply(run, new RecordChecks(a.AttemptId, [good]), T0));
        Assert.Equal((WorkStatus.Failed, "Not run: Lint."), (checks.Status, checks.Note));

        var (s2, none, unchecked2, _) = AtCandidate();
        none.Checks.Clear();
        Ok(s2.Apply(none, new RecordChecks(Now(none, unchecked2).AttemptId, []), T0));
        Assert.Equal(WorkStatus.Failed, unchecked2.Status);
        Assert.Contains("No checks were agreed", unchecked2.Note);
    }

    [Fact]
    public void Only_the_person_accepts_a_failed_check_or_a_finding_as_it_is_and_their_reason_is_kept()
    {
        var (s, run, checks, review) = AtCandidate();
        Ok(s.Apply(run, new RecordChecks(Now(run, checks).AttemptId, [Evidence(run, Now(run, checks), CheckOutcome.Failed, "1 test failed.")]), T0));
        Review(s, run, "findings");
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(run));

        Assert.Equal("empty", s.Apply(run, new AcceptException(checks.Id, " "), T0).Code);
        Assert.Equal("nothing_to_accept", s.Apply(run, new AcceptException(Of(run, "a").Id, "Fine."), T0).Code);

        // Said without what it was made on, it isn't taken: the task could hold another failure by now.
        Assert.Equal(EngineeringScheduler.UnboundDecision, s.Apply(run.Copy(), new AcceptException(checks.Id, "That test is flaky on this machine."), T0).Code);
        Ok(s.Apply(run, new AcceptException(checks.Id, "That test is flaky on this machine.", DecisionBinding.Of(run, checks)), T0));
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(run));   // the finding still stands
        Ok(s.Apply(run, new AcceptException(review.Id, "Out of scope; noted for later.", DecisionBinding.Of(run, review)), T0));

        // Over, and never called verified: the failed evidence and both reasons stay with it.
        Assert.Equal(RunStatus.AcceptedWithException, EngineeringScheduler.Status(run));
        Assert.Equal(("That test is flaky on this machine.", "Out of scope; noted for later."), (checks.Exception, review.Exception));
        Assert.Equal(CheckOutcome.Failed, Assert.Single(run.Evidence).Outcome);
        Assert.Equal("nothing_to_accept", s.Apply(run, new AcceptException(review.Id, "Again."), T0).Code);
    }

    [Fact]
    public async Task A_change_that_cant_be_kept_isnt_made()
    {
        var (s, run) = (Scheduler(), NewRun());
        var fail = false;
        var seen = new List<int>();
        await using var coordinator = new EngineeringCoordinator(run, s, save: _ => fail ? throw new IOException("The disk is full.") : Task.CompletedTask);
        coordinator.Committed += r => seen.Add(r.Version);
        Ok(await coordinator.SendAsync(new SubmitPlan("p1", 0, Plan(Planned("a")))));
        var before = coordinator.Run;
        var a = before.Attempt(Of(before, "a").CurrentAttemptId)!;

        fail = true;
        var r = await coordinator.SendAsync(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done"));

        Assert.Equal("not_saved", r.Code);
        Assert.Contains("The disk is full.", r.Message);
        Assert.Same(before, coordinator.Run);
        Assert.Equal(WorkStatus.Reserved, Of(coordinator.Run, "a").Status);

        // Once it can be kept, the same request goes through: nothing remembered it as done.
        fail = false;
        Ok(await coordinator.SendAsync(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done")));
        Assert.Equal(WorkStatus.Submitted, Of(coordinator.Run, "a").Status);
        Assert.Equal([1, 2], seen);
        // A refused command isn't kept either, and the run the others read is never changed under them.
        Assert.Equal("unknown_task", (await coordinator.SendAsync(new Retry("nope"))).Code);
        Assert.Equal(WorkStatus.Reserved, Of(before, "a").Status);
    }

    // ---------------------------------------------------------------- the preview's boundary

    [Fact]
    public void Engineering_runs_are_off_unless_the_profile_turns_the_preview_on()
    {
        using var temp = new TempFolder();
        Assert.False(EngineeringFeature.Enabled(temp.Path));

        foreach (var off in new[] { "", "not json", "[]", "{}", """{ "preview": false }""", """{ "preview": "true" }""" })
        {
            File.WriteAllText(temp.File(EngineeringFeature.FileName), off);
            Assert.False(EngineeringFeature.Enabled(temp.Path), off);
        }

        File.WriteAllText(temp.File(EngineeringFeature.FileName), """{ "preview": true }""");
        Assert.True(EngineeringFeature.Enabled(temp.Path));
        Assert.False(EngineeringFeature.Enabled(temp.File("no-such-folder")));
    }

    [Fact]
    public void A_session_works_in_one_team_at_a_time_of_either_kind()
    {
        var teams = new TeamStore(null);
        teams.Add(new Team
        {
            Lead = "workflow-lead",
            Members = [new TeamMember { Role = "lead", Lead = true, Session = "workflow-lead" }, new TeamMember { Role = "reviewer", Session = "workflow-helper" }],
        });
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        Ok(s.Apply(run, new OperationDone(run.Operations.Single().OperationId, "run-worker"), T0));
        EngineeringRun[] runs = [run];

        Assert.Null(EngineeringFeature.WhyNotLead("free", teams, runs));
        Assert.Contains("running a workflow", EngineeringFeature.WhyNotLead("workflow-lead", teams, runs));
        Assert.Contains("collaborator in another session's workflow", EngineeringFeature.WhyNotLead("workflow-helper", teams, runs));
        Assert.Contains("leading an engineering run already", EngineeringFeature.WhyNotLead("lead", teams, runs));
        Assert.Contains("working in another session's engineering run", EngineeringFeature.WhyNotLead("run-worker", teams, runs));

        // And the other way round: a run's sessions can't start a workflow.
        Assert.Null(EngineeringFeature.WhyNotWorkflow("free", runs));
        Assert.Contains("leading an engineering run", EngineeringFeature.WhyNotWorkflow("lead", runs));
        Assert.Contains("working in another session's", EngineeringFeature.WhyNotWorkflow("run-worker", runs));

        // A run that was stopped has no claim on anyone.
        Ok(s.Apply(run, new Cancel(), T0));
        Assert.Null(EngineeringFeature.WhyNotLead("lead", teams, runs));
        Assert.Null(EngineeringFeature.WhyNotWorkflow("run-worker", runs));
    }

    // ---------------------------------------------------------------- time, and mending the candidate

    [Fact]
    public void A_workers_time_runs_from_when_its_session_has_its_brief_whether_or_not_it_reads_its_status()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        var a = Now(run, Of(run, "a"));
        // Until its session exists it has only so long to start.
        Assert.Equal((AttemptStatus.Reserved, T0.AddMinutes(run.Limits.LaunchMinutes)), (a.Status, a.Deadline));

        Ok(s.Apply(run, new OperationDone(run.Operations.Single(o => o.Kind == EngineeringOperation.Launch).OperationId, "session-1"), T0.AddMinutes(1)));
        Assert.Equal((AttemptStatus.Running, T0.AddMinutes(1 + run.Limits.TaskMinutes), WorkStatus.Running), (a.Status, a.Deadline, Of(run, "a").Status));
        // Reading its status afterwards changes nothing about that.
        Ok(s.Apply(run, new Acknowledge(a.AttemptId), T0.AddMinutes(20)));
        Assert.Equal(T0.AddMinutes(1 + run.Limits.TaskMinutes), a.Deadline);

        // Never handed in: past its time it's to be looked into, once.
        Ok(s.Apply(run, new Tick(), T0.AddMinutes(30)));
        Assert.DoesNotContain(run.Operations, o => o.Kind == EngineeringOperation.Reconcile);
        Ok(s.Apply(run, new Tick(), T0.AddMinutes(47)));
        Ok(s.Apply(run, new Tick(), T0.AddMinutes(48)));
        Assert.Equal(a.AttemptId, Assert.Single(run.Operations, o => o.Kind == EngineeringOperation.Reconcile).AttemptId);
        Assert.True(a.Overdue);
    }

    /// <summary>A run whose candidate was reviewed clean and whose checks came to <paramref name="outcome"/>, with rounds of mending to spare.</summary>
    internal static EngineeringRun Checked(string outcome)
    {
        var (s, run, _, _) = AtCandidate(fixes: 2);
        Review(s, run, "clean");
        // Looked at before anything is sent back: what the scheduler would do unasked.
        run.Limits.FixRounds = 0;
        Checks(s, run, outcome, "As the checks left it.");
        return run;
    }

    private static void Checks(EngineeringScheduler s, EngineeringRun run, string outcome, string? note = null) =>
        Ok(s.Apply(run, new RecordChecks(Now(run, Kind(run, TaskKind.Verification)).AttemptId, [Evidence(run, Now(run, Kind(run, TaskKind.Verification)), outcome, note)]), T0));

    [Fact]
    public void Failed_checks_send_the_candidate_back_to_be_mended_and_the_result_is_checked_and_reviewed_afresh()
    {
        var (s, run, checks, review) = AtCandidate(fixes: 1);
        Checks(s, run, CheckOutcome.Failed, "2 of 40 tests failed.");
        // The review of that candidate is still under way: nothing is sent back until it's in, so whoever mends it gets everything at once.
        Assert.DoesNotContain(run.Tasks, t => t.Kind == TaskKind.Fix);
        Assert.Equal("nothing_to_fix", s.Apply(run, new RequestFix(), T0).Code);
        Review(s, run, "findings");

        var fix = Kind(run, TaskKind.Fix);
        Assert.Equal((1, WorkStatus.Reserved, "writer"), (run.FixRound, fix.Status, Now(run, fix).RoleId));
        Assert.Equal(["commit-a"], Now(run, fix).InputCommits);   // it starts from the candidate exactly
        Assert.Equal(["writer"], fix.AllowedRoleIds);
        Assert.Equal(["a/"], fix.WriteScopes);   // where the plan's tasks could write, and no further
        Assert.Contains("2 of 40 tests failed.", fix.Acceptance[0]);
        Assert.Contains("Read it all.", fix.Acceptance[1]);
        // The checks and the review wait for it, and nothing said about the old candidate stands.
        Assert.Equal((WorkStatus.Pending, WorkStatus.Pending), (checks.Status, review.Status));
        Assert.Equal([fix.Id], checks.DependsOn);
        Assert.Equal([fix.Id], review.DependsOn);
        Assert.Equal(RunStatus.Verifying, EngineeringScheduler.Status(run));
        Assert.Same(fix, run.CandidateTask());

        var a = Now(run, fix);
        Assert.Equal("no_output", Fresh(s, run, a, fix, null).Code);
        Ok(WriterHandIn.Record(s, run, a.AttemptId, "commit-fix", T0));
        Assert.Equal(["commit-fix"], Now(run, checks).InputCommits);
        Assert.Equal(["commit-fix"], Now(run, review).InputCommits);
        // A result for the old candidate says nothing about the new one.
        var old = Evidence(run, Now(run, checks));
        old.CandidateCommit = "commit-a";
        Assert.Equal("stale_evidence", s.Apply(run, new RecordChecks(Now(run, checks).AttemptId, [old]), T0).Code);

        Checks(s, run, CheckOutcome.Passed);
        Review(s, run, "clean");
        Assert.Equal(RunStatus.Verified, EngineeringScheduler.Status(run));
        Assert.Equal("commit-fix", run.CandidateTask()!.OutputCommit);
        Assert.Single(run.Tasks, t => t.Kind == TaskKind.Fix);

        static EngineeringResult Fresh(EngineeringScheduler s, EngineeringRun run, EngineeringAttempt a, EngineeringTask fix, string? commit)
        {
            Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, fix.Id, a.AttemptId, a.HandoffId, "Mended."), T0));
            return WriterHandIn.Record(s, run, a.AttemptId, commit, T0);
        }
    }

    [Fact]
    public void The_candidate_is_sent_back_by_itself_only_so_often_and_never_for_what_failed_before_the_run_began()
    {
        void Mended(EngineeringScheduler s, EngineeringRun run, string commit)
        {
            var fix = run.Tasks.Last(t => t.Kind == TaskKind.Fix);
            var a = Now(run, fix);
            Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, fix.Id, a.AttemptId, a.HandoffId, "Mended."), T0));
            Ok(WriterHandIn.Record(s, run, a.AttemptId, commit, T0));
        }

        // A reviewer's finding alone is sent back too. One round allowed: the second time it's the person's.
        var (s, run, _, review) = AtCandidate(fixes: 1);
        Checks(s, run, CheckOutcome.Passed);
        Review(s, run, "findings");
        Mended(s, run, "fix-1");
        Checks(s, run, CheckOutcome.Passed);
        Review(s, run, "findings");
        Assert.Equal((1, 1, RunStatus.NeedsDecision), (run.FixRound, run.Tasks.Count(t => t.Kind == TaskKind.Fix), EngineeringScheduler.Status(run)));
        // They can have it mended once more, with a word of their own, or accept it; an agent has no such command.
        Assert.Equal(TaskKind.Fix, run.TaskOf(Ok(s.Apply(run, new RequestFix("Keep the public names.", DecisionBinding.Of(run, Kind(run, TaskKind.Review))), T0)).TaskId)!.Kind);
        Assert.Equal(2, run.FixRound);
        Assert.Contains("The person says: Keep the public names.", run.Tasks.Last().Acceptance);
        Assert.Equal(["fix-1"], Now(run, run.Tasks.Last()).InputCommits);   // from the latest candidate, not the first
        Mended(s, run, "fix-2");
        Checks(s, run, CheckOutcome.Passed);
        Review(s, run, "clean");
        Assert.Equal((RunStatus.Verified, "fix-2"), (EngineeringScheduler.Status(run), run.CandidateTask()!.OutputCommit));
        Assert.Equal("nothing_to_fix", s.Apply(run, new RequestFix(), T0).Code);

        // What failed the same way before the run began isn't taken up unasked, with rounds to spare; the person can ask.
        foreach (var outcome in new[] { CheckOutcome.ExistingFailure })
        {
            var (s2, before, _, _) = AtCandidate(fixes: 2);
            Review(s2, before, "clean");
            Checks(s2, before, outcome, "It failed before too.");
            Assert.Equal((0, RunStatus.NeedsDecision), (before.FixRound, EngineeringScheduler.Status(before)));
            Assert.True(EngineeringScheduler.Unsettled(before) is { Auto: false });
            Ok(s2.Apply(before, new RequestFix(null, DecisionBinding.Of(before, Kind(before, TaskKind.Verification))), T0));
            Assert.Equal(1, before.FixRound);
        }

        // Accepted as it is by the person: that's settled, and nothing is sent back for it. A stopped or paused run sends nothing back either.
        var (s3, accepted, checks3, _) = AtCandidate(fixes: 0);
        Review(s3, accepted, "clean");
        Checks(s3, accepted, CheckOutcome.Failed);
        accepted.Limits.FixRounds = 2;
        Ok(s3.Apply(accepted, new Pause(), T0));
        Assert.Equal(0, accepted.FixRound);
        Ok(s3.Apply(accepted, new Resume(), T0));
        Assert.Equal(1, accepted.FixRound);   // carried on: taken up now

        var (s4, settled, checks4, _) = AtCandidate(fixes: 0);
        Review(s4, settled, "clean");
        Checks(s4, settled, CheckOutcome.Failed);
        Ok(s4.Apply(settled, new AcceptException(checks4.Id, "Known.", DecisionBinding.Of(settled, checks4)), T0));
        settled.Limits.FixRounds = 2;
        Ok(s4.Apply(settled, new Tick(), T0));
        Assert.Equal((0, RunStatus.AcceptedWithException), (settled.FixRound, EngineeringScheduler.Status(settled)));
        _ = (review, checks3);
    }

    // ---------------------------------------------------------------- changing the plan, sharing sessions, counting

    private static PlannedTask Reworded(PlannedTask t, string title)
    {
        t.Title = title;
        return t;
    }

    [Fact]
    public void A_changed_plan_keeps_what_is_the_same_and_starts_over_only_what_isnt()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("b"), Planned("c", after: ["a"]))), T0));
        Finish(s, run, "a", "commit-a");
        var (a, b, c) = (Of(run, "a"), Of(run, "b"), Of(run, "c"));
        var (atB, atC) = (Now(run, b), Now(run, c));
        var gates = run.Tasks.Where(t => t.Kind != TaskKind.Implementation).Select(t => t.Id).ToList();

        // The same plan again changes nothing, and says so. One made for an older revision is refused.
        Assert.Equal("same_plan", s.Apply(run, new SubmitPlan("p2", 1, Plan(Planned("a"), Planned("b"), Planned("c", after: ["a"]))), T0).Code);
        Assert.Equal("stale_plan", s.Apply(run, new SubmitPlan("p3", 0, Plan(Planned("a"))), T0).Code);
        Assert.Equal(1, run.PlanRevision);

        // b is worded differently, and d is new. a and c are given exactly as they were.
        var r = Ok(s.Apply(run, new SubmitPlan("p4", 1, Plan(Planned("a"), Reworded(Planned("b"), "Do b another way"), Planned("c", after: ["a"]), Planned("d", after: ["b"]))), T0));
        Assert.Equal(2, run.PlanRevision);
        Assert.Equal((a.Id, WorkStatus.Accepted, "commit-a"), (Of(run, "a").Id, a.Status, a.OutputCommit));
        Assert.Equal((c.Id, atC.AttemptId, AttemptStatus.Reserved), (Of(run, "c").Id, Of(run, "c").CurrentAttemptId, atC.Status));
        Assert.Equal((a.Id, c.Id), (r.TaskIds!["a"], r.TaskIds["c"]));

        // Whoever was at b is stopped and can hand nothing in. b as it now reads is a task of its own, from the start.
        var b2 = Of(run, "b");
        Assert.NotEqual(b.Id, b2.Id);
        Assert.Equal(b2.Id, r.TaskIds["b"]);
        Assert.Equal(AttemptStatus.Revoked, atB.Status);
        Assert.Single(run.Operations, o => o.Kind == EngineeringOperation.Stop && o.AttemptId == atB.AttemptId);
        Assert.DoesNotContain(run.Operations, o => o.AttemptId == atB.AttemptId && o.Kind == EngineeringOperation.Launch && o.State == EngineeringOperation.PendingState);
        Assert.Equal("superseded", s.Apply(run, new SubmitResult(Id(), atB.WorkerId, b.Id, atB.AttemptId, atB.HandoffId, "late"), T0).Code);
        Assert.Equal((WorkStatus.Reserved, 1, atB.WorkerId), (b2.Status, Now(run, b2).Number, Now(run, b2).WorkerId));   // its place went to the new task
        Assert.Equal(WorkStatus.Pending, Of(run, "d").Status);
        Assert.Equal([b2.Id], Of(run, "d").DependsOn);

        // The combining, the checks and the review are new ones: they're about another set of pieces.
        Assert.DoesNotContain(run.Tasks, t => gates.Contains(t.Id));
        Assert.Equal([c.Id, Of(run, "d").Id], Kind(run, TaskKind.Integration).DependsOn);
        Assert.Equal(Enumerable.Range(0, run.Tasks.Count), run.Tasks.Select(t => t.Order));

        // Only the order of what waits is different: everything stands, the app's own tasks too.
        var standing = run.Tasks.Where(t => t.Kind != TaskKind.Implementation).Select(t => t.Id).ToList();
        Ok(s.Apply(run, new SubmitPlan("p5", 2, Plan(Planned("a"), Reworded(Planned("b"), "Do b another way"), Planned("c", after: ["a"]), Planned("d", after: ["b"], priority: 5))), T0));
        Assert.Equal((3, 5), (run.PlanRevision, Of(run, "d").Priority));
        Assert.Equal(standing, run.Tasks.Where(t => t.Kind != TaskKind.Implementation).Select(t => t.Id));
        Assert.Equal((b2.Id, AttemptStatus.Reserved), (Of(run, "b").Id, Now(run, b2).Status));
    }

    [Fact]
    public void A_plan_changed_while_the_candidate_is_being_checked_has_it_all_done_afresh()
    {
        var (s, run, checks, review) = AtCandidate();
        var (atChecks, atReview) = (Now(run, checks), Now(run, review));

        Ok(s.Apply(run, new SubmitPlan("p2", 1, Plan(Planned("a"), Planned("b"))), T0));

        // The reviewer is stopped; the app's own go at the checks is simply over. Nothing either says counts any more.
        Assert.Equal((AttemptStatus.Revoked, AttemptStatus.Revoked), (atChecks.Status, atReview.Status));
        Assert.Single(run.Operations, o => o.Kind == EngineeringOperation.Stop && o.AttemptId == atReview.AttemptId);
        Assert.DoesNotContain(run.Operations, o => o.Kind == EngineeringOperation.Stop && o.AttemptId == atChecks.AttemptId);
        Assert.False(s.Apply(run, new RecordChecks(atChecks.AttemptId, [Evidence(run, atChecks)]), T0).Ok);
        Assert.Equal("superseded", s.Apply(run, new SubmitResult(Id(), atReview.WorkerId, review.Id, atReview.AttemptId, atReview.HandoffId, "Read it.", "clean"), T0).Code);
        Assert.Empty(run.Evidence);
        // What was done and is still in the plan stays done; the rest waits for the new piece.
        Assert.Equal((WorkStatus.Accepted, "commit-a"), (Of(run, "a").Status, Of(run, "a").OutputCommit));
        Assert.Equal((WorkStatus.Pending, WorkStatus.Pending, WorkStatus.Pending), (Kind(run, TaskKind.Integration).Status, Kind(run, TaskKind.Verification).Status, Kind(run, TaskKind.Review).Status));
        Assert.Equal(RunStatus.Active, EngineeringScheduler.Status(run));
    }

    [Fact]
    public void A_plan_is_changed_only_so_often_and_not_once_the_run_is_over()
    {
        var (s, run) = (Scheduler(), NewRun());
        run.Limits.Replans = 1;
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        Ok(s.Apply(run, new SubmitPlan("p2", 1, Plan(Planned("a"), Planned("b"))), T0));
        Assert.Equal("replan_limit", s.Apply(run, new SubmitPlan("p3", 2, Plan(Planned("a"))), T0).Code);
        Assert.Equal(2, run.Tasks.Count(t => t.Kind == TaskKind.Implementation));
        // A plan that can't run is refused whole, as the first one would be, and changes nothing.
        var (s1, kept) = (Scheduler(), NewRun());
        Ok(s1.Apply(kept, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        Assert.Equal("invalid_plan", s1.Apply(kept, new SubmitPlan("p2", 1, Plan(Planned("a"), Planned("b", after: ["nowhere"]))), T0).Code);
        Assert.Equal((1, 1), (kept.PlanRevision, kept.Tasks.Count(t => t.Kind == TaskKind.Implementation)));

        var (s2, done, _, _) = AtCandidate();
        Checks(s2, done, CheckOutcome.Passed);
        Review(s2, done, "clean");
        Assert.Equal(RunStatus.Verified, EngineeringScheduler.Status(done));
        Assert.Equal("run_over", s2.Apply(done, new SubmitPlan("late", 1, Plan(Planned("a"), Planned("z"))), T0).Code);
    }

    [Fact]
    public void Runs_that_share_a_profiles_sessions_wait_for_each_other()
    {
        var (n, h, others) = (0, 0, 1);
        var s = new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h, _ => (others, 2));
        var run = NewRun();
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"), Planned("b"))), T0));

        // Its own limit is two, but another run has one of the profile's two.
        Assert.Equal((WorkStatus.Reserved, WorkStatus.Ready, 1), (Of(run, "a").Status, Of(run, "b").Status, EngineeringScheduler.Active(run)));
        Assert.Contains("this profile's runs may use 2 at once between them, and the others have 1", Of(run, "b").Note);

        others = 0;
        Ok(s.Apply(run, new Tick(), T0));
        Assert.Equal((WorkStatus.Reserved, 2), (Of(run, "b").Status, EngineeringScheduler.Active(run)));
    }

    [Fact]
    public void How_long_the_run_waits_for_the_person_to_decide_is_kept_from_when_it_comes_to_wait_and_a_go_says_when_it_was_ready_and_when_it_ended()
    {
        var (s, run, checks, _) = AtCandidate();
        run.StartedAt = T0;
        Review(s, run, "clean");
        static object Waited(EngineeringRun run, double minutes) => EngineeringBoard.Summary(run, T0.AddMinutes(minutes))["waits"]!["forYourDecision"]!.GetValue<object>().ToString()!;
        Assert.Empty(run.DecisionWaits);
        Assert.Equal("0", Waited(run, 1));   // it has never waited, and the run would have noted it: none, and known to be none

        // The checks fail at two minutes: the run can't settle that, and waits for the person from then.
        var go = Now(run, checks);
        Assert.Equal((checks.ReadyAt, (DateTime?)null), (go.ReadyAt, go.EndedAt));
        Assert.NotNull(go.ReadyAt);
        // As the runner hands it in: the evidence says what it was for, and each go made for it names it.
        var failed = Evidence(run, go, CheckOutcome.Failed, "1 test failed.");
        (failed.Purpose, failed.WaitedMs, failed.WaitedFor) = (CheckPurpose.Candidate, 12_000, "database");
        var goes = new[]
        {
            new CheckInvocation(CheckPurpose.Candidate, "tests", go.InputCommits[0], T0.AddMinutes(1), 30_000, 45_000, 12_000, "database", CheckOutcome.Failed, failed.EvidenceId),
            new CheckInvocation(CheckPurpose.Comparison, "tests", run.BaseCommit, T0.AddMinutes(1), 20_000, 21_000, 0, EvidenceId: failed.EvidenceId),
        };
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [failed], goes), T0.AddMinutes(2)));
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(run));
        Assert.Equal((T0.AddMinutes(2), null), (Assert.Single(run.DecisionWaits).From, run.DecisionWaits[0].To));
        Assert.Equal(T0.AddMinutes(2), go.EndedAt);
        Assert.Equal("3", Waited(run, 5));   // still waiting: measured to the time handed in
        // The goes that were made for it are kept with it, each with what it was for.
        Assert.Equal(goes, run.CheckGoes);

        // The person has the checks run again at four minutes: the wait is over, and stays two minutes whenever it is read.
        Ok(s.Apply(run, new Retry(checks.Id, DecisionBinding.Of(run, checks)), T0.AddMinutes(4)));
        Assert.Equal(T0.AddMinutes(4), run.DecisionWaits[0].To);
        Assert.Equal(("2", "2"), (Waited(run, 5), Waited(run, 50)));
        // They fail again at six, and are accepted as they are at nine: a second wait, added to the first.
        var again = Now(run, checks);
        Assert.NotEqual(go.AttemptId, again.AttemptId);
        Ok(s.Apply(run, new RecordChecks(again.AttemptId, [Evidence(run, again, CheckOutcome.Failed, "1 test failed.")]), T0.AddMinutes(6)));
        Ok(s.Apply(run, new AcceptException(checks.Id, "Known.", DecisionBinding.Of(run, checks)), T0.AddMinutes(9)));
        Assert.Equal([(T0.AddMinutes(2), (DateTime?)T0.AddMinutes(4)), (T0.AddMinutes(6), T0.AddMinutes(9))], run.DecisionWaits.Select(w => (w.From, w.To)));
        Assert.Equal("5", Waited(run, 60));
        var m = RunTimings.Of(run, T0.AddHours(1));
        Assert.Equal((TimeSpan.FromMinutes(5), 2, TimeSpan.FromSeconds(12)), (m.WaitingForDecision, m.DecisionWaits, m.WaitingForResource));
        // The first go kept what it was for; the second was recorded without, and is told from its evidence: counted, and said to be so.
        Assert.Equal((2, 1, 3), (m.ChecksFor(CheckPurpose.Candidate), m.ChecksFor(CheckPurpose.Comparison), m.Checks.Count));
        Assert.Contains(m.CannotTell, c => c.Contains("for the 1 of 3 told from the evidence"));
        Assert.Equal(2, EngineeringBoard.Summary(run, T0.AddHours(1))["checkRuns"]!.GetValue<int>());

        // Results that are refused keep nothing, their goes included.
        var (s2, other, checks2, _) = AtCandidate();
        var stale = Evidence(other, Now(other, checks2));
        stale.CandidateCommit = "an-earlier-candidate";
        Assert.Equal("stale_evidence", s2.Apply(other.Copy(), new RecordChecks(Now(other, checks2).AttemptId, [stale], goes), T0).Code);
        Assert.Empty(other.CheckGoes);

        // A run that was kept for a time by a LlamaTree that didn't note when it came to wait: how long isn't known, and is never shown as none.
        run.UpgradedFrom = 3;
        Assert.Equal(EngineeringBoard.Unknown, Waited(run, 60));
        Assert.Null(RunTimings.Of(run, T0.AddHours(1)).WaitingForDecision);
        Assert.Contains(RunTimings.Of(run, T0.AddHours(1)).CannotTell, c => c.StartsWith("How long the run stood waiting for the person to decide"));
    }

    [Fact]
    public void What_the_person_had_to_do_is_counted_and_a_run_that_ends_says_when()
    {
        var (s, run, checks, _) = AtCandidate();
        run.StartedAt = T0;
        Review(s, run, "clean");
        Checks(s, run, CheckOutcome.Failed);
        Assert.Equal((0, null), (run.Interventions, run.EndedAt));

        Ok(s.Apply(run, new Retry(checks.Id, DecisionBinding.Of(run, checks)), T0.AddMinutes(1)));
        Checks(s, run, CheckOutcome.Failed);
        Ok(s.Apply(run, new AcceptException(checks.Id, "Known.", DecisionBinding.Of(run, checks)), T0.AddMinutes(5)));
        Assert.Equal((2, T0.AddMinutes(5), RunStatus.AcceptedWithException), (run.Interventions, run.EndedAt, EngineeringScheduler.Status(run)));

        // Read an hour later, it's still the five minutes it took.
        var numbers = EngineeringBoard.Summary(run, T0.AddHours(1));
        Assert.Equal((5.0, 2, 2, 0), (numbers["minutes"]!.GetValue<double>(), numbers["yourDecisions"]!.GetValue<int>(), numbers["checkRuns"]!.GetValue<int>(), numbers["checkRunsPassed"]!.GetValue<int>()));
        Assert.Equal((1, 1, 2), (numbers["tasks"]!.GetValue<int>(), numbers["tasksDone"]!.GetValue<int>(), numbers["sessions"]!.GetValue<int>()));
        Assert.Contains("not known", numbers["usage"]!.GetValue<string>());
    }

    [Fact]
    public void Two_reviewers_of_one_candidate_dont_confer_until_both_reviews_are_in()
    {
        var (s, run) = (Scheduler(), NewRun(active: 3));
        run.Roles.Add(new EngineeringRole { Id = "second", Title = "Second reviewer", Reviews = true });
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        Ok(s.Apply(run, new OperationDone(run.Operations.Single(o => o.Kind == EngineeringOperation.Launch).OperationId, "writer-1"), T0));
        Finish(s, run, "a", "commit-a");
        Ok(s.Apply(run, new Capture(Now(run, Kind(run, TaskKind.Integration)).AttemptId, "commit-a"), T0));
        var reviews = run.Tasks.Where(t => t.Kind == TaskKind.Review).ToList();
        Assert.Equal(2, reviews.Count);
        for (var i = 0; i < reviews.Count; i++)
            Ok(s.Apply(run, new OperationDone(run.Operations.Single(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == reviews[i].CurrentAttemptId).OperationId, "review-" + i), T0));
        IReadOnlyList<(string Id, string Name)> known = [("review-0", "First"), ("review-1", "Second"), ("lead", "Lead"), ("writer-1", "Writer")];
        string? Refused(string from, string to) => EngineeringPolicy.Refusal(from, "send_message", to, [run], known);

        Assert.Contains("each review is made on its own", Refused("review-0", "review-1"));
        Assert.Contains("each review is made on its own", Refused("review-1", "First"));   // by name too
        // Anyone else they can write to, and be written to by.
        Assert.Null(Refused("review-0", "lead"));
        Assert.Null(Refused("lead", "review-0"));
        Assert.Null(Refused("writer-1", "review-1"));

        // One is in: it still can't tell the other what it found.
        var first = Now(run, reviews[0]);
        Ok(s.Apply(run, new SubmitResult(Id(), first.WorkerId, reviews[0].Id, first.AttemptId, first.HandoffId, "Read it all.", "findings"), T0));
        Ok(s.Apply(run, new Capture(first.AttemptId, null), T0));
        Assert.NotNull(Refused("review-0", "review-1"));
        Assert.NotNull(Refused("review-1", "review-0"));

        var second = Now(run, reviews[1]);
        Ok(s.Apply(run, new SubmitResult(Id(), second.WorkerId, reviews[1].Id, second.AttemptId, second.HandoffId, "Read it all.", "clean"), T0));
        Ok(s.Apply(run, new Capture(second.AttemptId, null), T0));
        Assert.Null(Refused("review-0", "review-1"));
    }

    [Fact]
    public void An_attempt_held_for_the_window_loses_no_time_and_says_why()
    {
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        var a = Of(run, "a");
        var due = Now(run, a).Deadline!.Value;
        Ok(s.Apply(run, new Hold(Now(run, a).AttemptId, "Its session starts once LlamaTree's window is open."), T0.AddMinutes(1)));
        Assert.Null(Now(run, a).Deadline);
        Assert.Contains("window", a.Note);
        // An hour on, nothing is late.
        Ok(s.Apply(run, new Tick(), T0.AddHours(1)));
        Assert.False(Now(run, a).Overdue);
        Ok(s.Apply(run, new Unhold(Now(run, a).AttemptId), T0.AddHours(1)));
        Assert.Equal(T0.AddHours(1) + (due - T0.AddMinutes(1)), Now(run, a).Deadline);
        Assert.Null(a.Note);
        Assert.Equal("superseded", s.Apply(run, new Unhold(Now(run, a).AttemptId), T0.AddHours(1)).Code);
    }

    [Fact]
    public void A_task_left_for_a_free_worker_that_nobody_takes_is_given_out_in_the_end()
    {
        var (s, run) = (Scheduler(), NewRun(auto: false));
        run.Workers = [new EngineeringWorker { Id = "w1", RoleId = "writer", SessionId = "s1" }];
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        var a = Of(run, "a");
        Assert.Equal(WorkStatus.Ready, a.Status);
        Assert.True(EngineeringScheduler.Claimable(run, a, T0.AddMinutes(1)));
        Ok(s.Apply(run, new Tick(), T0.AddMinutes(run.Limits.LaunchMinutes + 1)));
        Assert.True(WorkStatus.Held(a.Status));
        Assert.Equal("w1", Now(run, a).WorkerId);
    }

    [Fact]
    public void A_free_worker_whose_session_is_gone_no_longer_holds_a_task_back()
    {
        var (s, run) = (Scheduler(), NewRun(auto: false));
        run.Workers = [new EngineeringWorker { Id = "w1", RoleId = "writer", SessionId = "s1" }];
        Ok(s.Apply(run, new SubmitPlan("p1", 0, Plan(Planned("a"))), T0));
        Assert.Equal(WorkStatus.Ready, Of(run, "a").Status);
        Assert.Equal("superseded", s.Apply(run, new SessionGone("w1", "another"), T0).Code);
        Ok(s.Apply(run, new SessionGone("w1", "s1"), T0));
        Assert.True(WorkStatus.Held(Of(run, "a").Status));
    }
}
