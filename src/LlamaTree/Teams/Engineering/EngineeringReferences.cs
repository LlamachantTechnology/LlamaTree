using LlamaTree.Teams.Engineering.ApplicationTests;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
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
    /// <summary>Who approved it, as the run knew them ("person", or "worker:" and an id). Set by the run.</summary>
    public string? By { get; set; }
    /// <summary>
    /// What the scenario was approved to run with: the digest of the scenario and of the profile, driver and fixture
    /// it runs with (<see cref="AppPinned.IdentityOf"/>, which is <see cref="AppKept.Identity"/>). Part of the
    /// approval: the same scenario, version and digest approved to run with something else is another approval, given
    /// by who may give one and kept beside this one, never in its place. Null on a reference kept before this was:
    /// such an approval is still known, and is not good for running the scenario on.
    /// </summary>
    public string? Identity { get; set; }

    /// <summary>The reference to <paramref name="spec"/>, which must be whole, pinned and approved; else why not, in words.</summary>
    public static (ScenarioRef? Ref, string? Problem) Of(AppSpec spec) =>
        spec.Problem is { } problem ? (null, problem)
        : !spec.Pinned ? (null, "The scenario isn't pinned and approved: what it runs with is said by version, and someone other than the writer approved it.")
        : (new ScenarioRef { Id = spec.Id, Version = spec.Version, Digest = spec.Digest, Required = spec.Required, Role = spec.Authority!.Role, Approval = spec.Authority.Approval }, null);

    public string? Problem =>
        !FactRules.Name(Id) || Version <= 0 ? "The scenario is named with a version of 1 or more."
        : !Canonical.IsDigest(Digest) ? "The scenario is named by its digest as approved."
        : !AppAuthorityRole.All.Contains(Role) || !FactRules.Id(Approval) ? "A scenario is approved by the owner or a test designer, by an approval that is named."
        : Identity != null && !Canonical.IsDigest(Identity) ? "What a scenario is approved to run with is named by its digest."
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
        : !CheckPurpose.All.Contains(Purpose) ? "What the go was for (its purpose) is not something a go is for."
        : !GitIds.Full(Commit) || !GitIds.Full(Tree) ? "The commit and its tree are full object ids."
        : !FactRules.Name(Scenario) || ScenarioVersion <= 0 ? "The scenario is named with a version of 1 or more."
        : Purpose == CheckPurpose.Landing != (LandingId != null) || LandingId != null && !FactRules.Id(LandingId) ? "Which landing it is of is said, by its id, exactly for a go at what would land."
        : !AppCompletion.All.Contains(Completion) ? "How the go ended (its completion) is not a way a go ends."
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
    public RepairAllowance? Allowance { get; set; }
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
    /// <summary>
    /// The version of this part of a run that is written, and the newest that is read: a run whose part is newer is
    /// left as it is (<see cref="EngineeringStore"/>). 2 since an approval says what its scenario runs with
    /// (<see cref="ScenarioRef.Identity"/>): a run's file is read by taking the properties that are known and letting
    /// the rest go, so a LlamaTree of version 1 would read such a run and write it back without the field. Under 2 it
    /// leaves the run alone instead. A part of version 1 is read as it is, and is written as 1 until this LlamaTree
    /// changes it, when it becomes 2.
    /// </summary>
    public const int CurrentVersion = 2;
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
internal abstract record ReferenceCommand(string RequestId, string Actor) : EngineeringCommand(RequestId)
{
    /// <summary>
    /// What the run keeps of this command with its answer, to know the same request sent again from another under
    /// the same id: null for the command as it is (they are small), or something smaller that is different whenever
    /// the command is.
    /// </summary>
    public virtual string? ReceiptBody() => null;
}

/// <summary>The person links the run to a pull request (<paramref name="Link"/>, a <see cref="PrLink.Fingerprint"/>), or with null unlinks it; or LlamaTree puts the confirmed link in place of the pending one it made.</summary>
/// <param name="ExpectedRevision">The references' revision as the caller read it.</param>
/// <param name="Replaces">The link the run has now, as the caller read it; null for a run that has none.</param>
internal sealed record LinkPullRequest(string RequestId, string Actor, int ExpectedRevision, string? Link, string? Replaces = null) : ReferenceCommand(RequestId, Actor);

/// <summary>The owner, or someone who designs tests and writes none of the change, approves a scenario for the run as it is.</summary>
/// <param name="ExpectedRevision">The references' revision as the approver read it: an approval made on an earlier one is refused.</param>
/// <param name="Scenario">
/// What is approved. Whoever sends this builds it from the scenario as the store keeps it, and from nothing a worker
/// or a request said: <see cref="ScenarioRef.Of"/> of the stored, pinned and approved scenario (which is where
/// <see cref="ScenarioRef.Required"/>, <see cref="ScenarioRef.Role"/> and the digest come from, the digest being made
/// of the others), and for <see cref="ScenarioRef.Identity"/> the stored scenario's own identity
/// (<see cref="ApplicationTests.AppKept.Identity"/>). The run cannot check these against a scenario it does not have;
/// what it holds to by itself is less: who may approve as what, that nobody but the person approves a scenario as
/// optional, and that an approval naming nothing to run with never takes the place of one that names something.
/// </param>
internal sealed record ApproveScenario(string RequestId, string Actor, int ExpectedRevision, ScenarioRef Scenario) : ReferenceCommand(RequestId, Actor);

/// <summary>LlamaTree records what was seen of the running application, by reference, for one go at a task under the plan as it stood.</summary>
internal sealed record RecordAppEvidence(string RequestId, string Actor, int PlanRevision, string AttemptId, IReadOnlyList<AppEvidenceRef> Evidence) : ReferenceCommand(RequestId, Actor)
{
    /// <summary>Which go, how many pieces and one digest of them all: the references are kept once, in the run's references, and not a second time with the answer.</summary>
    public override string ReceiptBody() => nameof(RecordAppEvidence) + JsonSerializer.Serialize(new
    {
        RequestId, Actor, PlanRevision, AttemptId, Evidence.Count,
        Digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Evidence, EngineeringRun.Json)))),
    }, EngineeringRun.Json);
}

/// <summary>LlamaTree links the run to the child reserved to repair what it published, before that child is started.</summary>
internal sealed record LinkChild(string RequestId, string Actor, ChildRef Child) : ReferenceCommand(RequestId, Actor);

/// <summary>LlamaTree records where a linked child stands (a <see cref="RepairOutcome"/>). The run's own result is not changed by it.</summary>
internal sealed record ChildOutcome(string RequestId, string Actor, string ChildRunId, string IntentId, string Outcome) : ReferenceCommand(RequestId, Actor);

/// <summary>
/// The rules of a run's references: who may change which, against what state, and what is the same thing sent
/// again. Each command is decided here from the run alone, inside the run's own turn, and changes only
/// <see cref="EngineeringRun.References"/>: no task, no check, no finding and nothing a result is called by. Reading
/// GitHub, running a driver and waiting for either happen before a command is sent, never inside one.
/// </summary>
internal static class EngineeringReferences
{
    public const string RequestRequired = "request_required", NotAllowed = "not_allowed", StaleReferences = "stale_references", WrongLink = "wrong_link", NotLinked = "not_linked",
        StaleScenario = "stale_scenario", ScenarioChanged = "scenario_changed", UnapprovedScenario = "unapproved_scenario", LateAttempt = "late_attempt", StalePlan = "stale_plan",
        EvidenceChanged = "evidence_changed", ReservationTaken = "reservation_taken", UnknownChild = "unknown_child", WrongOutcome = "wrong_outcome",
        InvalidReference = "invalid_reference", TooMany = "too_many", RepairsOutstanding = "repairs_outstanding";

    /// <summary>The most pieces of evidence one command carries.</summary>
    public const int MaxBatch = 50;

    private static EngineeringResult No(string code, string message) => EngineeringResult.Refused(code, message);

    /// <summary>It is there already, exactly so: nothing changed, and nothing is saved or told.</summary>
    private static EngineeringResult There() => new() { Replayed = true };

    private static EngineeringResult Stopped() => No("cancelled", "This run was stopped: nothing more is taken for it.");

    public static EngineeringResult Apply(EngineeringRun run, ReferenceCommand command, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(command.RequestId) || command.RequestId.Length > 200)
            return No(RequestRequired, "A change to what a run refers to has a request id of its own, so that the same request sent again is known for it.");
        if (run.References is { Version: > RunReferences.CurrentVersion })
            return No(InvalidReference, "This run's references were written by a newer LlamaTree. They are left as they are.");
        // Before anything is said about the command, and before anything of it is kept: a reference is an id or a digest, and nothing in the shape of a credential is either.
        if (JournalSecrets.In(JsonSerializer.SerializeToNode(command, command.GetType(), EngineeringRun.Json)))
            return No(InvalidReference, "Something in that has the shape of a credential. A run refers to things by id and digest only; nothing of it was kept.");
        return command switch
        {
            LinkPullRequest c => Link(run, c),
            ApproveScenario c => Approve(run, c, now),
            RecordAppEvidence c => Record(run, c, now),
            LinkChild c => Child(run, c),
            ChildOutcome c => Outcome(run, c),
            _ => No("unknown_command", "LlamaTree doesn't know that command."),
        };
    }

    /// <summary>The scenarios the run is held to or warned by now: the last approved version of each name.</summary>
    public static IReadOnlyList<ScenarioRef> Approved(EngineeringRun run) =>
        run.References == null ? [] : [.. run.References.Scenarios.GroupBy(s => s.Id, StringComparer.Ordinal).Select(g => g.Last())];

    /// <summary>
    /// Whether the approval no longer counts: it was given by someone who designs tests, and that worker has since
    /// been given a role, or a go at a task, that writes the change. Whoever writes the change doesn't decide what it
    /// is held to, whichever of the two came first. The scenario is not dropped (what was required stays required,
    /// and stays missing) until someone who may approves it again.
    /// </summary>
    public static bool Voided(EngineeringRun run, ScenarioRef scenario)
    {
        if (scenario.By is not { } by || !by.StartsWith("worker:", StringComparison.Ordinal)) return false;
        return run.Worker(by["worker:".Length..]) is not { } worker || WritesChange(run, worker);
    }

    private static bool WritesChange(EngineeringRun run, EngineeringWorker worker)
    {
        bool Writes(string? roleId) => run.Roles.FirstOrDefault(r => r.Id == roleId) is not { Writes: false };
        return Writes(worker.RoleId) || run.Attempts.Any(a => a.WorkerId == worker.Id && Writes(a.RoleId ?? worker.RoleId));
    }

    /// <summary>
    /// The required scenarios, as approved now, that nothing kept shows a go at to its end for
    /// <paramref name="purpose"/> on <paramref name="commit"/>, in the go that stands now: for the candidate, the
    /// go each task is at (what an earlier go at the task saw is not this go's, even at the same commit); for what
    /// would land, the latest go at landing; for the starting commit, any. A go that was cut off, one of another
    /// commit (the same files under another commit are another commit) and one of an earlier version show nothing,
    /// and a scenario whose approval no longer counts (<see cref="Voided"/>) is shown by nothing. Missing stays
    /// missing: nothing here is ever filled in, and a run with no scenario approved is asked for none. That a go
    /// reached its end says nothing of what it saw: that is in the evidence, and is not this function's to read.
    /// </summary>
    public static IReadOnlyList<ScenarioRef> Missing(EngineeringRun run, string purpose, string commit) => Missing(run, purpose, commit, null);

    /// <summary>As <see cref="Missing(EngineeringRun, string, string)"/>, for the one go at a task <paramref name="attemptId"/> names, whether or not its task is still at it.</summary>
    public static IReadOnlyList<ScenarioRef> Missing(EngineeringRun run, string purpose, string commit, string? attemptId)
    {
        bool OfThisGo(AppEvidenceRef e) =>
            (attemptId != null ? e.AttemptId == attemptId : purpose is not (CheckPurpose.Candidate or CheckPurpose.Diagnostic) || run.TaskOf(e.TaskId)?.CurrentAttemptId == e.AttemptId)
            && (purpose != CheckPurpose.Landing || run.Landings.LastOrDefault()?.Id == e.LandingId);
        return
        [
            .. Approved(run).Where(s => s.Required && (Voided(run, s) || !run.References!.Evidence.Any(e =>
                e.Scenario == s.Id && e.ScenarioVersion == s.Version && e.Spec == s.Digest && e.Purpose == purpose && e.Commit == commit && e.Completion == AppCompletion.Complete && OfThisGo(e)))),
        ];
    }

    /// <summary>The run's references, to be changed: from then on of the version this LlamaTree writes.</summary>
    private static RunReferences Own(EngineeringRun run)
    {
        var own = run.References ??= new RunReferences();
        own.Version = RunReferences.CurrentVersion;
        return own;
    }

    // ---------------------------------------------------------------- the linked pull request

    private static EngineeringResult Link(EngineeringRun run, LinkPullRequest c)
    {
        if (c.Link != null && !Canonical.IsDigest(c.Link) || c.Replaces != null && !Canonical.IsDigest(c.Replaces))
            return No(InvalidReference, "A pull request is referred to by its link's fingerprint, and by nothing else.");
        var current = run.References?.Link;
        // The person links and unlinks. LlamaTree by itself only puts a link in place of the one that is there (the draft it made, once it is read back).
        if (c.Actor != ReferenceActor.Person && !(c.Actor == ReferenceActor.Host && current != null && c.Link != null))
            return No(NotAllowed, "Only the person links a run to a pull request or unlinks it. Nothing was changed.");
        // A run that was stopped takes nothing more, except that the person may still take its link away.
        if (run.Phase == RunPhase.Cancelled && !(c.Actor == ReferenceActor.Person && c.Link == null)) return Stopped();
        if (c.Replaces != current) return No(WrongLink, "The run's link is not the one this was decided on. Read it again; nothing was changed.");
        if ((run.References?.Revision ?? 0) != c.ExpectedRevision) return No(StaleReferences, "What the run refers to has changed since it was read. Read it again; nothing was changed.");
        if (c.Link == current) return There();
        // A repair that is reserved or under way is of this link: its child would go on repairing a pull request the run no longer answers for.
        if (run.References?.Children.Where(k => k.Outcome is RepairOutcome.Reserved or RepairOutcome.Started).Select(k => k.ChildRunId).ToList() is { Count: > 0 } outstanding)
            return No(RepairsOutstanding, $"A repair of this pull request is still outstanding ({string.Join(", ", outstanding.Take(5))}{(outstanding.Count > 5 ? ", …" : "")}). The link stays until each is over (stopped, superseded, or ended); nothing was changed.");
        var own = Own(run);
        own.Link = c.Link;
        own.Revision++;
        return new EngineeringResult();
    }

    // ---------------------------------------------------------------- scenarios

    /// <summary>Whether <paramref name="actor"/> may approve as <paramref name="role"/>: the person as the owner; a worker as a test designer, when neither its role nor any go it had writes the change.</summary>
    private static bool Approves(EngineeringRun run, string actor, string role)
    {
        if (actor == ReferenceActor.Person) return role == AppAuthorityRole.Owner;
        if (role != AppAuthorityRole.TestDesigner || !actor.StartsWith("worker:", StringComparison.Ordinal) || run.Worker(actor["worker:".Length..]) is not { } worker) return false;
        return !WritesChange(run, worker);
    }

    private static EngineeringResult Approve(EngineeringRun run, ApproveScenario c, DateTime now)
    {
        var s = c.Scenario;
        if (!Approves(run, c.Actor, s.Role))
            return No(NotAllowed, "A scenario is approved by the owner, or by someone who designs tests and writes none of the change: never by whoever writes it, and never by LlamaTree itself. Nothing was changed.");
        if (run.Phase == RunPhase.Cancelled) return Stopped();
        if (s.Problem is { } problem) return No(InvalidReference, problem);
        var current = Approved(run).FirstOrDefault(a => a.Id == s.Id);
        var voided = current != null && Voided(run, current);
        // The approval that is there is the same scenario, version and digest to run with the same things: with other things it is another approval.
        var same = current != null && current.Version == s.Version && current.Digest == s.Digest;
        var again = same && current!.Identity == s.Identity;
        if (again && !voided) return There();
        if (current != null && !again && c.Actor != ReferenceActor.Person)
        {
            // What the owner approved, the owner replaces; and what is required is asked less of by the person only.
            if (current.Role == AppAuthorityRole.Owner)
                return No(NotAllowed, $"The owner approved {s.Id} for this run. Another version of it is the owner's to approve; nothing was changed.");
            if (current.Required && !s.Required)
                return No(NotAllowed, $"{s.Id} is required for this run. Only the person makes a required scenario optional; nothing was changed.");
        }
        // Whether a result is held to a scenario is asked less of by the person only, and that goes for the first approval
        // too: nobody else approves a scenario as optional unless the run already has it so (which only the person made it).
        if (c.Actor != ReferenceActor.Person && !s.Required && current is not { Required: false })
            return No(NotAllowed, $"Only the person approves {s.Id} as a scenario the result is not held to. Someone who designs tests approves it as required, or as the run already has it; nothing was changed.");
        // Once the run knows what a scenario is approved to run with, no approval of it says less: one that names nothing is not good for running it on, and would be a way to switch it off.
        if (s.Identity == null && run.References?.Scenarios.Any(a => a.Id == s.Id && a.Identity != null) == true)
            return No(InvalidReference, $"{s.Id} is approved for this run to run with something that is named. An approval that names nothing does not take its place; nothing was changed.");
        if ((run.References?.Revision ?? 0) != c.ExpectedRevision) return No(StaleReferences, "What the run refers to has changed since the approver read it. Read it again and approve again; nothing was changed.");
        if (current != null && s.Version < current.Version) return No(StaleScenario, $"Version {current.Version} of {s.Id} is approved for this run. An earlier one doesn't come back.");
        if (current != null && s.Version == current.Version && !same) return No(ScenarioChanged, $"Version {s.Version} of {s.Id} is approved for this run with other contents. What was changed is another version.");
        if (run.References is { Scenarios.Count: >= RunReferences.MaxScenarios }) return No(TooMany, $"A run keeps at most {RunReferences.MaxScenarios} approvals.");
        var own = Own(run);
        own.Scenarios.Add(new ScenarioRef { Id = s.Id, Version = s.Version, Digest = s.Digest, Required = s.Required, Role = s.Role, Approval = s.Approval, At = now, By = c.Actor, Identity = s.Identity });
        own.Revision++;
        return new EngineeringResult();
    }

    // ---------------------------------------------------------------- what was seen of the application

    private static EngineeringResult Record(EngineeringRun run, RecordAppEvidence c, DateTime now)
    {
        if (c.Actor != ReferenceActor.Host) return No(NotAllowed, "What was seen of the running application is recorded by LlamaTree, from the driver it ran: never by the work under test, the lead or the person. Nothing was changed.");
        if (run.Phase == RunPhase.Cancelled) return Stopped();
        if (c.Evidence.Count is 0 or > MaxBatch) return No(InvalidReference, $"Between one and {MaxBatch} pieces of evidence are recorded at a time.");
        if (c.Evidence.Select(e => e.Problem).FirstOrDefault(p => p != null) is { } problem) return No(InvalidReference, problem);
        if (c.PlanRevision != run.PlanRevision) return No(StalePlan, "The plan has changed since this was seen. What was seen under another plan is not recorded for this one.");
        if (c.Evidence.Any(e => e.RunId != run.RunId)) return No(EngineeringScheduler.WrongRun, $"That was seen for another run, and this is {run.RunId}: nothing was changed.");
        if (run.Attempt(c.AttemptId) is not { } attempt || c.Evidence.Any(e => e.AttemptId != attempt.AttemptId || e.TaskId != attempt.TaskId))
            return No(LateAttempt, "That is not of a go at a task in this run, or not of the go it is recorded for. Nothing was changed.");
        var approved = Approved(run);
        var kept = run.References?.Evidence ?? [];
        var add = new List<AppEvidenceRef>();
        foreach (var e in c.Evidence)
        {
            // A go at the candidate is of the task's go as it stands: what arrives for one that was given out again is late, and is not the new one's.
            if (e.Purpose is CheckPurpose.Candidate or CheckPurpose.Diagnostic && (run.TaskOf(attempt.TaskId)?.CurrentAttemptId != attempt.AttemptId || !(AttemptStatus.Active(attempt.Status) || attempt.Status == AttemptStatus.Accepted)))
                return No(LateAttempt, "That go at the task is over, or the task was given out again. What arrives for it now is not recorded.");
            if (e.Purpose == CheckPurpose.Landing && run.Landings.LastOrDefault()?.Id != e.LandingId)
                return No(LateAttempt, "That is not of the latest go at landing. What arrives for an earlier one is not recorded.");
            if (e.Purpose == CheckPurpose.Baseline && e.Commit != run.BaseCommit)
                return No(InvalidReference, "Evidence of the starting commit is of the commit this run started from, and of no other.");
            // As the starting commit's is held to where the run started: the candidate's to the commit its go stands at, and what would land to the commit that landing is of.
            if (e.Purpose == CheckPurpose.Candidate && (attempt.FrozenCommit ?? attempt.OutputCommit) != e.Commit)
                return No(InvalidReference, attempt.FrozenCommit == null && attempt.OutputCommit == null
                    ? "That go at the task has no commit of its own yet, so nothing seen can be of it. Nothing was recorded."
                    : "Evidence of the candidate is of the commit its go at the task stands at, and of no other. Nothing was recorded.");
            if (e.Purpose == CheckPurpose.Landing && run.Landings[^1].Commit != e.Commit)
                return No(InvalidReference, "Evidence of what would land is of the commit that go at landing is of, and of no other. Nothing was recorded.");
            if (approved.FirstOrDefault(a => a.Id == e.Scenario) is not { } scenario || Voided(run, scenario))
                return No(UnapprovedScenario, $"No scenario called {e.Scenario} is approved for this run by someone whose approval counts. Nothing was recorded.");
            if (scenario.Version != e.ScenarioVersion || scenario.Digest != e.Spec)
                return No(StaleScenario, $"That is of {e.Scenario} as it was, not as it is approved for this run now (version {scenario.Version}). Nothing seen of one version says anything of another.");
            var known = kept.Concat(add).ToList();
            if (known.Any(k => k.Fingerprint == e.Fingerprint)) continue;
            if (known.Any(k => k.EvidenceId == e.EvidenceId))
                return No(EvidenceChanged, $"Evidence is kept under the id {e.EvidenceId} that says something else. What is kept is never replaced.");
            add.Add(new AppEvidenceRef
            {
                EvidenceId = e.EvidenceId, Fingerprint = e.Fingerprint, InvocationId = e.InvocationId, RunId = e.RunId, TaskId = e.TaskId, AttemptId = e.AttemptId, Purpose = e.Purpose, Commit = e.Commit, Tree = e.Tree,
                Scenario = e.Scenario, ScenarioVersion = e.ScenarioVersion, Spec = e.Spec, LandingId = e.LandingId, Completion = e.Completion, At = now,
            });
        }
        if (add.Count == 0) return There();
        if (kept.Count + add.Count > RunReferences.MaxEvidence) return No(TooMany, $"A run keeps at most {RunReferences.MaxEvidence} references to evidence.");
        Own(run).Evidence.AddRange(add);
        return new EngineeringResult { TaskId = attempt.TaskId, AttemptId = attempt.AttemptId };
    }

    // ---------------------------------------------------------------- linked children

    private static EngineeringResult Child(EngineeringRun run, LinkChild c)
    {
        if (c.Actor != ReferenceActor.Host) return No(NotAllowed, "A run is linked to a repair of what it published by LlamaTree, from the repair it reserved. Nothing was changed.");
        if (run.Phase == RunPhase.Cancelled) return Stopped();
        var child = c.Child;
        if (child.Problem is { } problem) return No(InvalidReference, problem);
        if (child.ParentRunId != run.RunId || child.ChildRunId == run.RunId)
            return No(EngineeringScheduler.WrongRun, $"That repair is not of this run ({run.RunId}), or names this run as its own child. Nothing was changed.");
        if (run.References?.Link is not { } link) return No(NotLinked, "This run is linked to no pull request, so there is nothing of its to repair.");
        if (child.Link != link) return No(WrongLink, "That repair is of another pull request than the one this run is linked to. Nothing was changed.");
        var children = run.References.Children;
        if (children.Any(k => k.IntentId == child.IntentId && k.ChildRunId == child.ChildRunId && k.Request == child.Request)) return There();
        // One reservation, one child: nothing of this one may be another's already, and the same thing asked for is asked for once.
        if (children.FirstOrDefault(k => k.IntentId == child.IntentId || k.ChildRunId == child.ChildRunId || k.Request == child.Request || k.Reservations.Intersect(child.Reservations).Any()) is { } taken)
            return No(ReservationTaken, $"The run {taken.ChildRunId} is linked already for that repair, that child or one of those reservations. A reservation has one child.");
        if (children.Count >= RunReferences.MaxChildren) return No(TooMany, $"A run keeps at most {RunReferences.MaxChildren} linked repairs.");
        if (child.Allowance != null)
        {
            try { RepairOrder.CheckBudget(run, child.Allowance); }
            catch (ArgumentException ex) { return No("repair_budget", ex.Message); }
        }
        children.Add(new ChildRef
        {
            ChildRunId = child.ChildRunId, ParentRunId = child.ParentRunId, IntentId = child.IntentId, Request = child.Request, Link = child.Link, Head = child.Head,
            Reservations = [.. child.Reservations.Order(StringComparer.Ordinal)], Go = child.Go, Allowance = child.Allowance, Outcome = RepairOutcome.Reserved,
        });
        return new EngineeringResult();
    }

    private static EngineeringResult Outcome(EngineeringRun run, ChildOutcome c)
    {
        if (c.Actor != ReferenceActor.Host) return No(NotAllowed, "Where a repair stands is recorded by LlamaTree. Nothing was changed.");
        if (run.References?.Children.FirstOrDefault(k => k.ChildRunId == c.ChildRunId && k.IntentId == c.IntentId) is not { } child)
            return No(UnknownChild, "No such repair is linked to this run.");
        if (child.Outcome == c.Outcome) return There();
        var forwards = child.Outcome switch
        {
            RepairOutcome.Reserved => c.Outcome is RepairOutcome.Started or RepairOutcome.Superseded or RepairOutcome.Stopped,
            RepairOutcome.Started => c.Outcome is RepairOutcome.Repaired or RepairOutcome.Unresolved or RepairOutcome.Superseded or RepairOutcome.Stopped,
            _ => false,
        };
        if (!forwards) return No(WrongOutcome, $"The repair is {child.Outcome}: it doesn't go from there to \"{(RepairOutcome.All.Contains(c.Outcome) ? c.Outcome : "that")}\".");
        child.Outcome = c.Outcome;
        return new EngineeringResult();
    }
}
