using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// What the person's repository and their own settings can't make a pull request's preparation believe or run: a
/// commit is read as it is whatever a replace ref or a graft says, and a repository with part of its history is
/// refused; no hook is found wherever one is put, the folder git is pointed at being an empty one of the app's own;
/// no merge driver runs, whatever the settings name for files with no attribute; what is permitted to be sent names
/// the repository it is for and stands a short while; and the smaller rules beside these. In the non-parallel
/// collection because the trust store and the settings git is started with are the process's.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubHeadSafetyTests : IDisposable
{
    private const string Run = PrCheckout.Run;

    private readonly PrCheckout f = new();
    private readonly PullRequestHeads w;
    private readonly List<PullRequestHeads> windows = [];
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubHeadSafetyTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        w = Window();
    }

    public void Dispose()
    {
        foreach (var window in windows) window.Dispose();
        f.Dispose();
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
    }

    private PullRequestHeads Window()
    {
        windows.Add(new PullRequestHeads(f.State));
        return windows[^1];
    }

    private async Task<PullRequestPins> PinsAsync(string id, string? head = null, string? target = null, string remote = "origin")
    {
        await f.TrustAsync();
        var fetch = await w.FetchAsync(f.Owner, Run, id, f.Source(head, target, remote: remote));
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        return fetch.Pins!;
    }

    private static Func<Task<IReadOnlyCollection<string>>> Named(params string[] names) => () => Task.FromResult<IReadOnlyCollection<string>>(names);

    /// <summary>The value git is given for a setting by the variables it is started with; null when it is given none.</summary>
    private static string? Setting(IReadOnlyDictionary<string, string?> environment, string key)
    {
        string? value = null;
        for (var i = 0; i < int.Parse(environment["GIT_CONFIG_COUNT"]!); i++)
            if (string.Equals(environment[$"GIT_CONFIG_KEY_{i}"], key, StringComparison.OrdinalIgnoreCase)) value = environment[$"GIT_CONFIG_VALUE_{i}"];
        return value;
    }

    private void Hook(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name);
        File.WriteAllText(file, $"#!/bin/sh\necho {name}-elsewhere >> \"{f.HookRan.Replace('\\', '/')}\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    // ---- a commit is what it is ----

    /// <summary>
    /// The person's repository says, by a replace ref or by a graft, that a merge with their own unpushed commit is
    /// a plain change to one file. It is read as the merge it is, and taken nowhere.
    /// </summary>
    [Theory]
    [InlineData("replace")]
    [InlineData("graft")]
    public async Task A_replace_ref_or_a_graft_does_not_make_a_commit_look_like_another(string how)
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var shown = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        // A replace ref can stand for the whole commit, so what it hides also changes what runs in CI; a graft only says other parents.
        var tree = how == "replace" ? f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"), (".github/workflows/build.yml", "on: push\njobs: {}\n")) : shown;
        var real = f.CommitOf(tree, "looks like a change to one file", f.H1, f.Local);
        if (how == "replace") f.Git(f.Owner, "update-ref", "refs/replace/" + real, shown);
        else
        {
            Directory.CreateDirectory(Path.Combine(f.Owner, ".git", "info"));
            File.WriteAllText(Path.Combine(f.Owner, ".git", "info", "grafts"), $"{real} {f.H1}\n");
        }
        await f.TrustAsync();
        var now = PrCheckout.Seen(f.H1, target);

        Assert.Equal([f.H1, f.Local], await PullRequestHeads.ParentsAsync(f.Owner, real));
        Assert.Equal(f.Git(f.Owner, "--no-replace-objects", "rev-parse", real + "^{tree}"), await PullRequestHeads.TreeAsync(f.Owner, real));
        var accepting = await PullRequestCombinations.BeforeAcceptingAsync(f.Owner, pins, real, ["a.txt"], now);
        Assert.False(accepting.Proceed, accepting.Why);
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, real);
        Assert.Equal(CombinationState.Refused, combination.State);
        Assert.NotNull(await PullRequestCombinations.PublishRefusalAsync(f.Owner, Run, "c1", real, f.H1));
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, combination, real, ["a.txt"], f.Binding(HeadKind.Branch, f.H1, target), now);
        Assert.Null(publish.Permit);
        Assert.False(publish.Check.Proceed);
    }

    [Fact]
    public async Task A_repository_with_only_part_of_its_history_is_refused_where_history_is_judged()
    {
        var candidate = f.CommitOn(f.Owner, f.B0, ("a.txt", "7\n"));
        // A shallow repository shows the commit at its edge with no parents: here the person's own commit.
        File.WriteAllText(Path.Combine(f.Owner, ".git", "shallow"), f.Local + "\n");
        await f.TrustAsync();

        Assert.Contains("shallow", await PullRequestHeads.ShallowAsync(f.Owner));
        var (problem, chain) = await PullRequestCombinations.HistoryAsync(f.Owner, Run, f.B0, candidate, null);
        Assert.Contains("shallow", problem);
        Assert.Empty(chain);
        var fetch = await w.FetchAsync(f.Owner, Run, "p1", f.Source());
        Assert.Equal(HeadsStatus.Refused, fetch.Status);
        Assert.Contains("shallow", fetch.Message);
        Assert.Empty(f.OwnRefs());

        File.Delete(Path.Combine(f.Owner, ".git", "shallow"));
        Assert.Null(await PullRequestHeads.ShallowAsync(f.Owner));
    }

    // ---- no hook, wherever it is put ----

    [Fact]
    public async Task The_hooks_folder_git_is_given_is_an_empty_one_of_the_apps_own_and_never_a_path_the_system_reads_its_own_way()
    {
        await f.TrustAsync();
        var environment = PullRequestHeads.SafeEnvironment();
        var hooks = Setting(environment, "core.hooksPath")!;
        // Not "/dev/null": on Windows git takes that for a folder at the top of the drive, where a hook can be put.
        Assert.NotEqual("/dev/null", hooks);
        Assert.NotEqual("/dev/null", Setting(environment, "core.attributesFile"));
        Assert.True(Path.IsPathFullyQualified(hooks), hooks);
        Assert.StartsWith(f.Nothing.Replace('\\', '/'), hooks);
        Assert.True(Directory.Exists(hooks));
        Assert.Empty(Directory.EnumerateFileSystemEntries(hooks));
        foreach (var file in new[] { Setting(environment, "core.attributesFile")!, environment["GIT_GRAFT_FILE"]! })
        {
            Assert.StartsWith(f.Nothing.Replace('\\', '/'), file.Replace('\\', '/'));
            Assert.Equal(0, new FileInfo(file).Length);
        }

        // Something puts a hook into that very folder, and writes into that very file: neither is used again.
        Hook(hooks, "reference-transaction");
        File.WriteAllText(environment["GIT_GRAFT_FILE"]!, $"{f.Local} {f.B0}\n");
        var made = await PullRequestHeads.GitAsync(f.Owner, ["update-ref", "--no-deref", CandidateBuilder.RefOf(Run, "pr-p9-head"), f.B0, PullRequestHeads.Zero]);
        Assert.True(made.Ok, made.Error);
        Assert.False(File.Exists(f.HookRan), "a hook ran");
        var after = PullRequestHeads.SafeEnvironment();
        Assert.NotEqual(hooks, Setting(after, "core.hooksPath"));
        Assert.NotEqual(environment["GIT_GRAFT_FILE"], after["GIT_GRAFT_FILE"]);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Setting(after, "core.hooksPath")!));
        Assert.Equal(0, new FileInfo(after["GIT_GRAFT_FILE"]!).Length);
    }

    [Fact]
    public async Task A_hook_in_a_folder_the_persons_own_settings_name_does_not_run_either()
    {
        var elsewhere = Path.Combine(f.Root, "hooks-of-the-persons-own");
        foreach (var hook in PrCheckout.Hooks) Hook(elsewhere, hook);
        f.Git(f.Owner, "config", "--file", f.Global, "core.hooksPath", elsewhere.Replace('\\', '/'));
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));

        Assert.Equal(CombinationState.Clean, (await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate)).State);
        using var copy = new TempFolder();
        Assert.Null((await PullRequestCombinations.WriteOutAsync(f.Owner, candidate, Path.Combine(copy.Path, "out"))).Problem);
        w.Saved(Run, "p1");
        w.Saved(Run, "c1");
        Assert.Contains(await w.SweepAsync(f.Owner, Run, Named(), grace: TimeSpan.Zero), s => s.Removed);
        Assert.False(File.Exists(f.HookRan), "a program of the person's ran: " + (File.Exists(f.HookRan) ? File.ReadAllText(f.HookRan).ReplaceLineEndings(" ") : ""));
    }

    // ---- no merge driver, whatever is named for files with no attribute ----

    [Fact]
    public async Task A_merge_driver_named_only_as_the_default_in_the_persons_own_settings_does_not_run()
    {
        f.Git(f.Owner, "config", "--file", f.Global, "merge.default", "theirs2");
        f.Git(f.Owner, "config", "--file", f.Global, "merge.theirs2.driver", f.Tells("merge-default"));
        // Both sides change the same file in different places: git has to merge its text.
        var target = f.Advance("main", ("notes.txt", "notes\nand more on main\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("notes.txt", "a first line\nnotes\n"));

        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);

        Assert.False(File.Exists(f.HookRan), "the person's merge driver ran");
        Assert.Equal(CombinationState.Clean, combination.State);
        // What is called clean is what git's own way with text makes of the two.
        Assert.Equal("a first line\nnotes\nand more on main\n", f.Git(f.Owner, "show", combination.Commit + ":notes.txt") + "\n");
        Assert.Equal("text", Setting(PullRequestHeads.SafeEnvironment(), "merge.default"));
    }

    [Fact]
    public void What_a_test_gives_git_cannot_take_a_safety_variable_away()
    {
        var mine = PullRequestHeads.Isolation;
        try
        {
            PullRequestHeads.Isolation = new Dictionary<string, string?>(mine!)
            {
                ["GIT_ATTR_NOSYSTEM"] = "0", ["GIT_NO_LAZY_FETCH"] = null, ["GIT_NO_REPLACE_OBJECTS"] = null, ["GIT_GRAFT_FILE"] = "somewhere", ["GIT_DIR"] = "elsewhere", ["GIT_CONFIG_COUNT"] = "1",
                ["GIT_CONFIG_KEY_0"] = "core.hooksPath", ["GIT_CONFIG_VALUE_0"] = "elsewhere",
            };
            var environment = PullRequestHeads.SafeEnvironment();
            Assert.Equal(("1", "1", "1"), (environment["GIT_ATTR_NOSYSTEM"], environment["GIT_NO_LAZY_FETCH"], environment["GIT_NO_REPLACE_OBJECTS"]));
            Assert.Null(environment["GIT_DIR"]);
            Assert.StartsWith(f.Nothing, environment["GIT_GRAFT_FILE"]);
            Assert.StartsWith(f.Nothing.Replace('\\', '/'), Setting(environment, "core.hooksPath"));
            // What the tests do give is still there.
            Assert.Equal(f.Global, environment["GIT_CONFIG_GLOBAL"]);
        }
        finally { PullRequestHeads.Isolation = mine; }
    }

    // ---- what may be sent says where to, and for how long ----

    [Fact]
    public async Task Nothing_is_permitted_to_be_sent_through_a_remote_that_is_not_the_pull_requests_repository()
    {
        // Another repository with the same commits, under a name of its own: fetched from as well as any.
        var elsewhere = Path.Combine(f.Root, "mirror.git");
        f.Git(f.Remote, "clone", "-q", "--bare", f.Remote, elsewhere);
        f.Git(elsewhere, "fetch", "-q", f.Remote, "+refs/pull/*:refs/pull/*");
        f.Git(f.Owner, "remote", "add", "mirror", elsewhere);
        var mirrored = await PinsAsync("p1", remote: "mirror");
        Assert.Equal("mirror", mirrored.Source.Remote);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var now = PrCheckout.Seen(f.H1, f.B0);

        var through = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", mirrored, candidate);
        var refused = await PullRequestCombinations.BeforePublicationAsync(f.Owner, mirrored, through, candidate, ["a.txt"], f.Binding(), now);
        Assert.Null(refused.Permit);
        Assert.False(refused.Check.Proceed);
        Assert.Contains("mirror", refused.Check.Why);
        Assert.Contains("up/repo", refused.Check.Why);

        // Through the remote that is that repository, it is permitted, and says for what, where and when.
        var pins = await PinsAsync("p2");
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, candidate);
        var at = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
        var permitted = await PullRequestCombinations.BeforePublicationAsync(f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), now, at: at);
        var permit = permitted.Permit;
        Assert.True(permitted.Check.Proceed, permitted.Check.Why);
        Assert.NotNull(permit);
        Assert.Equal(("origin", "github.com", "up", "repo", 7, Run, at), (permit.Remote, permit.Host, permit.Owner, permit.Repository, permit.Number, permit.RunId, permit.At));
        Assert.True(permit.StillGood(at));
        Assert.True(permit.StillGood(at + MaySend.Life));
        Assert.False(permit.StillGood(at + MaySend.Life + TimeSpan.FromSeconds(1)));
        Assert.False(permit.StillGood(at - TimeSpan.FromSeconds(1)));
        Assert.True(MaySend.Life <= TimeSpan.FromMinutes(5));
        Assert.False(File.Exists(f.HookRan));
    }

    // ---- a conflict's marks ----

    [Fact]
    public async Task A_separator_left_in_place_is_not_taken_for_the_line_a_side_already_has()
    {
        var target = f.Advance("main", ("a.txt", "Title\n=======\n5\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "Title\n=======\n7\n"));
        // Read with nothing granted: said so of the conflict as it was read.
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        Assert.Equal(CombinationState.Conflict, combination.State);
        Assert.Contains(HumanReview.NoGrant, combination.Review);
        var grant = new ResolutionGrant(["a.txt"]);

        // Each side has one such line; the proposal has two, the second where git's own separator stood.
        var left = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "Title\n=======\n5\n=======\n7\n")), grant);
        Assert.Equal(CombinationState.Conflict, left.State);
        Assert.Null(left.Commit);
        // Why this proposal was not taken, and not what was said when nothing was granted.
        Assert.Equal([HumanReview.MarkersLeft], left.Review);

        // As often as a side has it, it is the file's own.
        var settled = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "Title\n=======\n5 and 7\n")), grant);
        Assert.Equal(CombinationState.Resolved, settled.State);
        Assert.NotNull(settled.Commit);
    }

    // ---- clearing up ----

    [Fact]
    public async Task What_is_still_referenced_is_asked_while_the_preparation_is_held_and_not_before()
    {
        await PinsAsync("p1");
        w.Saved(Run, "p1");
        var (sweeper, other) = (Window(), Window());
        var held = new List<bool>();
        var kept = f.OwnRefs();

        // What a window saved a moment ago is in the answer, because the answer is read now.
        var swept = await sweeper.SweepAsync(f.Owner, Run, () =>
        {
            using var taken = other.Hold(Run, "p1");
            held.Add(taken == null);
            return Task.FromResult<IReadOnlyCollection<string>>([.. kept.Select(line => line.Split(' ')[0])]);
        }, grace: TimeSpan.Zero);

        Assert.Equal([true], held);
        Assert.Equal(2, swept.Count);
        Assert.All(swept, s => Assert.False(s.Removed));
        Assert.Equal(kept, f.OwnRefs());
        // An answer that can't be had is no leave to remove anything.
        Assert.All(await sweeper.SweepAsync(f.Owner, Run, () => throw new IOException("the run can't be read"), grace: TimeSpan.Zero), s => Assert.False(s.Removed));
        Assert.Equal(kept, f.OwnRefs());
    }

    [Fact]
    public async Task A_ref_that_is_only_in_the_packed_file_is_as_old_as_that_file()
    {
        await PinsAsync("p1");
        w.Saved(Run, "p1");
        f.Git(f.Owner, "pack-refs", "--all");
        Assert.False(File.Exists(Path.Combine(f.Owner, ".git", "refs", "llamatree", "engineering", Run, "pr-p1-head")));

        var young = await w.SweepAsync(f.Owner, Run, Named());
        Assert.Equal(2, young.Count);
        Assert.All(young, s => Assert.False(s.Removed));
        Assert.All(young, s => Assert.Contains("minutes ago", s.Why));
        var later = await w.SweepAsync(f.Owner, Run, Named(), now: DateTime.UtcNow + PullRequestHeads.SweepGrace + TimeSpan.FromMinutes(1));
        Assert.All(later, s => Assert.True(s.Removed, s.Why));
        Assert.Empty(f.OwnRefs());
    }

    [Fact]
    public void A_ref_of_the_apps_own_is_found_inside_a_longer_text_and_a_shortened_id_is_not()
    {
        var name = CandidateBuilder.RefOf(Run, "pr-p1-head");
        var found = PullRequestHeads.Referenced(null, [new { Note = $"It was kept at {name}. And the other ({PullRequestRefs.Disposable(Run, "c1")}), too." }, new { Short = f.H1[..12], Upper = f.H1.ToUpperInvariant() }]);
        Assert.Contains(name, found);
        Assert.Contains(PullRequestRefs.Disposable(Run, "c1"), found);
        // Said in the doc as what it does not find: nobody is to rely on these.
        Assert.DoesNotContain(f.H1, found);
        Assert.DoesNotContain(f.H1[..12], found);
    }

    // ---- a copy to look at ----

    [Fact]
    public void Taking_a_half_written_copy_away_does_not_stop_at_a_link_to_a_folder_or_follow_it()
    {
        using var temp = new TempFolder();
        var (folder, outside) = (Path.Combine(temp.Path, "copy"), Path.Combine(temp.Path, "outside"));
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "not the copy's\n");
        var link = Path.Combine(folder, "a-link");
        if (OperatingSystem.IsWindows()) FileSystemFixtures.Junction(link, outside);
        else Directory.CreateSymbolicLink(link, outside);
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.WriteAllText(Path.Combine(folder, "sub", "inner.txt"), "written\n");
        File.WriteAllText(Path.Combine(folder, "z.txt"), "written\n");

        PullRequestCombinations.Unwrite(folder, made: false);

        Assert.True(Directory.Exists(folder));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
        Assert.Equal("not the copy's\n", File.ReadAllText(Path.Combine(outside, "keep.txt")));
    }

    [Fact]
    public async Task A_copy_that_is_cancelled_part_way_leaves_nothing_behind()
    {
        await PinsAsync("p1");
        // Enough files that writing them takes a moment.
        var big = f.CommitOn(f.Owner, f.H1, [.. Enumerable.Range(0, 400).Select(i => ($"many/f{i}.txt", (string?)new string('x', 2000) + i + "\n"))]);
        using var temp = new TempFolder();
        var target = Path.Combine(temp.Path, "out");
        using var stop = new CancellationTokenSource();
        // Cancelled at the moment the folder is there: after it was made, before or while it is written into.
        var watching = Task.Run(async () =>
        {
            for (var i = 0; i < 20000 && !Directory.Exists(target); i++) await Task.Yield();
            stop.Cancel();
        });

        WrittenCopy? written = null;
        try { written = await PullRequestCombinations.WriteOutAsync(f.Owner, big, target, stop.Token); }
        catch (OperationCanceledException) { }
        await watching;

        Assert.True(written == null || written.Problem != null, "it was written whole before it could be cancelled");
        Assert.False(Directory.Exists(target), "what was written part way was left behind");
    }

    // ---- the smaller rules ----

    [Fact]
    public async Task Who_commits_a_combination_is_the_app_whatever_the_given_variables_say()
    {
        await PinsAsync("p1");
        var other = f.CommitOn(f.Owner, f.B0, ("b.txt", "5\n"));
        var combined = await CandidateBuilder.CombineAsync(f.Owner, [f.H1, other], message: "combined",
            environment: new Dictionary<string, string?>(PullRequestHeads.SafeEnvironment()) { ["GIT_AUTHOR_NAME"] = "Someone", ["GIT_COMMITTER_NAME"] = "Someone", ["GIT_COMMITTER_EMAIL"] = "someone@example.invalid" });
        Assert.Equal(CombineStatus.Clean, combined.Status);
        Assert.Equal($"{CandidateBuilder.Identity["GIT_AUTHOR_NAME"]} {CandidateBuilder.Identity["GIT_COMMITTER_NAME"]} {CandidateBuilder.Identity["GIT_COMMITTER_EMAIL"]}",
            f.Git(f.Owner, "show", "-s", "--format=%an %cn %ce", combined.Commit!));
    }

    [Fact]
    public async Task When_the_folder_of_locks_cant_be_had_that_is_what_is_said_and_not_that_another_window_is_at_it()
    {
        await f.TrustAsync();
        HeadsFetch busy;
        using (new FileStream(Path.Combine(f.State, "pr.turn.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            busy = await w.FetchAsync(f.Owner, Run, "p1", f.Source());
            Assert.NotNull(await w.KeepAsync(Run, "p2"));
            Assert.DoesNotContain("Another window", await w.KeepAsync(Run, "p2"));
        }
        Assert.Equal(HeadsStatus.Busy, busy.Status);
        Assert.DoesNotContain("Another window", busy.Message);
        Assert.Contains("try again", busy.Message);
        Assert.Empty(f.OwnRefs());
        // And once it can be had, it is.
        Assert.True((await w.FetchAsync(f.Owner, Run, "p1", f.Source())).Ok);
        // Another window at the very preparation is still said as that.
        Assert.Contains("Another window", (await Window().FetchAsync(f.Owner, Run, "p1", f.Source())).Message);
    }

    [Theory]
    [InlineData("azure-pipelines.yml", true)]
    [InlineData("azure-pipelines-count.yml", true)]
    [InlineData("build/azure-pipelines.release.yaml", true)]
    [InlineData(".azure-pipelines/ci.yml", true)]
    [InlineData("Jenkinsfile", true)]
    [InlineData("ci/Jenkinsfile", true)]
    [InlineData(".gitea/workflows/x.yml", true)]
    [InlineData(".forgejo/workflows/x.yml", true)]
    [InlineData("CODEOWNERS", true)]
    [InlineData("docs/CODEOWNERS", true)]
    [InlineData(".gitlab/CODEOWNERS", true)]
    [InlineData("sub/codeowners", true)]
    [InlineData(".github/dependabot.yml", true)]
    // Not one of them by its name alone.
    [InlineData("docs/azure-pipelines.md", false)]
    [InlineData("src/Jenkinsfile.cs", false)]
    // Files a build reads are left to the guards of the code that sorts feedback.
    [InlineData("Makefile", false)]
    [InlineData("Directory.Build.props", false)]
    [InlineData("nuget.config", false)]
    public void What_runs_in_CI_and_who_owns_what_is_protected_in_the_forms_this_repository_has_too(string path, bool expected) =>
        Assert.Equal(expected, PullRequestCombinations.Protected(path));

    [Fact]
    public async Task A_change_of_which_commit_of_another_repository_is_used_or_a_new_link_is_refused_inside_the_scope_too()
    {
        await PinsAsync("p1");
        var plain = f.CommitOn(f.Owner, f.H1, ("vendor/readme.txt", "plain\n"));
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Owner, [new ChainCommit(plain, [f.H1])], ["vendor/"]));

        var module = f.CommitOn(f.Owner, f.H1, ("vendor/lib", "160000," + f.B0));
        Assert.Contains("another repository", await PullRequestCombinations.ScopeProblemAsync(f.Owner, [new ChainCommit(module, [f.H1])], ["vendor/"]));
        // Moved to another commit, and taken away, as well as added.
        var moved = f.CommitOn(f.Owner, module, ("vendor/lib", "160000," + f.H1));
        Assert.Contains("vendor/lib", await PullRequestCombinations.ScopeProblemAsync(f.Owner, [new ChainCommit(moved, [module])], ["vendor/"]));
        var gone = f.CommitOn(f.Owner, module, ("vendor/lib", null));
        Assert.Contains("vendor/lib", await PullRequestCombinations.ScopeProblemAsync(f.Owner, [new ChainCommit(gone, [module])], ["vendor/"]));

        var link = f.CommitOn(f.Owner, f.H1, ("vendor/link", "mode:120000:../.github/workflows"));
        Assert.Contains("link", await PullRequestCombinations.ScopeProblemAsync(f.Owner, [new ChainCommit(link, [f.H1])], ["vendor/"]));
        // A link that was there may be taken away.
        var unlinked = f.CommitOn(f.Owner, link, ("vendor/link", null));
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Owner, [new ChainCommit(unlinked, [link])], ["vendor/"]));
    }

    // ---- a landing's checks ----

    /// <summary>
    /// A landing with checks to run: the two together are checked by the run's own checker. That checker writes the
    /// commit out its own way, which is the stated limit: what it starts is not what the preparation here starts.
    /// </summary>
    [Fact]
    public async Task A_landing_runs_the_runs_checks_on_the_two_together()
    {
        var script = OperatingSystem.IsWindows() ? ("check.cmd", "@echo off\r\necho Passed: 3 tests\r\n") : ("check.sh", "echo \"Passed: 3 tests\"\n");
        var step = OperatingSystem.IsWindows()
            ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\check.cmd"], TimeoutSeconds = 60, CountPattern = @"Passed: (\d+) tests" }
            : new CheckStep { Executable = "sh", Arguments = ["check.sh"], TimeoutSeconds = 60, CountPattern = @"Passed: (\d+) tests" };
        var profile = new CheckProfile { Id = "rule", Name = "Rule", Version = 1, Steps = [step] };
        var target = f.Advance("main", ("b.txt", "5\n"), script);
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        using var data = new TempFolder();
        var store = new EngineeringStore(data.Path);
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1, Checks = [profile] };

        var (landing, evidence) = await PullRequestCombinations.LandingAsync(run, pins, candidate, () => Task.FromResult<HeadsObservation?>(PrCheckout.Seen(f.H1, target)), new CheckRunner(store), "l1", DateTime.UtcNow);

        var checkedAs = Assert.Single(evidence);
        Assert.Equal($"{target} {candidate}", f.Git(f.Owner, "show", "-s", "--format=%P", landing.Commit!));
        Assert.Equal((landing.Commit, "rule"), (checkedAs.CandidateCommit, checkedAs.ProfileId));
        Assert.Contains("Passed: 3 tests", store.ReadArtifact(Run, checkedAs.LogRef!));
        // Nothing of a merge driver's or a filter's ran in the combining.
        var ran = File.Exists(f.HookRan) ? File.ReadAllLines(f.HookRan).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToArray() : [];
        Assert.DoesNotContain("merge-driver", ran);
        Assert.DoesNotContain("reference-transaction", ran);
        // The stated limit, pinned: the checker writes the commit out with git commands of its own, which find the
        // person's hook for an index that was written. The day the checker starts git as the preparation does, this
        // is an empty list.
        Assert.Equal(["post-index-change"], ran);
    }
}
