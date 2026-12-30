using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Teams.Engineering;

// What a run keeps of a linked pull request, of the scenarios approved for its running application and what was seen
// of them, and of the runs started to repair what it published: by reference only (an id, a fingerprint, a digest).
// The records themselves are kept where each belongs (the journal of the project, the evidence store), and nothing
// here is a verdict: what the references come to is worked out, each time, by what reads the records.

/// <summary>Who a command about a run's references is from, where it is not a worker (those are "worker:" and their id, as everywhere).</summary>
internal static class ReferenceActor
{
    /// <summary>LlamaTree itself, carrying out the run's work.</summary>
    public const string Host = "host";
    /// <summary>The person, in the window.</summary>
    public const string Person = "person";
}

/// <summary>A scenario as it was approved for a run: which, which version, and the digest of all of it.</summary>
internal sealed class ScenarioRef
{
    /// <summary>The scenario's name (<see cref="AppSpec.Id"/>), its version, and its <see cref="AppSpec.Digest"/> as approved.</summary>
    public string Id { get; set; } = "";
    public int Version { get; set; }
    public string Digest { get; set; } = "";
    /// <summary>Whether the result is held to it. Part of the digest too: required made optional is another version.</summary>
    public bool Required { get; set; }
    /// <summary>Who approved it (an <see cref="AppAuthorityRole"/>) and the id of the approval.</summary>
    public string Role { get; set; } = "";
    public string Approval { get; set; } = "";
    /// <summary>When the run took it. Set by the run, never by whoever sends it: no part of what makes two requests the same.</summary>
    public DateTime? At { get; set; }

    /// <summary>The reference to <paramref name="spec"/>, which must be whole, pinned and approved; else why not, in words.</summary>
    public static (ScenarioRef? Ref, string? Problem) Of(AppSpec spec) =>
        spec.Problem is { } problem ? (null, problem)
        : !spec.Pinned ? (null, "The scenario isn't pinned and approved: what it runs with is said by version, and someone other than the writer approved it.")
        : (new ScenarioRef { Id = spec.Id, Version = spec.Version, Digest = spec.Digest, Required = spec.Required, Role = spec.Authority!.Role, Approval = spec.Authority.Approval }, null);

    public string? Problem =>
        !FactRules.Name(Id) || Version <= 0 ? "The scenario is named with a version of 1 or more."
        : !Canonical.IsDigest(Digest) ? "The scenario is named by its digest as approved."
        : !AppAuthorityRole.All.Contains(Role) || !FactRules.Id(Approval) ? "A scenario is approved by the owner or a test designer, by an approval that is named."
        : null;
}

/// <summary>One piece of evidence of the running application, by reference: what it was a go at, and its fingerprint. It says nothing of what was seen.</summary>
internal sealed class AppEvidenceRef
{
    public string EvidenceId { get; set; } = "";
    /// <summary>The evidence's <see cref="AppEvidence.Fingerprint"/>: the same go delivered twice is one piece of evidence.</summary>
    public string Fingerprint { get; set; } = "";
    public string InvocationId { get; set; } = "";
    /// <summary>The run it was a go for: taken only by that run.</summary>
    public string RunId { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string AttemptId { get; set; } = "";
    /// <summary>A <see cref="CheckPurpose"/>.</summary>
    public string Purpose { get; set; } = "";
    public string Commit { get; set; } = "";
    public string Tree { get; set; } = "";
    public string Scenario { get; set; } = "";
    public int ScenarioVersion { get; set; }
    /// <summary>The scenario's digest as the go had it pinned.</summary>
    public string Spec { get; set; } = "";
    public string? LandingId { get; set; }
    /// <summary>An <see cref="AppCompletion"/>: how the go ended, apart from what it saw.</summary>
    public string Completion { get; set; } = "";
    /// <summary>When the run took it. Set by the run.</summary>
    public DateTime? At { get; set; }

    /// <summary>The reference to <paramref name="evidence"/>, which must be whole; else why not, in words.</summary>
    public static (AppEvidenceRef? Ref, string? Problem) Of(AppEvidence evidence) => evidence.Problem is { } problem ? (null, problem) : (new AppEvidenceRef
    {
        EvidenceId = evidence.EvidenceId, Fingerprint = evidence.Fingerprint, InvocationId = evidence.InvocationId, RunId = evidence.RunId, TaskId = evidence.TaskId, AttemptId = evidence.AttemptId, Purpose = evidence.Purpose,
        Commit = evidence.Commit, Tree = evidence.Tree, Scenario = evidence.Scenario, ScenarioVersion = evidence.ScenarioVersion, Spec = evidence.Spec, LandingId = evidence.LandingId, Completion = evidence.Completion,
    }, null);

    public string? Problem =>
        !FactRules.Id(EvidenceId) || !FactRules.Id(InvocationId) || !FactRules.Id(RunId) || !FactRules.Id(TaskId) || !FactRules.Id(AttemptId) ? "The evidence, the driver's go, the run, the task and the go at the task are each named by an id."
        : !Canonical.IsDigest(Fingerprint) || !Canonical.IsDigest(Spec) ? "The evidence and the scenario are named by a fingerprint and a digest."
        : !CheckPurpose.All.Contains(Purpose) ? $"\"{Purpose}\" is not something a go is for."
        : !GitIds.Full(Commit) || !GitIds.Full(Tree) ? "The commit and its tree are full object ids."
        : !FactRules.Name(Scenario) || ScenarioVersion <= 0 ? "The scenario is named with a version of 1 or more."
        : Purpose == CheckPurpose.Landing != (LandingId != null) || LandingId != null && !FactRules.Id(LandingId) ? "Which landing it is of is said, by its id, exactly for a go at what would land."
        : !AppCompletion.All.Contains(Completion) ? $"\"{Completion}\" is not a way a go ends."
        : null;
}

/// <summary>A run started to repair what this run published, by reference: the intent it was agreed as, and the id reserved for it.</summary>
internal sealed class ChildRef
{
    public string ChildRunId { get; set; } = "";
    /// <summary>The run whose pull request it repairs: taken only by that run.</summary>
    public string ParentRunId { get; set; } = "";
    /// <summary>The <see cref="RepairIntent.IntentId"/>, and its <see cref="RepairIntent.Request"/>: what was asked for.</summary>
    public string IntentId { get; set; } = "";
    public string Request { get; set; } = "";
    /// <summary>The pull request's <see cref="PrLink.Fingerprint"/> and the head the repair is of, in full.</summary>
    public string Link { get; set; } = "";
    public string Head { get; set; } = "";
    /// <summary>What was reserved for it, in one order. Each belongs to this child and no other.</summary>
    public List<string> Reservations { get; set; } = [];
    /// <summary>Which go at the incident, from 1.</summary>
    public int Go { get; set; } = 1;
    /// <summary>A <see cref="RepairOutcome"/>. Set by the run: it begins as reserved.</summary>
    public string Outcome { get; set; } = RepairOutcome.Reserved;

    /// <summary>The reference to <paramref name="intent"/>, which must be whole and only reserved; else why not, in words.</summary>
    public static (ChildRef? Ref, string? Problem) Of(RepairIntent intent) =>
        intent.Problem is { } problem ? (null, problem)
        : intent.Outcome != RepairOutcome.Reserved ? (null, "The repair isn't only reserved any more: a run is linked to its child before the child is started.")
        : (new ChildRef
        {
            ChildRunId = intent.ChildRunId, ParentRunId = intent.ParentRunId, IntentId = intent.IntentId, Request = intent.Request, Link = intent.Link, Head = intent.Head, Reservations = [.. intent.Reservations.Order(StringComparer.Ordinal)], Go = intent.Attempt,
        }, null);

    public string? Problem =>
        !FactRules.Id(ChildRunId) || !FactRules.Id(ParentRunId) || !FactRules.Id(IntentId) ? "The child run, the parent run and the intent are each named by an id."
        : !Canonical.IsDigest(Request) || !Canonical.IsDigest(Link) ? "What was asked for and the pull request are named by a digest and a fingerprint."
        : !GitIds.Full(Head) ? "The head is not a full object id."
        : Reservations.Count > 50 || Reservations.Any(r => !FactRules.Id(r)) || FactRules.Twice(Reservations, r => r) != null ? "A reservation is not named by its id, once."
        : Go <= 0 ? "Which go it is has to be 1 or more."
        : null;
}

/// <summary>For a run started to repair what another published: that run, and the intent this one was reserved for.</summary>
internal sealed class ParentRef
{
    public string ParentRunId { get; set; } = "";
    public string IntentId { get; set; } = "";
    public string Request { get; set; } = "";
    public string Link { get; set; } = "";

    public static ParentRef Of(RepairIntent intent) => new() { ParentRunId = intent.ParentRunId, IntentId = intent.IntentId, Request = intent.Request, Link = intent.Link };
}

/// <summary>
/// What a run keeps of its pull request, its application scenarios and its repairs. Null on a run nothing of the
/// kind was set up for, which is every run kept before this was: such a run is asked nothing more and is given
/// nothing more, and is written exactly as it was.
/// </summary>
internal sealed class RunReferences
{
    /// <summary>The version of this part of a run that is written, and the newest that is read: a run whose part is newer is left as it is (<see cref="EngineeringStore"/>).</summary>
    public const int CurrentVersion = 1;
    /// <summary>The most of each a run keeps.</summary>
    public const int MaxScenarios = 500, MaxEvidence = 5000, MaxChildren = 200;

    public int Version { get; set; } = CurrentVersion;
    /// <summary>Goes up whenever the link or what is approved changes: a change made against an earlier one is refused.</summary>
    public int Revision { get; set; }
    /// <summary>The linked pull request's <see cref="PrLink.Fingerprint"/>; null when none is linked.</summary>
    public string? Link { get; set; }
    public ParentRef? Parent { get; set; }
    /// <summary>Every scenario approved for the run, oldest first: the last version of each name is the one that holds.</summary>
    public List<ScenarioRef> Scenarios { get; set; } = [];
    /// <summary>Every piece of evidence taken, oldest first. None is ever removed, and none says anything of a scenario as it is approved now unless it names that very digest.</summary>
    public List<AppEvidenceRef> Evidence { get; set; } = [];
    public List<ChildRef> Children { get; set; } = [];
}

/// <summary>
/// A command about a run's references. Whoever takes the call puts in who it is from (<paramref name="Actor"/>: a
/// <see cref="ReferenceActor"/>, or "worker:" and the id of the worker whose session it came in on), never the caller
/// itself; each kind is taken from some of them only. It always has a request id: sent again it is answered as it
/// was, and the same id with other contents is refused. It carries ids and digests only, since what was asked is
/// kept with the answer.
/// </summary>
internal abstract record ReferenceCommand(string RequestId, string Actor) : EngineeringCommand(RequestId);

/// <summary>The person links the run to a pull request (<paramref name="Link"/>, a <see cref="PrLink.Fingerprint"/>), or with null unlinks it; or LlamaTree puts the confirmed link in place of the pending one it made.</summary>
/// <param name="ExpectedRevision">The references' revision as the caller read it.</param>
/// <param name="Replaces">The link the run has now, as the caller read it; null for a run that has none.</param>
internal sealed record LinkPullRequest(string RequestId, string Actor, int ExpectedRevision, string? Link, string? Replaces = null) : ReferenceCommand(RequestId, Actor);

/// <summary>The owner, or someone who designs tests and writes none of the change, approves a scenario for the run as it is.</summary>
/// <param name="ExpectedRevision">The references' revision as the approver read it: an approval made on an earlier one is refused.</param>
internal sealed record ApproveScenario(string RequestId, string Actor, int ExpectedRevision, ScenarioRef Scenario) : ReferenceCommand(RequestId, Actor);

/// <summary>LlamaTree records what was seen of the running application, by reference, for one go at a task under the plan as it stood.</summary>
internal sealed record RecordAppEvidence(string RequestId, string Actor, int PlanRevision, string AttemptId, IReadOnlyList<AppEvidenceRef> Evidence) : ReferenceCommand(RequestId, Actor);

/// <summary>LlamaTree links the run to the child reserved to repair what it published, before that child is started.</summary>
internal sealed record LinkChild(string RequestId, string Actor, ChildRef Child) : ReferenceCommand(RequestId, Actor);

/// <summary>LlamaTree records where a linked child stands (a <see cref="RepairOutcome"/>). The run's own result is not changed by it.</summary>
internal sealed record ChildOutcome(string RequestId, string Actor, string ChildRunId, string IntentId, string Outcome) : ReferenceCommand(RequestId, Actor);

/// <summary>The rules of a run's references. (To be written: F2 of LT-244-P56-01.)</summary>
internal static class EngineeringReferences
{
    public const string RequestRequired = "request_required", NotAllowed = "not_allowed", StaleReferences = "stale_references", WrongLink = "wrong_link", NotLinked = "not_linked",
        StaleScenario = "stale_scenario", ScenarioChanged = "scenario_changed", UnapprovedScenario = "unapproved_scenario", LateAttempt = "late_attempt", StalePlan = "stale_plan",
        EvidenceChanged = "evidence_changed", ReservationTaken = "reservation_taken", UnknownChild = "unknown_child", WrongOutcome = "wrong_outcome",
        InvalidReference = "invalid_reference", TooMany = "too_many";

    public static EngineeringResult Apply(EngineeringRun run, ReferenceCommand command, DateTime now) => EngineeringResult.Refused("unknown_command", "LlamaTree doesn't know that command.");

    /// <summary>The scenarios the run is held to or warned by now: the last approved version of each name.</summary>
    public static IReadOnlyList<ScenarioRef> Approved(EngineeringRun run) => throw new NotImplementedException();

    /// <summary>
    /// The required scenarios, as approved now, that nothing kept shows a go at to its end for
    /// <paramref name="purpose"/> on <paramref name="commit"/>. Missing stays missing: nothing here is ever filled in.
    /// </summary>
    public static IReadOnlyList<ScenarioRef> Missing(EngineeringRun run, string purpose, string commit) => throw new NotImplementedException();
}
