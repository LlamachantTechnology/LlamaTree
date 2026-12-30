using System.Text.RegularExpressions;
using LlamaTree.Git;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

// The rules a candidate, a conflict and a proposed resolution are held to, each said once and used by every
// operation that needs it: what a candidate's history may be, which files it may change, which files are a
// person's whatever was granted, what the repository's attributes may not decide, and what a conflict marker is.
internal static partial class PullRequestCombinations
{
    /// <summary>How many commits a candidate may add to the pull request's head: more is not looked through, and is refused.</summary>
    public const int MaxChain = 200;

    private static readonly string[] GeneratedNames = ["package-lock.json", "yarn.lock", "pnpm-lock.yaml", "packages.lock.json", "cargo.lock", "go.sum", "poetry.lock", "gemfile.lock", "composer.lock"];
    private static readonly string[] GeneratedEndings = [".g.cs", ".designer.cs", ".generated.cs", ".min.js", ".min.css", ".map", ".snap"];
    private static readonly string[] GeneratedFolders = ["bin", "obj", "dist", "build", "node_modules", "vendor", "generated"];

    /// <summary>
    /// Whether <paramref name="path"/> is a file a tool makes: by its name, or because the person said so. (What the
    /// committed attributes call generated is found where a conflict is read: <see cref="ConflictPath.Found"/>.)
    /// </summary>
    public static bool Generated(string path, ResolutionGrant? grant = null)
    {
        var parts = path.ToLowerInvariant().Split('/');
        return GeneratedNames.Contains(parts[^1]) || GeneratedEndings.Any(e => parts[^1].EndsWith(e, StringComparison.Ordinal)) || parts[..^1].Any(GeneratedFolders.Contains)
            || grant?.Generated is { Count: > 0 } said && CandidateBuilder.Within(path, said, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether <paramref name="path"/> is one no task changes or settles. Held without regard to case: a file that is protected is protected however it is spelled.</summary>
    public static bool Protected(string path, ResolutionGrant? grant = null) =>
        PullRequestProtected.Ci(path)
        || grant?.Protected is { Count: > 0 } said && CandidateBuilder.Within(path, said, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Why a person has to look at a conflict of <paramref name="kind"/> in <paramref name="path"/>
    /// (<see cref="HumanReview"/>); none when a task may settle it under <paramref name="grant"/>.
    /// </summary>
    /// <param name="found">What was found of the path itself when the conflict was read (<see cref="ConflictPath.Found"/>).</param>
    public static IReadOnlyList<string> Reasons(string path, string kind, ResolutionGrant? grant, IReadOnlyList<string>? found = null)
    {
        var why = new List<string>();
        switch (kind)
        {
            case ConflictKind.Content or ConflictKind.AddAdd: break;
            case ConflictKind.Delete: why.Add(HumanReview.AmbiguousDelete); break;
            case ConflictKind.Binary: why.Add(HumanReview.Binary); break;
            case ConflictKind.Submodule: why.Add(HumanReview.Submodule); break;
            default: why.Add(HumanReview.Structural); break;
        }
        if (Generated(path, grant)) why.Add(HumanReview.Generated);
        if (Protected(path, grant)) why.Add(HumanReview.Protected);
        why.AddRange(found ?? []);
        // A grant of no files is a grant of nothing: never "anywhere".
        if (grant is not { Scope.Count: > 0 }) why.Add(HumanReview.NoGrant);
        else if (!CandidateBuilder.Within(path, grant.Scope)) why.Add(HumanReview.OutsideScope);
        return [.. why.Distinct(StringComparer.Ordinal)];
    }

    // ---------------------------------------------------------------- what a candidate's history may be

    /// <summary>
    /// The one rule for what a candidate may bring with it, used wherever a candidate is taken: before a result is
    /// accepted, when it is combined, when a change is carried over, and before publication. Null as the problem
    /// when <paramref name="candidate"/> may be taken as a change to <paramref name="head"/>; else why not. With it,
    /// the commits the candidate adds to the head, newest first. All of this holds, or it is refused, and what
    /// can't be read is refused:
    /// <list type="bullet">
    /// <item>The commits it adds are one line from the head to the candidate: each has one parent, which is the head
    /// or the commit before it. No more than <see cref="MaxChain"/> of them.</item>
    /// <item>The only commit with two parents such a line may hold is a merge the person approved: recorded by the
    /// run (<see cref="CandidateTerms.Approved"/>) with exactly those parents, kept here under the run's own ref for
    /// an approved merge, and made by LlamaTree (its committer is the one LlamaTree commits as). Anything else with
    /// two parents would send its second parent's history along: a commit of the person's own, or a merge nobody
    /// approved.</item>
    /// <item>None of its commits is on a branch, tag, remote-tracking branch, stash or checked-out commit that is not
    /// the run's (<see cref="CandidateTerms.RunRefs"/>, <see cref="CandidateTerms.RunFolders"/>): a commit that is
    /// also the person's is not the run's to send.</item>
    /// <item>None of its commits is kept by a ref of LlamaTree's own that was made for something else than to be
    /// sent: only a combination's pinned candidate, an approved merge, a carried change, or a ref the run names.
    /// So nothing made to be tested (a combination, what a landing was checked as), nothing a fetch brought and
    /// nothing of another run is ever part of it.</item>
    /// <item>None of its commits says of itself that it was made to be tested (<see cref="Marker"/>).</item>
    /// </list>
    /// What can't be checked: who made a worker's commit. A committer's name is whatever the one committing says, so
    /// it is held only for commits LlamaTree made itself; that a worker's commits are the worker's follows from
    /// their being on no ref that isn't the run's, not from what they say.
    /// </summary>
    internal static async Task<(string? Problem, IReadOnlyList<ChainCommit> Chain)> HistoryAsync(PullRequestHeadsOptions options, string repo, string runId, string head, string candidate, CandidateTerms? terms, CancellationToken ct = default)
    {
        static (string?, IReadOnlyList<ChainCommit>) No(string why) => (why, []);
        terms ??= CandidateTerms.None;
        if (!GitIds.Full(head) || !GitIds.Full(candidate)) return No("A candidate and the head it was made on are named by full commit ids.");
        if (await PullRequestHeads.ShallowAsync(options, repo, ct) is { } shallow) return No(shallow);
        if (candidate == head) return (null, []);

        var listed = await Git(options, repo, ["rev-list", "--first-parent", "--parents", $"--max-count={MaxChain + 1}", candidate, "^" + head, "--"], ct, max: 1 << 20);
        if (!listed.Ok || listed.Truncated) return No("Git couldn't read what the candidate adds to the pull request's head, so it isn't taken.");
        var chain = new List<ChainCommit>();
        foreach (var line in listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [var commit, .. var parents] || !GitIds.Full(commit) || !parents.All(GitIds.Full)) return No("Git's account of the candidate's history can't be read, so it isn't taken.");
            chain.Add(new ChainCommit(commit, parents));
        }
        if (chain.Count == 0 || chain[0].Commit != candidate) return No("The candidate doesn't build on the pull request's head as it was pinned.");
        if (chain.Count > MaxChain) return No($"The candidate adds more than {MaxChain} commits to the pull request's head, which is more than is looked through.");

        var kept = await Git(options, repo, ["for-each-ref", "--format=%(objectname) %(refname)", "refs/llamatree/"], ct, max: 4 << 20);
        if (!kept.Ok || kept.Truncated) return No("Git couldn't list what is kept here, so the candidate's history can't be checked and it isn't taken.");
        var keptBy = kept.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split(' ', 2)).Where(p => p.Length == 2)
            .ToLookup(p => p[0], p => p[1], StringComparer.Ordinal);
        var runRefs = terms.RunRefs ?? [];

        for (var i = 0; i < chain.Count; i++)
        {
            var (commit, parents) = (chain[i].Commit, chain[i].Parents);
            var below = i + 1 < chain.Count ? chain[i + 1].Commit : head;
            if (parents.Count == 0 || parents[0] != below)
                return No($"The candidate doesn't build on the pull request's head as it was pinned: {GitIds.Short(commit)} is made on {(parents.Count == 0 ? "nothing" : GitIds.Short(parents[0]))}, not on the head or on a commit made on it.");
            var approved = false;
            if (parents.Count > 1)
            {
                var record = (terms.Approved ?? []).FirstOrDefault(a => a.Status == MergeStatus.Made && a.Commit == commit && a.Parents != null && a.Parents.SequenceEqual(parents));
                var pinned = keptBy[commit].Any(name => PullRequestRefs.Kind(runId, name) == "merge");
                var who = parents.Count == 2 && record != null && pinned ? await Git(options, repo, ["log", "-1", "--format=%cn%x00%ce", commit, "--"], ct) : null;
                approved = who is { Ok: true } && who.Text.Trim().Split('\0') is [var name, var address]
                    && name == CandidateBuilder.Identity["GIT_COMMITTER_NAME"] && address == CandidateBuilder.Identity["GIT_COMMITTER_EMAIL"];
                if (!approved)
                    return No($"The candidate holds a merge ({GitIds.Short(commit)}) that isn't one the person approved for this pull request. Everything its other parent {GitIds.Short(parents[1])} holds would be sent along with it: a merge comes into the branch only as one that was approved, made here and recorded by the run.");
            }
            foreach (var name in keptBy[commit])
            {
                var kind = PullRequestRefs.Kind(runId, name);
                if (runRefs.Contains(name) || kind is "candidate" or "carried" || kind == "merge" && approved) continue;
                return No(PullRequestRefs.IsDisposable(name)
                    ? $"The candidate is, or holds, a combination that was made here to be tested ({GitIds.Short(commit)}). A commit made to be tested is never published: only a candidate is."
                    : $"The candidate is, or holds, a commit that is kept here for something else than to be sent ({GitIds.Short(commit)}, as {name}). Only a combination's own candidate, an approved merge, a carried change and what the run names as its own are ever part of what is sent.");
            }
        }

        var marked = await Git(options, repo, ["rev-list", "--first-parent", "--max-count=1", "--fixed-strings", "--grep=" + Marker, candidate, "^" + head, "--"], ct);
        if (!marked.Ok) return No("Whether the candidate holds a commit made only to be tested couldn't be checked, so it isn't taken.");
        if (marked.Text.Trim().Length > 0) return No("The candidate is, or holds, a commit that says of itself that it was made to be tested. A commit made to be tested is never published: only a candidate is.");

        // Whatever holds the oldest of them holds every commit it could share with the candidate.
        var oldest = chain[^1].Commit;
        var holders = await Git(options, repo, ["for-each-ref", "--contains=" + oldest, "--format=%(refname)"], ct, max: 4 << 20);
        if (!holders.Ok || holders.Truncated) return No("Git couldn't say which branches hold the candidate's commits, so it isn't taken.");
        if (holders.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(name => !PullRequestRefs.IsInternal(name) && !runRefs.Contains(name)) is { } theirs)
            return No($"A commit the candidate adds ({GitIds.Short(oldest)}) is also on {theirs}, which is not the run's. A commit that is the person's own, or anyone's but the run's, is not sent with a candidate.");
        var trees = await Git(options, repo, ["worktree", "list", "--porcelain"], ct, max: 1 << 20);
        if (!trees.Ok || trees.Truncated) return No("Git couldn't list the checkouts of this repository, so the candidate's history can't be checked and it isn't taken.");
        var detached = new List<(string Folder, string Commit)>();
        foreach (var block in trees.Text.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Contains("detached") && lines.FirstOrDefault(l => l.StartsWith("HEAD ", StringComparison.Ordinal)) is { } at && lines.FirstOrDefault(l => l.StartsWith("worktree ", StringComparison.Ordinal)) is { } where)
                detached.Add((where["worktree ".Length..], at["HEAD ".Length..].Trim()));
        }
        if (detached.Count > 64) return No("This repository has more checkouts at commits of their own than are looked through, so the candidate isn't taken.");
        foreach (var (folder, at) in detached)
        {
            if ((terms.RunFolders ?? []).Any(f => SameFolder(f, folder))) continue;
            var holds = !GitIds.Full(at) ? null : at == oldest ? "yes" : (await Git(options, repo, ["merge-base", "--is-ancestor", oldest, at], ct)).ExitCode switch { 0 => "yes", 1 => "no", _ => null };
            if (holds == null) return No("Git couldn't compare the candidate with a commit that is checked out, so it isn't taken.");
            if (holds == "yes") return No($"A commit the candidate adds ({GitIds.Short(oldest)}) is checked out in {folder}, which is not the run's. A commit that is the person's own is not sent with a candidate.");
        }
        return (null, chain);
    }

    private static bool SameFolder(string a, string b)
    {
        try { return string.Equals(JournalPaths.Final(a), JournalPaths.Final(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
    }

    /// <summary>
    /// Why what the commits of <paramref name="chain"/> change may not be taken within <paramref name="scope"/>;
    /// null when it may. Each commit is held by what it itself changes (a merge the person approved was approved as
    /// a whole, and is not gone through again). No scope is no leave: it never means anywhere. A protected file
    /// (<see cref="Protected"/>) is a person's to change whatever the scope says, and so are which commit of
    /// another repository is used (a submodule's entry, changed, added or taken away, read whatever the settings
    /// say to ignore of submodules) and a link that is made or pointed somewhere else. Inside the scope, a file a
    /// build is read from (<see cref="PullRequestProtected.Build"/>) and a change of whether a file may be run are
    /// taken only where the scope names that very file.
    /// </summary>
    internal static async Task<string?> ScopeProblemAsync(PullRequestHeadsOptions options, string repo, IReadOnlyList<ChainCommit> chain, IReadOnlyList<string> scope, CancellationToken ct = default)
    {
        if (scope.Count == 0 || scope.Any(string.IsNullOrWhiteSpace)) return "No files were named that the result may change. A result is taken only within what was named: none named is none allowed, never anywhere.";
        var changed = new SortedSet<string>(StringComparer.Ordinal);
        var (modules, links, modes) = (new List<string>(), new List<string>(), new List<string>());
        foreach (var commit in chain.Where(c => c.Parents.Count == 1))
        {
            // Both names of a rename count: it changes the place it left as well. With what each was and is (a
            // file, a link, another repository's commit), which the names alone don't say.
            var diff = await Git(options, repo, ["diff-tree", "-r", "--no-commit-id", "--raw", "--no-abbrev", "--no-renames", "--no-ext-diff", "--no-textconv", "-z", commit.Parents[0], commit.Commit, "--"], ct, max: 4 << 20);
            if (!diff.Ok || diff.Truncated) return "Git couldn't list what the result changed" + (diff.Truncated ? ": it's too much to check." : ": " + diff.Error.Trim());
            var parts = diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length % 2 != 0) return "Git's list of what the result changed couldn't be read, so it isn't taken.";
            for (var i = 0; i < parts.Length; i += 2)
            {
                if (parts[i].Split(' ') is not [[':', .. var was], var @is, _, _, _]) return "Git's list of what the result changed couldn't be read, so it isn't taken.";
                changed.Add(parts[i + 1]);
                if (was == "160000" || @is == "160000") modules.Add(parts[i + 1]);
                else if (@is == "120000") links.Add(parts[i + 1]);
                // May be run where it might not before, or the other way about: also a new file that may be run.
            }
        }
        static string Some(IReadOnlyList<string> paths) => $"{string.Join(", ", paths.Take(10))}{(paths.Count > 10 ? "…" : "")}";
        if (modules.Count > 0)
            return $"The result changes which commit of another repository is used ({Some(modules)}). No task changes that, whatever it may change: what is brought in that way is nothing anyone here looked at.";
        if (links.Count > 0)
            return $"The result makes or changes a link ({Some(links)}). A link is a file that stands for another place, which what the task may change says nothing of, so no task makes one.";
        var kept = changed.Where(p => Protected(p)).ToList();
        if (kept.Count > 0)
            return $"The result changes {kept.Count} file{(kept.Count == 1 ? "" : "s")} that no task changes ({Some(kept)}): what runs in CI, who owns what and what tells git how to treat files are a person's to change, whatever a task was allowed.";
        var outside = changed.Where(p => !CandidateBuilder.Within(p, scope)).ToList();
        if (outside.Count == 0)
        {
            // Inside what may be changed, two things still have to be named by the file itself, never only by a folder it lies in.
            var runnable = modes.Where(p => !scope.Contains(p, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
            if (runnable.Count > 0)
                return $"The result changes whether {Some(runnable)} may be run as a program. That is taken only where what the task may change names the file itself, not a folder it lies in.";
            var built = changed.Where(p => PullRequestProtected.Build(p) && !scope.Contains(p, StringComparer.Ordinal)).ToList();
            if (built.Count > 0)
                return $"The result changes {built.Count} file{(built.Count == 1 ? "" : "s")} a build or its dependencies are read from ({Some(built)}). Such a file is changed only where what the task may change names the file itself, not a folder it lies in.";
            return null;
        }
        var cased = outside.FirstOrDefault(p => CandidateBuilder.Within(p, scope, StringComparison.OrdinalIgnoreCase));
        return $"The result changes {outside.Count} file{(outside.Count == 1 ? "" : "s")} outside what the task may change ({string.Join(", ", scope)}): {Some(outside)}"
            + (cased == null ? "" : $" Paths are compared exactly as Git names them, capitals included: {cased} is not under a scope that is written in another case.");
    }

    // ---------------------------------------------------------------- what the repository's attributes may not decide

    /// <summary>
    /// The tree with nothing in it, which git is told to read attributes from wherever files are merged or written
    /// here: then no .gitattributes of the working folder, of the index or of a commit says how, and no merge driver
    /// or filter they name is started. Null when git can't say.
    /// </summary>
    internal static async Task<string?> EmptyTreeAsync(PullRequestHeadsOptions options, string repo, CancellationToken ct = default) =>
        await Git(options, repo, ["hash-object", "-t", "tree", "--stdin"], ct, stdin: "") is { Ok: true } made && GitIds.Full(made.Text.Trim()) ? made.Text.Trim() : null;

    /// <summary>
    /// The lines of the repository's own attributes file (info/attributes in its folder) that say anything: the one
    /// place attributes are read from that is in no commit and that git can't be told to leave out. Null when it
    /// can't be read.
    /// </summary>
    internal static async Task<IReadOnlyList<string>?> OwnAttributesAsync(PullRequestHeadsOptions options, string repo, CancellationToken ct = default)
    {
        var at = await Git(options, repo, ["rev-parse", "--path-format=absolute", "--git-path", "info/attributes"], ct);
        if (!at.Ok || at.Text.Trim().Length == 0) return null;
        try
        {
            return File.Exists(at.Text.Trim()) ? [.. File.ReadLines(at.Text.Trim()).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#')] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>What git's attributes say of <paramref name="paths"/> as <paramref name="source"/> (a commit) has them committed, for the attributes named; null when git can't say.</summary>
    internal static async Task<IReadOnlyList<(string Path, string Attribute, string Value)>?> AttributesAsync(PullRequestHeadsOptions options, string repo, string source, IReadOnlyCollection<string> paths, string[] attributes, CancellationToken ct = default)
    {
        if (paths.Count == 0) return [];
        var asked = await Git(options, repo, ["--attr-source=" + source, "check-attr", "-z", "--stdin", .. attributes], ct, max: 8 << 20, stdin: string.Concat(paths.Select(p => p + "\0")));
        if (!asked.Ok || asked.Truncated) return null;
        var parts = asked.Text.Split('\0');
        var said = new List<(string, string, string)>();
        for (var i = 0; i + 2 < parts.Length; i += 3) said.Add((parts[i], parts[i + 1], parts[i + 2]));
        return said;
    }

    /// <summary>Whether the attribute "merge" with <paramref name="value"/> leaves a file to git's own way with text or with binaries, and to nothing else.</summary>
    private static bool PlainMerge(string value) => value is "unspecified" or "set" or "unset" or "text" or "binary";

    /// <summary>
    /// What stands in the way of merging <paramref name="ours"/> and <paramref name="theirs"/> by git's own rules
    /// alone, looked at before anything is merged. The merge itself is run with no attributes at all, so no driver
    /// can be started; this says where the attributes that are committed, or the repository's own, would have made
    /// git do something else, which is then a person's to see and not silently different here.
    /// </summary>
    /// <returns>A problem when it can't be looked at; else the paths both sides changed whose merging a committed attribute hands to something else, and whether the repository's own attributes file says anything of merging.</returns>
    internal static async Task<(string? Problem, IReadOnlyList<string> Custom, bool OwnFile)> MergeAttributesAsync(PullRequestHeadsOptions options, string repo, string ours, string theirs, string? common, CancellationToken ct = default)
    {
        if (await OwnAttributesAsync(options, repo, ct) is not { } own) return ("The repository's own attributes file couldn't be read, so nothing is merged.", [], false);
        if (own.Any(l => l.Contains("merge", StringComparison.OrdinalIgnoreCase))) return (null, [], true);
        if (common == null) return (null, [], false);
        var both = new List<HashSet<string>>();
        foreach (var side in new[] { ours, theirs })
        {
            var diff = await Git(options, repo, ["diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--name-only", "-z", common, side, "--"], ct, max: 8 << 20);
            if (!diff.Ok || diff.Truncated) return ("Git couldn't list what each side changed, so nothing is merged.", [], false);
            both.Add(diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal));
        }
        both[0].IntersectWith(both[1]);
        var custom = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var side in new[] { ours, theirs })
        {
            if (await AttributesAsync(options, repo, side, both[0], ["merge"], ct) is not { } said) return ("Git couldn't say how the repository's attributes would have these files merged, so nothing is merged.", [], false);
            custom.UnionWith(said.Where(a => !PlainMerge(a.Value)).Select(a => a.Path));
        }
        return (null, [.. custom], false);
    }

    /// <summary>Whether the blob <paramref name="blob"/> is a Git LFS pointer: a small text that stands for a file kept elsewhere.</summary>
    internal static async Task<bool> LfsPointerAsync(PullRequestHeadsOptions options, string repo, string blob, CancellationToken ct = default) =>
        await Git(options, repo, ["cat-file", "blob", blob], ct, max: 1024) is { Ok: true, Truncated: false } text && text.Text.StartsWith("version https://git-lfs.github.com/spec/", StringComparison.Ordinal);

    // ---------------------------------------------------------------- what a conflict marker is

    /// <summary>
    /// Whether <paramref name="line"/> has the form of a conflict marker of any size: three or more of "&lt;", "&gt;"
    /// or "|" at its start and then a space or its end, or three or more "=" and nothing else.
    /// </summary>
    internal static bool MarkerForm(string line) => MarkerRun(line) is var n && n >= 3 && (n == line.TrimEnd('\r').Length || line[0] != '=' && line[n] == ' ');

    /// <summary>How many of the same marker character <paramref name="line"/> begins with; 0 when it begins with none.</summary>
    private static int MarkerRun(string line)
    {
        line = line.TrimEnd('\r');
        if (line.Length == 0 || line[0] is not ('<' or '=' or '>' or '|')) return 0;
        var n = 0;
        while (n < line.Length && line[n] == line[0]) n++;
        return n;
    }

    /// <summary>
    /// Whether <paramref name="text"/>, proposed for a file both sides changed, has a line in the form of a conflict
    /// marker that is not the file's own; null when it can't be told. Counting such lines is not enough (a title's
    /// underline dropped and a separator left make the same count), so each is placed: git merges the three inputs
    /// once more with markers longer than any line of theirs begins with, which says exactly which lines both
    /// sides agree on and which regions are in conflict. The proposal is laid against that: the lines before the
    /// first region and after the last are matched one by one, the agreed lines between regions are looked for in
    /// order, and what lies between two matches is what was made of a region. There, a marker-form line is the
    /// file's own only as often as one side of that very region has it. Where agreed lines can't be found again
    /// (the proposal changed text nobody was in conflict about), what is left is held to the regions that are left
    /// and to nothing else: a marker-form line there that no region has is refused, which is on the safe side.
    /// <para>
    /// Chosen over matching each marker-form line to an input by a longest common subsequence, because where a line
    /// occurs twice such a match is not unique and can pair a leftover separator with the underline that was dropped.
    /// </para>
    /// </summary>
    internal static async Task<bool?> MarkersLeftAsync(PullRequestHeadsOptions options, string repo, string? before, string ours, string theirs, string text, CancellationToken ct = default)
    {
        static string[] Lines(string of) => [.. of.Split('\n').Select(l => l.TrimEnd('\r'))];
        async Task<string?> TextAsync(string blob) => await Git(options, repo, ["cat-file", "blob", blob], ct, max: 8 << 20) is { Ok: true, Truncated: false } read ? read.Text : null;
        if (before == null)
        {
            var none = await Git(options, repo, ["hash-object", "-w", "-t", "blob", "--stdin"], ct, stdin: "");
            if (!none.Ok || !GitIds.Full(none.Text.Trim())) return null;
            before = none.Text.Trim();
        }
        if (await TextAsync(before) is not { } beforeText || await TextAsync(ours) is not { } oursText || await TextAsync(theirs) is not { } theirsText) return null;
        var proposal = Lines(text);
        static Dictionary<string, int> Counted(string of) => Lines(of).Where(MarkerForm).GroupBy(l => l, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var had = new[] { Counted(oursText), Counted(theirsText), Counted(beforeText) };
        if (!ct.IsCancellationRequested) return Counted(text).Any(m => m.Value > had.Max(h => h.GetValueOrDefault(m.Key)));
        if (!proposal.Any(MarkerForm)) return false;
        var size = Math.Max(7, 1 + new[] { beforeText, oursText, theirsText }.SelectMany(Lines).Select(MarkerRun).DefaultIfEmpty(0).Max());
        if (size > 1000) return null;
        var merged = await Git(options, repo, ["merge-file", "-p", "--object-id", "--marker-size=" + size, "-L", "a", "-L", "b", "-L", "c", ours, before, theirs], ct, max: 24 << 20);
        if (merged.ExitCode is < 0 or > 127 || merged.Truncated) return null;

        // What git says both agree on, and between those the regions with what each side has there.
        var (agreed, regions) = (new List<List<string>> { new() }, new List<(List<string> Ours, List<string> Theirs)>());
        var part = 0;   // 0 agreed, 1 the target's side of a region, 2 what both began with, 3 the candidate's side
        foreach (var line in Lines(merged.Text))
        {
            var mark = MarkerRun(line) == size ? line[0] : ' ';
            if (part == 0 && mark == '<') { regions.Add((new(), new())); part = 1; }
            else if (part == 1 && mark == '|') part = 2;
            else if (part is 1 or 2 && mark == '=' && line.Length == size) part = 3;
            else if (part == 3 && mark == '>') { agreed.Add(new()); part = 0; }
            else if (part == 0) agreed[^1].Add(line);
            else if (part == 1) regions[^1].Ours.Add(line);
            else if (part == 3) regions[^1].Theirs.Add(line);
        }
        if (part != 0) return null;
        // No region of git's (the conflict is of another kind than two texts): the whole of each side is one.
        if (regions.Count == 0) (agreed, regions) = ([new(), new()], [([.. Lines(oursText)], [.. Lines(theirsText)])]);

        bool Beyond(IEnumerable<string> made, IEnumerable<(List<string> Ours, List<string> Theirs)> of)
        {
            static Dictionary<string, int> Marks(IEnumerable<string> lines) => lines.Where(MarkerForm).GroupBy(l => l, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var may = of.Select(r => (Ours: Marks(r.Ours), Theirs: Marks(r.Theirs))).ToList();
            return Marks(made).Any(m => m.Value > may.Sum(r => Math.Max(r.Ours.GetValueOrDefault(m.Key), r.Theirs.GetValueOrDefault(m.Key))));
        }
        var (first, last) = (agreed[0], agreed[^1]);
        var head = 0;
        while (head < first.Count && head < proposal.Length && proposal[head] == first[head]) head++;
        var tail = 0;
        while (tail < last.Count && tail < proposal.Length - head && proposal[^(tail + 1)] == last[^(tail + 1)]) tail++;
        var middle = proposal[head..(proposal.Length - tail)];
        var at = 0;
        for (var i = 0; i < regions.Count - 1; i++)
        {
            var block = agreed[i + 1];
            var found = -1;
            for (var j = at; found < 0 && j + block.Count <= middle.Length; j++)
                if (middle.AsSpan(j, block.Count).SequenceEqual(block.ToArray())) found = j;
            // Not found again: everything from here on is held to the regions from here on, together.
            if (found < 0) return Beyond(middle[at..], regions.Skip(i));
            if (Beyond(middle[at..found], [regions[i]])) return true;
            at = found + block.Count;
        }
        return Beyond(middle[at..], [regions[^1]]);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blank();

    /// <summary>A text with what doesn't change what it says taken out: how its lines end, blanks at the ends of lines, runs of blanks, and empty lines.</summary>
    internal static string Normal(string text) =>
        string.Join("\n", text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => Blank().Replace(l, " ").Trim()).Where(l => l.Length > 0));
}
