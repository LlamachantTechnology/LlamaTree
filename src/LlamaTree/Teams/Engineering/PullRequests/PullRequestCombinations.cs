using System.Security.Cryptography;
using System.Text;
using LlamaTree.Git;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// A pull request's candidate C combined with the target B it is into, both as pinned (<see cref="PullRequestPins"/>):
/// made in Git's object store, so no folder, index or branch of anyone's is involved, and written out to look at or
/// test only into a folder of its own that is thrown away (<see cref="WriteOutAsync"/>). The combination is a commit
/// of its own, kept where nothing is published from and saying so in its message. On a conflict it says where, what
/// each of the three inputs has there, and which of it a task may settle within what the person granted; a
/// resolution is taken only as a proposal explained by a diff. Before work is scheduled, before a candidate's result
/// is accepted and before publication is prepared, the head and base are held against what was last read from
/// GitHub (the three "Before…" here; the last is the one way anything is ever allowed to be sent).
/// <para>
/// Every operation here asks first whether the repository's settings are trusted, and runs nothing where they
/// aren't. Whether they are or not, every git command this class and <see cref="PullRequestHeads"/> start is
/// started so (<see cref="PullRequestHeads.SafeEnvironment"/>) that it runs no hook (the hooks' folder is an empty
/// one of the app's own), no merge driver (files are merged with no attributes at all, and the driver for a file
/// with none is git's own whatever "merge.default" says), no filter or line-ending conversion when files are
/// written out, no diff or text-conversion program (each diff says so), no signature check and no upkeep on the
/// side; and reads every commit as it is, never as a replace ref or a graft would have it. A repository that has
/// only part of its history (a shallow one) is refused wherever a history is judged.
/// </para>
/// <para>
/// What can still run, said so that the sentence above is true as written. (1) The fetch
/// (<see cref="PullRequestHeads.FetchAsync"/>) is the one command that talks to a remote, and git starts for it what
/// the person's and the repository's settings name for reaching one: "core.sshCommand" or GIT_SSH, "core.gitProxy",
/// "http.proxy" and the like, a credential helper where git still asks one, "remote.NAME.uploadpack", a remote
/// helper for the address's scheme ("remote.NAME.vcs", "url.*.insteadOf" decide which), and for a remote that is a
/// folder git-upload-pack there under that folder's own settings ("uploadpack.packObjectsHook" is read only from
/// the person's and the system's). None of these is neutralised, since the person's own way to their host is among
/// them; the fetch is asked for only where the settings are trusted, and what it brought is held against the
/// observed ids. (2) What is not started here: what the steps of the run's checks run in <see cref="LandingAsync"/>
/// (the checker's own git commands, which write the commit out, are started as the ones here are: see there),
/// and the reads the trust check itself makes. (3) A file-system monitor or a program named by "core.fsmonitor" is turned off, a sparse checkout is not
/// honoured, and "ext::" addresses are never allowed. (4) Git writes no trace: every variable that turns one on is
/// set to off, which outranks a file the person's settings name for one ("trace2.eventTarget" and the like).
/// (5) What a commit changes is read with nothing of a submodule ignored, whatever "diff.ignoreSubmodules" or a
/// .gitmodules says, and by git's plain commands, which read no settings for how a diff is shown.
/// </para>
/// <para>
/// What an operation makes under an id is held by the window it was given until that window is told the run was
/// saved (<see cref="PullRequestHeads.Saved"/>): until then no sweep removes it, whatever it is told is referenced.
/// </para>
/// </summary>
internal static partial class PullRequestCombinations
{
    /// <summary>What the message of every commit made here to be tested carries: found again whatever became of the ref that kept it.</summary>
    public const string Marker = "LlamaTree-Disposable:";

    /// <summary>How many of a carried change's commits are kept by author and message, and how much of each message.</summary>
    public const int MaxSquashed = 50, MaxMessage = 2000;

    private const string Zero = PullRequestHeads.Zero;

    private static Task<GitResult> Git(PullRequestHeadsOptions options, string repo, IEnumerable<string> args, CancellationToken ct, int? max = null, IReadOnlyDictionary<string, string?>? environment = null,
        string? stdin = null, IReadOnlyList<(string Key, string Value)>? settings = null, TimeSpan? timeout = null) =>
        PullRequestHeads.GitAsync(options, repo, args, ct, timeout, max, environment, stdin, settings: settings);

    private static string Message(string runId, string id) =>
        $"LlamaTree engineering run: a pull request's candidate combined with its target, to be tested. Not to be published.\n\n{Marker} {runId}/{id}";

    /// <summary>Why nothing is run in <paramref name="repo"/> for <paramref name="action"/> (<see cref="PullRequestHeads.GateAsync"/>); null when it may be.</summary>
    private static async Task<(string Status, string Why)?> Closed(PullRequestHeadsOptions options, string repo, string action) =>
        await PullRequestHeads.GateAsync(options, repo, action) is var gate && gate.Status != null ? (gate.Status, gate.Why ?? "") : null;

    private static async Task<bool> InsideAsync(PullRequestHeadsOptions options, string repo, string ancestor, string commit, CancellationToken ct) =>
        (await Git(options, repo, ["merge-base", "--is-ancestor", ancestor, commit], ct)).ExitCode == 0;

    /// <summary>
    /// Merges two commits in Git's object store with no attributes read from anywhere a commit or a folder could
    /// put them (<paramref name="empty"/>: the tree with nothing in it), so by git's own rules for text and binaries
    /// and by no driver. The tree, and on a conflict the paths.
    /// </summary>
    private static async Task<(int Exit, string? Tree, IReadOnlyList<string> Conflicts, string Error)> MergeTreeAsync(PullRequestHeadsOptions options, string repo, string empty, string ours, string theirs, string? common, CancellationToken ct)
    {
        string[] onto = common == null ? [] : ["--merge-base=" + common];
        // Compared the one way whatever the person's settings say (a newer git reads "diff.algorithm" for a merge too): the way a conflict's regions are laid out again later (LayoutAsync).
        var merge = await Git(options, repo, ["--attr-source=" + empty, "merge-tree", "--write-tree", "--name-only", "--no-messages", .. onto, ours, theirs], ct, max: 1 << 20, settings: [("diff.algorithm", "histogram")]);
        var lines = merge.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        return merge.ExitCode is 0 or 1 && GitIds.Full(lines[0]) && !merge.Truncated
            ? (merge.ExitCode, lines[0], [.. lines.Skip(1).TakeWhile(l => l.Length > 0).Distinct(StringComparer.Ordinal)], "")
            : (merge.ExitCode is 0 or 1 ? 2 : merge.ExitCode, null, [], merge.ExitCode == 129 ? "This git can't merge without a working folder and without the folder's attributes: that needs git 2.41 or later." : merge.Error.Trim());
    }

    // ---------------------------------------------------------------- combining

    /// <summary>
    /// Combines <paramref name="candidate"/> with the base of <paramref name="pins"/>, for the head of those pins.
    /// The candidate has to be a change to that head and nothing else (<see cref="HistoryAsync"/>). GitHub's test
    /// merge, when one is named, is told apart and never an input. An id keeps what it was first given: asked again
    /// for the same candidate the answer is the one there was, for another it is refused. Never throws for what git
    /// does.
    /// </summary>
    /// <param name="window">The window this is done in: it holds the id until the run is saved.</param>
    /// <param name="id">A fresh id (<see cref="PullRequestRefs.Id"/>): an earlier combination keeps its own.</param>
    /// <param name="testMerge">M as last read from GitHub, when there is one.</param>
    /// <param name="grant">What was granted for settling conflicts: it decides only what is said of each conflict.</param>
    /// <param name="terms">What the run says of the candidate's history: the merges that were approved, the refs that are its own.</param>
    public static async Task<PullRequestCombination> PrepareAsync(PullRequestHeads window, string repo, string runId, string id, PullRequestPins pins, string candidate, PrTestMerge? testMerge = null,
        ResolutionGrant? grant = null, CandidateTerms? terms = null, CancellationToken ct = default)
    {
        var options = window.Options;
        var (head, target) = (pins.Head.Commit, pins.Base.Commit);
        var none = new PullRequestCombination(id, runId, CombinationState.Unknown, head, candidate, null, target, pins.Base.Tree, null, null, [], null, testMerge?.Commit, [], null, null, [], "");
        PullRequestCombination As(string state, string note) => none with { State = state, Note = note };

        if (!PullRequestRefs.Run(runId) || !PullRequestRefs.Id(id) || pins.RunId != runId) return As(CombinationState.Refused, "A combination is named by the app's own ids, and is of the run its pins are of.");
        if (!GitIds.Full(candidate)) return As(CombinationState.Refused, "A candidate is named by its full commit id.");
        if (await Closed(options, repo, "combine the pull request's candidate with its target") is { } gate)
            return As(gate.Status == HeadsStatus.Untrusted ? CombinationState.Untrusted : CombinationState.Unknown, gate.Why!);
        if (await window.KeepAsync(runId, id) is { } busy) return As(CombinationState.Refused, busy);
        if (testMerge is { } m && (candidate == m.Commit || target == m.Commit || head == m.Commit))
            return As(CombinationState.Refused, "That is GitHub's own test merge of the pull request. It is never what is combined, tested as the combination, or published: a candidate is a change made on the pull request's head.");
        if ((await HistoryAsync(options, repo, runId, head, candidate, terms, ct)).Problem is { } apart)
            return As(CombinationState.Refused, "The candidate is not a change to the pull request's head as it was pinned, and nothing else. " + apart);
        if (await PullRequestHeads.TreeAsync(options, repo, candidate) is not { } candidateTree) return As(CombinationState.Unknown, "Git couldn't read the candidate.");
        // The candidate is kept for as long as this combination is: by itself, whatever the combination comes to.
        var pinned = await PullRequestHeads.PinAsync(options, repo, runId, PullRequestRefs.CandidateName(id), candidate, ct);
        if (pinned.Pin == null)
            return pinned.Problem == HeadsStatus.AlreadyPinned
                ? As(CombinationState.Refused, $"The combination {id} already keeps another candidate. What a name was given doesn't move: another candidate is combined under an id of its own.")
                : As(CombinationState.Unknown, "Git couldn't keep the candidate for the run.");
        none = none with { CandidateTree = candidateTree };

        if (await InsideAsync(options, repo, target, candidate, ct))
            return none with { State = CombinationState.UpToDate, Tree = candidateTree, Note = "The candidate already holds the target, so there is nothing to combine: the candidate itself is what is tested." };
        if (await InsideAsync(options, repo, candidate, target, ct)) return As(CombinationState.Taken, "The target already holds the candidate.");

        var common = await Git(options, repo, ["merge-base", target, candidate], ct);
        var onto = common.Ok && GitIds.Full(common.Text.Trim()) ? common.Text.Trim() : null;
        if (onto == null) return As(CombinationState.Unknown, "The candidate and the target build on nothing in common, so they aren't combined.");
        // Before anything is merged: where the repository's attributes would have git merge some other way.
        var attributes = await MergeAttributesAsync(options, repo, target, candidate, onto, ct);
        if (attributes.Problem != null) return As(CombinationState.Unknown, attributes.Problem);
        if (attributes.OwnFile)
            return none with
            {
                State = CombinationState.Refused, Review = [HumanReview.MergeAttribute],
                Note = "This repository has attributes of its own in no commit (info/attributes in its folder). Git can't be told to leave them out, and whatever they say (how files are merged, what is text, how long a conflict's marks are) changes what git makes of this merge or what is judged of it: nothing is merged here until that file says nothing.",
            };
        if (attributes.Custom.Count > 0)
        {
            var handed = attributes.Custom.Select(p => new ConflictPath(p, ConflictKind.Other, Reasons(p, ConflictKind.Other, grant, [HumanReview.MergeAttribute], options), null, null, null, Found: [HumanReview.MergeAttribute])).ToList();
            return none with
            {
                State = CombinationState.Conflict, Conflicts = handed, MergeBase = onto, Review = [.. handed.SelectMany(p => p.Human).Distinct(StringComparer.Ordinal)],
                Note = $"Both sides change {string.Join(", ", attributes.Custom.Take(10))}{(attributes.Custom.Count > 10 ? "…" : "")}, and the repository's committed attributes hand the merging of that to something else than git's own way with text. Nothing is merged here, by that or without it: a person has to look.",
            };
        }
        if (await EmptyTreeAsync(options, repo, ct) is not { } empty) return As(CombinationState.Unknown, "Git couldn't be told to merge without attributes, so nothing is merged.");

        // The target first, then the candidate: what the pull request's merge into its base would be.
        var merged = await MergeTreeAsync(options, repo, empty, target, candidate, null, ct);
        if (merged.Exit == 1)
        {
            var (paths, auto) = await ConflictsAsync(options, repo, empty, target, candidate, grant, merged.Conflicts, ct);
            return none with
            {
                State = CombinationState.Conflict, Conflicts = paths, AutoTree = auto, MergeBase = onto,
                Review = [.. paths.SelectMany(p => p.Human).Distinct(StringComparer.Ordinal)],
                Note = $"The candidate and the target change the same thing in {string.Join(", ", paths.Take(10).Select(p => Named(p.Path)))}{(paths.Count > 10 ? "…" : "")}. There is no combination to test.",
            };
        }
        if (merged.Exit != 0 || merged.Tree is not { } tree) return As(CombinationState.Unknown, "The candidate couldn't be combined with the target: " + merged.Error);

        // A commit of its own: not the candidate, not GitHub's, and with exactly the two it was made of as parents.
        var kept = PullRequestRefs.Disposable(runId, id);
        var commit = await PullRequestHeads.ObjectAtAsync(options, repo, kept, ct);
        if (commit != null)
        {
            // Asked again: the combination there was, when it is of these very two and came to this very tree.
            if (await PullRequestHeads.ParentsAsync(options, repo, commit, ct) is not [var one, var two] || one != target || two != candidate || await PullRequestHeads.TreeAsync(options, repo, commit) != tree)
                return As(CombinationState.Refused, $"The combination {id} was already made of something else. What a name was given doesn't move: this is combined under an id of its own.");
        }
        else
        {
            var made = await Git(options, repo, ["commit-tree", "--no-gpg-sign", tree, "-p", target, "-p", candidate, "-m", Message(runId, id)], ct, environment: CandidateBuilder.Identity);
            if (!made.Ok || !GitIds.Full(made.Text.Trim())) return As(CombinationState.Unknown, "Git couldn't record the combination: " + made.Error.Trim());
            commit = made.Text.Trim();
            if (commit == testMerge?.Commit || commit == candidate || commit == target) return As(CombinationState.Unknown, "The combination that was made is not a commit of its own.");
            var keep = await Git(options, repo, ["update-ref", "--no-deref", kept, commit, Zero], ct);
            if (!keep.Ok) return As(CombinationState.Unknown, "Git couldn't keep the combination to be tested: " + keep.Error.Trim());
        }
        return none with
        {
            State = CombinationState.Clean, Commit = commit, Tree = tree, Parents = [target, candidate], Ref = kept,
            Note = $"The candidate {GitIds.Short(candidate)} and the target {GitIds.Short(target)} merge by themselves, as {GitIds.Short(commit)}: a commit made to be tested, which is never published.",
        };
    }

    /// <summary>
    /// The paths in conflict between <paramref name="ours"/> and <paramref name="theirs"/>, each with its kind, what
    /// the three inputs have there and what was found of the path itself, and the tree git wrote with the conflicts
    /// marked. Where git's own account can't be read, the paths as <paramref name="known"/> names them, every one a
    /// person's to look at.
    /// </summary>
    private static async Task<(IReadOnlyList<ConflictPath> Paths, string? AutoTree)> ConflictsAsync(PullRequestHeadsOptions options, string repo, string empty, string ours, string theirs, ResolutionGrant? grant, IReadOnlyList<string> known, CancellationToken ct)
    {
        (IReadOnlyList<ConflictPath>, string?) Unread() => ([.. known.Select(p => new ConflictPath(p, ConflictKind.Other, [.. Reasons(p, ConflictKind.Other, grant, options: options)], null, null, null))], null);
        // The tree, a NUL; each "mode object stage TAB path" NUL; an empty one; then for each thing git says, how many
        // paths, the paths, what kind of thing in a few fixed words, and the sentence, each ending in a NUL.
        var merge = await Git(options, repo, ["--attr-source=" + empty, "merge-tree", "--write-tree", "-z", ours, theirs], ct, max: 8 << 20);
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

        // What the committed attributes of either side say of these paths, and whether a side keeps one by Git LFS.
        var found = stages.Keys.ToDictionary(p => p, _ => new SortedSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var side in new[] { ours, theirs })
        {
            if (await AttributesAsync(options, repo, side, stages.Keys, ["linguist-generated", "filter", "merge"], ct) is not { } attributes) return Unread();
            foreach (var (path, attribute, value) in attributes)
            {
                if (!found.TryGetValue(path, out var of)) continue;
                if (attribute == "linguist-generated" && value is "set" or "true") of.Add(HumanReview.Generated);
                if (attribute == "filter" && value == "lfs") of.Add(HumanReview.Lfs);
                if (attribute == "merge" && !PlainMerge(value)) of.Add(HumanReview.MergeAttribute);
            }
        }
        foreach (var (path, at) in stages)
            foreach (var blob in at.Where(s => s is { Mode: "100644" or "100755" }).Select(s => s!.Value.Blob).Distinct(StringComparer.Ordinal))
                if (await LfsPointerAsync(options, repo, blob, ct)) found[path].Add(HumanReview.Lfs);

        // A name both sides have and the base has not: where either side came to it by renaming another file, two
        // files were brought onto one name, which is no adding of the same file twice and nothing a task settles.
        var renamed = new HashSet<string>(StringComparer.Ordinal);
        if (stages.Values.Any(at => at[0] == null && at[1] != null && at[2] != null))
        {
            var common = await Git(options, repo, ["merge-base", ours, theirs], ct);
            if (!common.Ok || !GitIds.Full(common.Text.Trim())) return Unread();
            foreach (var side in new[] { ours, theirs })
            {
                var moved = await Git(options, repo, ["diff-tree", "-r", "-M", "--diff-filter=R", "--name-status", "-z", "--no-ext-diff", "--no-textconv", common.Text.Trim(), side, "--"], ct, max: 8 << 20);
                if (!moved.Ok || moved.Truncated) return Unread();
                var told = moved.Text.Split('\0');
                for (var at = 0; at + 2 < told.Length; at += 3) renamed.Add(told[at + 2]);
            }
        }

        return ([.. stages.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s =>
        {
            var kinds = said.GetValueOrDefault(s.Key) ?? [];
            bool Says(string word) => kinds.Any(k => k.StartsWith("CONFLICT", StringComparison.Ordinal) && k.Contains(word, StringComparison.Ordinal));
            var (b, o, t) = (s.Value[0], s.Value[1], s.Value[2]);
            var modes = s.Value.Where(v => v != null).Select(v => v!.Value.Mode).ToList();
            var kind = modes.Contains("160000") || Says("submodule") ? ConflictKind.Submodule
                : Says("binary") ? ConflictKind.Binary
                : Says("delete") || b != null && (o == null || t == null) ? ConflictKind.Delete
                : Says("rename") || b == null && renamed.Contains(s.Key) ? ConflictKind.Rename
                : modes.Any(m => m is not ("100644" or "100755")) || kinds.Any(k => k.StartsWith("CONFLICT", StringComparison.Ordinal) && !k.Contains("contents", StringComparison.Ordinal)) || o == null || t == null ? ConflictKind.Other
                : b == null ? ConflictKind.AddAdd : ConflictKind.Content;
            IReadOnlyList<string> of = [.. found[s.Key]];
            return new ConflictPath(s.Key, kind, [.. Reasons(s.Key, kind, grant, of, options)], b?.Blob, o?.Blob, t?.Blob, o?.Mode, t?.Mode, of);
        })], parts[0]);
    }

    // ---------------------------------------------------------------- conflicts

    /// <summary>
    /// Whether a task may be given the conflicts of <paramref name="combination"/> to settle under <paramref name="grant"/>:
    /// only when one was granted and every path in conflict is a text file, within it, that no rule keeps for a
    /// person (a delete against a change, a binary, a submodule, a generated or protected file, one kept by Git LFS,
    /// one whose merging the attributes hand to a driver, anything outside the grant). One such path and the whole
    /// is a person's: a task is not given half of a conflict.
    /// </summary>
    /// <param name="options">What the preparation was given: it carries what the person named for the project as never changed.</param>
    public static ResolutionPlan Plan(PullRequestCombination combination, ResolutionGrant? grant, PullRequestHeadsOptions? options = null)
    {
        if (combination.State != CombinationState.Conflict || combination.Conflicts.Count == 0) return new(false, [], [], "There is no conflict to settle.");
        var paths = combination.Conflicts.Select(p => p with { Human = [.. Reasons(p.Path, p.Kind, grant, p.Found, options)] }).ToList();
        var human = paths.Where(p => p.Human.Count > 0).ToList();
        return human.Count == 0
            ? new(true, [.. paths.Select(p => p.Path)], [], $"A task may propose how to settle {paths.Count} file{(paths.Count == 1 ? "" : "s")}, and may change nothing else. What it proposes is shown as a diff before anything is made of it.")
            : new(false, [], human, grant is not { Scope.Count: > 0 } ? "No one granted settling conflicts here, so they are a person's to settle."
                : $"A person has to look at {string.Join(", ", human.Take(10).Select(p => $"{Named(p.Path)} ({string.Join(", ", p.Human)})"))}{(human.Count > 10 ? "…" : "")}. No task is given the conflict.");
    }

    /// <summary>
    /// Takes the tree of <paramref name="resolved"/> as a proposal for settling the conflicts of <paramref name="combination"/>.
    /// It is taken only when a task was permitted at all (<see cref="Plan"/>) and, for every file in conflict:
    /// it is changed from what git left, and nothing beside the files in conflict is; it is still a file of the kind
    /// one of the two sides has (never a link, never another kind); it is not one side's whole, nor one side's with
    /// only blanks and line endings changed (taking a side wholesale is a decision, and a person's); and no line of
    /// it looks like a conflict's mark where git would have written one, nor can't be told from one
    /// (<see cref="MarkersAsync"/>). Nothing is taken while the repository's own attributes file says anything, since
    /// the diff that explains a proposal is made with no attributes of a commit's or the working folder's, and that
    /// one file can't be left out. Then it is a commit to be tested, with the target and the candidate as parents, kept as
    /// any combination is, and <see cref="PullRequestCombination.Explanation"/> is the diff that shows what was
    /// chosen against both. Anything else leaves the conflict as it was, with why in
    /// <see cref="PullRequestCombination.Review"/>.
    /// <para>
    /// A proposal is kept under an id, and what an id was given doesn't move. The first is kept under the
    /// combination's own id. A second, different one is refused there and has to be given <paramref name="id"/>, an
    /// id of its own: the first stays as it was, for whatever names it. The same proposal again is the answer there was.
    /// </para>
    /// </summary>
    public static async Task<PullRequestCombination> ResolveAsync(PullRequestHeads window, string repo, PullRequestCombination combination, string resolved, ResolutionGrant? grant, string? id = null, CancellationToken ct = default)
    {
        var options = window.Options;
        // Why this proposal was not taken, and only that: what was said of the conflict when it was read (under another grant, or none) is not said again as if it were of this.
        PullRequestCombination Not(string note, params string[] review) => combination with { Note = note, Review = [.. review.Distinct(StringComparer.Ordinal)] };
        id ??= combination.Id;
        if (combination.State != CombinationState.Conflict || combination.AutoTree is not { } auto) return Not("There is no conflict here that a resolution could be proposed for.");
        if (!PullRequestRefs.Run(combination.RunId) || !PullRequestRefs.Id(combination.Id) || !PullRequestRefs.Id(id)) return Not("A proposal is named by the app's own ids.");
        if (await Closed(options, repo, "take a proposed resolution") is { } gate) return Not(gate.Why!);
        if (await window.KeepAsync(combination.RunId, id) is { } busy) return Not(busy);
        if (await OwnAttributesAsync(options, repo, ct) is not { } own) return Not("The repository's own attributes file couldn't be read, so no proposal is taken.", HumanReview.Unexplained);
        if (own.Count > 0)
            return Not("This repository has attributes of its own in no commit (info/attributes in its folder). Git can't be told to leave them out, and they could hide what a proposal changes from the diff that explains it, or change what is judged of a conflict's marks: no proposal is taken until that file says nothing.", HumanReview.MergeAttribute);
        var plan = Plan(combination, grant, options);
        if (!plan.TaskPermitted) return Not(plan.Why, [.. plan.Human.SelectMany(p => p.Human)]);
        if (!GitIds.Full(resolved) || await PullRequestHeads.TreeAsync(options, repo, resolved) is not { } tree) return Not("The proposed resolution is not a commit that is here.");
        // What git left is read from git again, not taken from what was written down of it.
        if (await EmptyTreeAsync(options, repo, ct) is not { } empty || await MergeTreeAsync(options, repo, empty, combination.Target, combination.Candidate, null, ct) is var again && (again.Exit != 1 || again.Tree != auto))
            return Not("The conflict is not what git makes of the target and the candidate now, so nothing is taken as settling it.", HumanReview.Unexplained);

        var diff = await Git(options, repo, ["diff-tree", "-r", "--no-commit-id", "--no-ext-diff", "--no-textconv", "--ignore-submodules=none", "--no-renames", "--name-only", "-z", auto, tree, "--"], ct, max: 4 << 20);
        if (!diff.Ok || diff.Truncated) return Not("Git couldn't list what the proposed resolution changes.", HumanReview.Unexplained);
        var changed = diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var beside = changed.Where(p => !plan.TaskScope.Contains(p, StringComparer.Ordinal)).Order(StringComparer.Ordinal).ToList();
        if (beside.Count > 0)
            return Not($"The proposed resolution changes {beside.Count} file{(beside.Count == 1 ? "" : "s")} that were not in conflict ({string.Join(", ", beside.Take(10).Select(Named))}{(beside.Count > 10 ? "…" : "")}). That is more than settling the conflict: a person has to look.", HumanReview.ScopeExpansion);
        async Task<string?> TextAsync(string? blob) => blob != null && await Git(options, repo, ["cat-file", "blob", blob], ct, max: 8 << 20) is { Ok: true, Truncated: false } text ? text.Text : null;
        // Every place git marked, with which side was taken there: what a diff against both sides doesn't show where one side was taken whole.
        var places = new System.Text.StringBuilder();
        var sameText = 0;
        foreach (var path in combination.Conflicts)
        {
            // The two sides have the same text there: no line is in conflict and git marked none. What is in conflict is whether the file may be run.
            var same = path.Ours != null && path.Ours == path.Theirs;
            if (!changed.Contains(path.Path) && !same) return Not($"{Named(path.Path)} is as git left it, with the conflict still marked in it.", HumanReview.MarkersLeft);
            var entry = await Git(options, repo, ["ls-tree", "-z", tree, "--", path.Path], ct);
            if (!entry.Ok) return Not($"{Named(path.Path)} as proposed can't be read.", HumanReview.Unexplained);
            if (entry.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries) is not [var line] || line.Split('\t', 2) is not [var info, var name] || name != path.Path || info.Split(' ') is not [var mode, var type, var blob])
                return Not($"The proposed resolution deletes {Named(path.Path)}, or puts something else than a file there. A file in conflict is not settled by removing it: a person has to look.", HumanReview.AmbiguousDelete);
            if (type != "blob" || mode is not ("100644" or "100755") || mode != path.OursMode && mode != path.TheirsMode)
                return Not($"The proposed resolution changes what kind of file {Named(path.Path)} is ({mode}): a link, or a file that may or may not be run, where neither side has that. That is not settling what the two sides wrote: a person has to look.", HumanReview.ModeChange);
            static string May(string? of) => of == "100755" ? "may be run" : "may not be run";
            if (path.Base == null && path.OursMode != path.TheirsMode)
            {
                // Both added it, one as a program. A proposal never makes a program of a file the target has as none.
                if (mode == "100755" && path.OursMode != "100755")
                    return Not($"{Named(path.Path)} as proposed may be run as a program. Both sides added the file, the candidate's as one that may be run and the target's as one that may not: whether a file the target has as no program becomes one is a person's to decide.", HumanReview.ModeChange);
                places.Append($"{Named(path.Path)}: both sides added it, the target's as a file that {May(path.OursMode)} and the candidate's as one that {May(path.TheirsMode)}; as proposed it {May(mode)}.\n");
            }
            if (same)
            {
                if (blob != path.Ours)
                    return Not($"Git marked no place in {Named(path.Path)}: the two sides have the same text there, and what is in conflict is something else (whether the file may be run). The proposal has another text than both have. "
                        + "Settling a conflict changes only what is in conflict: a person has to look.", HumanReview.BeyondConflict);
                places.Append($"{Named(path.Path)} as taken: {blob}, the text both sides have.\n");
                sameText++;
                continue;
            }
            if (blob == path.Ours || blob == path.Theirs)
                return Not($"The proposed resolution takes {Named(path.Path)} whole from one side ({(blob == path.Ours ? "the target's" : "the candidate's")}), which drops what the other side did there. That is a person's to decide.", HumanReview.OneSideWhole);
            if (await TextAsync(blob) is not { } text || await TextAsync(path.Ours) is not { } ours || await TextAsync(path.Theirs) is not { } theirs)
                return Not($"{Named(path.Path)} as proposed, or as a side has it, can't be read to see what was made of the two.", HumanReview.Unexplained);
            // What is shown of it is its text: bytes that are no text in UTF-8 would be shown as something else than they are.
            if (await Git(options, repo, ["cat-file", "blob", blob], ct, max: 8 << 20) is not { Ok: true, Truncated: false } bytes) return Not($"{Named(path.Path)} as proposed can't be read.", HumanReview.Unexplained);
            try { new System.Text.UTF8Encoding(false, true).GetCharCount(bytes.Output); }
            catch (System.Text.DecoderFallbackException)
            {
                return Not($"{Named(path.Path)} as proposed is not valid UTF-8: it has bytes that are no character, so what it says can't be shown as it is. A person has to look.", HumanReview.Unexplained);
            }
            if (Normal(text) == Normal(ours) || Normal(text) == Normal(theirs))
                return Not($"The proposed resolution takes {Named(path.Path)} whole from one side ({(Normal(text) == Normal(ours) ? "the target's" : "the candidate's")}) but for blanks and line endings, which drops what the other side did there. That is a person's to decide.", HumanReview.OneSideWhole);
            // A line that looks like a conflict's mark, where git would have written one (MarkersAsync).
            switch (await MarkersAsync(options, repo, path.Base, path.Ours!, path.Theirs!, text, ct))
            {
                case MarkerVerdict.None: break;
                case MarkerVerdict.Left:
                    return Not($"{Named(path.Path)} as proposed has a line that looks like a conflict marker, and nothing of the file's own where it stands is like it (in a place that was in conflict, or anywhere else in the file).", HumanReview.MarkersLeft);
                case MarkerVerdict.Lone:
                    return Not($"{Named(path.Path)} as proposed has more lines in the form of a conflict marker of another size than git writes here (three or more of \"<\", \">\", \"|\" or \"=\") than the file's own text has: than the lines both sides agree on and, where they were in conflict, the side with more of them. One of them may be a mark that a tool left, or a line of the resolution's own (a doctest, a heading's underline): a person has to look.", HumanReview.MarkerUnclear);
                case MarkerVerdict.Unclear:
                    return Not($"{Named(path.Path)} as proposed has a line that looks like a conflict marker where the two sides were in conflict, and the file's own text has a line like it at that very place (a title underlined with seven \"=\", say). Whether it is the file's own line or a marker that was left can't be told here: a person has to look.", HumanReview.MarkerUnclear);
                case MarkerVerdict.OldGit:
                    return Not($"{Named(path.Path)} as proposed has a line that looks like a conflict marker. Saying whether it is one that was left needs git {MarkersNeed} or later (git merge-file --object-id), and the git here is older: update Git, or a person looks.", HumanReview.NewerGit);
                default:
                    return Not($"Whether a line of {Named(path.Path)} as proposed that looks like a conflict marker is one that was left couldn't be told.", HumanReview.Unexplained);
            }
            // Outside the places in conflict it is what git merged: nothing one side did elsewhere in the file, or to whether it may be run, is dropped or changed (SettledAsync).
            var settled = await SettledAsync(options, repo, path, mode, blob, auto, ct);
            if (settled.Why is { } beyond) return Not(beyond, settled.Review ?? HumanReview.Unexplained);
            places.Append(settled.Places);
        }

        var kept = PullRequestRefs.Disposable(combination.RunId, id);
        var commit = await PullRequestHeads.ObjectAtAsync(options, repo, kept, ct);
        if (commit != null)
        {
            if (await PullRequestHeads.ParentsAsync(options, repo, commit, ct) is not [var one, var two] || one != combination.Target || two != combination.Candidate || await PullRequestHeads.TreeAsync(options, repo, commit) != tree)
                return Not($"Another proposal is already kept as {id}. What a name was given doesn't move: a second proposal is given an id of its own, and the first stays as it was.");
        }
        else
        {
            var made = await Git(options, repo, ["commit-tree", "--no-gpg-sign", tree, "-p", combination.Target, "-p", combination.Candidate, "-m", Message(combination.RunId, id)], ct, environment: CandidateBuilder.Identity);
            if (!made.Ok || !GitIds.Full(made.Text.Trim())) return Not("Git couldn't record the proposed resolution: " + made.Error.Trim());
            commit = made.Text.Trim();
        }
        // Against both parents at once: what was chosen where the two differed. With no attributes of a commit's or
        // of the working folder's: none of them can call a text a binary and so keep it out of what is shown.
        // And with no setting that can: every git here is started with the settings that leave what is a text to
        // the bytes (PullRequestHeads.Safe). "--text" is given too, though a diff against two parents goes by the settings alone.
        var shown = await Git(options, repo, ["--attr-source=" + empty, "diff-tree", "--cc", "--no-commit-id", "-p", "--text", "--full-index", "--no-ext-diff", "--no-textconv", "--ignore-submodules=none", commit], ct, max: 1 << 20);
        // Where a change is, by its numbers alone (Numbered), and every object by its whole id ("--full-index"): neither is left to a setting.
        // And with nothing in it that isn't seen: what a file has of that is written out (Visible).
        var explanation = shown.Ok && !shown.Truncated ? Visible(Numbered(options.DiffSeen?.Invoke(shown.Text) ?? shown.Text)) : "";
        if (!shown.Ok || shown.Truncated)
            return Not("The proposed resolution can't be shown as a diff against both sides" + (shown.Truncated ? ": it is too much to show." : shown.ExitCode == 129 ? ": this git can't make a diff without the folder's attributes, which needs git 2.41 or later." : "."), HumanReview.Unexplained);
        if (explanation.Trim().Length == 0)
        {
            // Nothing to show is not "can't be shown": said as what it is.
            if (sameText < combination.Conflicts.Count)
                return Not("A diff of the proposed resolution against both sides shows nothing: at every place it has one side's lines as they are, so no line of it differs from both. What was made of the two sides is then not something a diff can show: a person has to look.", HumanReview.Unexplained);
            explanation = "(No diff: the two sides have the same text in every file here, and so has the proposal. What was in conflict is whether a file may be run, which is said above.)\n";
        }
        // Every file in conflict here was read as text. A diff that says of one only that binary files differ shows nothing of it: that is never an explanation.
        // (No line of a file's own begins so in a diff: each of those begins with a blank, a "+" or a "-".)
        if (explanation.Split('\n').Any(line => line.StartsWith("Binary files ", StringComparison.Ordinal)))
            return Not("The proposed resolution can't be shown as a diff against both sides: git shows a file of it as a binary though it was read as text, so what was chosen in it would not be seen. A person has to look.", HumanReview.Unexplained);
        if (id != combination.Id && (await PullRequestHeads.PinAsync(options, repo, combination.RunId, PullRequestRefs.CandidateName(id), combination.Candidate, ct)).Pin == null)
            return Not($"The id {id} already keeps another candidate. What a name was given doesn't move.");
        if (await PullRequestHeads.ObjectAtAsync(options, repo, kept, ct) == null && await Git(options, repo, ["update-ref", "--no-deref", kept, commit, Zero], ct) is { Ok: false } keep)
            return Not("Git couldn't keep the proposed resolution to be tested: " + keep.Error.Trim());
        return combination with
        {
            Id = id, State = CombinationState.Resolved, Commit = commit, Tree = tree, Parents = [combination.Target, combination.Candidate], Ref = kept, Review = [], Explanation = places.Length > 0 ? places + "\n" + explanation : explanation,
            Note = $"A resolution was proposed for {combination.Conflicts.Count} file{(combination.Conflicts.Count == 1 ? "" : "s")} and nothing else, as {GitIds.Short(commit)}: a commit made to be tested, which is never published. The diff shows what it chose against both sides.",
        };
    }

    /// <summary>
    /// Makes the merge of the target into the pull request's branch that the person approved for exactly
    /// <paramref name="combination"/>: a commit of its own with the candidate first and the target second as parents
    /// and the tree that was combined (or proposed and explained), kept as the run's own under
    /// <see cref="PullRequestRefs.MergeName"/>. It is not the combination that was tested (another commit, another
    /// place, another message) and it is a new candidate: it is tested and decided as one, from nothing. What the
    /// combination is, is read from git and held against what was approved. Asked again with the same approval, the
    /// answer is the merge there was: a name once given to a commit never moves.
    /// </summary>
    public static async Task<ApprovedMerge> ApproveMergeAsync(PullRequestHeads window, string repo, PullRequestCombination combination, MergeApproval approval, CancellationToken ct = default)
    {
        var options = window.Options;
        static ApprovedMerge Not(string message) => new(MergeStatus.Refused, message);
        if (combination.State is not (CombinationState.Clean or CombinationState.Resolved) || combination.Commit is not { } tested || combination.Tree is not { } tree)
            return Not(combination.State == CombinationState.UpToDate ? "The candidate already holds the target: there is nothing to merge." : "There is no combination here to make a merge of.");
        if (approval.Combination != combination.Fingerprint) return Not("That approval is of another combination than this one, or of this one before it changed.");
        if (!FactRules.Id(approval.Reference)) return Not("The approval doesn't name the decision it was given by.");
        if (!PullRequestRefs.Run(combination.RunId) || !PullRequestRefs.Id(combination.Id)) return Not("A combination is named by the app's own ids.");
        if (await Closed(options, repo, "make the approved merge") is { } gate) return new(gate.Status == HeadsStatus.Untrusted ? MergeStatus.Untrusted : MergeStatus.Failed, gate.Why!);
        if (await window.KeepAsync(combination.RunId, combination.Id) is { } busy) return Not(busy);
        // The combination as git keeps it: the commit under its ref, of these two parents, with this tree.
        if (await PullRequestHeads.ObjectAtAsync(options, repo, PullRequestRefs.Disposable(combination.RunId, combination.Id), ct) != tested
            || await PullRequestHeads.ParentsAsync(options, repo, tested, ct) is not [var first, var second] || first != combination.Target || second != combination.Candidate
            || await PullRequestHeads.TreeAsync(options, repo, tested) != tree)
            return Not("What git keeps as that combination is not what was approved, so no merge is made of it.");

        var name = PullRequestRefs.MergeName(combination.Id);
        if (await PullRequestHeads.ObjectAtAsync(options, repo, CandidateBuilder.RefOf(combination.RunId, name), ct) is { } there)
        {
            if (await PullRequestHeads.ParentsAsync(options, repo, there, ct) is [var c, var b] && c == combination.Candidate && b == combination.Target && await PullRequestHeads.TreeAsync(options, repo, there) == tree)
                return new(MergeStatus.Made, $"The merge {GitIds.Short(there)} was made for this approval already: it is the new candidate, tested and decided as a candidate of its own.", there, tree, [c, b], CandidateBuilder.RefOf(combination.RunId, name));
            return Not("Another merge is already kept for this combination. What a name was given doesn't move.");
        }
        var made = await Git(options, repo, ["commit-tree", "--no-gpg-sign", tree, "-p", combination.Candidate, "-p", combination.Target, "-m",
            $"Merge the target ({GitIds.Short(combination.Target)}) into the pull request's branch\n\nApproved as {approval.Reference}."], ct, environment: CandidateBuilder.Identity);
        if (!made.Ok || !GitIds.Full(made.Text.Trim())) return new(MergeStatus.Failed, "Git couldn't record the merge: " + made.Error.Trim());
        var commit = made.Text.Trim();
        if (commit == tested) return new(MergeStatus.Failed, "The merge that was made is the combination that was tested, which is never published.");
        if ((await PullRequestHeads.PinAsync(options, repo, combination.RunId, name, commit, ct)).Pin is not { } pinned) return new(MergeStatus.Failed, "Git couldn't keep the merge for the run.");
        return new(MergeStatus.Made, $"The merge {GitIds.Short(commit)} is a new candidate. Nothing shown of {GitIds.Short(combination.Candidate)}, or of the combination {GitIds.Short(tested)}, is shown of it: it is tested and decided as a candidate of its own.",
            commit, pinned.Tree, pinned.Parents, pinned.Ref);
    }

    // ---------------------------------------------------------------- a change carried over a rewrite

    /// <summary>
    /// Puts what <paramref name="candidate"/> changed from the head of <paramref name="earlier"/> onto the head of
    /// <paramref name="newer"/>, after a rewrite: one new commit on the new head, kept as the run's own under
    /// <see cref="PullRequestRefs.CarriedName"/>, with the diff it makes there. It is a new candidate with a new
    /// diff, and nothing decided of the earlier one is decided of it (<see cref="CarriedChange.NeedsDecision"/>).
    /// The commits it was made of become one: who wrote each and what each said is in
    /// <see cref="CarriedChange.Squashed"/> and, shortened, in the new commit's message. Where the rewritten branch
    /// already has all of the change, nothing is made (<see cref="CarryStatus.NothingToCarry"/>).
    /// </summary>
    /// <param name="id">The id the carried commit is kept under: the newer preparation's.</param>
    public static async Task<CarriedChange> CarryAsync(PullRequestHeads window, string repo, string runId, string id, PullRequestPins earlier, string candidate, PullRequestPins newer,
        CandidateTerms? terms = null, CancellationToken ct = default)
    {
        var options = window.Options;
        static CarriedChange Not(string status, string message, IReadOnlyList<string>? conflicts = null) => new(status, message, Conflicts: conflicts);
        if (!PullRequestRefs.Run(runId) || !PullRequestRefs.Id(id)) return Not(CarryStatus.Refused, "A carried change is named by the app's own ids.");
        var (from, onto) = (earlier.Head.Commit, newer.Head.Commit);
        if (!GitIds.Full(candidate) || candidate == from) return Not(CarryStatus.Refused, "There is no change to carry: the candidate is the earlier head itself, or isn't named by its full id.");
        if (await Closed(options, repo, "carry the change over") is { } gate) return Not(gate.Status == HeadsStatus.Untrusted ? CarryStatus.Untrusted : CarryStatus.Failed, gate.Why!);
        if (await window.KeepAsync(runId, id) is { } busy) return Not(CarryStatus.Refused, busy);
        var (apart, chain) = await HistoryAsync(options, repo, runId, from, candidate, terms, ct);
        if (apart != null) return Not(CarryStatus.Refused, "The candidate is not a change to the earlier head, and nothing else. " + apart);

        var attributes = await MergeAttributesAsync(options, repo, onto, candidate, from, ct);
        if (attributes.Problem != null) return Not(CarryStatus.Failed, attributes.Problem);
        if (attributes.OwnFile || attributes.Custom.Count > 0)
            return Not(CarryStatus.Refused, attributes.OwnFile
                ? "This repository has attributes of its own in no commit (info/attributes in its folder), which git can't be told to leave out and which could change the merge or hide text from the diff the change is decided on. The change isn't carried over here until that file says nothing."
                : "The repository's attributes hand the merging of what both changed to something else than git's own way with text, so the change isn't carried over here: a person has to look.", attributes.Custom);
        if (await EmptyTreeAsync(options, repo, ct) is not { } empty) return Not(CarryStatus.Failed, "Git couldn't be told to merge without attributes, so nothing is carried.");
        var merged = await MergeTreeAsync(options, repo, empty, onto, candidate, from, ct);
        if (merged.Exit == 1)
            return Not(CarryStatus.Conflict, "The change doesn't apply to the pull request's branch as it was rewritten: the two change the same thing. It has to be made again there.", merged.Conflicts);
        if (merged.Exit == 129) return Not(CarryStatus.Unsupported, merged.Error);
        if (merged.Exit != 0 || merged.Tree is not { } tree) return Not(CarryStatus.Failed, "Git couldn't carry the change over: " + merged.Error);
        if (tree == newer.Head.Tree || tree == await PullRequestHeads.TreeAsync(options, repo, onto))
            return Not(CarryStatus.NothingToCarry, $"The pull request's branch as it was rewritten already has everything {GitIds.Short(candidate)} changed. There is nothing to carry over, and nothing to decide.");

        // The commits that become one, oldest first: who wrote each and what it said.
        static string Line(string text) => new string([.. text.Select(c => char.IsControl(c) ? ' ' : c)]).Trim();
        var squashed = new List<CarriedCommit>();
        foreach (var one in chain.Reverse().Take(MaxSquashed))
        {
            var said = await Git(options, repo, ["log", "-1", "--format=%an <%ae>%x00%B", one.Commit, "--"], ct, max: 1 << 20);
            if (!said.Ok || said.Text.Split('\0', 2) is not [var author, var message]) return Not(CarryStatus.Failed, "The commits the change was made of can't be read, so who wrote them would be lost: nothing is carried.");
            message = message.Trim();
            squashed.Add(new CarriedCommit(one.Commit, Line(author), message.Length > MaxMessage ? message[..MaxMessage] + "…" : message));
        }
        var note = $"The change of {GitIds.Short(candidate)} ({chain.Count} commit{(chain.Count == 1 ? "" : "s")}) is carried over as one";

        var name = PullRequestRefs.CarriedName(id);
        var commit = await PullRequestHeads.ObjectAtAsync(options, repo, CandidateBuilder.RefOf(runId, name), ct);
        if (commit != null)
        {
            if (await PullRequestHeads.ParentsAsync(options, repo, commit, ct) is not [var parent] || parent != onto || await PullRequestHeads.TreeAsync(options, repo, commit) != tree)
                return Not(CarryStatus.Refused, $"The preparation {id} already keeps another carried change. What a name was given doesn't move.");
        }
        else
        {
            var body = string.Join("\n", squashed.Take(20).Select(s => $"Carried: {GitIds.Short(s.Commit)} by {s.Author}: {Line(s.Message.Split('\n')[0])}"));
            var made = await Git(options, repo, ["commit-tree", "--no-gpg-sign", tree, "-p", onto, "-m",
                $"LlamaTree engineering run: the change of {GitIds.Short(candidate)}, carried over to a rewritten branch. To be shown and decided again.\n\n{body}"], ct, environment: CandidateBuilder.Identity);
            if (!made.Ok || !GitIds.Full(made.Text.Trim())) return Not(CarryStatus.Failed, "Git couldn't record the carried change: " + made.Error.Trim());
            commit = made.Text.Trim();
        }
        if (await DiffAsync(options, repo, empty, onto, commit, ct) is not { } diff || await DiffAsync(options, repo, empty, from, candidate, ct) is not { } before)
            return Not(CarryStatus.Failed, "The carried change can't be shown as a diff, so there is nothing to decide on.");
        if ((await PullRequestHeads.PinAsync(options, repo, runId, name, commit, ct)).Pin is not { } pinned) return Not(CarryStatus.Failed, "Git couldn't keep the carried change for the run.");
        static string Digest(string text) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        return new(CarryStatus.Carried, $"{note}, {GitIds.Short(commit)}, on {GitIds.Short(onto)}: who wrote its commits and what they said is kept with it, not in commits of their own. It is a new candidate with a diff of its own: what was decided of {GitIds.Short(candidate)} is not decided of it.",
            commit, pinned.Tree, pinned.Ref, diff, Digest(diff), Digest(before), Squashed: squashed);
    }

    /// <summary>The diff a person decides on and a digest is made of: with attributes read from the tree with nothing in it (<paramref name="empty"/>), so that none of a commit's or of the working folder's can call a text a binary or name a way to show it.</summary>
    /// <remarks>
    /// And with no setting that can (<see cref="PullRequestHeads.Safe"/> leaves what is a text to the bytes). That
    /// is then held to: where git says of a file only that binaries differ, each side of it is read, and when
    /// neither has a zero byte among its first 8000 (which is how git, and so the rules here, tell a text) the
    /// diff would hide a text, and there is no diff: null. A file that is a binary is said to differ, as it is.
    /// Every byte of it is read from a store that holds only what was held to its id
    /// (<see cref="PullRequestHeads.TrueStore"/>): no other copy of a file than the one that was hashed is shown.
    /// </remarks>
    internal static async Task<string?> DiffAsync(PullRequestHeadsOptions options, string repo, string empty, string from, string to, CancellationToken ct, bool patch = false)
    {
        string[] how = ["--no-commit-id", "--no-ext-diff", "--no-textconv", "--ignore-submodules=none", "--no-renames"];
        // Shown from the bytes that were held to their ids: the two commits and every folder and file in which they differ are brought into a store that holds nothing else, and git is asked there.
        var (store, _) = await PullRequestHeads.StoreAsync(options, repo, ct);
        if (store == null) return null;
        using var held = store;
        if ((await store.TakeAsync(options, repo, [from, to], ct)).Objects is not { } ends || PullRequestHeads.Header(ends[from]) is not { } was || PullRequestHeads.Header(ends[to]) is not { } now
            || await BringDifferenceAsync(options, repo, store, was.Tree, now.Tree, files: true, ct) != null) return null;
        Task<GitResult> Git(PullRequestHeadsOptions with, string _, IEnumerable<string> args, CancellationToken at, int? max = null) => store.GitAsync(with, args, at, max);
        if (await Git(options, repo, ["--attr-source=" + empty, "diff-tree", "-r", "-p", "--full-index", .. patch ? new[] { "--binary" } : Array.Empty<string>(), .. how, GitService.PlainSubmoduleDiff, from, to, "--"], ct, max: 4 << 20) is not { Ok: true, Truncated: false } diff) return null;
        // Where a change is, by its numbers alone, and every object by its whole id: neither is left to a setting (Numbered).
        // The complete local patch must also show binary changes. Never approve
        // a lossy conversion of file contents or a shortened preview.
        if (patch) return Encoding.UTF8.GetBytes(diff.Text).AsSpan().SequenceEqual(diff.Output) ? diff.Text : null;
        var text = Visible(Numbered(options.DiffSeen?.Invoke(diff.Text) ?? diff.Text));
        var said = text.Split('\n').Count(line => line.StartsWith("Binary files ", StringComparison.Ordinal));
        if (said == 0) return text;
        var counted = await Git(options, repo, ["--attr-source=" + empty, "diff-tree", "-r", "--numstat", "-z", .. how, from, to, "--"], ct, max: 4 << 20);
        if (!counted.Ok || counted.Truncated) return null;
        // Each file the diff says that of has to be one git counts no lines of, and a binary by its bytes: a diff that says it of more files than that says it of a text.
        var binaries = 0;
        // What a test has git say in the diff, it has git say in the count as well (a file git takes for a binary by something else than its first bytes: its size).
        foreach (var entry in (options.DiffSeen?.Invoke(counted.Text) ?? counted.Text).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (entry.Split('\t', 3) is not ["-", "-", var path]) continue;
            binaries++;
            var (sides, binary) = (0, false);
            foreach (var commit in new[] { from, to })
            {
                var id = await Git(options, repo, ["rev-parse", "--verify", "-q", "--end-of-options", $"{commit}:{path}"], ct);
                if (!id.Ok || !GitIds.Full(id.Text.Trim())) continue;
                var begins = await Git(options, repo, ["cat-file", "blob", id.Text.Trim()], ct, max: 8000);
                if (!begins.Ok && !begins.Truncated) return null;
                sides++;
                binary |= begins.Output.AsSpan(0, Math.Min(begins.Output.Length, 8000)).Contains((byte)0);
            }
            if (sides == 0 || !binary) return null;
        }
        return said == binaries ? text : null;
    }

    // ---------------------------------------------------------------- a folder to look at it in

    /// <summary>
    /// Writes the files of <paramref name="commit"/> into <paramref name="folder"/>, a new or empty folder that is
    /// in no checkout of this repository (not the one it is asked from, not another worktree of it, not the
    /// repository's own folder): through an index of its own kept in a folder made for it, so the repository's
    /// index, folder, branches and list of worktrees aren't involved, and no hook runs. The files are the commit's
    /// own bytes: no filter of the tree's, the repository's or the person's is run (so a file kept by Git LFS is
    /// its pointer, and <see cref="WrittenCopy.LfsPointers"/> counts them), and no line ending is converted. Where
    /// the repository has attributes of its own in no commit (info/attributes), nothing is written, because git
    /// can't be told to leave those out. On a failure, and when it is cancelled, what was written is removed again. The folder is nobody's: it
    /// is thrown away (<see cref="Discard"/>) when what it was made for is done.
    /// </summary>
    public static async Task<WrittenCopy> WriteOutAsync(PullRequestHeadsOptions options, string repo, string commit, string folder, CancellationToken ct = default)
    {
        static WrittenCopy No(string why) => new(why);
        if (!GitIds.Full(commit)) return No("That commit isn't in the repository.");
        if (await Closed(options, repo, "write a commit's files out") is { } gate) return No(gate.Why!);
        if (await PullRequestHeads.TreeAsync(options, repo, commit) is not { } tree) return No("That commit isn't in the repository.");
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return No("That is not a folder's path."); }
        try
        {
            if (File.Exists(full) || Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any()) return No("That folder isn't empty: a copy is written only into a folder of its own.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return No("That folder can't be looked into (it may not be read by this account), so whether it is empty can't be told and no copy is written into it.");
        }

        // Every checkout of this repository and the repository's own folder, by the names they finally have.
        if (JournalPaths.Repository(repo) is not { } where) return No("That isn't a repository with a folder of its own.");
        var trees = await Git(options, repo, ["worktree", "list", "--porcelain"], ct, max: 1 << 20);
        if (!trees.Ok || trees.Truncated) return No("Git couldn't list the checkouts of this repository, so no copy is written.");
        var theirs = trees.Text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith("worktree ", StringComparison.Ordinal)).Select(l => l["worktree ".Length..])
            .Append(where.WorkTree).Append(where.CommonDir).ToList();
        if (string.Equals(Path.GetFileName(where.CommonDir), ".git", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(where.CommonDir) is { Length: > 0 } main) theirs.Add(main);
        try
        {
            if (theirs.Any(f => JournalPaths.Inside(full, f))) return No("A copy is never written inside a checkout of this repository, or inside the repository's own folder.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return No("Where that folder lies couldn't be made out, so no copy is written."); }

        if (await OwnAttributesAsync(options, repo, ct) is not { } own) return No("The repository's own attributes file couldn't be read, so no copy is written.");
        if (own.Count > 0) return No("This repository has attributes of its own in no commit (info/attributes in its folder). Git can't be told to leave them out, and they could change the files as they are written or start a program: no copy is written.");
        if (await EmptyTreeAsync(options, repo, ct) is not { } empty) return No("Git couldn't be told to write files without attributes, so no copy is written.");

        var made = !Directory.Exists(full);
        DirectoryInfo? mine = null;
        try
        {
            mine = Directory.CreateTempSubdirectory("lt-index-");
            var env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = Path.Combine(mine.FullName, "index"), ["GIT_WORK_TREE"] = full };
            Directory.CreateDirectory(full);
            var read = await Git(options, repo, ["read-tree", tree], ct, environment: env);
            // With attributes read from the tree that has none: no filter, no conversion, whatever a .gitattributes in the commit says.
            var written = read.Ok
                ? await Git(options, repo, ["--attr-source=" + empty, "checkout-index", "-a", "-u"], ct, environment: env, settings: [("core.autocrlf", "false"), ("core.safecrlf", "false")], timeout: TimeSpan.FromMinutes(10))
                : read;
            if (!written.Ok)
            {
                Unwrite(full, made);
                return No(written.ExitCode == 129 ? "This git can't write files without the commit's own attributes: that needs git 2.41 or later." : "The commit's files couldn't be written out: " + written.Error.Trim());
            }
            var pointers = 0;
            var listed = await Git(options, repo, ["ls-tree", "-r", "-l", "-z", tree], ct, max: 32 << 20);
            if (listed.Ok && !listed.Truncated)
                foreach (var entry in listed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                    if (entry.Split('\t', 2) is [var info, var path] && info.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var mode, "blob", _, var size] && mode.StartsWith("100", StringComparison.Ordinal)
                        && long.TryParse(size, out var bytes) && bytes is > 100 and <= 1024 && Path.Combine(full, path) is var file && File.Exists(file)
                        && File.ReadAllText(file).StartsWith("version https://git-lfs.github.com/spec/", StringComparison.Ordinal)) pointers++;
            return new(null, "The files are the commit's own bytes: no filter was run and no line ending converted."
                + (pointers > 0 ? $" {pointers} of them {(pointers == 1 ? "is a Git LFS pointer" : "are Git LFS pointers")}: the pointer{(pointers == 1 ? "" : "s")}, not the file{(pointers == 1 ? "" : "s")} kept elsewhere." : ""), pointers);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Unwrite(full, made);
            return No("The folder couldn't be made or written: " + ex.Message);
        }
        catch
        {
            // Stopped part way (cancelled, or anything else): what was written is taken away all the same, and whoever asked hears of it as it was.
            Unwrite(full, made);
            throw;
        }
        finally
        {
            if (mine != null) Discard(mine.FullName);
        }
    }

    /// <summary>
    /// Takes away what a go at writing out left: the folder when it was made for it, else only what is in it (it was
    /// empty before). Each thing in it on its own, so one that can't be removed doesn't keep the rest; a link to a
    /// folder is removed as the link it is, never followed.
    /// </summary>
    internal static void Unwrite(string folder, bool made)
    {
        if (made) { Discard(folder); return; }
        IEnumerable<string> entries;
        try { entries = [.. Directory.EnumerateFileSystemEntries(folder)]; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        foreach (var entry in entries)
            try
            {
                var attributes = File.GetAttributes(entry);
                if (!attributes.HasFlag(FileAttributes.Directory)) { File.SetAttributes(entry, FileAttributes.Normal); File.Delete(entry); }
                else if (attributes.HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(entry, recursive: false);
                else Discard(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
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

    // ---------------------------------------------------------------- against the pinned base, as a landing is prepared

    /// <summary>How a prepared landing words what it found when the target is a pull request's base, and what its combination says of itself.</summary>
    private static LandingWords Words(PullRequestHeadsOptions options, string runId, string id, string empty) => new()
    {
        Message = $"LlamaTree engineering run: a result combined with a pull request's base, to be checked. Not to be published.\n\n{Marker} {runId}/landing-{id}",
        AttributeSource = empty,
        Environment = PullRequestHeads.SafeEnvironment(options),
        Unread = "The pull request is no longer where it was pinned, or couldn't be read again. Observe it, fetch it and prepare this afresh.",
        Conflict = files => $"The pull request's base and the result change the same lines in {files}. Nothing checked can be offered: the conflict is settled first, and what comes of that is a new candidate.",
        NotCombined = "The result couldn't be combined with the pull request's base: ",
        TakenExactly = "The pull request's base already holds the result: it is at exactly the result's commit.",
        Taken = "The pull request's base already holds the result.",
        Unchanged = decision => "The result already holds the pull request's base, so the result itself is what would be merged, unchanged. That it is the same commit says only that: "
            + (decision != null ? $"what the run showed of it stands as it was. {decision.Text}. Checks: {decision.ChecksText}. Reviews: {decision.ReviewsText}." : "what the run showed of it isn't known here."),
        KeptMoving = "The pull request kept moving while this was being checked, three times over, so nothing was checked against it as it is now. Try again when it rests.",
        NoChecks = "The run has no checks to run on the result combined with the pull request's base.",
        Combined = l => $"The result combined with the pull request's base as it was ({l.Tip?[..Math.Min(10, l.Tip.Length)]}) passes the run's checks, held against the tests of both. That combination was made to be checked and is never published, and nobody has reviewed the two together.",
        NotPassed = (tip, note) => $"The result combined with the pull request's base as it was ({tip}) doesn't pass the run's checks: {note} Nothing is offered. The run's own result stands as it was.",
    };

    /// <summary>
    /// What <see cref="EngineeringLandings.PrepareAsync"/> does for the branch checked out in a folder, for a pull
    /// request's pinned base: <paramref name="candidate"/> combined with the base of <paramref name="pins"/>,
    /// checked by the run's own checks and held against the tests of both. No folder is read. The pull request is
    /// read again through <paramref name="current"/> when a round begins and once its checks are in: where it is no
    /// longer at the pinned head and base (or can't be read), nothing checked is offered. The candidate is held to
    /// the one rule for a candidate's history first, and nothing is run where the repository isn't trusted. What is
    /// combined here says of itself that it is not to be published, and is said in words of a pull request's own.
    /// <para>
    /// The checker is made here, for <paramref name="store"/>, and nobody hands one in: its git commands that read
    /// the commit and write it out (rev-parse, read-tree, checkout-index, diff-files) are started with
    /// <see cref="PullRequestHeads.SafeEnvironment"/> made afresh for each of them from the go's own index and
    /// folder (<see cref="CheckRunner.Checkout"/>). So they read every object as it is (GIT_NO_REPLACE_OBJECTS, no
    /// other base for replace refs, and for grafts a file of the app's own with nothing in it: taking that variable
    /// away would have git read the repository's own grafts file), find no hook, and fetch nothing that is missing.
    /// The combining and the keeping are done with one such environment, made once when the landing begins.
    /// </para>
    /// <para>
    /// Stated limits. That checkout still goes by the commit's own attributes: a filter they name and the settings
    /// define runs there (Git LFS's smudge among them), as for every check the run makes, which is why nothing is
    /// run where the settings aren't trusted. And what the checks' steps run is the project's own.
    /// </para>
    /// <para>
    /// Beside that, no landing is prepared for a pull request in a repository that has any replace ref or a grafts
    /// file with anything in it (<see cref="StandInsAsync"/>): asked before anything is combined and again once
    /// the checks are in, and where there is one, nothing checked is offered. One that is there only between the
    /// two asks changes nothing of what the checker writes out.
    /// </para>
    /// </summary>
    /// <param name="current">The pull request as it is now, asked each time; null when it can't be read.</param>
    /// <param name="store">Where the run's evidence is kept: the checker is made for it here.</param>
    public static async Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> LandingAsync(PullRequestHeadsOptions options, EngineeringRun run, PullRequestPins pins, string candidate, Func<Task<HeadsObservation?>> current,
        EngineeringStore store, string id, DateTime now, CandidateTerms? terms = null, CancellationToken ct = default)
    {
        (EngineeringLanding, List<EngineeringEvidence>) No(string why) => (new EngineeringLanding { Id = id, At = now, Result = candidate, Outcome = LandingOutcome.Unknown, Note = why }, []);
        if (pins.RunId != run.RunId || !PullRequestRefs.Run(run.RunId)) return No("Those pins are of another run.");
        if (await Closed(options, run.RepoIdentity, "check the result combined with the pull request's base") is { } gate) return No(gate.Why!);
        // What every git here is started with, made ready before the first is asked anything: where it can't be, that is the reason said, and not what a git that never started seemed to say of the result.
        try { PullRequestHeads.SafeEnvironment(options); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return No("Git couldn't be made ready here (the folder with no hooks in it that it is started with couldn't be made), so nothing is combined or checked: " + ex.Message); }
        if ((await HistoryAsync(options, run.RepoIdentity, run.RunId, pins.Head.Commit, candidate, terms, ct)).Problem is { } apart)
            return No("The result is not a change to the pull request's head as it was pinned, and nothing else. " + apart);
        var common = await Git(options, run.RepoIdentity, ["merge-base", pins.Base.Commit, candidate], ct);
        var attributes = await MergeAttributesAsync(options, run.RepoIdentity, pins.Base.Commit, candidate, common.Ok && GitIds.Full(common.Text.Trim()) ? common.Text.Trim() : null, ct);
        if (attributes.Problem != null) return No(attributes.Problem);
        if (attributes.OwnFile || attributes.Custom.Count > 0)
            return No("The repository's attributes hand the merging of what both changed to something else than git's own way with text, so the two aren't combined here: a person has to look.");
        if (await EmptyTreeAsync(options, run.RepoIdentity, ct) is not { } empty) return No("Git couldn't be told to merge without attributes, so nothing is combined.");
        if (await StandInsAsync(options, run.RepoIdentity, ct) is { } standIns) return No(standIns);

        const string Heads = "refs/heads/";
        var branch = pins.Source.BaseRef.StartsWith(Heads, StringComparison.Ordinal) ? pins.Source.BaseRef[Heads.Length..] : pins.Source.BaseRef;
        async Task<(string? Tip, string? Branch)> Target() =>
            await current() is { } seen && seen.Head == pins.Head.Commit && seen.Base == pins.Base.Commit ? (pins.Base.Commit, branch) : (null, branch);
        LandingWords words;
        try { words = Words(options, run.RunId, id, empty); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return No("Git couldn't be made ready to combine the two, so nothing is combined: " + ex.Message); }
        var checks = new CheckRunner(store) { Checkout = given => CheckoutEnvironment(options, given) };
        var prepared = await EngineeringLandings.PrepareAtAsync(run, candidate, Target, checks, id, now, ct, words: words);
        // Asked again now that the checks are in: one that turned up while they ran may be what they ran on.
        return await StandInsAsync(options, run.RepoIdentity, ct) is { } meanwhile ? No(meanwhile) : prepared;
    }

    /// <summary>
    /// What the checker's git commands are started with: <see cref="PullRequestHeads.SafeEnvironment"/> over what
    /// the checker gives (its go's index and folder). Where that can't be made, git is pointed at a repository that
    /// is not there, so that nothing is read or written out any other way and the check fails.
    /// </summary>
    private static IReadOnlyDictionary<string, string?> CheckoutEnvironment(PullRequestHeadsOptions options, IReadOnlyDictionary<string, string?> given)
    {
        try { return PullRequestHeads.SafeEnvironment(options, given); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return new Dictionary<string, string?>(given) { ["GIT_DIR"] = Path.Combine(Path.GetTempPath(), "llamatree-no-repository-" + Guid.NewGuid().ToString("N")) };
        }
    }

    /// <summary>
    /// Why no landing is checked in <paramref name="repo"/>, or null when one may be: the repository has an object
    /// that stands in for another (any ref under refs/replace), or a grafts file with anything in it, or it can't
    /// be told. The preparation and the checker it makes read every object as it is; this is asked beside that,
    /// so that a repository in which some other git would see other files is a person's to put right first.
    /// </summary>
    internal static async Task<string?> StandInsAsync(PullRequestHeadsOptions options, string repo, CancellationToken ct = default)
    {
        const string Why = "so that what a git command shows of a commit here need not be what the commit holds. Nothing is checked or offered for a pull request here until that is taken away.";
        var replaced = await Git(options, repo, ["for-each-ref", "--count=1", "--format=%(refname)", "refs/replace/"], ct);
        var common = await Git(options, repo, ["rev-parse", "--path-format=absolute", "--git-common-dir"], ct);
        if (!replaced.Ok || !common.Ok) return "Git couldn't say whether this repository has objects that stand in for others, " + Why;
        if (replaced.Text.Trim().Length > 0) return "This repository has objects that stand in for others (refs/replace), " + Why;
        try
        {
            var grafts = Path.Combine(common.Text.Trim(), "info", "grafts");
            return File.Exists(grafts) && File.ReadLines(grafts).Any(line => line.Trim().Length > 0) ? "This repository has a grafts file that says other parents for commits (info/grafts), " + Why : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return "Whether this repository has a grafts file couldn't be read, " + Why; }
    }
}
