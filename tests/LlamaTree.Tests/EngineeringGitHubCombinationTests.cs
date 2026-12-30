using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// A pull request's candidate combined with the target it is into, in the person's repository as it is (a branch of
/// their own checked out, work not committed): the combination is a commit of its own beside the candidate and
/// GitHub's test merge, and none of the three is ever taken for another or published in another's place; a conflict
/// says where and what each side has, and is a task's to settle only within what was granted, as a proposal shown by
/// a diff; bringing the target into the branch is a merge the person approved, and a new candidate; and the head and
/// base are held against GitHub as it is before scheduling, before accepting a result and before publication, with
/// what was shown before kept as history. In the non-parallel collection because the trust store is the process's.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubCombinationTests : IDisposable
{
    private const string Run = PrCheckout.Run;

    /// <summary>What a sweep is told is still relied on, asked when it comes to each preparation.</summary>
    private static Func<Task<IReadOnlyCollection<string>>> Named(params string[] names) => () => Task.FromResult<IReadOnlyCollection<string>>(names);

    private readonly PrCheckout f = new();
    private readonly PullRequestHeads w;
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubCombinationTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        w = new PullRequestHeads(f.State, f.Options);
    }

    public void Dispose()
    {
        w.Dispose();
        f.Dispose();
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
    }

    private async Task<PullRequestPins> PinsAsync(string id, string? head = null, string? target = null)
    {
        await f.TrustAsync();
        var fetch = await w.FetchAsync(f.Owner, Run, id, f.Source(head, target));
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        return fetch.Pins!;
    }

    /// <summary>
    /// The one look before publication, with the pull request just read as <paramref name="now"/> says (what GitHub's
    /// own merge is, known), its branch one of the repository it is into, and a scope that names the fixture's files.
    /// </summary>
    private async Task<Revalidation> PublishAsync(PullRequestPins pins, PullRequestCombination combination, string publish, HeadsObservation now, CandidateTerms? terms = null, string[]? scope = null) =>
        (await PermitAsync(pins, combination, publish, now, terms, scope)).Check;

    /// <summary>The same look, with what it permits.</summary>
    private Task<PublicationCheck> PermitAsync(PullRequestPins pins, PullRequestCombination combination, string publish, HeadsObservation now, CandidateTerms? terms = null, string[]? scope = null) =>
        PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, pins, combination, publish, scope ?? Files, f.Binding(HeadKind.Branch, now.Head, now.Base), now with { MergeKnown = true }, terms);

    private static readonly string[] Files = ["a.txt", "b.txt", "notes.txt"];

    private string RefAt(string name) => f.TryGit(f.Owner, null, "rev-parse", "--verify", "-q", name).Output;
    private string Parents(string commit) => f.Git(f.Owner, "show", "-s", "--format=%P", commit);
    private string Tree(string commit) => f.Git(f.Owner, "rev-parse", commit + "^{tree}");

    // ---- three commits, never one for another ----

    [Fact]
    public async Task The_combination_is_a_commit_of_its_own_beside_the_candidate_and_GitHubs_test_merge()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var m = new PrTestMerge(f.Pull(f.H1, target), [target, f.H1]);
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var before = f.Snapshot();

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate, m);

        Assert.Equal(CombinationState.Clean, combination.State);
        Assert.True(combination.Testable);
        var x = combination.Commit!;
        // Three commits: the candidate, the combination made here, and GitHub's. And the head and base beside them.
        Assert.Equal(5, new[] { candidate, x, m.Commit, f.H1, target }.Distinct().Count());
        Assert.Equal((candidate, target, f.H1, m.Commit), (combination.Candidate, combination.Target, combination.Head, combination.TestMerge));
        Assert.Equal([target, candidate], combination.Parents);
        Assert.Equal($"{target} {candidate}", Parents(x));
        Assert.Equal((Tree(x), Tree(candidate), Tree(target)), (combination.Tree, combination.CandidateTree, combination.TargetTree));
        Assert.NotEqual(combination.Tree, combination.CandidateTree);
        Assert.Equal(("7", "5"), (f.Show(f.Owner, x, "a.txt"), f.Show(f.Owner, x, "b.txt")));
        // Kept where nothing is published from, and saying so of itself.
        Assert.Equal($"refs/llamatree/disposable/{Run}/c1", combination.Ref);
        Assert.True(PullRequestRefs.IsDisposable(combination.Ref));
        Assert.Equal(x, RefAt(combination.Ref!));
        Assert.Contains(PullRequestCombinations.Marker + $" {Run}/c1", f.Git(f.Owner, "show", "-s", "--format=%B", x));
        // GitHub's merge was never fetched: it is an id that was read, and nothing more.
        Assert.NotEqual(0, f.TryGit(f.Owner, null, "cat-file", "-e", m.Commit).Code);
        f.Untouched(before);
    }

    [Fact]
    public async Task A_combination_of_the_very_commits_GitHub_merged_is_still_not_GitHubs_merge()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var m = new PrTestMerge(f.Pull(f.H1, target), [target, f.H1]);
        var pins = await PinsAsync("p1", target: target);

        // The candidate is the head itself: the same two parents and the same files as GitHub's merge.
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, f.H1, m);

        Assert.Equal(CombinationState.Clean, combination.State);
        Assert.Equal(m.Parents, combination.Parents);
        Assert.Equal(f.Git(f.Seed, "rev-parse", m.Commit + "^{tree}"), combination.Tree);
        Assert.NotEqual(m.Commit, combination.Commit);
    }

    [Fact]
    public async Task GitHubs_test_merge_is_never_what_is_combined_and_never_published()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var m = new PrTestMerge(f.Pull(f.H1, target), [target, f.H1]);
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        // Here this once, as if something had fetched it: being in the repository doesn't make it a candidate.
        f.Git(f.Owner, "fetch", "-q", "--no-write-fetch-head", "--no-tags", "--no-prune", "--refmap=", f.Remote, "refs/pull/7/merge:refs/llamatree/seen-m");
        f.Git(f.Owner, "update-ref", "-d", "refs/llamatree/seen-m");
        var before = f.Snapshot();
        var now = new HeadsObservation(f.H1, target, m);

        var asCandidate = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, m.Commit, m);
        var clean = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, candidate, m);

        Assert.Equal(CombinationState.Refused, asCandidate.State);
        Assert.Contains("GitHub's own test merge", asCandidate.Note);
        Assert.Null(asCandidate.Commit);
        Assert.Equal([$"refs/llamatree/disposable/{Run}/c2"], f.OwnRefs().Select(r => r.Split(' ')[0]).Where(PullRequestRefs.IsDisposable));

        // Published: neither GitHub's merge, nor the combination, nor anything built on either. Only the candidate.
        Task<string?> Refusal(string commit) => PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c2", commit, f.H1, m);
        Assert.Contains("GitHub's own test merge", await Refusal(m.Commit));
        Assert.Contains("made here to be tested", await Refusal(clean.Commit!));
        Assert.Contains("isn't one the person approved", await Refusal(f.CommitOn(f.Owner, m.Commit, ("notes.txt", "on top\n"))));
        Assert.Contains("isn't one the person approved", await Refusal(f.CommitOn(f.Owner, clean.Commit!, ("notes.txt", "on top\n"))));
        Assert.Null(await Refusal(candidate));
        Assert.NotNull(await Refusal(candidate[..12]));
        // Only the commit the combination keeps as its candidate: not another change to the head, however harmless.
        Assert.Contains("not the one this combination keeps", await Refusal(f.CommitOn(f.Owner, f.H1, ("a.txt", "8\n"))));
        Assert.Contains("not the one this combination keeps", await Refusal(f.H1));

        foreach (var wrong in new[] { clean.Commit!, m.Commit })
        {
            var publish = await PublishAsync(pins, clean, wrong, now);
            Assert.False(publish.Proceed);
            Assert.Equal(RevalidationState.Refused, publish.State);
        }
        Assert.True((await PublishAsync(pins, clean, candidate, now)).Proceed);

        // The ref that kept the combination gone, the commit still says what it is.
        f.Git(f.Owner, "update-ref", "-d", clean.Ref!);
        Assert.NotNull(await Refusal(clean.Commit!));
        Assert.Contains("says of itself", await Refusal(f.CommitOf(candidate, PullRequestCombinations.Marker + " somewhere/else", f.H1)));
        f.Untouched(before);
    }

    [Fact]
    public async Task A_candidate_that_already_holds_the_target_is_what_is_tested_and_nothing_is_combined()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);

        Assert.Equal(CombinationState.UpToDate, combination.State);
        Assert.Null(combination.Commit);
        // The candidate itself is kept, by the run's own ref, for as long as the combination is.
        Assert.Equal(candidate, await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.CandidateName("c1")));
        Assert.Equal(Tree(candidate), combination.Tree);
        Assert.DoesNotContain(f.OwnRefs(), r => PullRequestRefs.IsDisposable(r.Split(' ')[0]));
        Assert.True((await PublishAsync(pins, combination, candidate, new HeadsObservation(f.H1, f.B0))).Proceed);
    }

    [Fact]
    public async Task A_candidate_that_is_not_a_change_to_the_pinned_head_is_not_combined()
    {
        var pins = await PinsAsync("p1");
        var elsewhere = f.CommitOn(f.Owner, f.B0, ("b.txt", "5\n"));

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, elsewhere);

        Assert.Equal(CombinationState.Refused, combination.State);
        Assert.Contains("doesn't build on", combination.Note);
        Assert.Equal(CombinationState.Refused, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c-1", pins, f.H1)).State);
        Assert.Equal(CombinationState.Refused, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, "fix")).State);
    }

    // ---- conflicts ----

    [Fact]
    public async Task A_conflict_names_the_paths_and_the_three_inputs_and_a_task_may_settle_it_only_within_what_was_granted()
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var before = f.Snapshot();

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);

        Assert.Equal(CombinationState.Conflict, combination.State);
        Assert.False(combination.Testable);
        Assert.Null(combination.Commit);
        Assert.Empty(combination.Parents);
        // The three inputs: what both build on, the target, the candidate. And what each has in the file.
        Assert.Equal((f.B0, target, candidate), (combination.MergeBase, combination.Target, combination.Candidate));
        var path = Assert.Single(combination.Conflicts);
        Assert.Equal(("a.txt", ConflictKind.Content), (path.Path, path.Kind));
        Assert.Equal((RefAt(f.B0 + ":a.txt"), RefAt(target + ":a.txt"), RefAt(candidate + ":a.txt")), (path.Base, path.Ours, path.Theirs));
        Assert.Contains("<<<<<<<", f.Show(f.Owner, combination.AutoTree!, "a.txt"));
        Assert.DoesNotContain(f.OwnRefs(), r => PullRequestRefs.IsDisposable(r.Split(' ')[0]));

        // Nobody granted anything: a person's. Granted for other files, or for no files: still a person's.
        Assert.Equal([HumanReview.NoGrant], path.Human);
        Assert.False(PullRequestCombinations.Plan(combination, null).TaskPermitted);
        Assert.False(PullRequestCombinations.Plan(combination, new ResolutionGrant([])).TaskPermitted);
        var other = PullRequestCombinations.Plan(combination, new ResolutionGrant(["b.txt", "docs/"]));
        Assert.False(other.TaskPermitted);
        Assert.Equal([HumanReview.OutsideScope], Assert.Single(other.Human).Human);
        // Granted for that file: a task may propose, and may touch that file only.
        var plan = PullRequestCombinations.Plan(combination, new ResolutionGrant(["a.txt"]));
        Assert.True(plan.TaskPermitted);
        Assert.Equal(["a.txt"], plan.TaskScope);
        Assert.Empty(plan.Human);

        // And with a conflict there is nothing to publish on.
        var publish = await PublishAsync(pins, combination, candidate, new HeadsObservation(f.H1, target));
        Assert.False(publish.Proceed);
        Assert.Contains("in conflict", publish.Why);
        f.Untouched(before);
    }

    [Theory]
    [InlineData("delete", ConflictKind.Delete, HumanReview.AmbiguousDelete)]
    [InlineData("binary", ConflictKind.Binary, HumanReview.Binary)]
    [InlineData("submodule", ConflictKind.Submodule, HumanReview.Submodule)]
    [InlineData("generated", ConflictKind.Content, HumanReview.Generated)]
    [InlineData("protected", ConflictKind.Content, HumanReview.Protected)]
    [InlineData("saidProtected", ConflictKind.Content, HumanReview.Protected)]
    public async Task A_conflict_no_task_settles_is_a_persons_whatever_was_granted(string what, string kind, string reason)
    {
        var file = what switch { "binary" => "data.bin", "submodule" => "sub", "generated" => "package-lock.json", "protected" => ".github/workflows/build.yml", "saidProtected" => "notes.txt", _ => "a.txt" };
        string target, candidate;
        switch (what)
        {
            case "delete":
                target = f.Advance("main", ("a.txt", null));
                break;
            case "binary":
                f.Git(f.Seed, "switch", "-q", "main");
                File.WriteAllBytes(Path.Combine(f.Seed, "data.bin"), [0, 9, 9, 0, 9]);
                target = f.Advance("main", ("notes.txt", "with the binary\n"));
                break;
            case "submodule":
                f.Git(f.Seed, "switch", "-q", "main");
                f.Git(f.Seed, "update-index", "--add", "--cacheinfo", $"160000,{f.B0},sub");
                f.Git(f.Seed, "commit", "-q", "-m", "a submodule");
                f.Git(f.Seed, "push", "-q", "origin", "main");
                target = f.Git(f.Seed, "rev-parse", "HEAD");
                break;
            default:
                target = f.Advance("main", (file, "the target's\n"));
                break;
        }
        var pins = await PinsAsync("p1", target: target);
        candidate = what switch
        {
            "binary" => f.CommitOn(f.Owner, f.H1, (file, "\0the candidate's\0")),
            "submodule" => f.CommitOn(f.Owner, f.H1, (file, "160000," + f.H1)),
            _ => f.CommitOn(f.Owner, f.H1, (file, "the candidate's\n")),
        };
        // Everything is granted that can be: the file itself and the whole repository beside it.
        var grant = new ResolutionGrant([file, "src/", ".github/", "a.txt", "notes.txt", "sub", "data.bin", "package-lock.json"], what == "saidProtected" ? ["Notes.txt"] : null);

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate, grant: grant);

        Assert.Equal(CombinationState.Conflict, combination.State);
        var path = Assert.Single(combination.Conflicts, p => p.Path == file);
        Assert.Equal(kind, path.Kind);
        Assert.Contains(reason, path.Human);
        Assert.Contains(reason, combination.Review);
        var plan = PullRequestCombinations.Plan(combination, grant);
        Assert.False(plan.TaskPermitted);
        Assert.Empty(plan.TaskScope);
        Assert.Contains(plan.Human, p => p.Path == file && p.Human.Contains(reason));
        // And a resolution handed in all the same is not taken.
        var handed = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, candidate, grant);
        Assert.Equal(CombinationState.Conflict, handed.State);
        Assert.Null(handed.Commit);
        Assert.Contains(reason, handed.Review);
    }

    [Fact]
    public async Task A_resolution_within_the_grant_is_a_proposal_explained_by_a_diff_and_never_the_candidate()
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var grant = new ResolutionGrant(["a.txt"]);
        var proposed = f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n"));
        var before = f.Snapshot();

        var resolved = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, proposed, grant);

        Assert.Equal(CombinationState.Resolved, resolved.State);
        Assert.Empty(resolved.Review);
        var x = resolved.Commit!;
        Assert.Equal(4, new[] { x, proposed, candidate, target }.Distinct().Count());
        Assert.Equal($"{target} {candidate}", Parents(x));
        Assert.Equal((Tree(proposed), "5 and 7"), (resolved.Tree, f.Show(f.Owner, x, "a.txt")));
        // The diff is against both sides at once, and shows what was chosen where they differed.
        Assert.Contains("a.txt", resolved.Explanation);
        Assert.Contains("++5 and 7", resolved.Explanation);
        Assert.Contains("- 5", resolved.Explanation);
        Assert.Contains(" -7", resolved.Explanation);
        // Kept as any combination is: to be tested, never to be published; and it is not what is published in its stead.
        Assert.True(PullRequestRefs.IsDisposable(resolved.Ref));
        Assert.Equal(x, RefAt(resolved.Ref!));
        Assert.NotNull(await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c1", x, f.H1));
        var publish = await PublishAsync(pins, resolved, candidate, new HeadsObservation(f.H1, target));
        Assert.False(publish.Proceed);
        Assert.Contains("approved as a merge", publish.Why);
        f.Untouched(before);

        // Without a grant the very same proposal is not taken.
        var ungranted = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, proposed, null);
        Assert.Equal(CombinationState.Conflict, ungranted.State);
        Assert.Contains(HumanReview.NoGrant, ungranted.Review);
    }

    [Theory]
    [InlineData("theirs", HumanReview.OneSideWhole)]
    [InlineData("ours", HumanReview.OneSideWhole)]
    [InlineData("untouched", HumanReview.MarkersLeft)]
    [InlineData("markers", HumanReview.MarkersLeft)]
    [InlineData("halfMarkers", HumanReview.MarkersLeft)]
    [InlineData("shortMarkers", HumanReview.MarkersLeft)]
    [InlineData("longMarkers", HumanReview.MarkersLeft)]
    [InlineData("baseMarker", HumanReview.MarkersLeft)]
    [InlineData("runnable", HumanReview.ModeChange)]
    [InlineData("link", HumanReview.ModeChange)]
    [InlineData("theirsAndABlank", HumanReview.OneSideWhole)]
    [InlineData("oursOtherEndings", HumanReview.OneSideWhole)]
    [InlineData("deleted", HumanReview.AmbiguousDelete)]
    [InlineData("more", HumanReview.ScopeExpansion)]
    public async Task A_resolution_that_takes_a_side_whole_leaves_the_conflict_marked_or_changes_more_is_a_persons(string what, string reason)
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        // Everything granted, so that it is the resolution itself that is turned down.
        var grant = new ResolutionGrant(["a.txt", "b.txt"]);
        var proposed = what switch
        {
            "theirs" => candidate,
            "ours" => f.CommitOn(f.Owner, candidate, ("a.txt", "5\n")),
            "untouched" => f.Git(f.Owner, "commit-tree", combination.AutoTree!, "-p", candidate, "-m", "as git left it"),
            "markers" => f.CommitOn(f.Owner, candidate, ("a.txt", "<<<<<<< ours\n5\n=======\n7 or so\n>>>>>>> theirs\n")),
            // The opening marker taken out and the rest left; markers of another size, as an attribute can ask for.
            "halfMarkers" => f.CommitOn(f.Owner, candidate, ("a.txt", "5\n=======\n7\n>>>>>>> theirs\n")),
            "shortMarkers" => f.CommitOn(f.Owner, candidate, ("a.txt", "<<< ours\n5\n===\n7 or so\n>>> theirs\n")),
            "longMarkers" => f.CommitOn(f.Owner, candidate, ("a.txt", "<<<<<<<<<< ours\n5\n==========\n7 or so\n>>>>>>>>>> theirs\n")),
            "baseMarker" => f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n||||||| base\n4\n")),
            // Another kind of file where the two sides had an ordinary one.
            "runnable" => f.CommitOn(f.Owner, candidate, ("a.txt", "mode:100755:5 and 7\n")),
            "link" => f.CommitOn(f.Owner, candidate, ("a.txt", "mode:120000:b.txt")),
            // One side whole, but for what says nothing.
            "theirsAndABlank" => f.CommitOn(f.Owner, candidate, ("a.txt", "7 \n")),
            "oursOtherEndings" => f.CommitOn(f.Owner, candidate, ("a.txt", "5\r\n\r\n")),
            "deleted" => f.CommitOn(f.Owner, candidate, ("a.txt", null)),
            _ => f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n"), ("b.txt", "while I was there\n")),
        };

        var handed = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, proposed, grant);

        Assert.Equal(CombinationState.Conflict, handed.State);
        Assert.Null(handed.Commit);
        Assert.Null(handed.Explanation);
        Assert.Contains(reason, handed.Review);
        Assert.DoesNotContain(f.OwnRefs(), r => PullRequestRefs.IsDisposable(r.Split(' ')[0]));
    }

    // ---- bringing the target into the branch ----

    [Fact]
    public async Task Bringing_the_target_into_the_branch_is_a_merge_the_person_approved_and_a_new_candidate()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var now = new HeadsObservation(f.H1, target);
        var before = f.Snapshot();

        // An approval of something else, or of none, makes nothing.
        var other = await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, combination, new MergeApproval((combination with { Candidate = f.H1 }).Fingerprint, "decision-1"));
        Assert.Equal(MergeStatus.Refused, other.Status);
        Assert.Null(other.Commit);
        Assert.Equal(MergeStatus.Refused, (await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, combination, new MergeApproval(combination.Fingerprint, ""))).Status);

        var merge = await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, combination, new MergeApproval(combination.Fingerprint, "decision-1"));

        Assert.Equal(MergeStatus.Made, merge.Status);
        var c2 = merge.Commit!;
        // A commit of its own: the candidate first, the target second; the files that were combined; not the combination.
        Assert.Equal(4, new[] { c2, combination.Commit!, candidate, target }.Distinct().Count());
        Assert.Equal([candidate, target], merge.Parents);
        Assert.Equal($"{candidate} {target}", Parents(c2));
        Assert.Equal((combination.Tree, Tree(c2)), (merge.Tree, merge.Tree));
        Assert.Equal(CandidateBuilder.RefOf(Run, "pr-c1-merge"), merge.Ref);
        Assert.False(PullRequestRefs.IsDisposable(merge.Ref));
        Assert.Equal(c2, await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.MergeName("c1")));
        Assert.DoesNotContain(PullRequestCombinations.Marker, f.Git(f.Owner, "show", "-s", "--format=%B", c2));
        // The combination stays unpublishable; the approved merge is not refused for being one.
        var terms = new CandidateTerms(Approved: [merge]);
        Assert.NotNull(await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c1", combination.Commit!, f.H1, terms: terms));
        // The merge is what a combination of its own may publish, and only while the run says it was approved.
        Assert.Contains("not the one this combination keeps", await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c1", c2, f.H1, terms: terms));

        // A new candidate: what was combined for the earlier one says nothing of it, and it is combined anew.
        var stale = await PublishAsync(pins, combination, c2, now);
        Assert.False(stale.Proceed);
        Assert.Contains("not the candidate that was combined", stale.Why);
        var unsaid = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c9", pins, c2);
        Assert.Equal(CombinationState.Refused, unsaid.State);
        Assert.Contains("isn't one the person approved", unsaid.Note);
        var anew = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, c2, terms: terms);
        Assert.Equal(CombinationState.UpToDate, anew.State);
        Assert.Null(await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c2", c2, f.H1, terms: terms));
        Assert.NotNull(await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c2", c2, f.H1));
        Assert.False((await PublishAsync(pins, anew, c2, now)).Proceed);
        Assert.True((await PublishAsync(pins, anew, c2, now, terms)).Proceed);

        // Approved again: the merge there was, not a second one, and the name it was kept under has not moved.
        var again = await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, combination, new MergeApproval(combination.Fingerprint, "decision-1"));
        Assert.Equal((MergeStatus.Made, c2), (again.Status, again.Commit));
        Assert.Equal(c2, RefAt(merge.Ref!));
        f.Untouched(before);
    }

    [Fact]
    public async Task A_resolution_becomes_part_of_the_branch_only_as_an_approved_merge()
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var conflict = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var resolved = await PullRequestCombinations.ResolveAsync(w, f.Owner, conflict, f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n")), new ResolutionGrant(["a.txt"]));

        // An approval given while it was still a conflict is not an approval of the resolution.
        Assert.Equal(MergeStatus.Refused, (await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, conflict, new MergeApproval(conflict.Fingerprint, "decision-1"))).Status);
        Assert.Equal(MergeStatus.Refused, (await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, resolved, new MergeApproval(conflict.Fingerprint, "decision-1"))).Status);
        var merge = await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, resolved, new MergeApproval(resolved.Fingerprint, "decision-2"));

        Assert.Equal(MergeStatus.Made, merge.Status);
        Assert.NotEqual(resolved.Commit, merge.Commit);
        Assert.Equal($"{candidate} {target}", Parents(merge.Commit!));
        Assert.Equal("5 and 7", f.Show(f.Owner, merge.Commit!, "a.txt"));
        var terms = new CandidateTerms(Approved: [merge]);
        Assert.Equal(CombinationState.UpToDate, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, merge.Commit!, terms: terms)).State);
        Assert.Null(await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c2", merge.Commit!, f.H1, terms: terms));
    }

    // ---- looking again ----

    [Fact]
    public async Task While_nothing_moved_work_is_scheduled_a_result_within_its_scope_accepted_and_publication_prepared()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var now = HeadsObservation.Of(f.Binding());

        var schedule = await PullRequestCombinations.BeforeSchedulingAsync(f.Options, f.Owner, pins, now);
        var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, ["b.txt"], now, combination);
        var publish = await PublishAsync(pins, combination, candidate, now);

        Assert.Equal((RevalidationStage.Scheduling, RevalidationStage.Accepting, RevalidationStage.Publication), (schedule.Stage, accept.Stage, publish.Stage));
        Assert.All(new[] { schedule, accept, publish }, r => Assert.Equal((RevalidationState.Current, true, false, false), (r.State, r.Proceed, r.FreshCombination, r.NewDecision)));
        Assert.All(new[] { schedule, accept, publish }, r => Assert.Null(r.History));

        // A result outside what it may change, or not made on the pinned head, is not accepted.
        var outside = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, ["a.txt"], now);
        Assert.Equal((RevalidationState.Refused, false), (outside.State, outside.Proceed));
        Assert.Contains("outside what the task may change", outside.Why);
        Assert.False((await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, f.CommitOn(f.Owner, f.B0, ("b.txt", "5\n")), ["b.txt"], now)).Proceed);
        // What was read doesn't name commits: nothing goes on.
        Assert.False((await PullRequestCombinations.BeforeSchedulingAsync(f.Options, f.Owner, pins, new HeadsObservation("fix", "main"))).Proceed);
    }

    [Fact]
    public async Task A_base_that_moved_invalidates_the_combination_which_is_kept_as_history_and_made_afresh()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var first = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var target = f.Advance("main", ("notes.txt", "moved on\n"));
        var now = new HeadsObservation(f.H1, target);

        var schedule = await PullRequestCombinations.BeforeSchedulingAsync(f.Options, f.Owner, pins, now);
        var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, ["b.txt"], now, first);
        var publish = await PublishAsync(pins, first, candidate, now);

        Assert.All(new[] { schedule, accept, publish }, r => Assert.Equal((RevalidationState.BaseMoved, false, true, false), (r.State, r.Proceed, r.FreshCombination, r.NewDecision)));
        // What was shown before is history: all it was, and that it no longer stands.
        Assert.Null(schedule.History);
        foreach (var history in new[] { accept.History!, publish.History! })
        {
            Assert.Equal((CombinationState.Superseded, CombinationState.UpToDate), (history.State, history.Earlier));
            Assert.Equal((first.Id, first.Candidate, first.Target, first.Head, first.Tree), (history.Id, history.Candidate, history.Target, history.Head, history.Tree));
            Assert.Contains("moved", history.SupersededWhy);
            Assert.False(history.Testable);
        }
        Assert.Equal(f.B0, await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.BaseName("p1")));

        // Afresh: pinned again, combined again, under ids of its own. The earlier one is of no use to it.
        var again = await PinsAsync("p2", target: target);
        var second = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", again, candidate);
        Assert.Equal(CombinationState.Clean, second.State);
        Assert.Equal((target, candidate), (second.Target, second.Candidate));
        Assert.True((await PublishAsync(again, second, candidate, now)).Proceed);
        Assert.False((await PublishAsync(again, first, candidate, now)).Proceed);
        Assert.False((await PublishAsync(again, publish.History!, candidate, now)).Proceed);
    }

    [Fact]
    public async Task A_base_that_moved_into_a_conflict_invalidates_the_combination_too()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var first = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        Assert.True(first.Testable);
        var target = f.Advance("main", ("b.txt", "9\n"));
        var now = new HeadsObservation(f.H1, target);

        Assert.False((await PublishAsync(pins, first, candidate, now)).Proceed);
        var again = await PinsAsync("p2", target: target);
        var second = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", again, candidate);

        Assert.Equal(CombinationState.Conflict, second.State);
        Assert.Equal(["b.txt"], second.Conflicts.Select(p => p.Path));
        var publish = await PublishAsync(again, second, candidate, now);
        Assert.Equal((RevalidationState.Refused, false), (publish.State, publish.Proceed));
    }

    [Fact]
    public async Task A_head_that_moved_stops_all_three_and_asks_for_a_new_decision()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var head = f.Advance("fix", ("notes.txt", "someone pushed\n"));
        var now = new HeadsObservation(head, f.B0);

        // Its commit isn't here yet: how it moved can't be said, and it is taken for the worse.
        var unseen = await PullRequestCombinations.BeforeSchedulingAsync(f.Options, f.Owner, pins, now);
        Assert.Equal((RevalidationState.HeadMoved, false, true, true), (unseen.State, unseen.Proceed, unseen.FreshCombination, unseen.NewDecision));

        await PinsAsync("p2", head: head);
        var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, ["b.txt"], now, combination);
        var publish = await PublishAsync(pins, combination, candidate, now);
        Assert.All(new[] { accept, publish }, r => Assert.Equal((RevalidationState.HeadAdvanced, false, true, true), (r.State, r.Proceed, r.FreshCombination, r.NewDecision)));
        Assert.Equal(CombinationState.Superseded, publish.History!.State);
    }

    [Fact]
    public async Task A_change_carried_across_a_rewrite_is_a_new_candidate_with_a_new_diff_and_no_decision()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var rewritten = f.Rewrite(("a.txt", "8\n"));
        var now = new HeadsObservation(rewritten, f.B0);
        var again = await PinsAsync("p2", head: rewritten);
        var before = f.Snapshot();

        var publish = await PublishAsync(pins, combination, candidate, now);
        Assert.Equal((RevalidationState.Rewritten, false, true, true), (publish.State, publish.Proceed, publish.FreshCombination, publish.NewDecision));
        Assert.Contains("rewritten", publish.Why);

        var carried = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, candidate, again);

        Assert.Equal(CarryStatus.Carried, carried.Status);
        Assert.True(carried.NeedsDecision);
        var c2 = carried.Commit!;
        Assert.NotEqual(candidate, c2);
        Assert.Equal(rewritten, Parents(c2));
        Assert.Equal(("8", "5"), (f.Show(f.Owner, c2, "a.txt"), f.Show(f.Owner, c2, "b.txt")));
        Assert.Equal(CandidateBuilder.RefOf(Run, "pr-p2-carried"), carried.Ref);
        Assert.Equal(c2, await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.CarriedName("p2")));
        // A diff of its own, from the new head: the one to show and decide on.
        Assert.Contains("+5", carried.Diff);
        Assert.Contains("b.txt", carried.Diff);
        Assert.DoesNotContain("a.txt", carried.Diff);
        Assert.StartsWith("sha256:", carried.DiffDigest);
        Assert.StartsWith("sha256:", carried.EarlierDiffDigest);
        // The earlier combination was of another candidate on another head: it doesn't stand for this one.
        Assert.False((await PublishAsync(again, combination, c2, now)).Proceed);
        Assert.Equal(CombinationState.UpToDate, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", again, c2)).State);
        // The commit it was made of became one: who wrote it and what it said is kept beside it, and said in it.
        var was = Assert.Single(carried.Squashed!);
        Assert.Equal((candidate, "Pull Request Fixture <fixture@example.invalid>"), (was.Commit, was.Author));
        Assert.StartsWith("a worker's commit", was.Message);
        Assert.Contains("Carried: " + candidate[..7], f.Git(f.Owner, "show", "-s", "--format=%B", c2));
        // Carried again under the same id: the one there was. Another change under it: refused, and nothing moved.
        Assert.Equal(c2, (await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, candidate, again)).Commit);
        var other = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, f.CommitOn(f.Owner, f.H1, ("b.txt", "6\n")), again);
        Assert.Equal(CarryStatus.Refused, other.Status);
        Assert.Equal(c2, RefAt(carried.Ref!));
        f.Untouched(before);
    }

    [Fact]
    public async Task A_change_that_does_not_apply_to_the_rewritten_branch_is_not_carried()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var again = await PinsAsync("p2", head: f.Rewrite(("a.txt", "8\n")));

        var carried = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, candidate, again);

        Assert.Equal(CarryStatus.Conflict, carried.Status);
        Assert.Equal(["a.txt"], carried.Conflicts);
        Assert.False(carried.NeedsDecision);
        Assert.Null(carried.Commit);
        Assert.Null(await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.CarriedName("p2")));
        Assert.Equal(CarryStatus.Refused, (await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, f.H1, again)).Status);
    }

    // ---- as a landing is prepared, against the pinned base ----

    private static Func<Task<HeadsObservation?>> Still(string head, string target) => () => Task.FromResult<HeadsObservation?>(PrCheckout.Seen(head, target));

    [Fact]
    public async Task What_would_land_is_prepared_against_the_pinned_base_in_a_pull_requests_own_words_and_is_never_published()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        using var data = new TempFolder();
        var checks = new CheckRunner(new EngineeringStore(data.Path));
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1 };
        var before = f.Snapshot();

        var (landing, evidence) = await PullRequestCombinations.LandingAsync(f.Options, run, pins, candidate, Still(f.H1, target), checks, "l1", new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc));

        // The base that was pinned: not the branch the folder has checked out, which is read as it always was.
        Assert.Equal((target, "main"), (landing.Tip, landing.Branch));
        Assert.Equal((f.Local, "work"), await EngineeringLandings.WhereAsync(f.Owner));
        Assert.Equal((candidate, Tree(candidate), Tree(target)), (landing.Result, landing.ResultTree, landing.TipTree));
        Assert.Equal($"{target} {candidate}", Parents(landing.Commit!));
        Assert.Equal(landing.Commit, RefAt(CandidateBuilder.RefOf(Run, "landing-l1")));
        // A run with no checks has nothing to show of the two together; said of a pull request, not of a folder.
        Assert.Equal(LandingOutcome.NotPassed, landing.Outcome);
        Assert.Empty(evidence);
        Assert.False(landing.Takeable);
        Assert.Contains("pull request's base", landing.Note);
        Assert.DoesNotContain("your", landing.Note, StringComparison.OrdinalIgnoreCase);

        // What was combined to be checked says so of itself, and neither it nor anything made on it is published or accepted.
        Assert.Contains(PullRequestCombinations.Marker + $" {Run}/landing-l1", f.Git(f.Owner, "show", "-s", "--format=%B", landing.Commit!));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var onIt = f.CommitOn(f.Owner, landing.Commit!, ("notes.txt", "on top\n"));
        foreach (var wrong in new[] { landing.Commit!, onIt })
        {
            Assert.NotNull(await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c1", wrong, f.H1));
            Assert.False((await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, wrong, Files, PrCheckout.Seen(f.H1, target))).Proceed);
            Assert.False((await PublishAsync(pins, combination, wrong, PrCheckout.Seen(f.H1, target))).Proceed);
            Assert.Equal(CombinationState.Refused, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c5", pins, wrong)).State);
        }

        var conflicting = f.CommitOn(f.Owner, f.H1, ("b.txt", "9\n"));
        var (conflict, _) = await PullRequestCombinations.LandingAsync(f.Options, run, pins, conflicting, Still(f.H1, target), checks, "l2", DateTime.UtcNow);
        Assert.Equal(LandingOutcome.Conflict, conflict.Outcome);
        Assert.Null(conflict.Commit);
        Assert.Contains("The pull request's base and the result change the same lines in b.txt", conflict.Note);
        Assert.DoesNotContain("your", conflict.Note, StringComparison.OrdinalIgnoreCase);
        f.Untouched(before);
    }

    [Fact]
    public async Task A_landing_is_not_prepared_for_a_pull_request_that_moved_meanwhile_or_a_result_that_is_more_than_a_change_to_its_head()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        using var data = new TempFolder();
        var checks = new CheckRunner(new EngineeringStore(data.Path));
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1 };
        var before = f.Snapshot();

        // Where it was when the round began, and somewhere else once the two were combined.
        var asked = 0;
        var (moved, _) = await PullRequestCombinations.LandingAsync(f.Options, run, pins, candidate,
            () => Task.FromResult<HeadsObservation?>(++asked == 1 ? PrCheckout.Seen(f.H1, target) : PrCheckout.Seen(f.H1, f.B0)), checks, "l1", DateTime.UtcNow);
        Assert.True(asked >= 2);
        Assert.Equal(LandingOutcome.Unknown, moved.Outcome);
        Assert.Contains("no longer where it was pinned", moved.Note);
        Assert.Null(moved.Commit);
        // Not read at all: nothing is prepared on what was pinned once.
        var (unread, _) = await PullRequestCombinations.LandingAsync(f.Options, run, pins, candidate, () => Task.FromResult<HeadsObservation?>(null), checks, "l2", DateTime.UtcNow);
        Assert.Equal(LandingOutcome.Unknown, unread.Outcome);

        // A result that brings the person's own commit with it is not combined, checked or kept.
        var withTheirs = f.CommitOf(candidate, "with something of the person's", f.H1, f.Local);
        var (refused, _) = await PullRequestCombinations.LandingAsync(f.Options, run, pins, withTheirs, Still(f.H1, target), checks, "l3", DateTime.UtcNow);
        Assert.Equal(LandingOutcome.Unknown, refused.Outcome);
        Assert.Contains("isn't one the person approved", refused.Note);
        Assert.Equal("", RefAt(CandidateBuilder.RefOf(Run, "landing-l3")));
        f.Untouched(before);
    }

    // ---- what a candidate may bring with it ----

    [Fact]
    public async Task A_candidate_that_brings_a_commit_of_the_persons_own_or_a_merge_nobody_approved_is_taken_nowhere()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var now = PrCheckout.Seen(f.H1, target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var clean = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        Assert.Equal(CombinationState.Clean, clean.State);

        // The files of an honest change, and beside the head a second parent: the person's commit that nobody pushed.
        var withTheirs = f.CommitOf(candidate, "a change, and something of the person's", f.H1, f.Local);
        Assert.Contains(f.Local, f.Git(f.Owner, "rev-list", withTheirs, "^" + f.H1));
        // A worker's own merge of the target: the candidate and the target as parents, the combination's files.
        var ownMerge = f.CommitOf(clean.Commit!, "merged the target myself", candidate, target);
        // A change made on a commit that is on a branch of the person's.
        var theirs = f.CommitOn(f.Owner, f.H1, ("notes.txt", "the person's, on a branch of theirs\n"));
        f.Git(f.Owner, "update-ref", "refs/heads/mine", theirs);
        var onTheirs = f.CommitOn(f.Owner, theirs, ("a.txt", "7\n"));
        // A change that says of itself it was made to be tested, and one kept here for another purpose.
        var marked = f.CommitOf(candidate, PullRequestCombinations.Marker + " x/y", f.H1);
        var keptElsewhere = f.CommitOn(f.Owner, f.H1, ("a.txt", "8\n"));
        f.Git(f.Owner, "update-ref", CandidateBuilder.RefOf(Run, "landing-zz"), keptElsewhere);
        f.Git(f.Owner, "update-ref", CandidateBuilder.RefOf("run2", "pr-c1-candidate"), keptElsewhere);
        var before = f.Snapshot();
        var refs = f.OwnRefs();

        var n = 0;
        foreach (var (bad, why) in new[]
        {
            (withTheirs, "isn't one the person approved"), (ownMerge, "isn't one the person approved"), (onTheirs, "refs/heads/mine"),
            (marked, "says of itself"), (keptElsewhere, "kept here for something else"),
        })
        {
            var id = "x" + ++n;
            var combined = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, id, pins, bad);
            Assert.True(combined.State == CombinationState.Refused, $"{why}: combined as {combined.State}");
            Assert.Contains(why, combined.Note);
            var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, bad, Files, now);
            Assert.Equal((RevalidationState.Refused, false), (accept.State, accept.Proceed));
            Assert.Contains(why, accept.Why);
            Assert.Contains(why, await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c1", bad, f.H1));
            Assert.Equal(refs, f.OwnRefs());

            // Even were it kept as a combination's candidate, by whatever wrote that down: asked of git, it is refused.
            f.Git(f.Owner, "update-ref", CandidateBuilder.RefOf(Run, PullRequestRefs.CandidateName(id)), bad);
            var forged = clean with { Id = id, Candidate = bad, State = CombinationState.UpToDate, Commit = null, Ref = null };
            var publish = await PermitAsync(pins, forged, bad, now);
            Assert.False(publish.Proceed);
            Assert.Null(publish.Permit);
            Assert.Contains(why, publish.Why);
            f.Git(f.Owner, "update-ref", "-d", CandidateBuilder.RefOf(Run, PullRequestRefs.CandidateName(id)));
        }
        f.Untouched(before);

        // A branch the run says is its worker's own is the run's: a change made on it is taken.
        var terms = new CandidateTerms(RunRefs: ["refs/heads/mine"]);
        Assert.Equal(CombinationState.Clean, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c7", pins, onTheirs, terms: terms)).State);
        Assert.True((await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, onTheirs, Files, now, terms: terms)).Proceed);
        // And a commit that is checked out somewhere that isn't the run's is the person's.
        var elsewhere = Path.Combine(f.Root, "elsewhere");
        var checkedOut = f.CommitOn(f.Owner, f.H1, ("notes.txt", "checked out\n"));
        f.Git(f.Owner, "worktree", "add", "-q", "--detach", elsewhere, checkedOut);
        await f.TrustAsync();
        var onCheckedOut = f.CommitOn(f.Owner, checkedOut, ("a.txt", "7\n"));
        Assert.Contains("is checked out in", (await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, onCheckedOut, Files, now)).Why);
        Assert.True((await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, onCheckedOut, Files, now, terms: new CandidateTerms(RunFolders: [elsewhere]))).Proceed);
    }

    // ---- what may be sent ----

    [Fact]
    public async Task Publication_is_allowed_only_as_one_value_that_names_the_commit_the_branch_and_where_the_branch_has_to_be()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var m = new PrTestMerge(f.Pull(f.H1, target), [target, f.H1]);
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate, m);
        var binding = f.Binding(HeadKind.Branch, f.H1, target);
        var now = PrCheckout.Seen(f.H1, target, m);
        var before = f.Snapshot();
        Task<PublicationCheck> Ask(PullRequestPins? p = null, PullRequestCombination? c = null, string? publish = null, string[]? scope = null, PrBinding? b = null, HeadsObservation? seen = null) =>
            PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, p ?? pins, c ?? combination, publish ?? candidate, scope ?? ["a.txt"], b ?? binding, seen ?? now);

        var ok = await Ask();

        Assert.True(ok.Proceed, ok.Why);
        Assert.Equal((RevalidationStage.Publication, RevalidationState.Current), (ok.Check.Stage, ok.State));
        var permit = ok.Permit!;
        Assert.Equal((candidate, "refs/heads/fix", f.H1, "origin"), (permit.Commit, permit.Branch, permit.ExpectedOld, permit.Remote));
        // Nothing else makes one, and it says what is left to whoever sends.
        Assert.Empty(typeof(MaySend).GetConstructors());
        Assert.Contains(ok.Remarks, r => r.Contains("PushAddress") && r.Contains("never to the remote's name"));
        Assert.Contains(ok.Remarks, r => r.Contains("only while the branch is still at the expected commit"));

        // A reading that doesn't say what GitHub's merge is (a link alone) permits nothing.
        var unknown = await Ask(seen: HeadsObservation.Of(binding));
        Assert.False(HeadsObservation.Of(binding).MergeKnown);
        Assert.Equal((RevalidationState.Refused, false), (unknown.State, unknown.Proceed));
        Assert.Null(unknown.Permit);
        Assert.Contains("doesn't say what GitHub's own test merge is", unknown.Why);
        Assert.NotEmpty(unknown.Remarks);
        // What the link says and what was just read have to be one look.
        Assert.Null((await Ask(b: f.Binding(HeadKind.Branch, f.H1, f.B0))).Permit);
        // No files named is none allowed; a file outside what was named; a protected file whatever was named.
        Assert.Contains("none named is none allowed", (await Ask(scope: [])).Why);
        Assert.Contains("outside what the task may change", (await Ask(scope: ["b.txt"])).Why);
        // GitHub's merge and the combination, as ever.
        Assert.Null((await Ask(publish: m.Commit)).Permit);
        Assert.Null((await Ask(publish: combination.Commit!)).Permit);

        // Nothing is taken on the word of what was written down. A fork's pins that say they can be sent to:
        var fork = f.Binding(HeadKind.Fork, f.H1, target);
        var lying = pins with { Source = pins.Source with { Publishable = true, NotPublishable = null } };
        var toFork = await Ask(p: lying, b: fork);
        Assert.Null(toFork.Permit);
        Assert.Contains("someone else's", toFork.Why);
        // Pins that say another head than git keeps under their name:
        Assert.Null((await Ask(p: pins with { Head = pins.Head with { Commit = target } }, seen: PrCheckout.Seen(target, target, m), b: f.Binding(HeadKind.Branch, target, target))).Permit);
        // A combination that says it is another candidate's, or that it was clean when it is a conflict:
        var other = f.CommitOn(f.Owner, f.H1, ("a.txt", "8\n"));
        Assert.Contains("not the candidate that was combined", (await Ask(c: combination with { Candidate = other }, publish: other)).Why);
        var conflicting = f.CommitOn(f.Owner, f.H1, ("b.txt", "9\n"));
        var conflict = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, conflicting);
        Assert.Equal(CombinationState.Conflict, conflict.State);
        var saidClean = await Ask(c: conflict with { State = CombinationState.Clean, Conflicts = [], Commit = combination.Commit, Tree = combination.Tree, Ref = combination.Ref }, publish: conflicting, scope: ["b.txt"]);
        Assert.Null(saidClean.Permit);
        Assert.Contains("in conflict", saidClean.Why);
        // A combination's ref pointed at something that is not what git makes of the two:
        f.Git(f.Owner, "update-ref", PullRequestRefs.Disposable(Run, "c2"), f.CommitOf(conflicting, PullRequestCombinations.Marker + " forged", target, conflicting));
        Assert.Null((await Ask(c: conflict with { State = CombinationState.Clean }, publish: conflicting, scope: ["b.txt"])).Permit);
        f.Git(f.Owner, "update-ref", "-d", PullRequestRefs.Disposable(Run, "c2"));
        f.Untouched(before);
    }

    // ---- what a result may change ----

    [Fact]
    public async Task A_result_is_accepted_only_within_files_that_were_named_and_never_where_it_changes_a_protected_file()
    {
        var pins = await PinsAsync("p1");
        var now = PrCheckout.Seen(f.H1, f.B0);
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));

        // No scope is not "anywhere".
        var none = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, [], now);
        Assert.Equal((RevalidationState.Refused, false), (none.State, none.Proceed));
        Assert.Contains("none named is none allowed", none.Why);
        Assert.False((await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, [""], now)).Proceed);
        Assert.True((await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, ["b.txt"], now)).Proceed);

        // What runs in CI, who owns what, and what tells git how to treat files: a person's, though the scope names them.
        foreach (var path in new[]
        {
            ".github/workflows/build.yml", ".github/CODEOWNERS", "CODEOWNERS", "docs/CODEOWNERS", ".gitlab-ci.yml", "azure-pipelines.yml", ".circleci/config.yml", "Jenkinsfile",
            ".buildkite/pipeline.yml", ".lfsconfig", ".gitignore", "src/deep/.gitignore", ".gitattributes", "src/.gitattributes", ".gitmodules", ".GitHub/workflows/x.yml", "src/.GITATTRIBUTES",
        })
        {
            Assert.True(PullRequestCombinations.Protected(path), path);
            var touching = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"), (path, "changed\n"));
            var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, touching, ["b.txt", path, ".github/", "src/", "docs/", ".circleci/", ".buildkite/", ".GitHub/"], now);
            Assert.True(accept is { Proceed: false, State: RevalidationState.Refused }, path);
            Assert.Contains("no task changes", accept.Why);
            Assert.Contains(path, accept.Why);
        }
        Assert.False(PullRequestCombinations.Protected("src/workflows/build.yml"));
        Assert.False(PullRequestCombinations.Protected("docs/owners.md"));

        // Each commit is held by what it changes: a protected file changed and changed back is still a change to it.
        var there = f.CommitOn(f.Owner, f.H1, (".github/workflows/build.yml", "on: [push, pull_request_target]\n"));
        var andBack = f.CommitOn(f.Owner, there, (".github/workflows/build.yml", "on: push\n"), ("b.txt", "5\n"));
        Assert.Contains("no task changes", (await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, andBack, ["b.txt"], now)).Why);
    }

    // ---- attributes ----

    [Fact]
    public async Task Attributes_that_are_in_no_commit_decide_nothing_of_how_a_pull_request_is_merged()
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        // In the person's folder, not committed: with it git would merge the two sides' lines together and call it clean.
        PrCheckout.Write(f.Owner, ".gitattributes", "a.txt merge=union\n");
        var before = f.Snapshot();

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);

        Assert.Equal(CombinationState.Conflict, combination.State);
        Assert.Equal(["a.txt"], combination.Conflicts.Select(p => p.Path));
        Assert.Equal(ConflictKind.Content, combination.Conflicts[0].Kind);
        f.Untouched(before);

        // In the repository's own folder, in no commit either: git can't be told to leave that one out, so nothing is merged.
        PrCheckout.Write(f.Owner, ".git/info/attributes", "# how this repository merges\na.txt merge=union\n");
        await f.TrustAsync();
        var own = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, candidate);
        Assert.Equal(CombinationState.Refused, own.State);
        Assert.Equal([HumanReview.MergeAttribute], own.Review);
        Assert.Contains("info/attributes", own.Note);
        Assert.Equal("", RefAt(PullRequestRefs.Disposable(Run, "c2")));
        Assert.False(File.Exists(f.HookRan));
    }

    [Theory]
    [InlineData("union")]
    [InlineData("evil")]
    [InlineData("ours")]
    public async Task A_file_whose_merging_the_committed_attributes_hand_to_something_else_is_a_persons(string driver)
    {
        var target = f.Advance("main", ("notes.txt", "the target's\n"), ("sub/.gitattributes", "# nothing here\n"), (".gitattributes", $"notes.txt merge={driver}\nb.txt -merge\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("notes.txt", "the candidate's\n"));
        var grant = new ResolutionGrant(["notes.txt"]);
        var before = f.Snapshot();

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate, grant: grant);

        // Not merged by that, and not silently merged without it: a conflict a person looks at.
        Assert.Equal(CombinationState.Conflict, combination.State);
        Assert.Null(combination.Commit);
        var path = Assert.Single(combination.Conflicts);
        Assert.Equal("notes.txt", path.Path);
        Assert.Contains(HumanReview.MergeAttribute, path.Human);
        Assert.Contains(HumanReview.MergeAttribute, combination.Review);
        Assert.False(PullRequestCombinations.Plan(combination, grant).TaskPermitted);
        Assert.Equal(CombinationState.Conflict, (await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("notes.txt", "both\n")), grant)).State);
        Assert.Equal("", RefAt(PullRequestRefs.Disposable(Run, "c1")));
        // A file only one side changed is merged as ever, whatever its attribute.
        var apart = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        Assert.Equal(CombinationState.Clean, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, apart)).State);
        f.Untouched(before);
    }

    [Fact]
    public async Task A_conflict_in_a_file_the_attributes_call_generated_or_that_Git_LFS_keeps_is_a_persons()
    {
        var pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\nsize 12345\n";
        var target = f.Advance("main", ("gen.txt", "made by a tool, the target's\n"), ("big.txt", pointer), ("kept.txt", "the target's\n"),
            (".gitattributes", "gen.txt linguist-generated\nkept.txt filter=lfs diff=lfs merge=lfs -text\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("gen.txt", "made by a tool, the candidate's\n"), ("big.txt", pointer.Replace("12345", "54321")), ("kept.txt", "the candidate's\n"));
        var grant = new ResolutionGrant(["gen.txt", "big.txt", "kept.txt"]);

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate, grant: grant);

        Assert.Equal(CombinationState.Conflict, combination.State);
        // kept.txt has a merge attribute of its own, so nothing was merged at all and every path named is a person's.
        Assert.Contains(combination.Conflicts, p => p.Path == "kept.txt" && p.Human.Contains(HumanReview.MergeAttribute));
        Assert.False(PullRequestCombinations.Plan(combination, grant).TaskPermitted);

        // Without that attribute the merge is made, and the other two are found for what they are.
        var plain = f.Advance("main", (".gitattributes", "gen.txt linguist-generated\n"));
        var later = await PinsAsync("p2", target: plain);
        var again = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", later, candidate, grant: grant);
        Assert.Equal(CombinationState.Conflict, again.State);
        Assert.Contains(HumanReview.Generated, again.Conflicts.Single(p => p.Path == "gen.txt").Human);
        Assert.Contains(HumanReview.Lfs, again.Conflicts.Single(p => p.Path == "big.txt").Human);
        Assert.Empty(again.Conflicts.Single(p => p.Path == "kept.txt").Human);
        Assert.False(PullRequestCombinations.Plan(again, grant).TaskPermitted);
        Assert.False(File.Exists(f.HookRan));
    }

    // ---- a proposal, and then another ----

    [Fact]
    public async Task A_second_proposal_is_kept_under_an_id_of_its_own_and_the_first_stays_as_it_was()
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var conflict = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var grant = new ResolutionGrant(["a.txt"]);
        var (one, two) = (f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n")), f.CommitOn(f.Owner, candidate, ("a.txt", "7 and 5\n")));

        var first = await PullRequestCombinations.ResolveAsync(w, f.Owner, conflict, one, grant);
        var same = await PullRequestCombinations.ResolveAsync(w, f.Owner, conflict, one, grant);
        var second = await PullRequestCombinations.ResolveAsync(w, f.Owner, conflict, two, grant);
        var anew = await PullRequestCombinations.ResolveAsync(w, f.Owner, conflict, two, grant, "c1b");

        Assert.Equal((CombinationState.Resolved, CombinationState.Resolved, first.Commit), (first.State, same.State, same.Commit));
        // Under the same id: refused, in words that say what to do, and the first is where it was.
        Assert.Equal(CombinationState.Conflict, second.State);
        Assert.Contains("an id of its own", second.Note);
        Assert.Equal(first.Commit, RefAt(first.Ref!));
        // Under its own: a combination of its own, with the candidate kept for it too.
        Assert.Equal((CombinationState.Resolved, "c1b", PullRequestRefs.Disposable(Run, "c1b")), (anew.State, anew.Id, anew.Ref));
        Assert.NotEqual(first.Commit, anew.Commit);
        Assert.Equal("7 and 5", f.Show(f.Owner, anew.Commit!, "a.txt"));
        Assert.Equal(candidate, RefAt(CandidateBuilder.RefOf(Run, PullRequestRefs.CandidateName("c1b"))));
        // Each is approved as itself.
        var merge = await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, anew, new MergeApproval(anew.Fingerprint, "decision-2"));
        Assert.Equal((MergeStatus.Made, CandidateBuilder.RefOf(Run, "pr-c1b-merge")), (merge.Status, merge.Ref));
        Assert.Equal("7 and 5", f.Show(f.Owner, merge.Commit!, "a.txt"));
        Assert.Equal(MergeStatus.Refused, (await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, first, new MergeApproval(anew.Fingerprint, "decision-2"))).Status);
    }

    [Fact]
    public async Task An_id_keeps_the_candidate_it_was_first_given()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var (one, two) = (f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n")), f.CommitOn(f.Owner, f.H1, ("a.txt", "8\n")));

        var first = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, one);
        var refs = f.OwnRefs();
        var same = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, one);
        var other = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, two);

        Assert.Equal((CombinationState.Clean, CombinationState.Clean, first.Commit), (first.State, same.State, same.Commit));
        Assert.Equal(CombinationState.Refused, other.State);
        Assert.Contains("already keeps another candidate", other.Note);
        Assert.Equal(refs, f.OwnRefs());
        // Ids are written one way only: two that differ by capitals would be one file on some disks.
        Assert.False(PullRequestRefs.Id("C1"));
        Assert.Equal(CombinationState.Refused, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "C1", pins, two)).State);
        Assert.Null(PullRequestRefs.Owner(Run, CandidateBuilder.RefOf(Run, "pr-C1-head")));
    }

    [Fact]
    public async Task A_change_the_rewritten_branch_already_has_is_not_carried()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.CommitOn(f.Owner, f.H1, ("b.txt", "4 and a half\n")), ("b.txt", "5\n"));
        var again = await PinsAsync("p2", head: f.Rewrite(("a.txt", "6\n"), ("b.txt", "5\n")));

        var carried = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, candidate, again);

        Assert.Equal(CarryStatus.NothingToCarry, carried.Status);
        Assert.False(carried.NeedsDecision);
        Assert.Null(carried.Commit);
        Assert.Equal("", RefAt(CandidateBuilder.RefOf(Run, PullRequestRefs.CarriedName("p2"))));

        // Two commits carried as one: both are named, oldest first.
        var onto = await PinsAsync("p3", head: f.Rewrite(("a.txt", "8\n")));
        var two = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p3", pins, candidate, onto);
        Assert.Equal(CarryStatus.Carried, two.Status);
        Assert.Equal(2, two.Squashed!.Count);
        Assert.Equal(candidate, two.Squashed[1].Commit);
        Assert.Contains("who wrote its commits", two.Message);
    }

    // ---- trust, and whose programs run ----

    [Fact]
    public async Task Nothing_of_a_combination_is_done_in_a_repository_that_is_no_longer_trusted()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var now = PrCheckout.Seen(f.H1, target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var clean = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var conflicting = f.CommitOn(f.Owner, f.H1, ("b.txt", "9\n"));
        var conflict = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, conflicting);
        var proposed = f.CommitOn(f.Owner, conflicting, ("b.txt", "5 and 9\n"));
        var grant = new ResolutionGrant(["b.txt"]);
        foreach (var id in new[] { "p1", "c1", "c2" }) w.Saved(Run, id);
        using var data = new TempFolder();
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1 };

        // The settings change under what was trusted.
        f.Distrust();
        var before = f.Snapshot();
        var refs = f.OwnRefs();
        const string Trust = "Trust the repository";

        var prepared = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c3", pins, candidate);
        Assert.Equal(CombinationState.Untrusted, prepared.State);
        Assert.Contains(Trust, prepared.Note);
        var resolved = await PullRequestCombinations.ResolveAsync(w, f.Owner, conflict, proposed, grant);
        Assert.Equal(CombinationState.Conflict, resolved.State);
        Assert.Contains(Trust, resolved.Note);
        var merge = await PullRequestCombinations.ApproveMergeAsync(w, f.Owner, clean, new MergeApproval(clean.Fingerprint, "decision-1"));
        Assert.Equal(MergeStatus.Untrusted, merge.Status);
        Assert.Contains(Trust, merge.Message);
        var carried = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p1", pins, candidate, pins);
        Assert.Equal(CarryStatus.Untrusted, carried.Status);
        var copy = Path.Combine(f.Root, "copy");
        Assert.Contains(Trust, (await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, candidate, copy)).Problem);
        Assert.False(Directory.Exists(copy));
        var swept = Assert.Single(await w.SweepAsync(f.Owner, Run, Named(), grace: TimeSpan.Zero));
        Assert.False(swept.Removed);
        Assert.Contains(Trust, swept.Why);
        Assert.Contains(Trust, await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c1", candidate, f.H1));
        var schedule = await PullRequestCombinations.BeforeSchedulingAsync(f.Options, f.Owner, pins, now);
        var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, Files, now, clean);
        var publish = await PermitAsync(pins, clean, candidate, now);
        Assert.All(new[] { schedule, accept, publish.Check }, r => Assert.Equal((RevalidationState.Refused, false), (r.State, r.Proceed)));
        Assert.All(new[] { schedule, accept, publish.Check }, r => Assert.Contains(Trust, r.Why));
        Assert.Null(publish.Permit);
        var (landing, _) = await PullRequestCombinations.LandingAsync(f.Options, run, pins, candidate, Still(f.H1, target), new CheckRunner(new EngineeringStore(data.Path)), "l1", DateTime.UtcNow);
        Assert.Equal(LandingOutcome.Unknown, landing.Outcome);
        Assert.Contains(Trust, landing.Note);

        Assert.Equal(refs, f.OwnRefs());
        f.Untouched(before);
    }

    [Fact]
    public async Task No_program_the_persons_own_settings_name_is_started_either()
    {
        // The person's global settings: hooks of their own, attributes for every text file, a merge driver and a filter.
        var (hooks, attributes, global) = (Path.Combine(f.Root, "their-hooks"), Path.Combine(f.Root, "their-attributes"), Path.Combine(f.Root, "their-config"));
        Directory.CreateDirectory(hooks);
        foreach (var hook in PrCheckout.Hooks)
        {
            File.WriteAllText(Path.Combine(hooks, hook), $"#!/bin/sh\n{f.Tells("their-" + hook)}\n");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Path.Combine(hooks, hook), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        File.WriteAllText(attributes, "*.txt merge=theirs2 filter=theirs2\n");
        static string Quoted(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        File.WriteAllText(global, $"[core]\n\thooksPath = {Quoted(hooks.Replace('\\', '/'))}\n\tattributesFile = {Quoted(attributes.Replace('\\', '/'))}\n"
            + $"[merge \"theirs2\"]\n\tdriver = {Quoted(f.Tells("their-merge-driver"))}\n[filter \"theirs2\"]\n\tsmudge = {Quoted(f.Tells("their-smudge", "; cat"))}\n\tclean = {Quoted(f.Tells("their-clean", "; cat"))}\n");
        var target = f.Advance("main", ("a.txt", "5\n"));
        await f.TrustAsync();
        var before = f.Snapshot();
        var given = f.Options with { Isolation = new Dictionary<string, string?> { ["GIT_CONFIG_GLOBAL"] = global, ["GIT_CONFIG_NOSYSTEM"] = "1" } };
        var theirs = new PullRequestHeads(f.State, given);
        try
        {
            // That it is these settings git is given: asked for one of them, it says so.
            Assert.Equal(hooks.Replace('\\', '/'), (await PullRequestHeads.GitAsync(given, f.Owner, ["config", "--global", "--get", "core.hooksPath"])).Text.Trim());

            var pins = (await theirs.FetchAsync(f.Owner, Run, "p1", f.Source(target: target))).Pins!;
            var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
            var conflict = await PullRequestCombinations.PrepareAsync(theirs, f.Owner, Run, "c1", pins, candidate);
            Assert.Equal(CombinationState.Conflict, conflict.State);
            var resolved = await PullRequestCombinations.ResolveAsync(theirs, f.Owner, conflict, f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n")), new ResolutionGrant(["a.txt"]));
            Assert.Equal(CombinationState.Resolved, resolved.State);
            var merge = await PullRequestCombinations.ApproveMergeAsync(theirs, f.Owner, resolved, new MergeApproval(resolved.Fingerprint, "decision-1"));
            Assert.Equal(MergeStatus.Made, merge.Status);
            var head = f.Advance("fix", ("notes.txt", "more\n"));
            var later = (await theirs.FetchAsync(f.Owner, Run, "p2", f.Source(head, target))).Pins!;
            Assert.Equal(CarryStatus.Carried, (await PullRequestCombinations.CarryAsync(theirs, f.Owner, Run, "p2", pins, f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n")), later)).Status);
            var copy = Path.Combine(f.Root, "copy");
            Assert.Null((await PullRequestCombinations.WriteOutAsync(given, f.Owner, merge.Commit!, copy)).Problem);
            Assert.Equal("5 and 7\n", File.ReadAllText(Path.Combine(copy, "a.txt")));
            foreach (var id in new[] { "p1", "p2", "c1" }) theirs.Saved(Run, id);
            Assert.Contains(await theirs.SweepAsync(f.Owner, Run, Named(), grace: TimeSpan.Zero), s => s.Removed);
        }
        finally
        {
            theirs.Dispose();
        }
        f.Untouched(before);
    }
}
