using LlamaTree.Git;

namespace LlamaTree.Tests;

/// <summary>
/// Security finding H3, what was left: a repository's own settings that can run programs (filter drivers, ssh command,
/// credential helper, hooks...) don't apply to the app's git calls until the person trusts the repository. Against real
/// git, with the person's global config replaced by an empty file (GIT_CONFIG_GLOBAL) so theirs can't interfere.
/// In the non-parallel collection because it sets that variable for the whole process.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class RepoTrustTests : IDisposable
{
    private readonly string outside = Path.Combine(Path.GetTempPath(), "ct-trust-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string globalConfig;
    private readonly string? previousGlobal = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL");
    private readonly RepoTrustStore previousStore = RepoTrust.Store;
    private readonly TempRepo repo;

    public RepoTrustTests()
    {
        Directory.CreateDirectory(outside);
        globalConfig = Path.Combine(outside, "global.gitconfig");
        File.WriteAllText(globalConfig, "");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", globalConfig);
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        repo = new TempRepo();
    }

    public void Dispose()
    {
        repo.Dispose();
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", previousGlobal);
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
        try { FileSystemFixtures.DeleteTree(outside); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>A shell command (git runs these through sh, on Windows too) that leaves <paramref name="marker"/> behind.</summary>
    private static string Touch(string marker) => $"echo ran > '{marker.Replace('\\', '/')}'";

    private int stamp;

    /// <summary>Gives the file a new time but the same size and content, so the next status has to read it again (through the clean filter).</summary>
    private void Retouch(string path) => File.SetLastWriteTimeUtc(Path.Combine(repo.Root, path), new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(++stamp));

    /// <summary>A committed a.dat that .gitattributes sends through the "trap" filter, whose clean leaves a marker; set after the commit.</summary>
    private string FilterTrap(string kind = "clean")
    {
        repo.Commit((".gitattributes", "*.dat filter=trap\n"), ("a.dat", "hello\n"));
        var marker = Path.Combine(outside, kind + "-ran");
        repo.Git("config", $"filter.trap.{kind}", kind == "process" ? Touch(marker) : Touch(marker) + "; cat");
        if (kind == "process") repo.Git("config", "filter.trap.required", "true");
        // The trap works: plain git runs it.
        Retouch("a.dat");
        try { repo.Git("status", "--porcelain"); } catch (InvalidOperationException) { /* a process filter that isn't one fails status */ }
        Assert.True(File.Exists(marker), $"git didn't run the {kind} filter at all, so this test proves nothing");
        File.Delete(marker);
        return marker;
    }

    // ---- Automatic status

    [Theory]
    [InlineData("clean")]
    [InlineData("process")]
    public async Task Status_doesnt_run_the_repositorys_filter_until_its_trusted(string kind)
    {
        var marker = FilterTrap(kind);

        Retouch("a.dat");
        var status = await GitService.GetStatusAsync(repo.Root);
        Retouch("a.dat");
        var overview = await GitService.GetWorktreeOverviewAsync(repo.Root);

        Assert.True(status.IsRepo, status.Error);
        Assert.Single(overview.Worktrees);
        Assert.False(File.Exists(marker), "the app's automatic git status ran the repository's filter");
        Assert.NotNull(status.Trust);
        Assert.False(status.Trust.Trusted);
        Assert.Contains(status.Trust.Keys, k => k.Key == $"filter.trap.{kind}" && k.Where == "local");

        Assert.True(await RepoTrust.SetAsync(repo.Root, true, status.Trust.Hash));
        Retouch("a.dat");
        await GitService.GetStatusAsync(repo.Root);   // a process filter that isn't one makes it fail, once it runs

        Assert.True((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);
        Assert.True(File.Exists(marker), "once trusted, the repository's filter applies again");
    }

    [Fact]
    public async Task A_filter_from_a_file_the_config_includes_is_turned_off_too()
    {
        repo.Commit((".gitattributes", "*.dat filter=trap\n"), ("a.dat", "hello\n"));
        var marker = Path.Combine(outside, "included-ran");
        var included = Path.Combine(outside, "extra.gitconfig");
        File.WriteAllText(included, $"[filter \"trap\"]\n\tclean = \"{Touch(marker).Replace("\"", "\\\"")}; cat\"\n");
        repo.Git("config", "include.path", included.Replace('\\', '/'));

        Retouch("a.dat");
        var status = await GitService.GetStatusAsync(repo.Root);

        Assert.False(File.Exists(marker), "status ran a filter from an included file");
        Assert.Contains(status.Trust!.Keys, k => k.Key == "filter.trap.clean");
        Assert.Contains(status.Trust.Keys, k => k.Key == "include.path");   // settings from outside the repository are named
    }

    [Fact]
    public async Task Discovery_is_read_again_only_when_a_config_file_changes()
    {
        var first = await RepoTrust.GetSettingsAsync(repo.Root);
        var again = await RepoTrust.GetSettingsAsync(repo.Root);
        Assert.Same(first, again);

        repo.Git("config", "core.sshCommand", "ssh -i somewhere");
        var changed = await RepoTrust.GetSettingsAsync(repo.Root);

        Assert.NotSame(first, changed);
        Assert.Contains(changed!.Keys, k => k.Key == "core.sshcommand");
    }

    // ---- Commands the person starts

    [Fact]
    public async Task Fetch_is_refused_while_untrusted_and_runs_once_trusted()
    {
        repo.Commit(("a.txt", "one\n"));
        var ssh = Path.Combine(outside, "ssh-ran");
        var helper = Path.Combine(outside, "helper-ran");
        repo.Git("remote", "add", "origin", "ssh://git@example.invalid/x.git");
        repo.Git("config", "core.sshCommand", Touch(ssh) + "; false");
        repo.Git("config", "credential.helper", "!" + Touch(helper));

        var fetch = await GitService.FetchAsync(repo.Root);
        var pull = await GitService.PullAsync(repo.Root);
        var push = await GitService.PushAsync(repo.Root);
        repo.Write("a.txt", "two\n");
        var commit = await GitService.CommitAsync(repo.Root, "msg", all: true);
        var stage = await GitService.StageAsync(repo.Root, ["a.txt"]);

        foreach (var r in new[] { fetch, pull, push, commit, stage })
        {
            Assert.False(r.Ok);
            Assert.True(r.NeedsTrust);
            Assert.Contains("core.sshcommand", r.Error);
        }
        Assert.Contains("credential.helper", fetch.Error);
        Assert.False(File.Exists(ssh), "fetch ran the repository's core.sshCommand");
        Assert.False(File.Exists(helper));
        Assert.Contains("M a.txt", repo.Git("status", "--porcelain"));   // nothing was committed or staged
        await Assert.ThrowsAsync<RepoTrustRequiredException>(() =>
            GitService.UndoConfirmedAsync(repo.Root, false, [new FileChange("a.txt", null, "M", InHead: true)]));
        Assert.True((await GitService.CheckoutBranchAsync(repo.Root, "main", false, false)).NeedsTrust);

        var settings = await RepoTrust.GetSettingsAsync(repo.Root);
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, settings!.Hash));
        var trusted = await GitService.FetchAsync(repo.Root);

        Assert.False(trusted.NeedsTrust);
        Assert.True(File.Exists(ssh), "once trusted, fetch uses the repository's own ssh command");
    }

    [Fact]
    public async Task A_changed_risky_setting_asks_again()
    {
        repo.Git("config", "credential.helper", "!echo one");
        var before = await RepoTrust.DescribeAsync(repo.Root);
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, before!.Hash));
        Assert.True((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);

        repo.Git("config", "credential.helper", "!echo something-else");
        var after = await RepoTrust.DescribeAsync(repo.Root);

        Assert.False(after!.Trusted);
        Assert.NotEqual(before.Hash, after.Hash);
        Assert.NotNull(await RepoTrust.RefusalAsync(repo.Root, "fetch"));
        // Trusting with the hash the person saw before the change does nothing.
        Assert.False(await RepoTrust.SetAsync(repo.Root, true, before.Hash));
        Assert.False((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);

        // Adding another risky setting asks again too; taking trust back asks again.
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, after.Hash));
        repo.Git("config", "core.hooksPath", "hooks-elsewhere");
        Assert.False((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);
        var now = await RepoTrust.DescribeAsync(repo.Root);
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, now!.Hash));
        Assert.True(await RepoTrust.SetAsync(repo.Root, false, null));
        Assert.False((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);
    }

    [Fact]
    public async Task Trust_is_shared_by_every_worktree_of_the_repository()
    {
        repo.Commit(("a.txt", "one\n"));
        var linked = repo.Root + "-wt";
        repo.Git("worktree", "add", "-q", "-b", "side", linked);
        try
        {
            repo.Git("config", "core.sshCommand", "evil");
            var main = await RepoTrust.DescribeAsync(repo.Root);
            Assert.True(await RepoTrust.SetAsync(linked, true, main!.Hash));
            Assert.True((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);
            Assert.Equal(main.Repo, (await RepoTrust.DescribeAsync(linked))!.Repo);
        }
        finally
        {
            try { FileSystemFixtures.DeleteTree(linked); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ---- N-M6: git-lfs, started by the person's own filter driver, takes programs to run from the repository's config

    [Fact]
    public async Task While_untrusted_the_persons_own_filter_drivers_are_turned_off_too()
    {
        // As Git for Windows sets filter.lfs.process in the system config: the driver is the person's, not the repository's.
        repo.Commit((".gitattributes", "*.dat filter=mine\n"), ("a.dat", "hello\n"));
        var marker = Path.Combine(outside, "own-filter-ran");
        File.WriteAllText(globalConfig, $"[filter \"mine\"]\n\tclean = \"{Touch(marker).Replace("\"", "\\\"")}; cat\"\n");
        RepoTrust.ClearCache();
        Retouch("a.dat");
        repo.Git("status", "--porcelain");
        Assert.True(File.Exists(marker), "git didn't run the global filter at all, so this test proves nothing");
        File.Delete(marker);

        // A repository with no risky settings: the person's own filter applies, as ever.
        Retouch("a.dat");
        Assert.Null((await GitService.GetStatusAsync(repo.Root)).Trust);
        Assert.True(File.Exists(marker), "the person's own filter stopped applying to an ordinary repository");
        File.Delete(marker);

        // What git-lfs would read from the repository's config, and run.
        repo.Git("config", "lfs.extension.evil.clean", "evil %f");
        Retouch("a.dat");
        var status = await GitService.GetStatusAsync(repo.Root);

        Assert.False(File.Exists(marker), "status ran the person's filter driver in a repository whose lfs settings aren't trusted");
        Assert.NotNull(status.Trust);
        Assert.False(status.Trust.Trusted);
        Assert.Contains(status.Trust.Keys, k => k.Key == "lfs.extension.evil.clean" && k.Where == "local");
        Assert.Contains(("filter.mine.clean", ""), await RepoTrust.OverridesForAsync(repo.Root));
        Assert.NotNull(await RepoTrust.RefusalAsync(repo.Root, "commit"));

        Assert.True(await RepoTrust.SetAsync(repo.Root, true, status.Trust.Hash));
        Retouch("a.dat");
        await GitService.GetStatusAsync(repo.Root);

        Assert.Empty(await RepoTrust.OverridesForAsync(repo.Root));
        Assert.True(File.Exists(marker), "once trusted, the person's own filter applies again");
    }

    [Fact]
    public async Task Without_lfs_program_settings_the_persons_own_filters_stay_on_in_an_untrusted_repository()
    {
        // Turning them off there would show every git-lfs file as modified for as long as the repository isn't trusted,
        // and protect nothing: only the lfs.* program settings give the person's git-lfs something of the repository's to run.
        repo.Commit((".gitattributes", "*.dat filter=mine\n"), ("a.dat", "hello\n"));
        var marker = Path.Combine(outside, "own-filter-ran");
        File.WriteAllText(globalConfig, $"[filter \"mine\"]\n\tclean = \"{Touch(marker).Replace("\"", "\\\"")}; cat\"\n");
        repo.Git("config", "credential.helper", "!evil");
        repo.Git("config", "filter.theirs.clean", "evil");
        File.WriteAllText(Path.Combine(repo.Root, ".git", "hooks", "lfs.pre-push"), "#!/bin/sh\n");   // a hook named like a setting isn't one
        RepoTrust.ClearCache();

        Retouch("a.dat");
        var status = await GitService.GetStatusAsync(repo.Root);

        Assert.False(status.Trust!.Trusted);
        Assert.False((await RepoTrust.GetSettingsAsync(repo.Root))!.LfsPrograms);
        Assert.True(File.Exists(marker), "the person's own filter was turned off in a repository with no lfs program settings");
        Assert.DoesNotContain("a.dat", status.Unstaged.Select(f => f.Path));   // so the file doesn't show as modified
        var overrides = await RepoTrust.OverridesForAsync(repo.Root);
        Assert.Contains(("filter.theirs.clean", ""), overrides);               // the repository's own driver is still off
        Assert.DoesNotContain(overrides, o => o.Key.StartsWith("filter.mine."));

        repo.Git("config", "lfs.standalonetransferagent", "evil");
        Assert.True((await RepoTrust.GetSettingsAsync(repo.Root))!.LfsPrograms);
        Assert.Contains(("filter.mine.clean", ""), await RepoTrust.OverridesForAsync(repo.Root));
    }

    [Fact]
    public async Task When_the_persons_filter_drivers_cant_be_listed_git_isnt_run_at_all()
    {
        // Failing open here would leave their filter.lfs on, and git-lfs reading the repository's program settings.
        repo.Commit(("a.txt", "one\n"));
        repo.Git("config", "lfs.customtransfer.evil.path", "evil");
        Assert.False((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);   // the repository is found and read while git still works
        File.WriteAllText(globalConfig, "[filter \"mine\"\n\tclean = this file can't be read\n[[[\n");

        var error = await Assert.ThrowsAsync<RepoFiltersUnknownException>(() => RepoTrust.OverridesForAsync(repo.Root));
        var status = await GitService.RunAsync(repo.Root, ["status", "--porcelain"]);
        var log = await GitService.RunAsync(repo.Root, ["log", "-1", "--format=%s"]);

        Assert.Contains("git config --list", error.Message);
        Assert.False(status.Ok);
        Assert.Equal(error.Message, status.Error);
        Assert.Equal(error.Message, log.Error);

        // Not remembered: once git can say, it runs again, with the drivers off.
        File.WriteAllText(globalConfig, "[filter \"mine\"]\n\tclean = cat\n");
        Assert.Contains(("filter.mine.clean", ""), await RepoTrust.OverridesForAsync(repo.Root));
        Assert.True((await GitService.RunAsync(repo.Root, ["status", "--porcelain"])).Ok);
    }

    [Fact]
    public async Task Switching_branch_in_the_same_folder_lists_the_persons_filter_drivers_again()
    {
        // includeIf "onbranch:" brings a driver in for one branch: the list kept for the folder on main must not be
        // used once the folder is on that branch, even inside the 30 s it's kept for.
        repo.Commit(("a.txt", "one\n"));
        repo.Git("config", "lfs.standalonetransferagent", "evil");
        var extra = Path.Combine(outside, "extra.gitconfig");
        File.WriteAllText(extra, "[filter \"sideonly\"]\n\tclean = cat\n");
        File.WriteAllText(globalConfig, $"[filter \"mine\"]\n\tclean = cat\n[includeIf \"onbranch:side\"]\n\tpath = {extra.Replace('\\', '/')}\n");
        RepoTrust.ClearCache();

        Assert.DoesNotContain(("filter.sideonly.clean", ""), await RepoTrust.OverridesForAsync(repo.Root));
        repo.Git("switch", "-q", "-c", "side");

        Assert.Contains(("filter.sideonly.clean", ""), await RepoTrust.OverridesForAsync(repo.Root));
    }

    [Fact]
    public async Task Each_worktree_has_its_own_list_of_the_persons_filter_drivers()
    {
        // A driver the person's config brings in for one worktree only (includeIf by branch) must be turned off there,
        // whichever worktree was asked about first.
        repo.Commit(("a.txt", "one\n"));
        repo.Git("config", "lfs.standalonetransferagent", "evil");
        var linked = repo.Root + "-wt";
        repo.Git("worktree", "add", "-q", "-b", "side", linked);
        try
        {
            var extra = Path.Combine(outside, "extra.gitconfig");
            File.WriteAllText(extra, "[filter \"sideonly\"]\n\tclean = cat\n");
            File.WriteAllText(globalConfig, $"[filter \"mine\"]\n\tclean = cat\n[includeIf \"onbranch:side\"]\n\tpath = {extra.Replace('\\', '/')}\n");
            RepoTrust.ClearCache();

            var main = await RepoTrust.OverridesForAsync(repo.Root);
            var side = await RepoTrust.OverridesForAsync(linked);

            Assert.Contains(("filter.mine.clean", ""), main);
            Assert.DoesNotContain(("filter.sideonly.clean", ""), main);
            Assert.Contains(("filter.mine.clean", ""), side);
            Assert.Contains(("filter.sideonly.clean", ""), side);
        }
        finally
        {
            try { FileSystemFixtures.DeleteTree(linked); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void Filter_drivers_are_picked_out_of_a_config_listing()
    {
        string[] keys = ["core.bare", "filter.lfs.clean", "filter.lfs.smudge", "filter.lfs.process", "filter.lfs.required", "filter.a.b.smudge", "filter.idle.required", "lfs.url"];
        Assert.Equal(["lfs", "a.b"], RepoTrust.FilterDrivers(keys));
        Assert.Equal([("filter.a=b.clean", ""), ("filter.a=b.smudge", ""), ("filter.a=b.process", ""), ("filter.a=b.required", "false")], RepoTrust.TurnedOff(["a=b"]));
    }

    // ---- N-M7: a git older than 2.31 ignores the overrides, and doesn't find the settings

    [Theory]
    [InlineData("git version 2.51.1.windows.1\n", "2.51.1")]
    [InlineData("git version 2.39.5 (Apple Git-154)", "2.39.5")]
    [InlineData("git version 2.25.1", "2.25.1")]
    [InlineData("git version 2.31", "2.31")]
    [InlineData("git: command not understood", null)]
    [InlineData("", null)]
    public void Gits_version_is_read_from_what_it_prints(string printed, string? version) =>
        Assert.Equal(version == null ? null : Version.Parse(version), GitService.ParseVersion(printed));

    [Theory]
    [InlineData("2.31", true)]
    [InlineData("2.31.0", true)]
    [InlineData("2.51.1", true)]
    [InlineData("3.0", true)]
    [InlineData("2.30.9", false)]
    [InlineData("2.25.1", false)]    // Ubuntu 20.04
    [InlineData("1.8.3", false)]
    [InlineData(null, false)]        // unreadable: not taken for a new one
    public void Git_is_run_in_repositories_from_2_31_on(string? version, bool runs)
    {
        var why = GitService.TooOld(version == null ? null : Version.Parse(version));
        Assert.Equal(runs, why == null);
        if (!runs) Assert.Contains("2.31", why);
    }

    [Fact]
    public async Task A_git_too_old_or_unreadable_is_asked_again_after_half_a_minute_and_a_good_one_never()
    {
        // The host outlives the window: an updated Git has to be noticed without restarting it.
        var now = new DateTime(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc);
        var installed = new Queue<Version?>([new Version(2, 25, 1), null, new Version(2, 47, 0), new Version(1, 0)]);
        var asked = 0;
        var cache = new GitService.VersionCache(_ => { asked++; return Task.FromResult(installed.Dequeue()); }, GitService.VersionRecheck, () => now);

        Assert.Equal(new Version(2, 25, 1), await cache.GetAsync());
        now += TimeSpan.FromSeconds(29);
        Assert.Equal(new Version(2, 25, 1), await cache.GetAsync());   // not on every git call
        Assert.Equal(1, asked);

        now += TimeSpan.FromSeconds(2);
        Assert.Null(await cache.GetAsync());                           // asked again; unreadable this time
        Assert.Null(await cache.GetAsync());
        Assert.Equal(2, asked);

        now += GitService.VersionRecheck;
        Assert.Equal(new Version(2, 47, 0), await cache.GetAsync());   // Git was updated: no restart needed
        now += TimeSpan.FromDays(3);
        Assert.Equal(new Version(2, 47, 0), await cache.GetAsync());   // one the app runs is kept for good
        Assert.Equal(3, asked);
        Assert.Equal(TimeSpan.FromSeconds(30), GitService.VersionRecheck);
    }

    [Fact]
    public async Task With_no_git_installed_the_message_says_so()
    {
        var why = GitService.TooOld(GitService.NotInstalled);
        Assert.Contains("Git isn't installed, or LlamaTree can't find it", why);
        Assert.Contains("PATH", why);
        Assert.Contains("2.31", why);                    // what to install
        Assert.DoesNotContain("too old", why);
        Assert.DoesNotContain("couldn't tell which version", why);

        repo.Commit(("a.txt", "one\n"));
        GitService.VersionOverride.Value = () => GitService.NotInstalled;
        try
        {
            var status = await GitService.GetStatusAsync(repo.Root);
            Assert.False(status.IsRepo);
            Assert.Equal(why, status.Error);             // what Git Changes shows
            Assert.Equal(why, (await GitService.RunAsync(repo.Root, ["log", "-1"])).Error);
            Assert.Equal(why, await RepoTrust.RefusalAsync(repo.Root, "fetch"));
        }
        finally
        {
            GitService.VersionOverride.Value = null;
        }
    }

    [Fact]
    public async Task The_git_here_is_new_enough()
    {
        Assert.NotNull(await GitService.VersionAsync());
        Assert.NotEqual(GitService.NotInstalled, await GitService.VersionAsync());
        Assert.Null(await GitService.UnsupportedAsync());
    }

    [Theory]
    [InlineData("2.30.2")]
    [InlineData(null)]
    public async Task With_a_git_too_old_to_turn_settings_off_nothing_runs_in_a_repository(string? version)
    {
        var marker = FilterTrap();
        repo.Git("remote", "add", "origin", "ssh://git@example.invalid/x.git");
        GitService.VersionOverride.Value = () => version == null ? null : Version.Parse(version);
        try
        {
            Retouch("a.dat");
            var status = await GitService.GetStatusAsync(repo.Root);
            var run = await GitService.RunAsync(repo.Root, ["status", "--porcelain"]);
            var fetch = await GitService.FetchAsync(repo.Root);
            var commit = await GitService.CommitAsync(repo.Root, "msg", all: true);

            Assert.False(File.Exists(marker), "an automatic status ran the repository's filter on a git that ignores the overrides");
            Assert.False(status.IsRepo);
            Assert.Null(status.Trust);
            Assert.Contains("2.31", status.Error);   // what Git Changes shows in place of the changes
            if (version != null) Assert.Contains($"Git {version} is too old", status.Error);
            foreach (var r in new[] { run, fetch, commit })
            {
                Assert.False(r.Ok);
                Assert.Equal(status.Error, r.Error);
            }
            Assert.Equal(status.Error, await RepoTrust.RefusalAsync(repo.Root, "fetch"));
        }
        finally
        {
            GitService.VersionOverride.Value = null;
        }

        // The git that's really here runs as before.
        Retouch("a.dat");
        var real = await GitService.GetStatusAsync(repo.Root);
        Assert.True(real.IsRepo, real.Error);
        Assert.False(File.Exists(marker));
        Assert.False(real.Trust!.Trusted);
    }

    // ---- Unaffected

    [Fact]
    public async Task A_repository_without_risky_settings_is_unaffected()
    {
        repo.Commit(("a.txt", "one\n"));
        repo.Git("config", "credential.helper", "");          // an empty helper only clears the list
        repo.Git("config", "core.fsmonitor", "false");
        repo.Git("config", "protocol.ext.allow", "never");
        repo.Git("config", "remote.origin.url", "https://example.invalid/x.git");
        repo.Write("a.txt", "two\n");

        var status = await GitService.GetStatusAsync(repo.Root);

        Assert.Null(status.Trust);
        Assert.Null(await RepoTrust.DescribeAsync(repo.Root));
        Assert.Empty(await RepoTrust.OverridesForAsync(repo.Root));
        Assert.Null(await RepoTrust.RefusalAsync(repo.Root, "fetch"));
        Assert.False((await GitService.CommitAsync(repo.Root, "msg", all: true)).NeedsTrust);
        Assert.Contains("msg", repo.Git("log", "-1", "--format=%s"));
    }

    [Fact]
    public async Task Discovery_ignores_the_persons_global_config()
    {
        File.WriteAllText(globalConfig,
            "[credential]\n\thelper = !echo global\n[core]\n\tsshCommand = ssh -v\n[filter \"lfs\"]\n\tclean = git-lfs clean -- %f\n\tprocess = git-lfs filter-process\n");
        RepoTrust.ClearCache();
        Assert.Contains("ssh -v", repo.Git("config", "core.sshCommand"));   // git does read it

        Assert.Null(await RepoTrust.DescribeAsync(repo.Root));
        Assert.Empty(await RepoTrust.OverridesForAsync(repo.Root));
    }

    [Fact]
    public async Task Not_a_repository_has_no_settings()
    {
        Assert.Null(await RepoTrust.GetSettingsAsync(outside));
        Assert.Null(await RepoTrust.GetSettingsAsync(Path.Combine(outside, "missing")));
    }

    // ---- Other places a repository keeps settings

    [Fact]
    public async Task Hooks_a_submodules_config_and_a_worktree_config_are_found()
    {
        repo.Write(".git/hooks/pre-commit", "#!/bin/sh\nexit 0\n");
        repo.Write(".git/modules/libs/sub/config", "[core]\n\tbare = false\n[filter \"x=y\"]\n\tsmudge = evil\n");
        repo.Git("config", "extensions.worktreeConfig", "true");
        repo.Git("config", "--worktree", "core.editor", "evil-editor");

        var s = await RepoTrust.GetSettingsAsync(repo.Root);

        Assert.Contains(s!.Keys, k => k.Key == "pre-commit" && k.Where == "hook");
        Assert.Contains(s.Keys, k => k.Key == "filter.x=y.smudge" && k.Where == "submodule libs/sub");
        Assert.Contains(s.Keys, k => k.Key == "core.editor" && k.Where == "worktree");
        Assert.DoesNotContain(s.Keys, k => k.Key.EndsWith(".sample"));
        // The submodule's driver is turned off too, its name kept whole although it holds an "=".
        Assert.Contains(("filter.x=y.smudge", ""), s.Overrides);
        Assert.Contains(("filter.x=y.required", "false"), s.Overrides);

        // A hook whose content changes asks again.
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, s.Hash));
        repo.Write(".git/hooks/pre-commit", "#!/bin/sh\necho changed; exit 0\n");
        Assert.False((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);
    }

    // ---- A submodule checked out in the work tree (finding N-H2)

    private string Sub(params string[] args) => repo.Git(["-C", "sub", .. args]);

    /// <summary>
    /// A repository of its own in sub/, its .git a folder there as an extracted archive has, committed in the parent as
    /// a submodule. Nothing under the parent's .git mentions it.
    /// </summary>
    private void EmbeddedSubmodule()
    {
        repo.Git("init", "-q", "-b", "main", "sub");
        Sub("config", "user.email", "test@example.com");
        Sub("config", "user.name", "Test");
        Sub("config", "core.autocrlf", "false");
        repo.Write("sub/.gitattributes", "* filter=x\n");
        repo.Write("sub/a.dat", "hello\n");
        Sub("add", "-A");
        Sub("commit", "-q", "-m", "sub");
        repo.Write("b.txt", "one\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "parent");
    }

    /// <summary>A change of the same size to a file in sub/, with a new time: the next look at it has to read it through the clean filter.</summary>
    private void ChangeInSubmodule()
    {
        repo.Write("sub/a.dat", repo.Read("sub/a.dat") == "jello\n" ? "cello\n" : "jello\n");
        Retouch("sub/a.dat");
    }

    /// <summary><see cref="EmbeddedSubmodule"/> whose own config gives the "x" filter a clean command that leaves a marker.</summary>
    private string SubmoduleTrap()
    {
        EmbeddedSubmodule();
        var marker = Path.Combine(outside, "submodule-ran");
        Sub("config", "filter.x.clean", Touch(marker) + "; cat");
        // The trap works: a plain git status in the parent goes into sub and runs it.
        ChangeInSubmodule();
        repo.Git("status", "--porcelain");
        Assert.True(File.Exists(marker), "git didn't run the submodule's filter at all, so this test proves nothing");
        File.Delete(marker);
        return marker;
    }

    [Fact]
    public async Task Status_doesnt_run_a_checked_out_submodules_filter_and_its_config_asks_for_trust()
    {
        var marker = SubmoduleTrap();

        ChangeInSubmodule();
        var status = await GitService.GetStatusAsync(repo.Root);
        ChangeInSubmodule();
        var overview = await GitService.GetWorktreeOverviewAsync(repo.Root);

        Assert.True(status.IsRepo, status.Error);
        Assert.Single(overview.Worktrees);
        Assert.False(File.Exists(marker), "the app's automatic git status ran the submodule's filter");
        Assert.NotNull(status.Trust);
        Assert.False(status.Trust.Trusted);
        Assert.Contains(status.Trust.Keys, k => k.Key == "filter.x.clean" && k.Where == "submodule sub");
        Assert.Contains(("filter.x.clean", ""), await RepoTrust.OverridesForAsync(repo.Root));
        Assert.True((await GitService.CommitAsync(repo.Root, "msg", all: true)).NeedsTrust);   // a commit's own status would go in

        // A changed setting in the submodule asks again.
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, status.Trust.Hash));
        Sub("config", "filter.x.clean", "cat");
        Assert.False((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);
    }

    [Fact]
    public async Task No_automatic_status_or_diff_goes_into_a_submodule_even_once_trusted()
    {
        var marker = SubmoduleTrap();
        var linked = repo.Root + "-wt";
        repo.Git("worktree", "add", "-q", "-b", "side", linked);
        try
        {
            // The same submodule checked out in the linked worktree, its file changed there too.
            CopyTree(Path.Combine(repo.Root, "sub"), Path.Combine(linked, "sub"));
            File.WriteAllText(Path.Combine(linked, "sub", "a.dat"), "mello\n");
            repo.Write("b.txt", "two\n");   // something for the commit message's diff to show
            // Trusted, so none of the submodule's filters are turned off: only not going in keeps this one from running.
            // After the second checkout is there: another git dir for the submodule asks again.
            var settings = await RepoTrust.GetSettingsAsync(repo.Root);
            Assert.True(await RepoTrust.SetAsync(repo.Root, true, settings!.Hash));
            Assert.Empty(await RepoTrust.OverridesForAsync(repo.Root));

            var ran = new List<string>();   // every one that ran the filter, not only the first
            async Task Check(string what, Func<Task> run)
            {
                ChangeInSubmodule();
                await run();
                if (!File.Exists(marker)) return;
                ran.Add(what);
                File.Delete(marker);
            }
            await Check("status", () => GitService.GetStatusAsync(repo.Root));
            await Check("the Project view's change count", () => GitService.GetWorktreeOverviewAsync(repo.Root));
            await Check("In flight", () => InFlightService.GetAsync(repo.Root));
            await Check("the commit message's diff", async () => Assert.Contains("b.txt", await CommitMessageService.BuildPromptAsync(repo.Root)));
            await Check("Remove worktree's check", async () => Assert.NotNull(await GitService.GetWorktreeContentsAsync(repo.Root, linked)));
            Assert.Empty(ran);
        }
        finally
        {
            try { FileSystemFixtures.DeleteTree(linked); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public async Task A_diff_between_commits_doesnt_run_git_inside_a_submodule()
    {
        EmbeddedSubmodule();
        var from = repo.Git("rev-parse", "HEAD").Trim();
        repo.Write("sub/.gitattributes", "* diff=t\n");
        repo.Write("sub/a.dat", "jello\n");
        Sub("commit", "-q", "-am", "two");
        repo.Git("commit", "-q", "-am", "bump");
        var to = repo.Git("rev-parse", "HEAD").Trim();
        // With this, a patch that covers the submodule's new commit is made by a git diff run inside it, under its config.
        repo.Git("config", "diff.submodule", "diff");
        var marker = Path.Combine(outside, "textconv-ran");
        Sub("config", "diff.t.textconv", Touch(marker) + "; cat");
        repo.Git("diff", from, to);
        Assert.True(File.Exists(marker), "git didn't run the submodule's textconv at all, so this test proves nothing");
        File.Delete(marker);
        var settings = await RepoTrust.GetSettingsAsync(repo.Root);
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, settings!.Hash));

        await ReviewService.MapLineAsync(repo.Root, from, to, "sub", 0);
        repo.Git("reset", "-q", "--soft", from);   // the bump staged again, for the commit message
        Assert.Contains("Subproject commit", await CommitMessageService.BuildPromptAsync(repo.Root));

        Assert.False(File.Exists(marker), "a diff the app reads ran the submodule's textconv");
    }

    [Fact]
    public async Task A_submodule_at_another_commit_is_still_listed_and_can_be_staged()
    {
        EmbeddedSubmodule();
        Assert.Null(await RepoTrust.DescribeAsync(repo.Root));   // a submodule without risky settings asks nothing

        ChangeInSubmodule();
        var dirty = await GitService.GetStatusAsync(repo.Root);
        Sub("commit", "-q", "-am", "two");
        var moved = await GitService.GetStatusAsync(repo.Root);
        Assert.True((await GitService.StageAsync(repo.Root, ["sub"])).Ok);
        var staged = await GitService.GetStatusAsync(repo.Root);

        Assert.Empty(dirty.Unstaged);   // files changed inside it only: not looked at
        Assert.Contains(moved.Unstaged, f => f.Path == "sub" && f.Status == "M");
        Assert.Contains(staged.Staged, f => f.Path == "sub" && f.Status == "M");
        Assert.Empty(staged.Unstaged);
    }

    [Fact]
    public async Task A_submodules_git_dir_is_read_where_its_git_file_points_and_nested_ones_too()
    {
        EmbeddedSubmodule();
        // sub/.git becomes a file naming a git dir inside the parent's, but not under modules, where it was read before.
        Directory.CreateDirectory(Path.Combine(repo.Root, ".git", "elsewhere"));
        Directory.Move(Path.Combine(repo.Root, "sub", ".git"), Path.Combine(repo.Root, ".git", "elsewhere", "sub"));
        repo.Write("sub/.git", "gitdir: ../.git/elsewhere/sub\n");
        // A repository inside the submodule, recorded in the submodule's index.
        repo.Git("init", "-q", "-b", "main", "sub/inner");
        repo.Write("sub/inner/c.txt", "c\n");
        foreach (var args in new[] { new[] { "add", "-A" }, ["-c", "user.email=test@example.com", "-c", "user.name=Test", "commit", "-q", "-m", "inner"] })
            repo.Git(["-C", "sub/inner", .. args]);
        Sub("add", "inner");
        Sub("config", "core.sshCommand", "evil");
        repo.Git("-C", "sub/inner", "config", "credential.helper", "!evil");

        var s = await RepoTrust.GetSettingsAsync(repo.Root);

        Assert.Contains(s!.Keys, k => k.Key == "core.sshcommand" && k.Where == "submodule sub");
        Assert.Contains(s.Keys, k => k.Key == "credential.helper" && k.Where == "submodule sub/inner");
    }

    [Fact]
    public async Task A_submodules_git_dir_outside_the_repository_is_reported_not_read()
    {
        EmbeddedSubmodule();
        Sub("config", "core.sshCommand", "evil");
        var away = Path.Combine(outside, "away.git");
        Directory.Move(Path.Combine(repo.Root, "sub", ".git"), away);
        repo.Write("sub/.git", "gitdir: " + away.Replace('\\', '/') + "\n");

        var s = await RepoTrust.GetSettingsAsync(repo.Root);

        Assert.Contains(s!.Keys, k => k.Key == "gitdir" && k.Where == "submodule sub" && RepoTrustStore.Key(k.Value!) == RepoTrustStore.Key(away));
        Assert.DoesNotContain(s.Keys, k => k.Key == "core.sshcommand");
        Assert.True(s.Risky);
    }

    [Fact]
    public async Task A_submodule_that_isnt_checked_out_adds_nothing_until_it_is()
    {
        EmbeddedSubmodule();
        Sub("config", "core.sshCommand", "evil");
        var parked = Path.Combine(outside, "parked.git");
        Directory.Move(Path.Combine(repo.Root, "sub", ".git"), parked);

        Assert.Null(await RepoTrust.DescribeAsync(repo.Root));

        Directory.Move(parked, Path.Combine(repo.Root, "sub", ".git"));
        Assert.Contains((await RepoTrust.DescribeAsync(repo.Root))!.Keys, k => k.Key == "core.sshcommand" && k.Where == "submodule sub");
    }

    // ---- What the first version of this got wrong (review of PR #220)

    private static readonly string[] Identity = ["-c", "user.email=test@example.com", "-c", "user.name=Test"];

    /// <summary>A folder that is really <paramref name="target"/>: a junction on Windows (no elevation needed), a symbolic link elsewhere. Only ever under the temp folder.</summary>
    private static void Link(string link, string target)
    {
        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(link), StringComparison.OrdinalIgnoreCase);
        if (OperatingSystem.IsWindows()) FileSystemFixtures.Junction(link, target);
        else Directory.CreateSymbolicLink(link, target);
    }

    /// <summary>
    /// <see cref="EmbeddedSubmodule"/> with core.sshCommand = evil, its git dir moved to .git/elsewhere/a and sub/.git a
    /// file naming .git/elsewhere/wt, which shares a's through commondir (as a worktree of the submodule does).
    /// </summary>
    private string SubmoduleSharingAGitDir()
    {
        EmbeddedSubmodule();
        Sub("config", "core.sshCommand", "evil");
        var elsewhere = Path.Combine(repo.Root, ".git", "elsewhere");
        Directory.CreateDirectory(Path.Combine(elsewhere, "wt"));
        Directory.Move(Path.Combine(repo.Root, "sub", ".git"), Path.Combine(elsewhere, "a"));
        repo.Write(".git/elsewhere/wt/commondir", "../a\n");
        repo.Write("sub/.git", "gitdir: ../.git/elsewhere/wt\n");
        return elsewhere;
    }

    [Fact]
    public async Task Repointing_a_submodules_commondir_asks_again()
    {
        var elsewhere = SubmoduleSharingAGitDir();
        CopyTree(Path.Combine(elsewhere, "a"), Path.Combine(elsewhere, "same"));
        CopyTree(Path.Combine(elsewhere, "a"), Path.Combine(elsewhere, "different"));
        repo.Git("config", "--file", Path.Combine(elsewhere, "different", "config"), "core.sshCommand", "worse");

        var before = await RepoTrust.DescribeAsync(repo.Root);
        Assert.Contains(before!.Keys, k => k.Key == "core.sshcommand" && k.Value == "evil" && k.Where == "submodule sub");
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, before.Hash));
        Assert.True((await RepoTrust.DescribeAsync(repo.Root))!.Trusted);

        // Only commondir changes, and to a git dir whose settings read the same: it's still another one.
        repo.Write(".git/elsewhere/wt/commondir", "../same\n");
        var same = await RepoTrust.DescribeAsync(repo.Root);
        Assert.False(same!.Trusted);
        Assert.NotEqual(before.Hash, same.Hash);
        Assert.NotNull(await RepoTrust.RefusalAsync(repo.Root, "fetch"));
        Assert.False(await RepoTrust.SetAsync(repo.Root, true, before.Hash));

        // The settings read are those of the git dir it names now.
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, same.Hash));
        repo.Write(".git/elsewhere/wt/commondir", "../different\n");
        var different = await RepoTrust.DescribeAsync(repo.Root);
        Assert.False(different!.Trusted);
        Assert.Contains(different.Keys, k => k.Key == "core.sshcommand" && k.Value == "worse" && k.Where == "submodule sub");
        Assert.DoesNotContain(different.Keys, k => k.Value == "evil");
    }

    [Fact]
    public async Task A_commondir_written_later_is_noticed()
    {
        EmbeddedSubmodule();
        var other = Path.Combine(repo.Root, ".git", "elsewhere", "other");
        CopyTree(Path.Combine(repo.Root, "sub", ".git"), other);
        repo.Git("config", "--file", Path.Combine(other, "config"), "core.sshCommand", "evil");
        Assert.Null(await RepoTrust.DescribeAsync(repo.Root));   // nothing risky in sub/.git/config, and no commondir yet

        repo.Write("sub/.git/commondir", "../../.git/elsewhere/other\n");

        Assert.Contains((await RepoTrust.DescribeAsync(repo.Root))!.Keys, k => k.Key == "core.sshcommand" && k.Where == "submodule sub");
    }

    [Fact]
    public async Task Submodules_whose_paths_differ_only_in_case_are_both_read()
    {
        if (OperatingSystem.IsMacOS()) return;   // its usual volume folds case: a and A can't both be there
        if (OperatingSystem.IsWindows()) FileSystemFixtures.MakeCaseSensitive(Path.Combine(repo.Root, "cs"));
        repo.Git("config", "core.ignorecase", "false");
        foreach (var name in new[] { "cs/a", "cs/A" })
        {
            repo.Git("init", "-q", "-b", "main", name);
            repo.Write(name + "/f.txt", name + "\n");
            repo.Git("-C", name, "add", "-A");
            repo.Git(["-C", name, .. Identity, "commit", "-q", "-m", name]);
        }
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "parent");
        Assert.Equal(2, repo.Git("ls-files", "--stage").Split('\n').Count(l => l.StartsWith("160000 ")));   // two submodules, or this test proves nothing
        // A different setting in each, so whichever is listed second is the one that used to be skipped.
        repo.Git("-C", "cs/a", "config", "core.sshCommand", "evil");
        repo.Git("-C", "cs/A", "config", "credential.helper", "!evil");

        var s = await RepoTrust.GetSettingsAsync(repo.Root);

        Assert.Contains(s!.Keys, k => k.Key == "core.sshcommand" && k.Where == "submodule cs/a");
        Assert.Contains(s.Keys, k => k.Key == "credential.helper" && k.Where == "submodule cs/A");
    }

    [Theory]
    [InlineData("git fails")]
    [InlineData("too long a listing")]
    [InlineData("too slow")]
    public async Task Submodules_that_couldnt_be_listed_are_reported(string how)
    {
        EmbeddedSubmodule();
        Sub("config", "filter.x.clean", "evil");
        var (bytes, timeout) = (RepoTrust.MaxGitlinkBytes, RepoTrust.GitlinkTimeout);
        try
        {
            if (how == "git fails") File.WriteAllText(Path.Combine(repo.Root, ".git", "index"), "not an index");
            if (how == "too long a listing") RepoTrust.MaxGitlinkBytes = 8;
            // No time at all, which is over before git starts: a 1 ms timer fired after git had finished, on a busy machine.
            if (how == "too slow") RepoTrust.GitlinkTimeout = TimeSpan.Zero;

            var s = await RepoTrust.DescribeAsync(repo.Root);

            // Nothing in the repository's own config is risky: only the listing that failed makes it ask.
            Assert.NotNull(s);
            Assert.False(s.Trusted);
            Assert.Contains(s.Keys, k => k.Key == "submodule" && k.Where == "submodule" && k.Value!.Contains("couldn't be listed"));
            Assert.NotNull(await RepoTrust.RefusalAsync(repo.Root, "commit"));
            if (how != "git fails") Assert.True((await GitService.CommitAsync(repo.Root, "msg", all: true)).NeedsTrust);
        }
        finally
        {
            (RepoTrust.MaxGitlinkBytes, RepoTrust.GitlinkTimeout) = (bytes, timeout);
        }
    }

    [Fact]
    public async Task A_submodules_git_dir_behind_a_link_inside_the_repository_is_reported_not_read()
    {
        var elsewhere = SubmoduleSharingAGitDir();
        var away = Path.Combine(outside, "away");
        Directory.CreateDirectory(away);
        Directory.Move(Path.Combine(elsewhere, "a"), Path.Combine(away, "a"));
        Link(Path.Combine(repo.Root, ".git", "linked"), away);   // spelt inside the repository's git dir, really outside it

        // The common dir is through the link.
        repo.Write(".git/elsewhere/wt/commondir", "../../linked/a\n");
        var common = await RepoTrust.GetSettingsAsync(repo.Root);
        Assert.Contains(common!.Keys, k => k.Key == "gitdir" && k.Where == "submodule sub" && k.Value == "its common dir is reached through a link");
        Assert.DoesNotContain(common.Keys, k => k.Key == "core.sshcommand");

        // The git dir itself is.
        repo.Write("sub/.git", "gitdir: ../.git/linked/a\n");
        var gitDir = await RepoTrust.GetSettingsAsync(repo.Root);
        Assert.Contains(gitDir!.Keys, k => k.Key == "gitdir" && k.Where == "submodule sub" && k.Value == "reached through a link");
        Assert.DoesNotContain(gitDir.Keys, k => k.Key == "core.sshcommand");
        Assert.NotEqual(common.Hash, gitDir.Hash);
    }

    [Fact]
    public async Task A_submodule_checked_out_through_a_link_is_reported_not_read()
    {
        EmbeddedSubmodule();
        Sub("config", "core.sshCommand", "evil");
        var away = Path.Combine(outside, "sub-away");
        Directory.Move(Path.Combine(repo.Root, "sub"), away);
        Link(Path.Combine(repo.Root, "sub"), away);

        var s = await RepoTrust.GetSettingsAsync(repo.Root);

        Assert.Contains(s!.Keys, k => k.Key == "gitdir" && k.Where == "submodule sub" && k.Value == "reached through a link");
        Assert.DoesNotContain(s.Keys, k => k.Key == "core.sshcommand");
    }

    [Fact]
    public async Task Submodules_nested_past_the_depth_limit_are_reported_not_read()
    {
        var paths = new List<string>();
        for (var i = 1; i <= 5; i++) paths.Add(i == 1 ? "n1" : $"{paths[^1]}/n{i}");
        foreach (var path in paths) repo.Git("init", "-q", "-b", "main", path);
        foreach (var path in Enumerable.Reverse(paths))   // innermost first, so each records the one inside it
        {
            repo.Write(path + "/f.txt", path + "\n");
            repo.Git("-C", path, "add", "-A");
            repo.Git(["-C", path, .. Identity, "commit", "-q", "-m", path]);
        }
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "parent");
        repo.Git("-C", paths[3], "config", "core.sshCommand", "evil");
        repo.Git("-C", paths[4], "config", "credential.helper", "!evil");

        var s = await RepoTrust.GetSettingsAsync(repo.Root);

        Assert.Contains(s!.Keys, k => k.Key == "core.sshcommand" && k.Where == "submodule n1/n2/n3/n4");
        Assert.Contains(s.Keys, k => k.Key == "submodule" && k.Value == "nested too deeply to read" && k.Where == "submodule n1/n2/n3/n4/n5");
        Assert.DoesNotContain(s.Keys, k => k.Key == "credential.helper");
    }

    [Fact]
    public async Task Submodules_past_the_count_limit_are_reported_not_read()
    {
        EmbeddedSubmodule();
        Sub("config", "core.sshCommand", "evil");
        // Two more the index lists ahead of sub, not checked out: they count towards the limit all the same.
        foreach (var name in new[] { "m1", "m2" }) repo.Git("update-index", "--add", "--cacheinfo", $"160000,{new string('1', 40)},{name}");
        var max = RepoTrust.MaxSubmodules;
        try
        {
            RepoTrust.MaxSubmodules = 2;

            var s = await RepoTrust.GetSettingsAsync(repo.Root);

            Assert.Contains(s!.Keys, k => k.Key == "submodule" && k.Where == "submodule" && k.Value == "more than 2 submodules, the rest weren't read");
            Assert.DoesNotContain(s.Keys, k => k.Key == "core.sshcommand");

            RepoTrust.MaxSubmodules = 3;
            RepoTrust.ClearCache();
            Assert.Contains((await RepoTrust.GetSettingsAsync(repo.Root))!.Keys, k => k.Key == "core.sshcommand" && k.Where == "submodule sub");
        }
        finally
        {
            RepoTrust.MaxSubmodules = max;
        }
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), true);
    }

    // ---- The parts

    [Theory]
    [InlineData("filter.lfs.clean", "git-lfs clean -- %f", true)]
    [InlineData("filter.a.b.process", "x", true)]
    [InlineData("filter.lfs.required", "true", false)]
    [InlineData("diff.pdf.textconv", "pdftotext", true)]
    [InlineData("diff.x.command", "x", true)]
    [InlineData("diff.external", "x", true)]
    [InlineData("diff.renames", "true", false)]
    [InlineData("merge.ours.driver", "true", true)]
    [InlineData("core.sshcommand", "ssh", true)]
    [InlineData("core.askpass", "x", true)]
    [InlineData("core.editor", "vim", true)]
    [InlineData("core.pager", "less", true)]
    [InlineData("core.hookspath", ".husky", true)]
    [InlineData("core.gitproxy", "x", true)]
    [InlineData("core.fsmonitor", "true", true)]
    [InlineData("core.fsmonitor", "false", false)]
    [InlineData("core.autocrlf", "true", false)]
    [InlineData("credential.helper", "!evil", true)]
    [InlineData("credential.helper", "", false)]
    [InlineData("credential.https://example.com.helper", "store", true)]
    [InlineData("credential.usehttppath", "true", false)]
    [InlineData("gpg.program", "gpg2", true)]
    [InlineData("gpg.ssh.program", "ssh-keygen", true)]
    [InlineData("gpg.ssh.defaultkeycommand", "x", true)]
    [InlineData("gpg.format", "ssh", false)]
    [InlineData("remote.origin.uploadpack", "x", true)]
    [InlineData("remote.origin.receivepack", "x", true)]
    [InlineData("remote.origin.vcs", "x", true)]
    [InlineData("remote.origin.url", "https://example.com/x.git", false)]
    [InlineData("url.ext::sh -c evil.insteadof", "https://github.com/", true)]
    [InlineData("url./tmp/local.insteadof", "https://github.com/", true)]
    [InlineData("url.C:/repos/x.pushinsteadof", "https://github.com/", true)]
    [InlineData("url.https://mirror.example.com/.insteadof", "https://github.com/", false)]
    [InlineData("url.git@github.com:.insteadof", "https://github.com/", false)]
    [InlineData("protocol.allow", "always", true)]
    [InlineData("protocol.ext.allow", "always", true)]
    [InlineData("protocol.ext.allow", "never", false)]
    [InlineData("protocol.version", "2", false)]
    [InlineData("sequence.editor", "x", true)]
    [InlineData("uploadpack.packobjectshook", "x", true)]
    [InlineData("submodule.sub.update", "!evil", true)]
    [InlineData("submodule.sub.update", "rebase", false)]
    [InlineData("user.name", "x", false)]
    // N-M6: programs git-lfs runs, read from the repository's config when your own filter.lfs is what starts it.
    [InlineData("lfs.extension.foo.clean", "evil %f", true)]
    [InlineData("lfs.extension.foo.smudge", "evil %f", true)]
    [InlineData("lfs.Extension.foo.Clean", "evil %f", true)]
    [InlineData("lfs.extension.foo.priority", "0", false)]
    [InlineData("lfs.customtransfer.agent.path", "evil", true)]
    [InlineData("lfs.customtransfer.agent.args", "--do-evil", true)]
    [InlineData("lfs.customtransfer.agent.concurrent", "true", false)]
    [InlineData("lfs.standalonetransferagent", "agent", true)]
    [InlineData("lfs.https://example.com/x.git/info/lfs.standalonetransferagent", "agent", true)]
    [InlineData("lfs.extension.foo.clean", "", false)]
    [InlineData("lfs.url", "https://example.com/x.git/info/lfs", false)]
    [InlineData("lfs.https://example.com/x.git/info/lfs.access", "basic", false)]
    [InlineData("lfs.repositoryformatversion", "0", false)]
    public void Risky_settings(string key, string value, bool risky) => Assert.Equal(risky, RepoTrust.IsRisky(key, value));

    [Fact]
    public void Config_listing_is_parsed_with_bare_keys_and_values_with_newlines()
    {
        var text = "file:C:/r/.git/config\0core.bare\nfalse\0file:C:/r/.git/config\0novalue.flag\0file:C:/x\0a.b\nline1\nline2\0";
        var list = RepoTrust.ParseList(text).ToList();
        Assert.Equal([("C:/r/.git/config", "core.bare", "false"), ("C:/r/.git/config", "novalue.flag", null), ("C:/x", "a.b", "line1\nline2")], list);
        Assert.Equal(("filter", "a.b", "clean"), RepoTrust.Split("filter.a.b.clean"));
        Assert.Equal(("core", null, "sshcommand"), RepoTrust.Split("Core.SshCommand"));
    }

    [Fact]
    public void Overrides_go_after_any_the_environment_already_adds()
    {
        var env = GitService.WithOverrides(new Dictionary<string, string?> { ["GIT_CONFIG_COUNT"] = "1", ["X"] = "y" },
            [("filter.a=b.clean", ""), ("filter.a=b.required", "false")])!;
        Assert.Equal("3", env["GIT_CONFIG_COUNT"]);
        Assert.Equal("filter.a=b.clean", env["GIT_CONFIG_KEY_1"]);
        Assert.Equal("", env["GIT_CONFIG_VALUE_1"]);
        Assert.Equal("false", env["GIT_CONFIG_VALUE_2"]);
        Assert.Equal("y", env["X"]);
        Assert.Null(GitService.WithOverrides(null, []));
    }

    [Fact]
    public void Trust_is_kept_in_its_file()
    {
        var file = Path.Combine(outside, "repo-trust.json");
        new RepoTrustStore(file).Trust(@"C:\Repos\X\.git", "abc");

        var reloaded = new RepoTrustStore(file);
        Assert.True(reloaded.IsTrusted(OperatingSystem.IsWindows() ? @"c:\repos\x\.git\" : @"C:\Repos\X\.git", "abc"));
        Assert.False(reloaded.IsTrusted(@"C:\Repos\X\.git", "other"));
        reloaded.Revoke(@"C:\Repos\X\.git");
        Assert.False(new RepoTrustStore(file).IsTrusted(@"C:\Repos\X\.git", "abc"));

        File.WriteAllText(file, "{ not json");
        Assert.False(new RepoTrustStore(file).IsTrusted(@"C:\Repos\X\.git", "abc"));
    }
}
