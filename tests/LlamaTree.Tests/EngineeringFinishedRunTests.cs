using System.Text.Json;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// A run that is over stays as it ended: stopping, pausing or carrying on, asked for from a window that was showing it
/// while it was still under way, is refused where the run takes its commands in turn, with a code the window shows
/// plainly. A run still under way is stopped and paused as ever. Where the order matters, a barrier holds the save
/// that ends the run: no test here waits for time to pass.
/// </summary>
public class EngineeringFinishedRunTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static EngineeringAttempt Of(EngineeringRun run, string kind) => run.Attempt(run.Tasks.Single(t => t.Kind == kind).CurrentAttemptId)!;

    /// <summary>A run with one piece recorded, combined and reviewed clean, whose checks are still running: what they come to ends it.</summary>
    private static (EngineeringScheduler S, EngineeringRun Run, RecordChecks Last) BeforeItsLastCheck()
    {
        var (n, h) = (0, 0);
        var s = new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Goal = "Do a.", Limits = new EngineeringLimits { FixRounds = 0 },
            Checks = [new CheckProfile { Id = "checks", Name = "Checks" }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true }],
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }), T0));
        var a = Of(run, TaskKind.Implementation);
        Ok(s.Apply(run, new SubmitResult("s-a", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "Done."), T0));
        Ok(WriterHandIn.Record(s, run, a.AttemptId, "piece", T0));
        Ok(s.Apply(run, new Capture(Of(run, TaskKind.Integration).AttemptId, "candidate"), T0));
        var r = Of(run, TaskKind.Review);
        Ok(s.Apply(run, new SubmitResult("s-r", r.WorkerId, r.TaskId, r.AttemptId, r.HandoffId, "Read it all.", EngineeringScheduler.Clean), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null, Unchanged: true), T0));
        Assert.Equal(RunStatus.Verifying, EngineeringScheduler.Status(run));
        var last = new RecordChecks(Of(run, TaskKind.Verification).AttemptId,
            [new EngineeringEvidence { EvidenceId = "e1", RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "candidate", TreeId = "tree-candidate", PlanRevision = 1, Outcome = CheckOutcome.Passed, At = T0 }]);
        return (s, run, last);
    }

    private static JsonElement Decision(string action, string run) => JsonDocument.Parse(JsonSerializer.Serialize(new { action, run })).RootElement;

    [Theory]
    [InlineData("stop")]
    [InlineData("pause")]
    [InlineData("resume")]
    public async Task A_stop_or_pause_confirmed_after_the_last_check_finished_changes_nothing_of_the_finished_run(string action)
    {
        var (s, run, last) = BeforeItsLastCheck();
        // The save that ends the run is held: the window still shows a run under way, and the person confirms there.
        var (reached, open) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        await using var coordinator = new EngineeringCoordinator(run, s, save: async kept =>
        {
            if (!RunStatus.Over(EngineeringScheduler.Status(kept))) return;
            reached.TrySetResult();
            await open.Task;
        });
        var ending = coordinator.SendAsync(last);
        await reached.Task.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.False(RunStatus.Over(EngineeringScheduler.Status(coordinator.Run)));   // as the window still shows it
        var clicked = coordinator.SendAsync(AppHost.EngineeringDecision(Decision(action, coordinator.Run.RunId)));
        open.SetResult();
        Ok(await ending);

        var refused = await clicked;
        var now = coordinator.Run;
        Assert.True(!refused.Ok && refused.Code == EngineeringScheduler.RunOver,
            $"\"{action}\", confirmed after the run had finished, was answered {(refused.Ok ? "as done" : refused.Code)}: the run is now {EngineeringScheduler.Status(now)} (phase {now.Phase}), its result {EngineeringBoard.Result(now)?.Commit ?? "hidden"}.");
        Assert.Contains("is over", refused.Message);
        Assert.Equal((RunStatus.Verified, RunPhase.Active, "candidate"), (EngineeringScheduler.Status(now), now.Phase, EngineeringBoard.Result(now)?.Commit));
        Assert.DoesNotContain(now.Tasks, t => t.Status == WorkStatus.Cancelled);
        Assert.NotNull(now.EndedAt);
    }

    [Fact]
    public async Task A_run_still_under_way_is_paused_carried_on_and_stopped_as_ever_and_a_decision_for_another_run_is_refused()
    {
        var (s, run, _) = BeforeItsLastCheck();
        await using var coordinator = new EngineeringCoordinator(run, s);

        // Sent for the run that was displayed: one for another run changes nothing here.
        var other = await coordinator.SendAsync(AppHost.EngineeringDecision(Decision("stop", "another-run")));
        Assert.Equal((false, EngineeringScheduler.WrongRun, RunPhase.Active), (other.Ok, other.Code, coordinator.Run.Phase));

        Ok(await coordinator.SendAsync(AppHost.EngineeringDecision(Decision("pause", "run1"))));
        Assert.Equal(RunStatus.Paused, EngineeringScheduler.Status(coordinator.Run));
        Ok(await coordinator.SendAsync(AppHost.EngineeringDecision(Decision("resume", "run1"))));
        Assert.Equal(RunStatus.Verifying, EngineeringScheduler.Status(coordinator.Run));
        Ok(await coordinator.SendAsync(AppHost.EngineeringDecision(Decision("stop", "run1"))));
        Assert.Equal((RunStatus.Cancelled, AttemptStatus.Revoked), (EngineeringScheduler.Status(coordinator.Run), Of(coordinator.Run, TaskKind.Verification).Status));
        // Stopped is over too: asked again, it says so and nothing changes.
        Assert.Equal("cancelled", (await coordinator.SendAsync(new Cancel())).Code);
        Assert.Equal(EngineeringScheduler.RunOver, (await coordinator.SendAsync(new Pause())).Code);
    }
}
