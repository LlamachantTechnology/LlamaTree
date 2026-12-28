using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// A worker has a stated time to confirm what was frozen for its hand-in. A first confirmation that comes after it is
/// not taken, by the clock of the very turn it is decided in: whether or not anyone has yet noticed that the time is
/// up, and before whoever looks into it has stopped the session. One that came in time is taken, and sent again
/// later it is answered as it was. Every moment here is given to the rules: nothing waits for time to pass.
/// </summary>
public class EngineeringConfirmTimeTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    /// <summary>A run whose one writer has handed in, and whose folder was frozen at <see cref="T0"/>: it has ten minutes to confirm.</summary>
    private static (EngineeringScheduler S, EngineeringRun Run, EngineeringAttempt A, ConfirmResult Confirm) Frozen()
    {
        var (n, h) = (0, 0);
        var s = new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Goal = "Do a.", Limits = new EngineeringLimits { LaunchMinutes = 10 },
            Checks = [new CheckProfile { Id = "checks", Name = "Checks" }], Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true }],
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }), T0));
        var a = run.Attempt(run.Tasks.Single(t => t.Key == "a").CurrentAttemptId)!;
        Ok(s.Apply(run, new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "Done."), T0));
        Ok(s.Apply(run, new Freeze(a.AttemptId, "piece", "tree-of-piece"), T0));
        Assert.Equal(T0.AddMinutes(10), a.Deadline);
        return (s, run, a, new ConfirmResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, EngineeringScheduler.CaptureToken(a)!));
    }

    [Theory]
    [InlineData(false)]   // nobody has looked at the clock yet
    [InlineData(true)]    // the clock was looked at: the attempt is past its time, and what looks into it hasn't yet stopped it
    public void A_first_confirmation_after_the_time_given_for_it_records_nothing_whether_or_not_the_clock_was_looked_at(bool ticked)
    {
        var (s, run, a, confirm) = Frozen();
        var late = T0.AddMinutes(10);   // the very moment the time is up
        if (ticked)
        {
            Ok(s.Apply(run, new Tick(), late));
            // Held here, as at a barrier: the look into it is noted and not yet carried out, so nothing has interrupted the attempt.
            Assert.True(a.Overdue && a.Status == AttemptStatus.Submitted);
            Assert.Single(run.Operations, o => o.Kind == EngineeringOperation.Reconcile && o.State == EngineeringOperation.PendingState);
        }

        var refused = s.Apply(run.Copy(), confirm, late);
        Assert.True(!refused.Ok && refused.Code == "confirm_late",
            $"A first confirmation at {late:HH:mm}, when the time to confirm ended at {a.Deadline:HH:mm}{(ticked ? " and the attempt was already marked as past its time" : "")}, was answered {(refused.Ok ? "as recorded" : refused.Code)}.");
        Assert.Contains("10 minutes", refused.Message);
        // Tried on the run itself, nothing is recorded either, and later still it is no different.
        Assert.False(s.Apply(run.Copy(), confirm with { RequestId = "s2" }, late.AddHours(1)).Ok);
        Assert.Equal((AttemptStatus.Submitted, null, null), (a.Status, a.OutputCommit, run.Tasks.Single(t => t.Key == "a").OutputCommit));

        // What looks into it then holds the task for the person, as ever, with the commit kept.
        if (!ticked) Ok(s.Apply(run, new Tick(), late));
        var look = run.Operations.Single(o => o.Kind == EngineeringOperation.Reconcile);
        Ok(s.Apply(run, new Finish(look.OperationId, new Interrupt(a.AttemptId, "It didn't confirm in time.")), late));
        Assert.Equal((AttemptStatus.Interrupted, "piece"), (a.Status, a.FrozenCommit));
        Assert.Equal("superseded", s.Apply(run, confirm with { RequestId = "s3" }, late).Code);
    }

    [Fact]
    public void A_confirmation_in_time_is_recorded_and_the_same_one_sent_again_after_the_time_is_answered_as_it_was()
    {
        var (s, run, a, confirm) = Frozen();
        var inTime = T0.AddMinutes(10).AddSeconds(-1);

        var done = Ok(s.Apply(run, confirm, inTime));
        Assert.Equal((AttemptStatus.Accepted, "piece", "tree-of-piece", null), (a.Status, a.OutputCommit, a.OutputTree, a.Deadline));

        // Its answer was lost, and it is sent again long after: the same request is answered as it was, and so is the same token under a new id.
        var again = s.Apply(run.Copy(), confirm, T0.AddHours(3));
        Assert.True(again.Ok && again.Replayed && again.Version == done.Version);
        Ok(s.Apply(run, confirm with { RequestId = "s2" }, T0.AddHours(3)));
        Assert.Equal("piece", run.Tasks.Single(t => t.Key == "a").OutputCommit);
        // And the clock, looked at later, finds nothing past its time.
        Ok(s.Apply(run, new Tick(), T0.AddHours(3)));
        Assert.DoesNotContain(run.Operations, o => o.Kind == EngineeringOperation.Reconcile);
    }
}
