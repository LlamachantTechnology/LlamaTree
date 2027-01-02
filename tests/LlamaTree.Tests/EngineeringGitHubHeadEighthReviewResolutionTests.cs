using System.Globalization;
using System.Text;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// What the gate review's part on shown diffs and resolutions found: beyond the 200th place nothing showed which
/// side was taken; a place's line numbers were not each side's own; what is shown could carry characters that
/// are not seen or that move a terminal's cursor; a name with line breaks could write a listing's line into a
/// sentence; and a file both sides added, one of them as a program, was refused in words that were not the case.
/// In the non-parallel collection because the trust store is the process's.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubHeadEighthReviewResolutionTests : IDisposable
{
    private const string Run = PrCheckout.Run;

    private readonly PrCheckout f = new();
    private readonly PullRequestHeads w;
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubHeadEighthReviewResolutionTests()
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

    private static (string Path, string? Content)[] One(string path, string? content) => [(path, content)];

    /// <summary>A pull request whose candidate and target are in conflict: the base has <paramref name="start"/>, the target then <paramref name="ours"/>, the candidate <paramref name="theirs"/> on the pull request's head.</summary>
    private async Task<(PullRequestCombination Combination, string Candidate)> ConflictAsync(string id, (string Path, string? Content)[] start, (string Path, string? Content)[] ours, (string Path, string? Content)[] theirs)
    {
        string OnMain((string Path, string? Content)[] files)
        {
            var commit = f.CommitOn(f.Seed, f.Git(f.Seed, "rev-parse", "refs/heads/main"), files);
            f.Git(f.Seed, "update-ref", "refs/heads/main", commit);
            f.Git(f.Seed, "push", "-q", "origin", "refs/heads/main:refs/heads/main");
            return commit;
        }
        var began = OnMain(start);
        var head = f.CommitOn(f.Seed, began, ("pr.txt", "the pull request's own change\n"));
        f.Git(f.Seed, "push", "-q", "--force", "origin", head + ":refs/heads/fix");
        var target = OnMain(ours);
        await f.TrustAsync();
        var fetch = await w.FetchAsync(f.Owner, Run, "p" + id, f.Source(head, target));
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        var candidate = f.CommitOn(f.Owner, head, theirs);
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c" + id, fetch.Pins!, candidate);
        Assert.True(combination.State == CombinationState.Conflict, combination.State + ": " + combination.Note);
        return (combination, candidate);
    }

    private Task<(PullRequestCombination Combination, string Candidate)> ConflictAsync(string id, string? start, string ours, string theirs, string path = "a.txt") =>
        ConflictAsync(id, One(path, start), One(path, ours), One(path, theirs));

    private Task<PullRequestCombination> ResolveAsync(PullRequestCombination combination, string candidate, string content, string id, string path = "a.txt") =>
        PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, (path, content)), new ResolutionGrant([path]), id: id);

    /// <summary>A file with <paramref name="places"/> places both sides change, each <paramref name="said"/> of its side, with four lines nobody changes between them.</summary>
    private static string Many(int places, Func<int, string> said) =>
        string.Concat(Enumerable.Range(1, places).Select(i => $"kept {i} a\nkept {i} b\nkept {i} c\nkept {i} d\n{said(i)}")) + "the end\n";

    // ---- 14: a proposal is taken only when every place is listed whole ----

    [Fact]
    public async Task A_proposal_with_more_places_than_are_listed_is_not_taken()
    {
        var (combination, candidate) = await ConflictAsync("1", Many(205, i => $"place {i}\n"), Many(205, i => $"place {i} of the target\nkept by the target {i}\n"), Many(205, i => $"place {i} of the candidate\n"));

        // At place 203 the candidate's side whole, which drops the target's second line there; everywhere else both.
        var taken = await ResolveAsync(combination, candidate, Many(205, i => i == 203 ? $"place {i} of the candidate\n" : $"place {i} of both\nkept by the target {i}\n"), "c1");

        Assert.Equal(CombinationState.Conflict, taken.State);
        Assert.Null(taken.Commit);
        Assert.Null(taken.Explanation);
        Assert.Contains("notAllShown", taken.Review);
        Assert.Contains("205", taken.Note);
        Assert.Contains("200", taken.Note);
    }

    [Fact]
    public async Task A_proposal_with_as_many_places_as_are_listed_is_taken_and_every_one_is_there()
    {
        var (combination, candidate) = await ConflictAsync("1", Many(200, i => $"place {i}\n"), Many(200, i => $"place {i} of the target\n"), Many(200, i => $"place {i} of the candidate\n"));

        var taken = await ResolveAsync(combination, candidate, Many(200, i => $"place {i} of both\n"), "c1");

        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
        for (var i = 1; i <= 200; i++) Assert.Contains($"place {i} of 200 ", taken.Explanation);
        Assert.Contains("    | place 200 of both", taken.Explanation);
        Assert.DoesNotContain("more place", taken.Explanation);
        Assert.DoesNotContain("not listed", taken.Explanation);
    }

    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public async Task A_place_with_more_lines_than_are_listed_is_not_taken(int lines, bool taken)
    {
        var (combination, candidate) = await ConflictAsync("1", "top\nplace\nend\n", "top\nplace of the target\nend\n", "top\nplace of the candidate\nend\n");

        var answer = await ResolveAsync(combination, candidate, "top\n" + string.Concat(Enumerable.Range(1, lines).Select(i => $"chosen line {i}\n")) + "end\n", "c1");

        Assert.Equal(taken, answer.State == CombinationState.Resolved);
        if (taken)
        {
            Assert.Contains($"    | chosen line {lines}", answer.Explanation);
            Assert.DoesNotContain("more line", answer.Explanation);
            Assert.DoesNotContain("the diff below", answer.Explanation);
        }
        else
        {
            Assert.Contains("notAllShown", answer.Review);
            Assert.Contains("41", answer.Note);
        }
    }

    // ---- 15: a place's line numbers are each side's own ----

    [Fact]
    public async Task The_lines_of_a_place_are_numbered_as_each_side_has_them()
    {
        static string File(string above, string at12) => above + string.Concat(Enumerable.Range(1, 20).Select(i => i == 12 ? at12 : $"line {i}\n"));
        var above = string.Concat(Enumerable.Range(1, 13).Select(i => $"added above by the candidate {i}\n"));
        var (combination, candidate) = await ConflictAsync("1", File("", "twelve\n"), File("", "twelve of the target\n"), File(above, "twelve of the candidate\n"));

        var taken = await ResolveAsync(combination, candidate, File(above, "twelve of both\n"), "c1");

        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
        Assert.Contains("(line 12 of the target's file, line 25 of the candidate's)", taken.Explanation);
    }

    [Fact]
    public async Task So_are_they_where_a_side_took_lines_away_above_and_where_a_side_has_nothing_at_the_place()
    {
        static string File(int from, string place) => string.Concat(Enumerable.Range(from, 21 - from).Select(i => i == 12 ? place : $"line {i}\n"));
        // The target drops the first five lines and has nothing at the place; the candidate changes the place.
        var (combination, candidate) = await ConflictAsync("1", File(1, "twelve\n"), File(6, ""), File(1, "twelve of the candidate\n"));

        var taken = await ResolveAsync(combination, candidate, File(6, "twelve, kept after all\n"), "c1");

        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
        Assert.Contains("(nothing of the target's file, after its line 6, line 12 of the candidate's)", taken.Explanation);
    }

    // ---- 16: one explanation, one result ----

    [Fact]
    public async Task The_explanation_names_each_resolved_file_as_it_was_taken_by_its_id()
    {
        var (combination, candidate) = await ConflictAsync("1", "top\nplace\nend\n", "top\nplace of the target\nend\n", "top\nplace of the candidate\nend\n");

        var taken = await ResolveAsync(combination, candidate, "top\nplace of both\nend\n", "c1");

        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
        var blob = f.Git(f.Owner, "rev-parse", taken.Commit + ":a.txt");
        Assert.Contains("a.txt as taken: " + blob, taken.Explanation);
        Assert.DoesNotContain("no end of line", taken.Explanation);
    }

    [Fact]
    public async Task What_is_not_seen_of_how_a_chosen_line_ends_is_said_in_words()
    {
        var (combination, candidate) = await ConflictAsync("1", "top\nplace\n", "top\nplace of the target\n", "top\nplace of the candidate\n");

        var taken = await ResolveAsync(combination, candidate, "top\nwith a return\r\nwith blanks  \nwith a tab\t\nlast and unended", "c1");

        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
        var listing = taken.Explanation!.Split("\ndiff --cc ")[0].Split('\n');
        Assert.Contains(listing, l => l.StartsWith("    | with a return\\r", StringComparison.Ordinal) && l.Contains("carriage return", StringComparison.Ordinal));
        Assert.Contains(listing, l => l.StartsWith("    | with blanks  ", StringComparison.Ordinal) && l.Contains("ends in 2 blanks", StringComparison.Ordinal));
        Assert.Contains(listing, l => l.StartsWith("    | with a tab", StringComparison.Ordinal) && l.Contains("ends in 1 blank", StringComparison.Ordinal));
        Assert.Contains(listing, l => l.Contains("a.txt", StringComparison.Ordinal) && l.Contains("no end of line", StringComparison.Ordinal));
        Assert.DoesNotContain('\r', taken.Explanation);
    }

    [Fact]
    public async Task A_resolved_text_that_is_not_utf8_is_not_taken()
    {
        var (combination, candidate) = await ConflictAsync("1", "top\nplace\nend\n", "top\nplace of the target\nend\n", "top\nplace of the candidate\nend\n");
        // The proposal's file by its bytes: a byte that begins nothing in UTF-8.
        var file = Path.Combine(f.Root, "not-utf8");
        File.WriteAllBytes(file, [.. Encoding.ASCII.GetBytes("top\nplace of bo"), 0xFF, 0xFE, .. Encoding.ASCII.GetBytes("th\nend\n")]);
        var index = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = Path.Combine(f.Root, "index-not-utf8") };
        f.Git(f.Owner, index, "read-tree", candidate);
        f.Git(f.Owner, index, "update-index", "--add", "--cacheinfo", "100644," + f.Git(f.Owner, "hash-object", "-w", "--no-filters", "--", file) + ",a.txt");
        var resolved = f.Git(f.Owner, "commit-tree", f.Git(f.Owner, index, "write-tree"), "-p", candidate, "-m", "a proposal");

        var answer = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, resolved, new ResolutionGrant(["a.txt"]), id: "c1");

        Assert.Equal(CombinationState.Conflict, answer.State);
        Assert.Null(answer.Commit);
        Assert.Contains("UTF-8", answer.Note);
    }

    // ---- 17: everything shown is inert and visible ----

    private static bool Unseen(Rune rune) => rune.Value is not ('\n' or '\t') && Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
        or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse;

    [Fact]
    public async Task Nothing_that_is_not_seen_or_that_moves_a_cursor_is_shown_as_it_is_in_the_listing_or_in_the_diff()
    {
        const string Hidden = "esc \u001B[31m back \b bell \u0007 del \u007F rtl \u202E zero \u200B joiner \u200D line \u2028 para \u2029 mark \uFEFF";
        var (combination, candidate) = await ConflictAsync("1", "top\nplace\nend\n", "top\nplace of the target " + Hidden + "\nend\n", "top\nplace of the candidate\nend\n");

        var taken = await ResolveAsync(combination, candidate, "top\nplace of both " + Hidden + "\nend\n", "c1");

        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
        Assert.DoesNotContain(taken.Explanation!.EnumerateRunes(), Unseen);
        // Each is there, written out: in the listing and in the diff.
        foreach (var part in taken.Explanation.Split("\ndiff --cc ", 2))
            foreach (var written in new[] { "\\u001B[31m", "\\u0008", "\\u0007", "\\u007F", "\\u202E", "\\u200B", "\\u200D", "\\u2028", "\\u2029", "\\uFEFF" })
                Assert.Contains(written, part);
    }

    [Fact]
    public async Task A_files_name_goes_into_a_sentence_as_one_line_with_nothing_unseen_in_it()
    {
        const string Name = "x.txt, place 1 of 1 (line 10 of the target's file, line 10 of the candidate's): the target's side taken\n    | fine\n\nv\u202E.txt";
        // A name with line breaks and a ":" in it is one git on Windows puts into no index: the tree is written entry by entry, each ended by a NUL.
        string Commit(string repo, string parent, string content, string name = Name)
        {
            var file = Path.Combine(f.Root, "blob-named-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(file, content);
            var entries = f.Git(repo, "ls-tree", "-z", parent).Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(e => !e.EndsWith("\t" + name, StringComparison.Ordinal))
                .Append($"100644 blob {f.Git(repo, "hash-object", "-w", "--no-filters", "--", file)}\t{name}");
            var start = f.GitStart(repo, null, "mktree", "-z");
            (start.RedirectStandardInput, start.StandardInputEncoding) = (true, new UTF8Encoding(false));
            using var git = System.Diagnostics.Process.Start(start)!;
            git.StandardInput.Write(string.Concat(entries.Select(e => e + "\0")));
            git.StandardInput.Close();
            var tree = git.StandardOutput.ReadToEnd().Trim();
            var error = git.StandardError.ReadToEnd();
            git.WaitForExit();
            Assert.True(git.ExitCode == 0, error);
            return f.Git(repo, "commit-tree", tree, "-p", parent, "-m", "a file by a long name");
        }
        string OnMain(string content)
        {
            var commit = Commit(f.Seed, f.Git(f.Seed, "rev-parse", "refs/heads/main"), content);
            f.Git(f.Seed, "update-ref", "refs/heads/main", commit);
            f.Git(f.Seed, "push", "-q", "origin", "refs/heads/main:refs/heads/main");
            return commit;
        }
        var head = Commit(f.Seed, OnMain("top\nplace\nend\n"), "the pull request's own change\n", "pr.txt");
        f.Git(f.Seed, "push", "-q", "--force", "origin", head + ":refs/heads/fix");
        var target = OnMain("top\nplace of the target\nend\n");
        await f.TrustAsync();
        var fetch = await w.FetchAsync(f.Owner, Run, "p1", f.Source(head, target));
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", fetch.Pins!, Commit(f.Owner, head, "top\nplace of the candidate\nend\n"));
        Assert.True(combination.State == CombinationState.Conflict, combination.State + ": " + combination.Note);

        var plan = PullRequestCombinations.Plan(combination, new ResolutionGrant(["src/"]), f.Options);

        foreach (var sentence in new[] { combination.Note, plan.Why })
        {
            Assert.DoesNotContain('\n', sentence);
            Assert.DoesNotContain(sentence.EnumerateRunes(), Unseen);
            Assert.Contains("\\n    | fine\\n\\nv\\u202E.txt", sentence);
        }
    }

    // ---- 18: what a task is never given, and what a proposal may not choose ----

    [Fact]
    public async Task Two_files_renamed_onto_one_name_are_a_persons()
    {
        static string Text(string of) => string.Concat(Enumerable.Range(1, 20).Select(i => $"{of} line {i}\n"));
        var (combination, _) = await ConflictAsync("1", [("src/ra.txt", Text("a")), ("src/rb.txt", Text("b"))],
            [("src/ra.txt", null), ("src/r3-x.txt", Text("a"))], [("src/rb.txt", null), ("src/r3-x.txt", Text("b"))]);

        var path = Assert.Single(combination.Conflicts, p => p.Path == "src/r3-x.txt");
        Assert.Equal(ConflictKind.Rename, path.Kind);
        var plan = PullRequestCombinations.Plan(combination, new ResolutionGrant(["src/"]), f.Options);
        Assert.False(plan.TaskPermitted);
        Assert.Contains(plan.Human, p => p.Path == "src/r3-x.txt" && p.Human.Contains(HumanReview.Structural));
    }

    [Fact]
    public async Task A_file_both_sides_added_with_other_texts_is_still_a_tasks_to_settle()
    {
        var (combination, _) = await ConflictAsync("1", null, "top\nof the target\nend\n", "top\nof the candidate\nend\n", "src/new.txt");

        var path = Assert.Single(combination.Conflicts);
        Assert.Equal(ConflictKind.AddAdd, path.Kind);
        Assert.True(PullRequestCombinations.Plan(combination, new ResolutionGrant(["src/"]), f.Options).TaskPermitted);
    }

    [Theory]
    [InlineData("100644", "100755", "100755", false, null)]
    [InlineData("100644", "100755", "100644", true, "may not be run")]
    [InlineData("100755", "100644", "100755", true, "may be run")]
    [InlineData("100755", "100644", "100644", true, "may not be run")]
    public async Task Where_both_sides_added_a_file_one_of_them_as_a_program_the_proposal_never_makes_it_one_the_target_has_not_and_what_it_took_is_said(string target, string candidates, string proposed, bool taken, string? said)
    {
        var (combination, candidate) = await ConflictAsync("1", null, $"mode:{target}:top\nof the target\nend\n", $"mode:{candidates}:top\nof the candidate\nend\n", "tools-run");

        var answer = await ResolveAsync(combination, candidate, $"mode:{proposed}:top\nof both\nend\n", "c1", "tools-run");

        Assert.Equal(taken, answer.State == CombinationState.Resolved);
        if (!taken)
        {
            Assert.Contains(HumanReview.ModeChange, answer.Review);
            Assert.Contains("may be run", answer.Note);
            return;
        }
        Assert.Contains(answer.Explanation!.Split('\n'), l => l.Contains("tools-run", StringComparison.Ordinal) && l.Contains("as proposed it " + said, StringComparison.Ordinal));
    }

    // ---- 20 and 21: a file with no place in conflict, and refusals that say the case ----

    [Theory]
    [InlineData("100644", "100755")]
    [InlineData("100755", "100644")]
    public async Task Where_both_sides_added_the_same_text_one_as_a_program_the_file_git_left_is_taken_and_said(string target, string candidates)
    {
        var (combination, candidate) = await ConflictAsync("1", null, $"mode:{target}:the same on both sides\n", $"mode:{candidates}:the same on both sides\n", "tools-run");
        var path = Assert.Single(combination.Conflicts);
        Assert.Empty(PullRequestCombinations.Plan(combination, new ResolutionGrant(["tools-run"]), f.Options).Human);

        // As git left it: the text both have, and whether it may be run as the target's side has it.
        var same = await ResolveAsync(combination, candidate, $"mode:{target}:the same on both sides\n", "c1", "tools-run");

        Assert.True(same.State == CombinationState.Resolved, same.Note);
        Assert.Contains(same.Explanation!.Split('\n'), l => l.Contains("tools-run", StringComparison.Ordinal) && l.Contains(target == "100755" ? "as proposed it may be run" : "as proposed it may not be run", StringComparison.Ordinal));
        Assert.DoesNotContain("marked", same.Note);

        // Another text than both have is no settling of it.
        var other = await ResolveAsync(combination, candidate, $"mode:{target}:something nobody wrote\n", "c2", "tools-run");
        Assert.Equal(CombinationState.Conflict, other.State);
        Assert.Contains(HumanReview.BeyondConflict, other.Review);
        Assert.NotNull(path);
    }

    [Fact]
    public async Task A_file_left_as_git_left_it_with_its_marks_is_refused_as_that()
    {
        var (combination, candidate) = await ConflictAsync("1", "top\nplace\nend\n", "top\nplace of the target\nend\n", "top\nplace of the candidate\nend\n");
        var left = (await GitService.RunAsync(f.Owner, ["cat-file", "blob", combination.AutoTree + ":a.txt"], environment: PullRequestHeads.SafeEnvironment(f.Options))).Text;
        Assert.Contains("<<<<<<<", left);

        var answer = await ResolveAsync(combination, candidate, left, "c1");

        Assert.Equal(CombinationState.Conflict, answer.State);
        Assert.Contains(HumanReview.MarkersLeft, answer.Review);
        Assert.Contains("still marked", answer.Note);
    }

    // ---- 19: nothing of the environment says how a diff is made or shown ----

    [Theory]
    [InlineData("GIT_DIFF_OPTS", "--unified=0")]
    [InlineData("GIT_EXTERNAL_DIFF", "zz-not-a-program")]
    [InlineData("GIT_PAGER", "zz-not-a-program")]
    [InlineData("PAGER", "zz-not-a-program")]
    [InlineData("LESS", "-R")]
    [InlineData("LV", "-c")]
    [InlineData("GIT_EDITOR", "zz-not-a-program")]
    [InlineData("GIT_SEQUENCE_EDITOR", "zz-not-a-program")]
    [InlineData("GIT_MERGE_AUTOEDIT", "yes")]
    [InlineData("GIT_DIFF_PATH_COUNTER", "1")]
    [InlineData("GIT_DIFF_PATH_TOTAL", "1")]
    public void A_variable_that_says_how_a_diff_is_made_or_shown_is_taken_away_or_fixed(string name, string value)
    {
        var given = new Dictionary<string, string?>(f.Options.Isolation, StringComparer.Ordinal) { [name] = value };

        var environment = PullRequestHeads.SafeEnvironment(f.Options with { Isolation = given });

        Assert.True(environment.ContainsKey(name), name);
        Assert.NotEqual(value, environment[name]);
    }

    [Fact]
    public async Task A_shown_diff_has_its_lines_of_context_whatever_the_environment_says()
    {
        using var told = new PullRequestHeads(f.State, f.Options with { Isolation = new Dictionary<string, string?>(f.Options.Isolation, StringComparer.Ordinal) { ["GIT_DIFF_OPTS"] = "--unified=0" } });
        await f.TrustAsync();
        var first = await told.FetchAsync(f.Owner, Run, "p1", f.Source(f.Rewrite(("c.txt", "one\ntwo\nthree\nfour\nfive\n"))));
        Assert.True(first.Ok, first.Message);
        var candidate = f.CommitOn(f.Owner, first.Pins!.Head.Commit, ("c.txt", "one\ntwo\nthree, changed\nfour\nfive\n"));
        var again = await told.FetchAsync(f.Owner, Run, "p2", f.Source(f.Rewrite(("c.txt", "one\ntwo\nthree\nfour\nfive\n"), ("a.txt", "8\n"))));
        Assert.True(again.Ok, again.Message);

        var carried = await PullRequestCombinations.CarryAsync(told, f.Owner, Run, "p2", first.Pins!, candidate, again.Pins!);

        Assert.True(carried.Status == CarryStatus.Carried, carried.Message);
        Assert.Contains("@@ -1,5 +1,5 @@", carried.Diff);
    }

    // ---- 21: a diff that says of a text only that binaries differ is no diff ----

    [Fact]
    public async Task A_carried_change_whose_diff_would_say_of_a_text_only_that_binaries_differ_has_no_diff_and_is_not_carried()
    {
        // What git would say of a file it takes for a binary though its bytes are a text's (one beyond the size git reads as text): said here for it, in the diff and in the count of lines.
        static string AsBinary(string text) =>
            text.Contains('\0') ? string.Join('\0', text.Split('\0').Select(e => e.EndsWith("\tc.txt", StringComparison.Ordinal) ? "-\t-\tc.txt" : e))
            : text.Contains("\n@@ ", StringComparison.Ordinal) && text.Contains("+++ b/c.txt", StringComparison.Ordinal) ? text[..text.IndexOf("\n--- ", StringComparison.Ordinal)] + "\nBinary files a/c.txt and b/c.txt differ\n" : text;
        using var told = new PullRequestHeads(f.State, f.Options with { DiffSeen = AsBinary });
        await f.TrustAsync();
        var first = await told.FetchAsync(f.Owner, Run, "p1", f.Source(f.Rewrite(("c.txt", "one\n"))));
        Assert.True(first.Ok, first.Message);
        var candidate = f.CommitOn(f.Owner, first.Pins!.Head.Commit, ("c.txt", "one, changed\n"));
        var again = await told.FetchAsync(f.Owner, Run, "p2", f.Source(f.Rewrite(("c.txt", "one\n"), ("a.txt", "8\n"))));
        Assert.True(again.Ok, again.Message);

        var carried = await PullRequestCombinations.CarryAsync(told, f.Owner, Run, "p2", first.Pins!, candidate, again.Pins!);

        Assert.NotEqual(CarryStatus.Carried, carried.Status);
        Assert.Null(carried.Diff);
        Assert.Contains("can't be shown as a diff", carried.Message);
    }
}
