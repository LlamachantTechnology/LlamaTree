using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// What a run's result is said to be, worked out in one place (<see cref="ResultDecision"/>), and what a run kept in an
/// earlier format becomes when this LlamaTree opens it: nothing it settled is settled again, nothing it never noted is
/// taken as shown, and the file as it was left is kept beside the new one.
/// </summary>
public class EngineeringDecisionTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private static EngineeringScheduler Scheduler()
    {
        var (n, h) = (0, 0);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    private static CheckProfile Profile(bool tests = true) => new()
    {
        Id = "checks", Name = "Checks",
        Steps = [new CheckStep { Id = "c1", Executable = "dotnet", Arguments = ["test"], Tests = tests, Report = tests ? TestReports.Trx : null, ReportPath = tests ? "TestResults/*.trx" : null }],
    };

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static EngineeringEvidence Passed(EngineeringRun run, string candidate, bool named = true, bool tests = true, bool strict = true) => new()
    {
        EvidenceId = "e-" + candidate, RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1, CandidateCommit = candidate, TreeId = EngineeringBehaviour.TreeOf(run, candidate) ?? "tree-" + candidate, PlanRevision = run.PlanRevision,
        Outcome = CheckOutcome.Passed, BaselineId = run.Preflight?.Id,
        Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = tests, Ran = true, ExitCode = 0, Executed = tests ? 3 : null, Passed = tests ? 3 : null, Failed = tests ? 0 : null,
            Counted = !tests ? null : named ? Counting.Report : Counting.Count, NamesRef = tests && named ? "names1" : null, Outcome = StepOutcome.Passed, Origin = tests && strict ? SeenStrictly.Origin() : null }],
        CountOnly = tests && !named ? true : null,
    };

    /// <summary>A run taken to its end: one piece, combined, checked (<paramref name="evidence"/>), and each reviewer's verdict in.</summary>
    private static EngineeringRun Finished(int reviewers, Func<EngineeringRun, string, EngineeringEvidence>? evidence = null, string verdict = EngineeringScheduler.Clean, bool tests = true)
    {
        var s = Scheduler();
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Checks = [Profile(tests)],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true }, .. Enumerable.Range(1, reviewers).Select(i => new EngineeringRole { Id = "reviewer" + i, Title = "Reviewer " + i, Reviews = true })],
            Preflight = new EngineeringPreflight { Id = "pre1", Checks = [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed }] },
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }), T0));
        // Whatever is under way is taken to its end, until nothing is: the piece, the combining, the checks, the reviews.
        for (var round = 0; round < 20; round++)
        {
            var a = run.Attempts.FirstOrDefault(x => AttemptStatus.Active(x.Status) && x.Status != AttemptStatus.Submitted);
            var handedIn = run.Attempts.FirstOrDefault(x => x.Status == AttemptStatus.Submitted);
            if (handedIn != null) { Ok(run.TaskOf(handedIn.TaskId)!.Kind == TaskKind.Review ? s.Apply(run, new Capture(handedIn.AttemptId, null, Unchanged: true), T0) : WriterHandIn.Record(s, run, handedIn.AttemptId, "commit-" + handedIn.AttemptId, T0)); continue; }
            if (a == null) break;
            var t = run.TaskOf(a.TaskId)!;
            if (t.Kind == TaskKind.Integration) Ok(s.Apply(run, new Capture(a.AttemptId, "candidate1"), T0));
            else if (t.Kind == TaskKind.Verification) Ok(s.Apply(run, new RecordChecks(a.AttemptId, [(evidence ?? ((r, c) => Passed(r, c, tests: tests)))(run, a.InputCommits[0])]), T0));
            else Ok(s.Apply(run, new SubmitResult("s" + round, a.WorkerId, t.Id, t.Kind == TaskKind.Review ? SeenStrictly.Held(a).AttemptId : a.AttemptId, a.HandoffId, "done", t.Kind == TaskKind.Review ? verdict : null), T0));
        }
        return run;
    }

    [Fact]
    public void Checks_that_pass_with_nobody_asked_to_review_are_checks_passed_and_not_verified()
    {
        var run = Finished(reviewers: 0);
        var d = ResultDecision.Of(run);

        // The run is over as before (its sessions are free, its result can be taken): what it is called is the difference.
        Assert.Equal(RunStatus.Verified, EngineeringScheduler.Status(run));
        Assert.True(RunStatus.Over(d.Status));
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.Passed, TestCoverage.Identities, ReviewFact.NotRequested), (d.Label, d.Checks, d.Coverage, d.Reviews));
        Assert.Equal("Checks passed. No review requested", d.Text);
        Assert.Contains(d.Notes, n => n.StartsWith("No review requested"));
        Assert.Equal(("candidate1", "tree-candidate1"), (d.Commit, d.Tree));
        Assert.Equal(["e-candidate1"], d.Evidence);
        Assert.Equal(CheckPolicy.Version, d.PolicyVersion);
    }

    [Fact]
    public void Checks_by_name_and_a_clean_review_of_that_very_commit_are_verified()
    {
        var run = Finished(reviewers: 2);
        var d = ResultDecision.Of(run);

        Assert.Equal((ResultLabel.Verified, ReviewFact.Clean, "Verified"), (d.Label, d.Reviews, d.Text));
        Assert.Equal(2, d.Review.Count);
        Assert.All(d.Review, r => Assert.Equal((ReviewFact.Clean, "candidate1", true), (r.State, r.Reviewed, r.FolderUnchanged)));
        Assert.Empty(d.Exceptions);
    }

    /// <summary>
    /// A finished run whose checks passed with every test by name and whose review was clean, its tests' step kept
    /// with each thing that can be known of where its tests took their code from short of having watched the test
    /// process load the candidate's build.
    /// </summary>
    public static TheoryData<string> Short => new() { OriginGrade.Preview, OriginGrade.Noticed, OriginGrade.TestsOnly, OriginGrade.Unproven };

    private static StepOrigin? Kept(string grade) => grade switch
    {
        // A second process asked where the module is found (Node, Python): a preview.
        OriginGrade.Preview => new StepOrigin(0, "python", true, OriginFact.NotApplicable("Python runs from source: nothing is built."), OriginFact.Shown("3 tests ran."), OriginFact.Shown("The module \"lib\" is found in the copy."), StepOrigin.NoBehaviour),
        // A file broken in a copy changed how the tests came out (a wrapper script that writes or copies a report passes by this).
        OriginGrade.Noticed => new StepOrigin(0, "probe", false, OriginFact.NotApplicable("Nothing is known to be built."), OriginFact.Shown("3 tests ran."), OriginFact.Shown("With lib.py broken in a copy the tests came out differently."), StepOrigin.NoBehaviour),
        // The test process was watched, and all it loaded of the copy is test projects: the application could be anything.
        OriginGrade.TestsOnly => SeenStrictly.Origin() with { Limit = "Every project in the copy is a test project: whatever application code they test was matched to no build." },
        OriginGrade.Strict => SeenStrictly.Origin(),
        // Nothing kept at all (a go from before it was noted, or a result handed in without it).
        _ => null,
    };

    [Theory]
    [MemberData(nameof(Short))]
    public void A_clean_review_of_checks_whose_tests_werent_seen_strictly_to_load_the_candidates_build_is_checks_passed_and_says_why_everywhere(string grade)
    {
        var run = Finished(reviewers: 1, (r, c) => { var e = Passed(r, c); e.Steps![0].Origin = Kept(grade); return e; });
        if (Kept(grade) is { } kept) Assert.Equal(grade, OriginRules.Grade(kept));
        var d = ResultDecision.Of(run);

        // Everything else a verified result has: checks passed by the rules as they are, every test by name, a clean review of that commit.
        Assert.Equal((CheckFact.Passed, TestCoverage.Identities, ReviewFact.Clean), (d.Checks, d.Coverage, d.Reviews));
        // And it isn't one: the honest name below it, with the grade and why.
        Assert.Equal((ResultLabel.ChecksPassed, "Checks passed, not verified", grade), (d.Label, d.Text, d.Origin));
        Assert.Contains("wasn't observed strictly", d.ChecksText);
        var why = Assert.Single(d.Notes, n => n.StartsWith(ResultDecision.NotStrict));
        Assert.Contains("\"dotnet test\"", why);
        Assert.Contains(OriginRules.Short(grade, Kept(grade))!, why);

        // The same in every place the result is named.
        var page = EngineeringBoard.Page(run);
        var view = LlamaTree.Panels.EngineeringTools.View(run, "lead");
        var record = EngineeringRecord.Build(run, _ => null, T0);
        var panel = EngineeringBoard.Panel(run);
        Assert.All(new[] { page["decision"]!, view["decision"]!, record["decision"]! }, n => Assert.Equal((ResultLabel.ChecksPassed, grade, d.OriginWhy), (n["label"]!.GetValue<string>(), n["origin"]!.GetValue<string>(), n["originWhy"]!.GetValue<string>())));
        Assert.False(record["verified"]!.GetValue<bool>());
        Assert.Equal("checks passed, not verified", page["place"]!.GetValue<string>());
        Assert.Equal("Checks passed", panel["badge"]!["text"]!.GetValue<string>());
        Assert.All(new[] { page.ToJsonString(), view.ToJsonString(), record.ToJsonString(), EngineeringRecord.Text(record), panel.ToJsonString() }, t => Assert.Contains(OriginRules.Short(grade, Kept(grade))!, t.Replace("\\u0027", "'")));
        Assert.All(new[] { EngineeringRecord.Text(record), panel.ToJsonString(), view["next"]!.GetValue<string>() }, t => Assert.DoesNotMatch(@"\bVerified\b|(?<!not |[Nn]ot |short of )\bverified\b", t));
    }

    [Fact]
    public void The_same_checks_with_the_test_process_seen_to_load_the_candidates_build_are_verified_and_one_weaker_step_among_several_keeps_them_from_it()
    {
        // The control: strict, and nothing else different.
        var strict = ResultDecision.Of(Finished(reviewers: 1, (r, c) => { var e = Passed(r, c); e.Steps![0].Origin = Kept(OriginGrade.Strict); return e; }));
        Assert.Equal((ResultLabel.Verified, "Verified", OriginGrade.Strict, null), (strict.Label, strict.Text, strict.Origin, strict.OriginWhy));
        Assert.DoesNotContain(strict.Notes, n => n.StartsWith(ResultDecision.NotStrict));
        Assert.Equal("strict", strict.ToJson()["origin"]!.GetValue<string>());

        // Two steps that run tests, one strict and one a preview: the weakest is what the checks are worth, and it is the one named.
        var profile = new CheckProfile
        {
            Id = "checks", Name = "Checks",
            Steps =
            [
                new CheckStep { Id = "c1", Executable = "dotnet", Arguments = ["test"], Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/*.trx" },
                new CheckStep { Id = "c2", Executable = "node", Arguments = ["--test"], Tests = true, Report = TestReports.JUnit, ReportPath = "out/report.junit" },
            ],
        };
        StepEvidence Step(int at, string command, string grade) => new() { Step = at, Command = command, Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 3, Failed = 0, Counted = Counting.Report, NamesRef = "names" + at, Origin = Kept(grade) is { } o ? o with { Step = at } : null };
        var (coverage, origin, why) = ResultDecision.Shown([profile], [new EngineeringEvidence { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed, Steps = [Step(0, "dotnet test", OriginGrade.Strict), Step(1, "node --test", OriginGrade.Preview)] }]);
        Assert.Equal((TestCoverage.Identities, OriginGrade.Preview), (coverage, origin));
        Assert.StartsWith("\"node --test\": ", why);
        // Both strict: strict. A set of checks that runs no tests has no such question, and is commands only (never verified, as before).
        Assert.Equal((TestCoverage.Identities, OriginGrade.Strict, null), ResultDecision.Shown([profile], [new EngineeringEvidence { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed, Steps = [Step(0, "dotnet test", OriginGrade.Strict), Step(1, "node --test", OriginGrade.Strict)] }]));
        Assert.Equal((TestCoverage.Commands, OriginState.NotApplicable, null), ResultDecision.Shown([Profile(tests: false)], [Passed(new EngineeringRun(), "c", tests: false)]));
    }

    [Fact]
    public void Tests_known_by_number_only_or_commands_only_are_said_to_be_that()
    {
        var counted = ResultDecision.Of(Finished(reviewers: 1, (r, c) => Passed(r, c, named: false)));
        Assert.Equal((ResultLabel.ChecksPassed, TestCoverage.Counts, ReviewFact.Clean), (counted.Label, counted.Coverage, counted.Reviews));
        Assert.Equal("Checks passed, not verified", counted.Text);
        Assert.Contains(counted.Notes, n => n.Contains("how many ran, not which"));

        var commands = ResultDecision.Of(Finished(reviewers: 1, tests: false));
        Assert.Equal((ResultLabel.ChecksPassed, TestCoverage.Commands), (commands.Label, commands.Coverage));
        Assert.Contains(commands.Notes, n => n.Contains("commands that ended well"));
    }

    [Fact]
    public void A_finding_the_person_accepted_stays_a_finding_that_was_waived_with_its_reason()
    {
        var run = Finished(reviewers: 1, verdict: EngineeringScheduler.Findings);
        // Mending is tried first, twice, by the run's own limit; each mended candidate is found wanting again.
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(run));
        Assert.Equal((ResultLabel.None, ReviewFact.Findings), (ResultDecision.Of(run).Label, ResultDecision.Of(run).Reviews));

        var review = run.Tasks.Single(t => t.Kind == TaskKind.Review);
        Ok(Scheduler().Apply(run, new AcceptException(review.Id, "A naming matter, for later.", DecisionBinding.Of(run, review)), T0));
        var d = ResultDecision.Of(run);

        Assert.Equal((ResultLabel.Accepted, ReviewFact.Waived, CheckFact.Passed), (d.Label, d.Reviews, d.Checks));
        Assert.Equal("Not verified: accepted as it is", d.Text);
        Assert.Equal("A naming matter, for later.", Assert.Single(d.Exceptions).Reason);
        Assert.Equal((ReviewFact.Waived, "A naming matter, for later."), (d.Review[0].State, d.Review[0].Reason));
    }

    [Fact]
    public void A_failed_check_the_person_accepted_is_still_shown_as_failed()
    {
        var run = Finished(reviewers: 0, (r, c) => { var e = Passed(r, c); (e.Outcome, e.Note) = (CheckOutcome.ExistingFailure, "fails as before"); return e; });
        var checks = run.Tasks.Single(t => t.Kind == TaskKind.Verification);
        Assert.Equal(WorkStatus.Failed, checks.Status);
        Ok(Scheduler().Apply(run, new AcceptException(checks.Id, "Known, tracked elsewhere.", DecisionBinding.Of(run, checks)), T0));

        var d = ResultDecision.Of(run);
        Assert.Equal(RunStatus.AcceptedWithException, d.Status);
        Assert.Equal((ResultLabel.Accepted, CheckFact.Failed), (d.Label, d.Checks));
        Assert.Equal(TaskKind.Verification, Assert.Single(d.Exceptions).Kind);
    }

    [Fact]
    public void A_review_of_another_commit_than_the_result_is_stale_and_not_clean()
    {
        var run = Finished(reviewers: 1);
        run.Attempt(run.Tasks.Single(t => t.Kind == TaskKind.Review).CurrentAttemptId)!.InputCommits = ["an-earlier-candidate"];

        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.Stale), (d.Label, d.Reviews));
        Assert.Contains(d.Notes, n => n.Contains("earlier commit"));
    }

    [Fact]
    public void The_window_is_given_the_same_decision()
    {
        var run = Finished(reviewers: 0);
        var page = EngineeringBoard.Page(run)["decision"]!.AsObject();
        Assert.Equal(ResultDecision.Of(run).ToJson().ToJsonString(), page.ToJsonString());
        Assert.Equal("checksPassed", (string?)page["label"]);
    }

    // ---------------------------------------------------------------- a run kept in an earlier format

    /// <summary>A finished run as a LlamaTree writing format 2 left it on disk.</summary>
    private static (EngineeringStore Store, string Path, string Was) Kept(TempFolder temp, EngineeringRun run)
    {
        var store = new EngineeringStore(temp.Path);
        var node = JsonSerializer.SerializeToNode(run, EngineeringRun.Json)!.AsObject();
        node["schemaVersion"] = 2;
        node.Remove("upgradedFrom");
        foreach (var e in node["evidence"]!.AsArray()) e!.AsObject().Remove("policyVersion");
        foreach (var p in node["preflight"]!["checks"]!.AsArray()) p!.AsObject().Remove("policyVersion");
        foreach (var o in node["operations"]!.AsArray()) foreach (var gone in new[] { "planRevision", "taskId", "inputCommit" }) o!.AsObject().Remove(gone);
        var path = store.PathOf(run.RunId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var was = node.ToJsonString();
        File.WriteAllText(path, was);
        return (store, path, was);
    }

    [Fact]
    public void A_finished_run_in_the_format_before_keeps_its_history_and_its_pass_is_said_to_be_by_earlier_rules()
    {
        using var temp = new TempFolder();
        var (store, path, was) = Kept(temp, Finished(reviewers: 1));

        var (runs, problems) = store.Load();
        var run = Assert.Single(runs);
        Assert.Empty(problems);

        // Opening it writes nothing, and what it settled stands: over, its result takeable, its tasks as they were.
        Assert.Equal(was, File.ReadAllText(path));
        Assert.Equal((2, 2), (run.SchemaVersion, run.UpgradedFrom));
        Assert.Equal(RunStatus.Verified, EngineeringScheduler.Status(run));
        Assert.All(run.Tasks, t => Assert.Equal(WorkStatus.Accepted, t.Status));
        // Its pass isn't taken as one by today's rules, and isn't thrown away either.
        Assert.Equal(1, Assert.Single(run.Evidence).PolicyVersion);
        // Neither are the checks as it tried them on the starting commit: kept as they were, and marked as read by earlier rules.
        Assert.Equal(("pre1", 1, CheckOutcome.Passed), (run.Preflight!.Id, Assert.Single(run.Preflight.Checks).PolicyVersion, run.Preflight.Checks[0].Outcome));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, TestCoverage.Unknown, 1), (d.Label, d.Checks, d.Coverage, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        Assert.Contains(d.Notes, n => n.Contains("format 2"));
        // A run that is over isn't checked again by itself: its result stands as it was given.
        Assert.Equal("over", new EngineeringScheduler().Apply(run, new Recheck(run.Tasks.Single(t => t.Kind == TaskKind.Verification).Id), T0).Code);
    }

    [Fact]
    public void The_first_save_in_this_format_puts_the_file_as_it_was_beside_it_once()
    {
        using var temp = new TempFolder();
        var (store, path, was) = Kept(temp, Finished(reviewers: 1));
        var aside = Path.Combine(Path.GetDirectoryName(path)!, "run.v2.json");
        var run = Assert.Single(store.Load().Runs);

        store.Save(run);
        Assert.Equal(was, File.ReadAllText(aside));
        Assert.Equal(EngineeringRun.CurrentSchema, JsonNode.Parse(File.ReadAllText(path))!["schemaVersion"]!.GetValue<int>());

        // Opened and saved again: it is still marked as begun in format 2, its pass still by earlier rules, and the copy as it was.
        var again = Assert.Single(store.Load().Runs);
        Assert.Equal((EngineeringRun.CurrentSchema, 2, 1, 1), (again.SchemaVersion, again.UpgradedFrom, again.Evidence[0].PolicyVersion, again.Preflight!.Checks[0].PolicyVersion));
        again.Goal = "changed";
        store.Save(again);
        Assert.Equal(was, File.ReadAllText(aside));
        Assert.Equal(CheckFact.EarlierRules, ResultDecision.Of(Assert.Single(store.Load().Runs)).Checks);
    }

    [Fact]
    public void Unfinished_checks_that_passed_by_earlier_rules_are_to_be_run_again()
    {
        using var temp = new TempFolder();
        // Checks passed, a review still to come: the run isn't over.
        var live = Finished(reviewers: 1);
        var review = live.Tasks.Single(t => t.Kind == TaskKind.Review);
        (review.Status, live.Attempt(review.CurrentAttemptId)!.Status) = (WorkStatus.Running, AttemptStatus.Running);
        var (store, _, _) = Kept(temp, live);
        var run = Assert.Single(store.Load().Runs);
        var checks = run.Tasks.Single(t => t.Kind == TaskKind.Verification);

        Assert.True(EngineeringScheduler.OnEarlierRules(run, checks));
        Ok(Scheduler().Apply(run, new Recheck(checks.Id), T0));
        // Run again by today's rules, on the same candidate; the earlier result is kept, as what it was.
        Assert.Equal(WorkStatus.Running, checks.Status);
        Assert.Equal(1, Assert.Single(run.Evidence).PolicyVersion);
        var op = Assert.Single(run.Operations, o => o.State == EngineeringOperation.PendingState && o.Kind == EngineeringOperation.Verify && o.AttemptId == checks.CurrentAttemptId);
        Assert.Equal((run.PlanRevision, checks.Id, "candidate1"), (op.PlanRevision, op.TaskId, op.InputCommit));

        // A pass by today's rules is not one to run again.
        var today = Finished(reviewers: 1);
        Assert.False(EngineeringScheduler.OnEarlierRules(today, today.Tasks.Single(t => t.Kind == TaskKind.Verification)));
    }

    /// <summary>The run's result offered unchanged, as a go at landing kept it when the result was called verified.</summary>
    private static EngineeringLanding KeptAsVerified(EngineeringRun run)
    {
        var tree = EngineeringBehaviour.TreeOf(run, "candidate1") ?? "tree-candidate1";
        return new EngineeringLanding
        {
            Id = "land1", State = EngineeringLanding.Done, PlanRevision = run.PlanRevision, Tip = "base", Branch = "main", Commit = "candidate1", Tree = tree, Result = "candidate1", ResultTree = tree,
            Outcome = LandingOutcome.AsItIs, Reviewed = true, Reviews = ReviewFact.Clean, Checks = CheckFact.Passed, Label = ResultLabel.Verified, At = T0,
            Note = "Your branch hasn't moved from what the result builds on, so the result itself is what lands, unchanged. That it is the same commit says only that: what the run showed of it stands as it was. Verified. Checks: passed, with every test known by name. Reviews: clean.",
        };
    }

    /// <summary>Nothing that names the result or what would land calls it verified, in any place it is shown; and the go at landing is still the one to take.</summary>
    private static void NowhereVerified(EngineeringRun run)
    {
        var page = EngineeringBoard.Page(run);
        var view = LlamaTree.Panels.EngineeringTools.View(run, "lead");
        var record = EngineeringRecord.Build(run, _ => null, T0);
        var panel = EngineeringBoard.Panel(run);
        var landing = record["landings"]![0]!;
        Assert.Equal((true, ResultLabel.ChecksPassed, null), (landing["current"]!.GetValue<bool>(), landing["label"]?.GetValue<string>(), landing["wasCalled"]?.GetValue<string>()));
        Assert.Equal(ResultLabel.ChecksPassed, Assert.Single(run.Landings).Label);
        Assert.All(new[] { page.ToJsonString(), view.ToJsonString(), record.ToJsonString(), panel.ToJsonString() }, t => Assert.DoesNotContain("\"label\":\"verified\"", t));
        Assert.All(new[] { page.ToJsonString(), view.ToJsonString(), record.ToJsonString(), EngineeringRecord.Text(record), panel.ToJsonString() },
            t => Assert.DoesNotMatch(@"\bVerified\b|(?<!not |[Nn]ot |short of |be |called |isn't |asks?\W+)\bverified\b", t.Replace("\\u0027", "'").Replace("\\u0022", "\"").Replace("\"verified\":false", "")));
        Assert.Contains("Called " + ResultLabel.ChecksPassed, EngineeringRecord.Text(record));
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_3_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // As 4d2ed83 kept it where every project in the copy was a test project: build, tests and load all shown, and
        // nothing that limits it (the limit wasn't noted yet). Reviewed clean and called verified, the landing too.
        var kept = Finished(reviewers: 1, (r, c) => { var e = Passed(r, c); e.Steps![0].Origin = SeenStrictly.Origin() with { Build = OriginFact.Shown("Suite.Tests.dll (bbbbbbbbbbbb) was built in the copy."), Loaded = OriginFact.Shown("The test process loaded Suite.Tests.dll (bbbbbbbbbbbb), the same contents as the build in the copy.") }; return e; });
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (3, 3);
        Assert.Null(kept.Evidence.Single().Steps![0].Origin!.Limit);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        // Kept as it was, number and all; and read as every pass by earlier rules is.
        Assert.Equal((EngineeringRun.CurrentSchema, null, 3, 3), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 3), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        // What would land unchanged is called what the result is called now, wherever it is shown.
        NowhereVerified(run);
        // While a review is still to come its checks are to be run again, as for any earlier rules.
        var review = run.Tasks.Single(t => t.Kind == TaskKind.Review);
        (review.Status, run.Attempt(review.CurrentAttemptId)!.Status) = (WorkStatus.Running, AttemptStatus.Running);
        Assert.True(EngineeringScheduler.OnEarlierRules(run, run.Tasks.Single(t => t.Kind == TaskKind.Verification)));
    }

    [Fact]
    public void A_result_offered_unchanged_that_was_kept_as_verified_on_a_script_is_called_what_the_result_is_called_now_when_opened_again()
    {
        using var temp = new TempFolder();
        // A run whose check is a script, kept when a file broken in a copy was enough to call it verified: its checks
        // are read by the rules as they are (the number says so), the run keeps no examples, and the go at landing
        // kept "verified" for the result offered unchanged.
        var kept = Finished(reviewers: 1, (r, c) => { var e = Passed(r, c); e.Steps![0].Origin = Kept(OriginGrade.Noticed); return e; });
        kept.Landings.Add(KeptAsVerified(kept));
        Assert.Empty(kept.Acceptance);
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.Passed, OriginGrade.Noticed), (d.Label, d.Checks, d.Origin));
        NowhereVerified(run);
        Assert.Contains("Checks passed, not verified", Assert.Single(run.Landings).Note);
        Assert.DoesNotContain("Verified. Checks", Assert.Single(run.Landings).Note);

        // The control: the same kept run with tests seen strictly is verified, and so is what lands unchanged.
        var strict = Finished(reviewers: 1);
        strict.Landings.Add(KeptAsVerified(strict));
        new EngineeringStore(Path.Combine(temp.Path, "strict")).Save(strict);
        var again = Assert.Single(new EngineeringStore(Path.Combine(temp.Path, "strict")).Load().Runs);
        Assert.Equal((ResultLabel.Verified, ResultLabel.Verified), (ResultDecision.Of(again).Label, Assert.Single(again.Landings).Label));
        Assert.Equal(ResultLabel.Verified, EngineeringRecord.Build(again, _ => null, T0)["landings"]![0]!["label"]!.GetValue<string>());
        Assert.Contains("Verified. Checks", Assert.Single(again.Landings).Note);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_4_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 4 a step could be strict with the application never loaded: where the work changed only a file the
        // application compiles from outside its folder with "test" among its name's letters, or a text file or a
        // picture in its folder. Nothing kept tells such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (4, 4);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 4, 4), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 4), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_5_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 5 a step could be strict with the application never loaded: where a project was passed over as the
        // tests' own for a test framework's package or for another project's file of the same name, or where an item
        // that couldn't be read, or nothing at all, stood between a changed file and the project that builds it in.
        // Nothing kept tells such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (5, 5);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 5, 5), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 5), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_6_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 6 a step could be strict with the application never loaded: where another process than the tests'
        // had loaded it, where a file the runner named lay in the application's folder and was the tests' build, and
        // where a project file was read by pattern and an item, a declaration or a folder was missed for how it was
        // written. Nothing kept tells such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (6, 6);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 6, 6), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 6), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_7_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 7 a step could be strict with the application never loaded: where a Copy task's source or an item of the
        // copy's own kind was passed over though its file was written outright, where a property was taken as the project's
        // file gives it though a reference to the project gives it another value, and where a kind the compiler takes
        // directly wasn't known for one. Nothing kept tells such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (7, 7);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 7, 7), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 7), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_8_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 8 a step could be strict with the application never loaded: where an item written through a property of
        // the copy's own was passed over because the command line might give that property, where a path climbed out of the
        // copy and came back in, where a reference's HintPath or a referred project in a folder not gone into was not read,
        // and where an older build staged under another folder named obj was taken for the application's. Nothing kept
        // tells such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (8, 8);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 8, 8), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 8), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_9_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 9 a step could be strict with the application never loaded: where a property the command line gave was
        // read by that value alone though the application was built with its own, where the tests ran on a build made
        // before, where a referred project was written through a transform, where an item depended on two files under two
        // conditions, and where an older build staged in the application's own obj was taken for its build. Nothing kept
        // tells such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (9, 9);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 9, 9), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 9), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_10_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 10 a step could be strict with the application never loaded where a file was written through
        // "$(ProjectDir)": it was read as the project's own folder though an earlier build that the tests ran on had been
        // given another, or by the given folder alone though the application was built with its own. Nothing kept tells
        // such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (10, 10);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 10, 10), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 10), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_11_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 11 a step could be strict with the application never loaded where a reference to a property was written
        // with spaces ("$( Shared )") or a value ended with one, both read as if written without; or where an earlier step
        // of the check had sent another project's build of the same name into the application's obj. Nothing kept tells
        // such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (11, 11);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 11, 11), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 11), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_12_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 12 a step could be strict with the application never loaded where another project whose file is called the
        // same had sent its build into the application's obj by a way that wasn't recognised ("FileBasedAppArtifactsPath",
        // a configuration written as a path), or, off Windows, where a folder's name held a backslash and was read as two.
        // Nothing kept tells such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (12, 12);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 12, 12), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 12), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_13_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 13 a step could be strict with the application never loaded where another project that builds an assembly
        // of the same name, its file called otherwise, had sent a copy of its output over the application's build: the
        // application's own list still named the path. Nothing kept tells such a step from another, so each is read as
        // earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (13, 13);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 13, 13), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 13), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_14_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 14 a step could be strict with the application never loaded where a build file of the copy put another
        // file of the application's assembly's name over its build: an older one the commit holds under the application's
        // folder, a file called so as it is copied, a Copy task's destination. Nothing kept tells such a step from another,
        // so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (14, 14);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 14, 14), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 14), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_15_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 15 a step could be strict on an uncertain build: a file copied over the application's build and then referred to
        // was taken for its output, a file of the name the commit held in a folder that isn't gone into wasn't asked after, a
        // name written inside an expression wasn't seen, and an uncertain build loaded where the work changed only tests
        // counted. Nothing kept tells such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (15, 15);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 15, 15), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 15), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_16_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 16 a step could be strict where a name was written with "%2E" on a command line, where a project the commit
        // held in a folder that isn't gone into copied over the application's build, where the test process loaded a file of
        // another spelling of an uncertain name, where two projects' names differed only by case off Windows, and where the
        // environment gave AssemblyName to tests run on builds made before. Nothing kept tells such a step from another.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (16, 16);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 16, 16), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 16), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_17_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 17 a step could be strict where the test process loaded a stale file under another spelling of the application's
        // name, where one of two projects of a name was credited by its contents, and where a solution named a project in a way
        // that wasn't read. Nothing kept tells such a step from another, so each is read as earlier rules' is.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (17, 17);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 17, 17), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 17), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_18_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 18 a step could be strict where its output wasn't kept whole and the names its runner gave were left out, where a
        // solution with bare carriage returns read as naming no project, or where nothing was asked of the work and a build file
        // wasn't read: nothing kept with it tells, so it is read as earlier rules' are.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (18, 18);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 18, 18), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 18), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_19_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 19 a step could be strict where a process's trace stopped short or held nothing, where a test file the runner named
        // was seen in no process, or where the runner named a file outside the copy and a second reading of its output was the
        // one that counted: nothing kept with it tells, so it is read as earlier rules' are.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (19, 19);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 19, 19), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 19), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_20_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 20 a step could be strict where one process seen stood for two test files of a name the runner named, where a part
        // of a path a process wrote was taken for the path, or where another process of the step loaded an older build of the
        // application: nothing kept with it tells, so it is read as earlier rules' are.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (20, 20);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 20, 20), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 20), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_21_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 21 a step could be strict where what two named test files hold was asked more than once and read differently each
        // time, so that one process seen answered for both: nothing kept with it tells, so it is read as earlier rules' are.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (21, 21);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 21, 21), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 21), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    [Fact]
    public void A_result_kept_by_the_rules_of_version_22_whose_tests_were_called_strict_then_is_a_pass_by_earlier_rules_and_not_verified_when_opened_again()
    {
        using var temp = new TempFolder();
        // Under 22 a step could be strict where a build file took a variable the runner itself gives the step as a property, and
        // the reader settled on the file's own default: nothing kept with it tells, so it is read as earlier rules' are.
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(reviewers: 1)).Label);
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (22, 22);
        kept.Landings.Add(KeptAsVerified(kept));
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        Assert.Equal((EngineeringRun.CurrentSchema, null, 22, 22), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 22), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        NowhereVerified(run);
    }

    /// <summary>
    /// Runs kept under rules version 24 before the examples' failures were compared whole, by name: as that
    /// LlamaTree left them on disk, with the verdict it kept (it compared the first failed name on each side, and
    /// named the first only). Each is one the comparison now words or decides differently. Opened: nothing becomes
    /// shown or verified that wasn't; one kept as shown stays so only where every example is reported as held on the
    /// result; and what is said of the result in the window, to the lead and in both forms of the record is what the
    /// comparison comes to now. Where a sentence is shown as it was kept, that is said here: the fact kept with the
    /// step of the checks' go (it is lowered when it was kept as shown and isn't; one kept as less is left as kept).
    /// </summary>
    [Theory]
    // A refactor whose starting commit fails "A" and whose result fails "A" and "B": kept as not shown, "B" never named.
    [InlineData("refactor", "A,B,C", "failed A;held B;held C", "failed A;failed B;held C", "not-shown", "The example \"A\" doesn't hold on the commit the run started from, so it doesn't describe behaviour to keep. Change the examples (a new version), or call the work a bug fix.", "contradicted", "The example \"B\" doesn't hold on this tree. It held on the commit the run started from.")]
    [InlineData("refactor", "B,A,C", "failed A;held B;held C", "failed A;failed B;held C", "contradicted", "The example \"B\" doesn't hold on this tree.", "contradicted", "The example \"B\" doesn't hold on this tree. It held on the commit the run started from.")]
    // A refactor whose starting commit fails "A" and "B" and whose result fails "B": kept as contradicted by "B", or as not shown naming one.
    [InlineData("refactor", "A,B,C", "failed A;failed B;held C", "held A;failed B;held C", "contradicted", "The example \"B\" doesn't hold on this tree.", "not-shown", "The examples \"A\", \"B\" don't hold on the commit the run started from, so they don't describe behaviour to keep. Change the examples (a new version), or call the work a bug fix.")]
    [InlineData("refactor", "B,A,C", "failed A;failed B;held C", "held A;failed B;held C", "not-shown", "The example \"B\" doesn't hold on the commit the run started from, so it doesn't describe behaviour to keep. Change the examples (a new version), or call the work a bug fix.", "not-shown", "The examples \"A\", \"B\" don't hold on the commit the run started from, so they don't describe behaviour to keep. Change the examples (a new version), or call the work a bug fix.")]
    // The starting commit's go printed "A" and reported nothing; the result reported "A" and "B" as failing.
    [InlineData("refactor", "A,B,C", "printed A", "failed A;failed B;held C", "not-shown", "The example \"A\" doesn't hold on the commit the run started from, so it doesn't describe behaviour to keep. Change the examples (a new version), or call the work a bug fix.", "contradicted", "The example \"B\" doesn't hold on this tree. Nothing says whether it held on the commit the run started from: the evaluator there said nothing of it.")]
    // A bug fix whose starting commit fails "A" and "B": the result still failing "B" (contradicted then and now), and holding (shown, verified, both named now).
    [InlineData("bug-fix", "A,B,C", "failed A;failed B;held C", "held A;failed B;held C", "contradicted", "The example \"B\" doesn't hold on this tree.", "contradicted", "The example \"B\" doesn't hold on this tree.")]
    [InlineData("bug-fix", "A,B,C", "failed A;failed B;held C", "held A;held B;held C", "shown", "All 3 kept examples hold on this tree, and \"A\" didn't on the commit the run started from: the behaviour asked for is there now and wasn't before.", "shown", "All 3 kept examples hold on this tree, and \"A\", \"B\" didn't on the commit the run started from: the behaviour asked for is there now and wasn't before.")]
    // A file that calls the examples shown, and the result verified, though the result's go reported one as failing: never one LlamaTree wrote, and it doesn't open so.
    [InlineData("refactor", "A,B,C", "failed A;held B;held C", "failed A;failed B;held C", "shown", "All 3 kept examples hold on this tree and on the commit the run started from: the behaviour is kept.", "contradicted", "The example \"B\" doesn't hold on this tree. It held on the commit the run started from.")]
    [InlineData("feature", "A,B,C", "", "failed A;failed B;held C", "shown", "All 3 kept examples hold on this tree.", "contradicted", "The examples \"A\", \"B\" don't hold on this tree.")]
    public void A_run_kept_under_24_with_a_verdict_the_comparison_by_name_words_or_decides_differently_opens_with_nothing_shown_or_verified_that_wasnt(
        string kind, string declared, string onBase, string onResult, string keptState, string keptWhy, string nowState, string nowWhy)
    {
        using var temp = new TempFolder();
        var run = Finished(reviewers: 1);
        var set = new AcceptanceSet(1, kind, "base", new EvaluatorCommand("dotnet", ["{evaluator}/accept.dll", "{checkout}", "{report}"]), [.. declared.Split(',').Select(n => new AcceptanceExample(n, ""))], [], "e1".PadRight(64, '0'), "x1".PadRight(64, '0'), T0);
        run.Acceptance.Add(set);
        var tree = EngineeringBehaviour.TreeOf(run, "candidate1")!;
        BehaviourEvidence Go(string said, string role, string commit, string ofTree)
        {
            var printed = said.StartsWith("printed ", StringComparison.Ordinal);
            var report = printed ? null : ExampleReports.Parse([.. set.Examples.Select(e => e.Name)], System.Text.Encoding.UTF8.GetBytes("llamatree-examples 1\n" + said.Replace(';', '\n') + "\n"));
            var ran = new ProcessRan(printed || said.Contains("failed") ? 1 : 0, printed ? $"AssertionError: {said[8..]}\n" : "");
            var (outcome, example, message) = EvaluatorRunner.Classify(set, ran, report);
            return new BehaviourEvidence(1, set.Identity, commit, ofTree, role, outcome, ran.ExitCode, example, message, "log", T0, report);
        }
        if (onBase.Length > 0) run.Behaviour.Add(Go(onBase, BehaviourRole.Base, "base", "tree-base"));
        run.Behaviour.Add(Go(onResult, BehaviourRole.Candidate, "candidate1", tree));
        EngineeringBehaviour.Stamp(run);
        run.Landings.Add(KeptAsVerified(run));
        EngineeringBehaviour.Stamp(run);
        // By the comparison as it is: what it comes to now.
        Assert.Equal((nowState, nowWhy), (ResultDecision.Of(run).Behaviour, ResultDecision.Of(run).BehaviourWhy));
        var held = run.Behaviour[^1].Report is { Whole: true, Failed.Count: 0 };
        Assert.Equal(held, nowState == OriginState.Shown);

        // As it was left on disk: the verdict kept with the go at landing and with the step of the checks' go, in the words of then, and the label that went with it.
        var store = new EngineeringStore(Path.Combine(temp.Path, "kept"));
        store.Save(run);
        var path = store.PathOf(run.RunId);
        var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var landing = node["landings"]![0]!.AsObject();
        (landing["behaviour"], landing["behaviourWhy"], landing["label"]) = (keptState, keptWhy, keptState == OriginState.Shown ? ResultLabel.Verified : ResultLabel.ChecksPassed);
        var steps = node["evidence"]![0]!["steps"]!.AsArray().Where(st => st!["origin"] != null).ToList();
        Assert.NotEmpty(steps);
        foreach (var st in steps) (st!["origin"]!["behaviour"]!["state"], st["origin"]!["behaviour"]!["why"]) = (keptState, keptWhy);
        Assert.Equal(24, node["evidence"]![0]!["policyVersion"]!.GetValue<int>());
        File.WriteAllText(path, node.ToJsonString());
        var opened = Assert.Single(store.Load().Runs);

        // Nothing is shown or verified that wasn't; and shown only with every example reported as held on the result.
        var d = ResultDecision.Of(opened);
        Assert.Equal((nowState, nowWhy), (d.Behaviour, d.BehaviourWhy));
        Assert.Equal(held && keptState == OriginState.Shown ? ResultLabel.Verified : ResultLabel.ChecksPassed, d.Label);
        var kept = Assert.Single(opened.Landings);
        Assert.Equal((nowState, nowWhy, d.Label), (kept.Behaviour, kept.BehaviourWhy, kept.Label));
        var facts = opened.Evidence.Single().Steps!.Where(st => st.Origin != null).Select(st => st.Origin!.Behaviour).ToList();
        Assert.All(facts, fact => Assert.True(!AcceptanceRules.Shown(fact.State) || held, $"a step's fact: {fact.State}: {fact.Why}"));
        // The step's fact: said as the comparison says it now where it was kept as shown and isn't; else as it was kept.
        Assert.All(facts, fact => Assert.Equal(keptState == OriginState.Shown && !held ? (nowState, nowWhy) : (keptState, keptWhy), (fact.State, fact.Why)));
        if (!held) NowhereVerified(opened);

        // What is said of the result, in each place: the comparison's verdict now, in the same words; the kept sentence is nowhere said of the result.
        var (page, view, record) = (EngineeringBoard.Page(opened), LlamaTree.Panels.EngineeringTools.View(opened, "lead"), EngineeringRecord.Build(opened, _ => null, T0));
        Assert.All(new[] { page, view, record }, shown => Assert.Equal((nowState, nowWhy), (shown["acceptance"]!["state"]!.GetValue<string>(), shown["acceptance"]!["said"]!.GetValue<string>())));
        Assert.All(new[] { page, view, record }, shown => Assert.Equal((nowState, nowWhy), (shown["decision"]!["behaviour"]!.GetValue<string>(), shown["decision"]!["behaviourWhy"]!.GetValue<string>())));
        Assert.Contains(nowWhy, EngineeringRecord.Text(record));
        if (keptWhy != nowWhy && !nowWhy.StartsWith(keptWhy, StringComparison.Ordinal))
        {
            var stale = new[] { page.ToJsonString(), view.ToJsonString(), record.ToJsonString(), EngineeringRecord.Text(record), EngineeringBoard.Panel(opened).ToJsonString() }.Select(t => t.Replace("\\u0022", "\"").Replace("\\\"", "\"")).ToList();
            var where = string.Join(", ", new[] { "page", "view", "record.json", "record.md", "panel" }.Where((_, i) => stale[i].Contains(keptWhy)));
            Assert.Equal(keptState == OriginState.Shown ? "" : "STALE-WHERE", where);
        }
    }

    /// <summary>
    /// A run verified on the person's examples under rules version 23, as that LlamaTree left it on disk: the
    /// evaluator ended with 0, which was every example holding then, and nothing was kept of which examples it tried.
    /// Opened, that go is an evaluator that ended well and reported nothing, by what the file holds of it; the
    /// examples are not shown, and the result is verified nowhere, though the file calls it so in every place. That
    /// holds by the shape of what was kept alone, with the checks' own pass by the rules as they are; and with the
    /// checks under 23 too, it is a pass by earlier rules besides. A run with no examples under 23 is read as every
    /// earlier number's is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_result_verified_on_examples_under_version_23_by_an_evaluator_that_only_ended_well_opens_with_them_not_shown_and_is_not_verified(bool checksUnder23)
    {
        using var temp = new TempFolder();
        static EngineeringRun WithExamples()
        {
            var run = Finished(reviewers: 1);
            var set = new AcceptanceSet(1, AcceptanceKind.Feature, "base", new EvaluatorCommand("python", ["{evaluator}/accept.py", "{checkout}"]), [new AcceptanceExample("adjacent", ""), new AcceptanceExample("contained", "")], [],
                "e1".PadRight(64, '0'), "x1".PadRight(64, '0'), T0);
            run.Acceptance.Add(set);
            run.Behaviour.Add(new BehaviourEvidence(1, set.Identity, "candidate1", EngineeringBehaviour.TreeOf(run, "candidate1")!, BehaviourRole.Candidate, BehaviourOutcome.Passed, 0, null, null, "log", T0, ExampleReport.AllHeld(set)));
            EngineeringBehaviour.Stamp(run);
            run.Landings.Add(KeptAsVerified(run));
            EngineeringBehaviour.Stamp(run);
            return run;
        }
        // The control: with every example reported as holding it is verified, the examples shown, and it opens so.
        var reported = WithExamples();
        Assert.Equal((ResultLabel.Verified, OriginState.Shown, OriginState.Shown, OriginState.Shown), (ResultDecision.Of(reported).Label, ResultDecision.Of(reported).Behaviour, reported.Landings[0].Behaviour, reported.Evidence.Single().Steps![0].Origin!.Behaviour.State));
        var store = new EngineeringStore(Path.Combine(temp.Path, "reported"));
        store.Save(reported);
        var same = Assert.Single(store.Load().Runs);
        Assert.Equal((ResultLabel.Verified, OriginState.Shown, ResultLabel.Verified, BehaviourOutcome.Passed), (ResultDecision.Of(same).Label, same.Landings[0].Behaviour, same.Landings[0].Label, same.Behaviour[0].Outcome));

        // As version 23 left it: the same file, the go at the examples "passed" with no report in it, and everything it was called then.
        var kept = new EngineeringStore(Path.Combine(temp.Path, "kept"));
        kept.Save(reported);
        var path = kept.PathOf(reported.RunId);
        var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var go = node["behaviour"]![0]!.AsObject();
        Assert.Equal("passed", go["outcome"]!.GetValue<string>());
        Assert.True(go.Remove("report"));
        if (checksUnder23)
        {
            node["evidence"]![0]!["policyVersion"] = 23;
            node["preflight"]!["checks"]![0]!["policyVersion"] = 23;
        }
        var file = node.ToJsonString();
        Assert.Contains("\"label\":\"verified\"", file);
        Assert.Contains("\"behaviour\":\"shown\"", file);
        File.WriteAllText(path, file);
        var run = Assert.Single(kept.Load().Runs);

        var applied = Assert.Single(run.Behaviour);
        Assert.Equal((BehaviourOutcome.EndedWell, null, 0), (applied.Outcome, applied.Report, applied.ExitCode));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, OriginState.NotShown, checksUnder23 ? CheckFact.EarlierRules : CheckFact.Passed, BehaviourOutcome.EndedWell), (d.Label, d.Behaviour, d.Checks, d.Examples!.State));
        Assert.StartsWith(ExampleTally.Unreported, d.BehaviourWhy);
        Assert.Contains(d.Notes, n => n.Contains("don't show that the result does what was asked: " + ExampleTally.Unreported));
        if (checksUnder23) Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        // Nothing that was kept as shown by them still says so: the go at landing, and the step of the checks' go.
        Assert.Equal((OriginState.NotShown, ResultLabel.ChecksPassed), (run.Landings[0].Behaviour, run.Landings[0].Label));
        Assert.StartsWith(ExampleTally.Unreported, run.Landings[0].BehaviourWhy);
        Assert.Equal(OriginState.NotShown, run.Evidence.Single().Steps![0].Origin!.Behaviour.State);
        NowhereVerified(run);
        // Said the same in each place, in the one wording; and the examples aren't applied again for it.
        var (page, view, record) = (EngineeringBoard.Page(run), LlamaTree.Panels.EngineeringTools.View(run, "lead"), EngineeringRecord.Build(run, _ => null, T0));
        const string Line = "What the evaluator reported on the result: " + ExampleTally.Unreported;
        Assert.All(new[] { page, view, record }, shown => Assert.Equal((Line, BehaviourOutcome.EndedWell, 0), (shown["acceptance"]!["reportLine"]!.GetValue<string>(), shown["acceptance"]!["tally"]!["state"]!.GetValue<string>(), shown["acceptance"]!["tally"]!["reported"]!.GetValue<int>())));
        Assert.Contains(Line, EngineeringRecord.Text(record));
        Assert.DoesNotContain("kept examples hold", EngineeringRecord.Text(record) + page.ToJsonString() + view.ToJsonString() + record.ToJsonString());
        Assert.DoesNotContain(EngineeringBehaviour.Needed(run), n => n.Commit == "candidate1");
        Assert.Null(EngineeringBehaviour.Unheld(run, run.Landings[0]));   // it can still be taken, called what it is

        // A run that keeps no examples, its checks passed under 23: a pass by earlier rules, as with every number before.
        var plain = Finished(reviewers: 1);
        (plain.Evidence.Single().PolicyVersion, plain.Preflight!.Checks.Single().PolicyVersion) = (23, 23);
        plain.Landings.Add(KeptAsVerified(plain));
        var third = new EngineeringStore(Path.Combine(temp.Path, "plain"));
        third.Save(plain);
        var opened = Assert.Single(third.Load().Runs);
        var p = ResultDecision.Of(opened);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 23, OriginState.NotApplicable), (p.Label, p.Checks, p.PolicyVersion, p.Behaviour));
        NowhereVerified(opened);
    }

    [Fact]
    public void Opening_a_kept_run_says_what_the_go_to_take_is_called_now_and_leaves_an_earlier_go_as_it_was_kept()
    {
        using var temp = new TempFolder();
        // A run finished under rules version 3, its result checked against the branch twice and offered unchanged both
        // times: each go kept "verified", as the result was called then.
        var kept = Finished(reviewers: 1);
        Assert.Single(kept.Evidence).PolicyVersion = 3;
        var (first, second) = (KeptAsVerified(kept), KeptAsVerified(kept));
        (second.Id, second.At) = ("land2", T0.AddMinutes(5));
        kept.Landings.AddRange([first, second]);
        var was = first.Note;
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        // By the rules as they are the result is a pass by earlier rules, and the go to take is called that.
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules), (d.Label, d.Checks));
        var (earlier, current) = (run.Landings[0], run.Landings[1]);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, ReviewFact.Clean), (current.Label, current.Checks, current.Reviews));
        Assert.Contains("Checks passed, not verified", current.Note);
        // The go before it is history: what it was called, its checks, its reviews and its note are as they were kept.
        Assert.Equal((ResultLabel.Verified, CheckFact.Passed, ReviewFact.Clean, true, was), (earlier.Label, earlier.Checks, earlier.Reviews, earlier.Reviewed, earlier.Note));
        var record = EngineeringRecord.Build(run, _ => null, T0);
        var (then, now) = (record["landings"]![0]!, record["landings"]![1]!);
        Assert.Equal((false, null, ResultLabel.Verified, CheckFact.Passed, was), (then["current"]!.GetValue<bool>(), then["label"]?.GetValue<string>(), then["wasCalled"]?.GetValue<string>(), then["checks"]?.GetValue<string>(), then["note"]!.GetValue<string>()));
        Assert.Equal((true, ResultLabel.ChecksPassed, null), (now["current"]!.GetValue<bool>(), now["label"]?.GetValue<string>(), now["wasCalled"]?.GetValue<string>()));
        Assert.Contains("It was called verified at the time, which says nothing of what to take now.", EngineeringRecord.Text(record));
        // Nothing that is offered is called verified, and the command is the current go's.
        Assert.Equal(current, EngineeringBoard.Offer(run)!.Latest);
        // Kept again and opened again, both are as they were.
        store.Save(run);
        var again = Assert.Single(store.Load().Runs);
        Assert.Equal((ResultLabel.Verified, was, ResultLabel.ChecksPassed), (again.Landings[0].Label, again.Landings[0].Note, again.Landings[1].Label));
    }

    [Fact]
    public void A_clean_review_whose_guard_was_kept_as_given_and_never_seen_isnt_counted_as_clean_when_the_run_is_opened_again()
    {
        using var temp = new TempFolder();
        const string Asked = "--disallowedTools Edit,Write,NotebookEdit", Words = "its file-editing tools are off";
        // Everything a verified result has, strictly seen. Its reviewer's launch is as a LlamaTree kept it before it
        // looked at what a session was started with: the guard was asked for, written down as given, and never seen
        // (also where reading the command had run out of time).
        EngineeringRun Kept(bool? confirmed, bool launch = true, string? ran = null)
        {
            var run = Finished(reviewers: 1);
            var go = run.Attempt(run.Tasks.Single(t => t.Kind == TaskKind.Review).CurrentAttemptId)!;
            go.Guard = Words;
            go.Launch = launch ? new LaunchRecord { Required = RoleNeed.ReadOnly, Provider = "Claude", Command = "claude", Asked = Asked, Given = Words, Missing = false, Confirmed = confirmed, Ran = ran } : null;
            run.Landings.Add(KeptAsVerified(run));
            var store = new EngineeringStore(Path.Combine(temp.Path, Guid.NewGuid().ToString("N")));
            store.Save(run);
            return Assert.Single(store.Load().Runs);
        }

        var run = Kept(confirmed: null);
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.Passed, TestCoverage.Identities, OriginGrade.Strict, ReviewFact.GuardMissing), (d.Label, d.Checks, d.Coverage, d.Origin, d.Reviews));
        var review = Assert.Single(d.Review);
        Assert.Equal((ReviewFact.GuardMissing, null), (review.State, review.Guard));
        var why = Assert.Single(d.Notes, n => n.Contains("isn't counted as clean"));
        Assert.Contains("Claude was to be started with `" + Asked + "`, and nothing kept with this run says its session was seen to have been", why);
        Assert.Contains("You can accept it as it is, with a reason.", why);
        // Said in every place, with nothing calling the result or what would land verified; and the person can accept it as it is.
        NowhereVerified(run);
        var record = EngineeringRecord.Build(run, _ => null, T0);
        Assert.Equal((true, null, ReviewFact.GuardMissing), (record["reviews"]![0]!["requiredGuardMissing"]!.GetValue<bool>(), record["reviews"]![0]!["startedSoItCouldntWrite"], record["reviews"]![0]!["state"]!.GetValue<string>()));
        Assert.Contains("REQUIRED GUARD MISSING", EngineeringRecord.Text(record));
        Assert.DoesNotContain("Started so that it couldn't change files", EngineeringRecord.Text(record));
        Assert.All(new[] { EngineeringBoard.Page(run).ToJsonString(), LlamaTree.Panels.EngineeringTools.View(run, "lead").ToJsonString(), record.ToJsonString(), EngineeringRecord.Text(record) },
            t => Assert.Contains("nothing kept with this run says its session was seen to have been", t));
        var task = run.Tasks.Single(t => t.Kind == TaskKind.Review);
        Assert.True(ProviderChoice.Unguarded(run, task));
        Assert.True(EngineeringBoard.CanAccept(run, task));

        // The control: seen to have been started with it, with the command that was seen kept, the same run is verified.
        var seen = Kept(confirmed: true, ran: "claude " + Asked);
        Assert.Equal((ResultLabel.Verified, ReviewFact.Clean), (ResultDecision.Of(seen).Label, ResultDecision.Of(seen).Reviews));
        // Changed by the fourth review. These two were controls that read verified: a launch written down as seen with
        // no command kept beside it, and a review kept before launches were noted at all ("counts as it did"). Neither
        // shows that anything held the reviewer to reading, and a result was called verified on them. Both read as
        // guard not seen now, with nothing verified anywhere, and are the person's to accept.
        foreach (var bare in new[] { Kept(confirmed: true), Kept(confirmed: null, launch: false) })
        {
            Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (ResultDecision.Of(bare).Label, ResultDecision.Of(bare).Reviews));
            NowhereVerified(bare);
            Assert.Contains("REQUIRED GUARD MISSING", EngineeringRecord.Text(EngineeringRecord.Build(bare, _ => null, T0)));
            Assert.True(EngineeringBoard.CanAccept(bare, bare.Tasks.Single(t => t.Kind == TaskKind.Review)));
        }
    }

    [Fact]
    public void A_pass_given_by_the_rules_of_version_2_is_kept_as_it_was_and_treated_as_every_earlier_one_is()
    {
        using var temp = new TempFolder();
        Assert.True(2 < CheckPolicy.Version);
        // A run in today's format, finished when the rules were version 2: its checks passed and its starting commit was tried by those.
        var kept = Finished(reviewers: 1);
        (kept.Evidence.Single().PolicyVersion, kept.Preflight!.Checks.Single().PolicyVersion) = (2, 2);
        var store = new EngineeringStore(temp.Path);
        store.Save(kept);
        var run = Assert.Single(store.Load().Runs);

        // It is read as it was kept, and told apart by the number: nothing makes it 1, and nothing makes it today's.
        Assert.Equal((EngineeringRun.CurrentSchema, null, 2, 2), (run.SchemaVersion, run.UpgradedFrom, run.Evidence.Single().PolicyVersion, run.Preflight!.Checks.Single().PolicyVersion));
        Assert.All(run.Tasks, t => Assert.Equal(WorkStatus.Accepted, t.Status));
        // Its pass is one by earlier rules, as a pass of version 1 is: the result isn't called verified on it.
        Assert.True(EngineeringBoard.Earlier(run, run.Evidence.Single()));
        var d = ResultDecision.Of(run);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.EarlierRules, 2), (d.Label, d.Checks, d.PolicyVersion));
        Assert.Contains(EngineeringBoard.EarlierNote, d.Notes);
        Assert.Equal(EngineeringBoard.EarlierNote, EngineeringRecord.Build(run, _ => null, T0)["goes"]![0]!["earlierRules"]!.GetValue<string>());
        // Over, it isn't checked again by itself; while a review is still to come, its checks are to be run again.
        var checks = run.Tasks.Single(t => t.Kind == TaskKind.Verification);
        Assert.Equal("over", new EngineeringScheduler().Apply(run, new Recheck(checks.Id), T0).Code);
        var review = run.Tasks.Single(t => t.Kind == TaskKind.Review);
        (review.Status, run.Attempt(review.CurrentAttemptId)!.Status) = (WorkStatus.Running, AttemptStatus.Running);
        Assert.True(EngineeringScheduler.OnEarlierRules(run, checks));
        Ok(Scheduler().Apply(run, new Recheck(checks.Id), T0));
        Assert.Equal((WorkStatus.Running, 2), (checks.Status, Assert.Single(run.Evidence).PolicyVersion));

        // Beside it: the same run judged by the rules as they are is verified, and isn't one to run again.
        var today = Finished(reviewers: 1);
        Assert.Equal((ResultLabel.Verified, CheckFact.Passed, CheckPolicy.Version), (ResultDecision.Of(today).Label, ResultDecision.Of(today).Checks, ResultDecision.Of(today).PolicyVersion));
        Assert.False(EngineeringBoard.Earlier(today, today.Evidence.Single()));
        Assert.False(EngineeringScheduler.OnEarlierRules(today, today.Tasks.Single(t => t.Kind == TaskKind.Verification)));
    }

    [Fact]
    public void What_is_noted_to_be_done_says_what_it_was_noted_for()
    {
        var s = Scheduler();
        var run = new EngineeringRun { RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true }] };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }), T0));

        var op = Assert.Single(run.Operations);
        var a = Assert.Single(run.Attempts);
        Assert.Equal((EngineeringOperation.Launch, a.AttemptId, 1, a.TaskId, "base"), (op.Kind, op.AttemptId, op.PlanRevision, op.TaskId, op.InputCommit));
    }
}
