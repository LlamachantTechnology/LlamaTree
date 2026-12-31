using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>The things LlamaTree can do on a host. Merging, closing, approving and deleting a branch are not among them.</summary>
internal static class ActionOperation
{
    /// <summary>Move one branch forward to one commit.</summary>
    public const string Push = "push";
    /// <summary>Open a draft pull request for a branch that is there.</summary>
    public const string CreateDraft = "createDraft";
    /// <summary>Post a reply: in a review thread, or in the conversation.</summary>
    public const string Reply = "reply";
    /// <summary>Ask for a failed go at a workflow to be run again.</summary>
    public const string RetryWorkflow = "retryWorkflow";
    /// <summary>Mark a review thread resolved.</summary>
    public const string ResolveThread = "resolveThread";

    public static readonly IReadOnlyList<string> All = [Push, CreateDraft, Reply, RetryWorkflow, ResolveThread];
}

/// <summary>What on the host something is expected of, or was seen of.</summary>
internal static class RemoteWhat
{
    /// <summary>A ref, by its full name: the commit it is at.</summary>
    public const string Ref = "ref";
    /// <summary>The pull request from one branch into another, by both repositories and both refs (<see cref="ActionIntent.PullName"/>): its own id.</summary>
    public const string PullRequest = "pullRequest";
    /// <summary>A review thread or a conversation, by its id: its version.</summary>
    public const string Thread = "thread";
    /// <summary>A workflow run, by its id: which go at it is the latest.</summary>
    public const string WorkflowAttempt = "workflowAttempt";
    /// <summary>A comment, by the mark the action leaves in it: its id.</summary>
    public const string Comment = "comment";

    public static readonly IReadOnlyList<string> All = [Ref, PullRequest, Thread, WorkflowAttempt, Comment];
}

/// <summary>Who allowed an action. An exception the person recorded for a result here is not among them: it allows nothing on a host.</summary>
internal static class AuthorizationKind
{
    /// <summary>The person confirmed this very action, having been shown it.</summary>
    public const string Confirmation = "confirmation";
    /// <summary>A grant the person stored covers it.</summary>
    public const string Grant = "grant";

    public static readonly IReadOnlyList<string> All = [Confirmation, Grant];
}

/// <summary>How far an action has got.</summary>
internal static class DispatchStatus
{
    /// <summary>Kept, and not sent.</summary>
    public const string Prepared = "prepared";
    /// <summary>Sent. Whether the host took it isn't known until it is read back.</summary>
    public const string Dispatched = "dispatched";
    /// <summary>Read back from the host: <see cref="ActionIntent.Receipt"/> says what was seen.</summary>
    public const string Confirmed = "confirmed";
    /// <summary>Sent, and what the host holds doesn't say whether it took it. Never sent again on that alone.</summary>
    public const string Unknown = "unknown";
    /// <summary>What it was for changed before it was sent.</summary>
    public const string Superseded = "superseded";
    /// <summary>The host, or the person, refused it.</summary>
    public const string Denied = "denied";
    /// <summary>The host answered that it didn't do it.</summary>
    public const string Failed = "failed";

    public static readonly IReadOnlyList<string> All = [Prepared, Dispatched, Confirmed, Unknown, Superseded, Denied, Failed];
}

/// <summary>Where an action goes.</summary>
/// <param name="Host">The host by its canonical name.</param>
/// <param name="RepositoryId">The id the host gives the repository.</param>
/// <param name="RepositoryId">The id the host gives the repository: for a push and a draft, the one the branch is in.</param>
/// <param name="Ref">For a push and a draft: the one branch, as a full ref (refs/heads/…). Null otherwise.</param>
/// <param name="Subject">For a reply, a retry and a thread: the host's id for the thread, pull request or workflow run. Null otherwise.</param>
/// <param name="BaseRepositoryId">For a draft only: the id of the repository it is into. An approval of a draft into one repository says nothing of another.</param>
/// <param name="BaseRef">For a draft only: the branch it is into, as a full ref. An approval for "into main" never covers "into develop".</param>
internal sealed record ActionDestination(string Host, string RepositoryId, string? Ref, string? Subject, string? BaseRepositoryId = null, string? BaseRef = null);

/// <summary>
/// One thing that must be so on the host at the moment the action is done, exactly. A null <paramref name="Value"/>
/// is itself an expectation: that the thing is not there. Saying nothing of something is leaving it out of the list.
/// </summary>
/// <param name="What">A <see cref="RemoteWhat"/>.</param>
/// <param name="Name">Which one: a ref's full name, or the host's id.</param>
/// <param name="Value">What it must be: for a ref the full commit, for a thread its version, for a workflow run the number of its latest go, for a pull request its own id. Null: it must not be there.</param>
internal sealed record RemoteExpectation(string What, string Name, string? Value);

/// <summary>Who allowed the action, by reference: the confirmation or the grant is kept where those are, not here.</summary>
/// <param name="Kind">An <see cref="AuthorizationKind"/>.</param>
/// <param name="Reference">The id of the confirmation or grant.</param>
internal sealed record ActionAuthorization(string Kind, string Reference);

/// <summary>What was read back from the host after the action: that, and not the host's answer to the request, is what confirms it.</summary>
/// <param name="ObservedAt">When it was read, in UTC. Not part of the fingerprint.</param>
internal sealed record RemoteReceipt(string What, string Name, string Value, DateTime ObservedAt);

/// <summary>
/// One thing to be done on a host, kept before it is sent and through whatever becomes of it: where it goes, what
/// must be there, what it sends (a commit by its full id, words by their digest), who allowed it and on which
/// decisions. What was approved is all of that (<see cref="Payload"/>): change any of it and it is another action,
/// of which the approval says nothing. <see cref="OperationId"/> is what it is found again by after a restart, so
/// that it is read back and never sent blind a second time.
/// </summary>
/// <param name="OperationId">The host's durable id for this operation, made before anything is sent.</param>
/// <param name="Operation">An <see cref="ActionOperation"/>.</param>
/// <param name="Expected">
/// What must be so on the host. A set, by what and name; never empty, and for each kind of action what that kind
/// needs and nothing else: a push, the ref it goes to and at most one other ref; a draft, its branch at its commit
/// and no pull request between its branches; a reply and a thread to resolve, that thread's version; a retry, the
/// go that failed. Values are kept as written, for whoever sends it to check at that moment.
/// </param>
/// <param name="Commit">The commit it sends or is about, in full; null for an action with none.</param>
/// <param name="BodyDigest">The digest of the very words it posts; null for an action with none.</param>
/// <param name="Decisions">The ids of the decisions it rests on (<see cref="DecisionBinding.Key"/>). A set.</param>
/// <param name="Status">A <see cref="DispatchStatus"/>.</param>
/// <param name="Receipt">
/// What was read back; there exactly when it is <see cref="DispatchStatus.Confirmed"/>, and then of this very action:
/// for a push the destination ref at exactly <paramref name="Commit"/>; for a draft the pull request for its very
/// pair of branches (<see cref="PullName"/>) with the id it was given; for a reply a comment under the thread it
/// answers, with the comment's id; for a retry the same run at a later go than the one that failed; for a thread
/// that very thread. Anything else read back confirms nothing.
/// </param>
internal sealed record ActionIntent(string OperationId, string Operation, ActionDestination Destination, IReadOnlyList<RemoteExpectation> Expected, string? Commit, string? BodyDigest,
    ActionAuthorization Authorization, IReadOnlyList<string> Decisions, string Status, RemoteReceipt? Receipt)
{
    /// <summary>The version of this record that is written, and the newest that is read.</summary>
    public const int Schema = 1;
    /// <summary>What kind of record this is, in its fingerprint.</summary>
    public const string Record = "actionIntent";

    /// <summary>
    /// The name a pull request is expected or seen under before its number is known: both repositories by the host's
    /// ids and both refs in full, so that "into main" and "into develop", or the same branch name in a fork, are never one.
    /// </summary>
    public static string PullName(string baseRepositoryId, string baseRef, string headRepositoryId, string headRef) => $"{baseRepositoryId}:{baseRef}...{headRepositoryId}:{headRef}";

    /// <summary>A branch as a full ref: refs/heads/ and a name.</summary>
    private static bool Branch(string? reference) => FactRules.Ref(reference) && reference!.StartsWith("refs/heads/", StringComparison.Ordinal) && reference.Length > "refs/heads/".Length;

    /// <summary>
    /// The most decisions one action names, and the most characters they have together: an action rests on a few
    /// decisions by their ids, and is kept by the thousand.
    /// </summary>
    public const int MaxDecisions = 32, MaxDecisionsLength = 4000;

    private static bool Count(string? text, out int n) => int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n) && n > 0;

    /// <summary>What keeps this from being a whole intent, in words; null when it is one.</summary>
    public string? Problem
    {
        get
        {
            bool Seen(string what, string? name) => Receipt == null || Receipt.What == what && Receipt.Name == name;
            bool Expects(string what, string? name, bool there = false) => name != null && Expected.Any(e => e.What == what && e.Name == name && (!there || e.Value != null));
            if (!FactRules.Id(OperationId)) return "The operation has no id.";
            if (!ActionOperation.All.Contains(Operation)) return $"\"{Operation}\" is not something LlamaTree does on a host.";
            if (!FactRules.Host(Destination.Host) || !FactRules.Id(Destination.RepositoryId)) return "Where it goes is not a host's canonical name and the id the host gives the repository.";
            if (Destination.Ref != null && !FactRules.Ref(Destination.Ref)) return "The ref it goes to is not written in full (refs/heads/…).";
            if (Destination.Subject != null && !FactRules.Id(Destination.Subject)) return "What it is about is not named by the host's id.";
            if (Operation == ActionOperation.CreateDraft != (Destination.BaseRepositoryId != null) || Destination.BaseRepositoryId == null != (Destination.BaseRef == null)) return "The repository and branch something is into are said for a draft, both, and for nothing else.";
            if (Destination.BaseRepositoryId != null && (!FactRules.Id(Destination.BaseRepositoryId) || !Branch(Destination.BaseRef))) return "What a draft is into is the id the host gives the repository and a branch as a full ref (refs/heads/…).";
            if (Expected.Count == 0) return "Nothing is said of what must be there: an action is only done against a state that is known.";
            if (Expected.Any(e => !RemoteWhat.All.Contains(e.What) || !FactRules.Id(e.Name) || e.Value != null && !FactRules.Id(e.Value))) return "Something expected is not known by what it is, its name and a value.";
            if (Expected.Any(e => e.What == RemoteWhat.Ref && (!FactRules.Ref(e.Name) || e.Value != null && !GitIds.Full(e.Value)))) return "A ref that is expected is not written in full, or the commit it must be at is not a full object id.";
            if (FactRules.Twice(Expected, e => e.What + "\n" + e.Name) is { } twice) return $"Two things are expected of {twice.Replace("\n", " ")}.";
            if (Commit != null && !GitIds.Full(Commit)) return "The commit is not a full object id: a short name or a branch is not an identity.";
            if (BodyDigest != null && !Canonical.IsDigest(BodyDigest)) return "The words it posts are not named by their digest.";
            if (!AuthorizationKind.All.Contains(Authorization.Kind)) return $"\"{Authorization.Kind}\" allows nothing on a host: only the person's confirmation of this action, or a grant they stored.";
            if (!FactRules.Id(Authorization.Reference)) return "The confirmation or grant that allows it is not named.";
            if (Decisions.Any(d => !FactRules.Words(d)) || FactRules.Twice(Decisions, d => d) != null) return "A decision it rests on is not named, once.";
            if (Decisions.Count > MaxDecisions || Decisions.Sum(d => d.Length) > MaxDecisionsLength) return $"It names more decisions than an action rests on: at most {MaxDecisions}, of {MaxDecisionsLength} characters together.";
            if (!DispatchStatus.All.Contains(Status)) return $"\"{Status}\" is not somewhere an action stands.";
            if (Status == DispatchStatus.Confirmed != (Receipt != null)) return "It is confirmed exactly when what was read back from the host is kept with it.";
            if (Receipt != null && (!RemoteWhat.All.Contains(Receipt.What) || !FactRules.Id(Receipt.Name) || !FactRules.Id(Receipt.Value))) return "What was read back is not known by what it is, its name and a value.";
            switch (Operation)
            {
                case ActionOperation.Push:
                    if (Destination.Ref == null || Commit == null) return "A push is of one commit to one ref.";
                    if (!Branch(Destination.Ref)) return "A push goes to a branch (refs/heads/…), and to nothing else: not a tag, not a pull request's own ref.";
                    if (!Expects(RemoteWhat.Ref, Destination.Ref)) return "A push says what the very ref it goes to must be at, or that it must not be there.";
                    if (Expected.Count > 2 || Expected.Any(e => e.What != RemoteWhat.Ref)) return "A push expects something of the ref it goes to and of at most one other ref (the branch its pull request is into), and of nothing else: what else is expected would make the same push another action.";
                    if (!Seen(RemoteWhat.Ref, Destination.Ref) || Receipt != null && Receipt.Value != Commit) return "A push is confirmed by the very branch it went to being read back at the very commit it sent, and by nothing else.";
                    break;
                case ActionOperation.CreateDraft:
                    if (Destination.Ref == null || Commit == null || BodyDigest == null) return "A draft is for one ref at one commit, with the very words approved for it.";
                    if (!Branch(Destination.Ref)) return "A draft is from a branch (refs/heads/…).";
                    if (!Expected.Any(e => e.What == RemoteWhat.Ref && e.Name == Destination.Ref && e.Value == Commit)) return "A draft says that its branch must be at the very commit it is of.";
                    var pull = PullName(Destination.BaseRepositoryId!, Destination.BaseRef!, Destination.RepositoryId, Destination.Ref);
                    if (!Expected.Any(e => e.What == RemoteWhat.PullRequest && e.Name == pull && e.Value == null)) return "A draft says that no pull request from its very branch into its very base is there yet: without that, a second one could be made.";
                    if (Expected.Any(e => e.What == RemoteWhat.PullRequest && e.Name != pull)) return "A draft expects nothing of a pull request between other branches than its own.";
                    if (Expected.Count != 2) return "A draft expects its branch at its commit and no pull request between its branches, and nothing else: what else is expected would make the same draft another action.";
                    if (!Seen(RemoteWhat.PullRequest, pull)) return "A draft is confirmed by the pull request from its very branch into its very base being read back, and by nothing else.";
                    break;
                case ActionOperation.Reply:
                    if (Destination.Subject == null || BodyDigest == null) return "A reply is to one thread or conversation, with the very words approved for it.";
                    if (!Expects(RemoteWhat.Thread, Destination.Subject, there: true) && !Expects(RemoteWhat.PullRequest, Destination.Subject, there: true))
                        return "A reply names the review thread or pull request conversation and the version it answers.";
                    if (Expected.Count != 1) return "A reply expects the version of what it answers, and nothing else: what else is expected would make the same reply another action.";
                    if (!Seen(RemoteWhat.Comment, Destination.Subject)) return "A reply is confirmed by a comment being read back under the very thread it answers, and by nothing else.";
                    break;
                case ActionOperation.RetryWorkflow:
                    if (Destination.Subject == null) return "A retry is of one workflow run.";
                    if (Expected.FirstOrDefault(e => e.What == RemoteWhat.WorkflowAttempt && e.Name == Destination.Subject) is not { } failed || !Count(failed.Value, out var go)) return "A retry says which go at the run failed, by its number.";
                    if (Expected.Count != 1) return "A retry expects which go at its run failed, and nothing else: what else is expected would make the same retry another action.";
                    if (!Seen(RemoteWhat.WorkflowAttempt, Destination.Subject) || Receipt != null && (!Count(Receipt.Value, out var later) || later <= go)) return "A retry is confirmed by the very run being read back at a later go than the one that failed, and by nothing else.";
                    break;
                case ActionOperation.ResolveThread:
                    if (Destination.Subject == null) return "A thread to resolve is named by its id.";
                    if (!Expects(RemoteWhat.Thread, Destination.Subject, there: true)) return "Resolving a thread says which version of it was seen.";
                    if (Expected.Count != 1) return "Resolving a thread expects the version of that thread, and nothing else: what else is expected would make the same thing another action.";
                    if (!Seen(RemoteWhat.Thread, Destination.Subject)) return "A thread is confirmed resolved by that very thread being read back, and by nothing else.";
                    break;
            }
            return null;
        }
    }

    /// <summary>What was approved, with every set in one order.</summary>
    private JsonObject Approved() => new()
    {
        ["schema"] = Schema, ["operationId"] = OperationId, ["operation"] = Operation,
        ["destination"] = new JsonObject
        {
            ["host"] = Destination.Host, ["repositoryId"] = Destination.RepositoryId, ["ref"] = Destination.Ref, ["subject"] = Destination.Subject,
            ["baseRepositoryId"] = Destination.BaseRepositoryId, ["baseRef"] = Destination.BaseRef,
        },
        ["expected"] = new JsonArray([.. Expected.OrderBy(e => e.What, StringComparer.Ordinal).ThenBy(e => e.Name, StringComparer.Ordinal).Select(e => (JsonNode)new JsonObject { ["what"] = e.What, ["name"] = e.Name, ["value"] = e.Value })]),
        ["commit"] = Commit, ["bodyDigest"] = BodyDigest,
        ["authorization"] = new JsonObject { ["kind"] = Authorization.Kind, ["reference"] = Authorization.Reference },
        ["decisions"] = FactRules.Set(Decisions),
    };

    /// <summary>
    /// A digest of what was approved: the operation and its id, where it goes, what must be there, what it sends,
    /// who allowed it and on which decisions. Not of how far it has got: it is the same from prepared to confirmed.
    /// </summary>
    public string Payload => Canonical.Digest(Record + ".payload", Approved());

    private JsonObject Stands(bool when)
    {
        var o = Approved();
        o["status"] = Status;
        o["receipt"] = Receipt == null ? null : new JsonObject { ["what"] = Receipt.What, ["name"] = Receipt.Name, ["value"] = Receipt.Value };
        if (when && Receipt != null) o["receipt"]!["observedAt"] = FactRules.Time(Receipt.ObservedAt);
        return o;
    }

    /// <summary>As it is kept: every property written, what is absent as null, every set in one order.</summary>
    public JsonObject ToJson() => Stands(when: true);

    /// <summary>A digest of all of it as it stands (<see cref="Canonical.Digest"/>), without when the receipt was read.</summary>
    public string Fingerprint => Canonical.Digest(Record, Stands(when: false));

    /// <summary>The intent kept as <paramref name="json"/>, or why it isn't read.</summary>
    public static FactRead<ActionIntent> Read(string? json) => FactObject.Read(json, "The action intent", Schema, o =>
    {
        var (id, operation) = (o.Text("operationId"), o.Text("operation"));
        var d = o.Object("destination");
        var destination = new ActionDestination(d.Text("host"), d.Text("repositoryId"), d.TextOrNull("ref"), d.TextOrNull("subject"), d.TextOrNull("baseRepositoryId"), d.TextOrNull("baseRef"));
        d.Done();
        var expected = o.List("expected", e => new RemoteExpectation(e.Text("what"), e.Text("name"), e.TextOrNull("value")));
        var (commit, body) = (o.TextOrNull("commit"), o.TextOrNull("bodyDigest"));
        var a = o.Object("authorization");
        var authorization = new ActionAuthorization(a.Text("kind"), a.Text("reference"));
        a.Done();
        var (decisions, status) = (o.Texts("decisions"), o.Text("status"));
        RemoteReceipt? receipt = null;
        if (o.ObjectOrNull("receipt") is { } r)
        {
            receipt = new RemoteReceipt(r.Text("what"), r.Text("name"), r.Text("value"), r.Time("observedAt"));
            r.Done();
        }
        o.Done();
        var intent = new ActionIntent(id, operation, destination, expected, commit, body, authorization, decisions, status, receipt);
        return intent.Problem is { } problem ? throw o.NotWhole(problem) : intent;
    });
}
