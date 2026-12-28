using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// The Git side of an engineering run, in real repositories: where a run starts from and what it leaves out, combining
/// the workers' commits into one candidate without touching the lead's folder, conflicts, pieces that are already
/// inside another, keeping commits from Git's cleanup, and checking a result against what its task was given.
/// </summary>
public class EngineeringGitTests
{
    /// <summary>
    /// A repository with a=4 and b=4 on main, and branches that each change one thing from there, left checked out on
    /// main. The rule the whole must keep is a + b &lt;= 10: each branch keeps it alone.
    /// </summary>
    private sealed class Fixture : IDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly string Base;
        private readonly Dictionary<string, string> tips = [];

        public Fixture()
        {
            Repo.Commit(("a.txt", "4\n"), ("b.txt", "4\n"), ("notes.txt", "notes\n"));
            Base = Head();
        }

        public string Head() => Repo.Git("rev-parse", "HEAD").Trim();
        public string this[string branch] => tips[branch];

        /// <summary>A branch from <paramref name="from"/> (main when null) with one commit, and back to main.</summary>
        public string Branch(string name, string file, string content, string? from = null)
        {
            Repo.Git("switch", "-q", "-c", name, from ?? "main");
            Repo.Commit((file, content));
            tips[name] = Head();
            Repo.Git("switch", "-q", "main");
            return tips[name];
        }

        public string Show(string commit, string file) => Repo.Git("show", $"{commit}:{file}").Trim();
        public int Sum(string commit) => int.Parse(Show(commit, "a.txt")) + int.Parse(Show(commit, "b.txt"));

        public void Dispose() => Repo.Dispose();
    }

    [Fact]
    public async Task Two_pieces_that_each_pass_combine_cleanly_into_one_that_doesnt_and_the_leads_folder_is_untouched()
    {
        using var f = new Fixture();
        var (a, b) = (f.Branch("A", "a.txt", "6\n"), f.Branch("B", "b.txt", "6\n"));
        // The lead has work of its own lying about: staged, changed and new.
        f.Repo.Write("staged.txt", "staged\n");
        f.Repo.Git("add", "staged.txt");
        f.Repo.Write("notes.txt", "notes, edited\n");
        f.Repo.Write("untracked.txt", "new\n");
        var before = f.Repo.Snapshot();

        var candidate = await CandidateBuilder.CombineAsync(f.Repo.Root, [a, b]);

        Assert.Equal(CombineStatus.Clean, candidate.Status);
        Assert.Equal([a, b], candidate.Used);
        // Each alone keeps the rule; together they don't. Only the combined commit can show that.
        Assert.Equal((10, 10, 12), (f.Sum(a), f.Sum(b), f.Sum(candidate.Commit!)));
        Assert.Equal(f.Repo.Git("rev-parse", candidate.Commit + "^{tree}").Trim(), candidate.Tree);
        Assert.Equal($"{a} {b}", f.Repo.Git("show", "-s", "--format=%P", candidate.Commit!).Trim());
        Assert.DoesNotContain("staged.txt", f.Repo.Git("ls-tree", "-r", "--name-only", candidate.Commit!));

        // HEAD, the index, every file and every branch: as they were.
        Assert.Equal(before, f.Repo.Snapshot());
        Assert.Equal((f.Base, a, b), (f.Repo.Git("rev-parse", "main").Trim(), f.Repo.Git("rev-parse", "A").Trim(), f.Repo.Git("rev-parse", "B").Trim()));
    }

    [Fact]
    public async Task A_copy_with_one_source_file_broken_is_made_without_touching_anything()
    {
        using var f = new Fixture();
        f.Repo.Commit(("src/app.py", "def total(a, b):\n    return a + b\n"), ("src/small.py", "x = 1\n"), ("tests/test_app.py", "def test_total():\n    assert True\n# long enough to be the largest file here, were tests not left out of the choice\n"));
        var head = f.Head();

        // The largest source file that isn't a test, and only where the plan's tasks may write.
        Assert.Equal("src/app.py", await CandidateBuilder.SourceToBreakAsync(f.Repo.Root, head, []));
        Assert.Equal("src/small.py", await CandidateBuilder.SourceToBreakAsync(f.Repo.Root, head, ["src/small.py", "docs/"]));
        Assert.Null(await CandidateBuilder.SourceToBreakAsync(f.Repo.Root, head, ["notes.txt"]));

        var broken = await CandidateBuilder.BrokenAsync(f.Repo.Root, head, "src/app.py");
        Assert.NotNull(broken);
        Assert.Contains("broke this file on purpose", f.Repo.Git("show", broken + ":src/app.py"));
        Assert.Equal(["src/app.py"], f.Repo.Git("diff", "--name-only", head, broken!).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.Equal((head, ""), (f.Head(), f.Repo.Git("status", "--porcelain").Trim()));
    }

    [Fact]
    public async Task Pieces_that_change_the_same_line_are_a_conflict_with_both_kept()
    {
        using var f = new Fixture();
        var (a, b, c) = (f.Branch("A", "a.txt", "6\n"), f.Branch("B", "b.txt", "6\n"), f.Branch("C", "a.txt", "7\n"));
        var before = f.Repo.Snapshot();

        var candidate = await CandidateBuilder.CombineAsync(f.Repo.Root, [a, b, c]);

        Assert.Equal(CombineStatus.Conflict, candidate.Status);
        Assert.Null(candidate.Commit);
        Assert.Equal(["a.txt"], candidate.Conflicts);
        // What didn't fit, and what it didn't fit with: a and b together, which is where someone would settle it.
        Assert.Equal(c, candidate.Theirs);
        Assert.Equal(12, f.Sum(candidate.Ours!));
        Assert.Equal(before, f.Repo.Snapshot());
    }

    [Fact]
    public async Task A_piece_already_inside_another_goes_in_once_and_a_single_piece_is_used_as_it_is()
    {
        using var f = new Fixture();
        var a = f.Branch("A", "a.txt", "6\n");
        var tests = f.Branch("Tests", "tests.txt", "a is 6\n", from: "A");   // built on A, as a task that depends on it is
        var b = f.Branch("B", "b.txt", "5\n");

        var candidate = await CandidateBuilder.CombineAsync(f.Repo.Root, [a, tests, b, tests]);

        Assert.Equal(CombineStatus.Clean, candidate.Status);
        Assert.Equal([tests, b], candidate.Used);
        Assert.Equal($"{tests} {b}", f.Repo.Git("show", "-s", "--format=%P", candidate.Commit!).Trim());
        Assert.Equal(("6", "5", "a is 6"), (f.Show(candidate.Commit!, "a.txt"), f.Show(candidate.Commit!, "b.txt"), f.Show(candidate.Commit!, "tests.txt")));

        // One piece, or one that holds all the others: no new commit is made.
        Assert.Equal(tests, (await CandidateBuilder.CombineAsync(f.Repo.Root, [a, tests])).Commit);
        Assert.Equal(a, (await CandidateBuilder.CombineAsync(f.Repo.Root, [a])).Commit);
        // Something that isn't a commit's full id is never handed to git.
        Assert.Equal(CombineStatus.Failed, (await CandidateBuilder.CombineAsync(f.Repo.Root, ["A"])).Status);
        Assert.Equal(CombineStatus.Failed, (await CandidateBuilder.CombineAsync(f.Repo.Root, ["--upload-pack=x", a])).Status);
        Assert.Equal(CombineStatus.Failed, (await CandidateBuilder.CombineAsync(f.Repo.Root, [])).Status);
        Assert.Equal(CombineStatus.Failed, (await CandidateBuilder.CombineAsync(f.Repo.Root, [a, new string('0', 39) + "1"])).Status);
    }

    [Fact]
    public async Task A_commit_the_run_keeps_survives_gits_cleanup_and_only_the_runs_own_refs_are_let_go()
    {
        using var f = new Fixture();
        var (a, b) = (f.Branch("A", "a.txt", "6\n"), f.Branch("B", "b.txt", "6\n"));
        var kept = (await CandidateBuilder.CombineAsync(f.Repo.Root, [a, b])).Commit!;
        var lost = (await CandidateBuilder.CombineAsync(f.Repo.Root, [b, a])).Commit!;   // on no branch, and not kept

        Assert.Null(await CandidateBuilder.RetainAsync(f.Repo.Root, "run1", "candidate", kept));
        Assert.Null(await CandidateBuilder.RetainAsync(f.Repo.Root, "run2", "candidate", a));
        Assert.Equal(kept, await CandidateBuilder.RetainedAsync(f.Repo.Root, "run1", "candidate"));

        // Only against what's expected: a ref that's there isn't taken for new, nor moved from the wrong place.
        Assert.NotNull(await CandidateBuilder.RetainAsync(f.Repo.Root, "run1", "candidate", a));
        Assert.NotNull(await CandidateBuilder.RetainAsync(f.Repo.Root, "run1", "candidate", a, expectedOld: b));
        Assert.Equal(kept, await CandidateBuilder.RetainedAsync(f.Repo.Root, "run1", "candidate"));
        Assert.Null(await CandidateBuilder.RetainAsync(f.Repo.Root, "run1", "candidate", a, expectedOld: kept));
        Assert.Null(await CandidateBuilder.RetainAsync(f.Repo.Root, "run1", "candidate", kept, expectedOld: a));
        Assert.Throws<ArgumentException>(() => CandidateBuilder.RefOf("run1", "../../heads/main"));

        f.Repo.Git("-c", "gc.reflogExpire=now", "-c", "gc.reflogExpireUnreachable=now", "gc", "-q", "--prune=now");
        Assert.Equal("commit", f.Repo.Git("cat-file", "-t", kept).Trim());
        Assert.Throws<InvalidOperationException>(() => f.Repo.Git("cat-file", "-t", lost));

        // Letting go: this run's refs, and no branch, nor another run's.
        var branches = f.Repo.Git("for-each-ref", "refs/heads");
        Assert.Equal(1, await CandidateBuilder.ReleaseAsync(f.Repo.Root, "run1"));
        Assert.Null(await CandidateBuilder.RetainedAsync(f.Repo.Root, "run1", "candidate"));
        Assert.Equal(a, await CandidateBuilder.RetainedAsync(f.Repo.Root, "run2", "candidate"));
        Assert.Equal(branches, f.Repo.Git("for-each-ref", "refs/heads"));
        Assert.Equal(0, await CandidateBuilder.ReleaseAsync(f.Repo.Root, "run1"));
    }

    [Fact]
    public async Task A_result_must_build_on_what_its_task_was_given_and_stay_inside_what_it_may_change()
    {
        using var f = new Fixture();
        var a = f.Branch("A", "a.txt", "6\n");
        var b = f.Branch("B", "b.txt", "6\n");
        var deep = f.Branch("Deep", "src/Leave/Rule.cs", "rule\n", from: "A");

        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, f.Base, a, []));               // no scopes: anywhere
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, f.Base, a, ["a.txt"]));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, a, deep, ["src/Leave/"]));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, a, deep, ["src"]));            // a folder named without its "/"
        Assert.Contains("outside", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, a, deep, ["SRC"]));   // and never one that only reads alike: Git has no path SRC/Leave/Rule.cs
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, a, a, ["docs/"]));             // nothing changed

        // Outside what it may change: named.
        var outside = await CandidateBuilder.CheckOutputAsync(f.Repo.Root, f.Base, deep, ["src/"]);
        Assert.Contains("1 file outside", outside);
        Assert.Contains("a.txt", outside);
        Assert.Contains("outside", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, a, deep, ["src/Leave/Rule.cs.bak", "src/Lea/"]));

        // Not built on what it was given: the work it depends on would be lost.
        Assert.Contains("doesn't build on", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, a, b, []));
        Assert.Contains("full commit ids", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, "main", a, []));
    }

    [Fact]
    public async Task A_run_starts_from_the_current_commit_and_lists_the_local_work_it_leaves_out()
    {
        using var f = new Fixture();

        var clean = await CandidateBuilder.BaseAsync(f.Repo.Root);
        Assert.Equal((f.Base, null), (clean.Commit, clean.Problem));
        Assert.Empty(clean.LocalEdits);

        f.Repo.Write("staged.txt", "staged\n");
        f.Repo.Git("add", "staged.txt");
        f.Repo.Write("notes.txt", "notes, edited\n");
        f.Repo.Write("new folder/untracked.txt", "new\n");
        f.Repo.Git("mv", "b.txt", "b2.txt");
        var before = f.Repo.Snapshot();

        var dirty = await CandidateBuilder.BaseAsync(f.Repo.Root);

        Assert.Equal((f.Base, null), (dirty.Commit, dirty.Problem));   // it can start: from what's committed
        Assert.Equal(["b2.txt", "new folder/untracked.txt", "notes.txt", "staged.txt"], dirty.LocalEdits.Order(StringComparer.Ordinal));
        Assert.Equal(before, f.Repo.Snapshot());                        // and nothing was stashed, staged or reset
    }

    [Fact]
    public async Task A_run_cant_start_with_no_commit_or_in_the_middle_of_a_merge()
    {
        using var temp = new TempFolder();
        Assert.Contains("isn't in a Git repository", (await CandidateBuilder.BaseAsync(temp.Path)).Problem);
        Assert.Contains("isn't in a Git repository", (await CandidateBuilder.BaseAsync(temp.File("gone"))).Problem);

        using var empty = new TempRepo();
        var none = await CandidateBuilder.BaseAsync(empty.Root);
        Assert.Null(none.Commit);
        Assert.Contains("no commit yet", none.Problem);

        using var f = new Fixture();
        f.Branch("A", "a.txt", "6\n");
        f.Repo.Commit(("a.txt", "7\n"));
        Assert.Throws<InvalidOperationException>(() => f.Repo.Git("merge", "-q", "A"));   // conflicts, and stops half way
        var half = await CandidateBuilder.BaseAsync(f.Repo.Root);
        Assert.Null(half.Commit);
        Assert.Contains("half done", half.Problem);
    }

    // ---------------------------------------------------------------- paths, exactly as Git names them

    /// <summary>
    /// A commit on <paramref name="parent"/> whose tree is its parent's with <paramref name="changes"/> made (null
    /// content: the path removed), built in an index of its own and never on disk: Windows and macOS can't hold two
    /// files whose names differ only by case, and Git tracks them all the same.
    /// </summary>
    private static async Task<string> PlumbedAsync(TempRepo repo, string parent, params (string Path, string? Content)[] changes)
    {
        var index = Path.Combine(Path.GetTempPath(), "lt-test-index-" + Guid.NewGuid().ToString("N"));
        var env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index };
        async Task<string> Git(string? stdin, params string[] args)
        {
            var r = await LlamaTree.Git.GitService.RunAsync(repo.Root, ["-c", "core.ignorecase=false", .. args], stdin: stdin, environment: env);
            Assert.True(r.Ok, $"git {string.Join(' ', args)}: {r.Error}");
            return r.Text.Trim();
        }
        try
        {
            await Git(null, "read-tree", parent);
            foreach (var (path, content) in changes)
                if (content == null) await Git(null, "update-index", "--force-remove", "--", path);
                else await Git(null, "update-index", "--add", "--cacheinfo", $"100644,{await Git(content, "hash-object", "-w", "--stdin")},{path}");
            return await Git(null, "commit-tree", await Git(null, "write-tree"), "-p", parent, "-m", "made in the index");
        }
        finally
        {
            foreach (var file in new[] { index, index + ".lock" })
                try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string[] Tracked(TempRepo repo, string commit) => repo.Git("ls-tree", "-r", "--name-only", commit).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [Fact]
    public async Task A_path_is_inside_a_scope_only_by_its_exact_name_so_Src_is_not_src()
    {
        using var f = new Fixture();
        f.Repo.Commit(("src/Rule.cs", "rule\n"));
        var start = f.Head();
        // Git tracks both names at once, whatever the disk under the checkout could hold.
        var upper = await PlumbedAsync(f.Repo, start, ("Src/Rule.cs", "another rule\n"));
        Assert.Equal(["Src/Rule.cs", "src/Rule.cs"], Tracked(f.Repo, upper).Where(p => p.EndsWith("Rule.cs")).Order(StringComparer.Ordinal));
        var lower = await PlumbedAsync(f.Repo, start, ("src/Rule.cs", "rule, changed\n"));
        var both = await PlumbedAsync(f.Repo, upper, ("src/Rule.cs", "rule, changed\n"));

        // Allowed under the scope that names it, as a folder or as the file itself, and where anything is allowed.
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, upper, ["Src/"]));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, upper, ["Src/Rule.cs"]));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, upper, ["Src"]));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, upper, []));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, lower, ["src/"]));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, both, ["src/", "Src/"]));

        // Refused under one that differs by case, in the folder's name or the file's: it is another tracked path.
        foreach (var scope in new[] { "src/", "src/Rule.cs", "SRC", "Src/rule.cs" })
        {
            var refused = await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, upper, [scope]);
            Assert.True(refused != null, $"A change to Src/Rule.cs was accepted under the scope {scope}.");
            Assert.Contains("1 file outside", refused);
            Assert.Contains("Src/Rule.cs", refused);
        }
        Assert.Contains("src/Rule.cs", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, lower, ["Src/"]));
        // With both changed and one scope, only the other is outside.
        var one = await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, both, ["src/"]);
        Assert.Contains("1 file outside", one);
        Assert.Contains(": Src/Rule.cs", one);
        // The file broken on purpose is picked the same way: from what the scopes name exactly.
        Assert.Equal("Src/Rule.cs", await CandidateBuilder.SourceToBreakAsync(f.Repo.Root, both, ["Src/"]));
        Assert.Equal("src/Rule.cs", await CandidateBuilder.SourceToBreakAsync(f.Repo.Root, both, ["src/"]));
    }

    [Fact]
    public async Task A_rename_that_changes_only_case_changes_both_names_and_each_must_be_allowed()
    {
        using var f = new Fixture();
        f.Repo.Commit(("src/Rule.cs", "rule\n"), ("src/Other.cs", "other\n"));
        var start = f.Head();

        // The file's name: src/Rule.cs becomes src/rule.cs.
        var file = await PlumbedAsync(f.Repo, start, ("src/Rule.cs", null), ("src/rule.cs", "rule\n"));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, file, ["src/"]));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, file, ["src/Rule.cs", "src/rule.cs"]));
        Assert.Contains(": src/rule.cs", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, file, ["src/Rule.cs"]));   // the new name isn't its to make
        Assert.Contains(": src/Rule.cs", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, file, ["src/rule.cs"]));   // nor the old one its to remove

        // The folder's name: src/ becomes Src/, with everything in it.
        var folder = await PlumbedAsync(f.Repo, start, ("src/Rule.cs", null), ("src/Other.cs", null), ("Src/Rule.cs", "rule\n"), ("Src/Other.cs", "other\n"));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, folder, ["src/", "Src/"]));
        var half = await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, folder, ["src/"]);
        Assert.Contains("2 files outside", half);
        Assert.Contains("Src/Other.cs, Src/Rule.cs", half);
        Assert.Contains("2 files outside", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, folder, ["Src/"]));
    }

    [Fact]
    public async Task Nested_folders_and_names_that_only_begin_alike_are_told_apart_exactly()
    {
        using var f = new Fixture();
        f.Repo.Commit(("src/Core/Rule.cs", "rule\n"));
        var start = f.Head();
        var deep = await PlumbedAsync(f.Repo, start, ("src/Core/Rule.cs", "rule, changed\n"));
        var cased = await PlumbedAsync(f.Repo, start, ("src/core/Rule.cs", "another\n"));   // a folder further down that differs by case
        var beside = await PlumbedAsync(f.Repo, start, ("src/Core/Rule.cs.bak", "kept\n"), ("src/Corelib/Rule.cs", "lib\n"), ("srcs/Rule.cs", "elsewhere\n"));

        // Inside: by the folder above, by the nested folder, by the file.
        foreach (var scope in new[] { "src/", "src", "src/Core/", "src/Core", "src/Core/Rule.cs" })
            Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, deep, [scope]));
        // The folder above holds the nested one however that is written; the nested scope holds only its exact name.
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, cased, ["src/"]));
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, cased, ["src/core/"]));
        Assert.Contains(": src/core/Rule.cs", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, cased, ["src/Core/"]));
        Assert.Contains(": src/core/Rule.cs", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, cased, ["src/Core/Rule.cs"]));
        Assert.Contains(": src/core/Rule.cs", await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, cased, ["Src/core/"]));

        // Beside: a name that only begins like the scope is not inside it.
        Assert.Null(await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, beside, ["src/Core/Rule.cs.bak", "src/Corelib/", "srcs/"]));
        var outside = await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, beside, ["src/Core/Rule.cs", "src/Core", "src/Cor/", "src"]);
        Assert.Contains("1 file outside", outside);
        Assert.Contains(": srcs/Rule.cs", outside);
        var all = await CandidateBuilder.CheckOutputAsync(f.Repo.Root, start, beside, ["src/Core/Rule.cs", "src/Cor/"]);
        Assert.Contains("3 files outside", all);
    }
}
