using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// What reviewers said on a linked pull request, sorted into what may become bounded work: one function of one
/// reading (<see cref="PrSnapshot"/> and <see cref="PrObservation"/>), of what the person set
/// (<see cref="PrFeedbackSettings"/>), of the change's own files and hunks, and of what was seen and made before. It
/// asks GitHub nothing, comes to the same for the same facts in whatever order they are given, and throws nothing.
/// <para>
/// Every review, every thread of comments on a line and every comment of the conversation is kept as one item,
/// known by GitHub's id and a version that changes whenever it does, whatever is done with it. An item goes into a
/// draft task only when all of this holds: it is a thread begun in a review that requests changes; by a reviewer the
/// person named; not LlamaTree's own, not resolved, not outdated, not dismissed, not already answered by LlamaTree,
/// with GitHub's word on whether it is resolved and outdated at hand; on a line that is in a hunk the change has now
/// (the file, the side, the commit and GitHub's own word agree), or in a file the change renamed to exactly one;
/// in a file within the scope the person set and outside what they excluded; from a reading that is current and
/// read all the feedback whole. Anything short of that is shown, asked about or left, with why.
/// </para>
/// <para>
/// The words themselves decide nothing. They are carried as quoted text (<see cref="PrQuoted"/>). Two marks of form
/// are looked at, GitHub's suggestion block and a closing question mark, and either can only make an item something
/// a person is asked about instead of a draft. Two requests by different reviewers for the same lines are not
/// weighed against each other here: they are one question for the lead, and no task.
/// </para>
/// </summary>
internal static class PullRequestFeedback
{
    /// <summary>The most quoted pieces and links one proposal carries, and the most one item carries.</summary>
    public const int MaxQuoted = 10, MaxQuotedPerItem = 3;
    /// <summary>The most pieces, proposals and requests that are listed, and the most pieces one request lists. What is beyond is counted.</summary>
    public const int MaxItems = 1000, MaxProposals = 50, MaxRequests = 50, MaxRequestRefs = 20;

    private static readonly string[] Kinds = [FeedbackKind.Thread, FeedbackKind.Review, FeedbackKind.Comment, FeedbackKind.ReviewComment];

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
        PrFeedbackReason.Answered => "LlamaTree has answered it, and nobody has said anything since.",
        PrFeedbackReason.SupersededByLaterReview => "The same reviewer has reviewed again since.",
        PrFeedbackReason.ResolutionUnknown => "Whether the thread is resolved or outdated isn't known.",
        PrFeedbackReason.UnknownState => "What kind of review it was made in isn't known.",
        PrFeedbackReason.Incomplete => "Not all of the feedback was read, so what else was said about it isn't known.",
        PrFeedbackReason.UntrustedAuthor => "It is by someone who is not one of the reviewers you named.",
        PrFeedbackReason.NoLocation => "It asks for a change and is on no line: which files it is about has to be said.",
        PrFeedbackReason.LocationUnknown => "It is not shown to be on lines the change has now.",
        PrFeedbackReason.AmbiguousMove => "The file it is on was renamed, and more than one file could be the one.",
        PrFeedbackReason.OutOfScope => "It is on a file outside what a task may touch.",
        PrFeedbackReason.Excluded => "It is on a file no task changes for a comment.",
        PrFeedbackReason.Question => "It is a question.",
        PrFeedbackReason.Suggestion => "It is a suggestion, in a review that requests nothing.",
        PrFeedbackReason.Remark => "It is a remark, in a review that requests nothing.",
        PrFeedbackReason.Contradiction => "Different reviewers request a change to the same lines. Which is to be done has to be decided first.",
        PrFeedbackReason.Acknowledgement => "It is an approval.",
        PrFeedbackReason.VerdictOnly => "It is the review itself, with no words of its own: what it asks for is in its comments.",
        _ => "It is a general comment: shown, and no request.",
    };

    private static string Digest(GitHubBody? body) => body?.Digest ?? "none";

    private static bool Asks(GitHubBody body) => !body.Cut && body.Text.TrimEnd().EndsWith('?');

    private static bool Suggests(GitHubBody body) => body.Text.Split('\n').Any(line => line.Trim() == "```suggestion");

    private static bool Numbered(string id) => id.Length is > 0 and <= 20 && id.All(char.IsAsciiDigit);

    private sealed record Piece(FeedbackRef Ref, GitHubAuthor Author, string? ReviewState, string? Commit, string? Path, string? Side, int? Line, string Located, string? File, bool? Resolved, bool? Outdated, string Class,
        string Disposition, string Reason, PrFeedbackSeen Seen, string? Source, IReadOnlyList<PrQuoted> Quoted);

    private static PrFeedbackSorted Work(PrFeedbackAsk? ask)
    {
        if (ask?.Snapshot is not { } s) return Not(PrChecksReason.NoSnapshot, "The pull request has not been read: nothing is known of what was said on it.");
        if (s.Problem != null) return Not(PrChecksReason.SnapshotInvalid, "What was read of the pull request is not a whole snapshot. Nothing is gone by.");
        if (ask.Observation is not { } o || o.Pull?.Pull?.Head?.Sha != s.Head || o.Pull.Pull.Base?.Sha != s.Base)
            return Not(PrChecksReason.ObservationMismatch, "What was said on the pull request is not at hand for the head and base of the snapshot. Nothing is gone by.");
        var head = s.Head;
        bool Whole(string source) => s.Sources.Any(x => x.Source == source && x.State == PrSourceState.Complete);
        var complete = Whole(PrSource.Reviews) && Whole(PrSource.ReviewComments) && Whole(PrSource.Conversation) && Whole(PrSource.Threads);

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
        var (bots, trusted, scope, exclusions) = (Ids(settings?.BotIds), Ids(settings?.TrustedReviewers), Paths(settings?.Scope), Paths(settings?.Exclusions ?? PrFeedbackSettings.DefaultExclusions));
        static bool Within(List<string> set, string path) => set.Any(p => p == path || p.EndsWith('/') && path.StartsWith(p, StringComparison.Ordinal));
        static bool AFile(string? path) => FactRules.Path(path) && !path!.EndsWith('/');

        // ---- the change's own files, gone by only for this very head and base
        var files = ask.Changes is { Files: not null } changes && changes.Head == head && changes.Base == s.Base ? changes.Files.Where(f => f is { Hunks: not null } && AFile(f.Path)).ToList() : null;
        var address = ask.Address is { } a && FactRules.Host(a.Host) && GitHubNames.Owner(a.Owner) && GitHubNames.Repo(a.Repo) && a.Number > 0 ? a.Url : null;

        var reviews = (o.Reviews ?? []).Where(r => r is { Author.Id: not null, Body: not null, State: not null } && FactRules.Id(r.Id)).GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var comments = (o.ReviewComments ?? []).Where(c => c is { Author.Id: not null, Body: not null } && FactRules.Id(c.Id)).GroupBy(c => c.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var pieces = new List<Piece>();

        string Shown(GitHubAuthor author) => GitHubJson.Shown(author.Login, 100) is { Length: > 0 } name ? name : "(no name)";

        // ---- threads of comments on lines
        var threaded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in (o.Threads ?? []).Where(t => t is { CommentIds: not null, Version: not null } && FactRules.Id(t.Id)).GroupBy(t => t.Id, StringComparer.Ordinal).Select(g => g.First()))
        {
            var ids = t.CommentIds.Where(id => id != null).ToList();
            threaded.UnionWith(ids);
            var found = ids.Select(id => comments.GetValueOrDefault(id)).ToList();
            var rootId = t.RootCommentId ?? ids.FirstOrDefault();
            var root = rootId != null ? comments.GetValueOrDefault(rootId) : null;
            var last = found.LastOrDefault(c => c != null);
            var author = root?.Author ?? GitHubAuthor.None;
            var reviewState = root?.ReviewId != null ? reviews.GetValueOrDefault(root.ReviewId)?.State : null;
            var (path, side, line) = (AFile(root?.Path) ? root!.Path : null, root?.Side is "LEFT" or "RIGHT" ? root.Side : null, root?.Line is > 0 ? root.Line : null);
            var self = bots.Contains(author.Id);
            var answered = !self && last != null && bots.Contains(last.Author.Id);
            var @class = root == null ? PrFeedbackClass.Unknown : reviewState switch
            {
                PrReviewState.ChangesRequested => Asks(root.Body) ? PrFeedbackClass.Question : PrFeedbackClass.RequestedChange,
                PrReviewState.Commented or PrReviewState.Approved => Suggests(root.Body) ? PrFeedbackClass.Suggestion : Asks(root.Body) ? PrFeedbackClass.Question : PrFeedbackClass.Remark,
                PrReviewState.Dismissed or PrReviewState.Pending => PrFeedbackClass.Remark,
                _ => PrFeedbackClass.Unknown,
            };

            // Where it is: on a hunk the change has now only when the file, the side, the commit and GitHub's own position all say so.
            var (located, file) = (PrLocated.Unknown, (string?)null);
            if (path == null || side == null || line == null) located = PrLocated.None;
            else if (files != null && root!.Commit == head && root.Position != null)
            {
                var here = files.Where(f => f.Path == path).ToList();
                var renamed = files.Where(f => f.PreviousPath == path).ToList();
                if (here.Count == 1 && here[0].Hunks.Any(h => h != null && h.Side == side && h.Start <= line && line <= h.End)) (located, file) = (PrLocated.Located, path);
                else if (here.Count > 1 || here.Count == 0 && renamed.Count > 1) located = PrLocated.Ambiguous;
                else if (here.Count == 0 && renamed.Count == 1) (located, file) = (PrLocated.Moved, renamed[0].Path);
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
                : located == PrLocated.None ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.NoLocation)
                : located == PrLocated.Ambiguous ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.AmbiguousMove)
                : file == null ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.LocationUnknown)
                : Within(exclusions, file) ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Excluded)
                : !Within(scope, file) ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.OutOfScope)
                : !complete ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Incomplete)
                : (PrFeedbackDisposition.Propose, PrFeedbackReason.InScope);

            var version = Canonical.Digest("prFeedback.thread", new JsonObject
            {
                ["version"] = t.Version, ["resolved"] = t.Resolved, ["outdated"] = t.Outdated, ["commit"] = root?.Commit, ["path"] = path, ["side"] = side, ["line"] = line, ["review"] = reviewState,
            });
            var bodies = Canonical.Digest("prFeedback.bodies", new JsonArray([.. found.Select(c => (JsonNode)Digest(c?.Body))]));
            pieces.Add(new(new(FeedbackKind.Thread, t.Id, version), author, reviewState, root?.Commit, path, side, line, located, file, t.Resolved, t.Outdated, @class, disposition, because,
                new(FeedbackKind.Thread, t.Id, version, t.Resolved, reviewState, bodies, ids.Count, answered), address != null && rootId != null && Numbered(rootId) ? $"{address}#discussion_r{rootId}" : null,
                [.. found.Where(c => c != null).Take(MaxQuotedPerItem).Select(c => PrQuoted.Of(PrQuotedFrom.ReviewComment, c!.Body.Text, c.Body.Digest, c.Body.Cut, AFile(c.Path) ? c.Path : null, c.Line))]));
        }

        // ---- comments on lines that are in no thread that was read: kept, and never acted on
        foreach (var c in comments.Values.Where(c => !threaded.Contains(c.Id)))
        {
            var version = Canonical.Digest("prFeedback.reviewComment", new JsonObject { ["body"] = c.Body.Digest, ["commit"] = c.Commit });
            pieces.Add(new(new(FeedbackKind.ReviewComment, c.Id, version), c.Author, null, c.Commit, AFile(c.Path) ? c.Path : null, null, c.Line is > 0 ? c.Line : null, PrLocated.Unknown, null, null, null, PrFeedbackClass.Unknown,
                bots.Contains(c.Author.Id) ? PrFeedbackDisposition.Suppressed : PrFeedbackDisposition.AskPerson, bots.Contains(c.Author.Id) ? PrFeedbackReason.Self : PrFeedbackReason.Incomplete,
                new(FeedbackKind.ReviewComment, c.Id, version, null, null, c.Body.Digest, 1, false), address != null && Numbered(c.Id) ? $"{address}#discussion_r{c.Id}" : null,
                [PrQuoted.Of(PrQuotedFrom.ReviewComment, c.Body.Text, c.Body.Digest, c.Body.Cut, AFile(c.Path) ? c.Path : null, c.Line)]));
        }

        // ---- reviews: the verdict, and the review's own words
        foreach (var r in reviews.Values)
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
            var (disposition, because) = bots.Contains(r.Author.Id) ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.Self)
                : r.State == PrReviewState.Dismissed ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.Dismissed)
                : r.State == PrReviewState.Pending ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.PendingReview)
                : later && r.State is PrReviewState.Approved or PrReviewState.ChangesRequested ? (PrFeedbackDisposition.Suppressed, PrFeedbackReason.SupersededByLaterReview)
                : @class == PrFeedbackClass.Unknown ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.UnknownState)
                : @class == PrFeedbackClass.Acknowledgement ? (PrFeedbackDisposition.Informational, PrFeedbackReason.Acknowledgement)
                : !words ? (PrFeedbackDisposition.Informational, PrFeedbackReason.VerdictOnly)
                : @class == PrFeedbackClass.Question ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Question)
                : @class == PrFeedbackClass.RequestedChange ? (PrFeedbackDisposition.AskPerson, PrFeedbackReason.NoLocation)
                : (PrFeedbackDisposition.Informational, PrFeedbackReason.General);
            var version = Canonical.Digest("prFeedback.review", new JsonObject { ["state"] = r.State, ["commit"] = r.Commit, ["body"] = r.Body.Digest });
            pieces.Add(new(new(FeedbackKind.Review, r.Id, version), r.Author, r.State, r.Commit, null, null, null, PrLocated.None, null, null, null, @class, disposition, because,
                new(FeedbackKind.Review, r.Id, version, null, r.State, r.Body.Digest, 1, false), address != null && Numbered(r.Id) ? $"{address}#pullrequestreview-{r.Id}" : null,
                words ? [PrQuoted.Of(PrQuotedFrom.Review, r.Body.Text, r.Body.Digest, r.Body.Cut)] : []));
        }

        // ---- the conversation: shown, and by default no request
        foreach (var c in (o.Conversation ?? []).Where(c => c is { Author.Id: not null, Body: not null } && FactRules.Id(c.Id)).GroupBy(c => c.Id, StringComparer.Ordinal).Select(g => g.First()))
        {
            var version = Canonical.Digest("prFeedback.comment", new JsonObject { ["body"] = c.Body.Digest, ["updatedAt"] = c.UpdatedAt is { } at ? FactRules.Time(at) : null });
            var self = bots.Contains(c.Author.Id);
            pieces.Add(new(new(FeedbackKind.Comment, c.Id, version), c.Author, null, null, null, null, null, PrLocated.None, null, null, null, PrFeedbackClass.General,
                self ? PrFeedbackDisposition.Suppressed : PrFeedbackDisposition.Informational, self ? PrFeedbackReason.Self : PrFeedbackReason.General,
                new(FeedbackKind.Comment, c.Id, version, null, null, c.Body.Digest, 1, false), address != null && Numbered(c.Id) ? $"{address}#issuecomment-{c.Id}" : null,
                [PrQuoted.Of(PrQuotedFrom.Comment, c.Body.Text, c.Body.Digest, c.Body.Cut)]));
        }
        pieces = [.. pieces.OrderBy(p => p.Ref.Kind, StringComparer.Ordinal).ThenBy(p => p.Ref.Id.Length).ThenBy(p => p.Ref.Id, StringComparer.Ordinal)];

        // ---- requests for the same lines by different reviewers: one question for the lead, and no task
        var groups = pieces.Where(p => p.Disposition == PrFeedbackDisposition.Propose).GroupBy(p => p.File + "\n" + p.Side + "\n" + p.Line, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.ToList()).ToList();
        var opposed = groups.Where(g => g.Select(p => p.Author.Id).Distinct(StringComparer.Ordinal).Count() > 1).ToList();
        var against = opposed.SelectMany(g => g).Select(p => p.Ref).ToHashSet();
        pieces = [.. pieces.Select(p => against.Contains(p.Ref) ? p with { Disposition = PrFeedbackDisposition.AskLead, Reason = PrFeedbackReason.Contradiction } : p)];

        // ---- how each differs from when it was last seen
        var previous = ask.Previous?.Where(p => p is { Kind: not null, Id: not null, Version: not null }).GroupBy(p => p.Kind + "\n" + p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        string Change(Piece p)
        {
            if (previous?.GetValueOrDefault(p.Ref.Kind + "\n" + p.Ref.Id) is not { } before) return PrFeedbackChange.New;
            return before.Version == p.Ref.Version ? PrFeedbackChange.Unchanged
                : before.Resolved != true && p.Resolved == true ? PrFeedbackChange.Resolved
                : before.Resolved == true && p.Resolved == false ? PrFeedbackChange.Reopened
                : p.ReviewState == PrReviewState.Dismissed && before.State != PrReviewState.Dismissed ? PrFeedbackChange.Dismissed
                : before.Bodies != p.Seen.Bodies ? p.Seen.Comments > before.Comments ? p.Seen.Answered ? PrFeedbackChange.Answered : PrFeedbackChange.Replied : PrFeedbackChange.Edited
                : PrFeedbackChange.Moved;
        }
        var items = pieces.Select(p => new PrFeedbackItem(p.Ref, p.Author.Id, Shown(p.Author), trusted.Contains(p.Author.Id), p.ReviewState, p.Commit, p.Commit == null ? null : p.Commit == head, p.Path, p.Side, p.Line, p.Located, p.File,
            p.Resolved, p.Outdated, p.Class, p.Disposition, p.Reason, WhyOf(p.Reason), Change(p), p.Seen, p.Source, p.Quoted)).ToList();
        bool Read(string kind) => kind switch
        {
            FeedbackKind.Review => Whole(PrSource.Reviews),
            FeedbackKind.Comment => Whole(PrSource.Conversation),
            _ => Whole(PrSource.Threads) && Whole(PrSource.ReviewComments),
        };
        var now = pieces.Select(p => p.Ref.Kind + "\n" + p.Ref.Id).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<PrFeedbackGone> gone = previous == null ? [] :
        [
            .. previous.Where(p => !now.Contains(p.Key)).Select(p => p.Value).OrderBy(p => p.Kind, StringComparer.Ordinal).ThenBy(p => p.Id.Length).ThenBy(p => p.Id, StringComparer.Ordinal)
                .Select(p => new PrFeedbackGone(p.Kind, p.Id, p.Version, Read(p.Kind) ? PrFeedbackChange.Deleted : PrFeedbackChange.Unseen)),
        ];

        // ---- drafts and questions: only of a reading to go by
        var proposals = new List<PrTaskProposal>();
        var requests = new List<PrDecisionRequest>();
        if (state == PrFeedbackState.Current)
        {
            var known = (ask.Known ?? []).Where(k => k != null).ToHashSet(StringComparer.Ordinal);
            static JsonArray Refs(IEnumerable<FeedbackRef> refs) => new([.. refs.Select(f => (JsonNode)new JsonObject { ["kind"] = f.Kind, ["id"] = f.Id, ["version"] = f.Version })]);
            var fingerprint = s.Fingerprint;
            foreach (var group in groups.Except(opposed))
            {
                var key = Canonical.Digest("prTaskProposal", new JsonObject { ["link"] = s.Link, ["head"] = head, ["base"] = s.Base, ["feedback"] = Refs(group.Select(p => p.Ref)) });
                proposals.Add(new(key, s.Link, head, s.Base, fingerprint, [.. group.Select(p => p.Ref)], [.. group.Select(p => p.Author.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                    [.. group.Select(p => p.File!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], exclusions, [.. group.Select(p => p.Source).OfType<string>().Take(MaxQuoted)],
                    [.. group.SelectMany(p => p.Quoted).Take(MaxQuoted)], [PrProposalNeeds.ObservableChange, PrProposalNeeds.AcceptanceCriteria], !known.Contains(key)));
            }
            PrDecisionRequest Request(string to, string code, IReadOnlyList<FeedbackRef> refs)
            {
                var key = Canonical.Digest("prDecisionRequest", new JsonObject { ["link"] = s.Link, ["head"] = head, ["base"] = s.Base, ["to"] = to, ["reason"] = code, ["feedback"] = Refs(refs) });
                return new(key, to, code, refs, WhyOf(code), !known.Contains(key));
            }
            requests.AddRange(opposed.Select(g => Request(PrDecisionRequest.Lead, PrFeedbackReason.Contradiction, [.. g.Select(p => p.Ref)])));
            requests.AddRange(pieces.Where(p => p.Disposition == PrFeedbackDisposition.AskPerson).Select(p => Request(PrDecisionRequest.Person, p.Reason, [p.Ref])));
        }
        return new(state, reason, why, complete, s.Link, head, s.Base, s.Fingerprint, items, proposals, requests, gone);
    }

    // ---------------------------------------------------------------- something chosen earlier

    private static PrFeedbackStanding Unconfirmed(string reason, string why) => new(PrFeedbackState.Unconfirmed, reason, why);

    private static PrFeedbackStanding Superseded(string reason, string why) => new(PrFeedbackState.Superseded, reason, why);

    /// <summary>
    /// How the feedback <paramref name="chosen"/> for a proposal or a repair of <paramref name="head"/> and
    /// <paramref name="base"/> stands against <paramref name="now"/>: current only when the head and base are the
    /// same, the reading is one to go by, and every piece is there in the very version that was chosen. An edit, a
    /// reply, a resolution, a dismissal, a deletion, a pushed head or a moved base supersedes it; what can't be told
    /// from this reading is unconfirmed, which is not current. Only reviews, threads and comments are looked for:
    /// a check that was chosen is not this function's to say anything of.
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
            PrFeedbackStanding? open = null;
            foreach (var f in mine)
            {
                var item = now.Items.FirstOrDefault(i => i.Ref.Kind == f.Kind && i.Ref.Id == f.Id);
                if (item == null && now.Complete) return Superseded(PrFeedbackReason.Deleted, "A piece of the feedback it was chosen for is no longer there.");
                if (item == null) open ??= Unconfirmed(PrFeedbackReason.Incomplete, "A piece of the feedback it was chosen for was not among what was read, and not everything was read.");
                else if (item.Ref.Version != f.Version)
                    return item.Disposition == PrFeedbackDisposition.Suppressed ? Superseded(item.Reason, "The feedback it was chosen for has changed since. " + item.Why)
                        : Superseded(PrFeedbackReason.Edited, "The feedback it was chosen for was edited or added to since.");
            }
            return open ?? new(PrFeedbackState.Current, null, null);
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
