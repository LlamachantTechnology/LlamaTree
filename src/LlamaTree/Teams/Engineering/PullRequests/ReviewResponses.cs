using System.Globalization;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

// Only short public summaries entered for this purpose. No excerpts, logs,
// evidence paths or links are inferred from the review or the worker's output.
internal sealed record ReplySummary(string Finding, string Change, string Checks, string Unsupported, string Remaining);
internal sealed record RetryCost(string Approval, int Minutes, DateTime Expires);
internal sealed record ResponseReading(PrSnapshot Snapshot, PrObservation Observation, string Actor, bool CanReply, RetryCost? Retry);

internal interface IResponseHost
{
    Task<ResponseReading> ReadAsync(PrLink link, CancellationToken ct);
    Task<HostDelivery> PostAsync(PrLink link, string? root, string body, CancellationToken ct);
    Task<HostDelivery> RetryAsync(PrLink link, string run, CancellationToken ct);
}

internal sealed record ResponsePreview(ActionIntent Intent, string Url, string? Root, ReplySummary? Summary, string? Body,
    string? Marker, string? Workflow, RetryCost? Cost);
internal sealed record ResponseResult(string Status, string Message, RemoteReceipt? Receipt = null);

/// <summary>
/// Offers only replies and one retry of the failed jobs of a particular run.
/// Journal subject membership comes from the watcher. Re-reading here cannot
/// assign a subject to a different watch or confer the right to send.
/// </summary>
internal sealed class ReviewResponses(string dataFolder, EngineeringJournal journal, PrLink link, PrAddress address,
    IResponseHost host, TimeProvider? time = null)
{
    private readonly RemoteActionQueue queue = new(journal, link);
    private DateTime Now => (time ?? TimeProvider.System).GetUtcNow().UtcDateTime;
    private static string Key(string kind, object value) => PublicationService.Hash("response." + kind, value);
    private static void Need(bool holds, string why)
    {
        if (!holds) throw new ArgumentException(why);
    }

    private void Enabled()
    {
        Need(EngineeringFeature.Enabled(dataFolder) && link is { Number: not null, Problem: null, Host: "github.com" } &&
            link.HeadRepositoryId == link.BaseRepositoryId && address.Host == link.Host && address.Number == link.Number &&
            GitHubNames.Owner(address.Owner) && GitHubNames.Repo(address.Repo), "Choose the verified pull request in Engineering Runs.");
    }

    private async Task<ResponseReading> Read(string kind, CancellationToken ct)
    {
        Enabled();
        var r = await host.ReadAsync(link, ct);
        var (s, o) = (r.Snapshot, r.Observation);
        var age = Now - s.FetchedAt;
        Need(age >= TimeSpan.Zero && age <= MaySend.Life && s.Problem == null && s.Lifecycle == PrLifecycle.Open &&
            PullRequestChecks.OfOnePullRequest(link, s, o) && FactRules.Id(r.Actor) && r.Actor != GitHubAuthor.Unknown &&
            o.Pull.Pull is { State: "open", Merged: not true } pull && pull.Base.Repo?.FullName == $"{address.Owner}/{address.Repo}" &&
            "refs/heads/" + pull.Base.Ref == link.BaseRef && "refs/heads/" + pull.Head.Ref == link.HeadRef,
            "Refresh this pull request with the authorized account.");
        bool Whole(string source) => s.Sources.Any(p => p.Source == source && p.State == PrSourceState.Complete) &&
            !o.Cuts.Any(c => c.Source == source);
        Need(Whole(PrSource.Pull) && kind switch
        {
            RemoteWhat.WorkflowAttempt => Whole(PrSource.Actions),
            RemoteWhat.Thread => Whole(PrSource.Threads) && Whole(PrSource.ReviewComments),
            RemoteWhat.PullRequest => Whole(PrSource.Conversation),
            _ => false
        }, "The current host reading is incomplete.");
        return r;
    }

    private ActionIntent Intent(ResponseReading read, string id, string operation, RemoteExpectation expected,
        string? digest, string decision, string? workflow = null)
    {
        var s = read.Snapshot;
        var permit = Key("approval", new { id, operation, expected, digest, decision, read.Actor, s.Head, s.Base, link.Fingerprint, address });
        List<string> basis = [link.Fingerprint, Key("actor", read.Actor), Key("base", s.Base), decision];
        if (workflow != null) basis.Add(Key("workflow", workflow));
        var action = new ActionIntent(id, operation, new(link.Host, link.BaseRepositoryId, null, expected.Name),
            [expected], s.Head, digest, new(AuthorizationKind.Confirmation, permit), basis, DispatchStatus.Prepared, null);
        if (action.Problem is { } problem) throw new ArgumentException(problem);
        return action;
    }

    private static bool Public(string words)
    {
        if (string.IsNullOrWhiteSpace(words) || words.Length > 200 || JournalSecrets.In(words) || JournalSecrets.Personal(words) ||
            words.Any(c => !char.IsLetterOrDigit(c) && !" ,.!?()+-’'".Contains(c))) return false;
        string[] privateWords = ["hidden test", "prompt", "password", "token", "secret", "credential", "private key"];
        return !privateWords.Any(t => words.Contains(t, StringComparison.OrdinalIgnoreCase)) &&
            !words.Split(' ').Any(part => part.Length > 40 || part.TrimEnd('.').Contains('.'));
    }

    private static string Marker(string id) => "<!-- llamatree-" + Key("marker", id)[7..] + " -->";
    private static GitHubThread Thread(PrObservation o, string subject)
    {
        if (o.Threads.Where(t => t.Id == subject).ToArray() is not [{ Cut: false, RootCommentId: { } root } thread] ||
            thread.CommentIds.Count == 0 || thread.CommentIds[0] != root || thread.Total != thread.CommentIds.Count ||
            thread.CommentIds.Distinct().Count() != thread.CommentIds.Count ||
            !long.TryParse(root, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0 ||
            !thread.CommentIds.All(id => o.ReviewComments.Count(c => c.Id == id &&
                (id == root ? c.InReplyTo == null : c.InReplyTo == root)) == 1))
            throw new ArgumentException("Read the whole inline thread before replying.");
        return thread;
    }

    public async Task<ResponsePreview> ReplyAsync(string id, string? threadId, ReplySummary summary, CancellationToken ct = default)
    {
        Need(new[] { summary.Finding, summary.Change, summary.Checks, summary.Unsupported, summary.Remaining }.All(Public),
            "Use brief public text without private material, paths or links.");
        var kind = threadId == null ? RemoteWhat.PullRequest : RemoteWhat.Thread;
        var read = await Read(kind, ct);
        var o = read.Observation;
        Need(read.CanReply, "The current account may not reply.");
        string? root = null;
        string version;
        if (threadId != null)
        {
            var thread = Thread(o, threadId);
            Need(thread is { Resolved: false, Outdated: false } && read.Snapshot.Threads.Any(t =>
                t.Id == thread.Id && t.Version == thread.Version && t.Resolved == false && t.Outdated == false),
                "Review the changed, resolved or outdated thread on GitHub.");
            root = thread.RootCommentId;
            version = Key("thread", new { thread, Comments = o.ReviewComments.Where(c => thread.CommentIds.Contains(c.Id))
                .Select(c => new { c.Id, c.Body.Digest, c.UpdatedAt, Author = c.Author.Id, c.EditedByAnother, c.Minimized }) });
        }
        else version = Key("conversation", o.Conversation.Select(c => new { c.Id, c.Body.Digest, c.UpdatedAt, Author = c.Author.Id }));
        var words = $"{summary.Finding}\n\n{summary.Change} ({read.Snapshot.Head}).\n\nChecks: {summary.Checks}.\n" +
            $"Not covered: {summary.Unsupported}.\nCI: {summary.Remaining}.";
        var content = EngineeringJournal.ContentDigest(words);
        var markerKey = Key("reply", new { link.Fingerprint, threadId, content });
        var marker = Marker(markerKey);
        var body = words + "\n\n" + marker;
        var action = Intent(read, id, ActionOperation.Reply, new(kind, threadId ?? link.NodeId!, version),
            GitHubBody.Of(body, body.Length).Digest, markerKey);
        return new(action, address.Url + (root == null ? "" : "#discussion_r" + root), root, summary, body, marker, null, null);
    }

    private static GitHubWorkflowRun Run(ResponseReading r, string id)
    {
        var attempts = r.Snapshot.Attempts.Where(a => a.RunId == id).OrderByDescending(a => a.Attempt).ToArray();
        if (!long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0 ||
            attempts.Length == 0 || r.Observation.Runs.Where(a => a.RunId == id).ToArray() is not [{ WorkflowId: not null } run] ||
            run.Commit != r.Snapshot.Head || attempts[0] is not { } latest || !FactRules.Id(run.WorkflowId) ||
            (latest.WorkflowId, latest.Attempt, latest.Commit, latest.Status, latest.Conclusion) !=
            (run.WorkflowId, run.Attempt, run.Commit, run.Status, run.Conclusion))
            throw new ArgumentException("Read the failed run and its current attempt on this commit.");
        return run;
    }

    public async Task<ResponsePreview> RetryAsync(string id, string runId, CancellationToken ct = default)
    {
        var read = await Read(RemoteWhat.WorkflowAttempt, ct);
        var run = Run(read, runId);
        Need(run is { Status: PrCheckStatus.Completed, Conclusion: PrConclusion.Failure } &&
            read.Retry is { Minutes: > 0 } cost && FactRules.Id(cost.Approval) &&
            cost.Expires.Kind == DateTimeKind.Utc && cost.Expires > Now,
            "A retry needs the current failed attempt and an unexpired cost approval.");
        var action = Intent(read, id, ActionOperation.RetryWorkflow, new(RemoteWhat.WorkflowAttempt, runId,
            run.Attempt.ToString(CultureInfo.InvariantCulture)), null, Key("cost", read.Retry!), run.WorkflowId);
        return new(action, $"https://{address.Host}/{address.Owner}/{address.Repo}/actions/runs/{runId}",
            null, null, null, null, run.WorkflowId, read.Retry);
    }

    public async Task<ResponseResult> SendAsync(ResponsePreview shown, JournalPerson? by, CancellationToken ct = default)
    {
        var action = shown.Intent;
        string id = action.OperationId;
        try
        {
            Enabled();
            if (queue.Find(id) is { } prior)
            {
                Need(prior.Payload == action.Payload, "This operation already belongs to another preview.");
                if (prior.Status != DispatchStatus.Prepared) return await RecoverAsync(id, ct);
            }
            Need(action.Operation is ActionOperation.Reply or ActionOperation.RetryWorkflow &&
                action.Destination.Subject != null && action.Expected.Count == 1, "Choose a reply or a retry.");
            await queue.DispatchAsync(action, by, async () =>
            {
                var state = queue.State();
                Need(!state.Actions.Any(a => a.OperationId != id && a.Operation == action.Operation &&
                    a.Status is DispatchStatus.Dispatched or DispatchStatus.Unknown && a.Destination == action.Destination &&
                    a.Expected[0].What == action.Expected[0].What && state.Note(a.OperationId)?.Link == link.Fingerprint),
                    "An earlier action on this subject is uncertain. Reconcile it first.");
                var fresh = action.Operation == ActionOperation.Reply
                    ? await ReplyAsync(id, action.Expected[0].What == RemoteWhat.Thread ? action.Destination.Subject : null,
                        shown.Summary ?? throw new ArgumentException("Review the exact reply."), ct)
                    : await RetryAsync(id, action.Destination.Subject!, ct);
                Need(fresh.Intent.Payload == action.Payload && Key("shown", shown) == Key("shown", fresh),
                    "The reply, thread, permission, cost or failed attempt changed. Review it again.");
                Enabled();
                if (fresh.Body != null) return () => host.PostAsync(link, fresh.Root, fresh.Body, ct);
                return () => host.RetryAsync(link, fresh.Intent.Destination.Subject!, ct);
            }, ct);
        }
        catch (ArgumentException ex) { return new(DispatchStatus.Denied, ex.Message); }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or HttpRequestException)
        {
            return new(DispatchStatus.Unknown, "Read the saved action and the host again.");
        }
        return await RecoverAsync(id, ct);
    }

    // Match individual receipts. Do not suppress all later comments from the
    // signed-in account or let a copied marker silence someone else's request.
    internal PrFeedbackSorted Feedback(PrFeedbackAsk ask)
    {
        Enabled();
        var own = new HashSet<string>(StringComparer.Ordinal);
        var state = queue.State();
        if (ask.Link == link && ask.Observation is { } o)
        foreach (var action in state.Actions.Where(a => a.Operation == ActionOperation.Reply &&
            a.Receipt != null && state.Note(a.OperationId)?.Link == link.Fingerprint))
        {
            var id = action.Receipt!.Value;
            bool Matches(string actor, string body) => action.BodyDigest == body && action.Decisions.Contains(Key("actor", actor));
            if (action.Expected[0].What == RemoteWhat.Thread &&
                o.Threads.Any(t => t.Id == action.Destination.Subject && t.CommentIds.Contains(id)) &&
                o.ReviewComments.Any(c => c.Id == id && Matches(c.Author.Id, c.Body.Digest)))
                own.Add(FeedbackKind.ReviewComment + "\n" + id);
            if (action.Expected[0].What == RemoteWhat.PullRequest &&
                o.Conversation.Any(c => c.Id == id && Matches(c.Author.Id, c.Body.Digest)))
                own.Add(FeedbackKind.Comment + "\n" + id);
        }
        return PullRequestFeedback.Sort(ask with { OwnReplies = own });
    }

    private sealed record Comment(string Id, GitHubAuthor Author, GitHubBody Body, bool Held);

    private static string? CommentId(ResponseReading r, ActionIntent action, RemoteExpectation expected)
    {
        var o = r.Observation;
        var thread = expected.What == RemoteWhat.Thread ? Thread(o, expected.Name) : null;
        IEnumerable<Comment> comments = thread == null
            ? o.Conversation.Select(c => new Comment(c.Id, c.Author, c.Body, GitHubMark.Holds(c.EditedByAnother) || GitHubMark.Holds(c.Minimized)))
            : o.ReviewComments.Where(c => c.InReplyTo == thread.RootCommentId && thread.CommentIds.Contains(c.Id))
                .Select(c => new Comment(c.Id, c.Author, c.Body, GitHubMark.Holds(c.EditedByAnother) || GitHubMark.Holds(c.Minimized)));
        var markers = action.Decisions.Where(Canonical.IsDigest).Select(Marker).ToList();
        Comment? found = null;
        foreach (var comment in comments)
        {
            if (comment.Body.Cut || !comment.Body.Said) return null;
            if (!markers.Any(m => comment.Body.Text.Contains(m, StringComparison.Ordinal))) continue;
            if (found != null || !comment.Author.Known || comment.Author.Id != r.Actor || comment.Held ||
                comment.Body.Digest != action.BodyDigest) return null;
            found = comment;
        }
        return found?.Id;
    }

    public async Task<ResponseResult> RecoverAsync(string id, CancellationToken ct = default)
    {
        Enabled();
        var action = queue.Find(id) ?? throw new ArgumentException("No saved operation for this link.");
        var expected = action.Expected.Single();
        var retry = action.Operation == ActionOperation.RetryWorkflow;
        Need((retry || action.Operation == ActionOperation.Reply) && action.Decisions.Contains(link.Fingerprint),
            "Read this reply or retry on the original pull request.");
        if (action.Status is not (DispatchStatus.Unknown or DispatchStatus.Dispatched))
            return new(action.Status, "This is the recorded outcome. No new request was sent.", action.Receipt);
        RemoteReceipt? receipt = null;
        try
        {
            var seen = await Read(expected.What, ct);
            Need(seen.Snapshot.Head == action.Commit && action.Decisions.Contains(Key("base", seen.Snapshot.Base)) &&
                action.Decisions.Contains(Key("actor", seen.Actor)), "The account or pull request changed.");
            if (retry)
            {
                var run = Run(seen, expected.Name);
                if (action.Decisions.Contains(Key("workflow", run.WorkflowId!)) &&
                    int.TryParse(expected.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var before) && run.Attempt == before + 1)
                    receipt = new(RemoteWhat.WorkflowAttempt, run.RunId, run.Attempt.ToString(CultureInfo.InvariantCulture), Now);
            }
            else if (CommentId(seen, action, expected) is { } comment) receipt = new(RemoteWhat.Comment, expected.Name, comment, Now);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or HttpRequestException or ArgumentException)
        {
            // An unavailable, incomplete or changed reading cannot justify sending twice.
        }
        var saved = queue.Reconcile(action, receipt);
        return new(saved.Status, saved.Receipt == null ? "Check the action on GitHub. Delivery is ambiguous and will not be repeated."
            : retry ? "The next attempt was observed. The earlier failure remains unexplained." : "The exact reply was observed.",
            saved.Receipt);
    }
}
