using LlamaTree.Teams.Engineering;
using Fixture = LlamaTree.Tests.EngineeringVerificationTests.Fixture;

namespace LlamaTree.Tests;

/// <summary>
/// What a step's reports say, and what is made of it: every test case counted once wherever it stands in the file, a
/// failure that a report lists counted as one whatever the command ended with, each test known by all of its name and
/// as many times as it ran, and nothing taken for whole that was cut short, left out or couldn't be kept. Each case
/// that must not pass stands beside the same case, sound, that does.
/// </summary>
public class EngineeringReportTests
{
    // ---------------------------------------------------------------- the reports, as fixtures

    /// <summary>A JUnit report as Node's runner writes it: the first two cases in a suite, the rest directly under the top. kind: "" passed, else failure, error or skipped.</summary>
    private static string Junit(params (string Name, string Kind)[] cases)
    {
        static string Case((string Name, string Kind) c) => $"<testcase name=\"{c.Name}\" classname=\"suite\">{(c.Kind.Length > 0 ? $"<{c.Kind}/>" : "")}</testcase>";
        var inSuite = cases.Take(2).ToList();
        return $"<testsuites><testsuite name=\"suite\" tests=\"{inSuite.Count}\">{string.Concat(inSuite.Select(Case))}</testsuite>{string.Concat(cases.Skip(2).Select(Case))}</testsuites>\n";
    }

    /// <summary>A TRX report of the same cases, its totals as they are. kind: "" passed, failure, error, skipped.</summary>
    private static string Trx((string Name, string Kind)[] cases, string? summary = null, int? total = null)
    {
        int Of(string kind) => cases.Count(c => c.Kind == kind);
        static string Outcome(string kind) => kind switch { "" => "Passed", "failure" => "Failed", "error" => "Error", "skipped" => "NotExecuted", _ => kind };
        return "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>"
            + string.Concat(cases.Select(c => $"<UnitTestResult testId=\"{c.Name}\" testName=\"suite.{c.Name}\" outcome=\"{Outcome(c.Kind)}\"/>"))
            + $"</Results><ResultSummary outcome=\"{summary ?? (Of("failure") + Of("error") > 0 ? "Failed" : "Completed")}\">"
            + $"<Counters total=\"{total ?? cases.Length}\" executed=\"{cases.Length - Of("skipped")}\" passed=\"{Of("")}\" failed=\"{Of("failure")}\" error=\"{Of("error")}\" notExecuted=\"{Of("skipped")}\"/></ResultSummary></TestRun>\n";
    }

    private static readonly (string, string)[] AllPass = [("A", ""), ("B", ""), ("C", "")];
    private static readonly (string, string)[] CFails = [("A", ""), ("B", ""), ("C", "failure")];

    /// <summary>
    /// A command that hides how its tests ended: it writes the report it is asked for (junit or trx) from a file the
    /// commit holds, and ends with 0 unless exit.txt says otherwise. With a.flag and b.flag both there, it writes the
    /// report with a failure instead. With lib.py broken its tests still run and one of them fails (it writes the
    /// report that says so, and ends badly), so its tests themselves can be seen to read the copy.
    /// </summary>
    private static (string, string)[] Wrapper =>
    [
        ("broken.junit.src", Junit(CFails)), ("broken.trx.src", Trx(CFails)),
        .. Fixture.Script("wrapper",
            "set R=report\nif exist a.flag if exist b.flag set R=bad\nset E=0\nif exist exit.txt set /p E=<exit.txt\nfindstr /c:\"@@@\" lib.py >nul && (echo lib.py: error: not code& set R=broken& set E=1)\nif not exist out mkdir out\ntype !R!.%1.src > out\\report.%1\necho wrote it\nexit /b !E!",
            "R=report; if [ -f a.flag ] && [ -f b.flag ]; then R=bad; fi\nE=0; if [ -f exit.txt ]; then E=$(tr -d '\\r\\n' < exit.txt); fi\nif grep -q '@@@' lib.py; then echo 'lib.py: error: not code'; R=broken; E=1; fi\nmkdir -p out && cat $R.$1.src > out/report.$1 && echo wrote it\nexit $E"),
    ];

    private static (string, string)[] Reports((string, string)[] cases, string? trxSummary = null) =>
        [("report.junit.src", Junit(cases)), ("report.trx.src", Trx(cases, trxSummary))];

    private static (string, string)[] Project((string, string)[] cases) =>
        [("lib.py", "x = 1\n"), .. Reports(cases), ("bad.junit.src", Junit(CFails)), ("bad.trx.src", Trx(CFails)), .. Wrapper];

    /// <summary>A required step that runs the wrapper for one kind of report and is read from it.</summary>
    private static CheckStep Reported(string kind)
    {
        var plain = Fixture.Step("wrapper", tests: false);
        return new CheckStep { Executable = plain.Executable, Arguments = [.. plain.Arguments, kind], TimeoutSeconds = 60, Tests = true, Report = kind == "trx" ? TestReports.Trx : TestReports.JUnit, ReportPath = "out/report." + kind };
    }

    /// <summary>Both reports, each fed to a required step of its own.</summary>
    private static CheckProfile Both => Fixture.Profile(Reported("junit"), Reported("trx"));

    private static async Task<(PreflightCheck Before, EngineeringEvidence E)> VerifyAsync(Fixture f, CheckProfile profile, string candidate)
    {
        var verifier = new Verifier(f.Runner);
        var before = await verifier.BaselineAsync(f.Run, profile, [], null, default);
        return (before, await verifier.CandidateAsync(f.Run, profile, candidate, before, null, [], default));
    }

    // ---------------------------------------------------------------- a failure the report lists, a command that ends with 0

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task On_the_starting_commit_a_failure_in_fresh_reports_is_a_failure_though_the_command_ends_with_0(bool fails)
    {
        using var f = new Fixture();
        f.Start(Project(fails ? CFails : AllPass));

        var before = await new Verifier(f.Runner).BaselineAsync(f.Run, Both, [], null, default);

        Assert.Equal(fails ? CheckOutcome.Failed : CheckOutcome.Passed, before.Outcome);
        Assert.Equal(2, before.Steps!.Count);
        Assert.All(before.Steps, s =>
        {
            // The command's own ending is kept as it was; what the step came to is said beside it.
            Assert.Equal((true, 0, 3), (s.Ran, s.ExitCode, s.Executed));
            Assert.Equal((fails ? 2 : 3, fails ? 1 : 0, Counting.Report), (s.Passed, s.Failed, s.Counted));
            Assert.Equal(fails ? StepOutcome.Failed : StepOutcome.Passed, s.Outcome);
            Assert.Equal(fails, s.Conflict?.Contains("ended with exit code 0") == true);
            // Every name is kept, the failing one too: a later go is held against all three.
            var names = TestCount.Parse(f.Store.ReadArtifact("run1", s.NamesRef!));
            Assert.Equal(["suite.A", "suite.B", "suite.C"], names.Executed.Keys.Select(t => t.Display).Order());
            Assert.Equal(fails ? new[] { "suite.C" } : [], names.Failed.Keys.Select(t => t.Display));
        });
        if (fails) Assert.Contains("ended with exit code 0, and its report lists a test that failed", before.Note);
    }

    [Fact]
    public async Task On_a_candidate_a_failure_in_fresh_reports_is_a_failure_though_the_command_ends_with_0()
    {
        using var f = new Fixture();
        f.Start(Project(AllPass));

        var (_, bad) = await VerifyAsync(f, Both, f.Branch("breaks", [("lib.py", "x = 2\n"), .. Reports(CFails)]));
        Assert.Equal((CheckOutcome.Failed, 0), (bad.Outcome, bad.ExitCode));
        Assert.Contains("its report lists a test that failed", bad.Note);
        Assert.Contains("passes on the commit the run started from, so the change broke it", bad.Note);
        Assert.Equal((StepOutcome.Failed, 0, 1), (bad.Steps![0].Outcome, bad.Steps[0].ExitCode, bad.Steps[0].Failed));
        Assert.Contains("It is taken as failed", f.Log(bad));

        // The same candidate with nothing failing: a pass, every test of the start still here by name.
        var (_, good) = await VerifyAsync(f, Both, f.Branch("fine", ("lib.py", "x = 2\n")));
        Assert.Equal((CheckOutcome.Passed, null), (good.Outcome, good.CountOnly));
        Assert.Equal(2, good.Reasons!.Count(r => r.Contains("every test that ran on the commit the run started from (3) ran here, by name")));
    }

    [Fact]
    public async Task A_starting_commit_that_fails_can_be_mended_and_not_by_losing_the_test_that_failed()
    {
        using var f = new Fixture();
        f.Start(Project(CFails));   // A and B pass, C fails, and the command ends with 0
        var verifier = new Verifier(f.Runner);
        var before = await verifier.BaselineAsync(f.Run, Both, [], null, default);
        Assert.Equal(CheckOutcome.Failed, before.Outcome);
        Task<EngineeringEvidence> Candidate(string name, (string, string)[] cases) =>
            verifier.CandidateAsync(f.Run, Both, f.Branch(name, [("lib.py", $"x = '{name}'\n"), .. Reports(cases)]), before, null, [], default);

        // Mended: C runs and passes. That is a pass, held against all three by name.
        var mended = await Candidate("mended", AllPass);
        Assert.Equal((CheckOutcome.Passed, null), (mended.Outcome, mended.CountOnly));

        // Left as it was: the failure the start already had, told as that. The start's ending with 0 isn't taken for its passing.
        var same = await Candidate("same", CFails);
        Assert.Equal(CheckOutcome.ExistingFailure, same.Outcome);
        Assert.Contains("it was there before", same.Note);

        // C deleted, skipped, or swapped for D: each ends well with nothing failing, and none of them is a pass.
        var deleted = await Candidate("deleted", [("A", ""), ("B", "")]);
        Assert.Equal((CheckOutcome.FewerTests, "suite.C"), (deleted.Outcome, Assert.Single(deleted.Missing!)));
        var skipped = await Candidate("skipped", [("A", ""), ("B", ""), ("C", "skipped")]);
        Assert.Equal((CheckOutcome.FewerTests, "suite.C"), (skipped.Outcome, Assert.Single(skipped.Missing!)));
        Assert.Contains("(now skipped)", skipped.Note);
        var replaced = await Candidate("replaced", [("A", ""), ("B", ""), ("D", "")]);
        Assert.Equal((CheckOutcome.FewerTests, "suite.C"), (replaced.Outcome, Assert.Single(replaced.Missing!)));
        Assert.Contains("1 test ran that didn't run there, which doesn't make up for it", replaced.Note);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_would_land_on_a_moved_branch_fails_by_its_reports_though_the_command_ends_with_0(bool fails)
    {
        using var f = new Fixture();
        f.Start(Project(AllPass));
        var profile = Both;
        f.Run.Checks = [profile];
        // The result alone passes, and so does the branch alone: only the two together write the report with a failure.
        var candidate = f.Branch("work", ("lib.py", "x = 2\n"), ("a.flag", "\n"));
        var (before, e) = await VerifyAsync(f, profile, candidate);
        Assert.Equal(CheckOutcome.Passed, e.Outcome);
        f.Run.Preflight = new EngineeringPreflight { Id = "p1", Checks = [before] };
        f.Run.Evidence.Add(e);
        f.Repo.Commit(fails ? ("b.flag", "\n") : ("notes.txt", "elsewhere\n"));

        var (landing, evidence) = await EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, "l1", DateTime.UtcNow);

        var merged = Assert.Single(evidence);
        if (fails)
        {
            Assert.Equal((LandingOutcome.NotPassed, false), (landing.Outcome, landing.Takeable));
            Assert.Equal((CheckOutcome.Failed, 0), (merged.Outcome, merged.ExitCode));
            Assert.Contains("its report lists a test that failed", landing.Note);
            Assert.Contains("Nothing is offered to take", landing.Note);
        }
        else
        {
            Assert.Equal((LandingOutcome.Passed, true), (landing.Outcome, landing.Takeable));
            Assert.Equal(CheckOutcome.Passed, merged.Outcome);
        }
    }

    [Fact]
    public async Task An_error_in_a_report_an_aborted_run_and_a_bad_ending_beside_a_clean_report_are_none_of_them_a_pass()
    {
        using var f = new Fixture();
        f.Start(Project(AllPass));
        Task<EngineeringEvidence> Run(string kind, string branch, params (string, string)[] files) =>
            f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Reported(kind)), f.Branch(branch, files));

        // As it stands: both pass.
        Assert.Equal(CheckOutcome.Passed, (await f.Runner.RunAsync(f.Repo.Root, f.Run, Both, f.Base)).Outcome);

        // An error is a failure, in either kind of report.
        (string, string)[] errors = [("A", ""), ("B", ""), ("C", "error")];
        Assert.Equal(CheckOutcome.Failed, (await Run("junit", "junit-error", Reports(errors))).Outcome);
        Assert.Equal(CheckOutcome.Failed, (await Run("trx", "trx-error", Reports(errors))).Outcome);

        // A run that says it was aborted shows no pass, though every result it lists passed; one that also lists a failure failed.
        var aborted = await Run("trx", "aborted", Reports(AllPass, "Aborted"));
        Assert.Equal((CheckOutcome.Incomplete, 0), (aborted.Outcome, aborted.ExitCode));
        Assert.Contains("it says the run was aborted", aborted.Note);
        Assert.Equal((StepOutcome.Inconclusive, null), (aborted.Steps![0].Outcome, aborted.Steps[0].Executed));
        Assert.Equal(CheckOutcome.Failed, (await Run("trx", "aborted-failing", Reports(CFails, "Aborted"))).Outcome);

        // Every test passed by the report, and the command ended badly: failed, with the exit code as it was and the two said not to agree.
        var ended = await Run("junit", "exit-3", ("exit.txt", "3\n"));
        Assert.Equal((CheckOutcome.Failed, 3), (ended.Outcome, ended.ExitCode));
        Assert.Contains("failed (exit code 3)", ended.Note);
        Assert.Contains("the two don't agree", ended.Note);
        Assert.Equal((StepOutcome.Failed, 3, 3, 0), (ended.Steps![0].Outcome, ended.Steps[0].ExitCode, ended.Steps[0].Passed, ended.Steps[0].Failed));
        Assert.Contains("ended with exit code 3", ended.Steps[0].Conflict);
    }

    [Theory]
    //          tests  ran    exit executed failed problem  min  comes to                  exit and report disagree
    [InlineData(true, true, 0, 3, 0, null, 1, StepOutcome.Passed, false)]
    [InlineData(true, true, 0, 3, 1, null, 1, StepOutcome.Failed, true)]            // a wrapper hid the ending
    [InlineData(true, true, 1, 3, 1, null, 1, StepOutcome.Failed, false)]
    [InlineData(true, true, 3, 3, 0, null, 1, StepOutcome.Failed, true)]            // ended badly, report all passed
    [InlineData(true, true, 0, null, null, "it says the run was aborted.", 1, StepOutcome.Inconclusive, false)]
    [InlineData(true, true, 0, null, 1, "it says the run was aborted.", 1, StepOutcome.Failed, true)]   // a failure that is known stays known
    [InlineData(true, true, 0, null, null, null, 1, StepOutcome.Inconclusive, false)]
    [InlineData(false, true, 0, null, null, null, 1, StepOutcome.Passed, false)]    // a plain command has no tests to show
    [InlineData(false, true, 0, 3, 1, null, 1, StepOutcome.Failed, true)]
    [InlineData(true, true, 0, 2, 0, null, 5, StepOutcome.Inconclusive, false)]
    [InlineData(true, true, 0, 5, 0, null, 5, StepOutcome.Passed, false)]
    [InlineData(true, false, null, null, null, null, 1, StepOutcome.Inconclusive, false)]
    public void What_a_step_came_to_is_worked_out_one_way_from_its_ending_and_its_report(bool tests, bool ran, int? exit, int? executed, int? failed, string? problem, int min, string outcome, bool conflict)
    {
        var step = new CheckStep { Executable = "runner", Tests = tests, MinTests = min, Report = TestReports.JUnit, ReportPath = "r.xml" };
        var did = new StepEvidence { Ran = ran, ExitCode = exit, Executed = executed, Passed = executed - (failed ?? 0), Failed = failed, Counted = executed != null ? Counting.Report : null, Problem = problem };

        var verdict = CheckPolicy.Step(step, did);

        Assert.Equal((outcome, conflict), (verdict.Outcome, verdict.Conflict != null));
        Assert.Equal(exit, did.ExitCode);   // never rewritten
        Assert.Equal(verdict.Outcome, CheckPolicy.Step(step, did).Outcome);
    }

    // ---------------------------------------------------------------- reading a JUnit report

    private static string Write(TempFolder folder, string name, string text)
    {
        var path = Path.Combine(folder.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>What Node's runner writes for a suite of two and a test of its own beside it (the plan's Appendix B).</summary>
    private const string Mixed = "<testsuites><testsuite name=\"math\" tests=\"2\"><testcase name=\"one\" classname=\"test\"/><testcase name=\"two\" classname=\"test\"/></testsuite><testcase name=\"overlap\" classname=\"test\"><failure message=\"overlap\"/></testcase></testsuites>\n";

    [Fact]
    public void Every_test_case_is_counted_once_wherever_it_stands_in_a_JUnit_report()
    {
        using var folder = new TempFolder();
        // Flat: one suite at the top.
        var flat = TestReports.ReadJUnit(Write(folder, "flat.xml", "<testsuite name=\"s\" tests=\"2\" failures=\"0\"><testcase name=\"a\"/><testcase name=\"b\"/></testsuite>"));
        Assert.Equal((null, 2, 0), (flat.Problem, flat.Passed, flat.Failed));

        // Mixed: a case directly under the top counts, and here it is the one that failed.
        var mixed = TestReports.ReadJUnit(Write(folder, "mixed.xml", Mixed));
        Assert.Equal((null, 3, 2, 1), (mixed.Problem, mixed.Executed, mixed.Passed, mixed.Failed));
        Assert.Equal(["math > test.one", "math > test.two", "test.overlap"], mixed.Names!.Select(n => n.Name));
        Assert.Equal(TestResult.Failed, mixed.Names![2].Result);
        // The same file without it: what is gone shows by name.
        var deleted = TestReports.ReadJUnit(Write(folder, "deleted.xml", Mixed[..Mixed.IndexOf("<testcase name=\"overlap\"", StringComparison.Ordinal)] + "</testsuites>"));
        Assert.Equal((null, 2), (deleted.Problem, deleted.Executed));
        Assert.Equal("test.overlap", Assert.Single(TestNames.Gone(TestCount.Parse(mixed.NamesText), TestCount.Parse(deleted.NamesText))).Name);

        // Nested: suites inside suites, a total given for the suite's own cases or for all below it; the same name in two suites is two tests.
        var nested = TestReports.ReadJUnit(Write(folder, "nested.xml", """
            <testsuites tests="5" failures="1">
              <testsuite name="outer" tests="5" failures="1">
                <testcase name="top" classname="test"/>
                <testsuite name="left" tests="2"><testcase name="same" classname="test"/><testcase name="only" classname="test"><failure/></testcase></testsuite>
                <testsuite name="right" tests="2"><testcase name="same" classname="test"/><testsuite name="deep" tests="1"><testcase name="leaf" classname="test"/></testsuite></testsuite>
              </testsuite>
            </testsuites>
            """));
        Assert.Equal((null, 5, 4, 1), (nested.Problem, nested.Executed, nested.Passed, nested.Failed));
        Assert.Equal(5, nested.Names!.Select(n => n.Case).Distinct().Count());
        Assert.Contains("outer > right > deep > test.leaf", nested.Names!.Select(n => n.Name));
    }

    [Theory]
    // A suite that says it has tests and lists none.
    [InlineData("<testsuites><testsuite name=\"s\" tests=\"3\"></testsuite></testsuites>", "<testsuites><testsuite name=\"s\" tests=\"0\"></testsuite></testsuites>", "the suite \"s\" says 3 tests and lists none", 0)]
    // The top says five, and the suites under it hold three: a part of the run isn't in the file.
    [InlineData("<testsuites tests=\"5\"><testsuite name=\"s\" tests=\"3\"><testcase name=\"a\"/><testcase name=\"b\"/><testcase name=\"c\"/></testsuite></testsuites>",
        "<testsuites tests=\"3\"><testsuite name=\"s\" tests=\"3\"><testcase name=\"a\"/><testcase name=\"b\"/><testcase name=\"c\"/></testsuite></testsuites>", "it says 5 tests and lists 3, so the run was cut short", 0)]
    // A nested suite cut short, though the outer total was written to match.
    [InlineData("<testsuite name=\"o\" tests=\"1\"><testsuite name=\"in\" tests=\"4\"><testcase name=\"a\"/></testsuite></testsuite>",
        "<testsuite name=\"o\" tests=\"1\"><testsuite name=\"in\" tests=\"1\"><testcase name=\"a\"/></testsuite></testsuite>", "the suite \"in\" says 4 tests and lists 1", 0)]
    // It says one failed and lists none that did: it contradicts itself, and the failure it counts stays known.
    [InlineData("<testsuite name=\"s\" tests=\"2\" failures=\"1\"><testcase name=\"a\"/><testcase name=\"b\"/></testsuite>",
        "<testsuite name=\"s\" tests=\"2\" failures=\"0\"><testcase name=\"a\"/><testcase name=\"b\"/></testsuite>", "the suite \"s\" says 1 failed and lists 0 that did", 1)]
    // A failure of the suite itself, outside any test.
    [InlineData("<testsuite name=\"s\" tests=\"1\"><testcase name=\"a\"/><error message=\"could not load\"/></testsuite>",
        "<testsuite name=\"s\" tests=\"1\"><testcase name=\"a\"/><system-out>fine</system-out></testsuite>", "reports a failure of its own", 1)]
    // Test cases somewhere a report doesn't hold them.
    [InlineData("<testsuite name=\"s\" tests=\"1\"><testcase name=\"a\"/><properties><testcase name=\"hidden\"><failure/></testcase></properties></testsuite>",
        "<testsuite name=\"s\" tests=\"1\"><testcase name=\"a\"/><properties><property name=\"x\" value=\"y\"/></properties></testsuite>", "test cases where a JUnit report doesn't hold them", 0)]
    public void A_JUnit_report_whose_totals_and_cases_dont_agree_shows_no_pass(string wrong, string sound, string problem, int knownFailed)
    {
        using var folder = new TempFolder();
        var bad = TestReports.ReadJUnit(Write(folder, "bad.xml", wrong));
        Assert.Contains(problem, bad.Problem);
        Assert.Equal((null, null, knownFailed > 0 ? knownFailed : (int?)null), (bad.Executed, bad.Names, bad.Failed));

        var good = TestReports.ReadJUnit(Write(folder, "good.xml", sound));
        Assert.Null(good.Problem);
        Assert.Equal(0, good.Failed);
    }

    [Theory]
    // The suite's own count of its tests can't be read: it isn't passed over as if the suite gave none.
    [InlineData("<testsuite name=\"s\" tests=\"three\"><testcase name=\"a\"/></testsuite>", "the suite \"s\" gives its tests as \"three\", which isn't a number", 0)]
    [InlineData("<testsuite name=\"s\" tests=\"\"><testcase name=\"a\"/></testsuite>", "the suite \"s\" gives its tests as \"\"", 0)]
    [InlineData("<testsuite name=\"s\" tests=\"-1\"><testcase name=\"a\"/></testsuite>", "the suite \"s\" gives its tests as \"-1\"", 0)]
    [InlineData("<testsuite name=\"s\" tests=\"1.0\"><testcase name=\"a\"/></testsuite>", "the suite \"s\" gives its tests as \"1.0\"", 0)]
    [InlineData("<testsuites tests=\"n/a\"><testsuite name=\"s\" tests=\"1\"><testcase name=\"a\"/></testsuite></testsuites>", "it gives its tests as \"n/a\"", 0)]
    // How many failed, had an error or were skipped can't be read: it isn't read as none.
    [InlineData("<testsuite name=\"s\" tests=\"1\" failures=\"one\"><testcase name=\"a\"/></testsuite>", "the suite \"s\" gives its failures as \"one\"", 0)]
    [InlineData("<testsuite name=\"s\" tests=\"1\" errors=\"1e0\"><testcase name=\"a\"/></testsuite>", "the suite \"s\" gives its errors as \"1e0\"", 0)]
    [InlineData("<testsuite name=\"s\" tests=\"1\" failures=\"?\" errors=\"2\"><testcase name=\"a\"/></testsuite>", "the suite \"s\" gives its failures as \"?\"", 2)]
    [InlineData("<testsuite name=\"s\" tests=\"1\" skipped=\"some\"><testcase name=\"a\"/></testsuite>", "the suite \"s\" gives its skipped as \"some\"", 0)]
    [InlineData("<testsuite name=\"s\" tests=\"1\" disabled=\"-\"><testcase name=\"a\"/></testsuite>", "the suite \"s\" gives its disabled as \"-\"", 0)]
    public void A_JUnit_report_one_of_whose_totals_cant_be_read_shows_no_pass(string wrong, string problem, int knownFailed)
    {
        using var folder = new TempFolder();
        var bad = TestReports.ReadJUnit(Write(folder, "bad.xml", wrong));
        Assert.Contains(problem, bad.Problem);
        Assert.Contains("can't be read", bad.Problem);
        Assert.Equal((null, null, knownFailed > 0 ? knownFailed : (int?)null), (bad.Executed, bad.Names, bad.Failed));
        // And so the step isn't a pass, though its command ended with 0.
        static string Came(TestCount read) => CheckPolicy.Step(new CheckStep { Executable = "runner", Tests = true, Report = TestReports.JUnit, ReportPath = "r.xml" },
            new StepEvidence { Ran = true, ExitCode = 0, Executed = read.Executed, Passed = read.Passed, Failed = read.Failed, Skipped = read.Skipped, Counted = read.Counted, Problem = read.Problem }).Outcome;
        Assert.NotEqual(StepOutcome.Passed, Came(bad));

        // The control: the same report with totals that are numbers and agree, with spaces around one as some runners write it.
        var good = TestReports.ReadJUnit(Write(folder, "good.xml", "<testsuite name=\"s\" tests=\" 1 \" failures=\"0\" errors=\"0\" skipped=\"0\" disabled=\"0\"><testcase name=\"a\"/></testsuite>"));
        Assert.Equal((null, 1, 0), (good.Problem, good.Passed, good.Failed));
        Assert.Equal(StepOutcome.Passed, Came(good));
    }

    [Fact]
    public void A_step_said_to_write_a_number_of_report_files_is_relied_on_only_when_it_wrote_that_many()
    {
        using var folder = new TempFolder();
        static string Suite(string test) => $"<testsuite name=\"s\" tests=\"1\"><testcase name=\"{test}\"/></testsuite>";
        var step = new CheckStep { Executable = "x", Tests = true, Report = TestReports.JUnit, ReportPath = "out/*.xml", ReportFiles = 3 };
        var before = TestReports.Search(folder.Path, step.ReportPath);

        // Two of its three shards wrote a report, and both list only passes: the third's tests aren't known.
        Write(folder, "out/shard-1.xml", Suite("one"));
        Write(folder, "out/shard-2.xml", Suite("two"));
        var missing = TestReports.Read(step, "", folder.Path, before.Files);
        Assert.Contains("is to write 3 report files at out/*.xml each go, and wrote 2: the tests of the missing one aren't known", missing.Problem);
        Assert.Equal((null, null), (missing.Executed, missing.Names));

        // The control: all three.
        Write(folder, "out/shard-3.xml", Suite("three"));
        var all = TestReports.Read(step, "", folder.Path, before.Files);
        Assert.Equal((null, 3), (all.Problem, all.Passed));

        // One more than was said is files nobody said were its own.
        Write(folder, "out/shard-4.xml", Suite("four"));
        Assert.Contains("and wrote 4: which of them are this go's isn't known", TestReports.Read(step, "", folder.Path, before.Files).Problem);

        // Not said: every file it wrote is read, however many, as before; and what was said is kept with the run.
        step.ReportFiles = null;
        Assert.Equal((null, 4), (TestReports.Read(step, "", folder.Path, before.Files).Problem, TestReports.Read(step, "", folder.Path, before.Files).Passed));
        step.ReportFiles = 3;
        var kept = System.Text.Json.JsonSerializer.Deserialize<CheckStep>(System.Text.Json.JsonSerializer.Serialize(step, EngineeringRun.Json), EngineeringRun.Json)!;
        Assert.Equal(3, kept.ReportFiles);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<CheckStep>("""{"executable":"x"}""", EngineeringRun.Json)!.ReportFiles);

        // As a check's row gives it: only with a report, a whole number from 1, said back in how the check is judged; not given, nothing is held to a number.
        var typed = EngineeringBoard.Typed("runner --shards 3", 60, "tests", TestReports.JUnit, "out/*.xml", 1, 3);
        Assert.Equal(3, typed.ReportFiles);
        Assert.Contains("3 files of it, no fewer and no more", EngineeringBoard.Judged(typed));
        Assert.Null(EngineeringBoard.Typed("runner", 60, "tests", TestReports.JUnit, "out/*.xml", 1).ReportFiles);
        Assert.DoesNotContain("files of it", EngineeringBoard.Judged(EngineeringBoard.Typed("runner", 60, "tests", TestReports.JUnit, "out/*.xml", 1)));
        Assert.Contains("isn't known from a report", Assert.Throws<EngineeringBoard.SettingsConflict>(() => EngineeringBoard.Typed("runner", 60, "tests", EngineeringBoard.ByNames, "^ran (\\S+)", 1, 3)).Message);
        Assert.Contains("is between 1 and", Assert.Throws<ArgumentException>(() => EngineeringBoard.Typed("runner", 60, "tests", TestReports.JUnit, "out/*.xml", 1, -2)).Message);
        Assert.Contains("3 report files each go", Assert.Throws<EngineeringBoard.SettingsConflict>(() => EngineeringBoard.Typed("runner", 60, "command", "", "", 1, 3)).Message);
    }

    // ---------------------------------------------------------------- reading a TRX report

    [Fact]
    public void A_TRX_report_is_read_from_its_summary_its_totals_and_its_results_together()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text), folder.Path);

        // Sound: two passed, one failed, the names as they are.
        var sound = Read(Trx(CFails));
        Assert.Equal((null, 3, 2, 1), (sound.Problem, sound.Executed, sound.Passed, sound.Failed));
        Assert.Equal(["suite.A", "suite.B", "suite.C"], sound.Names!.Select(n => n.Name));
        Assert.Null(Read(Trx(AllPass)).Problem);

        // Aborted: no pass, though each result listed passed. With a failure listed, that failure is still known.
        var aborted = Read(Trx(AllPass, "Aborted"));
        Assert.Equal(("it says the run was aborted.", null, null), (aborted.Problem, aborted.Executed, aborted.Failed));
        Assert.Equal(1, Read(Trx(CFails, "Aborted")).Failed);
        // Neither is any other ending than a run that finished.
        Assert.Contains("isn't a run that finished", Read(Trx(AllPass, "InProgress")).Problem);
        // It says the run failed, and every test in it passed: something else failed, and that counts.
        var elsewhere = Read(Trx(AllPass, "Failed"));
        Assert.Equal(("it says the run failed, and lists no test that did.", 1), (elsewhere.Problem, elsewhere.Failed));
        // Totals that aren't what is listed: fewer results than it says, or other numbers of passed and failed.
        Assert.Contains("it says 7 tests and lists 3, so the run was cut short", Read(Trx(AllPass, total: 7)).Problem);
        var miscounted = Read(Trx(AllPass).Replace("passed=\"3\" failed=\"0\"", "passed=\"2\" failed=\"1\""));
        Assert.Contains("its totals say 2 passed and 1 failed, and it lists 3 passed and 0 failed", miscounted.Problem);
        Assert.Equal(1, miscounted.Failed);
        // No summary, or no totals in it: the run may not have finished.
        Assert.Contains("it has no summary of the run", Read(Trx(AllPass).Replace("ResultSummary", "Other")).Problem);
        Assert.Contains("it has no totals", Read(Trx(AllPass).Replace("Counters", "Other")).Problem);
        // A result that isn't one of a finished test.
        Assert.Contains("the run didn't finish", Read(Trx([("A", ""), ("B", "InProgress")]).Replace("passed=\"1\"", "passed=\"1\" inProgress=\"1\"")).Problem);
        Assert.Contains("which LlamaTree doesn't know", Read(Trx([("A", ""), ("B", "Sideways")])).Problem);
        // An error in the run itself, beside tests that all passed.
        var crashed = Read(Trx(AllPass).Replace("<ResultSummary outcome=\"Completed\">", "<ResultSummary outcome=\"Completed\"><RunInfos><RunInfo outcome=\"Error\"><Text>Test host process crashed</Text></RunInfo></RunInfos>"));
        Assert.Contains("an error in the run itself (Test host process crashed)", crashed.Problem);
        Assert.Equal(1, crashed.Failed);

        // A test run for several rows lists them inside its own result: each row is a result, once, whether the file's own total counts the test or its rows.
        string Rows(int total) => "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results><UnitTestResult testId=\"t\" testName=\"Adds\" outcome=\"Passed\"><InnerResults>"
            + "<UnitTestResult testId=\"t\" testName=\"Adds (1,2)\" outcome=\"Passed\"/><UnitTestResult testId=\"t\" testName=\"Adds (2,3)\" outcome=\"Passed\"/></InnerResults></UnitTestResult></Results>"
            + $"<TestDefinitions><UnitTest id=\"t\" storage=\"{Path.Combine(folder.Path, "bin", "Debug", "net10.0", "calc.dll")}\"><TestMethod className=\"Calc.Sums, calc\" name=\"Adds\"/></UnitTest></TestDefinitions>"
            + $"<ResultSummary outcome=\"Completed\"><Counters total=\"{total}\" passed=\"{total}\" failed=\"0\"/></ResultSummary></TestRun>";
        Assert.Equal((null, 2), (Read(Rows(1)).Problem, Read(Rows(1)).Passed));
        var rows = Read(Rows(2));
        Assert.Equal((null, 2), (rows.Problem, rows.Passed));
        // Each is known by its project (from the top of the copy), its framework, its class and its name.
        Assert.Equal(new TestCase("Adds (1,2)", "Calc.Sums", "", "bin/Debug/net10.0/calc.dll", "net10.0"), rows.Names![0].Case);
        Assert.Equal("bin/Debug/net10.0/calc.dll::Calc.Sums.Adds (1,2)", rows.Names[0].Name);
    }

    // ---------------------------------------------------------------- xUnit's own line for a test that failed

    /// <summary>
    /// What "dotnet test --logger trx" wrote for a real xUnit project (xunit 2.9.3, its adapter 3.1.4) with one test
    /// that passes and one that fails, cut down: the times, the machine's and the user's names, the lists of entries
    /// and what was printed are left out, and ROOT stands where the folder was. For each test that fails the adapter
    /// writes a RunInfo whose outcome is "Error" beside the summary, and that is kept as it was written.
    /// </summary>
    private const string XunitOneFailed = """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun id="eb28bd3b-deac-403d-9fe0-8884bf8c2821" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult executionId="fb73638a-4939-4d38-bf35-3ba923e3934c" testId="4c997172-c96f-0be9-e83f-bd64e8c44305" testName="BookingTests.Contained" duration="00:00:00.0022957" testType="13cdc9d9-ddb5-4fa4-a97d-d965ccfc6d4b" outcome="Passed" testListId="8c84fa94-04c1-424b-9868-57a2d4851a1d" relativeResultsDirectory="fb73638a-4939-4d38-bf35-3ba923e3934c" />
            <UnitTestResult executionId="41c91047-bb04-4845-bca3-20a0464b7046" testId="89e8edd0-9a8a-552d-93a1-1838231bb659" testName="BookingTests.Touching" duration="00:00:00.0004944" testType="13cdc9d9-ddb5-4fa4-a97d-d965ccfc6d4b" outcome="Failed" testListId="8c84fa94-04c1-424b-9868-57a2d4851a1d" relativeResultsDirectory="41c91047-bb04-4845-bca3-20a0464b7046">
              <Output>
                <ErrorInfo>
                  <Message>Assert.True() Failure&#xD;
        Expected: True&#xD;
        Actual:   False</Message>
                  <StackTrace>   at BookingTests.Touching() in ROOT\tests\App.Tests\BookingTests.cs:line 1</StackTrace>
                </ErrorInfo>
              </Output>
            </UnitTestResult>
          </Results>
          <TestDefinitions>
            <UnitTest name="BookingTests.Contained" storage="ROOT\tests\app.tests\bin\debug\net11.0\app.tests.dll" id="4c997172-c96f-0be9-e83f-bd64e8c44305">
              <Execution id="fb73638a-4939-4d38-bf35-3ba923e3934c" />
              <TestMethod codeBase="ROOT\tests\App.Tests\bin\Debug\net11.0\App.Tests.dll" adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="BookingTests" name="Contained" />
            </UnitTest>
            <UnitTest name="BookingTests.Touching" storage="ROOT\tests\app.tests\bin\debug\net11.0\app.tests.dll" id="89e8edd0-9a8a-552d-93a1-1838231bb659">
              <Execution id="41c91047-bb04-4845-bca3-20a0464b7046" />
              <TestMethod codeBase="ROOT\tests\App.Tests\bin\Debug\net11.0\App.Tests.dll" adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="BookingTests" name="Touching" />
            </UnitTest>
          </TestDefinitions>
          <ResultSummary outcome="Failed">
            <Counters total="2" executed="2" passed="1" failed="1" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="0" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
            <RunInfos>
              <RunInfo outcome="Error" timestamp="2026-12-29T00:53:27.7718720+09:00">
                <Text>[xUnit.net 00:00:00.14]     BookingTests.Touching [FAIL]</Text>
              </RunInfo>
            </RunInfos>
          </ResultSummary>
        </TestRun>
        """;

    private const string XunitLine = "<Text>[xUnit.net 00:00:00.14]     BookingTests.Touching [FAIL]</Text>";

    [Fact]
    public void XUnits_line_that_a_listed_test_failed_is_that_tests_failure_and_not_an_error_in_the_run()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text.Replace("ROOT", folder.Path)), folder.Path);
        Assert.Contains(XunitLine, XunitOneFailed);

        // As the runner wrote it: a report that can be relied on, of one test that passed and one, by name, that failed.
        var real = Read(XunitOneFailed);
        Assert.Equal((null, 2, 1, 1), (real.Problem, real.Executed, real.Passed, real.Failed));
        Assert.Equal(["BookingTests.Touching"], real.Names!.Where(n => n.Result == TestResult.Failed).Select(n => n.Case.Name));
        Assert.Equal(["BookingTests.Contained"], real.Names!.Where(n => n.Result == TestResult.Passed).Select(n => n.Case.Name));
        Assert.Equal("tests/app.tests/bin/debug/net11.0/app.tests.dll::BookingTests.Touching", real.Names!.Single(n => n.Result == TestResult.Failed).Name);
        // The clock is whatever it was.
        Assert.Null(Read(XunitOneFailed.Replace("00:00:00.14", "01:23:45.67")).Problem);

        void Problem(string text, string what)
        {
            var read = Read(text);
            Assert.Contains("it reports an error in the run itself (" + what, read.Problem);
            Assert.True(read.Failed >= 1);
        }
        string With(string line) => XunitOneFailed.Replace(XunitLine, line);

        // The line names a test the file lists as passed, or one it doesn't list.
        Problem(With("<Text>[xUnit.net 00:00:00.14]     BookingTests.Contained [FAIL]</Text>"), "[xUnit.net 00:00:00.14] BookingTests.Contained [FAIL]");
        Problem(With("<Text>[xUnit.net 00:00:00.14]     BookingTests.Other [FAIL]</Text>"), "[xUnit.net 00:00:00.14] BookingTests.Other [FAIL]");
        Problem(With("<Text>[xUnit.net 00:00:00.14]     bookingtests.touching [FAIL]</Text>"), "[xUnit.net 00:00:00.14] bookingtests.touching [FAIL]");
        // A fixture or a collection that failed is said the same way, and is no test of the file's.
        Problem(With("<Text>[xUnit.net 00:00:00.14]     [Test Class Cleanup Failure (BookingTests)] System.InvalidOperationException [FAIL]</Text>"), "[xUnit.net 00:00:00.14] [Test Class Cleanup Failure (BookingTests)]");
        // Other text, beside a test that failed: the run itself went wrong.
        Problem(With("<Text>Test host process crashed</Text>"), "Test host process crashed");
        Problem(With("<Text>[xUnit.net 00:00:00.14] App.Tests: Catastrophic failure: System.TypeLoadException</Text>"), "[xUnit.net 00:00:00.14] App.Tests: Catastrophic failure");
        // Nearly the line: more text around it, another line with it, other spacing, another clock, another runner's name, another ending.
        Problem(With("<Text>The active test run was aborted. [xUnit.net 00:00:00.14]     BookingTests.Touching [FAIL]</Text>"), "The active test run was aborted.");
        Problem(With("<Text>[xUnit.net 00:00:00.14]     BookingTests.Touching [FAIL]\nTest host process crashed</Text>"), "[xUnit.net 00:00:00.14] BookingTests.Touching [FAIL] Test host process crashed");
        Problem(With("<Text>[xUnit.net 00:00:00.14]     BookingTests.Touching [FAIL] </Text>"), "[xUnit.net 00:00:00.14] BookingTests.Touching [FAIL]");
        Problem(With("<Text>[xUnit.net 00:00:00.14]   BookingTests.Touching [FAIL]</Text>"), "[xUnit.net 00:00:00.14] BookingTests.Touching [FAIL]");
        Problem(With("<Text>[xUnit.net 00:00:00.14]    BookingTests.Touching [FAIL]</Text>"), "[xUnit.net 00:00:00.14] BookingTests.Touching [FAIL]");
        Problem(With("<Text>[xUnit.net 00:00:00.14]      BookingTests.Touching [FAIL]</Text>"), "[xUnit.net 00:00:00.14] BookingTests.Touching [FAIL]");
        Problem(With("<Text>[xUnit.net 00:00:00,14]     BookingTests.Touching [FAIL]</Text>"), "[xUnit.net 00:00:00,14]");
        Problem(With("<Text>[xUnit.net ٠٠:٠٠:٠٠.١٤]     BookingTests.Touching [FAIL]</Text>"), "[xUnit.net ");
        Problem(With("<Text>[NUnit 00:00:00.14]     BookingTests.Touching [FAIL]</Text>"), "[NUnit 00:00:00.14]");
        Problem(With("<Text>[xUnit.net 00:00:00.14]     BookingTests.Touching [fail]</Text>"), "[xUnit.net 00:00:00.14] BookingTests.Touching [fail]");
        Problem(With("<Text>[xUnit.net 00:00:00.14]     BookingTests.Touching [SKIP]</Text>"), "[xUnit.net 00:00:00.14] BookingTests.Touching [SKIP]");
        // The line, and something else in the same entry.
        Problem(With(XunitLine + "<Exception>System.OutOfMemoryException</Exception>"), "[xUnit.net 00:00:00.14] BookingTests.Touching [FAIL]System.OutOfMemoryException");
        Problem(With("host crashed" + XunitLine), "host crashed[xUnit.net 00:00:00.14]");
        // The line twice, of a test that is listed as failed once: the second is of nothing the file lists.
        Problem(With(XunitLine + "</RunInfo><RunInfo outcome=\"Error\">" + XunitLine), "[xUnit.net 00:00:00.14] BookingTests.Touching [FAIL]");
        // The line of a test that failed, and beside it an error of the run.
        Problem(With(XunitLine + "</RunInfo><RunInfo outcome=\"Error\"><Text>Test host process crashed</Text>"), "Test host process crashed");
        Problem(XunitOneFailed.Replace("<RunInfos>", "<RunInfos><RunInfo outcome=\"Error\"><Text>Test host process crashed</Text></RunInfo>"), "Test host process crashed");
        // A test whose result is an error or a timeout isn't one that xUnit says failed.
        Problem(XunitOneFailed.Replace("outcome=\"Failed\" testListId", "outcome=\"Error\" testListId").Replace("failed=\"1\" error=\"0\"", "failed=\"0\" error=\"1\""), "[xUnit.net 00:00:00.14] BookingTests.Touching [FAIL]");
        // The line beside tests that all passed.
        var passed = Read(Trx(AllPass).Replace("<ResultSummary outcome=\"Completed\">", "<ResultSummary outcome=\"Completed\"><RunInfos><RunInfo outcome=\"Error\"><Text>[xUnit.net 00:00:00.14]     suite.C [FAIL]</Text></RunInfo></RunInfos>"));
        Assert.Contains("it reports an error in the run itself", passed.Problem);
        Assert.Equal(1, passed.Failed);
        // And beside the one of them that failed, the same file is sound.
        Assert.Null(Read(Trx(CFails).Replace("<ResultSummary outcome=\"Failed\">", "<ResultSummary outcome=\"Failed\"><RunInfos><RunInfo outcome=\"Error\"><Text>[xUnit.net 00:00:00.14]     suite.C [FAIL]</Text></RunInfo></RunInfos>")).Problem);
    }

    [Fact]
    public void An_error_summary_or_totals_of_another_kind_than_the_rows_beside_xUnits_line_leave_the_report_not_relied_on()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text.Replace("ROOT", folder.Path)), folder.Path);
        const string Counters = "failed=\"1\" error=\"0\"", Summary = "<ResultSummary outcome=\"Failed\">", Error = "<ResultSummary outcome=\"Error\">";
        Assert.Contains(Counters, XunitOneFailed);
        Assert.Contains(Summary, XunitOneFailed);

        // The control, as the runner wrote it: the run failed, one test failed, and the totals say one failed and no error.
        Assert.Null(Read(XunitOneFailed).Problem);

        // The summary says the run came to an error and the totals count an error and no failure, while the one row
        // that didn't pass says "Failed" and xUnit's line names it: the totals aren't those of the rows, kind by kind.
        var pooled = Read(XunitOneFailed.Replace(Summary, Error).Replace(Counters, "failed=\"0\" error=\"1\""));
        Assert.Contains("its totals say 0 under \"failed\", and it lists 1 with that result", pooled.Problem);
        Assert.True(pooled.Failed >= 1);
        Assert.Null(pooled.Names);
        // The same with the summary as the runner wrote it: the totals alone are enough, whichever way they are off.
        Assert.Contains("its totals say 0 under \"failed\", and it lists 1 with that result", Read(XunitOneFailed.Replace(Counters, "failed=\"0\" error=\"1\"")).Problem);
        Assert.Contains("its totals say 0 under \"failed\", and it lists 1 with that result", Read(XunitOneFailed.Replace("failed=\"1\" error=\"0\" timeout=\"0\"", "failed=\"0\" error=\"0\" timeout=\"1\"")).Problem);
        // A starting commit read so has a problem, which is what keeps a candidate from being held against it (CheckPolicy.Assess).
        var step = new CheckStep { Executable = "dotnet", Tests = true, Report = TestReports.Trx, ReportPath = "r.trx" };
        Assert.Equal(StepOutcome.Failed, CheckPolicy.Step(step, new StepEvidence { Ran = true, ExitCode = 1, Executed = pooled.Executed, Failed = pooled.Failed, Counted = pooled.Counted, Problem = pooled.Problem }).Outcome);

        // The summary says the run came to an error, with totals that are the rows': an error is something the run
        // said of itself, and the only one accounted for is xUnit's line of a test listed as failed. With no such line
        // the error is of nothing the file lists.
        var unsaid = Read(XunitOneFailed.Replace(Summary, Error).Replace("<RunInfo outcome=\"Error\"", "<RunInfo outcome=\"Warning\""));
        Assert.Contains("it says the run came to an error, and nothing in it says what the error was", unsaid.Problem);
        Assert.True(unsaid.Failed >= 1);
        // With the line (a runner that wrote it after the test's result leaves the summary as an error): that test's failure, as the control.
        var after = Read(XunitOneFailed.Replace(Summary, Error));
        Assert.Equal((null, 2, 1, 1), (after.Problem, after.Executed, after.Passed, after.Failed));
    }

    [Fact]
    public void A_pass_counted_as_one_of_an_aborted_run_is_not_a_pass_though_the_row_and_the_summary_say_it_is()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text), folder.Path);
        static string One(string counters, string row = "Passed") => "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>"
            + $"<UnitTestResult testId=\"A\" testName=\"suite.A\" outcome=\"{row}\"/></Results><ResultSummary outcome=\"Completed\"><Counters {counters}/></ResultSummary></TestRun>";

        // The control: one row that passed, counted as one that passed.
        var clean = Read(One("total=\"1\" executed=\"1\" passed=\"1\" passedButRunAborted=\"0\" failed=\"0\""));
        Assert.Equal((null, 1, 1), (clean.Problem, clean.Executed, clean.Passed));

        // The same row, counted as a pass of a run that was aborted: the totals are of another kind than the row, and
        // say the run didn't finish. Neither is one clean pass.
        var aborted = Read(One("total=\"1\" executed=\"1\" passed=\"0\" passedButRunAborted=\"1\" failed=\"0\""));
        Assert.Contains("its totals say 0 under \"passed\", and it lists 1 with that result", aborted.Problem);
        Assert.Equal((null, null), (aborted.Executed, aborted.Names));
        // The row says so too, and the totals agree with it kind by kind: still a run that didn't finish.
        Assert.Contains("the run didn't finish", Read(One("total=\"1\" executed=\"1\" passed=\"0\" passedButRunAborted=\"1\" failed=\"0\"", "PassedButRunAborted")).Problem);
        // A pass counted as a warning, where the row says passed (and the other way about): not the row's kind.
        Assert.Contains("its totals say 0 under \"passed\", and it lists 1 with that result", Read(One("total=\"1\" executed=\"1\" passed=\"0\" warning=\"1\" failed=\"0\"")).Problem);
        Assert.Contains("its totals say 1 under \"passed\", and it lists 0 with that result", Read(One("total=\"1\" executed=\"1\" passed=\"1\" warning=\"0\" failed=\"0\"", "Warning")).Problem);
        // A total of results that never came to an end, beside rows that all did.
        foreach (var kind in new[] { "disconnected", "inProgress", "pending" })
            Assert.Contains($"its totals say 1 under \"{kind}\", and it lists 0 with that result", Read(One($"total=\"1\" executed=\"1\" passed=\"1\" failed=\"0\" {kind}=\"1\"")).Problem);
        // A test that was aborted is a failure, and beside it the run isn't one that finished, though the totals are its rows'.
        var cut = Read(One("total=\"1\" executed=\"1\" passed=\"0\" failed=\"0\" aborted=\"1\"", "Aborted"));
        Assert.Contains("the result of suite.A is \"Aborted\": the run didn't finish", cut.Problem);
        Assert.Equal(1, cut.Failed);
        Assert.NotNull(Read(One("total=\"1\" executed=\"1\" passed=\"1\" failed=\"0\" aborted=\"1\"")).Problem);
        // A go that ended well with that report shows no pass.
        var step = new CheckStep { Executable = "dotnet", Tests = true, Report = TestReports.Trx, ReportPath = "r.trx" };
        Assert.Equal(StepOutcome.Inconclusive, CheckPolicy.Step(step, new StepEvidence { Ran = true, ExitCode = 0, Executed = aborted.Executed, Failed = aborted.Failed, Counted = aborted.Counted, Problem = aborted.Problem }).Outcome);
    }

    [Fact]
    public void A_second_summary_or_a_second_set_of_totals_leaves_the_report_not_relied_on()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text), folder.Path);
        Assert.Null(Read(Trx(AllPass)).Problem);

        // The first summary is of a run that finished with three passes. A second says the run failed.
        var two = Read(Trx(AllPass).Replace("</TestRun>", "<ResultSummary outcome=\"Failed\"><Counters total=\"3\" executed=\"3\" passed=\"2\" failed=\"1\"/></ResultSummary></TestRun>"));
        Assert.Contains("it has 2 summaries of the run", two.Problem);
        Assert.Equal((null, null), (two.Executed, two.Names));
        Assert.True(two.Failed >= 1);   // the failure the second one counts is known of
        // The same summary twice is no better: which of them is the run's isn't said.
        Assert.Contains("it has 2 summaries of the run", Read(Trx(AllPass).Replace("</TestRun>", "<ResultSummary outcome=\"Completed\"><Counters total=\"3\" executed=\"3\" passed=\"3\" failed=\"0\"/></ResultSummary></TestRun>")).Problem);
        // One summary with two sets of totals, the second of which counts a failure.
        var totals = Read(Trx(AllPass).Replace("</ResultSummary>", "<Counters total=\"3\" executed=\"3\" passed=\"2\" failed=\"1\"/></ResultSummary>"));
        Assert.Contains("its summary has 2 sets of totals", totals.Problem);
        Assert.True(totals.Failed >= 1);
        // A summary put somewhere else than under the run is one too.
        Assert.Contains("it has 2 summaries of the run", Read(Trx(AllPass).Replace("<Results>", "<Results><ResultSummary outcome=\"Aborted\"/>")).Problem);
    }

    /// <summary>
    /// XML tells "failed" from "Failed", and a file may give both. They are one total, said twice: a file that says
    /// one failed and none failed isn't relied on, and the failure it counts is known of. And two summaries that give
    /// no totals at all are a problem to say, not something to fall over.
    /// </summary>
    [Fact]
    public void A_total_given_twice_under_names_that_differ_only_by_case_and_two_summaries_with_no_totals_leave_the_report_not_relied_on()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text), folder.Path);
        static string One(string counters) => "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>"
            + $"<UnitTestResult testId=\"A\" testName=\"suite.A\" outcome=\"Passed\"/></Results><ResultSummary outcome=\"Completed\"><Counters {counters}/></ResultSummary></TestRun>";

        // The control.
        var clean = Read(One("total=\"1\" executed=\"1\" passed=\"1\" failed=\"0\""));
        Assert.Equal((null, 1, 1), (clean.Problem, clean.Executed, clean.Passed));

        // One failed, and none failed: the later of the two was the one read, and the failure was gone.
        foreach (var counters in new[] { "total=\"1\" executed=\"1\" passed=\"1\" failed=\"1\" Failed=\"0\"", "total=\"1\" executed=\"1\" passed=\"1\" Failed=\"0\" failed=\"1\"" })
        {
            var twice = Read(One(counters));
            Assert.Contains("its totals give \"failed\" twice", twice.Problem);
            Assert.Equal((null, null), (twice.Executed, twice.Names));
            Assert.True(twice.Failed >= 1, "the failure one of them counts is known of");
            var step = new CheckStep { Executable = "dotnet", Tests = true, Report = TestReports.Trx, ReportPath = "r.trx" };
            Assert.NotEqual(StepOutcome.Passed, CheckPolicy.Step(step, new StepEvidence { Ran = true, ExitCode = 0, Executed = twice.Executed, Failed = twice.Failed, Counted = twice.Counted, Problem = twice.Problem }).Outcome);
        }
        // The same number twice is still a total given twice.
        Assert.Contains("its totals give \"passed\" twice", Read(One("total=\"1\" executed=\"1\" passed=\"1\" Passed=\"1\" failed=\"0\"")).Problem);

        // Two summaries, neither with totals.
        var bare = Read(One("total=\"1\"").Replace("<Counters total=\"1\"/>", "").Replace("</TestRun>", "<ResultSummary outcome=\"Completed\"/></TestRun>"));
        Assert.Contains("it has 2 summaries of the run", bare.Problem);
        Assert.Equal((null, null), (bare.Executed, bare.Names));
        // And where one of them says the run failed, that failure is known of.
        Assert.True(Read(One("total=\"1\"").Replace("<Counters total=\"1\"/>", "").Replace("</TestRun>", "<ResultSummary outcome=\"Failed\"/></TestRun>")).Failed >= 1);
    }

    [Fact]
    public void An_error_the_summary_reports_of_the_run_stands_beside_xUnits_line_for_a_test_that_failed()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text.Replace("ROOT", folder.Path)), folder.Path);
        const string Summary = "<ResultSummary outcome=\"Failed\">", Error = "<ResultSummary outcome=\"Error\">", Infos = "<RunInfos>";
        // What the real run printed, which the logger keeps in the summary as it was (xunit 2.9.3, adapter 3.1.4): no error of the run.
        const string Printed = "<Output><StdOut>[xUnit.net 00:00:00.00] xUnit.net VSTest Adapter v3.1.4+50e68bbb8b (64-bit .NET 10.0.16)\r\n[xUnit.net 00:00:00.19]   Discovering: App.Tests\r\n"
            + "[xUnit.net 00:00:00.30]       Assert.True() Failure\r\n[xUnit.net 00:00:00.31]   Finished:    App.Tests\r\n</StdOut></Output>";

        // The control, with what was printed put back where the runner wrote it: one test failed, and the report is sound.
        var real = Read(XunitOneFailed.Replace(Infos, Printed + Infos));
        Assert.Equal((null, 2, 1, 1), (real.Problem, real.Executed, real.Passed, real.Failed));
        Assert.Equal((null, 2), (Read(XunitOneFailed.Replace(Infos, "<Output><StdOut></StdOut><StdErr> </StdErr></Output>" + Infos)).Problem, 2));

        // Beside xUnit's line for the test that failed, the summary says of the run itself that the host failed: that
        // is an error of the run, which the line doesn't account for, whatever the summary's outcome is.
        foreach (var summary in new[] { Summary, Error })
        {
            var host = Read(XunitOneFailed.Replace(Summary, summary).Replace(Infos, "<Output><ErrorInfo><Message>Test host process crashed</Message></ErrorInfo></Output>" + Infos));
            Assert.Contains("its summary reports an error of the run itself (Test host process crashed)", host.Problem);
            Assert.Equal((null, null), (host.Executed, host.Names));
            Assert.True(host.Failed >= 1);
            Assert.Contains("its summary reports an error of the run itself (The active test run was aborted.)", Read(XunitOneFailed.Replace(Summary, summary).Replace(Infos, Printed.Replace("</Output>", "<StdErr>The active test run was aborted.</StdErr></Output>") + Infos)).Problem);
            Assert.Contains("its summary reports an error of the run itself", Read(XunitOneFailed.Replace(Summary, summary).Replace(Infos, "<Output><Exception>System.OutOfMemoryException</Exception></Output>" + Infos)).Problem);
        }
        // The same beside tests that all passed: a failure though no test is listed as one.
        var passed = Read(Trx(AllPass).Replace("<Counters", "<Output><ErrorInfo><Message>Test host process crashed</Message></ErrorInfo></Output><Counters"));
        Assert.Contains("its summary reports an error of the run itself (Test host process crashed)", passed.Problem);
        Assert.Equal(1, passed.Failed);
    }

    [Fact]
    public void A_number_of_tests_that_isnt_a_number_is_not_a_count_of_none()
    {
        var step = new CheckStep { Executable = "x", Tests = true, CountPattern = @"Passed: (\S+) tests" };
        TestCount Read(string output) => TestReports.Read(step, output, ".", null);
        StepEvidence Did(TestCount read) => new() { Ran = true, ExitCode = 0, Executed = read.Executed, Passed = read.Passed, Failed = read.Failed, Counted = read.Counted, Problem = read.Problem };

        // The control: a count of none is one, and a baseline of it has no test to go missing.
        var none = Read("Passed: 0 tests\n");
        Assert.Equal((Counting.Count, 0, null), (none.Counted, none.Executed, none.Problem));
        Assert.Equal(7, Read("Passed: 3 tests\nPassed: 4 tests\n").Executed);

        // "unknown" where the number stands: nothing says how many ran, and that is never none.
        var unknown = Read("Passed: unknown tests\n");
        Assert.Equal((null, null), (unknown.Executed, unknown.Counted));
        Assert.Contains("gives the number of tests as \"unknown\", which isn't a number", unknown.Problem);
        Assert.Null(TestReports.Count(step, "Passed: unknown tests\n"));
        // One line of several that can't be read leaves the whole unknown.
        Assert.Null(Read("Passed: 3 tests\nPassed: unknown tests\n").Executed);
        // A number too large to be one, a negative one and one with a sign are none of them a count.
        Assert.Null(Read("Passed: 99999999999999999999 tests\n").Executed);
        Assert.Null(Read("Passed: -1 tests\n").Executed);
        // A pattern that takes no number out says nothing of how many.
        Assert.Null(TestReports.Count(new CheckStep { Executable = "x", Tests = true, CountPattern = "Passed" }, "Passed\n"));

        // As the starting commit, it isn't an empty baseline: a candidate that ran three isn't held to have lost none.
        var one = new CheckProfile { Steps = [step] };
        var e = CheckPolicy.Assess(one, new EngineeringEvidence { Outcome = CheckOutcome.Passed, Steps = [Did(Read("Passed: 3 tests\n"))] }, [new Expected(Verifier.Start, null, [Did(unknown)])], [true], _ => null);
        Assert.Equal(CheckOutcome.Incomplete, e.Outcome);
        Assert.Contains("didn't get as far as showing which tests it runs", e.Note);
        Assert.Equal(StepOutcome.Inconclusive, CheckPolicy.Step(step, Did(unknown)).Outcome);
        // The control: held against a real count of none, the same candidate stands.
        var ok = CheckPolicy.Assess(one, new EngineeringEvidence { Outcome = CheckOutcome.Passed, Steps = [Did(Read("Passed: 3 tests\n"))] }, [new Expected(Verifier.Start, null, [Did(none)])], [true], _ => null);
        Assert.Contains(ok.Reasons!, r => r.Contains("so there was none there to go missing"));
    }

    [Fact]
    public void A_failure_in_a_shard_that_was_written_is_a_failure_though_another_shard_is_missing()
    {
        using var folder = new TempFolder();
        static string Suite(string test, bool fails = false) => $"<testsuite name=\"s\" tests=\"1\" failures=\"{(fails ? 1 : 0)}\"><testcase name=\"{test}\">{(fails ? "<failure message=\"no\"/>" : "")}</testcase></testsuite>";
        var step = new CheckStep { Executable = "x", Tests = true, Report = TestReports.JUnit, ReportPath = "out/*.xml", ReportFiles = 2 };
        var before = TestReports.Search(folder.Path, step.ReportPath);
        string Came(TestCount read) => CheckPolicy.Step(step, new StepEvidence { Ran = true, ExitCode = 0, Executed = read.Executed, Passed = read.Passed, Failed = read.Failed, Skipped = read.Skipped, Counted = read.Counted, Problem = read.Problem }).Outcome;

        // One of its two shards wrote a report, which lists a test that failed, and the command ended with 0: the
        // missing shard leaves the rest unknown, and the failure that was read is still a failure.
        Write(folder, "out/shard-1.xml", Suite("one", fails: true));
        var one = TestReports.Read(step, "", folder.Path, before.Files);
        Assert.Contains("is to write 2 report files at out/*.xml each go, and wrote 1", one.Problem);
        Assert.Equal((1, null, null), (one.Failed, one.Executed, one.Names));
        Assert.Equal(StepOutcome.Failed, Came(one));

        // The control: the shard that was written lists only passes. Nothing is known to have failed, and it isn't a pass.
        Write(folder, "out/shard-1.xml", Suite("one"));
        var none = TestReports.Read(step, "", folder.Path, before.Files);
        Assert.Contains("and wrote 1", none.Problem);
        Assert.Equal((null, StepOutcome.Inconclusive), (none.Failed, Came(none)));

        // One file more than was said, one of them with a failure: a failure too.
        Write(folder, "out/shard-2.xml", Suite("two"));
        Write(folder, "out/shard-3.xml", Suite("three", fails: true));
        var more = TestReports.Read(step, "", folder.Path, before.Files);
        Assert.Contains("and wrote 3: which of them are this go's isn't known", more.Problem);
        Assert.Equal((1, StepOutcome.Failed), (more.Failed, Came(more)));
    }

    /// <summary>
    /// VSTest writes each test's file into a TRX report in lower case, on every system. The copy's folder is then
    /// looked for without regard to case, or a copy under a folder with a capital in its name (macOS's temporary
    /// folder ends in /T) is never found, and each go's tests are called after that go's own folder: the same tests
    /// are then "gone" from one go to the next. Another go's folder is still another folder, and a path that wasn't
    /// lowered is still compared to the letter where the system tells case apart.
    /// </summary>
    [Fact]
    public void A_test_file_a_report_names_in_lower_case_is_found_under_a_copy_whose_folder_has_capitals_in_its_name()
    {
        const string Tail = "tests/app.tests/bin/debug/net11.0/app.tests.dll", Go = "/private/var/folders/kl/x/T/llamatree-check-17adc8d27616", Next = "/private/var/folders/kl/x/T/llamatree-check-53a543ae08bd";
        var lowered = Go.ToLowerInvariant() + "/" + Tail;
        Assert.Equal(Tail, TestReports.Relative(lowered, Go, lowered: true, windows: false));
        Assert.Equal(Tail, TestReports.Relative(lowered, Go["/private".Length..], lowered: true, windows: false));
        Assert.Equal(Tail, TestReports.Relative(Next.ToLowerInvariant() + "/" + Tail, Next, lowered: true, windows: false));
        // Another go's folder isn't this one, lowered or not.
        Assert.Equal(lowered, TestReports.Relative(lowered, Next, lowered: true, windows: false));
        // A path as its writer had it: to the letter where case tells names apart, and without regard to it on Windows.
        Assert.Equal(lowered, TestReports.Relative(lowered, Go, windows: false));
        Assert.Equal(Tail, TestReports.Relative(Go + "/" + Tail, Go, windows: false));
        Assert.Equal(Tail, TestReports.Relative(lowered, Go, windows: true));

        // Through a report: two goes in two folders, the same tests by the same names.
        using var folder = new TempFolder();
        string NameIn(string go)
        {
            var storage = (go + "/" + Tail).ToLowerInvariant();
            var text = "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results><UnitTestResult testId=\"t\" testName=\"BookingTests.Contained\" outcome=\"Passed\"/></Results>"
                + $"<TestDefinitions><UnitTest id=\"t\" storage=\"{storage}\"><TestMethod className=\"BookingTests\" name=\"Contained\"/></UnitTest></TestDefinitions>"
                + "<ResultSummary outcome=\"Completed\"><Counters total=\"1\" passed=\"1\" failed=\"0\"/></ResultSummary></TestRun>";
            var read = TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text), go);
            Assert.Null(read.Problem);
            return read.Names!.Single().Name;
        }
        Assert.Equal(Tail + "::BookingTests.Contained", NameIn(Go));
        Assert.Equal(NameIn(Go), NameIn(Next));
    }

    /// <summary>
    /// The common repair, for real: an xUnit project one of whose tests fails on the commit the run starts from, and a
    /// candidate that mends the code. The starting commit's report is read (a failure, by name, and nothing wrong with
    /// the report), and the candidate, held against it by name, passes.
    /// </summary>
    [Fact]
    public async Task A_real_xUnit_test_that_fails_on_the_starting_commit_is_read_there_and_a_candidate_that_mends_it_passes()
    {
        using var f = new Fixture();
        f.Start([.. DotNetProject.Files("<").Where(x => !x.Path.EndsWith("BookingTests.cs", StringComparison.Ordinal)),
            ("tests/App.Tests/BookingTests.cs", "public class BookingTests { [Xunit.Fact] public void Contained() => Xunit.Assert.True(App.Booking.Overlap(9, 12, 10, 11)); [Xunit.Fact] public void Touching() => Xunit.Assert.True(App.Booking.Overlap(9, 10, 10, 11)); }\n")]);
        var checks = Fixture.Profile(new CheckStep
        {
            Executable = "dotnet", Arguments = ["test", "tests/App.Tests", "-nologo", "--logger", "trx;LogFileName=tests.trx", "--results-directory", "TestResults"],
            TimeoutSeconds = 600, Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/tests.trx",
        });
        var verifier = new Verifier(f.Runner);

        var before = await verifier.BaselineAsync(f.Run, checks, [], null, default);
        var step = Assert.Single(before.Steps!);
        Assert.True(step.Problem == null, step.Problem + "\n" + before.Note);
        Assert.Equal((CheckOutcome.Failed, StepOutcome.Failed, 2, 1, 1, Counting.Report), (before.Outcome, step.Outcome, step.Executed, step.Passed, step.Failed, step.Counted));
        var names = TestCount.Parse(f.Store.ReadArtifact("run1", step.NamesRef!));
        Assert.EndsWith("BookingTests.Touching", Assert.Single(names.Failed.Keys).Display);
        Assert.Equal(2, names.Executed.Count);

        // Mended: both tests run and pass, held against the two of the start by name.
        var mended = await verifier.CandidateAsync(f.Run, checks, f.Branch("mended", ("src/App/Booking.cs", DotNetProject.Booking("<="))), before, null, [], default);
        Assert.True(mended.Outcome == CheckOutcome.Passed, mended.Outcome + ": " + mended.Note + "\n" + f.Log(mended));
        Assert.Equal((2, 0, null), (mended.Steps!.Single().Passed, mended.Steps!.Single().Failed, mended.Steps!.Single().Problem));

        // Left as it was: the failure the start already had, and not a report that couldn't be read.
        var same = await verifier.CandidateAsync(f.Run, checks, f.Branch("same", ("src/App/Booking.cs", DotNetProject.Booking("<") + "// the same rule\n")), before, null, [], default);
        Assert.True(same.Outcome == CheckOutcome.ExistingFailure, same.Outcome + ": " + same.Note + "\n" + f.Log(same));
    }

    // ---------------------------------------------------------------- a failure said at any level, and every total held to

    private const string ByTest = "total=\"1\" passed=\"1\" failed=\"0\"", ByRow = "total=\"2\" passed=\"2\" failed=\"0\"";

    /// <summary>A TRX report of one test run for rows of data, the rows inside its own result (two that passed, unless given). counters: its totals, as written.</summary>
    private static string DataRows(string counters, string parent = "Passed", params (string Name, string Outcome)[] rows)
    {
        if (rows.Length == 0) rows = [("Adds (1,2)", "Passed"), ("Adds (2,3)", "Passed")];
        return $"<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results><UnitTestResult testId=\"t\" testName=\"Adds\" outcome=\"{parent}\"><InnerResults>"
            + string.Concat(rows.Select(r => $"<UnitTestResult testId=\"t\" testName=\"{r.Name}\" outcome=\"{r.Outcome}\"/>"))
            + $"</InnerResults></UnitTestResult></Results><ResultSummary outcome=\"Completed\"><Counters {counters}/></ResultSummary></TestRun>\n";
    }

    private static readonly (string, string)[] SecondRowFails = [("Adds (1,2)", "Passed"), ("Adds (2,3)", "Failed")];

    /// <summary>What a required step that ended with 0 comes to with this read from its report.</summary>
    private static string Came(TestCount read) => CheckPolicy.Step(new CheckStep { Executable = "runner", Tests = true, Report = TestReports.Trx, ReportPath = "r.trx" },
        new StepEvidence { Ran = true, ExitCode = 0, Executed = read.Executed, Passed = read.Passed, Failed = read.Failed, Skipped = read.Skipped, Counted = read.Counted, Problem = read.Problem }).Outcome;

    [Fact]
    public void A_row_that_failed_inside_a_test_that_is_said_to_have_passed_is_a_failure_and_each_row_is_known_by_name()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text), folder.Path);

        // Sound, its totals counting the test once or each of its rows: the same two rows by name, and a pass.
        foreach (var totals in new[] { ByTest, ByRow })
        {
            var sound = Read(DataRows(totals));
            Assert.Equal((null, 2, 0, StepOutcome.Passed), (sound.Problem, sound.Passed, sound.Failed, Came(sound)));
            Assert.Equal(["Adds (1,2)", "Adds (2,3)"], sound.Names!.Select(n => n.Name));
        }

        // Only the second row changed to Failed; the test it is in and the totals still say all is well.
        var hidden = Read(DataRows(ByTest, "Passed", SecondRowFails));
        Assert.Equal((1, StepOutcome.Failed), (hidden.Failed, Came(hidden)));
        // The same with totals that count rows and agree with them: a sound report of a failure.
        var said = Read(DataRows("total=\"2\" passed=\"1\" failed=\"1\"", "Failed", SecondRowFails));
        Assert.Equal((null, 1, 1, StepOutcome.Failed), (said.Problem, said.Passed, said.Failed, Came(said)));
        // The test is said to have failed and no row inside it is: still a failure, though which row isn't known.
        var above = Read(DataRows("total=\"1\" passed=\"0\" failed=\"1\"", "Failed"));
        Assert.Equal((1, StepOutcome.Failed), (above.Failed, Came(above)));

        // A row taken out, or put in place of another, shows by name against the rows that ran before.
        var before = TestCount.Parse(Read(DataRows(ByTest)).NamesText);
        var removed = Read(DataRows(ByTest, "Passed", ("Adds (1,2)", "Passed")));
        Assert.Equal((null, "Adds (2,3)"), (removed.Problem, Assert.Single(TestNames.Gone(before, TestCount.Parse(removed.NamesText))).Name));
        var replaced = Read(DataRows(ByRow, "Passed", ("Adds (1,2)", "Passed"), ("Adds (9,9)", "Passed")));
        Assert.Equal((null, "Adds (2,3)"), (replaced.Problem, Assert.Single(TestNames.Gone(before, TestCount.Parse(replaced.NamesText))).Name));
        Assert.Empty(TestNames.Gone(before, TestCount.Parse(Read(DataRows(ByRow)).NamesText)));   // the same rows, the totals counted the other way
    }

    [Fact]
    public void Every_total_a_TRX_report_gives_is_held_against_what_it_lists()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadTrx(Write(folder, Guid.NewGuid().ToString("N") + ".trx", text), folder.Path);
        // One test that passed, and one that wasn't run where asked for.
        static string One(string counters, bool withSkipped = false) => "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results><UnitTestResult testId=\"a\" testName=\"suite.A\" outcome=\"Passed\"/>"
            + (withSkipped ? "<UnitTestResult testId=\"s\" testName=\"suite.S\" outcome=\"NotExecuted\"/>" : "") + $"</Results><ResultSummary outcome=\"Completed\"><Counters {counters}/></ResultSummary></TestRun>";

        // Sound: all of its totals, a few of them, or only how many there were.
        Assert.Equal((null, 1, 0), (Read(One("total=\"1\" executed=\"1\" passed=\"1\" failed=\"0\" error=\"0\"")) is var full ? (full.Problem, full.Passed, full.Failed) : default));
        Assert.Equal((null, 1, 0), (Read(One("total=\"1\" failed=\"0\"")) is var few ? (few.Problem, few.Passed, few.Failed) : default));
        Assert.Null(Read(One("total=\"1\"")).Problem);
        // As dotnet test writes a test that was skipped: counted in the total, and never under notExecuted.
        var skipped = Read(One("total=\"2\" executed=\"1\" passed=\"1\" failed=\"0\" notExecuted=\"0\"", withSkipped: true));
        Assert.Equal((null, 1, 1), (skipped.Problem, skipped.Passed, skipped.Skipped));
        Assert.Null(Read(One("total=\"2\" executed=\"1\" passed=\"1\" failed=\"0\" notExecuted=\"1\"", withSkipped: true)).Problem);

        // It counts a failure and says nothing of how many passed: the failure stays known, and the file shows no pass.
        var known = Read(One("total=\"1\" failed=\"1\""));
        Assert.Equal((1, null, StepOutcome.Failed), (known.Failed, known.Executed, Came(known)));
        Assert.Contains("its totals say 1 failed, and it lists 0 that did", known.Problem);
        Assert.Equal(StepOutcome.Failed, Came(Read(One("total=\"1\" error=\"1\""))));
        Assert.Equal(StepOutcome.Failed, Came(Read(One("total=\"1\" passed=\"1\" timeout=\"1\""))));
        // Any other total that isn't what is listed: no pass.
        Assert.Contains("its totals say 0 passed, and it lists 1 that did", Read(One("total=\"1\" passed=\"0\"")).Problem);
        Assert.Contains("its totals say 3 tests ran to a result, and it lists 1 that did", Read(One("total=\"1\" executed=\"3\" passed=\"1\"")).Problem);
        Assert.Contains("its totals say 1 under \"notExecuted\", and it lists 0 with that result", Read(One("total=\"1\" passed=\"1\" failed=\"0\" notExecuted=\"1\"")).Problem);
        Assert.Contains("its total \"failed\" isn't a number", Read(One("total=\"1\" passed=\"1\" failed=\"none\"")).Problem);
    }

    [Fact]
    public void A_JUnit_suite_that_says_more_were_skipped_than_it_marks_or_a_case_that_says_it_failed_shows_no_pass()
    {
        using var folder = new TempFolder();
        TestCount Read(string text) => TestReports.ReadJUnit(Write(folder, Guid.NewGuid().ToString("N") + ".xml", text));

        // One skipped by the suite's count, and neither case marked: which of them didn't run isn't known.
        var unmarked = Read("<testsuite name=\"s\" tests=\"2\" skipped=\"1\"><testcase name=\"a\"/><testcase name=\"b\"/></testsuite>");
        Assert.Contains("the suite \"s\" says 1 skipped and lists none that were", unmarked.Problem);
        Assert.Equal((null, null, StepOutcome.Inconclusive), (unmarked.Executed, unmarked.Names, Came(unmarked)));
        Assert.Contains("says 2 skipped and lists 1 that was", Read("<testsuites disabled=\"1\" skipped=\"1\"><testsuite name=\"s\" tests=\"2\"><testcase name=\"a\"/><testcase name=\"b\"><skipped/></testcase></testsuite></testsuites>").Problem);
        // Marked: one ran and one didn't, as it says. A count for the suite alone or for all below it will do.
        var marked = Read("<testsuite name=\"s\" tests=\"2\" skipped=\"1\"><testcase name=\"a\"/><testcase name=\"b\"><skipped/></testcase></testsuite>");
        Assert.Equal((null, 1, 1, StepOutcome.Passed), (marked.Problem, marked.Passed, marked.Skipped, Came(marked)));
        Assert.Null(Read("<testsuites skipped=\"1\"><testsuite name=\"o\" tests=\"1\" skipped=\"0\"><testcase name=\"a\"/><testsuite name=\"in\" tests=\"1\" skipped=\"1\"><testcase name=\"b\" status=\"notrun\"/></testsuite></testsuite></testsuites>").Problem);

        // A case that says it failed where a runner writes that on the case itself, with nothing inside it.
        var status = Read("<testsuite name=\"s\" tests=\"2\"><testcase name=\"a\" status=\"run\" result=\"completed\"/><testcase name=\"b\" status=\"failed\"/></testsuite>");
        Assert.Equal((1, 1, StepOutcome.Failed), (status.Passed, status.Failed, Came(status)));
        Assert.Equal(StepOutcome.Failed, Came(Read("<testsuite name=\"s\" tests=\"1\"><testcase name=\"b\" result=\"error\"/></testsuite>")));
        Assert.Equal((null, 2, 0), (Read("<testsuite name=\"s\" tests=\"2\"><testcase name=\"a\" status=\"run\" result=\"completed\"/><testcase name=\"b\" status=\"passed\"/></testsuite>") is var fine ? (fine.Problem, fine.Passed, fine.Failed) : default));
    }

    /// <summary>The wrapper's project with a test run for two rows of data: report.trx.src as given, and bad.trx.src (written when a.flag and b.flag are both there) as given.</summary>
    private static (string, string)[] RowsProject(string report, string? together = null) =>
        [("lib.py", "x = 1\n"), ("report.trx.src", report), ("bad.trx.src", together ?? report), ("report.junit.src", Junit(AllPass)), ("bad.junit.src", Junit(AllPass)), .. Wrapper];

    [Theory]
    //          kind      the candidate's report                                                          comes to
    [InlineData("trx", "by test", CheckOutcome.Passed)]         // sound, its totals counting the test once
    [InlineData("trx", "by row", CheckOutcome.Passed)]          // sound, its totals counting each row
    [InlineData("trx", "row failed", CheckOutcome.Failed)]      // a row failed inside a test said to have passed
    [InlineData("trx", "counted failed", CheckOutcome.Failed)]  // its totals count a failure that no result shows
    [InlineData("junit", "sound", CheckOutcome.Passed)]
    [InlineData("junit", "skipped unmarked", CheckOutcome.Incomplete)]   // one skipped by the suite's count, no case marked
    public async Task On_a_candidate_a_failure_said_anywhere_in_a_report_is_one_though_the_command_ends_with_0(string kind, string what, string outcome)
    {
        using var f = new Fixture();
        f.Start(RowsProject(DataRows(ByTest)));
        var report = what switch
        {
            "by test" => DataRows(ByTest),
            "by row" => DataRows(ByRow),
            "row failed" => DataRows(ByTest, "Passed", SecondRowFails),
            "counted failed" => DataRows("total=\"1\" failed=\"1\""),
            "sound" => Junit(AllPass),
            _ => Junit(AllPass).Replace("tests=\"2\"", "tests=\"2\" skipped=\"1\""),
        };

        var (before, e) = await VerifyAsync(f, Fixture.Profile(Reported(kind)), f.Branch("work", ("lib.py", "x = 2\n"), ($"report.{kind}.src", report)));

        Assert.Equal(CheckOutcome.Passed, before.Outcome);
        Assert.True(e.Outcome == outcome, e.Note);
        Assert.Equal(0, e.Steps![0].ExitCode);   // the command's own ending, as it was
        if (outcome == CheckOutcome.Failed) Assert.Contains("ended with exit code 0, and its report lists a test that failed", e.Note);
        if (outcome == CheckOutcome.Incomplete) Assert.Contains("says 1 skipped and lists none that were", e.Note);
        if (outcome == CheckOutcome.Passed && kind == "trx") Assert.Contains(e.Reasons!, r => r.Contains("every test that ran on the commit the run started from (2) ran here, by name"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_would_land_on_a_moved_branch_fails_by_a_row_that_failed_though_the_command_ends_with_0(bool fails)
    {
        using var f = new Fixture();
        // The result alone and the branch alone write the sound report; the two together write the other one: the same
        // rows with the second failed, or (the control) the same rows with the totals counted the other way.
        f.Start(RowsProject(DataRows(ByTest), fails ? DataRows(ByTest, "Passed", SecondRowFails) : DataRows(ByRow)));
        var profile = Fixture.Profile(Reported("trx"));
        f.Run.Checks = [profile];
        var candidate = f.Branch("work", ("lib.py", "x = 2\n"), ("a.flag", "\n"));
        var (before, e) = await VerifyAsync(f, profile, candidate);
        Assert.True(e.Outcome == CheckOutcome.Passed, e.Note);
        f.Run.Preflight = new EngineeringPreflight { Id = "p1", Checks = [before] };
        f.Run.Evidence.Add(e);
        f.Repo.Commit(("b.flag", "\n"));

        var (landing, evidence) = await EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, "l1", DateTime.UtcNow);

        var merged = Assert.Single(evidence);
        Assert.Equal(0, merged.ExitCode);
        if (fails)
        {
            Assert.Equal((LandingOutcome.NotPassed, false, CheckOutcome.Failed), (landing.Outcome, landing.Takeable, merged.Outcome));
            Assert.Contains("its report lists a test that failed", landing.Note);
        }
        else Assert.True((landing.Outcome, landing.Takeable, merged.Outcome) == (LandingOutcome.Passed, true, CheckOutcome.Passed), landing.Note + " " + merged.Note);
    }

    // ---------------------------------------------------------------- which test is which

    [Fact]
    public void A_test_listed_twice_is_two_results_of_one_test_and_a_test_named_like_a_second_is_its_own()
    {
        using var folder = new TempFolder();
        var read = TestReports.ReadJUnit(Write(folder, "r.xml", "<testsuite name=\"s\" tests=\"3\"><testcase name=\"A\"/><testcase name=\"A\"/><testcase name=\"A #2\"/></testsuite>"));

        // Three results, of two tests: A twice, and the one whose name really is "A #2" once.
        Assert.Equal((3, 3), (read.Passed, read.Names!.Count));
        var kept = TestCount.Parse(read.NamesText);
        Assert.Equal(3, kept.Ran);
        Assert.Equal([("s.A", 2), ("s.A #2", 1)], kept.Executed.Select(t => (t.Key.Display, t.Value)).Order());

        // Held against it: the same passes, A once is one short, and "A #2" three times doesn't stand in for the second A.
        TestNames Now(params string[] names) => TestCount.Parse(TestReports.ReadJUnit(Write(folder, "now.xml", $"<testsuite name=\"s\" tests=\"{names.Length}\">{string.Concat(names.Select(n => $"<testcase name=\"{n}\"/>"))}</testsuite>")).NamesText);
        Assert.Empty(TestNames.Gone(kept, Now("A #2", "A", "A")));
        Assert.Equal([("s.A", 2, 1, false)], TestNames.Gone(kept, Now("A", "A #2")));
        Assert.Equal([("s.A", 2, 0, false)], TestNames.Gone(kept, Now("A #2", "A #2", "A #2")));
        Assert.Equal(2, TestNames.Added(kept, Now("A #2", "A #2", "A #2")));
    }

    [Fact]
    public void A_test_is_known_by_all_of_its_name_and_a_list_kept_by_an_earlier_LlamaTree_can_still_be_held_against()
    {
        // The same class and name in two suites, two projects or for two frameworks: each its own test.
        var one = new TestCase("adds", "Calc", "unit", "a/bin/net10.0/a.dll", "net10.0");
        Assert.Equal(5, new[] { one, one with { Suite = "slow" }, one with { Project = "b/bin/net10.0/b.dll" }, one with { Framework = "net11.0" }, one with { Class = "Other" } }.Distinct().Count());
        // Kept and read back whole, whatever stands in a name.
        var odd = new TestCase("with\ttab and \\ and\nline", "C", "outer" + TestCase.Within + "inner", "p.dll", "net10.0");
        var text = new TestCount(Counting.Report, 2, 1, 1, [new TestSeen(odd, TestResult.Passed), new TestSeen(one, TestResult.Failed), new TestSeen(one, TestResult.Passed), new TestSeen(new TestCase("later"), TestResult.Skipped)]).NamesText!;
        Assert.Equal(5, text.Split('\n').Length);   // the heading, and a line a result
        var back = TestCount.Parse(text);
        Assert.True(back.Structured);
        Assert.Equal((1, 2, 1, 1), (back.Executed[odd], back.Executed[one], back.Failed[one], back.Skipped[new TestCase("later")]));

        // A list as LlamaTree kept it before: a name in one piece a line, a second of the same name marked " #2".
        var old = TestCount.Parse("+ suite.A\n+ suite.A #2\n- suite.C\n~ suite.S");
        Assert.False(old.Structured);
        Assert.Equal((3, 1, 1), (old.Ran, old.Failed.Count, old.Skipped.Count));
        TestNames Now(params string[] names) => TestCount.Parse(new TestCount(Counting.Report, names.Length, 0, 0, [.. names.Select(n => new TestSeen(new TestCase(n, "suite", "suite"), TestResult.Passed))]).NamesText);
        Assert.Empty(TestNames.Gone(old, Now("A", "A", "C")));
        Assert.Equal([("suite.A", 2, 1, false)], TestNames.Gone(old, Now("A", "C", "D")));
        Assert.Equal("suite.C", Assert.Single(TestNames.Gone(old, Now("A", "A"))).Name);
    }

    [Fact]
    public void Which_test_it_is_doesnt_depend_on_the_folder_of_the_go()
    {
        using var first = new TempFolder();
        using var second = new TempFolder();
        TestCase Junit(TempFolder go) => TestReports.ReadJUnit(Write(go, "r.xml",
            $"<testsuite name=\"{Path.Combine(go.Path, "tests", "a.test.js")}\" tests=\"1\"><testcase name=\"one\" classname=\"{go.Path.Replace('\\', '/')}/tests/a.test.js\"/></testsuite>"), go.Path).Names![0].Case;
        Assert.Equal(Junit(first), Junit(second));
        Assert.Equal("./tests/a.test.js", Junit(first).Class);
        Assert.DoesNotContain(Path.GetFileName(first.Path), Junit(first).Line);

        TestCase InTrx(TempFolder go) => TestReports.ReadTrx(Write(go, "r.trx", "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results><UnitTestResult testId=\"t\" testName=\"Calc.Adds\" outcome=\"Passed\"/></Results>"
            + $"<TestDefinitions><UnitTest id=\"t\" storage=\"{Path.Combine(go.Path, "bin", "calc.dll")}\"/></TestDefinitions><ResultSummary outcome=\"Completed\"><Counters total=\"1\" passed=\"1\" failed=\"0\"/></ResultSummary></TestRun>"), go.Path).Names![0].Case;
        Assert.Equal(InTrx(first), InTrx(second));
        Assert.Equal("bin/calc.dll", InTrx(first).Project);
        // On macOS the same temporary folder is also known with /private before it.
        Assert.Equal("bin/calc.dll", TestReports.Relative("/private/var/folders/x/go/bin/calc.dll", "/var/folders/x/go"));
        Assert.Equal("bin/calc.dll", TestReports.Relative("/var/folders/x/go/bin/calc.dll", "/private/var/folders/x/go/"));
    }

    // ---------------------------------------------------------------- finding the report files

    [Fact]
    public void A_reports_place_is_matched_part_by_part_the_same_on_every_system()
    {
        using var folder = new TempFolder();
        foreach (var p in new[] { "a/TestResults/one.xml", "a/other/stray.xml", "TestResults/top.xml", "a/b/TestResults/deep.xml", "a/TestResults/sub/under.xml", "a/TestResults/notes.txt", "lower/testresults/case.xml", "root.xml" })
            Write(folder, p, "x");
        string[] Found(string pattern) => [.. TestReports.Find(folder.Path, pattern).Keys.Select(k => TestReports.Relative(k, folder.Path)).Order(StringComparer.Ordinal)];

        // Only files whose own folder is TestResults, at any depth (none included): not every .xml below.
        Assert.Equal(["TestResults/top.xml", "a/TestResults/one.xml", "a/b/TestResults/deep.xml"], Found("**/TestResults/*.xml"));
        Assert.Equal(["TestResults/top.xml"], Found("TestResults/*.xml"));
        Assert.Equal(["a/TestResults/one.xml", "a/TestResults/sub/under.xml"], Found("a/TestResults/**/*.xml"));
        Assert.Equal(["a/TestResults/one.xml"], Found("a/**/TestResults/o?e.xml"));
        Assert.Equal(["root.xml"], Found("*.xml"));
        Assert.Equal(8, Found("**").Length);
        // Letter for letter, capitals too, whatever the system's own files make of them.
        Assert.Equal(["lower/testresults/case.xml"], Found("lower/testresults/*.xml"));
        Assert.Empty(Found("lower/TestResults/*.xml"));
        Assert.Empty(Found("a/testresults/*.XML"));
        Assert.Empty(Found("Nowhere/*.xml"));
        Assert.Null(TestReports.Search(folder.Path, "Nowhere/*.xml").Problem);   // none there: that is known, not doubtful

        Assert.True(TestReports.Matches("*.trx", "a.trx") && TestReports.Matches("a*b*c", "axxbxxc") && TestReports.Matches("?", "x") && TestReports.Matches("*", ""));
        Assert.False(TestReports.Matches("*.trx", "a.trx.bak") || TestReports.Matches("a?c", "ac") || TestReports.Matches("A.xml", "a.xml"));

        // "." is the folder it stands in, at the front or between two parts: the same files as without it, and no folder named ".".
        Assert.Equal(["TestResults/top.xml"], Found("./TestResults/*.xml"));
        Assert.Equal(["TestResults/top.xml"], Found(".\\TestResults\\.\\*.xml"));
        Assert.Equal(["a/TestResults/one.xml"], Found("a/./TestResults/./one.xml"));
        Assert.Equal(Found("**/TestResults/*.xml"), Found("./**/./TestResults/*.xml"));
        Assert.Equal(["root.xml"], Found("./*.xml"));
        Assert.All(new[] { "./TestResults/*.xml", "a/./TestResults/*.xml", "./**/*.trx" }, p => Assert.Null(TestReports.PathProblem(p)));
        // ".." is never a way out of the copy, with "." beside it or not; and "." alone names no file.
        Assert.All(new[] { "../out.xml", "./../out.xml", "a/./../../out.xml", "a/..", "./Test*/./r.xml" }, p => Assert.NotNull(TestReports.PathProblem(p)));
        Assert.Contains("Say where the step writes its report", TestReports.PathProblem("./."));
        Write(folder, "../" + Path.GetFileName(folder.Path) + "-outside.xml", "x");
        try
        {
            var outside = TestReports.Search(folder.Path, "./../*.xml");
            Assert.Equal((0, "its place leaves the copy the checks run in"), (outside.Files.Count, outside.Problem));
        }
        finally { File.Delete(folder.Path + "-outside.xml"); }
    }

    [Fact]
    public void A_report_that_is_a_link_to_somewhere_else_isnt_read_as_a_folder_that_is_one_isnt_gone_into()
    {
        using var folder = new TempFolder();
        using var elsewhere = new TempFolder();
        static string Suite(string test) => $"<testsuite name=\"s\" tests=\"1\"><testcase name=\"{test}\"/></testsuite>";
        var step = new CheckStep { Executable = "x", Tests = true, Report = TestReports.JUnit, ReportPath = "out/*.xml" };
        Write(folder, "out/own.xml", Suite("own"));
        var away = Write(elsewhere, "away.xml", Suite("from-elsewhere"));

        // Beside it, sound: a file the step wrote itself is found and read.
        Assert.Equal((null, 1), (TestReports.Read(step, "", folder.Path, null) is var own ? (own.Problem, own.Passed) : default));

        // A file that is a link (here said to be one, as the disk would say it): not among the files found, and named as a link.
        Write(folder, "out/link.xml", Suite("from-elsewhere"));
        var found = TestReports.Search(folder.Path, step.ReportPath, linked: f => f.Name == "link.xml");
        Assert.Equal(["out/own.xml"], found.Files.Keys.Select(k => TestReports.Relative(k, folder.Path)));
        Assert.Equal(["out/link.xml"], found.Linked!);
        Assert.Null(found.Problem);
        Assert.Empty(TestReports.Search(folder.Path, step.ReportPath).Linked!);   // an ordinary file isn't taken for one
        File.Delete(Path.Combine(folder.Path, "out", "link.xml"));

        // On a disk that lets links be made (Windows needs the right to): the same through the disk itself, for a file and for a folder.
        try
        {
            File.CreateSymbolicLink(Path.Combine(folder.Path, "out", "link.xml"), away);
            Directory.CreateSymbolicLink(Path.Combine(folder.Path, "linked"), elsewhere.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        var real = TestReports.Search(folder.Path, "**/*.xml");
        Assert.Equal(["out/own.xml"], real.Files.Keys.Select(k => TestReports.Relative(k, folder.Path)));
        Assert.Equal(["out/link.xml"], real.Linked!);
        // The step shows nothing by it, and why is said: neither a pass on a file from outside, nor "wrote no report".
        var read = TestReports.Read(step, "", folder.Path, null);
        Assert.Contains("The report out/link.xml is a link to somewhere else", read.Problem);
        Assert.Equal((null, null), (read.Executed, read.Names));
    }

    [Fact]
    public void More_report_files_than_are_read_or_a_folder_that_cant_be_looked_into_isnt_the_same_as_no_report()
    {
        using var folder = new TempFolder();
        foreach (var i in Enumerable.Range(0, 3)) Write(folder, $"out/r{i}.xml", "<testsuite name=\"s\" tests=\"1\"><testcase name=\"t" + i + "\"/></testsuite>");
        var step = new CheckStep { Executable = "x", Tests = true, Report = TestReports.JUnit, ReportPath = "out/*.xml" };

        // At the limit: all of them, and nothing said. One more: said, not cut to the first so many.
        Assert.Equal((3, null), (TestReports.Search(folder.Path, "out/*.xml", maxFiles: 3) is var at ? (at.Files.Count, at.Problem) : default));
        Assert.Equal("more than 2 files match", TestReports.Search(folder.Path, "out/*.xml", maxFiles: 2).Problem);
        Assert.Equal((null, 3), (TestReports.Read(step, "", folder.Path, null) is var whole ? (whole.Problem, whole.Passed) : default));

        // A folder that can't be read: what was found elsewhere isn't taken for everything.
        IEnumerable<(string, bool)> Locked(string dir) => Path.GetFileName(dir) == "locked" ? throw new UnauthorizedAccessException()
            : new DirectoryInfo(dir).EnumerateFileSystemInfos().Select(e => (e.Name, e is DirectoryInfo));
        Directory.CreateDirectory(Path.Combine(folder.Path, "locked"));
        var unread = TestReports.Search(folder.Path, "**/*.xml", list: Locked);
        Assert.Equal((3, "locked couldn't be looked into"), (unread.Files.Count, unread.Problem));
        Assert.Null(TestReports.Search(folder.Path, "out/*.xml", list: Locked).Problem);   // not on the way to what is asked for

        // What couldn't be listed before the step ran leaves no way to tell which files the step wrote.
        Assert.Contains("couldn't all be listed before the step ran (locked couldn't be looked into)", TestReports.Read(step, "", folder.Path, at.Files, unread.Problem).Problem);
    }

    [Fact]
    public void The_most_report_files_one_step_is_read_from_is_a_limit_that_says_so()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(Path.Combine(folder.Path, "out"));
        for (var i = 0; i < TestReports.MaxFiles; i++) File.WriteAllText(Path.Combine(folder.Path, "out", $"r{i}.xml"), "");
        Assert.Equal((TestReports.MaxFiles, null), (TestReports.Search(folder.Path, "out/*.xml") is var at ? (at.Files.Count, at.Problem) : default));

        File.WriteAllText(Path.Combine(folder.Path, "out", "one-more.xml"), "");
        Assert.Equal($"more than {TestReports.MaxFiles:N0} files match", TestReports.Search(folder.Path, "out/*.xml").Problem);
        var read = TestReports.Read(new CheckStep { Executable = "x", Tests = true, Report = TestReports.JUnit, ReportPath = "out/*.xml" }, "", folder.Path, null);
        Assert.Contains($"The reports at out/*.xml couldn't all be found: more than {TestReports.MaxFiles:N0} files match", read.Problem);
        Assert.DoesNotContain("wrote no report", read.Problem);
    }

    [Fact]
    public void Only_the_reports_the_step_wrote_in_this_go_are_read()
    {
        using var folder = new TempFolder();
        static string Suite(string test) => $"<testsuite name=\"s\" tests=\"1\"><testcase name=\"{test}\"/></testsuite>";
        Write(folder, "out/old.xml", Suite("old"));
        Write(folder, "out/again.xml", Suite("before"));
        var step = new CheckStep { Executable = "x", Tests = true, Report = TestReports.JUnit, ReportPath = "out/*.xml" };
        var before = TestReports.Search(folder.Path, step.ReportPath);

        // Nothing written: what is there says nothing about this go.
        Assert.Contains("was there before the step ran", TestReports.Read(step, "", folder.Path, before.Files).Problem);

        // One written again (longer now) and one new: those two, and not the one left from before.
        Write(folder, "out/again.xml", Suite("written-again"));
        Write(folder, "out/new.xml", Suite("new"));
        var read = TestReports.Read(step, "", folder.Path, before.Files);
        Assert.Equal((null, 2), (read.Problem, read.Passed));
        Assert.Equal(["s.written-again", "s.new"], read.Names!.Select(n => n.Name));
    }

    // ---------------------------------------------------------------- limits: names, the artifact, what was printed

    private static string Many(int n, int from = 0) => $"<testsuite name=\"s\" tests=\"{n}\">" + string.Concat(Enumerable.Range(from, n).Select(i => $"<testcase name=\"t{i}\"/>")) + "</testsuite>";

    [Fact]
    public void More_tests_than_are_kept_by_name_are_known_by_number_and_say_why()
    {
        using var folder = new TempFolder();
        var step = new CheckStep { Executable = "x", Tests = true, Report = TestReports.JUnit, ReportPath = "out/*.xml" };

        // At the limit: each by name.
        Write(folder, "out/a.xml", Many(TestReports.MaxNames));
        var at = TestReports.Read(step, "", folder.Path, null);
        Assert.Equal((null, null, TestReports.MaxNames, TestReports.MaxNames), (at.Problem, at.CountOnly, at.Passed, at.Names!.Count));

        // One more, in the one file: the totals stand, the names don't, and the reason is given.
        Write(folder, "out/a.xml", Many(TestReports.MaxNames + 1));
        var over = TestReports.Read(step, "", folder.Path, null);
        Assert.Equal((null, TestReports.MaxNames + 1, 0, null, Counting.Report), (over.Problem, over.Passed, over.Failed, over.Names, over.Counted));
        Assert.Contains($"{TestReports.MaxNames + 1:N0} tests, more than the {TestReports.MaxNames:N0} that are kept by name", over.CountOnly);

        // The same across two files.
        Write(folder, "out/a.xml", Many(TestReports.MaxNames));
        Write(folder, "out/b.xml", Many(1, from: TestReports.MaxNames));
        var two = TestReports.Read(step, "", folder.Path, null);
        Assert.Equal((null, TestReports.MaxNames + 1, null), (two.Problem, two.Passed, two.Names));

        // As the run keeps it: by number, with why, and no list that could be taken for every test.
        using var data = new TempFolder();
        var kept = new StepEvidence { Counted = over.Counted, Executed = over.Executed };
        new CheckRunner(new EngineeringStore(data.Path)).KeepNames("run1", kept, over);
        Assert.Equal((Counting.Count, null, over.CountOnly, TestReports.MaxNames + 1), (kept.Counted, kept.NamesRef, kept.CountOnlyWhy, kept.Executed));
    }

    [Fact]
    public void A_list_of_names_longer_than_is_kept_or_one_that_cant_be_kept_leaves_the_tests_known_by_number()
    {
        using var data = new TempFolder();
        var store = new EngineeringStore(data.Path);
        var runner = new CheckRunner(store);
        // One test whose line brings the whole list to exactly as many characters as asked.
        static TestCount Long(int characters) => new(Counting.Report, 1, 0, 0, [new TestSeen(new TestCase(new string('n', characters - TestCount.Header.Length - "\n+ ".Length)), TestResult.Passed)]);
        StepEvidence Keep(CheckRunner with, TestCount count)
        {
            var kept = new StepEvidence { Counted = count.Counted, Executed = count.Executed, Passed = count.Passed };
            with.KeepNames("run1", kept, count);
            return kept;
        }

        // Exactly what an artifact holds: kept whole, and read back whole.
        var fits = Long(EngineeringStore.MaxNames);
        Assert.Equal(EngineeringStore.MaxNames, fits.NamesText!.Length);
        var whole = Keep(runner, fits);
        Assert.Equal((Counting.Report, null), (whole.Counted, whole.CountOnlyWhy));
        Assert.Equal(fits.NamesText, store.ReadArtifact("run1", whole.NamesRef!));

        // One character more: not kept cut short. Known by number, with the reason and the total as it was.
        var cut = Keep(runner, Long(EngineeringStore.MaxNames + 1));
        Assert.Equal((Counting.Count, null, 1), (cut.Counted, cut.NamesRef, cut.Executed));
        Assert.Contains($"come to {EngineeringStore.MaxNames + 1:N0} characters, more than the {EngineeringStore.MaxNames:N0} that are kept", cut.CountOnlyWhy);

        // The disk refuses (a file stands where the run's folder would be): the same, with what the disk said.
        using var nowhere = new TempFolder();
        File.WriteAllText(Path.Combine(nowhere.Path, EngineeringStore.FolderName), "in the way");
        var refused = Keep(new CheckRunner(new EngineeringStore(nowhere.Path)), Long(100));
        Assert.Equal((Counting.Count, null, 1), (refused.Counted, refused.NamesRef, refused.Executed));
        Assert.Contains("couldn't be kept", refused.CountOnlyWhy);

        // Judged: tests known by number on one side are never held by name, and the result says so.
        var profile = new CheckProfile { Id = "checks", Name = "Checks", Steps = [new CheckStep { Executable = "runner", Tests = true, Report = TestReports.JUnit, ReportPath = "r.xml" }] };
        (cut.Ran, cut.ExitCode, cut.InCopy) = (true, 0, true);
        var e = new EngineeringEvidence { Outcome = CheckOutcome.Passed, Steps = [cut] };
        (whole.Ran, whole.ExitCode) = (true, 0);
        CheckPolicy.Assess(profile, e, [new Expected(Verifier.Start, null, [whole])], [true], reference => TestCount.Parse(store.ReadArtifact("run1", reference)));
        Assert.Equal((CheckOutcome.Passed, true), (e.Outcome, e.CountOnly));
        Assert.Contains(e.Reasons!, r => r.Contains("Only how many is known, not which") && r.Contains($"more than the {EngineeringStore.MaxNames:N0} that are kept"));
    }

    [Fact]
    public void A_line_shortened_and_lines_dropped_are_each_marked_and_told_apart()
    {
        // A line as long as is kept: whole.
        var whole = new CheckRunner.Kept();
        whole.Add(new string('x', CheckRunner.KeepLine));
        Assert.Equal((false, false, CheckRunner.KeepLine + 1), (whole.Clipped, whole.Dropped, whole.ToString().Length));

        // One character longer: shortened, said where, and not counted as lines dropped. What comes after it doesn't push it out.
        var clipped = new CheckRunner.Kept();
        clipped.Add("first");
        clipped.Add(new string('x', CheckRunner.KeepLine + 1));
        clipped.Add("last");
        Assert.Equal((true, false), (clipped.Clipped, clipped.Dropped));
        Assert.Contains("[… 1 characters of this line left out …]", clipped.ToString());
        Assert.StartsWith("first\n", clipped.ToString());
        Assert.EndsWith("left out …]\nlast\n", clipped.ToString());

        // Many lines: the middle is dropped, and no line was shortened.
        var dropped = new CheckRunner.Kept();
        for (var i = 0; i < 100; i++) dropped.Add(i + new string('y', 10_000));
        Assert.Equal((false, true), (dropped.Clipped, dropped.Dropped));
        Assert.Contains("characters left out here", dropped.ToString());
        Assert.Contains("99yyy", dropped.ToString());
    }

    [Fact]
    public void A_whole_report_still_names_the_tests_when_what_was_printed_was_cut_and_names_read_from_what_was_printed_dont()
    {
        using var folder = new TempFolder();
        Write(folder, "out/r.xml", Mixed);
        const string printed = "ran suite.A\nran suite.B\nPassed: 2 tests\n";

        // From a report: read whole, whatever became of the output.
        var report = TestReports.Read(new CheckStep { Executable = "x", Tests = true, Report = TestReports.JUnit, ReportPath = "out/r.xml" }, printed, folder.Path, null, cut: true);
        Assert.Equal((null, 3, 3), (report.Problem, report.Executed, report.Names!.Count));

        // From what was printed: whole output gives them, output with a part left out can't give all of them.
        var names = new CheckStep { Executable = "x", Tests = true, NamePattern = @"^ran (\S+)" };
        Assert.Equal((null, 2), (TestReports.Read(names, printed, folder.Path, null) is var all ? (all.Problem, all.Executed) : default));
        Assert.Contains("printed more than is kept", TestReports.Read(names, printed, folder.Path, null, cut: true).Problem);
        var number = new CheckStep { Executable = "x", Tests = true, CountPattern = @"Passed: (\d+) tests" };
        Assert.Equal(2, TestReports.Read(number, printed, folder.Path, null).Executed);
        var partial = TestReports.Read(number, printed, folder.Path, null, cut: true);
        Assert.Contains("printed more than is kept", partial.Problem);
        Assert.Null(partial.Executed);

        // Telling one failure from another rests on what was printed: with a line shortened or lines dropped it isn't called the old one,
        // though a test the report shows newly failing is still new.
        var same = new Dictionary<TestCase, int> { [new TestCase("A")] = 1 };
        FailedStep Step(bool cut, Dictionary<TestCase, int> failed) => new(0, 1, "Failed!\n", cut, 3, same, failed, failed.Count);
        Assert.Equal(CheckOutcome.ExistingFailure, FailureComparison.Classify(Step(false, same), Step(false, same), false, null, "the start").Outcome);
        Assert.Equal(CheckOutcome.UnclassifiedFailure, FailureComparison.Classify(Step(true, same), Step(false, same), false, null, "the start").Outcome);
        Assert.Equal(CheckOutcome.Failed, FailureComparison.Classify(Step(true, new() { [new TestCase("A")] = 2 }), Step(false, same), false, null, "the start").Outcome);
    }

    // ---------------------------------------------------------------- held against what ran before

    private static readonly CheckProfile One = new() { Id = "checks", Name = "Checks", Steps = [new CheckStep { Executable = "runner", Tests = true, Report = TestReports.JUnit, ReportPath = "r.xml" }] };

    /// <summary>A step as a go left it, its tests kept under a reference that is the list itself: "+A +B -C ~S" (passed, failed, skipped).</summary>
    private static StepEvidence Did(string tests, int exit = 0)
    {
        var all = tests.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int Of(char sign) => all.Count(t => t[0] == sign);
        return new StepEvidence { Tests = true, Ran = true, ExitCode = exit, Executed = Of('+') + Of('-'), Passed = Of('+'), Failed = Of('-'), Skipped = Of('~'), Counted = Counting.Report, NamesRef = tests, InCopy = true };
    }

    private static TestNames? Listed(string reference) =>
        TestCount.Parse(string.Join("\n", reference.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => $"{t[0]} {new TestCase(t[1..], "suite").Line}").Prepend(TestCount.Header)));

    private static EngineeringEvidence Judge(string now, params (string Where, string Tests, int Exit)[] against) =>
        CheckPolicy.Assess(One, new EngineeringEvidence { Outcome = CheckOutcome.Passed, Steps = [Did(now)] }, [.. against.Select(a => new Expected(a.Where, null, [Did(a.Tests, a.Exit)]))], [true], Listed);

    [Fact]
    public void A_test_that_failed_before_must_still_run_deleting_skipping_or_swapping_it_isnt_mending_it()
    {
        (string, string, int) start = (Verifier.Start, "+A +B -C", 1);

        // Mended: all three run and pass.
        var mended = Judge("+A +B +C", start);
        Assert.Equal((CheckOutcome.Passed, null), (mended.Outcome, mended.CountOnly));
        Assert.Contains(mended.Reasons!, r => r.Contains("every test that ran on the commit the run started from (3) ran here, by name"));

        var deleted = Judge("+A +B", start);
        Assert.Equal((CheckOutcome.FewerTests, "suite.C"), (deleted.Outcome, Assert.Single(deleted.Missing!)));
        var skipped = Judge("+A +B ~C", start);
        Assert.Equal(CheckOutcome.FewerTests, skipped.Outcome);
        Assert.Contains("suite.C (now skipped)", skipped.Note);
        var replaced = Judge("+A +B +D", start);
        Assert.Equal((CheckOutcome.FewerTests, "suite.C"), (replaced.Outcome, Assert.Single(replaced.Missing!)));
        Assert.Contains("1 test ran that didn't run there", replaced.Note);

        // A test that ran twice there and once here is one short, though its name is still listed.
        var once = Judge("+A +B +C", (Verifier.Start, "+A +A +B +C", 0));
        Assert.Equal(CheckOutcome.FewerTests, once.Outcome);
        Assert.Contains("without a test that ran on the commit the run started from: suite.A (listed 2 times there and 1 here)", once.Note);
        Assert.Equal(CheckOutcome.Passed, Judge("+A +A +B +C", (Verifier.Start, "+A +A +B +C", 0)).Outcome);

        // A go marked as ended well whose own step lists a failure is a failure, whatever its exit code.
        var listed = Judge("+A +B -C", start);
        Assert.Equal(CheckOutcome.Failed, listed.Outcome);
        Assert.Contains("ended with exit code 0, and its report lists a test that failed", listed.Note);
    }

    [Fact]
    public void A_kept_list_of_tests_that_isnt_as_long_as_its_steps_totals_is_held_against_nothing()
    {
        (string, string, int) start = (Verifier.Start, "+A +B +C ~S", 0);
        EngineeringEvidence Against(string now, string? nowList = null, string? startList = null)
        {
            var (did, was) = (Did(now), Did(start.Item2));
            (did.NamesRef, was.NamesRef) = (nowList ?? did.NamesRef, startList ?? was.NamesRef);
            return CheckPolicy.Assess(One, new EngineeringEvidence { Outcome = CheckOutcome.Passed, Steps = [did] }, [new Expected(Verifier.Start, null, [was])], [true], Listed);
        }

        // Whole on both sides: a pass, and C deleted is seen.
        Assert.Equal(CheckOutcome.Passed, Against("+A +B +C ~S").Outcome);
        Assert.Equal(CheckOutcome.FewerTests, Against("+A +B ~S").Outcome);

        // The list kept for the starting commit lost C (three ran there by its totals, and it names two): C deleted
        // would find nothing missing, so nothing is held against it.
        var cut = Against("+A +B ~S", startList: "+A +B ~S");
        Assert.Equal(CheckOutcome.Incomplete, cut.Outcome);
        Assert.Contains("on the commit the run started from isn't whole (it names 2 that ran where the step's totals say 3)", cut.Note);
        // The same for one that lost a skipped test, or has more than its totals say.
        Assert.Contains("it names 0 that were skipped where the step's totals say 1", Against("+A +B +C ~S", startList: "+A +B +C").Note);
        Assert.Contains("it names 4 that ran where the step's totals say 3", Against("+A +B +C ~S", startList: "+A +B +C +D ~S").Note);
        // And for this go's own list.
        var own = Against("+A +B +C ~S", nowList: "+A +B ~S");
        Assert.Equal(CheckOutcome.Incomplete, own.Outcome);
        Assert.Contains("in this go isn't whole (it names 2 that ran where the step's totals say 3)", own.Note);

        // As it is read from what was kept: a line that is no result (where an artifact was cut) is counted, the heading isn't.
        var whole = TestCount.Parse(TestCount.Header + "\n+ A\n- B\n~ S\n");
        Assert.Equal((0, null, null), (whole.Unread, whole.Differs(2, 1), whole.Differs(2, null)));
        var marked = TestCount.Parse(TestCount.Header + "\n+ A\n+ B\n[cut here: the first 10 characters of 20]\n");
        Assert.Equal((1, "it has a line that names no test"), (marked.Unread, marked.Differs(2, 0)));
        Assert.Null(TestCount.Parse("+ suite.A\n+ suite.A #2\n~ suite.S").Differs(2, 1));   // one kept by an earlier LlamaTree, whole
    }

    [Fact]
    public void A_test_added_on_the_branch_that_moved_must_run_in_what_would_land()
    {
        (string, string, int) branch = ("your branch as it was", "+A +B +C +E", 0), result = ("the run's result", "+A +B +C +D", 0);

        // Both sides' tests are there: E from the branch, D from the result.
        Assert.Equal(CheckOutcome.Passed, Judge("+A +B +C +D +E", branch, result).Outcome);
        // E is gone, with as many tests as the result alone had and one more besides.
        var lost = Judge("+A +B +C +D +F", branch, result);
        Assert.Equal((CheckOutcome.FewerTests, "suite.E"), (lost.Outcome, Assert.Single(lost.Missing!)));
        Assert.Contains("that ran on your branch as it was: suite.E", lost.Note);
        // The result's own test is gone: said of the result.
        Assert.Contains("that ran on the run's result: suite.D", Judge("+A +B +C +E", branch, result).Note);
    }

    [Fact]
    public void Only_a_count_of_none_that_can_be_relied_on_shows_there_were_no_tests_before()
    {
        static Expected Start(StepEvidence was) => new(Verifier.Start, null, [was]);
        EngineeringEvidence Against(StepEvidence was) => CheckPolicy.Assess(One, new EngineeringEvidence { Outcome = CheckOutcome.Passed, Steps = [Did("+A +B")] }, [Start(was)], [true], Listed);

        // A report with no test in it, from a step that ended well: there were none.
        var none = Against(new StepEvidence { Tests = true, Ran = true, ExitCode = 0, Executed = 0, Passed = 0, Failed = 0, Counted = Counting.Report });
        Assert.Equal(CheckOutcome.Passed, none.Outcome);
        Assert.Contains(none.Reasons!, r => r.Contains("its report lists no test, so there was none there to go missing"));

        // Ended well and nothing could be read of its tests: not known, so not "none".
        var unread = Against(new StepEvidence { Tests = true, Ran = true, ExitCode = 0 });
        Assert.Equal(CheckOutcome.Incomplete, unread.Outcome);
        Assert.Contains("nothing says which tests it ran, or that it ran none", unread.Note);
        // The same with a report that can't be relied on, or a count of none from a step that ended badly.
        Assert.Equal(CheckOutcome.Incomplete, Against(new StepEvidence { Tests = true, Ran = true, ExitCode = 0, Problem = "The step wrote no report at r.xml." }).Outcome);
        var failedThere = Against(new StepEvidence { Tests = true, Ran = true, ExitCode = 1, Executed = 0, Passed = 0, Failed = 0, Counted = Counting.Report });
        Assert.DoesNotContain(failedThere.Reasons ?? [], r => r.Contains("none there to go missing"));
        Assert.Equal(true, failedThere.CountOnly);
    }
}
