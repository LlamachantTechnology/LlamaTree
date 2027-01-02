using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using Fixture = LlamaTree.Tests.EngineeringVerificationTests.Fixture;

namespace LlamaTree.Tests;

/// <summary>
/// What a candidate is held against, and what shows that a step reads the copy it is given: the checks as tried on the
/// starting commit count only when they were tried by the rules as they are now, a list of tests kept beside them only
/// when it is as long as the totals say, and a file broken on purpose was noticed only when the step failed or is
/// known to have run fewer tests. Each case that must not pass stands beside the same case, sound, that does.
/// </summary>
public class EngineeringBaselineTests
{
    private static string Case(string name) => $"<testcase name=\"{name}\" classname=\"suite\"/>";

    /// <summary>A JUnit report as Node's runner writes it: A and B in a suite, the rest directly under the top.</summary>
    private static string Junit(params string[] others) =>
        $"<testsuites><testsuite name=\"suite\" tests=\"2\">{Case("A")}{Case("B")}</testsuite>{string.Concat(others.Select(Case))}</testsuites>\n";

    /// <summary>
    /// A command that writes its report from a file the commit holds and ends with 0. With that file or lib.py broken
    /// its tests still run and one of them fails: it writes the report that says so, and ends badly.
    /// </summary>
    private static (string, string)[] Writes =>
    [
        ("broken.junit.src", $"<testsuites><testsuite name=\"suite\" tests=\"2\"><testcase name=\"A\" classname=\"suite\"><failure/></testcase>{Case("B")}</testsuite></testsuites>\n"),
        .. Fixture.Script("writes",
            "set R=report\nfindstr /c:\"@@@\" lib.py report.junit.src >nul && (echo error: not code& set R=broken)\nif not exist out mkdir out\ntype !R!.junit.src > out\\report.junit\necho wrote it\nif \"!R!\"==\"broken\" exit /b 1\nexit /b 0",
            "R=report; if grep -q '@@@' lib.py report.junit.src; then echo 'error: not code'; R=broken; fi\nmkdir -p out && cat $R.junit.src > out/report.junit && echo wrote it\n[ $R = report ]"),
    ];

    private static CheckStep Reported(string script)
    {
        var plain = Fixture.Step(script, tests: false);
        return new CheckStep { Executable = plain.Executable, Arguments = plain.Arguments, TimeoutSeconds = 60, Tests = true, Report = TestReports.JUnit, ReportPath = "out/report.junit" };
    }

    // ---------------------------------------------------------------- the starting commit's tests, as an earlier LlamaTree kept them

    /// <summary>
    /// The run as a LlamaTree writing format <paramref name="saved"/> would have left it, opened by this one, saved,
    /// and opened again. Format 2 never said which rules read a result; a build of format 3 kept the checks on the
    /// starting commit without saying it either, and the file's own format number doesn't make up for that.
    /// </summary>
    private static EngineeringRun OpenedTwice(EngineeringRun run, int saved = 2)
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        var node = JsonSerializer.SerializeToNode(run, EngineeringRun.Json)!.AsObject();
        node["schemaVersion"] = saved;
        node.Remove("upgradedFrom");
        foreach (var e in node["evidence"]!.AsArray()) e!.AsObject().Remove("policyVersion");
        foreach (var p in node["preflight"]!["checks"]!.AsArray()) p!.AsObject().Remove("policyVersion");
        Directory.CreateDirectory(Path.GetDirectoryName(store.PathOf(run.RunId))!);
        File.WriteAllText(store.PathOf(run.RunId), node.ToJsonString());

        // Marked as read by the rules of before when it is first opened, and still so once it is kept in this format.
        var once = Assert.Single(store.Load().Runs);
        Assert.Equal((saved, saved, 1), (once.SchemaVersion, once.UpgradedFrom, Assert.Single(once.Preflight!.Checks).PolicyVersion));
        store.Save(once);
        var twice = Assert.Single(store.Load().Runs);
        Assert.Equal((EngineeringRun.CurrentSchema, saved, 1), (twice.SchemaVersion, twice.UpgradedFrom, Assert.Single(twice.Preflight!.Checks).PolicyVersion));
        return twice;
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    public async Task An_unfinished_run_opened_again_has_the_starting_commit_tried_by_the_rules_as_they_are(bool deleted, int saved)
    {
        await using var f = new EngineeringDispatchTests.Fixture(files: [("report.junit.src", Junit("C")), .. Writes], checks: Fixture.Profile(Reported("writes")), attach: false);
        Assert.True((await f.PlanAsync(("t", "report.junit.src"))).Ok);
        // As an earlier LlamaTree tried the checks there: its reader kept the two cases in the suite and left out C, which
        // stands directly under the top. Everything else about it fits the run, the plan and this machine.
        var profile = f.Run.Checks[0];
        f.Coordinator.Run.Preflight = new EngineeringPreflight
        {
            Id = "earlier", PlanRevision = f.Run.PlanRevision, Scopes = string.Join("\n", EngineeringDispatch.Scopes(f.Run)),
            Checks =
            [
                new PreflightCheck
                {
                    ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = CheckOutcome.Passed, Tests = 2, Tree = "t", EnvironmentId = CheckRunner.EnvironmentOf(profile), Noticed = true, NoticedSteps = [true],
                    Steps = [new StepEvidence { Command = "writes", Tests = true, Ran = true, ExitCode = 0, Executed = 2, Passed = 2, Failed = 0, Counted = Counting.Report, NamesRef = f.Store.WriteArtifact("run1", "+ suite.A\n+ suite.B") }],
                },
            ],
        };
        // Closed and opened, twice: what it holds for the starting commit is still that earlier trying.
        var opened = OpenedTwice(f.Run, saved);
        (f.Coordinator.Run.Preflight, f.Coordinator.Run.UpgradedFrom) = (opened.Preflight, opened.UpgradedFrom);
        Assert.Equal("earlier", f.Run.Preflight!.Id);
        Assert.False(f.Dispatch.Usable(f.Run));   // everything about it fits but the rules it was read by
        f.Dispatch.Attach();
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");

        // The work deletes C; or (beside it) keeps C and adds D. A and B pass either way.
        File.WriteAllText(Path.Combine(f.Attempt(f.Task("t")).Worktree!, "report.junit.src"), deleted ? Junit() : Junit("C", "D"));
        await f.HandInAsync(f.Task("t"));
        await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status is WorkStatus.Accepted or WorkStatus.Failed, "the checks' verdict");

        // The starting commit was tried again, and by today's reading it runs all three.
        var tried = f.Run.Preflight!.Checks.Single();
        Assert.NotEqual("earlier", f.Run.Preflight.Id);
        Assert.Equal((3, CheckPolicy.Version), (tried.Steps!.Single().Executed, tried.PolicyVersion));
        Assert.True(f.Dispatch.Usable(f.Run));
        var e = f.Run.Evidence.Last();
        Assert.Equal(f.Run.Preflight.Id, e.BaselineId);
        if (deleted)
        {
            Assert.True(e.Outcome == CheckOutcome.FewerTests, e.Outcome + ": " + e.Note);
            Assert.Equal(["suite.C"], e.Missing!);
            Assert.Equal(WorkStatus.Failed, f.Kind(TaskKind.Verification).Status);
            Assert.NotEqual(RunStatus.Verified, EngineeringScheduler.Status(f.Run));
            Assert.NotEqual(ResultLabel.Verified, ResultDecision.Of(f.Run).Label);
            return;
        }
        Assert.True(e.Outcome == CheckOutcome.Passed, e.Outcome + ": " + e.Note);
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "the reviewer's session");
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");
        await f.UntilAsync(() => EngineeringScheduler.Status(f.Run) == RunStatus.Verified, "the run to be verified");
        // Checked and reviewed clean. Its checks are a script that writes a report, so which code its tests loaded wasn't observed strictly: not verified.
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.Clean, CheckFact.Passed), (ResultDecision.Of(f.Run).Label, ResultDecision.Of(f.Run).Reviews, ResultDecision.Of(f.Run).Checks));

        // A run that is over keeps what it holds, also where that was read by earlier rules: nothing is tried again for it.
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");
        var held = f.Run.Preflight.Id;
        f.Coordinator.Run.Preflight!.Checks.Single().PolicyVersion = 1;
        Assert.False(f.Dispatch.Usable(f.Run));
        await f.Dispatch.PumpAsync();
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");
        Assert.Equal((held, 1, 1), (f.Run.Preflight.Id, f.Run.Preflight.Checks.Single().PolicyVersion, f.Run.Evidence.Count));
    }

    [Theory]
    [InlineData(1, false)]                    // read by earlier rules: tried afresh
    [InlineData(2, false)]                    // the same for the rules just before these: any number below today's is earlier
    [InlineData(CheckPolicy.Version, true)]   // read by the rules as they are: its plain result stands
    public async Task The_checks_as_tried_on_the_starting_commit_stand_again_only_when_they_were_read_by_the_rules_as_they_are(int version, bool stands)
    {
        using var f = new Fixture();
        f.Start([("lib.py", "x = 1\n"), ("report.junit.src", Junit("C")), .. Writes]);
        var profile = Fixture.Profile(Reported("writes"));
        // An earlier trying that fits these checks and this machine, and saw two tests where there are three.
        var earlier = new PreflightCheck
        {
            ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = CheckOutcome.Passed, Tests = 2, Tree = "t", EnvironmentId = CheckRunner.EnvironmentOf(profile), PolicyVersion = version,
            Steps = [new StepEvidence { Command = "writes", Tests = true, Ran = true, ExitCode = 0, Executed = 2, Passed = 2, Failed = 0, Counted = Counting.Report }],
        };

        var tried = await new Verifier(f.Runner).BaselineAsync(f.Run, profile, [], earlier, default);

        Assert.Equal((stands ? 2 : 3, CheckPolicy.Version), (tried.Steps!.Single().Executed, tried.PolicyVersion));
        Assert.Equal(stands, ReferenceEquals(earlier.Steps, tried.Steps));
        Assert.Equal(true, tried.Noticed);   // the broken file is tried either way
    }

    // ---------------------------------------------------------------- a file broken on purpose: noticed, not noticed, not known

    /// <summary>
    /// A command that writes its report and ends with 0. With lib.py broken it does what mode.txt says: "fail" runs
    /// its tests, one of which fails (failed.src is its report then), and ends badly; "none" ends with 0 and writes
    /// no report; "bad" ends with 0 and writes one that isn't whole.
    /// </summary>
    private static (string, string)[] Quiet => Fixture.Script("quiet",
        "set M=fail\nif exist mode.txt set /p M=<mode.txt\nfindstr /c:\"@@@\" lib.py >nul || goto sound\nif not exist out mkdir out\nif \"!M!\"==\"fail\" copy /y failed.src out\\report.junit >nul& echo lib.py: error: not code& exit /b 1\nif \"!M!\"==\"bad\" copy /y half.src out\\report.junit >nul\necho ended quietly\nexit /b 0\n:sound\nif not exist out mkdir out\ntype report.junit.src > out\\report.junit\necho wrote it\nexit /b 0",
        "M=fail; if [ -f mode.txt ]; then M=$(tr -d '\\r\\n' < mode.txt); fi\nif grep -q '@@@' lib.py; then\n  mkdir -p out\n  if [ \"$M\" = fail ]; then cat failed.src > out/report.junit; echo 'lib.py: error: not code'; exit 1; fi\n  if [ \"$M\" = bad ]; then cat half.src > out/report.junit; fi\n  echo 'ended quietly'; exit 0\nfi\nmkdir -p out && cat report.junit.src > out/report.junit && echo wrote it");

    [Theory]
    [InlineData("fail", true)]    // it stops ending well: it reads the copy
    [InlineData("none", null)]    // it ends with 0 and writes no report: how many tests ran isn't known
    [InlineData("bad", null)]     // it ends with 0 and writes half a report: the same
    public async Task A_step_that_ends_well_with_no_report_it_can_be_read_from_isnt_taken_to_have_noticed_the_broken_file(string mode, bool? noticed)
    {
        using var f = new Fixture();
        f.Start([("lib.py", "x = 1\n"), ("mode.txt", mode + "\n"), ("half.src", "<testsuites><testsuite name=\"suite\" tests=\"2\"><testcase name=\"A\""), ("report.junit.src", Junit("C")),
            ("failed.src", Junit("C").Replace(Case("A"), "<testcase name=\"A\" classname=\"suite\"><failure/></testcase>")), .. Quiet]);
        var profile = Fixture.Profile(Reported("quiet"));
        var verifier = new Verifier(f.Runner);

        var before = await verifier.BaselineAsync(f.Run, profile, [], null, default);
        var e = await verifier.CandidateAsync(f.Run, profile, f.Branch("work", ("lib.py", "x = 2\n")), before, null, [], default);

        // Three tests ran as it stands, on the starting commit and on the candidate; lib.py was broken in a copy of each.
        Assert.Equal((CheckOutcome.Passed, 3, "lib.py", "lib.py"), (before.Outcome, before.Steps!.Single().Executed, before.Broke, e.Broke));
        Assert.Equal((noticed, noticed), (before.Noticed, before.NoticedSteps!.Single()));
        Assert.Equal(noticed, e.NoticedSteps!.Single());
        Assert.Equal(noticed, e.Probes!.Single().Steps.Single().Noticed);
        if (noticed == true)
        {
            // Its tests ran with the file broken and one of them failed: they read the copy.
            Assert.True(e.Outcome == CheckOutcome.Passed, e.Note);
            Assert.Contains(e.Reasons!, r => r.Contains("With lib.py broken in a copy its tests ran and came out differently"));
            Assert.Equal((OriginGrade.Noticed, false), (OriginRules.Grade(e.Steps!.Single().Origin!), e.Probes!.Single().Steps.Single().BeforeTests));
            return;
        }
        // Nothing else says where its tests took their code from (no runner names a file), so this is no pass.
        Assert.True(e.Outcome == CheckOutcome.Incomplete, e.Outcome + ": " + e.Note);
        Assert.Contains("Nothing shows that", e.Note);
        Assert.DoesNotContain(e.Reasons!, r => r.Contains("came out differently"));
        Assert.Equal(OriginGrade.Unproven, OriginRules.Grade(e.Steps!.Single().Origin!));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void A_kept_result_that_says_which_rules_read_it_keeps_that_and_one_that_doesnt_is_read_by_the_rules_of_before_whatever_format_the_file_says(int saved)
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base",
            Checks = [.. new[] { "says", "silent" }.Select(id => new CheckProfile { Id = id, Name = id, Steps = [new CheckStep { Id = "c1", Executable = "dotnet", Arguments = ["test"], Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/*.trx" }] })],
            Preflight = new EngineeringPreflight
            {
                Id = "pre1",
                Checks = [new PreflightCheck { ProfileId = "says", ProfileVersion = 1, Outcome = CheckOutcome.Passed }, new PreflightCheck { ProfileId = "silent", ProfileVersion = 1, Outcome = CheckOutcome.Passed }],
            },
        };
        // Each as a go the runner made keeps it: which run made it and what for, and its one step saying that it ran, ended
        // with 0 and passed. (The fourth review: a pass that claims the rules as they are without these reads as an
        // earlier one whatever its number, so the control here has them, and the number is the only thing that differs.)
        foreach (var id in new[] { "says", "silent" })
            run.Evidence.Add(new EngineeringEvidence { EvidenceId = id, RunId = "run1", Purpose = CheckPurpose.Candidate, ProfileId = id, ProfileVersion = 1, CandidateCommit = "c", TreeId = "t", Outcome = CheckOutcome.Passed,
                Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Outcome = StepOutcome.Passed }] });
        var node = JsonSerializer.SerializeToNode(run, EngineeringRun.Json)!.AsObject();
        node["schemaVersion"] = saved;
        // The control: what says which rules read it. Beside it, what doesn't.
        Assert.Equal(CheckPolicy.Version, node["evidence"]![0]!["policyVersion"]!.GetValue<int>());
        Assert.Equal(CheckPolicy.Version, node["preflight"]!["checks"]![0]!["policyVersion"]!.GetValue<int>());
        node["evidence"]![1]!.AsObject().Remove("policyVersion");
        node["preflight"]!["checks"]![1]!.AsObject().Remove("policyVersion");
        Directory.CreateDirectory(Path.GetDirectoryName(store.PathOf(run.RunId))!);
        File.WriteAllText(store.PathOf(run.RunId), node.ToJsonString());

        var opened = Assert.Single(store.Load().Runs);
        Assert.Equal([CheckPolicy.Version, 1], opened.Evidence.Select(e => e.PolicyVersion));
        Assert.Equal([CheckPolicy.Version, 1], opened.Preflight!.Checks.Select(c => c.PolicyVersion));
        // Nobody claimed today's rules for the silent ones: they are passes by earlier rules, shown as that.
        Assert.False(EngineeringBoard.Earlier(opened, opened.Evidence[0]));
        Assert.True(EngineeringBoard.Earlier(opened, opened.Evidence[1]));
        // And it stays so once the run is kept in this format.
        store.Save(opened);
        var again = Assert.Single(store.Load().Runs);
        Assert.Equal([CheckPolicy.Version, 1], again.Evidence.Select(e => e.PolicyVersion));
        Assert.Equal([CheckPolicy.Version, 1], again.Preflight!.Checks.Select(c => c.PolicyVersion));
    }

    [Fact]
    public void A_fall_in_how_many_tests_ran_with_a_file_broken_counts_only_when_both_numbers_can_be_relied_on()
    {
        // Judged from what a go with a broken file left: said here without running anything.
        static CheckProfile One() => new() { Id = "checks", Name = "Checks", Steps = [new CheckStep { Executable = "runner", Tests = true, Report = TestReports.JUnit, ReportPath = "r.xml" }] };
        static EngineeringEvidence Judge(bool? noticed, bool inCopy = false, StepOrigin? origin = null) => CheckPolicy.Assess(One(),
            new EngineeringEvidence { Outcome = CheckOutcome.Passed, Broke = "lib.py", Steps = [new StepEvidence { Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 3, Failed = 0, Counted = Counting.Count, InCopy = inCopy, Origin = origin }] },
            [new Expected(Verifier.Start, null, [new StepEvidence { Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 3, Failed = 0, Counted = Counting.Count }])], [noticed], _ => null);

        Assert.Equal(CheckOutcome.Passed, Judge(true).Outcome);
        var unknown = Judge(null);
        Assert.Equal(CheckOutcome.Incomplete, unknown.Outcome);
        // Said as what happened: a file was broken, and what the step made of it couldn't be read.
        Assert.Contains("Nothing shows that \"runner\" tests the copy it's given", unknown.Note);
        Assert.Contains("With lib.py broken on purpose in a copy it ended well and showed nothing that can be relied on of the tests it ran", unknown.Note);
        Assert.DoesNotContain("No file could be broken", unknown.Note);
        // Rules of version 3, stricter than before: a test file the runner names inside the copy doesn't settle it any
        // more (it doesn't say which application code was loaded), and the same is said.
        var named = Judge(null, inCopy: true);
        Assert.Equal(CheckOutcome.Incomplete, named.Outcome);
        Assert.Contains("showed nothing that can be relied on", named.Note);
        // What settles it is the application code the test process was seen to load, where that is observed.
        var loaded = Judge(null, inCopy: true, new StepOrigin(0, "dotnet", false, OriginFact.Shown("App.dll (aaaaaaaaaaaa) was built in the copy."), OriginFact.Shown("3 tests ran."),
            OriginFact.Shown("The test process loaded App.dll (aaaaaaaaaaaa), the same contents as the build in the copy."), StepOrigin.BehaviourNotAsked));
        Assert.True(loaded.Outcome == CheckOutcome.Passed, loaded.Note);
        Assert.Contains(loaded.Reasons!, r => r.Contains("tested this candidate: The test process loaded App.dll"));
    }
}
