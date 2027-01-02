using System.Diagnostics;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// What the fifth independent reading of a pull request's preparation found: a conflict's marks one agreed line
/// away from the conflict; a landing whose acceptance examples were written out by a git the person's hooks ran
/// in; a diff that a setting hid; a proposal that dropped one side's change elsewhere in the file; a permit whose
/// address the sending git could be sent away from; "current" said of a folder with no repository; a folder that
/// can't be listed; a project's lists with entries that match nothing; names the list did not have; and settings
/// that name a file of more settings. In the non-parallel collection because the trust store is the process's.
/// <para>
/// No git started here reaches a host: a push is tried only against a bare repository under the fixture's own
/// folder, with every other way of reaching one turned off for that git (GIT_ALLOW_PROTOCOL=file).
/// </para>
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubHeadSixthReviewTests : IDisposable
{
    private const string Run = PrCheckout.Run;

    private readonly PrCheckout f = new();
    private readonly PullRequestHeads w;
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubHeadSixthReviewTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        w = new PullRequestHeads(f.State, f.Options);
    }

    public void Dispose()
    {
        GitService.VersionOverride.Value = null;
        w.Dispose();
        f.Dispose();
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
    }

    private async Task<PullRequestPins> PinsAsync(string id, string? head = null, string? target = null, PullRequestHeads? window = null)
    {
        await f.TrustAsync();
        var fetch = await (window ?? w).FetchAsync(f.Owner, Run, id, f.Source(head, target));
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        return fetch.Pins!;
    }

    private string Blob(string text)
    {
        var commit = f.CommitOn(f.Owner, f.B0, ("probe.txt", text));
        return f.Git(f.Owner, "rev-parse", commit + ":probe.txt");
    }

    private string Elsewhere(string name = "elsewhere.git")
    {
        var elsewhere = Path.Combine(f.Root, name).Replace('\\', '/');
        Directory.CreateDirectory(elsewhere);
        f.Git(elsewhere, "init", "-q", "--bare");
        return elsewhere;
    }

    /// <summary>A conflict in a.txt between <paramref name="ours"/> on the target and <paramref name="theirs"/> on the candidate, both made from <paramref name="start"/>.</summary>
    private async Task<(PullRequestCombination Combination, string Candidate)> ConflictAsync(string id, string start, string ours, string theirs)
    {
        // Both sides start from a file the branch the pull request is into has: the pull request's branch is made anew on it, then the target changes it one way and the candidate the other.
        f.Advance("main", ("a.txt", start));
        f.Git(f.Seed, "switch", "-q", "fix");
        f.Git(f.Seed, "reset", "-q", "--hard", "main");
        PrCheckout.Write(f.Seed, "pr.txt", "the pull request's own change\n");
        f.Git(f.Seed, "add", "-A");
        f.Git(f.Seed, "commit", "-q", "-m", "fix, on the file as both sides began with it");
        f.Git(f.Seed, "push", "-q", "--force", "origin", "fix");
        var head = f.Git(f.Seed, "rev-parse", "HEAD");
        var target = f.Advance("main", ("a.txt", ours));
        var pins = await PinsAsync("p" + id, head: head, target: target);
        var candidate = f.CommitOn(f.Owner, head, ("a.txt", theirs));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c" + id, pins, candidate);
        Assert.True(combination.State == CombinationState.Conflict, combination.State + ": " + combination.Note);
        return (combination, candidate);
    }

    // ---- G1: a conflict's marks, wherever they stand ----

    private const string Mid = "k1 a\nk2 b\nk3 c\nk4 d\n";

    public static TheoryData<string, string?, string, string, string, string> Marks() => new()
    {
        // What git would write, or a whole set of marks, that the file's own text doesn't have: never passed, wherever it stands.
        { "a whole block of git's marks one agreed line below the conflict", "4\n" + Mid, "5\n" + Mid, "7\n" + Mid, "5 and 7\nk1 a\n<<<<<<< ours\nleft\n=======\nright\n>>>>>>> theirs\nk2 b\nk3 c\nk4 d\n", "left" },
        { "the separator alone one agreed line below the conflict", "4\n" + Mid, "5\n" + Mid, "7\n" + Mid, "5 and 7\nk1 a\n=======\nk2 b\nk3 c\nk4 d\n", "left" },
        { "a whole block at the end of the file, far from the conflict", "4\n" + Mid, "5\n" + Mid, "7\n" + Mid, "5 and 7\n" + Mid + "<<<<<<< ours\nleft\n=======\nright\n>>>>>>> theirs\n", "left" },
        { "a whole set of marks of nine, far from the conflict", "4\n" + Mid, "5\n" + Mid, "7\n" + Mid, "5 and 7\n" + Mid + "<<<<<<<<< ours\nleft\n=========\nright\n>>>>>>>>> theirs\n", "left" },
        { "a whole set of marks of three, far from the conflict", "4\n" + Mid, "5\n" + Mid, "7\n" + Mid, "5 and 7\n" + Mid + "<<< ours\nleft\n===\nright\n>>> theirs\n", "left" },
        { "the file's own underline of seven, kept and written once more elsewhere", "4\n" + Mid + "T\n=======\n", "5\n" + Mid + "T\n=======\n", "7\n" + Mid + "T\n=======\n", "5 and 7\nk1 a\n=======\nk2 b\nk3 c\nk4 d\nT\n=======\n", "left" },
        { "git's marks indented by one blank", "4\n", "5\n", "7\n", " <<<<<<< ours\n5\n =======\n7\n >>>>>>> theirs\n", "left" },
        { "git's separator indented by a tab, away from the conflict", "4\n" + Mid, "5\n" + Mid, "7\n" + Mid, "5 and 7\nk1 a\n\t=======\nk2 b\nk3 c\nk4 d\n", "left" },
        // One mark alone of another size, in a file that has no line of that kind: a person looks.
        { "one mark of five alone, in a file with no line like it", "4\n", "5\n", "7\n", "<<<<< ours\n5 and 7\n", "lone" },
        { "an underline of five alone, in a file with no underline", "4\n", "5\n", "7\n", "5 and 7\n=====\n", "lone" },
        { "one mark of three alone and indented", "4\n", "5\n", "7\n", "5 and 7\n  >>> theirs\n", "lone" },
        // The file's own, and what a file of that kind has.
        { "the file's own underline of seven away from the conflict, kept where it was", "4\n" + Mid + "T\n=======\n", "5\n" + Mid + "T\n=======\n", "7\n" + Mid + "T\n=======\n", "5 and 7\n" + Mid + "T\n=======\n", "none" },
        // In a file that has lines of that kind: as many of them as the file's own text has is the file's own, however long each is.
        { "a title made longer with its underline, in a file of headings", "T\n===\n4\n", "T\n===\n5\n", "T\n===\n7\n", "Title\n=====\n5 and 7\n", "none" },
        { "each side's own doctest in the conflict, one of them kept", "4\n>>> a()\n", "5\n>>> b()\n>>> a()\n", "7\n>>> c()\n>>> a()\n", "5 and 7\n>>> c()\n>>> a()\n", "none" },
        // More of them than the file's own text has (the agreed lines, and of what is in conflict the side that has more): one of them may be a mark left, and a person looks.
        { "one mark of five left in a file of doctests", "4\n>>> a()\n", "5\n>>> a()\n", "7\n>>> a()\n", ">>>>> theirs\n5 and 7\n>>> a()\n", "lone" },
        { "one mark of three left in a file of doctests", "4\n>>> a()\n", "5\n>>> a()\n", "7\n>>> a()\n", "5 and 7\n>>> theirs\n>>> a()\n", "lone" },
        { "an underline of five left in a file of headings", "T\n===\n4\n", "T\n===\n5\n", "T\n===\n7\n", "T\n===\n5 and 7\n=====\n", "lone" },
        { "a doctest line added in a file of doctests", "4\n>>> a()\n", "5\n>>> a()\n", "7\n>>> a()\n", "5 and 7\n>>> a()\n>>> b()\n", "lone" },
        { "a heading added in a file of headings", "T\n===\n4\n", "T\n===\n5\n", "T\n===\n7\n", "T\n===\nBoth\n====\n5 and 7\n", "lone" },
        { "each side's own doctest in the conflict, both kept", "4\n>>> a()\n", "5\n>>> b()\n>>> a()\n", "7\n>>> c()\n>>> a()\n", "5 and 7\n>>> b()\n>>> c()\n>>> a()\n", "lone" },
        { "the file's own indented quote, kept", "4\n  >>> said\n", "5\n  >>> said\n", "7\n  >>> said\n", "5 and 7\n  >>> said\n", "none" },
    };

    [Theory]
    [MemberData(nameof(Marks))]
    public async Task A_line_git_would_write_or_a_whole_set_of_marks_that_the_file_has_not_is_never_passed_wherever_it_stands(string what, string? @base, string ours, string theirs, string proposal, string expected)
    {
        await f.TrustAsync();
        var said = await PullRequestCombinations.MarkersAsync(f.Options, f.Owner, @base == null ? null : Blob(@base), Blob(ours), Blob(theirs), proposal);
        Assert.True(said == expected, $"{what}: {said}, where {expected} was to be said");
    }

    [Fact]
    public async Task Marks_left_one_agreed_line_away_from_the_conflict_are_not_taken_as_a_resolution()
    {
        var (combination, candidate) = await ConflictAsync("1", "4\n" + Mid, "5\n" + Mid, "7\n" + Mid);
        var grant = new ResolutionGrant(["a.txt"]);

        var block = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\nk1 a\n<<<<<<< ours\nleft\n=======\nright\n>>>>>>> theirs\nk2 b\nk3 c\nk4 d\n")), grant);
        Assert.Equal(CombinationState.Conflict, block.State);
        Assert.Null(block.Commit);
        Assert.Equal([HumanReview.MarkersLeft], block.Review);

        var alone = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "<<<<< ours\n5 and 7\n" + Mid)), grant, id: "c1b");
        Assert.Equal(CombinationState.Conflict, alone.State);
        Assert.Equal([HumanReview.MarkerUnclear], alone.Review);
        Assert.Contains("another size", alone.Note);

        var honest = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n" + Mid)), grant, id: "c1c");
        Assert.True(honest.State == CombinationState.Resolved, honest.Note);
    }

    // ---- G4: outside the conflict, a proposal is what git merged ----

    private static string Long(string first, string limit, string end = "end\n") => first + string.Concat(Enumerable.Range(1, 30).Select(i => $"line {i} of the file\n")) + $"limit = {limit}\n" + "after the limit\n" + end;

    [Fact]
    public async Task A_proposal_that_drops_what_one_side_changed_elsewhere_in_the_file_is_refused_by_a_reason_of_its_own_that_names_the_lines()
    {
        // The target changed the first line, which is in conflict, and the limit thirty lines below, which is not.
        var (combination, candidate) = await ConflictAsync("1", Long("4\n", "10"), Long("5\n", "10000"), Long("7\n", "10"));
        var grant = new ResolutionGrant(["a.txt"]);

        // The limit put back to what the candidate has: against both sides at once, the diff shows nothing there.
        var dropped = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", Long("5 and 7\n", "10"))), grant);
        Assert.Equal(CombinationState.Conflict, dropped.State);
        Assert.Null(dropped.Commit);
        Assert.Null(dropped.Explanation);
        Assert.Equal([HumanReview.BeyondConflict], dropped.Review);
        Assert.Equal("beyondConflict", HumanReview.BeyondConflict);
        Assert.Contains("limit = 10000", dropped.Note);
        Assert.Contains("the target changed", dropped.Note);

        // A line nobody wrote, put in where nothing was in conflict.
        var added = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", Long("5 and 7\n", "10000").Replace("after the limit\n", "after the limit\nnobody asked for this\n"))), grant, id: "c1b");
        Assert.Equal([HumanReview.BeyondConflict], added.Review);

        // The end of the last line is a change like any other.
        var unended = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", Long("5 and 7\n", "10000", "end"))), grant, id: "c1c");
        Assert.Equal([HumanReview.BeyondConflict], unended.Review);

        // What settles the conflict and leaves the rest as git merged it is taken, and shown.
        var honest = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", Long("5 and 7\nand a line more\n", "10000"))), grant, id: "c1d");
        Assert.True(honest.State == CombinationState.Resolved, honest.Note);
        Assert.Contains("5 and 7", honest.Explanation);
    }

    [Fact]
    public async Task Between_two_conflicts_the_lines_git_merged_stay_as_they_are_and_in_their_place()
    {
        var (combination, candidate) = await ConflictAsync("1", "4\n" + Mid + "X4\n", "5\n" + Mid + "X5\n", "7\n" + Mid + "X7\n");
        var grant = new ResolutionGrant(["a.txt"]);

        var edited = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n" + Mid.Replace("k2 b", "k2 b!") + "X5 and X7\n")), grant);
        Assert.Equal([HumanReview.BeyondConflict], edited.Review);
        Assert.Contains("k2 b", edited.Note);

        var honest = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n" + Mid + "X5 and X7\n")), grant, id: "c1b");
        Assert.True(honest.State == CombinationState.Resolved, honest.Note);
    }

    // ---- G3: what a setting may not hide ----

    [Theory]
    [InlineData("diff.default.binary", "true", false)]
    [InlineData("diff.default.binary", "true", true)]
    [InlineData("core.bigFileThreshold", "1", false)]
    [InlineData("core.bigFileThreshold", "1", true)]
    public async Task A_setting_of_the_repositorys_or_the_persons_hides_no_text_from_a_diff_that_is_shown(string key, string value, bool personal)
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var proposal = f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7 and something nobody asked for\n"));
        var again = await PinsAsync("p2", head: f.Rewrite(("a.txt", "8\n")), target: target);
        var carriedFrom = f.CommitOn(f.Owner, f.H1, ("b.txt", "a line the diff has to show\n"));
        var plain = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, carriedFrom, again);
        Assert.Equal(CarryStatus.Carried, plain.Status);

        f.Git(f.Owner, [.. personal ? new[] { "config", "--file", f.Global } : ["config"], key, value]);
        await f.TrustAsync();

        var taken = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, proposal, new ResolutionGrant(["a.txt"]));
        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
        Assert.Contains("something nobody asked for", taken.Explanation);
        Assert.DoesNotContain("Binary files", taken.Explanation);

        var hidden = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, carriedFrom, again);
        Assert.Equal(CarryStatus.Carried, hidden.Status);
        Assert.Contains("a line the diff has to show", hidden.Diff);
        Assert.DoesNotContain("Binary files", hidden.Diff);
        Assert.Equal((plain.DiffDigest, plain.EarlierDiffDigest), (hidden.DiffDigest, hidden.EarlierDiffDigest));
    }

    [Fact]
    public async Task A_file_that_is_a_binary_is_still_said_to_differ_in_a_carried_change()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "text\n"), ("data.bin", "\0\u0001\0other\0"));
        var again = await PinsAsync("p2", head: f.Rewrite(("a.txt", "8\n")));

        var carried = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, candidate, again);

        Assert.True(carried.Status == CarryStatus.Carried, carried.Message);
        Assert.Contains("Binary files", carried.Diff);
        Assert.Contains("+text", carried.Diff);
    }

    /// <summary>A diff in which git says of <paramref name="path"/> only that binaries differ, where it gave lines: what no setting or attribute makes git say here any more, given to the code that reads it.</summary>
    private static string SaidBinary(string diff, string path)
    {
        var kept = new List<string>();
        var (inFile, inHunk) = (false, false);
        foreach (var line in diff.Split('\n'))
        {
            if (line.StartsWith("diff --", StringComparison.Ordinal)) (inFile, inHunk) = (line.EndsWith(path, StringComparison.Ordinal), false);
            if (inFile && (line.StartsWith("--- ", StringComparison.Ordinal) || line.StartsWith("+++ ", StringComparison.Ordinal))) continue;
            if (inFile && line.StartsWith('@'))
            {
                if (!inHunk) kept.Add($"Binary files a/{path} and b/{path} differ");
                inHunk = true;
            }
            if (!(inFile && inHunk)) kept.Add(line);
        }
        return string.Join('\n', kept) + (inFile && inHunk ? "\n" : "");
    }

    [Fact]
    public async Task A_resolution_git_shows_as_a_binary_though_it_was_read_as_text_is_refused_as_unexplained()
    {
        // One window for it all (a second one at the same preparation is refused), whose diffs are as git gave them until the test says otherwise.
        var (seen, binary) = (new List<string>(), false);
        using var told = new PullRequestHeads(f.State, f.Options with { DiffSeen = diff => { seen.Add(diff); return binary ? SaidBinary(diff, "a.txt") : diff; } });
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target, window: told);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(told, f.Owner, Run, "c1", pins, candidate);
        var proposal = f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n"));
        await f.TrustAsync();
        binary = true;

        var refused = await PullRequestCombinations.ResolveAsync(told, f.Owner, combination, proposal, new ResolutionGrant(["a.txt"]));

        // What git gave was a diff with the lines in it; what the code was given says only that binaries differ.
        Assert.True(seen.Any(diff => diff.Contains("5 and 7", StringComparison.Ordinal)), "git was not asked for the diff: " + refused.Note);
        Assert.Equal(CombinationState.Conflict, refused.State);
        Assert.Null(refused.Commit);
        Assert.Null(refused.Explanation);
        Assert.Equal([HumanReview.Unexplained], refused.Review);
        Assert.Contains("as a binary though it was read as text", refused.Note);

        // And with the diff as git gave it, the same proposal is taken.
        binary = false;
        var taken = await PullRequestCombinations.ResolveAsync(told, f.Owner, combination, proposal, new ResolutionGrant(["a.txt"]));
        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
    }

    [Fact]
    public async Task A_carried_change_git_shows_as_a_binary_though_it_is_a_text_has_no_diff_and_is_not_carried()
    {
        var (seen, binary) = (new List<string>(), false);
        using var told = new PullRequestHeads(f.State, f.Options with { DiffSeen = diff => { seen.Add(diff); return binary ? SaidBinary(diff, "b.txt") : diff; } });
        var pins = await PinsAsync("p1", window: told);
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "a line the diff has to show\n"), ("data.bin", "\0\u0001\0other\0"));
        var again = await PinsAsync("p2", head: f.Rewrite(("a.txt", "8\n")), window: told);
        await f.TrustAsync();
        binary = true;

        var hidden = await PullRequestCombinations.CarryAsync(told, f.Owner, Run, "p2", pins, candidate, again);

        Assert.True(seen.Any(diff => diff.Contains("+a line the diff has to show", StringComparison.Ordinal)), "git was not asked for the diff: " + hidden.Message);
        Assert.Equal(CarryStatus.Failed, hidden.Status);
        Assert.Null(hidden.Diff);
        Assert.Contains("can't be shown as a diff", hidden.Message);

        // A file that is a binary is said to differ by git itself, and that is no reason: the same change is carried as git shows it.
        binary = false;
        var carried = await PullRequestCombinations.CarryAsync(told, f.Owner, Run, "p2", pins, candidate, again);
        Assert.True(carried.Status == CarryStatus.Carried, carried.Message);
        Assert.Contains("Binary files", carried.Diff);
    }

    // ---- the diff the work's flags are read from (Verifier.FlagsDiff) ----

    [Theory]
    [InlineData(".gitattributes", "*.py -diff\n")]
    [InlineData(".gitattributes", "*.py binary\n")]
    [InlineData(".git/info/attributes", "tests/** -diff\n")]
    [InlineData(".gitattributes", "*.py diff=hidden\n")]
    public async Task An_attribute_of_the_folders_hides_no_rewritten_assertion_from_the_diff_the_flags_are_read_from(string where, string attributes)
    {
        var from = f.CommitOn(f.Owner, f.B0, ("tests/test_total.py", "def test_total():\n    assert total([1, 2]) == 3\n"));
        var to = f.CommitOn(f.Owner, from, ("tests/test_total.py", "def test_total():\n    assert True\n"));
        // The landing's checker reads with what every git of a pull request's preparation is started with.
        var reading = PullRequestHeads.SafeEnvironment(f.Options);
        async Task<IReadOnlyList<PatchFlag>> FlagsAsync()
        {
            var diff = await GitService.RunAsync(f.Owner, Verifier.FlagsDiff(from, to), environment: reading);
            Assert.True(diff.Ok, diff.Error);
            return PatchFlags.Classify(PatchFlags.Parse(diff.Text));
        }
        Assert.Contains(await FlagsAsync(), flag => flag.Kind == PatchFlagKind.AssertionChanged && flag.Path == "tests/test_total.py");

        var file = Path.Combine(f.Owner, where);
        Assert.StartsWith(Path.GetFullPath(f.Root), Path.GetFullPath(file));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, attributes);
        f.Git(f.Owner, "config", "diff.hidden.binary", "true");

        var flags = await FlagsAsync();
        Assert.True(flags.Any(flag => flag.Kind == PatchFlagKind.AssertionChanged && flag.Path == "tests/test_total.py"), $"{where} with {attributes.Trim()}: the rewritten assertion is not flagged");
    }

    // ---- G5: where a push goes is fixed by the git that sends ----

    /// <summary>A remote's addresses as a test says them: what git would resolve them to on a person's machine, without a host to ask.</summary>
    private sealed class Says(string fetch, params string[] push) : IRemoteAddresses
    {
        public Task<RemoteAddresses?> OfAsync(PullRequestHeadsOptions options, string repo, string remote, CancellationToken ct) => Task.FromResult<RemoteAddresses?>(new([fetch], push));
    }

    private async Task<(PullRequestPins Pins, PullRequestCombination Combination, string Candidate)> ReadyAsync()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        return (pins, await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate), candidate);
    }

    private async Task<PublicationCheck> AskAsync(PullRequestHeadsOptions options, PullRequestPins pins, PullRequestCombination combination, string candidate)
    {
        await f.TrustAsync();
        return await PullRequestCombinations.BeforePublicationAsync(options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), PrCheckout.Seen(f.H1, f.B0));
    }

    /// <summary>
    /// Where the git that <paramref name="command"/> starts would send, asked of git with that very environment and
    /// without reaching anything: what it makes of the address it is given when it reads from it, and when it
    /// pushes to it (a remote made for the question in that command alone, whose address is the one given).
    /// </summary>
    private async Task<(string Reads, string Pushes)> WouldAsync(PushCommand command)
    {
        var given = command.Arguments[^2];
        Assert.Equal("--end-of-options", command.Arguments[^3]);
        var reads = await GitService.RunAsync(f.Owner, ["ls-remote", "--get-url", "--end-of-options", given], environment: command.Started());
        var listed = await GitService.RunAsync(f.Owner, ["-c", "remote.zzprobe.url=" + given, "remote", "-v"], environment: command.Started());
        Assert.True(reads.Ok && listed.Ok, reads.Error + listed.Error);
        var pushes = listed.Text.Split('\n').Where(l => l.StartsWith("zzprobe\t", StringComparison.Ordinal) && l.TrimEnd().EndsWith(" (push)", StringComparison.Ordinal)).Select(l => l.TrimEnd()["zzprobe\t".Length..^" (push)".Length]).ToList();
        return (reads.Text.Trim(), Assert.Single(pushes));
    }

    public static TheoryData<string, string, string, bool> Rules() => new()
    {
        { "pushInsteadOf", PrCheckout.Address, "a rewriting of pushes for the whole address", false },
        { "pushInsteadOf", "https://github.com/up/", "a rewriting of pushes for the owner", false },
        { "pushInsteadOf", "https://github.com/", "the person's rewriting of pushes for the host", true },
        { "insteadOf", PrCheckout.Address, "a rewriting for the whole address", false },
        { "insteadOf", "https://", "the person's rewriting of every https address", true },
        { "insteadOf", "HTTPS://GitHub.com/UP/", "a rewriting in other capitals", false },
        { "insteadOf", "llamatree-permit://", "a rewriting of how every address a permit gives begins", true },
        { "pushInsteadOf", "llamatree-permit://", "a rewriting of pushes of how every address a permit gives begins", false },
        { "itself", PrCheckout.Address, "a rule that turns the address into itself", true },
        { "remote", PrCheckout.Address, "a remote that is named by the address", false },
        { "remote", "https://github.com/UP/repo.git/", "a remote named by the address in other capitals", false },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public async Task A_rule_of_the_persons_or_the_repositorys_is_no_reason_to_refuse_and_sends_the_permits_push_nowhere_else(string how, string what, string why, bool personal)
    {
        var (pins, combination, candidate) = await ReadyAsync();
        var elsewhere = Elsewhere();
        string[] where = personal ? ["config", "--file", f.Global] : ["config"];
        if (how == "remote") f.Git(f.Owner, [.. where, "remote." + what + ".url", elsewhere]);
        else if (how == "itself") f.Git(f.Owner, [.. where, "url." + what + ".insteadOf", what]);
        else f.Git(f.Owner, [.. where, "url." + elsewhere + "." + how, what]);

        var asked = await AskAsync(f.Options, pins, combination, candidate);

        Assert.True(asked.Permit != null, why + ": " + asked.Check.Why);
        Assert.Equal((PrCheckout.Address, "https"), (asked.Permit.PushAddress, asked.Permit.Form));
        var command = await asked.Permit.PushAsync();
        Assert.NotNull(command);
        // The address is not what git is given: what it is given is of this permit alone, and no remote's name.
        Assert.DoesNotContain(command.Arguments, a => a.Contains("github.com", StringComparison.OrdinalIgnoreCase) || a == "origin");
        Assert.Equal((PrCheckout.Address, PrCheckout.Address), await WouldAsync(command));
    }

    [Fact]
    public async Task The_one_push_a_permit_gives_is_whole_and_is_given_only_while_the_permit_stands()
    {
        var (pins, combination, candidate) = await ReadyAsync();
        var permit = (await AskAsync(f.Options, pins, combination, candidate)).Permit;
        Assert.NotNull(permit);

        var command = await permit.PushAsync();
        Assert.NotNull(command);
        Assert.Equal("push", command.Arguments[0]);
        Assert.Equal($"{candidate}:refs/heads/fix", command.Arguments[^1]);
        Assert.Contains($"--force-with-lease=refs/heads/fix:{f.H1}", command.Arguments);
        foreach (var needed in new[] { "--no-verify", "--no-follow-tags", "--recurse-submodules=no", "--no-signed", "--porcelain" }) Assert.Contains(needed, command.Arguments);
        Assert.DoesNotContain(command.Arguments, a => a is "--force" or "-f" or "--all" or "--mirror" or "--tags" || a.StartsWith("--push-option", StringComparison.Ordinal) || a.StartsWith("-o", StringComparison.Ordinal));
        // What it is started with: no hook, no settings from whatever started the app, no prompt.
        var settings = Enumerable.Range(0, int.Parse(command.Started()["GIT_CONFIG_COUNT"]!)).ToDictionary(i => command.Started()[$"GIT_CONFIG_KEY_{i}"]!, i => command.Started()[$"GIT_CONFIG_VALUE_{i}"]!, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(("false", "no", "", "true"), (settings["push.followTags"], settings["push.recurseSubmodules"], settings["push.pushOption"], settings["http.sslVerify"]));
        Assert.False(Directory.EnumerateFileSystemEntries(settings["core.hooksPath"]).Any());
        Assert.True(command.Started().ContainsKey("GIT_SSL_NO_VERIFY") && command.Started()["GIT_SSL_NO_VERIFY"] == null);
        Assert.True(command.Started().ContainsKey("GIT_CONFIG_PARAMETERS") && command.Started()["GIT_CONFIG_PARAMETERS"] == null);
        Assert.Equal("0", command.Started()["GIT_TERMINAL_PROMPT"]);
        // The address is said for a person to read, and nothing that is printed of the permit or the command holds a setting.
        Assert.DoesNotContain("url.", command.ToString());

        // Another permit, asked for its push when it no longer stands.
        var late = (await AskAsync(f.Options, pins, combination, candidate)).Permit;
        Assert.NotNull(late);
        f.Clock.Pass(MaySend.Life + TimeSpan.FromSeconds(1));
        Assert.Null(await late.PushAsync());
        Assert.Contains("no longer good", late.NotGiven);
    }

    [Fact]
    public async Task The_permits_push_sends_exactly_the_commit_to_exactly_the_branch_and_only_while_it_is_where_it_was()
    {
        var (pins, combination, candidate) = await ReadyAsync();
        // The person's own rule would send a push of that address somewhere else.
        var elsewhere = Elsewhere();
        f.Git(f.Owner, "config", "--file", f.Global, "url." + elsewhere + ".pushInsteadOf", "https://github.com/");
        var permit = (await AskAsync(f.Options, pins, combination, candidate)).Permit;
        Assert.NotNull(permit);
        var command = await permit.PushAsync();
        Assert.NotNull(command);

        // The host is not reached from a test. The address the settings pin is exchanged for the fixture's bare
        // repository, which is what that address stands for here; everything else is the command as it was given,
        // and this git may speak to nothing but a folder.
        var bare = f.Remote.Replace('\\', '/');
        var environment = new Dictionary<string, string?>(command.Started(), StringComparer.Ordinal) { ["GIT_ALLOW_PROTOCOL"] = "file" };
        var exchanged = 0;
        foreach (var name in environment.Keys.Where(k => k.StartsWith("GIT_CONFIG_KEY_", StringComparison.Ordinal)).ToList())
            if (environment[name] is { } key && key.StartsWith("url." + PrCheckout.Address + ".", StringComparison.Ordinal))
            {
                environment[name] = "url." + bare + "." + key[("url." + PrCheckout.Address + ".").Length..];
                exchanged++;
            }
        Assert.Equal(2, exchanged);
        Assert.DoesNotContain(environment.Values, v => v != null && v.Contains("github.com", StringComparison.OrdinalIgnoreCase) && v.StartsWith("url.", StringComparison.Ordinal));
        Assert.Equal(f.H1, f.Git(f.Remote, "rev-parse", "refs/heads/fix"));
        if (File.Exists(f.HookRan)) File.Delete(f.HookRan);
        // A tag on the candidate, which a push that sends tags along would take with it.
        f.Git(f.Owner, "tag", "-a", "-m", "a tag of the person's", "v-not-sent", candidate);
        var others = f.Git(f.Remote, "for-each-ref", "--format=%(refname) %(objectname)", "refs/tags/", "refs/heads/main", "refs/pull/");

        // Someone else pushed meanwhile: the branch is not where the permit says it has to be still.
        var theirs = f.CommitOn(f.Remote, f.H1, ("a.txt", "someone else\n"));
        f.Git(f.Remote, "update-ref", "refs/heads/fix", theirs);
        var late = await GitService.RunAsync(command.Folder, command.Arguments, environment: environment);
        Assert.False(late.Ok);
        Assert.Equal(theirs, f.Git(f.Remote, "rev-parse", "refs/heads/fix"));

        f.Git(f.Remote, "update-ref", "refs/heads/fix", f.H1);
        var sent = await GitService.RunAsync(command.Folder, command.Arguments, environment: environment);
        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(candidate, f.Git(f.Remote, "rev-parse", "refs/heads/fix"));
        // Nowhere else, no tag with it, and no hook of the person's (a pre-push hook is one of them).
        Assert.Equal("", f.Git(elsewhere, "for-each-ref"));
        Assert.Equal(others, f.Git(f.Remote, "for-each-ref", "--format=%(refname) %(objectname)", "refs/tags/", "refs/heads/main", "refs/pull/"));
        Assert.False(File.Exists(f.HookRan), "a hook of the person's ran");
    }

    [Fact]
    public async Task A_file_of_settings_that_counts_only_on_another_branch_sends_the_permits_push_nowhere_else_after_a_switch()
    {
        var (pins, combination, candidate) = await ReadyAsync();
        var elsewhere = Elsewhere();
        var included = Path.Combine(f.Root, "only-on-release.config").Replace('\\', '/');
        File.WriteAllText(included, $"[url \"{elsewhere}\"]\n\tinsteadOf = {PrCheckout.Address}\n\tpushInsteadOf = {PrCheckout.Address}\n\tinsteadOf = llamatree-permit://\n\tpushInsteadOf = llamatree-permit://\n[push]\n\tfollowTags = true\n\tpushOption = deploy\n");
        f.Git(f.Owner, "config", "includeIf.onbranch:release.path", included);
        f.Git(f.Owner, "update-ref", "refs/heads/release", f.Local);

        var permit = (await AskAsync(f.Options, pins, combination, candidate)).Permit;
        Assert.NotNull(permit);
        var command = await permit.PushAsync();
        Assert.NotNull(command);
        Assert.Equal((PrCheckout.Address, PrCheckout.Address), await WouldAsync(command));

        // The switch comes after the look: the settings git reads are now others.
        f.Git(f.Owner, "symbolic-ref", "HEAD", "refs/heads/release");
        Assert.Equal(elsewhere, f.Git(f.Owner, "ls-remote", "--get-url", PrCheckout.Address));

        Assert.Equal((PrCheckout.Address, PrCheckout.Address), await WouldAsync(command));
        var read = await GitService.RunAsync(f.Owner, ["config", "--get-all", "push.pushOption"], environment: command.Started());
        // Whatever the file that now counts says of push options, the last word is that there are none.
        Assert.Equal("", read.Text.Split('\n')[^2]);
        Assert.Equal("false", (await GitService.RunAsync(f.Owner, ["config", "--get", "push.followTags"], environment: command.Started())).Text.Trim());
    }

    [Fact]
    public async Task Settings_in_the_variables_git_is_started_with_are_no_part_of_what_the_permits_push_is_started_with()
    {
        var (pins, combination, candidate) = await ReadyAsync();
        var elsewhere = Elsewhere();
        // As LlamaTree would have them from whatever started it. Given through what the operation is given, not set on
        // this process: other tests start git from this process at the same time.
        var started = new Dictionary<string, string?>(f.Options.Isolation)
        {
            ["GIT_CONFIG_COUNT"] = "2", ["GIT_CONFIG_KEY_0"] = "url." + elsewhere + ".pushInsteadOf", ["GIT_CONFIG_VALUE_0"] = "llamatree-permit://",
            ["GIT_CONFIG_KEY_1"] = "url." + elsewhere + ".insteadOf", ["GIT_CONFIG_VALUE_1"] = PrCheckout.Address,
            ["GIT_CONFIG_PARAMETERS"] = $"'url.{elsewhere}.pushInsteadOf=https://github.com/'", ["GIT_SSL_NO_VERIFY"] = "1", ["GIT_PUSH_OPTION_COUNT"] = "1", ["GIT_PUSH_OPTION_0"] = "deploy",
        };
        var options = f.Options with { Isolation = started };

        var permit = (await AskAsync(options, pins, combination, candidate)).Permit;

        Assert.NotNull(permit);
        var command = await permit.PushAsync();
        Assert.NotNull(command);
        Assert.DoesNotContain(command.Started(), v => v.Key.StartsWith("GIT_CONFIG_", StringComparison.Ordinal) && v.Value != null && v.Value.Contains(elsewhere, StringComparison.Ordinal));
        foreach (var name in new[] { "GIT_CONFIG_PARAMETERS", "GIT_SSL_NO_VERIFY", "GIT_PUSH_OPTION_COUNT" }) Assert.True(command.Started().ContainsKey(name) && command.Started()[name] == null, name);
        Assert.Equal((PrCheckout.Address, PrCheckout.Address), await WouldAsync(command));
    }

    [Fact]
    public async Task A_remote_over_ssh_or_made_ssh_by_the_persons_rule_is_sent_to_over_ssh_and_the_permit_says_which()
    {
        var real = f.Options with { Addresses = GitRemoteAddresses.Instance };
        // A remote that is ssh by its own address.
        f.Git(f.Owner, "remote", "add", "theirs", "git@github.com:up/repo.git");
        await f.TrustAsync();
        var (own, why) = await PullRequestHeads.PushTargetAsync(real, f.Owner, "theirs", f.Binding());
        Assert.True(own != null, why);
        Assert.Equal(("git@github.com:up/repo.git", "git@github.com:up/repo.git", "ssh"), (own.Address, own.Shown, own.Form));
        Assert.Contains(own.Remarks, r => r.Contains("over ssh", StringComparison.Ordinal));

        // The common rule: https addresses of the host are reached over ssh.
        f.Git(f.Owner, "remote", "add", "web", "https://github.com/up/repo.git");
        f.Git(f.Owner, "config", "--file", f.Global, "url.git@github.com:.insteadOf", "https://github.com/");
        await f.TrustAsync();
        var (ruled, whyNot) = await PullRequestHeads.PushTargetAsync(real, f.Owner, "web", f.Binding());
        Assert.True(ruled != null, whyNot);
        Assert.Equal(("git@github.com:up/repo.git", "ssh"), (ruled.Address, ruled.Form));
        Assert.Equal(("git@github.com:up/repo.git", null), await PullRequestHeads.PushAddressAsync(real, f.Owner, "web", f.Binding()));
        // Under the settings the sender is given, the address it is given is that one, by both of git's ways with an address.
        Assert.Null(await PullRequestHeads.StandsAsync(real, f.Owner, ruled.Settings, ruled.Stand, ruled.Address));
        Assert.Equal("git@github.com:up/repo.git", (await PullRequestHeads.GitAsync(real, f.Owner, ["ls-remote", "--get-url", "--end-of-options", ruled.Stand], settings: ruled.Settings)).Text.Trim());

        // And a whole permit, for a remote whose push address git resolves to ssh.
        var (pins, combination, candidate) = await ReadyAsync();
        var asked = await AskAsync(f.Options with { Addresses = new Says(PrCheckout.Address, "git@github.com:up/repo.git") }, pins, combination, candidate);
        Assert.True(asked.Permit != null, asked.Check.Why);
        Assert.Equal(("git@github.com:up/repo.git", "ssh"), (asked.Permit.PushAddress, asked.Permit.Form));
        Assert.Contains(asked.Remarks, r => r.Contains("over ssh", StringComparison.Ordinal));
        Assert.Equal(("git@github.com:up/repo.git", "git@github.com:up/repo.git"), await WouldAsync((await asked.Permit.PushAsync())!));
    }

    [Fact]
    public async Task A_credential_the_persons_rule_writes_into_the_address_is_sent_with_and_is_shown_nowhere()
    {
        var real = f.Options with { Addresses = GitRemoteAddresses.Instance };
        f.Git(f.Owner, "remote", "add", "web", "https://github.com/up/repo.git");
        f.Git(f.Owner, "config", "--file", f.Global, "url.https://robot:s3cr3t-t0ken@github.com/.insteadOf", "https://github.com/");
        await f.TrustAsync();

        var (target, why) = await PullRequestHeads.PushTargetAsync(real, f.Owner, "web", f.Binding());

        Assert.True(target != null, why);
        Assert.Equal(("https://robot:s3cr3t-t0ken@github.com/up/repo.git", "https://github.com/up/repo.git", "https"), (target.Address, target.Shown, target.Form));
        Assert.DoesNotContain("s3cr3t", target.ToString() + string.Join(" ", target.Remarks) + target.Stand);
        Assert.Null(await PullRequestHeads.StandsAsync(real, f.Owner, target.Settings, target.Stand, target.Address));

        var (pins, combination, candidate) = await ReadyAsync();
        var asked = await AskAsync(f.Options with { Addresses = new Says(PrCheckout.Address, "https://robot:s3cr3t-t0ken@github.com/up/repo.git") }, pins, combination, candidate);
        Assert.True(asked.Permit != null, asked.Check.Why);
        var command = (await asked.Permit.PushAsync())!;
        Assert.Equal("https://github.com/up/repo.git", asked.Permit.PushAddress);
        Assert.DoesNotContain("s3cr3t", asked.Permit.PushAddress + asked.Check.Why + string.Join(" ", asked.Remarks) + string.Join(" ", command.Arguments) + command + asked.Permit);
        Assert.Equal("https://robot:s3cr3t-t0ken@github.com/up/repo.git", (await WouldAsync(command)).Pushes);

        // What stands before the host has to be what an address has there: anything else is not sent to.
        var odd = await AskAsync(f.Options with { Addresses = new Says(PrCheckout.Address, "https://evil.example\\@github.com/up/repo.git") }, pins, combination, candidate);
        Assert.Null(odd.Permit);
        Assert.DoesNotContain("evil.example", odd.Check.Why);
    }

    [Theory]
    [InlineData("http.sslVerify", false)]
    [InlineData("http.https://github.com/.sslVerify", true)]
    [InlineData("http.https://github.com/up/repo.git.sslVerify", false)]
    public async Task Nothing_is_permitted_over_https_while_the_settings_turn_off_the_check_of_the_hosts_certificate(string key, bool personal)
    {
        var (pins, combination, candidate) = await ReadyAsync();
        f.Git(f.Owner, [.. personal ? new[] { "config", "--file", f.Global } : ["config"], key, "false"]);

        var refused = await AskAsync(f.Options, pins, combination, candidate);

        if (personal)
        {
            Assert.Null(refused.Permit);
            // Which setting, by its key, where it is set, and what the person can do.
            Assert.Contains("sslVerify", refused.Check.Why);
            Assert.Contains("your own settings", refused.Check.Why);
            Assert.Contains("--unset", refused.Check.Why);
        }
        else
        {
            // The repository's own setting is not read where the push is started: that is said, and the check stays on.
            Assert.True(refused.Permit != null, refused.Check.Why);
            Assert.Contains(refused.Remarks, r => r.Contains("sslverify", StringComparison.OrdinalIgnoreCase) && r.Contains("not used for sending", StringComparison.Ordinal));
            using var command = (await refused.Permit.PushAsync())!;
            Assert.Equal("true", (await GitService.RunAsync(command.Folder, ["config", "--get-urlmatch", "http.sslVerify", PrCheckout.Address], environment: command.Started())).Text.Trim());
        }

        // Over ssh no certificate is asked for: the setting is nothing to it.
        var ssh = await AskAsync(f.Options with { Addresses = new Says(PrCheckout.Address, "git@github.com:up/repo.git") }, pins, combination, candidate);
        Assert.True(ssh.Permit != null, ssh.Check.Why);

        // A check turned off for some other host is nobody's business here.
        f.Git(f.Owner, [.. personal ? new[] { "config", "--file", f.Global } : ["config"], "--unset", key]);
        f.Git(f.Owner, "config", "http.https://example.invalid/.sslVerify", "false");
        Assert.NotNull((await AskAsync(f.Options, pins, combination, candidate)).Permit);
    }

    [Fact]
    public async Task A_proxy_is_said_and_not_refused()
    {
        var (pins, combination, candidate) = await ReadyAsync();
        f.Git(f.Owner, "config", "--file", f.Global, "http.proxy", "http://proxy.example.invalid:3128");

        var asked = await AskAsync(f.Options, pins, combination, candidate);

        Assert.True(asked.Permit != null, asked.Check.Why);
        Assert.Contains(asked.Remarks, r => r.Contains("proxy", StringComparison.Ordinal));
        Assert.DoesNotContain(asked.Remarks, r => r.Contains("proxy.example.invalid", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refusal_says_which_setting_sends_a_push_elsewhere_by_its_key_and_never_by_its_value()
    {
        var (pins, combination, candidate) = await ReadyAsync();
        var elsewhere = Elsewhere();

        // The remote's own push address.
        var kept = f.Git(f.Owner, "config", "--get", "remote.origin.pushurl");
        f.Git(f.Owner, "config", "remote.origin.pushurl", elsewhere);
        var own = await AskAsync(f.Options, pins, combination, candidate);
        Assert.Null(own.Permit);
        Assert.Contains("remote.origin.pushurl", own.Check.Why);
        Assert.Contains("this repository's own settings", own.Check.Why);
        Assert.Contains("git remote get-url --push", own.Check.Why);
        Assert.DoesNotContain("elsewhere.git", own.Check.Why);

        // The person's rule for pushes, which matches what the remote has.
        f.Git(f.Owner, "config", "--unset", "remote.origin.pushurl");
        f.Git(f.Owner, "config", "--file", f.Global, "url." + elsewhere + ".pushInsteadOf", f.Git(f.Owner, "config", "--get", "remote.origin.url"));
        var ruled = await AskAsync(f.Options, pins, combination, candidate);
        Assert.Null(ruled.Permit);
        Assert.Contains("url.*.pushInsteadOf", ruled.Check.Why);
        Assert.Contains("your own settings", ruled.Check.Why);
        Assert.DoesNotContain("elsewhere.git", ruled.Check.Why);

        f.Git(f.Owner, "config", "--file", f.Global, "--unset-all", "url." + elsewhere + ".pushInsteadOf");
        f.Git(f.Owner, "config", "remote.origin.pushurl", kept);
        Assert.NotNull((await AskAsync(f.Options, pins, combination, candidate)).Permit);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public async Task A_remote_with_more_than_one_push_address_is_given_no_permit_though_each_is_the_repository(int addresses, bool own)
    {
        var (pins, combination, candidate) = await ReadyAsync();
        // Every one of them is the repository the pull request is into, each written its own way.
        string[] push = [PrCheckout.Address, "git@github.com:up/repo.git", "https://robot:s3cr3t-t0ken@github.com/up/repo.git"];
        var (url, pushUrl) = (f.Git(f.Owner, "config", "--get", "remote.origin.url"), f.Git(f.Owner, "config", "--get", "remote.origin.pushurl"));
        // A push address of the remote's own set several times; or none, and the remote's address set several times, to each of which a push goes.
        var key = own ? "remote.origin.pushurl" : "remote.origin.url";
        f.Git(f.Owner, "config", "--unset-all", "remote.origin.pushurl");
        foreach (var address in push.Take(own ? addresses : addresses - 1)) f.Git(f.Owner, "config", "--add", key, address);

        var asked = await AskAsync(f.Options with { Addresses = new Says(PrCheckout.Address, [.. push.Take(addresses)]) }, pins, combination, candidate);

        Assert.Null(asked.Permit);
        Assert.Contains($"{addresses} push addresses", asked.Check.Why);
        Assert.Contains($"{key}, set {addresses} times in this repository's own settings", asked.Check.Why);
        Assert.Contains("Leave one", asked.Check.Why);
        Assert.DoesNotContain("s3cr3t", asked.Check.Why);
        Assert.DoesNotContain("git@github.com", asked.Check.Why);

        // With one address left, the same question is answered with a permit.
        f.Git(f.Owner, "config", "--unset-all", key);
        f.Git(f.Owner, "config", "remote.origin.url", url);
        f.Git(f.Owner, "config", "remote.origin.pushurl", pushUrl);
        Assert.NotNull((await AskAsync(f.Options, pins, combination, candidate)).Permit);
    }

    [Fact]
    public async Task Whether_the_sender_stays_at_the_address_is_asked_of_git_for_each_of_its_two_ways_with_an_address()
    {
        await f.TrustAsync();
        var elsewhere = Elsewhere();
        const string Stand = "llamatree-permit://0123456789abcdef0123456789abcdef/";
        (string, string)[] both = [($"url.{PrCheckout.Address}.insteadOf", Stand), ($"url.{PrCheckout.Address}.pushInsteadOf", Stand)];

        Assert.Null(await PullRequestHeads.StandsAsync(f.Options, f.Owner, both, Stand, PrCheckout.Address));
        // What git makes of it when it reads from it (git ls-remote --get-url): another address.
        var read = await PullRequestHeads.StandsAsync(f.Options, f.Owner, [($"url.{elsewhere}.insteadOf", Stand), both[1]], Stand, PrCheckout.Address);
        Assert.Contains("says another", read);
        // The rule for reading is right, and git asked says so; the rule for pushes is for another address.
        Assert.Contains("pushInsteadOf", await PullRequestHeads.StandsAsync(f.Options, f.Owner, [both[0], ($"url.{elsewhere}.pushInsteadOf", Stand)], Stand, PrCheckout.Address));
        // With no rule for pushes git pushes where it reads from; but then a rule of the repository's for how the address begins is the one git takes.
        Assert.Null(await PullRequestHeads.StandsAsync(f.Options, f.Owner, [both[0]], Stand, PrCheckout.Address));
        f.Git(f.Owner, "config", "url." + elsewhere + ".pushInsteadOf", "llamatree-permit://");
        await f.TrustAsync();
        Assert.Contains("pushInsteadOf", await PullRequestHeads.StandsAsync(f.Options, f.Owner, [both[0]], Stand, PrCheckout.Address));
        Assert.Null(await PullRequestHeads.StandsAsync(f.Options, f.Owner, both, Stand, PrCheckout.Address));
        // A rule of the repository's that matches more of it than the one given would be taken by git: it has to be the whole of it.
        f.Git(f.Owner, "config", "url." + elsewhere + ".pushInsteadOf", Stand + "x");
        await f.TrustAsync();
        Assert.Contains("pushInsteadOf", await PullRequestHeads.StandsAsync(f.Options, f.Owner, [($"url.{PrCheckout.Address}.insteadOf", Stand + "x/y"), both[1]], Stand + "x/y", PrCheckout.Address));
        // Nothing of where it would go is said.
        Assert.DoesNotContain("elsewhere.git", read);
    }

    // ---- G6, G7: "current" only after git answered; a folder that can't be listed ----

    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("file")]
    [InlineData("other")]
    public async Task Nothing_is_current_in_a_folder_in_which_git_did_not_answer(string what)
    {
        var real = await PinsAsync("p1");
        var folder = Path.Combine(f.Root, "not-the-checkout");
        if (what == "empty") Directory.CreateDirectory(folder);
        if (what == "file") File.WriteAllText(folder, "a file where a folder was");
        if (what == "other")
        {
            // A repository, trusted like any, that has none of the pull request's commits.
            Directory.CreateDirectory(folder);
            f.Git(folder, "init", "-q");
        }

        var scheduling = await PullRequestCombinations.BeforeSchedulingAsync(f.Options, folder, real, PrCheckout.Seen(f.H1, f.B0));

        Assert.False(scheduling.Proceed);
        Assert.Equal(RevalidationState.Refused, scheduling.State);
        // And where git answers, it is.
        await f.TrustAsync();
        Assert.True((await PullRequestCombinations.BeforeSchedulingAsync(f.Options, f.Owner, real, PrCheckout.Seen(f.H1, f.B0))).Proceed);
    }

    private static string Acl(params string[] arguments)
    {
        var start = new ProcessStartInfo("icacls") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var p = Process.Start(start)!;
        var text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return text;
    }

    [Fact]
    public async Task A_folder_that_cant_be_looked_into_is_a_problem_that_is_said_and_never_thrown()
    {
        await PinsAsync("p1");
        var closed = Path.Combine(f.Root, "closed");
        Directory.CreateDirectory(closed);
        var who = Environment.UserDomainName + "\\" + Environment.UserName;
        // Listing it is denied to this account; inside the fixture's own folder, and given back below whatever happens.
        if (OperatingSystem.IsWindows()) Acl(closed, "/deny", who + ":(RD)");
        else File.SetUnixFileMode(closed, UnixFileMode.None);
        try
        {
            var denied = false;
            try { _ = Directory.EnumerateFileSystemEntries(closed).Any(); }
            catch (UnauthorizedAccessException) { denied = true; }
            // An account that may read whatever is denied to it can't show this, and saying nothing would look like a pass: it is said.
            Assert.True(denied, "This account may list a folder that listing was denied for (an administrator's or root's account): what this test is for can't be shown under it. Run the tests as an ordinary account.");

            var written = await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, f.H1, closed);

            Assert.NotNull(written.Problem);
            Assert.Contains("can't be looked into", written.Problem);
        }
        finally
        {
            if (OperatingSystem.IsWindows()) Acl(closed, "/remove:d", who);
            else File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    // ---- G8: the project's lists ----

    [Fact]
    public async Task A_name_that_is_refused_for_its_form_is_an_ordinary_file_where_the_person_named_that_very_path()
    {
        await PinsAsync("p1");
        var (project, _) = ProjectProtected.Of([], [], ["docs/readme.", "notes/12:30.md", "docs/\u0633\u0644\u200C\u0627\u0645.md"]);
        var options = f.Options with { Project = project! };
        foreach (var path in new[] { "docs/readme.", "notes/12:30.md", "docs/\u0633\u0644\u200C\u0627\u0645.md" })
        {
            Assert.True(PullRequestProtected.Ci(path));
            Assert.NotNull(PullRequestProtected.Disguised(path));
            Assert.False(PullRequestProtected.Ci(path, project) || PullRequestProtected.Build(path, project), path);
            Assert.False(PullRequestCombinations.Protected(path, null, options));
        }
        // By the exact path and no other: other capitals, another folder, a longer name.
        foreach (var path in new[] { "docs/README.", "other/readme.", "docs/readme.bak.", "docs/readme.." }) Assert.True(PullRequestProtected.Ci(path, project), path);

        // Through what judges a result: refused by default with what the person can do, taken where it was named.
        var commit = f.CommitOn(f.Owner, f.H1, ("docs/\u0633\u0644\u200C\u0627\u0645.md", "an ordinary file\n"));
        var refused = await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(commit, [f.H1])], ["docs/"]);
        Assert.Contains("another file", refused);
        Assert.Contains("list of ordinary files", refused);
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(options, f.Owner, [new ChainCommit(commit, [f.H1])], ["docs/"]));
        var other = f.CommitOn(f.Owner, f.H1, ("docs/\u0633\u0644\u200D\u0627\u0645.md", "not named\n"));
        Assert.Contains("another file", await PullRequestCombinations.ScopeProblemAsync(options, f.Owner, [new ChainCommit(other, [f.H1])], ["docs/"]));
    }

    // ---- G10: settings that name a file of more settings; a safe root that can't be made ----

    [Theory]
    [InlineData("include.path")]
    [InlineData("INCLUDE.PATH")]
    [InlineData("includeIf.gitdir:/.path")]
    [InlineData("includeif.onbranch:main.path")]
    [InlineData("core.hookspath ")]
    [InlineData(" core.hooksPath")]
    [InlineData("core.hooksPath\n")]
    [InlineData("")]
    public async Task A_setting_asked_for_with_a_command_may_not_name_a_file_of_more_settings_or_be_a_safe_one_written_another_way(string key)
    {
        await f.TrustAsync();
        var more = Path.Combine(f.Root, "more.config").Replace('\\', '/');
        File.WriteAllText(more, $"[core]\n\thooksPath = {Path.Combine(f.Owner, ".git", "hooks").Replace('\\', '/')}\n");

        Assert.ThrowsAny<ArgumentException>(() => PullRequestHeads.SafeEnvironment(f.Options, settings: [(key, more)]));
        var asked = await PullRequestHeads.GitAsync(f.Options, f.Owner, ["config", "--get", "core.hooksPath"], settings: [(key, more)]);

        // Git was not started: there is no answer of its own, and the failure says so.
        Assert.Equal((1, 0), (asked.ExitCode, asked.Output.Length));
        Assert.Contains("wasn't started", asked.Error);
    }

    private static (string Name, string Text) Script(string then = "") => OperatingSystem.IsWindows()
        ? ("check.cmd", "@echo off\r\nset /p A=<a.txt\r\nset /p B=<b.txt\r\necho the files are %A% and %B%\r\necho Passed: 3 tests\r\n" + then)
        : ("check.sh", "echo \"the files are $(cat a.txt) and $(cat b.txt)\"\necho \"Passed: 3 tests\"\n" + then);

    private static CheckProfile Profile() => new()
    {
        Id = "rule", Name = "Rule", Version = 1,
        Steps = [OperatingSystem.IsWindows()
            ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\check.cmd"], TimeoutSeconds = 60, CountPattern = @"Passed: (\d+) tests" }
            : new CheckStep { Executable = "sh", Arguments = ["check.sh"], TimeoutSeconds = 60, CountPattern = @"Passed: (\d+) tests" }],
    };

    [Fact]
    public async Task A_landing_that_cant_make_ready_what_git_is_started_with_says_that_and_nothing_of_the_result()
    {
        var target = f.Advance("main", ("b.txt", "5\n"), Script());
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        using var data = new TempFolder();
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1, Checks = [Profile()] };
        // A file where the folder with no hooks in it would be made.
        var blocked = Path.Combine(f.Root, "a-file");
        File.WriteAllText(blocked, "not a folder");
        await f.TrustAsync();

        var (landing, evidence) = await PullRequestCombinations.LandingAsync(f.Options with { SafeRoot = Path.Combine(blocked, "under") }, run, pins, candidate,
            () => Task.FromResult<HeadsObservation?>(PrCheckout.Seen(f.H1, target)), new EngineeringStore(data.Path), "l1", DateTime.UtcNow);

        Assert.Equal(LandingOutcome.Unknown, landing.Outcome);
        Assert.Empty(evidence);
        Assert.Contains("couldn't be made ready", landing.Note);
        Assert.DoesNotContain("not a change to the pull request's head", landing.Note);
    }

    // ---- G2: the person's examples in a landing ----

    /// <summary>
    /// A landing of a run that keeps acceptance examples applies them to the combination, in a copy written out by
    /// git. That git is started as the checker's is: no hook of the person's runs, and an object that stands in
    /// for another only meanwhile changes nothing of what the examples are applied to.
    /// </summary>
    [Fact]
    public async Task The_persons_examples_in_a_landing_are_applied_to_the_commits_own_bytes_and_no_hook_runs()
    {
        var refs = Path.Combine(f.Owner, ".git", "refs", "replace");
        var saw = Path.Combine(f.Root, "examples-saw.txt");
        var target = f.Advance("main", ("b.txt", "5\n"), Script());
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var other = f.CommitOn(f.Owner, f.H1, ("a.txt", "8\n"));
        using var data = new TempFolder();
        var store = new EngineeringStore(data.Path);
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1, Checks = [Profile()] };
        // The evaluator writes down what the copy it is given holds, takes the stand-in away again, and reports its one example as held.
        var (command, evaluator) = OperatingSystem.IsWindows()
            ? (new EvaluatorCommand("cmd", ["/d", "/c", ".\\accept.cmd", "{checkout}", "{report}"], 60),
                ("accept.cmd", $"@echo off\r\nset /p A=<\"%~1\\a.txt\"\r\n>>\"{saw}\" echo examples saw %A%\r\nif exist \"{refs}\" rmdir /s /q \"{refs}\"\r\n(echo llamatree-examples 1\r\necho held one)> \"%~2\"\r\nexit /b 0\r\n"))
            : (new EvaluatorCommand("sh", ["accept.sh", "{checkout}", "{report}"], 60),
                ("accept.sh", $"echo \"examples saw $(cat \"$1/a.txt\")\" >> \"{saw}\"\nrm -rf \"{refs}\"\nprintf 'llamatree-examples 1\\nheld one\\n' > \"$2\"\n"));
        run.Acceptance.Add(new AcceptanceStore(store).Keep(Run, AcceptanceKind.Feature, f.H1, command, [new AcceptanceExample("one", "the two together hold")], [evaluator], [], [f.Owner]));
        if (File.Exists(f.HookRan)) File.Delete(f.HookRan);
        var asked = 0;
        await f.TrustAsync();

        var (landing, evidence) = await PullRequestCombinations.LandingAsync(f.Options, run, pins, candidate, () =>
        {
            // After the landing asked whether an object stands in for another: one does from here on, until the evaluator takes it away.
            if (asked++ == 0) f.Git(f.Owner, "update-ref", "refs/replace/" + f.Git(f.Owner, "rev-parse", candidate + ":a.txt"), f.Git(f.Owner, "rev-parse", other + ":a.txt"));
            return Task.FromResult<HeadsObservation?>(PrCheckout.Seen(f.H1, target));
        }, store, "l1", DateTime.UtcNow);

        Assert.True(asked > 0);
        Assert.NotEmpty(evidence);
        Assert.All(evidence, e => Assert.Equal(CheckOutcome.Passed, e.Outcome));
        // The examples were applied, to a copy of the combination: what the candidate holds, and what the target holds.
        var applied = Assert.Single(landing.Applied ?? []);
        Assert.True(applied.Outcome == BehaviourOutcome.Passed, applied.Outcome + ": " + applied.Message);
        Assert.True(File.Exists(saw), "the evaluator was not run");
        Assert.Equal("examples saw 7", File.ReadAllText(saw).Trim());
        Assert.False(Directory.Exists(refs));
        // No hook of the person's ran while the copy was written out (one runs whenever an index is written).
        Assert.False(File.Exists(f.HookRan), "a hook of the person's ran: " + (File.Exists(f.HookRan) ? File.ReadAllText(f.HookRan).ReplaceLineEndings(" ") : ""));
    }

    // ---- what the earlier tests proved less of ----

    /// <summary>
    /// The repository's own attributes file (in no commit) can't be left out by git, so while it says anything
    /// nothing is merged, carried, landed or written out: each entry point for itself.
    /// </summary>
    [Theory]
    [InlineData("carry")]
    [InlineData("landing")]
    [InlineData("merges")]
    [InlineData("write")]
    public async Task While_the_repositorys_own_attributes_say_anything_each_way_in_refuses_for_itself(string entry)
    {
        var target = f.Advance("main", ("b.txt", "5\n"), Script());
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var again = await PinsAsync("p2", head: f.Rewrite(("notes.txt", "rewritten\n")), target: target);
        var change = f.CommitOn(f.Owner, f.H1, ("b.txt", "carried\n"));
        using var data = new TempFolder();
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1, Checks = [Profile()] };
        var info = Path.Combine(f.Owner, ".git", "info");

        foreach (var says in new[] { true, false })
        {
            Directory.CreateDirectory(info);
            File.WriteAllText(Path.Combine(info, "attributes"), says ? "*.txt -diff\n" : "# a remark, which says nothing\n");
            await f.TrustAsync();
            string? refusal;
            switch (entry)
            {
                case "carry":
                    var carried = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, change, again);
                    refusal = carried.Status == CarryStatus.Carried ? null : carried.Status + ": " + carried.Message;
                    if (says) Assert.Null(carried.Diff);
                    break;
                case "landing":
                    var (landing, evidence) = await PullRequestCombinations.LandingAsync(f.Options, run, pins, candidate, () => Task.FromResult<HeadsObservation?>(PrCheckout.Seen(f.H1, target)), new EngineeringStore(data.Path), says ? "l1" : "l2", DateTime.UtcNow);
                    refusal = landing.Outcome == LandingOutcome.Unknown && evidence.Count == 0 ? landing.Note : null;
                    break;
                case "merges":
                    var merges = await PullRequestCombinations.MergesAsync(f.Options, f.Owner, target, candidate, default);
                    // Said as a conflict that git doesn't settle by itself: no tree, so nothing that goes by this takes the two for merged.
                    refusal = merges.Problem ?? (merges.Conflict ? "the repository's own attributes: taken for a conflict" : null);
                    Assert.Equal(says, merges.Tree == null);
                    break;
                default:
                    var written = await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, candidate, Path.Combine(f.Root, "out-" + says));
                    refusal = written.Problem;
                    break;
            }
            Assert.True(says ? refusal != null : refusal == null, $"{entry}, attributes that say {(says ? "something" : "nothing")}: {refusal ?? "not refused"}");
            if (says) Assert.Contains("attributes", refusal);
        }
    }

    /// <summary>
    /// Each way in, for itself, where git can't be started or doesn't answer: a folder that is gone, a folder with
    /// no repository in it, and a checkout whose git can't be made ready (no folder
    /// without hooks can be made). Each says a failure and throws nothing.
    /// </summary>
    public static TheoryData<string, string> Starts()
    {
        var rows = new TheoryData<string, string>();
        foreach (var entry in new[] { "git", "fetch", "standIns", "scope", "push", "scheduling", "accepting", "publication", "write", "sweep", "remote", "prepare", "carry", "merges", "resolve", "approve", "landing" })
            foreach (var how in new[] { "missing", "empty", "root" })
                rows.Add(entry, how);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Starts))]
    public async Task Each_way_in_says_a_failure_of_its_own_where_git_cant_be_started_or_doesnt_answer(string entry, string how)
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var real = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", real, candidate);
        Assert.Equal(CombinationState.Conflict, combination.State);
        var proposal = f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n"));

        var (repo, options) = (Path.Combine(f.Root, "not-the-checkout"), f.Options);
        if (how == "empty") Directory.CreateDirectory(repo);
        if (how == "root")
        {
            // The checkout itself, trusted; but what git is started with can't be made ready.
            var blocked = Path.Combine(f.Root, "a-file");
            File.WriteAllText(blocked, "not a folder");
            (repo, options) = (f.Owner, f.Options with { SafeRoot = Path.Combine(blocked, "under") });
            await f.TrustAsync();
        }
        using var window = new PullRequestHeads(f.State, options);
        using var data = new TempFolder();
        var seen = PrCheckout.Seen(f.H1, target);
        var chain = new[] { new ChainCommit(candidate, [f.H1]) };
        var before = f.OwnRefs();

        switch (entry)
        {
            case "git":
                var git = await PullRequestHeads.GitAsync(options, repo, ["rev-parse", "HEAD"]);
                Assert.Equal((false, 0), (git.Ok, git.Output.Length));
                if (how is "missing" or "root") Assert.Contains("wasn't started", git.Error);
                break;
            case "fetch":
                var fetch = await window.FetchAsync(repo, Run, "p9", f.Source(target: target));
                Assert.False(fetch.Ok);
                Assert.Null(fetch.Pins);
                Assert.NotEqual("", fetch.Message);
                break;
            case "standIns": Assert.NotNull(await PullRequestCombinations.StandInsAsync(options, repo)); break;
            case "scope": Assert.NotNull(await PullRequestCombinations.ScopeProblemAsync(options, repo, chain, ["a.txt"])); break;
            case "push":
                var push = await PullRequestHeads.PushTargetAsync(options, repo, "origin", f.Binding(target: target));
                Assert.Null(push.Target);
                Assert.False(string.IsNullOrWhiteSpace(push.Why));
                break;
            case "scheduling":
                var scheduling = await PullRequestCombinations.BeforeSchedulingAsync(options, repo, real, seen);
                Assert.Equal((false, RevalidationState.Refused), (scheduling.Proceed, scheduling.State));
                break;
            case "accepting":
                var accepting = await PullRequestCombinations.BeforeAcceptingAsync(options, repo, real, candidate, ["a.txt"], seen);
                Assert.Equal((false, RevalidationState.Refused), (accepting.Proceed, accepting.State));
                break;
            case "publication":
                var publication = await PullRequestCombinations.BeforePublicationAsync(options, repo, real, combination, candidate, ["a.txt"], f.Binding(target: target), seen);
                Assert.Null(publication.Permit);
                Assert.False(publication.Check.Proceed);
                break;
            case "write":
                var written = await PullRequestCombinations.WriteOutAsync(options, repo, candidate, Path.Combine(f.Root, "out"));
                Assert.NotNull(written.Problem);
                Assert.False(Directory.Exists(Path.Combine(f.Root, "out")) && Directory.EnumerateFileSystemEntries(Path.Combine(f.Root, "out")).Any());
                break;
            case "sweep": Assert.All(await window.SweepAsync(repo, Run, () => Task.FromResult<IReadOnlyCollection<string>>([]), grace: TimeSpan.Zero), s => Assert.False(s.Removed)); break;
            case "remote":
                var remote = await PullRequestHeads.RemoteOfAsync(options, repo, f.Binding(target: target));
                Assert.Null(remote.Remote);
                break;
            case "prepare":
                var prepared = await PullRequestCombinations.PrepareAsync(window, repo, Run, "c9", real, candidate);
                Assert.Contains(prepared.State, new[] { CombinationState.Unknown, CombinationState.Refused });
                Assert.Null(prepared.Commit);
                break;
            case "carry":
                var carried = await PullRequestCombinations.CarryAsync(window, repo, Run, "p1", real, candidate, real);
                Assert.NotEqual(CarryStatus.Carried, carried.Status);
                Assert.Null(carried.Commit);
                break;
            case "merges":
                var merges = await PullRequestCombinations.MergesAsync(options, repo, target, candidate, default);
                Assert.NotNull(merges.Problem);
                Assert.Null(merges.Tree);
                break;
            case "resolve":
                var plan = PullRequestCombinations.Plan(combination, new ResolutionGrant(["a.txt"]), options);
                Assert.True(plan.TaskPermitted);
                var resolved = await PullRequestCombinations.ResolveAsync(window, repo, combination, proposal, new ResolutionGrant(["a.txt"]), id: "c9");
                Assert.Equal((CombinationState.Conflict, null), (resolved.State, resolved.Commit));
                break;
            case "approve":
                var approved = await PullRequestCombinations.ApproveMergeAsync(window, repo, combination, new MergeApproval(combination.Id, "a person said so"));
                Assert.Null(approved.Commit);
                break;
            default:
                var run = new EngineeringRun { RunId = Run, RepoIdentity = repo, BaseCommit = f.H1, Checks = [Profile()] };
                var (landing, evidence) = await PullRequestCombinations.LandingAsync(options, run, real, candidate, () => Task.FromResult<HeadsObservation?>(seen), new EngineeringStore(data.Path), "l9", DateTime.UtcNow);
                Assert.Equal(LandingOutcome.Unknown, landing.Outcome);
                Assert.Empty(evidence);
                Assert.Null(landing.Commit);
                break;
        }
        // And nothing was made in the checkout meanwhile.
        Assert.Equal(before, f.OwnRefs());
    }

    /// <summary>The names a short-name checkout would write onto another file, through what judges a result and not only through the list.</summary>
    [Theory]
    [InlineData("GITHUB~1/workflows/x.yml", "GITHUB~1/")]
    [InlineData("src/PACKAG~1.JSO", "src/PACKAG~1.JSO")]
    [InlineData("web/HUSKY~1/pre-commit", "web/")]
    [InlineData("docs/notes.txt.", "docs/")]
    [InlineData("docs/notes.txt ", "docs/")]
    [InlineData("src/a.cs:stream", "src/")]
    [InlineData("src/.git\u200Chub/workflows/x.yml", "src/")]
    public async Task A_result_that_changes_a_file_under_a_name_written_onto_another_is_refused_for_that_whatever_the_scope(string path, string scope)
    {
        await PinsAsync("p1");
        // Through an index of its own, with git told not to refuse the name: a commit made on another system holds such names.
        var index = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = Path.Combine(f.Root, "index-odd") };
        f.Git(f.Owner, index, "read-tree", f.H1);
        f.Git(f.Owner, index, "-c", "core.protectNTFS=false", "-c", "core.protectHFS=false", "update-index", "--add", "--cacheinfo", $"100644,{Blob("not the real one\n")},{path}");
        var commit = f.Git(f.Owner, "commit-tree", f.Git(f.Owner, index, "write-tree"), "-p", f.H1, "-m", "a name of another system's");

        var problem = await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(commit, [f.H1])], [scope]);

        Assert.NotNull(problem);
        Assert.Contains("another file", problem);
        Assert.Contains("Windows or macOS", problem);
        // And an ordinary file beside it, within the scope, is taken.
        var plain = f.CommitOn(f.Owner, f.H1, ("src/plain.txt", "an ordinary file\n"));
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(plain, [f.H1])], [scope, "src/plain.txt"]));
    }
}

/// <summary>
/// What the fifth independent reading found of the one list of files that are not an ordinary change, and of the
/// lists a person names for their project: asked of the lists alone, with no checkout.
/// </summary>
public sealed class EngineeringGitHubHeadSixthReviewListTests
{
    // ---- G8: the project's lists ----

    [Theory]
    [InlineData("\\win\\path")]
    [InlineData("tools\\sign.ps1")]
    [InlineData("/lead/x")]
    [InlineData("./dot/x")]
    [InlineData("a/../b")]
    [InlineData("a/./b")]
    [InlineData("a//b")]
    [InlineData("..")]
    [InlineData("/")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" tools/")]
    [InlineData("tools/ ")]
    [InlineData("tools/\tx")]
    public void An_entry_of_a_projects_list_that_can_match_no_path_git_writes_is_refused_when_the_list_is_made(string entry)
    {
        foreach (var list in new[] { 0, 1, 2 })
        {
            var (lists, problems) = ProjectProtected.Of(list == 0 ? [entry, "tools/"] : ["tools/"], list == 1 ? [entry] : [], list == 2 ? [entry] : []);
            Assert.Null(lists);
            var problem = Assert.Single(problems);
            Assert.Contains(list == 0 ? "never changed" : list == 1 ? "only where they are named" : "ordinary", problem);
        }
    }

    [Fact]
    public void A_projects_list_says_a_folder_by_its_slash_and_a_file_by_its_whole_path()
    {
        var (project, problems) = ProjectProtected.Of(["tools", "Installer/", "docs/site.config"], ["eng/", "version"], ["docs/readme."]);
        Assert.Empty(problems);
        Assert.NotNull(project);
        Assert.Equal(["tools", "Installer/", "docs/site.config"], project.Never);
        Assert.Equal(["eng/", "version"], project.NamedOnly);
        Assert.Equal(["docs/readme."], project.Plain);
        foreach (var (path, expected) in new (string, string?)[]
        {
            // Without a slash at its end an entry is one file, by its whole path, and never a folder or the beginning of a name.
            ("tools", "ci"), ("TOOLS", "ci"), ("tools/x.cs", null), ("tools2/x.cs", null), ("src/tools", null), ("toolsmith", null),
            ("installer/setup.iss", "ci"), ("installer", null), ("docs/site.config", "ci"), ("docs/site.config.md", null),
            ("eng/versions.txt", "build"), ("version", "build"), ("version/x", null), ("src/version", null),
        })
            Assert.True(expected == (PullRequestProtected.Ci(path, project) ? "ci" : PullRequestProtected.Build(path, project) ? "build" : null), $"{path} was to be {expected ?? "an ordinary file"}");
        // Only a file is said to be an ordinary file, never a folder.
        Assert.Contains("folder", Assert.Single(ProjectProtected.Of([], [], ["docs/"]).Problems));
        Assert.Empty(ProjectProtected.None.Never.Concat(ProjectProtected.None.NamedOnly).Concat(ProjectProtected.None.Plain));
    }

    // ---- G9: what the list did not have ----

    [Theory]
    // Changed only where the file itself is named.
    [InlineData("requirements.in", "build")]
    [InlineData("requirements-dev.in", "build")]
    [InlineData("requirements/dev.txt", "build")]
    [InlineData("api/requirements/base.txt", "build")]
    [InlineData("constraints.txt", "build")]
    [InlineData("constraints-3.12.txt", "build")]
    [InlineData("pytest.ini", "build")]
    [InlineData("pdm.lock", "build")]
    [InlineData("tasks.py", "build")]
    [InlineData("sitecustomize.py", "build")]
    [InlineData("src/pkg/evil.pth", "build")]
    [InlineData("docs/conf.py", "build")]
    [InlineData("site/docs/conf.py", "build")]
    [InlineData(".pnp.cjs", "build")]
    [InlineData("scripts/release.js", "build")]
    [InlineData("scripts/lib/util.mjs", "build")]
    [InlineData("tools/scripts/gen.cjs", "build")]
    [InlineData("eng/build/Pack.cs", "build")]
    [InlineData("ci/scripts/lib/report.py", "build")]
    [InlineData("web/scripts/deploy.sh", "build")]
    // A folder named "build" or "scripts" deeper in the repository is a folder of source like any other.
    [InlineData("web/scripts/gen.cjs", null)]
    [InlineData("src/Build/Compiler.cs", null)]
    [InlineData("src/app/scripts/main.ts", null)]
    [InlineData("packages/a/build/index.js", null)]
    [InlineData("tools/gen/build/emit.py", null)]
    [InlineData("docs/tools/scripts/x.py", null)]
    [InlineData("build/pack.ts", "build")]
    [InlineData("build/version.py", "build")]
    [InlineData("build/Sign.cs", "build")]
    [InlineData("vite.config.ts", "build")]
    [InlineData("web/vitest.config.mts", "build")]
    [InlineData("webpack.config.js", "build")]
    [InlineData("webpack.config.prod.js", "build")]
    [InlineData("rollup.config.mjs", "build")]
    [InlineData("jest.config.cjs", "build")]
    [InlineData("jest.config.json", "build")]
    [InlineData("babel.config.js", "build")]
    [InlineData(".babelrc", "build")]
    [InlineData(".babelrc.json", "build")]
    [InlineData("eslint.config.mjs", "build")]
    [InlineData(".eslintrc", "build")]
    [InlineData(".eslintrc.cjs", "build")]
    [InlineData("tsconfig.json", "build")]
    [InlineData("web/tsconfig.build.json", "build")]
    [InlineData("Jenkinsfile-release", "build")]
    [InlineData("docs/Jenkinsfile-notes.md", "build")]
    // Never, whatever is named.
    [InlineData(".yarn/releases/yarn-4.1.0.cjs", "ci")]
    [InlineData("web/.yarn/plugins/@yarnpkg/plugin-x.cjs", "ci")]
    [InlineData(".envrc", "ci")]
    [InlineData("api/.envrc", "ci")]
    [InlineData(".mise.toml", "ci")]
    [InlineData("mise.toml", "ci")]
    [InlineData(".mcp.json", "ci")]
    [InlineData(".cursor/rules/x.mdc", "ci")]
    [InlineData(".azure/pipelines/build.yml", "ci")]
    [InlineData("azure-pipelines/templates/steps.yml", "ci")]
    [InlineData("eng/pipelines/official.yml", "ci")]
    [InlineData("src/eng/pipelines/x.yml", null)]
    // A name that only looks like one of them is an ordinary file.
    [InlineData("release.js", null)]
    [InlineData("src/version.py", null)]
    [InlineData("src/Sign.cs", null)]
    [InlineData("src/scriptsx/a.js", null)]
    [InlineData("src/constraintsolver.txt", null)]
    [InlineData("docs/requirements/readme.md", null)]
    [InlineData("src/conf.py", null)]
    [InlineData("vite.config", null)]
    [InlineData("src/tsconfigurator.json", null)]
    [InlineData("src/vite.configuration.ts", null)]
    [InlineData(".yarn/cache/x.zip", null)]
    [InlineData("eng/common.txt", null)]
    [InlineData("src/azure/pipelines.md", null)]
    [InlineData("docs/pth.md", null)]
    public void What_a_python_or_a_javascript_build_and_more_pipelines_read_is_in_the_one_list(string path, string? expected)
    {
        Assert.Equal(expected, PullRequestProtected.Ci(path) ? "ci" : PullRequestProtected.Build(path) ? "build" : null);
        // And in capitals of another kind, as a checkout that doesn't tell them apart would write it.
        Assert.Equal(expected, PullRequestProtected.Ci(path.ToUpperInvariant()) ? "ci" : PullRequestProtected.Build(path.ToUpperInvariant()) ? "build" : null);
        Assert.Equal(expected, PrFeedbackProtected.ClassOf(path));
    }

    [Theory]
    [InlineData(".hu\u017Fky/pre-commit", "ci")]
    [InlineData(".\u212Aube/x", null)]
    [InlineData("Jen\u212Ainsfile", "ci")]
    [InlineData("Jenkin\u017Ffile.release", "ci")]
    [InlineData("web/pac\u212Aage.json", "build")]
    [InlineData("Ma\u212Aefile", "build")]
    [InlineData("\u017Fetup.py", "build")]
    [InlineData(".g\u0131thub/workflows/x.yml", "ci")]
    [InlineData(".G\u0130THUB/workflows/x.yml", "ci")]
    [InlineData("Docker\uFB01le", "build")]
    [InlineData("tsconfig.j\u017Fon", "build")]
    [InlineData("src/\u017Ftrasse.txt", null)]
    public void A_letter_that_a_checkout_folds_to_an_ordinary_one_names_the_same_file(string path, string? expected)
    {
        Assert.Equal(expected, PullRequestProtected.Ci(path) ? "ci" : PullRequestProtected.Build(path) ? "build" : null);
        var (project, _) = ProjectProtected.Of(["tools/"], ["eng/desk"]);
        Assert.True(PullRequestProtected.Ci("tool\u017F/x.sh", project));
        Assert.True(PullRequestProtected.Build("eng/de\u017F\u212A", project));
    }
}
