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
    /// <summary>Shapes only: no name says yet which collection it is of, and everything is given to everyone.</summary>
    public const string HeldPrefix = "held.";
    public static string Of(string id) => Disclosed;
    public static bool Names(string collection, string id) => true;
    public static bool Given(string id, string role) => true;
    public static IReadOnlyList<ScenarioRef> Given(IEnumerable<ScenarioRef> references, string role) => [.. references];
    public static IReadOnlyList<AppEvidenceRef> Given(IEnumerable<AppEvidenceRef> evidence, string role) => [.. evidence];
    public static int Kept(IEnumerable<ScenarioRef> references, string role) => 0;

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
internal sealed record AppProposal(string Id, string Collection, AppSpec Spec, AppActor By, string Reason, string? Base, string Digest, DateTime At, string? Example, string? Approving = null);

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
    /// <summary>A shape only: nothing is kept yet of where a version asks less.</summary>
    public IReadOnlyList<string> Weakens => [];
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

/// <summary>Shapes only, of what the review asks for.</summary>
internal sealed record AppPreview(AppProposal Proposal, AppSpec Spec, string Environment, string Identity, int? FromVersion, IReadOnlyList<AppChange> Changes, string Reason)
{
    public bool Weakens => Changes.Any(c => c.Weakens);
    public bool EasesRequired => Changes.Any(c => c is { Where: "required", Weakens: true });
}

internal sealed record AppSetAside(string Scenario, int Version, string? Where, string Why);

internal sealed record AppReconciled(IReadOnlyList<AppKept> Completed, IReadOnlyList<string> Dropped, IReadOnlyList<AppSetAside> SetAside, IReadOnlyList<ScenarioRef> Missing);

/// <summary>
/// The differences between two versions of a scenario, for a person to read before approving the second.
/// </summary>
internal static class AppDiff
{
    /// <summary>How <paramref name="after"/> differs from <paramref name="before"/> (null: there was none), in the order a scenario is written. Who approved either is no part of it.</summary>
    public static IReadOnlyList<AppChange> Between(AppSpec? before, AppSpec after)
    {
        var changes = new List<AppChange>();
        var (was, now) = (before?.ToJson(), after.ToJson());
        foreach (var name in new[] { "id", "version", "kind", "intent", "required", "profile", "profileVersion", "driver", "driverVersion", "fixture", "fixtureVersion", "timeoutSeconds", "resources" })
        {
            var (a, b) = (was == null ? null : Canonical.Text(was[name]), Canonical.Text(now[name]));
            if (a != b) changes.Add(new AppChange(name, a == null ? AppChangeKind.Added : AppChangeKind.Changed, a, b, Weakens: name == "required" && a == "true" && b == "false"));
        }
        var (old, steps) = (before?.Steps ?? [], after.Steps);
        foreach (var gone in old.Where(o => steps.All(s => s.Id != o.Id)))
            changes.Add(new AppChange("steps." + gone.Id, AppChangeKind.Removed, Step(gone), null, Weakens: true));
        foreach (var step in steps)
        {
            if (old.FirstOrDefault(o => o.Id == step.Id) is not { } earlier)
            {
                changes.Add(new AppChange("steps." + step.Id, AppChangeKind.Added, null, Step(step)));
                continue;
            }
            if (earlier.Action != step.Action) changes.Add(new AppChange($"steps.{step.Id}.action", AppChangeKind.Changed, Canonical.Text(earlier.Action), Canonical.Text(step.Action)));
            if (earlier.Arguments != step.Arguments) changes.Add(new AppChange($"steps.{step.Id}.given", AppChangeKind.Changed, earlier.Arguments, step.Arguments));
            if (earlier.Expect != step.Expect)
                changes.Add(new AppChange($"steps.{step.Id}.expect", earlier.Expect == null ? AppChangeKind.Added : step.Expect == null ? AppChangeKind.Removed : AppChangeKind.Changed, earlier.Expect, step.Expect,
                    Weakens: earlier.Expect != null && (step.Expect == null || Fewer(earlier.Expect, step.Expect))));
        }
        // The order things are done in is part of what is approved: the steps both versions have, in another order.
        var (first, second) = (old.Select(o => o.Id).Where(id => steps.Any(s => s.Id == id)).ToList(), steps.Select(s => s.Id).Where(id => old.Any(o => o.Id == id)).ToList());
        if (!first.SequenceEqual(second)) changes.Add(new AppChange("steps", AppChangeKind.Moved, Canonical.Text(FactRules.Array(first)), Canonical.Text(FactRules.Array(second))));
        return changes;
    }

    private static string Step(AppStep step)
    {
        var o = FactRules.Node(step.Arguments)!.AsObject();
        o["id"] = step.Id;
        o["action"] = step.Action;
        if (step.Expect != null) o["expect"] = FactRules.Node(step.Expect);
        return Canonical.Text(o);
    }

    /// <summary>Whether something expected before is expected no more: a property of the expectation, or of one inside it, that is gone.</summary>
    private static bool Fewer(string before, string after)
    {
        static bool Gone(JsonNode? a, JsonNode? b) => a is JsonObject was && (b is not JsonObject now || was.Any(p => !now.ContainsKey(p.Key) || Gone(p.Value, now[p.Key])))
            || a is JsonArray list && (b is not JsonArray other || other.Count < list.Count);
        return Gone(FactRules.Node(before), FactRules.Node(after));
    }
}

/// <summary>
/// What approving another version of a scenario leaves standing for nothing, as data for whoever shows it and
/// whoever has to act on it. Nothing is changed by working it out.
/// </summary>
/// <param name="From">The version the run was held to until now; null when the scenario is new to the run, and then nothing is invalidated.</param>
/// <param name="Evidence">Every piece of evidence the run keeps of this scenario under another digest than the new one. It stays kept, as history, and says nothing of the scenario as approved now.</param>
/// <param name="Attempts">The goes at tasks that evidence was of, each once: what has to be looked at again.</param>
/// <param name="Landings">The landings it was of, each once.</param>
/// <param name="Superseded">Every digest this scenario was approved under for the run before: a decision someone saw or made on any of them is not a decision on the new one, and has to be made again.</param>
/// <param name="RequiredBefore">Whether the result was held to it before; null when it is new.</param>
/// <param name="Why">The same in words; null when nothing is invalidated.</param>
internal sealed record AppInvalidation(string Scenario, ScenarioRef? From, int ToVersion, string ToDigest, IReadOnlyList<AppEvidenceRef> Evidence, IReadOnlyList<string> Attempts, IReadOnlyList<string> Landings,
    IReadOnlyList<string> Superseded, bool? RequiredBefore, bool RequiredAfter, string? Why)
{
    /// <summary>Whether anything kept or decided is left standing for nothing.</summary>
    public bool Any => From != null && From.Digest != ToDigest;
    /// <summary>Shapes only: everyone is told everything.</summary>
    public const string Unnamed = "(held back)";
    public AppInvalidation For(string role) => this;

    /// <summary>
    /// What approving <paramref name="next"/> for <paramref name="run"/> invalidates, worked out from what the run
    /// refers to now (<see cref="EngineeringReferences.Approved"/>): before <see cref="ApproveScenario"/> is sent,
    /// to show it, and to act on once that is taken.
    /// </summary>
    public static AppInvalidation Of(EngineeringRun run, AppSpec next)
    {
        var digest = next.Digest;
        var from = EngineeringReferences.Approved(run).FirstOrDefault(s => s.Id == next.Id);
        if (from == null || from.Digest == digest) return new AppInvalidation(next.Id, from, next.Version, digest, [], [], [], [], from?.Required, next.Required, null);
        var evidence = run.References!.Evidence.Where(e => e.Scenario == next.Id && e.Spec != digest).ToList();
        var superseded = run.References.Scenarios.Where(s => s.Id == next.Id && s.Digest != digest).Select(s => s.Digest).Distinct(StringComparer.Ordinal).ToList();
        var why = $"Version {next.Version} of {next.Id} takes the place of version {from.Version}. "
            + (evidence.Count == 0 ? "Nothing was seen of the earlier one. " : $"What was seen of the earlier one ({evidence.Count} {(evidence.Count == 1 ? "piece" : "pieces")} of evidence) is kept as history and says nothing of this one: it has to be run again. ")
            + "A decision made on the earlier one is not a decision on this one."
            + (from.Required && !next.Required ? " The result was held to it, and would now only be warned by it." : "");
        return new AppInvalidation(next.Id, from, next.Version, digest, evidence, [.. evidence.Select(e => e.AttemptId).Distinct(StringComparer.Ordinal)],
            [.. evidence.Select(e => e.LandingId).OfType<string>().Distinct(StringComparer.Ordinal)], superseded, from.Required, next.Required, why);
    }
}

/// <summary>Whether a scenario can be run on this machine.</summary>
internal static class AppAvailable
{
    public const string Available = "available";
    /// <summary>Its driver is not installed here, or not in the version it was approved with. Reported; never a pass, and never a reason to ask less.</summary>
    public const string Unavailable = "unavailable";
}

/// <summary>One approved scenario and whether this machine can run it.</summary>
/// <param name="Required">As approved. Nothing about the machine changes it.</param>
/// <param name="State">An <see cref="AppAvailable"/>.</param>
internal sealed record AppRequirement(string Scenario, int Version, string Digest, bool Required, string Driver, string State, string? Why)
{
    /// <summary>Whether the result is held to something this machine can't show: to be reported, and what the result waits on.</summary>
    public bool Blocks => Required && State == AppAvailable.Unavailable;

    /// <summary>
    /// What a run is held to and warned by among <paramref name="approved"/>, each with whether its driver is
    /// here (<paramref name="drivers"/>: each driver installed on this machine, with its version). A required
    /// scenario whose driver is missing stays required and is unavailable: it is never made optional, left out or
    /// counted as held because the machine lacks what it takes.
    /// </summary>
    public static IReadOnlyList<AppRequirement> Of(IEnumerable<AppSpec> approved, IReadOnlyDictionary<string, int> drivers) =>
    [
        .. approved.Select(s =>
        {
            var why = !drivers.TryGetValue(s.Driver, out var version) ? $"The {s.Driver} driver is not installed on this machine, so {s.Id} can't be run here."
                : s.DriverVersion != version ? $"The {s.Driver} driver here is version {version}, and {s.Id} was approved with version {s.DriverVersion?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}." : null;
            return new AppRequirement(s.Id, s.Version, s.Digest, s.Required, s.Driver, why == null ? AppAvailable.Available : AppAvailable.Unavailable,
                why == null ? null : why + (s.Required ? " The result is held to it all the same: it is unavailable, not optional." : ""));
        }),
    ];
}

/// <summary>
/// The scenarios approved for one run's running application, in one of its two collections
/// (<see cref="AppCollection"/>): apart from the person's named examples and their evaluator
/// (<see cref="AcceptanceStore"/>), which are another thing with a store of their own, and in the run's own folder
/// in LlamaTree's data folder, never in the repository or a writer's worktree (every call refuses a place inside
/// one, compared as the folders really are).
/// </summary>
/// <remarks>
/// <para>Layout, under the run's folder: <c>app-scenarios/COLLECTION/SCENARIO/vN/</c> holds one approved version,
/// as <c>scenario.json</c> (the scenario, pinned and approved, as <see cref="AppSpec.ToJson"/> writes it) and
/// <c>kept.json</c> (who proposed and approved it, why, when, what it follows, and the digests it is known by);
/// <c>app-scenarios/COLLECTION/_proposals/ID/</c> holds a change nobody has approved yet. A version's folder is
/// written whole under another name and then given its own, so it is all there or not there, and it is never
/// written over: a change is the next version.</para>
/// <para>Who does what. Anyone the collection is given to may propose, with a reason (<see cref="Propose"/>); only
/// the owner or a test designer approves (<see cref="Approve"/>), and whoever writes the change never does, so a
/// writer has no way to put anything among what is approved. A first version defined while the run is still being
/// planned may be approved by whoever defined it; every change, and anything approved once writing has begun, is
/// approved by someone other than whoever proposed it.</para>
/// <para>Concurrency. A proposal names the approved version it was written against (<see cref="AppProposal.Base"/>),
/// and an approval names the proposal's content by digest. Under the store's lock, at the moment of saving, the
/// approved version has to be that one still and the new version the one after it: an editor who read an earlier
/// version, and an approval of other content, are refused and nothing is written.</para>
/// <para>Whether a scenario is required is part of what is approved, and fixed there: nothing here changes it but
/// another approved version, and a machine that lacks a driver reports the scenario unavailable
/// (<see cref="AppRequirement"/>).</para>
/// </remarks>
internal sealed class AppScenarioStore(string runFolder, string collection, IEnumerable<string> checkouts, TimeProvider? time = null, JournalFiles? files = null)
{
    public const string FolderName = "app-scenarios", ScenarioFile = "scenario.json", KeptFile = "kept.json", ProposalFile = "proposal.json", ApprovedFolder = "approved", SetAsideFolder = "_set-aside";
    public const int MaxProposalsEach = 20, MaxProposalsOwner = 50;

    // Shapes only, of what the review asks for: the run's references are taken and not looked at, an approval is still kept among the versions at once, and nothing is completed, abandoned, brought back in step or cleared.
    public AppOutcome<IReadOnlyList<AppKept>> Latest(AppActor reader) => Current(reader);
    public AppOutcome<IReadOnlyList<AppKept>> Current(AppActor reader, IReadOnlyList<ScenarioRef> approved) => Current(reader);
    public AppOutcome<AppPinned> Use(AppActor reader, string id, AppTrusted trusted, IReadOnlyList<ScenarioRef> approved) => Use(reader, id, trusted);
    public AppOutcome<AppPreview> Diff(AppActor reader, string proposal, AppTrusted trusted) =>
        Changes(reader, proposal, trusted) is { Value: { } changes } ? Proposals(reader).FirstOrDefault(p => p.Id == proposal) is { } p ? new AppOutcome<AppPreview>(new AppPreview(p, p.Spec, "", p.Digest, null, changes, p.Reason))
            : AppOutcome<AppPreview>.No(AppRefused.UnknownProposal, "No such change is waiting.") : AppOutcome<AppPreview>.No(Changes(reader, proposal, trusted).Code!, Changes(reader, proposal, trusted).Why!);
    public AppOutcome<AppKept> Complete(AppActor by, string proposal, IReadOnlyList<ScenarioRef> approved) =>
        Current(by).Value?.FirstOrDefault(k => k.Proposal == proposal) is { } kept ? new AppOutcome<AppKept>(kept) : AppOutcome<AppKept>.No(AppRefused.NotThereYet, "Nothing is completed yet.");
    public AppOutcome<AppProposal> Abandon(AppActor by, string proposal) => AppOutcome<AppProposal>.No(AppRefused.NotThereYet, "Nothing is abandoned yet.");
    public AppOutcome<AppReconciled> Reconcile(AppActor by, IReadOnlyList<ScenarioRef> approved) => AppOutcome<AppReconciled>.No(AppRefused.NotThereYet, "Nothing is brought back in step yet.");
    public AppOutcome<IReadOnlyList<AppProposal>> Clear(AppActor by, string? of = null) => AppOutcome<IReadOnlyList<AppProposal>>.No(AppRefused.NotThereYet, "Nothing is cleared yet.");
    public const int Schema = 1;
    /// <summary>The most changes waiting at once in a collection, the most versions of one scenario, and the longest reason.</summary>
    public const int MaxProposals = 200, MaxVersions = 1000, MaxReason = 2000;

    private const string ProposalsFolder = "_proposals", Unfinished = "_tmp", LockFile = ".lock";
    private static readonly string[] Devices = ["con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"];

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly JournalFiles _files = files ?? new JournalFiles();
    private readonly List<string> _checkouts = [.. checkouts];

    /// <summary>The folder a run's scenarios are kept in: beside its run.json.</summary>
    public static string FolderOf(EngineeringStore store, string runId) => Path.GetDirectoryName(store.PathOf(runId))!;

    /// <summary>Which <see cref="AppCollection"/> this is.</summary>
    public string Collection => collection;

    private string Root => Path.Combine(runFolder, FolderName);
    private string Folder(string of) => Path.Combine(Root, of);
    private string ScenarioFolder(string id) => Path.Combine(Folder(collection), id);
    private string VersionFolder(string id, int version) => Path.Combine(ScenarioFolder(id), "v" + version.ToString(System.Globalization.CultureInfo.InvariantCulture));
    private string ProposalFolder(string id) => Path.Combine(Folder(collection), ProposalsFolder, id);

    private static AppOutcome<T> No<T>(string code, string why) where T : class => AppOutcome<T>.No(code, why);

    /// <summary>Why nothing is read from or written to this store at all; null when it is where it may be and of a collection there is.</summary>
    private AppRefusal? Unusable() =>
        !AppCollection.All.Contains(collection) ? new AppRefusal(FactProblem.Invalid, $"\"{collection}\" is not a collection of scenarios ({string.Join(", ", AppCollection.All)}).")
        : AppPlaces.Misplaced(Root, _checkouts, "The approved scenarios") is { } misplaced ? new AppRefusal(AppRefused.Misplaced, misplaced)
        : null;

    private AppRefusal? Closed(AppActor reader) =>
        Unusable() ?? (!AppActorRole.All.Contains(reader.Role) ? new AppRefusal(AppRefused.NotAllowed, "That is nobody a run's scenarios are given to or changed by. Nothing was changed.")
            : AppCollection.MayRead(collection, reader.Role) ? null
            : new AppRefusal(AppRefused.Withheld, $"The {collection} scenarios are not given to {(reader.Role == AppActorRole.Writer ? "whoever writes the change" : "that reader")}."));

    /// <summary>A name a scenario can be kept under on every system: a name, not ending in a point, and none a system keeps for a device.</summary>
    private static bool Keepable(string id) => FactRules.Name(id) && id[^1] != '.' && !Devices.Contains(id.Split('.')[0].ToLowerInvariant());

    private static IEnumerable<string> Folders(string folder) => Directory.Exists(folder) ? Directory.GetDirectories(folder).Select(d => Path.GetFileName(d)!) : [];

    /// <summary>The scenarios a collection holds, by the exact names of their folders.</summary>
    private IEnumerable<string> Names(string of) => Folders(Folder(of)).Where(n => n[0] != '_');

    private List<int> Versions(string id) => !Names(collection).Contains(id, StringComparer.Ordinal) ? []
        : [.. Folders(ScenarioFolder(id)).Select(n => n.Length > 1 && n[0] == 'v' && n.AsSpan(1).IndexOfAnyExcept("0123456789") < 0 && int.TryParse(n.AsSpan(1), out var v) ? v : 0).Where(v => v > 0).Order()];

    // ---------------------------------------------------------------- reading

    private static JsonObject Actor(AppActor a) => new() { ["role"] = a.Role, ["id"] = a.Id };

    private static AppActor Actor(FactObject o, string name)
    {
        var a = o.Object(name);
        var actor = new AppActor(a.Text("role", 50), a.Text("id", 400));
        a.Done();
        return AppActorRole.All.Contains(actor.Role) && FactRules.Id(actor.Id) ? actor : throw o.Invalid(name, "is not someone a run knows.");
    }

    private string? Text(string path) => _files.Read(path) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    private AppOutcome<AppKept> Open(string id, int version)
    {
        AppOutcome<AppKept> Changed(string why) => No<AppKept>(AppRefused.ChangedSinceKept, $"Version {version} of {id} is not as it was kept: {why} It is not used, and no earlier version is used in its place.");
        var folder = VersionFolder(id, version);
        string? scenario, kept;
        try { (scenario, kept) = (Text(Path.Combine(folder, ScenarioFile)), Text(Path.Combine(folder, KeptFile))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return No<AppKept>(AppRefused.Unreadable, $"Version {version} of {id} can't be read: {ex.Message}"); }
        if (scenario == null || kept == null) return Changed("a file of it is gone.");
        var read = AppActions.Read(scenario);
        if (read.Value is not { } spec) return Changed(read.Why!);
        if (spec.Id != id || spec.Version != version || !spec.Pinned) return Changed("the scenario in it is another, or is not pinned and approved.");
        var envelope = FactObject.Read(kept, "What is kept with the scenario", Schema, o =>
        {
            var (of, name, n, digest, environment, identity) = (o.Text("collection", 50), o.Text("scenario", 200), o.Int("version"), o.Text("digest", 80), o.Text("environment", 80), o.Text("identity", 80));
            var value = new AppKept(of, spec, environment, identity, o.TextOrNull("base", 80), o.Text("reason", MaxReason), o.Text("proposal", 80), Actor(o, "proposedBy"), Actor(o, "approvedBy"), o.Text("stage", 50), o.Time("approvedAt"), o.TextOrNull("example", 400));
            o.Done();
            if (of != collection || name != id || n != version || digest != spec.Digest) throw o.NotWhole("It is of another scenario, version or content than the one beside it.");
            if (!Canonical.IsDigest(environment) || identity != AppPinned.IdentityOf(spec.Digest, environment)) throw o.NotWhole("Its identity is not that of the scenario and what it runs with.");
            if (value.ApprovedBy.Role != spec.Authority!.Role || !AppStage.All.Contains(value.Stage)) throw o.NotWhole("Who approved it is not who the scenario says did.");
            return value;
        });
        return envelope.Value is { } whole ? new AppOutcome<AppKept>(whole) : Changed(envelope.Why!);
    }

    /// <summary>The approved version of the scenario called exactly <paramref name="id"/> (the newest, or <paramref name="version"/>), for someone the collection is given to; or the code it is refused under and why.</summary>
    public AppOutcome<AppKept> Read(AppActor reader, string id, int? version = null)
    {
        if (Closed(reader) is { } closed) return AppOutcome<AppKept>.No(closed);
        var versions = Versions(id);
        if (versions.Count == 0 || version != null && !versions.Contains(version.Value))
            return No<AppKept>(AppRefused.UnknownScenario, $"No scenario called {id} is approved{(version != null ? $" in version {version}" : "")} among the {collection} ones. A scenario is known by its exact name.");
        return Open(id, version ?? versions[^1]);
    }

    /// <summary>The newest approved version of every scenario in the collection, in the order of their names. If one of them can't be used, that is the answer: none is left out quietly.</summary>
    public AppOutcome<IReadOnlyList<AppKept>> Current(AppActor reader)
    {
        if (Closed(reader) is { } closed) return AppOutcome<IReadOnlyList<AppKept>>.No(closed);
        var all = new List<AppKept>();
        foreach (var id in Names(collection).Order(StringComparer.Ordinal))
        {
            if (Versions(id) is not { Count: > 0 } versions) continue;
            var read = Open(id, versions[^1]);
            if (read.Value is not { } kept) return No<IReadOnlyList<AppKept>>(read.Code!, read.Why!);
            all.Add(kept);
        }
        return new AppOutcome<IReadOnlyList<AppKept>>(all);
    }

    /// <summary>
    /// The scenario called <paramref name="id"/> as approved, for running: read back, and held against the trusted
    /// profiles as they are now. Refused (<see cref="AppRefused.EnvironmentChanged"/>) when the profile, driver or
    /// fixture it was approved with is no longer what is kept under that version: what was approved was that
    /// program and that seed, and another needs another approval.
    /// </summary>
    public AppOutcome<AppPinned> Use(AppActor reader, string id, AppTrusted trusted)
    {
        var read = Read(reader, id);
        if (read.Value is not { } kept) return No<AppPinned>(read.Code!, read.Why!);
        var pinned = trusted.Pin(kept.Spec);
        if (pinned.Value is not { } now) return pinned;
        return now.Spec.Digest == kept.Spec.Digest && now.Environment == kept.Environment && now.Identity == kept.Identity ? new AppOutcome<AppPinned>(now with { Spec = kept.Spec })
            : No<AppPinned>(AppRefused.EnvironmentChanged, $"{id} was approved with a profile, driver or fixture that is not what the trusted profiles hold under those versions now. What was approved was that program and that seed: this needs another version, approved as this one was.");
    }

    private AppOutcome<AppProposal> OpenProposal(string id)
    {
        var folder = ProposalFolder(id);
        if (id.Length != 32 || id.AsSpan().IndexOfAnyExcept("0123456789abcdef") >= 0 || !Directory.Exists(folder)) return No<AppProposal>(AppRefused.UnknownProposal, "No such change is waiting to be approved.");
        var (scenario, written) = (Text(Path.Combine(folder, ScenarioFile)), Text(Path.Combine(folder, ProposalFile)));
        var read = AppActions.Read(scenario);
        if (read.Value is not { } spec) return No<AppProposal>(AppRefused.ChangedSinceKept, $"The proposed change is not as it was kept: {read.Why}");
        var proposal = FactObject.Read(written, "The proposed change", Schema, o =>
        {
            var value = new AppProposal(o.Text("id", 80), o.Text("collection", 50), spec, Actor(o, "by"), o.Text("reason", MaxReason), o.TextOrNull("base", 80), o.Text("digest", 80), o.Time("at"), o.TextOrNull("example", 400));
            o.Done();
            return value.Id == id && value.Collection == collection && value.Digest == spec.Digest ? value : throw o.NotWhole("It is of other content than the scenario beside it.");
        });
        return proposal.Value is { } whole ? new AppOutcome<AppProposal>(whole) : No<AppProposal>(AppRefused.ChangedSinceKept, $"The proposed change is not as it was kept: {proposal.Why}");
    }

    /// <summary>The changes waiting to be approved, oldest first, for someone the collection is given to (nothing for anyone else).</summary>
    public IReadOnlyList<AppProposal> Proposals(AppActor reader) => Closed(reader) != null ? []
        : [.. Folders(Path.Combine(Folder(collection), ProposalsFolder)).Select(id => OpenProposal(id).Value).OfType<AppProposal>().OrderBy(p => p.At).ThenBy(p => p.Id, StringComparer.Ordinal)];

    /// <summary>
    /// How the change <paramref name="proposal"/> differs from the approved version it was written against, with
    /// the versions it would run with filled in from <paramref name="trusted"/> as an approval would: what an
    /// approver is shown.
    /// </summary>
    public AppOutcome<IReadOnlyList<AppChange>> Changes(AppActor reader, string proposal, AppTrusted trusted)
    {
        if (Closed(reader) is { } closed) return AppOutcome<IReadOnlyList<AppChange>>.No(closed);
        var read = OpenProposal(proposal);
        if (read.Value is not { } p) return No<IReadOnlyList<AppChange>>(read.Code!, read.Why!);
        var pinned = trusted.Pin(p.Spec);
        if (pinned.Value is not { } next) return No<IReadOnlyList<AppChange>>(pinned.Code!, pinned.Why!);
        AppSpec? before = null;
        if (Versions(p.Spec.Id) is { Count: > 0 } versions)
        {
            var current = Open(p.Spec.Id, versions[^1]);
            if (current.Value == null) return No<IReadOnlyList<AppChange>>(current.Code!, current.Why!);
            before = current.Value.Spec;
        }
        return new AppOutcome<IReadOnlyList<AppChange>>(AppDiff.Between(before, next.Spec));
    }

    // ---------------------------------------------------------------- changing

    private AppOutcome<T> Locked<T>(Func<AppOutcome<T>> change) where T : class
    {
        Directory.CreateDirectory(runFolder);
        _files.MakeFolder(Root);
        // Another window or process is saving: its turn is short, and is waited for a moment.
        for (var go = 0; go < 40; go++)
        {
            if (_files.Lock(Path.Combine(Root, LockFile)) is { } held)
                using (held) return change();
            Thread.Sleep(50);
        }
        return No<T>(AppRefused.Busy, "Another window or process is changing this run's scenarios. Nothing was changed: read them again and try again.");
    }

    /// <summary>The digest of the approved version of <paramref name="id"/> now, its version, or why it can't be said.</summary>
    private (string? Digest, int Version, AppRefusal? Refusal) Head(string id)
    {
        if (Versions(id) is not { Count: > 0 } versions) return (null, 0, null);
        var read = Open(id, versions[^1]);
        return read.Value is { } kept ? (kept.Spec.Digest, versions[^1], null) : (null, versions[^1], new AppRefusal(read.Code!, read.Why!));
    }

    /// <summary>Why <paramref name="id"/> can't be this collection's scenario: another's name but for its capitals, here or in the other collection, or the other collection's already.</summary>
    private AppRefusal? Collides(string id)
    {
        foreach (var of in AppCollection.All)
            foreach (var name in Names(of))
            {
                if (name == id && of != collection) return new AppRefusal(AppRefused.NameCollision, $"{id} is one of the {of} scenarios already. A scenario is in one collection.");
                if (name != id && name.Equals(id, StringComparison.OrdinalIgnoreCase)) return new AppRefusal(AppRefused.NameCollision, $"{id} is the name of the scenario {name} but for its capitals. A scenario is known by its exact name, and two that some systems can't keep apart are not kept.");
            }
        return null;
    }

    private void Keep(string folder, params (string Name, JsonObject Content)[] written)
    {
        var temp = Path.Combine(Folder(collection), Unfinished, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        foreach (var (name, content) in written) _files.Write(Path.Combine(temp, name), new UTF8Encoding(false).GetBytes(content.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })));
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        // Given its own name in one step, and only if nothing has it: what is kept is never written over.
        try { Directory.Move(temp, folder); }
        catch
        {
            Remove(temp);
            throw;
        }
    }

    /// <summary>
    /// Asks for a change: a new scenario, or the next version of one, written as <paramref name="json"/> the way a
    /// person writes a scenario (no approval in it). Read strictly and held to its driver's actions; kept apart
    /// from what is approved, where it changes nothing until someone approves it.
    /// </summary>
    /// <param name="reason">Why. Needed for every change to an approved scenario, and for anything a writer asks for.</param>
    /// <param name="base">The digest of the approved version this was written against, as the editor read it; null for a new scenario.</param>
    /// <param name="example">The acceptance example this scenario helps explain, if any, which has to be one of <paramref name="examples"/> (the run's own, by name). Explanation only.</param>
    public AppOutcome<AppProposal> Propose(AppActor by, string? json, string? reason, string? @base, string? example = null, IReadOnlyCollection<string>? examples = null)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppProposal>.No(closed);
        if (by.Role == AppActorRole.Host || !FactRules.Id(by.Id)) return No<AppProposal>(AppRefused.NotAllowed, "A change to a run's scenarios is asked for by the owner, a test designer or a writer, who is named. LlamaTree itself asks for none.");
        var read = AppActions.Read(json);
        if (read.Value is not { } spec) return No<AppProposal>(read.Code!, read.Why!);
        if (spec.Authority != null) return No<AppProposal>(AppRefused.NotAllowed, "A proposed change says nothing of who approved it: that is said by whoever approves it, when they do.");
        if (!Keepable(spec.Id)) return No<AppProposal>(FactProblem.Invalid, $"\"{spec.Id}\" is not a name a scenario can be kept under on every system.");
        if (@base == null ? by.Role == AppActorRole.Writer && !FactRules.Words(reason) : !FactRules.Words(reason))
            return No<AppProposal>(AppRefused.ReasonRequired, "A change to what is approved says why, in words: whoever approves it has to be able to weigh it.");
        if (reason is { Length: > MaxReason }) return No<AppProposal>(AppRefused.ReasonRequired, $"The reason is said in at most {MaxReason} characters.");
        if (example != null && (examples == null || !examples.Contains(example, StringComparer.Ordinal)))
            return No<AppProposal>(AppRefused.UnknownExample, $"\"{(example.Length > 80 ? example[..80] + "…" : example)}\" is not the name of one of this run's acceptance examples. What a scenario explains is said by an example's exact name.");
        return Locked(() =>
        {
            if (Collides(spec.Id) is { } collision) return AppOutcome<AppProposal>.No(collision);
            var (current, version, unread) = Head(spec.Id);
            if (unread != null) return AppOutcome<AppProposal>.No(unread);
            if (current != @base) return No<AppProposal>(AppRefused.StaleEditor, current == null ? $"No version of {spec.Id} is approved, and this was written against one." : $"{spec.Id} has changed since this was written: version {version} is the approved one now. Read it again and make the change against that.");
            if (spec.Version != version + 1) return No<AppProposal>(AppRefused.StaleVersion, $"The next version of {spec.Id} is {version + 1}, and this says it is version {spec.Version}.");
            if (Folders(Path.Combine(Folder(collection), ProposalsFolder)).Count() >= MaxProposals) return No<AppProposal>(AppRefused.TooMany, $"{MaxProposals} changes are waiting to be approved already.");
            var proposal = new AppProposal(Guid.NewGuid().ToString("N"), collection, spec, by, reason?.Trim() is { Length: > 0 } said ? said : "Defined with the plan.", @base, spec.Digest, _time.GetUtcNow().UtcDateTime, example);
            Keep(ProposalFolder(proposal.Id), (ScenarioFile, spec.ToJson()), (ProposalFile, new JsonObject
            {
                ["schema"] = Schema, ["id"] = proposal.Id, ["collection"] = collection, ["by"] = Actor(by), ["reason"] = proposal.Reason, ["base"] = @base, ["digest"] = proposal.Digest,
                ["at"] = FactRules.Time(proposal.At), ["example"] = example,
            }));
            return new AppOutcome<AppProposal>(proposal);
        });
    }

    /// <summary>
    /// Approves the change <paramref name="proposal"/> as the next version of its scenario, and keeps it. By the
    /// owner or a test designer only; never by whoever writes the change, and not by whoever proposed it unless it
    /// is a first version defined while the run is still being planned. The approval is of the content
    /// <paramref name="read"/> names, with the versions it runs with filled in from <paramref name="trusted"/>; at
    /// the moment of saving the approved version has to be the one the change was written against still.
    /// </summary>
    /// <param name="read">The <see cref="AppProposal.Digest"/> the approver read and means.</param>
    /// <param name="approval">The id of this approval, as the run will name it (<see cref="AppAuthority.Approval"/>).</param>
    /// <param name="stage">An <see cref="AppStage"/>: where the run stands (<see cref="AppStage.Of"/>).</param>
    public AppOutcome<AppApproved> Approve(AppActor by, string proposal, string read, string approval, AppTrusted trusted, string stage, bool weakens = false)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppApproved>.No(closed);
        if (by.Role is not (AppActorRole.Owner or AppActorRole.TestDesigner) || !FactRules.Id(by.Id))
            return No<AppApproved>(AppRefused.NotAllowed, "A scenario is approved by the owner, or by someone who designs tests and writes none of the change: never by whoever writes it, and never by LlamaTree itself. Nothing was changed.");
        if (!AppStage.All.Contains(stage) || !FactRules.Id(approval)) return No<AppApproved>(FactProblem.Invalid, "An approval is named by an id, and says where the run stands.");
        return Locked(() =>
        {
            var opened = OpenProposal(proposal);
            if (opened.Value is not { } p) return No<AppApproved>(opened.Code!, opened.Why!);
            if (p.Digest != read) return No<AppApproved>(AppRefused.ApprovalMismatch, "That approval is of other content than this change holds. An approval is of one content, by its digest: read the change as it is and approve that.");
            if (p.By.Id == by.Id && (p.Base != null || stage != AppStage.Planning))
                return No<AppApproved>(AppRefused.SameReviewer, "A change to what is approved, and anything approved once writing has begun, is approved by someone other than whoever proposed it. Nothing was changed.");
            if (Collides(p.Spec.Id) is { } collision) return AppOutcome<AppApproved>.No(collision);
            var (current, version, unread) = Head(p.Spec.Id);
            if (unread != null) return AppOutcome<AppApproved>.No(unread);
            if (current != p.Base) return No<AppApproved>(AppRefused.StaleEditor, $"{p.Spec.Id} has changed since this change was written: {(version == 0 ? "no version of it is approved" : $"version {version} is the approved one now")}. It is not approved over that: make the change again against what is approved.");
            if (p.Spec.Version != version + 1) return No<AppApproved>(AppRefused.StaleVersion, $"The next version of {p.Spec.Id} is {version + 1}, and this is version {p.Spec.Version}.");
            if (version >= MaxVersions) return No<AppApproved>(AppRefused.TooMany, $"A scenario has at most {MaxVersions} versions.");
            var pinned = trusted.Pin(p.Spec);
            if (pinned.Value is not { } next) return No<AppApproved>(pinned.Code!, pinned.Why!);
            var approved = next.Spec.Approve(by.Role, approval);
            if (approved.Problem is { } problem) return No<AppApproved>(FactProblem.Invalid, problem);
            var (reference, unreferenced) = ScenarioRef.Of(approved);
            if (reference == null) return No<AppApproved>(FactProblem.Invalid, unreferenced!);
            AppSpec? before = null;
            if (version > 0) before = Open(p.Spec.Id, version).Value!.Spec;
            var kept = new AppKept(collection, approved, next.Environment, next.Identity, p.Base, p.Reason, p.Id, p.By, by, stage, _time.GetUtcNow().UtcDateTime, p.Example);
            try
            {
                Keep(VersionFolder(approved.Id, approved.Version), (ScenarioFile, approved.ToJson()), (KeptFile, new JsonObject
                {
                    ["schema"] = Schema, ["collection"] = collection, ["scenario"] = approved.Id, ["version"] = approved.Version, ["digest"] = approved.Digest, ["environment"] = kept.Environment, ["identity"] = kept.Identity,
                    ["base"] = kept.Base, ["reason"] = kept.Reason, ["proposal"] = kept.Proposal, ["proposedBy"] = Actor(kept.ProposedBy), ["approvedBy"] = Actor(by), ["stage"] = stage,
                    ["approvedAt"] = FactRules.Time(kept.At), ["example"] = kept.Example,
                }));
            }
            catch (IOException) when (Directory.Exists(VersionFolder(approved.Id, approved.Version)))
            {
                return No<AppApproved>(AppRefused.AlreadyThere, $"Version {approved.Version} of {approved.Id} is there already, and is not written over.");
            }
            Remove(ProposalFolder(p.Id));
            return new AppOutcome<AppApproved>(new AppApproved(kept, AppDiff.Between(before, approved), reference));
        });
    }

    /// <summary>
    /// Defines a new scenario while the run is being planned: proposed and approved in one step by the owner or a
    /// test designer, who is independent of whoever will write the change. Once writing has begun, and for any
    /// change, this is refused as <see cref="Approve"/> refuses it.
    /// </summary>
    public AppOutcome<AppApproved> Define(AppActor by, string? json, string approval, AppTrusted trusted, string stage, string? reason = null, string? example = null, IReadOnlyCollection<string>? examples = null)
    {
        if (by.Role is not (AppActorRole.Owner or AppActorRole.TestDesigner))
            return No<AppApproved>(AppRefused.NotAllowed, "A scenario is defined by the owner, or by someone who designs tests and writes none of the change. A writer may propose one, with a reason, for someone else to approve.");
        if (stage != AppStage.Planning)
            return No<AppApproved>(AppRefused.SameReviewer, "Writing has begun: what the work is held to is frozen. A scenario is added now as a proposal that someone other than whoever proposed it approves.");
        var proposed = Propose(by, json, reason, null, example, examples);
        if (proposed.Value is not { } p) return No<AppApproved>(proposed.Code!, proposed.Why!);
        var approved = Approve(by, p.Id, p.Digest, approval, trusted, stage);
        if (approved.Value == null) Remove(ProposalFolder(p.Id));
        return approved;
    }

    /// <summary>Turns the change <paramref name="proposal"/> down, or takes it back: the owner, a test designer, or whoever proposed it. Nothing approved is touched.</summary>
    public AppOutcome<AppProposal> Reject(AppActor by, string proposal)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppProposal>.No(closed);
        return Locked(() =>
        {
            var opened = OpenProposal(proposal);
            if (opened.Value is not { } p) return opened;
            if (by.Role is not (AppActorRole.Owner or AppActorRole.TestDesigner) && p.By.Id != by.Id) return No<AppProposal>(AppRefused.NotAllowed, "A change is turned down by the owner or a test designer, or taken back by whoever asked for it.");
            Remove(ProposalFolder(p.Id));
            return opened;
        });
    }

    private static void Remove(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
