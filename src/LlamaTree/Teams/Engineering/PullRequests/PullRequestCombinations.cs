using System.Security.Cryptography;
using System.Text;
using LlamaTree.Git;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// A pull request's candidate C combined with the target B it is into, both as pinned (<see cref="PullRequestPins"/>):
/// made in Git's object store, as a run's own candidate is (<see cref="CandidateBuilder.CombineAsync"/>), so no
/// folder, index or branch of anyone's is involved, and written out to look at or test only into a folder of its own
/// that is thrown away (<see cref="WriteOutAsync"/>). The combination is a commit of its own, kept where nothing is
/// published from and saying so in its message: what is published is only ever a candidate
/// (<see cref="PublishRefusalAsync"/>). On a conflict it says where, what each of the three inputs has there, and
/// which of it a task may settle within what the person granted; a resolution is taken only as a proposal explained
/// by a diff. Before work is scheduled, before a candidate's result is accepted and before publication is prepared,
/// the head and base are held against what was last read from GitHub (the three "Before…" here).
/// </summary>
internal static class PullRequestCombinations
{
    /// <summary>What the message of every commit made here to be tested carries: found again whatever became of the ref that kept it.</summary>
    public const string Marker = "LlamaTree-Disposable:";

    /// <summary>Files no task settles a conflict in, whatever was granted: what runs in CI and what tells git how to treat files.</summary>
    public static readonly IReadOnlyList<string> AlwaysProtected = [".github/", ".gitmodules", ".gitattributes"];

    private const string Zero = "0000000000000000000000000000000000000000";
    private const int MaxSent = 10000;

    private static readonly string[] GeneratedNames = ["package-lock.json", "yarn.lock", "pnpm-lock.yaml", "packages.lock.json", "cargo.lock", "go.sum", "poetry.lock", "gemfile.lock", "composer.lock"];
    private static readonly string[] GeneratedEndings = [".g.cs", ".designer.cs", ".generated.cs", ".min.js", ".min.css", ".map", ".snap"];
    private static readonly string[] GeneratedFolders = ["bin", "obj", "dist", "build", "node_modules", "vendor", "generated"];

    private static Task<GitResult> Git(string repo, IEnumerable<string> args, CancellationToken ct, int? max = null, IReadOnlyDictionary<string, string?>? environment = null) =>
        PullRequestHeads.GitAsync(repo, args, ct, max: max, environment: environment);

    private static string Message(string runId, string id) =>
        $"LlamaTree engineering run: a pull request's candidate combined with its target, to be tested. Not to be published.\n\n{Marker} {runId}/{id}";

    /// <summary>Whether <paramref name="path"/> is a file a tool makes: by its name, or because the person said so.</summary>
    public static bool Generated(string path, ResolutionGrant? grant = null)
    {
        var parts = path.ToLowerInvariant().Split('/');
        return GeneratedNames.Contains(parts[^1]) || GeneratedEndings.Any(e => parts[^1].EndsWith(e, StringComparison.Ordinal)) || parts[..^1].Any(GeneratedFolders.Contains)
            || grant?.Generated is { Count: > 0 } said && CandidateBuilder.Within(path, said, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether <paramref name="path"/> is one no task settles. Held without regard to case: a file that is protected is protected however it is spelled.</summary>
    public static bool Protected(string path, ResolutionGrant? grant = null) =>
        CandidateBuilder.Within(path, AlwaysProtected, StringComparison.OrdinalIgnoreCase) || grant?.Protected is { Count: > 0 } said && CandidateBuilder.Within(path, said, StringComparison.OrdinalIgnoreCase);

    /// <summary>Why a person has to look at a conflict of <paramref name="kind"/> in <paramref name="path"/> (<see cref="HumanReview"/>); none when a task may settle it under <paramref name="grant"/>.</summary>
    public static IReadOnlyList<string> Reasons(string path, string kind, ResolutionGrant? grant)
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
        // A grant of no files is a grant of nothing: never "anywhere".
        if (grant is not { Scope.Count: > 0 }) why.Add(HumanReview.NoGrant);
        else if (!CandidateBuilder.Within(path, grant.Scope)) why.Add(HumanReview.OutsideScope);
        return why;
    }

    // ---------------------------------------------------------------- combining

    /// <summary>
    /// Combines <paramref name="candidate"/> with the base of <paramref name="pins"/>, for the head of those pins.
    /// The candidate has to build on that head (<see cref="CandidateBuilder.CheckOutputAsync"/>). GitHub's test
    /// merge, when one is named, is told apart and never an input. Never throws for what git does.
    /// </summary>
    /// <param name="id">A fresh id (<see cref="PullRequestRefs.Id"/>): an earlier combination keeps its own.</param>
    /// <param name="testMerge">M as last read from GitHub, when there is one.</param>
    /// <param name="grant">What was granted for settling conflicts: it decides only what is said of each conflict.</param>
    public static async Task<PullRequestCombination> PrepareAsync(string repo, string runId, string id, PullRequestPins pins, string candidate, PrTestMerge? testMerge = null, ResolutionGrant? grant = null, CancellationToken ct = default)
    {
        var (head, target) = (pins.Head.Commit, pins.Base.Commit);
        var none = new PullRequestCombination(id, runId, CombinationState.Unknown, head, candidate, null, target, pins.Base.Tree, null, null, [], null, testMerge?.Commit, [], null, null, [], "");
        PullRequestCombination As(string state, string note) => none with { State = state, Note = note };

        if (!PullRequestRefs.Run(runId) || !PullRequestRefs.Id(id)) return As(CombinationState.Refused, "A combination is named by the app's own ids.");
        if (!GitIds.Full(candidate)) return As(CombinationState.Refused, "A candidate is named by its full commit id.");
        if (testMerge is { } m && (candidate == m.Commit || target == m.Commit || head == m.Commit))
            return As(CombinationState.Refused, "That is GitHub's own test merge of the pull request. It is never what is combined, tested as the combination, or published: a candidate is a change made on the pull request's head.");
        if (await CandidateBuilder.CheckOutputAsync(repo, head, candidate, []) is { } apart)
            return As(CombinationState.Refused, "The candidate is not a change to the pull request's head as it was pinned. " + apart);
        if (await CandidateBuilder.TreeOfAsync(repo, candidate) is not { } candidateTree) return As(CombinationState.Unknown, "Git couldn't read the candidate.");
        // The candidate is kept for as long as this combination is: by itself, whatever the combination comes to.
        if (await PullRequestHeads.PinAsync(repo, runId, PullRequestRefs.CandidateName(id), candidate, ct) == null) return As(CombinationState.Unknown, "Git couldn't keep the candidate for the run.");
        none = none with { CandidateTree = candidateTree };

        // The target first, then the candidate: what the pull request's merge into its base would be.
        var combined = await CandidateBuilder.CombineAsync(repo, [target, candidate], message: Message(runId, id));
        if (combined.Status == CombineStatus.Conflict)
        {
            var (paths, auto) = await ConflictsAsync(repo, target, candidate, grant, combined.Conflicts, ct);
            var common = await Git(repo, ["merge-base", target, candidate], ct);
            return none with
            {
                State = CombinationState.Conflict, Conflicts = paths, AutoTree = auto, MergeBase = common.Ok && GitIds.Full(common.Text.Trim()) ? common.Text.Trim() : null,
                Review = [.. paths.SelectMany(p => p.Human).Distinct(StringComparer.Ordinal)],
                Note = $"The candidate and the target change the same thing in {string.Join(", ", paths.Take(10).Select(p => p.Path))}{(paths.Count > 10 ? "…" : "")}. There is no combination to test.",
            };
        }
        if (combined.Status != CombineStatus.Clean || combined.Commit is not { } commit) return As(CombinationState.Unknown, "The candidate couldn't be combined with the target: " + combined.Error);
        if (commit == candidate)
            return none with { State = CombinationState.UpToDate, Tree = candidateTree, Note = "The candidate already holds the target, so there is nothing to combine: the candidate itself is what is tested." };
        if (commit == target) return As(CombinationState.Taken, "The target already holds the candidate.");

        // A commit of its own: not the candidate, not GitHub's, and with exactly the two it was made of as parents.
        if (commit == testMerge?.Commit || await PullRequestHeads.ParentsAsync(repo, commit, ct) is not [var first, var second] || first != target || second != candidate)
            return As(CombinationState.Unknown, "The combination that was made is not a merge of the target and the candidate, in that order.");
        var kept = PullRequestRefs.Disposable(runId, id);
        var keep = await Git(repo, ["update-ref", "--no-deref", kept, commit, Zero], ct);
        if (!keep.Ok) return As(CombinationState.Unknown, "Git couldn't keep the combination to be tested: " + keep.Error.Trim());
        return none with
        {
            State = CombinationState.Clean, Commit = commit, Tree = combined.Tree, Parents = [target, candidate], Ref = kept,
            Note = $"The candidate {GitIds.Short(candidate)} and the target {GitIds.Short(target)} merge by themselves, as {GitIds.Short(commit)}: a commit made to be tested, which is never published.",
        };
    }

    /// <summary>
    /// The paths in conflict between <paramref name="ours"/> and <paramref name="theirs"/>, each with its kind and
    /// what the three inputs have there, and the tree git wrote with the conflicts marked. Where git's own account
    /// can't be read, the paths as <paramref name="known"/> names them, every one a person's to look at.
    /// </summary>
    private static async Task<(IReadOnlyList<ConflictPath> Paths, string? AutoTree)> ConflictsAsync(string repo, string ours, string theirs, ResolutionGrant? grant, IReadOnlyList<string> known, CancellationToken ct)
    {
        (IReadOnlyList<ConflictPath>, string?) Unread() => ([.. known.Select(p => new ConflictPath(p, ConflictKind.Other, [.. Reasons(p, ConflictKind.Other, grant)], null, null, null))], null);
        // The tree, a NUL; each "mode object stage TAB path" NUL; an empty one; then for each thing git says, how many
        // paths, the paths, what kind of thing in a few fixed words, and the sentence, each ending in a NUL.
        var merge = await Git(repo, ["merge-tree", "--write-tree", "-z", ours, theirs], ct, max: 8 << 20);
        if (merge.ExitCode != 1 || merge.Truncated) return Unread();
        var parts = merge.Text.Split('\0');
        if (parts.Length < 2 || !GitIds.Full(parts[0])) return Unread();
        var stages = new Dictionary<string, (string Mode, string Blob)?[]>(StringComparer.Ordinal);
        var i = 1;
        for (; i < parts.Length && parts[i].Length > 0; i++)
        {
            if (parts[i].Split('\t', 2) is not [var info, var path] || info.Split(' ') is not [var mode, var blob, var stage] || stage is not ("1" or "2" or "3") || !GitIds.Full(blob)) return Unread();
            if (!stages.TryGetValue(path, out var at)) stages[path] = at = new (string, string)?[3];
            at[stage[0] - '1'] = (mode, blob);
        }
        var said = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (i++; i < parts.Length && parts[i].Length > 0;)
        {
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count) || count is < 0 or > 1000 || i + count + 2 >= parts.Length) return Unread();
            var kind = parts[i + count + 1];
            foreach (var path in parts[(i + 1)..(i + 1 + count)])
            {
                if (!said.TryGetValue(path, out var kinds)) said[path] = kinds = [];
                kinds.Add(kind);
            }
            i += count + 3;
        }
        if (stages.Count == 0) return Unread();
        return ([.. stages.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s =>
        {
            var kinds = said.GetValueOrDefault(s.Key) ?? [];
            bool Says(string word) => kinds.Any(k => k.StartsWith("CONFLICT", StringComparison.Ordinal) && k.Contains(word, StringComparison.Ordinal));
            var (b, o, t) = (s.Value[0], s.Value[1], s.Value[2]);
            var modes = s.Value.Where(v => v != null).Select(v => v!.Value.Mode).ToList();
            var kind = modes.Contains("160000") || Says("submodule") ? ConflictKind.Submodule
                : Says("binary") ? ConflictKind.Binary
                : Says("delete") || b != null && (o == null || t == null) ? ConflictKind.Delete
                : Says("rename") ? ConflictKind.Rename
                : modes.Any(m => m is not ("100644" or "100755")) || kinds.Any(k => k.StartsWith("CONFLICT", StringComparison.Ordinal) && !k.Contains("contents", StringComparison.Ordinal)) || o == null || t == null ? ConflictKind.Other
                : b == null ? ConflictKind.AddAdd : ConflictKind.Content;
            return new ConflictPath(s.Key, kind, [.. Reasons(s.Key, kind, grant)], b?.Blob, o?.Blob, t?.Blob);
        })], parts[0]);
    }

    // ---------------------------------------------------------------- conflicts

    /// <summary>
    /// Whether a task may be given the conflicts of <paramref name="combination"/> to settle under <paramref name="grant"/>:
    /// only when one was granted and every path in conflict is a text file, within it, that no rule keeps for a
    /// person (a delete against a change, a binary, a submodule, a generated or protected file, anything outside the
    /// grant). One such path and the whole is a person's: a task is not given half of a conflict.
    /// </summary>
    public static ResolutionPlan Plan(PullRequestCombination combination, ResolutionGrant? grant)
    {
        if (combination.State != CombinationState.Conflict || combination.Conflicts.Count == 0) return new(false, [], [], "There is no conflict to settle.");
        var paths = combination.Conflicts.Select(p => p with { Human = [.. Reasons(p.Path, p.Kind, grant)] }).ToList();
        var human = paths.Where(p => p.Human.Count > 0).ToList();
        return human.Count == 0
            ? new(true, [.. paths.Select(p => p.Path)], [], $"A task may propose how to settle {paths.Count} file{(paths.Count == 1 ? "" : "s")}, and may change nothing else. What it proposes is shown as a diff before anything is made of it.")
            : new(false, [], human, grant is not { Scope.Count: > 0 } ? "No one granted settling conflicts here, so they are a person's to settle."
                : $"A person has to look at {string.Join(", ", human.Take(10).Select(p => $"{p.Path} ({string.Join(", ", p.Human)})"))}{(human.Count > 10 ? "…" : "")}. No task is given the conflict.");
    }

    /// <summary>
    /// Takes the tree of <paramref name="resolved"/> as a proposal for settling the conflicts of <paramref name="combination"/>.
    /// It is taken only when a task was permitted at all (<see cref="Plan"/>), it changes the conflicted files and
    /// nothing beside them (everything else is exactly as git merged it), no file is left with conflict markers, and
    /// no file is simply one side's whole: taking a side wholesale is a decision, and a person's. Then it is a commit
    /// to be tested, with the target and the candidate as parents, kept as any combination is, and
    /// <see cref="PullRequestCombination.Explanation"/> is the diff that shows what was chosen against both. Anything
    /// else leaves the conflict as it was, with why in <see cref="PullRequestCombination.Review"/>.
    /// </summary>
    public static async Task<PullRequestCombination> ResolveAsync(string repo, PullRequestCombination combination, string resolved, ResolutionGrant? grant, CancellationToken ct = default)
    {
        PullRequestCombination Not(string note, params string[] review) => combination with { Note = note, Review = [.. combination.Review.Concat(review).Distinct(StringComparer.Ordinal)] };
        if (combination.State != CombinationState.Conflict || combination.AutoTree is not { } auto) return Not("There is no conflict here that a resolution could be proposed for.");
        var plan = Plan(combination, grant);
        if (!plan.TaskPermitted) return Not(plan.Why, [.. plan.Human.SelectMany(p => p.Human)]);
        if (!GitIds.Full(resolved) || await CandidateBuilder.TreeOfAsync(repo, resolved) is not { } tree) return Not("The proposed resolution is not a commit that is here.");

        var diff = await Git(repo, ["diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--name-only", "-z", auto, tree, "--"], ct, max: 4 << 20);
        if (!diff.Ok || diff.Truncated) return Not("Git couldn't list what the proposed resolution changes.", HumanReview.Unexplained);
        var changed = diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var beside = changed.Where(p => !plan.TaskScope.Contains(p, StringComparer.Ordinal)).Order(StringComparer.Ordinal).ToList();
        if (beside.Count > 0)
            return Not($"The proposed resolution changes {beside.Count} file{(beside.Count == 1 ? "" : "s")} that were not in conflict ({string.Join(", ", beside.Take(10))}{(beside.Count > 10 ? "…" : "")}). That is more than settling the conflict: a person has to look.", HumanReview.ScopeExpansion);
        foreach (var path in combination.Conflicts)
        {
            if (!changed.Contains(path.Path)) return Not($"{path.Path} is as git left it, with the conflict still marked in it.", HumanReview.MarkersLeft);
            var blob = await Git(repo, ["rev-parse", "--verify", "-q", "--end-of-options", tree + ":" + path.Path], ct);
            if (!blob.Ok || !GitIds.Full(blob.Text.Trim())) return Not($"The proposed resolution deletes {path.Path}. A file in conflict is not settled by removing it: a person has to look.", HumanReview.AmbiguousDelete);
            if (blob.Text.Trim() == path.Ours || blob.Text.Trim() == path.Theirs)
                return Not($"The proposed resolution takes {path.Path} whole from one side ({(blob.Text.Trim() == path.Ours ? "the target's" : "the candidate's")}), which drops what the other side did there. That is a person's to decide.", HumanReview.OneSideWhole);
            var text = await Git(repo, ["cat-file", "blob", blob.Text.Trim()], ct, max: 8 << 20);
            if (!text.Ok || text.Truncated) return Not($"{path.Path} as proposed can't be read to see that no conflict is left marked in it.", HumanReview.Unexplained);
            var lines = text.Text.Split('\n');
            if (lines.Any(l => l.StartsWith("<<<<<<< ", StringComparison.Ordinal)) && lines.Any(l => l.StartsWith(">>>>>>> ", StringComparison.Ordinal)))
                return Not($"{path.Path} as proposed still has a conflict marked in it.", HumanReview.MarkersLeft);
        }

        var made = await Git(repo, ["commit-tree", "--no-gpg-sign", tree, "-p", combination.Target, "-p", combination.Candidate, "-m", Message(combination.RunId, combination.Id)], ct, environment: CandidateBuilder.Identity);
        if (!made.Ok || !GitIds.Full(made.Text.Trim())) return Not("Git couldn't record the proposed resolution: " + made.Error.Trim());
        var commit = made.Text.Trim();
        // Against both parents at once: what was chosen where the two differed.
        var shown = await Git(repo, ["diff-tree", "--cc", "--no-commit-id", "-p", "--no-ext-diff", "--no-textconv", commit], ct, max: 1 << 20);
        if (!shown.Ok || shown.Truncated || shown.Text.Trim().Length == 0)
            return Not("The proposed resolution can't be shown as a diff against both sides" + (shown.Truncated ? ": it is too much to show." : "."), HumanReview.Unexplained);
        var kept = PullRequestRefs.Disposable(combination.RunId, combination.Id);
        var keep = await Git(repo, ["update-ref", "--no-deref", kept, commit, Zero], ct);
        if (!keep.Ok) return Not("Git couldn't keep the proposed resolution to be tested: " + keep.Error.Trim());
        return combination with
        {
            State = CombinationState.Resolved, Commit = commit, Tree = tree, Parents = [combination.Target, combination.Candidate], Ref = kept, Review = [], Explanation = shown.Text,
            Note = $"A resolution was proposed for {combination.Conflicts.Count} file{(combination.Conflicts.Count == 1 ? "" : "s")} and nothing else, as {GitIds.Short(commit)}: a commit made to be tested, which is never published. The diff shows what it chose against both sides.",
        };
    }

    /// <summary>
    /// Makes the merge of the target into the pull request's branch that the person approved for exactly
    /// <paramref name="combination"/>: a commit of its own with the candidate first and the target second as parents
    /// and the tree that was combined (or proposed and explained), kept as the run's own under
    /// <see cref="PullRequestRefs.MergeName"/>. It is not the combination that was tested (another commit, another
    /// place, another message) and it is a new candidate: it is tested and decided as one, from nothing.
    /// </summary>
    public static async Task<ApprovedMerge> ApproveMergeAsync(string repo, PullRequestCombination combination, MergeApproval approval, CancellationToken ct = default)
    {
        static ApprovedMerge Not(string message) => new(MergeStatus.Refused, message);
        if (combination.State is not (CombinationState.Clean or CombinationState.Resolved) || combination.Commit == null || combination.Tree is not { } tree)
            return Not(combination.State == CombinationState.UpToDate ? "The candidate already holds the target: there is nothing to merge." : "There is no combination here to make a merge of.");
        if (approval.Combination != combination.Fingerprint) return Not("That approval is of another combination than this one, or of this one before it changed.");
        if (!FactRules.Id(approval.Reference)) return Not("The approval doesn't name the decision it was given by.");
        var made = await Git(repo, ["commit-tree", "--no-gpg-sign", tree, "-p", combination.Candidate, "-p", combination.Target, "-m",
            $"Merge the target ({GitIds.Short(combination.Target)}) into the pull request's branch\n\nApproved as {approval.Reference}."], ct, environment: CandidateBuilder.Identity);
        if (!made.Ok || !GitIds.Full(made.Text.Trim())) return new(MergeStatus.Failed, "Git couldn't record the merge: " + made.Error.Trim());
        var commit = made.Text.Trim();
        if (commit == combination.Commit) return new(MergeStatus.Failed, "The merge that was made is the combination that was tested, which is never published.");
        if (await PullRequestHeads.PinAsync(repo, combination.RunId, PullRequestRefs.MergeName(combination.Id), commit, ct) is not { } pinned) return new(MergeStatus.Failed, "Git couldn't keep the merge for the run.");
        return new(MergeStatus.Made, $"The merge {GitIds.Short(commit)} is a new candidate. Nothing shown of {GitIds.Short(combination.Candidate)}, or of the combination {GitIds.Short(combination.Commit)}, is shown of it: it is tested and decided as a candidate of its own.",
            commit, pinned.Tree, pinned.Parents, pinned.Ref);
    }

    // ---------------------------------------------------------------- what is never published

    /// <summary>
    /// Why <paramref name="commit"/> may not be published onto a branch that is at <paramref name="head"/>, by the
    /// rules that keep what was made to be tested from ever being sent; null when none of them refuses it (which
    /// permits nothing by itself: what publishes has its own conditions). Refused: GitHub's test merge; any commit a
    /// ref under <see cref="PullRequestRefs.DisposableRoot"/> points at; any commit that carries <see cref="Marker"/>;
    /// and any commit that would be sent with it (those it holds and <paramref name="head"/> doesn't) that is one of
    /// these. What can't be checked is refused.
    /// </summary>
    public static async Task<string?> PublishRefusalAsync(string repo, string commit, string head, PrTestMerge? testMerge = null, CancellationToken ct = default)
    {
        const string Never = "A commit made to be tested is never published: only a candidate is.";
        if (!GitIds.Full(commit) || !GitIds.Full(head)) return "What is published, and what it is published onto, are named by full commit ids.";
        if (commit == testMerge?.Commit) return "That is GitHub's own test merge of the pull request. " + Never;
        var disposable = await Git(repo, ["for-each-ref", "--format=%(objectname)", PullRequestRefs.DisposableRoot], ct, max: 4 << 20);
        var sent = await Git(repo, ["rev-list", $"--max-count={MaxSent + 1}", commit, "^" + head, "--"], ct, max: 4 << 20);
        if (!disposable.Ok || disposable.Truncated || !sent.Ok || sent.Truncated) return "Whether that commit was made only to be tested couldn't be checked, so it isn't published.";
        var all = sent.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (all.Length > MaxSent) return $"More than {MaxSent} commits would be sent, which is more than is checked.";
        var tested = disposable.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        if (tested.Contains(commit) || all.Any(tested.Contains)) return "That commit is, or holds, a combination that was made here to be tested. " + Never;
        if (testMerge != null && all.Contains(testMerge.Commit, StringComparer.Ordinal)) return "That commit holds GitHub's own test merge of the pull request. " + Never;
        var marked = await Git(repo, ["rev-list", "--max-count=1", "--fixed-strings", "--grep=" + Marker, commit, "^" + head, "--"], ct);
        if (!marked.Ok) return "Whether that commit was made only to be tested couldn't be checked, so it isn't published.";
        return marked.Text.Trim().Length > 0 ? "That commit is, or holds, one that says of itself that it was made to be tested. " + Never : null;
    }

    // ---------------------------------------------------------------- looking again

    /// <summary>
    /// How the pull request as it is now (<paramref name="now"/>) stands to <paramref name="pins"/>; null when both
    /// its head and its base are where they were pinned.
    /// </summary>
    private static async Task<Revalidation?> MovedAsync(string stage, string repo, PullRequestPins pins, HeadsObservation now, PullRequestCombination? combination, CancellationToken ct)
    {
        if (!GitIds.Full(now.Head) || !GitIds.Full(now.Base)) return new(stage, RevalidationState.Refused, false, "What was read of the pull request doesn't name its head and base by full commit ids.");
        var (headMoved, baseMoved) = (now.Head != pins.Head.Commit, now.Base != pins.Base.Commit);
        if (!headMoved && !baseMoved) return null;
        var state = RevalidationState.BaseMoved;
        if (headMoved)
        {
            var here = await Git(repo, ["cat-file", "-e", now.Head + "^{commit}"], ct);
            var builds = here.Ok ? await Git(repo, ["merge-base", "--is-ancestor", pins.Head.Commit, now.Head], ct) : null;
            state = builds == null || builds.ExitCode is not (0 or 1) ? RevalidationState.HeadMoved : builds.Ok ? RevalidationState.HeadAdvanced : RevalidationState.Rewritten;
        }
        var what = state switch
        {
            RevalidationState.BaseMoved => $"The branch the pull request is into moved ({GitIds.Short(pins.Base.Commit)} then, {GitIds.Short(now.Base)} now): what the candidate was combined with is not what it would be merged into.",
            RevalidationState.HeadAdvanced => $"The pull request's branch has new commits on it ({GitIds.Short(pins.Head.Commit)} then, {GitIds.Short(now.Head)} now).",
            RevalidationState.Rewritten => $"The pull request's branch was rewritten: it no longer holds {GitIds.Short(pins.Head.Commit)}, which the work was made on. Nothing decided on the earlier diff is decided of what is there now.",
            _ => $"The pull request's branch is somewhere else ({GitIds.Short(now.Head)}), and that commit isn't here to say whether it was added to or rewritten: taken for rewritten until it is fetched.",
        } + (headMoved && baseMoved ? " The branch it is into moved as well." : "");
        var why = what + " What was shown before is kept as it was, as history; the pull request has to be fetched and combined afresh.";
        return new(stage, state, false, why, FreshCombination: true, NewDecision: headMoved, History: combination?.Supersede(what));
    }

    /// <summary>
    /// Before work on <paramref name="pins"/> is scheduled: the pull request is still where it was pinned, or the
    /// work isn't started on what is no longer there.
    /// </summary>
    public static async Task<Revalidation> BeforeSchedulingAsync(string repo, PullRequestPins pins, HeadsObservation now, CancellationToken ct = default) =>
        await MovedAsync(RevalidationStage.Scheduling, repo, pins, now, null, ct)
        ?? new(RevalidationStage.Scheduling, RevalidationState.Current, true, "The pull request is where it was pinned: work starts from its head.");

    /// <summary>
    /// Before a candidate's result is accepted: the pull request is still where it was pinned, and
    /// <paramref name="candidate"/> builds on the pinned head and changes only <paramref name="scope"/>
    /// (<see cref="CandidateBuilder.CheckOutputAsync"/>; a repair always has a scope, and none here would mean anywhere).
    /// </summary>
    /// <param name="combination">A combination made earlier for these pins, when there is one: it becomes history when something moved.</param>
    public static async Task<Revalidation> BeforeAcceptingAsync(string repo, PullRequestPins pins, string candidate, IReadOnlyList<string> scope, HeadsObservation now, PullRequestCombination? combination = null, CancellationToken ct = default)
    {
        if (await MovedAsync(RevalidationStage.Accepting, repo, pins, now, combination, ct) is { } moved) return moved;
        return await CandidateBuilder.CheckOutputAsync(repo, pins.Head.Commit, candidate, scope) is { } apart
            ? new(RevalidationStage.Accepting, RevalidationState.Refused, false, apart)
            : new(RevalidationStage.Accepting, RevalidationState.Current, true, "The pull request is where it was pinned, and the candidate is a change to its head within what it may change.");
    }

    /// <summary>
    /// Before publication of <paramref name="publish"/> is prepared: the pull request is still where it was pinned;
    /// its branch is one that can be sent to at all; <paramref name="combination"/> is of that very candidate, head
    /// and base, still stands, and came to something that was tested (a conflict, or a resolution that is still a
    /// proposal, is settled first as an approved merge, which is a new candidate); and what would be sent is nothing
    /// that was made only to be tested (<see cref="PublishRefusalAsync"/>).
    /// </summary>
    public static async Task<Revalidation> BeforePublicationAsync(string repo, PullRequestPins pins, PullRequestCombination combination, string publish, HeadsObservation now, CancellationToken ct = default)
    {
        static Revalidation No(string why) => new(RevalidationStage.Publication, RevalidationState.Refused, false, why);
        if (await MovedAsync(RevalidationStage.Publication, repo, pins, now, combination, ct) is { } moved) return moved;
        if (!pins.Source.Publishable) return No(pins.Source.NotPublishable ?? "Nothing can be sent to this pull request's branch.");
        if (combination.State == CombinationState.Superseded) return No("That combination no longer stands: " + combination.SupersededWhy);
        if (combination.Head != pins.Head.Commit || combination.Target != pins.Base.Commit || combination.RunId != pins.RunId) return No("That combination was made for another head or base than the ones pinned.");
        if (combination.Candidate != publish) return No(publish == combination.Commit ? "That is the combination that was made to be tested, not the candidate. A commit made to be tested is never published: only a candidate is."
            : "What is to be published is not the candidate that was combined with the target.");
        if (combination.State is not (CombinationState.Clean or CombinationState.UpToDate))
            return No(combination.State is CombinationState.Conflict or CombinationState.Resolved
                ? "The candidate and the target are in conflict. A resolution is a proposal: to bring the target into the pull request's branch it is approved as a merge, which is a new candidate and is tested as one."
                : "There is no combination of that candidate with the target that could have been tested: " + combination.Note);
        if (await PublishRefusalAsync(repo, publish, now.Head, now.Merge, ct) is { } never) return No(never);
        return new(RevalidationStage.Publication, RevalidationState.Current, true, "The pull request is where it was pinned, and the candidate is the one that was combined with its target.");
    }

    // ---------------------------------------------------------------- a change carried over a rewrite

    /// <summary>
    /// Puts what <paramref name="candidate"/> changed from the head of <paramref name="earlier"/> onto the head of
    /// <paramref name="newer"/>, after a rewrite: one new commit on the new head, kept as the run's own under
    /// <see cref="PullRequestRefs.CarriedName"/>, with the diff it makes there. It is a new candidate with a new
    /// diff, and nothing decided of the earlier one is decided of it (<see cref="CarriedChange.NeedsDecision"/>).
    /// </summary>
    /// <param name="id">The id the carried commit is kept under: the newer preparation's.</param>
    public static async Task<CarriedChange> CarryAsync(string repo, string runId, string id, PullRequestPins earlier, string candidate, PullRequestPins newer, CancellationToken ct = default)
    {
        static CarriedChange Not(string status, string message, IReadOnlyList<string>? conflicts = null) => new(status, message, Conflicts: conflicts);
        if (!PullRequestRefs.Run(runId) || !PullRequestRefs.Id(id)) return Not(CarryStatus.Refused, "A carried change is named by the app's own ids.");
        var (from, onto) = (earlier.Head.Commit, newer.Head.Commit);
        if (!GitIds.Full(candidate) || candidate == from) return Not(CarryStatus.Refused, "There is no change to carry: the candidate is the earlier head itself, or isn't named by its full id.");
        if (await CandidateBuilder.CheckOutputAsync(repo, from, candidate, []) is { } apart) return Not(CarryStatus.Refused, "The candidate is not a change to the earlier head. " + apart);

        var merge = await Git(repo, ["merge-tree", "--write-tree", "--name-only", "--no-messages", "--merge-base=" + from, onto, candidate], ct, max: 1 << 20);
        var lines = merge.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (merge.ExitCode == 1 && lines.Count > 1 && GitIds.Full(lines[0]))
            return Not(CarryStatus.Conflict, "The change doesn't apply to the pull request's branch as it was rewritten: the two change the same thing. It has to be made again there.", [.. lines.Skip(1).TakeWhile(l => l.Length > 0).Distinct(StringComparer.Ordinal)]);
        if (merge.ExitCode == 129) return Not(CarryStatus.Unsupported, "This git can't carry a change over without a working folder: that needs git 2.40 or later.");
        if (merge.ExitCode != 0 || !GitIds.Full(lines[0])) return Not(CarryStatus.Failed, "Git couldn't carry the change over: " + merge.Error.Trim());

        var made = await Git(repo, ["commit-tree", "--no-gpg-sign", lines[0], "-p", onto, "-m", $"LlamaTree engineering run: the change of {GitIds.Short(candidate)}, carried over to a rewritten branch. To be shown and decided again."], ct, environment: CandidateBuilder.Identity);
        if (!made.Ok || !GitIds.Full(made.Text.Trim())) return Not(CarryStatus.Failed, "Git couldn't record the carried change: " + made.Error.Trim());
        var commit = made.Text.Trim();
        if (await DiffAsync(repo, onto, commit, ct) is not { } diff || await DiffAsync(repo, from, candidate, ct) is not { } before)
            return Not(CarryStatus.Failed, "The carried change can't be shown as a diff, so there is nothing to decide on.");
        if (await PullRequestHeads.PinAsync(repo, runId, PullRequestRefs.CarriedName(id), commit, ct) is not { } pinned) return Not(CarryStatus.Failed, "Git couldn't keep the carried change for the run.");
        static string Digest(string text) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        return new(CarryStatus.Carried, $"The change is carried over as {GitIds.Short(commit)}, on {GitIds.Short(onto)}. It is a new candidate with a diff of its own: what was decided of {GitIds.Short(candidate)} is not decided of it.",
            commit, pinned.Tree, pinned.Ref, diff, Digest(diff), Digest(before));
    }

    private static async Task<string?> DiffAsync(string repo, string from, string to, CancellationToken ct) =>
        await Git(repo, ["diff", "--no-ext-diff", "--no-textconv", GitService.PlainSubmoduleDiff, from, to, "--"], ct, max: 4 << 20) is { Ok: true, Truncated: false } diff ? diff.Text : null;

    // ---------------------------------------------------------------- a folder to look at it in

    /// <summary>
    /// Writes the files of <paramref name="commit"/> into <paramref name="folder"/>, a new or empty folder that is
    /// not inside the checkout: through an index of its own, so the repository's index, folder, branches and list of
    /// worktrees aren't involved, and no checkout hook runs. The folder is nobody's: it is thrown away
    /// (<see cref="Discard"/>) when what it was made for is done. Null when written; else why not.
    /// </summary>
    public static async Task<string?> WriteOutAsync(string repo, string commit, string folder, CancellationToken ct = default)
    {
        if (!GitIds.Full(commit) || await CandidateBuilder.TreeOfAsync(repo, commit) is not { } tree) return "That commit isn't in the repository.";
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return "That is not a folder's path."; }
        if (File.Exists(full) || Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any()) return "That folder isn't empty: a copy is written only into a folder of its own.";
        if (await GitService.GetTopLevelAsync(repo) is not { } top) return "That isn't a repository with a folder of its own.";
        if (Inside(full, top)) return "A copy is never written inside the checkout.";

        var index = full + ".index";
        var env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index, ["GIT_WORK_TREE"] = full };
        try
        {
            Directory.CreateDirectory(full);
            var read = await Git(repo, ["read-tree", tree], ct, environment: env);
            var written = read.Ok ? await PullRequestHeads.GitAsync(repo, ["checkout-index", "-a", "-u"], ct, TimeSpan.FromMinutes(10), environment: env) : read;
            return written.Ok ? null : "The commit's files couldn't be written out: " + written.Error.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "The folder couldn't be made: " + ex.Message; }
        finally
        {
            try { File.Delete(index); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or under it, as the folders really are.</summary>
    private static bool Inside(string path, string folder)
    {
        static string Real(string p)
        {
            // What isn't there yet has no real name of its own: its nearest folder that is there has.
            var (at, rest) = (Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)), "");
            while (!Directory.Exists(at) && Path.GetDirectoryName(at) is { Length: > 0 } up) (at, rest) = (up, Path.Combine(Path.GetFileName(at), rest));
            return Path.TrimEndingDirectorySeparator(Path.Combine(OriginPaths.Real(at), rest));
        }
        var (a, b) = (Real(path), Real(folder));
        var how = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return a.Equals(b, how) || a.StartsWith(b + Path.DirectorySeparatorChar, how);
    }

    /// <summary>Throws a folder <see cref="WriteOutAsync"/> made away. A link inside it is removed, not followed.</summary>
    public static void Discard(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------------------------------------------------------------- against an explicit target, as a landing is prepared

    /// <summary>
    /// What <see cref="EngineeringLandings.PrepareAsync"/> does for the branch checked out in a folder, for a target
    /// that is given: <paramref name="candidate"/> combined with the commit <paramref name="target"/>, checked by the
    /// run's own checks and held against the tests of both. No folder is read: the target is the pinned base,
    /// whatever anyone has checked out.
    /// </summary>
    /// <param name="branch">The branch the target is, to show; null when it has none.</param>
    public static Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> LandingAsync(EngineeringRun run, string candidate, string target, string? branch, CheckRunner checks, string id, DateTime now, CancellationToken ct = default) =>
        EngineeringLandings.PrepareAtAsync(run, candidate, () => Task.FromResult<(string? Tip, string? Branch)>((target, branch)), checks, id, now, ct);
}
