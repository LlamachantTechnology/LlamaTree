using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

/// <summary>How much one reading of a pull request takes.</summary>
internal sealed record GitHubReadOptions
{
    /// <summary>The most pages of one list that are followed.</summary>
    public int MaxPages { get; init; } = 10;
    /// <summary>The most requests one reading makes.</summary>
    public int MaxRequests { get; init; } = 200;
    /// <summary>The most one reading reads, all answers together.</summary>
    public long MaxBytes { get; init; } = 16L << 20;
    /// <summary>How long one reading may take.</summary>
    public TimeSpan MaxTime { get; init; } = TimeSpan.FromMinutes(2);
    /// <summary>The most workflow runs whose goes and jobs are read.</summary>
    public int MaxRuns { get; init; } = 20;
    /// <summary>The most goes of one run that are read, the latest first.</summary>
    public int MaxAttemptsPerRun { get; init; } = 3;
    /// <summary>The most failed check runs whose annotations are read, a page each.</summary>
    public int MaxAnnotatedChecks { get; init; } = 10;
    /// <summary>The most of one comment, review or annotation that is kept.</summary>
    public int MaxBody { get; init; } = 4000;
    /// <summary>The most comments of one review thread whose ids are read: the first hundred come with the thread, the rest a hundred at a request.</summary>
    public int MaxThreadComments { get; init; } = 500;
    /// <summary>
    /// What each source but the conversation is sure of, of <see cref="MaxBytes"/>, however much the ones read before it took: the
    /// check runs (with suites and annotations), the statuses, the workflow runs, what the branch requires, the reviews, the comments
    /// on lines and the threads. A source reads past its own only as far as leaves the others theirs. At most a sixteenth of
    /// <see cref="MaxBytes"/> where that is set lower.
    /// </summary>
    public long MinSourceBytes { get; init; } = 1L << 20;
    /// <summary>
    /// The most that is read of the conversation in one reading, beside <see cref="MaxBytes"/> and none of it: what anyone may write
    /// there costs no other source its reading. At most a quarter of <see cref="MaxBytes"/> where that is set lower.
    /// </summary>
    public long MaxConversationBytes { get; init; } = 4L << 20;
    /// <summary>
    /// How long a kept page is gone by on GitHub's word that it has not changed. One read in full longer ago is asked for without its
    /// validator, once, and is new again from then. What it costs: no request more, but an answer in full where "not changed" would
    /// have done, which counts against GitHub's hourly limit and against this reading's bytes: for a pull request of twenty pages,
    /// twenty counted requests an hour.
    /// </summary>
    public TimeSpan MaxKeptAge { get; init; } = TimeSpan.FromMinutes(60);
    /// <summary>Whether GitHub's GraphQL API is asked which review threads are resolved. Without it they are unknown.</summary>
    public bool ReviewThreads { get; init; } = true;
}

/// <summary>What one reading came to.</summary>
internal static class PrReadOutcome
{
    /// <summary>Read, all of one head and base: <see cref="PrReading.Snapshot"/> is there. Whether it is complete is the snapshot's to say.</summary>
    public const string Read = "read";
    /// <summary>The head, the base, the repository or where the pull request is in its life changed while it was read. What was read is of two states mixed, and none of it is kept.</summary>
    public const string Moved = "moved";
    /// <summary>The pull request is closed or merged (<see cref="PrReading.Lifecycle"/>). Nothing more is read of it.</summary>
    public const string Ended = "ended";
    /// <summary>The pull request itself could not be read; <see cref="PrReading.Reason"/> is the <see cref="GitHubStatus"/>.</summary>
    public const string Failed = "failed";
    /// <summary>A later reading was kept before this one ended. This one is not gone by.</summary>
    public const string Late = "late";
    /// <summary>What was read could not be kept in the journal (<see cref="PrReading.Reason"/>: a code of <see cref="IGitHubPageStore"/>), so whether a later reading is there isn't known. It is not gone by.</summary>
    public const string NotKept = "notKept";
}

/// <summary>What to read.</summary>
/// <param name="Address">Where the pull request is asked for, by the names as they are now.</param>
/// <param name="Sequence">Which reading of this link it is: a later one has a higher number.</param>
/// <param name="Head">The head the reading is expected to be of, when one is known (from validating the link just before); null to take what is read.</param>
/// <param name="Project">The project's own list of expected checks, when it keeps one.</param>
internal sealed record PrReadRequest(PrLink Link, PrAddress Address, long Sequence, string? Head = null, string? Base = null, PrProjectList? Project = null);

/// <summary>One reading of a pull request.</summary>
/// <param name="Outcome">A <see cref="PrReadOutcome"/>.</param>
/// <param name="Reason">A short code for why, where it isn't <see cref="PrReadOutcome.Read"/>.</param>
/// <param name="Why">The same for a person, in LlamaTree's own words.</param>
/// <param name="Snapshot">What was read, sealed; there exactly when the outcome is <see cref="PrReadOutcome.Read"/>.</param>
/// <param name="Observation">What was read that a snapshot has no place for; there with <paramref name="Snapshot"/>.</param>
/// <param name="Lifecycle">A <see cref="PrLifecycle"/>, when the pull request was read.</param>
/// <param name="ResetAt">When GitHub says to ask again, when it was asked too often and said.</param>
/// <param name="Requests">How many requests were made.</param>
/// <param name="Unchanged">How many of them GitHub answered with "not changed", and were taken from what was kept.</param>
internal sealed record PrReading(string Outcome, string Reason, string Why, long Sequence, PrSnapshot? Snapshot = null, PrObservation? Observation = null, string? Lifecycle = null, DateTimeOffset? ResetAt = null,
    int Requests = 0, int Unchanged = 0, long Bytes = 0)
{
    /// <summary>Who read (<see cref="GitHubPage.Principal"/>), as far as a request said: whose limit a <see cref="ResetAt"/> is. Null when nothing was sent.</summary>
    public string? Principal { get; init; }

    /// <summary>
    /// The <see cref="GitHubStatus"/> GitHub answered with twice in this reading, after which nothing more was asked but the last look
    /// at the pull request (a refusal with no reason, a failure of its own, "somewhere else", no answer); null when it did not.
    /// </summary>
    public string? StoppedAfter { get; init; }
}

/// <summary>
/// Reads everything of a linked pull request that a snapshot is made of, once: the pull request at the beginning and
/// at the end, and between the two its checks, statuses, workflow runs, reviews, comments, threads and what its
/// branch requires, all of the one head. When the head, the base, the repository or where the pull request is in its
/// life is not the same at the end as at the beginning, or anything read is reported against another commit, the
/// reading is of two states mixed and none of it is kept (<see cref="PrReadOutcome.Moved"/>).
/// <para>
/// A list is followed a page at a time, only to the next page GitHub names that is the same list on the same host,
/// for at most so many pages, requests, bytes and so long; one that wasn't read to its end, or that GitHub itself
/// counts more of than were read, is said to be cut short, and so is one that was refused. A page read before is
/// asked for only unless it changed, and "not changed" is gone by only for the very page that was kept: the same
/// address, the same reader, the validator GitHub gave it, and an answer that is still what its digest says. The
/// last kept page of a list, when it is full, is asked for in full and never unless changed: that it has not changed
/// says nothing of whether a page came after it (the same number of requests, one of them an answer in full where
/// "not changed" would have done).
/// </para>
/// <para>
/// One reading is one reader's: every request after the first is asked as whoever the first was asked as, or not at
/// all, and a reading under which the credential changed or went is of two readers and none of it is kept
/// (<see cref="PrReadOutcome.Moved"/>, "principal").
/// </para>
/// <para>Everything read is someone else's text. It is cut to a length and kept as data; nothing in it is run, followed or put into a sentence of LlamaTree's own.</para>
/// <para>
/// What a reading stops at, all of it said here and none raised without saying (<see cref="GitHubReadOptions"/>): 10 pages of a
/// hundred of one list (a thousand check runs, statuses, runs, reviews, comments on lines, comments of the conversation, threads);
/// 500 comments of one thread; 20 workflow runs, 3 goes of each; the annotations of 10 failed checks, 50 each; 500 required checks;
/// 200 requests and 2 minutes for the whole; one answer of at most what the client reads (2 MiB), and a list whose page of
/// a hundred is larger than that is asked again in pages of 20 and then of 5; of one page, as many things as were asked for and no
/// more ("pageOverfull"). Anyone who may comment can write past the first two, so how far each source was read is said source by
/// source (<see cref="PrSnapshot.Sources"/>, and <see cref="PrObservation.Cuts"/> with whether reading again can clear it).
/// </para>
/// <para>
/// Bytes, and the order of the sources. What anyone may write is read after what they may not: the pull request, the check runs,
/// the statuses, the workflow runs, what the branch requires, then the reviews, the comments on lines, the threads, and the
/// conversation last. All but the conversation share 16 MiB (<see cref="GitHubReadOptions.MaxBytes"/>), of which each is sure of
/// 1 MiB (<see cref="GitHubReadOptions.MinSourceBytes"/>) whatever the ones before it took; the conversation has 4 MiB of its own
/// (<see cref="GitHubReadOptions.MaxConversationBytes"/>) and none of theirs. A limit is looked at before a request and not in
/// the middle of an answer, so each may be passed by one answer (2 MiB). So the conversation cut short says nothing against the
/// checks, the statuses, the runs, the policy or the threads having been read whole, and a pull request with more in its
/// conversation than one reading reads is read further by each reading after, from the pages kept (which cost no bytes), until it
/// is whole.
/// </para>
/// <para>
/// GitHub is asked before every request whether the reading may still make one (<see cref="GitHubReadOptions.MaxRequests"/> is never
/// passed, the last look at the pull request included, for which one is kept back from the first). After two answers of one kind
/// that are no answer (a 403 that names no limit, a failure of GitHub's, "somewhere else", no answer at all) nothing more is asked
/// but that last look, and every source not read says so ("refusedTwice"): a limit GitHub does not name in its headers is passed
/// further by asking on. Whether reading again clears that goes by the refusal that came twice
/// (<see cref="GitHubClears.OfRefusals(string?, bool)"/>): a 403 passes when its message named a rate limit or abuse detection
/// (UNVERIFIED: that GitHub's secondary limit says so in its message when it leaves the headers out), and no other 403 does. Never counted toward such a stop, each being an answer about one thing and bounded by
/// the count of requests alone: "no such thing" (404), "can't be done with that" (422), "not signed in" (401) and an answer that
/// is not JSON.
/// </para>
/// <para>
/// UNVERIFIED, each from memory of GitHub's documentation and none seen in a real answer: which jobs the listing of a go that went
/// at the failed jobs only shows, and with what <c>started_at</c> (<see cref="GitHubJob.StartedAt"/>); whether "not changed" (304)
/// repeats the validator weak or strong (they are compared as the same either way); that the id GitHub's GraphQL API gives a pull
/// request is the REST API's <c>node_id</c> (where it is not, the threads are not taken for this pull request's:
/// "identityUnconfirmed"); the second GraphQL question (<see cref="GitHubClient.ThreadCommentsQuery"/>); and the account shown for
/// deleted ones (<see cref="GitHubAuthor.Known"/>); what the GraphQL API says of who edited a comment and of its being minimised
/// (<see cref="GitHubMark"/>).
/// </para>
/// <para>
/// UNVERIFIED, and the one that does not fail safe: that GitHub answers "not changed" (304) only for a page that has not changed.
/// A 304 given wrongly for a page that did change keeps the old page, and nothing here can tell. Its life is bounded: a kept page
/// is gone by for an hour from when its body was last read (<see cref="GitHubReadOptions.MaxKeptAge"/>), then asked for in full.
/// </para>
/// </summary>
internal sealed class GitHubReads(GitHubClient client, IGitHubPageStore? store = null, GitHubReadOptions? options = null, GitHubHostSecret? secret = null)
{
    /// <summary>What kept pages are sealed with. Without one given, a secret of this process alone: then nothing kept by another process is gone by.</summary>
    public GitHubHostSecret Secret { get; } = secret ?? GitHubHostSecret.OfThisProcess();
    public GitHubClient Client { get; } = client;
    public IGitHubPageStore Store { get; } = store ?? new MemoryPageStore();
    public GitHubReadOptions Options { get; } = options ?? new();

    /// <param name="sent">Told just before each request is sent, so whoever counts them counts the ones of a reading that is given up too. What it throws ends the reading.</param>
    public Task<PrReading> ReadAsync(PrReadRequest request, CancellationToken ct = default, Action? sent = null) => new Reading(this, request, ct, sent).RunAsync();

    internal static string DigestOf(string text) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The reading moved under the reader: nothing of it is kept.</summary>
    private sealed class MovedException(string reason, string why) : Exception(why)
    {
        public string Reason { get; } = reason;
    }

    /// <summary>What asking for one page came to: a <see cref="GitHubStatus"/>, or the limit that kept it from being asked.</summary>
    private sealed record Got(string Status, string Message, string? Body = null, string? Next = null, bool NextRefused = false)
    {
        public bool Ok => Status == GitHubStatus.Ok && Body != null;
    }

    /// <summary>How far something was read, with what there was of it.</summary>
    private sealed record Listed(string State, string? Reason, string? Why, IReadOnlyList<JsonElement> Items, JsonElement? Root = null)
    {
        public bool Whole => State == PrSourceState.Complete;
        public PrSourceStatus As(string source) => new(source, State, Reason, Why);
    }

    private const string RequestLimit = "requestLimit", TimeLimit = "timeLimit", ByteLimit = "byteLimit", RateLimit = "rateLimit";
    /// <summary>One answer larger than is read, also in the smallest pages a list is asked for in.</summary>
    private const string AnswerLimit = "answerLimit";
    /// <summary>GitHub answered twice in one reading in a way that is no answer, and was asked nothing more.</summary>
    private const string Refusals = "refusedTwice";
    /// <summary>The sizes of page a list is asked for again in, when a page of it is a larger answer than is read.</summary>
    private static readonly int[] SmallerPages = [20, 5];

    private sealed class Reading(GitHubReads reads, PrReadRequest request, CancellationToken ct, Action? sent)
    {
        private string? principal;
        private readonly HashSet<string> asked = new(StringComparer.Ordinal);   // the pages of the list being read, so a next page that was read already is not read again

        private void Sending()
        {
            requests++;
            sent?.Invoke();
        }

        private readonly GitHubClient client = reads.Client;
        private readonly GitHubReadOptions options = reads.Options;
        private readonly PrAddress at = request.Address;
        private readonly long started = reads.Client.Time.GetTimestamp();
        private readonly Dictionary<string, GitHubKeptPage> kept = new(StringComparer.Ordinal), seen = new(StringComparer.Ordinal);
        private int requests, unchanged;
        private long bytes, repository;
        private DateTimeOffset? resetAt;
        private bool limited;
        private readonly Dictionary<string, int> refusals = new(StringComparer.Ordinal);
        // ---- bytes, source by source
        private static readonly string[] Floored = [PrSource.Checks, PrSource.Statuses, PrSource.Actions, PrSource.Policy, PrSource.Reviews, PrSource.ReviewComments, PrSource.Threads];
        private readonly Dictionary<string, long> bytesBy = new(StringComparer.Ordinal);
        private readonly HashSet<string> finished = new(StringComparer.Ordinal);
        private string source = PrSource.Pull;   // the source being read
        private long Floor => Math.Min(reads.Options.MinSourceBytes, reads.Options.MaxBytes / 16);
        private long TalkBytes => Math.Min(reads.Options.MaxConversationBytes, reads.Options.MaxBytes / 4);
        private bool graphForGood, graphAsked;   // GraphQL's errors were all of kinds asking again does not clear; GraphQL was asked at all
        private readonly Dictionary<string, (string Edited, string Minimized, string? Reason)> marks = new(StringComparer.Ordinal);   // of the comments of the threads, by the comment's number
        private readonly Dictionary<string, (string Edited, string Minimized, string? Reason)> talkMarks = new(StringComparer.Ordinal), reviewMarks = new(StringComparer.Ordinal);   // of the conversation's comments, and of the reviews
        private bool plain;      // GitHub knows none of the fields asked of a comment beside its number: nothing more is asked with them
        private bool limit403;   // a refusal with no reason in its headers named a limit in its message

        /// <summary>The reading goes on to another source: what the one before did not take of its own is the others' from here.</summary>
        private void Begin(string next)
        {
            finished.Add(source);
            source = next;
        }

        private void Read(long count)
        {
            bytes += count;
            bytesBy[source] = bytesBy.GetValueOrDefault(source) + count;
        }

        /// <summary>
        /// Whether the source being read has read as much as it may: the conversation its own, and none of the rest's; any other its
        /// own floor for sure, and past that what is left of the whole once the sources still to come are left theirs.
        /// </summary>
        private bool OutOfBytes()
        {
            var (mine, talk) = (bytesBy.GetValueOrDefault(source), bytesBy.GetValueOrDefault(PrSource.Conversation));
            if (source == PrSource.Conversation) return mine >= TalkBytes;
            if (!Floored.Contains(source)) return bytes - talk >= options.MaxBytes;
            if (mine < Floor) return false;
            var kept = Floored.Where(s => s != source && !finished.Contains(s)).Sum(s => Math.Max(0, Floor - bytesBy.GetValueOrDefault(s)));
            return bytes - talk + kept >= options.MaxBytes;
        }
        private string? stopped;   // the kind of answer that came twice: nothing more is asked

        private PrReading End(string outcome, string reason, string why, PrSnapshot? snapshot = null, PrObservation? observation = null, string? lifecycle = null) =>
            new(outcome, reason, why, request.Sequence, snapshot, observation, lifecycle, resetAt, requests, unchanged, bytes) { Principal = principal, StoppedAfter = stopped };

        /// <summary>How many answers of one kind that are no answer end the asking.</summary>
        private const int MaxRefusals = 2;

        /// <summary>
        /// Counts an answer that is no answer and says nothing of why (a 403 that names no limit, a failure of GitHub's, "somewhere
        /// else", no answer in time or at all). "No such thing" is not one: it is what a source that isn't there answers. The second
        /// of one kind ends the asking: GitHub's secondary limits often come without the headers that would name them.
        /// </summary>
        private void Answered(GitHubPage answer)
        {
            var status = answer.Status;
            if (status == GitHubStatus.Forbidden && answer.SaysLimit) limit403 = true;
            if (status is not (GitHubStatus.Forbidden or GitHubStatus.ServerError or GitHubStatus.Redirected or GitHubStatus.Offline or GitHubStatus.TimedOut)) return;
            refusals[status] = refusals.GetValueOrDefault(status) + 1;
            if (refusals[status] >= MaxRefusals) stopped ??= status;
        }

        public async Task<PrReading> RunAsync()
        {
            ct.ThrowIfCancellationRequested();
            if (request.Link.Problem != null || request.Link.State != PrLinkState.Confirmed || request.Link.Host != at.Host || request.Link.Number != at.Number)
                return End(PrReadOutcome.Failed, GitHubStatus.NotAllowed, "Nothing was asked: that link has no pull request to read at that address.");
            foreach (var page in reads.Store.Load(request.Link.Fingerprint).Pages)
                // Only what is still what its digest says, of this host and repository, stands for a page.
                if (page.Host == at.Host && page.Repository == request.Link.BaseRepositoryId && page.Page > 0 && DigestOf(page.Body) == page.Digest && reads.Secret.Sealed(page)) kept[page.Url] = page;
            try { return await ReadAsync(); }
            catch (MovedException moved) { return End(PrReadOutcome.Moved, moved.Reason, moved.Message); }
            // Nothing in the reading is meant to throw anything else. A page that was kept and is no longer JSON, or a shape nobody thought of, is an answer that can't be read: none of it is gone by, and what was kept is read afresh next time.
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or ArgumentException or OverflowException or KeyNotFoundException or IndexOutOfRangeException)
            {
                reads.Store.Drop(request.Link.Fingerprint);
                return End(PrReadOutcome.Failed, GitHubStatus.Invalid, "What GitHub answered, or what was kept of it, is not of the shape that is read. None of it is gone by.");
            }
        }

        // ---------------------------------------------------------------- one page

        /// <summary>What keeps another request from being made now: a limit of this reading, or GitHub having said to stop.</summary>
        private string? Halt() =>
            limited ? RateLimit
            : stopped != null ? Refusals
            : requests >= options.MaxRequests - 1 ? RequestLimit   // one is kept back for the last look at the pull request
            : client.Time.GetElapsedTime(started) >= options.MaxTime ? TimeLimit
            : OutOfBytes() ? ByteLimit
            : null;

        /// <summary>Whether a kept page holds as many things as a page holds at most (or can't be told to hold fewer): then another may have come after it.</summary>
        private static bool Full(GitHubResource resource, string body)
        {
            try
            {
                using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 64 });
                var list = doc.RootElement;
                if (resource.Items != null)
                {
                    if (list.ValueKind != JsonValueKind.Object || !list.TryGetProperty(resource.Items, out var inner)) return true;
                    list = inner;
                }
                return list.ValueKind != JsonValueKind.Array || list.GetArrayLength() >= resource.PerPage;
            }
            catch (JsonException) { return true; }
        }

        /// <summary>
        /// Holds an answer to the one reader a reading has. A request that was not sent because the credential is no longer the one
        /// the reading began with, and an answer given to someone else, end the reading: it is of two readers. The first request has
        /// nobody to be held to: when that one could not be asked for want of a credential store, it is a reading that failed.
        /// </summary>
        private void Reader(GitHubPage answer)
        {
            const string why = "The credential changed, or went, while the pull request was read: what was read is of two readers, and none of it is kept.";
            if (answer.Status == GitHubClient.CredentialUnavailable)
            {
                requests--;   // nothing was sent
                if (principal != null) throw new MovedException("principal", why);
                return;
            }
            if (!answer.Authenticated && answer.Status is GitHubStatus.NotAllowed or GitHubStatus.NameRefused) return;
            if (principal != null && principal != answer.Principal) throw new MovedException("principal", why);
            principal = answer.Principal;
        }

        /// <summary>
        /// What keeps a look at the pull request itself from being sent: only the count of requests, which nothing passes. The first
        /// look leaves one for the last, as everything between does; the last takes that one.
        /// </summary>
        private string? Spent(bool last) => requests >= options.MaxRequests - (last ? 0 : 1) ? RequestLimit : null;

        private string Words(string limit) => limit switch
        {
            Refusals => "GitHub had " + (stopped switch
            {
                GitHubStatus.Forbidden => "refused with no reason given (403)",
                GitHubStatus.ServerError => "answered that it failed",
                GitHubStatus.Redirected => "answered that this is somewhere else",
                GitHubStatus.TimedOut => "not answered in time",
                _ => "not been reached",
            }) + " twice in this reading, so nothing more was asked of it.",
            RateLimit => "GitHub had said to stop asking for a while.",
            RequestLimit => "This reading had made as many requests as one reading makes.",
            TimeLimit => "This reading had taken as long as one reading may.",
            _ => source == PrSource.Conversation ? "This reading had read as much of the conversation as one reading reads of it; the next reads on from here." : "This reading had read as much as one reading reads.",
        };

        private GitHubResource? Of(GitHubResource? resource) => resource == null || repository <= 0 ? resource : resource with { RepositoryId = repository };

        /// <param name="always">For the pull request itself, which is read at the beginning and at the end whatever was spent between, but for the count of requests.</param>
        /// <param name="last">For the look at the end, which the one request kept back is for.</param>
        private async Task<Got> PageAsync(GitHubResource? resource, string? next, int page, bool always = false, bool last = false)
        {
            ct.ThrowIfCancellationRequested();
            if ((always ? Spent(last) : Halt()) is { } halt) return new(halt, Words(halt));
            resource = Of(resource);
            if (resource == null) return new(GitHubStatus.NameRefused, "Nothing was asked: a name, a number or a commit in the question is not one LlamaTree puts into an address.");
            var url = next ?? resource.First;
            var have = seen.GetValueOrDefault(url) ?? kept.GetValueOrDefault(url);
            if (have != null && (have.Resource != resource.Name || have.Page != page)) have = null;
            // The last page that was kept, and full: unchanged, it would end the list here for ever, whatever came after it. Asked for in full.
            if (have != null && have.Next == null && !resource.Single && Full(resource, have.Body)) have = null;
            // Gone by on GitHub's "not changed" for so long and no longer: then its body is read again, which is what makes it new.
            if (have != null && !seen.ContainsKey(url) && (have.ReadAt is not { } readAt || client.Time.GetUtcNow().UtcDateTime - readAt >= options.MaxKeptAge || readAt > client.Time.GetUtcNow().UtcDateTime.AddMinutes(5))) have = null;
            Sending();
            var answer = await client.ReadAsync(at.Host, resource, next, have == null ? null : new GitHubCondition(have.ETag, have.Principal), ct, principal);
            Reader(answer);
            if (answer.Status == GitHubStatus.NotModified)
            {
                // Not changed, said to the very reader the page was kept for, of the very validator it was kept with.
                if (have != null && answer.ETag == have.ETag && answer.Principal == have.Principal && DigestOf(have.Body) == have.Digest)
                {
                    unchanged++;
                    seen[url] = have;
                    return new(GitHubStatus.Ok, answer.Message, have.Body, have.Next != null && resource.Continues(have.Next) ? have.Next : null);
                }
                // Asked again in full, which is one more request: the budget is asked before this one as before every other.
                if ((always ? Spent(last) : Halt()) is { } spent) return new(spent, Words(spent));
                Sending();
                answer = await client.ReadAsync(at.Host, resource, next, null, ct, principal);
                Reader(answer);
            }
            if (answer.Status == GitHubStatus.RateLimited)
            {
                limited = true;
                if (answer.ResetAt is { } reset && (resetAt == null || reset > resetAt)) resetAt = reset;
            }
            if (!answer.Ok)
            {
                Answered(answer);
                return new(answer.Status, answer.Message);
            }
            Read(answer.Bytes);
            if (answer.ETag != null)
                seen[url] = new(at.Host, request.Link.BaseRepositoryId, resource.Name, answer.Principal, page, url, answer.ETag, DigestOf(answer.Body!), answer.Body!, answer.Next) { ReadAt = DateTimeOffset.FromUnixTimeSeconds(client.Time.GetUtcNow().ToUnixTimeSeconds()).UtcDateTime };
            else seen.Remove(url);
            return new(GitHubStatus.Ok, answer.Message, answer.Body, answer.Next, answer.NextRefused);
        }

        /// <summary>How far a source got that a request did not answer, as a snapshot says it.</summary>
        private static Listed Short(Got got, string what, IReadOnlyList<JsonElement> items, bool begun)
        {
            var (state, reason) = got.Status switch
            {
                GitHubStatus.Forbidden => (PrSourceState.Denied, "http403"),
                GitHubStatus.Unauthorized => (PrSourceState.Denied, "http401"),
                GitHubStatus.NotFound => (PrSourceState.Denied, "http404"),
                GitHubStatus.RateLimited or RateLimit => (PrSourceState.RateLimited, RateLimit),
                GitHubStatus.Offline => (PrSourceState.Offline, "noAnswer"),
                GitHubStatus.TimedOut => (PrSourceState.Offline, "timedOut"),
                GitHubStatus.ServerError => (PrSourceState.Offline, "http5xx"),
                GitHubStatus.TooLarge => (PrSourceState.Truncated, AnswerLimit),
                GitHubStatus.Redirected => (PrSourceState.Unsupported, "redirected"),
                GitHubStatus.NotAllowed => (PrSourceState.Unsupported, "notAllowed"),
                GitHubStatus.NameRefused => (PrSourceState.Unsupported, "nameRefused"),
                RequestLimit or TimeLimit or ByteLimit or Refusals => (begun ? PrSourceState.Truncated : PrSourceState.NotRead, got.Status),
                _ => (PrSourceState.Unsupported, "unread"),
            };
            return new(state, reason, $"{what} {(begun ? "were not read to the end" : "were not read")}. {got.Message}", items);
        }

        private static Listed Unread(string what, FormatException ex) => new(PrSourceState.Unsupported, "unread", $"{what} were not read: {ex.Message}", []);

        private static readonly Listed Done = new(PrSourceState.Complete, null, null, []);

        private const string MovedList = "moved";

        /// <summary>
        /// A list, followed to its end or to a limit. One that changed while its pages were read (a thing on two pages,
        /// or a count that is not the same on every page) is read once more from its first page; if it is still so, it is cut short and said to have moved.
        /// </summary>
        /// <remarks>
        /// One whose page is a larger answer than is read (a few very long comments are enough) is asked for again from its beginning
        /// in smaller pages (<see cref="SmallerPages"/>), as many more of them as hold the same number of things; only when a page of
        /// the smallest size is still too large is the list cut short for that ("answerLimit").
        /// </remarks>
        private async Task<Listed> ListAsync(GitHubResource? resource, string what, int? maxPages = null)
        {
            var pages = maxPages ?? options.MaxPages;
            var read = await ListOnceAsync(resource, what, pages);
            if (read.Reason == MovedList) read = await ListOnceAsync(resource, what, pages);
            foreach (var size in SmallerPages)
            {
                if (read.Reason != AnswerLimit || resource?.Smaller(size) is not { } smaller) break;
                read = await ListOnceAsync(smaller, what, (int)Math.Min(int.MaxValue, (long)pages * resource.PerPage / size));
            }
            return read;
        }

        /// <summary>What a thing in a list is told apart by: its id, where it has one.</summary>
        private static string? KeyOf(JsonElement item) =>
            item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var id) ? null
            : id.ValueKind == JsonValueKind.Number ? id.GetRawText()
            : id.ValueKind == JsonValueKind.String ? "s:" + id.GetString()
            : null;

        private async Task<Listed> ListOnceAsync(GitHubResource? resource, string what, int maxPages)
        {
            var items = new List<JsonElement>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var moved = false;
            asked.Clear();
            asked.Add(Of(resource)?.First ?? "");
            long? total = null;
            JsonElement? root = null;
            string? next = null;
            for (var page = 1; ; page++)
            {
                if (page > maxPages)
                    return new(PrSourceState.Truncated, "pageLimit", $"{what} were not read to the end: there are more pages of them than one reading follows.", items, root);
                var got = await PageAsync(resource, next, page);
                if (!got.Ok) return Short(got, what, items, page > 1) with { Root = root };
                using (var doc = JsonDocument.Parse(got.Body!, new JsonDocumentOptions { MaxDepth = 64 }))
                {
                    var list = doc.RootElement;
                    if (resource!.Items != null)
                    {
                        if (list.ValueKind != JsonValueKind.Object || !list.TryGetProperty(resource.Items, out var inner))
                            return new(PrSourceState.Unsupported, "unread", $"{what} were not read: GitHub's answer is not the list that was asked for.", items, root);
                        if (list.TryGetProperty("total_count", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt64(out var n))
                        {
                            if (total != null && total != n) moved = true;   // counted anew between two pages: something was added or taken away
                            total = n;
                        }
                        root ??= list.Clone();
                        list = inner;
                    }
                    if (list.ValueKind != JsonValueKind.Array) return new(PrSourceState.Unsupported, "unread", $"{what} were not read: GitHub's answer is not a list.", items, root);
                    var (taken, most) = (0, resource.PerPage > 0 ? resource.PerPage : 100);
                    foreach (var item in list.EnumerateArray())
                    {
                        // As many of one page as were asked for: what a page holds beyond that is not taken, and the list is cut there.
                        if (++taken > most)
                            return new(PrSourceState.Truncated, "pageOverfull", $"{what} were not read to the end: GitHub gave more on one page than the {most.ToString(CultureInfo.InvariantCulture)} that were asked for, and the rest of it was not taken.", items, root);
                        // The same thing twice is the list having shifted under the pages: something else was pushed off the page it would have been on.
                        if (KeyOf(item) is { } key && !ids.Add(key)) moved = true;
                        else items.Add(item.Clone());
                    }
                }
                if (got.NextRefused)
                    return new(PrSourceState.Truncated, "nextRefused", $"{what} were not read to the end: the next page GitHub named is not a page of the same list on GitHub's own host, and was not followed.", items, root);
                if ((next = got.Next) == null) break;
                if (!asked.Add(next))
                    return new(PrSourceState.Truncated, "nextRefused", $"{what} were not read to the end: the next page GitHub named is one that was read already, and was not read again.", items, root);
            }
            if (moved) return new(PrSourceState.Truncated, MovedList, $"{what} were not read to the end: the list changed while its pages were read, so something may be missing from it.", items, root);
            return total > items.Count
                ? new(PrSourceState.Truncated, "serviceLimit", $"{what} were not read to the end: GitHub counts {total.Value.ToString(CultureInfo.InvariantCulture)} and gave {items.Count.ToString(CultureInfo.InvariantCulture)}.", items, root)
                : new(PrSourceState.Complete, null, null, items, root);
        }

        /// <summary>One thing.</summary>
        private async Task<Listed> ThingAsync(GitHubResource? resource, string what, bool always = false)
        {
            var got = await PageAsync(resource, null, 1, always);
            if (!got.Ok) return Short(got, what, [], false);
            using var doc = JsonDocument.Parse(got.Body!, new JsonDocumentOptions { MaxDepth = 64 });
            return doc.RootElement.ValueKind == JsonValueKind.Object ? new(PrSourceState.Complete, null, null, [], doc.RootElement.Clone())
                : new(PrSourceState.Unsupported, "unread", $"{what} were not read: GitHub's answer is not an object.", []);
        }

        /// <summary>The items of a list as records; with one that can't be read as one, the whole list is unread.</summary>
        private static (Listed Listed, List<T> Items) Parsed<T>(Listed listed, string what, Func<JsonElement, T> read)
        {
            try { return (listed, [.. listed.Items.Select(read)]); }
            catch (FormatException ex) { return (Unread(what, ex), []); }
        }

        private static readonly string[] Worse = [PrSourceState.Denied, PrSourceState.RateLimited, PrSourceState.Offline, PrSourceState.Unsupported, PrSourceState.Truncated, PrSourceState.NotRead];

        /// <summary>How far several things read for one source got together: as far as the one that got least far.</summary>
        private static Listed Worst(params Listed?[] parts)
        {
            foreach (var state in Worse)
                if (parts.FirstOrDefault(p => p?.State == state) is { } worst) return worst;
            return Done;
        }

        private static List<T> Once<T>(IEnumerable<T> items, Func<T, string> key) => [.. items.GroupBy(key, StringComparer.Ordinal).Select(g => g.Last())];

        // ---------------------------------------------------------------- the reading

        private static string LifecycleOf(GitHubPull pull) => pull.Merged == true ? PrLifecycle.Merged : pull.State == "open" ? PrLifecycle.Open : PrLifecycle.Closed;

        /// <summary>Why <paramref name="pull"/> is not the pull request the link names; null when it is.</summary>
        private string? NotLinked(GitHubPull pull)
        {
            var link = request.Link;
            return pull.Number != link.Number || pull.NodeId != link.NodeId || pull.Base.Repo?.NodeId != link.BaseRepositoryId || pull.Head.Repo?.NodeId != link.HeadRepositoryId
                || "refs/heads/" + pull.Base.Ref != link.BaseRef || "refs/heads/" + pull.Head.Ref != link.HeadRef
                ? "The pull request GitHub answered with is not the one the link names: its own id, its number, a repository or a branch differs."
                : null;
        }

        private async Task<PrReading> ReadAsync()
        {
            var (owner, repo, number) = (at.Owner, at.Repo, at.Number);
            var pullAt = GitHubEndpoints.Pull(owner, repo, number);

            // ---- the pull request, at the beginning
            var first = await PageAsync(pullAt, null, 1, always: true);
            if (!first.Ok) return End(PrReadOutcome.Failed, first.Status, "The pull request was not read. " + first.Message);
            GitHubPullState pull;
            int? saidTalk, saidComments;   // how many comments GitHub itself counts on the pull request: of the conversation, and on lines
            try
            {
                using var doc = JsonDocument.Parse(first.Body!, new JsonDocumentOptions { MaxDepth = 64 });
                pull = GitHubReadsJson.Pull(doc.RootElement, options.MaxBody);
                (saidTalk, saidComments) = (GitHubReadsJson.Count(doc.RootElement, "comments"), GitHubReadsJson.Count(doc.RootElement, "review_comments"));
            }
            catch (FormatException ex) { return End(PrReadOutcome.Failed, GitHubStatus.Invalid, "The pull request was not read: " + ex.Message); }
            if (NotLinked(pull.Pull) is { } other) throw new MovedException("identity", other);
            var (head, @base, lifecycle) = (pull.Pull.Head.Sha, pull.Pull.Base.Sha, LifecycleOf(pull.Pull));
            if (!GitIds.Full(head) || !GitIds.Full(@base)) return End(PrReadOutcome.Failed, GitHubStatus.Invalid, "The pull request was not read: a commit is not given by its full id.");
            if (request.Head != null && request.Head != head) throw new MovedException("head", "The pull request's branch is at another commit than the reading was to be of.");
            if (request.Base != null && request.Base != @base) throw new MovedException("base", "The branch the pull request is into is at another commit than the reading was to be of.");
            if (lifecycle != PrLifecycle.Open)
                return End(PrReadOutcome.Ended, lifecycle, lifecycle == PrLifecycle.Merged ? "The pull request was merged." : "The pull request was closed.", lifecycle: lifecycle);
            repository = pull.Pull.Base.Repo!.Id;
            void SameHead(string commit, string what)
            {
                if (commit != head) throw new MovedException("otherRevision", $"{what} is reported against another commit than the pull request's branch was at when the reading began.");
            }
            var details = new List<PrSourceStatus>();

            // ---- the test merge: GitHub's own commit, taken for one of this head and base only when its parents say so
            PrTestMerge? merge = null;
            if (pull.MergeCommit is { } mergeCommit)
            {
                var commit = await ThingAsync(GitHubEndpoints.Commit(owner, repo, mergeCommit), "The test merge's parents");
                try
                {
                    if (commit.Root is { } c && GitHubReadsJson.Parents(c) is { Count: >= 2 } parents && parents[0] == @base && parents.Contains(head)) merge = new(mergeCommit, parents);
                }
                catch (FormatException ex) { commit = Unread("The test merge's parents", ex); }
                // A commit that is not the merge of this head into this base is GitHub's test merge of an earlier state: read, and not what was asked after.
                if (commit.Whole && merge == null)
                    commit = new(PrSourceState.Unsupported, "staleMerge", "The test merge GitHub names is not of the branch and the base as they are now, so it is not gone by.", []);
                details.Add(commit.As(PrDetail.MergeCommit));
            }

            // ---- check runs, with the suites they are in and what the failed ones noted
            Begin(PrSource.Checks);
            var (checksRead, checkRuns) = Parsed(await ListAsync(GitHubEndpoints.CheckRuns(owner, repo, head), "Check runs"), "Check runs", GitHubReadsJson.CheckRun);
            checkRuns = Once(checkRuns, c => c.Id);
            foreach (var run in checkRuns) SameHead(run.Commit, "A check run");
            var (suitesRead, suites) = Parsed(await ListAsync(GitHubEndpoints.CheckSuites(owner, repo, head), "Check suites"), "Check suites", GitHubReadsJson.CheckSuite);
            foreach (var suite in suites) SameHead(suite.Commit, "A check suite");
            details.Add(suitesRead.As(PrDetail.CheckSuites));
            var annotations = new List<GitHubAnnotation>();
            var noted = checkRuns.Where(c => c.Annotations > 0 && c.Conclusion is PrConclusion.Failure or PrConclusion.TimedOut or PrConclusion.ActionRequired or PrConclusion.Cancelled && long.TryParse(c.Id, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                .OrderBy(c => c.Id.Length).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
            Listed? notes = noted.Count > options.MaxAnnotatedChecks
                ? new(PrSourceState.Truncated, "checkLimit", "Annotations were read for some of the failed checks only: there are more of those than one reading reads annotations for.", [])
                : null;
            foreach (var run in noted.Take(options.MaxAnnotatedChecks))
            {
                var (read, found) = Parsed(await ListAsync(GitHubEndpoints.Annotations(owner, repo, long.Parse(run.Id, CultureInfo.InvariantCulture)), "Annotations", maxPages: 1), "Annotations", a => GitHubReadsJson.Annotation(run.Id, a, options.MaxBody));
                annotations.AddRange(found);
                notes = Worst(notes, read);
            }
            details.Add((notes ?? Done).As(PrDetail.Annotations));

            // ---- commit statuses: every one, and which of them is the latest of its context
            Begin(PrSource.Statuses);
            var (statusesRead, statuses) = Parsed(await ListAsync(GitHubEndpoints.Statuses(owner, repo, head), "Commit statuses"), "Commit statuses", GitHubReadsJson.CommitStatus);
            statuses = Once(statuses, s => s.Id);
            var combined = await ListAsync(GitHubEndpoints.CombinedStatus(owner, repo, head), "The latest commit statuses");
            var (combinedRead, latest) = Parsed(combined, "The latest commit statuses", GitHubReadsJson.CommitStatus);
            try
            {
                if (combined.Root is { } said && GitHubReadsJson.Commit(said, "sha") is { } of) SameHead(of, "The combined status");
            }
            catch (FormatException ex) { combinedRead = Unread("The latest commit statuses", ex); }
            details.Add(combinedRead.As(PrDetail.CombinedStatus));
            if (combinedRead.Whole)
            {
                var effective = latest.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
                if (statusesRead.Whole && effective.Any(id => statuses.All(s => s.Id != id)))
                    statusesRead = new(PrSourceState.Truncated, "serviceLimit", "Commit statuses were not read to the end: the latest of a context is not among the ones GitHub listed.", []);
                statuses = [.. statuses.Select(s => s with { Effective = effective.Contains(s.Id) })];
            }
            statusesRead = Worst(statusesRead, combinedRead);

            // ---- workflow runs, by the ids GitHub's own list of the commit's runs gives: each go that is read, and its jobs
            Begin(PrSource.Actions);
            var (runsRead, listedRuns) = Parsed(await ListAsync(GitHubEndpoints.ActionsRuns(owner, repo, head), "Workflow runs"), "Workflow runs", GitHubReadsJson.WorkflowRun);
            listedRuns = Once(listedRuns, r => r.RunId);
            var actions = new List<Listed?> { runsRead };
            var attempts = new List<GitHubWorkflowRun>();
            var jobs = new List<GitHubJob>();
            if (listedRuns.Count > options.MaxRuns)
                actions.Add(new(PrSourceState.Truncated, "runLimit", "Workflow runs were not all read: there are more of them than one reading reads the goes and jobs of.", []));
            // Of more runs than are read, the newest: by when each was made and then by its number, never by where the list had it.
            foreach (var listed in listedRuns.OrderByDescending(r => r.CreatedAt ?? DateTime.MinValue).ThenByDescending(r => GitHubSubjects.Number(r.RunId)).Take(options.MaxRuns))
            {
                SameHead(listed.Commit, "A workflow run");
                if (!long.TryParse(listed.RunId, NumberStyles.None, CultureInfo.InvariantCulture, out var runId)) continue;
                var goes = new List<GitHubWorkflowRun>();
                var now = await ThingAsync(GitHubEndpoints.ActionsRun(owner, repo, runId), "A workflow run");
                var (nowRead, nowRuns) = Parsed(now with { Items = now.Root is { } r ? [r] : [] }, "A workflow run", GitHubReadsJson.WorkflowRun);
                actions.Add(nowRead);
                var current = nowRuns.FirstOrDefault(r => r.RunId == listed.RunId) ?? listed;
                SameHead(current.Commit, "A workflow run");
                goes.Add(current);
                var from = Math.Max(1, current.Attempt - options.MaxAttemptsPerRun + 1);
                if (from > 1) actions.Add(new(PrSourceState.Truncated, "attemptLimit", "A workflow run was gone at more often than one reading reads the goes of: the earliest were not read.", []));
                for (var n = current.Attempt - 1; n >= from; n--)
                {
                    var earlier = await ThingAsync(GitHubEndpoints.ActionsAttempt(owner, repo, runId, n), "An earlier go at a workflow run");
                    var (earlierRead, found) = Parsed(earlier with { Items = earlier.Root is { } e ? [e] : [] }, "An earlier go at a workflow run", GitHubReadsJson.WorkflowRun);
                    actions.Add(earlierRead);
                    goes.AddRange(found.Where(f => f.RunId == listed.RunId && f.Attempt == n));
                }
                foreach (var go in goes)
                {
                    var (jobsRead, found) = Parsed(await ListAsync(GitHubEndpoints.ActionsJobs(owner, repo, runId, go.Attempt), "The jobs of a workflow run"), "The jobs of a workflow run", GitHubReadsJson.Job);
                    actions.Add(jobsRead);
                    foreach (var job in found) SameHead(job.Commit, "A job of a workflow run");
                    jobs.AddRange(found.Where(j => j.RunId == go.RunId && j.Attempt == go.Attempt));
                }
                attempts.AddRange(goes);
            }
            attempts = Once(attempts, a => a.RunId + "\n" + a.Attempt.ToString(CultureInfo.InvariantCulture));
            jobs = Once(jobs, j => j.Id);
            var actionsRead = Worst([.. actions]);

            // ---- what the branch requires: before anything that whoever may comment can make long
            Begin(PrSource.Policy);
            var (policyRead, policy) = await PolicyAsync(request.Link.BaseRef["refs/heads/".Length..]);

            // ---- reviews, comments on lines
            Begin(PrSource.Reviews);
            var (reviewsRead, reviews) = Parsed(await ListAsync(GitHubEndpoints.Reviews(owner, repo, number), "Reviews"), "Reviews", r => GitHubReadsJson.Review(r, options.MaxBody));
            reviews = Once(reviews, r => r.Id);
            // What the REST API does not say of them, asked of the GraphQL API once they are read: whatever that comes to, they stay read.
            if (reviews.Count > 0 && await FactsAsync(true, reviews.ToDictionary(r => r.Id, r => r.Author, StringComparer.Ordinal), reviewMarks))
                reviews = [.. reviews.Select(r => reviewMarks.TryGetValue(r.Id, out var m) ? r with { EditedByAnother = m.Edited, Minimized = m.Minimized, MinimizedReason = m.Reason } : r with { EditedByAnother = GitHubMark.Unknown, Minimized = GitHubMark.Unknown })];
            Begin(PrSource.ReviewComments);
            var (commentsRead, comments) = Parsed(await ListAsync(GitHubEndpoints.ReviewComments(owner, repo, number), "Comments on lines"), "Comments on lines", c => GitHubReadsJson.ReviewComment(c, options.MaxBody));
            comments = Once(comments, c => c.Id);

            // ---- review threads, and what they say of each comment in them
            Begin(PrSource.Threads);
            var (threadsRead, threads) = await ThreadsAsync(comments);
            comments =
            [
                .. comments.Select(c => marks.TryGetValue(c.Id, out var m) ? c with { EditedByAnother = m.Edited, Minimized = m.Minimized, MinimizedReason = m.Reason }
                    // Asked for, and this comment not among what came: the interface could have said.
                    : graphAsked ? c with { EditedByAnother = GitHubMark.Unknown, Minimized = GitHubMark.Unknown }
                    : c),
            ];

            // ---- the conversation, last and out of bytes of its own: what is written there costs nothing above its reading
            Begin(PrSource.Conversation);
            var (talkRead, talk) = Parsed(await ListAsync(GitHubEndpoints.Conversation(owner, repo, number), "Comments in the conversation"), "Comments in the conversation", c => GitHubReadsJson.Comment(c, options.MaxBody));
            talk = Once(talk, c => c.Id);
            if (talk.Count > 0 && await FactsAsync(false, talk.ToDictionary(c => c.Id, c => c.Author, StringComparer.Ordinal), talkMarks))
                talk = [.. talk.Select(c => talkMarks.TryGetValue(c.Id, out var m) ? c with { EditedByAnother = m.Edited, Minimized = m.Minimized, MinimizedReason = m.Reason } : c with { EditedByAnother = GitHubMark.Unknown, Minimized = GitHubMark.Unknown })];
            Begin(PrSource.Pull);

            // ---- the pull request, at the end
            var last = await PageAsync(pullAt, null, 1, always: true, last: true);
            if (!last.Ok) return End(PrReadOutcome.Failed, last.Status, "The pull request could not be read again at the end, so what was read between is not known to be of one state. " + last.Message);
            GitHubPull after;
            try
            {
                using var doc = JsonDocument.Parse(last.Body!, new JsonDocumentOptions { MaxDepth = 64 });
                after = GitHubReadsJson.Pull(doc.RootElement, options.MaxBody).Pull;
            }
            catch (FormatException ex) { return End(PrReadOutcome.Failed, GitHubStatus.Invalid, "The pull request was not read again at the end: " + ex.Message); }
            if (NotLinked(after) is { } changed) throw new MovedException("identity", changed);
            if (after.Head.Sha != head) throw new MovedException("head", "The pull request's branch was pushed to while it was read.");
            if (after.Base.Sha != @base) throw new MovedException("base", "The branch the pull request is into moved while it was read.");
            if (LifecycleOf(after) != lifecycle || after.Draft != pull.Pull.Draft) throw new MovedException("lifecycle", "The pull request was closed, merged, or made a draft or ready while it was read.");

            // ---- one snapshot
            var jobOf = jobs.ToDictionary(j => j.Id, StringComparer.Ordinal);
            // A list of the project's that is not whole (a producer of no known form, or for a check it doesn't expect) is not gone by, and is said not to be.
            var project = request.Project is { Problem: null } whole ? whole : null;
            IReadOnlyList<PrSourceStatus> sources =
            [
                new(PrSource.Pull, PrSourceState.Complete, null, null), checksRead.As(PrSource.Checks), statusesRead.As(PrSource.Statuses), actionsRead.As(PrSource.Actions), reviewsRead.As(PrSource.Reviews),
                commentsRead.As(PrSource.ReviewComments), talkRead.As(PrSource.Conversation), threadsRead.As(PrSource.Threads), policyRead.As(PrSource.Policy),
                project != null ? new(PrSource.ProjectList, PrSourceState.Complete, null, null)
                    : request.Project != null ? new(PrSource.ProjectList, PrSourceState.Unsupported, "invalidList", "The project's list of the checks it expects is not gone by: " + request.Project.Problem)
                    : new(PrSource.ProjectList, PrSourceState.NotRead, "noList", "The project keeps no list of the checks it expects."),
            ];
            var snapshot = PrSnapshot.Of(request.Link.Fingerprint, head, @base, merge, lifecycle, pull.Pull.Draft, sources,
                [.. reviews.Select(r => new PrApproval(r.Id, r.Author.Id, r.State, r.Commit))],
                [
                    // That a job and its check run have one id is how GitHub has been seen to do it, not something it says: the two are tied only when their names agree too.
                    .. checkRuns.Select(c => jobOf.GetValueOrDefault(c.Id) is { } job && job.Name == c.Name && job.Commit == c.Commit
                        ? new PrCheck(PrCheckSource.CheckRun, c.Id, c.Producer, c.Name, c.Commit, c.Status, c.Conclusion, job.RunId, job.Attempt) { NameDigest = c.NameDigest }
                        : new PrCheck(PrCheckSource.CheckRun, c.Id, c.Producer, c.Name, c.Commit, c.Status, c.Conclusion, null, null) { NameDigest = c.NameDigest }),
                    .. statuses.Select(s => new PrCheck(PrCheckSource.CommitStatus, s.Id, s.Producer, s.Context, head, s.Status, s.Conclusion, null, null) { NameDigest = s.NameDigest }),
                ],
                [.. attempts.Select(a => new PrRunAttempt(a.RunId, a.Attempt, a.Workflow, a.Event, a.Commit, a.Status, a.Conclusion) { WorkflowId = a.WorkflowId, RunNumber = a.RunNumber, StartedAt = a.StartedAt })],
                [.. threads.Select(t => new PrThread(t.Id, t.Version, t.Resolved, t.Outdated))],
                request.Sequence, client.Time.GetUtcNow().UtcDateTime, project?.Digest);
            if (snapshot.Problem != null) return End(PrReadOutcome.Failed, GitHubStatus.Invalid, "What GitHub answered does not come to a whole snapshot, and none was made of it.");
            // ---- what was not read whole, source by source, and the ids of what was read
            (long, string)? CapOf(string source, string? reason) => reason switch
            {
                "pageLimit" => (source == PrDetail.Annotations ? 1 : options.MaxPages, "pages"),
                "commentLimit" => (options.MaxThreadComments, "comments"),
                "runLimit" => (options.MaxRuns, "runs"),
                "attemptLimit" => (options.MaxAttemptsPerRun, "goes"),
                "checkLimit" => (source == PrSource.Policy ? MaxRequiredChecks : options.MaxAnnotatedChecks, "checks"),
                RequestLimit => (options.MaxRequests, "requests"),
                ByteLimit => (source == PrSource.Conversation ? TalkBytes : options.MaxBytes, "bytes"),
                AnswerLimit => (client.Options.MaxResponseBytes, "bytes"),
                TimeLimit => ((long)options.MaxTime.TotalSeconds, "seconds"),
                _ => null,
            };
            GitHubCut? CutOf(PrSourceStatus s, int? read = null, int? total = null, IEnumerable<string>? authors = null) => s.State == PrSourceState.Complete || s.Source == PrSource.ProjectList ? null
                : new(s.Source, s.State, s.Reason ?? "unread", s.Reason == Refusals ? GitHubClears.OfRefusals(stopped, limit403) : s.Reason == "http403" ? GitHubClears.OfRefusals(GitHubStatus.Forbidden, limit403) : s.Reason == "graphqlErrors" && graphForGood ? GitHubClears.Never : GitHubClears.Of(s.Reason))
                {
                    Cap = CapOf(s.Source, s.Reason)?.Item1, Unit = CapOf(s.Source, s.Reason)?.Item2, Read = read, Total = total,
                    ReadByAuthor = authors == null ? [] : [.. authors.GroupBy(a => a, StringComparer.Ordinal).Select(g => new GitHubAuthorCount(g.Key, g.Count())).OrderByDescending(a => a.Count).ThenBy(a => a.AuthorId, StringComparer.Ordinal).Take(GitHubCut.MaxAuthors)],
                };
            IReadOnlyList<GitHubCut> cuts =
            [
                .. sources.Concat(details).Select(s => s.Source switch
                {
                    PrSource.Reviews => CutOf(s, reviews.Count, null, reviews.Select(r => r.Author.Id)),
                    PrSource.ReviewComments => CutOf(s, comments.Count, saidComments, comments.Select(c => c.Author.Id)),
                    PrSource.Conversation => CutOf(s, talk.Count, saidTalk, talk.Select(c => c.Author.Id)),
                    PrSource.Threads => CutOf(s, threads.Count),
                    _ => CutOf(s),
                }).OfType<GitHubCut>(),
            ];
            string[] bound = [PrSource.Threads, PrSource.ReviewComments, PrSource.Conversation, PrSource.Reviews, PrSource.Actions];
            var subjects = GitHubSubjects.Of(threads.Where(t => !t.Id.StartsWith("comment:", StringComparison.Ordinal)).Select(t => t.Id), comments.Select(c => c.Id), talk.Select(c => c.Id), reviews.Select(r => r.Id),
                // The runs' ids are all there are when the list of them was read whole, also where not every run's goes and jobs were read.
                listedRuns.Select(r => r.RunId), sources.Where(s => bound.Contains(s.Source) && (s.Source == PrSource.Actions ? !runsRead.Whole : s.State != PrSourceState.Complete)).Select(s => s.Source))
                with { PullRequest = sources.Any(s => s.Source == PrSource.Pull && s.State == PrSourceState.Complete) ? request.Link.NodeId : null };
            var observation = new PrObservation(pull, checkRuns, suites, annotations, statuses, attempts, jobs, reviews, comments, talk, threads, policy, project, details) { Link = request.Link.Fingerprint, Cuts = cuts, Subjects = subjects };

            // Kept under the reading's number: when a later reading was kept already, this one came late and is not gone by.
            return reads.Store.Save(request.Link.Fingerprint, request.Sequence, [.. seen.Values.Select(reads.Secret.Seal)]) switch
            {
                null => End(PrReadOutcome.Read, "read", "The pull request was read.", snapshot, observation, lifecycle),
                IGitHubPageStore.Late => End(PrReadOutcome.Late, IGitHubPageStore.Late, "A later reading of the pull request was kept before this one ended. This one is not gone by.", lifecycle: lifecycle),
                var code => End(PrReadOutcome.NotKept, code, "What was read could not be kept in the journal, so it is not gone by.", lifecycle: lifecycle),
            };
        }

        // ---------------------------------------------------------------- review threads

        private static string VersionOf(IReadOnlyList<string> ids, int? total, IReadOnlyDictionary<string, GitHubReviewComment> comments) => Canonical.Digest("prThread", new JsonObject
        {
            ["total"] = total,
            ["comments"] = new JsonArray([.. ids.Order(StringComparer.Ordinal).Select(id => (JsonNode)new JsonObject
            {
                ["id"] = id, ["body"] = comments.GetValueOrDefault(id)?.Body.Digest, ["updatedAt"] = comments.GetValueOrDefault(id)?.UpdatedAt is { } at ? FactRules.Time(at) : null,
            })]),
        });

        private async Task<(Listed, List<GitHubThread>)> ThreadsAsync(List<GitHubReviewComment> comments)
        {
            const string what = "Review threads";
            var byId = comments.ToDictionary(c => c.Id, StringComparer.Ordinal);
            // Without GitHub's word on them, the threads are the ones the comments make, and whether each is resolved or outdated is not known.
            List<GitHubThread> Unknown() =>
            [
                .. comments.Where(c => c.InReplyTo == null).Select(root =>
                {
                    IReadOnlyList<string> ids = [root.Id, .. comments.Where(c => c.InReplyTo == root.Id).Select(c => c.Id)];
                    return new GitHubThread("comment:" + root.Id, root.Id, ids, null, null, VersionOf(ids, null, byId));
                }),
            ];
            if (!options.ReviewThreads) return (new(PrSourceState.Unsupported, "notAsked", "Review threads were not asked for: asking GitHub's GraphQL API is turned off, so whether each is resolved is not known.", []), Unknown());

            var threads = new List<GitHubThread>();
            GitHubAuthor? AuthorOf(string id) => byId.GetValueOrDefault(id)?.Author;
            var cursors = new HashSet<string>(StringComparer.Ordinal);   // where pages were asked for from: one named twice is not asked for again
            var inner = new List<Listed?>();   // how far the comments of each long thread were read
            Listed Cut(string state, string reason, string why) => new(state, reason, why, []);
            string? after = null;
            long? total = null;
            var longer = false;
            for (var page = 1; ; page++)
            {
                ct.ThrowIfCancellationRequested();
                if (page > options.MaxPages) return (Cut(PrSourceState.Truncated, "pageLimit", "Review threads were not read to the end: there are more pages of them than one reading follows."), Once(threads, t => t.Id));
                if (Halt() is { } halt) return (Short(new(halt, Words(halt)), what, [], page > 1), page > 1 ? Once(threads, t => t.Id) : Unknown());
                Sending();
                var answer = await client.ReviewThreadsAsync(at.Host, at.Owner, at.Repo, at.Number, after, ct, principal, plain);
                Reader(answer);
                if (answer.Status == GitHubStatus.Unauthorized && !answer.Authenticated)
                {
                    requests--;   // nothing was sent
                    return (Cut(PrSourceState.Unsupported, "noCredential", "Review threads were not asked for: GitHub answers that only to someone signed in, and no credential is stored. Whether each is resolved is not known."), Unknown());
                }
                graphAsked = true;
                if (answer.Status is GitHubStatus.NotAllowed or GitHubStatus.NameRefused) requests--;
                if (answer.Status == GitHubStatus.RateLimited)
                {
                    limited = true;
                    if (answer.ResetAt is { } reset && (resetAt == null || reset > resetAt)) resetAt = reset;
                }
                if (!answer.Ok)
                {
                    Answered(answer);
                    return (Short(new(answer.Status, answer.Message), what, [], page > 1), page > 1 ? Once(threads, t => t.Id) : Unknown());
                }
                Read(answer.Bytes);
                try
                {
                    using var doc = JsonDocument.Parse(answer.Body!, new JsonDocumentOptions { MaxDepth = 64 });
                    var root = GitHubReadsJson.Thing(doc.RootElement);
                    var errors = GitHubReadsJson.List(root, "errors").ToList();
                    if (errors.Count > 0 && !plain && OptionalRefused(errors))
                    {
                        // GitHub knows no such field: the same page once more without what is asked of each comment beside its number.
                        plain = true;
                        page--;
                        continue;
                    }
                    if (errors.Count > 0)
                    {
                        var often = errors.Any(e => e.ValueKind == JsonValueKind.Object && GitHubReadsJson.Word(e, "type") == "RATE_LIMITED");
                        if (often) limited = true;
                        graphForGood = errors.All(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("type", out var kind) && kind.ValueKind == JsonValueKind.String && GitHubClears.GraphForGood.Contains(kind.GetString()!));
                        return (often ? Cut(PrSourceState.RateLimited, RateLimit, "Review threads were not read: GitHub was asked too often.")
                            : Cut(PrSourceState.Unsupported, "graphqlErrors", "Review threads were not read: GitHub's GraphQL API answered with errors. Whether each is resolved is not known."), page > 1 ? Once(threads, t => t.Id) : Unknown());
                    }
                    var found = GitHubReadsJson.Object(root, "data") is { } data && GitHubReadsJson.Object(data, "repository") is { } repository && GitHubReadsJson.Object(repository, "pullRequest") is { } pr ? pr : (JsonElement?)null;
                    if (found is not { } pullRequest)
                        return (Cut(PrSourceState.Denied, "notVisible", "Review threads were not read: GitHub's GraphQL API shows no such pull request to this credential."), page > 1 ? Once(threads, t => t.Id) : Unknown());
                    // The id here may be of another form than the one the link has from the REST API. That is no sign the pull request moved: only that these threads are not known to be its own.
                    if (GitHubReadsJson.Word(pullRequest, "id") != request.Link.NodeId)
                        return (Cut(PrSourceState.Unsupported, "identityUnconfirmed", "Review threads are not known: GitHub's GraphQL API names the pull request by another id than the link has, so its threads are not taken for this pull request's. Whether each is resolved is not known."), Unknown());
                    var list = GitHubReadsJson.Object(pullRequest, "reviewThreads") ?? throw new FormatException("GitHub's answer leaves out \"reviewThreads\", or gives it as something else.");
                    total = GitHubReadsJson.Int(list, "totalCount") ?? total;
                    foreach (var node in GitHubReadsJson.List(list, "nodes"))
                    {
                        var inside = GitHubReadsJson.Object(node, "comments");
                        List<string> ids = inside is { } c ? [.. GitHubReadsJson.List(c, "nodes").Select(n => Marked(n, AuthorOf, marks)).OfType<string>()] : [];
                        var thread = GitHubReadsJson.Id(node, "id");
                        var count = inside is { } counted ? GitHubReadsJson.Int(counted, "totalCount") : null;
                        var stopped = false;
                        // More comments in the thread than came with it (a hundred do): the rest are asked for where GitHub says they go on, up to as many as are read of one thread.
                        if (inside is { } paged && GitHubReadsJson.Object(paged, "pageInfo") is { } where && GitHubReadsJson.Bool(where, "hasNextPage") == true && GitHubReadsJson.Word(where, "endCursor") is { } from)
                        {
                            var (rest, cut) = await RestOfThreadAsync(thread, from, ids.Count, byId);
                            ids = [.. ids.Concat(rest).Distinct(StringComparer.Ordinal)];
                            inner.Add(cut);
                            stopped = cut != null;
                            if (cut == null && count > ids.Count) longer = true;
                        }
                        // More than were given, and nowhere said to go on from: what the thread holds, and so its version, is not all of it.
                        else if (inside is { } given && GitHubReadsJson.Int(given, "totalCount") > ids.Count) longer = true;
                        // How many it has not said, whether there are more not said, or more said and not where: the thread is not known to be whole.
                        var unsaid = count == null || inside is not { } said || GitHubReadsJson.Object(said, "pageInfo") is not { } pages || GitHubReadsJson.Bool(pages, "hasNextPage") is not { } more || more && GitHubReadsJson.Word(pages, "endCursor") == null;
                        if (unsaid) longer = true;
                        threads.Add(new(thread, ids.FirstOrDefault(), ids, GitHubReadsJson.Bool(node, "isResolved"), GitHubReadsJson.Bool(node, "isOutdated"), VersionOf(ids, count, byId)) { Cut = stopped || unsaid || count > ids.Count, Total = count });
                    }
                    var info = GitHubReadsJson.Object(list, "pageInfo");
                    after = info is { } i && GitHubReadsJson.Bool(i, "hasNextPage") == true ? GitHubReadsJson.Word(i, "endCursor") : null;
                    if (info is { } further && GitHubReadsJson.Bool(further, "hasNextPage") == true && after == null) return (Cut(PrSourceState.Truncated, "nextRefused", "Review threads were not read to the end: GitHub said there are more and not where."), Once(threads, t => t.Id));
                    // Sent on from where a page was asked for already: the same page for ever. The source ends here, cut.
                    if (after != null && !cursors.Add(after)) return (Cut(PrSourceState.Truncated, "nextRefused", "Review threads were not read to the end: GitHub named as the next page one that was asked for already, and it was not asked for again."), Once(threads, t => t.Id));
                }
                catch (FormatException ex) { return (Unread(what, ex), Unknown()); }
                if (after == null) break;
            }
            threads = Once(threads, t => t.Id);
            return (total > threads.Count ? Cut(PrSourceState.Truncated, "serviceLimit", $"Review threads were not read to the end: GitHub counts {total.Value.ToString(CultureInfo.InvariantCulture)} and gave {threads.Count.ToString(CultureInfo.InvariantCulture)}.")
                : Worst([.. inner]) is { Whole: false } part ? part
                : longer ? Cut(PrSourceState.Truncated, "commentLimit", "Review threads were not read whole: one of them has more comments than GitHub gave, or GitHub did not say how many it has or where they go on, so what was said in it later is not known.")
                : Done, threads);
        }

        /// <summary>
        /// Whether GitHub's GraphQL API refused a question for not knowing one of the fields asked of a comment beside its number
        /// (<see cref="GitHubClears.OptionalFields"/>, or the number of the account that edited it): named in the error's
        /// <c>extensions</c>, or in a message that says the field does not exist.
        /// </summary>
        private static bool OptionalRefused(IEnumerable<JsonElement> errors) => errors.Any(e =>
        {
            if (e.ValueKind != JsonValueKind.Object) return false;
            static string? Text(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (e.TryGetProperty("extensions", out var more) && more.ValueKind == JsonValueKind.Object && Text(more, "code") == "undefinedField" && Text(more, "fieldName") is { } field)
                return GitHubClears.OptionalFields.Contains(field) || field == "databaseId" && Text(more, "typeName") is "User" or "Bot";
            return Text(e, "message") is { Length: <= 1000 } said && said.Contains("doesn't exist on type", StringComparison.Ordinal)
                && (GitHubClears.OptionalFields.Any(f => said.Contains("'" + f + "'", StringComparison.Ordinal)) || said.Contains("'databaseId'", StringComparison.Ordinal) && (said.Contains("'User'", StringComparison.Ordinal) || said.Contains("'Bot'", StringComparison.Ordinal)));
        });

        /// <summary>
        /// What GitHub's GraphQL API says of the conversation's comments, or of the reviews, beside their words, into
        /// <paramref name="into"/> by each one's number: a hundred at a request, as many pages as of any list, within the bytes of the
        /// source being read and the reading's other limits. Whatever it comes to, the source stays as the REST API was read for it,
        /// and an answer that is no answer is not counted toward the end of the asking: it is one question, and not what the reading
        /// is for. False when the question can't be asked at all (turned off, or no credential): then nothing is known, and nothing
        /// could have been.
        /// </summary>
        private async Task<bool> FactsAsync(bool ofReviews, IReadOnlyDictionary<string, GitHubAuthor> authors, Dictionary<string, (string Edited, string Minimized, string? Reason)> into)
        {
            if (!options.ReviewThreads) return false;
            var cursors = new HashSet<string>(StringComparer.Ordinal);
            string? after = null;
            for (var page = 1; page <= options.MaxPages && !plain; page++)
            {
                ct.ThrowIfCancellationRequested();
                if (Halt() != null) return true;
                Sending();
                var answer = await client.CommentFactsAsync(at.Host, at.Owner, at.Repo, at.Number, ofReviews, after, ct, principal);
                Reader(answer);
                if (answer.Status == GitHubStatus.Unauthorized && !answer.Authenticated)
                {
                    requests--;   // nothing was sent
                    return false;
                }
                if (answer.Status is GitHubStatus.NotAllowed or GitHubStatus.NameRefused) requests--;
                if (answer.Status == GitHubStatus.RateLimited)
                {
                    limited = true;
                    if (answer.ResetAt is { } reset && (resetAt == null || reset > resetAt)) resetAt = reset;
                }
                if (!answer.Ok) return true;
                Read(answer.Bytes);
                try
                {
                    using var doc = JsonDocument.Parse(answer.Body!, new JsonDocumentOptions { MaxDepth = 64 });
                    var root = GitHubReadsJson.Thing(doc.RootElement);
                    var errors = GitHubReadsJson.List(root, "errors").ToList();
                    if (errors.Count > 0)
                    {
                        if (errors.Any(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("type", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == "RATE_LIMITED")) limited = true;
                        if (OptionalRefused(errors)) plain = true;
                        return true;
                    }
                    // Only this pull request's, by the id the link has.
                    if (GitHubReadsJson.Object(root, "data") is not { } data || GitHubReadsJson.Object(data, "repository") is not { } repository || GitHubReadsJson.Object(repository, "pullRequest") is not { } pr
                        || GitHubReadsJson.Word(pr, "id") != request.Link.NodeId || GitHubReadsJson.Object(pr, ofReviews ? "reviews" : "comments") is not { } list) return true;
                    var (taken, found) = (0, new Dictionary<string, (string Edited, string Minimized, string? Reason)>(StringComparer.Ordinal));
                    foreach (var node in GitHubReadsJson.List(list, "nodes"))
                    {
                        if (++taken > 100) break;
                        Marked(node, id => authors.GetValueOrDefault(id), found);
                    }
                    // Said of one twice and not the same: what is worse for it stands (as within one answer).
                    foreach (var (id, mark) in found) into[id] = into.TryGetValue(id, out var was) ? (WorseMark(was.Edited, mark.Edited), WorseMark(was.Minimized, mark.Minimized), was.Reason ?? mark.Reason) : mark;
                    after = GitHubReadsJson.Object(list, "pageInfo") is { } info && GitHubReadsJson.Bool(info, "hasNextPage") == true ? GitHubReadsJson.Word(info, "endCursor") : null;
                }
                catch (FormatException) { return true; }
                if (after == null || !cursors.Add(after)) return true;
            }
            return true;
        }

        private static string WorseMark(string a, string b) => a == b ? a : a == GitHubMark.Yes || b == GitHubMark.Yes ? GitHubMark.Yes : GitHubMark.Unknown;

        /// <summary>
        /// The number of one comment of a thread as GitHub's GraphQL API gives it, and beside it what that says of the comment
        /// (<see cref="GitHubMark"/>), kept by the number for the comment on a line it is.
        /// </summary>
        private static string? Marked(JsonElement node, Func<string, GitHubAuthor?> authorOf, Dictionary<string, (string Edited, string Minimized, string? Reason)> marks)
        {
            if (GitHubReadsJson.IdOrNull(node, "databaseId") is not { } id) return null;
            var minimized = node.TryGetProperty("isMinimized", out var hidden) ? hidden.ValueKind switch { JsonValueKind.True => GitHubMark.Yes, JsonValueKind.False => GitHubMark.No, _ => GitHubMark.Unknown } : GitHubMark.Unknown;
            var reason = minimized == GitHubMark.Yes && node.TryGetProperty("minimizedReason", out var why) && why.ValueKind == JsonValueKind.String ? GitHubText.Plain(why.GetString(), 40) : null;
            var edited = GitHubMark.Unknown;
            if (node.TryGetProperty("editor", out var editor))
            {
                // Nobody edited it: no editor, and no time of an edit. An editor that is gone leaves the time.
                if (editor.ValueKind == JsonValueKind.Null) edited = node.TryGetProperty("lastEditedAt", out var at) && at.ValueKind == JsonValueKind.Null ? GitHubMark.No : GitHubMark.Unknown;
                else if (editor.ValueKind == JsonValueKind.Object && editor.TryGetProperty("databaseId", out var who) && who.ValueKind == JsonValueKind.Number && who.TryGetInt64(out var number) && number > 0
                    && authorOf(id) is { Known: true } author)
                    edited = number.ToString(CultureInfo.InvariantCulture) == author.Id ? GitHubMark.No : GitHubMark.Yes;
            }
            // Said twice and not the same (a page read twice while it changed): what is worse for the comment stands.
            marks[id] = marks.TryGetValue(id, out var was) ? (WorseMark(was.Edited, edited), WorseMark(was.Minimized, minimized), was.Reason ?? reason) : (edited, minimized, reason);
            return id;
        }

        /// <summary>
        /// The ids of the comments of one thread after those that came with it, a hundred at a request, until GitHub says there are no
        /// more, the thread has as many as are read of one (<see cref="GitHubReadOptions.MaxThreadComments"/>: then "commentLimit"), or
        /// the reading may ask no more. What it returns beside the ids is how the thread was cut short; null when it was read whole.
        /// </summary>
        private async Task<(List<string> Ids, Listed? Cut)> RestOfThreadAsync(string thread, string after, int have, IReadOnlyDictionary<string, GitHubReviewComment> byId)
        {
            const string what = "The comments of a review thread";
            var ids = new List<string>();
            var cursors = new HashSet<string>(StringComparer.Ordinal) { after };
            for (string? cursor = after; cursor != null;)
            {
                ct.ThrowIfCancellationRequested();
                if (have + ids.Count >= options.MaxThreadComments)
                    return (ids, new(PrSourceState.Truncated, "commentLimit", $"Review threads were not read whole: one of them has more comments than are read of one thread ({options.MaxThreadComments.ToString(CultureInfo.InvariantCulture)}), so what was said in it later is not known.", []));
                if (Halt() is { } halt) return (ids, Short(new(halt, Words(halt)), what, [], true));
                Sending();
                var answer = await client.ThreadCommentsAsync(at.Host, thread, cursor, ct, principal, plain);
                Reader(answer);
                if (answer.Status is GitHubStatus.NotAllowed or GitHubStatus.NameRefused || answer.Status == GitHubStatus.Unauthorized && !answer.Authenticated) requests--;   // nothing was sent
                if (answer.Status == GitHubStatus.RateLimited)
                {
                    limited = true;
                    if (answer.ResetAt is { } reset && (resetAt == null || reset > resetAt)) resetAt = reset;
                }
                if (!answer.Ok)
                {
                    Answered(answer);
                    return (ids, Short(new(answer.Status, answer.Message), what, [], true));
                }
                Read(answer.Bytes);
                using var doc = JsonDocument.Parse(answer.Body!, new JsonDocumentOptions { MaxDepth = 64 });
                var root = GitHubReadsJson.Thing(doc.RootElement);
                if (!plain && GitHubReadsJson.List(root, "errors").ToList() is { Count: > 0 } refused && OptionalRefused(refused))
                {
                    plain = true;
                    continue;
                }
                if (GitHubReadsJson.List(root, "errors").ToList() is { Count: > 0 } errors)
                {
                    graphForGood = errors.All(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("type", out var kind) && kind.ValueKind == JsonValueKind.String && GitHubClears.GraphForGood.Contains(kind.GetString()!));
                    return (ids, new(PrSourceState.Unsupported, "graphqlErrors", "Review threads were not read whole: GitHub's GraphQL API answered with errors when asked for the rest of a thread's comments.", []));
                }
                // Only the very thread that was asked for: anything else is not gone by.
                if (GitHubReadsJson.Object(root, "data") is not { } data || GitHubReadsJson.Object(data, "node") is not { } node || GitHubReadsJson.Word(node, "id") != thread || GitHubReadsJson.Object(node, "comments") is not { } comments)
                    return (ids, new(PrSourceState.Unsupported, "unread", "Review threads were not read whole: asked for the rest of a thread's comments, GitHub's GraphQL API answered with something else.", []));
                var before = ids.Count;
                ids.AddRange(GitHubReadsJson.List(comments, "nodes").Select(n => Marked(n, id => byId.GetValueOrDefault(id)?.Author, marks)).OfType<string>());
                cursor = GitHubReadsJson.Object(comments, "pageInfo") is { } info && GitHubReadsJson.Bool(info, "hasNextPage") == true ? GitHubReadsJson.Word(info, "endCursor") : null;
                if (cursor != null && (ids.Count == before || !cursors.Add(cursor)))
                    return (ids, new(PrSourceState.Truncated, "nextRefused", "Review threads were not read whole: GitHub said a thread has more comments and gave none of them, or sent on to where it had been asked from already.", []));
            }
            return (ids, null);
        }

        // ---------------------------------------------------------------- what the branch requires

        /// <summary>The most required checks that are kept of one branch.</summary>
        private const int MaxRequiredChecks = 500;

        private async Task<(Listed, GitHubHostPolicy?)> PolicyAsync(string branch)
        {
            const string what = "What GitHub requires of the branch";
            var checks = new List<GitHubRequiredCheck>();
            var types = new List<string>();
            bool? isProtected = null, strict = null;
            int? approvals = null;
            static string? App(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var id) && id > 0 ? id.ToString(CultureInfo.InvariantCulture) : null;
            void Approvals(int? n) => approvals = n == null ? approvals : Math.Max(approvals ?? 0, n.Value);
            void Strict(bool? s) => strict = s == null ? strict : strict == true || s.Value;
            // What is asked of reviews beyond a number of approvals: on when either way of requiring says so, off when one says so and none says on.
            bool? codeOwners = null, lastPush = null, resolved = null, dismiss = null;
            static bool? Either(bool? was, bool? now) => now == null ? was : was == true || now.Value;
            var blocks = new List<string>();
            void Blocks(string what)
            {
                if (!blocks.Contains(what) && blocks.Count < 100) blocks.Add(what);
            }
            // Whether a value turns something on: anything but false, nothing, zero, an empty text or list, or an object that says it is not enabled.
            static bool On(JsonElement v) => v.ValueKind switch
            {
                JsonValueKind.False or JsonValueKind.Null or JsonValueKind.Undefined => false,
                JsonValueKind.Number => !(v.TryGetInt64(out var n) && n == 0),
                JsonValueKind.String => v.GetString()!.Length > 0,
                JsonValueKind.Array => v.GetArrayLength() > 0,
                JsonValueKind.Object => !v.TryGetProperty("enabled", out var enabled) || enabled.ValueKind is not (JsonValueKind.False or JsonValueKind.Null),
                _ => true,
            };
            var unknown = new List<string>();
            // Only a plain word of GitHub's is repeated in a sentence; anything else is "unknown".
            void Unknown(string type)
            {
                var word = type.Length <= 100 && type.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ':') ? type : GitHubAuthor.Unknown;
                if (!unknown.Contains(word)) unknown.Add(word);
            }

            var rules = await ListAsync(GitHubEndpoints.BranchRules(at.Owner, at.Repo, branch), "The rules that apply to the branch");
            var about = await ThingAsync(GitHubEndpoints.Branch(at.Owner, at.Repo, branch), "The branch");
            Listed? protection = null;
            try
            {
                foreach (var rule in rules.Items)
                {
                    var type = GitHubText.Plain(GitHubReadsJson.Word(rule, "type"), 100) ?? GitHubAuthor.Unknown;
                    if (!types.Contains(type) && types.Count < 100) types.Add(type);
                    // Which kinds are understood is said in one place (GitHubRules); any other, listed there as not understood or not listed at all, is not.
                    if (!GitHubRules.Understood(type)) Unknown(type);
                    else if (GitHubRules.MayBlockMerge.Contains(type)) Blocks(type);
                    if (GitHubReadsJson.Object(rule, "parameters") is not { } parameters) continue;
                    // Of the two kinds that are read, every parameter has a place or is known to ask nothing; one that is on and has neither is a requirement that is not read.
                    if (type == "required_status_checks")
                    {
                        foreach (var parameter in parameters.EnumerateObject())
                            if (parameter.Name is not ("strict_required_status_checks_policy" or "required_status_checks" or "do_not_enforce_on_create") && On(parameter.Value)) Unknown(type + ":" + parameter.Name);
                        Strict(GitHubReadsJson.Bool(parameters, "strict_required_status_checks_policy"));
                        checks.AddRange(GitHubReadsJson.List(parameters, "required_status_checks").Select(c => new GitHubRequiredCheck(GitHubText.Line(GitHubReadsJson.Word(c, "context"), "(no name)"), App(c, "integration_id"), "rules") { NameDigest = GitHubText.NameDigest(GitHubReadsJson.Word(c, "context")) }));
                    }
                    else if (type == "pull_request")
                    {
                        Approvals(GitHubReadsJson.Int(parameters, "required_approving_review_count"));
                        codeOwners = Either(codeOwners, GitHubReadsJson.Bool(parameters, "require_code_owner_review"));
                        lastPush = Either(lastPush, GitHubReadsJson.Bool(parameters, "require_last_push_approval"));
                        resolved = Either(resolved, GitHubReadsJson.Bool(parameters, "required_review_thread_resolution"));
                        dismiss = Either(dismiss, GitHubReadsJson.Bool(parameters, "dismiss_stale_reviews_on_push"));
                        foreach (var parameter in parameters.EnumerateObject())
                        {
                            if (parameter.Name is "required_approving_review_count" or "require_code_owner_review" or "require_last_push_approval" or "required_review_thread_resolution" or "dismiss_stale_reviews_on_push" || !On(parameter.Value)) continue;
                            // UNVERIFIED: that the ways a pull request may be merged are given as a list of "merge", "squash" and "rebase". One that leaves a way out asks no check and no review, and may refuse a merge.
                            if (parameter.Name != "allowed_merge_methods") Unknown(type + ":" + parameter.Name);
                            else if (parameter.Value.ValueKind != JsonValueKind.Array || new[] { "merge", "squash", "rebase" }.Any(way => !parameter.Value.EnumerateArray().Any(m => m.ValueKind == JsonValueKind.String && m.GetString() == way)))
                                Blocks("pull_request:allowed_merge_methods");
                        }
                    }
                }
                if (about.Root is { } b)
                {
                    isProtected = GitHubReadsJson.Bool(b, "protected");
                    if (isProtected == null) about = new(PrSourceState.Unsupported, "unread", $"{what} was not read: GitHub's answer doesn't say whether the branch is protected.", []);
                }
                if (isProtected == true)
                {
                    protection = await ThingAsync(GitHubEndpoints.Protection(at.Owner, at.Repo, branch), "The branch's protection");
                    if (protection.Root is { } p)
                    {
                        if (GitHubReadsJson.Object(p, "required_status_checks") is { } required)
                        {
                            Strict(GitHubReadsJson.Bool(required, "strict"));
                            var named = GitHubReadsJson.List(required, "checks").Select(c => new GitHubRequiredCheck(GitHubText.Line(GitHubReadsJson.Word(c, "context"), "(no name)"), App(c, "app_id"), "protection") { NameDigest = GitHubText.NameDigest(GitHubReadsJson.Word(c, "context")) }).ToList();
                            checks.AddRange(named.Count > 0 ? named : GitHubReadsJson.List(required, "contexts").Where(c => c.ValueKind == JsonValueKind.String).Select(c => new GitHubRequiredCheck(GitHubText.Line(c.GetString(), "(no name)"), null, "protection") { NameDigest = GitHubText.NameDigest(c.GetString()) }));
                        }
                        if (GitHubReadsJson.Object(p, "required_pull_request_reviews") is { } reviews)
                        {
                            Approvals(GitHubReadsJson.Int(reviews, "required_approving_review_count"));
                            codeOwners = Either(codeOwners, GitHubReadsJson.Bool(reviews, "require_code_owner_reviews"));
                            lastPush = Either(lastPush, GitHubReadsJson.Bool(reviews, "require_last_push_approval"));
                            dismiss = Either(dismiss, GitHubReadsJson.Bool(reviews, "dismiss_stale_reviews"));
                            // Who may dismiss a review or pass the requirement by asks nothing of the pull request; anything else that is on and has no place is not read.
                            foreach (var asked in reviews.EnumerateObject())
                                if (asked.Name is not ("url" or "required_approving_review_count" or "require_code_owner_reviews" or "require_last_push_approval" or "dismiss_stale_reviews" or "dismissal_restrictions" or "bypass_pull_request_allowances") && On(asked.Value))
                                    Unknown("protection:required_pull_request_reviews:" + asked.Name);
                        }
                        // Everything else a protection turns on. What is known to ask nothing of a pull request is passed over; what has a place is put there
                        // (threads resolved; what may keep a merge back without asking a check or a review, as the same thing is said of a ruleset); the rest is a requirement that is not read.
                        foreach (var setting in p.EnumerateObject())
                        {
                            if (setting.Name is "required_status_checks" or "required_pull_request_reviews" or "enforce_admins" or "allow_force_pushes" or "allow_deletions" or "block_creations" or "allow_fork_syncing") continue;
                            if (setting.Value.ValueKind != JsonValueKind.Object) continue;
                            var on = On(setting.Value);
                            if (setting.Name == "required_conversation_resolution") resolved = Either(resolved, on);
                            else if (!on) continue;
                            else if (setting.Name is "required_signatures" or "required_linear_history" or "lock_branch" or "restrictions") Blocks("protection:" + setting.Name);
                            else Unknown("protection:" + setting.Name);
                        }
                    }
                }
            }
            catch (FormatException ex) { return (Unread(what, ex), null); }
            var read = Worst(rules, about, protection);
            // Rules of a kind that is not read may require anything (a workflow, a scan, a deployment). Then what is required is not known, whatever else was read.
            if (read.Whole && unknown.Count > 0)
                read = new(PrSourceState.Unsupported, "unknownRule", $"The branch has rules of kinds LlamaTree does not read ({string.Join(", ", unknown.Take(20))}{(unknown.Count > 20 ? ", and more" : "")}), and what those require is not known.", []);
            // What is said here is what was read. When not all of it was, the source says so, and nothing is taken to be all GitHub requires.
            var all = checks.Distinct().ToList();
            if (read.Whole && all.Count > MaxRequiredChecks)
                read = new(PrSourceState.Truncated, "checkLimit", $"GitHub requires more checks of the branch than are kept ({MaxRequiredChecks.ToString(CultureInfo.InvariantCulture)}), so not all of them are known here.", []);
            var policy = new GitHubHostPolicy(isProtected, [.. all.Take(MaxRequiredChecks)], strict, approvals, types)
            {
                CodeOwnerReview = codeOwners, LastPushApproval = lastPush, ThreadResolution = resolved, DismissStaleReviews = dismiss, MayBlockMerge = blocks,
            };
            return (read.Whole ? read : read with { Why = $"{what} is not known. {read.Why}" }, policy);
        }
    }
}
