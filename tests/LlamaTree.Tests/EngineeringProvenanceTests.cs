using System.Text.Json;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// What the run keeps as the result of a go at its checks, or of a check against the branch, is only what was made
/// for that: by this run, for that purpose, for that go, of that commit's own files. A result made to look into a
/// failure, on a copy with a file broken, for another run or of other files is refused where it comes in, and
/// nothing is recorded; and a check against the branch that says the combination passed is kept as that only with a
/// pass of each of the run's sets of checks on the commit it offers. By the rules alone (no Git, no processes), each
/// refusal beside the same thing as it really comes in, which is kept.
/// </summary>
public class EngineeringProvenanceTests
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
    private static string Id() => "pv" + Interlocked.Increment(ref request);

    /// <summary>A run whose one piece was combined into the commit "candidate" (files "tree-candidate"), with its checks under way.</summary>
    /// <param name="two">Whether the run has a second set of checks ("More") beside the first.</param>
    private static (EngineeringScheduler S, EngineeringRun Run, EngineeringAttempt Checks) AtChecks(bool two = false)
    {
        var s = Scheduler();
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Goal = "Do a.", Limits = new EngineeringLimits { FixRounds = 0 },
            Checks = [new CheckProfile { Id = "checks", Name = "Checks", Steps = [new CheckStep { Id = "c1", Executable = "dotnet", Arguments = ["test"], Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/*.trx" }] }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
            Preflight = new EngineeringPreflight { Id = "pre1", Checks = [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed }] },
        };
        if (two)
        {
            run.Checks.Add(new CheckProfile { Id = "more", Name = "More", Steps = [new CheckStep { Id = "m1", Executable = "dotnet", Arguments = ["test", "more"], Tests = true, Report = TestReports.Trx, ReportPath = "More/*.trx" }] });
            run.Preflight.Checks.Add(new PreflightCheck { ProfileId = "more", ProfileVersion = 1, Outcome = CheckOutcome.Passed });
        }
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }), T0));
        var a = Now(run, run.Tasks.Single(t => t.Key == "a"));
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done"), T0));
        Ok(WriterHandIn.Record(s, run, a.AttemptId, "piece", T0));
        Ok(s.Apply(run, new Capture(Now(run, Kind(run, TaskKind.Integration)).AttemptId, "candidate", OutputTree: "tree-candidate"), T0));
        return (s, run, Now(run, Kind(run, TaskKind.Verification)));
    }

    /// <summary>A go at the run's checks as the runner makes it: by this run, for <paramref name="purpose"/>, of <paramref name="commit"/> and its files, passed with every test by name.</summary>
    private static EngineeringEvidence Made(EngineeringRun run, string purpose, string commit, string tree, string id = "e1", string profile = "checks") => new()
    {
        EvidenceId = id, RunId = run.RunId, Purpose = purpose, ProfileId = profile, ProfileVersion = 1, CandidateCommit = commit, TreeId = tree, PlanRevision = run.PlanRevision,
        Outcome = CheckOutcome.Passed, BaselineId = "pre1", At = T0,
        Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 3, Failed = 0, Counted = Counting.Report, NamesRef = "names-" + id, Outcome = StepOutcome.Passed, Origin = SeenStrictly.Origin() }],
    };

    // ---------------------------------------------------------------- the candidate's checks

    public static TheoryData<string, string> NotItsOwn => new()
    {
        // Made to see whether a failure is steady, or where it comes from: never evidence.
        { "diagnostic", "it was made for something else (diagnostic)" },
        // On a copy with a file broken on purpose.
        { "probe", "it was made for something else (probe)" },
        // Of the starting commit, of the branch as it was, of what would land.
        { "baseline", "it was made for something else (baseline)" },
        { "comparison", "it was made for something else (comparison)" },
        { "target", "it was made for something else (target)" },
        { "landing", "it was made for something else (landing)" },
        { "another run", "it was made for another run" },
        { "other files", "it is of other files than this commit's" },
        { "no files", "it says it passed and doesn't say on which files" },
        { "another go", "it is already kept as another go's" },
        // It doesn't say whose it is or what it was made for: the runner always does, so one that doesn't isn't known to be this go's.
        { "no run", "it doesn't say which run made it" },
        { "no purpose", "it doesn't say what it was made for, so it isn't known to be a result of the candidate's checks" },
        { "purpose not known", "it doesn't say what it was made for, so it isn't known to be a result of the candidate's checks" },
    };

    [Theory]
    [MemberData(nameof(NotItsOwn))]
    public void A_result_that_wasnt_made_for_this_go_at_this_runs_checks_isnt_recorded_as_the_candidates(string what, string why)
    {
        var (s, run, go) = AtChecks();
        var e = Made(run, CheckPurpose.Candidate, "candidate", "tree-candidate");
        switch (what)
        {
            case "another run": e.RunId = "run2"; break;
            case "other files": e.TreeId = "tree-of-something-else"; break;
            case "no files": e.TreeId = ""; break;
            case "another go": e.AttemptId = "a-go-before"; break;
            case "no run": e.RunId = null; break;
            case "no purpose": e.Purpose = null; break;
            case "purpose not known": e.Purpose = CheckPurpose.Unknown; break;
            default: e.Purpose = what; break;
        }

        var refused = s.Apply(run, new RecordChecks(go.AttemptId, [e]), T0);
        Assert.Equal(EngineeringScheduler.ForeignEvidence, refused.Code);
        Assert.Contains(why, refused.Message);
        Assert.Contains("(e1)", refused.Message);
        // Nothing of it was recorded: no result, the go still under way, and what it said of itself as it was.
        Assert.Empty(run.Evidence);
        Assert.Equal((WorkStatus.Running, AttemptStatus.Running), (Kind(run, TaskKind.Verification).Status, go.Status));
        if (what == "another go") Assert.Equal("a-go-before", e.AttemptId);
        // Among others that are the go's own, it refuses all of them.
        Assert.Equal(EngineeringScheduler.ForeignEvidence, s.Apply(run, new RecordChecks(go.AttemptId, [Made(run, CheckPurpose.Candidate, "candidate", "tree-candidate", "e0"), e]), T0).Code);
        Assert.Empty(run.Evidence);

        // The control: the same go's own result is kept, and the checks pass on it.
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [Made(run, CheckPurpose.Candidate, "candidate", "tree-candidate", "e2")]), T0));
        Assert.Equal((WorkStatus.Accepted, go.AttemptId, CheckPurpose.Candidate), (Kind(run, TaskKind.Verification).Status, Assert.Single(run.Evidence).AttemptId, run.Evidence[0].Purpose));
    }

    // Changed by the third review. This test held that a result with neither its run nor its purpose was recorded
    // when it came in, "as before these were noted". Nothing that comes in now is from before: the runner says both of
    // every go it makes. So what the test holds on to is where such results really are, in a run kept before these
    // were noted: read from its file they stand as they were kept. Coming in through the command, they are refused
    // (the theory above).
    [Fact]
    public void A_result_that_doesnt_say_what_it_was_made_for_or_by_which_run_stands_in_a_run_kept_before_these_were_noted_and_isnt_recorded_when_it_comes_in_now()
    {
        using var temp = new TempFolder();
        var (s, run, go) = AtChecks();
        var e = Made(run, CheckPurpose.Candidate, "candidate", "tree-candidate");
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [e]), T0));
        Assert.Equal(WorkStatus.Accepted, Kind(run, TaskKind.Verification).Status);
        // As a run kept it before a result's run and purpose were kept with it.
        (e.RunId, e.Purpose) = (null, null);
        var store = new EngineeringStore(temp.Path);
        store.Save(run);
        var kept = Assert.Single(store.Load().Runs);
        var read = Assert.Single(kept.Evidence);
        Assert.Equal((null, null, CheckOutcome.Passed, go.AttemptId), (read.RunId, read.Purpose, read.Outcome, read.AttemptId));
        Assert.Equal(WorkStatus.Accepted, Kind(kept, TaskKind.Verification).Status);
        // And it goes on to its review and its end as any run does, with its checks counted as they were kept.
        var (review, r) = (Kind(kept, TaskKind.Review), Now(kept, Kind(kept, TaskKind.Review)));
        SeenStrictly.Held(r);
        Ok(s.Apply(kept, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all.", EngineeringScheduler.Clean), T0));
        Ok(s.Apply(kept, new Capture(r.AttemptId, null, Unchanged: true), T0));
        // Changed by the fourth review. This held that the result was then verified. The result kept here says it was
        // judged by the rules as they are now (its number is this LlamaTree's), and under those every result says which
        // run made it and what for: one that claims the number and lacks them isn't a result these rules gave, so it
        // stands as a pass by earlier rules does, and is never verified. Only a result with an earlier number may lack
        // them, and that one is already read by earlier rules.
        Assert.Equal(CheckPolicy.Version, read.PolicyVersion);
        Assert.True(EngineeringBoard.Earlier(kept, read));
        Assert.Equal((CheckFact.EarlierRules, ResultLabel.ChecksPassed), (ResultDecision.Of(kept).Checks, ResultDecision.Of(kept).Label));
        // The control: the same kept run with its result saying both is verified.
        (read.RunId, read.Purpose) = (kept.RunId, CheckPurpose.Candidate);
        Assert.Equal((CheckFact.Passed, ResultLabel.Verified), (ResultDecision.Of(kept).Checks, ResultDecision.Of(kept).Label));
        // And one with an earlier number, lacking both, is by earlier rules as it always was.
        (read.RunId, read.Purpose, read.PolicyVersion) = (null, null, CheckPolicy.Version - 1);
        Assert.Equal(CheckFact.EarlierRules, ResultDecision.Of(kept).Checks);

        // A pass that comes in with a list of steps that has none in it shows nothing of the checks: not a pass.
        // Changed by the fourth review: with no list at all it was kept as a pass by earlier rules. Nothing that comes
        // in now is from before lists were kept (the runner keeps one of every go), so it shows nothing either and
        // isn't a pass. A run kept without them still loads, and reads as a pass by earlier rules (the test below).
        {
            var (s3, run3, go3) = AtChecks();
            var bare = Made(run3, CheckPurpose.Candidate, "candidate", "tree-candidate");
            bare.Steps = [];
            Ok(s3.Apply(run3, new RecordChecks(go3.AttemptId, [bare]), T0));
            Assert.Equal((WorkStatus.Failed, CheckOutcome.Incomplete), (Kind(run3, TaskKind.Verification).Status, Assert.Single(run3.Evidence).Outcome));
            Assert.Contains("what each of their steps did didn't come with that", run3.Evidence[0].Note);
            Assert.NotEqual(ResultLabel.Verified, ResultDecision.Of(run3).Label);
            var (s4, run4, go4) = AtChecks();
            var older = Made(run4, CheckPurpose.Candidate, "candidate", "tree-candidate");
            older.Steps = null;
            Ok(s4.Apply(run4, new RecordChecks(go4.AttemptId, [older]), T0));
            Assert.Equal((WorkStatus.Failed, CheckOutcome.Incomplete), (Kind(run4, TaskKind.Verification).Status, Assert.Single(run4.Evidence).Outcome));
            Assert.Contains("what each of their steps did didn't come with that", run4.Evidence[0].Note);
        }

        // And where the run was never told the candidate's files (a kept run from before they were), the result's own word for them stands.
        var (s2, run2, go2) = AtChecks();
        foreach (var a in run2.Attempts) a.OutputTree = null;
        Ok(s2.Apply(run2, new RecordChecks(go2.AttemptId, [Made(run2, CheckPurpose.Candidate, "candidate", "whatever-it-says")]), T0));
    }

    public static TheoryData<string> Unsaid => new() { "blank", "no step", "didn't run", "ended badly", "no exit code", "couldn't say", "no outcome", "another step's", "not the tests" };

    /// <summary>A pass of the run's one set of checks, whose only step (or its first of two, a build) is short of saying that it ran, ended with 0 and passed.</summary>
    private static void Unsay(EngineeringEvidence e, string what, int at = 0)
    {
        var step = e.Steps![at];
        switch (what)
        {
            case "blank": e.Steps[at] = new StepEvidence(); break;
            case "no step": e.Steps[at] = null!; break;
            case "didn't run": step.Ran = false; break;
            case "ended badly": step.ExitCode = 1; break;
            case "no exit code": step.ExitCode = null; break;
            case "couldn't say": step.Outcome = StepOutcome.Inconclusive; break;
            case "no outcome": step.Outcome = null; break;
            case "another step's": step.Step = at + 1; break;
            case "not the tests": step.Tests = !step.Tests; break;
        }
    }

    [Theory]
    [MemberData(nameof(Unsaid))]
    public void A_pass_is_one_only_when_each_of_its_steps_says_itself_that_it_ran_ended_with_0_and_passed(string what)
    {
        // One step, there to run tests, and the pass brings one record for it that doesn't say so.
        var (s, run, go) = AtChecks();
        var e = Made(run, CheckPurpose.Candidate, "candidate", "tree-candidate");
        Unsay(e, what);
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [e]), T0));
        Assert.Equal((WorkStatus.Failed, CheckOutcome.Incomplete), (Kind(run, TaskKind.Verification).Status, Assert.Single(run.Evidence).Outcome));
        Assert.Contains("what each of their steps did didn't come with that", run.Evidence[0].Note);
        Assert.NotEqual(ResultLabel.Verified, ResultDecision.Of(run).Label);

        // A build and then the tests: the tests' own record is whole, named and strict, and the build's isn't.
        var (s2, run2, go2) = AtChecks();
        run2.Checks[0].Steps.Insert(0, new CheckStep { Id = "c0", Executable = "dotnet", Arguments = ["build"] });
        EngineeringEvidence Two()
        {
            var two = Made(run2, CheckPurpose.Candidate, "candidate", "tree-candidate");
            (two.Steps![0].Step, two.Steps[0].Origin) = (1, SeenStrictly.Origin(1));
            two.Steps.Insert(0, new StepEvidence { Step = 0, Command = "dotnet build", Ran = true, ExitCode = 0, Outcome = StepOutcome.Passed });
            return two;
        }
        var built = Two();
        Unsay(built, what);
        Ok(s2.Apply(run2, new RecordChecks(go2.AttemptId, [built]), T0));
        Assert.Equal((WorkStatus.Failed, CheckOutcome.Incomplete), (Kind(run2, TaskKind.Verification).Status, Assert.Single(run2.Evidence).Outcome));

        // The control: both steps saying so, the checks pass, and reviewed clean the result is verified.
        var (s3, run3, go3) = AtChecks();
        run3.Checks[0].Steps.Insert(0, new CheckStep { Id = "c0", Executable = "dotnet", Arguments = ["build"] });
        var whole = Two();
        Ok(s3.Apply(run3, new RecordChecks(go3.AttemptId, [whole]), T0));
        Assert.Equal((WorkStatus.Accepted, CheckOutcome.Passed), (Kind(run3, TaskKind.Verification).Status, Assert.Single(run3.Evidence).Outcome));
        var (review, r) = (Kind(run3, TaskKind.Review), Now(run3, Kind(run3, TaskKind.Review)));
        SeenStrictly.Held(r);
        Ok(s3.Apply(run3, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all.", EngineeringScheduler.Clean), T0));
        Ok(s3.Apply(run3, new Capture(r.AttemptId, null, Unchanged: true), T0));
        Assert.Equal((CheckFact.Passed, ResultLabel.Verified), (ResultDecision.Of(run3).Checks, ResultDecision.Of(run3).Label));

        // The same in a run kept on disk (a file from another writer, or changed since): it loads, its checks read as
        // passed by earlier rules, which kept less of what each step did, and it is never verified.
        using var temp = new TempFolder();
        Unsay(whole, what);
        var store = new EngineeringStore(temp.Path);
        store.Save(run3);
        var kept = Assert.Single(store.Load().Runs);
        Assert.Equal(CheckOutcome.Passed, Assert.Single(kept.Evidence).Outcome);
        Assert.True(EngineeringBoard.Earlier(kept, kept.Evidence[0]));
        Assert.Equal((CheckFact.EarlierRules, ResultLabel.ChecksPassed), (ResultDecision.Of(kept).Checks, ResultDecision.Of(kept).Label));
        Assert.Contains(EngineeringBoard.EarlierNote, ResultDecision.Of(kept).Notes);
    }

    [Fact]
    public void Each_set_of_checks_needs_its_own_pass_by_the_rules_as_they_are_and_one_sets_pass_doesnt_spare_another_the_run_again()
    {
        // Two sets of checks, both passed on the candidate in the same go, a review still to come: the run isn't over.
        (EngineeringScheduler S, EngineeringRun Run, EngineeringTask Checks) Kept(int more)
        {
            var (s, run, go) = AtChecks(two: true);
            Ok(s.Apply(run, new RecordChecks(go.AttemptId, [.. run.Checks.Select(p => Made(run, CheckPurpose.Candidate, "candidate", "tree-candidate", "e-" + p.Id, p.Id))]), T0));
            // As a run kept it whose second set was last read by earlier rules (the first was run again since, the second wasn't).
            run.Evidence.Single(e => e.ProfileId == "more").PolicyVersion = more;
            return (s, run, Kind(run, TaskKind.Verification));
        }

        var (s, run, checks) = Kept(CheckPolicy.Version - 1);
        Assert.Equal((WorkStatus.Accepted, false, true), (checks.Status, EngineeringBoard.Earlier(run, run.Evidence[0]), EngineeringBoard.Earlier(run, run.Evidence[1])));
        Assert.Equal(CheckFact.EarlierRules, ResultDecision.Of(run).Checks);
        // The first set's pass by the rules as they are says nothing of the second: the checks are to be run again.
        Assert.True(EngineeringScheduler.OnEarlierRules(run, checks));
        Ok(s.Apply(run, new Recheck(checks.Id), T0));
        Assert.NotEqual(WorkStatus.Accepted, checks.Status);
        Assert.Contains(run.Operations, o => o.State == EngineeringOperation.PendingState && o.Kind == EngineeringOperation.Verify && o.AttemptId == checks.CurrentAttemptId && o.InputCommit == "candidate");

        // The control: both by the rules as they are, and nothing is run again.
        var (s2, run2, checks2) = Kept(CheckPolicy.Version);
        Assert.False(EngineeringScheduler.OnEarlierRules(run2, checks2));
        Assert.Equal("not_earlier", s2.Apply(run2, new Recheck(checks2.Id), T0).Code);
        Assert.Equal(CheckFact.Passed, ResultDecision.Of(run2).Checks);
    }

    // ---------------------------------------------------------------- what would land

    /// <summary>The run over, checked and reviewed clean, with a check against the branch begun as "l1".</summary>
    private static (EngineeringScheduler S, EngineeringRun Run) AtLanding(bool two = false)
    {
        var (s, run, go) = AtChecks(two);
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [.. run.Checks.Select(p => Made(run, CheckPurpose.Candidate, "candidate", "tree-candidate", "e-" + p.Id, p.Id))]), T0));
        var (review, r) = (Kind(run, TaskKind.Review), Now(run, Kind(run, TaskKind.Review)));
        SeenStrictly.Held(r);
        Ok(s.Apply(run, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all.", EngineeringScheduler.Clean), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null, Unchanged: true), T0));
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(run).Label);
        Ok(s.Apply(run, new OfferLanding("l1", "candidate", "main", "tip1"), T0));
        return (s, run);
    }

    private static EngineeringLanding Combined(string outcome = LandingOutcome.Passed) => new()
    {
        Id = "l1", Tip = "tip1", Branch = "main", Result = "candidate", ResultTree = "tree-candidate", Commit = "landed", Tree = "tree-landed", Outcome = outcome,
        Note = "The result combined with your branch passes the run's checks.", At = T0, Reviewed = false, Reviews = ReviewFact.Pending, Checks = CheckFact.Passed,
    };

    public static TheoryData<string, string, string> Unshown => new()
    {
        // It says the combination passed, and brings nothing that shows it.
        { "no results", EngineeringScheduler.UnsupportedLanding, "it brings no pass of \"Checks\" on the commit it offers" },
        { "a failed result", EngineeringScheduler.UnsupportedLanding, "it brings no pass of \"Checks\" on the commit it offers" },
        { "an earlier version of the checks", EngineeringScheduler.UnsupportedLanding, "it brings no pass of \"Checks\" on the commit it offers" },
        { "no steps", EngineeringScheduler.UnsupportedLanding, "it brings no pass of \"Checks\" on the commit it offers" },
        // A list of steps with nothing in it says no more than none: nothing shows what any step did.
        { "empty steps", EngineeringScheduler.UnsupportedLanding, "it brings no pass of \"Checks\" on the commit it offers" },
        // As many steps as the checks have, and one of them says nothing of itself, or not that it passed.
        { "a blank step", EngineeringScheduler.UnsupportedLanding, "it brings no pass of \"Checks\" on the commit it offers" },
        { "a step that couldn't say", EngineeringScheduler.UnsupportedLanding, "it brings no pass of \"Checks\" on the commit it offers" },
        // Two results of one set of checks on that commit, one a pass and one not: the last decides, and a failure beside a pass is never a pass.
        { "a pass and then a failure", EngineeringScheduler.UnsupportedLanding, "it brings no pass of \"Checks\" on the commit it offers" },
        { "a failure and then a pass", EngineeringScheduler.UnsupportedLanding, "it brings a result of \"Checks\" on the commit it offers that isn't a pass, beside one that is" },
        { "a go that couldn't say and then a pass", EngineeringScheduler.UnsupportedLanding, "it brings a result of \"Checks\" on the commit it offers that isn't a pass, beside one that is" },
        // It doesn't say whose it is, or what it was made for.
        { "no run named", EngineeringScheduler.ForeignEvidence, "it doesn't say which run made it" },
        { "no purpose named", EngineeringScheduler.ForeignEvidence, "it doesn't say what it was made for, so it isn't known to be a result of what would land" },
        { "one set of two", EngineeringScheduler.UnsupportedLanding, "it brings no pass of \"More\" on the commit it offers" },
        { "no commit", EngineeringScheduler.UnsupportedLanding, "it offers no combined commit with its files" },
        // What it brings isn't its own.
        { "the candidate's own result", EngineeringScheduler.ForeignEvidence, "it was made for something else (candidate)" },
        { "a diagnostic result", EngineeringScheduler.ForeignEvidence, "it was made for something else (diagnostic)" },
        { "another run's", EngineeringScheduler.ForeignEvidence, "it was made for another run" },
        { "other files", EngineeringScheduler.ForeignEvidence, "it is of other files than this commit's" },
        { "another commit", EngineeringScheduler.ForeignEvidence, "of another commit or plan than it offers" },
        { "another go's", EngineeringScheduler.ForeignEvidence, "it is already kept as another go's" },
    };

    [Theory]
    [MemberData(nameof(Unshown))]
    public void A_check_against_the_branch_is_kept_as_passed_only_with_its_own_pass_of_each_set_of_checks_on_the_commit_it_offers(string what, string code, string why)
    {
        var (s, run) = AtLanding(two: what == "one set of two");
        var landing = Combined();
        var own = Made(run, CheckPurpose.Landing, "landed", "tree-landed", "e-landed");
        List<EngineeringEvidence> brought = [own];
        EngineeringEvidence Not(string outcome)
        {
            var other = Made(run, CheckPurpose.Landing, "landed", "tree-landed", "e-other");
            (other.Outcome, other.Steps![0].Failed, other.Steps[0].Passed) = (outcome, outcome == CheckOutcome.Failed ? 1 : 0, 2);
            return other;
        }
        switch (what)
        {
            case "no results": brought = []; break;
            case "a failed result": (own.Outcome, own.Steps![0].Failed, own.Steps[0].Passed) = (CheckOutcome.Failed, 1, 2); break;
            case "an earlier version of the checks": own.ProfileVersion = 0; break;
            case "no steps": own.Steps = null; break;
            case "empty steps": own.Steps = []; break;
            case "a blank step": own.Steps = [new StepEvidence()]; break;
            case "a step that couldn't say": own.Steps![0].Outcome = StepOutcome.Inconclusive; break;
            case "a pass and then a failure": brought = [own, Not(CheckOutcome.Failed)]; break;
            case "a failure and then a pass": brought = [Not(CheckOutcome.Failed), own]; break;
            case "a go that couldn't say and then a pass": brought = [Not(CheckOutcome.Incomplete), own]; break;
            case "no run named": own.RunId = null; break;
            case "no purpose named": own.Purpose = null; break;
            case "one set of two": break;
            case "no commit": (landing.Commit, landing.Tree) = (null, null); brought = []; break;
            case "the candidate's own result": own.Purpose = CheckPurpose.Candidate; break;
            case "a diagnostic result": own.Purpose = CheckPurpose.Diagnostic; break;
            case "another run's": own.RunId = "run2"; break;
            case "other files": own.TreeId = "tree-candidate"; break;
            case "another commit": own.CandidateCommit = "candidate"; break;
            case "another go's": own.AttemptId = "landing:l0"; break;
        }
        var before = run.Evidence.Count;

        var refused = s.Apply(run, new RecordLanding(landing, brought), T0);
        Assert.Equal(code, refused.Code);
        Assert.Contains(why, refused.Message);
        // Nothing was kept of it: the go is still the one begun, no result was added, and nothing is offered on its word.
        Assert.Equal((EngineeringLanding.Pending, before), (run.Landings[^1].State, run.Evidence.Count));
        Assert.Null(run.Landings[^1].Commit);
        Assert.NotEqual(EngineeringBoard.Take("landed"), EngineeringBoard.Offer(run)?.Command);

        // The control: the same go with its own pass of every set on that commit is kept, and is the one to take.
        var all = run.Checks.Select(p => Made(run, CheckPurpose.Landing, "landed", "tree-landed", "e-ok-" + p.Id, p.Id)).ToList();
        Ok(s.Apply(run, new RecordLanding(Combined(), all), T0));
        Assert.Equal((EngineeringLanding.Done, "landed", LandingOutcome.Passed), (run.Landings[^1].State, run.Landings[^1].Commit, run.Landings[^1].Outcome));
        Assert.All(run.Evidence.Skip(before), e => Assert.Equal("landing:l1", e.AttemptId));
        Assert.Equal(EngineeringBoard.Take("landed"), EngineeringBoard.Offer(run)?.Command);
    }

    [Fact]
    public void A_check_against_the_branch_that_says_the_result_itself_would_land_is_called_what_the_run_shows_of_the_result_and_is_of_the_result()
    {
        // The result is checked and reviewed clean with its tests known by number only: checks passed, not verified.
        var (s, run, go) = AtChecks();
        var counted = Made(run, CheckPurpose.Candidate, "candidate", "tree-candidate");
        (counted.Steps![0].NamesRef, counted.Steps[0].Counted, counted.CountOnly) = (null, Counting.Count, true);
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [counted]), T0));
        var (review, r) = (Kind(run, TaskKind.Review), Now(run, Kind(run, TaskKind.Review)));
        SeenStrictly.Held(r);
        Ok(s.Apply(run, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all.", EngineeringScheduler.Clean), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null, Unchanged: true), T0));
        Assert.Equal(ResultLabel.ChecksPassed, ResultDecision.Of(run).Label);
        Ok(s.Apply(run, new OfferLanding("l1", "candidate", "main", "tip1"), T0));

        // Of another commit than the result: it isn't the result itself, whatever it says.
        var other = new EngineeringLanding { Id = "l1", Tip = "tip1", Branch = "main", Result = "candidate", Commit = "something-else", Tree = "tree-else", Outcome = LandingOutcome.AsItIs, Label = ResultLabel.Verified, Checks = CheckFact.Passed, Reviews = ReviewFact.Clean, Reviewed = true, At = T0 };
        Assert.Equal(EngineeringScheduler.UnsupportedLanding, s.Apply(run, new RecordLanding(other, []), T0).Code);
        Assert.Equal(EngineeringLanding.Pending, run.Landings[^1].State);

        // Of the result, and saying more of it than the run shows (verified): kept, and called what the run shows.
        var itself = new EngineeringLanding { Id = "l1", Tip = "tip1", Branch = "main", Result = "candidate", ResultTree = "tree-candidate", Commit = "candidate", Tree = "tree-candidate", Outcome = LandingOutcome.AsItIs, Label = ResultLabel.Verified, Checks = CheckFact.Passed, Reviews = ReviewFact.Clean, Reviewed = true, At = T0 };
        Ok(s.Apply(run, new RecordLanding(itself, []), T0));
        var kept = run.Landings[^1];
        Assert.Equal((EngineeringLanding.Done, ResultLabel.ChecksPassed, CheckFact.Passed, ReviewFact.Clean, true), (kept.State, kept.Label, kept.Checks, kept.Reviews, kept.Reviewed));
    }

    // ---------------------------------------------------------------- examples given, or changed, after a result was offered

    private static AcceptanceSet Examples(int version, string examples) => new(version, AcceptanceKind.Feature, "base", new EvaluatorCommand("dotnet", ["msbuild", "{evaluator}/acceptance.proj"]),
        [new AcceptanceExample("adjacent", "9-10 and 10-11 don't overlap")], [], new string('e', 64), examples.PadRight(64, '0'), T0);

    private static BehaviourEvidence Applied(AcceptanceSet set, string outcome) =>
        new(set.Version, set.Identity, "candidate", "tree-candidate", BehaviourRole.Candidate, outcome, outcome == BehaviourOutcome.Passed ? 0 : 1, outcome == BehaviourOutcome.Passed ? null : "adjacent", outcome == BehaviourOutcome.Passed ? null : "adjacent", "log", T0,
            outcome == BehaviourOutcome.Passed ? ExampleReport.AllHeld(set) : null);   // a pass is every example reported as holding

    [Fact]
    public void A_failed_check_accepted_while_the_run_kept_no_examples_doesnt_cover_the_first_examples_it_is_given_when_the_result_fails_them()
    {
        // The checks fail on the candidate, and the person accepts that as it is. The run keeps no examples: what they
        // accepted is bound to none.
        var (s, run, go) = AtChecks();
        var failed = Made(run, CheckPurpose.Candidate, "candidate", "tree-candidate");
        (failed.Outcome, failed.ExitCode, failed.Steps![0].ExitCode, failed.Steps[0].Failed, failed.Steps[0].Passed, failed.Steps[0].Outcome, failed.Note) = (CheckOutcome.Failed, 1, 1, 1, 2, StepOutcome.Failed, "A test failed.");
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [failed]), T0));
        var checks = Kind(run, TaskKind.Verification);
        Assert.Equal(WorkStatus.Failed, checks.Status);
        Ok(s.Apply(run, new AcceptException(checks.Id, "That test is known to fail here.", DecisionBinding.Of(run, checks)), T0));
        Assert.Null(checks.ExceptionFor!.Examples);
        var (review, r) = (Kind(run, TaskKind.Review), Now(run, Kind(run, TaskKind.Review)));
        SeenStrictly.Held(r);
        Ok(s.Apply(run, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all.", EngineeringScheduler.Clean), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null, Unchanged: true), T0));
        Assert.Equal((RunStatus.AcceptedWithException, ResultLabel.Accepted), (EngineeringScheduler.Status(run), ResultDecision.Of(run).Label));
        var take = EngineeringBoard.Take("candidate");
        string[] Shown() => [EngineeringBoard.Page(run).ToJsonString(), LlamaTree.Panels.EngineeringTools.View(run, "lead").ToJsonString(), EngineeringRecord.Build(run, _ => null, T0).ToJsonString(), EngineeringRecord.Text(EngineeringRecord.Build(run, _ => null, T0)), EngineeringBoard.Panel(run).ToJsonString()];
        Assert.Equal(take, EngineeringBoard.Offer(run)!.Command);

        // The first examples the run is given. Not applied yet, they contradict nothing, and nothing is known of the
        // result under them either: until they have been applied nothing is offered to take, with that as the reason.
        // (Until review 4 this expected the command to stay while they waited. A version that was never applied then
        // left the command standing for good: what is offered is held to the examples as they are now, or isn't offered.)
        var first = Examples(1, "x1");
        Ok(s.Apply(run, new KeepAcceptance(first), T0));
        Assert.Null(EngineeringBoard.Offer(run)!.Command);
        Assert.Contains("Version 1 of the examples you gave for this run hasn't been applied to the result yet", EngineeringBoard.Offer(run)!.Withheld);
        Assert.All(Shown(), t => Assert.DoesNotContain("git merge --ff-only", t));

        // Applied, the result fails one. What the person accepted was a failed check, before there were examples: it
        // was never the examples' failure, so nothing is offered, with the reason, in every place.
        Ok(s.Apply(run, new RecordBehaviour([Applied(first, BehaviourOutcome.FailedExpectation)]), T0));
        Assert.Equal(OriginState.Contradicted, ResultDecision.Of(run).Behaviour);
        Assert.False(EngineeringBehaviour.Accepted(run));
        var offer = EngineeringBoard.Offer(run)!;
        Assert.Null(offer.Command);
        Assert.Contains("Version 1 of the examples you gave for this run doesn't hold on the result: The example \"adjacent\" doesn't hold on this tree.", offer.Withheld);
        Assert.All(Shown(), t => Assert.DoesNotContain("git merge --ff-only", t));
        Assert.All(Shown(), t => Assert.Contains("Version 1 of the examples you gave for this run doesn", t));

        // The control: an acceptance bound to these very examples and what they show covers it, and one bound to
        // another version, other examples or another state of them doesn't.
        var bound = checks.ExceptionFor;
        checks.ExceptionFor = bound with { Examples = EngineeringBehaviour.Binding(run) };
        Assert.Equal($"v1:{first.Identity}:{OriginState.Contradicted}", checks.ExceptionFor.Examples);
        Assert.True(EngineeringBehaviour.Accepted(run));
        Assert.Equal(take, EngineeringBoard.Offer(run)!.Command);
        foreach (var other in new[] { $"v2:{first.Identity}:{OriginState.Contradicted}", $"v1:{Examples(1, "x2").Identity}:{OriginState.Contradicted}", $"v1:{first.Identity}:{OriginState.NotShown}" })
        {
            checks.ExceptionFor = bound with { Examples = other };
            Assert.False(EngineeringBehaviour.Accepted(run));
            Assert.Null(EngineeringBoard.Offer(run)!.Command);
        }
        // And one kept with nothing noted of what it was given for is bound to nothing, as the one above.
        checks.ExceptionFor = null;
        Assert.False(EngineeringBehaviour.Accepted(run));
        Assert.Null(EngineeringBoard.Offer(run)!.Command);
    }

    // ---------------------------------------------------------------- a reviewer's guard: seen, by its arguments, or not counted

    private const string Asked = "--disallowedTools Edit,Write,NotebookEdit", Words = "its file-editing tools are off";

    /// <summary>A reviewer's launch as a LlamaTree kept it before it looked at what a session was started with: asked, taken as given, and never seen.</summary>
    private static LaunchRecord NeverSeen() => new() { Required = RoleNeed.ReadOnly, Provider = "Claude", Command = "claude", Asked = Asked, Given = Words, Missing = false, Confirmed = null };

    public static TheoryData<string, bool> Launched => new()
    {
        // As it is started: the arguments that were asked, as arguments.
        { "claude " + Asked, true },
        { "claude   --model  opus   --disallowedTools   Edit,Write,NotebookEdit", true },
        { "claude.exe --disallowedTools \"Edit,Write,NotebookEdit\" --resume abc", true },
        // Changed by the fourth review, which found that any program given these words was taken for a guarded session:
        // this row held that a path to a claude.exe carried the guard. The program has to be the AI's own as LlamaTree
        // knows its commands, which is by name (Agents.For: a path is no command LlamaTree starts a reviewer with, and
        // a file of that name in some folder may be any program), so a path is not counted.
        { "\"C:\\Program Files\\claude\\claude.exe\" --disallowedTools \"Edit,Write,NotebookEdit\" --resume abc", false },
        // The same text inside another argument, or as quoted text: not arguments of the session.
        { "claude -p \"" + Asked + "\"", false },
        { "claude --append-system-prompt 'never run " + Asked + "'", false },
        { "claude --x" + Asked, false },
        { "claude --disallowedTools Edit,Write,NotebookEdit,Bash", false },
        { "claude --disallowedTools Edit,Write,NotebookEditor", false },
        { "claude --disallowedTools Edit", false },
        { "claude --disallowedTools --model Edit,Write,NotebookEdit", false },
        { "claude Edit,Write,NotebookEdit --disallowedTools", false },
        // After the end of the options it is a prompt, and given twice the later one decides: neither is what was asked.
        { "claude -- " + Asked, false },
        { "claude " + Asked + " --disallowedTools none", false },
        { "claude " + Asked + " --disallowedTools=", false },
        // The program's own name isn't an argument.
        { Asked, false },
        { "claude", false },
        { "", false },
    };

    [Theory]
    [MemberData(nameof(Launched))]
    public void A_reviewers_guard_is_counted_when_the_arguments_asked_for_are_arguments_of_the_command_its_session_was_started_with(string started, bool carries)
    {
        var (s, run) = AtLanding();
        var go = Now(run, Kind(run, TaskKind.Review));
        go.Launch = ProviderChoice.BeforeLaunch(new LaunchRecord { Required = RoleNeed.ReadOnly, Provider = "Claude", Command = "claude", Asked = Asked, Given = Words });
        Assert.Equal((true, false, ReviewFact.GuardMissing), (go.Launch.Missing, go.Launch.Confirmed, ResultDecision.Of(run).Reviews));

        s.Apply(run, new StartedWithout(go.AttemptId, started), T0);
        Assert.Equal((!carries, carries, carries ? Words : null), (go.Launch.Missing, go.Launch.Confirmed, go.Guard));
        Assert.Equal(carries ? ReviewFact.Clean : ReviewFact.GuardMissing, ResultDecision.Of(run).Reviews);
        Assert.Equal(carries ? ResultLabel.Verified : ResultLabel.ChecksPassed, ResultDecision.Of(run).Label);
        // (The words were "…, without it." until the fourth review: a command that has the option, and isn't counted, isn't without it. Why is said instead.)
        if (!carries) Assert.Contains($"its session was started as `{started}`, which LlamaTree doesn't count as started with it: ", go.Launch.MissingWhy);
    }

    [Fact]
    public void A_start_without_the_guard_loses_it_for_good_whenever_it_is_told_and_a_start_with_it_gives_nothing()
    {
        // Told before the launch was first looked at (the session was started again at once): what is then read of an earlier process doesn't give the guard.
        var (s, run) = AtLanding();
        var go = Now(run, Kind(run, TaskKind.Review));
        go.Launch = ProviderChoice.BeforeLaunch(new LaunchRecord { Required = RoleNeed.ReadOnly, Provider = "Claude", Command = "claude", Asked = Asked, Given = Words });
        // A start with the guard is no sight of the launch: it is credited where the launch is looked at, and nowhere else.
        s.Apply(run, new StartedWithout(go.AttemptId, "claude " + Asked, "1", Restart: true), T0);
        Assert.Equal((true, false, false), (go.Launch.Missing, go.Launch.Confirmed, go.Launch.LostAtRestart));
        s.Apply(run, new StartedWithout(go.AttemptId, "claude", "2", Restart: true), T0);
        Assert.Equal((true, true, "claude", ReviewFact.GuardMissing), (go.Launch.Missing, go.Launch.LostAtRestart, go.Launch.Ran, ResultDecision.Of(run).Reviews));
        Assert.Contains("Before its review was handed in, its session was started as `claude`, which LlamaTree doesn't count as started with it: `--disallowedTools` isn't among its options.", go.Launch.MissingWhy);
        s.Apply(run, new StartedWithout(go.AttemptId, "claude " + Asked, "1"), T0);
        s.Apply(run, new StartedWithout(go.AttemptId, "claude " + Asked, "3", Restart: true), T0);
        s.Apply(run, new StartedWithout(go.AttemptId, "claude " + Asked, "3", HandIn: true), T0);
        Assert.Equal((true, false, null, "claude", ReviewFact.GuardMissing, ResultLabel.ChecksPassed), (go.Launch.Missing, go.Launch.Seen, go.Guard, go.Launch.Ran, ResultDecision.Of(run).Reviews, ResultDecision.Of(run).Label));

        // Told after the guard was seen and counted: lost then, and for good.
        (s, run) = AtLanding();
        go = Now(run, Kind(run, TaskKind.Review));
        go.Launch = ProviderChoice.BeforeLaunch(new LaunchRecord { Required = RoleNeed.ReadOnly, Provider = "Claude", Command = "claude", Asked = Asked, Given = Words });
        s.Apply(run, new StartedWithout(go.AttemptId, "claude " + Asked, "1"), T0);
        Assert.Equal((true, ReviewFact.Clean), (go.Launch.Seen, ResultDecision.Of(run).Reviews));
        s.Apply(run, new StartedWithout(go.AttemptId, "claude " + Asked, "2", Restart: true), T0);
        Assert.Equal((true, ReviewFact.Clean), (go.Launch.Seen, ResultDecision.Of(run).Reviews));
        s.Apply(run, new StartedWithout(go.AttemptId, "claude --disallowedTools Edit", "3", Restart: true), T0);
        s.Apply(run, new StartedWithout(go.AttemptId, "claude " + Asked, "4", Restart: true), T0);
        s.Apply(run, new StartedWithout(go.AttemptId, "claude " + Asked, "4", HandIn: true), T0);
        s.Apply(run, new StartedWithout(go.AttemptId, "claude " + Asked, "4"), T0);
        Assert.Equal((false, true, true, null, ReviewFact.GuardMissing, ResultLabel.ChecksPassed), (go.Launch.Seen, go.Launch.Missing, go.Launch.LostAtRestart, go.Guard, ResultDecision.Of(run).Reviews, ResultDecision.Of(run).Label));
    }

    private const string Sandbox = "--sandbox read-only";

    /// <summary>The run's command for the reviewer, what its session was started as, and whether that carries the guard.</summary>
    public static TheoryData<string, string, bool> Started => new()
    {
        // The controls: the provider's own program, the guard as an option of it, said once, with nothing that undoes it.
        { "codex", "codex " + Sandbox, true },
        { "codex", "codex -m gpt-5 --search " + Sandbox + " -c mcp_servers.llamatree.url=http://127.0.0.1:1/mcp -C \"C:/some where\"", true },
        { "codex.cmd", "codex.cmd \"read this\" " + Sandbox, true },
        { "claude", "claude --model opus --dangerously-skip-permissions " + Asked + " --session-id abc -n \"a name\" --resume", true },
        { "claude.exe", "claude.exe \"read this\" --mcp-config a.json b.json --allowedTools mcp__llamatree " + Asked, true },
        // Another program than the provider's: anything can be given those words as arguments.
        { "codex", "echo " + Sandbox, false },
        { "codex", "claude " + Sandbox, false },
        { "claude", "codex " + Asked, false },
        { "claude", "notclaude " + Asked, false },
        { "claude", "C:\\tools\\claude.exe " + Asked, false },
        // Said again under its other name, or beside what sets the same thing another way: the later one may undo it.
        { "codex", "codex " + Sandbox + " -s workspace-write", false },
        { "codex", "codex -s workspace-write " + Sandbox, false },
        { "codex", "codex " + Sandbox + " -s=danger-full-access", false },
        { "codex", "codex " + Sandbox + " --dangerously-bypass-approvals-and-sandbox", false },
        { "codex", "codex " + Sandbox + " --approve-for-me", false },
        { "codex", "codex -p loose " + Sandbox, false },
        { "codex", "codex " + Sandbox + " --profile=loose", false },
        { "codex", "codex " + Sandbox + " -c sandbox_mode=danger-full-access", false },
        { "codex", "codex " + Sandbox + " --config=sandbox_workspace_write.network_access=true", false },
        { "claude", "claude " + Asked + " --disallowed-tools Bash", false },
        { "claude", "claude --disallowed-tools Edit,Write,NotebookEdit", false },
        { "claude", "claude " + Asked + " --tools Edit", false },
        { "claude", "claude --tools=default " + Asked, false },
        // The value of another option, not an option of its own.
        { "claude", "claude --append-system-prompt \"--disallowedTools\" Edit,Write,NotebookEdit", false },
        { "claude", "claude --append-system-prompt --disallowedTools Edit,Write,NotebookEdit", false },
        { "claude", "claude --model " + Asked, false },
        { "codex", "codex -m " + Sandbox, false },
        { "codex", "codex -c --sandbox read-only", false },
        // An option LlamaTree doesn't know may take what follows as its value, or undo the guard: not known, so not carried.
        { "codex", "codex --frobnicate " + Sandbox, false },
        { "codex", "codex " + Sandbox + " --frobnicate", false },
        { "claude", "claude --frobnicate " + Asked, false },
        { "claude", "claude -x " + Asked, false },
        // Not the interactive interface, where the guard is another thing or nothing.
        { "codex", "codex exec " + Sandbox, false },
        { "codex", "codex " + Sandbox + " review", false },
        { "claude", "claude -p " + Asked, false },
        { "claude", "claude " + Asked + " --print", false },
        // More given to the option than was asked (it takes several), and quotes that don't close.
        { "claude", "claude " + Asked + " Bash", false },
        { "claude", "claude \"read this " + Asked, false },
        { "claude", "claude \"a \\\" b\" " + Asked, false },
    };

    [Theory]
    [MemberData(nameof(Started))]
    public void A_guard_is_carried_only_by_its_providers_own_program_as_an_option_of_it_said_once_with_nothing_that_undoes_it(string command, string started, bool carries)
    {
        var (s, run) = AtLanding();
        var go = Now(run, Kind(run, TaskKind.Review));
        var agent = LlamaTree.Sessions.Agents.For(command)!;
        var asked = agent.Id == LlamaTree.Sessions.Agents.Codex.Id ? Sandbox : Asked;
        // As ProviderChoice keeps it: what was added to the run's own command for this reviewer.
        Assert.Equal(command + " " + asked, agent.ReadOnlyCommand(command));
        go.Launch = ProviderChoice.BeforeLaunch(new LaunchRecord { Required = RoleNeed.ReadOnly, Provider = agent.Name, Command = command, Asked = asked, Given = Words });

        s.Apply(run, new StartedWithout(go.AttemptId, started), T0);
        Assert.True(carries == (go.Launch.Confirmed == true), started);
        Assert.Equal((!carries, carries ? Words : null), (go.Launch.Missing, go.Guard));
        Assert.Equal((carries ? ReviewFact.Clean : ReviewFact.GuardMissing, carries ? ResultLabel.Verified : ResultLabel.ChecksPassed), (ResultDecision.Of(run).Reviews, ResultDecision.Of(run).Label));
        if (!carries) Assert.Contains($"its session was started as `{started}`, which LlamaTree doesn't count as started with it: ", go.Launch.MissingWhy);
    }

    [Fact]
    public void A_review_kept_with_no_record_of_its_launch_or_with_a_guard_written_down_and_no_command_seen_isnt_counted_as_clean()
    {
        // A reviewer's guard counts on one thing: the command its session was seen to have been started with, kept, and
        // read as carrying what was asked. A review kept with less than that (nothing of its launch at all; a guard
        // written down as given and seen, with no command; a command that doesn't carry it) reads as guard not seen.
        ResultDecision Kept(LaunchRecord? launch)
        {
            var (_, run) = AtLanding();
            var go = Now(run, Kind(run, TaskKind.Review));
            (go.Launch, go.Guard) = (launch, Words);
            return ResultDecision.Of(run);
        }
        LaunchRecord Seen(string? ran) => new() { Required = RoleNeed.ReadOnly, Provider = "Claude", Command = "claude", Asked = Asked, Given = Words, Confirmed = true, Ran = ran };

        // The control: seen, kept, and carrying it.
        var seen = Kept(Seen("claude " + Asked));
        Assert.Equal((ResultLabel.Verified, ReviewFact.Clean, Words), (seen.Label, seen.Reviews, Assert.Single(seen.Review).Guard));
        foreach (var d in new[] { Kept(null), Kept(Seen(null)), Kept(Seen("echo " + Asked)), Kept(new LaunchRecord { Required = RoleNeed.ReadOnly, Provider = "Claude", Command = "claude", Given = Words }) })
        {
            Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing, null), (d.Label, d.Reviews, Assert.Single(d.Review).Guard));
            var why = Assert.Single(d.Notes, n => n.Contains("isn't counted as clean"));
            Assert.Contains("The guard its role requires is missing", why);
            Assert.Contains("You can accept it as it is, with a reason.", why);
            Assert.True(d.ToJson()["review"]![0]!["guardMissing"]!.GetValue<bool>());
        }
        // A go whose role required no guard of its session is asked for none.
        var none = Kept(new LaunchRecord { Required = RoleNeed.Edit, Provider = "Claude", Command = "claude" });
        Assert.Equal((ResultLabel.Verified, ReviewFact.Clean), (none.Label, none.Reviews));
    }

    [Fact]
    public void Opening_a_kept_run_makes_up_no_record_of_what_a_review_of_what_would_land_was_given()
    {
        using var temp = new TempFolder();
        // What would land, reviewed clean by a fresh session and called verified. What that review was given (the commit,
        // its tree, where the branch was) is kept on the go at landing when the review is given out, and counts from there.
        EngineeringLanding Opened(bool bound)
        {
            var (s, run) = AtLanding();
            Ok(s.Apply(run, new RecordLanding(Combined(), [Made(run, CheckPurpose.Landing, "landed", "tree-landed", "e-landed")]), T0));
            var landing = run.Landings[^1];
            ReviewCombined(run, landing);
            EngineeringCombined.Sync(run);
            Assert.Equal((true, ResultLabel.Verified, 1), (landing.Reviewed, landing.Label, landing.CombinedReviews.Count));
            // A file that has the review and not what it was given: nothing in it says which commit, for which branch.
            if (!bound) landing.CombinedReviews.Clear();
            var store = new EngineeringStore(Path.Combine(temp.Path, bound ? "bound" : "unbound"));
            store.Save(run);
            return Assert.Single(store.Load().Runs).Landings[^1];
        }

        // The control: kept with it, it counts when the run is opened.
        var whole = Opened(bound: true);
        Assert.Equal((CombinedReviewState.Valid, ReviewFact.Clean, true, ResultLabel.Verified), (whole.Combined, whole.Reviews, whole.Reviewed, whole.Label));
        // Kept without it: the go's own commit and branch are not written in as what the review was given, and the
        // review counts for nothing. What would land is not called reviewed or verified.
        var bare = Opened(bound: false);
        Assert.Empty(bare.CombinedReviews);
        Assert.Equal((false, null), (bare.Reviewed, bare.Label));
        Assert.NotEqual(CombinedReviewState.Valid, bare.Combined);
        Assert.NotEqual(ReviewFact.Clean, bare.Reviews);
    }

    // ---------------------------------------------------------------- a kept run opened in full: read, told LlamaTree started again, and going on (closing review)

    /// <summary>What "l1" combined, reviewed by a fresh session that found nothing, as the run keeps it: the go, and on the go at landing what that review was given, noted when it was given out.</summary>
    private static void ReviewCombined(EngineeringRun run, EngineeringLanding landing)
    {
        run.Tasks.Add(new EngineeringTask { Id = "cr", Kind = TaskKind.CombinedReview, Title = "Review combined result", Status = WorkStatus.Accepted, CurrentAttemptId = "cr1", LandingId = landing.Id });
        run.Attempts.Add(new EngineeringAttempt { AttemptId = "cr1", TaskId = "cr", Status = AttemptStatus.Accepted, Verdict = EngineeringScheduler.Clean, SessionId = "fresh", InputCommits = ["landed"], FolderUnchanged = true, Launch = SeenStrictly.Launch() });
        landing.CombinedReviews.Add(new CombinedReview("cr1", landing.Commit!, landing.Tree!, landing.Tip, Fresh: true, Finished: true));
        landing.Confirmed = "cr1";
    }

    /// <summary>
    /// The run kept in <paramref name="folder"/>, opened as LlamaTree opens it when it starts (read, told that LlamaTree
    /// started again, saved), and then going on: what its sessions used is read, as it is for a run that is over, and
    /// the clock looks at it. Its go at landing <paramref name="at"/> as it was once opened, as it is after those, and
    /// as the file then has it.
    /// </summary>
    private static async Task<(EngineeringLanding Opened, EngineeringLanding Later, EngineeringLanding Kept, EngineeringRun Run)> OpenedInFullAsync(string folder, int at)
    {
        var runs = new EngineeringRuns(folder);
        Assert.Empty(await runs.OpenAsync());
        var coordinator = runs.Of(Assert.Single(runs.All).RunId)!;
        await using var _ = coordinator;
        var opened = coordinator.Run.Copy().Landings[at];
        Ok(await coordinator.SendAsync(new RecordUsage([])));
        Ok(await coordinator.SendAsync(new Tick()));
        var later = coordinator.Run.Copy();
        return (opened, later.Landings[at], Assert.Single(new EngineeringStore(folder).Load().Runs).Landings[at], later);
    }

    [Fact]
    public async Task Opening_a_kept_run_in_full_and_what_happens_in_it_afterwards_make_up_no_record_of_what_a_review_of_what_would_land_was_given()
    {
        using var temp = new TempFolder();
        async Task<(EngineeringLanding Opened, EngineeringLanding Later, EngineeringLanding Kept, EngineeringRun Run)> OpenedAsync(bool bound)
        {
            var (s, run) = AtLanding();
            Ok(s.Apply(run, new RecordLanding(Combined(), [Made(run, CheckPurpose.Landing, "landed", "tree-landed", "e-landed")]), T0));
            var landing = run.Landings[^1];
            ReviewCombined(run, landing);
            EngineeringCombined.Sync(run);
            Assert.Equal((true, ResultLabel.Verified, 1), (landing.Reviewed, landing.Label, landing.CombinedReviews.Count));
            // A file that has the review and not what it was given: nothing in it says which commit, for which branch.
            if (!bound) landing.CombinedReviews.Clear();
            var folder = Path.Combine(temp.Path, bound ? "bound" : "unbound");
            new EngineeringStore(folder).Save(run);
            return await OpenedInFullAsync(folder, 0);
        }

        // The control: kept with it, it counts when the run is opened, afterwards, and as the file has it.
        var whole = await OpenedAsync(bound: true);
        Assert.All(new[] { whole.Opened, whole.Later, whole.Kept }, l => Assert.Equal((CombinedReviewState.Valid, ReviewFact.Clean, true, ResultLabel.Verified, 1), (l.Combined, l.Reviews, l.Reviewed, l.Label, l.CombinedReviews.Count)));
        // Kept without it: nothing is written in for it, when LlamaTree is told it started again or by anything that
        // happens in the run after that. The review counts for nothing, and what it was given is said to be missing.
        var bare = await OpenedAsync(bound: false);
        Assert.All(new[] { bare.Opened, bare.Later, bare.Kept }, l =>
        {
            Assert.Empty(l.CombinedReviews);
            Assert.Equal((CombinedReviewState.None, false, null), (l.Combined, l.Reviewed, l.Label));
            Assert.NotEqual(ReviewFact.Clean, l.Reviews);
            Assert.Equal(EngineeringCombined.BindingMissing, l.CombinedWhy);
            Assert.Contains("what that review was given is missing", EngineeringCombined.Text(l));
            Assert.Contains("That combination is checked, not verified", EngineeringLandings.Combined(l));
        });
        // And a review of it can be asked for again: the one that is recorded stands in nobody's way.
        Assert.Null(EngineeringCombined.WhyNot(bare.Run));
    }

    /// <summary>
    /// A run kept by an earlier LlamaTree: what a check against the branch combined has the result's very files, was
    /// reviewed clean and is kept as verified with the examples "shown" on it, by the result's pass on those files.
    /// The file also has three goes at applying the examples to that combined commit, none of which got to its
    /// files. Opened, the go that is the one to take is called by the rules as they are: the examples are owed to
    /// that commit, so nothing is offered, and so it isn't verified either. What it is called and what is offered
    /// never say different things. A go that another has taken the place of stays as it was kept.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Opening_a_kept_run_calls_what_would_land_by_the_examples_as_they_are_owed_to_it_now_and_never_verified_while_its_command_is_withheld(bool superseded)
    {
        using var temp = new TempFolder();
        var (s, run) = AtLanding();
        var set = new AcceptanceSet(1, AcceptanceKind.Feature, "base", new EvaluatorCommand("python", ["{evaluator}/acceptance.py", "{checkout}"]), [new AcceptanceExample("adjacent", "")], [],
            "e1".PadRight(64, '0'), "x1".PadRight(64, '0'), T0);
        BehaviourEvidence Applied(string commit, string tree, string role, string outcome) => new(set.Version, set.Identity, commit, tree, role, outcome, outcome == BehaviourOutcome.Passed ? 0 : null, null,
            outcome == BehaviourOutcome.Passed ? null : "That commit couldn't be read.", outcome == BehaviourOutcome.Passed ? "log" : null, T0,
            outcome == BehaviourOutcome.Passed ? ExampleReport.AllHeld(set) : null);   // a pass is every example reported as holding
        run.Acceptance.Add(set);
        run.Behaviour.Add(Applied("candidate", "tree-candidate", BehaviourRole.Candidate, BehaviourOutcome.Passed));
        EngineeringBehaviour.Stamp(run);
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(run).Label);   // the control: the examples hold on the result, and it is verified
        // What would land: another commit, the result's very files.
        var combined = Combined();
        combined.Tree = "tree-candidate";
        Ok(s.Apply(run, new RecordLanding(combined, [Made(run, CheckPurpose.Landing, "landed", "tree-candidate", "e-landed")]), T0));
        var first = run.Landings[^1];
        ReviewCombined(run, first);
        Ok(s.Apply(run, new Tick(), T0));
        // The control: never tried on that commit, the result's pass on the same files stands for it, and it is verified and offered.
        Assert.Equal((OriginState.Shown, ResultLabel.Verified, null), (first.Behaviour, first.Label, EngineeringBehaviour.Unheld(run, first)));
        if (superseded)
        {
            Ok(s.Apply(run, new OfferLanding("l2", "candidate", "main", "tip2"), T0.AddMinutes(5)));
            var second = Combined();
            (second.Id, second.Tip, second.Commit, second.Tree) = ("l2", "tip2", "landed2", "tree-landed2");
            Ok(s.Apply(run, new RecordLanding(second, [Made(run, CheckPurpose.Landing, "landed2", "tree-landed2", "e-landed2")]), T0.AddMinutes(5)));
        }
        // As the earlier LlamaTree left the file: the goes that never got to the combined commit's files are in it,
        // and what the go at landing says of the examples and is called is what was said before those counted.
        run.Behaviour.AddRange(Enumerable.Range(0, EngineeringBehaviour.Tries).Select(_ => Applied("landed", "", BehaviourRole.Landing, BehaviourOutcome.Broken)));
        Assert.Equal((OriginState.Shown, ResultLabel.Verified), (first.Behaviour, first.Label));
        var was = JsonSerializer.Serialize(run.Landings[0], EngineeringRun.Json);
        var folder = Path.Combine(temp.Path, superseded ? "earlier" : "latest");
        new EngineeringStore(folder).Save(run);

        var (opened, later, kept, now) = await OpenedInFullAsync(folder, 0);
        if (superseded)
        {
            // History: exactly as it was kept, what it was called included.
            Assert.All(new[] { opened, later, kept }, l => Assert.Equal(was, JsonSerializer.Serialize(l, EngineeringRun.Json)));
            return;
        }
        var offer = EngineeringBoard.Offer(now)!;
        Assert.Contains("couldn't be applied to what would land on your branch (landed): That commit couldn't be read. LlamaTree tried 3 times", offer.Withheld);   // the control: nothing is offered
        Assert.All(new[] { opened, later, kept }, l =>
        {
            Assert.True((l.Label, l.Behaviour) == (null, OriginState.NotShown), $"called {l.Label ?? "nothing"} with the examples {l.Behaviour} on it, while nothing is offered: {offer.Withheld}");
            Assert.Equal((CombinedReviewState.Valid, true), (l.Combined, l.Reviewed));   // its review stands: it is the examples that keep it from verified
            Assert.Contains("the examples you gave for this run aren't shown to hold on it: Version 1 of the examples couldn't be applied to this commit", l.NotVerifiedWhy);
        });
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(now).Label);   // and the run's own result is what it was
    }

    /// <summary>
    /// A run kept by a LlamaTree before examples were reported one by one: what a check against the branch combined
    /// has the result's very files, was reviewed clean and is kept as verified with the examples "shown" on it, by an
    /// evaluator that ended with 0. The file holds no report of that go. Opened, the go is an evaluator that ended
    /// well and reported nothing, so nothing kept as shown by it stays so: not the go at landing that is the one to
    /// take, and not one that another has taken the place of either, which is otherwise left as it was kept.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Opening_a_kept_run_whose_examples_were_shown_by_an_evaluator_that_only_ended_well_leaves_no_go_at_landing_shown_or_verified_by_them(bool superseded)
    {
        using var temp = new TempFolder();
        var (s, run) = AtLanding();
        var set = new AcceptanceSet(1, AcceptanceKind.Feature, "base", new EvaluatorCommand("python", ["{evaluator}/acceptance.py", "{checkout}"]), [new AcceptanceExample("adjacent", ""), new AcceptanceExample("contained", "")], [],
            "e1".PadRight(64, '0'), "x1".PadRight(64, '0'), T0);
        run.Acceptance.Add(set);
        run.Behaviour.Add(new BehaviourEvidence(set.Version, set.Identity, "candidate", "tree-candidate", BehaviourRole.Candidate, BehaviourOutcome.Passed, 0, null, null, "log", T0, ExampleReport.AllHeld(set)));
        EngineeringBehaviour.Stamp(run);
        var combined = Combined();
        combined.Tree = "tree-candidate";
        Ok(s.Apply(run, new RecordLanding(combined, [Made(run, CheckPurpose.Landing, "landed", "tree-candidate", "e-landed")]), T0));
        var first = run.Landings[^1];
        ReviewCombined(run, first);
        Ok(s.Apply(run, new Tick(), T0));
        if (superseded)
        {
            Ok(s.Apply(run, new OfferLanding("l2", "candidate", "main", "tip2"), T0.AddMinutes(5)));
            var second = Combined();
            (second.Id, second.Tip, second.Commit, second.Tree) = ("l2", "tip2", "landed2", "tree-landed2");
            Ok(s.Apply(run, new RecordLanding(second, [Made(run, CheckPurpose.Landing, "landed2", "tree-landed2", "e-landed2")]), T0.AddMinutes(5)));
        }
        // The control: with every example reported as holding it is verified, and opens as it was kept.
        Assert.Equal((OriginState.Shown, ResultLabel.Verified, ResultLabel.Verified), (first.Behaviour, first.Label, ResultDecision.Of(run).Label));
        var reported = Path.Combine(temp.Path, "reported");
        new EngineeringStore(reported).Save(run);
        var (same, _, _, _) = await OpenedInFullAsync(reported, 0);
        Assert.Equal((OriginState.Shown, ResultLabel.Verified), (same.Behaviour, same.Label));

        // As the earlier LlamaTree left it: the go "passed", with nothing of a report.
        var folder = Path.Combine(temp.Path, "kept");
        var store = new EngineeringStore(folder);
        store.Save(run);
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(store.PathOf(run.RunId)))!;
        Assert.Equal("passed", node["behaviour"]![0]!["outcome"]!.GetValue<string>());
        Assert.True(node["behaviour"]![0]!.AsObject().Remove("report"));
        Assert.Equal((OriginState.Shown, ResultLabel.Verified), (node["landings"]![0]!["behaviour"]!.GetValue<string>(), node["landings"]![0]!["label"]!.GetValue<string>()));
        File.WriteAllText(store.PathOf(run.RunId), node.ToJsonString());

        var (opened, later, kept, now) = await OpenedInFullAsync(folder, 0);
        Assert.Equal(BehaviourOutcome.EndedWell, Assert.Single(now.Behaviour).Outcome);
        Assert.All(new[] { opened, later, kept }, l =>
        {
            Assert.True((l.Label, l.Behaviour) == (null, OriginState.NotShown), $"called {l.Label ?? "nothing"} with the examples {l.Behaviour} on it");
            Assert.StartsWith(ExampleTally.Unreported, l.BehaviourWhy);
            Assert.Contains("the examples you gave for this run aren't shown to hold on it: " + ExampleTally.Unreported, l.NotVerifiedWhy);
        });
        Assert.Equal((ResultLabel.ChecksPassed, OriginState.NotShown), (ResultDecision.Of(now).Label, ResultDecision.Of(now).Behaviour));
        Assert.DoesNotContain(now.Landings, l => l.Label == ResultLabel.Verified || l.Behaviour == OriginState.Shown);
        Assert.DoesNotContain(now.Evidence.SelectMany(e => e.Steps ?? []), step => step.Origin?.Behaviour.State == OriginState.Shown);
    }

    [Fact]
    public async Task Opening_a_kept_run_in_full_leaves_what_an_earlier_check_against_the_branch_combined_called_what_it_was_kept_as()
    {
        using var temp = new TempFolder();
        // What a check against the branch combined was reviewed clean and called verified. Its pass is then one the
        // rules as they are read as given by earlier rules: said of that go now, it would be called nothing.
        async Task<(EngineeringLanding Opened, EngineeringLanding Later, EngineeringLanding Kept, EngineeringRun Run, string Was)> OpenedAsync(bool superseded)
        {
            var (s, run) = AtLanding();
            Ok(s.Apply(run, new RecordLanding(Combined(), [Made(run, CheckPurpose.Landing, "landed", "tree-landed", "e-landed")]), T0));
            var first = run.Landings[^1];
            first.Note = EngineeringLandings.Combined(first);   // as a go at landing writes it
            ReviewCombined(run, first);
            Ok(s.Apply(run, new Tick(), T0));
            Assert.Equal((CombinedReviewState.Valid, true, ResultLabel.Verified), (first.Combined, first.Reviewed, first.Label));
            if (superseded)
            {
                // The branch moved again and the result was checked against it again: that go is the one to take from now.
                Ok(s.Apply(run, new OfferLanding("l2", "candidate", "main", "tip2"), T0.AddMinutes(5)));
                var second = Combined();
                (second.Id, second.Tip, second.Commit, second.Tree) = ("l2", "tip2", "landed2", "tree-landed2");
                Ok(s.Apply(run, new RecordLanding(second, [Made(run, CheckPurpose.Landing, "landed2", "tree-landed2", "e-landed2")]), T0.AddMinutes(5)));
                Assert.Equal((2, ResultLabel.Verified), (run.Landings.Count, run.Landings[0].Label));
            }
            run.Evidence.Single(e => e.EvidenceId == "e-landed").PolicyVersion = 3;
            var was = JsonSerializer.Serialize(run.Landings[0], EngineeringRun.Json);
            var folder = Path.Combine(temp.Path, superseded ? "earlier" : "latest");
            new EngineeringStore(folder).Save(run);
            var (opened, later, kept, now) = await OpenedInFullAsync(folder, 0);
            return (opened, later, kept, now, was);
        }

        // The control: while it is the latest go, the one there is something to take from, it is called what it is by the rules as they are.
        var latest = await OpenedAsync(superseded: false);
        Assert.All(new[] { latest.Opened, latest.Later, latest.Kept }, l =>
        {
            Assert.Equal((CombinedReviewState.Valid, true, null), (l.Combined, l.Reviewed, l.Label));
            Assert.Contains("don't show a pass of each of the run's sets of checks", l.NotVerifiedWhy);
        });
        // Once another go has taken its place it is history: opened in full, and with the run going on afterwards, it is
        // exactly as it was kept, what it was called, why, its reviews and its note included.
        var earlier = await OpenedAsync(superseded: true);
        Assert.All(new[] { earlier.Opened, earlier.Later, earlier.Kept }, l =>
        {
            Assert.Equal((ResultLabel.Verified, true, null), (l.Label, l.Reviewed, l.NotVerifiedWhy));
            Assert.Equal(earlier.Was, JsonSerializer.Serialize(l, EngineeringRun.Json));
        });
        var record = EngineeringRecord.Build(earlier.Run, _ => null, T0);
        Assert.Equal((false, null, ResultLabel.Verified), (record["landings"]![0]!["current"]!.GetValue<bool>(), record["landings"]![0]!["label"]?.GetValue<string>(), record["landings"]![0]!["wasCalled"]?.GetValue<string>()));
    }

    [Fact]
    public void What_would_land_isnt_verified_on_a_kept_pass_with_no_steps_in_it_or_beside_a_failure_of_the_same_checks_on_that_commit()
    {
        EngineeringLanding Reviewed(Action<EngineeringRun> kept)
        {
            var (s, run) = AtLanding();
            Ok(s.Apply(run, new RecordLanding(Combined(), [Made(run, CheckPurpose.Landing, "landed", "tree-landed", "e-landed")]), T0));
            var landing = run.Landings[^1];
            ReviewCombined(run, landing);
            kept(run);
            EngineeringCombined.Sync(run);
            return landing;
        }
        EngineeringEvidence Not(EngineeringRun run, string outcome, string commit = "landed", int version = 1)
        {
            var other = Made(run, CheckPurpose.Landing, commit, "tree-landed", "e-other");
            (other.Outcome, other.AttemptId, other.ProfileVersion) = (outcome, "landing:" + run.Landings[^1].Id, version);
            return other;
        }

        // As it was recorded: verified (the control).
        Assert.Equal((true, ResultLabel.Verified), (Reviewed(_ => { }).Reviewed, Reviewed(_ => { }).Label));
        // Kept (by a LlamaTree that took it) with a list of steps that has none: nothing shows what any step did.
        var bare = Reviewed(run => run.Evidence.Single(e => e.EvidenceId == "e-landed").Steps = []);
        Assert.Equal((true, null), (bare.Reviewed, bare.Label));
        Assert.Contains("don't show a pass of each of the run's sets of checks", EngineeringCombined.Text(bare));
        // Kept beside a failure, or a go that couldn't say, of the same checks on that very commit, whichever came first.
        foreach (var outcome in new[] { CheckOutcome.Failed, CheckOutcome.Incomplete })
        {
            Assert.Null(Reviewed(run => run.Evidence.Add(Not(run, outcome))).Label);
            Assert.Null(Reviewed(run => run.Evidence.Insert(0, Not(run, outcome))).Label);
        }
        // A failure for another commit, or by an earlier version of the checks, says nothing of this one.
        Assert.Equal(ResultLabel.Verified, Reviewed(run => run.Evidence.Add(Not(run, CheckOutcome.Failed, commit: "another"))).Label);
        Assert.Equal(ResultLabel.Verified, Reviewed(run => run.Evidence.Add(Not(run, CheckOutcome.Failed, version: 0))).Label);
    }

    [Fact]
    public void A_review_of_what_would_land_by_a_session_whose_guard_was_never_seen_isnt_a_clean_one()
    {
        var (s, run) = AtLanding();
        Ok(s.Apply(run, new RecordLanding(Combined(), [Made(run, CheckPurpose.Landing, "landed", "tree-landed", "e-landed")]), T0));
        var landing = run.Landings[^1];
        landing.Note = EngineeringLandings.Combined(landing);   // as a go at landing writes it
        // A fresh session read that very commit for the branch as it is, and found nothing.
        run.Tasks.Add(new EngineeringTask { Id = "cr", Kind = TaskKind.CombinedReview, Title = "Review combined result", Status = WorkStatus.Accepted, CurrentAttemptId = "cr1", LandingId = landing.Id });
        var go = new EngineeringAttempt { AttemptId = "cr1", TaskId = "cr", Status = AttemptStatus.Accepted, Verdict = EngineeringScheduler.Clean, SessionId = "fresh", InputCommits = ["landed"], Guard = Words, FolderUnchanged = true };
        run.Attempts.Add(go);
        landing.Confirmed = go.AttemptId;
        landing.CombinedReviews.Add(new CombinedReview(go.AttemptId, landing.Commit!, landing.Tree!, landing.Tip, Fresh: true, Finished: true));   // what it was given, as noted when it was given out

        // Its guard seen: clean, and what would land is verified (the control).
        go.Launch = NeverSeen();
        (go.Launch.Confirmed, go.Launch.Ran) = (true, "claude " + Asked);
        EngineeringCombined.Sync(run);
        Assert.Equal((CombinedReviewState.Valid, ReviewFact.Clean, true, ResultLabel.Verified), (landing.Combined, landing.Reviews, landing.Reviewed, landing.Label));
        Assert.Contains("That combination is verified: reviewed as it would land", landing.Note);

        // Kept as given and never seen: found nothing, and not counted as clean. Not reviewed, not verified, and said so.
        go.Launch = NeverSeen();
        EngineeringCombined.Sync(run);
        Assert.Equal((CombinedReviewState.Valid, ReviewFact.GuardMissing, false, null), (landing.Combined, landing.Reviews, landing.Reviewed, landing.Label));
        Assert.Contains("required guard missing", EngineeringBoard.LandingReviews(landing));
        Assert.Contains("That combination is checked, not verified", landing.Note);
        var record = EngineeringRecord.Build(run, _ => null, T0);
        Assert.All(new[] { EngineeringBoard.Page(run).ToJsonString(), LlamaTree.Panels.EngineeringTools.View(run, "lead").ToJsonString(), record.ToJsonString(), EngineeringRecord.Text(record) }, t => Assert.Contains("required guard missing", t));
        Assert.Null(record["landings"]![0]!["label"]);
    }

    [Fact]
    public void A_new_version_of_the_examples_with_the_same_contents_says_nothing_until_it_has_been_applied_itself()
    {
        // The same evaluator and the same examples, kept as a second version: the same identity, another version.
        var (v1, v2) = (Examples(1, "x1"), Examples(2, "x1"));
        Assert.Equal(v1.Identity, v2.Identity);
        foreach (var outcome in new[] { BehaviourOutcome.Passed, BehaviourOutcome.FailedExpectation })
        {
            var under1 = Applied(v1, outcome);
            // Under version 1 it says what it says.
            Assert.Equal(outcome == BehaviourOutcome.Passed ? OriginState.Shown : OriginState.Contradicted, AcceptanceRules.Judge(v1, [under1], "tree-candidate").State);
            // Under version 2 nothing has been applied: what version 1 showed isn't said of it, either way, and it is still to be run.
            var judged = AcceptanceRules.Judge(v2, [under1], "tree-candidate");
            Assert.Equal(OriginState.NotShown, judged.State);
            Assert.Contains("Version 2 of the examples hasn't been applied to this tree.", judged.Why);
            Assert.Contains("An earlier result was made under another version of the examples and isn't counted.", judged.Why);
            Assert.Equal([BehaviourRole.Candidate], judged.Needed);
            // Applied under version 2 itself, it counts.
            var anew = AcceptanceRules.Judge(v2, [under1, Applied(v2, outcome)], "tree-candidate");
            Assert.Equal(outcome == BehaviourOutcome.Passed ? OriginState.Shown : OriginState.Contradicted, anew.State);
        }

        // Through a run: verified with version 1 holding, then given the same again as version 2.
        var (s, run) = AtLanding();
        Ok(s.Apply(run, new RecordLanding(new EngineeringLanding { Id = "l1", Tip = "tip1", Branch = "main", Result = "candidate", ResultTree = "tree-candidate", Commit = "candidate", Tree = "tree-candidate", Outcome = LandingOutcome.AsItIs, At = T0 }, []), T0));
        Ok(s.Apply(run, new KeepAcceptance(v1), T0));
        Ok(s.Apply(run, new RecordBehaviour([Applied(v1, BehaviourOutcome.Passed)]), T0));
        Assert.Equal((ResultLabel.Verified, OriginState.Shown), (ResultDecision.Of(run).Label, ResultDecision.Of(run).Behaviour));
        Ok(s.Apply(run, new KeepAcceptance(v2), T0));
        Assert.Equal((ResultLabel.ChecksPassed, OriginState.NotShown), (ResultDecision.Of(run).Label, ResultDecision.Of(run).Behaviour));
        Assert.Equal(ResultLabel.ChecksPassed, run.Landings[^1].Label);
        Assert.Contains(("candidate", BehaviourRole.Candidate), EngineeringBehaviour.Needed(run));
        Assert.Contains("Made under another version of the examples: not counted.", EngineeringBehaviour.Line(run, run.Behaviour[0]));
        Assert.False(EngineeringBehaviour.Json(run)!["applied"]![0]!["counts"]!.GetValue<bool>());
        Ok(s.Apply(run, new RecordBehaviour([Applied(v2, BehaviourOutcome.Passed)]), T0));
        Assert.Equal((ResultLabel.Verified, OriginState.Shown), (ResultDecision.Of(run).Label, ResultDecision.Of(run).Behaviour));
    }

    [Fact]
    public void Examples_given_after_a_result_was_offered_take_back_what_it_was_called_and_one_it_fails_takes_back_the_offer_until_a_version_holds_on_it()
    {
        // Over, verified, checked against a branch that hasn't moved: the result itself is offered, called verified.
        var (s, run) = AtLanding();
        Ok(s.Apply(run, new RecordLanding(new EngineeringLanding { Id = "l1", Tip = "tip1", Branch = "main", Result = "candidate", ResultTree = "tree-candidate", Commit = "candidate", Tree = "tree-candidate", Outcome = LandingOutcome.AsItIs, At = T0 }, []), T0));
        var take = EngineeringBoard.Take("candidate");
        string?[] Called() => [run.Landings[^1].Label, EngineeringBoard.Page(run)["take"]?["landing"]?["label"]?.GetValue<string>(), EngineeringRecord.Build(run, _ => null, T0)["landings"]![0]!["label"]?.GetValue<string>()];
        string[] Shown() => [EngineeringBoard.Page(run).ToJsonString(), LlamaTree.Panels.EngineeringTools.View(run, "lead").ToJsonString(), EngineeringRecord.Build(run, _ => null, T0).ToJsonString(), EngineeringRecord.Text(EngineeringRecord.Build(run, _ => null, T0)), EngineeringBoard.Panel(run).ToJsonString()];
        Assert.All(Called(), l => Assert.Equal(ResultLabel.Verified, l));
        Assert.Equal(take, EngineeringBoard.Offer(run)!.Command);

        // The person gives examples for the run. Nothing shows yet that they hold on the result: it isn't called
        // verified any more, in the run or in what was kept of the check against the branch. Nothing fails either;
        // and until they have been applied nothing is offered to take (review 4: this expected the command to stay
        // meanwhile, which left it standing for a version that was never applied), so the record, which names a
        // label only for what it offers, says what the check against the branch was called and offers nothing.
        var first = Examples(1, "x1");
        Ok(s.Apply(run, new KeepAcceptance(first), T0));
        Assert.Equal((ResultLabel.ChecksPassed, OriginState.NotShown), (ResultDecision.Of(run).Label, ResultDecision.Of(run).Behaviour));
        Assert.Equal([ResultLabel.ChecksPassed, ResultLabel.ChecksPassed, null], Called());
        Assert.Equal(ResultLabel.ChecksPassed, EngineeringRecord.Build(run, _ => null, T0)["landings"]![0]!["wasCalled"]!.GetValue<string>());
        Assert.Null(EngineeringBoard.Offer(run)!.Command);
        Assert.Contains("Version 1 of the examples you gave for this run hasn't been applied to the result yet", EngineeringBoard.Offer(run)!.Withheld);
        Assert.All(Shown(), t => Assert.DoesNotContain("git merge --ff-only", t));

        // Applied, the result fails one: a known failure. Nothing is offered, with the reason, in every place.
        Ok(s.Apply(run, new RecordBehaviour([Applied(first, BehaviourOutcome.FailedExpectation)]), T0));
        Assert.Equal(OriginState.Contradicted, ResultDecision.Of(run).Behaviour);
        var offer = EngineeringBoard.Offer(run)!;
        Assert.Null(offer.Command);
        Assert.Contains("Version 1 of the examples you gave for this run doesn't hold on the result: The example \"adjacent\" doesn't hold on this tree.", offer.Withheld);
        Assert.All(Shown(), t => Assert.DoesNotContain("git merge --ff-only", t));
        Assert.All(Shown(), t => Assert.Contains("Version 1 of the examples you gave for this run doesn", t));
        Assert.All(Called(), l => Assert.NotEqual(ResultLabel.Verified, l));
        Assert.False(run.Landings[^1].Takeable && EngineeringBoard.Offer(run)!.Current);

        // A new version that holds on it (the control): offered again by the same command, and verified again, since everything else still stands.
        var second = Examples(2, "x2");
        Ok(s.Apply(run, new KeepAcceptance(second), T0));
        Assert.Equal(OriginState.NotShown, ResultDecision.Of(run).Behaviour);   // the failure was under version 1: it says nothing of version 2
        // Nor is anything offered under version 2 before it has been applied itself (review 4; the command used to be back here already).
        Assert.Null(EngineeringBoard.Offer(run)!.Command);
        Assert.Contains("Version 2 of the examples you gave for this run hasn't been applied to the result yet", EngineeringBoard.Offer(run)!.Withheld);
        Ok(s.Apply(run, new RecordBehaviour([Applied(second, BehaviourOutcome.Passed)]), T0));
        Assert.Equal((ResultLabel.Verified, OriginState.Shown), (ResultDecision.Of(run).Label, ResultDecision.Of(run).Behaviour));
        Assert.Equal(take, EngineeringBoard.Offer(run)!.Command);
        Assert.All(Called(), l => Assert.Equal(ResultLabel.Verified, l));
        Assert.Equal(take, EngineeringBoard.Offer(run)!.Command);
        Assert.All(Shown(), t => Assert.Contains(take, t));
    }
}
