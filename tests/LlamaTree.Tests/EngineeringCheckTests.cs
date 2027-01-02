using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// The checks LlamaTree runs itself on a candidate, with real commands on real commits: a pass, a failure the change
/// made, one that was there before, and the cases where nothing can be said (a missing tool, out of time, no tests
/// run, checks that rewrite what they check). Each go is on a copy of the commit, so nobody's folder is involved; the
/// output is kept; and the agents' sign-ins aren't handed to it.
/// </summary>
/// <remarks>
/// The checks are small scripts committed with the fixture, run by the system's own shell (cmd on Windows, sh elsewhere).
/// The rule they check is the plan's: a + b must be 10 or less.
/// </remarks>
public class EngineeringCheckTests
{
    private sealed class Fixture : IDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly TempFolder Data = new();
        public readonly EngineeringStore Store;
        public readonly CheckRunner Runner;
        public readonly EngineeringRun Run = new() { RunId = "run1", PlanRevision = 1 };
        public readonly string Base;

        public Fixture()
        {
            Store = new EngineeringStore(Data.Path);
            Runner = new CheckRunner(Store);
            Repo.Commit(("a.txt", "4\n"), ("b.txt", "4\n"),
                // The rule, and one line a test runner would print.
                ("rule.cmd", "@echo off\r\nset /p A=<a.txt\r\nset /p B=<b.txt\r\nset /a S=A+B\r\necho sum %S%\r\nif %S% GTR 10 exit /b 1\r\necho Passed: 3 tests\r\n"),
                ("rule.sh", "S=$(( $(cat a.txt) + $(cat b.txt) ))\necho \"sum $S\"\n[ \"$S\" -le 10 ] || exit 1\necho \"Passed: 3 tests\"\n"),
                // What a test runner prints for its failures, from a file a commit can change; it always fails.
                ("named.cmd", "@echo off\r\ntype failures.txt\r\nexit /b 1\r\n"),
                ("named.sh", "cat failures.txt\nexit 1\n"),
                ("failures.txt", "  Failed Old.Test [12 ms]\nsrc/A.cs(10,5): error CS0103: The name 'x' does not exist\n"),
                ("quiet.cmd", "@echo off\r\necho nothing to see\r\n"),
                ("quiet.sh", "echo nothing to see\n"),
                ("slow.cmd", "@echo off\r\necho starting\r\nping -n 60 127.0.0.1 >nul\r\n"),
                ("slow.sh", "echo starting\nsleep 60\n"),
                ("rewrite.cmd", "@echo off\r\necho 1 > a.txt\r\necho made> built.tmp\r\n"),
                ("rewrite.sh", "echo 1 > a.txt\necho made > built.tmp\n"),
                ("leak.cmd", "@echo off\r\necho key=[%ANTHROPIC_LT_CHECK%] kept=[%LT_CHECK_KEPT%]\r\n"),
                ("leak.sh", "echo \"key=[$ANTHROPIC_LT_CHECK] kept=[$LT_CHECK_KEPT]\"\n"));
            Base = Head();
        }

        public string Head() => Repo.Git("rev-parse", "HEAD").Trim();

        public string Branch(string name, string file, string content)
        {
            Repo.Git("switch", "-q", "-c", name, "main");
            Repo.Commit((file, content));
            var tip = Head();
            Repo.Git("switch", "-q", "main");
            return tip;
        }

        /// <summary>A step that runs one of the committed scripts with the system's shell.</summary>
        public static CheckStep Script(string name, int seconds = 60) => OperatingSystem.IsWindows()
            ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\" + name + ".cmd"], TimeoutSeconds = seconds, CountPattern = @"Passed: (\d+) tests" }
            : new CheckStep { Executable = "sh", Arguments = [name + ".sh"], TimeoutSeconds = seconds, CountPattern = @"Passed: (\d+) tests" };

        public static CheckProfile Profile(params CheckStep[] steps) => new() { Id = "rule", Name = "Rule", Version = 3, Steps = [.. steps] };

        public string Log(EngineeringEvidence e) => Store.ReadArtifact("run1", e.LogRef!)!;

        public void Dispose()
        {
            Repo.Dispose();
            Data.Dispose();
        }
    }

    [Fact]
    public async Task Pieces_that_each_pass_and_merge_cleanly_are_still_caught_when_the_whole_doesnt()
    {
        using var f = new Fixture();
        var (a, b) = (f.Branch("A", "a.txt", "6\n"), f.Branch("B", "b.txt", "6\n"));
        var profile = Fixture.Profile(Fixture.Script("rule"));
        f.Repo.Write("a.txt", "99\n");            // the lead's own unsaved edit: not what's checked
        f.Repo.Write("untracked.txt", "mine\n");
        var before = f.Repo.Snapshot();

        var alone = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, a, f.Base);
        var other = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, b, f.Base);
        var candidate = await CandidateBuilder.CombineAsync(f.Repo.Root, [a, b]);
        var whole = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, candidate.Commit!, f.Base);

        Assert.Equal((CheckOutcome.Passed, CheckOutcome.Passed), (alone.Outcome, other.Outcome));
        Assert.Equal((0, 3, "Passed: 3 tests."), (alone.ExitCode, alone.Tests, alone.Note));
        Assert.Equal(CombineStatus.Clean, candidate.Status);
        // Git was content; the rule isn't. And it passes where the run started, so the change is what broke it.
        Assert.Equal((CheckOutcome.Failed, 1), (whole.Outcome, whole.ExitCode));
        Assert.Contains("failed (exit code 1)", whole.Note);
        Assert.Contains("so the change broke it", whole.Note);
        Assert.Contains("sum 12", f.Log(whole));
        Assert.Contains("sum 8", f.Log(whole));    // the same checks on the starting commit, in the same log

        // What it's evidence of: this tree, this plan, this version of the checks, this machine. Nothing else.
        Assert.Equal((candidate.Commit, candidate.Tree, 1, "rule", 3), (whole.CandidateCommit, whole.TreeId, whole.PlanRevision, whole.ProfileId, whole.ProfileVersion));
        Assert.True(alone.Covers(f.Repo.Git("rev-parse", a + "^{tree}").Trim(), 1, profile, CheckRunner.EnvironmentOf(profile)));
        Assert.False(alone.Covers(candidate.Tree!, 1, profile, CheckRunner.EnvironmentOf(profile)));

        // The lead's folder, index and branches: as they were, and no worktree was added to the repository.
        Assert.Equal(before, f.Repo.Snapshot());
        Assert.Single(f.Repo.Git("worktree", "list").Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task A_failure_that_was_there_before_the_run_is_told_apart_and_still_isnt_a_pass()
    {
        using var f = new Fixture();
        f.Repo.Commit(("a.txt", "9\n"));          // the starting commit already breaks the rule
        var broken = f.Head();
        var tip = f.Branch("Docs", "readme.txt", "words\n");

        var e = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Fixture.Script("rule")), tip, broken);

        Assert.Equal(CheckOutcome.ExistingFailure, e.Outcome);
        Assert.Contains("was there before", e.Note);
        Assert.Contains("still isn't passing", e.Note);
        Assert.Equal(2, f.Log(e).Split("sum 13").Length - 1);
    }

    [Fact]
    public async Task The_same_step_failing_before_and_now_is_told_apart_by_what_it_names_as_failing()
    {
        using var f = new Fixture();
        var profile = Fixture.Profile(Fixture.Script("named"));

        // The old failures, timed differently and a few lines further down the file: nothing new.
        var moved = f.Branch("moved", "failures.txt", "  Failed Old.Test [340 ms]\nsrc/A.cs(14,5): error CS0103: The name 'x' does not exist\n");
        var same = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, moved, f.Base);
        Assert.Equal(CheckOutcome.ExistingFailure, same.Outcome);
        Assert.Contains("2 failures", same.Note);

        // One of the old ones and one the run made: a new failure, named, with the old one counted apart.
        var broke = f.Branch("broke", "failures.txt", "  Failed Old.Test [12 ms]\n  Failed New.Test [3 ms]\n");
        var fresh = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, broke, f.Base);
        Assert.Equal(CheckOutcome.Failed, fresh.Outcome);
        Assert.Contains("New in this run: test New.Test.", fresh.Note);
        Assert.Contains("1 failure besides was there before", fresh.Note);
        Assert.Contains("Told apart by what each names as failing", f.Log(fresh));

        // It says something else and names nothing known: not concluded either way.
        var vague = f.Branch("vague", "failures.txt", "something went wrong\n");
        Assert.Equal(CheckOutcome.UnclassifiedFailure, (await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, vague, f.Base)).Outcome);

        Assert.Equal(["a.c: error : expected ';'", "test tests/test_x.py::test_y", "test pkg::fails"],
            CheckRunner.Failures("a.c:3:9: error: expected ';'\nFAILED tests/test_x.py::test_y - assert 1 == 2\ntest pkg::fails ... FAILED\ntest pkg::fine ... ok\n"));
    }

    [Fact]
    public async Task A_step_that_ended_with_0_where_the_run_started_and_showed_no_test_isnt_taken_to_have_passed_there()
    {
        using var f = new Fixture();
        var testing = Fixture.Script("rule");
        testing.Tests = true;
        var profile = Fixture.Profile(testing);
        var (cmd, sh) = (f.Repo.Read("rule.cmd"), f.Repo.Read("rule.sh"));

        // Where the run started the step passes, three tests seen: a candidate that fails it broke it.
        var broke = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Branch("over", "a.txt", "9\n"), f.Base);
        Assert.Equal(CheckOutcome.Failed, broke.Outcome);
        Assert.Contains("so the change broke it", broke.Note);

        // Another start, where the same step ends with 0 and shows no test at all. That isn't passing: whether the
        // candidate's failure was there before isn't known, and it isn't sent back as the work's doing.
        f.Repo.Commit(("rule.cmd", "@echo off\r\necho nothing to see\r\n"), ("rule.sh", "echo nothing to see\n"));
        var silent = f.Head();
        f.Repo.Git("switch", "-q", "-c", "restored", "main");
        f.Repo.Commit(("rule.cmd", cmd), ("rule.sh", sh), ("a.txt", "9\n"));
        var candidate = f.Head();
        f.Repo.Git("switch", "-q", "main");
        var unknown = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, candidate, silent);
        Assert.Equal((CheckOutcome.UnclassifiedFailure, 1), (unknown.Outcome, unknown.ExitCode));
        Assert.Contains("it ended there without showing what its tests came to", unknown.Note);
        Assert.Equal((StepOutcome.Failed, 1), (unknown.Steps![0].Outcome, unknown.Steps[0].ExitCode));
    }

    [Theory]
    [InlineData(1000, false)]
    [InlineData(CheckRunner.KeepLine + 100, true)]
    public async Task A_number_read_from_what_was_printed_counts_only_when_all_of_it_was_kept(int length, bool shortened)
    {
        using var f = new Fixture();
        // One line of that many characters, then what a runner prints for its tests.
        var step = OperatingSystem.IsWindows()
            ? new CheckStep { Executable = "powershell", Arguments = ["-NoProfile", "-NonInteractive", "-Command", $"'x' * {length}; 'Passed: 3 tests'"] }
            : new CheckStep { Executable = "sh", Arguments = ["-c", $"head -c {length} /dev/zero | tr '\\0' x; echo; echo 'Passed: 3 tests'"] };
        (step.Tests, step.CountPattern, step.TimeoutSeconds) = (true, @"Passed: (\d+) tests", 120);

        var e = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(step), f.Base);

        Assert.Equal((shortened, false, 0), (e.Steps![0].Clipped, e.Steps[0].Truncated, e.Steps[0].ExitCode));
        if (shortened)
        {
            // The line was shortened and says so; the number after it is there, and isn't relied on, since other numbers may have been in what was left out.
            Assert.Equal((CheckOutcome.Incomplete, null), (e.Outcome, e.Tests));
            Assert.Contains("printed more than is kept", e.Note);
            Assert.Contains("[… 100 characters of this line left out …]", f.Log(e));
            Assert.Contains("Passed: 3 tests", f.Log(e));
        }
        else Assert.Equal((CheckOutcome.Passed, 3), (e.Outcome, e.Tests));
    }

    [Fact]
    public async Task What_is_offered_for_a_branch_that_moved_is_the_two_combined_and_only_if_that_passes()
    {
        using var f = new Fixture();
        f.Run.RepoIdentity = f.Repo.Root;
        f.Run.Checks = [Fixture.Profile(Fixture.Script("rule"))];
        var candidate = f.Branch("result", "a.txt", "6\n");   // 6 + 4: within the rule
        Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> Prepare(string id) =>
            EngineeringLandings.PrepareAsync(f.Run, candidate, f.Repo.Root, f.Runner, id, DateTime.UtcNow);

        // The branch is where the run began: the result itself lands, with nothing more to check.
        var (still, none) = await Prepare("l1");
        Assert.Equal((LandingOutcome.AsItIs, candidate, true), (still.Outcome, still.Commit, still.Takeable));
        Assert.Empty(none);

        // The branch moves in a way that agrees with the result: the two together are checked, and that is what's offered.
        f.Repo.Commit(("notes.txt", "elsewhere\n"));
        var (moved, checkedOnce) = await Prepare("l2");
        Assert.Equal(LandingOutcome.Passed, moved.Outcome);
        Assert.NotEqual(candidate, moved.Commit);
        Assert.Equal((CheckOutcome.Passed, moved.Commit), (Assert.Single(checkedOnce).Outcome, checkedOnce[0].CandidateCommit));
        Assert.Equal(moved.Tree, checkedOnce[0].TreeId);
        // Taking it can only fast-forward, and what the branch then holds is the very tree the checks ran on.
        f.Repo.Git("merge", "--ff-only", moved.Commit!);
        Assert.Equal((moved.Commit, moved.Tree), (f.Head(), f.Repo.Git("rev-parse", "HEAD^{tree}").Trim()));
        Assert.Equal(LandingOutcome.Taken, (await Prepare("l3")).Landing.Outcome);

        // Another result, and a branch that moved so that each passes alone and the two together break the rule.
        f.Repo.Commit(("a.txt", "3\n"));                         // 3 + 4
        var second = f.Branch("second", "a.txt", "5\n");         // the result: 5 + 4
        f.Repo.Commit(("b.txt", "6\n"));                         // the branch meanwhile: 3 + 6
        var before = f.Head();
        var (broken, why) = await EngineeringLandings.PrepareAsync(f.Run, second, f.Repo.Root, f.Runner, "l4", DateTime.UtcNow);
        Assert.Equal((LandingOutcome.NotPassed, false), (broken.Outcome, broken.Takeable));
        Assert.Equal(CheckOutcome.Failed, Assert.Single(why).Outcome);
        Assert.Contains("Nothing is offered", broken.Note);
        Assert.Equal(before, f.Head());   // and nobody's branch moved
        Assert.Equal("", f.Repo.Git("status", "--porcelain").Trim());
    }

    [Fact]
    public async Task When_nothing_can_be_said_it_isnt_called_a_pass()
    {
        using var f = new Fixture();

        // A tool that isn't installed.
        var missing = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(new CheckStep { Executable = "llamatree-no-such-tool", Arguments = ["test"] }), f.Base);
        Assert.Equal(CheckOutcome.Incomplete, missing.Outcome);
        Assert.Contains("isn't installed here", missing.Note);
        Assert.Null(missing.ExitCode);

        // Tests were required, and the output shows none: a build that ran no tests proves nothing about them.
        var quiet = Fixture.Profile(Fixture.Script("quiet"));
        Assert.Equal(CheckOutcome.Passed, (await f.Runner.RunAsync(f.Repo.Root, f.Run, quiet, f.Base)).Outcome);
        quiet.RequireTests = true;
        var none = await f.Runner.RunAsync(f.Repo.Root, f.Run, quiet, f.Base);
        Assert.Equal(CheckOutcome.Incomplete, none.Outcome);
        Assert.Contains("nothing in their output says any test ran", none.Note);
        var counted = Fixture.Profile(Fixture.Script("rule"));
        counted.RequireTests = true;
        Assert.Equal((CheckOutcome.Passed, 3), await f.Runner.RunAsync(f.Repo.Root, f.Run, counted, f.Base) is var ok ? (ok.Outcome, ok.Tests) : default);

        // A step that is there to run tests must say so itself: thirty in an earlier step don't stand in for none in this one.
        CheckStep Testing(string name) { var s = Fixture.Script(name); s.Tests = true; return s; }
        Assert.Equal((CheckOutcome.Passed, 3), await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Testing("rule")), f.Base) is var ran ? (ran.Outcome, ran.Tests) : default);
        var second = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Testing("rule"), Testing("quiet")), f.Base);
        Assert.Equal(CheckOutcome.Incomplete, second.Outcome);
        Assert.Contains("quiet", second.Note);
        Assert.Contains("nothing it printed says any test ran", second.Note);

        // No steps, and a commit that isn't there.
        Assert.Equal(CheckOutcome.Incomplete, (await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(), f.Base)).Outcome);
        var gone = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Fixture.Script("rule")), new string('1', 40));
        Assert.Equal((CheckOutcome.Incomplete, ""), (gone.Outcome, gone.TreeId));
        // Every one of them left a log to look into.
        Assert.All(new[] { missing, none, gone }, e => Assert.NotNull(f.Store.ReadArtifact("run1", e.LogRef!)));
    }

    [Fact]
    public async Task A_check_that_runs_out_of_time_is_stopped_with_what_it_started()
    {
        using var f = new Fixture();
        var started = DateTime.UtcNow;

        var e = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Fixture.Script("slow", seconds: 2)), f.Base);

        Assert.Equal(CheckOutcome.Incomplete, e.Outcome);
        Assert.Contains("stopped after 2 s", e.Note);
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(45));   // not the minute it would have taken
        Assert.Contains("starting", f.Log(e));     // what it printed before then is kept

        // Stopping the run stops the checks, and that's no result at all.
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Fixture.Script("slow")), f.Base, ct: stop.Token));
    }

    [Fact]
    public async Task Checks_that_change_the_files_they_check_prove_nothing_about_the_candidate()
    {
        using var f = new Fixture();
        var before = f.Repo.Snapshot();

        var e = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Fixture.Script("rewrite")), f.Base);

        // It exited 0. A new file (a build's output) is fine; a.txt rewritten isn't.
        Assert.Equal((CheckOutcome.Incomplete, 0), (e.Outcome, e.ExitCode));
        Assert.Contains("changed 1 of the files they were checking (a.txt)", e.Note);
        Assert.DoesNotContain("built.tmp", e.Note);
        // It was the copy that was rewritten: the repository's own a.txt is as it was.
        Assert.Equal(before, f.Repo.Snapshot());
    }

    [Fact]
    public async Task Checks_arent_given_the_variables_agents_sign_in_with()
    {
        using var f = new Fixture();
        Environment.SetEnvironmentVariable("ANTHROPIC_LT_CHECK", "not-for-checks");
        Environment.SetEnvironmentVariable("LT_CHECK_KEPT", "for-the-build");
        try
        {
            var e = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(Fixture.Script("leak")), f.Base);

            Assert.Equal(CheckOutcome.Passed, e.Outcome);
            Assert.Contains("key=[] kept=[for-the-build]", f.Log(e));
            Assert.DoesNotContain("not-for-checks", f.Log(e));
        }
        finally
        {
            Environment.SetEnvironmentVariable("ANTHROPIC_LT_CHECK", null);
            Environment.SetEnvironmentVariable("LT_CHECK_KEPT", null);
        }

        Assert.All(new[] { "ANTHROPIC_API_KEY", "OPENAI_API_KEY", "CLAUDE_CODE_OAUTH_TOKEN", "CODEX_HOME", "GEMINI_API_KEY", "XAI_API_KEY", "GITHUB_TOKEN", "gh_token", "LLAMATREE_DATA" },
            name => Assert.True(CheckRunner.Withheld(name), name));
        Assert.All(new[] { "PATH", "HOME", "USERPROFILE", "DOTNET_ROOT", "NUGET_PACKAGES", "TEMP" }, name => Assert.False(CheckRunner.Withheld(name), name));
    }
}
