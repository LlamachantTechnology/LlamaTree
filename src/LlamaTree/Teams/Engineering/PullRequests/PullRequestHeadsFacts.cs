using System.Text.RegularExpressions;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

// What fetching a pull request's two commits comes to, as data. The head H and the base B are the commits GitHub
// named; what is fetched is held against them by full id, and only a fetch that brought exactly those two is kept.

/// <summary>How a go at fetching a pull request's head and base came out.</summary>
internal static class HeadsStatus
{
    /// <summary>Both commits are here, are the very ones that were observed, and are kept by refs of LlamaTree's own.</summary>
    public const string Fetched = "fetched";
    /// <summary>A ref was somewhere else than it was observed at: nothing is kept, and what was reserved on the observation no longer stands.</summary>
    public const string Moved = "moved";
    /// <summary>A ref is no longer on the remote.</summary>
    public const string Gone = "gone";
    /// <summary>The repository's own settings can run programs and the person hasn't trusted it: no git command was run for this.</summary>
    public const string Untrusted = "untrusted";
    /// <summary>A name is not one that is given to git (a ref, a remote, an id): nothing was run.</summary>
    public const string Refused = "refused";
    /// <summary>The checkout has no such remote, or it has more than one address.</summary>
    public const string NoRemote = "noRemote";
    /// <summary>What a ref points at is not a commit.</summary>
    public const string NotCommit = "notCommit";
    /// <summary>Another window is at this very preparation.</summary>
    public const string Busy = "busy";
    /// <summary>The preparation's id already keeps another commit: a name once given to a commit never moves to another.</summary>
    public const string AlreadyPinned = "alreadyPinned";
    public const string TimedOut = "timedOut";
    public const string Failed = "failed";
}

/// <summary>Whose the branch of a pull request is, for what may be done with it.</summary>
internal static class HeadKind
{
    /// <summary>A branch of the repository the pull request is into.</summary>
    public const string Branch = "branch";
    /// <summary>A branch of a fork: someone else's. It is read, through the pull request's own ref, and nothing is sent to it.</summary>
    public const string Fork = "fork";
    /// <summary>Its repository is gone. What it was is read through the pull request's own ref, and there is nowhere to send anything.</summary>
    public const string Gone = "gone";
}

/// <summary>
/// The refs of LlamaTree's own that a pull request's commits are held by, and the rules for the names given to git.
/// Three places, each for one thing:
/// <list type="bullet">
/// <item><see cref="IncomingRoot"/>: where a fetch writes, for as long as the fetch takes. Never relied on afterwards.</item>
/// <item><see cref="CandidateBuilder.RefRoot"/>, under names beginning "pr-": the head and base once they were
/// confirmed, an approved merge, a change carried over. Kept as any commit of a run is (<see cref="CandidateBuilder.RetainAsync"/>).</item>
/// <item><see cref="DisposableRoot"/>: a combination made to be tested. Nothing under it is ever published
/// (<see cref="PullRequestCombinations.PublishRefusalAsync"/>).</item>
/// </list>
/// </summary>
internal static partial class PullRequestRefs
{
    public const string IncomingRoot = "refs/llamatree/incoming/";
    public const string DisposableRoot = "refs/llamatree/disposable/";

    /// <summary>The longest ref's name that is given to git: a longer one is refused, whatever git would make of it.</summary>
    public const int MaxRef = 255;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_]{0,39}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex RunPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$")]
    private static partial Regex RemotePattern();

    [GeneratedRegex(@"^refs/pull/[1-9][0-9]{0,9}/head$")]
    private static partial Regex PullHead();

    [GeneratedRegex(@"^pr-([A-Za-z0-9][A-Za-z0-9_]{0,39})-(head|base|candidate|merge|carried)$")]
    private static partial Regex Kept();

    /// <summary>Whether <paramref name="id"/> can name a preparation or a combination: small letters, digits and "_", so that it is found again in a ref's name, and so that two ids are never one file or one ref on a disk that doesn't tell capitals apart.</summary>
    public static bool Id(string? id) => id != null && IdPattern().IsMatch(id);

    /// <summary>Whether <paramref name="runId"/> is one of the app's ids for a run (as <see cref="CandidateBuilder.RefOf"/> takes them).</summary>
    public static bool Run(string? runId) => runId != null && RunPattern().IsMatch(runId);

    public static string Incoming(string runId, string id, string which) => Run(runId) && Id(id) && which is "head" or "base"
        ? $"{IncomingRoot}{runId}/{id}/{which}" : throw new ArgumentException("A preparation's refs are named by the app's own ids.");

    public static string Disposable(string runId, string id) => Run(runId) && Id(id)
        ? $"{DisposableRoot}{runId}/{id}" : throw new ArgumentException("A combination's ref is named by the app's own ids.");

    /// <summary>The names, under a run's own refs, that keep a preparation's head and base, a combination's candidate, a merge that was approved, and a change carried over.</summary>
    public static string HeadName(string id) => "pr-" + id + "-head";
    public static string BaseName(string id) => "pr-" + id + "-base";
    public static string CandidateName(string id) => "pr-" + id + "-candidate";
    public static string MergeName(string id) => "pr-" + id + "-merge";
    public static string CarriedName(string id) => "pr-" + id + "-carried";

    /// <summary>
    /// Whether <paramref name="name"/> is a ref a combination made to be tested lives under. What publishes refuses
    /// every such ref as a source, and every commit one of them points at.
    /// </summary>
    public static bool IsDisposable(string? name) => name != null && name.StartsWith(DisposableRoot, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="name"/> is any ref of LlamaTree's own: none of them is a branch, and none is ever sent anywhere.</summary>
    public static bool IsInternal(string? name) => name != null && name.StartsWith("refs/llamatree/", StringComparison.Ordinal);

    /// <summary>
    /// The preparation a ref of LlamaTree's own belongs to, when it is one made here for <paramref name="runId"/>;
    /// null for any other ref, which is then not this code's to remove.
    /// </summary>
    public static string? Owner(string runId, string name)
    {
        if (!Run(runId)) return null;
        var incoming = IncomingRoot + runId + "/";
        if (name.StartsWith(incoming, StringComparison.Ordinal))
            return name[incoming.Length..].Split('/') is [var id, "head" or "base"] && Id(id) ? id : null;
        var disposable = DisposableRoot + runId + "/";
        if (name.StartsWith(disposable, StringComparison.Ordinal)) return Id(name[disposable.Length..]) ? name[disposable.Length..] : null;
        var kept = CandidateBuilder.RefRoot + runId + "/";
        return name.StartsWith(kept, StringComparison.Ordinal) && Kept().Match(name[kept.Length..]) is { Success: true } m ? m.Groups[1].Value : null;
    }

    /// <summary>What a ref of the run's own that was made here keeps (head, base, candidate, merge, carried); null for any other ref.</summary>
    public static string? Kind(string runId, string name)
    {
        var kept = CandidateBuilder.RefRoot + runId + "/";
        return Run(runId) && name.StartsWith(kept, StringComparison.Ordinal) && Kept().Match(name[kept.Length..]) is { Success: true } m ? m.Groups[2].Value : null;
    }

    /// <summary>
    /// What keeps <paramref name="name"/> from being given to git as a ref to fetch, in words; null when it may be.
    /// It is a branch written in full (refs/heads/…) or a pull request's own ref (refs/pull/N/head), by the rules a
    /// ref's name follows, and no longer than <see cref="MaxRef"/>. So it always begins "refs/": whatever follows,
    /// "-x" or "--upload-pack=…" included, git reads it as a ref's name and never as an option.
    /// </summary>
    public static string? RefProblem(string? name) =>
        name == null ? "No ref is named."
        : name.Length > MaxRef ? $"That ref's name is longer than {MaxRef} characters."
        : !FactRules.Ref(name) || name.Any(Unseen) ? "That is not a ref's name written in full."
        : !name.StartsWith("refs/heads/", StringComparison.Ordinal) && !PullHead().IsMatch(name) ? "Only a branch (refs/heads/…) or a pull request's own ref (refs/pull/N/head) is fetched."
        : name.Split('/').Any(part => part.Length == 0 || part[0] == '.' || part.EndsWith(".lock", StringComparison.Ordinal) || part.EndsWith('.')) ? "A part of that ref's name is not one a ref can have."
        : null;

    /// <summary>A character that isn't seen, or that changes how what follows is shown: a control, a mark of direction, a separator of lines.</summary>
    private static bool Unseen(char c) => char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format
        or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator;

    /// <summary>What keeps <paramref name="name"/> from being given to git as a remote's name; null when it may be. Never an address, and never anything that begins with "-".</summary>
    public static string? RemoteProblem(string? name) =>
        name != null && RemotePattern().IsMatch(name) && !name.Contains("..", StringComparison.Ordinal) && !name.EndsWith(".lock", StringComparison.Ordinal) ? null
        : "That is not a remote's name: a remote is named as the checkout's settings name it, never by an address.";
}

/// <summary>
/// Where a pull request's two commits are fetched from, and whether anything may ever be sent to its branch: one
/// remote of the checkout, the ref each is under there, and the commits GitHub named. Made from what was read and
/// checked of the pull request (<see cref="Of"/>).
/// </summary>
/// <param name="Remote">The checkout's remote, by its name.</param>
/// <param name="HeadRef">The ref the head is fetched from: the branch itself, or the pull request's own ref for a branch that is someone else's or gone.</param>
/// <param name="BaseRef">The branch the pull request is into, in full.</param>
/// <param name="Head">H, in full, as observed.</param>
/// <param name="Base">B, in full, as observed.</param>
/// <param name="Kind">A <see cref="HeadKind"/>.</param>
/// <param name="Publishable">Whether the branch is one a reviewed repair could be sent to at all. False says no; true says only that this doesn't rule it out.</param>
/// <param name="NotPublishable">Why not, in words; null when <paramref name="Publishable"/>.</param>
internal sealed record PullRequestSource(string Remote, string HeadRef, string BaseRef, string Head, string Base, string Kind, bool Publishable, string? NotPublishable)
{
    /// <summary>
    /// The source for the pull request <paramref name="binding"/> names, through the checkout's remote
    /// <paramref name="remote"/> (the repository it is into: <see cref="PullRequestHeads.RemoteOfAsync"/>). A branch
    /// in a fork, and one whose repository is gone, are read through refs/pull/N/head, which the repository the pull
    /// request is into keeps for it, and are not publishable.
    /// </summary>
    public static PullRequestSource Of(PrBinding binding, string remote)
    {
        var kind = binding.HeadGone ? HeadKind.Gone : binding.Fork ? HeadKind.Fork : HeadKind.Branch;
        var why = kind switch
        {
            HeadKind.Gone => "The repository this pull request's branch was in is gone. Its commits are read from the pull request itself, and there is no branch to send anything to.",
            HeadKind.Fork => $"This pull request's branch is in a fork ({binding.HeadRepository ?? binding.HeadOwner}): someone else's. Its commits are read from the pull request itself, and nothing is sent to it.",
            _ => null,
        };
        return new(remote, kind == HeadKind.Branch ? binding.Link.HeadRef : $"refs/pull/{binding.Link.Number}/head", binding.Link.BaseRef, binding.Head, binding.Base, kind, why == null, why);
    }

    /// <summary>What keeps this from being fetched, in words; null when nothing does. Looked at before any git command is run.</summary>
    public string? Problem =>
        PullRequestRefs.RemoteProblem(Remote) ?? PullRequestRefs.RefProblem(HeadRef) ?? PullRequestRefs.RefProblem(BaseRef)
        ?? (!GitIds.Full(Head) || !GitIds.Full(Base) ? "The head and the base are not both full object ids: a short name or a branch is not an identity."
            : Kind is not (HeadKind.Branch or HeadKind.Fork or HeadKind.Gone) ? "Whose the branch is isn't said."
            : Publishable != (NotPublishable == null) || Publishable && Kind != HeadKind.Branch ? "Only a branch of the repository the pull request is into can be one to send to, and why another isn't is said."
            : null);
}

/// <summary>One commit as it was confirmed after a fetch.</summary>
/// <param name="Commit">Its full id: the very one observed.</param>
/// <param name="Tree">Its tree.</param>
/// <param name="Parents">Its parents, in order.</param>
/// <param name="Ref">The ref of LlamaTree's own that keeps it.</param>
internal sealed record PinnedCommit(string Commit, string Tree, IReadOnlyList<string> Parents, string Ref);

/// <summary>
/// A pull request's head and base, here and confirmed: what a repair starts from (<see cref="Head"/>, whatever the
/// person's folder has checked out) and what it is to be combined with (<see cref="Base"/>).
/// </summary>
/// <param name="Id">The preparation's id.</param>
/// <param name="MergeBase">The commit both build on; null when they share none.</param>
internal sealed record PullRequestPins(string RunId, string Id, PullRequestSource Source, PinnedCommit Head, PinnedCommit Base, string? MergeBase)
{
    /// <summary>Whether the head already holds the base it is into.</summary>
    public bool BaseInHead => MergeBase == Base.Commit;
}

/// <summary>What a go at fetching came to.</summary>
/// <param name="Status">A <see cref="HeadsStatus"/>.</param>
/// <param name="Pins">There exactly when it is <see cref="HeadsStatus.Fetched"/>.</param>
/// <param name="SeenHead">Where the head's ref was when it was fetched, when that was read.</param>
/// <param name="SeenBase">The same for the base.</param>
internal sealed record HeadsFetch(string Status, string Message, PullRequestPins? Pins = null, string? SeenHead = null, string? SeenBase = null)
{
    public bool Ok => Status == HeadsStatus.Fetched && Pins != null;
}

/// <summary>A pull request's head and base as they were last read from GitHub, and its test merge when GitHub named one.</summary>
/// <param name="Merge">GitHub's own test merge M. Kept only to be told apart: it is never combined, tested as the combination, or published.</param>
/// <param name="MergeKnown">Whether what was read says what the test merge is: true for a snapshot (where none named means GitHub has none now), false for a reading that never asked. Publication is prepared only on one that knows.</param>
internal sealed record HeadsObservation(string Head, string Base, PrTestMerge? Merge = null, bool MergeKnown = false)
{
    /// <summary>A pull request as it was linked: its head and base, and nothing of its test merge.</summary>
    public static HeadsObservation Of(PrBinding binding) => new(binding.Head, binding.Base);
    /// <summary>A snapshot of the pull request: its head and base, and its test merge as GitHub has it (or that it has none).</summary>
    public static HeadsObservation Of(PrSnapshot snapshot) => new(snapshot.Head, snapshot.Base, snapshot.Merge, true);
}

/// <summary>One ref looked at by a sweep.</summary>
/// <param name="Commit">What it pointed at when it was looked at.</param>
/// <param name="Removed">Whether it was removed; when not, <paramref name="Why"/> says what kept it.</param>
internal sealed record RefSwept(string Ref, string? Commit, bool Removed, string Why);
