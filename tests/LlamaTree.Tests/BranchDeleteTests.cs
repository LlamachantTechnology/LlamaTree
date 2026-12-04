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

    private bool OnOrigin(string branch)
    {
        try { repo.Git("--git-dir", bare!, "rev-parse", "--verify", "--quiet", "refs/heads/" + branch); return true; }
        catch (InvalidOperationException) { return false; }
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
        Assert.False((await GitService.DeleteRemoteBranchAsync(repo.Root, "origin/unmerged", "0000000000000000000000000000000000000000")).Ok);
        Assert.False((await GitService.DeleteRemoteBranchAsync(repo.Root, "origin/unmerged", remote.Tip)).Ok);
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
