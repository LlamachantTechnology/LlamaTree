using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// What reviewers said on a linked pull request, sorted into what may become bounded work: one function of one
/// reading (<see cref="PrSnapshot"/> and <see cref="PrObservation"/>, shown by the link to be of one pull request),
/// of what the person set (<see cref="PrFeedbackSettings"/>), of the change's own files and hunks, and of what was
/// seen and made before. It asks GitHub nothing, comes to the same for the same facts in whatever order they are
/// given, and throws nothing.
/// <para>
/// Every review, every thread of comments on a line and every comment of the conversation is kept as one item,
/// known by GitHub's id and a version, whatever is done with it; one that can't be read is recorded as that and
/// the rest are still sorted. An item goes into a draft task only when all of this holds: it is a thread begun in a
/// review that requests changes, by the review's own author; by a reviewer the person named; not LlamaTree's own,
/// not resolved, not outdated, not dismissed, not already answered by LlamaTree, with GitHub's word on whether it is
/// resolved and outdated at hand; the reviewer has not approved since; nothing a named reviewer wrote on it has the
/// shape of a credential anywhere in it, asked of all that was read and not only of what is quoted, and none of it
/// was read cut short (what is beyond a cut is not known); it is on a line that is in a hunk the change has now (the file, the side, the commit and
/// GitHub's own word agree), also where the file was renamed, to exactly one; in a file within the scope the person
/// set, outside what they excluded; not a file of how the checks are set up, who owns what or how git treats files
/// (<see cref="PrFeedbackProtected.Ci"/>: never, whatever the scope names, since a change to one is refused when a
/// candidate is taken); not a file a build reads, a lockfile or a list of dependencies unless the scope names that
/// very file; not a test unless the scope names it or its folder outright; the same of the name the file had on
/// the base and of the name the comment was made on, and of what the person named as protected for the project
/// (<see cref="PrFeedbackSettings.Project"/>); from a reading that is current and read reviews, comments on lines
/// and review threads whole. The conversation is not among those: a comment on no line is never a request, and
/// anyone can write more there than is read. Where a request's sources were not read whole nothing is proposed and
/// <see cref="PrFeedbackSorted.NotRead"/> says which, by the reader's own word, and whether reading again can help;
/// what was missed is taken to be anyone's unless the reading accounts for it. It does for a thread read cut short
/// whose unlisted comments are all in the list of review comments (<see cref="PrObservation.BeyondCut"/>) with none
/// of them by a named reviewer or by LlamaTree itself: that thread is a request as it was listed. It does for a list
/// of comments cut short beside threads read whole (<see cref="PrObservation.ReviewCommentsNotRead"/>): a thread all
/// of whose comments were read is whole. It does for a list of threads cut short where every comment that was read
/// is in a listed thread. Of reviews cut short nothing accounts, and nothing is proposed.
/// While any listed thread's first comment was not read (where it is and who wrote it are then not known: it may be
/// another named reviewer's on the same lines), nothing is proposed either.
/// Requests of different reviewers in one hunk of a file are one question for the lead whichever side of the diff
/// each is on, and so is a thread more than one named reviewer wrote on. Anything short of that is shown, asked
/// about or left, with why.
/// </para>
/// <para>
/// What a named reviewer asked last may take back what they asked first, and that is not read out of words here. So
/// a proposal carries the latest words of every thread in it before the first and those between, and says how many
/// comments it does not carry (<see cref="PrTaskProposal.NotCarried"/>); and a thread with more comments of the
/// named reviewers than one piece carries (<see cref="MaxQuotedPerItem"/>), or a run of changed lines with more
/// threads than a proposal carries the latest words of (<see cref="MaxQuoted"/>), is no proposal at all: it is the
/// lead's to read whole (<see cref="PrFeedbackReason.LongThread"/>), with every comment counted. A named reviewer's
/// thread that is held back for a person stops what would be proposed in the same run of changed lines (every
/// proposal where its comments were not all read, another reviewer's otherwise): they go to a person together. A comment last
/// changed by another account than its author's, or hidden on GitHub (on a line, a review's own words, or of the
/// conversation: by its id and kind), is not a named reviewer's word: it is shown
/// beside with why (<see cref="PrFeedbackAsk.Marked"/>).
/// </para>
/// <para>
/// The request is what the named reviewers wrote, and nothing else: a thread's version, a proposal's key and a
/// draft's text are made of their comments only. What anybody else writes on the thread is kept and shown beside,
/// with whose it is; it neither changes the request, nor makes a new one, nor opens again what LlamaTree answered.
/// </para>
/// <para>
/// One rule for a reviewer who has approved since requesting: the approval is their later word. The earlier
/// review's own words are set aside (<see cref="PrFeedbackReason.SupersededByLaterReview"/>), and its threads are
/// for a person (<see cref="PrFeedbackReason.ReviewSuperseded"/>), whatever is written on them afterwards: a word of
/// thanks after approving is not the request made again. Only a new review by that reviewer that requests changes,
/// submitted after the approval, makes them requests again. An approval at the very moment of the request, or one
/// whose time is not known, is an approval since.
/// </para>
/// <para>
/// Requests in one run of changed lines (one hunk of the change as it was handed over, on one side) are one piece of
/// work, and a comment on several lines is on every run from where it begins to where it ends, bringing them
/// together (one that begins on one side of the change and ends on the other is on no run that is known, and is
/// for a person): by one reviewer they are one draft, and by more than one they are not weighed against each other here
/// but are one question for the lead, and no task. Whether two requests agree is not read out of their words. A run
/// of changed lines is the unit, and no distance in lines is.
/// </para>
/// <para>
/// The pull request's description is carried as quoted text beside all of it (<see cref="PrFeedbackSorted.Description"/>),
/// with what has the shape of a credential taken out and the same labels a comment gets. It is never a request: no
/// piece, no draft and no question is made of it. Who wrote it is not in the reading, so it is attributed to nobody.
/// </para>
/// <para>
/// The words themselves decide nothing that lets anything through. They are carried as quoted text
/// (<see cref="PrQuoted"/>). A few marks of form are looked at, and each can only make an item something a person
/// is asked about instead of a draft: a closing question mark, something with the shape of a credential in it, and
/// GitHub's suggestion block in a review that requests nothing. In a review that requests changes a suggestion
/// block is part of the request like any other words: it is only ever quoted, and is never applied as given. What its words touch on is carried as a label for the person
/// (<see cref="PrMention"/>) and decides nothing: it is no filter. What keeps a comment from getting something done
/// is that its words are only quoted, the scope, the guarded files, and the person's choice.
/// </para>
/// <para>
/// Every text is bounded before it is looked through for a credential's shape (<see cref="PrShown.MaxLooked"/>), by
/// a detector whose every look ends in a time that grows with the text and no faster. Should the detector fail on a
/// text all the same, that one text is left out and counted, a named reviewer's is for a person
/// (<see cref="PrFeedbackReason.CredentialUnknown"/>), and everything else is sorted as it would have been: one
/// stranger's comment, the description or one piece that can't be made never stops a named reviewer's request or
/// loses the sorting.
/// </para>
/// <para>
/// Whoever can comment cannot stop the named reviewers' requests by writing a great deal: the pieces of the named
/// reviewers are listed first and are the ones the bound is for, and what others wrote beyond it is counted
/// (<see cref="PrFeedbackSorted.MoreByOthers"/>) and takes nothing away. (What the reader itself leaves unread when
/// there is more than it reads is the reader's bound, and that does make a reading not whole.)
/// </para>
/// </summary>
internal static partial class PullRequestFeedback
{
    /// <summary>The most quoted pieces and links one proposal carries, and the most one item carries.</summary>
    public const int MaxQuoted = 10, MaxQuotedPerItem = 3;
    /// <summary>The most pieces, proposals and requests that are listed, and the most pieces one request lists. What is beyond is counted.</summary>
    public const int MaxItems = 1000, MaxProposals = 50, MaxRequests = 50, MaxRequestRefs = 20;

    private static readonly string[] Kinds = [FeedbackKind.Thread, FeedbackKind.Review, FeedbackKind.Comment, FeedbackKind.ReviewComment];

    /// <summary>What is about the reading and not about one piece: asked of a person once, with the pieces it is about listed.</summary>
    private static readonly string[] Conditions = [PrFeedbackReason.Incomplete, PrFeedbackReason.ResolutionUnknown, PrFeedbackReason.UnknownState, PrFeedbackReason.Malformed, PrFeedbackReason.LocationUnknown];

    // ---------------------------------------------------------------- files no comment gets changed by itself

    /// <summary>What marks, in a place's key, a run of lines whose hunk is not known.</summary>
    private const string Unnumbered = "~";

    private static readonly HashSet<string> TestFolders = new(StringComparer.OrdinalIgnoreCase) { "test", "tests", "spec", "specs", "__tests__", "testing", "e2e" };
    /// <summary>What a folder of this name is guarded as, by its name alone: "tests", or null.</summary>
    private static string? FolderGuard(string folder) =>
        TestFolders.Contains(folder) || folder.EndsWith("Tests", StringComparison.Ordinal) || folder.EndsWith("Test", StringComparison.Ordinal)
            || new[] { ".tests", ".test", "-tests", "-test", "_tests", "_test" }.Any(end => folder.EndsWith(end, StringComparison.OrdinalIgnoreCase)) ? "tests"
        : null;

    /// <summary>
    /// What <paramref name="path"/> is guarded as, by its name alone: a file of how the checks are set up, who owns
    /// what or how git treats files ("ci"), or one a build or its dependencies are read from ("build"), which are
    /// <see cref="PrFeedbackProtected"/>'s to say, by the one list; or a test ("tests"); null when none. Being
    /// a named reviewer does not get any of these changed.
    /// </summary>
    internal static string? Guard(string path, ProjectProtected? project = null)
    {
        if (PrFeedbackProtected.ClassOf(path, project) is { } protectedAs) return protectedAs;
        var parts = path.Split('/');
        var name = parts[^1];
        if (parts.Take(parts.Length - 1).Select(FolderGuard).FirstOrDefault(g => g != null) is { } folder) return folder;
        var stem = name.Contains('.') ? name[..name.LastIndexOf('.')] : name;
        return stem.EndsWith("Tests", StringComparison.Ordinal) || stem.EndsWith("Test", StringComparison.Ordinal) || stem.EndsWith("Spec", StringComparison.Ordinal)
            || new[] { ".test", ".tests", ".spec", "_test", "_tests", "-test" }.Any(end => stem.EndsWith(end, StringComparison.OrdinalIgnoreCase)) || stem.StartsWith("test_", StringComparison.OrdinalIgnoreCase) ? "tests" : null;
    }

    /// <summary>Whether the person's scope names a test outright: the very file, or a folder above it that is itself a folder of tests.</summary>
    private static bool Named(List<string> scope, string path) =>
        scope.Contains(path, StringComparer.Ordinal) || scope.Any(e => e.EndsWith('/') && path.StartsWith(e, StringComparison.Ordinal) && FolderGuard(e.TrimEnd('/').Split('/')[^1]) != null);

    // ---------------------------------------------------------------- sorting

    public static PrFeedbackSorted Sort(PrFeedbackAsk ask)
    {
        try { return Work(ask); }
        // Nothing here is meant to throw. What was handed over in a shape nobody reads sorts nothing, and proposes nothing.
        catch (Exception ex) when (ex is not OutOfMemoryException) { return Not(PrChecksReason.SnapshotInvalid, "What was handed over as the reading of the pull request is not of the shape that is read. Nothing is gone by."); }
    }

    private static PrFeedbackSorted Not(string reason, string why) => new(PrFeedbackState.Unknown, reason, why, false, null, null, null, null, [], [], [], []);

    private static string WhyOf(string reason) => reason switch
    {
        PrFeedbackReason.InScope => "A reviewer you named requests a change on lines the change has now, in a file a task may touch.",
        PrFeedbackReason.Resolved => "The thread is resolved.",
        PrFeedbackReason.Outdated => "The lines it is on have changed since: GitHub marks it outdated.",
        PrFeedbackReason.Self => "LlamaTree wrote it itself.",
        PrFeedbackReason.Dismissed => "The review it belongs to was dismissed.",
        PrFeedbackReason.PendingReview => "The review it belongs to has not been submitted.",
        PrFeedbackReason.Answered => "LlamaTree has answered it, and no reviewer you named has said anything since.",
        PrFeedbackReason.SupersededByLaterReview => "The same reviewer has reviewed again since.",
        PrFeedbackReason.ReviewSuperseded => "The reviewer who asked has approved since, and has not requested changes again in a new review.",
        PrFeedbackReason.ResolutionUnknown => "Whether the thread is resolved or outdated isn't known.",
        PrFeedbackReason.UnknownState => "What kind of review it was made in isn't known, or it is not by that review's author.",
        PrFeedbackReason.Incomplete => "Not all of the feedback was read, so what else was said about it isn't known.",
        PrFeedbackReason.Malformed => "It could not be read.",
        PrFeedbackReason.LongThread => "The reviewers you named wrote more on it than a proposal carries. What was asked last may take back what was asked first, and that is not read out of words here: all of it has to be read before anything is done.",
        PrFeedbackReason.EditedByAnother => "The comment it begins with was last changed by another account than its author's: it is not taken to be the reviewer's own words.",
        PrFeedbackReason.Minimized => "The comment it begins with is hidden on GitHub (minimised): it is not taken to be a request that stands.",
        PrFeedbackReason.UntrustedAuthor => "It is by someone who is not one of the reviewers you named.",
        PrFeedbackReason.NoLocation => "It asks for a change and is on no line: which files it is about has to be said.",
        PrFeedbackReason.LocationUnknown => "It is not shown to be on lines the change has now.",
        PrFeedbackReason.AmbiguousMove => "The file it is on was renamed, and more than one file could be the one.",
        PrFeedbackReason.OutOfScope => "It is on a file outside what a task may touch.",
        PrFeedbackReason.Excluded => "It is on a file no task changes for a comment: one you excluded, or one of how the checks are set up, who owns what or how git treats files.",
        PrFeedbackReason.Guarded => "It is on a test, on a file a build reads, on a lockfile or on a list of dependencies. A reviewer asking does not get those changed: the scope has to name the file (for a test, the file or its folder).",
        PrFeedbackReason.CredentialUnknown => "Something a reviewer you named wrote on it is longer than was read, so whether it has the shape of a credential in it is not known. A person has to read it where it is.",
        PrFeedbackReason.ProtectedRename => "The file it is on was renamed, and under its other name it is one no comment gets changed (how the checks are set up, a build's own file, a test, or one you excluded). A person has to decide.",
        PrFeedbackReason.CredentialShape => "Something a reviewer you named wrote on it has the shape of a credential, and was left out of what is shown here. A person has to read it where it is.",
        PrFeedbackReason.Question => "It is a question.",
        PrFeedbackReason.Suggestion => "It is a suggestion, in a review that requests nothing.",
        PrFeedbackReason.Remark => "It is a remark, in a review that requests nothing.",
        PrFeedbackReason.Contradiction => "More than one reviewer requests a change in the same run of changed lines, or wrote on the same thread. Which is to be done has to be decided first.",
        PrFeedbackReason.Acknowledgement => "It is an approval.",
        PrFeedbackReason.VerdictOnly => "It is the review itself, with no words of its own: what it asks for is in its comments.",
        _ => "It is a general comment: shown, and no request.",
    };

    private static bool Asks(GitHubBody body) => !body.Cut && body.Text.TrimEnd().EndsWith('?');

    private static bool Suggests(GitHubBody body) => body.Text.Split('\n').Any(line => line.Trim() == "```suggestion");

    private static bool Numbered(string id) => id.Length is > 0 and <= 20 && id.All(char.IsAsciiDigit);

    private static bool Within(List<string> set, string path, StringComparison how = StringComparison.Ordinal) =>
        set.Any(p => string.Equals(p, path, how) || p.EndsWith('/') && (path.StartsWith(p, how) || string.Equals(p, path + "/", how)));

    private static bool AFile(string? path) => FactRules.Path(path) && !path!.EndsWith('/');

    private sealed record Piece(FeedbackRef Ref, GitHubAuthor Author, string? ReviewState, string? Commit, string? Path, string? Side, int? Line, string Located, string? File, string? Group, bool? Resolved, bool? Outdated,
        string Class, string Disposition, string Reason, PrFeedbackSeen Seen, string? Source, IReadOnlyList<PrQuoted> Quoted, IReadOnlyList<PrQuoted> Asked, IReadOnlyList<PrQuoted> Also, IReadOnlyList<string> Flags)
    {
        /// <summary>GitHub's number for every named reviewer whose words are part of it, and how many comments of anyone on it are not among <see cref="Quoted"/>.</summary>
        public IReadOnlyList<string> Reviewers { get; init; } = [];
        public int More { get; init; }
    }

    /// <summary>A piece that could not be read: recorded, asked of a person, and never anything more.</summary>
    private static Piece Unread(string kind, string id, GitHubAuthor? by = null)
    {
        var version = Canonical.Digest("prFeedback.malformed", new JsonObject { ["kind"] = kind, ["id"] = id });
        return new(new(kind, id, version), by ?? GitHubAuthor.None, null, null, null, null, null, PrLocated.Unknown, null, null, null, null, PrFeedbackClass.Unknown, PrFeedbackDisposition.AskPerson, PrFeedbackReason.Malformed,
            new(kind, id, version, null, null, "none", 0, false), null, [], [], [], []);
    }

    private static int Rank(string disposition) => disposition switch
    {
        PrFeedbackDisposition.Propose => 0,
        PrFeedbackDisposition.AskLead => 1,
        PrFeedbackDisposition.AskPerson => 2,
        PrFeedbackDisposition.Informational => 3,
        _ => 4,
    };

    private static PrFeedbackSorted Work(PrFeedbackAsk? ask)
    {
        if (ask?.Snapshot is not { } s) return Not(PrChecksReason.NoSnapshot, "The pull request has not been read: nothing is known of what was said on it.");
        if (s.Problem != null) return Not(PrChecksReason.SnapshotInvalid, "What was read of the pull request is not a whole snapshot. Nothing is gone by.");
        if (ask.Observation is not { } o || o.Pull?.Pull?.Head?.Sha != s.Head || o.Pull.Pull.Base?.Sha != s.Base)
            return Not(PrChecksReason.ObservationMismatch, "What was said on the pull request is not at hand for the head and base of the snapshot. Nothing is gone by.");
        if (!PullRequestChecks.OfOnePullRequest(ask.Link, s, o))
            return Not(PrChecksReason.ObservationMismatch, "What was said is not shown to be of the pull request the snapshot is of: the link was not handed over, or it names another. Nothing is gone by.");
        var head = s.Head;
        bool Whole(string source) => s.Sources.Any(x => x.Source == source && x.State == PrSourceState.Complete);
        // A draft rests on reviews, comments on lines and review threads. The conversation is not among them: a comment on no line is never a request, and anyone
        // can write more there than is read. Whether a piece is gone for good is said only when everything was read, the conversation too.
        var complete = Whole(PrSource.Reviews) && Whole(PrSource.ReviewComments) && Whole(PrSource.Threads) && Whole(PrSource.Conversation);
        string[] spoken = [PrSource.Reviews, PrSource.ReviewComments, PrSource.Threads, PrSource.Conversation];
        var unread = spoken.Where(x => !Whole(x)).Select(x => s.Sources.FirstOrDefault(y => y.Source == x) is { } y ? y : new PrSourceStatus(x, PrSourceState.NotRead, null, null)).ToList();
        var (reviewsWhole, commentsWhole, threadsWhole) = (Whole(PrSource.Reviews), Whole(PrSource.ReviewComments), Whole(PrSource.Threads));
        // Whether reading again can help is the reader's word for each source.
        bool Later(PrSourceStatus u) => PullRequestChecks.ClearsByReadingAgain(u, o);
        var readingAgainHelps = unread.Where(u => u.Source != PrSource.Conversation).All(Later);

        var (reason, why) = s.Lifecycle == PrLifecycle.Merged ? (PrChecksReason.Merged, "The pull request was merged.")
            : s.Lifecycle != PrLifecycle.Open ? (PrChecksReason.Closed, "The pull request was closed.")
            : ask.Freshness != PrFreshness.Current ? (PrChecksReason.NotCurrent, "What is shown is the last reading, and it is not known to be how the pull request is now.")
            : ask.Head != null && ask.Head != head ? (PrChecksReason.HeadMoved, "The reading is of another head than the one asked about.")
            : ask.Base != null && ask.Base != s.Base ? (PrChecksReason.BaseMoved, "The reading is of another base than the one asked about.")
            : ((string?)null, "What was said on the pull request, as it is now.");
        var state = reason == null ? PrFeedbackState.Current : reason is PrChecksReason.Closed or PrChecksReason.Merged ? PrFeedbackState.Unknown : PrFeedbackState.Stale;

        // ---- what the person set: only ids, and paths inside the repository
        var settings = ask.Settings;
        static HashSet<string> Ids(IReadOnlyList<string>? ids) => (ids ?? []).Where(i => FactRules.Id(i) && i != GitHubAuthor.Unknown).ToHashSet(StringComparer.Ordinal);
        static List<string> Paths(IReadOnlyList<string>? paths) => [.. (paths ?? []).Where(FactRules.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        var project = settings?.Project is { Never: not null, NamedOnly: not null } named ? named : null;
        var (bots, trusted, scope, exclusions) = (Ids(settings?.BotIds), Ids(settings?.TrustedReviewers), Paths(settings?.Scope), Paths(settings?.Exclusions ?? PrFeedbackSettings.DefaultExclusions));

        // What GitHub says of single comments beside their words: one last changed by another account than its author's, or hidden there, is not a named reviewer's word.
        IEnumerable<PrCommentFact> Marks()
        {
            foreach (var mark in ask.Marked ?? []) yield return mark;
            foreach (var c in o.ReviewComments ?? [])
                if (c != null) yield return new(c.Id, GitHubMark.Holds(c.EditedByAnother), GitHubMark.Holds(c.Minimized));
            foreach (var c in o.Conversation ?? [])
                if (c != null) yield return new(c.Id, GitHubMark.Holds(c.EditedByAnother), GitHubMark.Holds(c.Minimized), FeedbackKind.Comment);
            foreach (var r in o.Reviews ?? [])
                if (r != null) yield return new(r.Id, GitHubMark.Holds(r.EditedByAnother), GitHubMark.Holds(r.Minimized), FeedbackKind.Review);
        }
        var marked = Marks().Where(m => m is { CommentId: not null } && (m.EditedByAnother || m.Minimized)).GroupBy(m => (m.Kind ?? FeedbackKind.ReviewComment) + "\n" + m.CommentId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (Edited: g.Any(m => m.EditedByAnother), Hidden: g.Any(m => m.Minimized)), StringComparer.Ordinal);
        // An id is known only within its kind: a review and a comment on a line can have the same one.
        string? NotTheirsOf(string kind, string id) => !marked.TryGetValue(kind + "\n" + id, out var fact) ? null
            : fact.Edited ? "It was last changed by another account than its author's: it is not taken to be their own words, and is no part of what is asked."
            : "It is hidden on GitHub (minimised): it is no part of what is asked.";
        string? NotTheirs(GitHubReviewComment c) => NotTheirsOf(FeedbackKind.ReviewComment, c.Id);
        string MarkedAs(string kind, string id) => marked[kind + "\n" + id].Edited ? PrFeedbackReason.EditedByAnother : PrFeedbackReason.Minimized;

        // ---- the change's own files, gone by only for this very head and base
        var files = ask.Changes is { Files: not null } changes && changes.Head == head && changes.Base == s.Base ? changes.Files.Where(f => f is { Hunks: not null } && AFile(f.Path)).ToList() : null;
        var address = ask.Address is { } a && FactRules.Host(a.Host) && GitHubNames.Owner(a.Owner) && GitHubNames.Repo(a.Repo) && a.Number > 0 ? a.Url : null;

        // ---- what can be read, by id; what can't is counted, and where it has an id it is recorded
        var malformed = 0;
        var pieces = new List<Piece>();
        static bool Read(GitHubAuthor? author, GitHubBody? body) => author is { Id: not null, Login: not null } && body is { Text: not null, Digest: not null };
        Dictionary<string, T> Readable<T>(IReadOnlyList<T>? all, Func<T, string?> id, Func<T, bool> good, string kind, bool record) where T : class
        {
            var read = new Dictionary<string, T>(StringComparer.Ordinal);
            var bad = new HashSet<string>(StringComparer.Ordinal);
            foreach (var x in all ?? [])
            {
                string? key = null;
                var ok = false;
                try
                {
                    key = x == null ? null : id(x);
                    ok = key != null && FactRules.Id(key) && good(x!);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
                if (ok) read.TryAdd(key!, x!);
                else if (key != null && FactRules.Id(key)) bad.Add(key);
                else malformed++;
            }
            foreach (var key in bad.Where(k => !read.ContainsKey(k)).Order(StringComparer.Ordinal))
            {
                malformed++;
                if (record) pieces.Add(Unread(kind, key));
            }
            return read;
        }
        var reviews = Readable(o.Reviews, r => r.Id, r => r.State != null && Read(r.Author, r.Body), FeedbackKind.Review, true);
        // A comment on a line that can't be read leaves its thread not whole, which the thread says for itself.
        var comments = Readable(o.ReviewComments, c => c.Id, c => Read(c.Author, c.Body), FeedbackKind.ReviewComment, false);
        var conversation = Readable(o.Conversation, c => c.Id, c => Read(c.Author, c.Body), FeedbackKind.Comment, true);
        var threads = Readable(o.Threads, t => t.Id, t => t.CommentIds != null && t.Version != null, FeedbackKind.Thread, true);

        PrQuoted Quote(string from, GitHubAuthor author, GitHubBody body, string? path = null, int? line = null, string? note = null) =>
            PrQuoted.Of(from, body.Text, body.Digest, body.Cut, path, line, author: author, trusted: trusted.Contains(author.Id)) with { Note = note };

        // ---- threads of comments on lines
        var threaded = new HashSet<string>(StringComparer.Ordinal);
        // ---- what a cut left unread, as far as the reading accounts for it
        // The comments a thread read cut short did not list, where the list of review comments has every one of them (so with who wrote each); null where that is not known.
        IReadOnlyList<GitHubReviewComment>? Rest(GitHubThread t)
        {
            if (!commentsWhole) return null;
            try { return o.BeyondCut(t) is { } rest && rest.All(c => c is { Id: not null, Author.Id: not null }) ? rest : null; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
        }
        var beyond = threads.Values.Where(t => t.Cut).ToDictionary(t => t.Id, Rest, StringComparer.Ordinal);
        var inThreads = threads.Values.SelectMany(t => t.CommentIds.Where(id => id != null)).Concat(beyond.Values.Where(b => b != null).SelectMany(b => b!.Select(c => c.Id))).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<GitHubUnreadComment>? unreadComments = null;
        if (!commentsWhole && threadsWhole) try { unreadComments = o.ReviewCommentsNotRead; } catch (Exception ex) when (ex is not OutOfMemoryException) { }
        // Every draft rests on the reviews read whole, and on every comment on a line being in a thread that was listed: the comments whole or each one left unread known by its
        // thread, and no comment that was read in no listed thread while the list of threads was cut (then there is a thread nobody listed, which may be another reviewer's on the same lines).
        // And on every listed thread's first comment being among what was read: of a thread without it, neither where it is nor who began it is known.
        var requestsRead = reviewsWhole && (commentsWhole || unreadComments != null) && (threadsWhole || commentsWhole && comments.Keys.All(inThreads.Contains))
            && threads.Values.All(t => (t.RootCommentId ?? t.CommentIds.FirstOrDefault(id => id != null)) is { } first && comments.ContainsKey(first));
        bool Own(GitHubReviewComment c) => bots.Contains(c.Author.Id) || ask.OwnReplies?.Contains(FeedbackKind.ReviewComment + "\n" + c.Id) == true;
        Piece Thread(GitHubThread t)
        {
            var ids = t.CommentIds.Where(id => id != null).ToList();
            var found = ids.Select(id => comments.GetValueOrDefault(id)).ToList();
            var rootId = t.RootCommentId ?? ids.FirstOrDefault();
            var root = rootId != null ? comments.GetValueOrDefault(rootId) : null;
            var author = root?.Author ?? GitHubAuthor.None;
            var review = root?.ReviewId != null ? reviews.GetValueOrDefault(root.ReviewId) : null;
            var reviewState = review?.State;
            var (path, side, line) = (AFile(root?.Path) ? root!.Path : null, root?.Side is "LEFT" or "RIGHT" ? root.Side : null, root?.Line is > 0 ? root.Line : null);
            // The request is what the named reviewers wrote. Beside them only LlamaTree's own answer counts for anything: what anyone else wrote is shown, and changes nothing.
            // A comment of theirs that GitHub says was last changed by another account, or is hidden, is not their word: it is shown beside like anyone else's, with why.
            var asked = found.Where(c => c != null && !Own(c) && trusted.Contains(c.Author.Id) && NotTheirs(c) == null).Select(c => c!).ToList();
            var also = found.Where(c => c != null && !asked.Contains(c)).Select(c => c!).ToList();
            var notTheirs = root != null && trusted.Contains(author.Id) ? NotTheirs(root) : null;
            var self = root != null && Own(root);
            // A thread read cut short is whole for this only where everything it did not list is at hand and none of it is by a named reviewer or by LlamaTree itself:
            // then the request is what was listed. Otherwise their later word, or LlamaTree's own answer, may be in what was not weighed.
            var accounted = !t.Cut || beyond.GetValueOrDefault(t.Id) is { } unlisted && !unlisted.Any(c => trusted.Contains(c.Author.Id) || Own(c));
            var answered = accounted && !self && found.LastOrDefault(c => c != null && (trusted.Contains(c.Author.Id) || Own(c))) is { } last && Own(last);
            var @class = root == null || review != null && review.Author.Id != author.Id ? PrFeedbackClass.Unknown : reviewState switch
            {
                PrReviewState.ChangesRequested => Asks(root.Body) ? PrFeedbackClass.Question : PrFeedbackClass.RequestedChange,
                PrReviewState.Commented or PrReviewState.Approved => Suggests(root.Body) ? PrFeedbackClass.Suggestion : Asks(root.Body) ? PrFeedbackClass.Question : PrFeedbackClass.Remark,
                PrReviewState.Dismissed or PrReviewState.Pending => PrFeedbackClass.Remark,
                _ => PrFeedbackClass.Unknown,
            };
            // Whether anything a named reviewer wrote on it has the shape of a credential: every comment of theirs is looked at, not only the ones that are carried.
            // It is asked of the whole of each as far as it was read, whatever part is quoted; where one was read cut short and nothing shows in what there is, it is not known.
            var shapes = asked.Select(c => PrShown.Credential(c.Body.Text, c.Body.Cut)).ToList();
            var credential = shapes.Contains(true);
            var credentialUnknown = !credential && shapes.Contains(null);
            // A label for the person, and nothing else: no disposition comes of it.
            IReadOnlyList<string> flags = [.. asked.SelectMany(c => PrMention.In(c.Body.Text)).Concat(credential ? [PrMention.Secrets] : []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            // The reviewer's approval at or after the review this was made in (one of no known time is not known to be before), with no new review of theirs that requests changes after it.
            // What is written on the thread afterwards changes nothing of that.
            var approvedPast = reviewState == PrReviewState.ChangesRequested && reviews.Values.Any(x => x.Author.Id == author.Id && x.State == PrReviewState.Approved && !ReferenceEquals(x, review)
                && (review!.SubmittedAt is not { } at || x.SubmittedAt is not { } then || then >= at
                    && !reviews.Values.Any(y => y.Author.Id == author.Id && y.State == PrReviewState.ChangesRequested && y.SubmittedAt > then)));

            // Where it is: on a hunk the change has now only when the file (or the one file it was renamed to), the side, the commit, GitHub's own position and the line all say so.
            var (located, file, group) = (PrLocated.Unknown, (string?)null, (string?)null);
            // Every name the file has or had: the one the comment is on, the one it has now, and the one it had on the base.
            var names = new List<string>();
            if (path == null || side == null || line == null) located = PrLocated.None;
            else if (files != null && root!.Commit == head && root.Position != null)
            {
                var here = files.Where(f => f.Path == path).ToList();
                var renamed = here.Count == 0 ? files.Where(f => f.PreviousPath == path).ToList() : [];
                if (here.Count > 1 || renamed.Count > 1) located = PrLocated.Ambiguous;
                else if ((here.Count == 1 ? here[0] : renamed.Count == 1 ? renamed[0] : null) is { } target)
                {
                    var hunks = target.Hunks.Where(h => h is { Side: not null }).OrderBy(h => h.Side, StringComparer.Ordinal).ThenBy(h => h.Start).ThenBy(h => h.End).ToList();
                    var reached = hunks.Where(h => h.Side == side && h.Start <= line && line <= h.End).Take(1).ToList();
                    // A comment on several lines begins somewhere too: on a line the change has, on the side it ends on, and not after where it ends. It is on every run of changed lines between.
                    // One that begins on the other side has lines of both sides between, and which runs those are is not known from line numbers: it is on none that is known.
                    if (reached.Count == 1 && root.StartLine is { } from)
                    {
                        var fromSide = root.StartSide ?? side;
                        var begun = hunks.Where(h => h.Side == fromSide && h.Start <= from && from <= h.End).Take(1).ToList();
                        if (begun.Count == 0 || fromSide != side || from > line) reached.Clear();
                        else reached = [.. reached, .. begun, .. hunks.Where(h => fromSide == side && h.Side == side && h.End >= from && h.Start <= line)];
                    }
                    // A place is a hunk of the file's diff, whichever side of it the comment is on: by the hunk's number where whoever worked the change out says it, and
                    // by the side and the lines where not, with a mark that the hunk is not known (two reviewers on the two sides of such a file are weighed together below).
                    if (reached.Count > 0)
                        (located, file, group) = (here.Count == 1 ? PrLocated.Located : PrLocated.Moved, target.Path,
                            string.Join("\t", reached.SelectMany(h => h.Of is { } hunk
                                ? new[] { $"{target.Path}\n#{hunk.ToString(System.Globalization.CultureInfo.InvariantCulture)}" }
                                : [$"{target.Path}\n{h.Side}\n{h.Start}-{h.End}", $"{target.Path}\n{Unnumbered}{h.Side}"]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)));
                    names = [.. new[] { path, target.Path, target.PreviousPath }.Where(x => x != null && x != target.Path && AFile(x)).Select(x => x!).Distinct(StringComparer.Ordinal)];
                }
            }

            var (disposition, because) = root == null || found.Any(c => c == null) ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Incomplete)
                : self ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.Self)
                : t.Resolved == true ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.Resolved)
                : t.Outdated == true ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.Outdated)
                : reviewState == PrReviewState.Dismissed ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.Dismissed)
                : reviewState == PrReviewState.Pending ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.PendingReview)
                : answered ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.Answered)
                : t.Resolved == null || t.Outdated == null ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.ResolutionUnknown)
                : @class == PrFeedbackClass.Unknown ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.UnknownState)
                : @class == PrFeedbackClass.Question ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Question)
                : @class == PrFeedbackClass.Suggestion ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Suggestion)
                : @class == PrFeedbackClass.Remark ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Remark)
                : !trusted.Contains(author.Id) ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.UntrustedAuthor)
                : notTheirs != null ? (PrFeedbackDisposition.AskPerson, MarkedAs(FeedbackKind.ReviewComment, root.Id))
                : approvedPast ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.ReviewSuperseded)
                : credential ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.CredentialShape)
                : credentialUnknown ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.CredentialUnknown)
                : located == PrLocated.None ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.NoLocation)
                : located == PrLocated.Ambiguous ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.AmbiguousMove)
                : file == null ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.LocationUnknown)
                // ".github" is one folder whatever case it is written in, on the systems that do not tell cases apart.
                : Within(exclusions, file, StringComparison.OrdinalIgnoreCase) || PrFeedbackProtected.Never(file, project) ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Excluded)
                : PrFeedbackProtected.NamedOnly(file, project) && !scope.Contains(file, StringComparer.Ordinal) ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Guarded)
                : Guard(file, project) != null && !PrFeedbackProtected.NamedOnly(file, project) && !Named(scope, file) ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Guarded)
                // The name it had before, or the one the comment was made on: a file that was protected under either is not an ordinary one for having been renamed.
                : names.Any(x => Within(exclusions, x, StringComparison.OrdinalIgnoreCase) || PrFeedbackProtected.Never(x, project) || PrFeedbackProtected.NamedOnly(x, project) && !scope.Contains(x, StringComparer.Ordinal)
                    || Guard(x, project) != null && !PrFeedbackProtected.NamedOnly(x, project) && !Named(scope, x)) ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.ProtectedRename)
                : !Within(scope, file) ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.OutOfScope)
                : !requestsRead || !accounted ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Incomplete)
                : (PrFeedbackDisposition.Propose, PrFeedbackReason.InScope);

            // The version is of the request: where it is, how it stands on GitHub, and what the named reviewers wrote. Nothing anyone else writes is in it.
            var version = Canonical.Digest("prFeedback.thread", new JsonObject
            {
                ["resolved"] = t.Resolved, ["outdated"] = t.Outdated, ["commit"] = root?.Commit, ["path"] = path, ["side"] = side, ["line"] = line, ["review"] = reviewState,
                ["from"] = root?.StartLine is { } begins ? $"{root.StartSide ?? side}:{begins.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : null,
                ["asked"] = new JsonArray([.. asked.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["body"] = c.Body.Digest })]),
            });
            var bodies = Canonical.Digest("prFeedback.bodies", new JsonArray([.. found.Select(c => (JsonNode)new JsonObject { ["id"] = c?.Id, ["body"] = c?.Body.Digest })]));
            PrQuoted Of(GitHubReviewComment c) => Quote(PrQuotedFrom.ReviewComment, c.Author, c.Body, AFile(c.Path) ? c.Path : null, c.Line, trusted.Contains(c.Author.Id) ? NotTheirs(c) : null);
            // What is shown of the thread: where it began and how it ended, before anything between.
            var read = found.Where(c => c != null).Select(c => c!).ToList();
            var shown = read.Count <= MaxQuotedPerItem ? read : [read[0], .. read.Skip(read.Count - (MaxQuotedPerItem - 1))];
            return new(new(FeedbackKind.Thread, t.Id, version), author, reviewState, root?.Commit, path, side, line, located, file, group, t.Resolved, t.Outdated, @class, disposition, because,
                new(FeedbackKind.Thread, t.Id, version, t.Resolved, reviewState, bodies, ids.Count, answered), address != null && rootId != null && Numbered(rootId) ? $"{address}#discussion_r{rootId}" : null,
                [.. shown.Select(Of)], [.. asked.Select(Of)], [.. also.Take(MaxQuotedPerItem).Select(Of)], flags)
            {
                Reviewers = [.. asked.Select(c => c.Author.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], More = read.Count - shown.Count,
            };
        }

        // How many of the pieces that could not be made are known to be by someone the person did not name, and are no thread: those take nothing away.
        var malformedByOthers = 0;
        void Add(string kind, string id, GitHubAuthor? by, Func<Piece> make)
        {
            try { pieces.Add(make()); }
            // One piece that can't be made, whatever the cause, is recorded as that, with whose it is where that is known. The others are still sorted. A thread, or a piece
            // of a named reviewer, of LlamaTree itself or of nobody known, leaves the reading not whole (it may hold their later word); a review or a comment of the
            // conversation by anyone else does not: anyone can write one, and that does not stop a named reviewer's request.
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                malformed++;
                var others = kind != FeedbackKind.Thread && by is { Id: not null } && by.Id != GitHubAuthor.Unknown && !trusted.Contains(by.Id) && !bots.Contains(by.Id);
                if (others) malformedByOthers++;
                pieces.Add(Unread(kind, id, others ? by : null));
            }
        }

        foreach (var t in threads.Values)
        {
            foreach (var id in t.CommentIds.Where(id => id != null)) threaded.Add(id);
            // What a cut thread did not list is the thread's own, and no piece beside it.
            if (beyond.GetValueOrDefault(t.Id) is { } rest) foreach (var c in rest) threaded.Add(c.Id);
            Add(FeedbackKind.Thread, t.Id, null, () => Thread(t));
        }

        // ---- comments on lines that are in no thread that was read: kept, and never acted on
        foreach (var c in comments.Values.Where(c => !threaded.Contains(c.Id)))
            Add(FeedbackKind.ReviewComment, c.Id, c.Author, () =>
            {
                var version = Canonical.Digest("prFeedback.reviewComment", new JsonObject { ["body"] = c.Body.Digest, ["commit"] = c.Commit });
                var quoted = Quote(PrQuotedFrom.ReviewComment, c.Author, c.Body, AFile(c.Path) ? c.Path : null, c.Line);
                return new(new(FeedbackKind.ReviewComment, c.Id, version), c.Author, null, c.Commit, AFile(c.Path) ? c.Path : null, null, c.Line is > 0 ? c.Line : null, PrLocated.Unknown, null, null, null, null, PrFeedbackClass.Unknown,
                    bots.Contains(c.Author.Id) ? PrFeedbackDisposition.Suppressed : PrFeedbackDisposition.AskPerson, bots.Contains(c.Author.Id) ? PrFeedbackReason.Self : PrFeedbackReason.Incomplete,
                    new(FeedbackKind.ReviewComment, c.Id, version, null, null, c.Body.Digest, 1, false), address != null && Numbered(c.Id) ? $"{address}#discussion_r{c.Id}" : null, [quoted], [], [], []);
            });

        // ---- reviews: the verdict, and the review's own words
        foreach (var r in reviews.Values)
            Add(FeedbackKind.Review, r.Id, r.Author, () =>
            {
                var words = r.Body.Text.Length > 0;
                // The same reviewer's later verdict is the one that stands. A review that only comments changes no verdict.
                var later = r.Author.Id != GitHubAuthor.Unknown && r.SubmittedAt is { } at && reviews.Values.Any(x => x.Author.Id == r.Author.Id && x.SubmittedAt > at
                    && x.State is PrReviewState.Approved or PrReviewState.ChangesRequested or PrReviewState.Dismissed);
                var @class = r.State switch
                {
                    PrReviewState.Approved => PrFeedbackClass.Acknowledgement,
                    PrReviewState.ChangesRequested => words && Asks(r.Body) ? PrFeedbackClass.Question : PrFeedbackClass.RequestedChange,
                    PrReviewState.Commented or PrReviewState.Dismissed or PrReviewState.Pending => PrFeedbackClass.General,
                    _ => PrFeedbackClass.Unknown,
                };
                var credential = trusted.Contains(r.Author.Id) && words && PrShown.Credential(r.Body.Text, r.Body.Cut) != false;
                IReadOnlyList<string> flags = trusted.Contains(r.Author.Id) ? PrMention.In(r.Body.Text, credential) : [];
                var notTheirs = trusted.Contains(r.Author.Id) ? NotTheirsOf(FeedbackKind.Review, r.Id) : null;
                var (disposition, because) = bots.Contains(r.Author.Id) ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.Self)
                    : r.State == PrReviewState.Dismissed ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.Dismissed)
                    : r.State == PrReviewState.Pending ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.PendingReview)
                    : later && r.State is PrReviewState.Approved or PrReviewState.ChangesRequested ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.SupersededByLaterReview)
                    : @class == PrFeedbackClass.Unknown ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.UnknownState)
                    : @class == PrFeedbackClass.Acknowledgement ? (PrFeedbackDisposition.Informational, PrFeedbackReason.Acknowledgement)
                    : !words ? (PrFeedbackDisposition.Informational, PrFeedbackReason.VerdictOnly)
                    // Words GitHub says another account last changed, or that are hidden there, are not the named reviewer's request: shown with why, and nobody is asked. The verdict is GitHub's own field and stands.
                    : notTheirs != null ? (PrFeedbackDisposition.Informational, MarkedAs(FeedbackKind.Review, r.Id))
                    : @class == PrFeedbackClass.Question ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Question)
                    : @class == PrFeedbackClass.RequestedChange && credential ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.CredentialShape)
                    : @class == PrFeedbackClass.RequestedChange ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.NoLocation)
                    : (PrFeedbackDisposition.Informational, PrFeedbackReason.General);
                var version = Canonical.Digest("prFeedback.review", new JsonObject { ["state"] = r.State, ["commit"] = r.Commit, ["body"] = r.Body.Digest });
                IReadOnlyList<PrQuoted> quoted = words ? [Quote(PrQuotedFrom.Review, r.Author, r.Body, note: notTheirs)] : [];
                return new(new(FeedbackKind.Review, r.Id, version), r.Author, r.State, r.Commit, null, null, null, PrLocated.None, null, null, null, null, @class, disposition, because,
                    new(FeedbackKind.Review, r.Id, version, null, r.State, r.Body.Digest, 1, false), address != null && Numbered(r.Id) ? $"{address}#pullrequestreview-{r.Id}" : null, quoted, [], [], flags);
            });

        // ---- the conversation: shown, and by default no request
        foreach (var c in conversation.Values)
            Add(FeedbackKind.Comment, c.Id, c.Author, () =>
            {
                var version = Canonical.Digest("prFeedback.comment", new JsonObject { ["body"] = c.Body.Digest, ["updatedAt"] = c.UpdatedAt is { } at ? FactRules.Time(at) : null });
                var self = bots.Contains(c.Author.Id) || ask.OwnReplies?.Contains(FeedbackKind.Comment + "\n" + c.Id) == true;
                var notTheirs = trusted.Contains(c.Author.Id) ? NotTheirsOf(FeedbackKind.Comment, c.Id) : null;
                return new(new(FeedbackKind.Comment, c.Id, version), c.Author, null, null, null, null, null, PrLocated.None, null, null, null, null, PrFeedbackClass.General,
                    self ? PrFeedbackDisposition.Suppressed : PrFeedbackDisposition.Informational, self ? PrFeedbackReason.Self : notTheirs != null ? MarkedAs(FeedbackKind.Comment, c.Id) : PrFeedbackReason.General,
                    new(FeedbackKind.Comment, c.Id, version, null, null, c.Body.Digest, 1, false), address != null && Numbered(c.Id) ? $"{address}#issuecomment-{c.Id}" : null, [Quote(PrQuotedFrom.Comment, c.Author, c.Body, note: notTheirs)], [], [], []);
            });

        static IOrderedEnumerable<Piece> InOrder(IEnumerable<Piece> all) => all.OrderBy(p => p.Ref.Kind, StringComparer.Ordinal).ThenBy(p => p.Ref.Id.Length).ThenBy(p => p.Ref.Id, StringComparer.Ordinal);
        pieces = [.. InOrder(pieces)];

        // ---- a reading with a piece that can't be read, or with more pieces of the named reviewers than are listed, is not whole: nothing is drafted from it.
        // What others wrote is listed after, as far as there is room, and by itself takes nothing away: anyone can comment, and that does not stop a named reviewer's request.
        bool Named1(Piece p) => trusted.Contains(p.Author.Id) || bots.Contains(p.Author.Id) || p.Asked.Count > 0 || p.Reason == PrFeedbackReason.Malformed && p.Author.Id == GitHubAuthor.Unknown;
        var byNamed = pieces.Count(Named1);
        var more = Math.Max(0, pieces.Count - MaxItems);
        var moreByOthers = Math.Min(more, pieces.Count - byNamed);
        if (malformed > malformedByOthers || more > moreByOthers)
        {
            (complete, requestsRead) = (false, false);
            pieces = [.. pieces.Select(p => p.Disposition == PrFeedbackDisposition.Propose ? p with { Disposition = PrFeedbackDisposition.AskPerson, Reason = PrFeedbackReason.Incomplete } : p)];
        }

        // ---- requests in one run of changed lines by more than one reviewer: one question for the lead, and no task
        // One piece of work is what is in one run of changed lines, and what a comment on several lines brings together with it.
        // Where the hunks of a file are not numbered, its old lines and its new lines cannot be told to be of different hunks: requests on both sides of it are one place.
        var proposing = pieces.Where(p => p.Disposition == PrFeedbackDisposition.Propose).ToList();
        var marks = proposing.SelectMany(p => p.Group!.Split('\t')).Where(g => g.Contains("\n" + Unnumbered, StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var bothSides = marks.Select(m => m[..m.IndexOf('\n')]).Where(f => marks.Contains($"{f}\n{Unnumbered}LEFT") && marks.Contains($"{f}\n{Unnumbered}RIGHT")).ToHashSet(StringComparer.Ordinal);
        var joined = new List<(HashSet<string> Runs, List<Piece> Of)>();
        foreach (var p in proposing)
        {
            var (reached, of) = (p.Group!.Split('\t').Select(g => !g.Contains("\n" + Unnumbered, StringComparison.Ordinal) ? g : bothSides.Contains(g[..g.IndexOf('\n')]) ? g[..g.IndexOf('\n')] + "\n" + Unnumbered : null)
                .Where(g => g != null).Select(g => g!).ToHashSet(StringComparer.Ordinal), new List<Piece> { p });
            foreach (var g in joined.Where(g => g.Runs.Overlaps(reached)).ToList())
            {
                reached.UnionWith(g.Runs);
                of.AddRange(g.Of);
                joined.Remove(g);
            }
            joined.Add((reached, of));
        }
        // ---- a named reviewer's thread in the same run of changed lines that is held back for a person, for whatever reason: what it says is not weighed here, and may be the
        // opposite of what would be proposed beside it. Where its comments were not all read, whoever wrote the rest is not known, and it stops every proposal there; held
        // for another reason it stops those of another reviewer than its own. They go to a person together. A thread nobody named began, and one that is suppressed, stops nothing.
        static string[] Runs(Piece p) => p.Group!.Split('\t');
        static bool Mark(string run) => run.Contains("\n" + Unnumbered, StringComparison.Ordinal);
        // The same hunk by its number, or the same lines of one side; and where the hunks of a file are not numbered, its two sides are one place (the mark of a side by itself is no place).
        static bool SamePlace(Piece a, Piece b) => Runs(a).Any(x => Runs(b).Any(y => Mark(x) ? Mark(y) && x != y && x[..x.IndexOf('\n')] == y[..y.IndexOf('\n')] : x == y));
        var held = pieces.Where(p => p.Ref.Kind == FeedbackKind.Thread && p.Disposition == PrFeedbackDisposition.AskPerson && p.Group != null && trusted.Contains(p.Author.Id)).ToList();
        var stopped = joined.Where(g => held.Any(x => g.Of.Any(p => SamePlace(x, p))
            && (x.Reason == PrFeedbackReason.Incomplete || g.Of.SelectMany(p => p.Reviewers.Append(p.Author.Id)).Concat(x.Reviewers).Append(x.Author.Id).Distinct(StringComparer.Ordinal).Count() > 1))).ToList();
        var beside1 = stopped.SelectMany(g => g.Of).Select(p => p.Ref).ToHashSet();
        foreach (var g in stopped) joined.Remove(g);
        pieces = [.. pieces.Select(p => beside1.Contains(p.Ref) ? p with { Disposition = PrFeedbackDisposition.AskPerson, Reason = PrFeedbackReason.Incomplete } : p)];
        var groups = joined.OrderBy(g => g.Runs.Min(StringComparer.Ordinal), StringComparer.Ordinal).Select(g => InOrder(g.Of).ToList()).ToList();
        // Every named reviewer whose words are in a group: whoever began each thread, and whoever of them wrote on it after.
        static IReadOnlyList<string> By(List<Piece> g) => [.. g.SelectMany(p => p.Reviewers.Append(p.Author.Id)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        var opposed = groups.Where(g => By(g).Count > 1).ToList();
        // More of one reviewer's words than a proposal carries: a thread with more comments of theirs than one piece carries, or more threads than a proposal carries the latest words of.
        // Their latest word may take back their first, which is not read out of words here: all of it goes to the lead, counted, and none of it to a writer.
        var lengthy = groups.Except(opposed).Where(g => g.Count > MaxQuoted || g.Any(p => p.Asked.Count > MaxQuotedPerItem)).ToList();
        var against = opposed.SelectMany(g => g).Select(p => p.Ref).ToHashSet();
        var beyond1 = lengthy.SelectMany(g => g).Select(p => p.Ref).ToHashSet();
        pieces = [.. pieces.Select(p => against.Contains(p.Ref) ? p with { Disposition = PrFeedbackDisposition.AskLead, Reason = PrFeedbackReason.Contradiction }
            : beyond1.Contains(p.Ref) ? p with { Disposition = PrFeedbackDisposition.AskLead, Reason = PrFeedbackReason.LongThread } : p)];

        // ---- how each differs from when it was last seen
        var previous = ask.Previous?.Where(p => p is { Kind: not null, Id: not null, Version: not null }).GroupBy(p => p.Kind + "\n" + p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        string Change(Piece p)
        {
            if (previous?.GetValueOrDefault(p.Ref.Kind + "\n" + p.Ref.Id) is not { } before) return PrFeedbackChange.New;
            return p.Seen.Answered && !before.Answered ? PrFeedbackChange.Answered
                // The request is as it was. If the thread is not, someone who is not a named reviewer wrote on it.
                : before.Version == p.Ref.Version ? before.Bodies == p.Seen.Bodies ? PrFeedbackChange.Unchanged : PrFeedbackChange.RepliedByOther
                : before.Resolved != true && p.Resolved == true ? PrFeedbackChange.Resolved
                : before.Resolved == true && p.Resolved == false ? PrFeedbackChange.Reopened
                : p.ReviewState == PrReviewState.Dismissed && before.State != PrReviewState.Dismissed ? PrFeedbackChange.Dismissed
                : before.Bodies != p.Seen.Bodies ? p.Seen.Comments > before.Comments ? PrFeedbackChange.Replied : PrFeedbackChange.Edited
                : PrFeedbackChange.Moved;
        }
        string Identity(FeedbackRef f) => Canonical.Digest("prFeedback.identity", new JsonObject { ["link"] = s.Link, ["kind"] = f.Kind, ["id"] = f.Id });
        // What is listed: what something is to be done about first, then the rest, each in the one order.
        var listed = InOrder(pieces.OrderBy(p => Named1(p) ? 0 : 1).ThenBy(p => Rank(p.Disposition)).ThenBy(p => p.Ref.Kind, StringComparer.Ordinal).ThenBy(p => p.Ref.Id.Length).ThenBy(p => p.Ref.Id, StringComparer.Ordinal).Take(MaxItems));
        var items = listed.Select(p => new PrFeedbackItem(p.Ref, p.Author.Id, PrShown.Name(p.Author.Login), trusted.Contains(p.Author.Id), p.ReviewState, p.Commit, p.Commit == null ? null : p.Commit == head, p.Path, p.Side, p.Line, p.Located, p.File,
            p.Resolved, p.Outdated, p.Class, p.Disposition, p.Reason, WhyOf(p.Reason), Change(p), p.Seen, p.Source, p.Quoted) { Mentions = p.Flags, Identity = Identity(p.Ref), NamedComments = p.Asked.Count, QuotedMore = p.More }).ToList();
        bool WasRead(string kind) => kind switch
        {
            FeedbackKind.Review => Whole(PrSource.Reviews),
            FeedbackKind.Comment => Whole(PrSource.Conversation),
            _ => Whole(PrSource.Threads) && Whole(PrSource.ReviewComments),
        };
        var now = pieces.Select(p => p.Ref.Kind + "\n" + p.Ref.Id).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<PrFeedbackGone> gone = previous == null ? [] :
        [
            .. previous.Where(p => !now.Contains(p.Key)).Select(p => p.Value).OrderBy(p => p.Kind, StringComparer.Ordinal).ThenBy(p => p.Id.Length).ThenBy(p => p.Id, StringComparer.Ordinal)
                .Select(p => new PrFeedbackGone(p.Kind, p.Id, p.Version, WasRead(p.Kind) && malformed == 0 ? PrFeedbackChange.Deleted : PrFeedbackChange.Unseen)),
        ];

        // ---- drafts and questions: only of a reading to go by
        var proposals = new List<PrTaskProposal>();
        var requests = new List<PrDecisionRequest>();
        if (state == PrFeedbackState.Current)
        {
            var known = (ask.Known ?? []).Where(k => k != null).ToHashSet(StringComparer.Ordinal);
            static JsonArray Refs(IEnumerable<FeedbackRef> refs) => new([.. refs.Select(f => (JsonNode)new JsonObject { ["kind"] = f.Kind, ["id"] = f.Id, ["version"] = f.Version })]);
            var fingerprint = s.Fingerprint;
            foreach (var group in groups.Except(opposed).Except(lengthy))
            {
                // What is carried of what was asked: the latest word of every thread first (they all fit: there are no more threads than are carried), then where each began,
                // then what is between, as far as there is room; shown in the order it was written, thread by thread. What is not carried is counted and said.
                var words = group.SelectMany((p, piece) => p.Asked.Select((q, at) => (Piece: piece, At: at, Quote: q, Rank: at == p.Asked.Count - 1 ? 0 : at == 0 ? 1 : 2))).ToList();
                var carried = words.OrderBy(w => w.Rank).ThenBy(w => w.Piece).ThenBy(w => w.At).Take(MaxQuoted).OrderBy(w => w.Piece).ThenBy(w => w.At).Select(w => w.Quote).ToList();
                var notCarried = words.Count - carried.Count;
                var beside = new List<string>();
                if (s.Draft) beside.Add("The pull request is a draft: whether anything is done for a draft is for whoever takes this up to decide.");
                if (notCarried > 0) beside.Add($"{notCarried.ToString(System.Globalization.CultureInfo.InvariantCulture)} of the comments the reviewers you named wrote on these threads are not carried here (the latest of each thread is, then the first, then those between as far as there is room). They are on GitHub, where the sources lead.");
                var key = Canonical.Digest("prTaskProposal", new JsonObject { ["link"] = s.Link, ["head"] = head, ["base"] = s.Base, ["feedback"] = Refs(group.Select(p => p.Ref)) });
                IReadOnlyList<string> members = [.. group.Select(p => Identity(p.Ref))];
                var permitted = group.Select(p => p.File!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                proposals.Add(new(key, s.Link, head, s.Base, fingerprint, [.. group.Select(p => p.Ref)], By(group),
                    permitted, exclusions, [.. group.Select(p => p.Source).OfType<string>().Take(MaxQuoted)],
                    carried, [PrProposalNeeds.ObservableChange, PrProposalNeeds.AcceptanceCriteria], !known.Contains(key))
                {
                    Identity = Canonical.Digest("prTaskProposal.identity", new JsonObject { ["link"] = s.Link, ["members"] = FactRules.Set(members.Distinct(StringComparer.Ordinal)) }),
                    Members = members, Carried = members.Any(known.Contains), AlsoSaid = [.. group.SelectMany(p => p.Also).Take(MaxQuoted)],
                    PermittedFilesShown = [.. permitted.Select(PrShown.Name)], Draft = s.Draft, NotCarried = notCarried, Notes = beside,
                });
            }
            PrDecisionRequest Request(string to, string code, IReadOnlyList<FeedbackRef> refs)
            {
                var key = Canonical.Digest("prDecisionRequest", new JsonObject { ["link"] = s.Link, ["head"] = head, ["base"] = s.Base, ["to"] = to, ["reason"] = code, ["feedback"] = Refs(refs) });
                return new(key, to, code, [.. refs.Take(MaxRequestRefs)], WhyOf(code), !known.Contains(key)) { More = Math.Max(0, refs.Count - MaxRequestRefs) };
            }
            // For the lead: who of the named reviewers wrote on it, and how many comments of theirs there are in all, carried or not.
            PrDecisionRequest ForLead(List<Piece> g, string code)
            {
                var (request, count) = (Request(PrDecisionRequest.Lead, code, [.. g.Select(p => p.Ref)]), g.Sum(p => p.Asked.Count));
                return request with { Authors = By(g), Comments = count, Why = $"{request.Why} The reviewers you named wrote {count.ToString(System.Globalization.CultureInfo.InvariantCulture)} comments on it in all, and what is shown here of each thread is where it began and how it ended." };
            }
            requests.AddRange(opposed.Select(g => ForLead(g, PrFeedbackReason.Contradiction)));
            requests.AddRange(lengthy.Select(g => ForLead(g, PrFeedbackReason.LongThread)));
            var person = pieces.Where(p => p.Disposition == PrFeedbackDisposition.AskPerson).ToList();
            // What is about the reading is asked once, with the pieces it is about; what is about one piece is asked of that piece.
            requests.AddRange(person.Where(p => Conditions.Contains(p.Reason)).GroupBy(p => p.Reason, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => Request(PrDecisionRequest.Person, g.Key, [.. g.Select(p => p.Ref)])));
            // The named reviewers' first: what others wrote is asked about after, as far as there is room.
            requests.AddRange(person.Where(p => !Conditions.Contains(p.Reason)).OrderBy(p => Named1(p) ? 0 : 1).Select(p => Request(PrDecisionRequest.Person, p.Reason, [p.Ref])));
        }
        // The description: what whoever opened the pull request wrote of it. Quoted beside, flagged like a comment, and nothing is made of it.
        var description = o.Pull.Body is { Text: not null, Digest: not null } said ? said : null;
        if (moreByOthers > 0) why += $" {moreByOthers.ToString(System.Globalization.CultureInfo.InvariantCulture)} more pieces by people you did not name are not listed here; nothing a reviewer you named wrote was left out for them.";
        // Whatever goes wrong with it, the description never loses the sorting: it is then left out whole, counted, and labelled as something that may have a credential in it.
        var (describedCredential, described) = (false, (PrQuoted?)null);
        IReadOnlyList<string> describedMentions = [];
        if (description is { Text.Length: > 0 })
            try
            {
                describedCredential = PrShown.Credential(description.Text, description.Cut) != false;
                described = PrQuoted.Of(PrQuotedFrom.Description, description.Text, description.Digest, description.Cut, trusted: false);
                describedMentions = PrMention.In(description.Text, describedCredential);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                (describedCredential, described, describedMentions) = (true, new(PrQuotedFrom.Description, RecordRedaction.Mark, description.Digest, true, Redacted: 1, Trusted: false), [PrMention.Secrets]);
            }
        if (s.Draft) why += " The pull request is a draft.";
        // What is said of each source that was not read whole. Beside a proposal it never says that nothing is proposed: what is proposed was accounted for all the same.
        var proposed = proposals.Count > 0;
        IReadOnlyList<string> notRead = [.. unread.Select(u => $"{u.Source} ({u.Reason ?? u.State}): "
            + (u.Source == PrSource.Conversation ? "comments on no line were not all read; no request is among those, and nothing is held back for it."
                : Later(u) ? "not read whole this time. " + (proposed ? "What is proposed here was accounted for all the same; a request that could not be is held back until it is read again."
                    : "A request whose review, thread or comments could not all be accounted for is not proposed until it is read again.")
                : "not read whole, and reading again will not change that (there is more than one reading reads, or GitHub does not answer it to this account). "
                    + (proposed ? "What is proposed here was accounted for all the same; a request that could not be is held back: what is missing of it could be a named reviewer's later word, so a person has to read it on GitHub."
                        : "A request whose review, thread or comments could not all be accounted for is not proposed: what is missing could be a named reviewer's later word, so a person has to read it on GitHub.")))];
        var heldBack = pieces.Any(p => p.Ref.Kind == FeedbackKind.Thread && p.Disposition == PrFeedbackDisposition.AskPerson && p.Reason == PrFeedbackReason.Incomplete);
        if ((!requestsRead || heldBack) && notRead.Any(x => !x.StartsWith(PrSource.Conversation, StringComparison.Ordinal))) why += (requestsRead ? " Something is held back" : " Nothing is proposed") + ", since not everything a request rests on was read: " + string.Join(" ", notRead.Where(x => !x.StartsWith(PrSource.Conversation, StringComparison.Ordinal)));
        else if (beside1.Count > 0) why += " Something is held back: a thread of a reviewer you named in the same run of changed lines is for a person, and what it says may be the opposite of what would be proposed beside it. They go to a person together.";
        else if (!requestsRead && state == PrFeedbackState.Current && pieces.Any(p => p.Ref.Kind == FeedbackKind.Thread)) why += " Nothing is proposed: a listed thread's first comment is not among what was read, so where that thread is and who began it are not known, or a piece could not be read.";
        return new(state, reason, why, complete, s.Link, head, s.Base, s.Fingerprint, items, [.. proposals.Take(MaxProposals)], [.. requests.Take(MaxRequests)], gone)
        {
            DescriptionRead = description != null, DescriptionMentions = describedMentions, Description = described, Draft = s.Draft,
            MoreItems = more, MoreByOthers = moreByOthers, MoreProposals = Math.Max(0, proposals.Count - MaxProposals), MoreRequests = Math.Max(0, requests.Count - MaxRequests), Malformed = malformed,
            RequestsRead = requestsRead, NotRead = notRead, ReadingAgainHelps = readingAgainHelps,
        };
    }

    // ---------------------------------------------------------------- something chosen earlier

    private static PrFeedbackStanding Unconfirmed(string reason, string why) => new(PrFeedbackState.Unconfirmed, reason, why);

    private static PrFeedbackStanding Superseded(string reason, string why) => new(PrFeedbackState.Superseded, reason, why);

    /// <summary>
    /// How the feedback <paramref name="chosen"/> for a proposal or a repair of <paramref name="head"/> and
    /// <paramref name="base"/> stands against <paramref name="now"/>: current only when the head and base are the
    /// same, the reading is one to go by, every piece is there in the very version that was chosen, every piece
    /// would still be proposed now, and nothing else has joined it in its place. A piece is found by GitHub's id for
    /// it, whatever it says now. An edit or a reply by a named reviewer, a resolution, a dismissal, LlamaTree's own
    /// answer, a deletion, other feedback joining it, a pushed head or a moved base supersedes it; one that is as it
    /// was and would not be proposed now (its reviewer no longer named, its file no longer in scope, another
    /// reviewer asking for the same lines, a reading that is not whole) is
    /// <see cref="PrFeedbackState.NoLongerProposable"/>, with the piece's present reason; what can't be told from
    /// this reading is unconfirmed, and so is what this sorting does not list (a piece or a proposal beyond its
    /// bounds: <see cref="PrFeedbackReason.NotListed"/>). None of those is current. Only reviews, threads and comments are looked for: a
    /// check that was chosen is not this function's to say anything of.
    /// </summary>
    public static PrFeedbackStanding Standing(IReadOnlyList<FeedbackRef> chosen, string head, string @base, PrFeedbackSorted now)
    {
        try
        {
            var mine = chosen?.Where(f => f != null && Kinds.Contains(f.Kind)).OrderBy(f => f.Kind, StringComparer.Ordinal).ThenBy(f => f.Id, StringComparer.Ordinal).ToList();
            if (mine == null || now == null || mine.Count == 0 || chosen!.Any(f => f == null)) return Unconfirmed(PrFeedbackReason.Incomplete, "There is nothing to hold it against: no feedback was chosen, or nothing was read.");
            if (now.Head != null && now.Head != head) return Superseded(PrFeedbackReason.HeadMoved, "The pull request's branch is at another commit than it was chosen for.");
            if (now.Base != null && now.Base != @base) return Superseded(PrFeedbackReason.BaseMoved, "The branch the pull request is into is at another commit than it was chosen for.");
            if (now.Reason == PrChecksReason.Merged) return Superseded(PrFeedbackReason.Merged, "The pull request was merged.");
            if (now.Reason == PrChecksReason.Closed) return Superseded(PrFeedbackReason.Closed, "The pull request was closed.");
            if (now.State != PrFeedbackState.Current) return Unconfirmed(PrFeedbackReason.NotCurrent, "Whether it is still as it was chosen isn't known: the pull request has not been read as it is now.");
            bool Mine(FeedbackRef f) => mine.Any(m => m.Kind == f.Kind && m.Id == f.Id);
            PrFeedbackStanding? unseen = null, notNow = null;
            foreach (var f in mine)
            {
                var item = now.Items.FirstOrDefault(i => i.Ref.Kind == f.Kind && i.Ref.Id == f.Id);
                // Not among what is listed, where not everything is listed: this sorting does not say how it stands.
                if (item == null && now.MoreItems > 0) unseen ??= Unconfirmed(PrFeedbackReason.NotListed, "A piece of the feedback it was chosen for is not among the pieces this sorting lists: there are more than it lists.");
                else if (item == null && now.Complete) return Superseded(PrFeedbackReason.Deleted, "A piece of the feedback it was chosen for is no longer there.");
                else if (item == null) unseen ??= Unconfirmed(PrFeedbackReason.Incomplete, "A piece of the feedback it was chosen for was not among what was read, and not everything was read.");
                else if (item.Disposition == PrFeedbackDisposition.Suppressed) return Superseded(item.Reason, "The feedback it was chosen for has changed since. " + item.Why);
                // The version is made of what the named reviewers wrote: with its author no longer one of them it is another, and nobody edited anything.
                else if (item.Reason == PrFeedbackReason.UntrustedAuthor) notNow ??= new(PrFeedbackState.NoLongerProposable, item.Reason, "The feedback it was chosen for would not be proposed now. " + item.Why);
                else if (item.Ref.Version != f.Version) return Superseded(PrFeedbackReason.Edited, "The feedback it was chosen for was edited or added to since by a reviewer you named.");
                // As it was, and not something that would be proposed now.
                else if (item.Disposition != PrFeedbackDisposition.Propose) notNow ??= new(PrFeedbackState.NoLongerProposable, item.Reason, "The feedback it was chosen for is as it was, and would not be proposed now. " + item.Why);
            }
            if (notNow != null) return notNow;
            if (now.Proposals.Any(p => p.Feedback.Any(Mine) && !p.Feedback.All(Mine)))
                return Superseded(PrFeedbackReason.Regrouped, "Other feedback has since joined what it was chosen for in the same place: it is no longer the whole of the request.");
            if (unseen != null) return unseen;
            // Every piece would be proposed, and the proposal they would be in is beyond the ones listed: it is not said to be current by a sorting that does not show it.
            if (now.MoreProposals > 0 && !now.Proposals.Any(p => p.Feedback.Any(Mine)))
                return Unconfirmed(PrFeedbackReason.NotListed, "The proposal it would be in is not among the ones this sorting lists: there are more than it lists.");
            return new(PrFeedbackState.Current, null, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Unconfirmed(PrFeedbackReason.Incomplete, "What was handed over is not of the shape that is read.");
        }
    }

    /// <summary>How the feedback a repair was agreed for stands against <paramref name="now"/>.</summary>
    public static PrFeedbackStanding Standing(RepairIntent intent, PrFeedbackSorted now) =>
        intent == null ? Unconfirmed(PrFeedbackReason.Incomplete, "There is no repair to hold against it.") : Standing(intent.Feedback, intent.Head, intent.Base, now);
}
