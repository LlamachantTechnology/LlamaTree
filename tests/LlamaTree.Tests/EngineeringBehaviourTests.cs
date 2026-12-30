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

    /// <summary>The evaluator, kept outside the repository: the person's four examples, each named, against the checkout it is given.</summary>
    private const string Evaluator = """
        <Project>
          <Target Name="Accept">
            <Error Condition="'$(LLAMATREE_B1_SIGN_IN)' != ''" Code="ACCEPT" Text="a sign-in variable reached the evaluator" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=10;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Adjacent" /></MSBuild>
            <Error Condition="'@(Adjacent)' != 'false'" Code="ACCEPT" Text="adjacent" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=10;B=11;C=9;D=10"><Output TaskParameter="TargetOutputs" ItemName="Reverse" /></MSBuild>
            <Error Condition="'@(Reverse)' != 'false'" Code="ACCEPT" Text="reverse adjacent" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=12;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Contained" /></MSBuild>
            <Error Condition="'@(Contained)' != 'true'" Code="ACCEPT" Text="contained" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=10;C=11;D=12"><Output TaskParameter="TargetOutputs" ItemName="Separated" /></MSBuild>
            <Error Condition="'@(Separated)' != 'false'" Code="ACCEPT" Text="separated" />
          </Target>
        </Project>

        """;

    private static readonly EvaluatorCommand Command = new("dotnet", ["msbuild", "{evaluator}/acceptance.proj", "-nologo", "-v:m", "-nodeReuse:false", "-p:Checkout={checkout}"], 300);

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

    // ---------------------------------------------------------------- what counts as showing the behaviour

    private static AcceptanceSet Set(string kind, string evaluator = "e1", string examples = "x1", int version = 1) =>
        new(version, kind, Base, new EvaluatorCommand("python", ["{evaluator}/acceptance.py", "{checkout}"]), Examples, [], evaluator.PadRight(64, '0'), examples.PadRight(64, '0'), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    private static BehaviourEvidence On(AcceptanceSet set, string role, string outcome, string? example = null, string? tree = null, string? message = null) =>
        new(set.Version, set.Identity, role == BehaviourRole.Base ? Base : "2222222222222222222222222222222222222222", tree ?? (role == BehaviourRole.Base ? "0000" : TreeA), role, outcome, outcome == BehaviourOutcome.Passed ? 0 : 1, example, message ?? example, "log", set.At);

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
        Assert.Equal((BehaviourOutcome.Passed, null, null), EvaluatorRunner.Classify(set, new ProcessRan(0, "all good\n")));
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
