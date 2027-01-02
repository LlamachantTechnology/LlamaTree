using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// For a test that needs a writer's work recorded and isn't about how that is done: the only way there is, its folder
/// frozen as a commit (<see cref="Freeze"/>) and that commit confirmed by its worker with the token for it
/// (<see cref="ConfirmResult"/>). The tree is named after the commit.
/// </summary>
internal static class WriterHandIn
{
    private static int confirmed;

    /// <summary>Freezes <paramref name="commit"/> for the attempt and confirms it as its worker would. What the first step that was refused answered, else the confirmation's answer.</summary>
    public static EngineeringResult Record(EngineeringScheduler s, EngineeringRun run, string attemptId, string? commit, DateTime now)
    {
        var frozen = s.Apply(run, new Freeze(attemptId, commit ?? "", commit == null ? "" : "tree-of-" + commit), now);
        return frozen.Ok ? s.Apply(run, Confirmation(run, attemptId), now) : frozen;
    }

    /// <summary>As <see cref="Record"/>, through a run's coordinator.</summary>
    public static async Task<EngineeringResult> RecordAsync(EngineeringCoordinator coordinator, string attemptId, string? commit)
    {
        var frozen = await coordinator.SendAsync(new Freeze(attemptId, commit ?? "", commit == null ? "" : "tree-of-" + commit));
        return frozen.Ok ? await coordinator.SendAsync(Confirmation(coordinator.Run, attemptId)) : frozen;
    }

    private static ConfirmResult Confirmation(EngineeringRun run, string attemptId)
    {
        var a = run.Attempt(attemptId)!;
        return new ConfirmResult("recorded-" + Interlocked.Increment(ref confirmed), a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, EngineeringScheduler.CaptureToken(a)!);
    }
}

/// <summary>
/// A writer's work becomes its task's result in one way only: its folder is frozen and its worker confirms what was
/// frozen. Nothing else records it, whoever sends it and however it is wrapped; and a step's outcome is taken only for
/// the step it is the outcome of. Reviews and LlamaTree's own combining are recorded as they were.
/// </summary>
public class EngineeringWriterCaptureTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private static (EngineeringScheduler S, EngineeringRun Run) Planned()
    {
        var (n, h) = (0, 0);
        var s = new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
        var run = new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base", Limits = new EngineeringLimits { MaxActive = 2, FixRounds = 0 },
            Checks = [new CheckProfile { Id = "tests", Name = "Tests" }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true }],
        };
        var planned = s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal
        {
            Tasks = [.. new[] { "a", "b" }.Select(k => new PlannedTask { Key = k, Title = "Do " + k, AllowedRoleIds = ["writer"], WriteScopes = [k + "/"], Acceptance = [k + " works"] })],
        }), T0);
        Assert.True(planned.Ok, planned.Message);
        return (s, run);
    }

    private static EngineeringAttempt Of(EngineeringRun run, string key) => run.Attempt(run.Tasks.Single(t => t.Key == key).CurrentAttemptId)!;
    private static EngineeringAttempt OfKind(EngineeringRun run, string kind) => run.Attempt(run.Tasks.Single(t => t.Kind == kind).CurrentAttemptId)!;
    private static EngineeringOperation Step(EngineeringRun run, string kind, EngineeringAttempt a) => run.Operations.Single(o => o.Kind == kind && o.AttemptId == a.AttemptId);

    [Fact]
    public void A_writers_work_is_recorded_only_by_its_confirmation_and_never_by_a_capture_direct_or_wrapped_before_or_after_its_folder_is_frozen()
    {
        var (s, run) = Planned();
        var (a, b) = (Of(run, "a"), Of(run, "b"));
        var task = run.TaskOf(a.TaskId)!;
        EngineeringResult Do(EngineeringCommand c) => s.Apply(run, c, T0);
        void Unrecorded(string after) => Assert.True(a.Status == AttemptStatus.Submitted && a.OutputCommit == null && task.OutputCommit == null && task.Status == WorkStatus.Submitted,
            $"After {after}, the writer's task is {task.Status} with the result {task.OutputCommit ?? "none"}, which its worker never confirmed.");

        Assert.True(Do(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done")).Ok);
        var step = Step(run, EngineeringOperation.Capture, a);

        // Before anything is frozen: said to be recorded, by itself or as what the step came to.
        Assert.Equal(EngineeringScheduler.ConfirmRequired, Do(new Capture(a.AttemptId, "commit-x", OutputTree: "tree-x")).Code);
        Unrecorded("a capture with nothing frozen");
        Assert.Equal(EngineeringScheduler.ConfirmRequired, Do(new Finish(step.OperationId, new Capture(a.AttemptId, "commit-x", OutputTree: "tree-x"))).Code);
        Unrecorded("a capture wrapped in its step with nothing frozen");
        Assert.Equal(EngineeringOperation.PendingState, step.State);   // the step is still to be done: the folder is still to be frozen

        // A step's outcome is taken for that step only: not for another attempt's step, nor for a step of another kind.
        Assert.True(Do(new SubmitResult("s2", b.WorkerId, b.TaskId, b.AttemptId, b.HandoffId, "done")).Ok);
        Assert.Equal(EngineeringScheduler.WrongOperation, Do(new Finish(Step(run, EngineeringOperation.Capture, b).OperationId, new Freeze(a.AttemptId, "commit-x", "tree-x"))).Code);
        Assert.Equal(EngineeringScheduler.WrongOperation, Do(new Finish(Step(run, EngineeringOperation.Launch, a).OperationId, new Freeze(a.AttemptId, "commit-x", "tree-x"))).Code);
        Assert.Null(a.FrozenCommit);

        // Frozen, by the step that freezes: the commit is kept, and is nobody's result yet.
        Assert.True(Do(new Finish(step.OperationId, new Freeze(a.AttemptId, "commit-1", "tree-1"))).Ok);
        Assert.Equal((EngineeringOperation.Done, "commit-1"), (step.State, a.FrozenCommit));

        // After: the very commit that was frozen, with any tree and no token, direct or through the step used again.
        Assert.Equal(EngineeringScheduler.ConfirmRequired, Do(new Capture(a.AttemptId, "commit-1", OutputTree: "another-tree")).Code);
        Unrecorded("a capture of the frozen commit with no token");
        Assert.False(Do(new Finish(step.OperationId, new Capture(a.AttemptId, "commit-1", OutputTree: "another-tree"))).Ok);
        Unrecorded("a capture wrapped in a step that was already done");
        // Nor is a step that is done taken for what freezes it again as something else.
        Assert.Equal(EngineeringScheduler.OperationOver, Do(new Finish(step.OperationId, new Freeze(a.AttemptId, "commit-2", "tree-2"))).Code);
        Assert.Equal(("commit-1", "tree-1"), (a.FrozenCommit, a.FrozenTree));

        // Control: its worker's confirmation, with the token for what was frozen, records exactly that.
        Assert.True(Do(new ConfirmResult("c1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, EngineeringScheduler.CaptureToken(a)!)).Ok);
        Assert.Equal((AttemptStatus.Accepted, "commit-1", "tree-1", "commit-1", WorkStatus.Accepted), (a.Status, a.OutputCommit, a.OutputTree, task.OutputCommit, task.Status));
    }

    [Fact]
    public void A_review_and_the_apps_own_combining_are_still_recorded_by_a_capture_and_a_step_that_failed_still_fails_its_attempt()
    {
        var (s, run) = Planned();
        EngineeringResult Do(EngineeringCommand c) => s.Apply(run, c, T0);
        foreach (var key in new[] { "a", "b" })
        {
            var w = Of(run, key);
            Assert.True(Do(new SubmitResult("s-" + key, w.WorkerId, w.TaskId, w.AttemptId, w.HandoffId, "done")).Ok);
            var recorded = WriterHandIn.Record(s, run, w.AttemptId, "commit-" + key, T0);
            Assert.True(recorded.Ok, recorded.Code + ": " + recorded.Message);
        }

        // The combining is LlamaTree's own: what it came to is recorded with the step's being done, in one change.
        var combining = OfKind(run, TaskKind.Integration);
        var combine = Step(run, EngineeringOperation.Integrate, combining);
        Assert.True(Do(new Finish(combine.OperationId, new Capture(combining.AttemptId, "candidate", OutputTree: "tree-c"))).Ok);
        Assert.Equal((AttemptStatus.Accepted, "candidate", "tree-c", EngineeringOperation.Done), (combining.Status, combining.OutputCommit, combining.OutputTree, combine.State));

        // A review is handed in with its verdict, and recorded once its folder was compared: no commit, and nothing to confirm.
        var review = OfKind(run, TaskKind.Review);
        Assert.True(Do(new SubmitResult("s-r", review.WorkerId, review.TaskId, review.AttemptId, review.HandoffId, "Read it all.", EngineeringScheduler.Clean)).Ok);
        Assert.True(Do(new Finish(Step(run, EngineeringOperation.Capture, review).OperationId, new Capture(review.AttemptId, null, Unchanged: true))).Ok);
        Assert.Equal((AttemptStatus.Accepted, true, WorkStatus.Accepted), (review.Status, review.FolderUnchanged, run.TaskOf(review.TaskId)!.Status));

        // A step that was marked done when its session was bound, and whose session then couldn't be started, still fails its attempt.
        var (s2, other) = Planned();
        var a = Of(other, "a");
        var launch = Step(other, EngineeringOperation.Launch, a);
        Assert.True(s2.Apply(other, new OperationDone(launch.OperationId, "session-a"), T0).Ok);
        Assert.Equal((EngineeringOperation.Done, AttemptStatus.Running), (launch.State, a.Status));
        Assert.True(s2.Apply(other, new Finish(launch.OperationId, new Fail(a.AttemptId, "Its session couldn't be started.")), T0).Ok);
        Assert.Equal((AttemptStatus.Failed, WorkStatus.Failed), (a.Status, other.TaskOf(a.TaskId)!.Status));
    }
}
