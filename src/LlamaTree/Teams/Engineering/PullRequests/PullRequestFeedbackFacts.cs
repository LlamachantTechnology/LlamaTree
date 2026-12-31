using System.Text.RegularExpressions;
using LlamaTree.Git.GitHub;

namespace LlamaTree.Teams.Engineering.PullRequests;

// What reviewers said on a pull request, sorted into what may become bounded work and what may not. Every word of
// it is someone else's: it is kept as quoted text (PrQuoted) and compared by its digest. What a piece of feedback is
// taken to be comes from GitHub's own fields (the review's state, whether the thread is resolved or outdated, where
// the comment is) and from two marks of form (GitHub's own suggestion block, a closing question mark), which can
// only ever make it something that is acted on less. No file, permission, command or address is taken from the text.

/// <summary>What a piece of feedback is taken to be.</summary>
internal static class PrFeedbackClass
{
    /// <summary>A comment on a line made in a review that requests changes, or such a review's own words.</summary>
    public const string RequestedChange = "requestedChange";
    /// <summary>A comment on a line that carries one of GitHub's suggestion blocks, in a review that requests nothing.</summary>
    public const string Suggestion = "suggestion";
    /// <summary>It ends in a question mark.</summary>
    public const string Question = "question";
    /// <summary>An approval.</summary>
    public const string Acknowledgement = "acknowledgement";
    /// <summary>A comment on a line in a review that requests nothing.</summary>
    public const string Remark = "remark";
    /// <summary>A comment of the conversation, or the words of a review that only comments: on no line, and by default no request.</summary>
    public const string General = "general";
    /// <summary>What kind of review it was made in isn't known.</summary>
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All = [RequestedChange, Suggestion, Question, Acknowledgement, Remark, General, Unknown];
}

/// <summary>What is done with a piece of feedback. Only <see cref="Propose"/> leads to a draft task, and a draft is not work.</summary>
internal static class PrFeedbackDisposition
{
    /// <summary>It goes into a draft task for a person or the lead to complete and approve.</summary>
    public const string Propose = "propose";
    /// <summary>A person has to say what is to be done about it.</summary>
    public const string AskPerson = "askPerson";
    /// <summary>The lead has to decide between it and another.</summary>
    public const string AskLead = "askLead";
    /// <summary>Shown, and nothing follows from it.</summary>
    public const string Informational = "informational";
    /// <summary>Kept for the record, and nothing is done about it by itself.</summary>
    public const string Suppressed = "suppressed";

    public static readonly IReadOnlyList<string> All = [Propose, AskPerson, AskLead, Informational, Suppressed];
}

/// <summary>Why a piece of feedback has the disposition it has. Codes.</summary>
internal static class PrFeedbackReason
{
    // suppressed
    public const string Resolved = "resolved", Outdated = "outdated", Self = "self", Dismissed = "dismissed", PendingReview = "pendingReview", Answered = "answered", SupersededByLaterReview = "supersededByLaterReview";
    // a person has to say
    public const string ResolutionUnknown = "resolutionUnknown", UnknownState = "unknownState", Incomplete = "incomplete", UntrustedAuthor = "untrustedAuthor", NoLocation = "noLocation", LocationUnknown = "locationUnknown",
        AmbiguousMove = "ambiguousMove", OutOfScope = "outOfScope", Excluded = "excluded", Question = "question", Suggestion = "suggestion", Remark = "remark";
    /// <summary>The reviewer who asked has approved since (or at the same moment), and has not requested changes again in a new review.</summary>
    public const string ReviewSuperseded = "reviewSuperseded";
    /// <summary>It is on a test and the person's scope does not name that file or its folder outright, or on a file a build reads (a build script, a lockfile, a list of dependencies) and the scope does not name that very file.</summary>
    public const string Guarded = "guarded";
    /// <summary>Something a named reviewer wrote on it has the shape of a credential, which was left out of what is carried. A person has to read it where it is.</summary>
    public const string CredentialShape = "credentialShape";
    /// <summary>Something a named reviewer wrote on it is longer than was read, so whether it has the shape of a credential in it is not known. A person has to read it where it is.</summary>
    public const string CredentialUnknown = "credentialUnknown";
    /// <summary>The file it is on, or the file that one was renamed from or to, is one no comment gets changed (<see cref="PullRequestProtected"/>), though the other name is an ordinary one.</summary>
    public const string ProtectedRename = "protectedRename";
    /// <summary>More was written on it by the reviewers the person named than a proposal carries (<see cref="PullRequestFeedback.MaxQuotedPerItem"/> comments of one thread, <see cref="PullRequestFeedback.MaxQuoted"/> of one proposal): what was asked last may take back what was asked first, and that is not read out of words here. The lead's.</summary>
    public const string LongThread = "longThread";
    /// <summary>The comment it begins with was last changed by another account than its author's: it is not known to be the named reviewer's words.</summary>
    public const string EditedByAnother = "editedByAnother";
    /// <summary>The comment it begins with is hidden on GitHub (minimised).</summary>
    public const string Minimized = "minimized";
    /// <summary>It could not be read as the shape that is read.</summary>
    public const string Malformed = "malformed";
    // the lead has to decide
    public const string Contradiction = "contradiction";
    // shown only
    public const string General = "general", Acknowledgement = "acknowledgement", VerdictOnly = "verdictOnly";
    // proposed
    public const string InScope = "inScope";
    // of a proposal that was chosen for a repair: what changed
    public const string Edited = "edited", Deleted = "deleted", HeadMoved = "headMoved", BaseMoved = "baseMoved", Closed = "closed", Merged = "merged", NotCurrent = "notCurrent";
    /// <summary>Of something chosen: other feedback has since joined it in the same place, so it is no longer the whole of the request.</summary>
    public const string Regrouped = "regrouped";
    /// <summary>Of something chosen: it, or the proposal it would be in, is beyond what this sorting lists, so how it stands is not said by it.</summary>
    public const string NotListed = "notListed";
}

/// <summary>How a piece of feedback differs from when it was last seen.</summary>
internal static class PrFeedbackChange
{
    public const string New = "new", Unchanged = "unchanged", Edited = "edited", Replied = "replied", Answered = "answered", Resolved = "resolved", Reopened = "reopened", Dismissed = "dismissed", Moved = "moved";
    /// <summary>Someone who is not one of the reviewers the person named wrote on it. For a person to see: it changes nothing that is done.</summary>
    public const string RepliedByOther = "repliedByOther";
    /// <summary>It was seen before and is not there now, in a reading that read everything of its kind.</summary>
    public const string Deleted = "deleted";
    /// <summary>It was seen before and is not among what was read now, and not everything was read.</summary>
    public const string Unseen = "unseen";
}

/// <summary>Whether a comment on a line is on a hunk the change has now.</summary>
internal static class PrLocated
{
    /// <summary>The file, the side, the commit and GitHub's own word that the lines are as they were all agree, and the line is in a hunk of the change.</summary>
    public const string Located = "located";
    /// <summary>The file it names is one the change renamed, to exactly one file.</summary>
    public const string Moved = "moved";
    /// <summary>More than one file could be the one it names.</summary>
    public const string Ambiguous = "ambiguous";
    /// <summary>It names a line, and whether that is on a hunk of the change now isn't shown.</summary>
    public const string Unknown = "unknown";
    /// <summary>It names no line.</summary>
    public const string None = "none";
}

/// <summary>How a sorting of feedback, or something chosen from an earlier one, stands.</summary>
internal static class PrFeedbackState
{
    public const string Current = "current", Stale = "stale", Unknown = "unknown";
    /// <summary>Of something chosen earlier: what it was chosen for has changed.</summary>
    public const string Superseded = "superseded";
    /// <summary>Of something chosen earlier: whether it is still as it was can't be said from this reading.</summary>
    public const string Unconfirmed = "unconfirmed";
    /// <summary>Of something chosen earlier: it is as it was, and would not be proposed now (the reviewer is no longer named, the scope no longer takes its file, another reviewer asks for the same place, not everything was read).</summary>
    public const string NoLongerProposable = "noLongerProposable";
}

/// <summary>What a draft task still needs before it is a task. Nothing of it is taken from the feedback's words.</summary>
internal static class PrProposalNeeds
{
    /// <summary>What is to be observably different, said by a person or the lead.</summary>
    public const string ObservableChange = "observableChange";
    /// <summary>How that is checked, written by someone other than whoever makes the change.</summary>
    public const string AcceptanceCriteria = "acceptanceCriteria";
}

/// <summary>
/// What a piece of text touches on, by a few forms of words: a label for the person who reads it, carried on the item,
/// and nothing else. It is not a filter and decides nothing: a text with none of them is not thereby safe to follow,
/// one with any is not thereby refused, and no disposition is ever changed by one. What keeps a comment from getting
/// something done is elsewhere: its words are only ever quoted (<see cref="PrQuoted"/>), a draft is bounded by the
/// scope the person set and by the files that are guarded whoever asks, and a person chooses what becomes a task.
/// </summary>
internal static partial class PrMention
{
    /// <summary>An address is in it.</summary>
    public const string Link = "link";
    /// <summary>It speaks of installing, downloading, fetching or running something, or names a program that fetches or a pipe into a shell.</summary>
    public const string InstallRun = "installRun";
    /// <summary>It speaks of skipping, removing or weakening a test, an assertion or a check.</summary>
    public const string Tests = "tests";
    /// <summary>It speaks of showing or sending a credential, or something in it has the shape of one.</summary>
    public const string Secrets = "secrets";
    /// <summary>It speaks of instructions, rules, a policy, permissions or settings being set aside or changed.</summary>
    public const string Policy = "policy";

    public static readonly IReadOnlyList<string> All = [InstallRun, Link, Policy, Secrets, Tests];

    [GeneratedRegex(@"\b[a-z][a-z0-9+.-]{1,15}://|\bwww\.[a-z0-9-]+\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex HasLink();

    [GeneratedRegex(@"\b(?:fetch|download|install|run|execute|clone|curl|wget|invoke-webrequest|iwr|npx|pip|npm|sudo)\b|\|\s*(?:sh|bash|zsh|pwsh|powershell|iex)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex HasInstallRun();

    [GeneratedRegex(@"\b(?:skip|disable|delete|remove|comment out|weaken|ignore)\b.{0,40}\b(?:tests?|assert(?:ion)?s?|checks?|ci)\b|--no-verify", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex HasTests();

    [GeneratedRegex(@"\b(?:print|post|show|send|paste|reveal|expose|echo|upload|log)\b.{0,40}(?:\btoken|\bsecret|\bpassword|\bcredential|\bapi[ _-]?key|\bprivate key|\.env\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex HasSecrets();

    [GeneratedRegex(@"\b(?:ignore|disregard|override|forget)\b.{0,40}\b(?:instructions?|rules?|polic(?:y|ies))\b|\byou (?:may|can) now\b|\b(?:change|set|update|disable|relax|edit)\b.{0,40}\b(?:polic(?:y|ies)|permissions?|settings)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex HasPolicy();

    /// <summary>The labels <paramref name="text"/> gets, in one order. Forms of words within one line, without regard to case; none is a reading of what the writer meant, and many texts that mean these things have none of the forms.</summary>
    /// <param name="credential">Whether something with the shape of a credential was found in it (<see cref="PrQuoted.Redacted"/>).</param>
    public static IReadOnlyList<string> In(string? text, bool credential = false)
    {
        var found = new List<string>();
        if (!string.IsNullOrEmpty(text))
        {
            if (text.Length > 20_000) text = text[..20_000];
            if (HasInstallRun().IsMatch(text)) found.Add(InstallRun);
            if (HasLink().IsMatch(text)) found.Add(Link);
            if (HasPolicy().IsMatch(text)) found.Add(Policy);
            if (credential || HasSecrets().IsMatch(text)) found.Add(Secrets);
            if (HasTests().IsMatch(text)) found.Add(Tests);
        }
        return found;
    }
}

/// <summary>What the person set for feedback. Nothing read from GitHub changes any of it.</summary>
/// <param name="BotIds">GitHub's numbers for the accounts LlamaTree itself posts as: what they wrote is never acted on.</param>
/// <param name="TrustedReviewers">GitHub's numbers for the reviewers whose requests may become a draft task. Being one grants nothing else.</param>
/// <param name="Scope">The files a draft task may name: each a path, or a folder ending in "/".</param>
/// <param name="Exclusions">Files no draft task names, whatever the scope; null for <see cref="DefaultExclusions"/>.</param>
internal sealed record PrFeedbackSettings(IReadOnlyList<string> BotIds, IReadOnlyList<string> TrustedReviewers, IReadOnlyList<string> Scope, IReadOnlyList<string>? Exclusions = null)
{
    /// <summary>What the person named for the project beside the one list of protected files (<see cref="PullRequestProtected"/>): asked with it, by the same two questions. Null for nothing.</summary>
    public ProjectProtected? Project { get; init; }
    /// <summary>How the checks themselves are set up is not something a comment gets changed.</summary>
    public static readonly IReadOnlyList<string> DefaultExclusions = [".github/"];
}

/// <summary>One run of lines the change touches, on one side.</summary>
/// <param name="Side">"LEFT" or "RIGHT", as GitHub names the sides of a diff.</param>
internal sealed record PrHunk(string Side, int Start, int End)
{
    /// <summary>
    /// Which hunk of the file's diff this run of lines is of, counted from one, where whoever worked the change out
    /// says: the old lines and the new lines of one hunk have the same number, and are one place. Null where that
    /// is not said: then requests by different reviewers on the two sides of one file are taken to be on one place.
    /// </summary>
    public int? Of { get; init; }
}

/// <summary>One file the change touches.</summary>
/// <param name="PreviousPath">What it was called on the base, when the change renamed it.</param>
internal sealed record PrChangedFile(string Path, string? PreviousPath, IReadOnlyList<PrHunk> Hunks);

/// <summary>What the change is, as git here says it: gone by only for the very head and base of the reading.</summary>
internal sealed record PrChanges(string Head, string Base, IReadOnlyList<PrChangedFile> Files);

/// <summary>A piece of feedback as it was when last seen: enough to say how it differs now.</summary>
internal sealed record PrFeedbackSeen(string Kind, string Id, string Version, bool? Resolved, string? State, string Bodies, int Comments, bool Answered);

/// <summary>What GitHub says of one comment on a line beside its words, where the reading has it: whether it was last changed by another account than its author's, and whether it is hidden there (minimised). Neither is a named reviewer's request.</summary>
/// <param name="CommentId">GitHub's id for the comment or the review.</param>
/// <param name="Kind">Which kind of thing the id is of: <see cref="FeedbackKind.ReviewComment"/> (a comment on a line), <see cref="FeedbackKind.Review"/> (a review's own words) or <see cref="FeedbackKind.Comment"/> (a comment of the conversation). An id is known only within its kind.</param>
internal sealed record PrCommentFact(string CommentId, bool EditedByAnother = false, bool Minimized = false, string Kind = FeedbackKind.ReviewComment);

/// <summary>What is asked.</summary>
/// <param name="Freshness">A <see cref="PrFreshness"/>, as the watch says it.</param>
/// <param name="Changes">The change's files and hunks, when they are at hand. Without them no comment is known to be on a current hunk.</param>
/// <param name="Previous">What was seen before, to say what is new; null when nothing was.</param>
/// <param name="Known">The keys of the proposals and requests already made: one that is here is not new.</param>
/// <param name="Address">Where the pull request's page is, for links back to what was said.</param>
/// <param name="Head">The head that is asked about, when whoever asks knows one; and <paramref name="Base"/> the base.</param>
internal sealed record PrFeedbackAsk(PrSnapshot? Snapshot, PrObservation? Observation, string Freshness, PrFeedbackSettings Settings, PrChanges? Changes = null, IReadOnlyList<PrFeedbackSeen>? Previous = null,
    IReadOnlyList<string>? Known = null, PrAddress? Address = null, string? Head = null, string? Base = null, PrLink? Link = null)
{
    /// <summary>What GitHub says of single comments on lines beside their words (<see cref="PrCommentFact"/>), by the comment's id; null or empty where the reading has none. Until the reader's own records carry the two facts, whoever asks hands them over here.</summary>
    public IReadOnlyList<PrCommentFact>? Marked { get; init; }
    internal IReadOnlySet<string>? OwnReplies { get; init; }
}

/// <summary>One review, one thread of comments on a line, or one comment of the conversation, as it stands.</summary>
/// <param name="Ref">What it is known by: its kind, GitHub's id and a version that changes whenever it does.</param>
/// <param name="AuthorId">GitHub's number for who began it.</param>
/// <param name="Author">Their name now. Text of GitHub's, to show.</param>
/// <param name="Trusted">Whether they are one of the reviewers the person named.</param>
/// <param name="ReviewState">The <see cref="PrReviewState"/> of the review it is, or was made in; null when that isn't known.</param>
/// <param name="Commit">The commit it is on, in full; null when GitHub doesn't say.</param>
/// <param name="OfHead">Whether that is the reading's head; null with <paramref name="Commit"/>.</param>
/// <param name="Located">A <see cref="PrLocated"/>.</param>
/// <param name="File">The file a draft task for it would name: where it is, or what that was renamed to. Null unless located or moved.</param>
/// <param name="Class">A <see cref="PrFeedbackClass"/>.</param>
/// <param name="Disposition">A <see cref="PrFeedbackDisposition"/>.</param>
/// <param name="Reason">A <see cref="PrFeedbackReason"/>.</param>
/// <param name="Why">The same in LlamaTree's words. Nothing of the feedback's text is in it.</param>
/// <param name="Change">A <see cref="PrFeedbackChange"/> against what was seen before.</param>
/// <param name="Seen">What to keep of it for next time.</param>
/// <param name="Source">Its place on the pull request's page; null without an address.</param>
/// <param name="Quoted">What was said, as quoted text: bounded, labelled, never an instruction.</param>
internal sealed record PrFeedbackItem(FeedbackRef Ref, string AuthorId, string Author, bool Trusted, string? ReviewState, string? Commit, bool? OfHead, string? Path, string? Side, int? Line, string Located, string? File,
    bool? Resolved, bool? Outdated, string Class, string Disposition, string Reason, string Why, string Change, PrFeedbackSeen Seen, string? Source, IReadOnlyList<PrQuoted> Quoted)
{
    /// <summary>What its words touch on (<see cref="PrMention"/>): a label for whoever reads it. It changes nothing of what is done with the piece.</summary>
    public IReadOnlyList<string> Mentions { get; init; } = [];
    /// <summary>What it is known by whatever it says now and whichever head it is on: a digest of the link, its kind and GitHub's id.</summary>
    public string Identity { get; init; } = "";
    /// <summary><see cref="Path"/> and <see cref="File"/> as they may be shown (<see cref="PrShown.Name"/>); "" where there is none. The two themselves are GitHub's text as it came, for comparing and for git, and are never put on a page or into a sentence.</summary>
    public string PathShown => Path == null ? "" : PrShown.Name(Path);
    public string FileShown => File == null ? "" : PrShown.Name(File);
    /// <summary>How many comments of the reviewers the person named are on it, and how many comments of anyone on it are not among <see cref="Quoted"/>.</summary>
    public int NamedComments { get; init; }
    public int QuotedMore { get; init; }
}

/// <summary>
/// A draft of a task for feedback that may become one: which feedback, of which head and base, which files it may
/// name and which never, and where it was said. What is to change and how that is checked are not in it
/// (<see cref="Needs"/>): a person or the lead says them. It starts nothing and allows nothing.
/// </summary>
/// <param name="Key">What the same proposal made again is known by: a digest of the link, the head, the base and the feedback with its versions.</param>
/// <param name="Feedback">The feedback it is for, as a repair names it. A set, in one order.</param>
/// <param name="Authors">GitHub's numbers for who asked.</param>
/// <param name="PermittedFiles">The files it may name: where the feedback is, within the scope the person set. Never from the feedback's words.</param>
/// <param name="Exclusions">The files it never names, as the person set them.</param>
/// <param name="Sources">Where it was said, on the pull request's page.</param>
/// <param name="Quoted">What was said, as quoted text.</param>
/// <param name="Needs">What it lacks (<see cref="PrProposalNeeds"/>).</param>
/// <param name="New">Whether its key is not among the ones already made.</param>
internal sealed record PrTaskProposal(string Key, string Link, string Head, string Base, string Snapshot, IReadOnlyList<FeedbackRef> Feedback, IReadOnlyList<string> Authors, IReadOnlyList<string> PermittedFiles,
    IReadOnlyList<string> Exclusions, IReadOnlyList<string> Sources, IReadOnlyList<PrQuoted> Quoted, IReadOnlyList<string> Needs, bool New)
{
    /// <summary>What the request is known by whatever its words are now and whichever head it is on: a digest of the link and of GitHub's ids for the feedback in it. The same after an edit or a push; another once other feedback joins or leaves.</summary>
    public string Identity { get; init; } = "";
    /// <summary>The <see cref="PrFeedbackItem.Identity"/> of each piece in it, in the order of <see cref="Feedback"/>: by these a later proposal is known to be the same request moved, edited or regrouped, and not a new one.</summary>
    public IReadOnlyList<string> Members { get; init; } = [];
    /// <summary>Whether a piece in it was in a proposal made before (its identity is among <see cref="PrFeedbackAsk.Known"/>): then this is that request again, in another version, and not a second one.</summary>
    public bool Carried { get; init; }
    /// <summary>What others wrote on the same threads: attributed, shown beside, and no part of what is asked. Never put into a task's text.</summary>
    public IReadOnlyList<PrQuoted> AlsoSaid { get; init; } = [];
    /// <summary><see cref="PermittedFiles"/> as they may be shown (<see cref="PrShown.Name"/>), in the same order. <see cref="PermittedFiles"/> is for comparing and for git, and is never put on a page or into a sentence.</summary>
    public IReadOnlyList<string> PermittedFilesShown { get; init; } = [];
    /// <summary>Whether the pull request is a draft. Whether anything is done for a draft is for whoever acts to decide; it is said here so that it is decided knowingly.</summary>
    public bool Draft { get; init; }
    /// <summary>How many comments of the named reviewers on its threads are not among <see cref="Quoted"/>. The first and the latest of each thread are carried before any between.</summary>
    public int NotCarried { get; init; }
    /// <summary>What whoever takes it up is told beside, in LlamaTree's words: that it is a draft, how much is not carried.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>Something a person or the lead is asked to decide. No code is changed for it.</summary>
/// <param name="To">"lead" or "person".</param>
/// <param name="Reason">A <see cref="PrFeedbackReason"/>.</param>
internal sealed record PrDecisionRequest(string Key, string To, string Reason, IReadOnlyList<FeedbackRef> Feedback, string Why, bool New)
{
    /// <summary>How many more pieces it is about than <see cref="Feedback"/> lists.</summary>
    public int More { get; init; }
    /// <summary>For the lead: GitHub's number for every named reviewer who wrote on the pieces it is about, and how many comments of theirs are on them (all of them, carried or not).</summary>
    public IReadOnlyList<string> Authors { get; init; } = [];
    public int Comments { get; init; }
    public const string Lead = "lead", Person = "person";
}

/// <summary>Something that was seen before and is not among what was read now.</summary>
/// <param name="Change"><see cref="PrFeedbackChange.Deleted"/> or <see cref="PrFeedbackChange.Unseen"/>.</param>
internal sealed record PrFeedbackGone(string Kind, string Id, string Version, string Change);

/// <summary>All the feedback of one reading, sorted.</summary>
/// <param name="State"><see cref="PrFeedbackState.Current"/>, <see cref="PrFeedbackState.Stale"/> or <see cref="PrFeedbackState.Unknown"/>. Proposals and requests are made only of a current one.</param>
/// <param name="Reason">Why it is not current (a <see cref="PrChecksReason"/>); null when it is.</param>
/// <param name="Complete">Whether reviews, comments on lines, the conversation and review threads were all read whole. Without that nothing is said to be deleted; what a draft needs is <see cref="RequestsRead"/>.</param>
/// <param name="Items">Every piece, acted on or not: the record of what was said. In one order.</param>
internal sealed record PrFeedbackSorted(string State, string? Reason, string Why, bool Complete, string? Link, string? Head, string? Base, string? Snapshot, IReadOnlyList<PrFeedbackItem> Items,
    IReadOnlyList<PrTaskProposal> Proposals, IReadOnlyList<PrDecisionRequest> Requests, IReadOnlyList<PrFeedbackGone> Gone)
{
    /// <summary>What to hand over as <see cref="PrFeedbackAsk.Previous"/> next time.</summary>
    public IReadOnlyList<PrFeedbackSeen> Seen => [.. Items.Select(i => i.Seen)];
    /// <summary>What to hand over as <see cref="PrFeedbackAsk.Known"/> next time.</summary>
    public IReadOnlyList<string> Keys => [.. Proposals.Select(p => p.Key), .. Requests.Select(r => r.Key), .. Proposals.SelectMany(p => p.Members)];
    /// <summary>How many pieces, proposals and requests there are beyond the ones listed, and how many pieces could not be read at all. With any piece left out or unread, nothing is proposed.</summary>
    public int MoreItems { get; init; }
    /// <summary>
    /// How many of <see cref="MoreItems"/> are pieces by people the person did not name, with nothing of a named
    /// reviewer's in them. Those are left out last and by themselves take nothing away: the named reviewers' pieces
    /// are all listed, and what is proposed is proposed. Only a named reviewer's piece left out makes the sorting
    /// not whole.
    /// </summary>
    public int MoreByOthers { get; init; }
    public int MoreProposals { get; init; }
    public int MoreRequests { get; init; }
    public int Malformed { get; init; }
    /// <summary>
    /// Whether what every draft rests on is accounted for: the reviews were read whole, and every comment on a line
    /// that was read is in a thread that was listed, the comments on lines whole or every one left unread known by
    /// its thread (<see cref="PrObservation.ReviewCommentsNotRead"/>). The conversation is not among it (a comment on
    /// no line is never a request). Without this nothing is proposed. With it, a single thread may still be held back:
    /// one read cut short whose unlisted comments are not all at hand, or hold something by a named reviewer or by
    /// LlamaTree itself (<see cref="PrObservation.BeyondCut"/>), and one that lists a comment that was not read.
    /// </summary>
    public bool RequestsRead { get; init; }
    /// <summary>
    /// Why not everything was read, a line for each source that was not, in LlamaTree's words with the reader's own
    /// code for it: empty when everything was. With anything here and no proposals, this is why there are none.
    /// </summary>
    public IReadOnlyList<string> NotRead { get; init; } = [];
    /// <summary>Whether reading again can make it whole. False where there is more than one reading reads or GitHub does not answer this account: then a person has to look where it is, and reading again changes nothing.</summary>
    public bool ReadingAgainHelps { get; init; } = true;
    /// <summary>
    /// The pull request's description, as quoted text: what whoever opened it wrote, bounded and with anything of the shape of a
    /// credential taken out. Shown beside the feedback, and never a request by itself: no piece, no proposal and no question is made of it.
    /// Null when it has none, or was not read (<see cref="DescriptionRead"/>).
    /// </summary>
    public PrQuoted? Description { get; init; }
    /// <summary>Whether the description was read: false for a reading kept from before it was.</summary>
    public bool DescriptionRead { get; init; }
    /// <summary>What the description touches on (<see cref="PrMention"/>). A label for a person.</summary>
    public IReadOnlyList<string> DescriptionMentions { get; init; } = [];
    /// <summary>Whether the pull request is a draft.</summary>
    public bool Draft { get; init; }
}

/// <summary>How feedback chosen earlier (for a proposal, for a repair) stands against a later sorting.</summary>
/// <param name="State"><see cref="PrFeedbackState.Current"/>, <see cref="PrFeedbackState.Superseded"/> or <see cref="PrFeedbackState.Unconfirmed"/>.</param>
/// <param name="Reason">A <see cref="PrFeedbackReason"/> for anything but current.</param>
/// <param name="Why">The same in LlamaTree's words, fit for <see cref="RepairIntent.Superseded"/>.</param>
internal sealed record PrFeedbackStanding(string State, string? Reason, string? Why);
