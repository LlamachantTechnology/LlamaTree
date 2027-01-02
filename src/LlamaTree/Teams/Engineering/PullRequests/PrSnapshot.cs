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
    /// <summary>
    /// What the host itself requires before a merge (branch protection, rules), read from the host. Often it can't be
    /// read with the access there is; that leaves what the host requires unknown, and takes nothing from how whole
    /// the reading of everything else is.
    /// </summary>
    public const string Policy = "policy";
    /// <summary>
    /// The list of checks the project itself expects to see pass, kept in the project's settings here and not read
    /// from the host: complete when there is one and it was read, with its digest in <see cref="PrSnapshot.ProjectList"/>.
    /// It says what the project holds a pull request to. It never says what the host requires for a merge.
    /// </summary>
    public const string ProjectList = "projectList";

    /// <summary>What happened on the pull request, as the host reports it: a snapshot is complete when each of these was read whole.</summary>
    public static readonly IReadOnlyList<string> Observed = [Pull, Checks, Statuses, Actions, Reviews, ReviewComments, Conversation, Threads];
    /// <summary>Every source: what was observed, and the two places a list of what is required can come from.</summary>
    public static readonly IReadOnlyList<string> All = [.. Observed, Policy, ProjectList];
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

/// <summary>Where what a pull request is held to comes from.</summary>
internal static class PrRequirements
{
    /// <summary>The host's own rules were read whole (<see cref="PrSource.Policy"/>).</summary>
    public const string HostRules = "hostRules";
    /// <summary>The host's rules aren't known, and the project keeps a list of its own (<see cref="PrSource.ProjectList"/>): enough to say whether what the project expects passed, never whether the host would let it merge.</summary>
    public const string ProjectList = "projectList";
    /// <summary>Neither is known: nothing says which checks are required, so nothing here can be called passing.</summary>
    public const string Unknown = "unknown";
}

/// <summary>Whether a snapshot holds everything that was to be observed (<see cref="PrSource.Observed"/>).</summary>
internal static class PrCompleteness
{
    /// <summary>Every observed source was read whole.</summary>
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
    /// <summary>It never began: the host could not start it (a workflow file that can't be read, for one). Not a pass, and not a failure of what was to be checked.</summary>
    public const string StartupFailure = "startupFailure";
    /// <summary>A word of the host's that this LlamaTree doesn't know. Never taken for <see cref="Success"/>.</summary>
    public const string Unknown = "unknown";
    public static readonly IReadOnlyList<string> All = [Success, Failure, Neutral, Cancelled, Skipped, TimedOut, ActionRequired, Stale, Error, StartupFailure, Unknown];
}

/// <summary>How far one source was read, and why not further.</summary>
/// <param name="Source">A <see cref="PrSource"/>.</param>
/// <param name="State">A <see cref="PrSourceState"/>.</param>
/// <param name="Reason">For anything short of complete, a short code for why that stays the same from one reading to the next ("pageLimit", "http403"); null where there is none. Part of the fingerprint.</param>
/// <param name="Why">The same for a person, in words, as the host or the reader put it; null where nothing is. Not part of the fingerprint: the same facts worded differently are the same snapshot.</param>
internal sealed record PrSourceStatus(string Source, string State, string? Reason, string? Why);

/// <summary>The merge of the head into the base that the host made to test: its own commit, never the head, and never something to publish.</summary>
/// <param name="Parents">Its parents in git's order: which is first is part of what the merge is.</param>
internal sealed record PrTestMerge(string Commit, IReadOnlyList<string> Parents);

/// <summary>One review as it stands.</summary>
/// <param name="ReviewId">The host's id for the review.</param>
/// <param name="AuthorId">The host's id for who wrote it: a name can change hands.</param>
/// <param name="State">A <see cref="PrReviewState"/>.</param>
/// <param name="Commit">The commit it was of, in full: an approval of an earlier head says nothing of this one. Null where the host doesn't say (it may not): then which commit it was of is unknown, and it is never taken to be of the head.</param>
internal sealed record PrApproval(string ReviewId, string AuthorId, string State, string? Commit);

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
internal sealed record PrCheck(string Source, string Id, string Producer, string Name, string Commit, string Status, string? Conclusion, string? RunId, int? Attempt)
{
    /// <summary>
    /// The digest of the name exactly as the host gave it (<see cref="DigestOfName"/>), before anything was taken out of it to show it.
    /// <see cref="Name"/> is made fit to show: letters that show as nothing and spaces at its ends are gone from it, so two different
    /// names of the host's can show as one. Whether a check is the one a requirement names is told by this, never by <see cref="Name"/>.
    /// Null when it is not known (a record from before this was kept): then the name is not known to be the host's own, and meets no requirement.
    /// </summary>
    public string? NameDigest { get; init; }

    /// <summary>Whether <see cref="Name"/> is, letter for letter, the name the host gave. False also when that is not known.</summary>
    public bool NameIsExact => NameDigest != null && NameDigest == DigestOfName(Name);

    /// <summary>What a name is known by: "sha256:" and the SHA-256 of its UTF-8, as it is, with nothing taken out or folded.</summary>
    public static string DigestOfName(string? name) => "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name ?? "")));
}

/// <summary>One go at a workflow run. An earlier go is kept beside a later one.</summary>
/// <param name="Event">What started it, in the host's word ("pull_request").</param>
/// <param name="Commit">The commit the host reports the run against, in full.</param>
internal sealed record PrRunAttempt(string RunId, int Attempt, string Workflow, string Event, string Commit, string Status, string? Conclusion)
{
    /// <summary>The host's id for the workflow the run is of, which stays when the workflow is renamed; null when the host named none, or it is not known.</summary>
    public string? WorkflowId { get; init; }

    /// <summary>The run's number among the runs of its workflow, counted up by the host; null when it is not known.</summary>
    public int? RunNumber { get; init; }

    /// <summary>
    /// When this go began, in UTC, as the host says of the go itself (GitHub: <c>run_started_at</c> of the go asked for by its
    /// number); null when it is not known, as of a go kept before this was. Goes at one run are put in order by it.
    /// </summary>
    public DateTime? StartedAt { get; init; }
}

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
/// <param name="Completeness">A <see cref="PrCompleteness"/>: complete exactly when every observed source (<see cref="PrSource.Observed"/>) is there and was read whole. What the host requires being unreadable doesn't make it incomplete; see <see cref="Requirements"/>.</param>
/// <param name="Sequence">Which reading of this link it is, counted up: a reading that arrives late never replaces a later one. Not part of the fingerprint.</param>
/// <param name="FetchedAt">When the reading ended, in UTC. Not part of the fingerprint.</param>
/// <param name="ProjectList">The digest of the project's own list of expected checks as it was held against this reading; null when the project keeps none. There exactly when the source <see cref="PrSource.ProjectList"/> is complete.</param>
internal sealed record PrSnapshot(string Link, string Head, string Base, PrTestMerge? Merge, string Lifecycle, bool Draft, IReadOnlyList<PrSourceStatus> Sources, IReadOnlyList<PrApproval> Approvals,
    IReadOnlyList<PrCheck> Checks, IReadOnlyList<PrRunAttempt> Attempts, IReadOnlyList<PrThread> Threads, string Completeness, long Sequence, DateTime FetchedAt, string? ProjectList = null)
{
    /// <summary>The version of this record that is written, and the newest that is read.</summary>
    public const int Schema = 1;
    /// <summary>What kind of record this is, in its fingerprint.</summary>
    public const string Record = "prSnapshot";

    /// <summary>What <see cref="Completeness"/> has to be for <paramref name="sources"/>.</summary>
    public static string CompletenessOf(IReadOnlyList<PrSourceStatus> sources) =>
        PrSource.Observed.All(s => sources.Any(x => x.Source == s && x.State == PrSourceState.Complete)) ? PrCompleteness.Complete : PrCompleteness.Incomplete;

    /// <summary>
    /// Where what this pull request is held to comes from (a <see cref="PrRequirements"/>): the host's rules where
    /// they were read whole, else the project's own list where it keeps one, else unknown. Only with the host's
    /// rules can anything be said of whether the host would let it merge.
    /// </summary>
    public string Requirements => Sources.Any(s => s is { Source: PrSource.Policy, State: PrSourceState.Complete }) ? PrRequirements.HostRules : ProjectList != null ? PrRequirements.ProjectList : PrRequirements.Unknown;

    /// <summary>
    /// A reading as whoever read the host gathered it, with what follows from it worked out here: whether it is
    /// complete, and (when it is written) its fingerprint. Whether it is whole is for <see cref="Problem"/> to say.
    /// </summary>
    public static PrSnapshot Of(string link, string head, string @base, PrTestMerge? merge, string lifecycle, bool draft, IReadOnlyList<PrSourceStatus> sources, IReadOnlyList<PrApproval> approvals,
        IReadOnlyList<PrCheck> checks, IReadOnlyList<PrRunAttempt> attempts, IReadOnlyList<PrThread> threads, long sequence, DateTime fetchedAt, string? projectList = null) =>
        new(link, head, @base, merge, lifecycle, draft, sources, approvals, checks, attempts, threads, CompletenessOf(sources), sequence, fetchedAt, projectList);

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
            if (Sources.Any(s => !PrSource.All.Contains(s.Source) || !PrSourceState.All.Contains(s.State) || s.Reason != null && !FactRules.Name(s.Reason) || s.Why != null && !FactRules.Words(s.Why))) return "A source, how far it was read or the code for why is not one this version knows.";
            if (ProjectList != null && !Canonical.IsDigest(ProjectList)) return "The project's list is not named by its digest.";
            if (ProjectList != null != Sources.Any(s => s is { Source: PrSource.ProjectList, State: PrSourceState.Complete })) return "The project's list is named by its digest exactly when it is a source that was read whole.";
            if (FactRules.Twice(Sources, s => s.Source) is { } source) return $"The source \"{source}\" is there twice.";
            if (Completeness != CompletenessOf(Sources)) return $"It is called {Completeness}, and its sources say {CompletenessOf(Sources)}: it is complete only when every source was read whole.";
            if (Approvals.Any(a => !FactRules.Id(a.ReviewId) || !FactRules.Id(a.AuthorId) || !PrReviewState.All.Contains(a.State) || a.Commit != null && !GitIds.Full(a.Commit))) return "A review is not known by its id, its author's id, a state and the full commit it was of (or none, where the host doesn't say).";
            if (FactRules.Twice(Approvals, a => a.ReviewId) is { } review) return $"The review {review} is there twice.";
            if (Checks.Any(c => !PrCheckSource.All.Contains(c.Source) || !FactRules.Id(c.Id) || !FactRules.Id(c.Producer) || !FactRules.Words(c.Name) || !GitIds.Full(c.Commit) || !PrCheckStatus.All.Contains(c.Status)
                    || c.RunId == null != (c.Attempt == null) || c.RunId != null && !FactRules.Id(c.RunId) || c.Attempt is <= 0))
                return "A check is not known by where it came from, its id, who made it, its name, the full commit it is reported against and a status.";
            if (Checks.Any(c => !Over(c.Status, c.Conclusion))) return "A check has a conclusion exactly when it is over, and one this version knows.";
            if (Checks.Any(c => c.NameDigest != null && !Canonical.IsDigest(c.NameDigest))) return "What a check's name is known by as the host gave it is not a digest.";
            if (FactRules.Twice(Checks, c => c.Source + "\n" + c.Id) is { } check) return $"The check {check.Replace("\n", " ")} is there twice.";
            if (Attempts.Any(a => !FactRules.Id(a.RunId) || a.Attempt <= 0 || !FactRules.Words(a.Workflow) || !FactRules.Id(a.Event) || !GitIds.Full(a.Commit) || !PrCheckStatus.All.Contains(a.Status) || !Over(a.Status, a.Conclusion)))
                return "A go at a workflow run is not known by its run, its number, its workflow, what started it, the full commit and a status, with a conclusion exactly when it is over.";
            if (Attempts.Any(a => a.WorkflowId != null && !FactRules.Id(a.WorkflowId) || a.RunNumber is <= 0)) return "A go at a workflow run names its workflow by an id and its run by a number above zero, where it names them.";
            if (FactRules.Twice(Attempts, a => a.RunId + "\n" + a.Attempt) is { } attempt) return $"The go {attempt.Replace("\n", " #")} at a workflow run is there twice.";
            if (Threads.Any(t => !FactRules.Id(t.Id) || !FactRules.Id(t.Version))) return "A thread is not known by its id and a version.";
            if (FactRules.Twice(Threads, t => t.Id) is { } thread) return $"The thread {thread} is there twice.";
            if (Sequence < 0) return "The reading's number is below zero.";
            return null;
        }
    }

    /// <summary>What it says, without when: every set in one order. With <paramref name="words"/>, the sentences beside the codes too.</summary>
    private JsonObject Said(bool words) => new()
    {
        ["schema"] = Schema, ["link"] = Link, ["head"] = Head, ["base"] = Base,
        ["merge"] = Merge == null ? null : new JsonObject { ["commit"] = Merge.Commit, ["parents"] = FactRules.Array(Merge.Parents) },
        ["lifecycle"] = Lifecycle, ["draft"] = Draft,
        ["sources"] = new JsonArray([.. Sources.OrderBy(s => s.Source, StringComparer.Ordinal).Select(s =>
        {
            var source = new JsonObject { ["source"] = s.Source, ["state"] = s.State, ["reason"] = s.Reason };
            if (words) source["why"] = s.Why;
            return (JsonNode)source;
        })]),
        ["approvals"] = new JsonArray([.. Approvals.OrderBy(a => a.ReviewId, StringComparer.Ordinal).Select(a => (JsonNode)new JsonObject { ["reviewId"] = a.ReviewId, ["authorId"] = a.AuthorId, ["state"] = a.State, ["commit"] = a.Commit })]),
        // What was added to a check and a go later is written only where it is known, so a record from before reads, and is fingerprinted, as it was.
        ["checks"] = new JsonArray([.. Checks.OrderBy(c => c.Source, StringComparer.Ordinal).ThenBy(c => c.Id, StringComparer.Ordinal).Select(c =>
        {
            var check = new JsonObject
            {
                ["source"] = c.Source, ["id"] = c.Id, ["producer"] = c.Producer, ["name"] = c.Name, ["commit"] = c.Commit, ["status"] = c.Status, ["conclusion"] = c.Conclusion, ["runId"] = c.RunId, ["attempt"] = c.Attempt,
            };
            if (c.NameDigest != null) check["nameDigest"] = c.NameDigest;
            return (JsonNode)check;
        })]),
        ["attempts"] = new JsonArray([.. Attempts.OrderBy(a => a.RunId, StringComparer.Ordinal).ThenBy(a => a.Attempt).Select(a =>
        {
            var go = new JsonObject
            {
                ["runId"] = a.RunId, ["attempt"] = a.Attempt, ["workflow"] = a.Workflow, ["event"] = a.Event, ["commit"] = a.Commit, ["status"] = a.Status, ["conclusion"] = a.Conclusion,
            };
            if (a.WorkflowId != null) go["workflowId"] = a.WorkflowId;
            if (a.RunNumber != null) go["runNumber"] = a.RunNumber;
            if (a.StartedAt is { } began) go["startedAt"] = FactRules.Time(began);
            return (JsonNode)go;
        })]),
        ["threads"] = new JsonArray([.. Threads.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["version"] = t.Version, ["resolved"] = t.Resolved, ["outdated"] = t.Outdated })]),
        ["completeness"] = Completeness, ["projectList"] = ProjectList,
    };

    /// <summary>
    /// What duplicates are found by: a digest of everything it says (<see cref="Canonical.Digest"/>), without
    /// <see cref="Sequence"/> and <see cref="FetchedAt"/>, without the sentence a source gives for why it wasn't read
    /// whole (its code is in), and with every set in one order.
    /// </summary>
    public string Fingerprint => Canonical.Digest(Record, Said(words: false));

    /// <summary>As it is kept: what it says, then which reading it was and when, and its fingerprint, which <see cref="Read"/> holds it to.</summary>
    public JsonObject ToJson()
    {
        var o = Said(words: true);
        o["sequence"] = Sequence;
        o["fetchedAt"] = FactRules.Time(FetchedAt);
        o["fingerprint"] = Fingerprint;
        return o;
    }

    /// <summary>The snapshot kept as <paramref name="json"/>, or why it isn't read: one whose kept fingerprint isn't of what it holds was changed after it was made.</summary>
    public static FactRead<PrSnapshot> Read(string? json) => Read(json, held: true);

    /// <summary>
    /// A reading gathered as JSON that has no fingerprint on it yet, read as strictly as a kept one: what
    /// <see cref="ToJson"/> writes without "fingerprint", and with or without "completeness", which is worked out
    /// (and, where it is written, held to what the sources say). A reading that already carries a fingerprint is not
    /// one to seal, and is refused. <see cref="ToJson"/> of what comes back is the sealed snapshot.
    /// </summary>
    public static FactRead<PrSnapshot> Seal(string? json) => Read(json, held: false);

    private static FactRead<PrSnapshot> Read(string? json, bool held) => FactObject.Read(json, "The pull request snapshot", Schema, o =>
    {
        var link = o.Text("link");
        var (head, @base) = (o.Text("head"), o.Text("base"));
        var merge = o.ObjectOrNull("merge") is { } m ? Whole(m, new PrTestMerge(m.Text("commit"), m.Texts("parents"))) : null;
        var snapshot = new PrSnapshot(link, head, @base, merge, o.Text("lifecycle"), o.Bool("draft"),
            o.List("sources", s => new PrSourceStatus(s.Text("source"), s.Text("state"), s.TextOrNull("reason"), s.TextOrNull("why"))),
            o.List("approvals", a => new PrApproval(a.Text("reviewId"), a.Text("authorId"), a.Text("state"), a.TextOrNull("commit"))),
            o.List("checks", c => new PrCheck(c.Text("source"), c.Text("id"), c.Text("producer"), c.Text("name"), c.Text("commit"), c.Text("status"), c.TextOrNull("conclusion"), c.TextOrNull("runId"), c.IntOrNull("attempt", int.MinValue)) { NameDigest = c.TextIfAny("nameDigest") }),
            o.List("attempts", a => new PrRunAttempt(a.Text("runId"), a.Int("attempt", int.MinValue), a.Text("workflow"), a.Text("event"), a.Text("commit"), a.Text("status"), a.TextOrNull("conclusion")) { WorkflowId = a.TextIfAny("workflowId"), RunNumber = a.IntIfAny("runNumber", int.MinValue), StartedAt = a.TextIfAny("startedAt") != null ? a.Time("startedAt") : null }),
            o.List("threads", t => new PrThread(t.Text("id"), t.Text("version"), t.BoolOrNull("resolved"), t.BoolOrNull("outdated"))),
            held ? o.Text("completeness") : o.TextIfAny("completeness") ?? "", o.Long("sequence"), o.Time("fetchedAt"), o.TextOrNull("projectList"));
        if (snapshot.Completeness.Length == 0) snapshot = snapshot with { Completeness = CompletenessOf(snapshot.Sources) };
        var fingerprint = held ? o.Text("fingerprint") : null;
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
