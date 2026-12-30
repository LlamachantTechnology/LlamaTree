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
        windows.Add(new PullRequestHeads(f.State, f.Options));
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

        Assert.Equal([f.H1, f.Local], await PullRequestHeads.ParentsAsync(f.Options, f.Owner, real));
        Assert.Equal(f.Git(f.Owner, "--no-replace-objects", "rev-parse", real + "^{tree}"), await PullRequestHeads.TreeAsync(f.Options, f.Owner, real));
        var accepting = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, real, ["a.txt"], now);
        Assert.False(accepting.Proceed, accepting.Why);
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, real);
        Assert.Equal(CombinationState.Refused, combination.State);
        Assert.NotNull(await PullRequestCombinations.PublishRefusalAsync(f.Options, f.Owner, Run, "c1", real, f.H1));
        var publish = await PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, pins, combination, real, ["a.txt"], f.Binding(HeadKind.Branch, f.H1, target), now);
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

        Assert.Contains("shallow", await PullRequestHeads.ShallowAsync(f.Options, f.Owner));
        var (problem, chain) = await PullRequestCombinations.HistoryAsync(f.Options, f.Owner, Run, f.B0, candidate, null);
        Assert.Contains("shallow", problem);
        Assert.Empty(chain);
        var fetch = await w.FetchAsync(f.Owner, Run, "p1", f.Source());
        Assert.Equal(HeadsStatus.Refused, fetch.Status);
        Assert.Contains("shallow", fetch.Message);
        Assert.Empty(f.OwnRefs());

        File.Delete(Path.Combine(f.Owner, ".git", "shallow"));
        Assert.Null(await PullRequestHeads.ShallowAsync(f.Options, f.Owner));
    }

    // ---- no hook, wherever it is put ----

    [Fact]
    public async Task The_hooks_folder_git_is_given_is_an_empty_one_of_the_apps_own_and_never_a_path_the_system_reads_its_own_way()
    {
        await f.TrustAsync();
        var environment = PullRequestHeads.SafeEnvironment(f.Options);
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
        var made = await PullRequestHeads.GitAsync(f.Options, f.Owner, ["update-ref", "--no-deref", CandidateBuilder.RefOf(Run, "pr-p9-head"), f.B0, PullRequestHeads.Zero]);
        Assert.True(made.Ok, made.Error);
        Assert.False(File.Exists(f.HookRan), "a hook ran");
        var after = PullRequestHeads.SafeEnvironment(f.Options);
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
        Assert.Null((await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, candidate, Path.Combine(copy.Path, "out"))).Problem);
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
        Assert.Equal("text", Setting(PullRequestHeads.SafeEnvironment(f.Options), "merge.default"));
    }

    [Fact]
    public void Neither_what_a_test_gives_git_nor_what_an_operation_asks_for_can_take_a_safety_variable_away()
    {
        var hostile = new Dictionary<string, string?>
        {
            ["GIT_ATTR_NOSYSTEM"] = "0", ["GIT_NO_LAZY_FETCH"] = null, ["GIT_NO_REPLACE_OBJECTS"] = null, ["GIT_GRAFT_FILE"] = "somewhere", ["GIT_DIR"] = "elsewhere", ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "core.hooksPath", ["GIT_CONFIG_VALUE_0"] = "elsewhere", ["GIT_TERMINAL_PROMPT"] = "1", ["GIT_REPLACE_REF_BASE"] = "refs/elsewhere/", ["GIT_SHALLOW_FILE"] = "somewhere",
            ["GIT_EXTERNAL_DIFF"] = "a-program", ["GIT_CONFIG_PARAMETERS"] = "'core.hooksPath=elsewhere'", ["GIT_OBJECT_DIRECTORY"] = "elsewhere", ["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = "elsewhere",
        };
        // Every variable git writes a trace by, said here and not read from the code: each named as a file to write to.
        string[] traces =
        [
            "GIT_TRACE", "GIT_TRACE2", "GIT_TRACE2_EVENT", "GIT_TRACE2_PERF", "GIT_TRACE_PACKET", "GIT_TRACE_PACKFILE", "GIT_TRACE_PACK_ACCESS", "GIT_TRACE_PERFORMANCE", "GIT_TRACE_SETUP",
            "GIT_TRACE_SHALLOW", "GIT_TRACE_CURL", "GIT_TRACE_REFS", "GIT_TRACE_FSMONITOR", "GIT_TRACE_BLOOM_FILTER",
        ];
        foreach (var name in traces) hostile[name] = Path.Combine(f.Root, "a-trace");
        var given = new Dictionary<string, string?>(f.Options.Isolation);
        foreach (var (name, value) in hostile) given[name] = value;
        foreach (var environment in new[] { PullRequestHeads.SafeEnvironment(f.Options with { Isolation = given }), PullRequestHeads.SafeEnvironment(f.Options, hostile) })
        {
            Assert.Equal(("1", "1", "1"), (environment["GIT_ATTR_NOSYSTEM"], environment["GIT_NO_LAZY_FETCH"], environment["GIT_NO_REPLACE_OBJECTS"]));
            Assert.Null(environment["GIT_DIR"]);
            Assert.Equal("0", environment["GIT_TERMINAL_PROMPT"]);
            Assert.All(traces, name => Assert.Equal("0", environment[name]));
            Assert.All(new[] { "GIT_REPLACE_REF_BASE", "GIT_SHALLOW_FILE", "GIT_EXTERNAL_DIFF", "GIT_CONFIG_PARAMETERS", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES" }, name => Assert.Null(environment[name]));
            // The one setting given through the variables is not among what git is given: the count starts again.
            Assert.DoesNotContain(Enumerable.Range(0, int.Parse(environment["GIT_CONFIG_COUNT"]!)), i => environment[$"GIT_CONFIG_VALUE_{i}"] == "elsewhere");
            Assert.StartsWith(f.Nothing, environment["GIT_GRAFT_FILE"]);
            Assert.StartsWith(f.Nothing.Replace('\\', '/'), Setting(environment, "core.hooksPath"));
            // What the tests do give is still there.
            Assert.Equal(f.Global, environment["GIT_CONFIG_GLOBAL"]);
        }
        // What an operation may ask for: who commits, and an index and a folder of its own to write a copy through.
        var own = PullRequestHeads.SafeEnvironment(f.Options, new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = "an-index", ["GIT_WORK_TREE"] = "a-folder", ["GIT_AUTHOR_NAME"] = "LlamaTree" });
        Assert.Equal(("an-index", "a-folder", "LlamaTree"), (own["GIT_INDEX_FILE"], own["GIT_WORK_TREE"], own["GIT_AUTHOR_NAME"]));
        Assert.Null(PullRequestHeads.SafeEnvironment(f.Options)["GIT_INDEX_FILE"]);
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
        var refused = await PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, mirrored, through, candidate, ["a.txt"], f.Binding(), now);
        Assert.Null(refused.Permit);
        Assert.False(refused.Check.Proceed);
        Assert.Contains("mirror", refused.Check.Why);
        Assert.Contains("up/repo", refused.Check.Why);

        // Through the remote that is that repository, it is permitted, and says for what, where and when.
        var pins = await PinsAsync("p2");
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins, candidate);
        var at = f.Clock.Wall;
        var permitted = await PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), now);
        var permit = permitted.Permit;
        Assert.True(permitted.Check.Proceed, permitted.Check.Why);
        Assert.NotNull(permit);
        Assert.Equal(("origin", "github.com", "up", "repo", 7, Run, at), (permit.Remote, permit.Host, permit.Owner, permit.Repository, permit.Number, permit.RunId, permit.At));
        Assert.Equal("https://github.com/up/repo.git", permit.PushAddress);
        // By the clock the preparation was given, which nobody who asks can set.
        Assert.True(permit.StillGood());
        f.Clock.Pass(MaySend.Life);
        Assert.True(permit.StillGood());
        f.Clock.Pass(TimeSpan.FromSeconds(1));
        Assert.False(permit.StillGood());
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
        try { written = await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, big, target, stop.Token); }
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
            environment: new Dictionary<string, string?>(PullRequestHeads.SafeEnvironment(f.Options)) { ["GIT_AUTHOR_NAME"] = "Someone", ["GIT_COMMITTER_NAME"] = "Someone", ["GIT_COMMITTER_EMAIL"] = "someone@example.invalid" });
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
    [InlineData("docs/codeowners", true)]
    [InlineData("sub/codeowners", false)]
    [InlineData(".github/dependabot.yml", true)]
    // Not one of them by its name alone.
    [InlineData("docs/azure-pipelines.md", false)]
    [InlineData("ci/Jenkinsfile.release", true)]
    [InlineData(".azure-pipelines.yml", true)]
    // By its whole name: a name that only begins like a pipeline's is an ordinary file.
    [InlineData("templates/azure-pipeline-steps.yml", false)]
    [InlineData("templates/azure-pipelines-steps.yml", true)]
    [InlineData("sub/.github/workflows/x.yml", true)]
    [InlineData("action.yml", true)]
    [InlineData("action.yaml", true)]
    [InlineData("actions/setup/action.yaml", false)]
    [InlineData(".husky/pre-commit", true)]
    [InlineData(".pre-commit-config.yaml", true)]
    [InlineData("sub/.teamcity/settings.kts", true)]
    [InlineData("sub/.buildkite/pipeline.yml", true)]
    [InlineData("docs/action.yml.md", false)]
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
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(plain, [f.H1])], ["vendor/"]));

        var module = f.CommitOn(f.Owner, f.H1, ("vendor/lib", "160000," + f.B0));
        Assert.Contains("another repository", await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(module, [f.H1])], ["vendor/"]));
        // Moved to another commit, and taken away, as well as added.
        var moved = f.CommitOn(f.Owner, module, ("vendor/lib", "160000," + f.H1));
        Assert.Contains("vendor/lib", await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(moved, [module])], ["vendor/"]));
        var gone = f.CommitOn(f.Owner, module, ("vendor/lib", null));
        Assert.Contains("vendor/lib", await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(gone, [module])], ["vendor/"]));

        var link = f.CommitOn(f.Owner, f.H1, ("vendor/link", "mode:120000:../.github/workflows"));
        Assert.Contains("link", await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(link, [f.H1])], ["vendor/"]));
        // A link that was there may be taken away.
        var unlinked = f.CommitOn(f.Owner, link, ("vendor/link", null));
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(unlinked, [link])], ["vendor/"]));
    }

    // ---- a landing's checks ----

    /// <summary>
    /// A landing with checks to run: the two together are checked by the run's own checker. That checker writes the
    /// commit out its own way, which is the stated limit: what it starts is not what the preparation here starts.
    /// </summary>
    [Fact]
    public async Task A_landing_runs_the_runs_checks_on_the_two_together()
    {
        var script = OperatingSystem.IsWindows()
            ? ("check.cmd", "@echo off\r\nset /p A=<a.txt\r\nset /p B=<b.txt\r\necho the files are %A% and %B%\r\necho Passed: 3 tests\r\n")
            : ("check.sh", "echo \"the files are $(cat a.txt) and $(cat b.txt)\"\necho \"Passed: 3 tests\"\n");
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

        var (landing, evidence) = await PullRequestCombinations.LandingAsync(f.Options, run, pins, candidate, () => Task.FromResult<HeadsObservation?>(PrCheckout.Seen(f.H1, target)), store, "l1", DateTime.UtcNow);

        var checkedAs = Assert.Single(evidence);
        Assert.Equal($"{target} {candidate}", f.Git(f.Owner, "show", "-s", "--format=%P", landing.Commit!));
        Assert.Equal((landing.Commit, "rule"), (checkedAs.CandidateCommit, checkedAs.ProfileId));
        Assert.Contains("Passed: 3 tests", store.ReadArtifact(Run, checkedAs.LogRef!));
        // On the commit's own bytes: the candidate's file and the base's, as the combination holds them.
        Assert.Contains("the files are 7 and 5", store.ReadArtifact(Run, checkedAs.LogRef!));
        Assert.Equal(f.Git(f.Owner, "rev-parse", landing.Commit + "^{tree}"), landing.Tree);
        // Nothing of a merge driver's or a filter's ran in the combining.
        var ran = File.Exists(f.HookRan) ? File.ReadAllLines(f.HookRan).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToArray() : [];
        Assert.DoesNotContain("merge-driver", ran);
        Assert.DoesNotContain("reference-transaction", ran);
        // Nor in the checker's writing of the commit out: it is started as the preparation's own git is, so the
        // person's hook for an index that was written is not found.
        Assert.Empty(ran);
    }
    // ---- what the third review found ----

    /// <summary>
    /// A replace ref can stand for a tree or a file's content as well as for a commit. What a candidate changes is
    /// read from its own tree, and a copy is written from its own bytes.
    /// </summary>
    [Fact]
    public async Task A_replace_ref_for_a_tree_or_for_a_files_content_changes_nothing_of_what_is_read_or_written()
    {
        var target = f.Advance("main", ("b.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var shown = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var real = f.CommitOn(f.Owner, f.H1, ("a.txt", "not what is shown\n"), (".github/workflows/build.yml", "on: push\njobs: {}\n"));
        f.Git(f.Owner, "update-ref", "refs/replace/" + f.Git(f.Owner, "--no-replace-objects", "rev-parse", real + "^{tree}"), f.Git(f.Owner, "rev-parse", shown + "^{tree}"));
        f.Git(f.Owner, "update-ref", "refs/replace/" + f.Git(f.Owner, "--no-replace-objects", "rev-parse", real + ":a.txt"), f.Git(f.Owner, "rev-parse", shown + ":a.txt"));
        await f.TrustAsync();

        var accepting = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, real, ["a.txt"], PrCheckout.Seen(f.H1, target));
        Assert.False(accepting.Proceed, accepting.Why);
        Assert.Contains(".github/workflows/build.yml", accepting.Why);
        using var copy = new TempFolder();
        Assert.Null((await PullRequestCombinations.WriteOutAsync(f.Options, f.Owner, real, Path.Combine(copy.Path, "out"))).Problem);
        Assert.Equal("not what is shown\n", File.ReadAllText(Path.Combine(copy.Path, "out", "a.txt")));
        Assert.True(File.Exists(Path.Combine(copy.Path, "out", ".github", "workflows", "build.yml")));
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("person")]
    [InlineData("repository")]
    [InlineData("submodule")]
    [InlineData("all")]
    public async Task A_change_of_a_submodules_commit_is_seen_whatever_the_settings_say_to_ignore_of_submodules(string where)
    {
        var target = f.Advance("main", ("a.txt", "5\n"));
        var pins = await PinsAsync("p1", target: target);
        var module = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"), ("vendor/lib", "160000," + f.B0));
        var bumped = f.CommitOn(f.Owner, module, ("vendor/lib", "160000," + f.H1));
        // Each way of saying it, alone and all at once: the person's folder says to ignore that submodule, their own
        // settings or the repository's say to ignore every one, the repository's say it of that one by name.
        var modules = "[submodule \"lib\"]\n\tpath = vendor/lib\n\turl = https://example.invalid/lib.git\n";
        if (where is "folder" or "all") File.WriteAllText(Path.Combine(f.Owner, ".gitmodules"), modules + "\tignore = all\n");
        if (where is "person" or "all") f.Git(f.Owner, "config", "--file", f.Global, "diff.ignoreSubmodules", "all");
        if (where is "repository" or "all") f.Git(f.Owner, "config", "diff.ignoreSubmodules", "all");
        if (where is "submodule" or "all")
        {
            if (where == "submodule") File.WriteAllText(Path.Combine(f.Owner, ".gitmodules"), modules);
            f.Git(f.Owner, "config", "submodule.lib.ignore", "all");
            f.Git(f.Owner, "config", "submodule.lib.url", "https://example.invalid/lib.git");
        }
        await f.TrustAsync();

        // The diff a person decides on shows it: a change carried over a rewrite that moves the submodule says so.
        var moving = f.CommitOn(f.Owner, f.CommitOn(f.Owner, f.H1, ("vendor/lib", "160000," + f.B0)), ("vendor/lib", "160000," + f.H1), ("b.txt", "6\n"));
        var again = await PinsAsync("p2", head: f.Rewrite(("a.txt", "6\n"), ("notes.txt", "rewritten\n")), target: target);
        var carried = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", pins, moving, again);
        Assert.Equal(CarryStatus.Carried, carried.Status);
        Assert.Contains("vendor/lib", carried.Diff);
        Assert.Contains("Subproject commit " + f.H1, carried.Diff);

        Assert.Contains("vendor/lib", await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(bumped, [module])], ["vendor/"]));

        // A proposed resolution that also moves the submodule changes more than the file in conflict.
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, module);
        Assert.Equal(CombinationState.Conflict, combination.State);
        var proposed = f.CommitOn(f.Owner, module, ("a.txt", "5 and 7\n"), ("vendor/lib", "160000," + f.H1));
        var taken = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, proposed, new ResolutionGrant(["a.txt"]));
        Assert.Equal(CombinationState.Conflict, taken.State);
        Assert.Contains(HumanReview.ScopeExpansion, taken.Review);
        Assert.Contains("vendor/lib", taken.Note);
    }

    [Fact]
    public async Task A_landing_is_not_checked_where_an_object_stands_in_for_another()
    {
        // With a check that would run, and would say so in a file: it never does.
        var checkRan = Path.Combine(f.Root, "check-ran");
        var script = OperatingSystem.IsWindows() ? ("check.cmd", $"@echo off\r\necho ran>> \"{checkRan}\"\r\necho Passed: 3 tests\r\n") : ("check.sh", $"echo ran >> \"{checkRan}\"\necho \"Passed: 3 tests\"\n");
        var step = OperatingSystem.IsWindows()
            ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\check.cmd"], TimeoutSeconds = 60, CountPattern = @"Passed: (\d+) tests" }
            : new CheckStep { Executable = "sh", Arguments = ["check.sh"], TimeoutSeconds = 60, CountPattern = @"Passed: (\d+) tests" };
        var target = f.Advance("main", ("b.txt", "5\n"), script);
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var other = f.CommitOn(f.Owner, f.H1, ("a.txt", "8\n"));
        using var data = new TempFolder();
        var run = new EngineeringRun { RunId = Run, RepoIdentity = f.Owner, BaseCommit = f.H1, Checks = [new CheckProfile { Id = "rule", Name = "Rule", Version = 1, Steps = [step] }] };
        Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> Land(string id, Func<Task<HeadsObservation?>>? current = null) =>
            PullRequestCombinations.LandingAsync(f.Options, run, pins, candidate, current ?? (() => Task.FromResult<HeadsObservation?>(PrCheckout.Seen(f.H1, target))), new EngineeringStore(data.Path), id, DateTime.UtcNow);

        // The content of a file the checks would read, stood in for: of nothing this landing is of, and still refused.
        f.Git(f.Owner, "update-ref", "refs/replace/" + f.Git(f.Owner, "rev-parse", candidate + ":a.txt"), f.Git(f.Owner, "rev-parse", other + ":a.txt"));
        await f.TrustAsync();
        Assert.Contains("refs/replace", await PullRequestCombinations.StandInsAsync(f.Options, f.Owner));
        var (replaced, evidence) = await Land("l1");
        Assert.Equal(LandingOutcome.Unknown, replaced.Outcome);
        Assert.Contains("stand in for others", replaced.Note);
        Assert.Null(replaced.Commit);
        Assert.Empty(evidence);
        Assert.Equal("", f.TryGit(f.Owner, null, "rev-parse", "--verify", "-q", CandidateBuilder.RefOf(Run, "landing-l1")).Output);
        Assert.False(File.Exists(checkRan), "the check ran though an object stood in for another");

        f.Git(f.Owner, "for-each-ref", "--format=delete %(refname)", "refs/replace/").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList().ForEach(line => f.Git(f.Owner, "update-ref", "-d", line.Split(' ')[1].Trim()));
        Directory.CreateDirectory(Path.Combine(f.Owner, ".git", "info"));
        File.WriteAllText(Path.Combine(f.Owner, ".git", "info", "grafts"), $"{candidate} {f.B0}\n");
        await f.TrustAsync();
        Assert.Contains("grafts", (await Land("l2")).Landing.Note);
        Assert.False(File.Exists(checkRan), "the check ran though a graft said other parents");
        File.WriteAllText(Path.Combine(f.Owner, ".git", "info", "grafts"), "\n");
        await f.TrustAsync();
        Assert.Null(await PullRequestCombinations.StandInsAsync(f.Options, f.Owner));

        // One that turns up while the landing is being prepared: nothing that was checked is offered.
        var (meanwhile, none) = await Land("l3", () =>
        {
            f.Git(f.Owner, "update-ref", "refs/replace/" + f.Git(f.Owner, "rev-parse", candidate + ":a.txt"), f.Git(f.Owner, "rev-parse", other + ":a.txt"));
            return Task.FromResult<HeadsObservation?>(PrCheckout.Seen(f.H1, target));
        });
        Assert.Equal(LandingOutcome.Unknown, meanwhile.Outcome);
        Assert.Contains("stand in for others", meanwhile.Note);
        Assert.Empty(none);
        Assert.Null(meanwhile.Commit);
        // With none any more, the same landing is checked, and the check does run.
        f.Git(f.Owner, "for-each-ref", "--format=delete %(refname)", "refs/replace/").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList().ForEach(line => f.Git(f.Owner, "update-ref", "-d", line.Split(' ')[1].Trim()));
        await f.TrustAsync();
        var (clean, checkedAs) = await Land("l4");
        Assert.NotNull(clean.Commit);
        Assert.Single(checkedAs);
        Assert.True(File.Exists(checkRan), "the check didn't run where nothing stood in for anything");
    }

    [Fact]
    public async Task Nothing_is_permitted_while_a_push_through_the_remote_would_go_anywhere_else()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var elsewhere = Path.Combine(f.Root, "elsewhere.git");
        Directory.CreateDirectory(elsewhere);
        f.Git(elsewhere, "init", "-q", "--bare");
        async Task<PublicationCheck> AskAsync()
        {
            await f.TrustAsync();
            return await PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), PrCheckout.Seen(f.H1, f.B0));
        }

        // As the fixture has it: the remote's push address is the remote itself, which stands for the repository.
        Assert.Equal("https://github.com/up/repo.git", (await AskAsync()).Permit?.PushAddress);
        // The same repository by another way of writing its address: it is sent to in the remote's own form, and the permit says which.
        f.Git(f.Owner, "config", "remote.origin.pushurl", "git@github.com:UP/Repo.git");
        var written = (await AskAsync()).Permit;
        Assert.Equal(("git@github.com:UP/Repo.git", "ssh"), (written?.PushAddress, written?.Form));

        foreach (var wrong in new[] { elsewhere, "https://github.com/someone/repo.git", "https://github.example/up/repo.git", "https://someone:hunter2@github.com/someone/repo.git", "https://someone:hunter2@github.example/up/repo.git", "ssh://someone:hunter2@elsewhere.example/up/repo.git" })
        {
            f.Git(f.Owner, "config", "remote.origin.pushurl", wrong);
            var refused = await AskAsync();
            Assert.Null(refused.Permit);
            Assert.False(refused.Check.Proceed);
            Assert.Contains("push", refused.Check.Why);
            // The address is not repeated: it may carry a password.
            Assert.DoesNotContain("someone", refused.Check.Why);
            Assert.DoesNotContain("hunter2", refused.Check.Why);
            Assert.DoesNotContain("hunter2", string.Join(" ", refused.Remarks));
        }
        // One push address that is the repository and one that is not: a push goes to both.
        f.Git(f.Owner, "config", "remote.origin.pushurl", "https://github.com/up/repo.git");
        f.Git(f.Owner, "config", "--add", "remote.origin.pushurl", elsewhere);
        Assert.Null((await AskAsync()).Permit);
        f.Git(f.Owner, "config", "--unset-all", "remote.origin.pushurl");
        Assert.NotNull((await AskAsync()).Permit);
        // Pushes rewritten to another place by the settings.
        f.Git(f.Owner, "config", "url." + elsewhere.Replace('\\', '/') + ".pushInsteadOf", f.Remote);
        Assert.Null((await AskAsync()).Permit);
    }

    [Theory]
    [InlineData("https://github.com/up/repo.git", true)]
    [InlineData("https://github.com/up/repo", true)]
    [InlineData("git@github.com:UP/Repo.git", true)]
    [InlineData("ssh://git@github.com/up/repo.git", true)]
    [InlineData("https://github.com/up/other.git", false)]
    [InlineData("https://github.com/someone/repo.git", false)]
    [InlineData("https://github.com.example.invalid/up/repo.git", false)]
    [InlineData("https://example.invalid/up/repo.git", false)]
    [InlineData("C:/somewhere/up/repo.git", false)]
    [InlineData("../repo.git", false)]
    [InlineData("ext::sh -c echo", false)]
    public void An_address_is_the_pull_requests_repository_only_by_its_host_owner_and_name(string address, bool expected) =>
        Assert.Equal(expected, PullRequestHeads.Is(address, f.Binding()));

    [Fact]
    public async Task The_apps_own_reading_of_a_remotes_addresses_says_where_a_push_would_go()
    {
        // Addresses only, read as the app reads them (this fixture's folder stands for nothing here): nothing is fetched or sent.
        var real = f.Options with { Addresses = GitRemoteAddresses.Instance };
        f.Git(f.Owner, "remote", "add", "theirs", "https://github.com/up/repo.git");
        await f.TrustAsync();
        Assert.Equal(("https://github.com/up/repo.git", null), await PullRequestHeads.PushAddressAsync(real, f.Owner, "theirs", f.Binding()));
        Assert.Equal(new RemoteAddresses(["https://github.com/up/repo.git"], ["https://github.com/up/repo.git"]), await GitRemoteAddresses.Instance.OfAsync(real, f.Owner, "theirs", default), new AddressesTheSame());
        f.Git(f.Owner, "config", "remote.theirs.pushurl", "https://github.com/someone/fork.git");
        await f.TrustAsync();
        Assert.Equal(["https://github.com/someone/fork.git"], (await GitRemoteAddresses.Instance.OfAsync(real, f.Owner, "theirs", default))!.Push);
        var refused = await PullRequestHeads.PushAddressAsync(real, f.Owner, "theirs", f.Binding());
        Assert.Null(refused.Address);
        Assert.Contains("push", refused.Why);
        // An address with a password in it, as the push address and as the only address: said nowhere.
        f.Git(f.Owner, "config", "remote.theirs.pushurl", "https://someone:hunter2@github.com/someone/fork.git");
        await f.TrustAsync();
        Assert.DoesNotContain("hunter2", (await PullRequestHeads.PushAddressAsync(real, f.Owner, "theirs", f.Binding())).Why);
        f.Git(f.Owner, "config", "--unset", "remote.theirs.pushurl");
        f.Git(f.Owner, "config", "remote.theirs.url", "https://someone:hunter2@github.com/someone/fork.git");
        await f.TrustAsync();
        Assert.DoesNotContain("hunter2", (await PullRequestHeads.PushAddressAsync(real, f.Owner, "theirs", f.Binding())).Why);
        Assert.DoesNotContain("hunter2", (await PullRequestHeads.RemotesOfAsync(real, f.Owner, f.Binding())).Why ?? "");
        // The fixture's own remote is a folder, which is no repository on a host, and one it has no remote for.
        Assert.Null((await PullRequestHeads.PushAddressAsync(real, f.Owner, "origin", f.Binding())).Address);
        Assert.Null((await PullRequestHeads.PushAddressAsync(real, f.Owner, "nobody", f.Binding())).Address);
    }

    private sealed class AddressesTheSame : IEqualityComparer<RemoteAddresses?>
    {
        public bool Equals(RemoteAddresses? one, RemoteAddresses? other) => one != null && other != null && one.Fetch.SequenceEqual(other.Fetch) && one.Push.SequenceEqual(other.Push);
        public int GetHashCode(RemoteAddresses? of) => 0;
    }

    [Fact]
    public async Task A_title_underline_dropped_and_a_separator_left_is_not_the_files_own_line_where_a_side_has_two()
    {
        var target = f.Advance("main", ("a.txt", "Title\n=======\n5\nOther\n=======\n"));
        var pins = await PinsAsync("p1", target: target);
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "Title\n=======\n7\n"));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        Assert.Equal(CombinationState.Conflict, combination.State);
        var grant = new ResolutionGrant(["a.txt"]);

        // As many such lines as the target has, but the first is gone and the last is where git's separator stood.
        var sloppy = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "Title\n5\nOther\n=======\n7\n=======\n")), grant);
        Assert.Equal(CombinationState.Conflict, sloppy.State);
        // As many as the file's own text has there, so which of them is the file's own can't be told: a person's, and never passed.
        Assert.Equal([HumanReview.MarkerUnclear], sloppy.Review);
        // One more than the region has, with everything around it as it was.
        var extra = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "Title\n=======\n5\n=======\nOther\n=======\n7\n")), grant);
        Assert.Equal([HumanReview.MarkersLeft], extra.Review);
        // A marker of another size that no side has.
        var other = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "Title\n=======\n5\nOther\n=======\n>>>>>>>>> theirs\n7\n")), grant);
        Assert.Equal([HumanReview.MarkersLeft], other.Review);

        // Both sides' lines, each underline where its side has it. One of the underlines is inside what was in
        // conflict, where it can't be told from git's separator: that is a person's to look at, and is not called a mark left.
        var settled = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, ("a.txt", "Title\n=======\n5 and 7\nOther\n=======\n")), grant);
        Assert.Equal(CombinationState.Conflict, settled.State);
        Assert.Equal([HumanReview.MarkerUnclear], settled.Review);
        // With an underline of another length there, it is the file's own line and the resolution is taken.
        var target2 = f.Advance("main", ("a.txt", "Title\n=======\n5\nOther\n=====\n"));
        var pins2 = await PinsAsync("p2", target: target2);
        var combination2 = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c2", pins2, candidate);
        var plain = await PullRequestCombinations.ResolveAsync(w, f.Owner, combination2, f.CommitOn(f.Owner, candidate, ("a.txt", "Title\n=======\n5 and 7\nOther\n=====\n")), grant);
        Assert.Equal(CombinationState.Resolved, plain.State);
    }

    [Fact]
    public async Task Git_writes_no_trace_where_the_persons_settings_name_a_file_for_one()
    {
        var (events, normal) = (Path.Combine(f.Root, "trace-events.json"), Path.Combine(f.Root, "trace-normal.txt"));
        // In a configuration only the commands under test are given: what else in the process starts git doesn't read it.
        var theirs = Path.Combine(f.Root, "git-global-with-traces");
        File.WriteAllText(theirs, "");
        f.Git(f.Owner, "config", "--file", theirs, "trace2.eventTarget", events.Replace('\\', '/'));
        f.Git(f.Owner, "config", "--file", theirs, "trace2.normalTarget", normal.Replace('\\', '/'));
        var given = f.Options with { Isolation = new Dictionary<string, string?> { ["GIT_CONFIG_GLOBAL"] = theirs, ["GIT_CONFIG_NOSYSTEM"] = "1" } };
        Assert.Equal(events.Replace('\\', '/'), (await PullRequestHeads.GitAsync(given, f.Owner, ["config", "--global", "--get", "trace2.eventTarget"])).Text.Trim());

        Assert.True((await PullRequestHeads.GitAsync(given, f.Owner, ["rev-parse", "HEAD"])).Ok);
        Assert.True((await PullRequestHeads.GitAsync(given, f.Owner, ["for-each-ref", "refs/heads/"], network: true)).Ok);

        Assert.False(File.Exists(events), "git wrote a trace where the person's settings said");
        Assert.False(File.Exists(normal), "git wrote a trace where the person's settings said");
        var environment = PullRequestHeads.SafeEnvironment(f.Options);
        Assert.All(new[] { "GIT_TRACE2", "GIT_TRACE2_EVENT", "GIT_TRACE2_PERF", "GIT_TRACE", "GIT_TRACE_PACKET", "GIT_TRACE_SETUP", "GIT_TRACE_CURL" }, name => Assert.Equal("0", environment[name]));
    }

    [Fact]
    public async Task Git_is_not_started_and_nothing_is_thrown_when_what_it_is_started_with_cant_be_made()
    {
        foreach (var root in new[] { "no\0path", Path.Combine(f.Global, "under-a-file") })
        {
            var result = await PullRequestHeads.GitAsync(f.Options with { SafeRoot = root }, f.Owner, ["rev-parse", "HEAD"]);
            Assert.False(result.Ok);
            Assert.Contains("wasn't started", result.Error);
        }
        // Being cancelled is still being cancelled.
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var cancelled = await Record.ExceptionAsync(() => PullRequestHeads.GitAsync(f.Options, f.Owner, ["rev-parse", "HEAD"], stop.Token));
        Assert.True(cancelled is null or OperationCanceledException, cancelled?.ToString());
    }

    [Theory]
    [InlineData("Makefile", true)]
    [InlineData("src/native/Makefile", true)]
    [InlineData("build.ps1", true)]
    [InlineData("build/pack.sh", true)]
    [InlineData("tools/scripts/deep/run.cmd", true)]
    [InlineData("src/tool.sh", false)]
    [InlineData("Directory.Build.props", true)]
    [InlineData("src/Directory.Build.targets", true)]
    [InlineData("Directory.Packages.props", true)]
    [InlineData("nuget.config", true)]
    [InlineData("global.json", true)]
    [InlineData(".config/dotnet-tools.json", true)]
    [InlineData("src/.config/dotnet-tools.json", true)]
    [InlineData("dotnet-tools.json", false)]
    [InlineData("Dockerfile", true)]
    [InlineData("docker/Dockerfile.dev", true)]
    [InlineData("web/package.json", true)]
    [InlineData("web/package-lock.json", true)]
    [InlineData("src/App/App.csproj", true)]
    [InlineData("LlamaTree.slnx", true)]
    [InlineData("requirements-dev.txt", true)]
    [InlineData("README.md", false)]
    [InlineData("src/Program.cs", false)]
    // What is CI's is CI's, and is not said twice.
    [InlineData(".github/workflows/build.sh", false)]
    public void What_a_build_and_its_dependencies_are_read_from_is_a_class_of_its_own(string path, bool expected) =>
        Assert.Equal(expected, PullRequestProtected.Build(path));

    [Fact]
    public async Task A_build_file_or_a_change_of_what_may_be_run_is_taken_only_where_the_scope_names_the_file_itself()
    {
        await PinsAsync("p1");
        var project = f.CommitOn(f.Owner, f.H1, ("src/App.csproj", "<Project />\n"), ("src/Program.cs", "// more\n"));
        Assert.Contains("src/App.csproj", await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(project, [f.H1])], ["src/"]));
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(project, [f.H1])], ["src/", "src/App.csproj"]));
        // Protected is not that class: a task that named the file may change it.
        Assert.False(PullRequestCombinations.Protected("src/App.csproj"));

        var plain = f.CommitOn(f.Owner, f.H1, ("tools/run.txt", "echo\n"));
        var runnable = f.CommitOn(f.Owner, plain, ("tools/run.txt", "mode:100755:echo\n"));
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(plain, [f.H1])], ["tools/"]));
        Assert.Contains("may be run", await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(runnable, [plain])], ["tools/"]));
        Assert.Null(await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(runnable, [plain])], ["tools/run.txt"]));
        // A new file that may be run, and one that no longer may.
        var added = f.CommitOn(f.Owner, f.H1, ("tools/new.txt", "mode:100755:echo\n"));
        Assert.Contains("may be run", await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(added, [f.H1])], ["tools/"]));
        var back = f.CommitOn(f.Owner, runnable, ("tools/run.txt", "echo\n"));
        Assert.Contains("may be run", await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(back, [runnable])], ["tools/"]));
    }
}
