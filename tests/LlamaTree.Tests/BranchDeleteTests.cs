using LlamaTree.Git;
using LlamaTree.Platform;

namespace LlamaTree.Tests;

/// <summary>
/// Delete branch: any local branch, merged or not, with what would be lost; its copy on the remote when asked; and a
/// branch that's only on the remote. In the non-parallel collection because these change the trust store for the process.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class BranchDeleteTests : IDisposable
{
    private readonly TempRepo repo = new();
    private readonly string worktree = Path.Combine(Path.GetTempPath(), "ct-delete-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly RepoTrustStore previousStore = RepoTrust.Store;
    private string? bare;
    private string? team;

    public BranchDeleteTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        repo.Commit(("app.js", "one\n"));
        Branch("merged", ("merged.txt", "merged\n"));
        repo.Git("merge", "-q", "--no-ff", "-m", "merge merged", "merged");
        Branch("unmerged", ("a.txt", "a\n"), ("b.txt", "b\n"));
    }

    public void Dispose()
    {
        try { repo.Git("worktree", "remove", "--force", worktree); } catch (InvalidOperationException) { }
        repo.Dispose();
        if (bare != null) FileSystemFixtures.DeleteTree(bare);
        if (team != null) FileSystemFixtures.DeleteTree(team);
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
    }

    /// <summary>A branch off main with one commit per file given.</summary>
    private void Branch(string name, params (string Path, string Content)[] files)
    {
        repo.Git("checkout", "-q", "-b", name, "main");
        foreach (var f in files) repo.Commit(f);
        repo.Git("checkout", "-q", "main");
    }

    private bool HasRef(string fullName)
    {
        try { repo.Git("rev-parse", "--verify", "--quiet", fullName); return true; }
        catch (InvalidOperationException) { return false; }
    }

    private bool OnOrigin(string branch) => OnRemote(bare!, branch);

    private bool OnRemote(string gitDir, string branch)
    {
        try { repo.Git("--git-dir", gitDir, "rev-parse", "--verify", "--quiet", "refs/heads/" + branch); return true; }
        catch (InvalidOperationException) { return false; }
    }

    private bool HasReflog(string fullName)
    {
        try { repo.Git("reflog", "exists", fullName); return true; }
        catch (InvalidOperationException) { return false; }
    }

    private string Settings(string branch)
    {
        try { return repo.Git("config", "--get-regexp", $@"^branch\.{branch}\."); }
        catch (InvalidOperationException) { return ""; }   // none
    }

    /// <summary>
    /// A second bare repository as a remote named origin/team, beside origin: git keeps its branch x under
    /// refs/remotes/origin/team/x, where origin's branch team/x is kept too. Set in the config directly, as an older git
    /// or an editor would have: "git remote add" refuses the name nowadays.
    /// </summary>
    private void AddTeamRemote()
    {
        team = Path.Combine(Path.GetTempPath(), "ct-team-" + Guid.NewGuid().ToString("N")[..8]);
        repo.Git("init", "-q", "--bare", team);
        repo.Git("config", "remote.origin/team.url", team);
        repo.Git("config", "remote.origin/team.fetch", "+refs/heads/*:refs/remotes/origin/team/*");
    }

    /// <summary>A bare repository as origin, with main and the given branches pushed and tracked.</summary>
    private void AddOrigin(params string[] branches)
    {
        bare = Path.Combine(Path.GetTempPath(), "ct-origin-" + Guid.NewGuid().ToString("N")[..8]);
        repo.Git("init", "-q", "--bare", bare);
        repo.Git("remote", "add", "origin", bare);
        repo.Git(["push", "-q", "-u", "origin", "main", .. branches]);
    }

    /// <summary>What the page sends back with "also delete on remote" ticked: the remote branch the dialog named.</summary>
    private static RemoteBranchTarget? Shown(BranchDeleteInfo info) =>
        info.Remote == null ? null : new RemoteBranchTarget(info.Remote, "refs/heads/" + info.RemoteBranch, info.RemoteTip!);

    /// <summary>What the page sends back for a branch that's only on the remote: the remote and branch the dialog named.</summary>
    private static RemoteBranchTarget Shown(RemoteBranchDeleteInfo info) => new(info.Remote!, "refs/heads/" + info.Branch, info.Tip!);

    [Fact]
    public async Task A_merged_branch_loses_nothing_and_is_deleted()
    {
        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "merged");
        Assert.True(info.Exists);
        Assert.Equal(("main", true, false, 0), (info.BaseBranch, info.Merged, info.IsBase, info.Lost));
        Assert.Null(info.Worktree);
        Assert.Null(info.Remote);

        var result = await GitService.DeleteBranchAsync(repo.Root, "merged", deleteRemote: true, info.Tip);

        Assert.True(result.Ok, result.Message);
        Assert.False(HasRef("refs/heads/merged"));
    }

    [Fact]
    public async Task An_unmerged_branch_says_how_many_commits_would_go_and_is_still_deleted()
    {
        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");
        Assert.Equal((false, 2), (info.Merged, info.Lost));

        var result = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: false, info.Tip);

        Assert.True(result.Ok, result.Message);
        Assert.False(HasRef("refs/heads/unmerged"));
    }

    [Fact]
    public async Task A_branch_with_no_settings_is_deleted_without_a_complaint_about_them()
    {
        var result = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: false);

        Assert.True(result.Ok, result.Message);
        Assert.Equal("Deleted unmerged.", result.Message);
    }

    [Fact]
    public async Task Settings_that_could_not_be_removed_are_reported_with_the_delete()
    {
        repo.Git("config", "branch.unmerged.description", "kept");
        var lockFile = Path.Combine(repo.Root, ".git", "config.lock");
        File.WriteAllText(lockFile, "");   // another git holds the config: its settings can't be removed now
        try
        {
            var result = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: false);

            Assert.True(result.Ok, result.Message);
            Assert.False(HasRef("refs/heads/unmerged"));
            Assert.Contains("branch.unmerged.*", result.Message);
            Assert.Contains("lock", result.Message);
        }
        finally { File.Delete(lockFile); }
    }

    [Theory]
    [InlineData("fix/a+b.c(1)", "fix/aab_c1")]
    [InlineData("v1.2$x^y|z?", "v112xyz")]
    [InlineData("we{ird}*[x]\\", "weird")]
    public void A_branchs_settings_are_found_by_its_exact_name_in_gits_own_regex(string name, string lookalike)
    {
        repo.Git("config", $"branch.{name}.description", "mine");
        repo.Git("config", $"branch.{lookalike}.description", "other");

        var found = repo.Git("config", "--get-regexp", "^" + GitService.PosixRegexEscape("branch." + name) + "\\.");

        Assert.Equal($"branch.{name}.description mine", found.Trim());
    }

    [Fact]
    public async Task Commits_already_on_the_remote_copy_are_not_counted_as_lost()
    {
        AddOrigin("unmerged");
        repo.Git("checkout", "-q", "unmerged");
        repo.Commit(("c.txt", "c\n"));   // one commit not pushed
        repo.Git("checkout", "-q", "main");

        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");

        Assert.Equal((1, "origin", "unmerged"), (info.Lost, info.Remote, info.RemoteBranch));
    }

    [Fact]
    public async Task A_branch_that_moved_since_the_dialog_is_not_deleted()
    {
        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");
        repo.Git("checkout", "-q", "unmerged");
        repo.Commit(("late.txt", "late\n"));
        repo.Git("checkout", "-q", "main");

        var result = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: false, info.Tip);

        Assert.False(result.Ok);
        Assert.True(HasRef("refs/heads/unmerged"));
    }

    [Fact]
    public async Task The_delete_itself_refuses_a_branch_that_moved_after_its_tip_was_checked()
    {
        repo.Git("config", "branch.unmerged.description", "kept");
        var checkedTip = repo.Git("rev-parse", "refs/heads/unmerged").Trim();
        // After the check and before the delete, the branch gets another commit without being checked out anywhere (a
        // fetch into it, "branch -f", "update-ref"): the tip the delete is given is no longer the branch's.
        repo.Git("checkout", "-q", "--detach", "unmerged");
        repo.Commit(("late.txt", "late\n"));
        var moved = repo.Git("rev-parse", "HEAD").Trim();
        repo.Git("checkout", "-q", "main");
        repo.Git("update-ref", "refs/heads/unmerged", moved, checkedTip);

        var (error, _) = await GitService.DeleteLocalBranchAsync(repo.Root, "unmerged", checkedTip);

        Assert.NotNull(error);
        Assert.Contains("has changed since you looked", error);
        Assert.Equal(moved, repo.Git("rev-parse", "refs/heads/unmerged").Trim());   // the late commit is still on it
        Assert.True(HasReflog("refs/heads/unmerged"));
        Assert.Contains("kept", Settings("unmerged"));

        // At the tip it has now, it goes.
        Assert.Equal((null, null), await GitService.DeleteLocalBranchAsync(repo.Root, "unmerged", moved));
        Assert.False(HasRef("refs/heads/unmerged"));
    }

    [Fact]
    public async Task A_deleted_branch_takes_its_settings_and_its_reflog_with_it()
    {
        AddOrigin("unmerged");   // tracked: branch.unmerged.remote and .merge
        repo.Git("config", "branch.unmerged.description", "old");
        Assert.True(HasReflog("refs/heads/unmerged"));
        Assert.Contains("branch.unmerged.remote", Settings("unmerged"));
        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");

        var result = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: false, info.Tip);

        Assert.True(result.Ok, result.Message);
        Assert.False(HasRef("refs/heads/unmerged"));
        Assert.False(HasReflog("refs/heads/unmerged"));
        Assert.Equal("", Settings("unmerged"));
        Assert.Contains("branch.main.remote", Settings("main"));   // only its own

        // A branch with no settings is deleted the same ("merged" was never pushed or tracked).
        Assert.Equal("", Settings("merged"));
        Assert.True((await GitService.DeleteBranchAsync(repo.Root, "merged", deleteRemote: false)).Ok);
        Assert.False(HasRef("refs/heads/merged"));
    }

    [Fact]
    public async Task A_branch_being_rebased_in_a_worktree_is_refused_naming_the_worktree()
    {
        Branch("rebasing", ("app.js", "theirs\n"));
        repo.Commit(("app.js", "ours\n"));   // main changed the same line: the rebase stops on the conflict
        repo.Git("worktree", "add", "-q", worktree, "rebasing");
        Assert.Throws<InvalidOperationException>(() => repo.Git("-C", worktree, "rebase", "main"));
        // The worktree's HEAD is detached now, so it doesn't list the branch as checked out.
        Assert.Null((await GitService.BranchDeleteInfoAsync(repo.Root, "rebasing")).Worktree);

        var result = await GitService.DeleteBranchAsync(repo.Root, "rebasing", deleteRemote: false);

        Assert.False(result.Ok);
        Assert.Contains("rebased", result.Message);
        Assert.Contains(Path.GetFileName(worktree), result.Message);
        Assert.True(HasRef("refs/heads/rebasing"));

        repo.Git("-C", worktree, "rebase", "--abort");
        repo.Git("-C", worktree, "checkout", "-q", "--detach");
        Assert.True((await GitService.DeleteBranchAsync(repo.Root, "rebasing", deleteRemote: false)).Ok);
    }

    [Fact]
    public async Task A_branch_checked_out_in_a_worktree_is_refused_naming_the_worktree()
    {
        repo.Git("worktree", "add", "-q", worktree, "unmerged");

        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");
        Assert.True(PathText.SamePlace(worktree, info.Worktree!));

        var result = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: false);

        Assert.False(result.Ok);
        Assert.Contains("Switch that worktree", result.Message);
        Assert.True(HasRef("refs/heads/unmerged"));
        Assert.False((await GitService.DeleteBranchAsync(repo.Root, "main", deleteRemote: false)).Ok);   // checked out here
    }

    [Fact]
    public async Task The_base_branch_counts_what_no_other_branch_has()
    {
        repo.Commit(("main-only.txt", "main\n"));
        repo.Git("branch", "keep", "main");
        repo.Git("checkout", "-q", "unmerged");   // main is free to delete now

        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "main");
        Assert.Equal((true, 0), (info.IsBase, info.Lost));   // all on keep

        repo.Git("branch", "-q", "-D", "keep");
        Assert.Equal(1, (await GitService.BranchDeleteInfoAsync(repo.Root, "main")).Lost);   // main-only is only on main
    }

    [Fact]
    public async Task Deletes_the_remote_copy_only_when_asked()
    {
        AddOrigin("merged", "unmerged");

        var kept = await GitService.DeleteBranchAsync(repo.Root, "merged", deleteRemote: false);
        Assert.True(kept.Ok, kept.Message);
        Assert.False(kept.RemoteDeleted);
        Assert.True(OnOrigin("merged"));

        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");
        Assert.Equal(("origin", "unmerged", 0), (info.Remote, info.RemoteBranch, info.Lost));
        var unnamed = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: true, info.Tip);   // which remote branch was never said
        Assert.False(unnamed.Ok);
        Assert.True(HasRef("refs/heads/unmerged") && OnOrigin("unmerged"));
        var both = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: true, info.Tip, Shown(info));

        Assert.True(both.Ok, both.Message);
        Assert.True(both.RemoteDeleted, both.RemoteError);
        Assert.False(OnOrigin("unmerged"));
        Assert.False(HasRef("refs/heads/unmerged"));
        Assert.False(HasRef("refs/remotes/origin/unmerged"));
    }

    [Fact]
    public async Task A_branch_tracking_another_name_never_takes_that_remote_branch_with_it()
    {
        AddOrigin();
        repo.Git("push", "-q", "origin", "unmerged:develop");
        repo.Git("branch", "-q", "--track", "fix", "origin/develop");   // a local fix tracking origin/develop

        // The dialog has no remote branch to offer: origin/develop isn't fix's copy.
        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "fix");
        Assert.Equal((null, null, null), (info.Remote, info.RemoteBranch, info.RemoteTip));

        // A page that names origin/develop anyway is refused, and nothing goes.
        var develop = new RemoteBranchTarget("origin", "refs/heads/develop", repo.Git("rev-parse", "refs/remotes/origin/develop").Trim());
        var named = await GitService.DeleteBranchAsync(repo.Root, "fix", deleteRemote: true, info.Tip, develop);
        Assert.False(named.Ok);
        Assert.True(HasRef("refs/heads/fix") && OnOrigin("develop"));

        // With "also delete on remote" still ticked from last time, only the local branch goes.
        var result = await GitService.DeleteBranchAsync(repo.Root, "fix", deleteRemote: true, info.Tip);

        Assert.True(result.Ok, result.Message);
        Assert.False(result.RemoteDeleted);
        Assert.False(HasRef("refs/heads/fix"));
        Assert.True(OnOrigin("develop") && HasRef("refs/remotes/origin/develop"));
    }

    [Fact]
    public async Task A_remote_copy_that_moved_since_the_dialog_is_not_deleted()
    {
        AddOrigin("unmerged");
        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");
        repo.Git("checkout", "-q", "-b", "teammate", "unmerged");
        repo.Commit(("late.txt", "late\n"));
        repo.Git("checkout", "-q", "main");
        repo.Git("push", "-q", "origin", "teammate:unmerged");   // origin/unmerged has a commit the dialog never counted

        var result = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: true, info.Tip, Shown(info));

        Assert.False(result.Ok);
        Assert.Contains("Nothing was deleted", result.Message);
        Assert.True(HasRef("refs/heads/unmerged") && OnOrigin("unmerged"));
    }

    [Fact]
    public async Task A_remote_copy_someone_pushed_to_since_the_last_fetch_stays_on_the_remote()
    {
        AddOrigin("unmerged");
        repo.Git("checkout", "-q", "-b", "teammate", "unmerged");
        repo.Commit(("late.txt", "late\n"));
        repo.Git("checkout", "-q", "main");
        repo.Git("push", "-q", "origin", "teammate");
        // A teammate's push this repository hasn't fetched: origin's branch moves, git's copy of it here doesn't.
        repo.Git("--git-dir", bare!, "update-ref", "refs/heads/unmerged", "refs/heads/teammate");
        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");

        var result = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: true, info.Tip, Shown(info));

        Assert.True(result.Ok, result.Message);   // the local branch goes; the lease keeps the remote one
        Assert.False(result.RemoteDeleted);
        Assert.NotNull(result.RemoteError);
        Assert.True(OnOrigin("unmerged"));

        // The same for a branch deleted on the remote by name.
        var remote = await GitService.RemoteBranchDeleteInfoAsync(repo.Root, "origin/unmerged");
        var stale = await GitService.DeleteRemoteBranchAsync(repo.Root, "origin/unmerged", Shown(remote) with { Tip = "0000000000000000000000000000000000000000" });
        Assert.False(stale.Ok);
        Assert.Contains("has changed since you looked", stale.Error);
        Assert.False((await GitService.DeleteRemoteBranchAsync(repo.Root, "origin/unmerged", Shown(remote))).Ok);   // the lease
        Assert.True(OnOrigin("unmerged"));
    }

    [Fact]
    public async Task A_remote_that_fails_leaves_the_local_delete_done_and_says_so()
    {
        AddOrigin("unmerged");
        FileSystemFixtures.DeleteTree(bare!);   // the remote can't be reached
        bare = null;
        var info = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");

        var result = await GitService.DeleteBranchAsync(repo.Root, "unmerged", deleteRemote: true, info.Tip, Shown(info));

        Assert.True(result.Ok, result.Message);
        Assert.False(result.RemoteDeleted);
        Assert.NotNull(result.RemoteError);
        Assert.False(HasRef("refs/heads/unmerged"));
    }

    [Fact]
    public async Task A_branch_only_on_the_remote_can_be_deleted_there()
    {
        AddOrigin("unmerged");
        repo.Git("branch", "-q", "-D", "unmerged");   // a teammate's branch: on origin, not here

        var info = await GitService.RemoteBranchDeleteInfoAsync(repo.Root, "origin/unmerged");
        Assert.Equal((true, "origin", "unmerged", false, 2), (info.Exists, info.Remote, info.Branch, info.IsBase, info.Lost));
        Assert.True((await GitService.RemoteBranchDeleteInfoAsync(repo.Root, "origin/main")).IsBase);

        var result = await GitService.DeleteRemoteBranchAsync(repo.Root, "origin/unmerged");

        Assert.True(result.Ok, result.Error);
        Assert.False(OnOrigin("unmerged"));
        Assert.False(HasRef("refs/remotes/origin/unmerged"));
    }

    [Fact]
    public async Task A_remote_branch_whose_name_now_means_another_remote_and_branch_is_not_deleted()
    {
        AddOrigin();
        repo.Git("push", "-q", "origin", "unmerged:team/feature");
        var shown = await GitService.RemoteBranchDeleteInfoAsync(repo.Root, "origin/team/feature");
        Assert.Equal((true, "origin", "team/feature"), (shown.Exists, shown.Remote, shown.Branch));

        // While the dialog is open, a remote named origin/team appears with a branch feature at the same commit. The same
        // name, the same ref here and the same tip, but another remote and another branch.
        AddTeamRemote();
        repo.Git("push", "-q", "origin/team", "unmerged:feature");
        var now = await GitService.RemoteBranchDeleteInfoAsync(repo.Root, "origin/team/feature");
        Assert.Equal((true, "origin/team", "feature", shown.Tip), (now.Exists, now.Remote, now.Branch, now.Tip));

        var result = await GitService.DeleteRemoteBranchAsync(repo.Root, "origin/team/feature", Shown(shown));

        Assert.False(result.Ok);
        Assert.Contains("isn't the branch you were shown", result.Error);
        Assert.True(OnOrigin("team/feature") && OnRemote(team!, "feature"));
        // A page that names the right remote but another branch on it is refused too.
        Assert.False((await GitService.DeleteRemoteBranchAsync(repo.Root, "origin/team/feature", Shown(now) with { Ref = "refs/heads/team/feature" })).Ok);
        Assert.True(OnOrigin("team/feature") && OnRemote(team!, "feature"));

        // Asked again, the dialog names what the name means now, and only that goes.
        var again = await GitService.DeleteRemoteBranchAsync(repo.Root, "origin/team/feature", Shown(now));

        Assert.True(again.Ok, again.Error);
        Assert.False(OnRemote(team!, "feature"));
        Assert.True(OnOrigin("team/feature"));
    }

    [Fact]
    public async Task The_dialog_is_told_when_the_branch_or_its_remote_copy_is_the_base()
    {
        // What the page goes by to leave "Also delete origin/<branch>" unticked, whatever was chosen last time.
        AddOrigin("unmerged");
        repo.Git("remote", "set-head", "origin", "main");   // the base is origin/main

        var main = await GitService.BranchDeleteInfoAsync(repo.Root, "main");
        Assert.Equal((true, true, "origin", "main"), (main.IsBase, main.RemoteIsBase, main.Remote, main.RemoteBranch));
        var feature = await GitService.BranchDeleteInfoAsync(repo.Root, "unmerged");
        Assert.Equal((false, false, "origin"), (feature.IsBase, feature.RemoteIsBase, feature.Remote));

        // The base is main on a remote named origin/team: a local main tracking it isn't the base by its name, but its
        // remote copy is.
        AddTeamRemote();
        repo.Git("push", "-q", "-u", "origin/team", "main");
        repo.Git("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/team/main");
        var copy = await GitService.BranchDeleteInfoAsync(repo.Root, "main");
        Assert.Equal((false, true, "origin/team", "main"), (copy.IsBase, copy.RemoteIsBase, copy.Remote, copy.RemoteBranch));
    }

    [Fact]
    public async Task Names_that_are_options_or_not_branches_are_refused_and_never_given_to_git()
    {
        AddOrigin("merged");
        foreach (var name in new[] { "--all", "-D", "no-such-branch", "" })
        {
            Assert.False((await GitService.BranchDeleteInfoAsync(repo.Root, name)).Exists);
            Assert.False((await GitService.DeleteBranchAsync(repo.Root, name, deleteRemote: true)).Ok);
        }
        foreach (var name in new[] { "--all", "origin/--all", "origin/-D", "origin/HEAD", "origin/no-such-branch", "nowhere/merged", "merged" })
        {
            Assert.False((await GitService.RemoteBranchDeleteInfoAsync(repo.Root, name)).Exists);
            Assert.False((await GitService.DeleteRemoteBranchAsync(repo.Root, name)).Ok);
        }
        Assert.True(OnOrigin("merged") && OnOrigin("main") && HasRef("refs/heads/merged"));
    }
}
