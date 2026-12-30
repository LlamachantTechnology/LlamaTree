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
    /// <summary>The pull request for a head ref, by that ref's full name: its own id.</summary>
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
/// <param name="Ref">For a push and a draft: the one ref, in full. Null otherwise.</param>
/// <param name="Subject">For a reply, a retry and a thread: the host's id for the thread, pull request or workflow run. Null otherwise.</param>
internal sealed record ActionDestination(string Host, string RepositoryId, string? Ref, string? Subject);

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
/// <param name="Expected">What must be so on the host. A set, by what and name; never empty.</param>
/// <param name="Commit">The commit it sends or is about, in full; null for an action with none.</param>
/// <param name="BodyDigest">The digest of the very words it posts; null for an action with none.</param>
/// <param name="Decisions">The ids of the decisions it rests on (<see cref="DecisionBinding.Key"/>). A set.</param>
/// <param name="Status">A <see cref="DispatchStatus"/>.</param>
/// <param name="Receipt">What was read back; there exactly when it is <see cref="DispatchStatus.Confirmed"/>.</param>
internal sealed record ActionIntent(string OperationId, string Operation, ActionDestination Destination, IReadOnlyList<RemoteExpectation> Expected, string? Commit, string? BodyDigest,
    ActionAuthorization Authorization, IReadOnlyList<string> Decisions, string Status, RemoteReceipt? Receipt)
{
    /// <summary>The version of this record that is written, and the newest that is read.</summary>
    public const int Schema = 1;
    /// <summary>What kind of record this is, in its fingerprint.</summary>
    public const string Record = "actionIntent";

    /// <summary>What keeps this from being a whole intent, in words; null when it is one.</summary>
    public string? Problem
    {
        get
        {
            bool Expects(string what, string? name, bool there = false) => name != null && Expected.Any(e => e.What == what && e.Name == name && (!there || e.Value != null));
            if (!FactRules.Id(OperationId)) return "The operation has no id.";
            if (!ActionOperation.All.Contains(Operation)) return $"\"{Operation}\" is not something LlamaTree does on a host.";
            if (!FactRules.Host(Destination.Host) || !FactRules.Id(Destination.RepositoryId)) return "Where it goes is not a host's canonical name and the id the host gives the repository.";
            if (Destination.Ref != null && !FactRules.Ref(Destination.Ref)) return "The ref it goes to is not written in full (refs/heads/…).";
            if (Destination.Subject != null && !FactRules.Id(Destination.Subject)) return "What it is about is not named by the host's id.";
            if (Expected.Count == 0) return "Nothing is said of what must be there: an action is only done against a state that is known.";
            if (Expected.Any(e => !RemoteWhat.All.Contains(e.What) || !FactRules.Id(e.Name) || e.Value != null && !FactRules.Id(e.Value))) return "Something expected is not known by what it is, its name and a value.";
            if (Expected.Any(e => e.What == RemoteWhat.Ref && (!FactRules.Ref(e.Name) || e.Value != null && !GitIds.Full(e.Value)))) return "A ref that is expected is not written in full, or the commit it must be at is not a full object id.";
            if (FactRules.Twice(Expected, e => e.What + "\n" + e.Name) is { } twice) return $"Two things are expected of {twice.Replace("\n", " ")}.";
            if (Commit != null && !GitIds.Full(Commit)) return "The commit is not a full object id: a short name or a branch is not an identity.";
            if (BodyDigest != null && !Canonical.IsDigest(BodyDigest)) return "The words it posts are not named by their digest.";
            if (!AuthorizationKind.All.Contains(Authorization.Kind)) return $"\"{Authorization.Kind}\" allows nothing on a host: only the person's confirmation of this action, or a grant they stored.";
            if (!FactRules.Id(Authorization.Reference)) return "The confirmation or grant that allows it is not named.";
            if (Decisions.Any(d => !FactRules.Words(d)) || FactRules.Twice(Decisions, d => d) != null) return "A decision it rests on is not named, once.";
            if (!DispatchStatus.All.Contains(Status)) return $"\"{Status}\" is not somewhere an action stands.";
            if (Status == DispatchStatus.Confirmed != (Receipt != null)) return "It is confirmed exactly when what was read back from the host is kept with it.";
            if (Receipt != null && (!RemoteWhat.All.Contains(Receipt.What) || !FactRules.Id(Receipt.Name) || !FactRules.Id(Receipt.Value))) return "What was read back is not known by what it is, its name and a value.";
            switch (Operation)
            {
                case ActionOperation.Push:
                    if (Destination.Ref == null || Commit == null) return "A push is of one commit to one ref.";
                    if (!Expects(RemoteWhat.Ref, Destination.Ref)) return "A push says what the very ref it goes to must be at, or that it must not be there.";
                    break;
                case ActionOperation.CreateDraft:
                    if (Destination.Ref == null || Commit == null || BodyDigest == null) return "A draft is for one ref at one commit, with the very words approved for it.";
                    if (!Expects(RemoteWhat.Ref, Destination.Ref, there: true)) return "A draft says which commit its branch must be at.";
                    if (!Expects(RemoteWhat.PullRequest, Destination.Ref)) return "A draft says whether a pull request for its branch is already there: without that, a second one could be made.";
                    break;
                case ActionOperation.Reply:
                    if (Destination.Subject == null || BodyDigest == null) return "A reply is to one thread or conversation, with the very words approved for it.";
                    if (!Expects(RemoteWhat.Thread, Destination.Subject, there: true)) return "A reply says which version of what it answers it was written for.";
                    break;
                case ActionOperation.RetryWorkflow:
                    if (Destination.Subject == null) return "A retry is of one workflow run.";
                    if (!Expects(RemoteWhat.WorkflowAttempt, Destination.Subject, there: true)) return "A retry says which go at the run failed.";
                    break;
                case ActionOperation.ResolveThread:
                    if (Destination.Subject == null) return "A thread to resolve is named by its id.";
                    if (!Expects(RemoteWhat.Thread, Destination.Subject, there: true)) return "Resolving a thread says which version of it was seen.";
                    break;
            }
            return null;
        }
    }

    /// <summary>What was approved, with every set in one order.</summary>
    private JsonObject Approved() => new()
    {
        ["schema"] = Schema, ["operationId"] = OperationId, ["operation"] = Operation,
        ["destination"] = new JsonObject { ["host"] = Destination.Host, ["repositoryId"] = Destination.RepositoryId, ["ref"] = Destination.Ref, ["subject"] = Destination.Subject },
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
        var destination = new ActionDestination(d.Text("host"), d.Text("repositoryId"), d.TextOrNull("ref"), d.TextOrNull("subject"));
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
