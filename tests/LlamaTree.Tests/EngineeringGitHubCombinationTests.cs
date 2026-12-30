using LlamaTree.Git;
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

    private readonly PrCheckout f = new();
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubCombinationTests()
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

    private async Task<PullRequestPins> PinsAsync(string id, string? head = null, string? target = null)
    {
        await f.TrustAsync();
        var fetch = await new PullRequestHeads(f.State).FetchAsync(f.Owner, Run, id, f.Source(head, target));
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        return fetch.Pins!;
    }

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

        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate, m);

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
        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, f.H1, m);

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

        var asCandidate = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, m.Commit, m);
        var clean = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c2", pins, candidate, m);

        Assert.Equal(CombinationState.Refused, asCandidate.State);
        Assert.Contains("GitHub's own test merge", asCandidate.Note);
        Assert.Null(asCandidate.Commit);
        Assert.Equal([$"refs/llamatree/disposable/{Run}/c2"], f.OwnRefs().Select(r => r.Split(' ')[0]).Where(PullRequestRefs.IsDisposable));

        // Published: neither GitHub's merge, nor the combination, nor anything built on either. Only the candidate.
        Assert.Contains("GitHub's own test merge", await PullRequestCombinations.PublishRefusalAsync(f.Owner, m.Commit, f.H1, m));
        Assert.Contains("made here to be tested", await PullRequestCombinations.PublishRefusalAsync(f.Owner, clean.Commit!, f.H1, m));
        Assert.Contains("holds GitHub's own test merge", await PullRequestCombinations.PublishRefusalAsync(f.Owner, f.CommitOn(f.Owner, m.Commit, ("notes.txt", "on top\n")), f.H1, m));
        Assert.Contains("made here to be tested", await PullRequestCombinations.PublishRefusalAsync(f.Owner, f.CommitOn(f.Owner, clean.Commit!, ("notes.txt", "on top\n")), f.H1, m));
        Assert.Null(await PullRequestCombinations.PublishRefusalAsync(f.Owner, candidate, f.H1, m));
        Assert.NotNull(await PullRequestCombinations.PublishRefusalAsync(f.Owner, candidate[..12], f.H1, m));

        foreach (var wrong in new[] { clean.Commit!, m.Commit })
        {
            var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, clean, wrong, now);
            Assert.False(publish.Proceed);
            Assert.Equal(RevalidationState.Refused, publish.State);
        }
        Assert.True((await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, clean, candidate, now)).Proceed);

        // The ref that kept the combination gone, the commit still says what it is.
        f.Git(f.Owner, "update-ref", "-d", clean.Ref!);
        Assert.Contains("says of itself", await PullRequestCombinations.PublishRefusalAsync(f.Owner, clean.Commit!, f.H1, m));
        f.Untouched(before);
    }

    [Fact]
    public async Task A_candidate_that_already_holds_the_target_is_what_is_tested_and_nothing_is_combined()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));

        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);

        Assert.Equal(CombinationState.UpToDate, combination.State);
        Assert.Null(combination.Commit);
        // The candidate itself is kept, by the run's own ref, for as long as the combination is.
        Assert.Equal(candidate, await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.CandidateName("c1")));
        Assert.Equal(Tree(candidate), combination.Tree);
        Assert.DoesNotContain(f.OwnRefs(), r => PullRequestRefs.IsDisposable(r.Split(' ')[0]));
        Assert.True((await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, combination, candidate, new HeadsObservation(f.H1, f.B0))).Proceed);
    }

    [Fact]
    public async Task A_candidate_that_is_not_a_change_to_the_pinned_head_is_not_combined()
    {
        var pins = await PinsAsync("p1");
        var elsewhere = f.CommitOn(f.Owner, f.B0, ("b.txt", "5\n"));

        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, elsewhere);

        Assert.Equal(CombinationState.Refused, combination.State);
        Assert.Contains("doesn't build on", combination.Note);
        Assert.Equal(CombinationState.Refused, (await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c-1", pins, f.H1)).State);
        Assert.Equal(CombinationState.Refused, (await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, "fix")).State);
    }

    // ---- conflicts ----

    [Fact]
    public async Task A_conflict_names_the_paths_and_the_three_inputs_and_a_task_may_settle_it_only_within_what_was_granted()
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var before = f.Snapshot();

        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);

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
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, combination, candidate, new HeadsObservation(f.H1, target));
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

        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate, grant: grant);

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
        var handed = await PullRequestCombinations.ResolveAsync(f.Owner, combination, candidate, grant);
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
        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);
        var grant = new ResolutionGrant(["a.txt"]);
        var proposed = f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n"));
        var before = f.Snapshot();

        var resolved = await PullRequestCombinations.ResolveAsync(f.Owner, combination, proposed, grant);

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
        Assert.NotNull(await PullRequestCombinations.PublishRefusalAsync(f.Owner, x, f.H1));
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, resolved, candidate, new HeadsObservation(f.H1, target));
        Assert.False(publish.Proceed);
        Assert.Contains("approved as a merge", publish.Why);
        f.Untouched(before);

        // Without a grant the very same proposal is not taken.
        var ungranted = await PullRequestCombinations.ResolveAsync(f.Owner, combination, proposed, null);
        Assert.Equal(CombinationState.Conflict, ungranted.State);
        Assert.Contains(HumanReview.NoGrant, ungranted.Review);
    }

    [Theory]
    [InlineData("theirs", HumanReview.OneSideWhole)]
    [InlineData("ours", HumanReview.OneSideWhole)]
    [InlineData("untouched", HumanReview.MarkersLeft)]
    [InlineData("markers", HumanReview.MarkersLeft)]
    [InlineData("deleted", HumanReview.AmbiguousDelete)]
    [InlineData("more", HumanReview.ScopeExpansion)]
    public async Task A_resolution_that_takes_a_side_whole_leaves_the_conflict_marked_or_changes_more_is_a_persons(string what, string reason)
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);
        // Everything granted, so that it is the resolution itself that is turned down.
        var grant = new ResolutionGrant(["a.txt", "b.txt"]);
        var proposed = what switch
        {
            "theirs" => candidate,
            "ours" => f.CommitOn(f.Owner, candidate, ("a.txt", "5\n")),
            "untouched" => f.Git(f.Owner, "commit-tree", combination.AutoTree!, "-p", candidate, "-m", "as git left it"),
            "markers" => f.CommitOn(f.Owner, candidate, ("a.txt", "<<<<<<< ours\n5\n=======\n7 or so\n>>>>>>> theirs\n")),
            "deleted" => f.CommitOn(f.Owner, candidate, ("a.txt", null)),
            _ => f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n"), ("b.txt", "while I was there\n")),
        };

        var handed = await PullRequestCombinations.ResolveAsync(f.Owner, combination, proposed, grant);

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
        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);
        var now = new HeadsObservation(f.H1, target);
        var before = f.Snapshot();

        // An approval of something else, or of none, makes nothing.
        var other = await PullRequestCombinations.ApproveMergeAsync(f.Owner, combination, new MergeApproval((combination with { Candidate = f.H1 }).Fingerprint, "decision-1"));
        Assert.Equal(MergeStatus.Refused, other.Status);
        Assert.Null(other.Commit);
        Assert.Equal(MergeStatus.Refused, (await PullRequestCombinations.ApproveMergeAsync(f.Owner, combination, new MergeApproval(combination.Fingerprint, ""))).Status);

        var merge = await PullRequestCombinations.ApproveMergeAsync(f.Owner, combination, new MergeApproval(combination.Fingerprint, "decision-1"));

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
        Assert.NotNull(await PullRequestCombinations.PublishRefusalAsync(f.Owner, combination.Commit!, f.H1));
        Assert.Null(await PullRequestCombinations.PublishRefusalAsync(f.Owner, c2, f.H1));

        // A new candidate: what was combined for the earlier one says nothing of it, and it is combined anew.
        var stale = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, combination, c2, now);
        Assert.False(stale.Proceed);
        Assert.Contains("not the candidate that was combined", stale.Why);
        var anew = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c2", pins, c2);
        Assert.Equal(CombinationState.UpToDate, anew.State);
        Assert.True((await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, anew, c2, now)).Proceed);
        f.Untouched(before);
    }

    [Fact]
    public async Task A_resolution_becomes_part_of_the_branch_only_as_an_approved_merge()
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var conflict = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);
        var resolved = await PullRequestCombinations.ResolveAsync(f.Owner, conflict, f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n")), new ResolutionGrant(["a.txt"]));

        // An approval given while it was still a conflict is not an approval of the resolution.
        Assert.Equal(MergeStatus.Refused, (await PullRequestCombinations.ApproveMergeAsync(f.Owner, conflict, new MergeApproval(conflict.Fingerprint, "decision-1"))).Status);
        Assert.Equal(MergeStatus.Refused, (await PullRequestCombinations.ApproveMergeAsync(f.Owner, resolved, new MergeApproval(conflict.Fingerprint, "decision-1"))).Status);
        var merge = await PullRequestCombinations.ApproveMergeAsync(f.Owner, resolved, new MergeApproval(resolved.Fingerprint, "decision-2"));

        Assert.Equal(MergeStatus.Made, merge.Status);
        Assert.NotEqual(resolved.Commit, merge.Commit);
        Assert.Equal($"{candidate} {target}", Parents(merge.Commit!));
        Assert.Equal("5 and 7", f.Show(f.Owner, merge.Commit!, "a.txt"));
        Assert.Null(await PullRequestCombinations.PublishRefusalAsync(f.Owner, merge.Commit!, f.H1));
    }

    // ---- looking again ----

    [Fact]
    public async Task While_nothing_moved_work_is_scheduled_a_result_within_its_scope_accepted_and_publication_prepared()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);
        var now = HeadsObservation.Of(f.Binding());

        var schedule = await PullRequestCombinations.BeforeSchedulingAsync(f.Owner, pins, now);
        var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Owner, pins, candidate, ["b.txt"], now, combination);
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, combination, candidate, now);

        Assert.Equal((RevalidationStage.Scheduling, RevalidationStage.Accepting, RevalidationStage.Publication), (schedule.Stage, accept.Stage, publish.Stage));
        Assert.All(new[] { schedule, accept, publish }, r => Assert.Equal((RevalidationState.Current, true, false, false), (r.State, r.Proceed, r.FreshCombination, r.NewDecision)));
        Assert.All(new[] { schedule, accept, publish }, r => Assert.Null(r.History));

        // A result outside what it may change, or not made on the pinned head, is not accepted.
        var outside = await PullRequestCombinations.BeforeAcceptingAsync(f.Owner, pins, candidate, ["a.txt"], now);
        Assert.Equal((RevalidationState.Refused, false), (outside.State, outside.Proceed));
        Assert.Contains("outside what the task may change", outside.Why);
        Assert.False((await PullRequestCombinations.BeforeAcceptingAsync(f.Owner, pins, f.CommitOn(f.Owner, f.B0, ("b.txt", "5\n")), ["b.txt"], now)).Proceed);
        // What was read doesn't name commits: nothing goes on.
        Assert.False((await PullRequestCombinations.BeforeSchedulingAsync(f.Owner, pins, new HeadsObservation("fix", "main"))).Proceed);
    }

    [Fact]
    public async Task A_base_that_moved_invalidates_the_combination_which_is_kept_as_history_and_made_afresh()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var first = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);
        var target = f.Advance("main", ("notes.txt", "moved on\n"));
        var now = new HeadsObservation(f.H1, target);

        var schedule = await PullRequestCombinations.BeforeSchedulingAsync(f.Owner, pins, now);
        var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Owner, pins, candidate, ["b.txt"], now, first);
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, first, candidate, now);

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
        var second = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c2", again, candidate);
        Assert.Equal(CombinationState.Clean, second.State);
        Assert.Equal((target, candidate), (second.Target, second.Candidate));
        Assert.True((await PullRequestCombinations.BeforePublicationAsync(f.Owner, again, second, candidate, now)).Proceed);
        Assert.False((await PullRequestCombinations.BeforePublicationAsync(f.Owner, again, first, candidate, now)).Proceed);
        Assert.False((await PullRequestCombinations.BeforePublicationAsync(f.Owner, again, publish.History!, candidate, now)).Proceed);
    }

    [Fact]
    public async Task A_base_that_moved_into_a_conflict_invalidates_the_combination_too()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var first = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);
        Assert.True(first.Testable);
        var target = f.Advance("main", ("b.txt", "9\n"));
        var now = new HeadsObservation(f.H1, target);

        Assert.False((await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, first, candidate, now)).Proceed);
        var again = await PinsAsync("p2", target: target);
        var second = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c2", again, candidate);

        Assert.Equal(CombinationState.Conflict, second.State);
        Assert.Equal(["b.txt"], second.Conflicts.Select(p => p.Path));
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, again, second, candidate, now);
        Assert.Equal((RevalidationState.Refused, false), (publish.State, publish.Proceed));
    }

    [Fact]
    public async Task A_head_that_moved_stops_all_three_and_asks_for_a_new_decision()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);
        var head = f.Advance("fix", ("notes.txt", "someone pushed\n"));
        var now = new HeadsObservation(head, f.B0);

        // Its commit isn't here yet: how it moved can't be said, and it is taken for the worse.
        var unseen = await PullRequestCombinations.BeforeSchedulingAsync(f.Owner, pins, now);
        Assert.Equal((RevalidationState.HeadMoved, false, true, true), (unseen.State, unseen.Proceed, unseen.FreshCombination, unseen.NewDecision));

        await PinsAsync("p2", head: head);
        var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Owner, pins, candidate, ["b.txt"], now, combination);
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, combination, candidate, now);
        Assert.All(new[] { accept, publish }, r => Assert.Equal((RevalidationState.HeadAdvanced, false, true, true), (r.State, r.Proceed, r.FreshCombination, r.NewDecision)));
        Assert.Equal(CombinationState.Superseded, publish.History!.State);
    }

    [Fact]
    public async Task A_change_carried_across_a_rewrite_is_a_new_candidate_with_a_new_diff_and_no_decision()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "5\n"));
        var combination = await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c1", pins, candidate);
        var rewritten = f.Rewrite(("a.txt", "8\n"));
        var now = new HeadsObservation(rewritten, f.B0);
        var again = await PinsAsync("p2", head: rewritten);
        var before = f.Snapshot();

        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, combination, candidate, now);
        Assert.Equal((RevalidationState.Rewritten, false, true, true), (publish.State, publish.Proceed, publish.FreshCombination, publish.NewDecision));
        Assert.Contains("rewritten", publish.Why);

        var carried = await PullRequestCombinations.CarryAsync(f.Owner, Run, "p2", pins, candidate, again);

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
        Assert.False((await PullRequestCombinations.BeforePublicationAsync(f.Owner, again, combination, c2, now)).Proceed);
        Assert.Equal(CombinationState.UpToDate, (await PullRequestCombinations.PrepareAsync(f.Owner, Run, "c2", again, c2)).State);
        f.Untouched(before);
    }

    [Fact]
    public async Task A_change_that_does_not_apply_to_the_rewritten_branch_is_not_carried()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var again = await PinsAsync("p2", head: f.Rewrite(("a.txt", "8\n")));

        var carried = await PullRequestCombinations.CarryAsync(f.Owner, Run, "p2", pins, candidate, again);

        Assert.Equal(CarryStatus.Conflict, carried.Status);
        Assert.Equal(["a.txt"], carried.Conflicts);
        Assert.False(carried.NeedsDecision);
        Assert.Null(carried.Commit);
        Assert.Null(await CandidateBuilder.RetainedAsync(f.Owner, Run, PullRequestRefs.CarriedName("p2")));
        Assert.Equal(CarryStatus.Refused, (await PullRequestCombinations.CarryAsync(f.Owner, Run, "p2", pins, f.H1, again)).Status);
    }

    // ---- as a landing is prepared, against a target that is given ----

    [Fact]
    public async Task What_would_land_is_prepared_against_a_target_that_is_given_whatever_the_folder_has_checked_out()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        using var data = new TempFolder();
        var checks = new CheckRunner(new EngineeringStore(data.Path));
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1 };
        var before = f.Snapshot();

        var (landing, evidence) = await PullRequestCombinations.LandingAsync(run, candidate, pins.Base.Commit, "main", checks, "l1", new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc));

        // The target that was given: not the branch the folder has checked out, which is read as it always was.
        Assert.Equal((target, "main"), (landing.Tip, landing.Branch));
        Assert.Equal((f.Local, "work"), await EngineeringLandings.WhereAsync(f.Owner));
        Assert.Equal((candidate, Tree(candidate), Tree(target)), (landing.Result, landing.ResultTree, landing.TipTree));
        Assert.Equal($"{target} {candidate}", Parents(landing.Commit!));
        Assert.Equal(landing.Commit, await CandidateBuilder.RetainedAsync(f.Owner, Run, "landing-l1"));
        // A run with no checks has nothing to show of the two together, as for a branch in a folder.
        Assert.Equal(LandingOutcome.NotPassed, landing.Outcome);
        Assert.Empty(evidence);
        Assert.False(landing.Takeable);

        var conflicting = f.CommitOn(f.Owner, f.H1, ("b.txt", "9\n"));
        var (conflict, _) = await PullRequestCombinations.LandingAsync(run, conflicting, pins.Base.Commit, "main", checks, "l2", DateTime.UtcNow);
        Assert.Equal(LandingOutcome.Conflict, conflict.Outcome);
        Assert.Null(conflict.Commit);
        f.Untouched(before);
    }
}
