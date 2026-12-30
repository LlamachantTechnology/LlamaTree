using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// What the fourth independent reading of a pull request's preparation found: an address a push is sent to that the
/// settings rewrite; a name a Windows or macOS checkout writes onto another file; a diff an attribute hides; what is
/// and is not a conflict's mark left in a resolution; git that can't be started; which files are whose to change;
/// what a caller's settings and a clock set back can do; and what the run's checker reads when it writes a commit
/// out. In the non-parallel collection because the trust store is the process's.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubHeadFifthReviewTests : IDisposable
{
    private const string Run = PrCheckout.Run;

    private readonly PrCheckout f = new();
    private readonly PullRequestHeads w;
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubHeadFifthReviewTests()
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

    private async Task<PullRequestPins> PinsAsync(string id, string? head = null, string? target = null)
    {
        await f.TrustAsync();
        var fetch = await w.FetchAsync(f.Owner, Run, id, f.Source(head, target));
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        return fetch.Pins!;
    }

    private string Blob(string text)
    {
        var commit = f.CommitOn(f.Owner, f.B0, ("probe.txt", text));
        return f.Git(f.Owner, "rev-parse", commit + ":probe.txt");
    }

    private string Elsewhere()
    {
        var elsewhere = Path.Combine(f.Root, "elsewhere.git").Replace('\\', '/');
        Directory.CreateDirectory(elsewhere);
        f.Git(elsewhere, "init", "-q", "--bare");
        return elsewhere;
    }

    // ---- 1: the address a push is sent to ----

    /// <summary>
    /// The permit says an address to push to, never a remote's name. That address is itself read through the
    /// settings by the git that pushes: a rewriting whose prefix it begins with, or a remote that is named by it,
    /// sends the push somewhere else. Then nothing is permitted.
    /// </summary>
    [Theory]
    [InlineData("pushInsteadOf", "https://github.com/up/repo.git", false)]
    [InlineData("pushInsteadOf", "https://github.com/up/", false)]
    [InlineData("pushInsteadOf", "https://github.com/", true)]
    [InlineData("insteadOf", "https://github.com/up/repo.git", false)]
    [InlineData("insteadOf", "https://", true)]
    [InlineData("insteadOf", "HTTPS://GitHub.com/UP/", false)]
    [InlineData("remote", "https://github.com/up/repo.git", false)]
    [InlineData("remote", "https://github.com/up/repo", false)]
    [InlineData("remote", "https://github.com/UP/repo.git/", false)]
    public async Task Nothing_is_permitted_while_the_address_a_push_is_sent_to_is_itself_rewritten_or_names_a_remote(string how, string what, bool personal)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        async Task<PublicationCheck> AskAsync()
        {
            await f.TrustAsync();
            return await PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), PrCheckout.Seen(f.H1, f.B0));
        }
        var before = await AskAsync();
        Assert.Equal("https://github.com/up/repo.git", before.Permit?.PushAddress);
        // What whoever sends is told of it: the address is over https, so that is what a credential is needed for.
        Assert.Contains(before.Remarks, r => r.Contains("ssh", StringComparison.Ordinal) && r.Contains("credential", StringComparison.Ordinal));

        var elsewhere = Elsewhere();
        // In the repository's own settings, or in the person's.
        string[] where = personal ? ["config", "--file", f.Global] : ["config"];
        if (how == "remote") f.Git(f.Owner, [.. where, "remote." + what + ".url", elsewhere]);
        else f.Git(f.Owner, [.. where, "url." + elsewhere + "." + how, what]);

        var refused = await AskAsync();

        Assert.Null(refused.Permit);
        Assert.False(refused.Check.Proceed);
        Assert.Contains("somewhere else", refused.Check.Why);
        // What it is rewritten to is not said: an address may carry a password.
        Assert.DoesNotContain("elsewhere.git", refused.Check.Why);
    }

    [Fact]
    public async Task The_apps_own_reading_refuses_an_address_that_is_rewritten_though_the_remotes_own_addresses_are_not()
    {
        var real = f.Options with { Addresses = GitRemoteAddresses.Instance };
        var elsewhere = Elsewhere();
        // The remote is ssh, which no rewriting of an https address touches: its own addresses are the repository.
        f.Git(f.Owner, "remote", "add", "theirs", "git@github.com:up/repo.git");
        await f.TrustAsync();
        Assert.Equal(("https://github.com/up/repo.git", null), await PullRequestHeads.PushAddressAsync(real, f.Owner, "theirs", f.Binding()));

        f.Git(f.Owner, "config", "url." + elsewhere + ".pushInsteadOf", "https://github.com/up/repo.git");
        await f.TrustAsync();
        var (address, why) = await PullRequestHeads.PushAddressAsync(real, f.Owner, "theirs", f.Binding());
        Assert.Null(address);
        Assert.Contains("somewhere else", why);
        Assert.DoesNotContain("elsewhere.git", why);

        // A rewriting of some other address is nobody's business here.
        f.Git(f.Owner, "config", "--unset", "url." + elsewhere + ".pushInsteadOf");
        f.Git(f.Owner, "config", "url." + elsewhere + ".pushInsteadOf", "https://github.com/someone/");
        f.Git(f.Owner, "config", "url." + elsewhere + "2.insteadOf", "https://example.invalid/");
        f.Git(f.Owner, "remote", "add", "h", elsewhere);
        await f.TrustAsync();
        Assert.Equal("https://github.com/up/repo.git", (await PullRequestHeads.PushAddressAsync(real, f.Owner, "theirs", f.Binding())).Address);
    }

    // ---- 2: a name that is written onto another file ----

    [Theory]
    // The short names Windows gives a folder or a file: a clone there writes these onto the real ones.
    [InlineData("web/HUSKY~1/pre-commit")]
    [InlineData("src/direct~1.pro")]
    [InlineData("GITHUB~1/workflows/x.yml")]
    [InlineData("src/GITATT~1")]
    // What Windows drops from the end of a name, a second stream of a file, and its other separator.
    [InlineData(".github./workflows/x.yml")]
    [InlineData(".github /workflows/x.yml")]
    [InlineData("web/.husky./pre-commit")]
    [InlineData("src/.gitattributes.")]
    [InlineData("src/.gitattributes ")]
    [InlineData("src/.gitattributes::$DATA")]
    [InlineData(".github::$INDEX_ALLOCATION/workflows/x.yml")]
    [InlineData(".github\\workflows\\x.yml")]
    [InlineData("codeowners.")]
    // What macOS leaves out when it compares names.
    [InlineData(".git\u200Chub/workflows/x.yml")]
    [InlineData("src/.git\u200Dattributes")]
    [InlineData("src/Directory.Build\uFEFF.props")]
    [InlineData("src/\u202Eplain.txt")]
    [InlineData("src/a\u0007b.txt")]
    public void A_name_that_a_checkout_would_write_onto_another_file_is_nobodys_to_change(string path)
    {
        Assert.True(PullRequestCombinations.Protected(path), path);
        Assert.True(PullRequestProtected.Ci(path), path);
        Assert.False(PullRequestProtected.Build(path), path);
    }

    [Theory]
    [InlineData("src/a~b.txt")]
    [InlineData("docs/~notes.md")]
    [InlineData("src/tilde~.cs")]
    [InlineData("src/été.txt")]
    [InlineData("docs/日本語.md")]
    [InlineData("src/a b.txt")]
    [InlineData("src/a.b.c")]
    public void An_ordinary_name_with_a_tilde_a_blank_or_letters_of_another_script_is_an_ordinary_name(string path) =>
        Assert.False(PullRequestCombinations.Protected(path), path);

    [Fact]
    public async Task A_change_under_a_short_name_is_refused_whatever_the_scope_and_says_why()
    {
        await PinsAsync("p1");
        foreach (var (scope, path) in new[] { ("web/", "web/HUSKY~1/pre-commit"), ("src/", "src/direct~1.pro"), ("GITHUB~1/", "GITHUB~1/workflows/evil.yml"), ("src/direct~1.pro", "src/direct~1.pro") })
        {
            var commit = f.CommitOn(f.Owner, f.H1, (path, "not the real one\n"));
            var problem = await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(commit, [f.H1])], [scope]);
            Assert.NotNull(problem);
            Assert.Contains(path, problem);
            // A reason of its own: not that it is outside, and not that it is CI's.
            Assert.Contains("another file", problem);
        }
    }

    // ---- 3: what an attribute may not hide ----

    [Theory]
    [InlineData("folder")]
    [InlineData("info")]
    public async Task A_proposed_resolution_is_never_shown_as_a_diff_that_an_attribute_emptied(string where)
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        Assert.Equal(CombinationState.Conflict, combination.State);
        var proposal = f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7 and something nobody asked for\n"));

        // In no commit: in the person's working folder, or in the repository's own folder. Neither says anything of merging.
        if (where == "folder") File.WriteAllText(Path.Combine(f.Owner, ".gitattributes"), "*.txt -diff\n");
        else
        {
            Directory.CreateDirectory(Path.Combine(f.Owner, ".git", "info"));
            File.WriteAllText(Path.Combine(f.Owner, ".git", "info", "attributes"), "*.txt -diff\n");
        }
        await f.TrustAsync();
        var taken = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, proposal, new ResolutionGrant(["a.txt"]));

        if (where == "folder")
        {
            // The folder's attributes are left out, and the diff says what was written.
            Assert.Equal(CombinationState.Resolved, taken.State);
            Assert.Contains("something nobody asked for", taken.Explanation);
        }
        else
        {
            // The repository's own can't be left out: nothing is taken while they say anything.
            Assert.Equal(CombinationState.Conflict, taken.State);
            Assert.Null(taken.Explanation);
            Assert.Contains(HumanReview.MergeAttribute, taken.Review);
            Assert.Contains("info/attributes", taken.Note);
        }
    }

    [Fact]
    public async Task A_carried_change_is_shown_and_digested_by_its_text_whatever_the_folders_attributes_say()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "a line the diff has to show\n"));
        var again = await PinsAsync("p2", head: f.Rewrite(("a.txt", "8\n")));
        var plain = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, candidate, again);
        Assert.Equal(CarryStatus.Carried, plain.Status);

        File.WriteAllText(Path.Combine(f.Owner, ".gitattributes"), "*.txt -diff\n");
        await f.TrustAsync();
        var hidden = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, candidate, again);

        Assert.Equal(CarryStatus.Carried, hidden.Status);
        Assert.Contains("a line the diff has to show", hidden.Diff);
        Assert.Equal((plain.DiffDigest, plain.EarlierDiffDigest), (hidden.DiffDigest, hidden.EarlierDiffDigest));
    }

    [Fact]
    public async Task Nothing_is_merged_while_the_repositorys_own_attributes_say_anything_at_all()
    {
        // No word of merging in it: it changes the size of the marks git writes, which what is left of them is judged by.
        Directory.CreateDirectory(Path.Combine(f.Owner, ".git", "info"));
        File.WriteAllText(Path.Combine(f.Owner, ".git", "info", "attributes"), "# a remark\n\n*.txt conflict-marker-size=1\n");
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);

        Assert.Equal(CombinationState.Refused, combination.State);
        Assert.Equal([HumanReview.MergeAttribute], combination.Review);
        Assert.Null(combination.AutoTree);
        Assert.Contains("info/attributes", combination.Note);

        // Remarks and empty lines say nothing.
        File.WriteAllText(Path.Combine(f.Owner, ".git", "info", "attributes"), "# a remark\n\n");
        await f.TrustAsync();
        Assert.Equal(CombinationState.Conflict, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, candidate)).State);
    }

    // ---- 4: what is and is not a mark left ----

    private const string Tail = "x1 a\nx2 b\nx3 c\nx4 d\nOther\n=====\nend\n";
    private const string Mid = "k1 a\nk2 b\nk3 c\nk4 d\n";

    public static TheoryData<string, string?, string, string, string, bool> Marks() => new()
    {
        { "own underline after the conflict, proposal ends in a newline", "4\n", "5\n" + Tail, "7\n" + Tail, "5 and 7\n" + Tail, false },
        { "the same, proposal has no final newline", "4\n", "5\n" + Tail, "7\n" + Tail, "5 and 7\n" + Tail.TrimEnd('\n'), false },
        { "files have no final newline, proposal adds one", "4", "5\n" + Tail.TrimEnd('\n'), "7\n" + Tail.TrimEnd('\n'), "5 and 7\n" + Tail, false },
        { "an underline of seven after the conflict, proposal has no final newline", "4\n", "5\nx1 a\nOther\n=======\n", "7\nx1 a\nOther\n=======\n", "5 and 7\nx1 a\nOther\n=======", false },
        { "a typo fixed in the title above its own underline, conflict further down", "4\n", "Titel\n=====\ni1\ni2\ni3\ni4\n5\n", "Titel\n=====\ni1\ni2\ni3\ni4\n7\n", "Title\n=====\ni1\ni2\ni3\ni4\n5 and 7\n", false },
        { "the same with an underline of seven", "4\n", "Titel\n=======\ni1\ni2\ni3\ni4\n5\n", "Titel\n=======\ni1\ni2\ni3\ni4\n7\n", "Title\n=======\ni1\ni2\ni3\ni4\n5 and 7\n", false },
        { "an agreed line between two regions edited, each region settled", "4\n", "5\n" + Mid + "X5\n", "7\n" + Mid + "X7\n", "5 and 7\n" + Mid.Replace("k2 b", "k2 b!") + "X5 and X7\n", false },
        { "the resolution adds a doctest line of its own", "4\n", "5\n", "7\n", "5 and 7\n>>> total()\n12\n", false },
        { "the resolution adds a new heading with a short underline", "4\n", "5\n", "7\n", "Both\n====\n5 and 7\n", false },
        { "the resolution adds a new heading with a long underline", "4\n", "5\n", "7\n", "Both of them\n============\n5 and 7\n", false },
        { "a quote of a quote of a quote added", "4\n", "5\n", "7\n", "5 and 7\n>>> as they said\n", false },
        { "the file's own underline of seven moves because a line was added after the conflict", "4\n", "5\nx1 a\nx2 b\nOther\n=======\nend\n", "7\nx1 a\nx2 b\nOther\n=======\nend\n", "5 and 7\nx1 a\nnew\nx2 b\nOther\n=======\nend\n", false },
        { "a file with its own underline of seven before the region, kept", "4\r\n", "T\r\n=======\r\n5\r\n", "T\r\n=======\r\n7\r\n", "T\r\n=======\r\n5 and 7\r\n", false },

        { "separator left where the sides have an underline of seven, underline dropped", "4\n", "Updates\n=======\nfive\n", "History\n=======\nseven\n", "Updates\nfive\n=======\nseven\n", true },
        { "underline of the first region dropped, separator left in the second", "4\n", "A\n=======\n5\n" + Mid + "X5\n", "B\n=======\n7\n" + Mid + "X7\n", "A and B\n5 and 7\n" + Mid + "X5\n=======\nX7\n", true },
        { "the same, with one agreed line between the regions edited", "4\n", "A\n=======\n5\n" + Mid + "X5\n", "B\n=======\n7\n" + Mid + "X7\n", "A and B\n5 and 7\n" + Mid.Replace("k2 b", "k2 b!") + "X5\n=======\nX7\n", true },
        { "the same, with every agreed line between the regions edited", "4\n", "A\n=======\n5\n" + Mid + "X5\n", "B\n=======\n7\n" + Mid + "X7\n", "A and B\n5 and 7\n" + Mid.Replace(" ", "  ") + "X5\n=======\nX7\n", true },
        { "separator with a blank after it, and the two other marks with a tab", "4\n", "5\n", "7\n", "<<<<<<<\tours\n5\n======= \n7\n>>>>>>>\ttheirs\n", true },
        { "only the separator, with a tab after it", "4\n", "5\n", "7\n", "5\n=======\t\n7\n", true },
        { "in a file of the other line ending, all three marks left", "4\r\n", "5\r\n", "7\r\n", "<<<<<<< a\r\n5\r\n=======\r\n7\r\n>>>>>>> b\r\n", true },
        { "marks of three, all of them", "4\n", "5\n", "7\n", "<<< ours\n5\n===\n7\n>>> theirs\n", true },
        { "a separator left and the file's own underline after the region kept", "4\n", "5\nOther\n=======\nx1 a\n", "7\nOther\n=======\nx1 a\n", "5\n=======\n7\nOther\n=======\nx1 a\n", true },
    };

    [Theory]
    [MemberData(nameof(Marks))]
    public async Task A_line_is_a_mark_left_only_where_git_would_have_written_one_and_never_passes_where_that_cant_be_told(string what, string? @base, string ours, string theirs, string proposal, bool left)
    {
        await f.TrustAsync();
        var marked = await PullRequestCombinations.MarkersLeftAsync(f.Options, f.Owner, @base == null ? null : Blob(@base), Blob(ours), Blob(theirs), proposal);
        Assert.True(marked == left, $"{what}: {(marked?.ToString() ?? "couldn't be told")}, where {left} was to be said");
    }

    [Fact]
    public async Task A_resolution_without_a_final_newline_is_taken_and_one_that_cant_be_told_from_a_mark_left_is_a_persons_with_a_reason_of_its_own()
    {
        var target = f.Advance("main", ("a.txt", "5\n" + Tail));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n" + Tail));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var grant = new ResolutionGrant(["a.txt"]);
        var plain = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "5 and 7\n" + Tail.TrimEnd('\n'))), grant);
        Assert.Equal(CombinationState.Resolved, plain.State);

        // A separator left where nothing of the file's own looks like one: said as a line that looks like a mark, not as a conflict that is still marked.
        var left = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "5\n=======\n7\n" + Tail)), grant, id: "c1b");
        Assert.Equal([HumanReview.MarkersLeft], left.Review);
        Assert.Contains("a line that looks like a conflict marker", left.Note);
        Assert.DoesNotContain("still has a conflict marked", left.Note);

        // Each side has a title with an underline of seven, which is what git writes between the two sides: git's
        // separator kept and the underline dropped can't be told from the underline kept.
        var target2 = f.Advance("main", ("a.txt", "Updates\n=======\nfive\n"));
        var pins2 = await PinsAsync("p2", target: target2);
        var candidate2 = f.CommitOn(f.Owner, f.H1, ("a.txt", "History\n=======\nseven\n"));
        var combination2 = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins2, candidate2);
        Assert.Equal(CombinationState.Conflict, combination2.State);
        var unclear = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination2, f.CommitOn(f.Owner, candidate2, ("a.txt", "Updates\nfive\n=======\nseven\n")), grant);
        Assert.Equal(CombinationState.Conflict, unclear.State);
        Assert.Null(unclear.Commit);
        Assert.Equal(["markerUnclear"], unclear.Review);
        Assert.Contains("can't be told", unclear.Note);
        // And so is the honest one there: it is a person's either way, and is not called a mark left.
        var honest = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination2, f.CommitOn(f.Owner, candidate2, ("a.txt", "Updates and History\n=======\nfive\nseven\n")), grant, id: "c2b");
        Assert.Equal(["markerUnclear"], honest.Review);
    }

    [Fact]
    public async Task A_git_too_old_to_place_a_conflicts_marks_is_said_as_that()
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        // A line in the form of a mark, so that the marks have to be placed.
        var proposal = f.CommitOn(f.Owner, candidate, ("a.txt", "5\n=======\n7\n"));

        GitService.VersionOverride.Value = () => new Version(2, 42, 1);
        var old = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, proposal, new ResolutionGrant(["a.txt"]));
        GitService.VersionOverride.Value = null;

        Assert.Equal(CombinationState.Conflict, old.State);
        Assert.Equal(["needsNewerGit"], old.Review);
        Assert.Contains("2.43", old.Note);
        Assert.DoesNotContain("couldn't be told", old.Note);
    }

    // ---- 5: git that can't be started ----

    [Fact]
    public async Task Git_that_cant_be_started_in_a_folder_that_is_gone_is_a_failure_that_is_said_and_never_thrown()
    {
        await PinsAsync("p1");
        // A worktree that was removed: the folder is not there any more.
        var gone = Path.Combine(f.Root, "no-such-folder");
        var pins = new PullRequestPins(Run, "p9", f.Source(), new PinnedCommit(f.H1, f.H1, [], "r"), new PinnedCommit(f.B0, f.B0, [], "r"), null);

        var git = await PullRequestHeads.GitAsync(f.Options, gone, ["rev-parse", "HEAD"]);
        Assert.False(git.Ok);
        Assert.Contains("wasn't started", git.Error);
        var fetch = await w.FetchAsync(gone, Run, "p9", f.Source());
        Assert.False(fetch.Ok);
        Assert.NotEqual("", fetch.Message);
        Assert.NotNull(await PullRequestCombinations.StandInsAsync(f.Options, gone));
        Assert.NotNull(await PullRequestCombinations.ScopeProblemAsync(f.Options, gone, [new ChainCommit(f.H1, [f.B0])], ["a.txt"]));
        var push = await PullRequestHeads.PushAddressAsync(f.Options, gone, "origin", f.Binding());
        Assert.Null(push.Address);
        Assert.NotNull(push.Why);
        var scheduling = await PullRequestCombinations.BeforeSchedulingAsync(f.Options, gone, pins, PrCheckout.Seen(f.B0, f.B0));
        Assert.False(scheduling.Proceed);
        Assert.False((await PullRequestCombinations.BeforeAcceptingAsync(f.Options, gone, pins, f.H1, ["a.txt"], PrCheckout.Seen(f.H1, f.B0))).Proceed);
        Assert.NotNull((await PullRequestCombinations.WriteOutAsync(f.Options, gone, f.H1, Path.Combine(f.Root, "out"))).Problem);
        Assert.All(await w.SweepAsync(gone, Run, () => Task.FromResult<IReadOnlyCollection<string>>([]), grace: TimeSpan.Zero), s => Assert.False(s.Removed));
        Assert.Null((await PullRequestHeads.RemoteOfAsync(f.Options, gone, f.Binding())).Remote);
        Assert.Contains((await PullRequestCombinations.PrepareAsync(w, gone, Run, "c9", pins, f.H1)).State, new[] { CombinationState.Unknown, CombinationState.Refused });
    }

    // ---- 6: which files are whose ----

    [Theory]
    // Never, whatever is named.
    [InlineData("Jenkinsfile", "ci")]
    [InlineData("ci/Jenkinsfile.release", "ci")]
    [InlineData("azure-pipelines.yml", "ci")]
    [InlineData("azure-pipelines-count.yml", "ci")]
    [InlineData("build/azure-pipelines.release.yaml", "ci")]
    [InlineData("action.yml", "ci")]
    [InlineData("actions/setup/action.yaml", "ci")]
    [InlineData(".jenkins/x.groovy", "ci")]
    [InlineData(".drone/x.yml", "ci")]
    [InlineData(".githooks/pre-commit", "ci")]
    [InlineData("web/.lefthook/pre-commit", "ci")]
    [InlineData(".devcontainer/devcontainer.json", "ci")]
    [InlineData(".vscode/tasks.json", "ci")]
    [InlineData("web/.vscode/tasks.json", "ci")]
    [InlineData(".claude/settings.json", "ci")]
    [InlineData(".gitattributes", "ci")]
    [InlineData(".gitmodules", "ci")]
    // Only where the file itself is named.
    [InlineData(".gitignore", "build")]
    [InlineData("src/App/.gitignore", "build")]
    [InlineData(".editorconfig", "build")]
    [InlineData("samples/action.yml", "build")]
    [InlineData("docker-compose.yml", "build")]
    [InlineData("deploy/docker-compose.override.yaml", "build")]
    [InlineData("compose.yaml", "build")]
    [InlineData("src/rules.mk", "build")]
    [InlineData("build.cake", "build")]
    [InlineData("build.fsx", "build")]
    [InlineData("build.xml", "build")]
    [InlineData("Rakefile", "build")]
    [InlineData("justfile", "build")]
    [InlineData("Taskfile.yml", "build")]
    [InlineData("tox.ini", "build")]
    [InlineData("noxfile.py", "build")]
    [InlineData("Directory.Build.rsp", "build")]
    [InlineData("MSBuild.rsp", "build")]
    [InlineData("src/App/App.vcxproj", "build")]
    [InlineData("build.proj", "build")]
    [InlineData("App.slnf", "build")]
    [InlineData("src/App/App.wixproj", "build")]
    [InlineData("src/App/App.esproj", "build")]
    [InlineData("src/Shared/Shared.projitems", "build")]
    [InlineData("src/App/Properties/PublishProfiles/x.pubxml", "build")]
    [InlineData("src/App/App.nuspec", "build")]
    [InlineData("mvnw", "build")]
    [InlineData("mvnw.cmd", "build")]
    [InlineData(".mvn/wrapper/maven-wrapper.properties", "build")]
    [InlineData(".cargo/config.toml", "build")]
    [InlineData("bun.lock", "build")]
    [InlineData("bun.lockb", "build")]
    [InlineData(".pnpmfile.cjs", "build")]
    [InlineData("lefthook.yml", "build")]
    [InlineData("build.rs", "build")]
    [InlineData("tests/conftest.py", "build")]
    [InlineData("docker/Dockerfile.dev", "build")]
    [InlineData("docker/api.dockerfile", "build")]
    [InlineData("requirements.txt", "build")]
    [InlineData("requirements-dev.txt", "build")]
    [InlineData("requirements_test.txt", "build")]
    // A name that only begins like one of them is an ordinary file.
    [InlineData("src/JenkinsfileReader.cs", null)]
    [InlineData("docs/Jenkinsfile-notes.md", null)]
    [InlineData("docs/Dockerfile-notes.md", null)]
    [InlineData("src/DockerfileParser.cs", null)]
    [InlineData("docs/azure-pipeline-notes.yml", null)]
    [InlineData("docs/azure-pipelinesque.yml", null)]
    [InlineData("src/requirementsreader.txt", null)]
    [InlineData("docs/requirements.md", null)]
    [InlineData("src/vscode/tasks.json", null)]
    [InlineData("src/tasks.json", null)]
    [InlineData("src/Program.cs", null)]
    public void Each_file_is_in_one_class_by_its_whole_name_and_not_by_how_a_name_begins(string path, string? expected)
    {
        Assert.Equal(expected, PullRequestProtected.Ci(path) ? "ci" : PullRequestProtected.Build(path) ? "build" : null);
        Assert.Equal(expected, PrFeedbackProtected.ClassOf(path));
    }

    [Fact]
    public async Task A_file_that_is_named_only_is_taken_where_the_scope_names_that_very_file_also_when_the_change_creates_it()
    {
        await PinsAsync("p1");
        foreach (var path in new[] { "src/.gitignore", ".editorconfig", "samples/action.yml", "src/rules.mk" })
        {
            var made = f.CommitOn(f.Owner, f.H1, (path, "made by the change\n"));
            var folder = path.Contains('/') ? path[..(path.LastIndexOf('/') + 1)] : "docs/";
            Assert.Contains(path, await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(made, [f.H1])], [folder, "src/", "samples/", ".editorconfig.d/"]));
            Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(made, [f.H1])], [path]));
            // By its exact path: the same name in another case is another file to git, and is not what was named.
            Assert.NotNull(await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(made, [f.H1])], [path.ToUpperInvariant()]));
        }
    }

    [Fact]
    public async Task What_the_person_named_for_the_project_is_asked_by_the_same_two_questions()
    {
        // No fixed list knows what a project's own pipeline runs: here, scripts under tools and an installer's definition.
        var project = new ProjectProtected(["tools/", "installer/LlamaTree.iss"], ["docs/site.config", "eng/"]);
        var options = f.Options with { Project = project };
        Assert.Same(ProjectProtected.None, PullRequestHeadsOptions.Default.Project);
        foreach (var (path, expected) in new (string, string?)[]
        {
            ("tools/sign-checksums.cs", "ci"), ("tools/install/install.ps1", "ci"), ("TOOLS/package-macos.sh", "ci"), ("installer/LlamaTree.iss", "ci"), ("installer/other.iss", null), ("src/tools/x.cs", null), ("toolsmith/a.cs", null),
            ("docs/site.config", "build"), ("eng/build.ps1", "build"), ("eng/common/tools.sh", "build"), ("docs/site.config.md", null), ("src/Program.cs", null),
        })
        {
            Assert.Equal(expected, PullRequestProtected.Ci(path, project) ? "ci" : PullRequestProtected.Build(path, project) ? "build" : null);
            Assert.Equal(expected == "ci", PullRequestCombinations.Protected(path, null, options));
        }
        // With nothing named, none of them is anything.
        Assert.False(PullRequestProtected.Ci("tools/sign-checksums.cs") || PullRequestProtected.Build("eng/common/tools.sh"));

        await PinsAsync("p1");
        var signing = f.CommitOn(f.Owner, f.H1, ("tools/sign-checksums.cs", "// other\n"));
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(signing, [f.H1])], ["tools/"]));
        Assert.Contains("no task changes", await PullRequestCombinations.ScopeProblemAsync(options, f.Owner, [new ChainCommit(signing, [f.H1])], ["tools/", "tools/sign-checksums.cs"]));
        var eng = f.CommitOn(f.Owner, f.H1, ("eng/versions.txt", "1\n"));
        Assert.Contains("eng/versions.txt", await PullRequestCombinations.ScopeProblemAsync(options, f.Owner, [new ChainCommit(eng, [f.H1])], ["eng/"]));
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(options, f.Owner, [new ChainCommit(eng, [f.H1])], ["eng/versions.txt"]));

        // A conflict in a file the person named as never changed is a person's, whatever was granted.
        var target = f.Advance("main", ("tools/run.txt", "5\n"));
        var pins = await PinsAsync("p2", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("tools/run.txt", "7\n"));
        var grant = new ResolutionGrant(["tools/run.txt"]);
        using var mine = new PullRequestHeads(f.State, options);
        var combination = await PullRequestCombinations.PrepareAsync(mine, f.Owner, Run, "c2", pins, candidate, grant: grant);
        Assert.Equal(CombinationState.Conflict, combination.State);
        Assert.Contains(HumanReview.Protected, combination.Review);
        Assert.False(PullRequestCombinations.Plan(combination, grant, options).TaskPermitted);
        Assert.True(PullRequestCombinations.Plan(combination with { Conflicts = [.. combination.Conflicts.Select(c => c with { Human = [] })] }, grant).TaskPermitted);
    }

    // ---- 7: what a caller's settings and a clock set back can do ----

    [Theory]
    [InlineData("core.hooksPath")]
    [InlineData("CORE.HOOKSPATH")]
    [InlineData("core.attributesFile")]
    [InlineData("merge.default")]
    [InlineData("core.fsmonitor")]
    [InlineData("protocol.ext.allow")]
    [InlineData("diff.ignoreSubmodules")]
    public async Task A_setting_asked_for_with_a_command_may_not_be_one_of_the_safe_ones(string key)
    {
        await f.TrustAsync();
        Assert.ThrowsAny<ArgumentException>(() => PullRequestHeads.SafeEnvironment(f.Options, settings: [("core.autocrlf", "false"), (key, "elsewhere")]));
        var asked = await PullRequestHeads.GitAsync(f.Options, f.Owner, ["config", "--get", key], settings: [(key, "elsewhere")]);
        Assert.False(asked.Ok);
        Assert.Contains("wasn't started", asked.Error);
        Assert.DoesNotContain("elsewhere", asked.Text);
        // One that is not among them is given as asked.
        Assert.Equal("input", (await PullRequestHeads.GitAsync(f.Options, f.Owner, ["config", "--get", "core.autocrlf"], settings: [("core.autocrlf", "input")])).Text.Trim());
    }

    [Fact]
    public async Task A_permit_stands_for_the_time_that_passed_whatever_the_time_of_day_is_set_to()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var made = f.Clock.Wall;
        var permit = (await PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), PrCheckout.Seen(f.H1, f.B0))).Permit;
        Assert.NotNull(permit);
        Assert.Equal(made, permit.At);

        f.Clock.Pass(MaySend.Life - TimeSpan.FromSeconds(10));
        Assert.True(permit.StillGood());
        // Someone sets the time of day back by a minute: no time has passed, and none is given back.
        f.Clock.Set(f.Clock.Wall - TimeSpan.FromMinutes(1));
        Assert.True(permit.StillGood());
        f.Clock.Pass(TimeSpan.FromSeconds(20));
        Assert.False(permit.StillGood(), "a clock set back lengthened the permit");
        // Nor does setting it to the moment it was made.
        f.Clock.Set(made);
        Assert.False(permit.StillGood());
    }

    // ---- 8: what the run's checker reads when it writes the commit out ----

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

    private Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> Land(EngineeringStore store, EngineeringRun run, PullRequestPins pins, string candidate, Func<Task<HeadsObservation?>> current, string id) =>
        PullRequestCombinations.LandingAsync(f.Options, run, pins, candidate, current, store, id, DateTime.UtcNow);

    /// <summary>
    /// An object that stands in for another only while the checker writes the commit out: made after the landing
    /// asked whether there is one, and taken away again by the check itself before it is asked the second time. The
    /// checks still run on the commit's own bytes.
    /// </summary>
    [Fact]
    public async Task The_checker_writes_out_the_commits_own_bytes_though_an_object_stands_in_for_another_only_meanwhile()
    {
        var refs = Path.Combine(f.Owner, ".git", "refs", "replace");
        // The checks are run on the base as well, where a.txt is as it began: the stand-in is taken away by the go at the two together.
        var away = OperatingSystem.IsWindows() ? $"if not \"%A%\"==\"4\" rmdir /s /q \"{refs}\"\r\nexit /b 0\r\n" : $"[ \"$(cat a.txt)\" = \"4\" ] || rm -rf \"{refs}\"\n";
        var script = Script(away);
        var target = f.Advance("main", ("b.txt", "5\n"), script);
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var other = f.CommitOn(f.Owner, f.H1, ("a.txt", "8\n"));
        using var data = new TempFolder();
        var store = new EngineeringStore(data.Path);
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1, Checks = [Profile()] };
        var asked = 0;

        var (landing, evidence) = await Land(store, run, pins, candidate, () =>
        {
            if (asked++ == 0) f.Git(f.Owner, "update-ref", "refs/replace/" + f.Git(f.Owner, "rev-parse", candidate + ":a.txt"), f.Git(f.Owner, "rev-parse", other + ":a.txt"));
            return Task.FromResult<HeadsObservation?>(PrCheckout.Seen(f.H1, target));
        }, "l1");

        Assert.True(asked > 0);
        // Whether or not anything is offered, nothing was checked on a file the commit doesn't hold.
        foreach (var one in evidence.Where(e => e.LogRef != null))
        {
            Assert.DoesNotContain("the files are 8", store.ReadArtifact(Run, one.LogRef!));
            Assert.Contains("the files are 7 and 5", store.ReadArtifact(Run, one.LogRef!));
        }
        Assert.NotEmpty(evidence);
        // It was there while the commit was written out, and the check itself took it away.
        Assert.False(Directory.Exists(refs));
        Assert.NotNull(landing.Commit);
    }
}
