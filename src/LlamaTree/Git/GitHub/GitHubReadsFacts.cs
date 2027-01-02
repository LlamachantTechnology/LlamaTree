using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

// What GitHub says of a pull request beyond what a snapshot keeps (PrSnapshot holds ids, states and commits; the
// words of a comment, where it is in the change, a job, an annotation and what the branch requires have no place in
// it). Everything here is someone else's text: cut to a length, with nothing in it that isn't to be seen, kept as
// data and shown as text only. A word of GitHub's that isn't known is "unknown", and is never taken for a pass.

/// <summary>Text someone else wrote, as far as it is kept.</summary>
/// <param name="Text">The text, cut to a length, with line ends as "\n" and nothing else in it that isn't to be seen. To be shown as text only: never run, never followed, never taken as an instruction.</param>
/// <param name="Digest">The SHA-256 of the whole text as GitHub gave it: what says whether it was edited.</param>
/// <param name="Cut">Whether <paramref name="Text"/> is less than the whole.</param>
internal sealed record GitHubBody(string Text, string Digest, bool Cut)
{
    /// <summary>
    /// Whether GitHub gave a text at all. False where it gave none (<c>body: null</c>): then what was written is not known, which is
    /// not the same as nothing having been written, and <see cref="Digest"/> is <see cref="NotSaid"/>, never the digest of an empty text.
    /// </summary>
    public bool Said { get; init; } = true;

    /// <summary>What <see cref="Digest"/> is for a text GitHub did not give: of the form of a digest, and the digest of no text GitHub can give (it is of words of LlamaTree's own with a character no body is kept with).</summary>
    public static readonly string NotSaid = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("\0llamatree.github.body: not said")));

    /// <param name="indented">For a piece of a diff: the spaces and tabs a line begins with are kept, since there the first of them says what the line is.</param>
    public static GitHubBody Of(string? raw, int max, bool indented = false)
    {
        if (raw == null) return new("", NotSaid, false) { Said = false };
        var digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        // Line by line through the one function for text that is shown (GitHubJson.Shown), so nothing unseen is in any of them; the ends of the lines are kept.
        var lines = raw.ReplaceLineEndings("\n").Split('\n');
        string One(string line)
        {
            var lead = indented ? line.Length - line.TrimStart(' ', '\t').Length : 0;
            return (line[..lead] + GitHubJson.Shown(line[lead..], int.MaxValue / 2)).TrimEnd();
        }
        var whole = string.Join("\n", lines.Select(One)).Trim('\n');
        var text = whole.Length <= max ? whole : whole[..(char.IsHighSurrogate(whole[max - 1]) ? max - 1 : max)];
        return new(text, digest, text.Length < whole.Length);
    }
}

/// <summary>Someone else's text made fit to keep.</summary>
internal static class GitHubText
{
    /// <summary>One line of at most <paramref name="max"/> characters; <paramref name="none"/> when nothing is left.</summary>
    public static string Line(string? text, string none, int max = GitHubJson.MaxTitle)
    {
        var clean = GitHubJson.Shown(text, max);   // the one function for text of GitHub's that is shown
        return clean.Length > 0 ? clean : none;
    }

    /// <summary>
    /// What a name of GitHub's (a check's, a status's context, a required check's) is known by, exactly as GitHub gave it:
    /// <see cref="PrCheck.DigestOfName"/>. <see cref="Line"/> takes out what doesn't show, so "test" and "test" with a letter of no
    /// width in it show the same; their digests differ. Null for a name GitHub did not give: that is not known, and is never the
    /// digest of an empty name (which is a name, and has one).
    /// </summary>
    public static string? NameDigest(string? raw) => raw == null ? null : PrCheck.DigestOfName(raw);

    /// <summary>A word of GitHub's that is kept as it is when it is a plain one (a path, an event, a slug), else null.</summary>
    public static string? Plain(string? text, int max = 400) => text is { Length: > 0 } && text.Length <= max && text.All(c => c > ' ' && c != 0x7f) && GitHubJson.Shown(text, max) == text ? text : null;
}

/// <summary>GitHub's words for how far something has got and how it ended, as the words a snapshot has. One that isn't known is unknown.</summary>
internal static class GitHubWords
{
    public static string Status(string? raw) => raw switch
    {
        "queued" => PrCheckStatus.Queued,
        "in_progress" => PrCheckStatus.InProgress,
        "completed" => PrCheckStatus.Completed,
        "waiting" or "requested" or "pending" => PrCheckStatus.Waiting,
        _ => PrCheckStatus.Unknown,
    };

    public static string Conclusion(string? raw) => raw switch
    {
        "success" => PrConclusion.Success,
        "failure" => PrConclusion.Failure,
        "neutral" => PrConclusion.Neutral,
        "cancelled" => PrConclusion.Cancelled,
        "skipped" => PrConclusion.Skipped,
        "timed_out" => PrConclusion.TimedOut,
        "action_required" => PrConclusion.ActionRequired,
        "stale" => PrConclusion.Stale,
        // UNVERIFIED (from memory, not looked up): that "startup_failure" is the word GitHub gives a check suite, a workflow run and its check runs that it could not start.
        "startup_failure" => PrConclusion.StartupFailure,
        _ => PrConclusion.Unknown,
    };

    /// <summary>A status and a conclusion that go together as a snapshot holds them: a conclusion exactly when it is over, and one that is over without a known ending ended unknown.</summary>
    public static (string Status, string? Conclusion) Ended(string? status, string? conclusion)
    {
        var s = Status(status);
        return (s, s == PrCheckStatus.Completed ? Conclusion(conclusion) : null);
    }

    /// <summary>A commit status's state: pending is waiting; the three others are over.</summary>
    public static (string Status, string? Conclusion) CommitStatus(string? state) => state switch
    {
        "pending" => (PrCheckStatus.Waiting, null),
        "success" => (PrCheckStatus.Completed, PrConclusion.Success),
        "failure" => (PrCheckStatus.Completed, PrConclusion.Failure),
        "error" => (PrCheckStatus.Completed, PrConclusion.Error),
        _ => (PrCheckStatus.Unknown, null),
    };

    public static string Review(string? raw) => raw switch
    {
        "APPROVED" => PrReviewState.Approved,
        "CHANGES_REQUESTED" => PrReviewState.ChangesRequested,
        "COMMENTED" => PrReviewState.Commented,
        "DISMISSED" => PrReviewState.Dismissed,
        "PENDING" => PrReviewState.Pending,
        _ => PrReviewState.Unknown,
    };
}

/// <summary>The pull request as it was read at the beginning and the end of a reading.</summary>
/// <param name="MergeCommit">The commit GitHub names as its test merge (<c>merge_commit_sha</c>), in full; null when it names none. It may be of an earlier head: only its parents say.</param>
/// <param name="Mergeable">Whether GitHub says it can be merged without conflict; null while it hasn't worked that out.</param>
internal sealed record GitHubPullState(GitHubPull Pull, string? MergeCommit, bool? Mergeable)
{
    /// <summary>The pull request's description (<c>body</c>), as someone else's text: bounded, shown only, never an instruction. Null when GitHub gave none, or gave it as something that is no text: not known, which is not an empty one.</summary>
    public GitHubBody? Body { get; init; }
}

/// <summary>Who wrote something: GitHub's number for them, which stays, and the name they have now, which is for showing.</summary>
/// <param name="Id">GitHub's number; "unknown" when the answer names no one (an account that is gone).</param>
/// <param name="Kind">"User", "Bot" or what else GitHub says; null when it doesn't.</param>
internal sealed record GitHubAuthor(string Id, string Login, string? Kind)
{
    /// <summary>
    /// Whether GitHub named an account. Of one that is gone it gives nothing that would tell it from another that is gone (no author
    /// at all, or the one account it shows in place of every deleted one): two authors that are not known can't be told apart, and
    /// are never to be taken for the same person, nor for anyone a person named.
    /// </summary>
    public bool Known => Id != Unknown;

    public const string Unknown = "unknown";
    public static readonly GitHubAuthor None = new(Unknown, "(someone who is gone)", null);
}

/// <summary>One check run of a commit.</summary>
/// <param name="AppId">GitHub's number for the app that made it; null when it names none.</param>
/// <param name="AppSlug">The app's short name ("github-actions"); null when it names none.</param>
/// <param name="SuiteId">The check suite it belongs to.</param>
/// <param name="Annotations">How many annotations it says it has.</param>
internal sealed record GitHubCheckRun(string Id, string Name, string Commit, string Status, string? Conclusion, string? AppId, string? AppSlug, string? SuiteId, int Annotations)
{
    /// <summary>Who made it, as a snapshot names a producer: the app's short name, else its number, else unknown.</summary>
    public string Producer => AppSlug ?? (AppId != null ? "app:" + AppId : GitHubAuthor.Unknown);

    /// <summary>The digest of <c>name</c> as GitHub gave it (<see cref="GitHubText.NameDigest"/>); null when not known. <see cref="Name"/> is the name made fit to show.</summary>
    public string? NameDigest { get; init; }
    /// <summary>When it began (<c>started_at</c>), in UTC; null when GitHub doesn't say.</summary>
    public DateTime? StartedAt { get; init; }
    /// <summary>When it ended (<c>completed_at</c>), in UTC; null until it has, or when GitHub doesn't say.</summary>
    public DateTime? CompletedAt { get; init; }
}

/// <summary>One check suite of a commit: one that is queued with no runs yet is work that hasn't shown as a check.</summary>
internal sealed record GitHubCheckSuite(string Id, string Commit, string Status, string? Conclusion, string? AppSlug, int? LatestRuns)
{
    /// <summary>GitHub's number for the app the suite is of (<c>app.id</c>); null when it names none, or it is not known.</summary>
    public string? AppId { get; init; }
}

/// <summary>One annotation of a check run: where in the change, how bad, and what it says.</summary>
internal sealed record GitHubAnnotation(string CheckRunId, string? Path, int? StartLine, int? EndLine, string Level, string Title, GitHubBody Message);

/// <summary>One commit status. Older ones of the same context are kept beside the latest.</summary>
/// <param name="Context">What it is called.</param>
/// <param name="Effective">Whether it is the latest of its context, as GitHub's combined status says; null when that wasn't read.</param>
internal sealed record GitHubCommitStatus(string Id, string Context, string Status, string? Conclusion, GitHubAuthor Creator, DateTime? CreatedAt, bool? Effective)
{
    public string Producer => Creator.Id == GitHubAuthor.Unknown ? GitHubAuthor.Unknown : "user:" + Creator.Id;

    /// <summary>The digest of <c>context</c> as GitHub gave it (<see cref="GitHubText.NameDigest"/>); null when not known. <see cref="Context"/> is the name made fit to show.</summary>
    public string? NameDigest { get; init; }
}

/// <summary>One go at a workflow run.</summary>
/// <param name="WorkflowId">GitHub's number for the workflow; null when it names none.</param>
internal sealed record GitHubWorkflowRun(string RunId, int Attempt, string? WorkflowId, string Workflow, string Event, string Commit, string Status, string? Conclusion)
{
    /// <summary>The run's number among the runs of its workflow (<c>run_number</c>); null when GitHub doesn't say.</summary>
    public int? RunNumber { get; init; }
    /// <summary>When the run was made (<c>created_at</c>), in UTC; null when GitHub doesn't say.</summary>
    public DateTime? CreatedAt { get; init; }
    /// <summary>
    /// When this go at the run began (<c>run_started_at</c>), in UTC; null when GitHub doesn't say. It is the go's own: a run gone at
    /// again has a later one, while <see cref="CreatedAt"/> stays the run's. UNVERIFIED (from memory): that an earlier go, asked for by
    /// its number, answers with its own time here and not the latest go's.
    /// </summary>
    public DateTime? StartedAt { get; init; }
    /// <summary>When GitHub last changed what it says of this go (<c>updated_at</c>), in UTC; null when it doesn't say.</summary>
    public DateTime? UpdatedAt { get; init; }
    /// <summary>
    /// The workflow's file in the repository (<c>path</c>, ".github/workflows/ci.yml"), when it is a plain path; null otherwise.
    /// UNVERIFIED (from memory, not looked up): that a workflow run's answer has <c>path</c>, and that it can carry "@" and a ref after the
    /// file's name. What follows an "@" is left off here.
    /// </summary>
    public string? Path { get; init; }
}

/// <summary>One job of one go at a workflow run. Its id is the id of its check run.</summary>
internal sealed record GitHubJob(string Id, string RunId, int Attempt, string Name, string Commit, string Status, string? Conclusion)
{
    /// <summary>
    /// When the job began (<c>started_at</c>), in UTC; null when GitHub doesn't say. UNVERIFIED: which jobs the listing of a go that
    /// went at the failed jobs only shows (every job of the run, or only those gone at again), and whether a job that was not gone at
    /// again is shown there with the time it first began. Nothing here decides which: both are kept as given.
    /// </summary>
    public DateTime? StartedAt { get; init; }
    /// <summary>When the job ended (<c>completed_at</c>), in UTC; null until it has, or when GitHub doesn't say.</summary>
    public DateTime? CompletedAt { get; init; }
}

/// <summary>One review.</summary>
/// <param name="Commit">The commit it was of, in full; null when GitHub doesn't say.</param>
internal sealed record GitHubReview(string Id, GitHubAuthor Author, string State, string? Commit, DateTime? SubmittedAt, GitHubBody Body)
{
    /// <summary>Whether the review's own words were last edited by another account than its author: a <see cref="GitHubMark"/>, from the GraphQL question about the reviews.</summary>
    public string EditedByAnother { get; init; } = GitHubMark.NotGiven;
    /// <summary>Whether the review is minimised (hidden) on GitHub: a <see cref="GitHubMark"/>, from the same.</summary>
    public string Minimized { get; init; } = GitHubMark.NotGiven;
    /// <summary>GitHub's word for why it is minimised, a plain word of at most 40 characters; null when it is not, or no reason is given.</summary>
    public string? MinimizedReason { get; init; }
}

/// <summary>
/// What GitHub says of a comment in answer to a yes-or-no question (<c>EditedByAnother</c>, <c>Minimized</c> on
/// <see cref="GitHubReviewComment"/>, <see cref="GitHubComment"/> and <see cref="GitHubReview"/>).
/// <para>
/// Which interface gives what. The REST API, from which reviews, comments on lines and comments of the conversation are read, says
/// neither who last edited a comment nor whether it is minimised: of what is read from it alone the answer is <see cref="NotGiven"/>.
/// GitHub's GraphQL API says both (<c>editor</c>, <c>lastEditedAt</c>, <c>isMinimized</c>, <c>minimizedReason</c>): of the comments
/// of a review thread with the thread, and of the comments of the conversation and of the reviews in a question each
/// (<see cref="GitHubClient.ConversationFactsQuery"/>, <see cref="GitHubClient.ReviewFactsQuery"/>), asked after the REST API has
/// been read for them, out of that source's own bytes, as many pages as of any list, and costing that reading nothing when it
/// fails. So each of the three has <see cref="Yes"/> or <see cref="No"/> when the question was answered for it, and
/// <see cref="Unknown"/> when the question was asked, or could have been, and this one was not among what came (cut short,
/// refused, answered with errors, a limit of the reading), or the answer left the thing out, or the editor is of a kind with no
/// number (neither a user nor a bot), or the author is not known. Where GraphQL is not asked at all (turned off, or no
/// credential: it answers only to someone signed in) it is <see cref="NotGiven"/>.
/// </para>
/// <para>
/// For whoever goes by it: a comment that is <see cref="Yes"/> on either is not its author's request as it stands; <see cref="Unknown"/>
/// is to be taken as <see cref="Yes"/> (the interface could have said and did not); <see cref="NotGiven"/> says nothing, and is
/// not held against the comment. <c>author_association</c> and <c>performed_via_github_app</c> are not read: whom to trust is told
/// by an account's number alone (<see cref="GitHubAuthor.Id"/>), which neither of them is.
/// </para>
/// UNVERIFIED: the GraphQL fields named above on a comment of a thread, a comment of the conversation and a review; that
/// <c>editor</c> is null with <c>lastEditedAt</c> null for a comment never edited; and that a user and a bot give
/// <c>databaseId</c> there, the same number the REST API gives as the account's <c>id</c>. A wrong name makes the whole question
/// fail. So when GitHub answers that it knows no such field, naming one of these, the threads are asked for once more without
/// them (<see cref="GitHubClient.ReviewThreadsPlainQuery"/>) and are read all the same, the facts then <see cref="Unknown"/>.
/// UNVERIFIED too: how GitHub says that (an error whose <c>extensions.code</c> is "undefinedField" with <c>fieldName</c>, or
/// whose message says the field "doesn't exist on type").
/// </summary>
internal static class GitHubMark
{
    public const string Yes = "yes";
    public const string No = "no";
    /// <summary>The interface that was asked could have said, and what it said does not tell.</summary>
    public const string Unknown = "unknown";
    /// <summary>The interface this was read from does not say it at all.</summary>
    public const string NotGiven = "notGiven";

    /// <summary>
    /// Whether a mark is held against the comment, for whoever takes it as a yes or a no: <see cref="Yes"/>, and <see cref="Unknown"/>
    /// (the interface could have said). <see cref="NotGiven"/> is not: the interface could not have said, and nothing is known.
    /// </summary>
    public static bool Holds(string? mark) => mark is Yes or Unknown;
}

/// <summary>One comment on a line of the change.</summary>
/// <param name="ReviewId">The review it was made in.</param>
/// <param name="InReplyTo">The comment it answers; null for the first of a thread.</param>
/// <param name="Side">"LEFT" or "RIGHT" as GitHub says; null when it doesn't.</param>
/// <param name="Commit">The commit it is on now, in full; null when GitHub doesn't say.</param>
/// <param name="OriginalCommit">The commit it was made on.</param>
/// <param name="Position">Where in the diff it is now; null once the lines it was on are gone.</param>
internal sealed record GitHubReviewComment(string Id, string? ReviewId, string? InReplyTo, GitHubAuthor Author, string? Path, string? Side, int? Line, int? OriginalLine, string? Commit, string? OriginalCommit,
    int? Position, int? OriginalPosition, DateTime? UpdatedAt, GitHubBody Body)
{
    /// <summary>Whether the comment was last edited by another account than its author: a <see cref="GitHubMark"/>, from the thread it is in.</summary>
    public string EditedByAnother { get; init; } = GitHubMark.NotGiven;
    /// <summary>Whether the comment is minimised (hidden) on GitHub: a <see cref="GitHubMark"/>, from the thread it is in.</summary>
    public string Minimized { get; init; } = GitHubMark.NotGiven;
    /// <summary>GitHub's word for why it is minimised ("spam", "outdated", "resolved", …), a plain word of at most 40 characters; null when it is not, or no reason is given.</summary>
    public string? MinimizedReason { get; init; }

    /// <summary>The first line of a comment on several lines (<c>start_line</c>); null for a comment on one line, or when GitHub doesn't say.</summary>
    public int? StartLine { get; init; }
    /// <summary>The side that first line is on (<c>start_side</c>): "LEFT" or "RIGHT"; null when GitHub says neither.</summary>
    public string? StartSide { get; init; }
    /// <summary>The piece of the diff the comment was made on (<c>diff_hunk</c>), as someone else's text: bounded like a body, shown only. Null when GitHub gave none, or gave it as something that is no text.</summary>
    public GitHubBody? DiffHunk { get; init; }
    /// <summary>When it was written (<c>created_at</c>), in UTC; null when GitHub doesn't say.</summary>
    public DateTime? CreatedAt { get; init; }
}

/// <summary>One comment of the conversation: on no line, and by default no request to change anything.</summary>
internal sealed record GitHubComment(string Id, GitHubAuthor Author, DateTime? UpdatedAt, GitHubBody Body)
{
    /// <summary>Whether the comment was last edited by another account than its author: a <see cref="GitHubMark"/>, from the GraphQL question about the conversation.</summary>
    public string EditedByAnother { get; init; } = GitHubMark.NotGiven;
    /// <summary>Whether the comment is minimised (hidden) on GitHub: a <see cref="GitHubMark"/>, from the same.</summary>
    public string Minimized { get; init; } = GitHubMark.NotGiven;
    /// <summary>GitHub's word for why it is minimised, a plain word of at most 40 characters; null when it is not, or no reason is given.</summary>
    public string? MinimizedReason { get; init; }
}

/// <summary>One review thread, with the comments in it.</summary>
/// <param name="RootCommentId">The first comment's id, as <see cref="GitHubReviewComment.Id"/> has it; null when GitHub named none.</param>
/// <param name="Resolved">Null when GitHub didn't say (its GraphQL API wasn't answered): neither resolved nor not.</param>
internal sealed record GitHubThread(string Id, string? RootCommentId, IReadOnlyList<string> CommentIds, bool? Resolved, bool? Outdated, string Version)
{
    /// <summary>
    /// True when the thread has comments <see cref="CommentIds"/> doesn't list: more than are read of one thread
    /// (<see cref="GitHubReadOptions.MaxThreadComments"/>), more than GitHub gave with nowhere to go on from, or the reading had to stop
    /// in it. The threads are then not a whole source either. Who wrote the rest: <see cref="PrObservation.BeyondCut"/>.
    /// </summary>
    public bool Cut { get; init; }

    /// <summary>How many comments GitHub counts in the thread (<c>totalCount</c>); null when it didn't say.</summary>
    public int? Total { get; init; }
}

/// <summary>A review comment a thread lists that the list of review comments, cut short, did not give: known by its id and its thread alone.</summary>
internal sealed record GitHubUnreadComment(string Id, string ThreadId);

/// <summary>One check GitHub itself requires before a merge.</summary>
/// <param name="AppId">The app it has to come from; null when any will do.</param>
/// <param name="From">"rules" or "protection".</param>
internal sealed record GitHubRequiredCheck(string Context, string? AppId, string From)
{
    /// <summary>
    /// The digest of the required name as GitHub gave it (<see cref="GitHubText.NameDigest"/>); null when not known. A check meets
    /// this requirement when its own <see cref="PrCheck.NameDigest"/> is the same, never because the two show the same.
    /// </summary>
    public string? NameDigest { get; init; }
}

/// <summary>
/// The kinds of rule a ruleset can hold for a branch, by what each asks of a pull request's checks. The one place they are listed.
/// UNVERIFIED: every name below is from memory of GitHub's documentation, not looked up, and none was seen in a real answer.
/// A kind that is not listed is not understood, and then what GitHub requires is not known (<see cref="PrSource.Policy"/> is not complete).
/// <para>
/// So what GitHub requires of a branch is said to be read whole (<see cref="PrSource.Policy"/> complete) only when every kind of
/// rule that applies to it is one of <see cref="Read"/> or <see cref="NoCheck"/>, and every setting that is on, of those rules and
/// of the branch's protection, has a place here. One kind that is not, or one such setting, and the source is "unsupported" with
/// the reason "unknownRule" and the kind's name in its words: never complete.
/// </para>
/// </summary>
internal static class GitHubRules
{
    /// <summary>Read: what each requires is taken from its parameters (<c>required_status_checks</c>: the checks and whether the branch has to be up to date; <c>pull_request</c>: how many approvals).</summary>
    public static readonly IReadOnlyList<string> Read = ["required_status_checks", "pull_request"];

    /// <summary>Understood as requiring no check and no review of a pull request: they are about which pushes, names, files and histories a branch takes.</summary>
    public static readonly IReadOnlyList<string> NoCheck =
    [
        "creation", "update", "deletion", "required_linear_history", "required_signatures", "non_fast_forward", "commit_message_pattern", "commit_author_email_pattern",
        "committer_email_pattern", "branch_name_pattern", "tag_name_pattern", "file_path_restriction", "max_file_path_length", "file_extension_restriction", "max_file_size",
    ];

    /// <summary>
    /// The kinds among <see cref="NoCheck"/> that ask no check and no review and can still keep a pull request from being merged (who may
    /// update the branch, what its history and its commits have to be like, which files a push may bring). With one of these on the
    /// branch, "every required check passed" can be said and "it would merge" can not (<see cref="GitHubHostPolicy.MayBlockMerge"/>).
    /// UNVERIFIED like every name here; which of them GitHub applies to a merge, and not only to a push, was not tried.
    /// </summary>
    public static readonly IReadOnlyList<string> MayBlockMerge =
    [
        "update", "required_linear_history", "required_signatures", "commit_message_pattern", "commit_author_email_pattern", "committer_email_pattern",
        "file_path_restriction", "max_file_path_length", "file_extension_restriction", "max_file_size",
    ];

    /// <summary>Known by name and deliberately not understood: each can require something that is not read here (a workflow, a scan, a queue, a deployment).</summary>
    public static readonly IReadOnlyList<string> NotUnderstood = ["workflows", "code_scanning", "merge_queue", "required_deployments", "code_quality"];

    /// <summary>Whether a rule of this kind leaves what GitHub requires known: it is read, or known to require no check. Anything else, listed or not, does not.</summary>
    public static bool Understood(string? type) => type != null && (Read.Contains(type) || NoCheck.Contains(type));
}

/// <summary>
/// What GitHub requires of the branch a pull request is into, as far as it was read: the branch's protection and
/// the rulesets that apply to it. Not what the project expects (<see cref="PrProjectList"/>), which is kept here and
/// is another thing.
/// </summary>
/// <param name="Protected">Whether the branch has protection; null when that wasn't read.</param>
/// <param name="Strict">Whether the branch has to be up to date before a merge; null when not said.</param>
/// <param name="RuleTypes">The kinds of rule that apply, in GitHub's words: one that isn't known here is still a rule.</param>
internal sealed record GitHubHostPolicy(bool? Protected, IReadOnlyList<GitHubRequiredCheck> RequiredChecks, bool? Strict, int? RequiredApprovals, IReadOnlyList<string> RuleTypes)
{
    /// <summary>Whether a review by an owner of the code is required (rules: <c>require_code_owner_review</c>; protection: <c>require_code_owner_reviews</c>). True when either says so; null when neither says.</summary>
    public bool? CodeOwnerReview { get; init; }
    /// <summary>Whether the last push has to be approved by someone other than who pushed it (<c>require_last_push_approval</c>). True when either says so; null when neither says.</summary>
    public bool? LastPushApproval { get; init; }
    /// <summary>Whether every review thread has to be resolved (rules: <c>required_review_thread_resolution</c>; protection: <c>required_conversation_resolution</c>). True when either says so; null when neither says.</summary>
    public bool? ThreadResolution { get; init; }
    /// <summary>Whether a push takes back the approvals given before it (rules: <c>dismiss_stale_reviews_on_push</c>; protection: <c>dismiss_stale_reviews</c>). True when either says so; null when neither says.</summary>
    public bool? DismissStaleReviews { get; init; }
    /// <summary>
    /// What is on the branch that asks no check and no review and can still keep the pull request from being merged: kinds of rule
    /// (<see cref="GitHubRules.MayBlockMerge"/>, by their names), a rule's parameter ("pull_request:allowed_merge_methods") and settings of
    /// the branch's protection ("protection:required_signatures", "protection:required_linear_history", "protection:lock_branch",
    /// "protection:restrictions"). While it is empty and <see cref="PrSource.Policy"/> is complete, nothing read stands in the way of a merge
    /// but the checks and reviews said here; while it is not, whether the pull request would merge is not known from the checks.
    /// </summary>
    public IReadOnlyList<string> MayBlockMerge { get; init; } = [];
    /// <summary>Whether something other than a check or a review may keep the pull request from being merged (<see cref="MayBlockMerge"/> names it).</summary>
    public bool BlocksMergeOtherwise => MayBlockMerge.Count > 0;
}

/// <summary>
/// The checks a project itself expects to see pass on a pull request: a list kept in the project's settings here,
/// by the person, and read from no host. It says what the project holds a pull request to, never what GitHub
/// requires for a merge.
/// </summary>
internal sealed record PrProjectList(IReadOnlyList<string> Checks)
{
    public const string Record = "prProjectList";

    /// <summary>Made by a workflow of the repository's (GitHub Actions).</summary>
    public const string Workflows = "workflows";

    /// <summary>
    /// Who each expected check has to come from, where the person said: <see cref="Workflows"/>, "app:" and GitHub's number for an app, or
    /// "user:" and GitHub's number for an account (a commit status's creator). A check with no entry here has no producer said: that is
    /// not known, and is for whoever decides to treat as such, never as "anyone".
    /// </summary>
    public IReadOnlyList<PrExpectedProducer> Producers { get; init; } = [];

    /// <summary>Who <paramref name="check"/> has to come from; null when the list doesn't say.</summary>
    public string? ProducerOf(string check) => Producers.FirstOrDefault(p => p.Check == check)?.Producer;

    /// <summary>Whether <paramref name="producer"/> is of a form a producer is said in.</summary>
    public static bool IsProducer(string? producer) => producer == Workflows
        || producer is { Length: > 4 and <= 24 } && (producer.StartsWith("app:", StringComparison.Ordinal) || producer.StartsWith("user:", StringComparison.Ordinal))
            && producer[(producer.IndexOf(':') + 1)..] is { Length: > 0 } id && id[0] != '0' && id.All(char.IsAsciiDigit);

    /// <summary>
    /// What keeps the list from being gone by, in words of LlamaTree's own (never a name from the list); null when nothing does. A list
    /// that expects nothing, a check with no name or with one no check is shown under, and a producer said for a check that is not
    /// expected, said twice or of no known form are each one: such a list is never a complete source.
    /// </summary>
    public string? Problem =>
        Checks == null || Checks.Count == 0 ? "It expects no check at all, which says nothing of a pull request."
        : Checks.Any(string.IsNullOrWhiteSpace) ? "A check it expects has no name."
        : Checks.Any(c => GitHubJson.Shown(c) != c) ? $"A check it expects has a name no check is shown under: one with something in it that doesn't show, a space at an end, or more than {GitHubJson.MaxTitle.ToString(CultureInfo.InvariantCulture)} characters."
        : Producers.Any(p => !Checks.Contains(p.Check)) ? "A producer is said for a check the list doesn't expect."
        : FactRules.Twice(Producers, p => p.Check) != null ? "Two producers are said for one check."
        : Producers.Any(p => !IsProducer(p.Producer)) ? "A producer is not \"workflows\", \"app:\" with an app's number or \"user:\" with an account's number."
        : null;

    /// <summary>What a snapshot names the list by (<see cref="PrSnapshot.ProjectList"/>). A list with no producers said has the digest it had before producers could be.</summary>
    public string Digest
    {
        get
        {
            var o = new JsonObject { ["checks"] = FactRules.Set(Checks.Distinct(StringComparer.Ordinal)) };
            if (Producers.Count > 0)
                o["producers"] = new JsonArray([.. Producers.OrderBy(p => p.Check, StringComparer.Ordinal).ThenBy(p => p.Producer, StringComparer.Ordinal).Select(p => (JsonNode)new JsonObject { ["check"] = p.Check, ["producer"] = p.Producer })]);
            return Canonical.Digest(Record, o);
        }
    }
}

/// <summary>Who one check the project expects has to come from (<see cref="PrProjectList.Producers"/>).</summary>
internal sealed record PrExpectedProducer(string Check, string Producer);

/// <summary>Whether reading again can clear what kept a source from being read whole (<see cref="GitHubCut.Clears"/>).</summary>
internal static class GitHubClears
{
    /// <summary>
    /// Not by reading again: read as it is read now, it comes to the same. Only a change clears it: of the pull request (fewer
    /// comments, runs, rules), of what the credential may read, of GitHub's own answer, or of the caps a reading has.
    /// </summary>
    public const string Never = "never";
    /// <summary>A later reading may read it whole with nothing changed: GitHub said to wait, did not answer, or the reading ran out of time or of bytes that pages read before no longer cost.</summary>
    public const string Later = "later";

    private static readonly string[] Passing = ["rateLimit", "noAnswer", "timedOut", "http5xx", "timeLimit", "byteLimit", "moved", "refusedTwice", "staleMerge", "graphqlErrors"];

    /// <summary>
    /// For a source not read because GitHub had twice answered with no answer ("refusedTwice"): as the refusal that came twice clears
    /// (<paramref name="status"/>, a <see cref="GitHubStatus"/>). Refused with no reason given (403), or somewhere else, reads the
    /// same again: <see cref="Never"/>. GitHub having failed, or not answered, may pass: <see cref="Later"/>.
    /// </summary>
    public static string OfRefusals(string? status) => status is GitHubStatus.Forbidden or GitHubStatus.Redirected ? Never : Later;

    /// <summary>
    /// As <see cref="OfRefusals(string?)"/>, with what the refusals themselves said: a 403 that names a rate limit or abuse detection
    /// in its message (<see cref="GitHubPage.SaysLimit"/>; one that names it in its headers is no 403 here but "rateLimit") passes,
    /// any other does not. Of several, the one that clears soonest decides: <see cref="Never"/> only when none of them passes.
    /// </summary>
    public static string OfRefusals(string? status, bool saidLimit) => status == GitHubStatus.Forbidden && saidLimit ? Later : OfRefusals(status);

    /// <summary>The fields asked of a comment beside its number: a question refused for one of them is asked again without them.</summary>
    public static readonly IReadOnlyList<string> OptionalFields = ["isMinimized", "minimizedReason", "lastEditedAt", "editor"];

    /// <summary>The kinds of error of GitHub's GraphQL API that asking again does not clear. UNVERIFIED: the words.</summary>
    public static readonly IReadOnlyList<string> GraphForGood = ["FORBIDDEN", "INSUFFICIENT_SCOPES", "NOT_FOUND"];

    /// <summary>Which of the two a source's reason (<see cref="PrSourceStatus.Reason"/>, as the reader gives them) is. One that is not known here is <see cref="Never"/>: nothing is promised of it.</summary>
    public static string Of(string? reason) => reason != null && Passing.Contains(reason) ? Later : Never;
}

/// <summary>How many of the things read of a source one author wrote.</summary>
internal sealed record GitHubAuthorCount(string AuthorId, int Count);

/// <summary>
/// One source of a reading that was not read whole, with what a consumer needs to tell how much that matters: which source (so
/// "the checks, the statuses, the runs and the policy are whole" is told from "the conversation was cut"), why, whether reading
/// again can clear it, the cap that cut it, and how much of it was read.
/// </summary>
/// <param name="Source">A <see cref="PrSource"/> or a <see cref="PrDetail"/>.</param>
/// <param name="State">The source's <see cref="PrSourceState"/>.</param>
/// <param name="Reason">The source's reason, as in <see cref="PrSourceStatus.Reason"/>.</param>
/// <param name="Clears">A <see cref="GitHubClears"/>.</param>
internal sealed record GitHubCut(string Source, string State, string Reason, string Clears)
{
    /// <summary>The cap that cut it, where it was one of a reading's own; null otherwise.</summary>
    public long? Cap { get; init; }
    /// <summary>What <see cref="Cap"/> counts: "pages", "comments", "runs", "goes", "checks", "requests", "bytes" or "seconds".</summary>
    public string? Unit { get; init; }
    /// <summary>How many things of the source were read; null where that is no count of things.</summary>
    public int? Read { get; init; }
    /// <summary>How many GitHub itself says there are (the pull request's own count of its conversation and of its comments on lines); null where it doesn't say.</summary>
    public int? Total { get; init; }
    /// <summary>
    /// Who wrote what was read, by GitHub's number for each author, the most first (at most <see cref="MaxAuthors"/>). Of what was NOT
    /// read nothing is known, its authors neither: GitHub gives a list in its own order and no way to ask for one author's part. So
    /// from a cut conversation, comments on lines or reviews nobody can tell that nothing of a named reviewer's was cut, unless
    /// <see cref="Total"/> is said and equals <see cref="Read"/>.
    /// </summary>
    public IReadOnlyList<GitHubAuthorCount> ReadByAuthor { get; init; } = [];
    /// <summary>The most authors that are counted.</summary>
    public const int MaxAuthors = 100;
}

/// <summary>
/// The ids of what one reading read of a pull request that someone may later answer or go at again: its review threads, its
/// comments and reviews, its workflow runs. Ids only, as GitHub gave them, for whoever binds a reply or a re-run to the watch;
/// nothing is called with them here. At most <see cref="Max"/> of each kind, the first as read.
/// </summary>
/// <param name="Threads">Review threads, by GitHub's own id for each (never the stand-in a thread has whose id GitHub did not give).</param>
/// <param name="ReviewComments">Comments on lines, by GitHub's number.</param>
/// <param name="Conversation">Comments of the conversation, by GitHub's number.</param>
/// <param name="Reviews">Reviews, by GitHub's number.</param>
/// <param name="Runs">Workflow runs, by GitHub's number (a run, not one go at it).</param>
/// <param name="NotWhole">The sources among these that were not read whole (a <see cref="PrSource"/> each): then the ids are not all there are.</param>
/// <param name="Capped">The kinds of which there were more than <see cref="Max"/> ("threads", "reviewComments", "conversation", "reviews", "runs").</param>
internal sealed record GitHubSubjects(IReadOnlyList<string> Threads, IReadOnlyList<string> ReviewComments, IReadOnlyList<string> Conversation, IReadOnlyList<string> Reviews, IReadOnlyList<string> Runs,
    IReadOnlyList<string> NotWhole, IReadOnlyList<string> Capped)
{
    /// <summary>The most ids of one kind.</summary>
    public const int Max = 2000;

    /// <summary>The pull request's own node id, as the reading found it and held it to the link's; null when the pull request was not read whole.</summary>
    public string? PullRequest { get; init; }

    /// <summary>Whether these are all the ids there are: every source they come from was read whole, and none was cut at <see cref="Max"/>.</summary>
    public bool Whole => NotWhole.Count == 0 && Capped.Count == 0;

    /// <summary>An id as the number it is; below every number when it is none.</summary>
    internal static long Number(string id) => long.TryParse(id, System.Globalization.NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;

    /// <summary>
    /// Runs are kept newest first by their own number, which GitHub counts up, and never by where its list had them (that it lists
    /// the newest first is UNVERIFIED, and nothing here stands on it). The other kinds are kept as listed, the oldest first, and of
    /// more than <see cref="Max"/> the last listed stay (that those lists begin with the oldest is UNVERIFIED too).
    /// </summary>
    public static GitHubSubjects Of(IEnumerable<string> threads, IEnumerable<string> reviewComments, IEnumerable<string> conversation, IEnumerable<string> reviews, IEnumerable<string> runs, IEnumerable<string> notWhole)
    {
        var capped = new List<string>();
        IReadOnlyList<string> Some(IEnumerable<string> ids, string kind, bool byNumber = false)
        {
            var all = ids.Distinct(StringComparer.Ordinal).ToList();
            if (all.Count > Max) capped.Add(kind);
            return byNumber ? [.. all.OrderByDescending(Number).ThenByDescending(id => id, StringComparer.Ordinal).Take(Max)] : [.. all.TakeLast(Max)];
        }
        return new(Some(threads, "threads"), Some(reviewComments, "reviewComments"), Some(conversation, "conversation"), Some(reviews, "reviews"), Some(runs, "runs", byNumber: true), [.. notWhole], capped);
    }
}

/// <summary>What was read beside the sources a snapshot counts, each with how far (<see cref="PrSourceStatus"/>).</summary>
internal static class PrDetail
{
    public const string MergeCommit = "mergeCommit", CheckSuites = "checkSuites", Annotations = "annotations", CombinedStatus = "combinedStatus";
}

/// <summary>
/// Everything one reading of a pull request found, of one head and base: what <see cref="PrSnapshot"/> keeps is made
/// from this, and what it has no place for (words, positions, jobs, annotations, requirements) is here for whoever
/// sorts failures and feedback. Nothing in it is trusted: it is GitHub's and other people's text, as data.
/// </summary>
/// <param name="Details">How far each thing beside the snapshot's sources was read (a <see cref="PrDetail"/> each).</param>
internal sealed record PrObservation(GitHubPullState Pull, IReadOnlyList<GitHubCheckRun> CheckRuns, IReadOnlyList<GitHubCheckSuite> Suites, IReadOnlyList<GitHubAnnotation> Annotations,
    IReadOnlyList<GitHubCommitStatus> Statuses, IReadOnlyList<GitHubWorkflowRun> Runs, IReadOnlyList<GitHubJob> Jobs, IReadOnlyList<GitHubReview> Reviews, IReadOnlyList<GitHubReviewComment> ReviewComments,
    IReadOnlyList<GitHubComment> Conversation, IReadOnlyList<GitHubThread> Threads, GitHubHostPolicy? HostPolicy, PrProjectList? ProjectExpectations, IReadOnlyList<PrSourceStatus> Details)
{
    /// <summary>
    /// The <see cref="PrLink.Fingerprint"/> of the link the reading was of, which the pull request read was held to (its number, its own
    /// id, both repositories' ids and both branches: <see cref="Pull"/> has them as GitHub gave them). The same as <see cref="PrSnapshot.Link"/>
    /// of the snapshot made beside it. Null when it is not known: then the observation is of no link in particular.
    /// </summary>
    public string? Link { get; init; }

    /// <summary>
    /// Every source and detail that was not read whole, one entry each (<see cref="GitHubCut"/>); empty when everything was. The
    /// project's own list is not among them: it is read from no host. Completeness is said source by source: a source that is not
    /// here was read whole, whatever was cut of another.
    /// </summary>
    public IReadOnlyList<GitHubCut> Cuts { get; init; } = [];

    /// <summary>The ids of what was read that may be answered or gone at again (<see cref="GitHubSubjects"/>); null when the reading made none.</summary>
    public GitHubSubjects? Subjects { get; init; }

    private bool Whole(string source) => !Cuts.Any(c => c.Source == source);

    /// <summary>
    /// The comments of a thread that the thread itself did not list (<see cref="GitHubThread.Cut"/>), as the list of review comments
    /// has them, so with who wrote each: the ones that answer the thread's first comment and are not among its
    /// <see cref="GitHubThread.CommentIds"/>. Empty for a thread read whole. Null when that is not known: the review comments were not
    /// read whole themselves, the thread names no first comment, or GitHub's count of the thread is not there or is another number than
    /// the listed and these together, so some of it is in neither. With a list here, "none of the rest is by these ids" is a plain look
    /// at it. It rests on GitHub giving every answer in a thread the first comment's id as <c>in_reply_to_id</c> (an answer to an
    /// answer is not possible there), which is as its documentation has it and is UNVERIFIED against GitHub itself.
    /// </summary>
    public IReadOnlyList<GitHubReviewComment>? BeyondCut(GitHubThread thread)
    {
        if (thread?.RootCommentId == null || thread.Total == null || !Whole(PrSource.ReviewComments)) return null;
        var listed = thread.CommentIds.ToHashSet(StringComparer.Ordinal);
        List<GitHubReviewComment> rest = [.. ReviewComments.Where(c => c.InReplyTo == thread.RootCommentId && !listed.Contains(c.Id))];
        return listed.Count + rest.Count == thread.Total ? rest : null;
    }

    /// <summary>
    /// The review comments the threads list that are not among <see cref="ReviewComments"/>: what a list of review comments cut short
    /// left unread, each by its id and the thread it is in. Empty when nothing was left. Null when that is not known, which is whenever
    /// the threads were not read whole themselves (<see cref="GitHubThread.Cut"/>, a limit, or GitHub's GraphQL API not asked or not
    /// answered). So where there is a list, every comment left unread is in a thread that was listed whole, and what the thread says
    /// of itself (resolved, outdated, its version) covers it; who wrote it and what it says are not known, since a thread is asked for
    /// its comments' ids alone.
    /// </summary>
    public IReadOnlyList<GitHubUnreadComment>? ReviewCommentsNotRead
    {
        get
        {
            if (!Whole(PrSource.Threads) || Threads.Any(t => t.Cut)) return null;
            var read = ReviewComments.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            return [.. Threads.SelectMany(t => t.CommentIds.Where(id => !read.Contains(id)).Select(id => new GitHubUnreadComment(id, t.Id)))];
        }
    }
}

/// <summary>Reads GitHub's answers into the records above. Anything an identity stands on that is missing or of the wrong sort is <see cref="FormatException"/>: then the whole of that source is unread, never part of it guessed.</summary>
internal static class GitHubReadsJson
{
    private static FormatException Left(string name) => new($"GitHub's answer leaves out \"{name}\", or gives it as something else.");

    public static JsonElement Thing(JsonElement o) => o.ValueKind == JsonValueKind.Object ? o : throw new FormatException("GitHub's answer is not an object.");

    private static JsonElement? Part(JsonElement o, string name) => Thing(o).TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? v : null;

    /// <summary>An id GitHub gives: a number above zero, or a word with no space in it.</summary>
    public static string Id(JsonElement o, string name) => IdOrNull(o, name) ?? throw Left(name);

    public static string? IdOrNull(JsonElement o, string name) => Part(o, name) switch
    {
        null => null,
        { ValueKind: JsonValueKind.Number } n when n.TryGetInt64(out var i) && i > 0 => i.ToString(CultureInfo.InvariantCulture),
        { ValueKind: JsonValueKind.String } s when s.GetString() is { } text && FactRules.Id(text) => text,
        _ => throw Left(name),
    };

    public static string? Word(JsonElement o, string name) => Part(o, name) is { } v ? v.ValueKind == JsonValueKind.String ? v.GetString() : throw Left(name) : null;

    public static int? Int(JsonElement o, string name) => Part(o, name) is { } v ? v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : throw Left(name) : null;

    public static bool? Bool(JsonElement o, string name) => Part(o, name) is { } v ? v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw Left(name) : null;

    public static JsonElement? Object(JsonElement o, string name) => Part(o, name) is { } v ? v.ValueKind == JsonValueKind.Object ? v : throw Left(name) : null;

    public static IEnumerable<JsonElement> List(JsonElement o, string name) => Part(o, name) is { } v ? v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : throw Left(name) : [];

    // What was added later for whoever works out checks and sorts feedback is read softly: where GitHub leaves it out or gives it as
    // something else, it is not known (null), and the thing it would have been part of is read all the same.
    private static string? SoftWord(JsonElement o, string name) => Part(o, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    private static int? SoftCount(JsonElement o, string name) => Part(o, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var i) && i > 0 ? i : null;

    private static string? SoftId(JsonElement o, string name) => Part(o, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var i) && i > 0 ? i.ToString(CultureInfo.InvariantCulture) : null;

    private static DateTime? SoftTime(JsonElement o, string name) =>
        SoftWord(o, name) is { Length: <= 40 } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at.UtcDateTime : null;

    /// <summary>A workflow's file: the path before any "@" (UNVERIFIED: that GitHub puts a ref after one), when it is a plain path inside the repository.</summary>
    private static string? WorkflowFile(string? path)
    {
        if (path == null) return null;
        var file = path.IndexOf('@') is >= 0 and var at ? path[..at] : path;
        return FactRules.Path(file) && GitHubText.Plain(file) == file ? file : null;
    }

    public static DateTime? Time(JsonElement o, string name) =>
        Word(o, name) is { Length: <= 40 } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at.UtcDateTime : null;

    /// <summary>A commit's full id, or null when the answer has none there. Anything else there (a short id, a branch) is refused.</summary>
    public static string? Commit(JsonElement o, string name) => Word(o, name) is { } text ? GitIds.Full(text) ? text : throw Left(name) : null;

    /// <summary>
    /// The account GitHub shows in place of every one that was deleted. UNVERIFIED (from memory, not looked up): that it is the
    /// account "ghost" with the number 10137. Whoever it stands for is not known, so it is read as no one: were it kept by its
    /// number, everything written by anyone who has left would be one author's.
    /// </summary>
    private const string GhostId = "10137", GhostLogin = "ghost";

    public static GitHubAuthor Author(JsonElement o, string name)
    {
        if (Object(o, name) is not { } u) return GitHubAuthor.None;
        // An account's id is a number: a text of digits is not one, and nobody is known by it.
        var (id, login) = (Part(u, "id") is { ValueKind: JsonValueKind.Number } ? Id(u, "id") : throw Left("id"), Word(u, "login"));
        return id == GhostId && login == GhostLogin ? GitHubAuthor.None : new(id, GitHubText.Line(login, "(no name)", 100), GitHubText.Plain(Word(u, "type"), 40));
    }

    /// <summary>A count GitHub gives of something (zero too); null where it leaves it out or gives it as something else.</summary>
    public static int? Count(JsonElement o, string name) => Part(o, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var i) && i >= 0 ? i : null;

    /// <param name="maxBody">How much of the description (<c>body</c>) is kept.</param>
    public static GitHubPullState Pull(JsonElement o, int maxBody) => new(GitHubJson.Pull(o), Commit(o, "merge_commit_sha"), Bool(o, "mergeable")) { Body = SoftWord(o, "body") is { } said ? GitHubBody.Of(said, maxBody) : null };

    /// <summary>A commit's parents, in git's order.</summary>
    public static IReadOnlyList<string> Parents(JsonElement o) => [.. List(o, "parents").Select(p => Commit(p, "sha") ?? throw Left("sha"))];

    public static GitHubCheckRun CheckRun(JsonElement o)
    {
        var (status, conclusion) = GitHubWords.Ended(Word(o, "status"), Word(o, "conclusion"));
        var app = Object(o, "app");
        return new(Id(o, "id"), GitHubText.Line(Word(o, "name"), "(no name)"), Commit(o, "head_sha") ?? throw Left("head_sha"), status, conclusion, app is { } a ? IdOrNull(a, "id") : null,
            app is { } b ? GitHubText.Plain(Word(b, "slug"), 100) : null, Object(o, "check_suite") is { } suite ? IdOrNull(suite, "id") : null, Object(o, "output") is { } output ? Math.Max(0, Int(output, "annotations_count") ?? 0) : 0)
        {
            NameDigest = GitHubText.NameDigest(Word(o, "name")), StartedAt = SoftTime(o, "started_at"), CompletedAt = SoftTime(o, "completed_at"),
        };
    }

    public static GitHubCheckSuite CheckSuite(JsonElement o)
    {
        var (status, conclusion) = GitHubWords.Ended(Word(o, "status"), Word(o, "conclusion"));
        return new(Id(o, "id"), Commit(o, "head_sha") ?? throw Left("head_sha"), status, conclusion, Object(o, "app") is { } app ? GitHubText.Plain(Word(app, "slug"), 100) : null, Int(o, "latest_check_runs_count"))
        {
            AppId = Object(o, "app") is { } named ? SoftId(named, "id") : null,
        };
    }

    public static GitHubAnnotation Annotation(string checkRun, JsonElement o, int maxBody) =>
        new(checkRun, FactRules.Path(Word(o, "path")) ? Word(o, "path") : null, Int(o, "start_line"), Int(o, "end_line"), Word(o, "annotation_level") is "notice" or "warning" or "failure" ? Word(o, "annotation_level")! : "unknown",
            GitHubText.Line(Word(o, "title"), ""), GitHubBody.Of(Word(o, "message"), maxBody));

    public static GitHubCommitStatus CommitStatus(JsonElement o)
    {
        var (status, conclusion) = GitHubWords.CommitStatus(Word(o, "state"));
        return new(Id(o, "id"), GitHubText.Line(Word(o, "context"), "default"), status, conclusion, Author(o, "creator"), Time(o, "created_at"), null) { NameDigest = GitHubText.NameDigest(Word(o, "context")) };
    }

    public static GitHubWorkflowRun WorkflowRun(JsonElement o)
    {
        var (status, conclusion) = GitHubWords.Ended(Word(o, "status"), Word(o, "conclusion"));
        var attempt = Int(o, "run_attempt") is { } n and > 0 ? n : throw Left("run_attempt");
        return new(Id(o, "id"), attempt, IdOrNull(o, "workflow_id"), GitHubText.Line(Word(o, "name") ?? Word(o, "path"), "(no name)"), GitHubText.Plain(Word(o, "event"), 100) ?? GitHubAuthor.Unknown,
            Commit(o, "head_sha") ?? throw Left("head_sha"), status, conclusion)
        {
            RunNumber = SoftCount(o, "run_number"), CreatedAt = SoftTime(o, "created_at"), Path = WorkflowFile(SoftWord(o, "path")),
            StartedAt = SoftTime(o, "run_started_at"), UpdatedAt = SoftTime(o, "updated_at"),
        };
    }

    public static GitHubJob Job(JsonElement o)
    {
        var (status, conclusion) = GitHubWords.Ended(Word(o, "status"), Word(o, "conclusion"));
        return new(Id(o, "id"), Id(o, "run_id"), Int(o, "run_attempt") is { } n and > 0 ? n : throw Left("run_attempt"), GitHubText.Line(Word(o, "name"), "(no name)"), Commit(o, "head_sha") ?? throw Left("head_sha"), status, conclusion)
        {
            StartedAt = SoftTime(o, "started_at"), CompletedAt = SoftTime(o, "completed_at"),
        };
    }

    public static GitHubReview Review(JsonElement o, int maxBody) =>
        new(Id(o, "id"), Author(o, "user"), GitHubWords.Review(Word(o, "state")), Word(o, "commit_id") is { } c && GitIds.Full(c) ? c : null, Time(o, "submitted_at"), GitHubBody.Of(Word(o, "body"), maxBody));

    public static GitHubReviewComment ReviewComment(JsonElement o, int maxBody)
    {
        static string? Full(string? c) => GitIds.Full(c) ? c : null;
        var path = Word(o, "path");
        return new(Id(o, "id"), IdOrNull(o, "pull_request_review_id"), IdOrNull(o, "in_reply_to_id"), Author(o, "user"), FactRules.Path(path) && GitHubJson.Shown(path, 4000) == path ? path : null, Word(o, "side") is "LEFT" or "RIGHT" ? Word(o, "side") : null,
            Int(o, "line"), Int(o, "original_line"), Full(Word(o, "commit_id")), Full(Word(o, "original_commit_id")), Int(o, "position"), Int(o, "original_position"), Time(o, "updated_at"), GitHubBody.Of(Word(o, "body"), maxBody))
        {
            StartLine = SoftCount(o, "start_line"), StartSide = SoftWord(o, "start_side") is "LEFT" or "RIGHT" ? SoftWord(o, "start_side") : null,
            DiffHunk = SoftWord(o, "diff_hunk") is { } hunk ? GitHubBody.Of(hunk, maxBody, indented: true) : null, CreatedAt = SoftTime(o, "created_at"),
        };
    }

    public static GitHubComment Comment(JsonElement o, int maxBody) => new(Id(o, "id"), Author(o, "user"), Time(o, "updated_at"), GitHubBody.Of(Word(o, "body"), maxBody));
}
