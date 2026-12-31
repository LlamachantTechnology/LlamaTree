using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

// Three commits that are never taken for one another:
//   C, the candidate: what a repair made on the pull request's head, and the only thing that is ever published;
//   X, the combination: C merged with the target B here, to be tested, kept under refs nothing publishes from;
//   M, GitHub's test merge: only ever an id read from GitHub, never combined, never tested as X, never published.

/// <summary>Where a combination of a candidate with its target stands.</summary>
internal static class CombinationState
{
    /// <summary>The two merge by themselves: a commit of its own, with the target and the candidate as parents, to be tested.</summary>
    public const string Clean = "clean";
    /// <summary>The candidate already holds the target: there is nothing to combine, and the candidate itself is what would be tested.</summary>
    public const string UpToDate = "upToDate";
    /// <summary>The target already holds the candidate.</summary>
    public const string Taken = "taken";
    /// <summary>The two change the same thing: <see cref="PullRequestCombination.Conflicts"/> says where, and what each side has.</summary>
    public const string Conflict = "conflict";
    /// <summary>A resolution was proposed within what was granted and is explained by a diff: a commit to be tested, still a proposal.</summary>
    public const string Resolved = "resolved";
    /// <summary>Something given may not be combined at all (GitHub's test merge, a candidate that doesn't build on the head).</summary>
    public const string Refused = "refused";
    /// <summary>Git couldn't say.</summary>
    public const string Unknown = "unknown";
    /// <summary>The repository's own settings can run programs and the person hasn't trusted it: nothing was run.</summary>
    public const string Untrusted = "untrusted";
    /// <summary>The head or the base moved since: kept as what was so then, and nothing is decided on it any more.</summary>
    public const string Superseded = "superseded";
}

/// <summary>What kind of conflict a path is in.</summary>
internal static class ConflictKind
{
    /// <summary>Both sides changed the same lines of a text file.</summary>
    public const string Content = "content";
    /// <summary>Both sides added a text file under one name.</summary>
    public const string AddAdd = "addAdd";
    /// <summary>One side deleted what the other changed or moved.</summary>
    public const string Delete = "delete";
    public const string Binary = "binary";
    public const string Submodule = "submodule";
    /// <summary>A rename on one side or both stands in the way.</summary>
    public const string Rename = "rename";
    /// <summary>Anything else: a file against a folder, a link, two kinds of file.</summary>
    public const string Other = "other";
}

/// <summary>Why a conflict, or a proposed resolution, is a person's to look at and no task's to settle.</summary>
internal static class HumanReview
{
    public const string AmbiguousDelete = "ambiguousDelete", Binary = "binary", Submodule = "submodule", Structural = "structural", Generated = "generated", Protected = "protected",
        OutsideScope = "outsideScope", NoGrant = "noGrant", ScopeExpansion = "scopeExpansion", OneSideWhole = "oneSideWhole", MarkersLeft = "markersLeft", Unexplained = "unexplained",
        // A file whose merging the repository's attributes hand to something else than git's own way with text; a file kept by Git LFS; a file whose kind was changed.
        MergeAttribute = "mergeAttribute", Lfs = "lfs", ModeChange = "modeChange",
        // A line that looks like a conflict's mark where the file's own text has one like it, so that it can't be told whether it was left; a git too old to place a conflict's marks.
        MarkerUnclear = "markerUnclear", NewerGit = "needsNewerGit",
        // A proposal that is not what git merged outside the places in conflict: it drops or changes what one side did elsewhere in the file.
        BeyondConflict = "beyondConflict",
        // A proposal of which not every place can be listed whole to whoever decides: more places, more lines at one place, or a longer line than are listed.
        NotAllShown = "notAllShown";
}

/// <summary>One path in conflict, with what each of the three inputs has there.</summary>
/// <param name="Kind">A <see cref="ConflictKind"/>.</param>
/// <param name="Human">Why a person has to look at it (<see cref="HumanReview"/>); empty when a task may settle it within what was granted.</param>
/// <param name="Base">The blob both sides started from; null when there was none.</param>
/// <param name="Ours">The blob the target has; null when it has none.</param>
/// <param name="Theirs">The blob the candidate has; null when it has none.</param>
/// <param name="OursMode">What kind of file the target has there (100644, 100755, 120000 for a link, 160000 for a submodule); null when it has none.</param>
/// <param name="TheirsMode">The same for the candidate.</param>
/// <param name="Found">What was found of the path itself that makes it a person's whatever is granted (<see cref="HumanReview"/>): the committed attributes call it generated, it is kept by Git LFS, its merging is handed to a driver.</param>
internal sealed record ConflictPath(string Path, string Kind, IReadOnlyList<string> Human, string? Base, string? Ours, string? Theirs, string? OursMode = null, string? TheirsMode = null, IReadOnlyList<string>? Found = null);

/// <summary>
/// What the person granted for settling conflicts. Nothing read from GitHub, and nothing a worker says, makes one.
/// </summary>
/// <param name="Scope">The files a resolution may touch: each a path, or a folder ending in "/". None: nothing is granted.</param>
/// <param name="Protected">Files no task settles, beside the ones that never are (<see cref="PullRequestProtected.Ci"/>).</param>
/// <param name="Generated">Files that are made by a tool, beside the ones known by name (<see cref="PullRequestCombinations.Generated"/>).</param>
internal sealed record ResolutionGrant(IReadOnlyList<string> Scope, IReadOnlyList<string>? Protected = null, IReadOnlyList<string>? Generated = null);

/// <summary>Whether a task may be given the conflicts to settle, and what it may touch.</summary>
/// <param name="TaskScope">Exactly the paths in conflict: a resolution that changes anything else is not one.</param>
/// <param name="Human">The paths a person has to look at, each with why.</param>
internal sealed record ResolutionPlan(bool TaskPermitted, IReadOnlyList<string> TaskScope, IReadOnlyList<ConflictPath> Human, string Why);

/// <summary>
/// A candidate C combined with the target B as both stood at one observation, or why they aren't. The combination's
/// own commit (<see cref="Commit"/>) is a third thing beside C and GitHub's test merge: it has B and C as its parents,
/// it is kept under <see cref="PullRequestRefs.DisposableRoot"/>, and it says in its own message that it is not to be
/// published.
/// </summary>
/// <param name="Id">The combination's id; a fresh one for every go.</param>
/// <param name="State">A <see cref="CombinationState"/>.</param>
/// <param name="Head">H, the pull request's head it was made for.</param>
/// <param name="Candidate">C.</param>
/// <param name="Target">B.</param>
/// <param name="Commit">X, the combination's own commit; null when none was made (up to date, taken, conflict, refused).</param>
/// <param name="Tree">The tree that would be tested: X's, or C's own when it is up to date.</param>
/// <param name="Parents">X's parents: B, then C.</param>
/// <param name="Ref">The ref that keeps X.</param>
/// <param name="TestMerge">M as GitHub named it when this was made, if it did: kept to be told apart from X, and for nothing else.</param>
/// <param name="MergeBase">On a conflict: the commit both sides build on, the third of the three inputs.</param>
/// <param name="AutoTree">On a conflict: the tree git wrote, with everything that merged by itself and the conflicts marked in place. A resolution is held against it.</param>
/// <param name="Review">Why a person has to look (<see cref="HumanReview"/>); empty when nothing asks for that.</param>
/// <param name="Explanation">For a resolution: the diff that explains it, against both parents at once.</param>
/// <param name="Earlier">For <see cref="CombinationState.Superseded"/>: the state it had.</param>
/// <param name="SupersededWhy">And what moved.</param>
internal sealed record PullRequestCombination(string Id, string RunId, string State, string Head, string Candidate, string? CandidateTree, string Target, string? TargetTree,
    string? Commit, string? Tree, IReadOnlyList<string> Parents, string? Ref, string? TestMerge, IReadOnlyList<ConflictPath> Conflicts, string? MergeBase, string? AutoTree,
    IReadOnlyList<string> Review, string Note, string? Explanation = null, string? Earlier = null, string? SupersededWhy = null)
{
    /// <summary>What kind of record this is, in its fingerprint.</summary>
    public const string Record = "prCombination";

    /// <summary>Whether there is something to test: the two merged, a resolution was proposed, or the candidate holds the target already.</summary>
    public bool Testable => State is CombinationState.Clean or CombinationState.Resolved or CombinationState.UpToDate;

    /// <summary>
    /// The identity of what was combined and what it came to: the three commits, the tree and where it stands. What an
    /// approval of a merge names (<see cref="MergeApproval"/>): an approval of another combination, or of this one
    /// before it changed, is not of this.
    /// </summary>
    public string Fingerprint => Canonical.Digest(Record, new JsonObject
    {
        ["id"] = Id, ["run"] = RunId, ["state"] = State, ["head"] = Head, ["candidate"] = Candidate, ["target"] = Target, ["commit"] = Commit, ["tree"] = Tree,
    });

    /// <summary>This as history: everything it was, and that it no longer stands. Its refs are left for whatever still names it.</summary>
    public PullRequestCombination Supersede(string why) => State == CombinationState.Superseded ? this : this with { State = CombinationState.Superseded, Earlier = State, SupersededWhy = why };
}

/// <summary>The person's approval of bringing the target into the pull request's branch, for one combination exactly.</summary>
/// <param name="Combination">The <see cref="PullRequestCombination.Fingerprint"/> that was shown.</param>
/// <param name="Reference">The id of the decision it was given by.</param>
internal sealed record MergeApproval(string Combination, string Reference);

/// <summary>How making an approved merge came out.</summary>
internal static class MergeStatus
{
    public const string Made = "made", Refused = "refused", Failed = "failed", Untrusted = "untrusted";
}

/// <summary>
/// A merge of the target into the pull request's branch that the person approved: a commit of its own, with the
/// candidate first and the target second as its parents, kept as the run's own. It is a new candidate: nothing that
/// was shown of the earlier candidate, or of the combination it has the tree of, is shown of it.
/// </summary>
internal sealed record ApprovedMerge(string Status, string Message, string? Commit = null, string? Tree = null, IReadOnlyList<string>? Parents = null, string? Ref = null);

/// <summary>Which of the three moments a pull request's head and base are looked at again.</summary>
internal static class RevalidationStage
{
    public const string Scheduling = "scheduling", Accepting = "accepting", Publication = "publication";
}

/// <summary>What looking again found.</summary>
internal static class RevalidationState
{
    /// <summary>Both are where they were pinned.</summary>
    public const string Current = "current";
    /// <summary>Only the base moved: the candidate stands, what it was combined with doesn't.</summary>
    public const string BaseMoved = "baseMoved";
    /// <summary>The head has commits on top of what was pinned.</summary>
    public const string HeadAdvanced = "headAdvanced";
    /// <summary>The head no longer holds what was pinned: it was rewritten (a force-push).</summary>
    public const string Rewritten = "rewritten";
    /// <summary>The head is somewhere else, and its commit isn't here to say how: taken for a rewrite until it is fetched.</summary>
    public const string HeadMoved = "headMoved";
    /// <summary>Nothing moved, and something else keeps it from going on.</summary>
    public const string Refused = "refused";
}

/// <summary>What one look again came to.</summary>
/// <param name="Stage">A <see cref="RevalidationStage"/>.</param>
/// <param name="State">A <see cref="RevalidationState"/>.</param>
/// <param name="Proceed">Whether what was about to be done may be.</param>
/// <param name="FreshCombination">Whether the candidate has to be combined anew, against the pull request as it is now.</param>
/// <param name="NewDecision">Whether what was decided on the earlier diff no longer counts: the change has to be shown and decided again.</param>
/// <param name="History">The earlier combination, as it now stands in history; null when there was none or it still stands.</param>
internal sealed record Revalidation(string Stage, string State, bool Proceed, string Why, bool FreshCombination = false, bool NewDecision = false, PullRequestCombination? History = null);

/// <summary>How carrying a change over to a rewritten head came out.</summary>
internal static class CarryStatus
{
    public const string Carried = "carried", Conflict = "conflict", Refused = "refused", Unsupported = "unsupported", Failed = "failed", Untrusted = "untrusted";
    /// <summary>The rewritten branch already has everything the change made: there is no commit to make and nothing to decide.</summary>
    public const string NothingToCarry = "nothingToCarry";
}

/// <summary>
/// A candidate's change put on a head that was rewritten: a new commit on the new head, with a diff of its own. It is
/// never decided already (<see cref="NeedsDecision"/>): what was approved was another diff on another head.
/// </summary>
/// <param name="Commit">The new candidate, on the new head.</param>
/// <param name="Diff">What it changes from the new head: the diff to show and decide on.</param>
/// <param name="DiffDigest">A digest of <paramref name="Diff"/>.</param>
/// <param name="EarlierDiffDigest">A digest of what the earlier candidate changed from the earlier head. That the two are the same decides nothing.</param>
/// <param name="Squashed">The commits the change was made of, oldest first, each with who wrote it and what it said: one commit carries them over, so this is where their authors and messages are kept (the first <see cref="PullRequestCombinations.MaxSquashed"/>, each message cut at <see cref="PullRequestCombinations.MaxMessage"/> characters).</param>
internal sealed record CarriedChange(string Status, string Message, string? Commit = null, string? Tree = null, string? Ref = null, string? Diff = null, string? DiffDigest = null, string? EarlierDiffDigest = null,
    IReadOnlyList<string>? Conflicts = null, IReadOnlyList<CarriedCommit>? Squashed = null)
{
    /// <summary>Always, for a change that was carried: no earlier decision is carried with it.</summary>
    public bool NeedsDecision => Status == CarryStatus.Carried;
}

/// <summary>One commit of a change that was carried over as a single new one.</summary>
/// <param name="Author">Who wrote it, as "name &lt;address&gt;", on one line.</param>
/// <param name="Message">What it said, cut at a limit.</param>
internal sealed record CarriedCommit(string Commit, string Author, string Message);

/// <summary>
/// What the run says of a candidate's history, for the rule every candidate is held to
/// (<see cref="PullRequestCombinations.HistoryAsync"/>). None of it is read from GitHub or said by a worker.
/// </summary>
/// <param name="Approved">The merges the person approved (<see cref="PullRequestCombinations.ApproveMergeAsync"/>), as the run recorded them: the only merges a candidate's history may hold.</param>
/// <param name="RunRefs">Refs of the run's own, by their full names, that may hold the candidate's commits: a worker's branch, the ref an attempt's result is kept by. Any other ref that holds one is the person's, or something made here for another purpose.</param>
/// <param name="RunFolders">Worktrees of the run's own whose checked-out commit may be one of the candidate's.</param>
internal sealed record CandidateTerms(IReadOnlyList<ApprovedMerge>? Approved = null, IReadOnlyCollection<string>? RunRefs = null, IReadOnlyCollection<string>? RunFolders = null)
{
    public static readonly CandidateTerms None = new();
}

/// <summary>One commit of a candidate's history above the pull request's head, newest first in a chain.</summary>
internal sealed record ChainCommit(string Commit, IReadOnlyList<string> Parents);

/// <summary>What writing a commit's files out came to.</summary>
/// <param name="Problem">Why nothing was written; null when it was.</param>
/// <param name="Note">What a worker in the folder has to know: the files are the commit's own bytes, with no filter, no line-ending conversion and no Git LFS download.</param>
/// <param name="LfsPointers">How many files are Git LFS pointers: they are the pointers, not the files they stand for.</param>
internal sealed record WrittenCopy(string? Problem, string Note = "", int LfsPointers = 0)
{
    public bool Ok => Problem == null;
}

/// <summary>
/// What the one look before publication came to: <see cref="Check"/> says whether and why, as the other two looks
/// do; <see cref="Permit"/> is there exactly when it may go on; <see cref="Remarks"/> is what whoever sends still
/// has to do, because nothing here can.
/// </summary>
internal sealed record PublicationCheck(Revalidation Check, MaySend? Permit, IReadOnlyList<string> Remarks)
{
    public bool Proceed => Check.Proceed && Permit != null;
    public string State => Check.State;
    public string Why => Check.Why;
    public PullRequestCombination? History => Check.History;
}
