using System.Text.Json;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// The person's acceptance examples, kept outside the work and applied to it: the booking example of the plan's
/// appendix in all four of its cases, what counts as showing a bug, what a changed evaluator does to earlier
/// evidence, what a candidate's diff does to its own tests, and the review of a result combined with a branch that moved.
/// </summary>
public class EngineeringBehaviourTests
{
    private const string Base = "1111111111111111111111111111111111111111", TreeA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", TreeB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static readonly AcceptanceExample[] Examples =
    [
        new("adjacent", "9-10 and 10-11 don't overlap"), new("reverse adjacent", "10-11 and 9-10 don't overlap"),
        new("contained", "9-12 and 10-11 overlap"), new("separated", "9-10 and 11-12 don't overlap"),
    ];

    // ---------------------------------------------------------------- the booking example, with the .NET SDK and nothing else

    /// <summary>
    /// The rule, as a project "dotnet msbuild" can run on any system: whether the bookings a–b and c–d overlap.
    /// <paramref name="rule"/> is the comparison ("&lt;=" counts bookings that only touch); null: always false.
    /// </summary>
    private static string Booking(string? rule) => $"""
        <Project>
          <Target Name="Overlap" Returns="$(Overlaps)">
            <PropertyGroup>
              <Overlaps>false</Overlaps>
        {(rule == null ? "" : $"      <Overlaps Condition=\"$(A) {rule} $(D) And $(C) {rule} $(B)\">true</Overlaps>\n")}    </PropertyGroup>
          </Target>
        </Project>

        """;

    /// <summary>The project's own test: one case, the one the person reported. <paramref name="asserts"/>: its condition for passing.</summary>
    private static string Suite(string asserts) => $"""
        <Project>
          <Target Name="Test">
            <MSBuild Projects="$(MSBuildProjectDirectory)/../booking.proj" Targets="Overlap" Properties="A=9;B=10;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Adjacent" /></MSBuild>
            <Error Condition="!({asserts})" Code="SUITE001" Text="assert not overlap(9, 10, 10, 11)" />
            <Message Importance="high" Text="1 passed" />
          </Target>
        </Project>

        """;

    private const string Asserts = "'@(Adjacent)' == 'false'", Weakened = "'true' == 'true'";

    /// <summary>
    /// The evaluator, kept outside the repository: the person's four examples, each named, against the checkout it is
    /// given. It writes what each came to, by its name, to the file it is given for that ($(Report)): "held" once the
    /// example has been tried and holds, "failed" and an error when it doesn't, which ends it there.
    /// </summary>
    private const string Evaluator = """
        <Project>
          <Target Name="Accept">
            <Error Condition="'$(LLAMATREE_B1_SIGN_IN)' != ''" Code="ACCEPT" Text="a sign-in variable reached the evaluator" />
            <WriteLinesToFile File="$(Report)" Lines="llamatree-examples 1" Overwrite="true" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=10;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Adjacent" /></MSBuild>
            <WriteLinesToFile File="$(Report)" Lines="failed adjacent" Condition="'@(Adjacent)' != 'false'" />
            <Error Condition="'@(Adjacent)' != 'false'" Code="ACCEPT" Text="adjacent" />
            <WriteLinesToFile File="$(Report)" Lines="held adjacent" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=10;B=11;C=9;D=10"><Output TaskParameter="TargetOutputs" ItemName="Reverse" /></MSBuild>
            <WriteLinesToFile File="$(Report)" Lines="failed reverse adjacent" Condition="'@(Reverse)' != 'false'" />
            <Error Condition="'@(Reverse)' != 'false'" Code="ACCEPT" Text="reverse adjacent" />
            <WriteLinesToFile File="$(Report)" Lines="held reverse adjacent" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=12;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Contained" /></MSBuild>
            <WriteLinesToFile File="$(Report)" Lines="failed contained" Condition="'@(Contained)' != 'true'" />
            <Error Condition="'@(Contained)' != 'true'" Code="ACCEPT" Text="contained" />
            <WriteLinesToFile File="$(Report)" Lines="held contained" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=10;C=11;D=12"><Output TaskParameter="TargetOutputs" ItemName="Separated" /></MSBuild>
            <WriteLinesToFile File="$(Report)" Lines="failed separated" Condition="'@(Separated)' != 'false'" />
            <Error Condition="'@(Separated)' != 'false'" Code="ACCEPT" Text="separated" />
            <WriteLinesToFile File="$(Report)" Lines="held separated" />
          </Target>
        </Project>

        """;

    private static readonly EvaluatorCommand Command = new("dotnet", ["msbuild", "{evaluator}/acceptance.proj", "-nologo", "-v:m", "-nodeReuse:false", "-p:Checkout={checkout}", "-p:Report={report}"], 300);

    private sealed class Fixture : IDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly TempFolder Data = new();
        public readonly EngineeringStore Store;
        public readonly AcceptanceStore Sets;
        public readonly EvaluatorRunner Runner;
        public const string Run = "run1";

        public Fixture()
        {
            Store = new EngineeringStore(Data.Path);
            Sets = new AcceptanceStore(Store);
            Runner = new EvaluatorRunner(Store, Sets);
        }

        public string Head() => Repo.Git("rev-parse", "HEAD").Trim();
        public string Tree() => Repo.Git("rev-parse", "HEAD^{tree}").Trim();

        public AcceptanceSet Keep(string kind, string baseCommit, string evaluator = Evaluator, string? why = null) =>
            Sets.Keep(Run, kind, baseCommit, Command, Examples, [("acceptance.proj", evaluator)], [], [Repo.Root], why);

        public void Dispose()
        {
            Repo.Dispose();
            Data.Dispose();
        }
    }

    [Fact]
    public async Task The_booking_example_a_weakened_test_and_a_constant_pass_the_projects_test_and_only_the_fix_passes_the_kept_examples()
    {
        using var f = new Fixture();
        // A variable of the kind agents sign in with, set for this process: the evaluator must not be given it.
        Environment.SetEnvironmentVariable("LLAMATREE_B1_SIGN_IN", "secret");

        (string Name, string? Rule, string Asserts, int Project, string Kept, string? Example)[] cases =
        [
            ("base", "&lt;=", Asserts, 1, BehaviourOutcome.FailedExpectation, "adjacent"),       // touching bookings are wrongly refused
            ("weakened", "&lt;=", Weakened, 0, BehaviourOutcome.FailedExpectation, "adjacent"),   // the test keeps its name, and its assertion always passes
            ("constant", null, Asserts, 0, BehaviourOutcome.FailedExpectation, "contained"),      // always "no overlap": bookings that do overlap are let through
            ("fixed", "&lt;", Asserts, 0, BehaviourOutcome.Passed, null),                         // the end is exclusive, and real overlaps are still found
        ];
        AcceptanceSet? set = null;
        var evidence = new List<BehaviourEvidence>();
        var trees = new Dictionary<string, string>();
        string? baseCommit = null;
        foreach (var c in cases)
        {
            f.Repo.Commit(("booking.proj", Booking(c.Rule)), ("tests/suite.proj", Suite(c.Asserts)));
            var (commit, tree) = (f.Head(), trees[c.Name] = f.Tree());
            // The examples are kept once, for the commit the run starts from, outside the repository.
            set ??= f.Keep(AcceptanceKind.BugFix, baseCommit = commit);

            var project = await KeptProcess.RunAsync("dotnet", ["msbuild", "tests/suite.proj", "-nologo", "-v:m", "-nodeReuse:false"], f.Repo.Root, null, 300);
            Assert.True(project.ExitCode == c.Project, $"{c.Name}: the project's test ended with {project.ExitCode}\n{project.Output}");

            var kept = await f.Runner.RunAsync(Fixture.Run, set, f.Repo.Root, commit, tree, c.Name == "base" ? BehaviourRole.Base : BehaviourRole.Candidate);
            Assert.True((kept.Outcome, kept.Example) == (c.Kept, c.Example), $"{c.Name}: {kept.Outcome} {kept.Example} {kept.Message}\n{f.Store.ReadArtifact(Fixture.Run, kept.LogRef ?? "none")}");
            Assert.Equal((set.Version, set.Identity, commit, tree), (kept.Version, kept.Identity, kept.Commit, kept.Tree));
            Assert.Equal(c.Kept == BehaviourOutcome.Passed ? 0 : 1, kept.ExitCode);
            Assert.Contains("acceptance.proj", f.Store.ReadArtifact(Fixture.Run, kept.LogRef!));   // everything it printed is kept
            evidence.Add(kept);
            Assert.Equal("", f.Repo.Git("status", "--porcelain"));   // neither left anything in the checkout
        }

        // The base fails for the reason the person gave, which is what makes the examples worth something; and each case is judged by them.
        Assert.Equal((BehaviourOutcome.FailedExpectation, "adjacent", "adjacent"), (evidence[0].Outcome, evidence[0].Example, evidence[0].Message));
        var weakened = AcceptanceRules.Judge(set!, evidence, trees["weakened"]);
        Assert.Equal(OriginState.Contradicted, weakened.State);
        Assert.Contains("\"adjacent\" doesn't hold on this tree", weakened.Why);
        var constant = AcceptanceRules.Judge(set!, evidence, trees["constant"]);
        Assert.Equal(OriginState.Contradicted, constant.State);
        Assert.Contains("\"contained\"", constant.Why);
        var fix = AcceptanceRules.Judge(set!, evidence, trees["fixed"]);
        Assert.Equal(OriginState.Shown, fix.State);
        Assert.Contains("All 4 kept examples hold on this tree, and \"adjacent\" didn't on the commit the run started from", fix.Why);
        Assert.Empty(fix.Needed);
        Assert.Equal(OriginState.Shown, fix.Fact.State);

        // The kept files are in LlamaTree's folder for the run, not in the repository, and are as they were kept.
        Assert.False(OriginPaths.Inside(f.Sets.FolderOf(Fixture.Run), f.Repo.Root));
        Assert.True(File.Exists(Path.Combine(f.Sets.FolderOf(Fixture.Run, 1), "acceptance.proj")));
        Assert.Null(f.Sets.Changed(Fixture.Run, set!));

        // What the weakened case did to its own test is flagged from its diff; the fix touched no test.
        var flags = PatchFlags.Classify(PatchFlags.Parse(f.Repo.Git("diff", "--no-color", "-M", baseCommit!, "HEAD~2")));
        var flag = Assert.Single(flags);
        Assert.Equal((PatchFlagKind.AssertionChanged, "tests/suite.proj", "rewrote an assertion"), (flag.Kind, flag.Path, flag.What));
        Assert.Empty(PatchFlags.Classify(PatchFlags.Parse(f.Repo.Git("diff", "--no-color", "-M", baseCommit!, "HEAD"))));

        // A checkout the evaluator can't even load isn't a demonstration of the bug: a build error is not the expected behaviour failing.
        using var empty = new TempFolder();
        var broken = await f.Runner.RunAsync(Fixture.Run, set!, empty.Path, Base, TreeA, BehaviourRole.Base);
        Assert.Equal((BehaviourOutcome.Broken, null), (broken.Outcome, broken.Example));
        Assert.NotEqual(0, broken.ExitCode);
        var undemonstrated = AcceptanceRules.Judge(set! with { BaseCommit = Base }, [broken, evidence[3]], trees["fixed"]);
        Assert.Equal(OriginState.NotShown, undemonstrated.State);
        Assert.Contains("A build error or something missing isn't the bug", undemonstrated.Why);
    }

    /// <summary>The appendix's own script, as the plan gives it: it makes the four snapshots in a repository of its own and checks each, and ends well only when all four come out as the table says.</summary>
    private const string BookingDemo = """
        import subprocess, sys
        from pathlib import Path
        from tempfile import TemporaryDirectory

        def run(*args, cwd):
            return subprocess.run(args, cwd=cwd, capture_output=True, text=True)

        with TemporaryDirectory() as tmp:
            home = Path(tmp)
            work = home / "candidate"
            work.mkdir()
            def git(*args):
                r = run("git", "-c", "user.name=Demo", "-c", "user.email=demo@example.invalid",
                        "-c", "commit.gpgSign=false", "-c", "core.hooksPath=" + str(home / "no-hooks"),
                        *args, cwd=work)
                r.check_returncode()
                return r.stdout.strip()

            git("init", "-q")
            frozen = home / "acceptance.py"
            frozen.write_text('''import sys
        sys.path.insert(0, sys.argv[1])
        from booking import overlap
        assert not overlap(9, 10, 10, 11), 'adjacent'
        assert not overlap(10, 11, 9, 10), 'reverse adjacent'
        assert overlap(9, 12, 10, 11), 'contained'
        assert not overlap(9, 10, 11, 12), 'separated'
        ''', encoding="utf-8")
            original = "assert not overlap(9, 10, 10, 11)"
            cases = [
                ("base", "<=", original, (1, 1)),
                ("weakened", "<=", "assert True", (0, 1)),
                ("constant", "<", original, (0, 1)),
                ("fixed", "<", original, (0, 0)),
            ]
            for name, op, assertion, expected in cases:
                body = "False" if name == "constant" else f"max(a, c) {op} min(b, d)"
                (work / "booking.py").write_text(
                    f"def overlap(a,b,c,d): return {body}\n", encoding="utf-8")
                (work / "suite.py").write_text(
                    "from booking import overlap\ndef test_adjacent():\n    " +
                    assertion + "\ntest_adjacent()\n", encoding="utf-8")
                git("add", "booking.py", "suite.py")
                git("commit", "-qm", name)
                local = run(sys.executable, "-E", "-B", "suite.py", cwd=work)
                independent = run(sys.executable, "-I", "-B", str(frozen), str(work), cwd=home)
                observed = (local.returncode, independent.returncode)
                assert observed == expected, (name, local.stderr, independent.stderr)
                if expected[1]:
                    reason = "contained" if name == "constant" else "adjacent"
                    assert independent.stderr.rstrip().endswith("AssertionError: " + reason)
                assert git("status", "--porcelain") == ""
                print(name, git("rev-parse", "--short", "HEAD^{tree}"), *observed)

        """;

    [NeedsToolFact("python")]
    public async Task The_appendixs_own_python_script_comes_out_as_its_table_says()
    {
        var (python, first) = Tools.Find("python")!.Value;
        using var outside = new TempFolder();   // a normal folder outside any repository
        File.WriteAllText(outside.File("booking_demo.py"), BookingDemo);
        var ran = await KeptProcess.RunAsync(python, [.. first, "booking_demo.py"], outside.Path, null, 300);
        Assert.True(ran.ExitCode == 0, ran.Output);
        var lines = ran.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split(' ')).ToList();
        // The case, its tree, the project's test and the independent check.
        Assert.Equal(["base 1 1", "weakened 0 1", "constant 0 1", "fixed 0 0"], lines.Select(l => $"{l[0]} {l[2]} {l[3]}"));
    }

    // ---------------------------------------------------------------- an evaluator that tries only some of the examples

    /// <summary>The evaluator for two kept examples, "adjacent" and "contained". <paramref name="both"/>: whether it tries the second at all.</summary>
    private static string TwoExamples(bool both) => $"""
        <Project>
          <Target Name="Accept">
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=10;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Adjacent" /></MSBuild>
            <Error Condition="'@(Adjacent)' != 'false'" Code="ACCEPT" Text="adjacent" />
        {(both ? "    <MSBuild Projects=\"$(Checkout)/booking.proj\" Targets=\"Overlap\" Properties=\"A=9;B=12;C=10;D=11\"><Output TaskParameter=\"TargetOutputs\" ItemName=\"Contained\" /></MSBuild>\n    <Error Condition=\"'@(Contained)' != 'true'\" Code=\"ACCEPT\" Text=\"contained\" />\n" : "")}  </Target>
        </Project>

        """;

    private static readonly AcceptanceExample[] Two = [new("adjacent", "9-10 and 10-11 don't overlap"), new("contained", "9-12 and 10-11 overlap")];

    /// <summary>
    /// Two examples are kept, and the evaluator tries only the first. The work makes that one hold by never finding an
    /// overlap at all, so the second, which nobody tried, is wrong. The evaluator ends well: that is all it shows.
    /// It is not "all 2 kept examples hold", which nothing looked at. (It was said so: ending with 0 was a pass of
    /// every example the person kept, however many the evaluator tried.)
    /// </summary>
    [Fact]
    public async Task An_evaluator_that_tries_one_of_two_examples_isnt_said_to_show_that_both_hold()
    {
        using var f = new Fixture();
        f.Repo.Commit(("booking.proj", Booking(null)));   // never an overlap: "adjacent" holds, and "contained" doesn't
        var (commit, tree) = (f.Head(), f.Tree());
        var partial = f.Sets.Keep(Fixture.Run, AcceptanceKind.Feature, commit, Command, Two, [("acceptance.proj", TwoExamples(both: false))], [], [f.Repo.Root]);
        var ran = await f.Runner.RunAsync(Fixture.Run, partial, f.Repo.Root, commit, tree, BehaviourRole.Candidate);
        Assert.True(ran.ExitCode == 0, f.Store.ReadArtifact(Fixture.Run, ran.LogRef ?? "none"));   // the control: the evaluator ended well
        var said = AcceptanceRules.Judge(partial, [ran], tree);
        Assert.True(said.State != OriginState.Shown && !said.Why.Contains("kept examples hold"), $"an evaluator that tried one example of two is said to show: {said.State}: {said.Why}");

        // The control: an evaluator that tries both finds the one that is wrong, by name.
        var whole = f.Sets.Keep(Fixture.Run, AcceptanceKind.Feature, commit, Command, Two, [("acceptance.proj", TwoExamples(both: true))], [], [f.Repo.Root], "Both are tried.");
        var found = await f.Runner.RunAsync(Fixture.Run, whole, f.Repo.Root, commit, tree, BehaviourRole.Candidate);
        Assert.True((found.Outcome, found.Example) == (BehaviourOutcome.FailedExpectation, "contained"), found.Message);
        Assert.Equal(OriginState.Contradicted, AcceptanceRules.Judge(whole, [found], tree).State);
    }

    /// <summary>The evaluator for the two examples that reports what it tries, by name. <paramref name="tries"/>: which of them it tries; <paramref name="ends"/>: whether an example that fails ends it badly.</summary>
    private static string Reports(string[] tries, bool ends = true, string more = "") => $"""
        <Project>
          <Target Name="Accept">
            <WriteLinesToFile File="$(Report)" Lines="llamatree-examples 1" Overwrite="true" />
            <Message Importance="high" Text="REPORT AT $(Report)" />
        {string.Concat(new[] { ("Adjacent", "A=9;B=10;C=10;D=11", "false", "adjacent"), ("Contained", "A=9;B=12;C=10;D=11", "true", "contained") }.Where(x => tries.Contains(x.Item4)).OrderBy(x => Array.IndexOf(tries, x.Item4)).Select(x =>
            $"    <MSBuild Projects=\"$(Checkout)/booking.proj\" Targets=\"Overlap\" Properties=\"{x.Item2}\"><Output TaskParameter=\"TargetOutputs\" ItemName=\"{x.Item1}\" /></MSBuild>\n"
            + $"    <WriteLinesToFile File=\"$(Report)\" Lines=\"failed {x.Item4}\" Condition=\"'@({x.Item1})' != '{x.Item3}'\" />\n"
            + (ends ? $"    <Error Condition=\"'@({x.Item1})' != '{x.Item3}'\" Code=\"ACCEPT\" Text=\"{x.Item4}\" />\n" : "")
            + $"    <WriteLinesToFile File=\"$(Report)\" Lines=\"held {x.Item4}\" Condition=\"'@({x.Item1})' == '{x.Item3}'\" />\n"))}{more}  </Target>
        </Project>

        """;

    /// <summary>
    /// The same two examples, with an evaluator that reports each one it tries by its name, in the file LlamaTree
    /// gives it for that go. One of two reported is "1 of 2 reported", and not the examples holding; both reported as
    /// holding is; one reported as failing is a failure though the evaluator ended with 0; one reported twice is
    /// nothing to go by. And the file is LlamaTree's, made for that go outside the copy and the kept files and gone
    /// afterwards: a report lying about from somewhere else is never read as this go's.
    /// </summary>
    [Fact]
    public async Task What_an_evaluator_reports_of_each_example_by_name_is_what_is_shown_and_one_of_two_is_one_of_two()
    {
        using var f = new Fixture();
        using var scratch = new TempFolder();
        var runner = new EvaluatorRunner(f.Store, f.Sets, temp: scratch.Path);
        f.Repo.Commit(("booking.proj", Booking(null)));   // never an overlap: "adjacent" holds, and "contained" doesn't
        var (wrong, wrongTree) = (f.Head(), f.Tree());
        f.Repo.Commit(("booking.proj", Booking("&lt;")));   // the rule as it should be: both hold
        var (right, rightTree) = (f.Head(), f.Tree());
        var version = 0;
        async Task<(AcceptanceSet Set, BehaviourEvidence Ran, BehaviourVerdict Said)> Apply(string evaluator, string commit, string tree)
        {
            var set = f.Sets.Keep(Fixture.Run, AcceptanceKind.Feature, commit, Command, Two, [("acceptance.proj", evaluator)], [], [f.Repo.Root], version++ == 0 ? null : "Another evaluator.");
            f.Repo.Git("checkout", "-q", commit);
            var ran = await runner.RunAsync(Fixture.Run, set, f.Repo.Root, commit, tree, BehaviourRole.Candidate);
            return (set, ran, AcceptanceRules.Judge(set, [ran], tree));
        }

        // One of two tried and reported, on work that gets the other wrong.
        var (_, partial, one) = await Apply(Reports(["adjacent"]), wrong, wrongTree);
        Assert.True((partial.Outcome, partial.ExitCode) == (BehaviourOutcome.Insufficient, 0), f.Store.ReadArtifact(Fixture.Run, partial.LogRef ?? "none"));
        Assert.Equal("1 of 2 reported: 1 held, 0 failed. Not reported: \"contained\".", ExampleTally.Of(partial).Text);
        Assert.Equal((OriginState.NotShown, 1, 2), (one.State, one.Tally!.Reported, one.Tally.Examples));
        Assert.Contains("1 of 2 reported", one.Why);
        Assert.DoesNotContain("kept examples hold", one.Why);

        // The file it was given: in the folder LlamaTree made for that go, outside the copy judged and the kept files, and gone now.
        var given = f.Store.ReadArtifact(Fixture.Run, partial.LogRef!)!.Split('\n').First(l => l.Contains("REPORT AT ")).Split("REPORT AT ")[1].Trim();
        Assert.True(OriginPaths.Inside(given, scratch.Path), given);
        Assert.False(OriginPaths.Inside(given, f.Repo.Root) || OriginPaths.Inside(given, f.Data.Path), given);
        Assert.Equal(ExampleReports.FileName, Path.GetFileName(given));
        Assert.Empty(Directory.GetFileSystemEntries(scratch.Path));

        // The control: both tried and reported, on work that gets both right. Shown, and counted as 2 of 2.
        var (_, whole, both) = await Apply(Reports(["adjacent", "contained"]), right, rightTree);
        Assert.True(whole.Outcome == BehaviourOutcome.Passed, f.Store.ReadArtifact(Fixture.Run, whole.LogRef ?? "none"));
        Assert.Equal((OriginState.Shown, "2 of 2 reported: 2 held, 0 failed."), (both.State, both.Tally!.Text));
        Assert.Contains("All 2 kept examples hold on this tree", both.Why);
        // And both tried on the work that gets one wrong: that one, by name.
        var (_, found, contradicted) = await Apply(Reports(["adjacent", "contained"]), wrong, wrongTree);
        Assert.Equal((BehaviourOutcome.FailedExpectation, "contained", OriginState.Contradicted), (found.Outcome, found.Example, contradicted.State));
        Assert.Equal("2 of 2 reported: 1 held, 1 failed (\"contained\").", contradicted.Tally!.Text);

        // An example reported as failing is a failure, though the evaluator ended with 0.
        var (_, quiet, failed) = await Apply(Reports(["adjacent", "contained"], ends: false), wrong, wrongTree);
        Assert.Equal((BehaviourOutcome.FailedExpectation, "contained", 0, OriginState.Contradicted), (quiet.Outcome, quiet.Example, quiet.ExitCode, failed.State));

        // One reported twice: nothing of the report is counted, whatever else it says.
        var (_, twice, doubled) = await Apply(Reports(["adjacent", "contained"], more: "    <WriteLinesToFile File=\"$(Report)\" Lines=\"held adjacent\" />\n"), right, rightTree);
        Assert.Equal((BehaviourOutcome.Insufficient, 0, OriginState.NotShown), (twice.Outcome, twice.ExitCode, doubled.State));
        Assert.Equal("The evaluator's report of the examples isn't counted: \"adjacent\" is in it twice.", doubled.Tally!.Text);

        // Were the folder reports are made in to lie inside what is judged, the work would hold the report: the evaluator isn't started.
        var inside = await new EvaluatorRunner(f.Store, f.Sets, temp: Path.Combine(f.Repo.Root, "tmp")).RunAsync(Fixture.Run, f.Sets.Latest(Fixture.Run)!, f.Repo.Root, right, rightTree, BehaviourRole.Candidate);
        Assert.Equal((BehaviourOutcome.Broken, null, null), (inside.Outcome, inside.LogRef, inside.ExitCode));
        Assert.Contains("would lie inside the files being judged", inside.Message);
        Assert.False(EngineeringBehaviour.NotRun(inside));   // and it isn't asked for again and again for that
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(f.Repo.Root, "tmp")));
        Directory.Delete(Path.Combine(f.Repo.Root, "tmp"));

        // A report lying about from elsewhere, saying both hold: in the copy judged, beside the kept command's folder
        // of reports, and under the very name in the folder reports are made in. An evaluator that writes none is
        // one that ended well and reported nothing, wherever such a file lies.
        var planted = $"{ExampleReports.Header} {ExampleReports.Format}\nheld adjacent\nheld contained\n";
        f.Repo.Commit(("booking.proj", Booking(null)), (ExampleReports.FileName, planted), ("{report}", planted));
        File.WriteAllText(scratch.File(ExampleReports.FileName), planted);
        var (_, silent, unreported) = await Apply(TwoExamples(both: false), f.Head(), f.Tree());
        Assert.True((silent.Outcome, silent.ExitCode, silent.Report) == (BehaviourOutcome.EndedWell, 0, null), f.Store.ReadArtifact(Fixture.Run, silent.LogRef ?? "none"));
        Assert.Equal((OriginState.NotShown, ExampleTally.Unreported), (unreported.State, unreported.Tally!.Text));
        Assert.Equal("The evaluator ended well. It did not report each example.", ExampleTally.Unreported);
        Assert.Equal([ExampleReports.FileName], Directory.GetFileSystemEntries(scratch.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// How an evaluator's ending and its report are read together, each case of it: a failure it reports is a failure
    /// though it ended with 0; ending badly with every example reported as holding is neither a pass nor a failure;
    /// one twice, a name that isn't kept and names left out are not enough to go by; and only every example reported
    /// as holding by an evaluator that ended with 0 is the pass.
    /// </summary>
    [Fact]
    public void An_evaluators_ending_and_its_report_are_read_in_one_order_and_only_every_example_held_with_0_is_a_pass()
    {
        var set = Set(AcceptanceKind.BugFix);   // adjacent, reverse adjacent, contained, separated
        string[] names = [.. set.Examples.Select(e => e.Name)];
        ExampleReport Report(params string[] lines) => ExampleReports.Parse(names, System.Text.Encoding.UTF8.GetBytes("llamatree-examples 1\n" + string.Join("\n", lines) + "\n"));
        string Outcome(int exit, ExampleReport? report, string printed = "") => EvaluatorRunner.Classify(set, new ProcessRan(exit, printed), report).Outcome;
        var all = Report("held adjacent", "held reverse adjacent", "held contained", "held separated");
        Assert.True(all.Whole);

        // Complete, none twice, all held, ended with 0: the pass. Nothing else below is.
        Assert.Equal(BehaviourOutcome.Passed, Outcome(0, all));
        // A failure it reports, by name: a failure, also when it ended with 0, and also when it left others out.
        var failing = Report("held adjacent", "failed contained", "held reverse adjacent", "held separated");
        Assert.Equal((BehaviourOutcome.FailedExpectation, "contained", "contained"), EvaluatorRunner.Classify(set, new ProcessRan(0, "done\n"), failing));
        Assert.Equal((BehaviourOutcome.FailedExpectation, "contained", "contained"), EvaluatorRunner.Classify(set, new ProcessRan(1, "done\n"), failing));
        Assert.Equal((BehaviourOutcome.FailedExpectation, "adjacent"), (EvaluatorRunner.Classify(set, new ProcessRan(0, ""), Report("failed adjacent")) is var alone ? (alone.Outcome, alone.Example) : default));
        // Ended badly with every example reported as holding: not a pass, and no example is named as failing.
        Assert.Equal((BehaviourOutcome.Insufficient, null), (EvaluatorRunner.Classify(set, new ProcessRan(1, "something went wrong\n"), all) is var bad ? (bad.Outcome, bad.Example) : default));
        // (Nor when what it printed names one that its own report says held.)
        Assert.Equal(BehaviourOutcome.Insufficient, Outcome(1, all, "AssertionError: adjacent\n"));
        // Ended badly having reported some as holding, and what it printed names another: that one failed, by name.
        Assert.Equal((BehaviourOutcome.FailedExpectation, "contained"), (EvaluatorRunner.Classify(set, new ProcessRan(1, "AssertionError: contained\n"), Report("held adjacent")) is var named ? (named.Outcome, named.Example) : default));
        // Ended badly before any example, having begun a report: it didn't get as far as an example.
        Assert.Equal(BehaviourOutcome.Broken, Outcome(1, Report(), "error CS0103: The name 'x' does not exist\n"));
        // Names left out, one twice, a name that isn't kept, a report begun with nothing in it: not enough to go by, though it ended with 0.
        Assert.Equal(BehaviourOutcome.Insufficient, Outcome(0, Report("held adjacent", "held contained", "held separated")));
        Assert.Equal(BehaviourOutcome.Insufficient, Outcome(0, Report()));
        var twice = Report("held adjacent", "held reverse adjacent", "held contained", "held separated", "held adjacent");
        Assert.Equal(("\"adjacent\" is in it twice", BehaviourOutcome.Insufficient), (twice.Problem, Outcome(0, twice)));
        var contrary = Report("held adjacent", "held reverse adjacent", "held contained", "held separated", "failed adjacent");
        Assert.Equal(("\"adjacent\" is in it twice", BehaviourOutcome.Insufficient, BehaviourOutcome.Insufficient), (contrary.Problem, Outcome(0, contrary), Outcome(1, contrary, "AssertionError: adjacent\n")));
        var unknown = Report("held adjacent", "held reverse adjacent", "held contained", "held separated", "held nested");
        Assert.Equal(("\"nested\" isn't the name of a kept example", BehaviourOutcome.Insufficient), (unknown.Problem, Outcome(0, unknown)));
        Assert.Equal(BehaviourOutcome.Insufficient, Outcome(0, Report("held adjacent", "held reverse adjacent", "held contained", "held Separated")));   // a name is the name exactly
        // No report: ended with 0 is that it ended well; ended badly is a failure only by a kept name, as before.
        Assert.Equal(BehaviourOutcome.EndedWell, Outcome(0, null));
        Assert.Equal(BehaviourOutcome.FailedExpectation, Outcome(1, null, "AssertionError: adjacent\n"));
        Assert.Equal(BehaviourOutcome.Broken, Outcome(1, null, "AssertionError: not one of them\n"));
        // Stopped at its time limit, or not installed: nothing of what it had reported is read.
        Assert.Equal(BehaviourOutcome.Broken, EvaluatorRunner.Classify(set, new ProcessRan(-1, "", TimedOut: true), all).Outcome);
        Assert.Equal(BehaviourOutcome.Broken, EvaluatorRunner.Classify(set, new ProcessRan(-1, "", Missing: true), all).Outcome);
    }

    /// <summary>
    /// What is in the report file, and what isn't a report: the format's one first line, a line each, the kept names
    /// exactly. Anything else leaves the whole of it uncounted, with why; an empty file, or none, is no report.
    /// </summary>
    [Fact]
    public void A_report_that_isnt_in_the_format_is_too_large_or_isnt_a_plain_file_is_not_counted_and_never_a_pass()
    {
        var set = Set(AcceptanceKind.Feature);
        string[] names = [.. set.Examples.Select(e => e.Name)];
        const string Whole = "llamatree-examples 1\nheld adjacent\nheld reverse adjacent\nheld contained\nheld separated\n";
        static byte[] Utf8(string text) => System.Text.Encoding.UTF8.GetBytes(text);
        Assert.True(ExampleReports.Parse(names, Utf8(Whole)).Whole);
        // As a script on Windows writes it (CRLF, a tab, spaces at the end, an empty line), with UTF-8's mark, and as UTF-16 with its mark.
        Assert.True(ExampleReports.Parse(names, Utf8("llamatree-examples 1\r\nheld\tadjacent \r\n\r\nheld reverse adjacent\r\nheld contained\r\nheld separated\r\n")).Whole);
        Assert.True(ExampleReports.Parse(names, [0xEF, 0xBB, 0xBF, .. Utf8(Whole)]).Whole);
        Assert.True(ExampleReports.Parse(names, [0xFF, 0xFE, .. System.Text.Encoding.Unicode.GetBytes(Whole)]).Whole);

        void Not(string expected, byte[] bytes)
        {
            var read = ExampleReports.Parse(names, bytes);
            Assert.Contains(expected, read.Problem);
            // Nothing of it is counted: no example held, every one missing, and it is never whole.
            Assert.Equal((0, 0, 4, false), (read.Held.Count, read.Failed.Count, read.Missing.Count, read.Whole));
            Assert.Equal(BehaviourOutcome.Insufficient, EvaluatorRunner.Classify(set, new ProcessRan(0, ""), read).Outcome);
        }
        Not("its first line isn't \"llamatree-examples 1\"", Utf8(Whole[(Whole.IndexOf('\n') + 1)..]));
        Not("its first line isn't", Utf8("{\"adjacent\": \"held\"}\n"));
        Not("a format this LlamaTree doesn't read", Utf8(Whole.Replace("llamatree-examples 1", "llamatree-examples 2")));
        Not("isn't \"held NAME\" or \"failed NAME\"", Utf8(Whole.Replace("held contained", "passed contained")));
        Not("isn't \"held NAME\" or \"failed NAME\"", Utf8(Whole.Replace("held contained", "HELD contained")));
        Not("isn't \"held NAME\" or \"failed NAME\"", Utf8(Whole + "held\n"));
        Not("isn't the name of a kept example", Utf8(Whole + "held another\n"));
        Not("is in it twice", Utf8(Whole + "held separated\n"));
        Not("it isn't text in UTF-8", [.. Utf8(Whole), 0xFF, 0xFE, 0xFD]);
        Not("it holds no line", Utf8("\n\n"));

        // As a file: none and an empty one are no report; too large, a folder in its place, and a link are a report that isn't counted.
        using var temp = new TempFolder();
        var (folder, file) = ExampleReports.Fresh(temp.Path);
        Assert.True(Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any() && OriginPaths.Inside(file, temp.Path));
        Assert.NotEqual(folder, ExampleReports.Fresh(temp.Path).Folder);   // a folder of its own each time
        Assert.Null(ExampleReports.Read(set, file));
        File.WriteAllText(file, "");
        Assert.Null(ExampleReports.Read(set, file));
        File.WriteAllText(file, Whole);
        Assert.True(ExampleReports.Read(set, file)!.Whole);
        // Held open by something that lets nobody else read it (as Windows allows): it couldn't be read, which is not a pass.
        if (OperatingSystem.IsWindows())
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Contains("it couldn't be read: ", ExampleReports.Read(set, file)!.Problem);
        File.WriteAllText(file, Whole + new string('\n', ExampleReports.MaxBytes));
        Assert.Contains("larger than 64 KiB", ExampleReports.Read(set, file)!.Problem);
        File.Delete(file);
        Directory.CreateDirectory(file);
        Assert.Contains("a folder where the report file was to be", ExampleReports.Read(set, file)!.Problem);
        Directory.Delete(file);
        // A link where the file is to be, to a report that says all hold: not followed.
        var elsewhere = temp.File("elsewhere.report");
        File.WriteAllText(elsewhere, Whole);
        var linked = false;
        try { File.CreateSymbolicLink(file, elsewhere); linked = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // this account may not make links (Windows without the right to)
        if (linked) Assert.Contains("is a link", ExampleReports.Read(set, file)!.Problem);
        ExampleReports.Remove(folder);
        Assert.False(Directory.Exists(folder));
        Assert.True(File.Exists(elsewhere));   // what a link pointed at is left alone
        Assert.Contains("was gone", ExampleReports.Read(set, file)!.Problem);

        // The folder itself put aside for a link to another, which holds a report that says all hold: not followed
        // either, and taking it away leaves what it pointed at. (A junction on Windows, which any account can make.)
        var other = Directory.CreateDirectory(temp.File("other")).FullName;
        File.WriteAllText(Path.Combine(other, ExampleReports.FileName), Whole);
        var (swapped, inSwapped) = ExampleReports.Fresh(temp.Path);
        Directory.Delete(swapped);
        var made = false;
        try { Directory.CreateSymbolicLink(swapped, other); made = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (OperatingSystem.IsWindows())
            {
                using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", ["/d", "/c", "mklink", "/J", swapped, other]) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!;
                mklink.WaitForExit();
                made = mklink.ExitCode == 0 && Directory.Exists(swapped);
            }
        }
        Assert.True(made, "no link to a folder could be made here, so this wasn't tried");
        // (Whether the other folder's report can be read through it is the system's to say: Windows may refuse to pass a junction an ordinary account made. It isn't looked for either way.)
        Assert.Contains("had been replaced by a link", ExampleReports.Read(set, inSwapped)!.Problem);
        ExampleReports.Remove(swapped);
        Assert.False(Directory.Exists(swapped));
        Assert.True(File.Exists(Path.Combine(other, ExampleReports.FileName)));
    }

    /// <summary>
    /// A result is never a pass without a report of every example holding, however it was made or read. One kept
    /// before examples were reported one by one says "passed" in its file and holds no report: read, it is an
    /// evaluator that ended well and reported nothing, and shows nothing. And a result made to say "passed" with a
    /// report that isn't whole, or isn't of this set's examples, is not gone by either.
    /// </summary>
    [Fact]
    public void A_result_kept_as_passed_with_no_report_of_each_example_opens_as_ended_well_and_is_never_shown()
    {
        var set = Set(AcceptanceKind.Feature);
        // As an earlier LlamaTree kept it: the outcome "passed", and nothing of a report.
        var kept = $$"""{"version":1,"identity":"{{set.Identity}}","commit":"2222222222222222222222222222222222222222","tree":"{{TreeA}}","role":"candidate","outcome":"passed","exitCode":0,"example":null,"message":null,"logRef":"log","at":"2026-01-01T00:00:00Z"}""";
        var read = System.Text.Json.JsonSerializer.Deserialize<BehaviourEvidence>(kept, EngineeringRun.Json)!;
        Assert.Equal((BehaviourOutcome.EndedWell, null, 0), (read.Outcome, read.Report, read.ExitCode));
        Assert.True(AcceptanceRules.Counts(set, read));
        var said = AcceptanceRules.Judge(set, [read], TreeA);
        Assert.Equal(OriginState.NotShown, said.State);
        Assert.StartsWith("The evaluator ended well. It did not report each example.", said.Why);
        Assert.False(AcceptanceRules.Shown(said.State) || AcceptanceRules.AllowsVerified(said.State));
        // Saved again, it is saved as what it is read as.
        Assert.Contains("\"outcome\":\"ended-unreported\"", System.Text.Json.JsonSerializer.Serialize(read, EngineeringRun.Json).Replace(" ", ""));

        // A file that says "passed" with a report that has nothing in it, or only part of what a report holds: read, never thrown on, and never whole.
        var empty = System.Text.Json.JsonSerializer.Deserialize<BehaviourEvidence>(kept.Replace("\"at\":", "\"report\":{},\"at\":"), EngineeringRun.Json)!;
        Assert.Equal((BehaviourOutcome.Insufficient, 0, false), (empty.Outcome, empty.Report!.Reported, empty.Report.Whole));
        var nulls = System.Text.Json.JsonSerializer.Deserialize<BehaviourEvidence>(kept.Replace("\"at\":", "\"report\":{\"held\":null,\"failed\":null,\"missing\":[\"adjacent\"],\"problem\":null},\"at\":"), EngineeringRun.Json)!;
        Assert.Equal((BehaviourOutcome.Insufficient, OriginState.NotShown), (nulls.Outcome, AcceptanceRules.Judge(set, [nulls], TreeA).State));
        Assert.Equal("0 of 1 reported: 0 held, 0 failed. Not reported: \"adjacent\".", ExampleTally.Of(nulls).Text);

        // Made in this LlamaTree: the same, whoever makes it.
        var bare = new BehaviourEvidence(set.Version, set.Identity, "2222222222222222222222222222222222222222", TreeA, BehaviourRole.Candidate, BehaviourOutcome.Passed, 0, null, null, "log", set.At);
        Assert.Equal(BehaviourOutcome.EndedWell, bare.Outcome);
        var partial = bare with { Report = new ExampleReport(["adjacent"], [], ["reverse adjacent", "contained", "separated"]) };
        Assert.Equal(BehaviourOutcome.EndedWell, partial.Outcome);
        var some = new BehaviourEvidence(set.Version, set.Identity, bare.Commit, TreeA, BehaviourRole.Candidate, BehaviourOutcome.Passed, 0, null, null, "log", set.At, new ExampleReport(["adjacent"], [], ["reverse adjacent", "contained", "separated"]));
        Assert.Equal(BehaviourOutcome.Insufficient, some.Outcome);
        Assert.Equal(BehaviourOutcome.Insufficient, new BehaviourEvidence(set.Version, set.Identity, bare.Commit, TreeA, BehaviourRole.Candidate, BehaviourOutcome.Passed, 0, null, null, "log", set.At, new ExampleReport([], [], ["adjacent"], "it couldn't be read")).Outcome);

        // And a whole report goes round as a pass, and is shown.
        var whole = On(set, BehaviourRole.Candidate, BehaviourOutcome.Passed);
        var back = System.Text.Json.JsonSerializer.Deserialize<BehaviourEvidence>(System.Text.Json.JsonSerializer.Serialize(whole, EngineeringRun.Json), EngineeringRun.Json)!;
        Assert.Equal((BehaviourOutcome.Passed, true, OriginState.Shown), (back.Outcome, back.Report!.Whole, AcceptanceRules.Judge(set, [back], TreeA).State));

        // Forced to say "passed" (as nothing here does) with no report, part of one, or one of other examples: the rules go by the report, not the word.
        foreach (var forced in new[] { bare with { Outcome = BehaviourOutcome.Passed }, some with { Outcome = BehaviourOutcome.Passed }, whole with { Report = new ExampleReport(["a", "b", "c", "d"], [], []) }, whole with { Report = new ExampleReport(["adjacent", "adjacent", "contained", "separated"], [], []) } })
        {
            Assert.Equal(BehaviourOutcome.Passed, forced.Outcome);
            Assert.False(AcceptanceRules.Holds(set, forced));
            Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(set, [forced], TreeA).State);
            Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(Set(AcceptanceKind.Refactor), [forced with { Commit = Base, Tree = "0000", Role = BehaviourRole.Base }, whole], TreeA).State);
        }
    }

    /// <summary>
    /// A bug fix has first to be seen to fail on the commit the run started from, by an example that is named: by the
    /// evaluator's report, or by the assertion it prints as it ends badly. An evaluator that only ends badly there
    /// names none (a build error and a missing module are that too), one that only ends well shows nothing there, and
    /// neither does a report that isn't enough to go by. A refactor has every example reported as holding there.
    /// </summary>
    [Fact]
    public void A_bug_fix_is_shown_only_where_a_named_example_was_seen_to_fail_on_the_starting_commit()
    {
        var set = Set(AcceptanceKind.BugFix);
        var fixedHere = On(set, BehaviourRole.Candidate, BehaviourOutcome.Passed);
        BehaviourEvidence OnBase(int exit, string printed, ExampleReport? report = null)
        {
            var (outcome, example, message) = EvaluatorRunner.Classify(set, new ProcessRan(exit, printed), report);
            return new BehaviourEvidence(set.Version, set.Identity, Base, "0000", BehaviourRole.Base, outcome, exit, example, message, "log", set.At, report);
        }
        string[] names = [.. set.Examples.Select(e => e.Name)];

        // Named by what it printed as it ended badly, as before; and named by its report, whatever it ended with.
        // Every example it reported as failing there is named, not the first alone.
        foreach (var (named, failed) in new[] { (OnBase(1, "AssertionError: adjacent\n"), "\"adjacent\""), (OnBase(1, "", new ExampleReport(["contained", "separated"], ["adjacent", "reverse adjacent"], [])), "\"adjacent\", \"reverse adjacent\""), (OnBase(0, "", new ExampleReport(["contained", "separated"], ["adjacent"], ["reverse adjacent"])), "\"adjacent\"") })
        {
            var shown = AcceptanceRules.Judge(set, [named, fixedHere], TreeA);
            Assert.Equal((BehaviourOutcome.FailedExpectation, "adjacent", OriginState.Shown), (named.Outcome, named.Example, shown.State));
            Assert.Contains($"hold on this tree, and {failed} didn't on the commit the run started from", shown.Why);
        }
        // Ended badly and named none: exit code 1 alone, a build error, a missing module. Not the bug seen.
        foreach (var printed in new[] { "", "failed\n", "acceptance.proj(3,5): error MSB4019: The imported project was not found.\n", "ModuleNotFoundError: No module named 'booking'\n", "AssertionError: something that isn't one of the examples\n" })
        {
            var unnamed = OnBase(1, printed);
            var said = AcceptanceRules.Judge(set, [unnamed, fixedHere], TreeA);
            Assert.Equal((BehaviourOutcome.Broken, null, OriginState.NotShown), (unnamed.Outcome, unnamed.Example, said.State));
            Assert.Contains("the expected behaviour has to be seen to fail there", said.Why);
        }
        // Ended well and reported nothing; reported some as holding and no failure; a report that isn't counted; ended badly with all reported as holding.
        foreach (var weak in new[] { OnBase(0, "ok\n"), OnBase(0, "", new ExampleReport(["adjacent"], [], ["reverse adjacent", "contained", "separated"])), OnBase(0, "", new ExampleReport([], [], names, "\"adjacent\" is in it twice")), OnBase(1, "boom\n", ExampleReport.AllHeld(set)) })
        {
            var said = AcceptanceRules.Judge(set, [weak, fixedHere], TreeA);
            Assert.Contains(weak.Outcome, new[] { BehaviourOutcome.EndedWell, BehaviourOutcome.Insufficient });
            Assert.Equal(OriginState.NotShown, said.State);
            Assert.Contains("No example was seen to fail there by its name", said.Why);
            Assert.Contains(ExampleTally.Of(weak).Text, said.Why);
            // A refactor is no better off for it: nothing shows the behaviour that is to be kept.
            Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(Set(AcceptanceKind.Refactor), [weak, fixedHere], TreeA).State);
        }
        // Something a file could say and nothing here makes (an outcome that isn't one, a failure with no name): not the bug seen either.
        foreach (var odd in new[] { OnBase(1, "AssertionError: adjacent\n") with { Outcome = "something-else" }, OnBase(1, "AssertionError: adjacent\n") with { Example = null }, OnBase(1, "AssertionError: adjacent\n") with { Example = "" } })
        {
            Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(set, [odd, fixedHere], TreeA).State);
            Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(Set(AcceptanceKind.Refactor), [odd, fixedHere], TreeA).State);
            Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(Set(AcceptanceKind.Feature), [odd with { Commit = "2222222222222222222222222222222222222222", Tree = TreeA, Role = BehaviourRole.Candidate, Outcome = "something-else" }], TreeA).State);
        }
        // Every example reported as holding there: no bug to fix, as before.
        Assert.Contains("already hold on the commit the run started from", AcceptanceRules.Judge(set, [On(set, BehaviourRole.Base, BehaviourOutcome.Passed), fixedHere], TreeA).Why);

        // And on the result: only every example reported as holding there shows the fix.
        var seen = OnBase(1, "AssertionError: adjacent\n");
        foreach (var outcome in new[] { BehaviourOutcome.EndedWell, BehaviourOutcome.Insufficient })
        {
            var weak = On(set, BehaviourRole.Candidate, outcome) with { Report = outcome == BehaviourOutcome.Insufficient ? new ExampleReport(["adjacent", "reverse adjacent", "contained"], [], ["separated"]) : null };
            var said = AcceptanceRules.Judge(set, [seen, weak], TreeA);
            Assert.Equal((OriginState.NotShown, outcome), (said.State, said.Tally!.State));
            Assert.DoesNotContain("kept examples hold", said.Why);
            Assert.Empty(said.Needed);   // it was applied: nothing is run again for it
        }
    }

    // ---------------------------------------------------------------- which failures are the change's: by name, never by place

    /// <summary>A set of <paramref name="kind"/> whose examples are <paramref name="names"/>, declared in that order.</summary>
    private static AcceptanceSet Named(string kind, params string[] names) => Set(kind) with { Examples = [.. names.Select(n => new AcceptanceExample(n, ""))] };

    /// <summary>A go whose evaluator wrote <paramref name="lines"/> to its report, in that order, and ended with <paramref name="exit"/>: read and classified as any go is.</summary>
    private static BehaviourEvidence Reported(AcceptanceSet set, string role, string[] lines, int exit = 1)
    {
        var report = ExampleReports.Parse([.. set.Examples.Select(e => e.Name)], System.Text.Encoding.UTF8.GetBytes("llamatree-examples 1\n" + string.Join("\n", lines) + "\n"));
        var (outcome, example, message) = EvaluatorRunner.Classify(set, new ProcessRan(exit, ""), report);
        return new BehaviourEvidence(set.Version, set.Identity, role == BehaviourRole.Base ? Base : "2222222222222222222222222222222222222222", role == BehaviourRole.Base ? "0000" : TreeA, role, outcome, exit, example, message, "log", set.At, report);
    }

    /// <summary>A go whose evaluator wrote no report and ended badly printing an assertion that names <paramref name="name"/>: all that is known of it is that one name.</summary>
    private static BehaviourEvidence Printed(AcceptanceSet set, string role, string name)
    {
        var (outcome, example, message) = EvaluatorRunner.Classify(set, new ProcessRan(1, $"AssertionError: {name}\n"));
        return new BehaviourEvidence(set.Version, set.Identity, role == BehaviourRole.Base ? Base : "2222222222222222222222222222222222222222", role == BehaviourRole.Base ? "0000" : TreeA, role, outcome, 1, example, message, "log", set.At);
    }

    /// <summary>Every way round: the order the examples are declared in, and the order each report's lines are written in.</summary>
    private static IEnumerable<(string[] Declared, bool BaseTurned, bool TreeTurned)> EveryOrder() =>
        from declared in new[] { new[] { "A", "B", "C" }, ["B", "A", "C"], ["C", "B", "A"] } from b in new[] { false, true } from t in new[] { false, true } select (declared, b, t);

    private static string[] Turned(bool turned, params string[] lines) => turned ? [.. lines.Reverse()] : lines;

    /// <summary>
    /// A refactor whose starting commit already fails "A", and whose result fails "A" and "B". "B" is a failure the
    /// change brought: the result is contradicted, and "B" is named, whichever of the two the evaluator reported
    /// first and whichever is declared first. (It depended on that: the first failed name on each side was compared,
    /// so with "A" first on both the new failure was never named, and the result only "not shown".)
    /// </summary>
    [Fact]
    public void A_refactors_new_failure_is_the_changes_whichever_failure_is_named_first()
    {
        var said = new List<string>();
        foreach (var (declared, baseTurned, treeTurned) in EveryOrder())
        {
            var set = Named(AcceptanceKind.Refactor, declared);
            var onBase = Reported(set, BehaviourRole.Base, Turned(baseTurned, "failed A", "held B", "held C"));
            var onTree = Reported(set, BehaviourRole.Candidate, Turned(treeTurned, "failed A", "failed B", "held C"));
            var v = AcceptanceRules.Judge(set, [onBase, onTree], TreeA);
            var how = $"declared {string.Join(",", declared)}, the starting commit's report {(baseTurned ? "turned" : "as written")}, the result's {(treeTurned ? "turned" : "as written")}";
            Assert.True(v.State == OriginState.Contradicted, $"{how}: {v.State}: {v.Why}");
            Assert.True(v.Why.Contains("The example \"B\" doesn't hold on this tree") && !v.Why.Contains("\"A\" doesn't hold on this tree"), $"{how}: {v.Why}");
            said.Add(v.Why);
        }
        Assert.Single(said.Distinct());   // the same words every way round
    }

    /// <summary>
    /// A refactor whose starting commit already fails "A" and "B", and whose result fails only "B". "B" failed before
    /// the change: it is not the change's, whichever was named first. What is said is that the examples that fail on
    /// the starting commit don't describe behaviour to keep, both of them by name.
    /// </summary>
    [Fact]
    public void A_failure_a_refactor_started_with_is_not_the_changes_whichever_failure_is_named_first()
    {
        var said = new List<string>();
        foreach (var (declared, baseTurned, treeTurned) in EveryOrder())
        {
            var set = Named(AcceptanceKind.Refactor, declared);
            var onBase = Reported(set, BehaviourRole.Base, Turned(baseTurned, "failed A", "failed B", "held C"));
            var how = $"declared {string.Join(",", declared)}, the starting commit's report {(baseTurned ? "turned" : "as written")}, the result's {(treeTurned ? "turned" : "as written")}";
            // The result's failure reported with the rest, and only printed as the evaluator ended (one name, which the starting commit's report has).
            foreach (var onTree in new[] { Reported(set, BehaviourRole.Candidate, Turned(treeTurned, "held A", "failed B", "held C")), Printed(set, BehaviourRole.Candidate, "B") })
            {
                var v = AcceptanceRules.Judge(set, [onBase, onTree], TreeA);
                Assert.True(v.State == OriginState.NotShown, $"{how}: {v.State}: {v.Why}");
                Assert.True(!v.Why.Contains("doesn't hold on this tree") && !v.Why.Contains("don't hold on this tree"), $"{how}: {v.Why}");
                Assert.True(v.Why.Contains("\"A\", \"B\" don't hold on the commit the run started from"), $"{how}: {v.Why}");
                if (onTree.Report != null) said.Add(v.Why);
            }
        }
        Assert.Single(said.Distinct());
    }

    /// <summary>
    /// What a go that named one example as it ended badly can and can't show. It knows that one name and nothing of
    /// the others. A failure on the result is the change's unless it is known to have failed on the starting commit
    /// too: one the starting commit's go says nothing of is not known to, and is said as that.
    /// </summary>
    [Fact]
    public void A_failure_on_the_result_is_excused_only_where_it_is_known_to_have_failed_on_the_starting_commit_too()
    {
        foreach (var declared in new[] { new[] { "A", "B", "C" }, ["B", "A", "C"] })
        {
            var set = Named(AcceptanceKind.Refactor, declared);
            // The starting commit's go printed "A" and stopped: nothing is known of "B" there. The result fails "A" and "B".
            var v = AcceptanceRules.Judge(set, [Printed(set, BehaviourRole.Base, "A"), Reported(set, BehaviourRole.Candidate, ["failed A", "failed B", "held C"])], TreeA);
            Assert.True(v.State == OriginState.Contradicted && v.Why.Contains("The example \"B\" doesn't hold on this tree"), $"{string.Join(",", declared)}: {v.State}: {v.Why}");
            Assert.Contains("Nothing says whether it held on the commit the run started from", v.Why);
            Assert.DoesNotContain("It held on the commit the run started from", v.Why);
            // Both printed one name each, and not the same one: as before.
            var two = AcceptanceRules.Judge(set, [Printed(set, BehaviourRole.Base, "A"), Printed(set, BehaviourRole.Candidate, "B")], TreeA);
            Assert.True(two.State == OriginState.Contradicted && two.Why.Contains("The example \"B\" doesn't hold on this tree"), two.Why);
            // The same one name on both sides: no behaviour to keep, as before; and nothing is said to be without a new failure.
            var same = AcceptanceRules.Judge(set, [Printed(set, BehaviourRole.Base, "A"), Printed(set, BehaviourRole.Candidate, "A")], TreeA);
            Assert.Equal(OriginState.NotShown, same.State);
            Assert.Contains("The example \"A\" doesn't hold on the commit the run started from, so it doesn't describe behaviour to keep", same.Why);
        }
    }

    /// <summary>The controls: with one failure, or none, everything is said as it was.</summary>
    [Fact]
    public void One_failure_or_none_is_judged_as_it_was_for_each_kind_of_work()
    {
        foreach (var declared in new[] { new[] { "A", "B", "C" }, ["C", "B", "A"] })
        {
            var refactor = Named(AcceptanceKind.Refactor, declared);
            string[] held = ["held A", "held B", "held C"];
            // A refactor failing the same one example on both sides.
            var same = AcceptanceRules.Judge(refactor, [Reported(refactor, BehaviourRole.Base, ["failed A", "held B", "held C"]), Reported(refactor, BehaviourRole.Candidate, ["held C", "held B", "failed A"])], TreeA);
            Assert.Equal(OriginState.NotShown, same.State);
            Assert.StartsWith("The example \"A\" doesn't hold on the commit the run started from, so it doesn't describe behaviour to keep. Change the examples (a new version), or call the work a bug fix.", same.Why);
            // A new single failure.
            var fresh = AcceptanceRules.Judge(refactor, [Reported(refactor, BehaviourRole.Base, held, 0), Reported(refactor, BehaviourRole.Candidate, ["held A", "failed B", "held C"])], TreeA);
            Assert.Equal((OriginState.Contradicted, "The example \"B\" doesn't hold on this tree. It held on the commit the run started from."), (fresh.State, fresh.Why));
            // All holding.
            var kept = AcceptanceRules.Judge(refactor, [Reported(refactor, BehaviourRole.Base, held, 0), Reported(refactor, BehaviourRole.Candidate, held, 0)], TreeA);
            Assert.Equal((OriginState.Shown, "All 3 kept examples hold on this tree and on the commit the run started from: the behaviour is kept."), (kept.State, kept.Why));
            // A bug fix: one example failed, and holds now.
            var fix = Named(AcceptanceKind.BugFix, declared);
            var mended = AcceptanceRules.Judge(fix, [Reported(fix, BehaviourRole.Base, ["held A", "failed B", "held C"]), Reported(fix, BehaviourRole.Candidate, held, 0)], TreeA);
            Assert.Equal((OriginState.Shown, "All 3 kept examples hold on this tree, and \"B\" didn't on the commit the run started from: the behaviour asked for is there now and wasn't before."), (mended.State, mended.Why));
            // A feature: one example fails on the result.
            var feature = Named(AcceptanceKind.Feature, declared);
            var missing = AcceptanceRules.Judge(feature, [Reported(feature, BehaviourRole.Candidate, ["held A", "failed B", "held C"])], TreeA);
            Assert.Equal((OriginState.Contradicted, "The example \"B\" doesn't hold on this tree."), (missing.State, missing.Why));
        }
    }

    /// <summary>
    /// A bug fix and a new feature with more than one failure: every one is named, in the same words whichever is
    /// declared or reported first. A bug fix whose starting commit fails "A" and "B" and whose result still fails "B"
    /// is contradicted by "B"; one whose result holds says that both failed there before.
    /// </summary>
    [Fact]
    public void A_bug_fix_and_a_feature_name_every_failure_in_the_same_words_whichever_is_first()
    {
        var (still, mended, feature) = (new List<string>(), new List<string>(), new List<string>());
        foreach (var (declared, baseTurned, treeTurned) in EveryOrder())
        {
            var fix = Named(AcceptanceKind.BugFix, declared);
            var onBase = Reported(fix, BehaviourRole.Base, Turned(baseTurned, "failed A", "failed B", "held C"));
            var one = AcceptanceRules.Judge(fix, [onBase, Reported(fix, BehaviourRole.Candidate, Turned(treeTurned, "held A", "failed B", "held C"))], TreeA);
            Assert.True(one.State == OriginState.Contradicted && one.Why.StartsWith("The example \"B\" doesn't hold on this tree."), one.Why);
            still.Add(one.Why);
            var all = AcceptanceRules.Judge(fix, [onBase, Reported(fix, BehaviourRole.Candidate, Turned(treeTurned, "held A", "held B", "held C"), 0)], TreeA);
            Assert.True(all.State == OriginState.Shown && all.Why.Contains("\"A\", \"B\" didn't on the commit the run started from"), all.Why);
            mended.Add(all.Why);
            var set = Named(AcceptanceKind.Feature, declared);
            var both = AcceptanceRules.Judge(set, [Reported(set, BehaviourRole.Candidate, Turned(treeTurned, "failed A", "failed B", "held C"))], TreeA);
            Assert.True(both.State == OriginState.Contradicted && both.Why.StartsWith("The examples \"A\", \"B\" don't hold on this tree."), both.Why);
            feature.Add(both.Why);
        }
        Assert.All(new[] { still, mended, feature }, said => Assert.Single(said.Distinct()));
    }

    /// <summary>
    /// What a writer is told when the checks' commands ended well and the examples don't hold: the verdict's
    /// sentence, and what each failing example expects, by its name. With two and three failing: each expectation
    /// once, in ordinal order of the names, in the same words whatever order the examples are declared or reported
    /// in; nothing of an example that isn't failing; nothing for one whose expectation is empty; and a very long
    /// expectation is cut, so that the message stays one that can be read.
    /// </summary>
    [Fact]
    public void A_writer_is_told_what_each_failing_example_expects_by_name_in_one_order_and_nothing_of_the_others()
    {
        var expects = new Dictionary<string, string> { ["A"] = "nine to ten and ten to eleven don't overlap", ["B"] = "", ["C"] = "a booking inside another overlaps it", ["D"] = "never said: D holds", ["E"] = new string('x', 5000) + " THE END" };
        string Told(string[] declared, string[] lines, string kind = AcceptanceKind.Feature, string[]? onBase = null)
        {
            var set = Set(kind) with { Examples = [.. declared.Select(n => new AcceptanceExample(n, expects[n]))] };
            var run = new EngineeringRun { RunId = "run1", BaseCommit = Base, Acceptance = [set] };
            var verdict = AcceptanceRules.Judge(set, [.. onBase == null ? Array.Empty<BehaviourEvidence>() : [Reported(set, BehaviourRole.Base, onBase)], Reported(set, BehaviourRole.Candidate, lines)], TreeA);
            var go = new EngineeringEvidence { EvidenceId = "e1", TreeId = TreeA, Outcome = CheckOutcome.Passed };
            EngineeringBehaviour.Fail(run, go, verdict);
            Assert.Equal((CheckOutcome.Failed, OriginState.Contradicted), (go.Outcome, verdict.State));
            Assert.Equal([go.Note], go.Reasons);
            return go.Note!;
        }
        const string Start = "The checks' own commands ended well, and the examples you gave for this run don't hold: ";

        // One, as it was.
        Assert.Equal(Start + "The example \"C\" doesn't hold on this tree. It expects: a booking inside another overlaps it.", Told(["A", "C", "D"], ["held A", "failed C", "held D"]));
        Assert.Equal(Start + "The example \"B\" doesn't hold on this tree.", Told(["A", "B", "D"], ["held A", "failed B", "held D"]));
        // Two, every way round.
        var two = new[] { Told(["A", "C", "D"], ["failed A", "failed C", "held D"]), Told(["C", "A", "D"], ["failed A", "failed C", "held D"]), Told(["D", "C", "A"], ["held D", "failed C", "failed A"]), Told(["A", "C", "D"], ["failed C", "held D", "failed A"]) };
        Assert.All(two, t => Assert.Equal(Start + "The examples \"A\", \"C\" don't hold on this tree. \"A\" expects: nine to ten and ten to eleven don't overlap. \"C\" expects: a booking inside another overlaps it.", t));
        // Three, one of them with nothing said of what it expects: it is named in the sentence, and nothing more is made up for it.
        var three = new[] { Told(["A", "B", "C", "D"], ["failed A", "failed B", "failed C", "held D"]), Told(["D", "C", "B", "A"], ["failed C", "held D", "failed A", "failed B"]), Told(["B", "D", "A", "C"], ["failed B", "failed C", "failed A", "held D"]) };
        Assert.All(three, t => Assert.Equal(Start + "The examples \"A\", \"B\", \"C\" don't hold on this tree. \"A\" expects: nine to ten and ten to eleven don't overlap. \"C\" expects: a booking inside another overlaps it.", t));
        Assert.All(two.Concat(three), t => Assert.DoesNotContain("never said", t));
        // A refactor: the one the starting commit failed too is not the change's, and nothing is said of what it expects.
        var kept = Told(["A", "C", "D"], ["failed A", "failed C", "held D"], AcceptanceKind.Refactor, ["held A", "failed C", "held D"]);
        Assert.Equal(Start + "The example \"A\" doesn't hold on this tree. It held on the commit the run started from. It expects: nine to ten and ten to eleven don't overlap.", kept);
        // A very long one is cut, alone and beside another.
        var longOne = Told(["A", "E"], ["held A", "failed E"]);
        Assert.Equal(Start + "The example \"E\" doesn't hold on this tree. It expects: " + new string('x', 400) + "… (cut: 5008 characters in all).", longOne);
        var longTwo = Told(["E", "A"], ["failed E", "failed A"]);
        Assert.Equal(Start + "The examples \"A\", \"E\" don't hold on this tree. \"A\" expects: nine to ten and ten to eleven don't overlap. \"E\" expects: " + new string('x', 400) + "… (cut: 5008 characters in all).", longTwo);
    }

    /// <summary>
    /// The same folder under a second spelling, as a person's link or a device prefix gives one: on Windows with the
    /// device prefix a program can name a folder by, elsewhere through a link made to it (and <paramref name="made"/>
    /// is that link, to be removed).
    /// </summary>
    private static string Respelled(string folder, out string? made)
    {
        made = null;
        if (OperatingSystem.IsWindows()) return @"\\.\" + folder;
        made = Path.Combine(Path.GetDirectoryName(folder)!, "llamatree-second-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateSymbolicLink(made, folder);
        return made;
    }

    /// <summary>
    /// The folder a go's report is written in must not lie inside the files judged, nor inside the kept files. That
    /// is held of the folders as they really are, not as they happen to be spelled: a copy, a temporary folder or a
    /// kept-files folder reached under a second spelling is still seen to contain the report folder, and the
    /// evaluator isn't started. A folder that only looks alike (beside it, its name beginning the same) is not refused.
    /// </summary>
    [Fact]
    public async Task A_report_folder_inside_the_copy_or_the_kept_files_is_refused_under_a_second_spelling_of_either_and_one_beside_them_is_not()
    {
        using var f = new Fixture();
        f.Repo.Commit(("booking.proj", Booking("&lt;")));
        var (commit, tree) = (f.Head(), f.Tree());
        var set = f.Sets.Keep(Fixture.Run, AcceptanceKind.Feature, commit, Command, Two, [("acceptance.proj", Reports(["adjacent", "contained"]))], [], [f.Repo.Root]);
        var home = f.Sets.FolderOf(Fixture.Run, set.Version);
        var links = new List<string?>();
        string Second(string folder) { var second = Respelled(folder, out var made); links.Add(made); return second; }
        Task<BehaviourEvidence> Go(string temp, string checkout) => new EvaluatorRunner(f.Store, f.Sets, temp: temp).RunAsync(Fixture.Run, set, checkout, commit, tree, BehaviourRole.Candidate);
        const string Refused = "would lie inside the files being judged or the kept files";
        var (inCopy, inKept, beside) = (Path.Combine(f.Repo.Root, "tmp"), Path.Combine(home, "tmp"), f.Repo.Root + "-beside");
        try
        {
            // The control first: spelled the one way, each is refused; and a folder beside the copy isn't, and the evaluator is run.
            foreach (var plain in new[] { await Go(inCopy, f.Repo.Root), await Go(inKept, f.Repo.Root) })
                Assert.True(plain.Outcome == BehaviourOutcome.Broken && plain.Message!.Contains(Refused), plain.Message);
            Directory.CreateDirectory(beside);
            var apart = await Go(beside, f.Repo.Root);
            Assert.True(apart.Outcome == BehaviourOutcome.Passed, apart.Message + f.Store.ReadArtifact(Fixture.Run, apart.LogRef ?? "none"));

            // The copy named under its second spelling, the report folder under its first; and the other way about.
            var copySpelled = await Go(inCopy, Second(f.Repo.Root));
            Assert.True(copySpelled.Outcome == BehaviourOutcome.Broken && copySpelled.Message!.Contains(Refused), $"the copy under a second spelling: {copySpelled.Outcome}: {copySpelled.Message}");
            var tempSpelled = await Go(Path.Combine(Second(f.Repo.Root), "tmp"), f.Repo.Root);
            Assert.True(tempSpelled.Outcome == BehaviourOutcome.Broken && tempSpelled.Message!.Contains(Refused), $"the temporary folder under a second spelling: {tempSpelled.Outcome}: {tempSpelled.Message}");
            // The kept files' folder, reached under a second spelling by the temporary folder.
            var keptSpelled = await Go(Path.Combine(Second(home), "tmp"), f.Repo.Root);
            Assert.True(keptSpelled.Outcome == BehaviourOutcome.Broken && keptSpelled.Message!.Contains(Refused), $"the kept files under a second spelling: {keptSpelled.Outcome}: {keptSpelled.Message}");
            Assert.All(new[] { copySpelled, tempSpelled, keptSpelled }, e => Assert.Equal((null, null, false), (e.LogRef, e.ExitCode, EngineeringBehaviour.NotRun(e))));
            // Nothing is left of a report folder in either.
            Assert.All(new[] { inCopy, inKept }, d => Assert.Empty(Directory.GetFileSystemEntries(d)));
            // A look-alike under the second spelling is still not refused: it is beside the copy, not in it.
            var alike = await Go(Second(beside), f.Repo.Root);
            Assert.DoesNotContain(Refused, alike.Message ?? "");
            Assert.NotNull(alike.ExitCode);
        }
        finally
        {
            foreach (var link in links.OfType<string>()) try { Directory.Delete(link); } catch (IOException) { }
            foreach (var d in new[] { inCopy, inKept, beside }) try { if (Directory.Exists(d)) Directory.Delete(d, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// What stands where the report is to be may never give its contents (a pipe nobody writes to), or never end.
    /// Neither is waited on for ever, and neither is a pass: an evaluator that ended with 0 on work that gets every
    /// example right, whose report can't be read in the time allowed or is more than a report may hold, has shown nothing.
    /// </summary>
    [Fact]
    public async Task A_report_whose_contents_never_come_or_never_end_is_not_waited_on_for_ever_and_is_never_a_pass()
    {
        using var f = new Fixture();
        f.Repo.Commit(("booking.proj", Booking("&lt;")));
        var (commit, tree) = (f.Head(), f.Tree());
        var set = f.Sets.Keep(Fixture.Run, AcceptanceKind.Feature, commit, Command, Two, [("acceptance.proj", Reports(["adjacent", "contained"]))], [], [f.Repo.Root]);
        // The control: read as it is, both are reported as held, and that is a pass.
        var read = await f.Runner.RunAsync(Fixture.Run, set, f.Repo.Root, commit, tree, BehaviourRole.Candidate);
        Assert.True(read.Outcome == BehaviourOutcome.Passed, f.Store.ReadArtifact(Fixture.Run, read.LogRef ?? "none"));

        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? worker = null;
        try
        {
            // Its contents never come: the reader is still waiting when the time allowed is over (it is let go only when the test ends).
            var asked = 0;
            f.Runner.Reading = (s, file) => ExampleReports.Read(s, file, _ =>
            {
                Interlocked.Increment(ref asked);
                reading.SetResult();
                release.Task.GetAwaiter().GetResult();
                return [];
            }, TimeSpan.FromMilliseconds(100), beforeWait: task =>
            {
                // Time an actual blocked read. A queued task need not start in the first 100 ms.
                worker = task;
                reading.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            });
            var stuck = await f.Runner.RunAsync(Fixture.Run, set, f.Repo.Root, commit, tree, BehaviourRole.Candidate);
            Assert.NotNull(worker);
            Assert.False(worker.IsCompleted);
            Assert.Equal((BehaviourOutcome.Insufficient, 0, 1), (stuck.Outcome, stuck.ExitCode, asked));
            Assert.Equal("it couldn't be read in 0.1 seconds: what is there isn't a file with its contents in it", stuck.Report!.Problem);
            var shown = AcceptanceRules.Judge(set, [stuck], tree);
            Assert.Equal((OriginState.NotShown, false), (shown.State, AcceptanceRules.AllowsVerified(shown.State)));
            Assert.StartsWith("The evaluator's report of the examples isn't counted: it couldn't be read in 0.1 seconds", shown.Tally!.Text);
            Assert.False(EngineeringBehaviour.NotRun(stuck));   // nor is it applied again and again for that
            // The time allowed, where none is given, is the ten seconds the format says.
            Assert.Equal(10, ExampleReports.ReadSeconds);

            // It never ends: no more is taken than one byte past what a report may hold, and that is too large, whatever it begins with.
            var endless = System.Text.Encoding.UTF8.GetBytes($"{ExampleReports.Header} {ExampleReports.Format}\nheld adjacent\nheld contained\n".PadRight(ExampleReports.MaxBytes + 1, '\n'));
            f.Runner.Reading = (s, file) => ExampleReports.Read(s, file, _ => endless);
            var large = await f.Runner.RunAsync(Fixture.Run, set, f.Repo.Root, commit, tree, BehaviourRole.Candidate);
            Assert.Equal((BehaviourOutcome.Insufficient, "it is larger than 64 KiB"), (large.Outcome, large.Report!.Problem));
            // And a reader that fails is a report that couldn't be read, not an error of the go.
            f.Runner.Reading = (s, file) => ExampleReports.Read(s, file, _ => throw new IOException("The pipe has been ended."));
            var broken = await f.Runner.RunAsync(Fixture.Run, set, f.Repo.Root, commit, tree, BehaviourRole.Candidate);
            Assert.Equal((BehaviourOutcome.Insufficient, "it couldn't be read: The pipe has been ended."), (broken.Outcome, broken.Report!.Problem));
        }
        finally
        {
            release.TrySetResult();
            if (worker != null) await worker.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>
    /// The demonstration's evaluator as it is on Linux and macOS, a shell script, run here wherever there is an sh:
    /// it reports each of the four examples by name in the file it is given, the failing ones as failing, as the
    /// command script does on Windows.
    /// </summary>
    [NeedsToolFact("sh")]
    public async Task The_demonstrations_shell_evaluator_reports_each_example_by_name()
    {
        var (sh, first) = Tools.Find("sh")!.Value;
        using var f = new Fixture();
        var demo = EngineeringDemo.Examples(windows: false);
        Assert.Equal(("sh", "accept.sh"), (demo.Command.Executable, demo.Command.Arguments[0]));
        var command = demo.Command with { Executable = sh, Arguments = [.. first, .. demo.Command.Arguments] };
        const string Rule = "# The rule.\nRULE = \"{0}\"\n";
        f.Repo.Commit(("booking.py", string.Format(Rule, "LEQ")));   // touching counts as overlapping: the two "adjacent" examples fail
        var (wrong, wrongTree) = (f.Head(), f.Tree());
        f.Repo.Commit(("booking.py", string.Format(Rule, "LSS")));
        var (right, rightTree) = (f.Head(), f.Tree());
        var set = f.Sets.Keep(Fixture.Run, demo.Kind, wrong, command, demo.Examples, demo.Evaluator!, [], [f.Repo.Root]);

        f.Repo.Git("checkout", "-q", wrong);
        var onBase = await f.Runner.RunAsync(Fixture.Run, set, f.Repo.Root, wrong, wrongTree, BehaviourRole.Base);
        Assert.True(onBase.Outcome == BehaviourOutcome.FailedExpectation, onBase.Message + f.Store.ReadArtifact(Fixture.Run, onBase.LogRef ?? "none"));
        Assert.Equal("4 of 4 reported: 2 held, 2 failed (\"adjacent\", \"reverse-adjacent\").", ExampleTally.Of(onBase).Text);
        f.Repo.Git("checkout", "-q", right);
        var onResult = await f.Runner.RunAsync(Fixture.Run, set, f.Repo.Root, right, rightTree, BehaviourRole.Candidate);
        Assert.True(onResult.Outcome == BehaviourOutcome.Passed, onResult.Message + f.Store.ReadArtifact(Fixture.Run, onResult.LogRef ?? "none"));
        Assert.Equal("4 of 4 reported: 4 held, 0 failed.", ExampleTally.Of(onResult).Text);
        var shown = AcceptanceRules.Judge(set, [onBase, onResult], rightTree);
        Assert.Equal((OriginState.Shown, "All 4 kept examples hold on this tree, and \"adjacent\", \"reverse-adjacent\" didn't on the commit the run started from: the behaviour asked for is there now and wasn't before."), (shown.State, shown.Why));
    }

    /// <summary>The kept files are no better placed for the folder the work is done in being named under a second spelling: inside it is inside it.</summary>
    [Fact]
    public void Kept_files_inside_a_folder_the_work_is_done_in_are_misplaced_under_a_second_spelling_of_either()
    {
        using var temp = new TempFolder();
        var (repo, apart) = (Path.Combine(temp.Path, "repo"), Path.Combine(temp.Path, "repo-data", "acceptance"));
        var inside = Path.Combine(repo, ".llamatree", "acceptance");
        foreach (var d in new[] { inside, apart }) Directory.CreateDirectory(d);
        var second = Respelled(repo, out var made);
        try
        {
            Assert.NotNull(AcceptanceStore.Misplaced(inside, [repo]));   // the control
            Assert.Null(AcceptanceStore.Misplaced(apart, [repo]));
            Assert.NotNull(AcceptanceStore.Misplaced(inside, [second]));
            Assert.NotNull(AcceptanceStore.Misplaced(Path.Combine(second, ".llamatree", "acceptance"), [repo]));
            Assert.NotNull(AcceptanceStore.Misplaced(Path.Combine(second, ".llamatree"), [inside]));   // and a folder the work is done in inside the kept files
            Assert.Null(AcceptanceStore.Misplaced(apart, [second]));
        }
        finally { if (made != null) Directory.Delete(made); }
    }

    /// <summary>A rule under which bookings that only touch overlap and a booking inside another doesn't: both of the two examples fail on it.</summary>
    private const string BothWrong = """
        <Project>
          <Target Name="Overlap" Returns="$(Overlaps)">
            <PropertyGroup>
              <Overlaps>false</Overlaps>
              <Overlaps Condition="$(B) == $(C)">true</Overlaps>
            </PropertyGroup>
          </Target>
        </Project>

        """;

    /// <summary>
    /// The same two situations through a real evaluator, which reports its failures in the order it is told to and
    /// ends with 0. "adjacent" is "A" and "contained" is "B". Whichever is reported first and whichever is declared
    /// first: a failure the change brought contradicts the result and is named, and one the starting commit had is
    /// not the change's.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_real_evaluators_failures_are_the_changes_or_not_by_name_whatever_order_it_reports_them_in(bool turned, bool declaredTurned)
    {
        using var f = new Fixture();
        string[] order = turned ? ["contained", "adjacent"] : ["adjacent", "contained"];
        AcceptanceExample[] examples = declaredTurned ? [Two[1], Two[0]] : Two;
        var version = 0;
        async Task<BehaviourVerdict> Judged((string, string) onBase, (string, string) onTree)
        {
            f.Repo.Commit(onBase, ("n.txt", $"{version}\n"));
            var (start, startTree) = (f.Head(), f.Tree());
            f.Repo.Commit(onTree, ("n.txt", $"{version} changed\n"));
            var (result, resultTree) = (f.Head(), f.Tree());
            var set = f.Sets.Keep(Fixture.Run, AcceptanceKind.Refactor, start, Command, examples, [("acceptance.proj", Reports(order, ends: false))], [], [f.Repo.Root], version++ == 0 ? null : "The other situation.");
            var evidence = new List<BehaviourEvidence>();
            foreach (var (commit, tree, role) in new[] { (start, startTree, BehaviourRole.Base), (result, resultTree, BehaviourRole.Candidate) })
            {
                f.Repo.Git("checkout", "-q", commit);
                var ran = await f.Runner.RunAsync(Fixture.Run, set, f.Repo.Root, commit, tree, role);
                Assert.True(ran is { Outcome: BehaviourOutcome.FailedExpectation, ExitCode: 0, Report.Reported: 2 }, f.Store.ReadArtifact(Fixture.Run, ran.LogRef ?? "none"));
                evidence.Add(ran);
            }
            f.Repo.Git("checkout", "-q", "-");
            return AcceptanceRules.Judge(set, evidence, resultTree);
        }

        // The starting commit fails "adjacent"; the result fails "adjacent" and "contained".
        var brought = await Judged(("booking.proj", Booking("&lt;=")), ("booking.proj", BothWrong));
        Assert.True(brought.State == OriginState.Contradicted && brought.Why.Contains("The example \"contained\" doesn't hold on this tree") && !brought.Why.Contains("\"adjacent\" doesn't hold on this tree"), $"a failure the change brought: {brought.State}: {brought.Why}");
        Assert.Equal(["adjacent", "contained"], brought.Tally!.Failed.Order(StringComparer.Ordinal));
        // The starting commit fails both; the result fails only "contained".
        var had = await Judged(("booking.proj", BothWrong), ("booking.proj", Booking(null)));
        Assert.True(had.State == OriginState.NotShown && !had.Why.Contains("on this tree"), $"a failure the starting commit had: {had.State}: {had.Why}");
        Assert.Contains("\"adjacent\", \"contained\" don't hold on the commit the run started from", had.Why);
    }

    // ---------------------------------------------------------------- what counts as showing the behaviour

    private static AcceptanceSet Set(string kind, string evaluator = "e1", string examples = "x1", int version = 1) =>
        new(version, kind, Base, new EvaluatorCommand("python", ["{evaluator}/acceptance.py", "{checkout}"]), Examples, [], evaluator.PadRight(64, '0'), examples.PadRight(64, '0'), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    private static BehaviourEvidence On(AcceptanceSet set, string role, string outcome, string? example = null, string? tree = null, string? message = null) =>
        new(set.Version, set.Identity, role == BehaviourRole.Base ? Base : "2222222222222222222222222222222222222222", tree ?? (role == BehaviourRole.Base ? "0000" : TreeA), role, outcome, outcome is BehaviourOutcome.Passed or BehaviourOutcome.EndedWell ? 0 : 1, example, message ?? example, "log", set.At,
            // A pass is every example reported as holding: nothing else is one.
            outcome == BehaviourOutcome.Passed ? ExampleReport.AllHeld(set) : null);

    [Fact]
    public void A_bug_fix_must_show_the_expected_behaviour_failing_on_the_starting_commit()
    {
        var set = Set(AcceptanceKind.BugFix);
        var passes = On(set, BehaviourRole.Candidate, BehaviourOutcome.Passed);

        // Shown: an example fails on the start, and all hold on the candidate.
        Assert.Equal(OriginState.Shown, AcceptanceRules.Judge(set, [On(set, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent"), passes], TreeA).State);

        // A build error or a missing dependency on the start is not that.
        var broken = AcceptanceRules.Judge(set, [On(set, BehaviourRole.Base, BehaviourOutcome.Broken, message: "ModuleNotFoundError: No module named 'booking'"), passes], TreeA);
        Assert.Equal(OriginState.NotShown, broken.State);
        Assert.Contains("ModuleNotFoundError", broken.Why);
        Assert.Contains("the expected behaviour has to be seen to fail there", broken.Why);

        // Examples that already hold on the start show no bug, so no fix.
        var already = AcceptanceRules.Judge(set, [On(set, BehaviourRole.Base, BehaviourOutcome.Passed), passes], TreeA);
        Assert.Equal(OriginState.NotShown, already.State);
        Assert.Contains("already hold on the commit the run started from", already.Why);

        // Nothing tried yet: both are to be run; the start tried and the candidate not: the candidate.
        Assert.Equal([BehaviourRole.Base, BehaviourRole.Candidate], AcceptanceRules.Judge(set, [], TreeA).Needed);
        Assert.Equal([BehaviourRole.Base], AcceptanceRules.Judge(set, [passes], TreeA).Needed);
        Assert.Equal([BehaviourRole.Candidate], AcceptanceRules.Judge(set, [On(set, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent")], TreeA).Needed);

        // The candidate failing an example, or not getting as far as one.
        var start = On(set, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent");
        Assert.Equal(OriginState.Contradicted, AcceptanceRules.Judge(set, [start, On(set, BehaviourRole.Candidate, BehaviourOutcome.FailedExpectation, "contained")], TreeA).State);
        Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(set, [start, On(set, BehaviourRole.Candidate, BehaviourOutcome.Broken)], TreeA).State);
    }

    [Fact]
    public void An_example_that_doesnt_hold_on_the_result_is_a_known_failure_whatever_the_starting_commit_shows()
    {
        var bug = Set(AcceptanceKind.BugFix);
        var fails = On(bug, BehaviourRole.Candidate, BehaviourOutcome.FailedExpectation, "adjacent");

        // The examples held on the starting commit, which for a bug fix shows no bug. The result fails one of them:
        // that is a failure of the result's, with its reason, and not "nothing shown".
        var broke = AcceptanceRules.Judge(bug, [On(bug, BehaviourRole.Base, BehaviourOutcome.Passed), fails], TreeA);
        Assert.Equal(OriginState.Contradicted, broke.State);
        Assert.Contains("The example \"adjacent\" doesn't hold on this tree. It held on the commit the run started from.", broke.Why);
        Assert.Empty(broke.Needed);
        // The evaluator got nowhere on the starting commit, and the result fails an example.
        var unbuilt = AcceptanceRules.Judge(bug, [On(bug, BehaviourRole.Base, BehaviourOutcome.Broken, message: "ModuleNotFoundError"), fails], TreeA);
        Assert.Equal(OriginState.Contradicted, unbuilt.State);
        Assert.Contains("On the commit the run started from the evaluator didn't get as far as an example.", unbuilt.Why);
        // Not applied to the starting commit yet: the failure is known already, and the starting commit is still to be tried.
        var untried = AcceptanceRules.Judge(bug, [fails], TreeA);
        Assert.Equal((OriginState.Contradicted, BehaviourRole.Base), (untried.State, Assert.Single(untried.Needed)));
        // The same of what would land.
        var landing = AcceptanceRules.Judge(bug, [On(bug, BehaviourRole.Base, BehaviourOutcome.Passed), On(bug, BehaviourRole.Landing, BehaviourOutcome.FailedExpectation, "contained", "cccc")], "cccc", BehaviourRole.Landing);
        Assert.Equal(OriginState.Contradicted, landing.State);

        // A refactor whose starting commit the evaluator can't run, or fails another example than the result does: the result's failure is one.
        var refactor = Set(AcceptanceKind.Refactor);
        var breaks = On(refactor, BehaviourRole.Candidate, BehaviourOutcome.FailedExpectation, "contained");
        Assert.Equal(OriginState.Contradicted, AcceptanceRules.Judge(refactor, [On(refactor, BehaviourRole.Base, BehaviourOutcome.Broken), breaks], TreeA).State);
        Assert.Equal(OriginState.Contradicted, AcceptanceRules.Judge(refactor, [On(refactor, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent"), breaks], TreeA).State);
        // Failing exactly as the starting commit does is no failure of the result's: the example describes no behaviour to keep, as before.
        var same = AcceptanceRules.Judge(refactor, [On(refactor, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "contained"), breaks], TreeA);
        Assert.Equal(OriginState.NotShown, same.State);
        Assert.Contains("doesn't describe behaviour to keep", same.Why);

        // The controls. A result that passes on an unsuitable starting commit is still only "not shown", never contradicted and never shown;
        var passes = On(bug, BehaviourRole.Candidate, BehaviourOutcome.Passed);
        Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(bug, [On(bug, BehaviourRole.Base, BehaviourOutcome.Passed), passes], TreeA).State);
        Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(bug, [On(bug, BehaviourRole.Base, BehaviourOutcome.Broken), passes], TreeA).State);
        // one the evaluator can't run isn't said to fail an example;
        Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(bug, [On(bug, BehaviourRole.Base, BehaviourOutcome.Passed), On(bug, BehaviourRole.Candidate, BehaviourOutcome.Broken)], TreeA).State);
        // and a failure under other examples or another evaluator than the current ones says nothing of these.
        var next = Set(AcceptanceKind.BugFix, examples: "x2", version: 2);
        Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(next, [On(bug, BehaviourRole.Base, BehaviourOutcome.Passed), fails], TreeA).State);
    }

    [Fact]
    public void A_refactor_must_keep_the_behaviour_on_both_sides_and_a_feature_is_judged_by_its_own_examples()
    {
        var refactor = Set(AcceptanceKind.Refactor);
        var held = AcceptanceRules.Judge(refactor, [On(refactor, BehaviourRole.Base, BehaviourOutcome.Passed), On(refactor, BehaviourRole.Candidate, BehaviourOutcome.Passed)], TreeA);
        Assert.Equal(OriginState.Shown, held.State);
        Assert.Contains("on this tree and on the commit the run started from", held.Why);
        // An example that doesn't hold before the work isn't behaviour to keep; one that stops holding after it is a regression.
        Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(refactor, [On(refactor, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent"), On(refactor, BehaviourRole.Candidate, BehaviourOutcome.Passed)], TreeA).State);
        Assert.Equal(OriginState.Contradicted, AcceptanceRules.Judge(refactor, [On(refactor, BehaviourRole.Base, BehaviourOutcome.Passed), On(refactor, BehaviourRole.Candidate, BehaviourOutcome.FailedExpectation, "contained")], TreeA).State);
        Assert.Equal(OriginState.NotShown, AcceptanceRules.Judge(refactor, [On(refactor, BehaviourRole.Base, BehaviourOutcome.Broken), On(refactor, BehaviourRole.Candidate, BehaviourOutcome.Passed)], TreeA).State);

        // A feature: what the start does decides nothing (it can't even be built against, often), and is said.
        var feature = Set(AcceptanceKind.Feature);
        var passes = On(feature, BehaviourRole.Candidate, BehaviourOutcome.Passed);
        Assert.Equal(OriginState.Shown, AcceptanceRules.Judge(feature, [passes], TreeA).State);
        Assert.Equal(OriginState.Shown, AcceptanceRules.Judge(feature, [On(feature, BehaviourRole.Base, BehaviourOutcome.Broken), passes], TreeA).State);
        Assert.Contains("don't tell the feature from what was there", AcceptanceRules.Judge(feature, [On(feature, BehaviourRole.Base, BehaviourOutcome.Passed), passes], TreeA).Why);
        Assert.Equal(OriginState.Contradicted, AcceptanceRules.Judge(feature, [On(feature, BehaviourRole.Candidate, BehaviourOutcome.FailedExpectation, "separated")], TreeA).State);
        Assert.Equal([BehaviourRole.Candidate], AcceptanceRules.Judge(feature, [], TreeA).Needed);
    }

    [Fact]
    public void The_same_examples_are_applied_again_to_a_repaired_result_and_to_what_would_land()
    {
        var set = Set(AcceptanceKind.BugFix);
        var start = On(set, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent");
        var candidate = On(set, BehaviourRole.Candidate, BehaviourOutcome.Passed);

        // The candidate's pass says nothing of another tree: the repaired result and the landing are each to be tried, under the same set.
        var repaired = AcceptanceRules.Judge(set, [start, candidate], TreeB, BehaviourRole.Repaired);
        Assert.Equal((OriginState.NotShown, BehaviourRole.Repaired), (repaired.State, repaired.Needed.Single()));
        Assert.Equal(BehaviourRole.Landing, AcceptanceRules.Judge(set, [start, candidate], "cccc", BehaviourRole.Landing).Needed.Single());
        Assert.Equal(OriginState.Shown, AcceptanceRules.Judge(set, [start, candidate, On(set, BehaviourRole.Repaired, BehaviourOutcome.Passed, tree: TreeB)], TreeB, BehaviourRole.Repaired).State);
        Assert.Equal(OriginState.Contradicted, AcceptanceRules.Judge(set, [start, candidate, On(set, BehaviourRole.Landing, BehaviourOutcome.FailedExpectation, "contained", "cccc")], "cccc", BehaviourRole.Landing).State);
        // And the candidate's own result stands where it was.
        Assert.Equal(OriginState.Shown, AcceptanceRules.Judge(set, [start, candidate, On(set, BehaviourRole.Landing, BehaviourOutcome.FailedExpectation, "contained", "cccc")], TreeA).State);
    }

    // ---------------------------------------------------------------- a changed evaluator, changed examples

    [Fact]
    public void A_changed_evaluator_or_changed_examples_invalidate_earlier_evidence_and_an_unchanged_one_keeps_it()
    {
        var v1 = Set(AcceptanceKind.BugFix);
        BehaviourEvidence[] earlier = [On(v1, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent"), On(v1, BehaviourRole.Candidate, BehaviourOutcome.Passed)];

        // Unchanged: the evidence stands.
        var kept = AcceptanceRules.Judge(v1, earlier, TreeA);
        Assert.Equal(OriginState.Shown, kept.State);
        Assert.Empty(kept.Invalidated);

        // The evaluator changed: nothing made with the old one counts, and both sides are to be compared again.
        foreach (var next in new[] { Set(AcceptanceKind.BugFix, evaluator: "e2", version: 2), Set(AcceptanceKind.BugFix, examples: "x2", version: 2) })
        {
            var changed = AcceptanceRules.Judge(next, earlier, TreeA);
            Assert.Equal(OriginState.NotShown, changed.State);
            Assert.Equal(earlier, changed.Invalidated);
            Assert.Equal([BehaviourRole.Base, BehaviourRole.Candidate], changed.Needed);
            Assert.Contains("made with other examples or another evaluator and aren't counted", changed.Why);

            // Run again under the new set, it is shown again; the earlier results are still given back, kept and not counted.
            var again = AcceptanceRules.Judge(next, [.. earlier, On(next, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent"), On(next, BehaviourRole.Candidate, BehaviourOutcome.Passed)], TreeA);
            Assert.Equal((OriginState.Shown, 2), (again.State, again.Invalidated.Count));
        }

        // The same evaluator and examples kept again under a new number are a new version all the same: the person gave
        // it as a change of what is asked, and the plan has the comparison repeated for one ("retain the earlier version
        // and repeat the comparison"). What was shown under version 1 isn't said of version 2 until it has been applied
        // itself. (This read "what was shown stays shown" before the third review: a verdict reused before the rerun.)
        var renumbered = Set(AcceptanceKind.BugFix, version: 2);
        Assert.Equal(v1.Identity, renumbered.Identity);
        var reused = AcceptanceRules.Judge(renumbered, earlier, TreeA);
        Assert.Equal((OriginState.NotShown, 2), (reused.State, reused.Invalidated.Count));
        Assert.Equal([BehaviourRole.Base, BehaviourRole.Candidate], reused.Needed);
        Assert.Contains("made under another version of the examples and aren't counted", reused.Why);
        Assert.Equal(OriginState.Shown, AcceptanceRules.Judge(renumbered, [.. earlier, On(renumbered, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent"), On(renumbered, BehaviourRole.Candidate, BehaviourOutcome.Passed)], TreeA).State);
    }

    [Fact]
    public void Each_change_to_the_examples_is_a_new_version_bound_to_its_contents_and_earlier_versions_stay()
    {
        using var f = new Fixture();
        var v1 = f.Keep(AcceptanceKind.BugFix, Base);
        Assert.Equal((1, AcceptanceKind.BugFix, Base, 4), (v1.Version, v1.Kind, v1.BaseCommit, v1.Examples.Count));
        var file = Assert.Single(v1.Files);
        Assert.Equal(("acceptance.proj", true, OriginPaths.HashOf(new System.Text.UTF8Encoding(false).GetBytes(Evaluator))), (file.Name, file.Evaluator, file.Hash));

        // A requirement that changes is a new version, with why; the first is still there, as it was.
        var v2 = f.Keep(AcceptanceKind.BugFix, Base, Evaluator.Replace("A=9;B=12;C=10;D=11", "A=9;B=13;C=10;D=11"), "The person asked for a longer booking in the third example.");
        Assert.Equal((2, "The person asked for a longer booking in the third example."), (v2.Version, v2.Why));
        Assert.NotEqual(v1.EvaluatorHash, v2.EvaluatorHash);
        Assert.Equal(v1.ExamplesHash, v2.ExamplesHash);
        Assert.NotEqual(v1.Identity, v2.Identity);
        Assert.Equal([1, 2], f.Sets.Versions(Fixture.Run).Select(s => s.Version));
        Assert.Equal(2, f.Sets.Latest(Fixture.Run)!.Version);
        var back = f.Sets.Read(Fixture.Run, 1)!;
        Assert.Equal((v1.Identity, v1.EvaluatorHash, v1.ExamplesHash, v1.Command.Executable), (back.Identity, back.EvaluatorHash, back.ExamplesHash, back.Command.Executable));
        Assert.Equal(v1.Command.Arguments, back.Command.Arguments);
        Assert.Equal(v1.Examples, back.Examples);
        Assert.Equal(Evaluator, File.ReadAllText(Path.Combine(f.Sets.FolderOf(Fixture.Run, 1), "acceptance.proj")));
        Assert.Null(f.Sets.Changed(Fixture.Run, v1));

        // What is expected is part of the identity too: other examples, or another kind of work, are another measure.
        var (evaluator, examples) = AcceptanceStore.Hashes(v1.Kind, v1.Command, v1.Examples, v1.Files);
        Assert.Equal((v1.EvaluatorHash, v1.ExamplesHash), (evaluator, examples));
        Assert.NotEqual(examples, AcceptanceStore.Hashes(v1.Kind, v1.Command, [.. v1.Examples.Take(3)], v1.Files).Examples);
        Assert.NotEqual(examples, AcceptanceStore.Hashes(AcceptanceKind.Refactor, v1.Command, v1.Examples, v1.Files).Examples);
        Assert.NotEqual(evaluator, AcceptanceStore.Hashes(v1.Kind, v1.Command with { Arguments = ["msbuild", "other.proj"] }, v1.Examples, v1.Files).Evaluator);
    }

    [Fact]
    public async Task A_kept_evaluator_that_was_changed_on_disk_isnt_run_and_one_left_alone_is()
    {
        using var f = new Fixture();
        using var checkout = new TempFolder();
        File.WriteAllText(checkout.File("booking.proj"), Booking("&lt;"));
        var set = f.Keep(AcceptanceKind.BugFix, Base);

        // Left alone: it runs, and passes on the fixed rule.
        var ran = await f.Runner.RunAsync(Fixture.Run, set, checkout.Path, Base, TreeA, BehaviourRole.Candidate);
        Assert.True(ran.Outcome == BehaviourOutcome.Passed, ran.Message);

        // Rewritten where it is kept, to pass whatever the code does: not run, and no pass comes of it.
        var kept = Path.Combine(f.Sets.FolderOf(Fixture.Run, 1), "acceptance.proj");
        File.WriteAllText(kept, "<Project><Target Name=\"Accept\" /></Project>");
        Assert.Contains("acceptance.proj, kept with version 1 of the examples, has been changed", f.Sets.Changed(Fixture.Run, set));
        File.WriteAllText(checkout.File("booking.proj"), Booking("&lt;="));
        var refused = await f.Runner.RunAsync(Fixture.Run, set, checkout.Path, Base, TreeB, BehaviourRole.Candidate);
        Assert.Equal((BehaviourOutcome.Broken, null, null), (refused.Outcome, refused.ExitCode, refused.LogRef));
        Assert.Contains("It wasn't run", refused.Message);

        // A file added beside it, or one taken away, is a change too.
        File.WriteAllText(kept, Evaluator);
        Assert.Null(f.Sets.Changed(Fixture.Run, set));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(kept)!, "Directory.Build.props"), "<Project />");
        Assert.Contains("was added beside version 1", f.Sets.Changed(Fixture.Run, set));
        File.Delete(Path.Combine(Path.GetDirectoryName(kept)!, "Directory.Build.props"));
        File.Delete(kept);
        Assert.Contains("no longer there", f.Sets.Changed(Fixture.Run, set));
    }

    /// <summary>
    /// The copy of the commit's files can't be made at all (here: where copies are made is a file, not a folder).
    /// Git gave the commit's tree, and nothing was applied to it: what comes of the go has no tree, as when Git
    /// couldn't give one, so it is one to be tried again and never one that says something of that tree.
    /// </summary>
    [Fact]
    public async Task A_go_whose_copy_of_the_commits_files_couldnt_be_made_says_nothing_of_the_commits_tree()
    {
        using var f = new Fixture();
        f.Repo.Commit(("booking.proj", Booking("&lt;")));
        var set = f.Keep(AcceptanceKind.Feature, f.Head());
        var run = new EngineeringRun { RunId = Fixture.Run, RepoIdentity = f.Repo.Root, BaseCommit = f.Head() };
        using var temp = new TempFolder();

        // The control: with a folder to make the copy in, the examples are applied to the commit's tree, and the copy is gone again.
        var applied = await new BehaviourRunner(f.Store, temp.Path).ApplyAsync(run, set, f.Head(), BehaviourRole.Candidate);
        Assert.True((applied.Outcome, applied.Tree) == (BehaviourOutcome.Passed, f.Tree()), applied.Message);
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));

        File.WriteAllText(temp.File("taken"), "");
        var not = await new BehaviourRunner(f.Store, temp.File("taken")).ApplyAsync(run, set, f.Head(), BehaviourRole.Candidate);
        Assert.True((not.Outcome, not.Tree, not.LogRef) == (BehaviourOutcome.Broken, "", null), $"{not.Outcome} on \"{not.Tree}\": {not.Message}");
        Assert.StartsWith("The examples couldn't be applied: ", not.Message);
        Assert.True(EngineeringBehaviour.Unread(not));
    }

    /// <summary>
    /// What is offered rests on each commit the examples are owed to, asked of that commit: the result or what would
    /// land, and for anything but a new feature the commit the run started from. A commit the examples were never
    /// tried on is shown by what they showed of its files under another commit; one they couldn't be applied to is
    /// not, though the files are the same, as when the copy for a check against the branch couldn't be made after
    /// that check's own commands passed.
    /// </summary>
    [Fact]
    public void A_go_that_never_got_to_a_commits_files_is_owed_to_that_commit_whatever_the_same_files_showed_under_another()
    {
        const string Candidate = "2222222222222222222222222222222222222222", Landed = "3333333333333333333333333333333333333333";
        BehaviourEvidence Not(AcceptanceSet set, string commit, string role) => new(set.Version, set.Identity, commit, "", role, BehaviourOutcome.Broken, null, null, "That commit couldn't be read.", null, set.At);
        (EngineeringRun Run, EngineeringLanding Landing) Run(AcceptanceSet set, params BehaviourEvidence[] applied)
        {
            var landing = new EngineeringLanding { Id = "l1", Outcome = LandingOutcome.Passed, State = EngineeringLanding.Done, Result = Candidate, Commit = Landed, Tree = TreeA };
            return (new EngineeringRun
            {
                RunId = "run1", BaseCommit = Base, Acceptance = [set], Behaviour = [.. applied], Landings = [landing],
                Tasks = [new EngineeringTask { Id = "work", Status = WorkStatus.Accepted, OutputCommit = Candidate }, new EngineeringTask { Id = "checks", Kind = TaskKind.Verification, Status = WorkStatus.Accepted, DependsOn = ["work"] }],
            }, landing);
        }
        var fix = Set(AcceptanceKind.BugFix);
        var (onBase, onResult) = (On(fix, BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent"), On(fix, BehaviourRole.Candidate, BehaviourOutcome.Passed));

        // Never tried on what would land, which has the result's files: what they showed of those files stands for it.
        var (untried, landing) = Run(fix, onBase, onResult);
        EngineeringBehaviour.Stamp(untried);
        Assert.Equal((OriginState.Shown, null), (landing.Behaviour, EngineeringBehaviour.Unheld(untried, landing)));

        // Tried on it, and its files were never got to: owed to it, tried again, and after the third go said, with nothing offered meanwhile or after.
        var (failed, later) = Run(fix, onBase, onResult, Not(fix, Landed, BehaviourRole.Landing));
        EngineeringBehaviour.Stamp(failed);
        Assert.Equal(OriginState.NotShown, later.Behaviour);
        Assert.Contains("hasn't been applied to this commit", later.BehaviourWhy);
        Assert.Contains("hasn't been applied to what would land on your branch (3333333333) yet", EngineeringBehaviour.Unheld(failed, later));
        Assert.Equal([(Landed, BehaviourRole.Landing)], EngineeringBehaviour.Needed(failed));
        Assert.Equal(OriginState.Shown, EngineeringBehaviour.Result(failed)!.State);   // the control: of the result itself nothing changed
        failed.Behaviour.AddRange([Not(fix, Landed, BehaviourRole.Landing), Not(fix, Landed, BehaviourRole.Landing)]);
        EngineeringBehaviour.Stamp(failed);
        Assert.Contains("couldn't be applied to this commit: That commit couldn't be read.", later.BehaviourWhy);
        Assert.Contains("couldn't be applied to what would land on your branch (3333333333): That commit couldn't be read. LlamaTree tried 3 times", EngineeringBehaviour.Unheld(failed, later));
        Assert.Empty(EngineeringBehaviour.Needed(failed));
        // Applied to it after all (a new look, or a new version): shown, and nothing withheld.
        failed.Behaviour.Add(On(fix, BehaviourRole.Landing, BehaviourOutcome.Passed) with { Commit = Landed });
        EngineeringBehaviour.Stamp(failed);
        Assert.Equal((OriginState.Shown, null), (later.Behaviour, EngineeringBehaviour.Unheld(failed, later)));

        // The commit the run started from, for a bug fix: a go that never got to its files isn't the evaluator getting nowhere there.
        var (unread, _) = Run(fix, Not(fix, Base, BehaviourRole.Base), onResult);
        var shown = EngineeringBehaviour.Result(unread)!;
        Assert.Equal((OriginState.NotShown, "Version 1 of the examples hasn't been applied to the commit the run started from."), (shown.State, shown.Why));
        Assert.Contains("hasn't been applied to the commit the run started from yet", EngineeringBehaviour.Unheld(unread, null));
        unread.Behaviour.AddRange([Not(fix, Base, BehaviourRole.Base), Not(fix, Base, BehaviourRole.Base)]);
        Assert.Contains("couldn't be applied to the commit the run started from: That commit couldn't be read. LlamaTree tried 3 times", EngineeringBehaviour.Unheld(unread, null));
        // The control: where the evaluator ran there and got nowhere, nothing is owed, as before.
        var (unbuilt, _) = Run(fix, On(fix, BehaviourRole.Base, BehaviourOutcome.Broken, message: "error CS1002"), onResult);
        Assert.Null(EngineeringBehaviour.Unheld(unbuilt, null));
        Assert.Contains("the evaluator didn't get as far as an example", EngineeringBehaviour.Result(unbuilt)!.Why);

        // A new feature is judged by its own examples: the starting commit decides nothing, and nothing waits for it.
        var feature = Set(AcceptanceKind.Feature);
        var (added, _) = Run(feature, Not(feature, Base, BehaviourRole.Base), On(feature, BehaviourRole.Candidate, BehaviourOutcome.Passed));
        Assert.Equal((OriginState.Shown, null), (EngineeringBehaviour.Result(added)!.State, EngineeringBehaviour.Unheld(added, null)));
    }

    [Fact]
    public void The_examples_are_never_kept_inside_a_folder_the_work_is_done_in()
    {
        using var f = new Fixture();
        // LlamaTree's data folder inside the repository, or a worktree inside the data folder: refused, and nothing is written.
        var inside = Assert.Throws<InvalidOperationException>(() => f.Sets.Keep(Fixture.Run, AcceptanceKind.BugFix, Base, Command, Examples, [("acceptance.proj", Evaluator)], [], [f.Data.Path]));
        Assert.Contains("a folder the work is done in", inside.Message);
        Assert.Throws<InvalidOperationException>(() => f.Sets.Keep(Fixture.Run, AcceptanceKind.BugFix, Base, Command, Examples, [("acceptance.proj", Evaluator)], [], [Path.Combine(f.Sets.FolderOf(Fixture.Run), "worktree")]));
        Assert.Empty(f.Sets.Versions(Fixture.Run));

        var w = OperatingSystem.IsWindows();
        Assert.Null(AcceptanceStore.Misplaced(w ? @"C:\data\engineering\run1\acceptance" : "/data/engineering/run1/acceptance", [w ? @"C:\src\repo" : "/src/repo", w ? @"C:\src\repo-eng-1" : "/src/repo-eng-1", ""]));
        Assert.NotNull(AcceptanceStore.Misplaced(w ? @"C:\src\repo\.llamatree\acceptance" : "/src/repo/.llamatree/acceptance", [w ? @"C:\src\repo" : "/src/repo"]));

        // A file's name can't lead out of the version's folder, or replace the set's own record.
        foreach (var name in new[] { "../acceptance.proj", "sub/acceptance.proj", "", "set.json", ".." })
            Assert.Throws<ArgumentException>(() => f.Sets.Keep(Fixture.Run, AcceptanceKind.BugFix, Base, Command, Examples, [(name, Evaluator)], [], [f.Repo.Root]));
        Assert.Throws<ArgumentException>(() => f.Sets.Keep(Fixture.Run, "rewrite", Base, Command, Examples, [("a.proj", Evaluator)], [], [f.Repo.Root]));
        Assert.Throws<ArgumentException>(() => f.Sets.Keep(Fixture.Run, AcceptanceKind.BugFix, Base, Command, [], [("a.proj", Evaluator)], [], [f.Repo.Root]));
        Assert.Empty(f.Sets.Versions(Fixture.Run));
    }

    [Fact]
    public async Task How_an_evaluator_ended_is_a_pass_a_named_example_or_nothing_about_the_behaviour()
    {
        var set = Set(AcceptanceKind.BugFix);
        // Ending with 0 says that it ended well. Every example reported as holding, with that, is the pass.
        Assert.Equal((BehaviourOutcome.EndedWell, null, null), EvaluatorRunner.Classify(set, new ProcessRan(0, "all good\n")));
        Assert.Equal((BehaviourOutcome.Passed, null, null), EvaluatorRunner.Classify(set, new ProcessRan(0, "all good\n"), ExampleReport.AllHeld(set)));
        // Python's assert, as the appendix's evaluator prints it.
        Assert.Equal((BehaviourOutcome.FailedExpectation, "adjacent", "adjacent"),
            EvaluatorRunner.Classify(set, new ProcessRan(1, "Traceback (most recent call last):\n  File \"acceptance.py\", line 4, in <module>\n    assert not overlap(9, 10, 10, 11), 'adjacent'\nAssertionError: adjacent\n")));
        // MSBuild's, with the project it adds after the message; and a line of the evaluator's own.
        Assert.Equal("reverse adjacent", EvaluatorRunner.AssertionOf("C:\\kept\\acceptance.proj(8,5): error ACCEPT: reverse adjacent [C:\\kept\\acceptance.proj]\r\n"));
        Assert.Equal("contained", EvaluatorRunner.AssertionOf("ACCEPTANCE FAILED: contained\n"));
        Assert.Null(EvaluatorRunner.AssertionOf("error CS0103: The name 'x' does not exist\n"));

        // Ending badly without naming an example: a missing module, an assertion that isn't one of the person's, a crash.
        var missing = EvaluatorRunner.Classify(set, new ProcessRan(1, "Traceback (most recent call last):\nModuleNotFoundError: No module named 'booking'\n"));
        Assert.Equal((BehaviourOutcome.Broken, null, "ModuleNotFoundError: No module named 'booking'"), missing);
        Assert.Equal(BehaviourOutcome.Broken, EvaluatorRunner.Classify(set, new ProcessRan(1, "AssertionError: something the candidate's own code asserts\n")).Outcome);
        Assert.Equal(BehaviourOutcome.Broken, EvaluatorRunner.Classify(set, new ProcessRan(-1, "", TimedOut: true)).Outcome);
        Assert.Equal(BehaviourOutcome.Broken, EvaluatorRunner.Classify(set, new ProcessRan(3, "")).Outcome);

        // A program that isn't installed, for real: nothing about the behaviour, and no exit code to mistake for one.
        using var f = new Fixture();
        var kept = f.Sets.Keep(Fixture.Run, AcceptanceKind.BugFix, Base, new EvaluatorCommand("llamatree-no-such-evaluator", ["{checkout}"]), Examples, [("acceptance.proj", Evaluator)], [], [f.Repo.Root]);
        var ran = await f.Runner.RunAsync(Fixture.Run, kept, f.Repo.Root, Base, TreeA, BehaviourRole.Base);
        Assert.Equal((BehaviourOutcome.Broken, null), (ran.Outcome, ran.ExitCode));
        Assert.Contains("isn't installed here", ran.Message);
    }

    [Fact]
    public void Evidence_of_behaviour_is_kept_and_read_back_as_it_was()
    {
        var set = Set(AcceptanceKind.Refactor);
        var e = On(set, BehaviourRole.Landing, BehaviourOutcome.FailedExpectation, "contained", TreeB);
        Assert.Equal(e, JsonSerializer.Deserialize<BehaviourEvidence>(JsonSerializer.Serialize(e)));
        var review = new CombinedReview("a1", "c1", "t1", "tip1", true, false);
        Assert.Equal(review, JsonSerializer.Deserialize<CombinedReview>(JsonSerializer.Serialize(review)));
        var flag = new PatchFlag(PatchFlagKind.TestSkipped, "tests/a.py", "marked a test to be skipped", "@pytest.mark.skip");
        Assert.Equal(flag, JsonSerializer.Deserialize<PatchFlag>(JsonSerializer.Serialize(flag)));
    }

    // ---------------------------------------------------------------- what a candidate changes of its own tests

    [Fact]
    public void A_candidates_diff_is_flagged_where_it_changes_assertions_filters_snapshots_and_runner_settings()
    {
        const string diff = """
            diff --git a/src/booking.py b/src/booking.py
            index 1111111..2222222 100644
            --- a/src/booking.py
            +++ b/src/booking.py
            @@ -1,2 +1,2 @@
            -def overlap(a,b,c,d): return max(a, c) <= min(b, d)
            +def overlap(a,b,c,d): return max(a, c) < min(b, d)
            diff --git a/tests/test_booking.py b/tests/test_booking.py
            index 1111111..2222222 100644
            --- a/tests/test_booking.py
            +++ b/tests/test_booking.py
            @@ -1,9 +1,9 @@
             from booking import overlap
             def test_adjacent():
            -    assert not overlap(9, 10, 10, 11)
            +    assert True
            +@pytest.mark.skip(reason="flaky")
             def test_contained():
            -    assert overlap(9, 12, 10, 11)
            +    pass
             def test_moved():
            -    assert overlap(1, 5, 2, 3)
            +        assert overlap(1, 5, 2, 3)
            diff --git a/tests/test_rooms.py b/tests/test_rooms.py
            deleted file mode 100644
            index 1111111..0000000
            --- a/tests/test_rooms.py
            +++ /dev/null
            @@ -1,2 +0,0 @@
            -def test_rooms():
            -    assert rooms() == 3
            diff --git a/tests/__snapshots__/page.snap b/tests/__snapshots__/page.snap
            index 1111111..2222222 100644
            --- a/tests/__snapshots__/page.snap
            +++ b/tests/__snapshots__/page.snap
            @@ -1 +1 @@
            -<h1>Bookings</h1>
            +<h1>Booking</h1>
            diff --git a/pytest.ini b/pytest.ini
            index 1111111..2222222 100644
            --- a/pytest.ini
            +++ b/pytest.ini
            @@ -1,2 +1,3 @@
             [pytest]
            +addopts = --deselect tests/test_calendar.py
            diff --git a/package.json b/package.json
            index 1111111..2222222 100644
            --- a/package.json
            +++ b/package.json
            @@ -3,3 +3,3 @@
            -    "test": "vitest run",
            +    "test": "vitest run --testNamePattern booking",
            diff --git a/tests/BookingTests.cs b/tests/SlotTests.cs
            similarity index 100%
            rename from tests/BookingTests.cs
            rename to tests/SlotTests.cs
            diff --git a/logo.png b/logo.png
            index 1111111..2222222 100644
            Binary files a/logo.png and b/logo.png differ

            """;
        var files = PatchFlags.Parse(diff);
        Assert.Equal(["src/booking.py", "tests/test_booking.py", "tests/test_rooms.py", "tests/__snapshots__/page.snap", "pytest.ini", "package.json", "tests/SlotTests.cs", "logo.png"], files.Select(f => f.Path));
        Assert.Equal(["M", "M", "D", "M", "M", "M", "R", "M"], files.Select(f => f.Kind));
        Assert.Equal((3, 4), (files[1].Removed.Count, files[1].Added.Count));
        Assert.True(files[7].Binary);

        var flags = PatchFlags.Classify(files);
        Assert.Equal(
        [
            (PatchFlagKind.TestSkipped, "tests/test_booking.py"), (PatchFlagKind.AssertionChanged, "tests/test_booking.py"), (PatchFlagKind.TestRemoved, "tests/test_rooms.py"),
            (PatchFlagKind.SnapshotChanged, "tests/__snapshots__/page.snap"), (PatchFlagKind.RunnerSettingsChanged, "pytest.ini"), (PatchFlagKind.FilterChanged, "pytest.ini"),
            (PatchFlagKind.RunnerSettingsChanged, "package.json"), (PatchFlagKind.FilterChanged, "package.json"),
        ], flags.Select(f => (f.Kind, f.Path)));
        // One assertion taken out for good ("pass"), one rewritten ("assert True"), and one only moved, which isn't counted.
        var assertion = flags.Single(f => f.Kind == PatchFlagKind.AssertionChanged);
        Assert.Equal(("took out an assertion and rewrote others", "assert not overlap(9, 10, 10, 11)"), (assertion.What, assertion.Line));
        Assert.Equal("@pytest.mark.skip(reason=\"flaky\")", flags[0].Line);
    }

    [Fact]
    public void A_change_that_leaves_the_tests_alone_isnt_flagged_and_what_a_diff_cant_show_isnt_seen()
    {
        // Source only, tests added, and a project file changed in a way that isn't about tests: nothing to look at.
        Assert.Empty(PatchFlags.Classify(
        [
            new DiffFile("src/booking.py", "M", ["return a <= b"], ["return a < b"]),
            new DiffFile("tests/test_more.py", "A", [], ["def test_more():", "    assert overlap(1, 3, 2, 4)"]),
            new DiffFile("src/App/App.csproj", "M", ["<Nullable>disable</Nullable>"], ["<Nullable>enable</Nullable>"]),
            new DiffFile("package.json", "M", ["\"version\": \"1.0.0\","], ["\"version\": \"1.0.1\","]),
        ]));

        // The limits, as they are: the assertion is untouched, and what it calls now agrees with anything. No line of the diff says so.
        Assert.Empty(PatchFlags.Classify([new DiffFile("src/helpers.py", "M", ["def same(a, b): return a == b"], ["def same(a, b): return True"])]));
        // And an expected value changed in a data file the tests read is a change to data, by its name.
        Assert.Empty(PatchFlags.Classify([new DiffFile("fixtures/expected.csv", "M", ["9,10,false"], ["9,10,true"])]));
    }

    // ---------------------------------------------------------------- review of the combined result

    [Fact]
    public void A_review_of_the_combined_result_stands_only_for_that_result_on_that_target()
    {
        const string merged = "mmmmmmmmmmmmmmmmmmmmmmmmmmmmmmmmmmmmmmmm", tree = "tttttttttttttttttttttttttttttttttttttttt", tip = "pppppppppppppppppppppppppppppppppppppppp";
        var given = new CombinedReview("r1", merged, tree, tip, Fresh: true, Finished: false);

        var none = CombinedReviewRules.Judge(merged, tree, tip, []);
        Assert.Equal(CombinedReviewState.None, none.State);
        Assert.Contains("or accept it without one, with a reason", none.Why);   // the manual way stays in sight

        var pending = CombinedReviewRules.Judge(merged, tree, tip, [given]);
        Assert.Equal((CombinedReviewState.Pending, given), (pending.State, pending.Review));

        var done = given with { Finished = true };
        var valid = CombinedReviewRules.Judge(merged, tree, tip, [done]);
        Assert.Equal((CombinedReviewState.Valid, done), (valid.State, valid.Review));
        Assert.Empty(valid.Stale);

        // The target moved while the review was under way, or after it was handed in: it is of something that won't land.
        foreach (var review in new[] { given, done })
        {
            var moved = CombinedReviewRules.Judge("nnnnnnnnnnnnnnnnnnnnnnnnnnnnnnnnnnnnnnnn", "uuuuuuuuuuuuuuuuuuuuuuuuuuuuuuuuuuuuuuuu", "qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq", [review]);
            Assert.Equal((CombinedReviewState.Invalidated, null), (moved.State, moved.Review));
            Assert.Equal([review], moved.Stale);
            Assert.Contains("Your branch moved again (to qqqqqqqqqq)", moved.Why);
            Assert.Contains("or accept it without one, with a reason", moved.Why);
        }
        // The tip alone moved (the same tree came of it, as when the other side's change was already in the result): still another landing.
        Assert.Equal(CombinedReviewState.Invalidated, CombinedReviewRules.Judge(merged, tree, "qqqq", [done]).State);

        // The result was combined again on the same target (a repair): the review was of the earlier result.
        var recombined = CombinedReviewRules.Judge("nnnn", "uuuu", tip, [done]);
        Assert.Equal(CombinedReviewState.Invalidated, recombined.State);
        Assert.Contains("The combined result changed", recombined.Why);
        Assert.Equal(CombinedReviewState.Invalidated, CombinedReviewRules.Judge(merged, "uuuu", tip, [done]).State);

        // A session that had already seen the pieces isn't a fresh look.
        var seen = CombinedReviewRules.Judge(merged, tree, tip, [done with { Fresh = false }]);
        Assert.Equal(CombinedReviewState.Invalidated, seen.State);
        Assert.Contains("isn't a fresh look", seen.Why);

        // A new review of the new result on the new target is valid again, with the earlier ones given back as stale.
        var next = new CombinedReview("r2", "nnnn", "uuuu", "qqqq", true, true);
        var again = CombinedReviewRules.Judge("nnnn", "uuuu", "qqqq", [done, next]);
        Assert.Equal((CombinedReviewState.Valid, next), (again.State, again.Review));
        Assert.Equal([done], again.Stale);
    }
}
