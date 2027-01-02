using System.Text.Json;
using System.Text.Json.Nodes;
using Regex = System.Text.RegularExpressions.Regex;
using LlamaTree.Panels;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// What the person decides about a run is taken only for what they were shown: a reason written for one failure is
/// never applied to the next failure of the same task, and a decision that doesn't say what it was made on is refused.
/// And what a result is said to be is one decision, the same in the run's state, the window's page, the lead's tools
/// and the exported record, on the result as it is and against a branch that moved: none of them calls a review clean
/// that wasn't made. No test here waits for time to pass.
/// </summary>
public class EngineeringApprovalTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private static EngineeringScheduler Scheduler()
    {
        var (n, h) = (0, 0);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static EngineeringTask Kind(EngineeringRun run, string kind) => run.Tasks.Last(t => t.Kind == kind);
    private static EngineeringAttempt Now(EngineeringRun run, EngineeringTask task) => run.Attempt(task.CurrentAttemptId)!;

    private static int request;
    private static string Id() => "r" + Interlocked.Increment(ref request);

    private static EngineeringRole Writer => new() { Id = "writer", Title = "Writer", Command = "codex", Writes = true };
    private static EngineeringRole Reviewer => new() { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true };

    /// <summary>
    /// A run of one piece, taken as far as its candidate: the checks are running on it, and the review (when someone
    /// reviews) is given out. Nothing is mended unless the person asks.
    /// </summary>
    private static (EngineeringScheduler S, EngineeringRun Run) AtCandidate(bool reviewed, string candidate = "candidateA")
    {
        var s = Scheduler();
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Limits = new EngineeringLimits { FixRounds = 0 },
            Checks = [new CheckProfile { Id = "checks", Name = "Checks", Steps = [new CheckStep { Id = "c1", Executable = "dotnet", Arguments = ["test"], Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/*.trx" }] }],
            Roles = reviewed ? [Writer, Reviewer] : [Writer],
            Preflight = new EngineeringPreflight { Id = "pre1", Checks = [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed }] },
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }), T0));
        HandIn(s, run, run.Tasks.Single(t => t.Key == "a"), "piece");
        Ok(s.Apply(run, new Capture(Now(run, Kind(run, TaskKind.Integration)).AttemptId, candidate), T0));
        Assert.Equal((AttemptStatus.Running, candidate), (Now(run, Kind(run, TaskKind.Verification)).Status, Now(run, Kind(run, TaskKind.Verification)).InputCommits.Single()));
        return (s, run);
    }

    /// <summary>The worker with <paramref name="t"/> hands it in, and the app records <paramref name="commit"/> as what it made.</summary>
    private static void HandIn(EngineeringScheduler s, EngineeringRun run, EngineeringTask t, string commit)
    {
        var a = Now(run, t);
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0));
        Ok(WriterHandIn.Record(s, run, a.AttemptId, commit, T0));
    }

    /// <summary>The go at the checks that is under way ends as <paramref name="outcome"/>, leaving the result <paramref name="id"/>.</summary>
    private static EngineeringEvidence Checks(EngineeringScheduler s, EngineeringRun run, string outcome, string id)
    {
        var go = Now(run, Kind(run, TaskKind.Verification));
        var e = new EngineeringEvidence
        {
            EvidenceId = id, RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1, CandidateCommit = go.InputCommits[0], TreeId = EngineeringBehaviour.TreeOf(run, go.InputCommits[0]) ?? "tree-" + go.InputCommits[0], PlanRevision = run.PlanRevision,
            Outcome = outcome, Note = outcome == CheckOutcome.Passed ? null : "1 test failed (" + id + ").", BaselineId = "pre1", At = T0,
            Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = outcome == CheckOutcome.Passed ? 0 : 1, Executed = 3, Passed = outcome == CheckOutcome.Passed ? 3 : 2, Failed = outcome == CheckOutcome.Passed ? 0 : 1,
                Counted = Counting.Report, NamesRef = "names-" + id, Outcome = outcome == CheckOutcome.Passed ? StepOutcome.Passed : StepOutcome.Failed, Origin = outcome == CheckOutcome.Passed ? SeenStrictly.Origin() : null }],
        };
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [e]), T0));
        return e;
    }

    /// <summary>The review that is under way is handed in with <paramref name="verdict"/>, and its folder seen to be as it was given.</summary>
    private static void Review(EngineeringScheduler s, EngineeringRun run, string verdict)
    {
        var (review, r) = (Kind(run, TaskKind.Review), Now(run, Kind(run, TaskKind.Review)));
        SeenStrictly.Held(r);
        Ok(s.Apply(run, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all (" + verdict + ").", verdict), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null, Unchanged: true), T0));
    }

    private static JsonElement Json(JsonNode node) => JsonDocument.Parse(node.ToJsonString()).RootElement;

    /// <summary>What the window is shown <paramref name="task"/> as, and so sends back with a decision about it: read from the page, as the window has it.</summary>
    private static JsonNode Shown(EngineeringRun run, EngineeringTask task) =>
        EngineeringBoard.Page(run)["tasks"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == task.Id)!["seen"]!.DeepClone();

    /// <summary>The same, as the run takes it.</summary>
    private static DecisionBinding Seen(EngineeringRun run, EngineeringTask task) => DecisionBinding.Read(Json(new JsonObject { ["seen"] = Shown(run, task) }))!;

    /// <summary>The window's message for a decision: what <c>engineering.decide</c> is sent.</summary>
    private static JsonElement Decide(string action, EngineeringTask task, JsonNode? seen, string? text = null)
    {
        var msg = new JsonObject { ["run"] = "run1", ["action"] = action, ["task"] = task.Id };
        if (text != null) msg["text"] = text;
        if (seen != null) msg["seen"] = seen.DeepClone();
        return Json(msg);
    }

    // ---------------------------------------------------------------- a decision is for what was shown

    [Fact]
    public void A_reason_written_for_one_failure_isnt_taken_for_the_next_failure_of_the_same_task()
    {
        var (s, run) = AtCandidate(reviewed: false);
        var checks = Kind(run, TaskKind.Verification);
        var failedA = Checks(s, run, CheckOutcome.Failed, "eA");
        // The person opens "Accept as it is" for the failure on A, and writes a reason for it.
        var shownA = Seen(run, checks);
        Assert.Equal(("run1", checks.Id, "candidateA", "eA"), (shownA.RunId, shownA.TaskId, shownA.Candidate, shownA.Evidence));

        // Meanwhile it is mended: the same task then holds the checks of another commit, which fail too.
        Ok(s.Apply(run, new RequestFix(null, shownA), T0));
        HandIn(s, run, Kind(run, TaskKind.Fix), "candidateB");
        Checks(s, run, CheckOutcome.Failed, "eB");
        Assert.Same(checks, Kind(run, TaskKind.Verification));
        Assert.Equal((WorkStatus.Failed, "candidateB"), (checks.Status, Now(run, checks).InputCommits.Single()));

        // The reason written for A is sent now. It is not a reason for B: nothing is accepted.
        var copy = run.Copy();
        var refused = s.Apply(copy, new AcceptException(checks.Id, "Only the old date test, known.", shownA), T0);
        Assert.Equal((false, EngineeringScheduler.StaleDecision), (refused.Ok, refused.Code));
        Assert.Contains("candidateA", refused.Message);
        var still = copy.TaskOf(checks.Id)!;
        Assert.Equal((WorkStatus.Failed, null, null), (still.Status, still.Exception, still.ExceptionFor));
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(copy));
        Assert.True(EngineeringBoard.CanAccept(copy, still));
        // It is told what the task is now, to be read and decided on again.
        Assert.Equal(DecisionBinding.Of(run, checks), refused.Current);
        Assert.Equal(("candidateB", "eB"), (refused.Current!.Candidate, refused.Current.Evidence));
        // What was found on A is still kept, as what it was.
        Assert.Same(failedA, run.Evidence.Single(e => e.EvidenceId == "eA"));
        Assert.Equal((CheckOutcome.Failed, "candidateA"), (failedA.Outcome, failedA.CandidateCommit));

        // Decided again on B as it is shown, it is taken, and the run keeps what exactly was accepted.
        var shownB = Seen(run, checks);
        Ok(s.Apply(run, new AcceptException(checks.Id, "The same date test fails on B; tracked.", shownB), T0));
        Assert.Equal((WorkStatus.Accepted, "The same date test fails on B; tracked.", shownB), (checks.Status, checks.Exception, checks.ExceptionFor));
        Assert.Equal(T0, checks.ExceptionAt);
        var accepted = Assert.Single(ResultDecision.Of(run).Exceptions);
        Assert.Equal(("candidateB", "eB", Now(run, checks).AttemptId), (accepted.For!.Candidate, accepted.For.Evidence, accepted.For.AttemptId));
        Assert.Equal(2, run.Evidence.Count);
    }

    [Fact]
    public void The_same_commit_checked_again_is_another_failure_to_decide_on()
    {
        var (s, run) = AtCandidate(reviewed: false);
        var checks = Kind(run, TaskKind.Verification);
        Checks(s, run, CheckOutcome.Failed, "e1");
        var first = Seen(run, checks);

        // The checks are run again on the very same commit, and fail again: another go, another result.
        Ok(s.Apply(run, new Retry(checks.Id, first), T0));
        Checks(s, run, CheckOutcome.Failed, "e2");
        var second = Seen(run, checks);
        Assert.Equal((first.Candidate, first.TaskId), (second.Candidate, second.TaskId));
        Assert.NotEqual((first.AttemptId, first.Evidence), (second.AttemptId, second.Evidence));

        // What was decided on the first go is for the first go: not accepted, not run again, not sent to be mended.
        foreach (EngineeringCommand late in new EngineeringCommand[] { new AcceptException(checks.Id, "Flaky.", first), new Retry(checks.Id, first), new RequestFix("Mend it.", first) })
        {
            var copy = run.Copy();
            var refused = s.Apply(copy, late, T0);
            Assert.Equal((false, EngineeringScheduler.StaleDecision, second), (refused.Ok, refused.Code, refused.Current));
            var still = copy.TaskOf(checks.Id)!;
            Assert.Equal((WorkStatus.Failed, null, Now(run, checks).AttemptId), (still.Status, still.Exception, still.CurrentAttemptId));
            Assert.DoesNotContain(copy.Tasks, t => t.Kind == TaskKind.Fix);
        }
        Assert.Equal(["e1", "e2"], run.Evidence.Select(e => e.EvidenceId));

        // Each of them is taken for the go that is shown now.
        Assert.True(s.Apply(run.Copy(), new Retry(checks.Id, second), T0).Ok);
        Assert.True(s.Apply(run.Copy(), new RequestFix("Mend it.", second), T0).Ok);
        Ok(s.Apply(run, new AcceptException(checks.Id, "Flaky.", second), T0));
        Assert.Equal("e2", checks.ExceptionFor!.Evidence);
    }

    [Fact]
    public void A_finding_is_waived_only_as_the_review_that_was_shown()
    {
        var (s, run) = AtCandidate(reviewed: true);
        var review = Kind(run, TaskKind.Review);
        Checks(s, run, CheckOutcome.Passed, "eA");
        Review(s, run, EngineeringScheduler.Findings);
        var shownA = Seen(run, review);
        Assert.Equal((Now(run, review).AttemptId, "candidateA", null), (shownA.ReviewAttempt, shownA.Candidate, shownA.Evidence));

        // It is mended; the next candidate is reviewed afresh, and something is found in that one too.
        Ok(s.Apply(run, new RequestFix(null, shownA), T0));
        HandIn(s, run, Kind(run, TaskKind.Fix), "candidateB");
        Checks(s, run, CheckOutcome.Passed, "eB");
        Review(s, run, EngineeringScheduler.Findings);

        var copy = run.Copy();
        var refused = s.Apply(copy, new AcceptException(review.Id, "A naming matter in A.", shownA), T0);
        Assert.Equal((false, EngineeringScheduler.StaleDecision), (refused.Ok, refused.Code));
        Assert.Null(copy.TaskOf(review.Id)!.Exception);
        Assert.Equal((RunStatus.NeedsDecision, ReviewFact.Findings), (EngineeringScheduler.Status(copy), ResultDecision.Of(copy).Reviews));

        var shownB = Seen(run, review);
        Ok(s.Apply(run, new AcceptException(review.Id, "A naming matter in B, for later.", shownB), T0));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.Accepted, ReviewFact.Waived), (d.Label, d.Reviews));
        Assert.Equal((Now(run, review).AttemptId, "candidateB"), (Assert.Single(d.Exceptions).For!.ReviewAttempt, d.Exceptions[0].For!.Candidate));
    }

    [Fact]
    public void A_decision_that_doesnt_say_what_it_was_made_on_is_refused_and_told_what_is_there_now()
    {
        var (s, run) = AtCandidate(reviewed: false);
        var checks = Kind(run, TaskKind.Verification);
        Checks(s, run, CheckOutcome.Failed, "e1");

        foreach (EngineeringCommand blind in new EngineeringCommand[] { new AcceptException(checks.Id, "Fine."), new Retry(checks.Id), new RequestFix("Mend it.") })
        {
            var copy = run.Copy();
            var refused = s.Apply(copy, blind, T0);
            Assert.Equal((false, EngineeringScheduler.UnboundDecision, DecisionBinding.Of(run, checks)), (refused.Ok, refused.Code, refused.Current));
            Assert.Equal((WorkStatus.Failed, null), (copy.TaskOf(checks.Id)!.Status, copy.TaskOf(checks.Id)!.Exception));
            Assert.DoesNotContain(copy.Tasks, t => t.Kind == TaskKind.Fix);
        }
        // One made for another run's task of the same id, or for a task that isn't there, is no better.
        Assert.Equal(EngineeringScheduler.StaleDecision, s.Apply(run.Copy(), new AcceptException(checks.Id, "Fine.", DecisionBinding.Of(run, checks) with { RunId = "another" }), T0).Code);
        Assert.Equal(EngineeringScheduler.StaleDecision, s.Apply(run.Copy(), new RequestFix(null, DecisionBinding.Of(run, checks) with { TaskId = "gone" }), T0).Code);

        // An interrupted task is given out again only as it was shown, too.
        var (s2, run2) = AtCandidate(reviewed: false);
        var go = Now(run2, Kind(run2, TaskKind.Verification));
        Ok(s2.Apply(run2, new Interrupt(go.AttemptId, "LlamaTree closed."), T0));
        var held = Kind(run2, TaskKind.Verification);
        Assert.Equal(EngineeringScheduler.UnboundDecision, s2.Apply(run2.Copy(), new Release(held.Id), T0).Code);
        Assert.Equal(EngineeringScheduler.StaleDecision, s2.Apply(run2.Copy(), new Release(held.Id, DecisionBinding.Of(run2, held) with { TaskVersion = held.TaskVersion - 1 }), T0).Code);
        Ok(s2.Apply(run2, new Release(held.Id, Seen(run2, held)), T0));
        Assert.NotEqual(go.AttemptId, held.CurrentAttemptId);

        // With what was shown, each is taken.
        Ok(s.Apply(run, new AcceptException(checks.Id, "Fine.", Seen(run, checks)), T0));
    }

    // ---------------------------------------------------------------- from the window's message to the run

    [Fact]
    public async Task The_windows_message_carries_what_was_shown_to_the_run_which_compares_it_in_its_turn()
    {
        // AppHost itself needs a window; this is its own reading of the message (AppHost.EngineeringDecision), and the
        // run's coordinator taking what that makes, as EngineeringRequestAsync sends it.
        var (s, built) = AtCandidate(reviewed: false);
        Checks(s, built, CheckOutcome.Failed, "eA");
        await using var coordinator = new EngineeringCoordinator(built, s, save: _ => Task.CompletedTask);
        EngineeringRun Run() => coordinator.Run;
        EngineeringTask Task_() => Kind(Run(), TaskKind.Verification);
        var before = Run();

        // The page gives the window what each task is shown as, and the message brings it back whole.
        var shownA = Shown(Run(), Task_());
        var accept = AppHost.EngineeringDecision(Decide("accept", Task_(), shownA, "  Known date test.  "));
        Assert.Equal(new AcceptException(Task_().Id, "Known date test.", DecisionBinding.Of(Run(), Task_())), accept);
        Assert.Equal(new Retry(Task_().Id, DecisionBinding.Of(Run(), Task_())), AppHost.EngineeringDecision(Decide("retry", Task_(), shownA)));
        Assert.Equal(new Release(Task_().Id, DecisionBinding.Of(Run(), Task_())), AppHost.EngineeringDecision(Decide("release", Task_(), shownA)));
        Assert.Equal(new RequestFix("Keep the names.", DecisionBinding.Of(Run(), Task_())), AppHost.EngineeringDecision(Decide("fix", Task_(), shownA, "Keep the names.")));

        // A window from before this was asked for sends no "seen": its command is made, and the run refuses it. Nothing changes.
        var blind = await coordinator.SendAsync(AppHost.EngineeringDecision(Decide("accept", Task_(), null, "Known date test.")));
        Assert.Equal((false, EngineeringScheduler.UnboundDecision), (blind.Ok, blind.Code));
        Assert.True(AppHost.StaleDecision(blind));
        Assert.Same(before, Run());
        // One that names a task and was shown another is neither.
        var other = shownA.DeepClone();
        other["task"] = "another";
        Assert.Contains("shown for another", Assert.Throws<ArgumentException>(() => AppHost.EngineeringDecision(Decide("accept", Task_(), other, "x"))).Message);

        // The checks are run again and fail again while the form for A is open: A's message is refused, in its turn.
        Assert.True((await coordinator.SendAsync(AppHost.EngineeringDecision(Decide("retry", Task_(), shownA)))).Ok);
        var go = Now(Run(), Task_());
        Assert.True((await coordinator.SendAsync(new RecordChecks(go.AttemptId, [new EngineeringEvidence { EvidenceId = "eA2", RunId = Run().RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "candidateA", PlanRevision = 1, Outcome = CheckOutcome.Failed, Note = "1 test failed.", At = T0 }]))).Ok);
        var held = Run();
        var late = await coordinator.SendAsync(accept);
        Assert.Equal((false, EngineeringScheduler.StaleDecision), (late.Ok, late.Code));
        Assert.True(AppHost.StaleDecision(late));
        Assert.Same(held, Run());
        Assert.Equal("eA2", late.Current!.Evidence);
        Assert.False(AppHost.StaleDecision(new EngineeringResult()));
        Assert.False(AppHost.StaleDecision(EngineeringResult.Refused("empty", "Say why.")));

        // Sent for what the page shows now, it is accepted, with what it was accepted for.
        var taken = await coordinator.SendAsync(AppHost.EngineeringDecision(Decide("accept", Task_(), Shown(Run(), Task_()), "Known date test, again.")));
        Assert.True(taken.Ok, taken.Message);
        Assert.Equal(("Known date test, again.", "eA2", RunStatus.AcceptedWithException), (Task_().Exception, Task_().ExceptionFor!.Evidence, EngineeringScheduler.Status(Run())));
        // And the page says what was accepted, not only why.
        var shown = EngineeringBoard.Page(Run())["decision"]!["exceptions"]![0]!;
        Assert.Equal(("eA2", "candidateA"), (shown["for"]!["evidence"]!.GetValue<string>(), shown["for"]!["candidate"]!.GetValue<string>()));
    }

    [Fact]
    public void What_is_shown_as_keeps_a_draft_apart_from_the_next_failures()
    {
        var (s, run) = AtCandidate(reviewed: false);
        var checks = Kind(run, TaskKind.Verification);
        Checks(s, run, CheckOutcome.Failed, "e1");
        var first = Shown(run, checks);
        // The same page read twice names it the same way: a redraw keeps the draft.
        Assert.Equal(first["key"]!.GetValue<string>(), Shown(run, checks)["key"]!.GetValue<string>());

        Ok(s.Apply(run, new Retry(checks.Id, Seen(run, checks)), T0));
        Checks(s, run, CheckOutcome.Failed, "e2");
        // The same task, the same commit, failed again: the window keeps what is typed under another name.
        Assert.NotEqual(first["key"]!.GetValue<string>(), Shown(run, checks)["key"]!.GetValue<string>());
        Assert.Equal(DecisionBinding.Of(run, checks).Key, Shown(run, checks)["key"]!.GetValue<string>());
    }

    // ---------------------------------------------------------------- one decision, everywhere

    private static (string, string)[] Project =>
    [
        ("tests/A.t", "ok\n"), ("tests/B.t", "ok\n"), ("lib.py", "x = 1\n"), .. EngineeringVerificationTests.Fixture.Suite,
        .. EngineeringVerificationTests.Fixture.Reads,
    ];

    /// <summary>Words that would say a review was made and found nothing, wherever they stand.</summary>
    private static readonly Regex SaysClean = new(@"(?i)""clean""|\breviews? (?:is|are|was|were) clean\b|\bclean reviews?\b|\breviewed clean\b|\bthey were clean\b|: clean\b");

    public static TheoryData<string, bool> Cross => new()
    {
        { "none", false }, { "none", true }, { "clean", false }, { "clean", true }, { "strict", false }, { "strict", true }, { "waived", false }, { "waived", true }, { "failed", false }, { "failed", true },
    };

    /// <summary>
    /// A result that had no reviewer, a clean review, a finding the person waived, or a failed check the person
    /// accepted, taken onto a branch that hasn't moved or one that has: real Git and real checks, the agents played.
    /// The checks are a script, so nothing watched which code its tests loaded: a clean review of it ("clean") is
    /// checks passed and reviewed, and not verified. "strict" is the same run with its tests' step kept as a step
    /// is whose test process was seen to load the candidate's build (set by hand here; EngineeringStrictOriginTests
    /// reaches it by a real load), and only that one is verified.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cross))]
    public async Task What_a_result_is_said_to_be_is_the_same_everywhere_and_no_review_is_called_clean_that_wasnt_made(string kind, bool moved)
    {
        using var f = new EngineeringVerificationTests.Fixture();
        f.Start(Project);
        var step = EngineeringVerificationTests.Fixture.Step("reads");
        (step.CountPattern, step.NamePattern) = (null, @"^ran (\S+)");
        var profile = EngineeringVerificationTests.Fixture.Profile(step);
        var candidate = f.Branch("work", ("tests/C.t", kind == "failed" ? "fail\n" : "ok\n"), ("lib.py", "x = 2\n"));
        var reviewed = kind is "clean" or "strict" or "waived";
        var (s, run) = (Scheduler(), f.Run);
        (run.LeadSessionId, run.Goal, run.PlanRevision, run.Checks, run.Limits, run.Roles) = ("lead", "Add C.", 0, [profile], new EngineeringLimits { FixRounds = 0 }, reviewed ? [Writer, Reviewer] : [Writer]);

        // The run as it would have gone: one piece, combined, checked by the real checks, reviewed by whoever reviews.
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Add C", AllowedRoleIds = ["writer"], Acceptance = ["C runs"] }] }), T0));
        var verifier = new Verifier(f.Runner);
        var before = await verifier.BaselineAsync(run, profile, [], null, default);
        Ok(s.Apply(run, new RecordPreflight(new EngineeringPreflight { Id = "pre1", PlanRevision = 1, At = T0, Checks = [before] }), T0));
        HandIn(s, run, run.Tasks.Single(t => t.Key == "a"), candidate);
        Ok(s.Apply(run, new Capture(Now(run, Kind(run, TaskKind.Integration)).AttemptId, candidate, OutputTree: f.Repo.Git("rev-parse", candidate + "^{tree}").Trim()), T0));
        var checks = Kind(run, TaskKind.Verification);
        EngineeringEvidence e;
        // As the run asks for them: whoever asks for the checks says what the go is for, and the result carries it.
        using (CheckRunner.Begin(CheckPurpose.Candidate)) e = await verifier.CandidateAsync(run, profile, candidate, before, null, [], default);
        e.BaselineId = "pre1";
        if (kind == "strict") foreach (var ran in e.Steps!.Where(x => x.Tests)) ran.Origin = SeenStrictly.Origin(ran.Step);
        Ok(s.Apply(run, new RecordChecks(Now(run, checks).AttemptId, [e]), T0));
        Assert.True(e.Outcome == (kind == "failed" ? CheckOutcome.Failed : CheckOutcome.Passed), e.Note);
        if (reviewed) Review(s, run, kind is "clean" or "strict" ? EngineeringScheduler.Clean : EngineeringScheduler.Findings);
        if (kind == "waived") Ok(s.Apply(run, new AcceptException(Kind(run, TaskKind.Review).Id, "A naming matter, for later.", Seen(run, Kind(run, TaskKind.Review))), T0));
        if (kind == "failed") Ok(s.Apply(run, new AcceptException(checks.Id, "C is known to fail; tracked.", Seen(run, checks)), T0));
        Assert.True(RunStatus.Over(EngineeringScheduler.Status(run)));

        // Taken onto the person's branch, as it is or moved on since.
        if (moved) f.Repo.Commit(("tests/D.t", "ok\n"));
        Ok(s.Apply(run, new OfferLanding("l1", candidate, "main", f.Head()), T0));
        EngineeringLanding landing;
        List<EngineeringEvidence> evidence;
        // As the run asks for them: the branch as it stands first, then what would land.
        using (CheckRunner.Begin(CheckPurpose.Landing, CheckPurpose.Target)) (landing, evidence) = await EngineeringLandings.PrepareAsync(run, candidate, f.Repo.Root, f.Runner, "l1", T0);
        Ok(s.Apply(run, new RecordLanding(landing, evidence), T0));
        Assert.Equal((EngineeringLanding.Done, run.PlanRevision), (Assert.Single(run.Landings).State, run.Landings[0].PlanRevision));

        var (label, reviews, checked_, place) = kind switch
        {
            "none" => (ResultLabel.ChecksPassed, ReviewFact.NotRequested, CheckFact.Passed, "checks passed, no review requested"),
            "clean" => (ResultLabel.ChecksPassed, ReviewFact.Clean, CheckFact.Passed, "checks passed, not verified"),
            "strict" => (ResultLabel.Verified, ReviewFact.Clean, CheckFact.Passed, "verified"),
            "waived" => (ResultLabel.Accepted, ReviewFact.Waived, CheckFact.Passed, "accepted as it is"),
            _ => (ResultLabel.Accepted, ReviewFact.NotRequested, CheckFact.Failed, "accepted as it is"),
        };

        // The run's state: one decision.
        var d = ResultDecision.Of(run);
        Assert.Equal((label, reviews, checked_, candidate), (d.Label, d.Reviews, d.Checks, d.Commit));
        var decided = d.ToJson().ToJsonString();

        // The window's page, the lead's tools and the record carry that very decision, and name the run by it.
        var page = EngineeringBoard.Page(run);
        var view = EngineeringTools.View(run, "lead");
        var record = EngineeringRecord.Build(run, _ => null, T0);
        var text = EngineeringRecord.Text(record);
        var panel = EngineeringBoard.Panel(run);
        Assert.Equal(decided, page["decision"]!.ToJsonString());
        Assert.Equal(decided, view["decision"]!.ToJsonString());
        Assert.Equal(decided, record["decision"]!.ToJsonString());
        Assert.Equal((place, place), (page["place"]!.GetValue<string>(), EngineeringBoard.Place(run)));
        Assert.Equal(label == ResultLabel.Verified, record["verified"]!.GetValue<bool>());
        Assert.StartsWith(d.Text, view["next"]!.GetValue<string>());
        Assert.Contains("**Came to:** " + d.Text, text);
        Assert.Contains(d.Text + ".", panel["items"]![0]!["details"]!.GetValue<string>());
        Assert.Equal(label == ResultLabel.Verified ? "Verified" : label == ResultLabel.ChecksPassed ? "Checks passed" : "Accepted as it is", panel["badge"]!["text"]!.GetValue<string>());

        // "Verified" is said of a verified result and of no other, and a clean review only where one was made.
        var surfaces = new[] { page.ToJsonString(), view.ToJsonString(), record.ToJsonString(), text, panel.ToJsonString(), landing.Note };
        // What is written for someone to read (the run's own state, "verified" when it is over with nothing accepted, is not that).
        var words = new[] { text, panel.ToJsonString(), view["next"]!.GetValue<string>(), landing.Note, place, page["decision"]!["text"]!.GetValue<string>(), string.Join(" ", d.Notes) };
        if (kind is "clean" or "strict")
        {
            Assert.All(new[] { page, view, record }, n => Assert.Equal(ReviewFact.Clean, n["decision"]!["reviews"]!.GetValue<string>()));
            Assert.Contains("clean", view["next"]!.GetValue<string>());
            Assert.Contains("Reviewer (claude): clean", text);
        }
        if (kind == "strict")
        {
            Assert.Contains("Verified", text);
            Assert.Contains("Verified.", panel["items"]![0]!["details"]!.GetValue<string>());
        }
        else if (kind == "clean")
        {
            // Reviewed clean, and still not called verified anywhere, with why in each place: the grade its tests' step has, and what that means.
            Assert.All(words, t => Assert.DoesNotMatch(@"\bVerified\b|(?<!not |[Nn]ot |short of )\bverified\b", t));
            Assert.Equal(OriginGrade.Noticed, d.Origin);
            Assert.All(new[] { page.ToJsonString(), view.ToJsonString(), record.ToJsonString(), text, panel.ToJsonString() }, t => Assert.Contains("which shows that they read the copy, and not which application code they loaded", t));
        }
        else
        {
            Assert.All(surfaces, t => Assert.DoesNotMatch(SaysClean, t));
            Assert.All(words, t => Assert.DoesNotMatch(@"\bVerified\b|(?<!not |[Nn]ot |short of )\bverified\b", t));
            Assert.Equal(kind == "waived" ? ReviewFact.Waived : ReviewFact.NotRequested, page["decision"]!["reviews"]!.GetValue<string>());
        }
        if (kind == "none") Assert.Contains("No review requested", text);
        if (kind is "waived" or "failed")
        {
            // The person's reason stands as given, with what it was given for, and the label isn't raised by it.
            var reason = kind == "waived" ? "A naming matter, for later." : "C is known to fail; tracked.";
            Assert.All(new[] { page, view, record }, n => Assert.Equal((reason, candidate), (n["decision"]!["exceptions"]![0]!["reason"]!.GetValue<string>(), n["decision"]!["exceptions"]![0]!["for"]!["candidate"]!.GetValue<string>())));
            Assert.Contains(reason, text);
            Assert.Contains(reason, panel.ToJsonString());
        }

        // What would land. Unmoved: the result itself, said to be exactly what the run showed it to be and no more.
        var shown = page["take"]!["landing"]!;
        var told = view["landing"]!;
        var kept = record["landings"]![0]!;
        if (!moved)
        {
            Assert.Equal((LandingOutcome.AsItIs, candidate, true), (landing.Outcome, landing.Commit, landing.Takeable));
            Assert.Equal((reviews, checked_, label), (landing.Reviews, landing.Checks, landing.Label));
            Assert.Equal(kind is "clean" or "strict" or "waived", landing.Reviewed);
            if (!reviewed) Assert.DoesNotContain("reviews were of", landing.Note);
        }
        else
        {
            // Moved: a commit of its own, with checks of its own, that nobody has reviewed, whatever the result's reviews came to.
            Assert.Equal(kind == "failed" ? LandingOutcome.NotPassed : LandingOutcome.Passed, landing.Outcome);
            Assert.NotEqual(candidate, landing.Commit);
            Assert.Equal((reviewed ? ReviewFact.Pending : ReviewFact.NotRequested, kind == "failed" ? CheckFact.Failed : CheckFact.Passed, false, null), (landing.Reviews, landing.Checks, landing.Reviewed, landing.Label));
            Assert.Equal(kind != "failed", landing.Takeable);
            // The manual way of taking it stays, with what to look at afterwards.
            if (landing.Takeable)
            {
                Assert.Equal("git merge --ff-only " + landing.Commit, shown["command"]!.GetValue<string>());
                Assert.Contains("git rev-parse HEAD", shown["confirm"]!.GetValue<string>());
                Assert.Equal(landing.Tree, shown["tree"]!.GetValue<string>());
            }
            // The run's own result is what it was.
            Assert.Equal(decided, ResultDecision.Of(run).ToJson().ToJsonString());
        }
        Assert.All(new[] { shown, told, kept }, n => Assert.Equal((landing.Reviews, landing.Checks), (n["reviews"]!.GetValue<string>(), n["checks"]!.GetValue<string>())));
        Assert.Equal((landing.Outcome, landing.Outcome), (told["outcome"]!.GetValue<string>(), kept["outcome"]!.GetValue<string>()));
        Assert.Equal(shown["reviewsText"]!.GetValue<string>(), kept["reviewScope"]!.GetValue<string>());
        // It is the go that counts, the same on each: its command is there exactly where something is offered.
        Assert.All(new[] { shown, told, kept }, n => Assert.Equal(("l1", EngineeringLanding.Done, landing.Takeable), (n["id"]!.GetValue<string>(), n["state"]!.GetValue<string>(), n["current"]!.GetValue<bool>())));
        Assert.Equal(landing.Takeable ? "git merge --ff-only " + landing.Commit : null, kept["take"]?.GetValue<string>());
        // What there is to take is what this go came to: its command and no other where it offers something (the result's
        // own is not shown beside it once the branch has moved), with what must be true afterwards; and none, with why, where it doesn't.
        if (landing.Takeable)
        {
            Assert.Null(page["take"]!["withheld"]);
            Assert.Equal("git merge --ff-only " + landing.Commit, page["take"]!["command"]!.GetValue<string>());
            Assert.Contains("git rev-parse HEAD", page["take"]!["confirm"]!.GetValue<string>());
            Assert.Equal(moved, page.ToJsonString().Contains("git merge --ff-only " + landing.Commit) && !page.ToJsonString().Contains("git merge --ff-only " + candidate));
        }
        else
        {
            Assert.Null(page["take"]!["command"]);
            Assert.Contains("doesn't pass the run's checks", page["take"]!["withheld"]!.GetValue<string>());
            Assert.DoesNotContain("git merge --ff-only", page.ToJsonString());
        }
    }

    // ---------------------------------------------------------------- handed in is not recorded

    [Fact]
    public void Work_handed_in_and_not_yet_confirmed_is_shown_as_not_yet_recorded()
    {
        var s = Scheduler();
        var run = new EngineeringRun { RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Roles = [Writer, Reviewer], Checks = [new CheckProfile { Id = "checks", Name = "Checks" }] };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }), T0));
        var (t, a) = (run.Tasks[0], Now(run, run.Tasks[0]));
        (string Status, string? HandIn, string Badge) Shows() =>
            (EngineeringBoard.Page(run)["tasks"]![0]!["status"]!.GetValue<string>(), EngineeringBoard.Page(run)["tasks"]![0]!["handIn"]?.GetValue<string>(), EngineeringBoard.Panel(run)["items"]![1]!["badges"]![0]!["text"]!.GetValue<string>());

        Ok(s.Apply(run, new Acknowledge(a.AttemptId), T0));
        Assert.Equal((WorkStatus.Running, null, "Working"), Shows());
        // Handed in: its folder is still to be frozen, and nothing is its result.
        Ok(s.Apply(run, new SubmitResult("s1", a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0));
        Assert.Equal((WorkStatus.Submitted, "capturePending", "Handed in, not yet recorded"), Shows());
        // Frozen, and waiting for its worker to confirm it: still not recorded.
        Ok(s.Apply(run, new Freeze(a.AttemptId, "commit-1", "tree-1"), T0));
        Assert.Equal((WorkStatus.Submitted, "frozen", "Handed in, not yet recorded"), Shows());
        Assert.Contains("not recorded yet", EngineeringTools.View(run, "lead")["tasks"]![0]!["handIn"]!.GetValue<string>());
        // Confirmed: recorded, and said to be done.
        Ok(s.Apply(run, new ConfirmResult("c1", a.WorkerId, t.Id, a.AttemptId, a.HandoffId, EngineeringScheduler.CaptureToken(a)!), T0));
        Assert.Equal((WorkStatus.Accepted, null, "Done"), Shows());

        // A review is handed in in one step, with its verdict: nothing of it waits to be confirmed.
        Ok(s.Apply(run, new Capture(Now(run, Kind(run, TaskKind.Integration)).AttemptId, "candidate"), T0));
        var (review, r) = (Kind(run, TaskKind.Review), Now(run, Kind(run, TaskKind.Review)));
        SeenStrictly.Held(r);
        Ok(s.Apply(run, new SubmitResult("s2", r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it.", EngineeringScheduler.Clean), T0));
        var shown = EngineeringBoard.Page(run)["tasks"]!.AsArray().Single(x => x!["id"]!.GetValue<string>() == review.Id)!;
        Assert.Equal((WorkStatus.Submitted, null), (shown["status"]!.GetValue<string>(), shown["handIn"]?.GetValue<string>()));
        Assert.Contains(EngineeringBoard.Panel(run)["items"]!.AsArray(), i => i!["title"]!.GetValue<string>() == review.Title && i["badges"]![0]!["text"]!.GetValue<string>() == "Handed in");
    }

    // ---------------------------------------------------------------- what a check is shown with

    [Fact]
    public void A_check_is_listed_with_what_each_of_its_steps_came_to()
    {
        var (s, run) = AtCandidate(reviewed: false);
        var go = Now(run, Kind(run, TaskKind.Verification));
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [new EngineeringEvidence
        {
            EvidenceId = "e1", RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "candidateA", TreeId = "treeA", PlanRevision = 1, Outcome = CheckOutcome.Failed, Note = "dotnet test failed.", At = T0,
            Steps =
            [
                new StepEvidence { Step = 0, Command = "dotnet build", Ran = true, ExitCode = 0, Outcome = StepOutcome.Passed },
                new StepEvidence { Step = 1, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 2, Failed = 1, Counted = Counting.Count, Outcome = StepOutcome.Failed,
                    Conflict = "It ended with exit code 0, and its report lists 1 failed test.", Clipped = true, CountOnlyWhy = "There were too many tests to keep by name." },
            ],
        }]), T0));

        static void Steps(JsonNode evidence)
        {
            var steps = evidence["steps"]!.AsArray();
            Assert.Equal([("dotnet build", StepOutcome.Passed), ("dotnet test", StepOutcome.Failed)], steps.Select(x => (x!["command"]!.GetValue<string>(), x["outcome"]!.GetValue<string>())));
            Assert.Equal((0, "It ended with exit code 0, and its report lists 1 failed test.", true, "There were too many tests to keep by name."),
                (steps[1]!["exitCode"]!.GetValue<int>(), steps[1]!["conflict"]!.GetValue<string>(), steps[1]!["clipped"]!.GetValue<bool>(), steps[1]!["countOnlyWhy"]!.GetValue<string>()));
            Assert.Null(steps[0]!["conflict"]);
        }
        Steps(EngineeringBoard.Page(run)["evidence"]![0]!);
        Steps(EngineeringTools.View(run, "lead")["evidence"]![0]!);
        var record = EngineeringRecord.Build(run, _ => null, T0);
        Steps(record["goes"]![0]!);
        var said = new[] { EngineeringRecord.Text(record), EngineeringBoard.Panel(run)["items"]!.AsArray().Last()!["details"]!.GetValue<string>() };
        Assert.All(said, t => Assert.Contains("its report lists 1 failed test", t));
        Assert.All(said, t => Assert.Contains("too many tests to keep by name", t));
        Assert.All(said, t => Assert.Contains("shortened", t));
    }
}
