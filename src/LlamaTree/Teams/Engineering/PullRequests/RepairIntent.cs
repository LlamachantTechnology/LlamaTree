using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>What a piece of feedback on a pull request is.</summary>
internal static class FeedbackKind
{
    public const string Check = "check", Status = "status", Review = "review", ReviewComment = "reviewComment", Comment = "comment", Thread = "thread";
    public static readonly IReadOnlyList<string> All = [Check, Status, Review, ReviewComment, Comment, Thread];
}

/// <summary>How much LlamaTree may do about a linked pull request, each more than the one before. The person chooses it; nothing read from the host does.</summary>
internal static class PrPolicy
{
    /// <summary>Nothing: it isn't watched.</summary>
    public const string Off = "off";
    /// <summary>Read and suggest. No repair is run.</summary>
    public const string Observe = "observe";
    /// <summary>Run approved repairs here. Nothing is changed on the host.</summary>
    public const string RepairLocally = "repairLocally";
    /// <summary>As <see cref="RepairLocally"/>, and publish what was repaired within a grant the person stored.</summary>
    public const string PublishRepairs = "publishRepairs";

    public static readonly IReadOnlyList<string> All = [Off, Observe, RepairLocally, PublishRepairs];
    /// <summary>Whether a repair may be run at all under <paramref name="policy"/>.</summary>
    public static bool Repairs(string policy) => policy is RepairLocally or PublishRepairs;
}

/// <summary>Where an agreed repair stands.</summary>
internal static class RepairOutcome
{
    /// <summary>Agreed and kept, with its child run's id and its reservations: nothing has been started.</summary>
    public const string Reserved = "reserved";
    /// <summary>Its child run was started.</summary>
    public const string Started = "started";
    /// <summary>The child run came to a result for every piece of feedback.</summary>
    public const string Repaired = "repaired";
    /// <summary>The child run ended with something left unresolved.</summary>
    public const string Unresolved = "unresolved";
    /// <summary>What it was for changed before it was done (a new head, an edited comment, a narrower grant): <see cref="RepairIntent.Superseded"/> says what.</summary>
    public const string Superseded = "superseded";
    /// <summary>The person stopped it.</summary>
    public const string Stopped = "stopped";

    public static readonly IReadOnlyList<string> All = [Reserved, Started, Repaired, Unresolved, Superseded, Stopped];
}

/// <summary>One piece of feedback a repair is for, as it was when chosen.</summary>
/// <param name="Kind">A <see cref="FeedbackKind"/>.</param>
/// <param name="Id">The host's id for it.</param>
/// <param name="Version">What changes whenever it does (a go's number, a digest of a comment's words): an edited comment is another version, and the repair agreed for the old one isn't for it.</param>
internal sealed record FeedbackRef(string Kind, string Id, string Version);

/// <summary>
/// A repair that was agreed for a pull request, kept before anything is started: for one head and base, the very
/// versions of the feedback chosen, within a scope and a policy, with the id its child run will have and what was
/// reserved for it. The same failure delivered again asks for the same thing (<see cref="Request"/>), so it is found
/// and not started twice.
/// </summary>
/// <param name="IntentId">The host's id for this intent.</param>
/// <param name="Link">The <see cref="PrLink.Fingerprint"/> of the pull request.</param>
/// <param name="Head">The head it repairs, in full.</param>
/// <param name="Base">The base it was agreed against, in full.</param>
/// <param name="Feedback">What it is for. A set, by kind and id.</param>
/// <param name="Scope">The files it may change: each a path, or a folder ending in "/". A set.</param>
/// <param name="Policy">The <see cref="PrPolicy"/> it was agreed under, and <paramref name="PolicyVersion"/> which version of the person's settings for it.</param>
/// <param name="ParentRunId">The run whose result the pull request holds. Its own decision is never changed by this.</param>
/// <param name="ChildRunId">The id reserved for the run that does the repair: only that run may use this intent's reservations.</param>
/// <param name="Reservations">The ids of what was reserved for it (time, cost, sessions). A set.</param>
/// <param name="Attempt">Which go at this incident, from 1.</param>
/// <param name="Outcome">A <see cref="RepairOutcome"/>.</param>
/// <param name="Superseded">For <see cref="RepairOutcome.Superseded"/>: what changed, in words. Null otherwise.</param>
internal sealed record RepairIntent(string IntentId, string Link, string Head, string Base, IReadOnlyList<FeedbackRef> Feedback, IReadOnlyList<string> Scope, string Policy, int PolicyVersion,
    string ParentRunId, string ChildRunId, IReadOnlyList<string> Reservations, int Attempt, string Outcome, string? Superseded)
{
    /// <summary>The version of this record that is written, and the newest that is read.</summary>
    public const int Schema = 1;
    /// <summary>What kind of record this is, in its fingerprint.</summary>
    public const string Record = "repairIntent";

    /// <summary>What keeps this from being a whole intent, in words; null when it is one.</summary>
    public string? Problem =>
        !FactRules.Id(IntentId) ? "The intent has no id."
        : !Canonical.IsDigest(Link) ? "The link is not named by its fingerprint."
        : !GitIds.Full(Head) || !GitIds.Full(Base) ? "The head and the base are not both full object ids: a short name or a branch is not an identity."
        : Feedback.Count == 0 ? "It is for no feedback: a repair of nothing."
        : Feedback.Any(f => !FeedbackKind.All.Contains(f.Kind) || !FactRules.Id(f.Id) || !FactRules.Id(f.Version)) ? "A piece of feedback is not known by a kind, its id and its version."
        : FactRules.Twice(Feedback, f => f.Kind + "\n" + f.Id) is { } twice ? $"The feedback {twice.Replace("\n", " ")} is there twice."
        : Scope.Count == 0 ? "It may change no file: nothing was authorized."
        : Scope.Any(p => !FactRules.Path(p)) || FactRules.Twice(Scope, p => p) != null ? "The files it may change are not each a path inside the repository, named once."
        : !PrPolicy.All.Contains(Policy) ? $"\"{Policy}\" is not a policy."
        : !PrPolicy.Repairs(Policy) ? $"Under the policy \"{Policy}\" no repair is run."
        : PolicyVersion <= 0 ? "The policy's version is not a version."
        : !FactRules.Id(ParentRunId) || !FactRules.Id(ChildRunId) ? "The parent run and the child run are not both named."
        : ParentRunId == ChildRunId ? "The child run is the parent run: a repair is a run of its own, and leaves the parent's decision as it is."
        : Reservations.Any(r => !FactRules.Id(r)) || FactRules.Twice(Reservations, r => r) != null ? "A reservation is not named by its id, once."
        : Attempt <= 0 ? "Which go it is has to be 1 or more."
        : !RepairOutcome.All.Contains(Outcome) ? $"\"{Outcome}\" is not somewhere a repair stands."
        : Outcome == RepairOutcome.Superseded != (Superseded != null) ? "What superseded it is said exactly when it was superseded."
        : Superseded != null && !FactRules.Words(Superseded) ? "What superseded it is not said in words."
        : null;

    /// <summary>What was asked for, with every set in one order: the pull request, the head and base, the feedback, the scope, the policy, the parent and which go.</summary>
    private JsonObject Asked() => new()
    {
        ["schema"] = Schema, ["link"] = Link, ["head"] = Head, ["base"] = Base,
        ["feedback"] = new JsonArray([.. Feedback.OrderBy(f => f.Kind, StringComparer.Ordinal).ThenBy(f => f.Id, StringComparer.Ordinal).Select(f => (JsonNode)new JsonObject { ["kind"] = f.Kind, ["id"] = f.Id, ["version"] = f.Version })]),
        ["scope"] = FactRules.Set(Scope), ["policy"] = Policy, ["policyVersion"] = PolicyVersion, ["parentRun"] = ParentRunId, ["attempt"] = Attempt,
    };

    /// <summary>
    /// A digest of what was asked for, and of nothing that happened since (not the intent's id, its child, its
    /// reservations or where it stands): the same failure delivered again comes to the same, and is the same request.
    /// </summary>
    public string Request => Canonical.Digest(Record + ".request", Asked());

    /// <summary>As it is kept: every property written, what is absent as null, every set in one order.</summary>
    public JsonObject ToJson()
    {
        var o = Asked();
        o["intentId"] = IntentId;
        o["childRun"] = ChildRunId;
        o["reservations"] = FactRules.Set(Reservations);
        o["outcome"] = Outcome;
        o["superseded"] = Superseded;
        return o;
    }

    /// <summary>A digest of all of it as it stands (<see cref="Canonical.Digest"/>): it changes when the intent does.</summary>
    public string Fingerprint => Canonical.Digest(Record, ToJson());

    /// <summary>The intent kept as <paramref name="json"/>, or why it isn't read.</summary>
    public static FactRead<RepairIntent> Read(string? json) => FactObject.Read(json, "The repair intent", Schema, o =>
    {
        var intent = new RepairIntent(o.Text("intentId"), o.Text("link"), o.Text("head"), o.Text("base"), o.List("feedback", f => new FeedbackRef(f.Text("kind"), f.Text("id"), f.Text("version"))), o.Texts("scope"),
            o.Text("policy"), o.Int("policyVersion", int.MinValue), o.Text("parentRun"), o.Text("childRun"), o.Texts("reservations"), o.Int("attempt", int.MinValue), o.Text("outcome"), o.TextOrNull("superseded"));
        o.Done();
        return intent.Problem is { } problem ? throw o.NotWhole(problem) : intent;
    });
}
