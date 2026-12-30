using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

// What looking for a pull request to link comes to, as data: one of eight outcomes, never null and never a guess.
// Only one of them (found) carries a link, so nothing that follows a link (a watch, a repair, an action) can start
// from any of the others; and only one (absent) says there is none, so nothing that follows "there is none" (a draft)
// can start from a failure to find out.

/// <summary>What looking for a pull request came to.</summary>
internal static class PrOutcome
{
    /// <summary>One pull request, read from GitHub and checked: <see cref="PrResolution.Binding"/> is there to confirm.</summary>
    public const string Found = "found";
    /// <summary>GitHub answered, for a repository it showed, that there is none.</summary>
    public const string Absent = "absent";
    /// <summary>More than one fits. They are listed, and none is chosen.</summary>
    public const string Ambiguous = "ambiguous";
    /// <summary>GitHub wouldn't say: not found, refused (a 403 that doesn't say whether for permission or for asking too fast) or the credential turned down. That may be what may be seen, not what is there.</summary>
    public const string AccessUnknown = "accessUnknown";
    /// <summary>GitHub didn't answer, or answered that it failed.</summary>
    public const string Offline = "offline";
    /// <summary>GitHub was asked too often; <see cref="PrResolution.ResetAt"/> says when to ask again, when GitHub said.</summary>
    public const string RateLimited = "rateLimited";
    /// <summary>Not something LlamaTree links: another service (Azure DevOps), a host it doesn't ask, another repository's pull request, one that is closed.</summary>
    public const string Unsupported = "unsupported";
    /// <summary>Something the link stands on is missing or doesn't agree: here (no remote, no trust, no branch) or in GitHub's answer (cut short, moved, a repository that is no longer the one named).</summary>
    public const string Incomplete = "incomplete";

    public static readonly IReadOnlyList<string> All = [Found, Absent, Ambiguous, AccessUnknown, Offline, RateLimited, Unsupported, Incomplete];
}

/// <summary>Why, more closely, for whoever decides what to offer next. A code, never shown by itself.</summary>
internal static class PrReason
{
    public const string Verified = "verified", NoneOpen = "noneOpen", NoSuchNumber = "noSuchNumber", SeveralOpen = "severalOpen",
        NotVisible = "notVisible", CredentialRejected = "credentialRejected", Forbidden = "forbidden",
        NoAnswer = "noAnswer", TimedOut = "timedOut", ServerError = "serverError", RateLimit = "rateLimit",
        AzureDevOps = "azureDevOps", UnknownHost = "unknownHost", HostNotAllowed = "hostNotAllowed", NotPullRequestUrl = "notPullRequestUrl", OtherRepository = "otherRepository", NotOpen = "notOpen",
        NoRemote = "noRemote", Untrusted = "untrusted", NoBranch = "noBranch", LocalIdentity = "localIdentity", Redirected = "redirected", RepositoryChanged = "repositoryChanged",
        PullRequestChanged = "pullRequestChanged", Truncated = "truncated", Unread = "unread", NotPending = "notPending",
        NameRefused = "nameRefused", Refused = "refused", PushMapping = "pushMapping", SettingsUnread = "settingsUnread";
}

/// <summary>Where a pull request is asked for: the names as they are now. An address, never an identity: a repository renamed or moved answers to another.</summary>
/// <param name="Host">The host by its canonical name ("github.com").</param>
internal sealed record PrAddress(string Host, string Owner, string Repo, int Number)
{
    /// <summary>The pull request's page.</summary>
    public string Url => $"https://{Host}/{Owner}/{Repo}/pull/{Number}";
}

/// <summary>The repository here and whose work it is, as whoever asks knows them.</summary>
/// <param name="Root">The checkout's folder.</param>
/// <param name="Branch">The branch asked about; its remote is the one read (else origin). Null to read origin.</param>
/// <param name="LocalRepository">What the link keeps as the repository here (<see cref="PrLink.LocalRepository"/>): an id, not a path.</param>
/// <param name="RunId">The run the link is for; null for a pull request that is only watched.</param>
internal sealed record PrLocal(string Root, string? Branch, string LocalRepository, string? RunId = null);

/// <summary>Which service a checkout's remote is on, read from its git configuration only when that is trusted.</summary>
/// <param name="Outcome"><see cref="PrOutcome.Found"/> (a GitHub repository, in <paramref name="Host"/>), <see cref="PrOutcome.Unsupported"/> or <see cref="PrOutcome.Incomplete"/>.</param>
/// <param name="Reason">A <see cref="PrReason"/>.</param>
/// <param name="Host">The remote, when it is one a pull request can be linked on.</param>
/// <param name="Push">The repository the branch is pushed to, when that is known for a fact (a setting names the remote, and git has a record of the branch there) and it is on GitHub too: where a pull request from the branch has its head. Null when it wasn't asked for.</param>
/// <param name="PushBranch">The name the branch is pushed under there.</param>
/// <param name="PushReason">Why where the branch is pushed isn't known (a <see cref="PrReason"/>); null when it is.</param>
/// <param name="PushMessage">That, in words.</param>
internal sealed record LocalRemote(string Outcome, string Reason, string Message, RepoHost? Host = null, RepoHost? Push = null, string? PushBranch = null, string? PushReason = null, string? PushMessage = null);

/// <summary>How the repository here stands to a pull request.</summary>
internal static class PrRelation
{
    /// <summary>Its remote is the repository the pull request is into.</summary>
    public const string Base = "base";
    /// <summary>Its remote is the fork the pull request is from.</summary>
    public const string Head = "head";
    /// <summary>Its remote is another fork of the repository the pull request is into: the pull request can be read, and its branch is someone else's.</summary>
    public const string Fork = "fork";
}

/// <summary>One pull request that fits, to show and to choose by. Two from branches of one name differ in <see cref="HeadRepositoryId"/>; two from one branch differ in <see cref="Number"/> and <see cref="BaseRef"/>.</summary>
/// <param name="Title">Text someone else wrote: shown as text only.</param>
/// <param name="BaseRepository">"owner/name" as it is now, to show.</param>
/// <param name="HeadRepository">"owner/name" of the repository the branch is in; null when it is gone.</param>
/// <param name="BaseRef">The ref it is into, in full.</param>
/// <param name="HeadRef">The ref it is from, in full.</param>
internal sealed record PrCandidate(PrAddress Address, string Title, string BaseRepository, string BaseRepositoryId, string BaseRef, string? HeadRepository, string? HeadRepositoryId, string? HeadOwner, string HeadRef, bool Draft, string State)
{
    public int Number => Address.Number;

    /// <summary>One line for a person.</summary>
    public string Text => GitHubJson.Shown($"#{Number} {HeadRepository ?? (HeadOwner ?? "someone") + "'s deleted fork"}:{Short(HeadRef)} into {BaseRepository}:{Short(BaseRef)}{(Draft ? " (draft)" : "")}{(State == "open" ? "" : $" ({State})")}: {GitHubJson.Shown(Title)}", PrBinding.MaxLine);

    internal static string Short(string full) => full.StartsWith("refs/heads/", StringComparison.Ordinal) ? full["refs/heads/".Length..] : full;
}

/// <summary>
/// A pull request as it was read and checked, for the person to confirm: the link exactly as it would be kept, and
/// what to show beside it. Nothing is linked by this: a run is linked by the person's own
/// <see cref="Teams.Engineering.LinkPullRequest"/>, which names <see cref="PrLink.Fingerprint"/>.
/// </summary>
/// <param name="Link">The link, confirmed: the number and the pull request's own id were read from GitHub.</param>
/// <param name="Address">Where it was read, by the names as they were then.</param>
/// <param name="Head">The commit its branch was at, in full.</param>
/// <param name="Base">The commit of the branch it is into, in full.</param>
/// <param name="HeadOwner">Whose the branch is.</param>
/// <param name="Fork">Whether the branch is in another repository than the one it is into (or was, when that repository is gone).</param>
/// <param name="Relation">A <see cref="PrRelation"/>.</param>
/// <param name="ReadAt">When it was read. No part of the link.</param>
internal sealed record PrBinding(PrLink Link, PrAddress Address, string Title, string Head, string Base, string BaseRepository, string? HeadRepository, string HeadOwner, bool Draft, bool Fork, string Relation, DateTimeOffset ReadAt)
{
    /// <summary>The branch's repository is gone: the pull request can be read, and nothing can be sent to its branch.</summary>
    public bool HeadGone => Link.HeadRepositoryId == null;

    /// <summary>The longest line that is shown.</summary>
    public const int MaxLine = 600;

    /// <summary>
    /// What to show for confirmation, a line each. Every line goes through <see cref="GitHubJson.Shown"/> whatever it
    /// was made of: one line, nothing unseen in it, no longer than <see cref="MaxLine"/>.
    /// </summary>
    public IReadOnlyList<string> Lines => [.. RawLines.Select(line => GitHubJson.Shown(line, MaxLine))];

    private string[] RawLines =>
    [
        $"Pull request #{Link.Number} on {Link.Host}{(Draft ? ", a draft" : "")}: {GitHubJson.Shown(Title)}",
        $"Into {BaseRepository} ({Link.BaseRepositoryId}), {Link.BaseRef} at {GitIds.Short(Base)}",
        HeadGone ? $"From {HeadOwner}'s fork, which is gone: {Link.HeadRef} at {GitIds.Short(Head)}" : $"From {HeadRepository} ({Link.HeadRepositoryId}){(Fork ? ", a fork" : "")}, {Link.HeadRef} at {GitIds.Short(Head)}",
        Relation switch
        {
            PrRelation.Base => "This checkout's remote is the repository it is into.",
            PrRelation.Head => "This checkout's remote is the repository it is from.",
            _ => "This checkout's remote is another fork of the repository it is into: the branch is someone else's.",
        },
    ];
}

/// <summary>Something that can be done on GitHub. Each is found out by itself: that one can be done says nothing of another.</summary>
internal static class GitHubCapability
{
    public const string MetadataRead = "metadataRead", ChecksRead = "checksRead", ReviewRead = "reviewRead", CommentCreate = "commentCreate", PullRequestCreate = "pullRequestCreate", CiRetry = "ciRetry", GitPush = "gitPush";

    public static readonly IReadOnlyList<string> All = [MetadataRead, ChecksRead, ReviewRead, CommentCreate, PullRequestCreate, CiRetry, GitPush];
    /// <summary>The ones that are found out by reading. The rest change something, and nothing here ever tries them.</summary>
    public static readonly IReadOnlyList<string> Reads = [MetadataRead, ChecksRead, ReviewRead];
}

/// <summary>What is known of one capability.</summary>
internal static class CapabilityState
{
    /// <summary>It was done just now, and worked.</summary>
    public const string Available = "available";
    /// <summary>GitHub refused it (401, 403).</summary>
    public const string Denied = "denied";
    /// <summary>Not known: not tried, or trying it told nothing (not found, no answer, asked too often).</summary>
    public const string Unknown = "unknown";
}

/// <summary>One capability and what is known of it.</summary>
/// <param name="Capability">A <see cref="GitHubCapability"/>.</param>
/// <param name="State">A <see cref="CapabilityState"/>.</param>
/// <param name="Reason">A <see cref="GitHubStatus"/> of the request that decided it; "notProbed"; or, when nothing was asked because of the checkout, the <see cref="PrReason"/> for that (untrusted, noRemote, localIdentity, repositoryChanged…).</param>
internal sealed record CapabilityFact(string Capability, string State, string Reason, string Message)
{
    public const string NotProbed = "notProbed";

    /// <summary>Every capability as not found out: what is known before anything is tried.</summary>
    public static IReadOnlyList<CapabilityFact> NoneProbed() => [.. GitHubCapability.All.Select(Unprobed)];

    public static CapabilityFact Unprobed(string capability) => new(capability, CapabilityState.Unknown, NotProbed,
        GitHubCapability.Reads.Contains(capability) ? "Not tried yet." : "Not tried: finding out would change something on GitHub, and nothing is changed to find out. Reading says nothing of it.");
}

/// <summary>
/// What looking for a pull request came to. Made only by <see cref="Found"/> and <see cref="Not"/>, so a binding (and
/// with it a link) is there exactly when the outcome is <see cref="PrOutcome.Found"/>.
/// </summary>
internal sealed class PrResolution
{
    private PrResolution(string outcome, string reason, string message, PrBinding? binding, IReadOnlyList<PrCandidate> candidates, DateTimeOffset? resetAt, IReadOnlyList<CapabilityFact> capabilities) =>
        (Outcome, Reason, Message, Binding, Candidates, ResetAt, Capabilities) = (outcome, reason, message, binding, candidates, resetAt, capabilities);

    /// <summary>A <see cref="PrOutcome"/>.</summary>
    public string Outcome { get; }
    /// <summary>A <see cref="PrReason"/>.</summary>
    public string Reason { get; }
    /// <summary>For a person, in LlamaTree's own words.</summary>
    public string Message { get; }
    /// <summary>The pull request to confirm; there exactly when it was found.</summary>
    public PrBinding? Binding { get; }
    /// <summary>The pull requests that fit: the ones to choose between when ambiguous, the one that isn't linked when it is closed.</summary>
    public IReadOnlyList<PrCandidate> Candidates { get; }
    /// <summary>When GitHub says to ask again, when it said.</summary>
    public DateTimeOffset? ResetAt { get; }
    /// <summary>Every capability, each by itself. Only reading the pull request is decided by looking for it.</summary>
    public IReadOnlyList<CapabilityFact> Capabilities { get; }

    /// <summary>
    /// When the branch has no open pull request (<see cref="KnownAbsent"/>): whose branches were asked for, as
    /// "owner:branch": the one the branch is pushed as, and a branch of its name in each other GitHub remote of the
    /// checkout. Empty for every other outcome. For showing to the person before anything is made on the strength of it.
    /// </summary>
    public IReadOnlyList<string> LookedFor { get; private init; } = [];
    /// <summary>
    /// When the branch has no open pull request: every repository whose list of open pull requests was read whole,
    /// as "owner/name". Those and no others: not forks of them that are no remote of the checkout (they can't be
    /// enumerated), nor a repository between a fork and the one GitHub names as its parent or its source.
    /// </summary>
    public IReadOnlyList<string> LookedIn { get; private init; } = [];

    /// <summary>The link to confirm, or null: there is none to watch, repair or act on unless one pull request was found.</summary>
    public PrLink? Link => Binding?.Link;
    /// <summary>
    /// The branch has no open pull request, as far as can be known: where it is pushed is known for a fact (a setting
    /// names the remote, and git has a record of the branch there), and the lists in <see cref="LookedIn"/> were each
    /// read whole for <see cref="LookedFor"/> with none from it. This is what a draft may later be made on, so it is
    /// false for every way of not finding out, and false too for a number that isn't there
    /// (<see cref="PrReason.NoSuchNumber"/>), which says nothing of the branch. It covers what those two lists say
    /// and no more: show them to the person before making anything.
    /// </summary>
    public bool KnownAbsent => Outcome == PrOutcome.Absent && Reason == PrReason.NoneOpen && LookedFor.Count > 0 && LookedIn.Count > 0;

    /// <summary>
    /// The person's confirmation of what was found, as the command a run takes: sent only when they have said yes to
    /// <see cref="PrBinding.Lines"/>. Null unless one was found: for any other outcome there is no command to send, and
    /// in particular never the one with no link in it, which unlinks.
    /// </summary>
    /// <param name="expectedRevision">The run's references' revision as the person saw it.</param>
    /// <param name="replaces">The link the run has now, as the person saw it; null for a run that has none.</param>
    public LinkPullRequest? Confirmation(string requestId, int expectedRevision, string? replaces = null) =>
        Link is { } link ? new(requestId, ReferenceActor.Person, expectedRevision, link.Fingerprint, replaces) : null;

    public static PrResolution Found(PrBinding binding) => (binding.Link.Problem ?? (binding.Link.State == PrLinkState.Confirmed ? null : "The pull request's number was not read back.")) is { } problem
        ? Not(PrOutcome.Incomplete, binding.Link.RunId is { } run && !FactRules.Id(run) || !FactRules.Id(binding.Link.LocalRepository) ? PrReason.LocalIdentity : PrReason.Unread, problem)
        : new(PrOutcome.Found, PrReason.Verified, $"Found pull request #{binding.Link.Number}. Nothing is linked until you confirm it.", binding, [], null, Metadata(CapabilityState.Available, GitHubStatus.Ok, "The pull request was read just now."));

    public static PrResolution Not(string outcome, string reason, string message, IReadOnlyList<PrCandidate>? candidates = null, DateTimeOffset? resetAt = null, CapabilityFact? metadata = null) =>
        outcome == PrOutcome.Found || !PrOutcome.All.Contains(outcome) ? throw new ArgumentException("A pull request is found only with its binding.", nameof(outcome))
        : new(outcome, reason, message, null, candidates ?? [], resetAt, metadata == null ? CapabilityFact.NoneProbed() : [.. CapabilityFact.NoneProbed().Select(c => c.Capability == metadata.Capability ? metadata : c)]);

    /// <summary>No open pull request from any of <paramref name="lookedFor"/> into any of <paramref name="lookedIn"/>, each list read whole: the one outcome that is <see cref="KnownAbsent"/>.</summary>
    public static PrResolution NoneOpen(IReadOnlyList<string> lookedFor, IReadOnlyList<string> lookedIn) =>
        lookedFor.Count == 0 || lookedIn.Count == 0 ? throw new ArgumentException("There is none only of what was looked for, where it was looked for.")
        : new(PrOutcome.Absent, PrReason.NoneOpen,
            $"GitHub lists no open pull request from {string.Join(", ", lookedFor)} into {string.Join(", ", lookedIn)}. Not looked in: forks of {(lookedIn.Count == 1 ? "that repository" : "those")} that are no remote of this checkout, and any repository between a fork and what GitHub names as its parent.",
            null, [], null, CapabilityFact.NoneProbed()) { LookedFor = [.. lookedFor], LookedIn = [.. lookedIn] };

    private static IReadOnlyList<CapabilityFact> Metadata(string state, string reason, string message) =>
        [.. CapabilityFact.NoneProbed().Select(c => c.Capability == GitHubCapability.MetadataRead ? new CapabilityFact(c.Capability, state, reason, message) : c)];
}
