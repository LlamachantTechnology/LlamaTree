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
