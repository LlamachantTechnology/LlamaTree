using LlamaTree.Git;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// A pull request's head and base are brought into the person's repository exactly as they were observed, through a
/// remote the checkout's own settings name and only once those are trusted, into refs of LlamaTree's own: and nothing
/// of the person's changes by it, to the byte (the folder, the index, the stash, every branch and remote-tracking
/// branch, FETCH_HEAD, the hooks, the settings), with no hook run. A ref that moved between the observation and the
/// fetch leaves nothing behind. A name is checked before git is given it. A window doesn't clear up what another is
/// still at, and what is still referenced is kept. In the non-parallel collection because the trust store is the process's.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubHeadTests : IDisposable
{
    private const string Run = PrCheckout.Run;

    private readonly PrCheckout f = new();
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubHeadTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
    }

    public void Dispose()
    {
        f.Dispose();
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
    }

    private PullRequestHeads Window() => new(f.State);

    // ---- the fetch ----

    [Fact]
    public async Task The_head_and_base_are_fetched_as_observed_into_refs_of_its_own_and_nothing_of_the_owners_changes()
    {
        await f.TrustAsync();
        var before = f.Snapshot();

        var fetch = await Window().FetchAsync(f.Owner, Run, "p1", f.Source());

        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        var pins = fetch.Pins!;
        // The very commits, each a commit, with the trees and parents the remote has for them.
        Assert.Equal((f.H1, f.B0), (pins.Head.Commit, pins.Base.Commit));
        Assert.Equal((f.H1, f.B0), (fetch.SeenHead, fetch.SeenBase));
        Assert.Equal((f.Git(f.Seed, "rev-parse", f.H1 + "^{tree}"), f.Git(f.Seed, "rev-parse", f.B0 + "^{tree}")), (pins.Head.Tree, pins.Base.Tree));
        Assert.Equal([f.B0], pins.Head.Parents);
        Assert.Empty(pins.Base.Parents);
        Assert.Equal(("commit", "commit"), (f.Git(f.Owner, "cat-file", "-t", pins.Head.Commit), f.Git(f.Owner, "cat-file", "-t", pins.Base.Commit)));
        Assert.Equal(f.B0, pins.MergeBase);
        Assert.True(pins.BaseInHead);

        // Kept by the run's own refs and by nothing else: what the fetch wrote into is gone again.
        Assert.Equal(
            [$"refs/llamatree/engineering/{Run}/pr-p1-base {f.B0}", $"refs/llamatree/engineering/{Run}/pr-p1-head {f.H1}"],
            f.OwnRefs());
        Assert.Equal((pins.Head.Ref, pins.Base.Ref), (CandidateBuilder.RefOf(Run, "pr-p1-head"), CandidateBuilder.RefOf(Run, "pr-p1-base")));
        Assert.Equal(f.H1, await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.HeadName("p1")));
        Assert.Equal(pins.Head.Tree, await CandidateBuilder.TreeOfAsync(f.Owner, f.H1));

        f.Untouched(before);
    }

    [Fact]
    public void An_ordinary_fetch_would_have_changed_what_is_watched_of_the_owner()
    {
        // The other side of the test above: the owner's remote brings every pull request's head, tags and prunes, so
        // a fetch that left that to the remote's settings changes FETCH_HEAD, a remote-tracking branch, a tag and more.
        var before = f.Snapshot();

        f.Git(f.Owner, "fetch", "-q", "origin");

        var after = f.Snapshot();
        Assert.NotEqual(before[".git/FETCH_HEAD"], after[".git/FETCH_HEAD"]);
        Assert.NotEqual(before["(refs)"], after["(refs)"]);
        Assert.Contains("refs/remotes/origin/pr/7 " + f.H1, after["(refs)"]);
        Assert.Contains("refs/tags/v1", after["(refs)"]);
        Assert.DoesNotContain("refs/remotes/origin/gone", after["(refs)"]);
    }

    [Theory]
    [InlineData("fix")]
    [InlineData("main")]
    public async Task A_ref_that_moves_between_the_observation_and_the_fetch_invalidates_the_reservation(string branch)
    {
        await f.TrustAsync();
        var before = f.Snapshot();
        var moved = "";

        var fetch = await Window().FetchAsync(f.Owner, Run, "p1", f.Source(), beforeFetch: () =>
        {
            moved = f.Advance(branch, ("notes.txt", "moved meanwhile\n"));
            return Task.CompletedTask;
        });

        Assert.Equal(HeadsStatus.Moved, fetch.Status);
        Assert.False(fetch.Ok);
        Assert.Null(fetch.Pins);
        // Where it is now is said, and nothing at all is kept of the fetch.
        Assert.Equal(moved, branch == "fix" ? fetch.SeenHead : fetch.SeenBase);
        Assert.Contains("no longer stands", fetch.Message);
        Assert.Empty(f.OwnRefs());
        Assert.Null(await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.HeadName("p1")));
        f.Untouched(before);
    }

    [Fact]
    public async Task A_branch_that_is_no_longer_on_the_remote_is_said_to_be_gone()
    {
        await f.TrustAsync();
        var before = f.Snapshot();

        var fetch = await Window().FetchAsync(f.Owner, Run, "p1", f.Source(), beforeFetch: () =>
        {
            f.Git(f.Remote, "update-ref", "-d", "refs/heads/fix");
            return Task.CompletedTask;
        });

        Assert.Equal(HeadsStatus.Gone, fetch.Status);
        Assert.Contains("refs/heads/fix", fetch.Message);
        Assert.Empty(f.OwnRefs());
        f.Untouched(before);
    }

    // ---- where a worker starts ----

    [Fact]
    public async Task The_worker_starts_at_the_head_whatever_the_owner_has_checked_out_and_left_lying_about()
    {
        await f.TrustAsync();
        var before = f.Snapshot();
        // The folder is at a commit of the person's own, with work that isn't committed.
        var local = await CandidateBuilder.BaseAsync(f.Owner);
        Assert.Equal(f.Local, local.Commit);
        Assert.NotEqual(f.H1, local.Commit);
        Assert.Equal(["a.txt", "b.txt", "staged.txt", "untracked.txt"], local.LocalEdits.Order(StringComparer.Ordinal));

        var pins = (await Window().FetchAsync(f.Owner, Run, "p1", f.Source())).Pins!;
        var copy = Path.Combine(f.Root, "worker");
        Assert.Null(await PullRequestCombinations.WriteOutAsync(f.Owner, pins.Head.Commit, copy));

        // The head's own files and no others: none of the person's commit, edits, staged or new files.
        Assert.Equal(f.H1, pins.Head.Commit);
        var files = Directory.EnumerateFiles(copy, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(copy, p).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(f.Git(f.Seed, "ls-tree", "-r", "--name-only", f.H1).Split('\n', StringSplitOptions.TrimEntries).Order(StringComparer.Ordinal), files);
        Assert.Equal("6\n", File.ReadAllText(Path.Combine(copy, "a.txt")));
        Assert.Equal("4\n", File.ReadAllText(Path.Combine(copy, "b.txt")));
        Assert.False(File.Exists(Path.Combine(copy, "local.txt")));
        Assert.False(File.Exists(copy + ".index"));

        // Never into the checkout, and never over something that is there.
        Assert.Contains("inside the checkout", await PullRequestCombinations.WriteOutAsync(f.Owner, pins.Head.Commit, Path.Combine(f.Owner, "copy")));
        Assert.Contains("isn't empty", await PullRequestCombinations.WriteOutAsync(f.Owner, pins.Base.Commit, copy));
        Assert.False(Directory.Exists(Path.Combine(f.Owner, "copy")));
        f.Untouched(before);

        PullRequestCombinations.Discard(copy);
        Assert.False(Directory.Exists(copy));
    }

    // ---- trust ----

    [Fact]
    public async Task Nothing_is_run_in_a_repository_whose_settings_are_not_trusted()
    {
        // A setting that runs a program the moment anything is fetched from the remote.
        var marker = Path.Combine(f.Root, "upload-pack-ran").Replace('\\', '/');
        f.Git(f.Owner, "config", "remote.origin.uploadpack", $"echo ran >\"{marker}\" #");
        RepoTrust.ClearCache();
        var before = f.Snapshot();

        var fetch = await Window().FetchAsync(f.Owner, Run, "p1", f.Source());
        var (remote, why) = await PullRequestHeads.RemoteOfAsync(f.Owner, f.Binding());

        Assert.Equal(HeadsStatus.Untrusted, fetch.Status);
        Assert.Contains("Trust the repository", fetch.Message);
        Assert.Null(remote);
        Assert.Contains("Trust the repository", why);
        Assert.False(File.Exists(marker), "the remote's program was run");
        Assert.Empty(f.OwnRefs());
        f.Untouched(before);

        // And it is that setting which would have run: once the person trusts it, it does.
        await f.TrustAsync();
        var trusted = await Window().FetchAsync(f.Owner, Run, "p2", f.Source());
        Assert.True(File.Exists(marker));
        Assert.Equal(HeadsStatus.Failed, trusted.Status);
        Assert.Empty(f.OwnRefs());
    }

    // ---- names ----

    private static readonly string[] NotRefs =
    [
        "--upload-pack=touch x",
        "--upload-pack=x",
        "-x",
        "fix",
        "heads/fix",
        "refs/heads/a b",
        "refs/heads/a~1",
        "refs/heads/a^",
        "refs/heads/a:b",
        "refs/heads/a..b",
        "refs/heads/a@{1}",
        "refs/heads/a\\b",
        "refs/heads/a*",
        "refs/heads/.hidden",
        "refs/heads/a/.b",
        "refs/heads/a.lock",
        "refs/heads/a.lock/b",
        "refs/heads/a\nb",
        "refs/heads/a\u202Eb",
        "refs/heads/a\u0085b",
        "refs/heads/",
        "refs/tags/v1",
        "refs/pull/7/merge",
        "refs/pull/x/head",
        "refs/pull/07/head",
        "refs/remotes/origin/main",
        "refs/llamatree/engineering/run1/x",
        "+refs/heads/fix",
        "refs/heads/fix:refs/heads/work",
    ];

    [Fact]
    public async Task A_name_that_is_not_a_branch_or_a_pull_requests_ref_is_refused_before_anything_is_started()
    {
        // Not trusted on purpose: a name is turned down before trust is even asked about, so before any git command.
        var before = f.Snapshot();

        foreach (var name in NotRefs)
            foreach (var source in new[] { f.Source(headRef: name), f.Source() with { BaseRef = name } })
            {
                var fetch = await Window().FetchAsync(f.Owner, Run, "p1", source);
                Assert.True(fetch.Status == HeadsStatus.Refused, $"{name}: {fetch.Status}");
                Assert.NotNull(PullRequestRefs.RefProblem(name));
            }

        Assert.Empty(f.OwnRefs());
        f.Untouched(before);
    }

    [Fact]
    public async Task A_name_longer_than_any_that_is_given_to_git_is_refused()
    {
        var before = f.Snapshot();
        var name = "refs/heads/" + new string('a', PullRequestRefs.MaxRef);

        Assert.Equal(HeadsStatus.Refused, (await Window().FetchAsync(f.Owner, Run, "p1", f.Source(headRef: name))).Status);
        Assert.Contains("longer than", PullRequestRefs.RefProblem(name));
        Assert.Null(PullRequestRefs.RefProblem("refs/heads/" + new string('a', PullRequestRefs.MaxRef - "refs/heads/".Length)));
        f.Untouched(before);
    }

    private static readonly string[] NotRemotes =
    [
        "--upload-pack=x",
        "-o",
        "",
        "https://github.com/up/repo",
        "../remote.git",
        "C:\\remote.git",
        "/tmp/remote.git",
        "origin;x",
        "origin x",
        "ext::sh",
    ];

    [Fact]
    public async Task A_remote_is_named_as_the_checkout_names_it_and_never_by_an_address()
    {
        var before = f.Snapshot();

        foreach (var remote in NotRemotes)
        {
            var fetch = await Window().FetchAsync(f.Owner, Run, "p1", f.Source(remote: remote));
            Assert.True(fetch.Status == HeadsStatus.Refused, $"{remote}: {fetch.Status}");
        }

        Assert.Empty(f.OwnRefs());
        f.Untouched(before);
    }

    [Fact]
    public async Task A_remote_the_checkout_does_not_have_is_not_taken_for_a_folder_of_that_name()
    {
        // A repository in a folder of the checkout, under a name that could be a remote's: git would fetch from it.
        var inside = Path.Combine(f.Owner, "elsewhere.git");
        Directory.CreateDirectory(inside);
        f.Git(inside, "init", "-q", "--bare", "-b", "main");
        f.Git(f.Seed, "push", "-q", inside, "main", "fix");
        await f.TrustAsync();
        var before = f.Snapshot();

        var fetch = await Window().FetchAsync(f.Owner, Run, "p1", f.Source(remote: "elsewhere.git"));

        Assert.Equal(HeadsStatus.NoRemote, fetch.Status);
        Assert.Empty(f.OwnRefs());
        f.Untouched(before);
    }

    [Theory]
    [InlineData("refs/heads/--upload-pack=evil")]
    [InlineData("refs/heads/-x")]
    [InlineData("refs/heads/--end-of-options")]
    [InlineData("refs/heads/--")]
    [InlineData("refs/heads/a=b&c;d$(f)`g`'h'")]
    [InlineData("refs/heads/feature/修正-ブランチ")]
    [InlineData("refs/heads/a-name-that-is-long-but-is-still-a-name-a-branch-can-have/and-that-git-takes/0123456789-0123456789-0123456789")]
    public async Task A_branch_named_like_an_option_or_with_odd_characters_is_fetched_as_the_ref_it_is(string name)
    {
        f.Git(f.Remote, "update-ref", name, f.H1);
        await f.TrustAsync();
        var before = f.Snapshot();

        var fetch = await Window().FetchAsync(f.Owner, Run, "p1", f.Source(headRef: name));

        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        Assert.Equal(f.H1, fetch.Pins!.Head.Commit);
        Assert.Equal(2, f.OwnRefs().Length);
        // Nothing was made of the name but a ref's name: no file of that name anywhere, no program run.
        Assert.Empty(Directory.EnumerateFileSystemEntries(f.Root, "evil*", SearchOption.AllDirectories));
        f.Untouched(before);
    }

    // ---- whose the branch is ----

    [Theory]
    [InlineData(HeadKind.Fork)]
    [InlineData(HeadKind.Gone)]
    public async Task A_forks_branch_and_one_whose_repository_is_gone_are_read_through_the_pull_request_and_never_sent_to(string kind)
    {
        await f.TrustAsync();
        var before = f.Snapshot();
        var binding = f.Binding(kind);

        var source = PullRequestSource.Of(binding, "origin");

        Assert.Equal(kind, source.Kind);
        Assert.Equal("refs/pull/7/head", source.HeadRef);
        Assert.Equal("refs/heads/main", source.BaseRef);
        Assert.False(source.Publishable);
        Assert.Contains(kind == HeadKind.Fork ? "someone else's" : "is gone", source.NotPublishable);
        Assert.Null(source.Problem);

        // Read all the same: the repository the pull request is into keeps its head.
        var fetch = await Window().FetchAsync(f.Owner, Run, "p1", source);
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        Assert.Equal((f.H1, f.B0), (fetch.Pins!.Head.Commit, fetch.Pins.Base.Commit));

        // And nothing made on it gets as far as being published.
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", fetch.Pins, candidate);
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, fetch.Pins, combination, candidate, HeadsObservation.Of(binding));
        Assert.False(publish.Proceed);
        Assert.Equal(RevalidationState.Refused, publish.State);
        Assert.Equal(source.NotPublishable, publish.Why);
        f.Untouched(before);
    }

    [Fact]
    public void A_branch_of_the_repository_the_pull_request_is_into_is_fetched_by_its_own_name()
    {
        var source = PullRequestSource.Of(f.Binding(), "origin");

        Assert.Equal((HeadKind.Branch, "refs/heads/fix", "refs/heads/main", true), (source.Kind, source.HeadRef, source.BaseRef, source.Publishable));
        Assert.Equal((f.H1, f.B0), (source.Head, source.Base));
        Assert.Null(source.NotPublishable);
        Assert.Null(source.Problem);
        // A source that says a fork's branch can be sent to is not a source.
        Assert.NotNull((source with { Kind = HeadKind.Fork }).Problem);
        Assert.NotNull((source with { Head = f.H1[..12] }).Problem);
    }

    [Fact]
    public async Task The_remote_to_fetch_through_is_the_one_whose_address_is_the_repository_the_pull_request_is_into()
    {
        // Addresses only: nothing is fetched from them here.
        f.Git(f.Owner, "remote", "add", "mine", "https://github.com/me/repo.git");
        f.Git(f.Owner, "remote", "add", "theirs", "git@github.com:UP/Repo.git");
        await f.TrustAsync();
        var before = f.Snapshot();

        var found = await PullRequestHeads.RemoteOfAsync(f.Owner, f.Binding());
        Assert.Equal("theirs", found.Remote);
        Assert.Null(found.Why);

        // None of the checkout's remotes is that repository: nothing is guessed, and no address is made up.
        f.Git(f.Owner, "remote", "remove", "theirs");
        await f.TrustAsync();
        var (remote, why) = await PullRequestHeads.RemoteOfAsync(f.Owner, f.Binding());
        Assert.Null(remote);
        Assert.Contains("up/repo", why);
        Assert.Equal(before["a.txt"], f.Snapshot()["a.txt"]);
    }

    // ---- what is kept, and for how long ----

    [Fact]
    public async Task A_second_window_does_not_clear_up_a_preparation_the_first_is_still_at()
    {
        await f.TrustAsync();
        var (first, second) = (Window(), Window());
        var before = f.Snapshot();

        using (var held = first.Hold(Run, "p1"))
        {
            Assert.NotNull(held);
            var pins = (await first.FetchAsync(f.Owner, Run, "p1", f.Source())).Pins!;
            var kept = f.OwnRefs();
            Assert.Equal(2, kept.Length);

            // The other window clears up, with nothing said to be referenced: the preparation is still being worked at.
            var swept = await second.SweepAsync(f.Owner, Run, []);
            Assert.Equal(2, swept.Count);
            Assert.All(swept, s => Assert.False(s.Removed));
            Assert.All(swept, s => Assert.Contains("still at that preparation", s.Why));
            Assert.Equal(kept, f.OwnRefs());
            // Nor does it take the preparation over, or hold it too.
            Assert.Null(second.Hold(Run, "p1"));
            Assert.Equal(HeadsStatus.Busy, (await second.FetchAsync(f.Owner, Run, "p1", f.Source())).Status);
            Assert.Equal(kept, f.OwnRefs());
            // The window that is at it doesn't clear it up under itself either.
            Assert.All(await first.SweepAsync(f.Owner, Run, []), s => Assert.False(s.Removed));
            Assert.Equal(pins.Head.Commit, await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.HeadName("p1")));
        }

        // Once nobody is at it, what nothing references goes.
        var after = await second.SweepAsync(f.Owner, Run, []);
        Assert.All(after, s => Assert.True(s.Removed, s.Why));
        Assert.Empty(f.OwnRefs());
        f.Untouched(before);
    }

    [Fact]
    public async Task What_a_run_an_approved_action_or_kept_evidence_still_names_is_not_cleared_up()
    {
        await f.TrustAsync();
        var window = Window();
        var pins = (await window.FetchAsync(f.Owner, Run, "p1", f.Source())).Pins!;
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var target = f.Advance("main", ("notes.txt", "more\n"));
        var later = (await window.FetchAsync(f.Owner, Run, "p2", f.Source(target: target))).Pins!;
        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", later, candidate);
        Assert.Equal(CombinationState.Clean, combination.State);
        // Refs of the run's own that this code didn't make, another run's, and one left by a fetch that never finished.
        Assert.Null(await CandidateBuilder.RetainAsync(f.Owner, Run, "landing-l1", f.B0));
        Assert.Null(await CandidateBuilder.RetainAsync(f.Owner, "run2", PullRequestRefs.HeadName("p1"), f.H1));
        f.Git(f.Owner, "update-ref", PullRequestRefs.Incoming(Run, "p9", "head"), f.B0);
        var before = f.Snapshot();

        // The run still starts from the first head; an action was approved for the combination's ref by name.
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = pins.Head.Commit };
        var referenced = PullRequestHeads.Referenced(run, more: [combination.Ref!]);
        Assert.Equal([f.H1, combination.Ref!], referenced.Order(StringComparer.Ordinal));
        var swept = await window.SweepAsync(f.Owner, Run, referenced);

        string Why(string name) => swept.Single(s => s.Ref == name).Why;
        Assert.Contains("still referenced", Why(pins.Head.Ref));
        Assert.Contains("still referenced", Why(later.Head.Ref));   // the same commit, under another preparation
        Assert.Contains("still referenced", Why(combination.Ref!));
        Assert.True(swept.Single(s => s.Ref == pins.Base.Ref).Removed, Why(pins.Base.Ref));
        Assert.True(swept.Single(s => s.Ref == later.Base.Ref).Removed, Why(later.Base.Ref));
        Assert.True(swept.Single(s => s.Ref == CandidateBuilder.RefOf(Run, PullRequestRefs.CandidateName("c1"))).Removed);
        Assert.True(swept.Single(s => s.Ref == PullRequestRefs.Incoming(Run, "p9", "head")).Removed, Why(PullRequestRefs.Incoming(Run, "p9", "head")));
        Assert.Equal(
            [
                $"refs/llamatree/disposable/{Run}/c1 {combination.Commit}",
                $"refs/llamatree/engineering/{Run}/landing-l1 {f.B0}",
                $"refs/llamatree/engineering/{Run}/pr-p1-head {f.H1}",
                $"refs/llamatree/engineering/{Run}/pr-p2-head {f.H1}",
                $"refs/llamatree/engineering/run2/pr-p1-head {f.H1}",
            ],
            f.OwnRefs());
        // What isn't this code's own was never looked at.
        Assert.DoesNotContain(swept, s => s.Ref.Contains("landing-l1") || s.Ref.Contains("run2"));
        f.Untouched(before);
    }

    [Fact]
    public async Task A_ref_is_removed_only_while_it_is_still_what_it_was_seen_to_be()
    {
        await f.TrustAsync();
        var window = Window();
        var pins = (await window.FetchAsync(f.Owner, Run, "p1", f.Source())).Pins!;

        // Whose a ref is, is read from its whole name: nothing else under LlamaTree's refs is this code's to remove.
        Assert.Equal("p1", PullRequestRefs.Owner(Run, pins.Head.Ref));
        Assert.Equal("c1", PullRequestRefs.Owner(Run, PullRequestRefs.Disposable(Run, "c1")));
        Assert.Equal("p1", PullRequestRefs.Owner(Run, PullRequestRefs.Incoming(Run, "p1", "base")));
        Assert.Null(PullRequestRefs.Owner("run2", pins.Head.Ref));
        Assert.Null(PullRequestRefs.Owner(Run, CandidateBuilder.RefOf(Run, "landing-l1")));
        Assert.Null(PullRequestRefs.Owner(Run, CandidateBuilder.RefOf(Run, "pr-p1-other")));
        Assert.Null(PullRequestRefs.Owner(Run, "refs/heads/work"));
        Assert.Null(PullRequestRefs.Owner(Run, PullRequestRefs.IncomingRoot + Run + "/p1/head/more"));

        // Fetched again under the same id, for the same commits: kept as it is, not made twice and not refused.
        Assert.True((await window.FetchAsync(f.Owner, Run, "p1", f.Source())).Ok);
        Assert.Equal(2, f.OwnRefs().Length);
    }
}
