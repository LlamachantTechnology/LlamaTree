using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>Where a pull request is in its life.</summary>
internal static class PrLifecycle
{
    public const string Open = "open", Closed = "closed", Merged = "merged";
    public static readonly IReadOnlyList<string> All = [Open, Closed, Merged];
}

/// <summary>One of the things read from the host to make a snapshot.</summary>
internal static class PrSource
{
    /// <summary>The pull request itself: its head, base and state.</summary>
    public const string Pull = "pull";
    /// <summary>Check runs on its commits.</summary>
    public const string Checks = "checks";
    /// <summary>Commit statuses, which are not checks.</summary>
    public const string Statuses = "statuses";
    /// <summary>Workflow runs, their attempts and jobs.</summary>
    public const string Actions = "actions";
    /// <summary>Reviews and their verdicts.</summary>
    public const string Reviews = "reviews";
    /// <summary>Comments on lines of the change.</summary>
    public const string ReviewComments = "reviewComments";
    /// <summary>The conversation: comments that are on no line.</summary>
    public const string Conversation = "conversation";
    /// <summary>Review threads, with whether each is resolved or outdated.</summary>
    public const string Threads = "threads";
    /// <summary>What the branch requires before a merge.</summary>
    public const string Policy = "policy";

    public static readonly IReadOnlyList<string> All = [Pull, Checks, Statuses, Actions, Reviews, ReviewComments, Conversation, Threads, Policy];
}

/// <summary>How far one source was read. Only <see cref="Complete"/> says that everything there was seen.</summary>
internal static class PrSourceState
{
    /// <summary>All of it was read.</summary>
    public const string Complete = "complete";
    /// <summary>Part was read and there is more (a limit of pages, bytes or time, or one of the host's own).</summary>
    public const string Truncated = "truncated";
    /// <summary>The host refused it with the access there is. Not the same as nothing being there.</summary>
    public const string Denied = "denied";
    /// <summary>The host couldn't be reached.</summary>
    public const string Offline = "offline";
    /// <summary>The host asked to be left alone for a while.</summary>
    public const string RateLimited = "rateLimited";
    /// <summary>The host doesn't have it, or this LlamaTree can't read it there.</summary>
    public const string Unsupported = "unsupported";
    /// <summary>It wasn't asked for in this reading.</summary>
    public const string NotRead = "notRead";

    public static readonly IReadOnlyList<string> All = [Complete, Truncated, Denied, Offline, RateLimited, Unsupported, NotRead];
}

/// <summary>Whether a snapshot holds everything every source had.</summary>
internal static class PrCompleteness
{
    /// <summary>Every source was read whole.</summary>
    public const string Complete = "complete";
    /// <summary>At least one wasn't: what is missing could be a failure, so nothing here shows that everything passed.</summary>
    public const string Incomplete = "incomplete";
}

/// <summary>What a review says, as the host has it.</summary>
internal static class PrReviewState
{
    public const string Approved = "approved", ChangesRequested = "changesRequested", Commented = "commented", Dismissed = "dismissed", Pending = "pending";
    /// <summary>A word of the host's that this LlamaTree doesn't know. Never taken for an approval.</summary>
    public const string Unknown = "unknown";
    public static readonly IReadOnlyList<string> All = [Approved, ChangesRequested, Commented, Dismissed, Pending, Unknown];
}

/// <summary>Whether a check came from a check run or a commit status: two things on the host, kept apart.</summary>
internal static class PrCheckSource
{
    public const string CheckRun = "checkRun", CommitStatus = "commitStatus";
    public static readonly IReadOnlyList<string> All = [CheckRun, CommitStatus];
}

/// <summary>How far a check or a go at a workflow has got.</summary>
internal static class PrCheckStatus
{
    public const string Queued = "queued", InProgress = "inProgress", Completed = "completed";
    /// <summary>Waiting on something outside it (a status that says "pending", a run waiting to be approved).</summary>
    public const string Waiting = "waiting";
    /// <summary>A word of the host's that this LlamaTree doesn't know. Never taken for <see cref="Completed"/>.</summary>
    public const string Unknown = "unknown";
    public static readonly IReadOnlyList<string> All = [Queued, InProgress, Completed, Waiting, Unknown];
}

/// <summary>How a check that is over ended. Each is itself: none of them but <see cref="Success"/> is a pass.</summary>
internal static class PrConclusion
{
    public const string Success = "success", Failure = "failure", Neutral = "neutral", Cancelled = "cancelled", Skipped = "skipped", TimedOut = "timedOut", ActionRequired = "actionRequired", Stale = "stale", Error = "error";
    /// <summary>A word of the host's that this LlamaTree doesn't know. Never taken for <see cref="Success"/>.</summary>
    public const string Unknown = "unknown";
    public static readonly IReadOnlyList<string> All = [Success, Failure, Neutral, Cancelled, Skipped, TimedOut, ActionRequired, Stale, Error, Unknown];
}

/// <summary>How far one source was read, and why not further.</summary>
/// <param name="Source">A <see cref="PrSource"/>.</param>
/// <param name="State">A <see cref="PrSourceState"/>.</param>
/// <param name="Why">For anything short of complete, what is known of why, in words; null where nothing is.</param>
internal sealed record PrSourceStatus(string Source, string State, string? Why);

/// <summary>The merge of the head into the base that the host made to test: its own commit, never the head, and never something to publish.</summary>
/// <param name="Parents">Its parents in git's order: which is first is part of what the merge is.</param>
internal sealed record PrTestMerge(string Commit, IReadOnlyList<string> Parents);

/// <summary>One review as it stands.</summary>
/// <param name="ReviewId">The host's id for the review.</param>
/// <param name="AuthorId">The host's id for who wrote it: a name can change hands.</param>
/// <param name="State">A <see cref="PrReviewState"/>.</param>
/// <param name="Commit">The commit it was of, in full: an approval of an earlier head says nothing of this one.</param>
internal sealed record PrApproval(string ReviewId, string AuthorId, string State, string Commit);

/// <summary>One check as the host reports it. Two jobs called "test" are two checks: the host's id and where it came from tell them apart, never the name.</summary>
/// <param name="Source">A <see cref="PrCheckSource"/>.</param>
/// <param name="Id">The host's id for this check run or status.</param>
/// <param name="Producer">Which app or service made it, by the host's id or slug for it.</param>
/// <param name="Name">What it is called, to show and to hold against what a project expects.</param>
/// <param name="Commit">The commit the host reports it against, in full. Which commit its job really checked out is another matter, and isn't said here.</param>
/// <param name="Status">A <see cref="PrCheckStatus"/>.</param>
/// <param name="Conclusion">A <see cref="PrConclusion"/> once it is over; null until then.</param>
/// <param name="RunId">The workflow run it is a job of; null for one that is part of none.</param>
/// <param name="Attempt">Which go at that run; null with <paramref name="RunId"/>.</param>
internal sealed record PrCheck(string Source, string Id, string Producer, string Name, string Commit, string Status, string? Conclusion, string? RunId, int? Attempt);

/// <summary>One go at a workflow run. An earlier go is kept beside a later one.</summary>
/// <param name="Event">What started it, in the host's word ("pull_request").</param>
/// <param name="Commit">The commit the host reports the run against, in full.</param>
internal sealed record PrRunAttempt(string RunId, int Attempt, string Workflow, string Event, string Commit, string Status, string? Conclusion);

/// <summary>One review thread, as far as it is known.</summary>
/// <param name="Version">What changes whenever the thread does (a digest of its comments as they are): the same version read twice asks for nothing new.</param>
/// <param name="Resolved">Whether it is resolved; null when the host didn't say, which is neither.</param>
/// <param name="Outdated">Whether the lines it is on have changed since; null when the host didn't say.</param>
internal sealed record PrThread(string Id, string Version, bool? Resolved, bool? Outdated);

/// <summary>
/// What the host said of a pull request at one reading, all of it of one head and base. The head, the base and the
/// host's own test merge are three commits, kept apart. Its <see cref="Fingerprint"/> is of what was seen, in one
/// order, and not of when: the same facts read again are the same snapshot, and <see cref="Sequence"/> and
/// <see cref="FetchedAt"/> say which reading is the later one.
/// </summary>
/// <param name="Link">The <see cref="PrLink.Fingerprint"/> of the pull request it is of.</param>
/// <param name="Head">The commit its branch is at, in full.</param>
/// <param name="Base">The commit the branch it is into is at, in full.</param>
/// <param name="Merge">The host's test merge; null where there is none (a conflict, or not made yet).</param>
/// <param name="Lifecycle">A <see cref="PrLifecycle"/>.</param>
/// <param name="Sources">How far each source was read. A set: each <see cref="PrSource"/> at most once.</param>
/// <param name="Approvals">The reviews. A set, by <see cref="PrApproval.ReviewId"/>.</param>
/// <param name="Checks">The checks. A set, by where each came from and its id.</param>
/// <param name="Attempts">The goes at workflow runs. A set, by run and go.</param>
/// <param name="Threads">The review threads. A set, by id.</param>
/// <param name="Completeness">A <see cref="PrCompleteness"/>: complete exactly when every source is there and was read whole.</param>
/// <param name="Sequence">Which reading of this link it is, counted up: a reading that arrives late never replaces a later one. Not part of the fingerprint.</param>
/// <param name="FetchedAt">When the reading ended, in UTC. Not part of the fingerprint.</param>
internal sealed record PrSnapshot(string Link, string Head, string Base, PrTestMerge? Merge, string Lifecycle, bool Draft, IReadOnlyList<PrSourceStatus> Sources, IReadOnlyList<PrApproval> Approvals,
    IReadOnlyList<PrCheck> Checks, IReadOnlyList<PrRunAttempt> Attempts, IReadOnlyList<PrThread> Threads, string Completeness, long Sequence, DateTime FetchedAt)
{
    /// <summary>The version of this record that is written, and the newest that is read.</summary>
    public const int Schema = 1;
    /// <summary>What kind of record this is, in its fingerprint.</summary>
    public const string Record = "prSnapshot";

    /// <summary>What <see cref="Completeness"/> has to be for <paramref name="sources"/>.</summary>
    public static string CompletenessOf(IReadOnlyList<PrSourceStatus> sources) =>
        PrSource.All.All(s => sources.Any(x => x.Source == s && x.State == PrSourceState.Complete)) ? PrCompleteness.Complete : PrCompleteness.Incomplete;

    /// <summary>What keeps this from being a whole snapshot, in words; null when it is one.</summary>
    public string? Problem
    {
        get
        {
            static bool Over(string status, string? conclusion) => status == PrCheckStatus.Completed == (conclusion != null) && (conclusion == null || PrConclusion.All.Contains(conclusion));
            if (!Canonical.IsDigest(Link)) return "The link is not named by its fingerprint.";
            if (!GitIds.Full(Head) || !GitIds.Full(Base)) return "The head and the base are not both full object ids: a short name or a branch is not an identity.";
            if (Merge != null && (!GitIds.Full(Merge.Commit) || Merge.Parents.Count == 0 || Merge.Parents.Any(p => !GitIds.Full(p)))) return "The test merge and its parents are not full object ids.";
            if (!PrLifecycle.All.Contains(Lifecycle)) return $"\"{Lifecycle}\" is not a state a pull request is in.";
            if (Sources.Any(s => !PrSource.All.Contains(s.Source) || !PrSourceState.All.Contains(s.State) || s.Why != null && !FactRules.Words(s.Why))) return "A source or how far it was read is not one this version knows.";
            if (FactRules.Twice(Sources, s => s.Source) is { } source) return $"The source \"{source}\" is there twice.";
            if (Completeness != CompletenessOf(Sources)) return $"It is called {Completeness}, and its sources say {CompletenessOf(Sources)}: it is complete only when every source was read whole.";
            if (Approvals.Any(a => !FactRules.Id(a.ReviewId) || !FactRules.Id(a.AuthorId) || !PrReviewState.All.Contains(a.State) || !GitIds.Full(a.Commit))) return "A review is not known by its id, its author's id, a state and the full commit it was of.";
            if (FactRules.Twice(Approvals, a => a.ReviewId) is { } review) return $"The review {review} is there twice.";
            if (Checks.Any(c => !PrCheckSource.All.Contains(c.Source) || !FactRules.Id(c.Id) || !FactRules.Id(c.Producer) || !FactRules.Words(c.Name) || !GitIds.Full(c.Commit) || !PrCheckStatus.All.Contains(c.Status)
                    || c.RunId == null != (c.Attempt == null) || c.RunId != null && !FactRules.Id(c.RunId) || c.Attempt is <= 0))
                return "A check is not known by where it came from, its id, who made it, its name, the full commit it is reported against and a status.";
            if (Checks.Any(c => !Over(c.Status, c.Conclusion))) return "A check has a conclusion exactly when it is over, and one this version knows.";
            if (FactRules.Twice(Checks, c => c.Source + "\n" + c.Id) is { } check) return $"The check {check.Replace("\n", " ")} is there twice.";
            if (Attempts.Any(a => !FactRules.Id(a.RunId) || a.Attempt <= 0 || !FactRules.Words(a.Workflow) || !FactRules.Id(a.Event) || !GitIds.Full(a.Commit) || !PrCheckStatus.All.Contains(a.Status) || !Over(a.Status, a.Conclusion)))
                return "A go at a workflow run is not known by its run, its number, its workflow, what started it, the full commit and a status, with a conclusion exactly when it is over.";
            if (FactRules.Twice(Attempts, a => a.RunId + "\n" + a.Attempt) is { } attempt) return $"The go {attempt.Replace("\n", " #")} at a workflow run is there twice.";
            if (Threads.Any(t => !FactRules.Id(t.Id) || !FactRules.Id(t.Version))) return "A thread is not known by its id and a version.";
            if (FactRules.Twice(Threads, t => t.Id) is { } thread) return $"The thread {thread} is there twice.";
            if (Sequence < 0) return "The reading's number is below zero.";
            return null;
        }
    }

    /// <summary>What it says, without when: every set in one order.</summary>
    private JsonObject Said() => new()
    {
        ["schema"] = Schema, ["link"] = Link, ["head"] = Head, ["base"] = Base,
        ["merge"] = Merge == null ? null : new JsonObject { ["commit"] = Merge.Commit, ["parents"] = FactRules.Array(Merge.Parents) },
        ["lifecycle"] = Lifecycle, ["draft"] = Draft,
        ["sources"] = new JsonArray([.. Sources.OrderBy(s => s.Source, StringComparer.Ordinal).Select(s => (JsonNode)new JsonObject { ["source"] = s.Source, ["state"] = s.State, ["why"] = s.Why })]),
        ["approvals"] = new JsonArray([.. Approvals.OrderBy(a => a.ReviewId, StringComparer.Ordinal).Select(a => (JsonNode)new JsonObject { ["reviewId"] = a.ReviewId, ["authorId"] = a.AuthorId, ["state"] = a.State, ["commit"] = a.Commit })]),
        ["checks"] = new JsonArray([.. Checks.OrderBy(c => c.Source, StringComparer.Ordinal).ThenBy(c => c.Id, StringComparer.Ordinal).Select(c => (JsonNode)new JsonObject
        {
            ["source"] = c.Source, ["id"] = c.Id, ["producer"] = c.Producer, ["name"] = c.Name, ["commit"] = c.Commit, ["status"] = c.Status, ["conclusion"] = c.Conclusion, ["runId"] = c.RunId, ["attempt"] = c.Attempt,
        })]),
        ["attempts"] = new JsonArray([.. Attempts.OrderBy(a => a.RunId, StringComparer.Ordinal).ThenBy(a => a.Attempt).Select(a => (JsonNode)new JsonObject
        {
            ["runId"] = a.RunId, ["attempt"] = a.Attempt, ["workflow"] = a.Workflow, ["event"] = a.Event, ["commit"] = a.Commit, ["status"] = a.Status, ["conclusion"] = a.Conclusion,
        })]),
        ["threads"] = new JsonArray([.. Threads.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["version"] = t.Version, ["resolved"] = t.Resolved, ["outdated"] = t.Outdated })]),
        ["completeness"] = Completeness,
    };

    /// <summary>
    /// What duplicates are found by: a digest of everything it says (<see cref="Canonical.Digest"/>), without
    /// <see cref="Sequence"/> and <see cref="FetchedAt"/>, and with every set in one order.
    /// </summary>
    public string Fingerprint => Canonical.Digest(Record, Said());

    /// <summary>As it is kept: what it says, then which reading it was and when, and its fingerprint, which <see cref="Read"/> holds it to.</summary>
    public JsonObject ToJson()
    {
        var o = Said();
        o["sequence"] = Sequence;
        o["fetchedAt"] = FactRules.Time(FetchedAt);
        o["fingerprint"] = Fingerprint;
        return o;
    }

    /// <summary>The snapshot kept as <paramref name="json"/>, or why it isn't read: one whose kept fingerprint isn't of what it holds was changed after it was made.</summary>
    public static FactRead<PrSnapshot> Read(string? json) => Read(json, held: true);

    /// <summary>
    /// The fingerprint of what <paramref name="kept"/> holds, whatever fingerprint is written in it: for whoever
    /// gathered a reading as JSON and has yet to put its fingerprint on it. Null when it isn't a whole snapshot otherwise.
    /// </summary>
    public static string? FingerprintOf(JsonObject kept) => Read(kept.ToJsonString(), held: false).Value?.Fingerprint;

    private static FactRead<PrSnapshot> Read(string? json, bool held) => FactObject.Read(json, "The pull request snapshot", Schema, o =>
    {
        var link = o.Text("link");
        var (head, @base) = (o.Text("head"), o.Text("base"));
        var merge = o.ObjectOrNull("merge") is { } m ? Whole(m, new PrTestMerge(m.Text("commit"), m.Texts("parents"))) : null;
        var snapshot = new PrSnapshot(link, head, @base, merge, o.Text("lifecycle"), o.Bool("draft"),
            o.List("sources", s => new PrSourceStatus(s.Text("source"), s.Text("state"), s.TextOrNull("why"))),
            o.List("approvals", a => new PrApproval(a.Text("reviewId"), a.Text("authorId"), a.Text("state"), a.Text("commit"))),
            o.List("checks", c => new PrCheck(c.Text("source"), c.Text("id"), c.Text("producer"), c.Text("name"), c.Text("commit"), c.Text("status"), c.TextOrNull("conclusion"), c.TextOrNull("runId"), c.IntOrNull("attempt", int.MinValue))),
            o.List("attempts", a => new PrRunAttempt(a.Text("runId"), a.Int("attempt", int.MinValue), a.Text("workflow"), a.Text("event"), a.Text("commit"), a.Text("status"), a.TextOrNull("conclusion"))),
            o.List("threads", t => new PrThread(t.Text("id"), t.Text("version"), t.BoolOrNull("resolved"), t.BoolOrNull("outdated"))),
            o.Text("completeness"), o.Long("sequence"), o.Time("fetchedAt"));
        var fingerprint = o.Text("fingerprint");
        o.Done();
        if (snapshot.Problem is { } problem) throw o.NotWhole(problem);
        if (held && fingerprint != snapshot.Fingerprint)
            throw new FactRefused(FactProblem.Fingerprint, $"The pull request snapshot carries the fingerprint {fingerprint}, and what it holds comes to {snapshot.Fingerprint}: it was changed after it was made, and isn't gone by.");
        return snapshot;
    });

    private static T Whole<T>(FactObject o, T value)
    {
        o.Done();
        return value;
    }
}
