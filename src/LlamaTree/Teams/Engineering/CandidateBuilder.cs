using System.Text.RegularExpressions;
using LlamaTree.Git;

namespace LlamaTree.Teams.Engineering;

/// <summary>Where a run may start from: the repository's current commit, and what's in the folder that the run won't see.</summary>
/// <param name="Commit">The commit in full; null when the run can't start, and <paramref name="Problem"/> says why.</param>
/// <param name="LocalEdits">Files changed, staged or new in the folder and not committed: left exactly as they are, and not part of the run.</param>
internal sealed record RunBase(string? Commit, IReadOnlyList<string> LocalEdits, string? Problem);

internal enum CombineStatus
{
    /// <summary>One commit holds every piece.</summary>
    Clean,
    /// <summary>Two pieces change the same lines: someone has to settle it.</summary>
    Conflict,
    /// <summary>This git can't merge without a working folder (before 2.38).</summary>
    Unsupported,
    /// <summary>Git didn't finish in time.</summary>
    TimedOut,
    /// <summary>Git failed for another reason; see the error.</summary>
    Failed,
}

/// <summary>The pieces of a run as one commit, or why there isn't one.</summary>
/// <param name="Commit">The candidate, when clean; its <paramref name="Tree"/> is what checks and reviews are tied to.</param>
/// <param name="Used">The commits that went into it, in order, once those already inside another were left out.</param>
/// <param name="Conflicts">On a conflict: the files, and the two commits that couldn't be put together (<paramref name="Ours"/>, what was combined so far; <paramref name="Theirs"/>, the piece that didn't fit).</param>
internal sealed record Candidate(CombineStatus Status, string? Commit, string? Tree, IReadOnlyList<string> Used, IReadOnlyList<string> Conflicts,
    string? Ours = null, string? Theirs = null, string? Error = null);

/// <summary>
/// The Git side of an engineering run, all of it without touching anyone's working folder, index or branch: where a run
/// starts from, keeping the commits it needs from Git's cleanup, checking what a worker produced against what it was
/// given, and combining the pieces into one candidate commit. Combining happens inside Git's object store
/// (git merge-tree), so the lead's folder is as it was, whatever it held.
/// </summary>
internal static partial class CandidateBuilder
{
    /// <summary>Where a run's commits are kept: refs/llamatree/engineering/&lt;run&gt;/&lt;name&gt;.</summary>
    public const string RefRoot = "refs/llamatree/engineering/";

    private const string Zero = "0000000000000000000000000000000000000000";

    private static readonly IReadOnlyDictionary<string, string?> Identity = new Dictionary<string, string?>
    {
        ["GIT_AUTHOR_NAME"] = "LlamaTree", ["GIT_AUTHOR_EMAIL"] = "llamatree@localhost",
        ["GIT_COMMITTER_NAME"] = "LlamaTree", ["GIT_COMMITTER_EMAIL"] = "llamatree@localhost",
    };

    [GeneratedRegex(@"^[0-9a-f]{40}([0-9a-f]{24})?$")]
    private static partial Regex Sha();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex IdPattern();

    private static bool IsSha(string? s) => s != null && Sha().IsMatch(s);

    /// <summary>The ref that keeps a run's commit; throws for a name that isn't one of the app's ids.</summary>
    public static string RefOf(string runId, string name) =>
        IdPattern().IsMatch(runId) && IdPattern().IsMatch(name) ? RefRoot + runId + "/" + name : throw new ArgumentException("A run's refs are named by the app's own ids.");

    // ---------------------------------------------------------------- where a run starts

    /// <summary>
    /// The commit a run in <paramref name="directory"/> would start from. Refused when there's none to start from (not
    /// a repository, no commit yet) or a merge is half done. Uncommitted work doesn't stop it: it's listed, so the
    /// person can see what the run leaves out, and nothing is done to it.
    /// </summary>
    public static async Task<RunBase> BaseAsync(string directory)
    {
        static RunBase No(string why) => new(null, [], why);
        if (!Directory.Exists(directory) || await GitService.GetTopLevelAsync(directory) is not { } root)
            return No("This folder isn't in a Git repository. An engineering run needs one, with at least one commit.");
        var head = await GitService.RunAsync(root, ["rev-parse", "--verify", "-q", "HEAD^{commit}"]);
        if (!head.Ok || head.Text.Trim() is not { } commit || !IsSha(commit))
            return No("This repository has no commit yet. Commit something first: a run starts from a commit.");
        foreach (var half in new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "rebase-merge", "rebase-apply" })
        {
            var at = await GitService.RunAsync(root, ["rev-parse", "--git-path", half]);
            if (at.Ok && Path.GetFullPath(Path.Combine(root, at.Text.Trim())) is var path && (File.Exists(path) || Directory.Exists(path)))
                return No("A merge, rebase or cherry-pick is half done in this folder. Finish or abandon it first.");
        }
        var status = await GitService.RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], maxOutputBytes: 4 << 20);
        if (!status.Ok) return No("Git couldn't say what has changed in this folder: " + status.Error.Trim());
        // "XY path", and for a rename the old name as an entry of its own, which isn't one more file.
        var edits = new List<string>();
        var entries = status.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < entries.Length; i++)
        {
            if (entries[i].Length < 4) continue;
            edits.Add(entries[i][3..]);
            if (entries[i][0] is 'R' or 'C') i++;
        }
        return new RunBase(commit, edits, null);
    }

    // ---------------------------------------------------------------- keeping commits

    /// <summary>
    /// Points the run's ref <paramref name="name"/> at <paramref name="commit"/>, so Git's cleanup leaves it and all it
    /// builds on. Only when the ref is as expected: <paramref name="expectedOld"/> is what it must point at now, null
    /// for a ref that mustn't exist yet. Null when done; else why not.
    /// </summary>
    public static async Task<string?> RetainAsync(string repo, string runId, string name, string commit, string? expectedOld = null)
    {
        if (!IsSha(commit) || (expectedOld != null && !IsSha(expectedOld))) return "A run keeps commits by their full ids.";
        var r = await GitService.RunAsync(repo, ["update-ref", "--no-deref", RefOf(runId, name), commit, expectedOld ?? Zero]);
        return r.Ok ? null : "Git couldn't keep that commit for the run: " + r.Error.Trim();
    }

    /// <summary>The commit the run's ref <paramref name="name"/> keeps, or null.</summary>
    public static async Task<string?> RetainedAsync(string repo, string runId, string name)
    {
        var r = await GitService.RunAsync(repo, ["rev-parse", "--verify", "-q", RefOf(runId, name) + "^{commit}"]);
        return r.Ok && IsSha(r.Text.Trim()) ? r.Text.Trim() : null;
    }

    /// <summary>
    /// Lets go of everything kept for <paramref name="runId"/>: its own refs and nothing else, no branch and no
    /// worktree. The commits stay until Git next cleans up. How many refs were removed.
    /// </summary>
    public static async Task<int> ReleaseAsync(string repo, string runId)
    {
        var prefix = RefOf(runId, "x")[..^1];
        var list = await GitService.RunAsync(repo, ["for-each-ref", "--format=%(refname)", prefix]);
        if (!list.Ok) return 0;
        var removed = 0;
        foreach (var name in list.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
            if ((await GitService.RunAsync(repo, ["update-ref", "--no-deref", "-d", name])).Ok) removed++;
        return removed;
    }

    // ---------------------------------------------------------------- what a worker produced

    /// <summary>
    /// Whether <paramref name="output"/> can be accepted as the result of work that started from <paramref name="input"/>
    /// and was allowed to change <paramref name="scopes"/> (none: anywhere). Null when it can; else why not, naming the
    /// files outside what it was allowed. A result that doesn't build on what it was given is refused: what depends on
    /// it would silently lose that work.
    /// </summary>
    public static async Task<string?> CheckOutputAsync(string repo, string input, string output, IReadOnlyList<string> scopes)
    {
        if (!IsSha(input) || !IsSha(output)) return "A result is checked by full commit ids.";
        var builds = await GitService.RunAsync(repo, ["merge-base", "--is-ancestor", input, output]);
        if (builds.ExitCode == 1) return "The result doesn't build on the commit the task started from.";
        if (!builds.Ok) return "Git couldn't compare the result with where the task started: " + builds.Error.Trim();
        if (scopes.Count == 0) return null;
        // Both names of a rename count: it changes the place it left as well.
        var diff = await GitService.RunAsync(repo, ["diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--name-only", "-z", input, output, "--"], maxOutputBytes: 4 << 20);
        if (!diff.Ok || diff.Truncated) return "Git couldn't list what the result changed" + (diff.Truncated ? ": it's too much to check." : ": " + diff.Error.Trim());
        var outside = diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(p => !Within(p, scopes)).ToList();
        if (outside.Count == 0) return null;
        // One that is outside only by how its name is cased is said to be: on Windows or macOS the two look like one file.
        var cased = outside.FirstOrDefault(p => Within(p, scopes, StringComparison.OrdinalIgnoreCase));
        return $"The result changes {outside.Count} file{(outside.Count == 1 ? "" : "s")} outside what the task may change ({string.Join(", ", scopes)}): {string.Join(", ", outside.Take(10))}{(outside.Count > 10 ? "…" : "")}"
            + (cased == null ? "" : $" Paths are compared exactly as Git names them, capitals included: {cased} is not under a scope that is written in another case.");
    }

    /// <summary>
    /// Whether the file <paramref name="path"/> is one of <paramref name="scopes"/> or inside one (a folder ends in "/";
    /// without it, it's that file or that folder). By the exact characters of the path as Git tracks it: Git keeps
    /// src/Rule.cs and Src/Rule.cs as two files, so leave to change one is not leave to change the other, whatever
    /// the disk under the checkout makes of case. (Which tasks may run at once is decided apart from this, and without
    /// case: <see cref="PlanValidator.Overlap"/>.)
    /// </summary>
    internal static bool Within(string path, IReadOnlyList<string> scopes, StringComparison how = StringComparison.Ordinal) =>
        scopes.Any(s => path.Equals(s.TrimEnd('/'), how) || path.StartsWith(s.TrimEnd('/') + "/", how));

    /// <summary>The tree of <paramref name="commit"/>: the files themselves, whatever commit holds them. Null when Git can't say.</summary>
    public static async Task<string?> TreeOfAsync(string repo, string commit)
    {
        if (!IsSha(commit)) return null;
        var r = await GitService.RunAsync(repo, ["rev-parse", "--verify", "-q", commit + "^{tree}"]);
        return r.Ok && IsSha(r.Text.Trim()) ? r.Text.Trim() : null;
    }

    // ---------------------------------------------------------------- a copy with one file broken

    /// <summary>
    /// Files that say how a project is built or run. Breaking one stops most commands before a test is reached, which
    /// shows that the command read the copy and nothing about where its tests found their code: never broken as a probe.
    /// </summary>
    private static bool Settings(string path)
    {
        var name = Path.GetFileName(path);
        return name.StartsWith('.') || name.Contains("config", StringComparison.OrdinalIgnoreCase) || name.Contains("lock", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Makefile", StringComparison.OrdinalIgnoreCase) || name.Equals("justfile", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Dockerfile", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(name).ToLowerInvariant() is ".json" or ".toml" or ".ini" or ".cfg" or ".yml" or ".yaml" or ".xml" or ".props" or ".targets" or ".sln" or ".slnx" or ".gradle" or ".mk" or ".cmake" or ".lock" or ".mod" or ".sum"
                or ".csproj" or ".fsproj" or ".vbproj" or ".cmd" or ".bat" or ".sh" or ".ps1";
    }

    private static readonly HashSet<string> Source = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".fs", ".vb", ".py", ".js", ".jsx", ".ts", ".tsx", ".mjs", ".go", ".rs", ".java", ".kt", ".scala", ".c", ".cc", ".cpp", ".h", ".hpp", ".m", ".swift", ".rb", ".php", ".dart", ".ex", ".exs",
    };

    /// <summary>
    /// A source file in <paramref name="commit"/> that the plan's tasks may change (<paramref name="scopes"/>; none:
    /// anywhere) and that isn't itself a test, to break in a copy: the largest, as the likeliest to matter. Null when
    /// there's none.
    /// </summary>
    public static async Task<string?> SourceToBreakAsync(string repo, string commit, IReadOnlyList<string> scopes)
    {
        var listed = await GitService.RunAsync(repo, ["ls-tree", "-r", "-l", "-z", "--full-tree", commit], maxOutputBytes: 16 << 20);
        if (!listed.Ok || listed.Truncated) return null;
        return listed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 2)).Where(p => p.Length == 2 && p[0].StartsWith("100", StringComparison.Ordinal))
            .Select(p => (Path: p[1], Size: long.TryParse(p[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(), out var n) ? n : 0))
            .Where(f => Source.Contains(Path.GetExtension(f.Path)) && !f.Path.Contains("test", StringComparison.OrdinalIgnoreCase) && !f.Path.Contains("spec", StringComparison.OrdinalIgnoreCase)
                && (scopes.Count == 0 || Within(f.Path, scopes)))
            .OrderByDescending(f => f.Size).ThenBy(f => f.Path, StringComparer.Ordinal).Select(f => f.Path).FirstOrDefault();
    }

    /// <summary>
    /// A source file that differs between <paramref name="from"/> and <paramref name="to"/>, is still there in the
    /// latter and isn't itself a test: what the work changed, to break in a copy. Not <paramref name="not"/>. With
    /// <paramref name="anyKind"/>, a file of any kind will do (the checks may read data as well as code). Null when there's none.
    /// </summary>
    public static async Task<string?> ChangedSourceAsync(string repo, string from, string to, string? not = null, bool anyKind = false)
    {
        var changed = await GitService.RunAsync(repo, ["diff", "--name-only", "-z", "--diff-filter=AM", "--no-renames", from, to, "--"], maxOutputBytes: 4 << 20);
        if (!changed.Ok || changed.Truncated) return null;
        return changed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p != not && (anyKind ? !Settings(p) : Source.Contains(Path.GetExtension(p))) && !p.Contains("test", StringComparison.OrdinalIgnoreCase) && !p.Contains("spec", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>
    /// A commit that is <paramref name="commit"/> with the file <paramref name="path"/> replaced by text no language
    /// reads as code. Made in Git's object store with an index of its own: nobody's folder or index is touched, and no
    /// ref points at it, so Git clears it away in time. Null when it couldn't be made.
    /// </summary>
    public static async Task<string?> BrokenAsync(string repo, string commit, string path)
    {
        var blob = await GitService.RunAsync(repo, ["hash-object", "-w", "--stdin"], stdin: "@@@ ((( LlamaTree broke this file on purpose, in a copy, to see whether the checks notice. ]]] !!!\n");
        if (!blob.Ok || !IsSha(blob.Text.Trim())) return null;
        var index = Path.Combine(Path.GetTempPath(), "lt-break-" + Guid.NewGuid().ToString("N"));
        var env = new Dictionary<string, string?>(Identity) { ["GIT_INDEX_FILE"] = index };
        try
        {
            if (!(await GitService.RunAsync(repo, ["read-tree", commit], environment: env)).Ok) return null;
            if (!(await GitService.RunAsync(repo, ["update-index", "--cacheinfo", "100644," + blob.Text.Trim() + "," + path], environment: env)).Ok) return null;
            var tree = await GitService.RunAsync(repo, ["write-tree"], environment: env);
            if (!tree.Ok || !IsSha(tree.Text.Trim())) return null;
            var made = await GitService.RunAsync(repo, ["commit-tree", "--no-gpg-sign", tree.Text.Trim(), "-p", commit, "-m", "LlamaTree engineering run: one file broken, to see whether the checks notice"], environment: Identity);
            return made.Ok && IsSha(made.Text.Trim()) ? made.Text.Trim() : null;
        }
        finally
        {
            try { File.Delete(index); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---------------------------------------------------------------- one candidate from the pieces

    /// <summary>
    /// The commits in <paramref name="tips"/> as one: those already inside another are left out, a single one is used as
    /// it is, and several are merged in the order given, each merge a commit with both as parents, so the candidate's
    /// history holds every piece. Nothing is checked out and no ref is moved: keep the result with
    /// <see cref="RetainAsync"/> before relying on it.
    /// </summary>
    public static async Task<Candidate> CombineAsync(string repo, IReadOnlyList<string> tips, TimeSpan? timeout = null)
    {
        Candidate Not(CombineStatus status, string error, IReadOnlyList<string>? used = null) => new(status, null, null, used ?? [], [], Error: error);
        var all = tips.Distinct(StringComparer.Ordinal).ToList();
        if (all.Count == 0 || !all.All(IsSha)) return Not(CombineStatus.Failed, "There's nothing to combine, or a piece isn't named by its full commit id.");

        // A piece another piece was built on is already in that one.
        var used = new List<string>();
        foreach (var tip in all)
        {
            var inside = false;
            foreach (var other in all.Where(o => o != tip))
            {
                var r = await GitService.RunAsync(repo, ["merge-base", "--is-ancestor", tip, other]);
                if (r.ExitCode is not (0 or 1)) return Not(CombineStatus.Failed, "Git couldn't compare two pieces: " + r.Error.Trim());
                inside = r.Ok;
                if (inside) break;
            }
            if (!inside) used.Add(tip);
        }

        var commit = used[0];
        foreach (var next in used.Skip(1))
        {
            var merge = await GitService.RunAsync(repo, ["merge-tree", "--write-tree", "--name-only", "--no-messages", commit, next], maxOutputBytes: 1 << 20,
                timeout: timeout ?? TimeSpan.FromMinutes(2));
            var lines = merge.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            switch (merge.ExitCode)
            {
                case 0 when IsSha(lines[0]):
                    var made = await GitService.RunAsync(repo, ["commit-tree", "--no-gpg-sign", lines[0], "-p", commit, "-p", next, "-m", "LlamaTree engineering run: combined"], environment: Identity);
                    if (!made.Ok || !IsSha(made.Text.Trim())) return Not(CombineStatus.Failed, "Git couldn't record the combined commit: " + made.Error.Trim(), used);
                    commit = made.Text.Trim();
                    break;
                case 1 when lines.Count > 1 && IsSha(lines[0]):
                    // The tree's id, then each file in conflict, then a blank line.
                    return new Candidate(CombineStatus.Conflict, null, null, used, lines.Skip(1).TakeWhile(l => l.Length > 0).Distinct(StringComparer.Ordinal).ToList(), commit, next);
                case 129:
                    return Not(CombineStatus.Unsupported, "This git can't combine commits without a working folder: that needs git 2.38 or later.", used);
                default:
                    return Not(merge.Error.Contains("was stopped after", StringComparison.Ordinal) ? CombineStatus.TimedOut : CombineStatus.Failed,
                        "Git couldn't combine two pieces: " + merge.Error.Trim(), used);
            }
        }

        var tree = await GitService.RunAsync(repo, ["rev-parse", "--verify", "-q", commit + "^{tree}"]);
        return tree.Ok && IsSha(tree.Text.Trim()) ? new Candidate(CombineStatus.Clean, commit, tree.Text.Trim(), used, [])
            : Not(CombineStatus.Failed, "Git couldn't read the combined commit: " + tree.Error.Trim(), used);
    }
}
