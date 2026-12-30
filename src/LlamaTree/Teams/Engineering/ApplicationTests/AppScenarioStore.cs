using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// The two collections of scenarios a run has, kept apart, with who is given each.
/// </summary>
/// <remarks>
/// This is an arrangement of who is told what, not secrecy. Every session and every check runs as the same
/// account on the same machine, and a process that means to can read both collections' files as it can any of the
/// account's. What is withheld is withheld from what LlamaTree gives a writer (its brief, its repair reasons, what
/// it may propose against); it is not hidden from hostile code running under that account, and nothing here
/// promises that it is.
/// </remarks>
internal static class AppCollection
{
    /// <summary>The acceptance scenarios: what the work is openly held to. Whoever writes the change may read them.</summary>
    public const string Disclosed = "disclosed";
    /// <summary>The QA cases held back: read by the owner, a test designer and LlamaTree itself, and never given to whoever writes the change.</summary>
    public const string Withheld = "withheld";

    public static readonly IReadOnlyList<string> All = [Disclosed, Withheld];

    /// <summary>Whether someone in <paramref name="role"/> (an <see cref="AppActorRole"/>) is given what <paramref name="collection"/> holds.</summary>
    public static bool MayRead(string collection, string role) => collection switch
    {
        Disclosed => AppActorRole.All.Contains(role),
        Withheld => role is AppActorRole.Owner or AppActorRole.TestDesigner or AppActorRole.Host,
        _ => false,
    };
}

/// <summary>Who someone is to a run's scenarios.</summary>
internal static class AppActorRole
{
    /// <summary>The person the run is for, and someone who designs tests and writes none of the change: the two who may approve (<see cref="AppAuthorityRole"/>).</summary>
    public const string Owner = AppAuthorityRole.Owner, TestDesigner = AppAuthorityRole.TestDesigner;
    /// <summary>Whoever writes the change, or ever did in this run. May propose, with a reason; may accept nothing.</summary>
    public const string Writer = "writer";
    /// <summary>LlamaTree itself. Reads what it runs, and neither proposes nor approves.</summary>
    public const string Host = "host";

    public static readonly IReadOnlyList<string> All = [Owner, TestDesigner, Writer, Host];
}

/// <summary>Someone acting on a run's scenarios: the role LlamaTree found them in, and who they are.</summary>
/// <param name="Role">An <see cref="AppActorRole"/>.</param>
/// <param name="Id">The actor as a run's commands name it (<see cref="ReferenceActor"/>, or "worker:" and the worker's id).</param>
internal sealed record AppActor(string Role, string Id)
{
    /// <summary>
    /// Who <paramref name="actor"/> is to the scenarios of <paramref name="run"/>, by the rule the run itself
    /// approves by: the person is the owner; a worker whose role writes nothing, and who never had a go that
    /// wrote, is a test designer; LlamaTree is the host; everyone else, the lead among them, is counted with
    /// those who write, and can approve nothing.
    /// </summary>
    public static AppActor Of(EngineeringRun run, string actor)
    {
        if (actor == ReferenceActor.Person) return new AppActor(AppActorRole.Owner, actor);
        if (actor == ReferenceActor.Host) return new AppActor(AppActorRole.Host, actor);
        bool Writes(string? roleId) => run.Roles.FirstOrDefault(r => r.Id == roleId) is not { Writes: false };
        var designs = actor.StartsWith("worker:", StringComparison.Ordinal) && run.Worker(actor["worker:".Length..]) is { } worker
            && !Writes(worker.RoleId) && !run.Attempts.Any(a => a.WorkerId == worker.Id && Writes(a.RoleId ?? worker.RoleId));
        return new AppActor(designs ? AppActorRole.TestDesigner : AppActorRole.Writer, actor);
    }
}

/// <summary>When in a run something was approved.</summary>
internal static class AppStage
{
    /// <summary>Before anyone has begun to write the change: when scenarios are defined.</summary>
    public const string Planning = "planning";
    /// <summary>Once a go at writing has begun: from then on what is approved is frozen, and changes only by a proposal someone else approves.</summary>
    public const string Implementation = "implementation";

    public static readonly IReadOnlyList<string> All = [Planning, Implementation];

    /// <summary>Where <paramref name="run"/> stands: implementation once any go was had by a role that writes.</summary>
    public static string Of(EngineeringRun run) =>
        run.Attempts.Any(a => run.Roles.FirstOrDefault(r => r.Id == (a.RoleId ?? run.Worker(a.WorkerId)?.RoleId)) is not { Writes: false }) ? Implementation : Planning;
}

/// <summary>A change to a run's scenarios that someone asked for and nobody has approved: a new scenario, or the next version of one.</summary>
/// <param name="Id">The id the store made for it.</param>
/// <param name="Base">The digest of the approved version it was written against; null for a new scenario. Approved only while that is still the approved one.</param>
/// <param name="Digest">The <see cref="AppSpec.Digest"/> of what is proposed, as written: what an approver says it read.</param>
/// <param name="Example">The name of the acceptance example this scenario explains, if any. Explanation only (<see cref="AppKept.Example"/>).</param>
internal sealed record AppProposal(string Id, string Collection, AppSpec Spec, AppActor By, string Reason, string? Base, string Digest, DateTime At, string? Example);

/// <summary>One approved version of a scenario as the store keeps it. Never written over.</summary>
/// <param name="Spec">The scenario, pinned and approved.</param>
/// <param name="Environment">The digest of the profile, driver and fixture it was approved with (<see cref="AppPinned.Environment"/>).</param>
/// <param name="Identity">The persisted digest of the scenario and everything it runs with (<see cref="AppPinned.Identity"/>).</param>
/// <param name="Base">The digest of the version before it; null for the first.</param>
/// <param name="Stage">An <see cref="AppStage"/>: when in the run it was approved.</param>
/// <param name="Example">
/// The acceptance example it helps explain, by name; null when none. It is a note for whoever reads a result and
/// nothing else: no report of the examples is ever made from it, and a scenario that holds says nothing of whether
/// an example was shown to hold. Not part of any digest.
/// </param>
internal sealed record AppKept(string Collection, AppSpec Spec, string Environment, string Identity, string? Base, string Reason, string Proposal, AppActor ProposedBy, AppActor ApprovedBy, string Stage, DateTime At, string? Example)
{
    /// <summary>Whether the result is held to it or it only warns: fixed when it was approved, as part of what was approved.</summary>
    public bool Required => Spec.Required;
}

/// <summary>How one part of a scenario differs between two versions.</summary>
internal static class AppChangeKind
{
    public const string Added = "added", Removed = "removed", Changed = "changed", Moved = "moved";
}

/// <summary>One difference between two versions of a scenario, for showing.</summary>
/// <param name="Where">What differs: a property ("required", "fixture"), a step ("steps.contained"), or a part of one ("steps.contained.expect").</param>
/// <param name="Kind">An <see cref="AppChangeKind"/>.</param>
/// <param name="Before">What it was, as canonical JSON; null when it wasn't there. Likewise <paramref name="After"/>.</param>
/// <param name="Weakens">Whether the change asks less of the application: required made optional, a step or an expectation taken away. Said so that it is seen, not refused.</param>
internal sealed record AppChange(string Where, string Kind, string? Before, string? After, bool Weakens = false);

/// <summary>What approving a proposal came to.</summary>
/// <param name="Changes">How it differs from the version before it; everything as added for a first version.</param>
/// <param name="Reference">What the run is told (<see cref="ApproveScenario"/>).</param>
internal sealed record AppApproved(AppKept Kept, IReadOnlyList<AppChange> Changes, ScenarioRef Reference);

/// <summary>The differences between two versions of a scenario. A shape only.</summary>
internal static class AppDiff
{
    public static IReadOnlyList<AppChange> Between(AppSpec? before, AppSpec after) => [];
}

/// <summary>What approving another version of a scenario leaves standing for nothing. A shape only.</summary>
internal sealed record AppInvalidation(string Scenario, ScenarioRef? From, int ToVersion, string ToDigest, IReadOnlyList<AppEvidenceRef> Evidence, IReadOnlyList<string> Attempts, IReadOnlyList<string> Landings,
    IReadOnlyList<string> Superseded, bool? RequiredBefore, bool RequiredAfter, string? Why)
{
    public bool Any => false;

    public static AppInvalidation Of(EngineeringRun run, AppSpec next) => new(next.Id, null, next.Version, "", [], [], [], [], null, next.Required, null);
}

/// <summary>Whether a scenario can be run on this machine.</summary>
internal static class AppAvailable
{
    public const string Available = "available", Unavailable = "unavailable";
}

/// <summary>One approved scenario and whether this machine can run it. A shape only.</summary>
internal sealed record AppRequirement(string Scenario, int Version, string Digest, bool Required, string Driver, string State, string? Why)
{
    public bool Blocks => false;

    public static IReadOnlyList<AppRequirement> Of(IEnumerable<AppSpec> approved, IReadOnlyDictionary<string, int> drivers) => [];
}

/// <summary>The scenarios approved for one run's running application. A shape only: every call answers that it isn't there yet.</summary>
internal sealed class AppScenarioStore(string runFolder, string collection, IEnumerable<string> checkouts, TimeProvider? time = null, JournalFiles? files = null)
{
    public const string FolderName = "app-scenarios", ScenarioFile = "scenario.json", KeptFile = "kept.json", ProposalFile = "proposal.json";
    public const int Schema = 1;
    public const int MaxProposals = 200, MaxVersions = 1000, MaxReason = 2000;

    private static AppOutcome<T> No<T>() where T : class => AppOutcome<T>.No("not_there_yet", "Approved scenarios are not there yet.");

    public static string FolderOf(EngineeringStore store, string runId) => Path.GetDirectoryName(store.PathOf(runId))!;

    public string Collection => collection;

    private object Given => (runFolder, checkouts, time, files);

    public AppOutcome<AppKept> Read(AppActor reader, string id, int? version = null) => No<AppKept>();

    public AppOutcome<IReadOnlyList<AppKept>> Current(AppActor reader) => No<IReadOnlyList<AppKept>>();

    public AppOutcome<AppPinned> Use(AppActor reader, string id, AppTrusted trusted) => No<AppPinned>();

    public IReadOnlyList<AppProposal> Proposals(AppActor reader) => [];

    public AppOutcome<IReadOnlyList<AppChange>> Diff(AppActor reader, string proposal, AppTrusted trusted) => No<IReadOnlyList<AppChange>>();

    public AppOutcome<AppProposal> Propose(AppActor by, string? json, string? reason, string? @base, string? example = null, IReadOnlyCollection<string>? examples = null) => No<AppProposal>();

    public AppOutcome<AppApproved> Approve(AppActor by, string proposal, string read, string approval, AppTrusted trusted, string stage) => No<AppApproved>();

    public AppOutcome<AppApproved> Define(AppActor by, string? json, string approval, AppTrusted trusted, string stage, string? reason = null, string? example = null, IReadOnlyCollection<string>? examples = null) => No<AppApproved>();

    public AppOutcome<AppProposal> Reject(AppActor by, string proposal) => No<AppProposal>();
}
