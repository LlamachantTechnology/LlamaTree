using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// What the person accepted as it was is kept when the candidate it was accepted for is sent back to be mended: as
/// history, with the reason, what exactly it was given for and when, and when it stopped standing. It is shown in the
/// run's record, and is never applied to the candidate that comes after. The scheduler is given each moment: no clock.
/// </summary>
public class EngineeringDecisionHistoryTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static EngineeringAttempt Now(EngineeringRun run, EngineeringTask t) => run.Attempt(t.CurrentAttemptId)!;

    private static void Checked(EngineeringScheduler s, EngineeringRun run, string id)
    {
        var go = Now(run, run.Tasks.Single(t => t.Kind == TaskKind.Verification));
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [new EngineeringEvidence { EvidenceId = id, RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1, CandidateCommit = go.InputCommits.Single(), TreeId = EngineeringBehaviour.TreeOf(run, go.InputCommits.Single()) ?? "tree-" + go.InputCommits.Single(), PlanRevision = run.PlanRevision, Outcome = CheckOutcome.Passed, BaselineId = "pre1", At = T0,
            Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 3, Failed = 0, Counted = Counting.Report, NamesRef = "names-" + id, Outcome = StepOutcome.Passed, Origin = SeenStrictly.Origin() }] }]), T0));
    }

    private static void Reviewed(EngineeringScheduler s, EngineeringRun run, EngineeringTask review, string verdict, string request)
    {
        var r = Now(run, review);
        SeenStrictly.Held(r);
        Ok(s.Apply(run, new SubmitResult(request, r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all (" + verdict + ").", verdict), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null, Unchanged: true), T0));
    }

    /// <summary>A run with two reviewers and no mending by itself, its first candidate checked, and each reviewer having handed in <paramref name="verdicts"/>.</summary>
    private static (EngineeringScheduler S, EngineeringRun Run, List<EngineeringTask> Reviews) AtCandidate(params string[] verdicts)
    {
        var (n, h) = (0, 0);
        var s = new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Goal = "Do a.", Limits = new EngineeringLimits { FixRounds = 0, MaxActive = 3 },   // nothing is mended by itself
            Checks = [new CheckProfile { Id = "checks", Name = "Checks", Steps = [new CheckStep { Id = "c1", Executable = "dotnet", Arguments = ["test"], Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/*.trx" }] }],
            Preflight = new EngineeringPreflight { Id = "pre1", Checks = [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed }] },
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true }, new EngineeringRole { Id = "first", Title = "First reviewer", Reviews = true }, new EngineeringRole { Id = "second", Title = "Second reviewer", Reviews = true }],
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }), T0));
        var a = Now(run, run.Tasks.Single(t => t.Key == "a"));
        Ok(s.Apply(run, new SubmitResult("s-a", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "Done."), T0));
        Ok(WriterHandIn.Record(s, run, a.AttemptId, "piece", T0));
        Ok(s.Apply(run, new Capture(Now(run, run.Tasks.Single(t => t.Kind == TaskKind.Integration)).AttemptId, "candidate1"), T0));
        Checked(s, run, "e1");
        var reviews = run.Tasks.Where(t => t.Kind == TaskKind.Review).ToList();
        for (var i = 0; i < reviews.Count; i++) Reviewed(s, run, reviews[i], verdicts[i], "s-r" + i);
        return (s, run, reviews);
    }

    [Fact]
    public void A_finding_accepted_before_another_is_sent_to_be_mended_is_kept_as_history_and_not_applied_to_the_next_candidate()
    {
        var (s, run, reviews) = AtCandidate(EngineeringScheduler.Findings, EngineeringScheduler.Findings);
        var (accepted, mended) = (T0.AddMinutes(5), T0.AddMinutes(9));

        // The first finding is accepted as it is, for exactly what was shown. The second is still open.
        var seen = DecisionBinding.Of(run, reviews[0]);
        Ok(s.Apply(run, new AcceptException(reviews[0].Id, "Known, and harmless here.", seen), accepted));
        Assert.Equal((RunStatus.NeedsDecision, "Known, and harmless here.", 0), (EngineeringScheduler.Status(run), reviews[0].Exception, run.FixRound));
        Assert.Empty(run.SupersededDecisions);   // it stands: nothing is history yet

        // The second is sent to be mended: the candidate that was accepted with the first finding is no longer the candidate.
        Ok(s.Apply(run, new RequestFix(null, DecisionBinding.Of(run, reviews[1])), mended));

        // Nothing of the old decision is applied to what comes next…
        Assert.All(reviews, r => Assert.Equal((null, null, null, WorkStatus.Pending), (r.Exception, r.ExceptionFor, r.ExceptionAt, r.Status)));
        // …and it is kept: what, for which binding, when, why, and when it stopped standing.
        var kept = Assert.Single(run.SupersededDecisions);
        Assert.Equal((reviews[0].Id, reviews[0].Title, "Known, and harmless here.", seen, (DateTime?)accepted, mended), (kept.TaskId, kept.What, kept.Reason, kept.For, kept.At, kept.SupersededAt));
        Assert.Equal(("candidate1", seen.ReviewAttempt), (kept.For!.Candidate, kept.For.ReviewAttempt));
        Assert.Contains("mended", kept.Why);

        // The record shows it as an earlier decision, apart from what the result as it is was accepted with.
        var record = EngineeringRecord.Build(run, _ => null, mended);
        Assert.Empty(record["accepted"]!.AsArray());
        var earlier = Assert.Single(record["acceptedEarlier"]!.AsArray())!;
        Assert.Equal(("Known, and harmless here.", "candidate1", accepted.ToString("o"), mended.ToString("o")),
            (earlier["reason"]!.GetValue<string>(), earlier["for"]!["candidate"]!.GetValue<string>(), earlier["at"]!.GetValue<string>(), earlier["supersededAt"]!.GetValue<string>()));
        var text = EngineeringRecord.Text(record);
        Assert.Contains("Known, and harmless here.", text);
        Assert.Contains("no longer stands", text);

        // The next candidate is checked and reviewed from nothing, and comes out verified: the old acceptance waives nothing of it.
        var fix = Now(run, run.Tasks.Single(t => t.Kind == TaskKind.Fix));
        Ok(s.Apply(run, new SubmitResult("s-f", fix.WorkerId, fix.TaskId, fix.AttemptId, fix.HandoffId, "Mended."), mended));
        Ok(WriterHandIn.Record(s, run, fix.AttemptId, "candidate2", mended));
        Checked(s, run, "e2");
        for (var i = 0; i < reviews.Count; i++) Reviewed(s, run, reviews[i], EngineeringScheduler.Clean, "s-again" + i);
        var decision = ResultDecision.Of(run);
        Assert.Equal((RunStatus.Verified, ResultLabel.Verified, "candidate2"), (EngineeringScheduler.Status(run), decision.Label, decision.Commit));
        var after = EngineeringRecord.Build(run, _ => null, mended);
        Assert.Empty(after["accepted"]!.AsArray());
        Assert.Single(after["acceptedEarlier"]!.AsArray());   // still told, as what was decided then
        Assert.Single(run.SupersededDecisions);
    }

    [Fact]
    public void An_acceptance_that_still_stands_is_not_history_and_a_mending_with_nothing_accepted_before_it_leaves_none()
    {
        // Accepted, and nothing sent back: it is what the result was accepted with, and no history.
        var (s, run, reviews) = AtCandidate(EngineeringScheduler.Findings, EngineeringScheduler.Clean);
        Ok(s.Apply(run, new AcceptException(reviews[0].Id, "Known, and harmless here.", DecisionBinding.Of(run, reviews[0])), T0.AddMinutes(5)));
        Assert.Equal(RunStatus.AcceptedWithException, EngineeringScheduler.Status(run));
        var record = EngineeringRecord.Build(run, _ => null, T0.AddMinutes(6));
        Assert.Equal("Known, and harmless here.", Assert.Single(record["accepted"]!.AsArray())!["reason"]!.GetValue<string>());
        Assert.Empty(record["acceptedEarlier"]!.AsArray());
        Assert.DoesNotContain("no longer stands", EngineeringRecord.Text(record));

        // Mended with nothing accepted before: nothing to keep.
        var (s2, other, found) = AtCandidate(EngineeringScheduler.Findings, EngineeringScheduler.Findings);
        Ok(s2.Apply(other, new RequestFix(null, DecisionBinding.Of(other, found[1])), T0.AddMinutes(9)));
        Assert.Empty(other.SupersededDecisions);
    }
}
