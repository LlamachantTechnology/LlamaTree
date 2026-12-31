using System.Text;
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

    /// <summary>
    /// Whether <paramref name="path"/> is one no task changes or settles: by the one list, with what the person
    /// named for the project (<paramref name="options"/>), or by what was granted. Held without regard to case: a
    /// file that is protected is protected however it is spelled.
    /// </summary>
    public static bool Protected(string path, ResolutionGrant? grant = null, PullRequestHeadsOptions? options = null) =>
        PullRequestProtected.Ci(path, options?.Project)
        || grant?.Protected is { Count: > 0 } said && CandidateBuilder.Within(path, said, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Why a person has to look at a conflict of <paramref name="kind"/> in <paramref name="path"/>
    /// (<see cref="HumanReview"/>); none when a task may settle it under <paramref name="grant"/>.
    /// </summary>
    /// <param name="found">What was found of the path itself when the conflict was read (<see cref="ConflictPath.Found"/>).</param>
    public static IReadOnlyList<string> Reasons(string path, string kind, ResolutionGrant? grant, IReadOnlyList<string>? found = null, PullRequestHeadsOptions? options = null)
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
        if (Protected(path, grant, options)) why.Add(HumanReview.Protected);
        why.AddRange(found ?? []);
        // A grant of no files is a grant of nothing: never "anywhere".
        if (grant is not { Scope.Count: > 0 }) why.Add(HumanReview.NoGrant);
        else if (!CandidateBuilder.Within(path, grant.Scope)) why.Add(HumanReview.OutsideScope);
        return [.. why.Distinct(StringComparer.Ordinal)];
    }

    // ---------------------------------------------------------------- what a candidate's history may be

    /// <summary>
    /// Brings into <paramref name="store"/> what a judgment of the difference between the trees
    /// <paramref name="from"/> and <paramref name="to"/> reads, each object held to its id and written there from
    /// the bytes that were hashed (<see cref="PullRequestHeads.TrueStore"/>): the two trees and every folder in
    /// which they differ, on either side, and with <paramref name="files"/> every file in which they differ too.
    /// Null when that is done and git, started in the store, lists the difference from what is there; else why
    /// nothing is decided.
    /// <para>
    /// What to bring is asked of git in the person's repository, and that answer decides nothing: it only says
    /// which objects to read. Git in the store is then asked the same, where it can read nothing but what was
    /// hashed. Where the first answer came from other bytes than were hashed (a folder kept twice, once truly
    /// and once not), the second needs a folder that is not in the store, git fails, and it is refused. Whoever
    /// judges then asks git in the store, never in the person's repository. A submodule's commit is another
    /// repository's and is not read.
    /// </para>
    /// </summary>
    internal static async Task<string?> BringDifferenceAsync(PullRequestHeadsOptions options, string repo, PullRequestHeads.TrueStore store, string from, string to, bool files, CancellationToken ct)
    {
        const string Twice = "A folder or a file of the candidate is kept in this repository in more than one copy, and one of them is not what its id says: what git lists from the copies that are true is not what it lists from the repository as it is. "
            + "What is sent would not be what is looked at here, so nothing is decided by it. (git fsck --full says which.)";
        if ((await store.TakeAsync(options, repo, [from, to], ct)).Problem is { } top) return top;
        if (from == to) return null;
        string[] list = ["diff-tree", "-r", "-t", "--raw", "--no-abbrev", "--no-renames", "--ignore-submodules=none", "-z", from, to, "--"];
        // The objects a listing names: the folders (and the files) on either side of each line. Null when it can't be read.
        HashSet<string>? Named(GitResult raw)
        {
            if (!raw.Ok || raw.Truncated) return null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in raw.Text.Split('\0'))
            {
                if (!entry.StartsWith(':') || entry.Split(' ') is not [var was, var now, var before, var after, _]) continue;
                if (was != ":160000" && (files || was == ":040000") && GitIds.Full(before) && before.Trim('0').Length > 0) ids.Add(before);
                if (now != "160000" && (files || now == "040000") && GitIds.Full(after) && after.Trim('0').Length > 0) ids.Add(after);
            }
            return ids;
        }
        if (Named(await Git(options, repo, list, ct, max: 8 << 20)) is not { } wanted) return "Git couldn't list what the candidate changes so that each folder and file of it could be held to its id, so it isn't taken.";
        if ((await store.TakeAsync(options, repo, wanted, ct)).Problem is { } untrue) return untrue;
        return Named(await store.GitAsync(options, list, ct, max: 8 << 20)) is { } again && again.SetEquals(wanted) ? null : Twice;
    }

    /// <summary>Who a commit's own bytes say committed it: the name and the address, as they are written there; null when they aren't a commit's.</summary>
    private static (string Name, string Address)? Committer((string Type, byte[] Bytes) commit)
    {
        if (commit.Type != "commit") return null;
        foreach (var line in Encoding.UTF8.GetString(commit.Bytes).Split("\n\n", 2)[0].Split('\n'))
            if (line.StartsWith("committer ", StringComparison.Ordinal) && line.LastIndexOf('<') is var open and > 10 && line.IndexOf('>', open) is var close and > 0)
                return (line[10..open].TrimEnd(), line[(open + 1)..close]);
        return null;
    }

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

        // Every commit this goes by is read as its own bytes, each held to its id; and so is every folder and file in which the candidate differs from the head.
        var (commits, untrue) = await PullRequestHeads.TrueObjectsAsync(options, repo, [head, candidate, .. chain.Select(c => c.Commit)], ct);
        if (commits == null) return No(untrue!);
        foreach (var link in chain)
            if (PullRequestHeads.Header(commits[link.Commit]) is not { } own || !own.Parents.SequenceEqual(link.Parents))
                return No($"What git says {GitIds.Short(link.Commit)} is built on is not what the commit itself says, so the candidate isn't taken. (A file beside the repository's objects says otherwise; git fsck --full and git commit-graph verify say more.)");
        if (PullRequestHeads.Header(commits[head]) is not { } headIs || PullRequestHeads.Header(commits[candidate]) is not { } candidateIs) return No("The head or the candidate is not a commit, so the candidate isn't taken.");
        var (store, unmade) = await PullRequestHeads.StoreAsync(options, repo, ct);
        if (store == null) return No(unmade!);
        using (store)
            if (await BringDifferenceAsync(options, repo, store, headIs.Tree, candidateIs.Tree, files: true, ct) is { } differs) return No(differs);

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
                // Who committed it, from the commit's own bytes as they were held to its id above.
                approved = parents.Count == 2 && record != null && pinned && Committer(commits[commit]) is var (name, address)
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

        // What each commit says of itself, from its own bytes as they were held to its id above.
        if (chain.Any(c => Encoding.UTF8.GetString(commits[c.Commit].Bytes).Split("\n\n", 2) is [_, var message] && message.Contains(Marker, StringComparison.Ordinal)))
            return No("The candidate is, or holds, a commit that says of itself that it was made to be tested. A commit made to be tested is never published: only a candidate is.");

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
    /// say to ignore of submodules) and a link that is made or pointed somewhere else. A path whose name a checkout
    /// on Windows or macOS would write onto another file (<see cref="PullRequestProtected.Disguised"/>) is refused
    /// whatever the scope, and said as that. Inside the scope, a file that is changed only where it is named
    /// (<see cref="PullRequestProtected.Build"/>) and a change of whether a file may be run are taken only where
    /// the scope names that very file, by its exact path; that holds for a file the change creates as well. What
    /// the person named for the project (<see cref="PullRequestHeadsOptions.Project"/>) is asked with both.
    /// <para>
    /// Every commit of the chain, the commit each is made on and every folder in which the two differ is read as
    /// its bytes, held to its id, and judged from those bytes (<see cref="BringDifferenceAsync"/>): also the
    /// folders of a commit in the middle, which the difference between the head and the candidate doesn't show.
    /// </para>
    /// </summary>
    internal static async Task<string?> ScopeProblemAsync(PullRequestHeadsOptions options, string repo, IReadOnlyList<ChainCommit> chain, IReadOnlyList<string> scope, CancellationToken ct = default)
    {
        if (scope.Count == 0 || scope.Any(string.IsNullOrWhiteSpace)) return "No files were named that the result may change. A result is taken only within what was named: none named is none allowed, never anywhere.";
        var changed = new SortedSet<string>(StringComparer.Ordinal);
        var (modules, links, modes) = (new List<string>(), new List<string>(), new List<string>());
        (string Added, string Other)? twin = null;
        // What each commit changes is listed by git in a store that holds only what was held to its id here: the
        // commit, the one it is made on, and every folder in which the two differ. Nothing else can be read there.
        using var store = chain.Any(c => c.Parents.Count == 1) ? (await PullRequestHeads.StoreAsync(options, repo, ct)).Store : null;
        foreach (var commit in chain.Where(c => c.Parents.Count == 1))
        {
            if (store == null) return "A store of LlamaTree's own to judge what the result changes in couldn't be made, so it isn't taken.";
            var (ends, untrue) = await store.TakeAsync(options, repo, [commit.Parents[0], commit.Commit], ct);
            if (ends == null) return untrue;
            if (PullRequestHeads.Header(ends[commit.Commit]) is not { } own || !own.Parents.SequenceEqual(commit.Parents) || PullRequestHeads.Header(ends[commit.Parents[0]]) is not { } below)
                return $"What {GitIds.Short(commit.Commit)} is built on is not what the commit itself says, so what it changes isn't judged.";
            if (await BringDifferenceAsync(options, repo, store, below.Tree, own.Tree, files: false, ct) is { } differs) return differs;
            // Both names of a rename count: it changes the place it left as well. With what each was and is (a
            // file, a link, another repository's commit), which the names alone don't say.
            var diff = await store.GitAsync(options, ["diff-tree", "-r", "--raw", "--no-abbrev", "--no-renames", "--no-ext-diff", "--no-textconv", "--ignore-submodules=none", "-z", below.Tree, own.Tree, "--"], ct, max: 4 << 20);
            if (!diff.Ok || diff.Truncated) return "Git couldn't list what the result changed" + (diff.Truncated ? ": it's too much to check." : ": " + diff.Error.Trim());
            var parts = diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length % 2 != 0) return "Git's list of what the result changed couldn't be read, so it isn't taken.";
            for (var i = 0; i < parts.Length; i += 2)
            {
                if (parts[i].Split(' ') is not [[':', .. var was], var @is, _, _, _]) return "Git's list of what the result changed couldn't be read, so it isn't taken.";
                changed.Add(parts[i + 1]);
                // A name that is new here, beside one that differs from it only by case.
                if (was == "000000" && twin == null) twin = Twin(store, own.Tree, parts[i + 1]);
                if (was == "160000" || @is == "160000") modules.Add(parts[i + 1]);
                // A link that is made, pointed elsewhere, or replaced by a file: what was there is looked at too.
                else if (@is == "120000" || was == "120000" && @is != "000000") links.Add(parts[i + 1]);
                // May be run where it might not before, or the other way about: also a new file that may be run.
                else if (was != @is && (was == "100755" || @is == "100755") && @is != "000000") modes.Add(parts[i + 1]);
            }
        }
        static string Some(IReadOnlyList<string> paths) => $"{string.Join(", ", paths.Take(10).Select(Named))}{(paths.Count > 10 ? "…" : "")}";
        if (modules.Count > 0)
            return $"The result changes which commit of another repository is used ({Some(modules)}). No task changes that, whatever it may change: what is brought in that way is nothing anyone here looked at.";
        if (links.Count > 0)
            return $"The result makes or changes a link, or puts a file where a link was ({Some(links)}). A link is a file that stands for another place, which what the task may change says nothing of, so no task makes one or takes one's place.";
        var disguised = changed.Where(p => PullRequestProtected.DisguisedFor(p, options.Project) != null).ToList();
        if (disguised.Count > 0)
            return $"The result changes {disguised.Count} file{(disguised.Count == 1 ? "" : "s")} under a name that a checkout on Windows or macOS would write onto another file ({Some(disguised)}): {PullRequestProtected.Disguised(disguised[0])}. Where such a name is an ordinary file of the project's, the person names its very path as one in the project's list of ordinary files. No task changes a file by such a name, whatever it may change: what it really changes can't be told from the name.";
        var kept = changed.Where(p => Protected(p, null, options)).ToList();
        if (kept.Count > 0)
            return $"The result changes {kept.Count} file{(kept.Count == 1 ? "" : "s")} that no task changes ({Some(kept)}): what runs in CI, who owns what and what tells git how to treat files are a person's to change, whatever a task was allowed."
                + (kept.FirstOrDefault(PullRequestProtected.Instructions) is { } read
                    ? $" {read} has a name that an AI tool reads as its instructions when it works in that folder, on a volume that ignores capitals too, whatever the file was meant to be: a person makes that change themselves, and no list of the project's lifts it."
                    : "");
        // After what is never changed, which is said first where both hold.
        if (twin is var (added, other))
            return $"The result adds {Quoted(added)} where there is {Quoted(other)} as well. The two names differ only in capitals, or in letters and marks that a checkout on Windows or macOS takes for the same, so there one is written onto the other, "
                + "and which of the two a person or a build then reads can't be told. No task adds such a name, whatever it may change: a person renames one of them.";
        var outside = changed.Where(p => !CandidateBuilder.Within(p, scope)).ToList();
        if (outside.Count == 0)
        {
            // Inside what may be changed, two things still have to be named by the file itself, never only by a folder it lies in.
            var runnable = modes.Where(p => !scope.Contains(p, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
            if (runnable.Count > 0)
                return $"The result changes whether {Some(runnable)} may be run as a program. That is taken only where what the task may change names the file itself, not a folder it lies in.";
            var built = changed.Where(p => PullRequestProtected.Build(p, options.Project) && !scope.Contains(p, StringComparer.Ordinal)).ToList();
            if (built.Count > 0)
                return $"The result changes {built.Count} file{(built.Count == 1 ? "" : "s")} of a kind that is changed only where it is named: what a build or its dependencies are read from, what says how files are ignored or formatted, or what was named so for this project ({Some(built)}). Such a file is changed only where what the task may change names the file itself, not a folder it lies in.";
            return null;
        }
        var cased = outside.FirstOrDefault(p => CandidateBuilder.Within(p, scope, StringComparison.OrdinalIgnoreCase));
        return $"The result changes {outside.Count} file{(outside.Count == 1 ? "" : "s")} outside what the task may change ({string.Join(", ", scope)}): {Some(outside)}"
            + (cased == null ? "" : $" Paths are compared exactly as Git names them, capitals included: {cased} is not under a scope that is written in another case.");
    }

    /// <summary>A path for a sentence: as it is, but that a character that isn't seen is written as its number.</summary>
    private static string Quoted(string path) =>
        "\"" + string.Concat(path.EnumerateRunes().Select(rune => Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
            or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator or System.Globalization.UnicodeCategory.Surrogate ? $"\\u{rune.Value:X4}" : rune.ToString())) + "\"";

    /// <summary>
    /// The name beside <paramref name="path"/> that differs from it only by case, in the tree
    /// <paramref name="root"/> as the store holds it: at each folder on the way to the path, another entry of the
    /// same folder whose name is the same once a letter and its mark are one character, letters are folded as a
    /// checkout folds them (<see cref="PullRequestProtected.Fold"/>) and capitals are disregarded. On Windows and
    /// macOS one of the two is written onto the other. Every folder on the way to a path that was added differs
    /// from what was there, so it is in the store, read from the bytes that were held to its id; where one is
    /// not, nothing is said here (git's own listing in the store has failed before). Null when there is none.
    /// </summary>
    private static (string Added, string Other)? Twin(PullRequestHeads.TrueStore store, string root, string path)
    {
        static string Key(string name) => PullRequestProtected.Fold(name).ToUpperInvariant();
        var (tree, prefix) = (root, "");
        foreach (var part in path.Split('/'))
        {
            if (store.Held(tree) is not { Type: "tree" } folder) return null;
            string? next = null;
            (string, string)? found = null;
            var (bytes, at, id) = (folder.Bytes, 0, root.Length / 2);
            while (at < bytes.Length)
            {
                var (blank, end) = (Array.IndexOf(bytes, (byte)' ', at), -1);
                if (blank < 0 || (end = Array.IndexOf(bytes, (byte)0, blank)) < 0 || end + id >= bytes.Length) return null;
                var name = Encoding.UTF8.GetString(bytes, blank + 1, end - blank - 1);
                if (name == part) next = Convert.ToHexStringLower(bytes, end + 1, id);
                else if (found == null && Key(name) == Key(part)) found = (prefix + part, prefix + name);
                at = end + 1 + id;
            }
            if (found != null) return found;
            if (next == null) return null;
            (tree, prefix) = (next, prefix + part + "/");
        }
        return null;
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
    /// <returns>A problem when it can't be looked at; else the paths both sides changed whose merging a committed attribute hands to something else, and whether the repository's own attributes file says anything at all (not only of merging: what it says of the size of a conflict's marks, or of what is text, changes what git makes of a merge and what is judged of it, and git can't be told to leave that file out).</returns>
    internal static async Task<(string? Problem, IReadOnlyList<string> Custom, bool OwnFile)> MergeAttributesAsync(PullRequestHeadsOptions options, string repo, string ours, string theirs, string? common, CancellationToken ct = default)
    {
        if (await OwnAttributesAsync(options, repo, ct) is not { } own) return ("The repository's own attributes file couldn't be read, so nothing is merged.", [], false);
        if (own.Count > 0) return (null, [], true);
        if (common == null) return (null, [], false);
        var both = new List<HashSet<string>>();
        foreach (var side in new[] { ours, theirs })
        {
            var diff = await Git(options, repo, ["diff-tree", "-r", "--no-commit-id", "--no-ext-diff", "--no-textconv", "--ignore-submodules=none", "--no-renames", "--name-only", "-z", common, side, "--"], ct, max: 8 << 20);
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

    /// <summary>What <see cref="MarkersAsync"/> says of a proposed text.</summary>
    internal static class MarkerVerdict
    {
        /// <summary>No line of it is a mark left. Or: a line looks like one where git would have written one, and nothing of the file's own is like it there. Or: one looks like one and the file's own text has a line like it at that very place, so it can't be told. Or: one line alone is in a marker's form, of a size git doesn't write here, in a file that has no line of that kind. Or: this git is too old to place the marks. Or: it couldn't be told for another reason.</summary>
        public const string None = "none", Left = "left", Unclear = "unclear", Lone = "lone", OldGit = "oldGit", Unknown = "unknown";
    }

    /// <summary>The oldest git that can place a conflict's marks: <c>git merge-file --object-id</c> came with it.</summary>
    internal static readonly Version MarkersNeed = new(2, 43);

    /// <summary>
    /// Whether <paramref name="line"/> has the form of a conflict marker of any size: three or more of "&lt;", "&gt;"
    /// or "|" at its start and then a blank, a tab or its end, or three or more "=" and nothing else but blanks and
    /// tabs after them. Having the form does not make a line a suspect: see <see cref="MarkersAsync"/>.
    /// </summary>
    internal static bool MarkerForm(string line) => Mark(line) != null;

    /// <summary>Which marker character <paramref name="line"/> is of and how many, when it has the form of a marker; else null.</summary>
    private static (char Kind, int Size)? Mark(string line)
    {
        line = line.Trim('\r', ' ', '\t');
        var n = MarkerRun(line);
        if (n < 3) return null;
        return line[0] == '=' ? n == line.Length ? ('=', n) : null : n == line.Length || line[n] is ' ' or '\t' ? (line[0], n) : null;
    }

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
    /// Whether <paramref name="text"/>, proposed for a file both sides changed, may not be taken for what a line in
    /// the form of a conflict marker in it is: true where one was left or it can't be told
    /// (<see cref="MarkerVerdict.Left"/>, <see cref="MarkerVerdict.Unclear"/>, <see cref="MarkerVerdict.Lone"/>),
    /// false where none is, null when it couldn't be judged at all. The whole answer is <see cref="MarkersAsync"/>'s.
    /// </summary>
    internal static async Task<bool?> MarkersLeftAsync(PullRequestHeadsOptions options, string repo, string? before, string ours, string theirs, string text, CancellationToken ct = default) =>
        await MarkersAsync(options, repo, before, ours, theirs, text, ct) switch { MarkerVerdict.None => false, MarkerVerdict.Left or MarkerVerdict.Unclear or MarkerVerdict.Lone => true, _ => null };

    /// <summary>
    /// A file both sides changed as git lays it out when it merges the three inputs once more, with marks longer
    /// than any line of theirs begins with: in order, a line both sides agree on (what git merged by itself), or a
    /// region in conflict with what each side has there. Every line is as its bytes are, with how it ends (one
    /// character for one byte), so that two lines are equal only where their bytes are.
    /// </summary>
    internal sealed record ConflictLayout(IReadOnlyList<(string? Agreed, List<string> Ours, List<string> Theirs)> File, byte[] Before, byte[] Ours, byte[] Theirs)
    {
        /// <summary>Whether git found a region in conflict at all; where it found none, the conflict is of another kind than two texts.</summary>
        public bool Regions => File.Any(item => item.Agreed == null);
    }

    /// <summary>The lines of <paramref name="bytes"/>, each with how it ends, one character for one byte.</summary>
    internal static List<string> RawLines(byte[] bytes)
    {
        var (all, lines, from) = (Encoding.Latin1.GetString(bytes), new List<string>(), 0);
        while (from < all.Length)
        {
            var to = all.IndexOf('\n', from) is var at && at < 0 ? all.Length : at + 1;
            lines.Add(all[from..to]);
            from = to;
        }
        return lines;
    }

    /// <summary>A line of <see cref="RawLines"/> as text, without how it ends.</summary>
    internal static string Read(string raw) => Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(raw)).TrimEnd('\n', '\r');

    /// <summary>
    /// The layout of one file in conflict (<see cref="ConflictLayout"/>), or why there is none
    /// (<see cref="MarkerVerdict.OldGit"/>: it needs git <see cref="MarkersNeed"/>; <see cref="MarkerVerdict.Unknown"/>).
    /// Git is asked to compare as it does when it merges commits (the "histogram" way) where it can be told to, so
    /// that the regions are where the conflict's marks were written.
    /// </summary>
    internal static async Task<(string? Problem, ConflictLayout? Layout)> LayoutAsync(PullRequestHeadsOptions options, string repo, string? before, string ours, string theirs, CancellationToken ct = default)
    {
        async Task<byte[]?> BytesAsync(string blob) => await Git(options, repo, ["cat-file", "blob", blob], ct, max: 8 << 20) is { Ok: true, Truncated: false } read ? read.Output : null;
        if (await GitService.VersionAsync(ct) is not { } version) return (MarkerVerdict.Unknown, null);
        if (version < MarkersNeed) return (MarkerVerdict.OldGit, null);
        if (before == null)
        {
            var none = await Git(options, repo, ["hash-object", "-w", "-t", "blob", "--stdin"], ct, stdin: "");
            if (!none.Ok || !GitIds.Full(none.Text.Trim())) return (MarkerVerdict.Unknown, null);
            before = none.Text.Trim();
        }
        if (await BytesAsync(before) is not { } beforeBytes || await BytesAsync(ours) is not { } oursBytes || await BytesAsync(theirs) is not { } theirsBytes) return (MarkerVerdict.Unknown, null);
        var size = Math.Max(8, 1 + new[] { beforeBytes, oursBytes, theirsBytes }.SelectMany(RawLines).Select(MarkerRun).DefaultIfEmpty(0).Max());
        if (size > 1000) return (MarkerVerdict.Unknown, null);
        string[] rest = ["--object-id", "--marker-size=" + size, "-L", "a", "-L", "b", "-L", "c", ours, before, theirs];
        var merged = await Git(options, repo, ["merge-file", "-p", "--diff-algorithm=histogram", .. rest], ct, max: 24 << 20);
        // A git that has the one option and not the other (2.43): the way it compares by itself.
        if (merged.ExitCode == 129) merged = await Git(options, repo, ["merge-file", "-p", .. rest], ct, max: 24 << 20);
        if (merged.ExitCode == 129) return (MarkerVerdict.OldGit, null);
        if (merged.ExitCode is < 0 or > 127 || merged.Truncated) return (MarkerVerdict.Unknown, null);

        var file = new List<(string? Agreed, List<string> Ours, List<string> Theirs)>();
        var part = 0;   // 0 agreed, 1 the target's side of a region, 2 what both began with, 3 the candidate's side
        foreach (var line in RawLines(merged.Output))
        {
            var bare = line.TrimEnd('\n', '\r');
            var mark = MarkerRun(bare) == size ? bare[0] : ' ';
            if (part == 0 && mark == '<') { file.Add((null, new(), new())); part = 1; }
            else if (part == 1 && mark == '|') part = 2;
            else if (part is 1 or 2 && mark == '=' && bare.Length == size) part = 3;
            else if (part == 3 && mark == '>') part = 0;
            else if (part == 0) file.Add((line, new(), new()));
            else if (part == 1) file[^1].Ours.Add(line);
            else if (part == 3) file[^1].Theirs.Add(line);
        }
        return part != 0 ? (MarkerVerdict.Unknown, null) : (null, new ConflictLayout(file, beforeBytes, oursBytes, theirsBytes));
    }

    /// <summary>
    /// What is to be said of the lines of <paramref name="text"/>, proposed for a file both sides changed, that look
    /// like a conflict's marks (a <see cref="MarkerVerdict"/>). A line is looked at without the blanks and tabs at
    /// its start and its end: a mark that was indented is a mark.
    /// <para>
    /// Which lines are suspects. Git writes its marks seven long here (files are merged with no attributes, and
    /// nothing is merged while the repository's own attributes file says anything), so a line is a suspect when it
    /// is what git writes: seven "=" and nothing else, or seven "&lt;", "&gt;" or "|" and then a blank, a tab or
    /// the end. So is a longer run of "&lt;", "&gt;" or "|" in that form (marks of a size someone asked for), and
    /// any line in a marker's form where the proposal has a line of another marker character of the same length,
    /// as a whole set of marks of any size has.
    /// </para>
    /// <para>
    /// What is said of a suspect, wherever in the file it stands. Git merges the three inputs once more
    /// (<see cref="LayoutAsync"/>), which says which lines both sides agree on and where the regions in conflict
    /// are, each with what the two sides have there. A suspect line that occurs in the proposal more often than
    /// in the file's own text (the agreed lines, and for each region the side that has it more often) is a mark
    /// left (<see cref="MarkerVerdict.Left"/>): nothing of the file's own accounts for it. Then the proposal is
    /// laid against the layout by the agreed lines that can't be mistaken: those that are in no marker's form, are
    /// not blank, occur exactly once among the agreed lines, on no side of a region, and exactly once in the
    /// proposal, in the longest run that keeps their order. Between two such lines lies a stretch of the proposal
    /// and the stretch of the file it was made of, and each stretch is held to its own: a suspect there that
    /// occurs more often than the file's own lines of that very stretch do (its agreed lines, its regions' sides)
    /// is a mark left, whether the stretch has a region or none. So a whole set of marks, or one line git would
    /// write, moved next to a region or anywhere else is not passed because the file has a line like it somewhere.
    /// Where a stretch with a region does hold a line of the file's own that is what git would write (a title
    /// underlined with seven "="), the line kept can't be told from git's separator left with the underline
    /// dropped: that is <see cref="MarkerVerdict.Unclear"/>, a person's to look at and never passed. A mark of
    /// another size is the file's own as often as the one region of its stretch has it, and unclear where the
    /// stretch has several.
    /// </para>
    /// <para>
    /// Lines in a marker's form that are no suspects (three to six "&lt;", "&gt;" or "|", or "=" of any number
    /// but seven, with no other marker character of that length in the proposal) are counted by their character,
    /// whatever the size of each: as many lines of "&gt;" as the file's own text has (the agreed lines, and of
    /// each region the side that has more of them) are the file's own, so a title made longer with its underline
    /// passes, and so does one side's doctest kept. More of them than that, in a file with no such line or in a
    /// file of doctests or headings alike, is <see cref="MarkerVerdict.Lone"/>: one of them may be a mark that a
    /// tool with marks of another size left, and a person looks. That costs a look where a resolution adds a
    /// doctest line or a heading of its own, or keeps both sides' where each side added one: it can't be told
    /// from a mark left by what the line is.
    /// </para>
    /// <para>
    /// This needs git <see cref="MarkersNeed"/> (to merge three objects without a folder); on an older one the
    /// answer is <see cref="MarkerVerdict.OldGit"/>, asked only when the proposal has a line in a marker's form.
    /// </para>
    /// </summary>
    internal static async Task<string> MarkersAsync(PullRequestHeadsOptions options, string repo, string? before, string ours, string theirs, string text, CancellationToken ct = default)
    {
        // A text's lines without how they end; that the last line has an end or not makes no line.
        static List<string> Lines(string of)
        {
            var lines = of.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
            return lines;
        }
        static string Key(string line) => line.Trim('\r', ' ', '\t');

        var proposal = Lines(text);
        var kinds = proposal.Select(Mark).Where(m => m != null).Select(m => m!.Value).GroupBy(m => m.Size).ToDictionary(g => g.Key, g => g.Select(m => m.Kind).Distinct().Count());
        bool Suspect(string line) => Mark(line) is { } m && ((m.Kind == '=' ? m.Size == 7 : m.Size >= 7) || kinds.GetValueOrDefault(m.Size) > 1);
        bool Gits(string line) => Mark(line) is { Size: 7 };
        if (!proposal.Any(line => Mark(line) != null)) return MarkerVerdict.None;

        var (problem, layout) = await LayoutAsync(options, repo, before, ours, theirs, ct);
        if (layout == null) return problem ?? MarkerVerdict.Unknown;
        var file = layout.File.Select(item => (Agreed: item.Agreed == null ? null : Read(item.Agreed), Ours: item.Ours.Select(Read).ToList(), Theirs: item.Theirs.Select(Read).ToList())).ToList();
        var (oursLines, theirsLines) = (RawLines(layout.Ours).Select(Read).ToList(), RawLines(layout.Theirs).Select(Read).ToList());
        // No region of git's (the conflict is of another kind than two texts): the whole of each side is one.
        if (!layout.Regions) file = [(null, oursLines, theirsLines)];

        // How often the file's own text has a line: the agreed lines, and of each region the side that has it more often.
        static int Own(IEnumerable<(string? Agreed, List<string> Ours, List<string> Theirs)> of, string key) =>
            of.Sum(item => item.Agreed != null ? Key(item.Agreed) == key ? 1 : 0 : Math.Max(item.Ours.Count(l => Key(l) == key), item.Theirs.Count(l => Key(l) == key)));
        foreach (var suspects in proposal.Where(Suspect).GroupBy(Key, StringComparer.Ordinal))
            if (suspects.Count() > Own(file, suspects.Key)) return MarkerVerdict.Left;

        // The agreed lines that can't be mistaken, each with where it is in the file and in the proposal.
        static Dictionary<string, int> Once(IEnumerable<(string Line, int At)> lines) =>
            lines.GroupBy(l => l.Line, StringComparer.Ordinal).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().At, StringComparer.Ordinal);
        var sides = file.SelectMany(item => item.Ours.Concat(item.Theirs)).ToHashSet(StringComparer.Ordinal);
        var inFile = Once(file.Select((item, at) => (item.Agreed, at)).Where(l => l.Agreed != null && !string.IsNullOrWhiteSpace(l.Agreed) && Mark(l.Agreed) == null && !sides.Contains(l.Agreed)).Select(l => (l.Agreed!, l.at)));
        var inProposal = Once(proposal.Select((line, at) => (line, at)));
        var pairs = inProposal.Where(p => inFile.ContainsKey(p.Key)).Select(p => (Proposal: p.Value, File: inFile[p.Key])).OrderBy(p => p.Proposal).ToList();
        // The longest run of them that is in the file's order too.
        var (ends, back) = (new List<int>(), new int[pairs.Count]);
        for (var i = 0; i < pairs.Count; i++)
        {
            var (low, high) = (0, ends.Count);
            while (low < high)
            {
                var mid = (low + high) / 2;
                if (pairs[ends[mid]].File < pairs[i].File) low = mid + 1; else high = mid;
            }
            back[i] = low > 0 ? ends[low - 1] : -1;
            if (low == ends.Count) ends.Add(i); else ends[low] = i;
        }
        var anchors = new List<(int Proposal, int File)>();
        for (var i = ends.Count > 0 ? ends[^1] : -1; i >= 0; i = back[i]) anchors.Add(pairs[i]);
        anchors.Reverse();
        anchors.Add((proposal.Count, file.Count));

        var (verdict, fromProposal, fromFile) = (MarkerVerdict.None, 0, 0);
        foreach (var (toProposal, toFile) in anchors)
        {
            var made = proposal[fromProposal..toProposal];
            var of = file[fromFile..toFile];
            (fromProposal, fromFile) = (toProposal + 1, toFile + 1);
            // The file's own agreed lines at either end of the stretch, where the proposal has them unchanged.
            while (made.Count > 0 && of.Count > 0 && of[0].Agreed == made[0]) { made.RemoveAt(0); of.RemoveAt(0); }
            while (made.Count > 0 && of.Count > 0 && of[^1].Agreed == made[^1]) { made.RemoveAt(made.Count - 1); of.RemoveAt(of.Count - 1); }
            var regions = of.Count(item => item.Agreed == null);
            foreach (var suspects in made.Where(Suspect).GroupBy(Key, StringComparer.Ordinal))
            {
                if (suspects.Count() > Own(of, suspects.Key)) return MarkerVerdict.Left;
                if (regions > 0 && (Gits(suspects.Key) || regions > 1)) verdict = MarkerVerdict.Unclear;
            }
        }
        if (verdict != MarkerVerdict.None) return verdict;

        // Lines in a marker's form of one character, of whatever size: more of them than the file's own text has.
        static int OwnOf(IEnumerable<(string? Agreed, List<string> Ours, List<string> Theirs)> of, char kind) =>
            of.Sum(item => item.Agreed != null ? Mark(item.Agreed)?.Kind == kind ? 1 : 0 : Math.Max(item.Ours.Count(l => Mark(l)?.Kind == kind), item.Theirs.Count(l => Mark(l)?.Kind == kind)));
        foreach (var kind in proposal.Select(Mark).Where(m => m != null).GroupBy(m => m!.Value.Kind))
            if (kind.Count() > OwnOf(file, kind.Key)) return MarkerVerdict.Lone;
        return MarkerVerdict.None;
    }

    /// <summary>
    /// Why <paramref name="blob"/>, proposed for a file both sides changed, is more than a settling of the
    /// conflict: outside the regions in conflict it is not what git merged. Null when it is that, or when git
    /// found no region (a conflict of another kind than two texts, which is judged by its own rules).
    /// <para>
    /// Git merges the three inputs once more (<see cref="LayoutAsync"/>). The lines both sides agree on are what
    /// git merged by itself, each side's change that the other left alone among them. A proposal has to have
    /// them all, in order, each run of them between two regions unbroken, the first run at its very start and the
    /// last at its very end, byte for byte with how each line ends (so the end of the last line too). What it
    /// has between two runs is its settling of that region, and is not judged here. The diff that explains a
    /// proposal (against both sides at once) shows nothing where a proposal puts one side's line back, since the
    /// result is then that side's there: so such a change is refused, by its own reason, and not left to be seen.
    /// </para>
    /// <para>
    /// The places in conflict are the ones in the file git left when it merged the two commits
    /// (<paramref name="left"/>), and no others: git asked again about one file alone joins two places that have
    /// only lines without a letter or digit between them (a brace, a blank line), and the file git left is what
    /// says where one place ends (<see cref="AsLeft"/>). Where the two can't be laid beside each other (a mark of
    /// another size than seven, which an attribute can ask for; a line of the file's own in a mark's form where a
    /// mark stands), nothing is taken: a person looks.
    /// </para>
    /// <para>
    /// Two more things are what git merged and not the proposal's to change. Whether the file may be run, where
    /// one side changed that and the other left it: <paramref name="mode"/> is then what git left. And the whole
    /// text, where git marked no place in it (both sides added the same text, one of them as a file that may be
    /// run): the proposal is then the very file git left.
    /// </para>
    /// </summary>
    /// <param name="left">The tree git wrote with the conflicts marked in it.</param>
    /// <returns>
    /// Why, and which of <see cref="HumanReview"/> it is; both null when nothing is beyond the conflict, and then
    /// every place git marked, in order, with which side the proposal took there and what stands there now.
    /// </returns>
    internal static async Task<(string? Why, string? Review, string? Places)> SettledAsync(PullRequestHeadsOptions options, string repo, ConflictPath path, string mode, string blob, string? left, CancellationToken ct = default)
    {
        var entry = left == null ? default : await Git(options, repo, ["ls-tree", "-z", left, "--", path.Path], ct);
        if (entry is not { Ok: true } || entry.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries) is not [var line] || line.Split('\t', 2) is not [var info, var name] || name != path.Path
            || info.Split(' ') is not [var leftMode, "blob", var leftBlob])
            return ($"What git left at {Named(path.Path)} when it merged the two is not one file that can be read, so what the proposal changes beside the conflict can't be told: a person has to look.", HumanReview.Unexplained, null);
        // One side changed whether the file may be run and the other didn't: git merged that, and it is in what git left.
        if (path.Base != null && mode != leftMode)
            return ($"{Named(path.Path)} as proposed {(mode == "100755" ? "may be run" : "may not be run")}, and git merged the two sides to a file that {(leftMode == "100755" ? "may be run" : "may not be run")}: one side changed that and the other left it alone. "
                + "Settling a conflict changes only what is in conflict; dropping what one side did to the file beside it is a person's to decide.", HumanReview.BeyondConflict, null);
        var (problem, asked) = await LayoutAsync(options, repo, path.Base, path.Ours!, path.Theirs!, ct);
        ConflictLayout? layout = null;
        if (asked != null)
        {
            if (!asked.Regions && blob != leftBlob)
                return ($"Git marked no place in {Named(path.Path)}: the two sides have the same text there, and what is in conflict is something else (whether the file may be run, say). The proposal has another text than git merged. "
                    + "Settling a conflict changes only what is in conflict: a person has to look.", HumanReview.BeyondConflict, null);
            if (!asked.Regions) return (null, null, "");
            if (await Git(options, repo, ["cat-file", "blob", leftBlob], ct, max: 24 << 20) is not { Ok: true, Truncated: false } marked || (layout = AsLeft(asked, marked.Output)) == null)
                return ($"Where git marked the conflict in {Named(path.Path)} couldn't be laid beside what the two sides have there (a mark of another size than git writes by itself, or a line of the file's own in the form of a mark where a mark stands), "
                    + "so what the proposal changes outside the conflict can't be told: a person has to look.", HumanReview.Unexplained, null);
        }
        if (layout == null)
            return problem == MarkerVerdict.OldGit
                ? ($"Whether {Named(path.Path)} as proposed changes anything outside the conflict can't be told with this git: it needs git {MarkersNeed} or later (git merge-file --object-id). Update Git, or a person looks.", HumanReview.NewerGit, null)
                : ($"Whether {Named(path.Path)} as proposed changes anything outside the conflict couldn't be told.", HumanReview.Unexplained, null);
        if (await Git(options, repo, ["cat-file", "blob", blob], ct, max: 8 << 20) is not { Ok: true, Truncated: false } read) return ($"{Named(path.Path)} as proposed can't be read.", HumanReview.Unexplained, null);
        var proposal = RawLines(read.Output);

        // The runs of agreed lines, one before each region and one after the last; any of them may be empty.
        var runs = new List<List<string>> { new() };
        foreach (var item in layout.File)
            if (item.Agreed == null) runs.Add(new()); else runs[^1].Add(item.Agreed);
        var budget = 20_000_000L;
        bool At(List<string> run, int at)
        {
            if (at < 0 || at + run.Count > proposal.Count) return false;
            for (var i = 0; i < run.Count; i++)
            {
                budget--;
                if (!string.Equals(proposal[at + i], run[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }
        // Which lines of a run are not where they were: those the proposal doesn't have in order from where the run could begin.
        (string? Why, string? Review, string? Places) Not(List<string> run, int from, int to)
        {
            var (missing, at) = (new List<string>(), from);
            foreach (var line in run)
            {
                var found = at < Math.Min(proposal.Count, to) ? proposal.IndexOf(line, at, Math.Min(proposal.Count, to) - at) : -1;
                if (found < 0) missing.Add(line); else at = found + 1;
            }
            var (target, candidate) = (RawLines(layout.Ours), RawLines(layout.Theirs));
            string Told(string line)
            {
                var words = Visible(Read(line).Trim());
                var (inTarget, inCandidate) = (target.IndexOf(line), candidate.IndexOf(line));
                var where = inTarget >= 0 ? $"line {inTarget + 1} of the target's" : inCandidate >= 0 ? $"line {inCandidate + 1} of the candidate's" : "a line";
                var whose = inTarget >= 0 && inCandidate < 0 ? ", which the target changed and the candidate left alone" : inCandidate >= 0 && inTarget < 0 ? ", which the candidate changed and the target left alone" : "";
                return $"{where}{whose}: \"{(words.Length > 100 ? words[..100] + "…" : words)}\"";
            }
            var what = missing.Count > 0
                ? $"{missing.Count} line{(missing.Count == 1 ? "" : "s")} git merged there {(missing.Count == 1 ? "is" : "are")} not in it as merged ({string.Join("; ", missing.Take(5).Select(Told))}{(missing.Count > 5 ? "; …" : "")})"
                : $"something was put between lines git merged without a conflict, or at the file's start or end (near {Told(run.FirstOrDefault(l => l.Trim().Length > 0) ?? run[0])})";
            return ($"{Named(path.Path)} as proposed differs from what git merged outside the places in conflict: {what}. A line counts as changed where only how it ends differs. "
                + "Settling a conflict changes only what is in conflict; dropping or changing what one side did elsewhere in the file is a person's to decide.", HumanReview.BeyondConflict, null);
        }

        var (first, last) = (runs[0], runs[^1]);
        if (!At(first, 0)) return Not(first, 0, proposal.Count);
        if (proposal.Count < first.Count + last.Count || !At(last, proposal.Count - last.Count)) return Not(last, first.Count, proposal.Count);
        var (pos, limit) = (first.Count, proposal.Count - last.Count);
        // What the proposal has at each place git marked: what stands between the runs before and after it.
        var chosen = new List<List<string>>();
        foreach (var run in runs.Skip(1).SkipLast(1))
        {
            if (run.Count == 0) { chosen.Add([]); continue; }
            var found = -1;
            for (var at = pos; at + run.Count <= limit && budget > 0; at++)
                if (At(run, at)) { found = at; break; }
            if (budget <= 0) return ($"{Named(path.Path)} is too large to say whether the proposal changes anything outside the conflict.", HumanReview.Unexplained, null);
            if (found < 0) return Not(run, pos, limit);
            chosen.Add(proposal[pos..found]);
            pos = found + run.Count;
        }
        chosen.Add(proposal[pos..limit]);
        var listed = Places(path.Path, blob, read.Output.Length == 0 || read.Output[^1] == (byte)'\n', layout, chosen, await OwnLinesAsync(options, repo, layout, true, ct), await OwnLinesAsync(options, repo, layout, false, ct));
        return listed.Listing == null ? (listed.Why, HumanReview.NotAllShown, null) : (null, null, listed.Listing);
    }

    /// <summary>The most places of one file that are listed, the most lines of one place, and the most characters of one line. A proposal with more of any is not taken: every place is listed whole or nothing is.</summary>
    internal const int MaxPlaces = 200, MaxPlaceLines = 40, MaxPlaceLine = 2000;

    /// <summary>
    /// A text as it is shown to whoever decides: with every character that isn't seen, or that does something
    /// to where it is shown, written out as its number ("\u001B", "\u202E", "\u200B"; "\U" and eight digits
    /// beyond the first plane), and a carriage return as "\r". So: the control characters (an escape that
    /// colours or moves the cursor, a backspace, a bell, a delete), the marks of direction, the joiners and
    /// other format characters, a byte order mark, the separators of lines and paragraphs, half a pair, and
    /// characters of private use or with no meaning yet. A line feed and a tab stay. Nothing is left out and
    /// nothing is shown as it is: what is there is seen, and does nothing. A text that itself has a "\", a "u"
    /// and four digits reads the same as one written out here; the file's id, said with it, tells them apart.
    /// </summary>
    internal static string Visible(string text)
    {
        StringBuilder? shown = null;
        var at = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var hidden = rune.Value is not ('\n' or '\t') && Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator or System.Globalization.UnicodeCategory.Surrogate
                or System.Globalization.UnicodeCategory.PrivateUse or System.Globalization.UnicodeCategory.OtherNotAssigned;
            if (hidden)
            {
                shown ??= new StringBuilder(text, 0, at, text.Length + 16);
                shown.Append(rune.Value == '\r' ? "\\r" : rune.Value <= 0xFFFF ? $"\\u{rune.Value:X4}" : $"\\U{rune.Value:X8}");
            }
            else shown?.Append(rune.ToString());
            at += rune.Utf16SequenceLength;
        }
        return shown?.ToString() ?? text;
    }

    /// <summary>
    /// A file's name as it goes into a sentence, the way git itself writes a name that needs it: as it is where
    /// it has nothing but what is seen; else between double quotes, on one line, with a line feed as "\n", a tab
    /// as "\t", a quote and a "\" with a "\" before them, and everything else that isn't seen written out
    /// (<see cref="Visible"/>). A name is a worker's to choose: one with line breaks in it could otherwise write
    /// a line of a listing, or a sentence, of its own.
    /// </summary>
    internal static string Named(string path)
    {
        var cut = path.Length > 300 ? path[..(char.IsHighSurrogate(path[299]) ? 299 : 300)] : path;
        var written = Visible(cut.Replace("\\", "\\\\").Replace("\"", "\\\"")).Replace("\n", "\\n").Replace("\t", "\\t");
        return written == cut && cut.Length == path.Length ? path : "\"" + written + (cut.Length < path.Length ? "…" : "") + "\"";
    }

    /// <summary>
    /// Where each place of <paramref name="layout"/> begins in one side's own file, counted from 1: for a place
    /// where the side has nothing, the line it would stand before. The lines git merged are not all lines of that
    /// side (the other side's changes that were no conflict are among them, and what it took away is not), so the
    /// side's file is laid against them by git, in a store of the app's own that holds the two texts and nothing
    /// else, and each place is counted from where the side's own file has it. An entry is null where that can't
    /// be told (the place's lines are not found as they are); all are null when git can't be asked.
    /// </summary>
    private static async Task<int?[]> OwnLinesAsync(PullRequestHeadsOptions options, string repo, ConflictLayout layout, bool ours, CancellationToken ct)
    {
        var starts = new List<(int At, int Count)>();
        var merged = new StringBuilder();
        var lines = 0;
        foreach (var item in layout.File)
        {
            if (item.Agreed != null) { merged.Append(item.Agreed); lines++; continue; }
            var side = ours ? item.Ours : item.Theirs;
            starts.Add((lines + 1, side.Count));
            foreach (var line in side) merged.Append(line);
            lines += side.Count;
        }
        var unknown = new int?[starts.Count];
        var (store, _) = await PullRequestHeads.StoreAsync(options, repo, ct);
        if (store == null) return unknown;
        using var held = store;
        if (store.Put("blob", ours ? layout.Ours : layout.Theirs) is not { } own || store.Put("blob", Encoding.Latin1.GetBytes(merged.ToString())) is not { } laid) return unknown;
        if (own == laid) return [.. starts.Select(s => (int?)s.At)];
        var diff = await store.GitAsync(options, ["diff", "--no-color", "--no-ext-diff", "--no-textconv", "--text", "--unified=0", "--diff-algorithm=histogram", own, laid, "--"], ct, max: 16 << 20);
        if (diff.ExitCode is not (0 or 1) || diff.Truncated) return unknown;
        // Each change between the two: where it is in the side's own file and how many lines, and the same in the lines git merged.
        var hunks = new List<(int Own, int OwnCount, int Laid, int LaidCount)>();
        foreach (var line in diff.Text.Split('\n'))
        {
            if (!line.StartsWith("@@ -", StringComparison.Ordinal) || line.Split(' ') is not [_, var from, var to, ..]) continue;
            static (int At, int Count)? Span(string text) =>
                text[1..].Split(',') is var parts && int.TryParse(parts[0], out var at) ? (at, parts.Length > 1 && int.TryParse(parts[1], out var count) ? count : 1) : null;
            if (Span(from) is not var (a, b) || Span(to) is not var (c, d)) return unknown;
            hunks.Add((b == 0 ? a + 1 : a, b, d == 0 ? c + 1 : c, d));
        }
        return [.. starts.Select(s =>
        {
            // A line of a place that git says the side's own file doesn't have as it is: its number can't be told.
            if (hunks.Any(k => k.LaidCount > 0 && k.Laid < s.At + s.Count && s.At < k.Laid + k.LaidCount)) return (int?)null;
            return s.At + hunks.Where(k => k.Laid + k.LaidCount <= s.At).Sum(k => k.OwnCount - k.LaidCount);
        })];
    }

    /// <summary>
    /// Every place git marked in one file, in order and whole: which lines of each side it is, by each side's own
    /// numbers (<see cref="OwnLinesAsync"/>), which side the proposal took there ("the target's side taken", "the
    /// candidate's side taken", or "mixed": something of both, or something else), and what stands there now, each
    /// line after "    | " with nothing in it that isn't seen (<see cref="Visible"/>); what of a line's end isn't
    /// seen is said in words after it (a carriage return, blanks). Before them the file as it was taken, by its
    /// id; after them, where that is so, that its last line has no end. This is what shows a place where one side
    /// was taken whole, of which a diff against both sides at once shows nothing.
    /// <para>
    /// Whole or not at all: with more places than <see cref="MaxPlaces"/>, more lines at one place than
    /// <see cref="MaxPlaceLines"/> or a longer line than <see cref="MaxPlaceLine"/> there is no listing, and why
    /// is said instead: a proposal of which a place can't be shown is not taken, so that nobody decides on what
    /// they were not shown.
    /// </para>
    /// </summary>
    private static (string? Listing, string? Why) Places(string path, string blob, bool ended, ConflictLayout layout, List<List<string>> chosen, int?[] oursAt, int?[] theirsAt)
    {
        static string Span(int? first, int count, string whose) =>
            first is not { } at ? $"lines of {whose} whose numbers couldn't be told" : count == 0 ? $"nothing of {whose}, after its line {at - 1}" : count == 1 ? $"line {at} of {whose}" : $"lines {at} to {at + count - 1} of {whose}";
        var name = Named(path);
        var places = layout.File.Count(item => item.Agreed == null);
        const string Then = " A proposal is taken only when every place of it is shown whole to whoever decides, so this one is not: a person looks.";
        if (places > MaxPlaces) return (null, $"{name} has {places} places in conflict, and no more than {MaxPlaces} of one file are listed with which side was taken there." + Then);
        var (told, place) = (new StringBuilder($"{name} as taken: {blob}\n"), 0);
        foreach (var item in layout.File)
        {
            if (item.Agreed != null) continue;
            var now = place < chosen.Count ? chosen[place] : [];
            place++;
            if (now.Count > MaxPlaceLines) return (null, $"{name} as proposed has {now.Count} lines at place {place} of {places}, and no more than {MaxPlaceLines} lines of one place are listed." + Then);
            var taken = now.SequenceEqual(item.Ours, StringComparer.Ordinal) ? "the target's side taken" : now.SequenceEqual(item.Theirs, StringComparer.Ordinal) ? "the candidate's side taken" : "mixed";
            told.Append($"{name}, place {place} of {places} ({Span(place <= oursAt.Length ? oursAt[place - 1] : null, item.Ours.Count, "the target's file")}, {Span(place <= theirsAt.Length ? theirsAt[place - 1] : null, item.Theirs.Count, "the candidate's")}): {taken}\n");
            if (now.Count == 0) told.Append("    (no line stands there now)\n");
            foreach (var raw in now)
            {
                var line = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(raw)).TrimEnd('\n');
                if (line.Length > MaxPlaceLine) return (null, $"{name} as proposed has a line of {line.Length} characters at place {place} of {places}, and no more than {MaxPlaceLine} of one line are listed." + Then);
                var (text, returned) = line.EndsWith('\r') ? (line[..^1], true) : (line, false);
                var blanks = text.Length - text.TrimEnd(' ', '\t').Length;
                told.Append("    | ").Append(Visible(line));
                if (blanks > 0 || returned)
                    told.Append("    [").Append(blanks > 0 ? $"ends in {blanks} blank{(blanks == 1 ? "" : "s")}" : "").Append(blanks > 0 && returned ? ", then " : "").Append(returned ? (blanks > 0 ? "a carriage return" : "ends in a carriage return") : "").Append(']');
                told.Append('\n');
            }
        }
        if (!ended) told.Append($"{name} as taken: its last line has no end of line.\n");
        return (told.ToString(), null);
    }

    /// <summary>
    /// <paramref name="asked"/>, the layout git gives when asked about one file alone, with its places in conflict
    /// cut as they are in <paramref name="left"/>, the file git left when it merged the two commits: one place of
    /// the first can be several of the second, with lines both sides have between them, and those lines are then
    /// lines git merged. Null where the two don't go together line for line: a mark that is not seven characters,
    /// or a line of a side's own, where a mark stands, that is the very line of that mark.
    /// </summary>
    internal static ConflictLayout? AsLeft(ConflictLayout asked, byte[] left)
    {
        static char Mark(string line) => line.TrimEnd('\n', '\r') is var bare && MarkerRun(bare) == 7 && (bare.Length == 7 || bare[0] != '=' && bare[7] == ' ') ? bare[0] : ' ';
        var (lines, at) = (RawLines(left), 0);
        var file = new List<(string? Agreed, List<string> Ours, List<string> Theirs)>();
        foreach (var item in asked.File)
        {
            if (item.Agreed != null)
            {
                if (at >= lines.Count || lines[at] != item.Agreed) return null;
                file.Add(item);
                at++;
                continue;
            }
            var (o, t) = (0, 0);
            bool Own(List<string> side, int next) => next < side.Count && side[next] == lines[at];
            do
            {
                if (at >= lines.Count || Mark(lines[at]) != '<' || Own(item.Ours, o)) return null;
                at++;
                var (mine, yours) = (new List<string>(), new List<string>());
                for (; ; at++)
                {
                    if (at >= lines.Count) return null;
                    if (Mark(lines[at]) == '=') { if (Own(item.Ours, o)) return null; break; }
                    if (!Own(item.Ours, o)) return null;
                    mine.Add(lines[at]);
                    o++;
                }
                for (at++; ; at++)
                {
                    if (at >= lines.Count) return null;
                    if (Mark(lines[at]) == '>') { if (Own(item.Theirs, t)) return null; break; }
                    if (!Own(item.Theirs, t)) return null;
                    yours.Add(lines[at]);
                    t++;
                }
                at++;
                file.Add((null, mine, yours));
                // Lines both sides have, between two places git marked.
                while ((o < item.Ours.Count || t < item.Theirs.Count) && at < lines.Count && Mark(lines[at]) != '<')
                {
                    if (!Own(item.Ours, o) || !Own(item.Theirs, t)) return null;
                    file.Add((lines[at], new(), new()));
                    (o, t, at) = (o + 1, t + 1, at + 1);
                }
            } while (o < item.Ours.Count || t < item.Theirs.Count);
        }
        return at == lines.Count ? asked with { File = file } : null;
    }

    /// <summary>
    /// A diff as it is shown to whoever decides on it, with the line that says where a change is cut to its
    /// numbers ("@@ -a,b +c,d @@"). What git writes after them is a line of the file chosen by a pattern, and a
    /// repository's or a person's settings and attributes choose the pattern (diff.&lt;driver&gt;.xfuncname): it
    /// is no part of the change, and it can name another function than the one a change is in.
    /// </summary>
    internal static string Numbered(string diff) => Heading().Replace(diff, "$1");

    [GeneratedRegex(@"^((@@+) [-+0-9, ]+ \2)[^\r\n]*", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blank();

    /// <summary>A text with what doesn't change what it says taken out: how its lines end, blanks at the ends of lines, runs of blanks, and empty lines.</summary>
    internal static string Normal(string text) =>
        string.Join("\n", text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => Blank().Replace(l, " ").Trim()).Where(l => l.Length > 0));
}
