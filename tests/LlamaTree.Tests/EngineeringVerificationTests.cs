using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// The ways a run could call work verified when it shouldn't, each as a small repository with real Git and real
/// commands: tests that read another checkout, a writer that finishes before the starting commit's tests were counted,
/// a test command that runs nothing, a known failure that hides a new one, two goes at the checks that share
/// something, and a branch that moved.
/// </summary>
public class EngineeringVerificationTests
{
    internal sealed class Fixture : IDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly TempFolder Data = new();
        public readonly EngineeringStore Store;
        public readonly CheckRunner Runner;
        public readonly EngineeringRun Run;
        public string Base = "";

        public Fixture()
        {
            Store = new EngineeringStore(Data.Path);
            Runner = new CheckRunner(Store);
            Run = new EngineeringRun { RunId = "run1", PlanRevision = 1, RepoIdentity = Repo.Root };
        }

        /// <summary>A script for both shells, committed with whatever else the commit holds.</summary>
        public static (string, string)[] Script(string name, string cmd, string sh) =>
            [(name + ".cmd", "@echo off\r\nsetlocal enabledelayedexpansion\r\n" + cmd.Replace("\n", "\r\n") + "\r\n"), (name + ".sh", sh + "\n")];

        /// <summary>
        /// A test suite: each file in tests/ is a test, unless only.txt lists the ones to run. It prints "ran NAME" for
        /// each and how many passed; a test whose file says "fail" fails. Its first test is the one that uses the
        /// code under test: when whoever starts the suite found that code broken (BROKEN is set), that test fails and
        /// the rest run as they do.
        /// </summary>
        public static (string, string)[] Suite => Script("suite",
            "set N=0\nset BAD=0\nif exist only.txt (\n  for /f \"usebackq delims=\" %%t in (\"only.txt\") do call :one %%t\n) else (\n  for %%f in (tests\\*.t) do call :one %%~nf\n)\necho Passed: !N! tests\nif !BAD! GTR 0 exit /b 1\nexit /b 0\n:one\nset /p BODY=<tests\\%1.t\nif defined BROKEN set BODY=fail& set BROKEN=\nif \"!BODY!\"==\"fail\" (\n  echo   Failed suite.%1 [1 ms]\n  set /a BAD+=1 >nul\n) else (\n  echo ran suite.%1\n  set /a N+=1 >nul\n)\nexit /b 0",
            "N=0; BAD=0\none() { B=$(cat tests/$1.t); if [ -n \"$BROKEN\" ]; then B=fail; BROKEN=; fi; if [ \"$B\" = fail ]; then echo \"  Failed suite.$1 [1 ms]\"; BAD=$((BAD+1)); else echo \"ran suite.$1\"; N=$((N+1)); fi; }\nif [ -f only.txt ]; then while IFS= read -r t; do [ -n \"$t\" ] && one \"$t\"; done < only.txt; else for f in tests/*.t; do one \"$(basename \"$f\" .t)\"; done; fi\necho \"Passed: $N tests\"\n[ \"$BAD\" -eq 0 ]");

        /// <summary>
        /// The suite, started by a command that reads lib.py from the folder it runs in: with lib.py not code, the
        /// suite's first test fails and the others still run, as tests that use broken code do. Its tests themselves
        /// come out differently, which is what shows where they take their code from.
        /// </summary>
        public static (string, string)[] Reads => Script("reads",
            "set BROKEN=\nfindstr /c:\"@@@\" lib.py >nul && (echo lib.py: error: not code& set BROKEN=1)\ncall .\\suite.cmd",
            "BROKEN=; if grep -q '@@@' lib.py; then echo 'lib.py: error: not code'; BROKEN=1; fi\nexport BROKEN\nsh suite.sh");

        /// <summary>
        /// The suite behind a build: with lib.py not code the command stops before any test is run, as a compiler
        /// does. That shows the command reads the copy, and nothing about where its tests take their code from.
        /// </summary>
        public static (string, string)[] Builds => Script("builds",
            "findstr /c:\"@@@\" lib.py >nul && (echo lib.py: error: not code & exit /b 1)\ncall .\\suite.cmd", "if grep -q '@@@' lib.py; then echo 'lib.py: error: not code'; exit 1; fi\nsh suite.sh");

        public void Start(params (string Path, string Content)[] files)
        {
            Repo.Commit(files);
            Base = Head();
            Run.BaseCommit = Base;
        }

        public string Head() => Repo.Git("rev-parse", "HEAD").Trim();

        /// <summary>A commit on a branch of its own from main, with these files changed; main is left where it was.</summary>
        public string Branch(string name, params (string Path, string Content)[] files)
        {
            Repo.Git("switch", "-q", "-c", name, "main");
            Repo.Commit(files);
            var tip = Head();
            Repo.Git("switch", "-q", "main");
            return tip;
        }

        public static CheckStep Step(string name, bool tests = true, int seconds = 60)
        {
            var step = OperatingSystem.IsWindows()
                ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\" + name + ".cmd"], TimeoutSeconds = seconds }
                : new CheckStep { Executable = "sh", Arguments = [name + ".sh"], TimeoutSeconds = seconds };
            if (tests) (step.Tests, step.CountPattern) = (true, @"Passed: (\d+) tests");
            return step;
        }

        public static CheckProfile Profile(params CheckStep[] steps) => new() { Id = "checks", Name = "Checks", Steps = [.. steps] };

        public string Log(EngineeringEvidence e) => Store.ReadArtifact("run1", e.LogRef!)!;

        public void Dispose()
        {
            Repo.Dispose();
            Data.Dispose();
        }
    }

    /// <summary>
    /// A sum that a "build" copies and tests read from wherever where.txt says: the copy it's given, or some other
    /// folder. Two tests: one that the sum adds, and one that doesn't use it and passes whatever it holds.
    /// </summary>
    private static (string, string)[] Sum(string calc, string where) =>
    [
        ("calc.py", calc + "\n"), ("where.txt", where + "\n"),
        .. Fixture.Script("build", "findstr /c:\"@@@\" calc.py >nul && (echo calc.py: error: not code & exit /b 1)\necho built", "if grep -q '@@@' calc.py; then echo 'calc.py: error: not code'; exit 1; fi\necho built"),
        .. Fixture.Script("test", "set /p W=<where.txt\nset /p C=<!W!\nif not \"!C!\"==\"add\" (\n  echo   Failed calc.adds [1 ms]\n  echo Passed: 1 tests\n  exit /b 1\n)\necho Passed: 2 tests", "C=$(head -n 1 \"$(cat where.txt)\" | tr -d '\\r')\n[ \"$C\" = add ] || { echo '  Failed calc.adds [1 ms]'; echo 'Passed: 1 tests'; exit 1; }\necho 'Passed: 2 tests'"),
    ];

    /// <summary>The checks tried on the starting commit, then on the candidate and judged, as a run does it.</summary>
    private static async Task<(PreflightCheck Before, EngineeringEvidence E)> VerifyAsync(Fixture f, CheckProfile profile, string candidate)
    {
        var verifier = new Verifier(f.Runner);
        var before = await verifier.BaselineAsync(f.Run, profile, [], null, default);
        return (before, await verifier.CandidateAsync(f.Run, profile, candidate, before, null, [], default));
    }

    /// <summary>A suite step whose tests are known by name, from the "ran NAME" lines it prints.</summary>
    private static CheckStep Named(string name = "suite")
    {
        var step = Fixture.Step(name);
        (step.CountPattern, step.NamePattern) = (null, @"^ran (\S+)");
        return step;
    }

    // ---------------------------------------------------------------- G1: which code a test step read

    [Fact]
    public async Task G1a_a_test_that_reads_the_original_checkout_cant_verify_a_candidate_that_is_wrong()
    {
        using var f = new Fixture();
        f.Start(Sum("add", "calc.py"));
        var profile = Fixture.Profile(Fixture.Step("build", tests: false), Fixture.Step("test"));
        // The candidate subtracts, and its test is pointed at the original folder's calc.py, which still adds.
        var wrong = f.Branch("wrong", ("calc.py", "sub\n"), ("where.txt", Path.Combine(f.Repo.Root, "calc.py") + "\n"));
        var (_, e) = await VerifyAsync(f, profile, wrong);
        Assert.Equal(CheckOutcome.Incomplete, e.Outcome);
        Assert.Contains("went on passing with calc.py broken on purpose", e.Note);
        Assert.Equal([true, false], e.NoticedSteps!);   // the build read the candidate; the test didn't

        // The same test, reading the candidate it was given, shows the defect.
        var honest = f.Branch("honest", ("calc.py", "sub\n"));
        var (_, shown) = await VerifyAsync(f, profile, honest);
        Assert.Equal(CheckOutcome.Failed, shown.Outcome);
        Assert.Contains("so the change broke it", shown.Note);

        // And a candidate that is right, tested where it is, passes: each step was seen to read it.
        var right = f.Branch("right", ("calc.py", "add\r\n# and a note\r\n"));
        var (_, ok) = await VerifyAsync(f, profile, right);
        Assert.True(ok.Outcome == CheckOutcome.Passed, ok.Note + "\n" + f.Log(ok));
        Assert.Equal((CheckOutcome.Passed, "calc.py"), (ok.Outcome, ok.Broke));
        Assert.Equal([true, true], ok.NoticedSteps!);
        // Its tests ran with the file broken and one of them failed: that is what says they read the copy, not that the build stopped.
        Assert.Contains(ok.Reasons!, r => r.Contains("With calc.py broken in a copy its tests ran and came out differently: they read the copy"));
        Assert.Equal((OriginGrade.Noticed, false), (OriginRules.Grade(ok.Steps![1].Origin!), ok.Probes!.Single().Steps[1].BeforeTests));
    }

    [Fact]
    public async Task G1b_a_build_that_notices_a_broken_file_says_nothing_about_the_tests_after_it()
    {
        using var f = new Fixture();
        // From the start the test reads another folder: the build fails on a broken file, the test goes on passing.
        using var elsewhere = new TempFolder();
        File.WriteAllText(Path.Combine(elsewhere.Path, "calc.py"), "add\n");
        f.Start(Sum("add", Path.Combine(elsewhere.Path, "calc.py")));
        var profile = Fixture.Profile(Fixture.Step("build", tests: false), Fixture.Step("test"));
        var (before, e) = await VerifyAsync(f, profile, f.Branch("work", ("calc.py", "add\r\n# more\r\n")));

        // On the starting commit the checks as a whole stopped passing with the file broken, which used to be all that was asked.
        Assert.Equal((true, "calc.py"), (before.Noticed, before.Broke));
        Assert.Equal([true, false], before.NoticedSteps!);   // each step for itself: it was the build that noticed
        Assert.Contains("\"calc.py: error: not code\"".Trim('"'), f.Store.ReadArtifact("run1", before.BrokenLogRef!));
        Assert.Contains("Passed: 2 tests", f.Store.ReadArtifact("run1", before.BrokenLogRef!));   // the tests were run all the same, and passed

        // So the candidate isn't verified by it: the step that runs tests was never seen to read the candidate.
        Assert.Equal(CheckOutcome.Incomplete, e.Outcome);
        Assert.Contains("went on passing with calc.py broken on purpose in a copy", e.Note);
        Assert.Contains("or it tests some other folder", e.Note);
        Assert.Equal(OriginGrade.Unproven, OriginRules.Grade(e.Steps![1].Origin!));
    }

    [Fact]
    public async Task G1_a_step_that_isnt_there_to_run_tests_passes_without_claiming_any_ran()
    {
        using var f = new Fixture();
        f.Start(Sum("add", "calc.py"));
        var (_, e) = await VerifyAsync(f, Fixture.Profile(Fixture.Step("build", tests: false)), f.Branch("work", ("calc.py", "add\r\n# more\r\n")));
        Assert.Equal((CheckOutcome.Passed, null, "Passed."), (e.Outcome, e.Tests, e.Note));
        Assert.Null(e.Broke);   // nothing to see: no step claims to have tested anything
    }

    // ---------------------------------------------------------------- G3: tests that must run, and which ones

    [Fact]
    public async Task G3a_a_test_command_that_runs_nothing_isnt_a_pass_whatever_the_step_before_it_ran()
    {
        using var f = new Fixture();
        f.Start([("tests/A.t", "ok\n"), ("lib.py", "x = 1\n"), .. Fixture.Suite, .. Fixture.Script("npmtest", "echo ^> test\necho ^> node --test\necho # tests 0\necho # pass 0", "echo '> test'; echo '> node --test'; echo '# tests 0'; echo '# pass 0'")]);
        // The wrapper is there to run tests, as the person said, with how its output is read.
        var wrapper = Fixture.Step("npmtest");
        wrapper.CountPattern = @"(?m)^# pass (\d+)";
        var profile = Fixture.Profile(Fixture.Step("suite"), wrapper);
        var e = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Base);
        Assert.Equal(CheckOutcome.Incomplete, e.Outcome);
        Assert.Contains("npmtest", e.Note);
        Assert.Contains("no test ran in it", e.Note);
        // Each step has its own count: the first suite's test isn't the wrapper's.
        Assert.Equal((1, 0), (e.Steps![0].Executed, e.Steps[1].Executed));

        // A step that is there to run tests and has no way to say how many: not a pass either, and it says what is needed.
        var mute = Fixture.Step("npmtest");
        mute.CountPattern = null;
        var silent = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Fixture.Step("suite"), mute), f.Base);
        Assert.Equal(CheckOutcome.Incomplete, silent.Outcome);
        Assert.Contains("needs a report file or a pattern", silent.Note);

        // More than one must run, when the person says so.
        var two = Fixture.Step("suite");
        two.MinTests = 2;
        var few = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(two), f.Base);
        Assert.Equal(CheckOutcome.Incomplete, few.Outcome);
        Assert.Contains("1 test ran in it where at least 2 must", few.Note);
    }

    [Fact]
    public async Task G3b_a_test_swapped_for_another_is_named_as_missing_though_the_count_is_the_same()
    {
        using var f = new Fixture();
        f.Start([("tests/A.t", "ok\n"), ("tests/B.t", "ok\n"), ("lib.py", "x = 1\n"), .. Fixture.Suite,
            .. Fixture.Reads]);
        f.Repo.Git("switch", "-q", "-c", "swap", "main");
        f.Repo.Git("rm", "-q", "tests/B.t");
        // Another test, with other contents: a file with B's very contents under a new name is B renamed, to Git and to what flags a deleted test.
        f.Repo.Commit(("tests/Z.t", "a test of something else\n"), ("lib.py", "x = 2\n"));
        var swapped = f.Head();
        f.Repo.Git("switch", "-q", "main");

        // By name: B is missing, and Z doesn't make up for it.
        var (_, e) = await VerifyAsync(f, Fixture.Profile(Named("reads")), swapped);
        Assert.Equal(CheckOutcome.FewerTests, e.Outcome);
        Assert.Equal(["suite.B"], e.Missing!);
        Assert.Contains("without a test that ran on the commit the run started from: suite.B", e.Note);
        Assert.Contains("1 test ran that didn't run there, which doesn't make up for it", e.Note);

        // By number only, the same go isn't a pass (rules of version 3, stricter than before): the work deleted a test
        // file, so as many tests as before can be other tests.
        var (_, counted) = await VerifyAsync(f, Fixture.Profile(Fixture.Step("reads")), swapped);
        Assert.Equal((CheckOutcome.Incomplete, true), (counted.Outcome, counted.CountOnly));
        Assert.Contains("the same number can be other tests", counted.Note);
        Assert.Contains("deleted a test file (tests/B.t)", counted.Note);
        // Beside it: work that only adds a test, by number only, still passes, and says what a number can't show.
        var (_, added) = await VerifyAsync(f, Fixture.Profile(Fixture.Step("reads")), f.Branch("added", ("tests/C.t", "ok\n"), ("lib.py", "x = 5\n")));
        Assert.True(added.Outcome == CheckOutcome.Passed, added.Note);
        Assert.Equal((true, 3), (added.CountOnly, added.Steps!.Single().Executed));
        Assert.Contains(added.Reasons!, r => r.Contains("Only how many is known, not which"));

        // Fewer by number is caught by number.
        f.Repo.Git("switch", "-q", "-c", "fewer", "main");
        f.Repo.Git("rm", "-q", "tests/B.t");
        f.Repo.Commit(("lib.py", "x = 3\n"));
        var fewer = f.Head();
        f.Repo.Git("switch", "-q", "main");
        var (_, less) = await VerifyAsync(f, Fixture.Profile(Fixture.Step("reads")), fewer);
        Assert.Equal(CheckOutcome.FewerTests, less.Outcome);
        Assert.Contains("1 test where 2 ran", less.Note);

        // A test added, and none gone: a pass, by name.
        var (_, more) = await VerifyAsync(f, Fixture.Profile(Named("reads")), f.Branch("more", ("tests/C.t", "ok\n"), ("lib.py", "x = 4\n")));
        Assert.Equal((CheckOutcome.Passed, null), (more.Outcome, more.CountOnly));
        Assert.Contains(more.Reasons!, r => r.Contains("every test that ran on the commit the run started from (2) ran here, by name"));
    }

    // ---------------------------------------------------------------- G4: an old failure and a new one

    [Fact]
    public async Task G4_a_new_error_beside_an_old_failing_test_isnt_called_there_before()
    {
        using var f = new Fixture();
        f.Start([("tests/A.t", "ok\n"), ("tests/Old.t", "fail\n"), ("extra.txt", "\n"),
            .. Fixture.Script("noisy", "call .\\suite.cmd\ntype extra.txt\nexit /b 1", "sh suite.sh; cat extra.txt; exit 1"), .. Fixture.Suite]);
        var profile = Fixture.Profile(Fixture.Step("noisy"));

        // Same exit code, same count of passes, the old failure still named; and something new that no pattern knows.
        var worse = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Branch("worse", ("extra.txt", "ImportError: cannot import name 'total' from 'lib'\n")), f.Base);
        Assert.Equal(CheckOutcome.UnclassifiedFailure, worse.Outcome);
        Assert.Contains("ImportError: cannot import name 'total' from 'lib'", worse.Note);
        Assert.Contains("whether this is the same failure isn't known", worse.Note);

        // A new failure with a name is the work's, whatever old one stands beside it.
        var named = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Branch("named", ("tests/New.t", "fail\n")), f.Base);
        Assert.Equal(CheckOutcome.Failed, named.Outcome);
        Assert.Contains("New in this run: test suite.New", named.Note);
        Assert.Contains("1 failure besides was there before", named.Note);

        // Nothing changed about the failure: it was there before, and still isn't a pass.
        var same = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Branch("same", ("unrelated.txt", "x\n")), f.Base);
        Assert.Equal(CheckOutcome.ExistingFailure, same.Outcome);
        Assert.Contains("it was there before; it still isn't passing", same.Note);
        Assert.Equal(f.Base, same.BaselineCommit);

        // The old failing test is mended and nothing else is wrong: the step now ends... still 1 here (the script always fails), so use the plain suite.
        var plain = Fixture.Profile(Fixture.Step("suite"));
        var mended = await f.Runner.RunAsync(f.Repo.Root, f.Run, plain, f.Branch("mended", ("tests/Old.t", "ok\n")), f.Base);
        Assert.Equal((CheckOutcome.Passed, 2), (mended.Outcome, mended.Tests));
    }

    [Fact]
    public void G4_a_failure_is_old_only_when_nothing_could_be_hiding_a_new_one()
    {
        const string there = "the commit the run started from";
        const string old = "  Failed Old.Test [12 ms]\nPassed: 9 tests\n";
        static FailedStep Step(string said, int code = 1, int? ran = 10, bool cut = false, string[]? names = null) => new(1, code, said, cut, ran, names?.ToDictionary(n => new TestCase(n), _ => 1));
        string Outcome(FailedStep now, FailedStep? was, bool passedThere = false) => FailureComparison.Classify(now, was, passedThere, null, there).Outcome;

        // The same in every way that is looked at (a time that differs is noise): there before.
        Assert.Equal(CheckOutcome.ExistingFailure, Outcome(Step("  Failed Old.Test [48 ms]\nPassed: 9 tests\n"), Step(old)));
        // It passed there: new.
        Assert.Equal(CheckOutcome.Failed, Outcome(Step(old), null, passedThere: true));
        // It never ran there: not known.
        Assert.Equal(CheckOutcome.UnclassifiedFailure, Outcome(Step(old), null));
        // Another exit code, as when the test host itself dies, though what it names is the same.
        var crashed = FailureComparison.Classify(Step(old + "The active test run was aborted. Reason: Test host process crashed\n", code: 134), Step(old), false, null, there);
        Assert.Equal(CheckOutcome.UnclassifiedFailure, crashed.Outcome);
        Assert.Contains("exit code 134 here, 1 there", crashed.Note);
        // The same exit code and the same named failure, and a crash said in words nothing here has a name for.
        var said = FailureComparison.Classify(Step(old + "The active test run was aborted. Reason: Test host process crashed\n"), Step(old), false, null, there);
        Assert.Equal(CheckOutcome.UnclassifiedFailure, said.Outcome);
        Assert.Contains("Test host process crashed", said.Note);
        // Fewer tests ran: something stopped before the rest.
        Assert.Equal(CheckOutcome.UnclassifiedFailure, Outcome(Step(old, ran: 4), Step(old)));
        // By name: a test that ran there didn't run here, though as many ran.
        Assert.Equal(CheckOutcome.UnclassifiedFailure, Outcome(Step(old, names: ["A", "Z"]), Step(old, names: ["A", "B"])));
        // Output cut for length on either side: part of it was never compared.
        Assert.Equal(CheckOutcome.UnclassifiedFailure, Outcome(Step(old, cut: true), Step(old)));
        Assert.Equal(CheckOutcome.UnclassifiedFailure, Outcome(Step(old), Step(old, cut: true)));
        // A second failure with a name: new, and the old one is still said to be old.
        var two = FailureComparison.Classify(Step(old + "src/A.cs(10,5): error CS0103: The name 'x' does not exist\n"), Step(old), false, null, there);
        Assert.Equal(CheckOutcome.Failed, two.Outcome);
        Assert.Contains("New in this run: src/A.cs: error CS0103", two.Note);
        // Says something else, with nothing in it that has a name: not known.
        Assert.Equal(CheckOutcome.UnclassifiedFailure, Outcome(Step("it broke\n"), Step("it broke differently\n")));
        // The same decision every time for the same input.
        Assert.Equal(Outcome(Step(old, ran: 4), Step(old)), Outcome(Step(old, ran: 4), Step(old)));
    }

    [Fact]
    public void G4_only_a_failure_the_work_made_is_sent_back_to_be_mended_unasked()
    {
        static bool? Auto(string outcome)
        {
            var run = EngineeringSchedulerTests.Checked(outcome);
            return EngineeringScheduler.Unsettled(run)?.Auto;
        }
        Assert.True(Auto(CheckOutcome.Failed));
        Assert.False(Auto(CheckOutcome.ExistingFailure));
        Assert.False(Auto(CheckOutcome.UnclassifiedFailure));
        Assert.False(Auto(CheckOutcome.Incomplete));
        Assert.False(Auto(CheckOutcome.FewerTests));
    }

    // ---------------------------------------------------------------- G5: what two goes can't share

    private static (string, string)[] Exclusive(string held) =>
    [
        ("where.txt", held + "\n"), .. Fixture.Script("exclusive",
            "set /p W=<where.txt\nif exist \"!W!\" (\n  echo someone else has it\n  exit /b 1\n)\necho mine> \"!W!\"\nping -n 2 127.0.0.1 >nul\ndel \"!W!\"\necho Passed: 1 tests",
            "W=$(cat where.txt)\nif [ -e \"$W\" ]; then echo 'someone else has it'; exit 1; fi\necho mine > \"$W\"\nsleep 1\nrm \"$W\"\necho 'Passed: 1 tests'"),
    ];

    [Fact]
    public async Task G5_goes_that_share_something_take_turns_whichever_run_they_are_for()
    {
        using var f = new Fixture();
        using var shared = new TempFolder();
        f.Start(Exclusive(Path.Combine(shared.Path, "held")));
        var resource = "db-" + Guid.NewGuid().ToString("N")[..8];
        var profile = Fixture.Profile(Fixture.Step("exclusive"));
        profile.Resources = [resource];
        // Another run altogether, with a runner of its own, as another lead's run in the same LlamaTree would be.
        using var otherData = new TempFolder();
        var other = new CheckRunner(new EngineeringStore(otherData.Path));
        var otherRun = new EngineeringRun { RunId = "run2", PlanRevision = 1, RepoIdentity = f.Repo.Root, BaseCommit = f.Base };

        for (var round = 0; round < 3; round++)
        {
            var both = await Task.WhenAll(f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Base), other.RunAsync(f.Repo.Root, otherRun, profile, f.Base), f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Base));
            Assert.All(both, e => Assert.Equal(CheckOutcome.Passed, e.Outcome));
        }
    }

    [Fact]
    public async Task G5_a_turn_is_waited_for_can_be_given_up_and_is_always_given_back()
    {
        var (db, port) = ("db-" + Guid.NewGuid().ToString("N")[..8], "port-" + Guid.NewGuid().ToString("N")[..8]);
        for (var round = 0; round < 3; round++)
        {
            var first = await CheckLeases.AcquireAsync([db, port], default);

            // Something else altogether isn't kept waiting.
            (await CheckLeases.AcquireAsync(["unrelated-" + Guid.NewGuid().ToString("N")[..8]], default)).Dispose();

            // A second go that needs one of them waits: it says so, and doesn't get it.
            var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var giveUp = new CancellationTokenSource();
            var second = CheckLeases.AcquireAsync([port.ToUpperInvariant() + " "], giveUp.Token, name => waiting.TrySetResult(name));
            Assert.Equal(port, await waiting.Task.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.False(second.IsCompleted);

            // A third waits behind it, asking for both in the other order: the order they are taken in is always the same, so nobody holds what the other waits for.
            var third = CheckLeases.AcquireAsync([port, db], default);

            // The second gives up: it held nothing, and the third isn't left behind it.
            giveUp.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
            Assert.False(third.IsCompleted);
            first.Dispose();
            first.Dispose();   // letting go twice lets go once
            var got = await third.WaitAsync(TimeSpan.FromSeconds(30));
            got.Dispose();

            // Everything was given back: both are free at once.
            using var free = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            (await CheckLeases.AcquireAsync([db, port], free.Token)).Dispose();
        }
    }

    [Fact]
    public async Task G5_another_process_that_holds_it_is_waited_for_too()
    {
        var db = "db-" + Guid.NewGuid().ToString("N")[..8];
        // Another LlamaTree on this machine has it: it holds the file open, alone. (Played here by a second handle in this process.)
        Directory.CreateDirectory(Path.GetDirectoryName(CheckLeases.FileOf(db))!);
        var theirs = new FileStream(CheckLeases.FileOf(db), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
        var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mine = CheckLeases.AcquireAsync([db], default, name => waiting.TrySetResult(name));
        Assert.Equal(db, await waiting.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.False(mine.IsCompleted);
        theirs.Dispose();
        (await mine.WaitAsync(TimeSpan.FromSeconds(30))).Dispose();
        File.Delete(CheckLeases.FileOf(db));
    }

    [Fact]
    public async Task G5_a_go_that_is_stopped_while_it_waits_holds_nothing_afterwards()
    {
        using var f = new Fixture();
        using var shared = new TempFolder();
        f.Start(Exclusive(Path.Combine(shared.Path, "held")));
        var profile = Fixture.Profile(Fixture.Step("exclusive"));
        profile.Resources = ["db-" + Guid.NewGuid().ToString("N")[..8]];
        var held = await CheckLeases.AcquireAsync(profile.Resources, default);
        using var stop = new CancellationTokenSource();
        var go = f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Base, ct: stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => go);
        held.Dispose();
        // It runs now, and its log says nothing of a wait.
        var e = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Base);
        Assert.Equal(CheckOutcome.Passed, e.Outcome);
        Assert.DoesNotContain("[waited", f.Log(e));
    }

    // ---------------------------------------------------------------- G6: a branch that moved

    /// <summary>A run whose result <paramref name="candidate"/> was checked and passed, as the run holds it.</summary>
    private static async Task ResultAsync(Fixture f, CheckProfile profile, string candidate)
    {
        f.Run.Checks = [profile];
        var (before, e) = await VerifyAsync(f, profile, candidate);
        Assert.Equal(CheckOutcome.Passed, e.Outcome);
        f.Run.Preflight = new EngineeringPreflight { Id = "p1", Checks = [before] };
        f.Run.Evidence.Add(e);
    }

    private static (string, string)[] Project =>
    [
        ("tests/A.t", "ok\n"), ("tests/B.t", "ok\n"), ("lib.py", "x = 1\n"), .. Fixture.Suite,
        .. Fixture.Reads,
    ];

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task G6_a_moved_branch_whose_tests_or_the_results_are_no_longer_all_run_isnt_offered(bool byName, bool branchLoses)
    {
        using var f = new Fixture();
        f.Start(Project);
        var profile = Fixture.Profile(byName ? Named("reads") : Fixture.Step("reads"));
        // One side adds a test and a list of what to run; the other adds a test that the list leaves out.
        (string, string)[] listed(string own) => [($"tests/{own}.t", "ok\n"), ("only.txt", $"A\nB\n{own}\n"), ("lib.py", "x = 2\n")];
        var candidate = branchLoses ? f.Branch("work", listed("C")) : f.Branch("work", ("tests/C.t", "ok\n"), ("lib.py", "x = 2\n"));
        await ResultAsync(f, profile, candidate);
        var verified = f.Run.Evidence.Single();
        f.Repo.Commit(branchLoses ? [("tests/D.t", "ok\n")] : [("tests/D.t", "ok\n"), ("only.txt", "A\nB\nD\n")]);

        var (landing, evidence) = await EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, "l1", DateTime.UtcNow);
        Assert.Equal(LandingOutcome.NotPassed, landing.Outcome);
        Assert.False(landing.Takeable);
        Assert.Equal(false, landing.Reviewed);
        var e = Assert.Single(evidence);
        Assert.Equal(CheckOutcome.FewerTests, e.Outcome);
        var lost = branchLoses ? "suite.D" : "suite.C";
        if (byName)
        {
            Assert.Equal([lost], landing.Missing);
            Assert.Contains(lost, landing.Note);
            Assert.Contains(branchLoses ? "that ran on your branch as it was" : "that ran on the run's result", landing.Note);
        }
        else
        {
            // Three ran, as many as either side ran alone: by number that would have passed. Both sides' own tests make four.
            Assert.Contains("ran 3 tests", landing.Note);
            Assert.Contains("there would be 4", landing.Note);
            Assert.Contains("Only how many ran is known, not which", landing.Note);
        }
        Assert.Contains("Nothing is offered to take", landing.Note);
        // What the run itself came to isn't touched by it.
        Assert.Same(verified, f.Run.Evidence.Single());
        Assert.Equal(CheckOutcome.Passed, verified.Outcome);
    }

    [Fact]
    public async Task G6_a_moved_branch_that_keeps_the_tests_of_both_is_offered_as_checked_and_not_as_reviewed()
    {
        using var f = new Fixture();
        f.Start(Project);
        var profile = Fixture.Profile(Named("reads"));
        var candidate = f.Branch("work", ("tests/C.t", "ok\n"), ("lib.py", "x = 2\n"));
        await ResultAsync(f, profile, candidate);
        f.Repo.Commit(("tests/D.t", "ok\n"));
        var before = f.Repo.Snapshot();

        var (landing, evidence) = await EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, "l1", DateTime.UtcNow);
        Assert.Equal((LandingOutcome.Passed, true, false), (landing.Outcome, landing.Takeable, landing.Reviewed));
        var e = Assert.Single(evidence);
        Assert.Equal((CheckOutcome.Passed, 4, landing.Tree), (e.Outcome, e.Tests, e.TreeId));
        Assert.Contains("checked, not verified", landing.Note);
        Assert.Contains(landing.Compared, c => c.Contains("every test that ran on your branch as it was") && c.Contains("every test that ran on the run's result (3) ran here, by name"));
        Assert.Contains(landing.Compared, c => c.Contains("With lib.py broken in a copy its tests ran and came out differently"));
        Assert.Equal((candidate, f.Head()), (landing.Result, landing.Tip));
        Assert.Equal(before, f.Repo.Snapshot());   // the person's folder, index and branch: as they were
    }

    [Fact]
    public async Task G6_a_branch_that_moves_again_while_its_combination_is_checked_is_checked_again()
    {
        using var f = new Fixture();
        f.Start(Project);
        var profile = Fixture.Profile(Named("reads"));
        var candidate = f.Branch("work", ("tests/C.t", "ok\n"), ("lib.py", "x = 2\n"));
        await ResultAsync(f, profile, candidate);
        f.Repo.Commit(("tests/D.t", "ok\n"));
        var first = f.Head();
        var moves = 0;
        // The checks have just been run for the branch as it was; it moves before the answer is given.
        var (landing, evidence) = await EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, "l1", DateTime.UtcNow, checkedOnce: () =>
        {
            if (moves++ == 0) f.Repo.Commit(("tests/E.t", "ok\n"));
            return Task.CompletedTask;
        });
        Assert.True(landing.Outcome == LandingOutcome.Passed, landing.Note);
        Assert.Equal((LandingOutcome.Passed, 1), (landing.Outcome, landing.MovedAgain));
        Assert.NotEqual(first, landing.Tip);
        Assert.Equal(f.Head(), landing.Tip);
        Assert.Equal(5, Assert.Single(evidence).Tests);   // A, B, C, D and E: the branch as it is now

        // One that never rests: nothing is offered, and it says why.
        var (restless, none) = await EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, "l2", DateTime.UtcNow, checkedOnce: () =>
        {
            f.Repo.Commit(("notes-" + Guid.NewGuid().ToString("N")[..6] + ".txt", "x\n"));
            return Task.CompletedTask;
        });
        Assert.Equal((LandingOutcome.Unknown, false), (restless.Outcome, restless.Takeable));
        Assert.Contains("kept moving", restless.Note);
        Assert.Empty(none);

        // The person merges the result themselves while it is being checked: the second look finds it there, and
        // nothing of the first look (made against the branch as it was) is left on what is said.
        var merged = 0;
        var (taken, left) = await EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, "l3", DateTime.UtcNow, checkedOnce: () =>
        {
            if (merged++ == 0) f.Repo.Git("merge", "-q", "--no-edit", candidate);
            return Task.CompletedTask;
        });
        Assert.Equal((LandingOutcome.Taken, 1, null, null), (taken.Outcome, taken.MovedAgain, taken.Commit, taken.Reviewed));
        Assert.Empty(left);
        Assert.Empty(taken.Compared);
        Assert.Empty(taken.Missing);
    }

    [Fact]
    public async Task G6_a_branch_that_is_at_the_result_already_is_said_to_hold_it_and_isnt_offered_it_again()
    {
        using var f = new Fixture();
        f.Start(Project);
        var profile = Fixture.Profile(Named("reads"));
        var candidate = f.Branch("work", ("tests/C.t", "ok\n"), ("lib.py", "x = 2\n"));
        await ResultAsync(f, profile, candidate);

        // Not taken yet: the result itself is what would land, with the one command that takes it.
        var (before, _) = await EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, "l1", DateTime.UtcNow);
        Assert.Equal((LandingOutcome.AsItIs, candidate, true), (before.Outcome, before.Commit, before.Takeable));

        // The person takes it, as they were told to. Asked again, the branch is said to hold it: there is nothing to apply.
        f.Repo.Git("merge", "-q", "--ff-only", candidate);
        Assert.Equal(candidate, f.Head());
        var (after, evidence) = await EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, "l2", DateTime.UtcNow);
        Assert.Equal((LandingOutcome.Taken, null, false), (after.Outcome, after.Commit, after.Takeable));
        Assert.Contains("already holds the result", after.Note);
        Assert.Contains("exactly the result", after.Note);
        Assert.Empty(evidence);
        Assert.Null(EngineeringBoard.Landing(after, current: false, historical: false)["command"]);
        Assert.True(EngineeringBoard.Landing(after, current: false, historical: false)["contained"]!.GetValue<bool>());
    }

    // ---------------------------------------------------------------- the one policy

    /// <summary>A go that ended well, as the runner leaves it: a build, then a step that ran <paramref name="ran"/> tests.</summary>
    private static (CheckProfile Profile, EngineeringEvidence E) Ended(int? ran = 10, string? counted = Counting.Count, string? names = null, string? problem = null, string? elsewhere = null, bool inCopy = false, int min = 1)
    {
        var profile = new CheckProfile { Id = "checks", Name = "Checks", Steps = [new CheckStep { Executable = "make" }, new CheckStep { Executable = "runner", Tests = true, CountPattern = "x", MinTests = min }] };
        return (profile, new EngineeringEvidence
        {
            ProfileId = "checks", Outcome = CheckOutcome.Passed, Note = "Passed.", Tests = ran,
            Steps =
            [
                new StepEvidence { Step = 0, Command = "make", Ran = true, ExitCode = 0 },
                new StepEvidence { Step = 1, Command = "runner", Tests = true, Ran = true, ExitCode = 0, Executed = ran, Passed = ran, Counted = counted, NamesRef = names, Problem = problem, Elsewhere = elsewhere, InCopy = inCopy },
            ],
        });
    }

    private static Expected Before(int? ran = 10, string? names = null, string? unavailable = null, bool didRun = true, string where = Verifier.Start) =>
        new(where, unavailable, unavailable != null ? null : [new StepEvidence { Ran = true, ExitCode = 0 }, new StepEvidence { Tests = true, Ran = didRun, ExitCode = didRun ? 1 : null, Executed = ran, Counted = Counting.Count, NamesRef = names }]);

    private static readonly Dictionary<string, string[]> Kept = new()
    {
        ["ab"] = ["A", "B"], ["abc"] = ["A", "B", "C"], ["abd"] = ["A", "B", "D"], ["abcd"] = ["A", "B", "C", "D"], ["az"] = ["A", "Z"],
    };

    private static TestNames? Names(string reference) => Kept.TryGetValue(reference, out var names) ? TestCount.Parse(TestCount.Header + "\n" + string.Join("\n", names.Select(n => "+ " + n))) : null;

    private static EngineeringEvidence Judge((CheckProfile Profile, EngineeringEvidence E) go, Expected[] expected, bool? noticed = true, StepEvidence[]? common = null) =>
        CheckPolicy.Assess(go.Profile, go.E, expected, [true, noticed], Names, common);

    [Fact]
    public void A_go_that_ended_well_is_a_pass_only_with_enough_behind_it()
    {
        // Everything in place: a pass, and it says what it rests on.
        var pass = Judge(Ended(), [Before()]);
        Assert.Equal(CheckOutcome.Passed, pass.Outcome);
        Assert.Contains(pass.Reasons!, r => r.Contains("10 tests ran, no fewer than on the commit the run started from (10)"));
        // The same input, the same decision.
        Assert.Equal(pass.Outcome, Judge(Ended(), [Before()]).Outcome);
        // The starting commit failed some tests and ran them all: a candidate that mends them can still pass.
        Assert.Equal(CheckOutcome.Passed, Judge(Ended(ran: 10), [Before(ran: 10)]).Outcome);

        // Nothing to compare with.
        var none = Judge(Ended(), [Before(unavailable: "LlamaTree couldn't try the checks there: the disk is full.")]);
        Assert.Equal(CheckOutcome.Incomplete, none.Outcome);
        Assert.Contains("nothing to compare with on the commit the run started from: LlamaTree couldn't try the checks there: the disk is full", none.Note);
        // The starting commit never got as far as its tests (its build failed): which tests there were isn't known.
        // The same step ended badly there and showed no test: it may have stopped before them, so nothing is known.
        Assert.Equal(CheckOutcome.Incomplete, Judge(Ended(), [Before(ran: null)]).Outcome);
        // It ended well there and its report lists no test: a project with no tests yet has none to go missing.
        Expected Empty(int? ran, string? counted) => new(Verifier.Start, null, [new StepEvidence { Ran = true, ExitCode = 0 }, new StepEvidence { Tests = true, Ran = true, ExitCode = 0, Executed = ran, Passed = ran, Counted = counted }]);
        var noTests = Judge(Ended(), [Empty(0, Counting.Report)]);
        Assert.Equal(CheckOutcome.Passed, noTests.Outcome);
        Assert.Contains(noTests.Reasons!, r => r.Contains("ended well and its report lists no test, so there was none there to go missing"));
        // Rules of version 2, stricter than before (A2): ending well with nothing that says which tests ran isn't
        // "there were none". Its tests may have run unread, so tests gone since couldn't be told.
        var unread = Judge(Ended(), [Empty(null, null)]);
        Assert.Equal(CheckOutcome.Incomplete, unread.Outcome);
        Assert.Contains("ended well and nothing says which tests it ran, or that it ran none", unread.Note);
        var blind = Judge(Ended(), [Before(ran: null, didRun: false)]);
        Assert.Equal(CheckOutcome.Incomplete, blind.Outcome);
        Assert.Contains("didn't get as far as showing which tests it runs", blind.Note);

        // The wrong checkout: what a runner says it tested, or a broken file it didn't notice, or nothing either way.
        Assert.Contains("which isn't in the copy LlamaTree gave it", Judge(Ended(elsewhere: "/home/me/project/bin/Tests.dll"), [Before()]).Note);
        Assert.Equal(CheckOutcome.Incomplete, Judge(Ended(), [Before()], noticed: false).Outcome);
        var unseen = Judge(Ended(), [Before()], noticed: null);
        Assert.Equal(CheckOutcome.Incomplete, unseen.Outcome);
        Assert.Contains("Nothing shows that \"runner\" tests the copy it's given", unseen.Note);
        // Rules of version 3, stricter than before: a test file the runner names inside the copy no longer settles a
        // broken file that went unnoticed, or one never tried. Where the test file is doesn't say which application
        // code it loaded.
        var named = Judge(Ended(inCopy: true), [Before()], noticed: false);
        Assert.Equal(CheckOutcome.Incomplete, named.Outcome);
        Assert.Contains("went on passing with", named.Note);
        Assert.Equal(CheckOutcome.Incomplete, Judge(Ended(inCopy: true), [Before()], noticed: null).Outcome);
        // What does settle it: the application code the test process was seen to load is the copy's own build. Then
        // no file needs breaking, and one that went unnoticed only says the tests don't cover that file.
        (CheckProfile Profile, EngineeringEvidence E) Loaded(string state = OriginState.Shown, bool inCopy = true, bool preview = false)
        {
            var go = Ended(inCopy: inCopy);
            go.E.Steps![1].Origin = new StepOrigin(1, preview ? "python" : "dotnet", preview, preview ? OriginFact.NotApplicable("Python runs from source: nothing is built.") : OriginFact.Shown("App.dll (aaaaaaaaaaaa) was built in the copy."),
                OriginFact.Shown("10 tests ran."), new OriginFact(state, "The test process loaded App.dll (aaaaaaaaaaaa), the same contents as the build in the copy."), StepOrigin.BehaviourNotAsked);
            return go;
        }
        foreach (var noticed in new bool?[] { false, null, true })
        {
            var strict = Judge(Loaded(), [Before()], noticed);
            Assert.True(strict.Outcome == CheckOutcome.Passed, strict.Note);
            Assert.Contains(strict.Reasons!, r => r.Contains("tested this candidate: The test process loaded App.dll"));
            Assert.Equal(OriginGrade.Strict, OriginRules.Grade(strict.Steps![1].Origin!));
        }
        // Seen to load other code than was built there: not this candidate, whatever a broken file showed.
        var other = Judge(Loaded(OriginState.Contradicted), [Before()], noticed: true);
        Assert.Equal(CheckOutcome.Incomplete, other.Outcome);
        Assert.Contains("didn't test this candidate", other.Note);
        // Looked into and not seen (no process said what it loaded): a file broken in the copy decides, as it does without.
        Assert.Equal(CheckOutcome.Incomplete, Judge(Loaded(OriginState.NotShown), [Before()], noticed: false).Outcome);
        var fellBack = Judge(Loaded(OriginState.NotShown), [Before()], noticed: true);
        Assert.Equal((CheckOutcome.Passed, OriginGrade.Noticed), (fellBack.Outcome, OriginRules.Grade(fellBack.Steps![1].Origin!)));
        // A preview (where a module is found from) passes as a preview, and is never called strict.
        var preview = Judge(Loaded(preview: true), [Before()], noticed: null);
        Assert.Equal((CheckOutcome.Passed, OriginGrade.Preview), (preview.Outcome, OriginRules.Grade(preview.Steps![1].Origin!)));
        Assert.Contains(preview.Reasons!, r => r.Contains("This is a preview"));

        // A file broken in the copy that stopped the command before any test ran is evidence of the build only.
        var stopped = Ended();
        (stopped.E.Broke, stopped.E.NoticedBeforeTests) = ("lib.cs", true);
        var builtOnly = Judge(stopped, [Before()], noticed: true);
        Assert.Equal(CheckOutcome.Incomplete, builtOnly.Outcome);
        Assert.Contains("nothing shows that its tests use what it built", builtOnly.Note);
        Assert.Equal((OriginState.Shown, OriginState.NotShown), (builtOnly.Steps![1].Origin!.Build.State, builtOnly.Steps[1].Origin!.Loaded.State));

        // A step whose output names the folder the run was started in: only noticing the broken file will do.
        var back = Ended();
        back.E.Steps![1].Mentioned = "/home/me/project";
        Assert.Contains("the folder the run was started in", Judge(back, [Before()], noticed: false).Note);
        // That is a sign and no more. A test file named inside the copy no longer outweighs it (version 3); the
        // application code seen to be loaded from the copy's own build does.
        var both = Ended(inCopy: true);
        both.E.Steps![1].Mentioned = "/home/me/project";
        Assert.Equal(CheckOutcome.Incomplete, Judge(both, [Before()], noticed: false).Outcome);
        var seen = Loaded();
        seen.E.Steps![1].Mentioned = "/home/me/project";
        Assert.Equal(CheckOutcome.Passed, Judge(seen, [Before()], noticed: false).Outcome);
        // A preview doesn't outweigh it: it asked a second process, and didn't watch the tests.
        var asked = Loaded(inCopy: false, preview: true);
        asked.E.Steps![1].Mentioned = "/home/me/project";
        Assert.Contains("the folder the run was started in", Judge(asked, [Before()], noticed: null).Note);
        var again = Ended();
        again.E.Steps![1].Mentioned = "/home/me/project";
        Assert.Equal(CheckOutcome.Passed, Judge(again, [Before()], noticed: true).Outcome);

        // By number only, and the work took out or rewrote a test: as many as before can be other tests.
        PatchFlag[] took = [new PatchFlag(PatchFlagKind.TestRemoved, "tests/BTests.cs", "deleted a test file")];
        var sameNumber = CheckPolicy.Assess(Ended().Profile, Ended().E, [Before()], [true, true], Names, flags: took);
        Assert.Equal(CheckOutcome.Incomplete, sameNumber.Outcome);
        Assert.Contains("the same number can be other tests", sameNumber.Note);
        // The same work with its tests known by name passes: each one that ran before is seen to run.
        var byName = Ended(ran: 2, counted: Counting.Names, names: "ab");
        Assert.Equal(CheckOutcome.Passed, CheckPolicy.Assess(byName.Profile, byName.E, [Before(ran: 2, names: "ab")], [true, true], Names, flags: took).Outcome);
        // And by number with work that left its tests alone (a snapshot changed is flagged for the person, and isn't a test gone).
        Assert.Equal(CheckOutcome.Passed, CheckPolicy.Assess(Ended().Profile, Ended().E, [Before()], [true, true], Names, flags: [new PatchFlag(PatchFlagKind.SnapshotChanged, "a.snap", "changed a snapshot")]).Outcome);

        // No tests, too few, or a report that can't be relied on.
        Assert.Equal(CheckOutcome.Incomplete, Judge(Ended(ran: 0), [Before()]).Outcome);
        Assert.Equal(CheckOutcome.Incomplete, Judge(Ended(ran: null, counted: null), [Before()]).Outcome);
        Assert.Contains("where at least 12 must run", Judge(Ended(min: 12), [Before()]).Note);
        Assert.Contains("was there before the step ran", Judge(Ended(problem: "The report r.xml was there before the step ran, and the step didn't write it again: it says nothing about this go."), [Before()]).Note);

        // Tests gone: by number, and by name where names are known.
        Assert.Equal(CheckOutcome.FewerTests, Judge(Ended(ran: 9), [Before()]).Outcome);
        var swapped = Judge(Ended(ran: 2, counted: Counting.Names, names: "az"), [Before(ran: 2, names: "ab")]);
        Assert.Equal((CheckOutcome.FewerTests, "B"), (swapped.Outcome, Assert.Single(swapped.Missing!)));

        // A go that didn't end well isn't made into anything else.
        var failed = Ended();
        (failed.E.Outcome, failed.E.Note) = (CheckOutcome.Failed, "It failed.");
        Assert.Equal((CheckOutcome.Failed, "It failed."), (Judge(failed, [Before(unavailable: "x")]).Outcome, failed.E.Note));
        // A run kept before each step's doings were noted: not known, so not a pass.
        var old = Ended();
        old.E.Steps = null;
        Assert.Equal(CheckOutcome.Incomplete, Judge(old, [Before()]).Outcome);
    }

    [Fact]
    public void What_would_land_must_run_the_tests_of_the_branch_and_of_the_result()
    {
        var branch = (string names, int ran) => Before(ran, names, where: "your branch as it was");
        var result = (string names, int ran) => Before(ran, names, where: "the run's result");
        StepEvidence[] start = [new StepEvidence { Ran = true, ExitCode = 0 }, new StepEvidence { Tests = true, Ran = true, ExitCode = 0, Executed = 2 }];

        // By name: both sets are here.
        Assert.Equal(CheckOutcome.Passed, Judge(Ended(ran: 4, counted: Counting.Names, names: "abcd"), [branch("abd", 3), result("abc", 3)]).Outcome);
        // One of the branch's is gone, then one of the result's: each named, with whose it was.
        var lostBranch = Judge(Ended(ran: 3, counted: Counting.Names, names: "abc"), [branch("abd", 3), result("abc", 3)]);
        Assert.Equal((CheckOutcome.FewerTests, "D"), (lostBranch.Outcome, Assert.Single(lostBranch.Missing!)));
        Assert.Contains("your branch as it was", lostBranch.Note);
        var lostResult = Judge(Ended(ran: 3, counted: Counting.Names, names: "abd"), [branch("abd", 3), result("abc", 3)]);
        Assert.Contains("the run's result: C", lostResult.Note);

        // By number: as many as either isn't as many as both. Their totals aren't added up; what both started from is taken off.
        var three = Judge(Ended(ran: 3), [branch(null!, 3), result(null!, 3)], common: start);
        Assert.Equal(CheckOutcome.FewerTests, three.Outcome);
        Assert.Contains("there would be 4", three.Note);
        Assert.Equal((CheckOutcome.Passed, true), (Judge(Ended(ran: 4), [branch(null!, 3), result(null!, 3)], common: start) is var four ? (four.Outcome, four.CountOnly) : default));
        // By number with nothing known of what the two share: not a pass on the larger of the two.
        var unshared = Judge(Ended(ran: 3), [branch(null!, 3), result(null!, 3)]);
        Assert.Equal(CheckOutcome.Incomplete, unshared.Outcome);
        Assert.Contains("how many the two share isn't known", unshared.Note);
        // The branch dropped tests on purpose (it ran fewer than the start): nothing is made of what can't be known.
        Assert.Equal(CheckOutcome.Passed, Judge(Ended(ran: 3), [branch(null!, 1), result(null!, 3)], common: start).Outcome);
        // The result's own go wasn't kept with what each step did: nothing to hold it against.
        Assert.Equal(CheckOutcome.Incomplete, Judge(Ended(ran: 4), [branch(null!, 3), new Expected("the run's result", "what each step did when it was checked wasn't kept", null)]).Outcome);
    }

    // ---------------------------------------------------------------- G2: the starting commit's results come first

    private static (string, string)[] TenTests =>
    [
        .. Enumerable.Range(1, 10).Select(i => ($"tests/T{i}.t", "ok\n")), .. Fixture.Suite,
        .. Fixture.Reads,
    ];

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    public async Task G2_a_writer_done_before_the_starting_commits_tests_are_known_gets_the_verdict_of_one_done_after(bool early, int round)
    {
        _ = round;   // the same thing, several times over: which comes first is set by the test and not by chance
        var (ready, release) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        await using var f = new EngineeringDispatchTests.Fixture(files: TenTests, checks: Fixture.Profile(Named("reads")), attach: false);
        f.Dispatch.BeforeBaselineKept = async _ =>
        {
            ready.TrySetResult();
            if (early) await release.Task;
        };
        f.Dispatch.Attach();
        Assert.True((await f.PlanAsync(("t", "tests/T10.t"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        if (!early) await f.UntilAsync(() => f.Run.Preflight != null, "the checks to be tried on the starting commit");

        // The writer removes a test, so nine run where ten ran, and hands in.
        File.Delete(Path.Combine(f.Attempt(f.Task("t")).Worktree!, "tests", "T10.t"));
        await f.HandInAsync(f.Task("t"));
        if (early)
        {
            // The starting commit's results are ready and held back; the candidate's checks are under way and wait for them.
            await ready.Task.WaitAsync(TimeSpan.FromMinutes(1));
            await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status == WorkStatus.Running, "the candidate's checks to be under way");
            Assert.Null(f.Run.Preflight);
            Assert.Empty(f.Run.Evidence);   // nothing is said meanwhile, least of all a pass
            Assert.NotEqual(RunStatus.Verified, EngineeringScheduler.Status(f.Run));
            release.SetResult();
        }

        await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status == WorkStatus.Failed, "the checks' verdict");
        var e = Assert.Single(f.Run.Evidence);   // one result for the one set of checks, and it is kept
        Assert.Equal(CheckOutcome.FewerTests, e.Outcome);
        Assert.Equal(["suite.T10"], e.Missing!);
        Assert.Contains("without a test that ran on the commit the run started from: suite.T10", f.Kind(TaskKind.Verification).Note);
        Assert.Equal((f.Run.Preflight!.Id, 10), (e.BaselineId, f.Run.Preflight.Checks.Single().Steps![0].Executed));
        Assert.Equal(0, f.Run.FixRound);   // the person's to settle: nothing is sent back for it unasked
        Assert.True(EngineeringBoard.CanAccept(f.Run, f.Kind(TaskKind.Verification)));
    }

    [Fact]
    public async Task G2_a_run_whose_required_tests_all_still_run_and_read_the_candidate_is_verified()
    {
        await using var f = new EngineeringDispatchTests.Fixture(files: TenTests, checks: Fixture.Profile(Named("reads")));
        Assert.True((await f.PlanAsync(("lib", "lib.py"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        File.AppendAllText(Path.Combine(f.Attempt(f.Task("lib")).Worktree!, "lib.py"), "\n# a note\n");
        await f.HandInAsync(f.Task("lib"));
        await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status is WorkStatus.Accepted or WorkStatus.Failed, "the checks' verdict");
        var e = Assert.Single(f.Run.Evidence);
        Assert.True(e.Outcome == CheckOutcome.Passed, e.Note);
        Assert.Equal(("lib.py", true, 10), (e.Broke, e.NoticedSteps!.Single(), e.Tests));
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "the reviewer's session");
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");
        await f.UntilAsync(() => EngineeringScheduler.Status(f.Run) == RunStatus.Verified, "the run to be verified");

        // The record says what the verdict rests on, and the board agrees with it.
        var record = EngineeringRecord.Build(f.Run, r => f.Store.ReadArtifact("run1", r), DateTime.UtcNow);
        var go = record["goes"]!.AsArray().Single()!;
        Assert.Equal((e.TreeId, "lib.py", true, 10, Counting.Names), (go["tree"]!.GetValue<string>(), go["brokenOnPurpose"]!.GetValue<string>(), go["steps"]![0]!["noticedBrokenFile"]!.GetValue<bool>(),
            go["steps"]![0]!["tests"]!.GetValue<int>(), go["steps"]![0]!["knownBy"]!.GetValue<string>()));
        Assert.StartsWith("sha256:", go["steps"]![0]!["names"]!.GetValue<string>());
        Assert.Equal(e.Reasons!, go["why"]!.AsArray().Select(w => w!.GetValue<string>()));
        var page = EngineeringBoard.Page(f.Run);
        Assert.Equal((e.TreeId, record["result"]!["tree"]!.GetValue<string>()), (page["evidence"]![0]!["tree"]!.GetValue<string>(), page["take"]!["tree"]!.GetValue<string>()));
        Assert.Equal(e.Reasons!, page["evidence"]![0]!["reasons"]!.AsArray().Select(w => w!.GetValue<string>()));
        var text = EngineeringRecord.Text(record);
        Assert.Contains("Required tests: must end well and be seen to run at least 1 test, each known by name from what it prints", text);
        Assert.Contains("Broken on purpose in a copy, to see which steps notice: lib.py", text);
    }

    [Fact]
    public async Task G2_a_run_kept_without_what_is_now_held_against_it_has_its_checks_tried_again_when_it_is_opened()
    {
        await using var f = new EngineeringDispatchTests.Fixture(files: TenTests, checks: Fixture.Profile(Named("reads")), attach: false);
        Assert.True((await f.PlanAsync(("t", "tests/T10.t"))).Ok);
        // As an earlier LlamaTree left it, or one closed in the middle: a count for the starting commit, and nothing for each step.
        f.Coordinator.Run.Preflight = new EngineeringPreflight { PlanRevision = 1, Checks = [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed, Tests = 10 }] };
        Assert.False(f.Dispatch.Usable(f.Run));
        f.Dispatch.Attach();
        await f.UntilAsync(() => f.Run.Preflight?.Id != null, "the checks to be tried again on the starting commit");
        var tried = f.Run.Preflight!.Checks.Single();
        Assert.Equal((10, Counting.Names, CheckRunner.EnvironmentOf(f.Run.Checks[0])), (tried.Steps!.Single().Executed, tried.Steps[0].Counted, tried.EnvironmentId));
        Assert.True(f.Dispatch.Usable(f.Run));
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");
        var id = f.Run.Preflight.Id;
        await f.Dispatch.PumpAsync();   // and not tried a second time for the same checks and plan
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");
        Assert.Equal(id, f.Run.Preflight.Id);
    }

    [Fact]
    public async Task G2_when_the_starting_commits_results_cant_be_saved_the_checks_say_so_and_can_be_run_again()
    {
        var failing = true;
        await using var f = new EngineeringDispatchTests.Fixture(files: TenTests, checks: Fixture.Profile(Named("reads")),
            save: (store, run) => failing && run.Preflight != null ? Task.FromException(new IOException("The disk is full.")) : store.SaveAsync(run));
        Assert.True((await f.PlanAsync(("t", "tests/T10.t"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        File.Delete(Path.Combine(f.Attempt(f.Task("t")).Worktree!, "tests", "T10.t"));
        await f.HandInAsync(f.Task("t"));

        // Not an endless wait, and not a pass: the checks ended well and there was nothing to hold them against.
        await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status == WorkStatus.Failed, "the checks' verdict");
        var e = Assert.Single(f.Run.Evidence);
        Assert.Equal(CheckOutcome.Incomplete, e.Outcome);
        Assert.Contains("nothing to compare with on the commit the run started from", e.Note);
        Assert.Contains("couldn't be kept", e.Note);
        Assert.Contains("The disk is full", e.Note);
        Assert.Null(f.Run.Preflight);
        Assert.Equal((0, "retry"), (f.Run.FixRound, EngineeringBoard.Again(f.Run, f.Kind(TaskKind.Verification))));   // no round of mending is spent on it

        // The person has them run again once there is room: tried on the starting commit again, kept, and the candidate held against it.
        failing = false;
        Assert.True((await f.Coordinator.SendAsync(new Retry(f.Kind(TaskKind.Verification).Id, DecisionBinding.Of(f.Coordinator.Run, f.Kind(TaskKind.Verification))))).Ok);
        await f.UntilAsync(() => f.Run.Evidence.Count == 2 && f.Kind(TaskKind.Verification).Status == WorkStatus.Failed, "the checks' verdict, run again");
        Assert.Equal((CheckOutcome.FewerTests, f.Run.Preflight!.Id), (f.Run.Evidence[1].Outcome, f.Run.Evidence[1].BaselineId));
        Assert.Equal(["suite.T10"], f.Run.Evidence[1].Missing!);
    }

    [Fact]
    public async Task G2_a_run_stopped_while_its_checks_wait_for_the_starting_commit_comes_to_rest()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = new EngineeringDispatchTests.Fixture(files: TenTests, checks: Fixture.Profile(Named("reads")), attach: false);
        f.Dispatch.BeforeBaselineKept = async _ =>
        {
            ready.TrySetResult();
            await new TaskCompletionSource().Task;   // never let go: only stopping the run ends it
        };
        f.Dispatch.Attach();
        Assert.True((await f.PlanAsync(("t", "tests/T10.t"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        File.Delete(Path.Combine(f.Attempt(f.Task("t")).Worktree!, "tests", "T10.t"));
        await f.HandInAsync(f.Task("t"));
        await ready.Task.WaitAsync(TimeSpan.FromMinutes(1));
        await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status == WorkStatus.Running, "the candidate's checks to be under way");
        Assert.True((await f.Coordinator.SendAsync(new Cancel())).Ok);
        await f.UntilAsync(() => f.Dispatch.Idle, "the stopped run to come to rest");
        Assert.Empty(f.Run.Evidence);
        Assert.Null(f.Run.Preflight);
    }

    // ---------------------------------------------------------------- what the person sets in the dialog, through to the runner

    private static System.Text.Json.JsonElement Json(object o) => System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(o)).RootElement;

    private static CheckProfile Started(params object[] checkSteps) =>
        EngineeringBoard.Start(Json(new { goal = "Do it.", writer = "claude", checkSteps, shared = "Test database , port 5432,test database" }), ["claude"]).Checks.Single();

    [Fact]
    public void Each_check_is_a_command_or_required_tests_as_the_person_says()
    {
        // A runner LlamaTree reads is there to run tests without being told; a build is a command.
        var known = Started(new { line = "dotnet build" }, new { line = "dotnet test" }, new { line = "uv run pytest -q" }, new { line = "node --test" });
        Assert.Equal([false, true, true, true], known.Steps.Select(s => s.Tests));
        Assert.Equal(["Test database", "port 5432"], known.Resources);
        Assert.Equal("3", new System.Text.RegularExpressions.Regex(known.Steps[3].CountPattern!).Match("# tests 3\n# pass 3\n").Groups[1].Value);

        // What looks like a way of running tests and can't be read is the person's to say, either way.
        foreach (var line in new[] { "npm test", "go test ./...", "mvn test", "make test", "pnpm run test:unit" })
        {
            Assert.Contains("Say what \"" + line + "\" is", Assert.Throws<ArgumentException>(() => Started(new { line })).Message);
            Assert.Contains("Say what", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "Do it.", writer = "claude", checks = line }), ["claude"])).Message);
            Assert.False(Started(new { line, kind = "command" }).Steps[0].Tests);
            Assert.Contains("can't read from it how many ran", Assert.Throws<ArgumentException>(() => Started(new { line, kind = "tests" })).Message);
        }
        // A runner that is read can still be made a plain command: then it claims no tests.
        var plain = Started(new { line = "dotnet test", kind = "command" }).Steps[0];
        Assert.Equal((false, null), (plain.Tests, plain.CountPattern));

        // Required tests, each way of knowing them.
        var junit = Started(new { line = "mvn test", kind = "tests", counted = "junit", value = "target\\surefire-reports/*.xml", min = 40 }).Steps[0];
        Assert.Equal((true, TestReports.JUnit, "target/surefire-reports/*.xml", 40, null), (junit.Tests, junit.Report, junit.ReportPath, junit.MinTests, junit.CountPattern));
        var trx = Started(new { line = "dotnet test --logger trx --results-directory TestResults", kind = "tests", counted = "trx", value = "TestResults/*.trx" }).Steps[0];
        Assert.Equal((TestReports.Trx, 1), (trx.Report, trx.MinTests));
        Assert.Equal(@"^ok \d+ - (.+)$", Started(new { line = "npm test", kind = "tests", counted = "names", value = @"^ok \d+ - (.+)$" }).Steps[0].NamePattern);
        Assert.Equal(@"# pass (\d+)", Started(new { line = "npm test", kind = "tests", counted = "count", value = @"# pass (\d+)" }).Steps[0].CountPattern);

        // And what can't be used is refused before a run starts on it.
        string Refused(object step) => Assert.Throws<ArgumentException>(() => Started(step)).Message;
        Assert.Contains("without \"..\"", Refused(new { line = "mvn test", kind = "tests", counted = "junit", value = "../elsewhere/report.xml" }));
        Assert.Contains("inside the copy", Refused(new { line = "mvn test", kind = "tests", counted = "junit", value = Path.GetFullPath("report.xml") }));
        Assert.Contains("Say where the step writes its report", Refused(new { line = "mvn test", kind = "tests", counted = "trx", value = "" }));
        Assert.Contains("needs a part in brackets", Refused(new { line = "npm test", kind = "tests", counted = "count", value = @"\d+ passed" }));
        Assert.Contains("isn't one LlamaTree can use", Refused(new { line = "npm test", kind = "tests", counted = "names", value = "ok (" }));
        Assert.Contains("Give the pattern", Refused(new { line = "npm test", kind = "tests", counted = "names", value = "" }));

        // What the dialog shows for each before the run is started: how it would be judged, or what is missing.
        var shown = EngineeringBoard.Describe(Json(new { checkSteps = new object[] { new { line = "dotnet build" }, new { line = "dotnet test" }, new { line = "npm test" }, new { line = "npm test", kind = "tests", counted = "junit", value = "junit.xml" }, new { line = "a | b" } } }));
        Assert.StartsWith("Command: passes when it ends well", shown[0]!["text"]!.GetValue<string>());
        Assert.Contains("counted from what it prints: how many, not which", shown[1]!["text"]!.GetValue<string>());
        Assert.Equal((true, true), (shown[2]!["looksLikeTests"]!.GetValue<bool>(), shown[2]!["error"]!.GetValue<string>().StartsWith("Say what")));
        Assert.Contains("each known by name from the JUnit report it writes at junit.xml", shown[3]!["text"]!.GetValue<string>());
        Assert.Contains("only a shell understands", shown[4]!["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task G3_what_the_person_sets_in_the_dialog_is_what_the_runner_holds_the_checks_to()
    {
        using var f = new Fixture();
        f.Start([("tests/A.t", "ok\n"), ("tests/B.t", "ok\n"), ("lib.py", "x = 1\n"), .. Fixture.Suite, .. Fixture.Script("npmtest", "echo ^> test\necho # tests 0\necho # pass 0", "echo '> test'; echo '# tests 0'; echo '# pass 0'")]);
        string Line(string name) => EngineeringBoard.Line(Fixture.Step(name, tests: false));

        // G3a: the wrapper made required tests in the dialog, with how its count is read. It ran none.
        var counted = Started(new { line = Line("suite"), kind = "tests", counted = "count", value = @"Passed: (\d+) tests" }, new { line = Line("npmtest"), kind = "tests", counted = "count", value = @"(?m)^# pass (\d+)" });
        var none = await f.Runner.RunAsync(f.Repo.Root, f.Run, counted, f.Base);
        Assert.Equal(CheckOutcome.Incomplete, none.Outcome);
        Assert.Contains("npmtest", none.Note);
        Assert.Contains("no test ran in it", none.Note);
        // Left a plain command, it claims nothing and the go ends well: the choice is the person's, and it is recorded as made.
        var asCommand = Started(new { line = Line("suite"), kind = "tests", counted = "count", value = @"Passed: (\d+) tests" }, new { line = Line("npmtest"), kind = "command" });
        Assert.Equal((CheckOutcome.Passed, 2), ((await f.Runner.RunAsync(f.Repo.Root, f.Run, asCommand, f.Base)) is var ok ? (ok.Outcome, ok.Tests) : default));

        // G3b: tests known by name, as set in the dialog. One swapped for another is named.
        var named = Started(new { line = Line("suite"), kind = "tests", counted = "names", value = @"^ran (\S+)" });
        f.Repo.Git("switch", "-q", "-c", "swap", "main");
        f.Repo.Git("rm", "-q", "tests/B.t");
        f.Repo.Commit(("tests/Z.t", "ok\n"));
        var swapped = f.Head();
        f.Repo.Git("switch", "-q", "main");
        var (_, e) = await VerifyAsync(f, named, swapped);
        Assert.Equal((CheckOutcome.FewerTests, "suite.B"), (e.Outcome, Assert.Single(e.Missing!)));
    }

    // ---------------------------------------------------------------- report files

    [Fact]
    public void A_report_is_read_for_each_test_by_name_and_refused_when_it_isnt_whole()
    {
        using var folder = new TempFolder();
        string Write(string name, string text)
        {
            File.WriteAllText(folder.File(name), text);
            return folder.File(name);
        }

        // JUnit: passed, failed, errored and skipped, each by class and name; a name used twice is two tests.
        var junit = TestReports.ReadJUnit(Write("j.xml", """
            <testsuites><testsuite name="calc" tests="5">
              <testcase classname="calc.Sum" name="adds"/><testcase classname="calc.Sum" name="adds"/>
              <testcase classname="calc.Sum" name="carries"><failure message="no"/></testcase>
              <testcase classname="calc.Sum" name="overflows"><error/></testcase>
              <testcase name="later"><skipped/></testcase>
            </testsuite></testsuites>
            """));
        Assert.Equal((null, Counting.Report, 2, 2, 1, 4), (junit.Problem, junit.Counted, junit.Passed, junit.Failed, junit.Skipped, junit.Executed));
        Assert.Equal(["calc.Sum.adds", "calc.Sum.adds", "calc.Sum.carries", "calc.Sum.overflows", "calc.later"], junit.Names!.Select(n => n.Name));
        // Kept a line a result, the test in its parts (name, class, suite): the second "adds" is a second line, not another name.
        Assert.Equal("#names 2\n+ adds\tcalc.Sum\tcalc\n+ adds\tcalc.Sum\tcalc\n- carries\tcalc.Sum\tcalc\n- overflows\tcalc.Sum\tcalc\n~ later\t\tcalc", junit.NamesText);
        var kept = TestCount.Parse(junit.NamesText);
        Assert.Equal((4, 3, 2, "calc.later"), (kept.Ran, kept.Executed.Count, kept.Failed.Count, kept.Skipped.Keys.Single().Display));

        // None ran, or all were skipped: a report, and no test that ran to a result.
        Assert.Equal((0, null), (TestReports.ReadJUnit(Write("none.xml", "<testsuite name=\"s\" tests=\"0\"></testsuite>")).Executed, TestReports.ReadJUnit(folder.File("none.xml")).Problem));
        Assert.Equal((0, 2), (TestReports.ReadJUnit(Write("skipped.xml", "<testsuite name=\"s\" tests=\"2\"><testcase name=\"a\"><skipped/></testcase><testcase name=\"b\"><skipped/></testcase></testsuite>")) is var all ? (all.Executed, all.Skipped) : default));
        // Cut short, not XML, or not a report at all.
        Assert.Contains("says 5 tests and lists 1, so the run was cut short", TestReports.ReadJUnit(Write("short.xml", "<testsuite name=\"s\" tests=\"5\"><testcase name=\"a\"/></testsuite>")).Problem);
        Assert.Contains("isn't whole XML", TestReports.ReadJUnit(Write("broken.xml", "<testsuite name=\"s\" tests=\"1\"><testcase name=\"a\"/>")).Problem);
        Assert.Contains("isn't a JUnit report", TestReports.ReadJUnit(Write("other.xml", "<html/>")).Problem);
        Assert.Contains("has no name", TestReports.ReadJUnit(Write("nameless.xml", "<testsuite tests=\"1\"><testcase/></testsuite>")).Problem);

        // TRX: the test's assembly, from the top of the copy, tells one project's test from another's of the same name.
        var copy = Path.Combine(folder.Path, "copy");
        string Trx(string dll, string outcome = "Passed", int total = 2) => $"""
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results><UnitTestResult testId="t1" testName="Calc.Adds(a: 1, b: 2)" outcome="{outcome}"/><UnitTestResult testId="t2" testName="Calc.Skipped" outcome="NotExecuted"/></Results>
              <TestDefinitions><UnitTest id="t1" storage="{Path.Combine(copy, dll)}"/><UnitTest id="t2" storage="{Path.Combine(copy, dll)}"/></TestDefinitions>
              <ResultSummary outcome="Completed"><Counters total="{total}" executed="1" passed="1"/></ResultSummary>
            </TestRun>
            """;
        var trx = TestReports.ReadTrx(Write("a.trx", Trx(Path.Combine("A", "bin", "net10.0", "a.dll"))), copy);
        Assert.Equal((null, 1, 0, 1), (trx.Problem, trx.Passed, trx.Failed, trx.Skipped));
        Assert.Equal(["A/bin/net10.0/a.dll::Calc.Adds(a: 1, b: 2)", "A/bin/net10.0/a.dll::Calc.Skipped"], trx.Names!.Select(n => n.Name));
        Assert.Equal(1, TestReports.ReadTrx(Write("f.trx", Trx("a.dll", "Failed")), copy).Failed);
        Assert.Contains("says 7 tests and lists 2", TestReports.ReadTrx(Write("cut.trx", Trx("a.dll", total: 7)), copy).Problem);
        Assert.Contains("isn't a TRX file", TestReports.ReadTrx(folder.File("j.xml"), copy).Problem);

        // Several reports from one step (several projects) are one set of tests; one that can't be read spoils them all.
        Directory.CreateDirectory(Path.Combine(copy, "TestResults"));
        File.WriteAllText(Path.Combine(copy, "TestResults", "a.trx"), Trx(Path.Combine("A", "a.dll")));
        File.WriteAllText(Path.Combine(copy, "TestResults", "b.trx"), Trx(Path.Combine("B", "b.dll")));
        var step = new CheckStep { Executable = "dotnet", Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/*.trx" };
        var both = TestReports.Read(step, "", copy, new Dictionary<string, (DateTime, long)>());
        Assert.Equal((null, 2, 2), (both.Problem, both.Passed, both.Skipped));
        Assert.Equal(["A/a.dll::Calc.Adds(a: 1, b: 2)", "B/b.dll::Calc.Adds(a: 1, b: 2)"], both.Names!.Where(n => n.Result == TestResult.Passed).Select(n => n.Name));
        // A report that was there before the step and wasn't written again says nothing about this go.
        Assert.Contains("was there before the step ran", TestReports.Read(step, "", copy, TestReports.Find(copy, step.ReportPath)).Problem);
        Assert.Contains("wrote no report at Nowhere/*.trx", TestReports.Read(new CheckStep { Executable = "dotnet", Tests = true, Report = TestReports.Trx, ReportPath = "Nowhere/*.trx" }, "", copy, null).Problem);
        File.WriteAllText(Path.Combine(copy, "TestResults", "b.trx"), "<TestRun");
        Assert.Contains("b.trx can't be relied on", TestReports.Read(step, "", copy, new Dictionary<string, (DateTime, long)>()).Problem);

        // What a .NET run says it tested: inside the copy or not.
        Assert.Equal([@"C:\other\bin\Tests.dll"], TestReports.Tested("  Determining projects to restore...\nTest run for C:\\other\\bin\\Tests.dll (.NETCoreApp,Version=v10.0)\n"));
    }

    [Fact]
    public async Task A_report_counts_only_when_the_step_wrote_it_in_that_go()
    {
        using var f = new Fixture();
        const string report = "<testsuite name=\"suite\" tests=\"2\"><testcase classname=\"suite\" name=\"A\"/><testcase classname=\"suite\" name=\"B\"/></testsuite>\n";
        f.Start([("report.src", report), ("lib.py", "x = 1\n"),
            .. Fixture.Script("writes", "if not exist out mkdir out\ncopy /y report.src out\\junit.xml >nul\necho wrote it", "mkdir -p out && cp report.src out/junit.xml && echo wrote it"),
            .. Fixture.Script("quiet", "echo nothing written", "echo nothing written")]);
        CheckProfile Reported(string script) => Fixture.Profile(new CheckStep
        {
            Executable = Fixture.Step(script).Executable, Arguments = Fixture.Step(script).Arguments, TimeoutSeconds = 60, Tests = true, Report = TestReports.JUnit, ReportPath = "out/junit.xml",
        });

        var fresh = await f.Runner.RunAsync(f.Repo.Root, f.Run, Reported("writes"), f.Base);
        Assert.Equal((CheckOutcome.Passed, 2, Counting.Report), (fresh.Outcome, fresh.Tests, fresh.Steps![0].Counted));
        Assert.Equal("#names 2\n+ A\tsuite\tsuite\n+ B\tsuite\tsuite", f.Store.ReadArtifact("run1", fresh.Steps[0].NamesRef!));

        // No report written: not a pass.
        var none = await f.Runner.RunAsync(f.Repo.Root, f.Run, Reported("quiet"), f.Base);
        Assert.Equal(CheckOutcome.Incomplete, none.Outcome);
        Assert.Contains("the step wrote no report at out/junit.xml", none.Note);

        // A report committed with the repository, which the step doesn't write: it was there before, and says nothing.
        var stale = await f.Runner.RunAsync(f.Repo.Root, f.Run, Reported("quiet"), f.Branch("committed", ("out/junit.xml", report)), f.Base);
        Assert.Equal(CheckOutcome.Incomplete, stale.Outcome);
        Assert.Contains("was there before the step ran", stale.Note);

        // A test gone from the report is missing by name.
        var (_, fewer) = await VerifyAsync(f, Reported("writes"), f.Branch("fewer", ("report.src", "<testsuite name=\"suite\" tests=\"1\"><testcase classname=\"suite\" name=\"A\"/></testsuite>\n")));
        Assert.Equal((CheckOutcome.FewerTests, "suite.B"), (fewer.Outcome, Assert.Single(fewer.Missing!)));
    }

    // ---------------------------------------------------------------- which file is broken to see that the checks read the copy

    [Fact]
    public async Task Work_that_changes_only_data_the_checks_read_is_still_seen_to_be_what_they_test()
    {
        using var f = new Fixture();
        // The suite's first test reads the data: with the data not a number it fails, and the other still runs.
        f.Start([("tests/A.t", "ok\n"), ("tests/B.t", "ok\n"), ("data.csv", "1\n"), ("notes.txt", "what the data is\n"), .. Fixture.Suite,
            .. Fixture.Script("data", "set BROKEN=\nfindstr /c:\"@@@\" data.csv >nul && (echo data.csv: error: not a number& set BROKEN=1)\ncall .\\suite.cmd", "BROKEN=; if grep -q '@@@' data.csv; then echo 'data.csv: error: not a number'; BROKEN=1; fi\nexport BROKEN\nsh suite.sh")]);
        var profile = Fixture.Profile(Named("data"));
        var verifier = new Verifier(f.Runner);
        var before = await verifier.BaselineAsync(f.Run, profile, ["data.csv"], null, default);
        Assert.Null(before.Broke);   // no source file the plan may change: nothing to break there
        var e = await verifier.CandidateAsync(f.Run, profile, f.Branch("work", ("data.csv", "2\n")), before, null, ["data.csv"], default);
        Assert.True(e.Outcome == CheckOutcome.Passed, e.Note);
        Assert.Equal(("data.csv", true), (e.Broke, e.NoticedSteps!.Single()));
        Assert.Equal(OriginGrade.Noticed, OriginRules.Grade(e.Steps!.Single().Origin!));
        Assert.Contains(e.Reasons!, r => r.Contains("aren't source code, tests, settings or documentation"));

        // Work that only changes something written for people isn't broken to see anything (no test loads it), and
        // here there is no source file to try in its place: nothing shows where the tests take their code from.
        var prose = await verifier.CandidateAsync(f.Run, profile, f.Branch("prose", ("notes.txt", "what the data is, at more length\n")), before, null, [], default);
        Assert.Equal((CheckOutcome.Incomplete, null), (prose.Outcome, prose.Broke));
        Assert.Contains("No file could be broken in a copy", prose.Note);
    }

    [Fact]
    public async Task A_check_that_doesnt_notice_what_the_work_changed_isnt_excused_by_noticing_a_file_it_left_alone()
    {
        using var f = new Fixture();
        f.Start([("tests/A.t", "ok\n"), ("tests/B.t", "ok\n"), ("lib.py", "x = 1\n# the code the suite reads, and the larger file\n"), .. Fixture.Suite,
            .. Fixture.Reads,
            .. Fixture.Script("deaf", "call .\\suite.cmd", "sh suite.sh")]);
        var verifier = new Verifier(f.Runner);
        var work = f.Branch("work", ("aaa.py", "y = 2\n"));

        // The file the work added isn't one the suite reads. That it would notice some other file doesn't show that it
        // tests the work: no second file is tried to make up for the first.
        var before = await verifier.BaselineAsync(f.Run, Fixture.Profile(Named("reads")), [], null, default);
        var e = await verifier.CandidateAsync(f.Run, Fixture.Profile(Named("reads")), work, before, null, [], default);
        Assert.Equal((CheckOutcome.Incomplete, "aaa.py", false), (e.Outcome, e.Broke, e.NoticedSteps!.Single()));
        Assert.Contains("went on passing with aaa.py broken", e.Note);
        // Where the work changed the code the suite does read as well, that file is tried next, and settles it.
        var both = await verifier.CandidateAsync(f.Run, Fixture.Profile(Named("reads")), f.Branch("both", ("aaa.py", "y = 2\n"), ("lib.py", "x = 3\n")), before, null, [], default);
        Assert.True(both.Outcome == CheckOutcome.Passed, both.Note);
        Assert.Equal(("aaa.py, then lib.py", true), (both.Broke, both.NoticedSteps!.Single()));
        // Each try keeps its own output, the file it broke, what the checks came to and what each step did: the
        // second isn't written over the first.
        Assert.NotNull(both.Probes);
        Assert.Equal([(1, "aaa.py", CheckOutcome.Passed, false), (2, "lib.py", CheckOutcome.Failed, true)], both.Probes!.Select(t => (t.Number, t.File, t.Outcome, t.Steps.Single().Noticed == true)));
        Assert.All(both.Probes!, t => Assert.Equal((both.CandidateCommit, EngineeringBoard.Line(Named("reads")), 0), (t.Commit, t.Steps.Single().Command, t.Steps.Single().Step)));
        Assert.Equal(2, both.Probes!.Select(t => t.LogRef).OfType<string>().Distinct().Count());
        Assert.Equal(2, both.Probes!.Select(t => t.Id).Where(id => id.Length > 0).Distinct().Count());
        var (firstTry, secondTry) = (f.Store.ReadArtifact("run1", both.Probes![0].LogRef!)!, f.Store.ReadArtifact("run1", both.Probes![1].LogRef!)!);
        Assert.Contains("Passed: 2 tests", firstTry);
        Assert.DoesNotContain("lib.py: error: not code", firstTry);
        Assert.Contains("Passed: 1 tests", secondTry);   // with lib.py broken the test that uses it failed, and the other ran
        Assert.Equal([false, false], both.Probes!.Select(t => t.Steps.Single().BeforeTests == true));
        Assert.Contains("lib.py: error: not code", secondTry);
        Assert.Equal(both.Probes![1].LogRef, both.BrokenLogRef);   // the single field stays what it was: the last try's
        // One file tried is one try, kept the same way; and the checks tried before the work came in keep theirs.
        Assert.Equal(("aaa.py", CheckOutcome.Passed, e.BrokenLogRef), (Assert.Single(e.Probes!).File, e.Probes![0].Outcome, e.Probes![0].LogRef));
        Assert.Equal((before.Broke, before.BrokenLogRef, f.Base), (Assert.Single(before.Probes!).File, before.Probes![0].LogRef, before.Probes![0].Commit));

        before = await verifier.BaselineAsync(f.Run, Fixture.Profile(Named("deaf")), [], null, default);
        var none = await verifier.CandidateAsync(f.Run, Fixture.Profile(Named("deaf")), work, before, null, [], default);
        Assert.Equal((CheckOutcome.Incomplete, false), (none.Outcome, none.NoticedSteps!.Single()));
        Assert.Equal("aaa.py", none.Broke);
    }

    // ---------------------------------------------------------------- what an independent review of the work found

    [Fact]
    public void A_test_that_fails_now_and_passed_before_is_new_by_the_report_whatever_is_printed()
    {
        const string said = "Failed!  - Failed: 1\n";
        static FailedStep Step(string[] failed, int ran = 3) => new(0, 1, said, false, ran, new[] { "A", "B", "C" }.ToDictionary(n => new TestCase(n), _ => 1), failed.ToDictionary(n => new TestCase(n), _ => 1), failed.Length);
        // The same words, exit code and number of tests: only the report tells that another test is the one failing now.
        var moved = FailureComparison.Classify(Step(["B"]), Step(["A"]), false, null, "the start");
        Assert.Equal(CheckOutcome.Failed, moved.Outcome);
        Assert.Contains("B fails", moved.Note);
        Assert.Equal(CheckOutcome.ExistingFailure, FailureComparison.Classify(Step(["A"]), Step(["A"]), false, null, "the start").Outcome);
        // By number alone: more failing than before isn't the old failure.
        var more = FailureComparison.Classify(new FailedStep(0, 1, said, false, 3, null, null, 2), new FailedStep(0, 1, said, false, 3, null, null, 1), false, null, "the start");
        Assert.Equal(CheckOutcome.UnclassifiedFailure, more.Outcome);
    }

    [Fact]
    public void A_command_that_may_run_tests_is_never_taken_as_a_plain_command_unasked()
    {
        foreach (var line in new[] { "python -m unittest", "npx mocha", "bundle exec rspec", "bash run-tests.sh", "cmd /c npm test", "swift test", "bazel test //...", "mix test", "php artisan test", "npm t", "dotnet run --project Tests", "./gradlew check" })
            Assert.Contains("Say what", Assert.Throws<ArgumentException>(() => Started(new { line })).Message);
        Assert.All(new[] { "dotnet build", "npm run lint", "cargo clippy", "node build.js" }, line => Assert.False(Started(new { line }).Steps[0].Tests));
    }

    [Fact]
    public void A_reports_place_stays_inside_the_copy()
    {
        Assert.NotNull(TestReports.PathProblem("x/C:/reports/*.trx"));
        Assert.NotNull(TestReports.PathProblem("Test*/results.trx"));
        Assert.Null(TestReports.PathProblem("**/TestResults/*.trx"));
        Assert.Null(TestReports.PathProblem("out/junit.xml"));
    }

    [Fact]
    public void A_pass_given_by_an_earlier_LlamaTree_is_shown_as_resting_on_what_isnt_known()
    {
        var run = new EngineeringRun { RunId = "r", Checks = [Fixture.Profile(Named())] };
        var old = new EngineeringEvidence { ProfileId = "checks", Outcome = CheckOutcome.Passed, CandidateCommit = "c" };
        Assert.True(EngineeringBoard.Earlier(run, old));
        // Changed by the fourth review. This held that a pass with a list of steps that has none in it, claiming the
        // rules as they are, was not an earlier one. Those rules keep, with every pass, what each step did and which run
        // made it and what for: one that claims their number without them isn't a pass they gave, and is read as an
        // earlier one is. The control is a pass that has all of it.
        Assert.True(EngineeringBoard.Earlier(run, new EngineeringEvidence { ProfileId = "checks", Outcome = CheckOutcome.Passed, CandidateCommit = "c", Steps = [] }));
        var whole = new EngineeringEvidence { ProfileId = "checks", Outcome = CheckOutcome.Passed, CandidateCommit = "c", RunId = "r", Purpose = CheckPurpose.Candidate, Steps = [.. run.Checks[0].Steps.Select((s, i) => new StepEvidence { Step = i, Tests = s.Tests, Ran = true, ExitCode = 0, Outcome = StepOutcome.Passed })] };
        Assert.False(EngineeringBoard.Earlier(run, whole));
        whole.Steps![^1].Outcome = null;
        Assert.True(EngineeringBoard.Earlier(run, whole));
        Assert.False(EngineeringBoard.Earlier(run, new EngineeringEvidence { ProfileId = "checks", Outcome = CheckOutcome.Failed, CandidateCommit = "c" }));
        // A pass kept with what each step did, by a LlamaTree that asked less of a pass, is an earlier one too.
        Assert.True(EngineeringBoard.Earlier(run, new EngineeringEvidence { ProfileId = "checks", Outcome = CheckOutcome.Passed, CandidateCommit = "c", Steps = [], PolicyVersion = 1 }));
        Assert.Equal(4, EngineeringRun.CurrentSchema);   // an older LlamaTree leaves a run of this one alone
    }

    // ---------------------------------------------------------------- recovery

    [Fact]
    public async Task A_run_left_under_way_by_an_earlier_LlamaTree_has_its_passed_checks_run_again()
    {
        await using var f = new EngineeringDispatchTests.Fixture(files: TenTests, checks: Fixture.Profile(Named("reads")));
        Assert.True((await f.PlanAsync(("lib", "lib.py"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        File.AppendAllText(Path.Combine(f.Attempt(f.Task("lib")).Worktree!, "lib.py"), "\n# a note\n");
        await f.HandInAsync(f.Task("lib"));
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "the reviewer's session");
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");

        // As an earlier LlamaTree kept it: a pass, and nothing of what each step did.
        var old = Assert.Single(f.Coordinator.Run.Evidence);
        (old.Steps, old.Reasons, old.BaselineId, old.NoticedSteps) = (null, null, null, null);
        Assert.True(EngineeringBoard.Earlier(f.Run, old));
        await f.Dispatch.PumpAsync();
        await f.UntilAsync(() => f.Run.Evidence.Count == 2 && f.Kind(TaskKind.Verification).Status == WorkStatus.Accepted, "the checks, run again");
        var now = f.Run.Evidence[1];
        Assert.Equal((CheckOutcome.Passed, 10, f.Run.Preflight!.Id), (now.Outcome, now.Steps!.Single().Executed, now.BaselineId));
        Assert.False(EngineeringBoard.Earlier(f.Run, now));
        // Once: with a pass by the rules as they are, nothing is run a third time, and nothing still says "earlier rules".
        await f.Dispatch.PumpAsync();
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");
        Assert.Equal(2, f.Run.Evidence.Count);
        Assert.DoesNotContain(f.Run.Tasks, t => EngineeringScheduler.OnEarlierRules(f.Run, t));

        // A run that is over keeps what it was given: marked, and not run again.
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");
        await f.UntilAsync(() => EngineeringScheduler.Status(f.Run) == RunStatus.Verified, "the run to be verified");
        Assert.Equal("over", (await f.Coordinator.SendAsync(new Recheck(f.Kind(TaskKind.Verification).Id))).Code);
    }

    [Fact]
    public async Task A_pass_held_against_other_than_what_the_run_holds_isnt_taken_as_one()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = new EngineeringDispatchTests.Fixture(files: TenTests, checks: Fixture.Profile(Named("reads")), attach: false);
        f.Dispatch.BeforeBaselineKept = async _ =>
        {
            ready.TrySetResult();
            await new TaskCompletionSource().Task;
        };
        f.Dispatch.Attach();
        Assert.True((await f.PlanAsync(("lib", "lib.py"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        File.AppendAllText(Path.Combine(f.Attempt(f.Task("lib")).Worktree!, "lib.py"), "\n# a note\n");
        await f.HandInAsync(f.Task("lib"));
        await ready.Task.WaitAsync(TimeSpan.FromMinutes(1));
        await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status == WorkStatus.Running, "the candidate's checks to be under way");

        // A pass comes in that was judged against nothing the run holds (here: it holds nothing yet).
        var attempt = f.Attempt(f.Kind(TaskKind.Verification));
        var pass = new EngineeringEvidence
        {
            RunId = f.Run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = f.Run.Checks[0].Version, PlanRevision = f.Run.PlanRevision, CandidateCommit = attempt.InputCommits[0], TreeId = EngineeringBehaviour.TreeOf(f.Run, attempt.InputCommits[0])!, Outcome = CheckOutcome.Passed, Tests = 10,
            BaselineId = "some other trying of the checks", Steps = [],
        };
        await f.Coordinator.SendAsync(new RecordChecks(attempt.AttemptId, [pass]));
        var kept = Assert.Single(f.Run.Evidence);
        Assert.Equal(CheckOutcome.Incomplete, kept.Outcome);
        Assert.Contains("isn't what the run holds now", kept.Note);
        Assert.NotEqual(WorkStatus.Accepted, f.Kind(TaskKind.Verification).Status);
        await f.Coordinator.SendAsync(new Cancel());
        await f.UntilAsync(() => f.Dispatch.Idle, "the stopped run to come to rest");
    }

    [Fact]
    public async Task Checks_that_couldnt_be_run_to_their_end_on_the_starting_commit_are_tried_there_again_when_a_result_is_to_be_judged()
    {
        await using var f = new EngineeringDispatchTests.Fixture(files: TenTests, checks: Fixture.Profile(Named("reads")), attach: false);
        Assert.True((await f.PlanAsync(("t", "tests/T10.t"))).Ok);
        // As kept after a go that ran out of time: everything about it fits the run, and it shows no tests.
        var profile = f.Run.Checks[0];
        f.Coordinator.Run.Preflight = new EngineeringPreflight
        {
            PlanRevision = f.Run.PlanRevision, Id = "ran-out-of-time", Scopes = string.Join("\n", EngineeringDispatch.Scopes(f.Run)),
            Checks = [new PreflightCheck { ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = CheckOutcome.Incomplete, Note = "It took longer than it may.", Steps = [new StepEvidence { Tests = true, Ran = false }], Tree = "t", EnvironmentId = CheckRunner.EnvironmentOf(profile) }],
        };
        Assert.True(f.Dispatch.Usable(f.Run));
        f.Dispatch.Attach();
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");
        Assert.Equal("ran-out-of-time", f.Run.Preflight!.Id);   // not tried over and over while nothing asks for it
        File.Delete(Path.Combine(f.Attempt(f.Task("t")).Worktree!, "tests", "T10.t"));
        await f.HandInAsync(f.Task("t"));
        await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status == WorkStatus.Failed, "the checks' verdict");
        var e = Assert.Single(f.Run.Evidence);
        Assert.NotEqual("ran-out-of-time", f.Run.Preflight!.Id);
        Assert.Equal((CheckOutcome.FewerTests, f.Run.Preflight.Id), (e.Outcome, e.BaselineId));
        Assert.Equal(["suite.T10"], e.Missing!);
    }

    [Fact]
    public void What_a_real_dotnet_test_prints_says_which_file_it_tested()
    {
        // As printed by dotnet test of SDK 11 with the language LlamaTree runs checks in (English), on Windows and elsewhere.
        Assert.Equal([@"C:\copy\tests\bin\Debug\net10.0-windows\LlamaTree.Tests.dll"],
            TestReports.Tested("Test run for C:\\copy\\tests\\bin\\Debug\\net10.0-windows\\LlamaTree.Tests.dll (.NETCoreApp,Version=v10.0)\nA total of 1 test files matched the specified pattern.\n"));
        Assert.Equal(["/tmp/copy/tests/bin/Debug/net10.0/Tests.dll"], TestReports.Tested("Test run for /tmp/copy/tests/bin/Debug/net10.0/Tests.dll (.NETCoreApp,Version=v10.0)\n"));
    }

    // ---------------------------------------------------------------- the folder the run was started in

    [Fact]
    public void Output_that_names_the_folder_the_run_was_started_in_is_noticed_and_a_neighbour_isnt()
    {
        var repo = Path.Combine(Path.GetTempPath(), "lt-mentions", "project");
        Assert.Equal(Path.GetFullPath(repo), CheckRunner.Mentions($"rootdir: {repo}\n", repo));
        Assert.Equal(Path.GetFullPath(repo), CheckRunner.Mentions($"  File \"{Path.Combine(repo, "lib", "calc.py")}\", line 3\n", repo));
        Assert.Equal(Path.GetFullPath(repo), CheckRunner.Mentions($"loading {repo.Replace('\\', '/')}/lib/calc.py\n", repo));
        Assert.Null(CheckRunner.Mentions($"rootdir: {repo}-eng-1234\n", repo));   // a worktree beside it
        Assert.Null(CheckRunner.Mentions("3 passed\n", repo));
    }

    [Fact]
    public async Task G1_a_test_step_whose_output_names_the_folder_the_run_was_started_in_didnt_test_the_copy()
    {
        using var f = new Fixture();
        // The suite, run from a copy, says where it found its code: the folder the run was started in.
        var home = f.Repo.Root;
        f.Start([("tests/A.t", "ok\n"), ("tests/B.t", "ok\n"), ("lib.py", "x = 1\n"), .. Fixture.Suite,
            .. Fixture.Script("installed", $"echo imported lib from {home}\\lib.py\ncall .\\suite.cmd", $"echo 'imported lib from {home}/lib.py'\nsh suite.sh"),
            .. Fixture.Builds, .. Fixture.Reads]);
        var work = f.Branch("work", ("lib.py", "x = 2\n"));
        var (_, e) = await VerifyAsync(f, Fixture.Profile(Named("installed")), work);
        Assert.Equal(CheckOutcome.Incomplete, e.Outcome);
        Assert.Contains("the folder the run was started in", e.Note);
        Assert.Equal(Path.GetFullPath(home), e.Steps!.Single().Mentioned);

        // A step that notices the broken file by stopping before any test ran isn't a pass (rules of version 3,
        // stricter than before: it used to pass with that said beside it). That it stops shows that the command
        // builds the copy, and nothing about where its tests take their code from.
        var (_, built) = await VerifyAsync(f, Fixture.Profile(Named("builds")), work);
        Assert.Equal((CheckOutcome.Incomplete, true), (built.Outcome, built.NoticedBeforeTests));
        Assert.Contains("nothing shows that its tests use what it built", built.Note);
        Assert.Contains("stopped before any test ran", built.Note);
        Assert.Equal((true, true), (built.NoticedSteps!.Single(), built.Probes!.Single().Steps.Single().BeforeTests));
        var origin = built.Steps!.Single().Origin!;
        Assert.Equal((OriginState.Shown, OriginState.Shown, OriginState.NotShown, OriginGrade.Unproven), (origin.Build.State, origin.Tests.State, origin.Loaded.State, OriginRules.Grade(origin)));

        // Beside it: a suite whose tests themselves fail on the broken file. They ran and came out differently, so
        // they read the copy: a pass, graded "noticed" (which files they loaded wasn't observed).
        var (_, read) = await VerifyAsync(f, Fixture.Profile(Named("reads")), work);
        Assert.True(read.Outcome == CheckOutcome.Passed, read.Note);
        Assert.Equal((false, OriginGrade.Noticed), (read.NoticedBeforeTests, OriginRules.Grade(read.Steps!.Single().Origin!)));
        Assert.Contains(read.Reasons!, r => r.Contains("With lib.py broken in a copy its tests ran and came out differently"));
        Assert.Contains("noticed (build shown, tests ran shown, code loaded shown, behaviour not applicable)", EngineeringBoard.StepText(read.Steps!.Single()));
    }
}
