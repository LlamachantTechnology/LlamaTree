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

    /// <summary>What a sweep is told is still relied on, asked when it comes to each preparation.</summary>
    private static Func<Task<IReadOnlyCollection<string>>> Named(params string[] names) => () => Task.FromResult<IReadOnlyCollection<string>>(names);

    private readonly PrCheckout f = new();
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubHeadTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
    }

    public void Dispose()
    {
        foreach (var window in windows) window.Dispose();
        f.Dispose();
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
    }

    private readonly List<PullRequestHeads> windows = [];

    /// <summary>A window of the project: what it holds is let go of when the test is over.</summary>
    private PullRequestHeads Window()
    {
        windows.Add(new PullRequestHeads(f.State, f.Options));
        return windows[^1];
    }

    private string RefAt(string name) => f.TryGit(f.Owner, null, "rev-parse", "--verify", "-q", name).Output;
    private string[] Locks() => [.. Directory.EnumerateFiles(f.State, "pr-*.lock").Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal)];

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
        Assert.Equal([".gitattributes", "a.txt", "b.txt", "staged.txt", "untracked.txt"], local.LocalEdits.Order(StringComparer.Ordinal));

        var pins = (await Window().FetchAsync(f.Owner, Run, "p1", f.Source())).Pins!;
        var copy = Path.Combine(f.Root, "worker");
        // A file of someone's beside where the copy goes, named as an index of its might be: not written, not removed.
        File.WriteAllText(copy + ".index", "someone's own");
        var written = await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, pins.Head.Commit, copy);
        Assert.Null(written.Problem);
        Assert.Equal(0, written.LfsPointers);
        Assert.Contains("no filter was run", written.Note);

        // The head's own files and no others: none of the person's commit, edits, staged or new files.
        Assert.Equal(f.H1, pins.Head.Commit);
        var files = Directory.EnumerateFiles(copy, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(copy, p).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(f.Git(f.Seed, "ls-tree", "-r", "--name-only", f.H1).Split('\n', StringSplitOptions.TrimEntries).Order(StringComparer.Ordinal), files);
        Assert.Equal("6\n", File.ReadAllText(Path.Combine(copy, "a.txt")));
        Assert.Equal("4\n", File.ReadAllText(Path.Combine(copy, "b.txt")));
        Assert.False(File.Exists(Path.Combine(copy, "local.txt")));
        Assert.Equal("someone's own", File.ReadAllText(copy + ".index"));
        File.Delete(copy + ".index");

        // Never into the checkout, and never over something that is there.
        Assert.Contains("inside a checkout", (await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, pins.Head.Commit, Path.Combine(f.Owner, "copy"))).Problem);
        Assert.Contains("isn't empty", (await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, pins.Base.Commit, copy)).Problem);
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
        var (remote, why) = await PullRequestHeads.RemoteOfAsync(f.Options, f.Owner, f.Binding());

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
        var combination = await PullRequestCombinations.PrepareAsync(Window(), f.Owner, Run, "c1", fetch.Pins, candidate);
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, fetch.Pins, combination, candidate, ["b.txt"], binding, PrCheckout.Seen(f.H1, f.B0));
        Assert.Null(publish.Permit);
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
        // Addresses only: nothing is fetched from them here. And a remote's addresses as the app reads them: this fixture's folder stands for no repository.
        var real = f.Options with { Addresses = GitRemoteAddresses.Instance };
        f.Git(f.Owner, "remote", "add", "mine", "https://github.com/me/repo.git");
        f.Git(f.Owner, "remote", "add", "theirs", "git@github.com:UP/Repo.git");
        await f.TrustAsync();
        var before = f.Snapshot();

        var found = await PullRequestHeads.RemoteOfAsync(real, f.Owner, f.Binding());
        Assert.Equal("theirs", found.Remote);
        Assert.Null(found.Why);
        // Asking changed nothing of the owner's, kept nothing, and started nothing.
        Assert.Empty(f.OwnRefs());
        f.Untouched(before);
        // Several are that repository: origin when it is one of them, else the first by name.
        f.Git(f.Owner, "remote", "add", "also", "https://github.com/up/repo");
        await f.TrustAsync();
        Assert.Equal("also", (await PullRequestHeads.RemoteOfAsync(real, f.Owner, f.Binding())).Remote);
        f.Git(f.Owner, "remote", "remove", "also");
        // A remote with two addresses is not one address to fetch from.
        f.Git(f.Owner, "remote", "set-url", "--add", "theirs", "https://github.com/up/other.git");
        await f.TrustAsync();
        Assert.Null((await PullRequestHeads.RemoteOfAsync(real, f.Owner, f.Binding())).Remote);
        f.Git(f.Owner, "remote", "set-url", "--delete", "theirs", "https://github.com/up/other.git");

        // None of the checkout's remotes is that repository: nothing is guessed, and no address is made up.
        f.Git(f.Owner, "remote", "remove", "theirs");
        await f.TrustAsync();
        var (remote, why) = await PullRequestHeads.RemoteOfAsync(real, f.Owner, f.Binding());
        Assert.Null(remote);
        Assert.Contains("up/repo", why);
        Assert.Equal(before["a.txt"], f.Snapshot()["a.txt"]);
        Assert.Empty(f.OwnRefs());
        Assert.False(File.Exists(f.HookRan));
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
            var swept = await second.SweepAsync(f.Owner, Run, Named());
            Assert.Equal(2, swept.Count);
            Assert.All(swept, s => Assert.False(s.Removed));
            Assert.All(swept, s => Assert.Contains("still at that preparation", s.Why));
            Assert.Equal(kept, f.OwnRefs());
            // Nor does it take the preparation over, or hold it too.
            Assert.Null(second.Hold(Run, "p1"));
            Assert.Equal(HeadsStatus.Busy, (await second.FetchAsync(f.Owner, Run, "p1", f.Source())).Status);
            Assert.Equal(kept, f.OwnRefs());
            // The window that is at it doesn't clear it up under itself either.
            Assert.All(await first.SweepAsync(f.Owner, Run, Named()), s => Assert.False(s.Removed));
            Assert.Equal(pins.Head.Commit, await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.HeadName("p1")));
        }

        // Once nobody is at it, what nothing references goes, and no lock is left lying about.
        var after = await second.SweepAsync(f.Owner, Run, Named(), grace: TimeSpan.Zero);
        Assert.All(after, s => Assert.True(s.Removed, s.Why));
        Assert.Empty(f.OwnRefs());
        Assert.Empty(Locks());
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
        var combination = await PullRequestCombinations.PrepareAsync(window, f.Owner, Run, "c1", later, candidate);
        Assert.Equal(CombinationState.Clean, combination.State);
        // Refs of the run's own that this code didn't make, another run's, and one left by a fetch that never finished.
        f.Git(f.Owner, "update-ref", CandidateBuilder.RefOf(Run, "landing-l1"), f.B0);
        f.Git(f.Owner, "update-ref", CandidateBuilder.RefOf("run2", PullRequestRefs.HeadName("p1")), f.H1);
        f.Git(f.Owner, "update-ref", PullRequestRefs.Incoming(Run, "p9", "head"), f.B0);
        var before = f.Snapshot();

        // The run still starts from the first head; an action was approved for the combination's ref by name.
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = pins.Head.Commit };
        var referenced = PullRequestHeads.Referenced(run, more: [combination.Ref!]);
        Assert.Equal([f.H1, combination.Ref!], referenced.Order(StringComparer.Ordinal));
        // The run was saved, and long enough ago.
        foreach (var id in new[] { "p1", "p2", "c1" }) window.Saved(Run, id);
        var swept = await window.SweepAsync(f.Owner, Run, Named([.. referenced]), grace: TimeSpan.Zero);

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
        window.Saved(Run, "p1");
        var before = f.Snapshot();

        // Between the moment the refs were listed and the moment one goes, something points it somewhere else.
        var asked = new List<string>();
        var swept = await window.SweepAsync(f.Owner, Run, Named(), grace: TimeSpan.Zero, beforeRemoving: name =>
        {
            asked.Add(name);
            if (name == pins.Head.Ref) f.Git(f.Owner, "update-ref", name, f.B0);
            return Task.CompletedTask;
        });

        Assert.Equal([pins.Base.Ref, pins.Head.Ref], asked.Order(StringComparer.Ordinal));
        var head = swept.Single(s => s.Ref == pins.Head.Ref);
        Assert.False(head.Removed);
        Assert.Equal(f.H1, head.Commit);
        Assert.Contains("no longer what it was seen to be", head.Why);
        Assert.True(swept.Single(s => s.Ref == pins.Base.Ref).Removed);
        // It is where it was pointed, untouched; the other is gone.
        Assert.Equal([$"{pins.Head.Ref} {f.B0}"], f.OwnRefs());
        f.Untouched(before);
        pins = (await window.FetchAsync(f.Owner, Run, "p3", f.Source())).Pins!;
        f.Git(f.Owner, "update-ref", "-d", CandidateBuilder.RefOf(Run, "pr-p1-head"));

        // Whose a ref is, is read from its whole name: nothing else under LlamaTree's refs is this code's to remove.
        Assert.Equal("p3", PullRequestRefs.Owner(Run, pins.Head.Ref));
        Assert.Equal("c1", PullRequestRefs.Owner(Run, PullRequestRefs.Disposable(Run, "c1")));
        Assert.Equal("p1", PullRequestRefs.Owner(Run, PullRequestRefs.Incoming(Run, "p1", "base")));
        Assert.Null(PullRequestRefs.Owner("run2", pins.Head.Ref));
        Assert.Null(PullRequestRefs.Owner(Run, CandidateBuilder.RefOf(Run, "landing-l1")));
        Assert.Null(PullRequestRefs.Owner(Run, CandidateBuilder.RefOf(Run, "pr-p1-other")));
        Assert.Null(PullRequestRefs.Owner(Run, "refs/heads/work"));
        Assert.Null(PullRequestRefs.Owner(Run, PullRequestRefs.IncomingRoot + Run + "/p1/head/more"));

        // Fetched again under the same id, for the same commits: kept as it is, not made twice and not refused.
        Assert.True((await window.FetchAsync(f.Owner, Run, "p3", f.Source())).Ok);
        Assert.Equal(2, f.OwnRefs().Length);
    }

    // ---- whose settings git is given ----

    [Fact]
    public async Task The_code_under_test_reads_a_global_configuration_of_the_tests_own()
    {
        // So that a hooks folder, a filter or an attributes file of the machine's can't decide what these tests show.
        var mine = await PullRequestHeads.GitAsync(f.Options, f.Owner, ["config", "--global", "--get", "llamatree.test"]);
        Assert.Equal("isolated", mine.Text.Trim());
        var where = await PullRequestHeads.GitAsync(f.Options, f.Owner, ["config", "--show-origin", "--get", "llamatree.test"]);
        Assert.Contains("git-global-config", where.Text);
        // And what it is given on top outranks the repository's own: a hooks folder and an attributes file of the app's own, with nothing in them.
        Assert.StartsWith(f.Nothing.Replace('\\', '/'), (await PullRequestHeads.GitAsync(f.Options, f.Owner, ["config", "--get", "core.hooksPath"])).Text.Trim());
        Assert.StartsWith(f.Nothing.Replace('\\', '/'), (await PullRequestHeads.GitAsync(f.Options, f.Owner, ["config", "--get", "core.attributesFile"])).Text.Trim());
    }

    // ---- a name once given ----

    [Fact]
    public async Task A_name_once_given_to_a_commit_never_moves()
    {
        await f.TrustAsync();
        var window = Window();
        var pins = (await window.FetchAsync(f.Owner, Run, "p1", f.Source())).Pins!;
        var head = f.Advance("fix", ("notes.txt", "someone pushed\n"));
        var kept = f.OwnRefs();
        var before = f.Snapshot();

        // The pull request moved, and it is fetched again under the id the first go had.
        var again = await window.FetchAsync(f.Owner, Run, "p1", f.Source(head));

        Assert.Equal(HeadsStatus.AlreadyPinned, again.Status);
        Assert.False(again.Ok);
        Assert.Null(again.Pins);
        Assert.Contains("an id of its own", again.Message);
        Assert.Equal(kept, f.OwnRefs());
        Assert.Equal(f.H1, RefAt(pins.Head.Ref));
        // Under an id of its own it is fetched, and the first is as it was.
        var fresh = await window.FetchAsync(f.Owner, Run, "p2", f.Source(head));
        Assert.True(fresh.Ok, fresh.Status + ": " + fresh.Message);
        Assert.Equal((f.H1, head), (RefAt(pins.Head.Ref), RefAt(fresh.Pins!.Head.Ref)));
        // Keeping by name is the same: the commit there is, or a refusal.
        var same = await PullRequestHeads.PinAsync(f.Options, f.Owner, Run, PullRequestRefs.HeadName("p1"), f.H1);
        Assert.Equal((f.H1, pins.Head.Tree, pins.Head.Ref, null), (same.Pin!.Commit, same.Pin.Tree, same.Pin.Ref, same.Problem));
        Assert.Equal(((PinnedCommit?)null, HeadsStatus.AlreadyPinned), await PullRequestHeads.PinAsync(f.Options, f.Owner, Run, PullRequestRefs.HeadName("p1"), head));
        Assert.Equal(f.H1, RefAt(pins.Head.Ref));
        // Ids are written one way: capitals would be another name for the same file on some disks.
        Assert.False(PullRequestRefs.Id("P1"));
        Assert.Equal(HeadsStatus.Refused, (await window.FetchAsync(f.Owner, Run, "P1", f.Source(head))).Status);
        f.Untouched(before);
    }

    // ---- what is cleared up, and when ----

    [Fact]
    public async Task What_a_window_made_is_not_cleared_up_before_the_run_that_names_it_is_saved_nor_while_it_is_young()
    {
        await f.TrustAsync();
        var (maker, other) = (Window(), Window());
        var target = f.Advance("main", ("b.txt", "5\n"));
        var before = f.Snapshot();

        // Fetched and combined; the run that will name all this isn't written yet.
        var pins = (await maker.FetchAsync(f.Owner, Run, "p1", f.Source(target: target))).Pins!;
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(maker, f.Owner, Run, "c1", pins, candidate);
        Assert.Equal(CombinationState.Clean, combination.State);
        var merge = await PullRequestCombinations.ApproveMergeAsync(maker, f.Owner, combination, new MergeApproval(combination.Fingerprint, "decision-1"));
        Assert.Equal(MergeStatus.Made, merge.Status);
        var made = f.OwnRefs();
        Assert.Equal(5, made.Length);

        // Another window clears up meanwhile, told that nothing is referenced and to wait for nothing.
        var early = await other.SweepAsync(f.Owner, Run, Named(), grace: TimeSpan.Zero);
        Assert.Equal(5, early.Count);
        Assert.All(early, s => Assert.False(s.Removed, s.Ref));
        Assert.All(early, s => Assert.Contains("still at that preparation", s.Why));
        Assert.Equal(made, f.OwnRefs());
        Assert.All(await maker.SweepAsync(f.Owner, Run, Named(), grace: TimeSpan.Zero), s => Assert.False(s.Removed, s.Ref));
        Assert.Equal(["pr-run1.c1.lock", "pr-run1.p1.lock"], Locks());

        // The run is saved. From then on what it names decides, and what is young is left whatever is said.
        maker.Saved(Run, "p1");
        maker.Saved(Run, "c1");
        Assert.Empty(Locks());
        var young = await other.SweepAsync(f.Owner, Run, Named());
        Assert.All(young, s => Assert.False(s.Removed, s.Ref));
        Assert.All(young, s => Assert.Contains("less than 10 minutes ago", s.Why));
        Assert.Equal(made, f.OwnRefs());
        Assert.Empty(Locks());

        // Later, with a run that names the merge and its combination: those stay, the rest goes.
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.B0 };
        var later = await other.SweepAsync(f.Owner, Run, Named([.. PullRequestHeads.Referenced(run, [merge, combination.Ref])]), now: DateTime.UtcNow + PullRequestHeads.SweepGrace + TimeSpan.FromMinutes(1));
        Assert.Equal(
            [
                $"refs/llamatree/disposable/{Run}/c1 {combination.Commit}",
                $"refs/llamatree/engineering/{Run}/pr-c1-candidate {candidate}",   // a parent of the merge the record names
                $"refs/llamatree/engineering/{Run}/pr-c1-merge {merge.Commit}",
                $"refs/llamatree/engineering/{Run}/pr-p1-base {target}",           // the other parent
            ],
            f.OwnRefs());
        Assert.Equal(pins.Head.Ref, Assert.Single(later, s => s.Removed).Ref);
        // What couldn't be read whole removes nothing.
        Assert.All(await other.SweepAsync(f.Owner, Run, Named(PullRequestHeads.Everything), grace: TimeSpan.Zero), s => Assert.False(s.Removed));
        Assert.Equal(4, f.OwnRefs().Length);
        Assert.Empty(Locks());
        f.Untouched(before);
    }

    [Fact]
    public void Everything_a_run_or_a_record_names_is_referenced_wherever_it_is_written()
    {
        static string Id(char c) => new(c, 40);
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = Id('1') };
        run.Attempts.Add(new EngineeringAttempt { InputCommits = [Id('2'), Id('3')] });
        run.Operations.Add(new EngineeringOperation { InputCommit = Id('4') });
        run.Diagnoses.Add(new EngineeringDiagnosis { Candidate = Id('5') });
        var pin = new PinnedCommit(Id('6'), Id('7'), [Id('8')], CandidateBuilder.RefOf(Run, "pr-p1-head"));
        var pins = new PullRequestPins(Run, "p1", f.Source(Id('6'), Id('9')), pin, pin with { Commit = Id('9') }, Id('a'));
        var merge = new ApprovedMerge(MergeStatus.Made, "made", Id('b'), Id('c'), [Id('d'), Id('e')], CandidateBuilder.RefOf(Run, "pr-c1-merge"));
        var carried = new CarriedChange(CarryStatus.Carried, "carried", Id('f'), Squashed: [new CarriedCommit(Id('0'), "someone", "said")]);
        var sha256 = new string('a', 64);

        var referenced = PullRequestHeads.Referenced(run, [pins, merge, carried, null, new { Nested = new[] { new { Deep = "it says " + sha256 + " in a sentence" } }, Ref = PullRequestRefs.Disposable(Run, "c1") }],
            ["refs/heads/kept-by-name"]);

        foreach (var c in "123456789abcdef0") Assert.Contains(Id(c), referenced);
        Assert.Contains(sha256, referenced);
        Assert.Contains(CandidateBuilder.RefOf(Run, "pr-p1-head"), referenced);
        Assert.Contains(CandidateBuilder.RefOf(Run, "pr-c1-merge"), referenced);
        Assert.Contains(PullRequestRefs.Disposable(Run, "c1"), referenced);
        Assert.Contains("refs/heads/kept-by-name", referenced);
        Assert.DoesNotContain(PullRequestHeads.Everything, referenced);
        // Not an id: shorter, longer, or not of those characters.
        Assert.Empty(PullRequestHeads.Referenced(null, [new { A = new string('a', 39), B = new string('a', 41), C = new string('g', 40), D = new string('A', 40) }]));
    }

    // ---- where a copy is written, and what is written ----

    [Fact]
    public async Task A_copy_is_written_in_no_checkout_of_the_repository_whichever_of_them_it_is_asked_from()
    {
        // Another worktree of the owner's repository: asked from there, the owner's own folder is still a checkout.
        var linked = Path.Combine(f.Root, "linked");
        f.Git(f.Owner, "worktree", "add", "-q", "--detach", linked, f.B0);
        await f.TrustAsync();
        var pins = (await Window().FetchAsync(f.Owner, Run, "p1", f.Source())).Pins!;
        var before = f.Snapshot();

        foreach (var (from, into) in new[]
        {
            (linked, Path.Combine(f.Owner, "copy")), (linked, Path.Combine(f.Owner, ".git", "copy")), (linked, Path.Combine(f.Owner, ".git", "worktrees", "copy")),
            (linked, Path.Combine(linked, "copy")), (f.Owner, Path.Combine(linked, "deep", "copy")), (f.Owner, Path.Combine(f.Owner, ".git", "copy")),
        })
        {
            var written = await PullRequestCombinations.WriteOutAsync(f.Options, from, pins.Head.Commit, into);
            Assert.True(written.Problem?.Contains("inside a checkout") == true, $"{from} -> {into}: {written.Problem}");
            Assert.False(Directory.Exists(into), into);
        }
        // Beside them it is written, from either.
        var copy = Path.Combine(f.Root, "copy");
        Assert.Null((await PullRequestCombinations.WriteOutAsync(f.Options, linked, pins.Head.Commit, copy)).Problem);
        Assert.Equal("6\n", File.ReadAllText(Path.Combine(copy, "a.txt")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(f.Root, "*.index"));
        f.Untouched(before);
        Assert.Equal(f.B0, f.Git(linked, "rev-parse", "HEAD"));
        Assert.Equal("", f.Git(linked, "status", "--porcelain"));
    }

    [Fact]
    public async Task A_copy_is_the_commits_own_bytes_with_no_filter_run_and_a_file_Git_LFS_keeps_is_its_pointer()
    {
        var pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\nsize 12345\n";
        // The commit's own attributes ask for the owner's filter on every text file, for line endings to be changed, and for Git LFS.
        var head = f.Advance("fix", (".gitattributes", "*.txt filter=evil text eol=crlf\n*.bin filter=lfs diff=lfs merge=lfs -text\n"), ("big.bin", pointer), ("a.txt", "6\nand a line\n"));
        await f.TrustAsync();
        var pins = (await Window().FetchAsync(f.Owner, Run, "p1", f.Source(head))).Pins!;
        var before = f.Snapshot();
        var copy = Path.Combine(f.Root, "copy");

        var written = await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, pins.Head.Commit, copy);

        Assert.Null(written.Problem);
        Assert.Equal(1, written.LfsPointers);
        Assert.Contains("Git LFS pointer", written.Note);
        Assert.Equal(pointer, File.ReadAllText(Path.Combine(copy, "big.bin")));
        Assert.Equal("6\nand a line\n", File.ReadAllText(Path.Combine(copy, "a.txt")));
        f.Untouched(before);

        // Attributes of the repository's own, in no commit: git can't be told to leave them out, so nothing is written.
        PrCheckout.Write(f.Owner, ".git/info/attributes", "*.txt filter=evil\n");
        await f.TrustAsync();
        var other = Path.Combine(f.Root, "other");
        var refused = await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, pins.Head.Commit, other);
        Assert.Contains("info/attributes", refused.Problem);
        Assert.False(Directory.Exists(other));
        Assert.False(File.Exists(f.HookRan));
    }
}
