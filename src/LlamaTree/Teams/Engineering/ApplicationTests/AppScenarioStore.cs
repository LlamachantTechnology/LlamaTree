using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// The two collections of scenarios a run has, kept apart, with who is given each.
/// </summary>
/// <remarks>
/// <para>This is an arrangement of who is told what, not secrecy. Every session and every check runs as the same
/// account on the same machine, and a process that means to can read both collections' files as it can any of the
/// account's. What is withheld is withheld from what LlamaTree gives a writer (its brief, its repair reasons, what
/// it may propose against); it is not hidden from hostile code running under that account, and nothing here
/// promises that it is.</para>
/// <para>Which collection a scenario is in is said by its name: a case held back is named
/// "<see cref="HeldPrefix"/>…", and no disclosed scenario is. So the two never share a name, nothing has to be
/// looked up in one collection to accept a name in the other, and whoever writes the change learns nothing of
/// which held-back cases exist from what is refused or accepted. It also means a list of a run's references can
/// be cut down to what a reader is given by the names alone (<see cref="Given(IEnumerable{ScenarioRef}, string)"/>).</para>
/// </remarks>
internal static class AppCollection
{
    /// <summary>The acceptance scenarios: what the work is openly held to. Whoever writes the change may read them.</summary>
    public const string Disclosed = "disclosed";
    /// <summary>The QA cases held back: read by the owner, a test designer and LlamaTree itself, and never given to whoever writes the change.</summary>
    public const string Withheld = "withheld";
    /// <summary>How the name of every case held back begins, and of no disclosed scenario (in any capitals).</summary>
    public const string HeldPrefix = "held.";

    public static readonly IReadOnlyList<string> All = [Disclosed, Withheld];

    /// <summary>Whether someone in <paramref name="role"/> (an <see cref="AppActorRole"/>) is given what <paramref name="collection"/> holds.</summary>
    public static bool MayRead(string collection, string role) => collection switch
    {
        Disclosed => AppActorRole.All.Contains(role),
        Withheld => role is AppActorRole.Owner or AppActorRole.TestDesigner or AppActorRole.Host,
        _ => false,
    };

    /// <summary>The collection a scenario called <paramref name="id"/> belongs to, by its name alone.</summary>
    public static string Of(string id) => id.StartsWith(HeldPrefix, StringComparison.OrdinalIgnoreCase) ? Withheld : Disclosed;

    /// <summary>Whether <paramref name="id"/> is a name a scenario of <paramref name="collection"/> may have: a held-back case begins exactly "held." and says something after it, and a disclosed scenario doesn't begin so in any capitals.</summary>
    public static bool Names(string collection, string id) =>
        collection == Withheld ? id.StartsWith(HeldPrefix, StringComparison.Ordinal) && id.Length > HeldPrefix.Length : collection == Disclosed && Of(id) == Disclosed;

    /// <summary>Whether someone in <paramref name="role"/> is given anything of the scenario called <paramref name="id"/>.</summary>
    public static bool Given(string id, string role) => MayRead(Of(id), role);

    /// <summary>Of a run's references to scenarios (<see cref="EngineeringReferences.Approved"/>, <see cref="EngineeringReferences.Missing(EngineeringRun, string, string)"/>), those someone in <paramref name="role"/> is given: what is shown to whoever writes the change has no held-back case in it, by name, version or digest.</summary>
    public static IReadOnlyList<ScenarioRef> Given(IEnumerable<ScenarioRef> references, string role) => [.. references.Where(r => Given(r.Id, role))];

    /// <summary>As <see cref="Given(IEnumerable{ScenarioRef}, string)"/>, of a run's references to evidence.</summary>
    public static IReadOnlyList<AppEvidenceRef> Given(IEnumerable<AppEvidenceRef> evidence, string role) => [.. evidence.Where(e => Given(e.Scenario, role))];

    /// <summary>How many of <paramref name="references"/> someone in <paramref name="role"/> is not given: all that may be said of them.</summary>
    public static int Kept(IEnumerable<ScenarioRef> references, string role) => references.Count(r => !Given(r.Id, role));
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

/// <summary>
/// Who did something to a run's scenarios, as it is kept and shown: a role and an id, and nothing more. It is a
/// description, read back from a file or said of someone, and nothing is done on the strength of one: what acts is
/// an <see cref="AppActor"/>.
/// </summary>
/// <param name="Role">An <see cref="AppActorRole"/>.</param>
/// <param name="Id">The actor as a run's commands name it (<see cref="ReferenceActor"/>, or "worker:" and the worker's id).</param>
internal sealed record AppWho(string Role, string Id)
{
    /// <summary>
    /// Whether the role is one this actor can have at all: only the person is the owner and only LlamaTree the
    /// host, and a test designer is a worker. Whether a worker really designs tests in a run is the run's to say
    /// (<see cref="AppActor.Of"/>); this is what can be told from the two alone, and what is kept is held to it
    /// when it is read back, so that "approved by the owner" beside a worker's id is not taken for an approval.
    /// </summary>
    public bool Fits => FactRules.Id(Id) && AppText.Hidden(Id, exact: true) == null && Role switch
    {
        AppActorRole.Owner => Id == ReferenceActor.Person,
        AppActorRole.Host => Id == ReferenceActor.Host,
        AppActorRole.TestDesigner => Id.StartsWith("worker:", StringComparison.Ordinal) && Id.Length > "worker:".Length,
        AppActorRole.Writer => Id is not (ReferenceActor.Person or ReferenceActor.Host),
        _ => false,
    };
}

/// <summary>
/// Someone acting on a run's scenarios: the role LlamaTree found them in, and who they are. Everything the store
/// does is done by one, and there are three ways to come by one and no fourth: read from the run
/// (<see cref="Of"/>), which gives a test designer or a writer and never the owner or LlamaTree itself; the
/// person's own controls (<see cref="ByPerson"/>), which give the owner and nothing else; and LlamaTree's own
/// scheduler (<see cref="ByHost"/>), which gives LlamaTree itself and nothing else. A role and an id written by
/// a caller are not one (that is an <see cref="AppWho"/>, which the store takes for nothing).
/// </summary>
/// <remarks>
/// Nothing in the language keeps other code in this program from calling <see cref="ByPerson"/> or
/// <see cref="ByHost"/>. What each gives is one place to look for who does: every caller of the first is a control
/// of the person's, every caller of the second is LlamaTree's own scheduler acting for the run it holds, and a
/// review of a new caller is a review of that (as with <see cref="AppAttendance.ByPerson"/>).
/// </remarks>
internal sealed class AppActor
{
    private AppActor(string role, string id, string? run, string? surface, int version = 0) => (Role, Id, Run, Surface, RunVersion) = (role, id, run, surface, version);

    /// <summary>The role of someone who is nobody to any run's scenarios: what asking with nothing to go by comes to. No store does anything for it.</summary>
    public const string Nobody = "nobody";

    /// <summary>An <see cref="AppActorRole"/>.</summary>
    public string Role { get; }
    /// <summary>The actor as a run's commands name it (<see cref="ReferenceActor"/>, or "worker:" and the worker's id).</summary>
    public string Id { get; }
    /// <summary>The id of the run this was read from; null for the person, who is the owner of every run. Someone's standing in one run is none in another (<see cref="AppRunRecord.Run"/>).</summary>
    public string? Run { get; }
    /// <summary>Where the person acted (a control's name), or which part of LlamaTree did (<see cref="ByHost"/>); null for anyone read from a run. An approval the person gives is kept with it (<see cref="AppKept.Surface"/>).</summary>
    public string? Surface { get; }
    /// <summary>
    /// The run's own count of its changes (<see cref="EngineeringRun.Version"/>) when this was read from it; 0 for
    /// the person. Who a worker is to a run is true of one reading: the store takes a worker only together with a
    /// record of that same reading (<see cref="AppRunRecord.RunVersion"/>, and who the record itself says they
    /// are), so that someone found to design tests before they were given the change to write is not taken for a
    /// designer afterwards.
    /// </summary>
    public int RunVersion { get; }

    /// <summary>The same as it is kept and shown.</summary>
    public AppWho Who => new(Role, Id);

    /// <summary>Whether the role is one this actor can have at all (<see cref="AppWho.Fits"/>).</summary>
    public bool Fits => Who.Fits;

    /// <summary>
    /// Who <paramref name="actor"/> (the session a call came in on, as the run names it: "worker:" and the
    /// worker's id, or the lead) is to the scenarios of <paramref name="run"/>, by the rule the run itself approves
    /// by: a worker whose role writes nothing, and who never had a go that wrote, is a test designer; everyone
    /// else, the lead among them, is counted with those who write, and can approve nothing.
    /// </summary>
    /// <remarks>
    /// <para>What that rule lets through, said plainly, since it is wider than the name: every worker that does not
    /// write is a "test designer" here, a reviewer among them, whatever the run calls its role. Such a worker may
    /// approve a change that asks less (with the word that it was shown that) of anything the person did not
    /// personally approve; only what the owner approved is the owner's alone to replace. A run that wants
    /// weakenings decided by a person has the person approve its scenarios; nothing here asks more.</para>
    /// <para>Never the owner and never LlamaTree itself. A caller that says it is the person
    /// (<see cref="ReferenceActor.Person"/>) or the host (<see cref="ReferenceActor.Host"/>), and one whose id is
    /// no id or holds a character that is not seen (<see cref="AppText.Hidden"/>: "worker:designer" and a space of
    /// no width is nobody the run knows), is given what nobody has: it may read what is disclosed, and proposes,
    /// approves, completes and clears nothing (<see cref="Fits"/> is false). The owner is made by the person's own
    /// controls alone (<see cref="ByPerson"/>), and the host by LlamaTree's own scheduler alone
    /// (<see cref="ByHost"/>). What comes back is as true as the run was when it was read: read it again, from the
    /// run as it is, for each thing that is done.</para>
    /// </remarks>
    public static AppActor Of(EngineeringRun run, string actor)
    {
        // A run that says no id of its own is no run anyone has a standing in, and nothing to go by gives nobody.
        if (run == null || actor == null || !Told(run.RunId)) return new AppActor(Nobody, actor ?? "", null, null);
        if (actor is ReferenceActor.Host or ReferenceActor.Person || !FactRules.Id(actor) || AppText.Hidden(actor, exact: true) != null) return new AppActor(AppActorRole.Writer, actor, run.RunId, null, run.Version);
        return new AppActor(Designs(run, actor) ? AppActorRole.TestDesigner : AppActorRole.Writer, actor, run.RunId, null, run.Version);
    }

    /// <summary>Whether <paramref name="run"/> says an id of its own: a text with something in it, and no character that is not seen.</summary>
    internal static bool Told(string? run) => !string.IsNullOrWhiteSpace(run) && !run.Any(c => c < ' ' || c == 0x7f) && AppText.Hidden(run, exact: true) == null;

    /// <summary>Whether <paramref name="actor"/> ("worker:" and an id) designs tests in <paramref name="run"/> as it is: a worker whose role writes nothing, and who never had a go that wrote.</summary>
    internal static bool Designs(EngineeringRun run, string actor)
    {
        bool Writes(string? roleId) => run.Roles.FirstOrDefault(r => r.Id == roleId) is not { Writes: false };
        return actor.StartsWith("worker:", StringComparison.Ordinal) && run.Worker(actor["worker:".Length..]) is { } worker
            && !Writes(worker.RoleId) && !run.Attempts.Any(a => a.WorkerId == worker.Id && Writes(a.RoleId ?? worker.RoleId));
    }

    /// <summary>
    /// The owner. For the person's own controls only: the handler of a click, a key or a typed command of the
    /// person's in the window, which says where (<paramref name="surface"/>, a control's name). Nothing that runs
    /// by itself (a scheduler, a watch, a worker's request, a tool a session calls, a recovery) calls this, and no
    /// word in a request stands in for it. Where the person acted is said: with no control named (null, or nothing
    /// but spaces) this is nobody, and the store does nothing for it. What is said is kept with an approval the
    /// person gives (<see cref="AppKept.Surface"/>).
    /// </summary>
    public static AppActor ByPerson(string surface) =>
        string.IsNullOrWhiteSpace(surface) || surface.Length > 200 || AppText.Hidden(surface, exact: true) != null ? new AppActor(Nobody, ReferenceActor.Person, null, null) : new AppActor(AppActorRole.Owner, ReferenceActor.Person, null, surface.Trim());

    /// <summary>
    /// LlamaTree itself, acting for <paramref name="run"/>. For LlamaTree's own scheduler only: the code that
    /// reads the run from its store and then runs, completes, abandons or reconciles for it, which says which part
    /// of it that is (<paramref name="part"/>). Nothing a session, a worker, a tool or a request says makes one,
    /// and no id in a call stands in for it (<see cref="Of"/> gives the host to nobody). It reads what it runs,
    /// and neither proposes nor approves.
    /// </summary>
    public static AppActor ByHost(EngineeringRun run, string part) =>
        run == null || !Told(run.RunId) ? new AppActor(Nobody, ReferenceActor.Host, null, null) : new AppActor(AppActorRole.Host, ReferenceActor.Host, run.RunId, part, run.Version);

    public override string ToString() => Role + " " + Id;
}

/// <summary>When in a run something was approved.</summary>
internal static class AppStage
{
    /// <summary>Before anyone has begun to write the change: when scenarios are defined.</summary>
    public const string Planning = "planning";
    /// <summary>Once a go at writing has begun: from then on what is approved is frozen, and changes only by a proposal someone else approves.</summary>
    public const string Implementation = "implementation";

    public static readonly IReadOnlyList<string> All = [Planning, Implementation];

    /// <summary>
    /// Where <paramref name="run"/> stands: implementation once any go was had by a role that writes. The store
    /// takes this from no caller: it is part of a reading of the run (<see cref="AppRunRecord.Stage"/>).
    /// </summary>
    public static string Of(EngineeringRun run) =>
        run.Attempts.Any(a => run.Roles.FirstOrDefault(r => r.Id == (a.RoleId ?? run.Worker(a.WorkerId)?.RoleId)) is not { Writes: false }) ? Implementation : Planning;
}

/// <summary>A change to a run's scenarios that someone asked for and nobody has approved: a new scenario, or the next version of one.</summary>
/// <param name="Id">The id the store made for it.</param>
/// <param name="Base">The digest of the approved version it was written against; null for a new scenario. Approved only while that is still the approved one.</param>
/// <param name="Digest">The <see cref="AppSpec.Digest"/> of what is proposed, as written. What an approval names is not this but the identity shown with the versions filled in (<see cref="AppPreview.Identity"/>).</param>
/// <param name="Example">The name of the acceptance example this scenario explains, if any. Explanation only (<see cref="AppKept.Example"/>).</param>
/// <param name="Approving">The id of an approval that was given for it and that the run has not been seen to record yet; null when none was given.</param>
internal sealed record AppProposal(string Id, string Collection, AppSpec Spec, AppWho By, string Reason, string? Base, string Digest, DateTime At, string? Example, string? Approving = null);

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
/// <param name="Weakens">Where this version asks less than the one before it, or something else in its place (each an <see cref="AppChange.Where"/>), as the approver was shown and approved it knowing. Empty for a first version and for one that only asks more. Whatever shows an approved version to a person (the window, a report) shows this with it, each place by name: it is the only record that the version asks less than the one before it and that someone said they knew, and a version shown without it reads as one that only ever asked more.</param>
/// <param name="Surface">Where the person approved it (the control's name, as <see cref="AppActor.ByPerson"/> was told); null for an approval a test designer gave. A note of how the approval was given, kept with it and part of no digest.</param>
/// <param name="Revision">The revision of the run's references the approver read (<see cref="AppRunRecord.Revision"/>): the run takes the approval only as one made on that revision (<see cref="ApproveScenario.ExpectedRevision"/>), so a later reading of the run that does not hold it says the run went on without it.</param>
internal sealed record AppKept(string Collection, AppSpec Spec, string Environment, string Identity, string? Base, string Reason, string Proposal, AppWho ProposedBy, AppWho ApprovedBy, string Stage, DateTime At, string? Example,
    IReadOnlyList<string> Weakens, int Revision = 0, string? Surface = null)
{
    /// <summary>Whether the result is held to it or it only warns: fixed when it was approved, as part of what was approved.</summary>
    public bool Required => Spec.Required;
}

/// <summary>How one part of a scenario differs between two versions.</summary>
internal static class AppChangeKind
{
    public const string Added = "added", Removed = "removed", Changed = "changed", Moved = "moved";
    /// <summary>Not changed, and said all the same: a version of a profile, driver or fixture kept where the trusted profiles hold a newer one.</summary>
    public const string Kept = "kept";
}

/// <summary>One difference between two versions of a scenario, for showing.</summary>
/// <param name="Where">What differs: a property ("required", "fixture"), a step ("steps.contained"), or a part of one ("steps.contained.expect").</param>
/// <param name="Kind">An <see cref="AppChangeKind"/>.</param>
/// <param name="Before">
/// What it was, as canonical JSON for showing; null when it wasn't there. Likewise <paramref name="After"/>. A value
/// under a name that says it is a secret is masked in it, and a character that is not seen is written out
/// (<see cref="AppSecrets.Shown(string?)"/>): it is what a person is shown, and the scenario itself is what is kept.
/// </param>
/// <param name="Weakens">Whether the change asks less of the application (<see cref="AppDiff"/> says exactly which changes are marked). Said so that it is seen, and approved as that.</param>
/// <param name="AsksElse">
/// Whether the change asks the application something else than was asked: another request (its method, path,
/// query or body), another thing done to a page or a window or done to another part of it, another action, another
/// driver, kind, profile or seed, or the same steps in another order. Whether that asks less can't be told from the
/// two texts, so it is said as what it is, shown as that, and approved only as a change that asks less is
/// (<see cref="AppScenarioStore.Approve"/>'s <c>weakens</c>). A change can be both, and then says both.
/// </param>
/// <param name="Why">What is to be known of the mark that the two texts do not say, in words: which version is pinned and which is the newest there is; why a step that was added is marked. Null where the two texts say it all.</param>
internal sealed record AppChange(string Where, string Kind, string? Before, string? After, bool Weakens = false, bool AsksElse = false, string? Why = null)
{
    /// <summary>Whether it is approved only by an approval that says it was shown: it asks less, or something else.</summary>
    public bool Marked => Weakens || AsksElse;
    /// <summary>How it is said beside the change where it is shown: "asks less", "asks something else", "asks less and asks something else", or null.</summary>
    public string? Mark => Weakens && AsksElse ? "asks less and asks something else" : Weakens ? "asks less" : AsksElse ? "asks something else" : null;
}

/// <summary>
/// What an approver is shown of a proposed change, and what an approval is then of.
/// </summary>
/// <param name="Spec">The scenario as it would be kept: with the versions of its profile, driver and fixture filled in from the trusted profiles as they are now.</param>
/// <param name="Identity">
/// The digest of everything shown here: that scenario and everything it would run with (<see cref="Pinned"/>),
/// the version of the run's record it is compared with, and who asked for the change, why, and which example it
/// names. An approval names this, and is refused when approving would keep or show anything else: the approver
/// approves what was shown, not what the trusted profiles or the files of the change hold a moment later.
/// </param>
/// <param name="FromVersion">The approved version it follows, as the run recorded it; null for a new scenario.</param>
/// <param name="Changes">How it differs from that version, with what asks less marked.</param>
/// <param name="Reason">Why, as whoever proposed it said, made safe to show as plain text (<see cref="AppText.Shown"/>).</param>
internal sealed record AppPreview(AppProposal Proposal, AppSpec Spec, string Environment, string Identity, int? FromVersion, IReadOnlyList<AppChange> Changes, string Reason)
{
    /// <summary>
    /// What the approver is told besides the change, each a line to show as it is: "runs a program LlamaTree has no
    /// rules for: NAME" for each program of the scenario's profile that the command rules know nothing of
    /// (<see cref="AppPinned.Unruled"/>). They are of what it would run with, not of the change, and are no part of the identity.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Whether it asks less than the version before it anywhere: then it is approved only as that (<see cref="AppScenarioStore.Approve"/>'s <c>weakens</c>).</summary>
    public bool Weakens => Changes.Any(c => c.Weakens);
    /// <summary>Whether it asks the application something else than the version before it anywhere (<see cref="AppChange.AsksElse"/>): approved only as a change that asks less is.</summary>
    public bool AsksElse => Changes.Any(c => c.AsksElse);
    /// <summary>The changes an approval has to say it was shown (<see cref="AppChange.Marked"/>), each with how it is marked.</summary>
    public IReadOnlyList<AppChange> Marked => [.. Changes.Where(c => c.Marked)];
    /// <summary>Whether it makes a required scenario optional: the person's alone to approve.</summary>
    public bool EasesRequired => Changes.Any(c => c is { Where: "required", Weakens: true });
    /// <summary>The identity the version would be kept and run under: the scenario and what it runs with (<see cref="AppPinned.IdentityOf"/>). What the run's record of the approval has to carry.</summary>
    public string Pinned => AppPinned.IdentityOf(Spec.Digest, Environment);
    /// <summary>
    /// Whether the version it follows is one the run recorded and the store no longer holds: nothing can then be
    /// shown of how it differs, so it is shown whole, marked as asking less (<see cref="AppPreview.Gone"/> among
    /// <see cref="Changes"/>), and is the person's alone to approve.
    /// </summary>
    public bool BaselineGone => Changes.Any(c => c.Where == Gone);
    /// <summary>The <see cref="AppChange.Where"/> of the one change that says the version before could not be read.</summary>
    public const string Gone = "baseline";
}

/// <summary>
/// What the run says of its approved scenarios, as the caller read it from the run: the only authority there is
/// on what was approved. Everything the store does that shows, approves, keeps, runs or clears anything takes one.
/// </summary>
/// <remarks>
/// <para>There is one way to come by one: <see cref="Of(EngineeringRun)"/> (and the same with the identities kept
/// beside the run), from a run. It has no constructor a caller can reach and is no record of the language (no
/// copy of it can be made with something changed), and it owns everything it says: each approval is copied when
/// it is read and copied again whenever it is handed out, and the identities stand behind a view that can only
/// be read, so that changing the run afterwards, or anything this hands out, changes nothing here. What it says
/// of the revision, the approvals, the identities, the stage, who designs tests and the run's id is what was
/// read. <see cref="None"/> is read from no run, and the store does nothing with it.</para>
/// <para>What it trusts, said plainly: the <see cref="EngineeringRun"/> object it is given. It can't tell a run
/// read from the run's store from one a caller made in memory, and a made one says whatever its maker wrote.
/// Whoever calls (the scheduler's code that tells the run and completes, A9) reads the run from
/// <see cref="EngineeringStore"/> for each thing that is done and gives that reading here, and never a run it was
/// handed by a session, a worker or a request. That is the one place this record's worth rests on.</para>
/// </remarks>
internal sealed class AppRunRecord
{
    private readonly List<ScenarioRef> _approved, _history;
    private readonly System.Collections.ObjectModel.ReadOnlyDictionary<string, string> _identities;
    private readonly HashSet<string> _designers;

    private AppRunRecord(EngineeringRun? run, IReadOnlyDictionary<string, string>? identities)
    {
        // Everything is copied here, each approval as a record of its own: nothing of the run that was read, and nothing a caller holds, is part of this afterwards.
        var told = run != null && AppActor.Told(run.RunId);
        // A run that says no id of its own is read for what it approved (the judge asks that of any run it is given), and is no run a store acts on, or anyone has a standing in.
        (Run, RunVersion, Revision) = (told ? run!.RunId : null, told ? run!.Version : 0, run?.References?.Revision ?? 0);
        Stage = told ? AppStage.Of(run!) : AppStage.Implementation;
        _history = run?.References?.Scenarios != null ? [.. run.References.Scenarios.Where(r => r != null).Select(Copy)] : [];
        _approved = [.. _history.GroupBy(s => s.Id, StringComparer.Ordinal).Select(g => g.Last())];
        _identities = new(new Dictionary<string, string>(identities ?? new Dictionary<string, string>(), StringComparer.Ordinal));
        _designers = told ? [.. run!.Workers.Select(w => "worker:" + w.Id).Where(w => AppActor.Designs(run, w))] : [];
    }

    private static ScenarioRef Copy(ScenarioRef r) =>
        new() { Id = r.Id, Version = r.Version, Digest = r.Digest, Required = r.Required, Role = r.Role, Approval = r.Approval, At = r.At, By = r.By, Identity = r.Identity };

    /// <summary>The revision of the run's references it was read at (<see cref="RunReferences.Revision"/>). A reading older than one the store has already acted on is not acted on.</summary>
    public int Revision { get; }

    /// <summary>The run's own count of its changes when it was read (<see cref="EngineeringRun.Version"/>). Whoever acts with this record was read from the run at that same count (<see cref="AppActor.RunVersion"/>), or the store does nothing.</summary>
    public int RunVersion { get; }

    /// <summary>The last approval of each scenario (<see cref="EngineeringReferences.Approved"/>), each a copy: what is changed in one that is handed out changes nothing here.</summary>
    public IReadOnlyList<ScenarioRef> Approved => [.. _approved.Select(Copy)];

    /// <summary>
    /// For each approval, under <see cref="Key"/>, the identity it was approved with (<see cref="AppKept.Identity"/>,
    /// as <see cref="AppApproved"/> gave it when the run was told): the scenario and the profile, driver and fixture it
    /// runs with. It is the run's side of the record that says this, never the store's: a scenario whose approval the
    /// run's side has no identity for is not run. Read only: there is nothing behind it a caller can change.
    /// </summary>
    public IReadOnlyDictionary<string, string> Identities => _identities;

    /// <summary>Every approval the run recorded, oldest first (<see cref="RunReferences.Scenarios"/>), by which earlier versions are known, each a copy.</summary>
    public IReadOnlyList<ScenarioRef>? History => [.. _history.Select(Copy)];

    /// <summary>
    /// Where the run stood when it was read (an <see cref="AppStage"/>): said by <see cref="Of(EngineeringRun)"/>
    /// from the run and by nothing else. No caller sets it. A record that was not read from a run says writing has
    /// begun, which is the stage nothing is defined on one person's word in.
    /// </summary>
    public string Stage { get; }

    /// <summary>The id of the run it was read from; null for a record that was read from none, and for one read from a run that says no id of its own. A store acts only on a reading of its own run (<see cref="AppScenarioStore"/>).</summary>
    public string? Run { get; }

    /// <summary>Who <paramref name="actor"/> ("worker:" and an id, or anyone else a run names) was to the run's scenarios when this was read: a test designer or a writer (<see cref="AppActor.Of"/> says by what rule).</summary>
    public string Who(string actor) => _designers.Contains(actor) ? AppActorRole.TestDesigner : AppActorRole.Writer;

    /// <summary>A run that has approved nothing, read from no run: it says nothing of where a run stands (<see cref="Stage"/>), and no store acts on it.</summary>
    public static AppRunRecord None { get; } = new(null, null);

    /// <summary>
    /// What <paramref name="run"/> says now, with the identities kept beside it (a copy of them: what is changed in
    /// the caller's afterwards is no part of this reading). Given no run, or a run that says no id of its own, it
    /// is <see cref="None"/>'s like: read from no run.
    /// </summary>
    public static AppRunRecord Of(EngineeringRun run, IReadOnlyDictionary<string, string> identities) => new(run, identities);

    /// <summary>
    /// What <paramref name="run"/> says now, with what each approval runs with as the run's own references say it
    /// (<see cref="ScenarioRef.Identity"/>; of two approvals of one version, the later). An approval kept without
    /// one has none here, and is not run. <paramref name="run"/> is believed as it is given: read it from the
    /// run's store (the remarks of the type say why).
    /// </summary>
    public static AppRunRecord Of(EngineeringRun run)
    {
        var identities = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var reference in run?.References?.Scenarios ?? [])
        {
            if (reference == null) continue;
            if (reference.Identity is { } identity) identities[Key(reference.Id, reference.Version)] = identity;
            else identities.Remove(Key(reference.Id, reference.Version));
        }
        return Of(run!, identities);
    }

    /// <summary>The name an identity is kept under: the scenario and the version.</summary>
    public static string Key(string id, int version) => id + "@" + version.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The approval of <paramref name="id"/> the run holds now (a copy); null when it approved none.</summary>
    public ScenarioRef? Scenario(string id) => _approved.LastOrDefault(r => r.Id == id) is { } held ? Copy(held) : null;

    /// <summary>The approval of that version the run recorded (a copy), if it is known.</summary>
    public ScenarioRef? Version(string id, int version) => (_approved.LastOrDefault(r => r.Id == id) is { } now && now.Version == version ? now : _history.LastOrDefault(r => r.Id == id && r.Version == version)) is { } found ? Copy(found) : null;

    /// <summary>The identity the run's side holds for that approval; null when it holds none.</summary>
    public string? Identity(ScenarioRef approval) => _identities.TryGetValue(Key(approval.Id, approval.Version), out var identity) && Canonical.IsDigest(identity) ? identity : null;
}

/// <summary>What approving a proposal came to.</summary>
/// <param name="Kept">The version as it will be kept. It is not among the approved versions yet: that is <see cref="AppScenarioStore.Complete"/>'s, once the run has recorded <paramref name="Reference"/>.</param>
/// <param name="Changes">How it differs from the version before it; everything as added for a first version.</param>
/// <param name="Reference">What the run is told (<see cref="ApproveScenario"/>).</param>
internal sealed record AppApproved(AppKept Kept, IReadOnlyList<AppChange> Changes, ScenarioRef Reference)
{
    /// <summary>What whoever approved or defined it is told of what it runs with, as <see cref="AppPreview.Notes"/> says it to whoever is shown the change: a line for each program of the profile that the command rules know nothing of.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>The revision the run is told the approval was made on (<see cref="ApproveScenario.ExpectedRevision"/>): the one the approver read.</summary>
    public int Revision => Kept.Revision;
    /// <summary>What the run's side keeps with the approval, under <see cref="AppRunRecord.Key"/>: the identity it was approved with.</summary>
    public KeyValuePair<string, string> Identity => new(AppRunRecord.Key(Kept.Spec.Id, Kept.Spec.Version), Kept.Identity);
}

/// <summary>
/// The differences between two versions of a scenario, for a person to read before approving the second.
/// </summary>
/// <remarks>
/// A change is marked as weakening when the later version accepts something the earlier one refused, as far as
/// that can be told without running anything:
/// <list type="bullet">
/// <item>required made optional; an intent of bugFix or refactor made anything else (each is also held to what the starting commit does, which a feature is not, and each to something else than the other);</item>
/// <item>a step taken away, whatever it expected (a step that only expected a refusal is asked no more);</item>
/// <item>anything a step expected that is gone, or expected otherwise unless the new way is plainly stricter (a
/// type made a value of that type, a list's length made its items, items in any order made the same in exact
/// order): a value made a matcher, another status, another value, a header gone or changed, "exact" made "any", a
/// captured value no longer kept (which drops its capture.NAME assertion) or kept from another field;</item>
/// <item>more time: the scenario's time made longer, or a step's own made longer or taken away.</item>
/// </list>
/// <para>A change to what is asked is marked too, as that (<see cref="AppChange.AsksElse"/>, "asks something else"),
/// because whether another request asks less is not something that can be told from the two texts, and a change
/// of what is sent can empty every expectation of its meaning while leaving it word for word (a booking made at
/// /bookings and one "made" at /health are both answered):</para>
/// <list type="bullet">
/// <item>what a step is given other than its own time and what it keeps: an http step's path (its query with it)
/// and body, a page's or a window's target (a label, a role and name, a test id, an automation id), a value, a key,
/// an item;</item>
/// <item>a step's action (the method, for http: getJson made postJson);</item>
/// <item>the driver, the kind, the profile or the fixture by name; the resources it is said to need to itself; and the steps both versions have in another order;</item>
/// <item>the kind of work (the intent), whichever way it is changed, feature made refactor among them: the judge asks something else of the commit the run started from for each, so the same evidence comes to another verdict (<see cref="AppChange.Why"/> says what each asks);</item>
/// <item>a step added that changes what the application keeps (a request that posts, a click, a value set), or
/// that stands before a step the version before had: what the approved steps meet is then what it left;</item>
/// <item>an older program or seed (<see cref="AppChange.Why"/> says which and what the newest is): a version of
/// the profile, the driver or the fixture lower than the one the version before ran with, and, where the trusted
/// profiles are given, one that is not the newest they hold, also when it is the one the version before ran with
/// (then said as <see cref="AppChangeKind.Kept"/>) and also in a first version.</item>
/// </list>
/// <para>Both marks need the same thing of an approval: that it says it was shown them, and one change can carry
/// both (what a step is given changed, and with it a captured value is no longer kept). What is still not marked:
/// a step added after every step there was that only looks, a value newly captured, a shorter time, and a newer
/// version of the profile, driver or fixture, which is part of the identity an approval names. An unmarked change
/// is not thereby shown to ask as much; the marks say where to look first.</para>
/// <para>What is shown of a step is for showing: a text under a name that says it is a secret is masked, and a
/// character that is not seen is written out (<see cref="AppSecrets.View"/>). One diff is one view: a text that
/// is not shown has the same number wherever it stands in it, so that what was kept and what was changed is seen.</para>
/// </remarks>
internal static class AppDiff
{
    /// <summary>How <paramref name="after"/> differs from <paramref name="before"/> (null: there was none), in the order a scenario is written. Who approved either is no part of it.</summary>
    /// <param name="trusted">The trusted profiles as they are, by which a version that is not the newest there is is told; without them only a version lower than the one before is.</param>
    public static IReadOnlyList<AppChange> Between(AppSpec? before, AppSpec after, AppTrusted? trusted = null)
    {
        var changes = new List<AppChange>();
        // One view for the whole of what is shown: a value that is not shown has one number in every change of this diff, before and after.
        var view = new AppSecrets.View();
        var (was, now) = (before?.ToJson(), after.ToJson());
        foreach (var name in new[] { "id", "version", "kind", "intent", "required", "profile", "profileVersion", "driver", "driverVersion", "fixture", "fixtureVersion", "timeoutSeconds", "resources" })
        {
            var (a, b) = (was == null ? null : Canonical.Text(was[name]), Canonical.Text(now[name]));
            // An older program or seed is another thing asked of, whether the proposal went back to it or stayed on it.
            if (name is "profileVersion" or "driverVersion" or "fixtureVersion")
            {
                var older = name switch
                {
                    "profileVersion" => Older("profile", after.Profile, before?.Profile == after.Profile ? before.ProfileVersion : null, after.ProfileVersion, trusted?.Profiles.Where(p => p.Id == after.Profile).Select(p => (int?)p.Version).Max()),
                    "driverVersion" => Older("driver", after.Driver, before?.Driver == after.Driver ? before.DriverVersion : null, after.DriverVersion, trusted?.Drivers.Where(d => d.Id == after.Driver).Select(d => (int?)d.Version).Max()),
                    _ => Older("fixture", after.Fixture, before?.Fixture == after.Fixture ? before.FixtureVersion : null, after.FixtureVersion, trusted?.Fixtures.Where(f => f.Id == after.Fixture).Select(f => (int?)f.Version).Max()),
                };
                if (a != b || older != null) changes.Add(new AppChange(name, a == null ? AppChangeKind.Added : a == b ? AppChangeKind.Kept : AppChangeKind.Changed, a, b, AsksElse: older != null, Why: older));
                continue;
            }
            if (a == b) continue;
            var weakens = before != null && name switch
            {
                "required" => before.Required && !after.Required,
                "intent" => before.Intent != AppIntent.Feature,   // each of the other two is also held to what the starting commit does
                "timeoutSeconds" => after.TimeoutSeconds > before.TimeoutSeconds,
                _ => false,
            };
            // Another driver, kind, program or seed is another thing asked of another thing.
            // And another set of things it has to itself is another way of running beside everything else.
            // And another kind of work is another question put to the same evidence: the judge reads the starting commit differently for each. A bug fix
            // or a refactor made something else drops what it asked of the starting commit, which is asking less; a feature made either is something else.
            var asksElse = before != null && (name is "kind" or "driver" or "profile" or "fixture" or "resources" || name == "intent" && !weakens);
            changes.Add(new AppChange(name, a == null ? AppChangeKind.Added : AppChangeKind.Changed, a, b, weakens, AsksElse: asksElse, Why: before != null && name == "intent" ? Judged(before.Intent, after.Intent) : null));
        }
        var (old, steps) = (before?.Steps ?? [], after.Steps);
        var (expected, expects) = (before == null ? [] : AppActions.Expected(before), AppActions.Expected(after));
        foreach (var gone in old.Where(o => steps.All(s => s.Id != o.Id)))
            changes.Add(new AppChange("steps." + gone.Id, AppChangeKind.Removed, Step(view, gone), null, Weakens: true));
        for (var at = 0; at < steps.Count; at++)
        {
            var step = steps[at];
            if (old.FirstOrDefault(o => o.Id == step.Id) is not { } earlier)
            {
                // A step added to steps that were approved: one that changes what the application keeps, or that stands before any of them, changes what they meet.
                var acts = before != null && AppActions.Of(after.Driver)?.Actions.FirstOrDefault(a => a.Name == step.Action) is { Changes: true };
                var precedes = before != null && steps.Skip(at + 1).Any(s => old.Any(o => o.Id == s.Id));
                changes.Add(new AppChange("steps." + step.Id, AppChangeKind.Added, null, Step(view, step), AsksElse: acts || precedes,
                    Why: acts && precedes ? "It changes what the application keeps, and stands before steps that were approved: they now meet what it left."
                        : acts ? "It changes what the application keeps." : precedes ? "It stands before steps that were approved: they now meet what it left." : null));
                continue;
            }
            var (had, has) = (expected.Where(e => e.Step == step.Id).ToList(), expects.Where(e => e.Step == step.Id).ToList());
            bool Less(Func<AppExpected, bool> which) => Fewer(after.Driver, [.. had.Where(which)], [.. has.Where(which)]);
            if (earlier.Action != step.Action) changes.Add(new AppChange($"steps.{step.Id}.action", AppChangeKind.Changed, Canonical.Text(earlier.Action), Canonical.Text(step.Action), AsksElse: true));
            if (earlier.Arguments != step.Arguments)
            {
                var less = Less(e => e.Id.StartsWith("capture.", StringComparison.Ordinal)) || Longer(earlier, step);
                changes.Add(new AppChange($"steps.{step.Id}.given", AppChangeKind.Changed, view.Shown(earlier.Arguments), view.Shown(step.Arguments), Weakens: less, AsksElse: Asked(earlier) != Asked(step)));
            }
            if (earlier.Expect != step.Expect)
                changes.Add(new AppChange($"steps.{step.Id}.expect", earlier.Expect == null ? AppChangeKind.Added : step.Expect == null ? AppChangeKind.Removed : AppChangeKind.Changed, view.Shown(earlier.Expect), view.Shown(step.Expect),
                    Weakens: Less(e => !e.Id.StartsWith("capture.", StringComparison.Ordinal))));
        }
        // The order things are done in is part of what is approved: the steps both versions have, in another order.
        var (first, second) = (old.Select(o => o.Id).Where(id => steps.Any(s => s.Id == id)).ToList(), steps.Select(s => s.Id).Where(id => old.Any(o => o.Id == id)).ToList());
        if (!first.SequenceEqual(second)) changes.Add(new AppChange("steps", AppChangeKind.Moved, Canonical.Text(FactRules.Array(first)), Canonical.Text(FactRules.Array(second)), AsksElse: true));
        return changes;
    }

    /// <summary>What the judge treats differently once a scenario's kind of work is changed, in words: what each of the two asks of the commit the run started from, and whose a failure is.</summary>
    private static string Judged(string before, string after)
    {
        static string Asks(string intent) => intent switch
        {
            AppIntent.BugFix => "a bug fix has to fail on the commit the run started from and hold on the result: holding on both shows no fix, and a failure the starting commit shows too is the change's to put right",
            AppIntent.Refactor => "a refactor has to hold on the commit the run started from and on the result: holding on the result alone shows no behaviour that was kept, and a failure the starting commit shows too is not held against the change",
            _ => "a feature has to hold on the result, whatever the commit the run started from showed, and a failure the starting commit shows too is the change's only for a scenario written for this run",
        };
        return $"The kind of work decides how the same evidence is judged: {Asks(before)}; {Asks(after)}. The same evidence can hold as one and be held back, or fail, as the other.";
    }

    /// <summary>What a step asks of the application: everything it is given but its own time and what it keeps of the answer, which are told apart on their own (<see cref="Longer"/>, the captures).</summary>
    private static string Asked(AppStep step)
    {
        var given = FactRules.Node(step.Arguments)!.AsObject();
        given.Remove("timeoutSeconds");
        given.Remove("capture");
        return Canonical.Text(given);
    }

    private static string Step(AppSecrets.View view, AppStep step)
    {
        var o = FactRules.Node(step.Arguments)!.AsObject();
        o["id"] = step.Id;
        o["action"] = step.Action;
        if (step.Expect != null) o["expect"] = FactRules.Node(step.Expect);
        return view.Shown(Canonical.Text(o))!;
    }

    /// <summary>Why version <paramref name="now"/> of something is an older one, in words: lower than the version before ran with (<paramref name="was"/>), or not the newest the trusted profiles hold (<paramref name="newest"/>). Null when it is neither.</summary>
    private static string? Older(string what, string id, int? was, int? now, int? newest) =>
        now is not { } pinned ? null
        : was is { } approved && pinned < approved ? $"Version {pinned} of the {what} {id}, where the version before this ran with version {approved}{(newest > pinned ? $"; the newest the trusted profiles hold is version {newest}" : "")}."
        : newest is { } top && pinned < top ? $"Version {pinned} of the {what} {id}; the newest the trusted profiles hold is version {top}."
        : null;

    /// <summary>Whether a step is given more time of its own than it was, or is no longer given a time of its own (and so has the scenario's).</summary>
    private static bool Longer(AppStep before, AppStep after)
    {
        static int? Seconds(AppStep s)
        {
            using var given = JsonDocument.Parse(s.Arguments);
            return given.RootElement.TryGetProperty("timeoutSeconds", out var seconds) ? AppExpect.Whole(seconds) : null;
        }
        return Seconds(before) is { } was && (Seconds(after) is not { } now || now > was);
    }

    /// <summary>
    /// Whether what a step expected before (<paramref name="had"/>) is not all still expected, at least as
    /// strictly, by <paramref name="has"/>. Things on a page are told apart by what they are and not by their
    /// place in the list, so that putting them in another order is no change.
    /// </summary>
    private static bool Fewer(string driver, List<AppExpected> had, List<AppExpected> has)
    {
        if (driver == AppDriverName.Browser)
        {
            static string Kind(AppExpected e) => e.Id[..e.Id.IndexOf('.')] + " " + e.Expected;
            var left = has.Select(Kind).ToList();
            return had.Select(Kind).Any(k => !left.Remove(k));
        }
        return had.Any(e => has.FirstOrDefault(n => n.Id == e.Id) is not { } now || now.Expected != e.Expected && !(e.Id.StartsWith("json.", StringComparison.Ordinal) && Stricter(e.Expected, now.Expected)));
    }

    /// <summary>Whether everything the expectation of a field <paramref name="after"/> accepts, <paramref name="before"/> accepted too, for the few ways that can be told from the two alone.</summary>
    private static bool Stricter(string before, string after)
    {
        using var was = JsonDocument.Parse(before);
        using var now = JsonDocument.Parse(after);
        var (b, a) = (was.RootElement, now.RootElement);
        static JsonElement? Value(JsonElement e) => e.ValueKind != JsonValueKind.Object ? e : e.TryGetProperty("equals", out var equals) ? equals : null;
        // The same value said the other way ("x" and {"equals": "x"}) is the same expectation.
        if (Value(b) is { } one && Value(a) is { } other) return AppExpect.Same(one, other);
        if (b.ValueKind != JsonValueKind.Object) return false;
        if (b.TryGetProperty("type", out var type) && !b.TryGetProperty("where", out _))
        {
            var count = b.TryGetProperty("count", out var n) ? AppExpect.Whole(n) : null;
            if (Value(a) is { } value) return count == null && AppExpect.TypeOf(value) == type.GetString();
            if (a.TryGetProperty("items", out var items)) return type.GetString() == "array" && (count == null || items.GetArrayLength() == count);
            if (a.TryGetProperty("captured", out _)) return false;
            return count == null && a.TryGetProperty("type", out var same) && same.GetString() == type.GetString();   // the same type, with a count or a filter added
        }
        if (a.ValueKind != JsonValueKind.Object) return false;
        if (b.TryGetProperty("items", out _) && a.TryGetProperty("items", out var has) && b.GetProperty("order").GetString() == AppExpect.Any && a.GetProperty("order").GetString() == AppExpect.Exact)
            return AppExpect.Holds(b, has);   // the same items, now in one order
        return false;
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
    /// <summary>What stands where the name of a held-back case would, in what someone not given it is shown.</summary>
    public const string Unnamed = "(held back)";

    /// <summary>Whether anything kept or decided is left standing for nothing.</summary>
    public bool Any => From != null && From.Digest != ToDigest || Scenario == Unnamed && Why != null;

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

    /// <summary>
    /// This, as someone in <paramref name="role"/> may be shown it. For a held-back case and whoever writes the
    /// change that is: which goes at tasks and which landings have to be looked at again, and that a case held
    /// back changed, with no name, no version, no digest, no reference to its evidence and nothing of whether it
    /// was or is required.
    /// </summary>
    public AppInvalidation For(string role) => AppCollection.Given(Scenario, role) ? this
        : new AppInvalidation(Unnamed, null, 0, "", [], Any ? Attempts : [], Any ? Landings : [], [], null, false,
            Any ? "A case that is held back from whoever writes the change was changed. What was seen of it before says nothing of it now: it has to be run again." : null);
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

/// <summary>An approval that was given and is not among the versions yet, with what the run is told to record it (<see cref="AppScenarioStore.Pending"/>).</summary>
/// <param name="Change">The change it was given for.</param>
/// <param name="Kept">What is kept of the approval: who gave it (<see cref="AppKept.ApprovedBy"/>), on which revision of the run (<see cref="AppKept.Revision"/>), and from where.</param>
/// <param name="Reference">What the run is told, with what the scenario runs with (<see cref="AppKept.Identity"/>) in it.</param>
/// <param name="Age">How long ago it was given, by the store's clock.</param>
/// <param name="Behind">How many revisions this reading of the run is past the one the approval was made on.</param>
/// <param name="Recorded">That this reading of the run holds it already: it is completed, not told again.</param>
internal sealed record AppPending(AppProposal Change, AppKept Kept, ScenarioRef Reference, TimeSpan Age, int Behind, bool Recorded);

/// <summary>A version found in the store that the run never approved, and where it was put out of the way.</summary>
/// <param name="Where">The folder it was moved to, beside the collection's scenarios; null when it could not be moved, and then it is still refused wherever it is read.</param>
internal sealed record AppSetAside(string Scenario, int Version, string? Where, string Why);

/// <summary>What bringing a store back in step with its run came to (<see cref="AppScenarioStore.Reconcile"/>).</summary>
/// <param name="Completed">Approvals the run had recorded and the store had not yet kept as versions: kept now.</param>
/// <param name="Dropped">Changes (by proposal id) whose approval the run never recorded: the approval is forgotten and the change waits to be approved again.</param>
/// <param name="SetAside">Versions the store held that the run never approved: moved out of the way, never completed. Nothing in the store is evidence of an approval; only the run's record is.</param>
/// <param name="Missing">What the run approved in this collection and the store does not hold as recorded. Nothing can be put in its place: it stays required, and missing, until another version is approved.</param>
internal sealed record AppReconciled(IReadOnlyList<AppKept> Completed, IReadOnlyList<string> Dropped, IReadOnlyList<AppSetAside> SetAside, IReadOnlyList<ScenarioRef> Missing)
{
    /// <summary>Versions that had been set aside and that this reading of the run names, by digest and approval: put back where they were.</summary>
    public IReadOnlyList<AppKept> Restored { get; init; } = [];
    /// <summary>Changes (by proposal id) whose approval this reading of the run does not hold and may simply not have seen yet: left as they are.</summary>
    public IReadOnlyList<string> Waiting { get; init; } = [];
    /// <summary>The same changes as <see cref="Waiting"/>, each with what its approval is, how long it has waited and why, so that whoever reconciles can act: tell the run (<see cref="AppScenarioStore.Pending"/>), or take the approval back (<see cref="AppScenarioStore.Abandon"/>).</summary>
    public IReadOnlyList<AppWaiting> Held { get; init; } = [];
}

/// <summary>An approval that waits with its change: for the run to record it, or for a file of it to be let go.</summary>
/// <param name="Approval">The id the approval was given under; null when what is kept of it can't be read.</param>
/// <param name="Revision">The revision of the run the approval was made on.</param>
/// <param name="Age">How long ago it was given, by this store's clock; never less than nothing.</param>
/// <param name="Behind">How many revisions the reading it was reconciled with is past the one it was made on: 0 while the run has not moved, which no amount of waiting changes. An approval waits for ever if the run is never told: past an age the caller sets, the run is told again (<see cref="AppScenarioStore.Pending"/> gives what to tell it) or the approval is taken back.</param>
/// <param name="Why"><see cref="NotRecorded"/> or <see cref="Busy"/>.</param>
internal sealed record AppWaiting(string Proposal, string Scenario, int Version, string? Approval, AppWho? By, int? Revision, DateTime? At, TimeSpan? Age, int? Behind, string Why)
{
    /// <summary>The run has not recorded the approval, and this reading of it is no later than the one the approval was made on: it may not have been told yet, or never was.</summary>
    public const string NotRecorded = "notRecorded";
    /// <summary>The approval could not be moved (among the versions, or aside): something else has a file of it open. A handle held under the same account blocks for as long as it is held, and nothing is done around it.</summary>
    public const string Busy = "busy";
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
/// <c>kept.json</c> (who proposed and approved it, why, when, what it follows, where it asks less, and the digests
/// it is known by); <c>app-scenarios/COLLECTION/_proposals/ID/</c> holds a change nobody has approved yet, and
/// under it <c>approved/</c> the version an approval was given for, until the run has recorded that approval;
/// <c>app-scenarios/COLLECTION/_set-aside/</c> holds what was found among the versions and was never approved by
/// the run, or that an approval was taken back from, each whole and able to be put back; <c>reconciled.json</c>
/// beside them holds the newest revision of the run the store has acted on. A version's folder is written whole
/// under another name and then given its own, so it is all there or not there, and it is never written over: a
/// change is the next version. Where the run recorded a version and the store lost it, its folder holds only
/// <c>gone.json</c>, the mark of its place, once a later version is kept over it.</para>
/// <para>What is the authority. The files are kept under the same account everything else runs as, so code run by
/// a check could write a folder that reads as an approved version, or take the newest one away so that the one
/// before it looks current. The store therefore answers two different questions differently. What it holds, for
/// looking at (<see cref="Read"/>, <see cref="Latest"/>), is read from the folder and held to itself: the versions
/// run from 1 with none missing, each names the digest of the one before it, each was approved by someone who
/// could have. Everything else takes the run's own record (<see cref="AppRunRecord"/>: for each scenario the name,
/// version, digest, whether required, who approved it, and what it was approved to run with), and the store is
/// only where the content of that is found. That holds for what is run or judged by (<see cref="Use"/>,
/// <see cref="Current"/>) and equally for what a change is shown and approved against and kept on top of
/// (<see cref="Diff"/>, <see cref="Approve"/>, <see cref="Complete"/>): a version the run did not record is not
/// used or compared with, a recorded one that is gone or differs is not replaced by another, and either is said
/// (<see cref="AppRefused.UnapprovedForRun"/>, <see cref="AppRefused.NotAsRecorded"/>). What a scenario was
/// approved to run with is said by the run's side alone (<see cref="AppRunRecord.Identities"/>): where it says
/// nothing, nothing is run (<see cref="AppRefused.IdentityNotRecorded"/>), whatever the files beside the scenario say.</para>
/// <para>What the run's record does not reach is said here too. An earlier version is held to the run's record
/// only where the run's history is given (<see cref="AppRunRecord.History"/>). The note of the newest revision
/// acted on is a file like the others: taken away, an older reading of the run is acted on again, which sets
/// aside and never destroys, and a newer reading puts it right; written higher than the run is, nothing is brought
/// in step until the run passes it, which stops work and approves nothing, or until the owner, from the window,
/// brings the store back in step with the run as it is (<see cref="Reconcile"/>), which sets the note to that
/// reading.</para>
/// <para>The order an approval is made in, so that a stop at any point leaves nothing approved that the run does
/// not know of:</para>
/// <list type="number">
/// <item><see cref="Propose"/> (or <see cref="Define"/>, while the run is planned): the change waits.</item>
/// <item><see cref="Diff"/>: what the approver is shown, with the identity an approval will name.</item>
/// <item><see cref="Approve"/>: the approval is kept with the change, as an intent. Nothing is among the versions.</item>
/// <item>The run is told (<see cref="ApproveScenario"/> with <see cref="AppApproved.Reference"/>, from the
/// approver, as made on <see cref="AppApproved.Revision"/>), and the run's side keeps <see cref="AppApproved.Identity"/> with it.</item>
/// <item>If the run took it: <see cref="Complete"/>, with the run's record read again, puts the version among the
/// versions. If the run refused it: <see cref="Abandon"/>.</item>
/// <item>After a stop anywhere, and before anything is run: <see cref="Reconcile"/> with the run's record
/// completes what the run recorded, forgets approvals the run went on without (the change waits again), sets aside
/// any version the run never approved, and puts back what was set aside and the run names. It never completes
/// anything on the strength of the files alone, never acts on a reading of the run older than one it has acted on,
/// and destroys nothing.</item>
/// </list>
/// <para>Who does what. Anyone the collection is given to may propose, with a reason (<see cref="Propose"/>); only
/// the owner or a test designer approves (<see cref="Approve"/>), and whoever writes the change never does, so a
/// writer has no way to put anything among what is approved. A first version defined while the run is still being
/// planned may be approved by whoever defined it; every change, and anything approved once writing has begun, is
/// approved by someone other than whoever proposed it. What the owner approved, only the owner replaces, and only
/// the owner makes a required scenario optional (the run holds to the same two rules). A change that asks less
/// anywhere, or asks something else in place of what was asked (<see cref="AppChange.AsksElse"/>), is approved
/// only by an approval that says it was shown that.</para>
/// <para>Who someone is, which run this is, and where the run stands, are never a caller's word. Whoever acts is
/// an <see cref="AppActor"/>, which is read from the run (<see cref="AppActor.Of"/>: a test designer or a writer,
/// never the owner or LlamaTree itself), made by the person's own controls in the window
/// (<see cref="AppActor.ByPerson"/>: the owner, and only there), or made by LlamaTree's own scheduler
/// (<see cref="AppActor.ByHost"/>: the host, and only there). The store is told which run it is of when it is
/// made, in the one way there is to make one, and a store that was told none does nothing. Everything but
/// reading what it holds takes a reading of that run (<see cref="AppRunRecord"/>, which only
/// <see cref="AppRunRecord.Of(EngineeringRun)"/> makes, and which owns what it read): a record read from no run,
/// a record of another run, nobody and no record at all, and someone read from another run are refused, by
/// every call, the owner's reconciling among them. A worker is taken only with the reading they were read from
/// (the run's own count of its changes is in both, and the record says who designs tests), so that one who has
/// since been given the change to write approves nothing; the calls that take no reading (reading what is held,
/// asking for a change without one, <see cref="Reject"/>, <see cref="Clear"/>) go by the actor as it is given.
/// Where the run stands is part of that reading (<see cref="AppRunRecord.Stage"/>). All of it is as true as the run object
/// was that the caller read: whoever calls reads the run from its store, makes the actor and the record from that
/// one reading, and calls, each time; the run's own command (<see cref="ApproveScenario"/>) is what finally takes
/// or refuses the approval.</para>
/// <para>What is never kept, and what is. A scenario's name is none the store keeps its own files under, and does
/// not end as they do. No name, label or reason holds a character that is not seen (<see cref="AppText.Hidden"/>);
/// a value that is sent or expected back may hold the joiners and selectors writing needs, and they are written out
/// wherever it is shown. Nothing holds a credential someone was issued (<see cref="AppSecrets.Known"/>,
/// <see cref="AppRefused.Secret"/>): there is no way yet to give a scenario one. Everything else is kept as written,
/// a password a sign-in sends among it, and what stands under a name that says it is a secret is masked where the
/// store shows it (<see cref="AppChange.Before"/>, <see cref="AppSecrets.Shown(AppSpec)"/>) and kept and sent as
/// it is: whoever shows a scenario shows it through those, and the files themselves hold it in clear.</para>
/// <para>Concurrency. A proposal names the approved version it was written against (<see cref="AppProposal.Base"/>),
/// and an approval names what it was shown by identity. Under the store's lock, at the moment of saving, the
/// approved version has to be that one still and the new version the one after it: an editor who read an earlier
/// version, and an approval of other content, are refused and nothing is written. One approval of a scenario
/// waits for the run at a time.</para>
/// <para>Whether a scenario is required is part of what is approved, and fixed there: nothing here changes it but
/// another approved version, and a machine that lacks a driver reports the scenario unavailable
/// (<see cref="AppRequirement"/>).</para>
/// <para>Whose folder it is. The folder says which run its scenarios are of (<see cref="OfFile"/>), and it says
/// so from the moment it is there: it is made under another name with its word in it and then given its own
/// (<see cref="Begin"/>, which the run's host calls when it makes the run's folder; the first change of a store
/// makes it the same way where the host has not). Every call of every store made over the folder reads that
/// word: a store told another run reads and changes nothing there (<see cref="AppRefused.NotAllowed"/>). Where
/// a folder has none, the run's own file beside it (run.json) is asked, and a store of the run it names gives
/// the folder its word with its first change, written whole and then named. A folder that holds scenarios and
/// has neither, or whose word can't be read (empty, cut short, of another kind), is read and changed by no
/// store, the run's own among them, until it is given its word again by <see cref="Begin"/>: by the owner, or
/// by LlamaTree itself where run.json names this run.</para>
/// <para>What a file or folder does to a call. No call throws for anything that is on the disk or for a handle
/// something else holds: a file or folder that can't be read, moved or written is answered as busy
/// (<see cref="AppRefused.Busy"/>), and one that holds something of another kind than was kept (a text where a
/// number is) reads as not there or not as kept, with what it was in words. Busy has no end the store can
/// set: a handle held open under the same account blocks whatever has to move that file for as long as it is
/// held, nothing is done around it, and every call that meets it fails closed and says so.</para>
/// <para>An approval is never taken apart. Whatever takes one away (<see cref="Reject"/>, <see cref="Abandon"/>,
/// <see cref="Clear"/>, <see cref="Reconcile"/>) moves its folder aside whole, under one name
/// (<see cref="SetAsideFolder"/>: the scenario, the version, a number of its own), where <see cref="Reconcile"/>
/// finds it again should the run name it; where it can't be moved (something else has a file of it open) it is
/// left where it is, and the call says so (<see cref="AppRefused.Busy"/>) or, in <see cref="Reconcile"/>, counts
/// it as waiting, with why (<see cref="AppReconciled.Held"/>).</para>
/// <para>An approval the run is never told. It waits, and no reading of a run that has not moved ends that:
/// <see cref="AppReconciled.Held"/> says how long each has waited and how far the run is past it, and
/// <see cref="Pending"/> gives, after any restart, what the run is told to record it. Whoever reconciles tells
/// the run again or, past an age of its choosing, takes the approval back (<see cref="Abandon"/>).</para>
/// <para>What whoever shows an approved version has to show, since nothing here can: <see cref="AppKept.Weakens"/>,
/// each place by name. It is the only record that a version asks less than the one before it and that the
/// approver said they knew; and such an approval may be a test designer's, which here is every worker that does
/// not write (<see cref="AppActor.Of"/>), of anything the person did not personally approve.</para>
/// </remarks>
internal sealed class AppScenarioStore(string runFolder, string run, string collection, IEnumerable<string> checkouts, TimeProvider? time = null, JournalFiles? files = null)
{
    /// <summary>The store of one collection of the run <paramref name="runId"/>, in that run's folder as <paramref name="store"/> keeps it.</summary>
    public static AppScenarioStore Of(EngineeringStore store, string runId, string collection, IEnumerable<string> checkouts) => new(FolderOf(store, runId), runId, collection, checkouts);

    /// <summary>
    /// The id of the run this store's scenarios are of: said when it is made, and by no call afterwards. A store
    /// that was told none (null, nothing, or a text with a character that is not seen or a control character in
    /// it) is of no run: every call on it is refused, and nothing it is given later makes it one's.
    /// </summary>
    public string Run => run ?? "";

    public const string FolderName = "app-scenarios", ScenarioFile = "scenario.json", KeptFile = "kept.json", ProposalFile = "proposal.json", ApprovedFolder = "approved", SetAsideFolder = "_set-aside";
    public const int Schema = 1;
    /// <summary>The most versions of one scenario, and the longest reason.</summary>
    public const int MaxVersions = 1000, MaxReason = 2000;
    /// <summary>
    /// The most changes waiting at once: from one writer or test designer, from the owner, and from all writers
    /// together. Each is counted apart, so that nobody's waiting changes stand in the way of the owner's or a test
    /// designer's, and the owner can clear them all (<see cref="Clear"/>).
    /// </summary>
    public const int MaxProposalsEach = 20, MaxProposalsOwner = 50, MaxProposals = 200;

    /// <summary>In a version's folder when the run recorded that version and the store lost it: what marks its place, so that the version after it follows something.</summary>
    public const string GoneFile = "gone.json";
    /// <summary>Where the store keeps the newest revision of the run it has acted on.</summary>
    public const string SeenFile = "reconciled.json";
    private const string ProposalsFolder = "_proposals", Unfinished = "_tmp", LockFile = ".lock";
    /// <summary>The folder's own word for which run its scenarios are of: written when a store of that run first changes anything in it, and read by every call of every store made over it.</summary>
    public const string OfFile = "of.json";
    /// <summary>Every name the store itself keeps something under, beside or inside a scenario's folder: no scenario is called any of them, in any capitals.</summary>
    private static readonly string[] Own = [FolderName, ScenarioFile, KeptFile, ProposalFile, GoneFile, SeenFile, OfFile, ApprovedFolder, SetAsideFolder, ProposalsFolder, Unfinished, LockFile, AppCollection.Disclosed, AppCollection.Withheld];
    /// <summary>How the names of the store's own files end, and of what a system or an editor leaves beside a file: no scenario's name ends so, in any capitals.</summary>
    private static readonly string[] OwnEndings = [".json", ".lock", ".bak", ".tmp"];
    private static readonly string[] Devices = ["con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"];

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly JournalFiles _files = files ?? new JournalFiles();
    private readonly List<string> _checkouts = [.. checkouts];

    /// <summary>The folder a run's scenarios are kept in: beside its run.json.</summary>
    public static string FolderOf(EngineeringStore store, string runId) => Path.GetDirectoryName(store.PathOf(runId))!;

    /// <summary>Which <see cref="AppCollection"/> this is.</summary>
    public string Collection => collection;

    private string Root => Path.Combine(runFolder, FolderName);
    private string Top => Path.Combine(Root, collection);
    private string ScenarioFolder(string id) => Path.Combine(Top, id);
    private static string V(int version) => "v" + version.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private string VersionFolder(string id, int version) => Path.Combine(ScenarioFolder(id), V(version));
    private string ProposalFolder(string id) => Path.Combine(Top, ProposalsFolder, id);

    private static AppOutcome<T> No<T>(string code, string why) where T : class => AppOutcome<T>.No(code, why);

    /// <summary>Why nothing is read from or written to this store at all; null when it is where it may be and of a collection there is.</summary>
    private AppRefusal? Unusable() => Unplaced() ?? (Other() is not { } other ? null
        : other.Says == HeldWord ? new AppRefusal(AppRefused.Busy, $"The file that says which run these scenarios are of ({OfFile}, or the run's own file beside the folder) could not be read: something else has it open. Nothing was read or changed, and nothing is concluded from it: try again.")
        : new AppRefusal(AppRefused.NotAllowed, Foreign(other)));

    /// <summary>As <see cref="Unusable"/>, without asking the folder which run it is of: what is wrong with the store as it was made.</summary>
    private AppRefusal? Unplaced() =>
        !AppActor.Told(run) ? new AppRefusal(AppRefused.NotAllowed, "This store was not told which run its scenarios are of. A store is of one run, said when it is made, and does nothing without one.")
        : string.IsNullOrWhiteSpace(runFolder) ? new AppRefusal(FactProblem.Invalid, "This store was not told where its run's folder is.")
        : !AppCollection.All.Contains(collection) ? new AppRefusal(FactProblem.Invalid, $"\"{collection}\" is not a collection of scenarios ({string.Join(", ", AppCollection.All)}).")
        : AppPlaces.Misplaced(Root, _checkouts, "The approved scenarios") is { } misplaced ? new AppRefusal(AppRefused.Misplaced, misplaced)
        : null;

    private static string Foreign((string Says, bool Mendable) other) =>
        $"This store was told its scenarios are of one run, and the folder it was given says {other.Says}. A folder's scenarios are of the run it was made for, and a store reads and changes nothing in a folder that does not say it is its run's."
        + (other.Mendable ? $" Where the folder is this run's and its word ({OfFile}) is gone or damaged, the owner, from the window, gives it its word again, or LlamaTree itself does where the run's own file beside the folder names this run (Begin)." : "");

    /// <summary>What <paramref name="path"/> says under <paramref name="member"/>: a text (State 1), nothing that is a text (State 0, the file damaged or of another kind), or no file (State -1). A byte order mark before it is passed over.</summary>
    private (int State, string? Text) Said(string path, string member)
    {
        try
        {
            if (_files.Read(path) is not { } bytes) return (-1, null);
            using var read = JsonDocument.Parse(bytes.AsMemory(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0));
            return read.RootElement.ValueKind == JsonValueKind.Object && read.RootElement.TryGetProperty(member, out var said) && said.ValueKind == JsonValueKind.String ? (1, said.GetString()) : (0, null);
        }
        // Held by something else, or not this account's to read: that is no damage, and nothing is concluded from it (State 2).
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (2, null); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or NotSupportedException) { return (0, null); }
    }

    /// <summary>What <see cref="Other"/> answers where the folder's word, or the run's own file, is there and could not be read now: busy, and nothing against anyone.</summary>
    private const string HeldWord = "\u0000held";

    /// <summary>Whether the folder holds anything a store keeps: anything at all but the file it is locked by and what a write left unfinished.</summary>
    private bool Holds()
    {
        try
        {
            return Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Select(e => Path.GetFileName(e)!).Any(n => n != LockFile && !n.EndsWith(".tmp", StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>
    /// What the folder says against this store's run, in words, and whether that is something a person or the
    /// host can put right (<see cref="Begin"/>); null when it says it is this run's. The folder's own word
    /// (<see cref="OfFile"/>) counts first, and it is there from the moment the folder is: the folder is made with
    /// it in it. Where a folder has none (it was made by an earlier LlamaTree, or the word was taken away), the
    /// run's own file beside it is asked. A folder with neither, or whose word can't be read, is read and changed
    /// by nobody, this run's own stores among them, until it is given its word again; one that holds nothing yet
    /// says nothing against anyone, and the first change makes it with its word.
    /// </summary>
    private (string Says, bool Mendable)? Other()
    {
        var of = Said(Path.Combine(Root, OfFile), "run");
        if (of.State == 1) return of.Text == run ? null : ("they are of another run", false);
        if (of.State == 2) return (HeldWord, false);
        var own = Said(Path.Combine(runFolder, "run.json"), "runId");
        if (own.State == 2) return (HeldWord, false);
        if (own.State == 1 && own.Text != run) return ("it is the folder of another run", false);
        if (of.State == 0) return ("nothing that can be read of which run they are of", true);
        return own.State == 1 || !Holds() ? null : ("nothing of which run they are of", true);
    }

    private byte[] Word() => new UTF8Encoding(false).GetBytes(new JsonObject { ["schema"] = Schema, ["run"] = run }.ToJsonString());

    /// <summary>Makes the folder with its word in it, in one step, where there is no folder: it is all there under its name or not there.</summary>
    private void Found()
    {
        Directory.CreateDirectory(runFolder);
        if (Directory.Exists(Root)) return;
        var temp = Root + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            _files.MakeFolder(temp);
            _files.Write(Path.Combine(temp, OfFile), Word());
            _files.MoveDirectory(temp, Root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && Directory.Exists(Root)) { }   // another store made it first
        finally
        {
            if (Directory.Exists(temp)) Remove(temp);
        }
    }

    /// <summary>Gives a folder that is there without its word its word: written whole under another name and then given its own, and only if nothing has it.</summary>
    private void Word(string of)
    {
        var temp = Path.Combine(Root, "of." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            _files.Write(temp, Word());
            File.Move(temp, of, overwrite: false);
        }
        catch (IOException) when (File.Exists(of)) { }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Makes this run's folder of scenarios with its word in it (<see cref="OfFile"/>), or gives a folder of this
    /// run's that has lost its word, or whose word can't be read, its word again. For the run's host when it makes
    /// the run's folder, and the one repair there is: by LlamaTree itself only where the run's own file beside the
    /// folder (run.json) names this run, and by the owner, from the window, unless that file names another. A
    /// folder whose word names another run is nobody's to take this way. The word that was damaged is kept beside
    /// the new one, under another name. Answers the run's id.
    /// </summary>
    public AppOutcome<string> Begin(AppActor by, AppRunRecord record) => Safely(() =>
    {
        if (Unplaced() is { } unplaced) return AppOutcome<string>.No(unplaced);
        if (record?.Run == null || record.Run != run) return No<string>(AppRefused.NotAllowed, "That record is no reading of the run these scenarios are of. Nothing was changed.");
        if (by == null || by.Role is not (AppActorRole.Host or AppActorRole.Owner) || !by.Fits || by.Run != null && by.Run != run)
            return No<string>(AppRefused.NotAllowed, "A run's folder of scenarios is made, and given its word again, by LlamaTree itself or by the owner. Nothing was changed.");
        Found();
        return Under(() =>
        {
            var path = Path.Combine(Root, OfFile);
            var (of, own) = (Said(path, "run"), Said(Path.Combine(runFolder, "run.json"), "runId"));
            // A word that is only held is not a damaged word: it is not moved out of the way, and nothing is written beside it.
            if (of.State == 2 || own.State == 2)
                return No<string>(AppRefused.Busy, $"The file that says which run these scenarios are of ({OfFile}, or the run's own file beside the folder) could not be read: something else has it open. Nothing was changed: try again.");
            if (of.State == 1) return of.Text == run ? new AppOutcome<string>(run) : No<string>(AppRefused.NotAllowed, Foreign(("they are of another run", false)) + " Nothing was changed.");
            if (own.State == 1 && own.Text != run) return No<string>(AppRefused.NotAllowed, Foreign(("it is the folder of another run", false)) + " Nothing was changed.");
            if (own.State != 1 && by.Role != AppActorRole.Owner && Holds())
                return No<string>(AppRefused.NotAllowed, "The folder holds scenarios and does not say which run they are of, and the run's own file beside it does not say either. LlamaTree itself does not take such a folder for this run: the owner does, from the window. Nothing was changed.");
            if (of.State == 0)
            {
                // Kept, not destroyed: whoever looks into it afterwards finds what it held.
                try { File.Move(path, Path.Combine(Root, "of.damaged." + Guid.NewGuid().ToString("N") + ".tmp")); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return No<string>(AppRefused.Busy, "The folder's damaged word could not be moved out of the way (something else has it open). Nothing was changed: try again.");
                }
            }
            Word(path);
            return Said(path, "run") is (1, var now) && now == run ? new AppOutcome<string>(run) : No<string>(AppRefused.Busy, "The folder's word could not be written. Nothing else was changed: try again.");
        });
    });

    /// <summary>
    /// Nothing a file or a folder does makes a call of the store throw: one that is held open by something else,
    /// or not this account's to change, is answered as busy (<see cref="AppRefused.Busy"/>), and one that holds
    /// something of another kind than was kept is answered as unreadable (<see cref="AppRefused.Unreadable"/>),
    /// each with what it was in words. What the call had done by then stays done and nothing is destroyed:
    /// <see cref="Reconcile"/> brings what was half done back in step.
    /// </summary>
    private static AppOutcome<T> Safely<T>(Func<AppOutcome<T>> call) where T : class
    {
        try { return call(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return No<T>(AppRefused.Busy, $"A file or folder of this run's scenarios could not be read, moved or written: something else has it open, or it is not this account's to change ({AppText.Shown(ex.Message, 300)}). Nothing was destroyed, and what was asked was not finished: try again, and bring the store back in step (reconcile) before anything is run.");
        }
        catch (NullReferenceException)
        {
            return No<T>(FactProblem.Invalid, "Something a call of the store has to be given was not given: a name, the trusted profiles, a reading of the run, or who is asking. Nothing was changed.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or NotSupportedException)
        {
            return No<T>(AppRefused.Unreadable, $"Something kept with this run's scenarios is not of the kind that was kept there, or a name given is none a file can have ({AppText.Shown(ex.Message, 300)}). Nothing was destroyed, and what was asked was not finished.");
        }
    }

    private AppRefusal? Closed(AppActor reader) =>
        Unusable() ?? (reader == null ? new AppRefusal(AppRefused.NotAllowed, "Nobody was said to be asking. Whoever acts on a run's scenarios is read from the run, or is the person at a control of the window. Nothing was changed.")
            : !AppActorRole.All.Contains(reader.Role) ? new AppRefusal(AppRefused.NotAllowed, "That is nobody a run's scenarios are given to or changed by. Nothing was changed.")
            // Who someone is to one run's scenarios says nothing of another's: someone read from another run reads and changes nothing here.
            : reader.Run != null && reader.Run != run ? new AppRefusal(AppRefused.NotAllowed, "Who that is was read from another run than the one these scenarios are of. Who someone is to a run's scenarios is read from that run. Nothing was shown or changed.")
            : AppCollection.MayRead(collection, reader.Role) ? null
            : new AppRefusal(AppRefused.Withheld, $"The {collection} scenarios are not given to {(reader.Role == AppActorRole.Writer ? "whoever writes the change" : "that reader")}."));

    /// <summary>
    /// As <see cref="Closed(AppActor)"/>, and for a record that is not a reading of this store's own run: one read
    /// from no run (<see cref="AppRunRecord.None"/>), and one read from another. The store knows which run it is
    /// of, and acts on nothing else, whoever asks.
    /// </summary>
    private AppRefusal? Closed(AppActor reader, AppRunRecord record)
    {
        if (Unusable() is { } unusable) return unusable;
        if (record?.Run == null)
            return new AppRefusal(AppRefused.NotAllowed, "That record was read from no run. What a run approved is said by a reading of that run (AppRunRecord.Of), and nothing is shown, approved, kept, run or cleared on anything else. Nothing was changed.");
        if (record.Run != run)
            return new AppRefusal(AppRefused.NotAllowed, "That record is a reading of another run than the one these scenarios are of. Nothing was shown or changed.");
        if (Closed(reader) is { } closed) return closed;
        // Who a worker is to a run is true of one reading of it. A worker read from the run is taken only with the record of that same reading: at the run's
        // same count of its changes, and as who the record itself says they are, so that a designer who has since been given the change to write is none.
        // The person and LlamaTree itself are who they are whatever the run says, and are held to the run by its id alone.
        if (reader.Role is AppActorRole.TestDesigner or AppActorRole.Writer && (reader.RunVersion != record.RunVersion || record.Who(reader.Id) != reader.Role))
            return new AppRefusal(AppRefused.NotAllowed, "Who that is was read from the run at another time than this record of it, and the run has changed since, or says otherwise of them now. Read the run again, and take both who is asking and the record from that one reading. Nothing was shown or changed.");
        return null;
    }

    /// <summary>
    /// Why what was written is not kept: the scenario's name, a step's, a resource's, a text of the scenario
    /// (<paramref name="spec"/>), the reason given with it or the example it names has the shape of a credential
    /// someone was issued (<see cref="AppSecrets.Known"/>), or the reason holds a character that is not seen. The
    /// place is said, never the text. Null when nothing was found.
    /// </summary>
    /// <remarks>
    /// What is approved is kept and shown in clear, to whoever approves it and whoever the collection is given to,
    /// so an issued credential has no place in it, and there is no way yet for a scenario to be given one (a token
    /// a request needs). Everything else is kept as written: a scenario of a sign-in sends a password, and one of
    /// a validation sends a bad one. What stands under a name that says it is a secret is masked where it is shown
    /// (<see cref="AppSecrets"/>), and kept and sent as it is.
    /// </remarks>
    private static AppRefusal? Unkeepable(AppSpec spec, string? reason, string? example)
    {
        static AppRefusal Secret(string where, string kind) => new(AppRefused.Secret,
            $"{where} has {kind} in it. Nothing was kept: what is approved is kept and shown in clear, and there is no way yet to give a scenario a credential someone was issued. Write the scenario without one.");
        // As written, and as it reads once what is percent-encoded in it is read: a path says a credential either way.
        static string? Known(string? text) => AppSecrets.Known(text) ?? (text != null && text.Contains('%') ? AppSecrets.Known(Uri.UnescapeDataString(text)) : null);
        if (AppSecrets.Known(spec.Id) is { } named) return Secret("The scenario's name", named);
        foreach (var (what, runsWith) in new[] { ("profile", spec.Profile), ("driver", spec.Driver), ("fixture", spec.Fixture) })
            if (AppSecrets.Known(runsWith) is { } runs) return Secret($"The name of the {what}", runs);
        for (var i = 0; i < spec.Resources.Count; i++)
            if (AppSecrets.Known(spec.Resources[i]) is { } resource) return Secret($"The name of resource {i + 1}", resource);
        for (var i = 0; i < spec.Steps.Count; i++)
            if (AppSecrets.Known(spec.Steps[i].Id) is { } step) return Secret($"The name of step {i + 1}", step);
        foreach (var (where, text, name, _) in AppActions.Texts(spec))
            if (Known(text) is { } kind) return Secret(name == null ? $"A name in {where}" : where, kind);
        if (AppSecrets.Known(reason) is { } said) return Secret("The reason", said);
        if (AppSecrets.Known(example) is { } explained) return Secret("The name of the example", explained);
        if (AppText.Hidden(reason) is { } hidden)
            return new AppRefusal(AppRefused.HiddenCharacter, $"The reason holds a character that is not seen or that changes how the text beside it reads ({hidden}). Whoever approves weighs what they read: write it without that.");
        return null;
    }

    /// <summary>Why <paramref name="id"/> is no name a scenario of this collection can be kept under; null when it is one. Said of the name alone: nothing is looked up, so nothing is told of what either collection holds.</summary>
    private AppRefusal? Unkeepable(string id) =>
        !FactRules.Name(id) || id[^1] == '.' || Devices.Contains(id.Split('.')[0].ToLowerInvariant()) || collection == AppCollection.Withheld && Devices.Contains(id.Split('.').ElementAtOrDefault(1)?.ToLowerInvariant())
            ? new AppRefusal(FactProblem.Invalid, $"\"{AppText.Shown(id, 80)}\" is not a name a scenario can be kept under on every system.")
        // A scenario is kept in a folder of its name, beside the store's own files: a name of theirs, or one that ends as they do, is no scenario's.
        : Own.Contains(id, StringComparer.OrdinalIgnoreCase) || Own.Contains(id[(collection == AppCollection.Withheld && id.Length > AppCollection.HeldPrefix.Length ? AppCollection.HeldPrefix.Length : 0)..], StringComparer.OrdinalIgnoreCase)
            || OwnEndings.Any(e => id.EndsWith(e, StringComparison.OrdinalIgnoreCase)) || id[0] is '_' or '.'
            ? new AppRefusal(FactProblem.Invalid, $"\"{AppText.Shown(id, 80)}\" is a name the store keeps its own files under, or ends as they do ({string.Join(", ", OwnEndings)}). A scenario is called something else.")
        : !AppCollection.Names(collection, id)
            ? new AppRefusal(FactProblem.Invalid, collection == AppCollection.Withheld ? $"A case that is held back is named \"{AppCollection.HeldPrefix}\" and then its own name."
                : $"A name that begins \"{AppCollection.HeldPrefix}\" is kept for the cases that are held back: no disclosed scenario is named so.")
        : null;

    private static IEnumerable<string> Folders(string folder) => Directory.Exists(folder) ? Directory.GetDirectories(folder).Select(d => Path.GetFileName(d)!) : [];

    /// <summary>The scenarios the collection holds, by the exact names of their folders.</summary>
    private IEnumerable<string> Names() => Folders(Top).Where(n => n[0] != '_');

    private static int Number(string folder) => folder.Length > 1 && folder[0] == 'v' && folder[1] != '0' && folder.AsSpan(1).IndexOfAnyExcept("0123456789") < 0 && int.TryParse(folder.AsSpan(1), out var v) ? v : 0;

    /// <summary>The versions there are folders for, in order; empty for a name the collection has no folder of exactly.</summary>
    private List<int> Versions(string id) => !Names().Contains(id, StringComparer.Ordinal) ? [] : [.. Folders(ScenarioFolder(id)).Select(Number).Where(v => v > 0).Order()];

    /// <summary>What is in a scenario's folder and is no version's folder by its exact name ("V2", "v02", "v2 " and anything else): on some systems it is the same folder as a version's, so a store that has one is not read.</summary>
    private List<string> Strays(string id) => !Names().Contains(id, StringComparer.Ordinal) ? [] : [.. Directory.GetFileSystemEntries(ScenarioFolder(id)).Select(e => Path.GetFileName(e)!).Where(n => Number(n) == 0 || !Directory.Exists(Path.Combine(ScenarioFolder(id), n)))];

    /// <summary>The newest revision of the run this store has acted on; 0 when none, or when what says so can't be read.</summary>
    private int Seen()
    {
        try
        {
            using var read = Text(Path.Combine(Top, SeenFile)) is { } text ? JsonDocument.Parse(text) : null;
            return read != null && read.RootElement.ValueKind == JsonValueKind.Object && read.RootElement.TryGetProperty("revision", out var r) && Whole(r) is { } seen and > 0 ? seen : 0;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { return 0; }
    }

    /// <summary>The whole number <paramref name="written"/> is, when it is a number and a whole one that fits; null for anything of another kind (a text, null, a list), which is never asked for its number.</summary>
    private static int? Whole(JsonElement written) => written.ValueKind == JsonValueKind.Number && written.TryGetInt32(out var n) ? n : null;

    private void See(int revision, bool whatever = false)
    {
        if (whatever ? revision == Seen() : revision <= Seen()) return;
        Directory.CreateDirectory(Top);
        _files.Write(Path.Combine(Top, SeenFile), new UTF8Encoding(false).GetBytes(new JsonObject { ["schema"] = Schema, ["revision"] = revision }.ToJsonString()));
    }

    private AppRefusal? Stale(AppRunRecord record) => record.Revision < Seen()
        ? new AppRefusal(AppRefused.StaleRecord, $"That reading of the run is of revision {record.Revision}, and this store has already acted on revision {Seen()}. Nothing is done on an older reading: read the run again. "
            + $"If the run itself is at revision {record.Revision} (the note of what the store acted on, {SeenFile}, was written higher than the run ever was), the owner brings the store back in step from the window, which sets the note to the run's revision.")
        : null;

    // ---------------------------------------------------------------- reading

    private static JsonObject Actor(AppWho a) => new() { ["role"] = a.Role, ["id"] = a.Id };

    private static AppWho Actor(FactObject o, string name)
    {
        var a = o.Object(name);
        var actor = new AppWho(a.Text("role", 50), a.Text("id", 400));
        a.Done();
        return actor.Fits ? actor : throw o.Invalid(name, "is not someone a run knows, or is given a role that is not theirs to have.");
    }

    private string? Text(string path) => _files.Read(path) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    private static JsonObject Envelope(AppKept kept) => new()
    {
        ["schema"] = Schema, ["collection"] = kept.Collection, ["scenario"] = kept.Spec.Id, ["version"] = kept.Spec.Version, ["digest"] = kept.Spec.Digest, ["environment"] = kept.Environment, ["identity"] = kept.Identity,
        ["base"] = kept.Base, ["reason"] = kept.Reason, ["proposal"] = kept.Proposal, ["proposedBy"] = Actor(kept.ProposedBy), ["approvedBy"] = Actor(kept.ApprovedBy), ["stage"] = kept.Stage,
        ["approvedAt"] = FactRules.Time(kept.At), ["example"] = kept.Example, ["weakens"] = FactRules.Array(kept.Weakens), ["revision"] = kept.Revision, ["surface"] = kept.Surface,
    };

    /// <summary>One version as the folder <paramref name="folder"/> holds it, held to itself: the scenario whole, pinned and approved, and what is kept with it of that very content, by someone who could have approved it.</summary>
    private AppOutcome<AppKept> Open(string folder, string id, int version)
    {
        AppOutcome<AppKept> Changed(string why) => No<AppKept>(AppRefused.ChangedSinceKept, $"Version {version} of {id} is not as it was kept: {why} It is not used, and no earlier version is used in its place.");
        string? scenario, kept;
        try { (scenario, kept) = (Text(Path.Combine(folder, ScenarioFile)), Text(Path.Combine(folder, KeptFile))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return No<AppKept>(AppRefused.Busy, $"Version {version} of {id} could not be read now: something else has a file of it open, or it is not this account's to read ({AppText.Shown(ex.Message, 300)}). Nothing is concluded from that: try again."); }
        if (scenario == null || kept == null) return Changed("a file of it is gone.");
        var read = AppActions.Read(scenario);
        if (read.Value is not { } spec) return Changed(read.Why!);
        if (spec.Id != id || spec.Version != version || !spec.Pinned) return Changed("the scenario in it is another, or is not pinned and approved.");
        var envelope = FactObject.Read(kept, "What is kept with the scenario", Schema, o =>
        {
            var (of, name, n, digest, environment, identity) = (o.Text("collection", 50), o.Text("scenario", 200), o.Int("version"), o.Text("digest", 80), o.Text("environment", 80), o.Text("identity", 80));
            var value = new AppKept(of, spec, environment, identity, o.TextOrNull("base", 80), o.Text("reason", MaxReason), o.Text("proposal", 80), Actor(o, "proposedBy"), Actor(o, "approvedBy"), o.Text("stage", 50), o.Time("approvedAt"),
                o.TextOrNull("example", 400), o.Texts("weakens", max: 400), o.Int("revision", 0), o.TextIfAny("surface", 200));
            o.Done();
            if (value.Revision < 0) throw o.Invalid("revision", "is not a revision of a run.");
            if (of != collection || name != id || n != version || digest != spec.Digest) throw o.NotWhole("It is of another scenario, version or content than the one beside it.");
            if (!Canonical.IsDigest(environment) || identity != AppPinned.IdentityOf(spec.Digest, environment)) throw o.NotWhole("Its identity is not that of the scenario and what it runs with.");
            if (value.ApprovedBy.Role != spec.Authority!.Role || !AppStage.All.Contains(value.Stage)) throw o.NotWhole("Who approved it is not who the scenario says did.");
            if (value.ProposedBy.Role == AppActorRole.Host) throw o.NotWhole("LlamaTree itself proposes nothing.");
            if (version == 1 != (value.Base == null) || value.Base != null && !Canonical.IsDigest(value.Base)) throw o.NotWhole("A first version follows nothing, and every other names the digest of the one before it.");
            return value;
        });
        return envelope.Value is { } whole ? new AppOutcome<AppKept>(whole) : Changed(envelope.Why!);
    }

    /// <summary>
    /// Every version of <paramref name="id"/> the folder holds, oldest first, held to one another: they run from 1
    /// with none missing, and each names the digest of the one before it. Empty when there is none. What can't be
    /// told from the folder is whether a newest version was taken away, or one put there that nobody approved:
    /// that is told by the run's record alone (<see cref="Recorded"/>).
    /// </summary>
    private AppOutcome<IReadOnlyList<AppKept>> Chain(string id)
    {
        static AppOutcome<IReadOnlyList<AppKept>> Changed(string why) => No<IReadOnlyList<AppKept>>(AppRefused.ChangedSinceKept, why);
        if (Strays(id) is { Count: > 0 } strays)
            return Changed($"The folder of {id} holds \"{AppText.Shown(strays[0], 80)}\", which is no version of it by its exact name. On some systems that is the same folder as a version's; none of {id} is used until it is set aside (reconcile).");
        var versions = Versions(id);
        var chain = new List<AppKept>();
        // What the version before is known by: a digest, or (after a version that is gone and of which nothing is known) anything.
        (bool Known, string? Digest) before = (true, null);
        for (var i = 0; i < versions.Count; i++)
        {
            if (versions[i] != i + 1)
                return Changed($"The versions of {id} are not as they were kept: version {i + 1} is gone and version {versions[i]} is there. Versions follow one another from 1; none of {id} is used.");
            var folder = VersionFolder(id, i + 1);
            if (File.Exists(Path.Combine(folder, GoneFile)))
            {
                var gone = Gone(folder, id, i + 1);
                if (gone.Why != null) return Changed(gone.Why);
                before = (gone.Digest != null, gone.Digest);
                continue;
            }
            var read = Open(folder, id, i + 1);
            if (read.Value is not { } kept) return No<IReadOnlyList<AppKept>>(read.Code!, read.Why!);
            if (before.Known && kept.Base != before.Digest)
                return Changed($"Version {i + 1} of {id} is not as it was kept: it does not follow version {i} as that version is. None of {id} is used.");
            chain.Add(kept);
            before = (true, kept.Spec.Digest);
        }
        return new AppOutcome<IReadOnlyList<AppKept>>(chain);
    }

    /// <summary>The mark left in place of a version the run recorded and the store lost: the digest the run knew it by, when it is known.</summary>
    private (string? Digest, string? Why) Gone(string folder, string id, int version)
    {
        var why = $"Version {version} of {id} is marked as gone, and the mark is not as it was kept. None of {id} is used.";
        try
        {
            if (Directory.GetFileSystemEntries(folder).Length != 1) return (null, why);
            var read = FactObject.Read(Text(Path.Combine(folder, GoneFile)), "The mark of a version that is gone", Schema, o =>
            {
                var (of, name, n, digest) = (o.Text("collection", 50), o.Text("scenario", 200), o.Int("version"), o.TextOrNull("digest", 80));
                o.Done();
                return of == collection && name == id && n == version && (digest == null || Canonical.IsDigest(digest)) ? digest ?? "" : throw o.NotWhole("It is of another version.");
            });
            return read.Value is { } digest ? (digest.Length > 0 ? digest : null, null) : (null, why);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, why); }
    }

    /// <summary>
    /// The version of the scenario called exactly <paramref name="id"/> the store holds (the newest, or
    /// <paramref name="version"/>), for someone the collection is given to; or the code it is refused under and
    /// why. For showing and for writing a change against: what the store holds is not thereby what a run is held
    /// to (<see cref="Use"/>).
    /// </summary>
    public AppOutcome<AppKept> Read(AppActor reader, string id, int? version = null) => Safely(() => ReadWhole(reader, id, version));

    private AppOutcome<AppKept> ReadWhole(AppActor reader, string id, int? version)
    {
        if (Closed(reader) is { } closed) return AppOutcome<AppKept>.No(closed);
        var chain = Chain(id);
        if (chain.Value is not { } versions) return No<AppKept>(chain.Code!, chain.Why!);
        return (version == null ? versions.LastOrDefault() : versions.FirstOrDefault(v => v.Spec.Version == version)) is { } found ? new AppOutcome<AppKept>(found)
            : No<AppKept>(AppRefused.UnknownScenario, Unknown(id, version));
    }

    /// <summary>
    /// The newest version of every scenario the store holds, in the order of their names, for showing and for
    /// writing changes against. If one of them can't be read as it was kept, that is the answer: none is left out
    /// quietly. Not what a run is held to: for anything that is run or judged by, <see cref="Current"/>.
    /// </summary>
    public AppOutcome<IReadOnlyList<AppKept>> Latest(AppActor reader) => Safely(() => LatestWhole(reader));

    private AppOutcome<IReadOnlyList<AppKept>> LatestWhole(AppActor reader)
    {
        if (Closed(reader) is { } closed) return AppOutcome<IReadOnlyList<AppKept>>.No(closed);
        var all = new List<AppKept>();
        foreach (var id in Names().Order(StringComparer.Ordinal))
        {
            var chain = Chain(id);
            if (chain.Value is not { } versions) return No<IReadOnlyList<AppKept>>(chain.Code!, chain.Why!);
            if (versions.Count > 0) all.Add(versions[^1]);
        }
        return new AppOutcome<IReadOnlyList<AppKept>>(all);
    }

    private string Unknown(string id, int? version = null) =>
        $"No scenario called {AppText.Shown(id, 200)} is approved{(version != null ? $" in version {version}" : "")} among the {collection} ones. A scenario is known by its exact name.";

    /// <summary>Whether what the store holds is what the run recorded: the name, version, content, whether it is required, the approval and who gave it, and (where the run's side says it) what it runs with.</summary>
    private static bool Is(AppKept kept, ScenarioRef recorded, AppRunRecord record) =>
        kept.Spec.Id == recorded.Id && kept.Spec.Version == recorded.Version && kept.Spec.Digest == recorded.Digest && kept.Spec.Required == recorded.Required
        && kept.Spec.Authority!.Role == recorded.Role && kept.Spec.Authority.Approval == recorded.Approval && (recorded.By == null || recorded.By == kept.ApprovedBy.Id)
        && (record.Identity(recorded) is not { } identity || identity == kept.Identity)
        // And it follows the version the run recorded before it, where the run's history says which that was.
        && (record.Version(kept.Spec.Id, kept.Spec.Version - 1) is not { } before || before.Digest == kept.Base);

    /// <summary>
    /// What the run holds a scenario to, and what the store holds of it, each version held against the run's
    /// record: nothing the run never approved, and nothing under a number the run recorded with other content.
    /// <c>Recorded</c> is null for a scenario the run approved none of (and then the store has to hold none);
    /// <c>Head</c> is the version the run holds now as the store has it, null when the store lost it.
    /// </summary>
    private (ScenarioRef? Recorded, AppKept? Head, IReadOnlyList<AppKept> Versions, AppRefusal? Refusal) Held(string id, AppRunRecord record)
    {
        var recorded = AppCollection.Of(id) == collection ? record.Scenario(id) : null;
        var chain = Chain(id);
        if (chain.Value is not { } versions) return (recorded, null, [], new AppRefusal(chain.Code!, chain.Why!));
        if (recorded == null)
            return Versions(id).Count == 0 ? (null, null, [], null)
                : (null, null, [], new AppRefusal(AppRefused.UnapprovedForRun, $"The store holds a scenario called {id}, and this run never approved it. It is not used, shown as approved or written against until it is set aside (reconcile)."));
        foreach (var kept in versions)
        {
            if (kept.Spec.Version > recorded.Version)
                return (recorded, null, [], new AppRefusal(AppRefused.UnapprovedForRun, $"The store holds version {kept.Spec.Version} of {id}, and this run approved version {recorded.Version}. A version the run never approved is not used, and nothing of {id} is until it is set aside (reconcile)."));
            if (record.Version(id, kept.Spec.Version) is { } was && !Is(kept, was, record))
                return (recorded, null, [], new AppRefusal(AppRefused.NotAsRecorded, $"Version {kept.Spec.Version} of {id} in the store is not what this run approved: its content, whether it is required, who approved it or what it runs with differs from the run's record. It is not used, and nothing is shown or approved against it."));
        }
        return (recorded, versions.LastOrDefault(v => v.Spec.Version == recorded.Version), versions, null);
    }

    /// <summary>The version of a scenario the run recorded, as the store holds it; refused when the store holds anything else in its place, or anything after it.</summary>
    private AppOutcome<AppKept> Recorded(ScenarioRef recorded, AppRunRecord record)
    {
        var held = Held(recorded.Id, record);
        if (held.Refusal != null) return AppOutcome<AppKept>.No(held.Refusal);
        return held.Head != null ? new AppOutcome<AppKept>(held.Head)
            : No<AppKept>(AppRefused.NotAsRecorded, $"This run approved version {recorded.Version} of {recorded.Id}, and the store holds {(held.Versions.Count == 0 ? "none of it" : $"only up to version {held.Versions[^1].Spec.Version}")}. The run's record is what counts: no other version is used in its place, and it stays as required as it was.");
    }

    private static AppRefusal Unanchored(ScenarioRef recorded) => new(AppRefused.IdentityNotRecorded,
        $"The run's record of version {recorded.Version} of {recorded.Id} does not say what it was approved to run with (the identity of the scenario and its profile, driver and fixture). What the store's own files say of that is not taken in its place: it is not run until the run's record says it, which a new approval does.");

    /// <summary>
    /// What the run is held to and warned by in this collection, for running and for judging:
    /// <paramref name="approved"/> is the run's own record (<see cref="EngineeringReferences.Approved"/>), and each
    /// scenario of this collection in it comes back as the store holds exactly that version, that content and that
    /// approval. Anything else is refused as a whole, never left out: a recorded version that is gone or differs
    /// (<see cref="AppRefused.NotAsRecorded"/>), and a scenario or a version in the store the run never approved
    /// (<see cref="AppRefused.UnapprovedForRun"/>).
    /// </summary>
    public AppOutcome<IReadOnlyList<AppKept>> Current(AppActor reader, AppRunRecord record) => Safely(() => CurrentWhole(reader, record));

    private AppOutcome<IReadOnlyList<AppKept>> CurrentWhole(AppActor reader, AppRunRecord record)
    {
        if (Closed(reader, record) is { } closed) return AppOutcome<IReadOnlyList<AppKept>>.No(closed);
        var mine = record.Approved.Where(r => AppCollection.Of(r.Id) == collection).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        if (Names().Order(StringComparer.Ordinal).FirstOrDefault(n => Versions(n).Count > 0 && mine.All(r => r.Id != n)) is { } unknown)
            return No<IReadOnlyList<AppKept>>(AppRefused.UnapprovedForRun, $"The store holds a scenario called {unknown} that this run never approved. It is not used, and it is said rather than passed over: set it aside (reconcile).");
        var all = new List<AppKept>();
        foreach (var recorded in mine)
        {
            var read = Recorded(recorded, record);
            if (read.Value is not { } kept) return No<IReadOnlyList<AppKept>>(read.Code!, read.Why!);
            if (record.Identity(recorded) == null) return AppOutcome<IReadOnlyList<AppKept>>.No(Unanchored(recorded));
            all.Add(kept);
        }
        return new AppOutcome<IReadOnlyList<AppKept>>(all);
    }

    /// <summary>
    /// The scenario called <paramref name="id"/> as this run approved it, for running: found among
    /// <paramref name="approved"/> (the run's own record, <see cref="EngineeringReferences.Approved"/>), read back
    /// from the store as exactly that, and held against the trusted profiles as they are now. Refused when the run
    /// approved no such scenario, when the store holds another version or other content than the run recorded, and
    /// (<see cref="AppRefused.EnvironmentChanged"/>) when the profile, driver or fixture it was approved with is no
    /// longer what is kept under that version: what was approved was that program and that seed, and another needs
    /// another approval. Whether the approval still counts is the run's to say (<see cref="EngineeringReferences.Voided"/>).
    /// </summary>
    public AppOutcome<AppPinned> Use(AppActor reader, string id, AppTrusted trusted, AppRunRecord record) => Safely(() => UseWhole(reader, id, trusted, record));

    private AppOutcome<AppPinned> UseWhole(AppActor reader, string id, AppTrusted trusted, AppRunRecord record)
    {
        if (Closed(reader, record) is { } closed) return AppOutcome<AppPinned>.No(closed);
        // A name of the other collection is no scenario of this one, whatever the run holds of it: the answer is the one for a name nobody ever used.
        if (AppCollection.Of(id) != collection) return No<AppPinned>(AppRefused.UnknownScenario, Unknown(id));
        if (record.Scenario(id) is not { } recorded)
            return Versions(id).Count > 0 ? No<AppPinned>(AppRefused.UnapprovedForRun, $"The store holds a scenario called {id}, and this run never approved it. It is not run.")
                : No<AppPinned>(AppRefused.UnknownScenario, Unknown(id));
        var read = Recorded(recorded, record);
        if (read.Value is not { } kept) return No<AppPinned>(read.Code!, read.Why!);
        // What it was approved to run with is said by the run's side, and held against the trusted profiles as they are: what is kept beside the scenario only has to agree.
        if (record.Identity(recorded) is not { } identity) return AppOutcome<AppPinned>.No(Unanchored(recorded));
        var pinned = trusted.Pin(kept.Spec);
        if (pinned.Value is not { } now) return pinned;
        return now.Spec.Digest == kept.Spec.Digest && now.Identity == identity && now.Environment == kept.Environment && now.Identity == kept.Identity ? new AppOutcome<AppPinned>(now with { Spec = kept.Spec })
            : No<AppPinned>(AppRefused.EnvironmentChanged, $"{id} was approved with a profile, driver or fixture that is not what the trusted profiles hold under those versions now. What was approved was that program and that seed: this needs another version, approved as this one was.");
    }

    private AppOutcome<AppProposal> OpenProposal(string id)
    {
        var folder = ProposalFolder(id);
        if (id.Length != 32 || id.AsSpan().IndexOfAnyExcept("0123456789abcdef") >= 0 || !Directory.Exists(folder)) return No<AppProposal>(AppRefused.UnknownProposal, "No such change is waiting to be approved.");
        string? scenario, written;
        try { (scenario, written) = (Text(Path.Combine(folder, ScenarioFile)), Text(Path.Combine(folder, ProposalFile))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return No<AppProposal>(AppRefused.Busy, $"The proposed change could not be read now: something else has a file of it open ({AppText.Shown(ex.Message, 300)}). Nothing was changed: try again."); }
        var read = AppActions.Read(scenario);
        if (read.Value is not { } spec) return No<AppProposal>(AppRefused.ChangedSinceKept, $"The proposed change is not as it was kept: {read.Why}");
        var proposal = FactObject.Read(written, "The proposed change", Schema, o =>
        {
            var value = new AppProposal(o.Text("id", 80), o.Text("collection", 50), spec, Actor(o, "by"), o.Text("reason", MaxReason), o.TextOrNull("base", 80), o.Text("digest", 80), o.Time("at"), o.TextOrNull("example", 400));
            o.Done();
            return value.Id == id && value.Collection == collection && value.Digest == spec.Digest && spec.Authority == null ? value : throw o.NotWhole("It is of other content than the scenario beside it.");
        });
        if (proposal.Value is not { } whole) return No<AppProposal>(AppRefused.ChangedSinceKept, $"The proposed change is not as it was kept: {proposal.Why}");
        return new AppOutcome<AppProposal>(whole with { Approving = Intent(whole).Value?.Spec.Authority!.Approval });
    }

    /// <summary>The version an approval was given for <paramref name="p"/> and is waiting to be recorded; a value of null with no code when none was given.</summary>
    private AppOutcome<AppKept> Intent(AppProposal p)
    {
        var folder = Path.Combine(ProposalFolder(p.Id), ApprovedFolder);
        if (!Directory.Exists(folder)) return new AppOutcome<AppKept>(null);
        var read = Open(folder, p.Spec.Id, p.Spec.Version);
        return read.Value is { } kept && (kept.Proposal != p.Id || kept.Base != p.Base) ? No<AppKept>(AppRefused.ChangedSinceKept, "The approval kept with that change is of another change.") : read;
    }

    private IEnumerable<AppProposal> Waiting() => Folders(Path.Combine(Top, ProposalsFolder)).Select(id => OpenProposal(id).Value).OfType<AppProposal>();

    /// <summary>The changes waiting to be approved, oldest first, for someone the collection is given to (nothing for anyone else).</summary>
    public IReadOnlyList<AppProposal> Proposals(AppActor reader)
    {
        try { return Closed(reader) != null ? [] : [.. Waiting().OrderBy(p => p.At).ThenBy(p => p.Id, StringComparer.Ordinal)]; }
        // The folder of changes itself can't be listed this moment: nothing is shown, and nothing was changed.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or InvalidOperationException) { return []; }
    }

    private TimeSpan Since(DateTime at) => _time.GetUtcNow().UtcDateTime - at is var age && age > TimeSpan.Zero ? age : TimeSpan.Zero;

    /// <summary>
    /// The approvals that were given and are not among the versions yet, oldest first, each with what the run is
    /// told to record it (<see cref="AppPending.Reference"/>, as <see cref="AppApproved.Reference"/> was when it
    /// was given, and from whom and on which revision): read from what is kept with the change, so that a host
    /// that stopped between an approval and telling the run can finish telling it after a start, and need not ask
    /// the approver again. For the owner, a test designer and LlamaTree itself; whoever writes the change is shown none.
    /// </summary>
    /// <remarks>
    /// Nothing here is evidence of an approval to the run: the run's own command takes or refuses what it is told,
    /// from the approver named, as it does any other time. An approval whose files are not as they were kept is
    /// not among these (it is abandoned, or cleared).
    /// </remarks>
    public AppOutcome<IReadOnlyList<AppPending>> Pending(AppActor reader, AppRunRecord record) => Safely(() =>
    {
        if (Closed(reader, record) is { } closed) return AppOutcome<IReadOnlyList<AppPending>>.No(closed);
        if (reader.Role == AppActorRole.Writer) return No<IReadOnlyList<AppPending>>(AppRefused.NotAllowed, "What an approval tells the run is shown to the owner, a test designer and LlamaTree itself.");
        var all = new List<AppPending>();
        foreach (var p in Waiting().Where(w => w.Approving != null).OrderBy(w => w.At).ThenBy(w => w.Id, StringComparer.Ordinal))
        {
            if (Intent(p).Value is not { } given) continue;
            var (reference, _) = ScenarioRef.Of(given.Spec);
            if (reference == null) continue;
            reference.Identity = given.Identity;
            var recorded = record.Scenario(given.Spec.Id) is { } held && Is(given, held, record) && record.Identity(held) != null;
            all.Add(new AppPending(p with { Approving = given.Spec.Authority!.Approval }, given, reference, Since(given.At), Math.Max(0, record.Revision - given.Revision), recorded));
        }
        return new AppOutcome<IReadOnlyList<AppPending>>(all);
    });

    /// <summary>
    /// What an approver is shown of the change <paramref name="proposal"/>: how it differs from the approved
    /// version it was written against, with what asks less marked, the scenario with the versions it would run
    /// with filled in from <paramref name="trusted"/> as an approval would, and the identity of that, which is
    /// what the approval then names (<see cref="Approve"/>).
    /// </summary>
    /// <remarks>
    /// It is compared with the version the run recorded (<paramref name="record"/>), read from the store and held
    /// to that record by digest: a store that holds anything else under that number, or anything the run never
    /// approved, shows nothing (<see cref="AppRefused.NotAsRecorded"/>, <see cref="AppRefused.UnapprovedForRun"/>),
    /// so that a version put there by hand is never what a change is made to look small against.
    /// </remarks>
    public AppOutcome<AppPreview> Diff(AppActor reader, string proposal, AppTrusted trusted, AppRunRecord record) => Safely(() => DiffWhole(reader, proposal, trusted, record));

    private AppOutcome<AppPreview> DiffWhole(AppActor reader, string proposal, AppTrusted trusted, AppRunRecord record)
    {
        if (Closed(reader, record) is { } closed) return AppOutcome<AppPreview>.No(closed);
        var read = OpenProposal(proposal);
        if (read.Value is not { } p) return No<AppPreview>(read.Code!, read.Why!);
        var shown = Shown(p, trusted, record);
        return shown.Preview != null ? new AppOutcome<AppPreview>(shown.Preview) : AppOutcome<AppPreview>.No(shown.Refusal!);
    }

    /// <summary>What an approver is shown of <paramref name="p"/> against the run's record, and what the run holds of its scenario; or why nothing is shown.</summary>
    private (AppPreview? Preview, AppPinned? Next, ScenarioRef? Recorded, AppKept? Head, AppRefusal? Refusal) Shown(AppProposal p, AppTrusted trusted, AppRunRecord record)
    {
        var held = Held(p.Spec.Id, record);
        if (held.Refusal != null) return (null, null, null, null, held.Refusal);
        var version = held.Recorded?.Version ?? 0;
        if (held.Recorded?.Digest != p.Base)
            return (null, null, null, null, new AppRefusal(AppRefused.StaleEditor, $"{p.Spec.Id} has changed since this change was written: {(version == 0 ? "no version of it is approved" : $"version {version} is the approved one now")}. It is not shown or approved over that: make the change again against what is approved."));
        if (p.Spec.Version != version + 1) return (null, null, null, null, new AppRefusal(AppRefused.StaleVersion, $"The next version of {p.Spec.Id} is {version + 1}, and this is version {p.Spec.Version}."));
        var pinned = trusted.Pin(p.Spec);
        if (pinned.Value is not { } next) return (null, null, null, null, new AppRefusal(pinned.Code!, pinned.Why!));
        // The version before is one the run recorded and the store lost. How this differs from it can't be shown, and that is said as asking less; and
        // nothing is left unmarked for that: each change is shown against the newest version the store does hold (one this run approved, as Held made
        // sure), marked as any change is, and where the store holds none of it, every part of the scenario is marked, since none of it can be compared.
        var against = held.Head ?? (held.Recorded != null ? held.Versions.LastOrDefault() : null);
        var changes = AppDiff.Between(against?.Spec, next.Spec, trusted);
        if (held.Recorded != null && held.Head == null)
        {
            var why = against != null
                ? $"The store no longer holds version {version}, which this run approved. What follows is compared with version {against.Spec.Version}, the newest the store holds: what version {version} itself asked is not shown."
                : $"The store no longer holds version {version}, which this run approved, nor any version before it. Nothing here can be compared with anything, so every part of the scenario is marked.";
            changes = [new AppChange(AppPreview.Gone, AppChangeKind.Removed, $"version {version} ({held.Recorded.Digest}), which the store no longer holds", null, Weakens: true, Why: why),
                .. held.Recorded.Required && !next.Spec.Required ? [new AppChange("required", AppChangeKind.Changed, "true", "false", Weakens: true)] : Array.Empty<AppChange>(),
                .. changes.Where(c => c.Where != "required" || !c.Weakens).Select(c => against != null || c.Marked ? c : c with { AsksElse = true, Why = c.Why ?? "It can't be compared with the version this run approved, which the store no longer holds." })];
        }
        var identity = Canonical.Digest("appScenarioShown", new JsonObject
        {
            ["identity"] = next.Identity, ["proposal"] = p.Id, ["by"] = Actor(p.By), ["reason"] = p.Reason, ["example"] = p.Example, ["base"] = p.Base, ["fromVersion"] = version,
            ["changes"] = new JsonArray([.. changes.Select(c => (JsonNode)new JsonObject { ["where"] = c.Where, ["kind"] = c.Kind, ["before"] = c.Before, ["after"] = c.After, ["weakens"] = c.Weakens, ["asksElse"] = c.AsksElse, ["why"] = c.Why })]),
        });
        return (new AppPreview(p, next.Spec, next.Environment, identity, version == 0 ? null : version, changes, AppText.Shown(p.Reason)) { Notes = next.Unruled }, next, held.Recorded, held.Head, null);
    }

    // ---------------------------------------------------------------- changing

    private AppOutcome<T> Locked<T>(Func<AppOutcome<T>> change) where T : class
    {
        Found();
        return Under(() =>
        {
            // Asked again here, under the lock: a store told another run, or a folder that does not say whose it is, changes nothing. A folder of this
            // run's that an earlier LlamaTree made without its word (the run's own file beside it names this run, or nothing is kept in it yet) is given it first.
            if (Unusable() is { } unusable) return AppOutcome<T>.No(unusable);
            if (!File.Exists(Path.Combine(Root, OfFile)))
            {
                Word(Path.Combine(Root, OfFile));
                if (Unusable() is { } taken) return AppOutcome<T>.No(taken);
            }
            return change();
        });
    }

    /// <summary>Under the store's lock, which another window or process holds for a short turn: that is waited for a moment, and then said (<see cref="AppRefused.Busy"/>).</summary>
    private AppOutcome<T> Under<T>(Func<AppOutcome<T>> change) where T : class
    {
        _files.MakeFolder(Root);
        for (var go = 0; go < 40; go++)
        {
            if (_files.Lock(Path.Combine(Root, LockFile)) is { } held)
                using (held)
                    return change();
            Thread.Sleep(50);
        }
        return No<T>(AppRefused.Busy, "Another window or process is changing this run's scenarios. Nothing was changed: read them again and try again.");
    }

    /// <summary>The newest version of <paramref name="id"/> the store holds (null when none), or why that can't be said.</summary>
    private (AppKept? Kept, AppRefusal? Refusal) Head(string id)
    {
        var chain = Chain(id);
        return chain.Value is { } versions ? (versions.Count > 0 ? versions[^1] : null, null) : (null, new AppRefusal(chain.Code!, chain.Why!));
    }

    /// <summary>Why <paramref name="id"/> can't be kept beside what this collection holds: another's name but for its capitals, which some systems can't keep apart. Only this collection is looked at.</summary>
    private AppRefusal? Collides(string id) =>
        Names().FirstOrDefault(name => name != id && name.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } name
            ? new AppRefusal(AppRefused.NameCollision, $"{id} is the name of the scenario {name} but for its capitals. A scenario is known by its exact name, and two that some systems can't keep apart are not kept.")
            : null;

    private void Keep(string folder, params (string Name, JsonObject Content)[] written)
    {
        var temp = Path.Combine(Top, Unfinished, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        foreach (var (name, content) in written) _files.Write(Path.Combine(temp, name), new UTF8Encoding(false).GetBytes(content.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })));
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        // Given its own name in one step, and only if nothing has it: what is kept is never written over.
        try { _files.MoveDirectory(temp, folder); }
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
    /// <param name="record">The run's record, when whoever asks has read it: the change is then written against the version the run holds, also when the store has lost that version. Without it, against the newest version the store holds; either way it is held to the run's record when it is shown and approved.</param>
    public AppOutcome<AppProposal> Propose(AppActor by, string? json, string? reason, string? @base, string? example = null, IReadOnlyCollection<string>? examples = null, AppRunRecord? record = null) => Safely(() => ProposeWhole(by, json, reason, @base, example, examples, record));

    private AppOutcome<AppProposal> ProposeWhole(AppActor by, string? json, string? reason, string? @base, string? example, IReadOnlyCollection<string>? examples, AppRunRecord? record)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppProposal>.No(closed);
        if (by.Role == AppActorRole.Host || !by.Fits) return No<AppProposal>(AppRefused.NotAllowed, "A change to a run's scenarios is asked for by the owner, a test designer or a writer, who is named. LlamaTree itself asks for none.");
        var read = AppActions.Read(json);
        if (read.Value is not { } spec) return No<AppProposal>(read.Code!, read.Why!);
        if (spec.Authority != null) return No<AppProposal>(AppRefused.NotAllowed, "A proposed change says nothing of who approved it: that is said by whoever approves it, when they do.");
        // Before anything else is said of it: a refusal below may show a name, and a name with a credential in it is not shown.
        if (Unkeepable(spec, reason, example) is { } unkept) return AppOutcome<AppProposal>.No(unkept);
        if (Unkeepable(spec.Id) is { } unkeepable) return AppOutcome<AppProposal>.No(unkeepable);
        if (@base == null ? by.Role == AppActorRole.Writer && !FactRules.Words(reason) : !FactRules.Words(reason))
            return No<AppProposal>(AppRefused.ReasonRequired, "A change to what is approved says why, in words: whoever approves it has to be able to weigh it.");
        if (reason is { Length: > MaxReason }) return No<AppProposal>(AppRefused.ReasonRequired, $"The reason is said in at most {MaxReason} characters.");
        if (record != null && Closed(by, record) is { } foreign) return AppOutcome<AppProposal>.No(foreign);
        if (example != null && (examples == null || !examples.Contains(example, StringComparer.Ordinal)))
            return No<AppProposal>(AppRefused.UnknownExample, $"\"{AppText.Shown(example, 80)}\" is not the name of one of this run's acceptance examples. What a scenario explains is said by an example's exact name.");
        return Locked(() =>
        {
            if (Collides(spec.Id) is { } collision) return AppOutcome<AppProposal>.No(collision);
            int version;
            string? digest;
            if (record != null)
            {
                var held = Held(spec.Id, record);
                if (held.Refusal != null) return AppOutcome<AppProposal>.No(held.Refusal);
                (version, digest) = (held.Recorded?.Version ?? 0, held.Recorded?.Digest);
            }
            else
            {
                var (head, unread) = Head(spec.Id);
                if (unread != null) return AppOutcome<AppProposal>.No(unread);
                (version, digest) = (head?.Spec.Version ?? 0, head?.Spec.Digest);
            }
            if (digest != @base) return No<AppProposal>(AppRefused.StaleEditor, version == 0 ? $"No version of {spec.Id} is approved, and this was written against one." : $"{spec.Id} has changed since this was written: version {version} is the approved one now. Read it again and make the change against that.");
            if (spec.Version != version + 1) return No<AppProposal>(AppRefused.StaleVersion, $"The next version of {spec.Id} is {version + 1}, and this says it is version {spec.Version}.");
            // Each counted apart: what a writer leaves waiting never stands in the way of the owner or of someone who designs tests.
            var waiting = Waiting().ToList();
            var most = by.Role == AppActorRole.Owner ? MaxProposalsOwner : MaxProposalsEach;
            if (waiting.Count(p => p.By.Id == by.Id) >= most) return No<AppProposal>(AppRefused.TooMany, $"{most} changes asked for by the same one are waiting to be approved already. One is approved, turned down or taken back before another is asked for.");
            if (by.Role == AppActorRole.Writer && waiting.Count(p => p.By.Role == AppActorRole.Writer) >= MaxProposals) return No<AppProposal>(AppRefused.TooMany, $"{MaxProposals} changes asked for by writers are waiting to be approved already.");
            var proposal = new AppProposal(Guid.NewGuid().ToString("N"), collection, spec, by.Who, reason?.Trim() is { Length: > 0 } said ? said : "Defined with the plan.", @base, spec.Digest, _time.GetUtcNow().UtcDateTime, example);
            Keep(ProposalFolder(proposal.Id), (ScenarioFile, spec.ToJson()), (ProposalFile, new JsonObject
            {
                ["schema"] = Schema, ["id"] = proposal.Id, ["collection"] = collection, ["by"] = Actor(by.Who), ["reason"] = proposal.Reason, ["base"] = @base, ["digest"] = proposal.Digest,
                ["at"] = FactRules.Time(proposal.At), ["example"] = example,
            }));
            return new AppOutcome<AppProposal>(proposal);
        });
    }

    /// <summary>
    /// Approves the change <paramref name="proposal"/> as the next version of its scenario. By the owner or a test
    /// designer only; never by whoever writes the change, and not by whoever proposed it unless it is a first
    /// version defined while the run is still being planned. What the owner approved only the owner replaces, and
    /// only the owner makes a required scenario optional. The approval is of what the approver was shown
    /// (<paramref name="shown"/>): if approving now would keep anything else, because the change or the trusted
    /// profiles are no longer what they were, it is refused. At the moment of saving the approved version has to
    /// be the one the change was written against still.
    /// </summary>
    /// <remarks>
    /// What this keeps is the approval, with the change: the version is not among the approved versions until the
    /// run has recorded <see cref="AppApproved.Reference"/> and <see cref="Complete"/> is called. Asked again with
    /// the same approval it answers as it did.
    /// </remarks>
    /// <param name="shown">The <see cref="AppPreview.Identity"/> the approver was shown and means.</param>
    /// <param name="approval">The id of this approval, as the run will name it (<see cref="AppAuthority.Approval"/>).</param>
    /// <param name="weakens">That the approver was shown that the change asks less, or asks something else (<see cref="AppPreview.Marked"/>), and approves it as that. A change that does either is refused without it.</param>
    /// <param name="record">
    /// The run's record as the approver read it (<see cref="AppRunRecord.Of(EngineeringRun)"/>): what the change is
    /// compared with and approved against (<see cref="Diff"/>), whose revision the run is then told the approval
    /// was made on, and what says where the run stands (<see cref="AppRunRecord.Stage"/>). No caller says the
    /// stage: a record that was not read from a run says writing has begun.
    /// </param>
    public AppOutcome<AppApproved> Approve(AppActor by, string proposal, string shown, string approval, AppTrusted trusted, AppRunRecord record, bool weakens = false) => Safely(() => ApproveWhole(by, proposal, shown, approval, trusted, record, weakens));

    private AppOutcome<AppApproved> ApproveWhole(AppActor by, string proposal, string shown, string approval, AppTrusted trusted, AppRunRecord record, bool weakens)
    {
        if (Closed(by, record) is { } closed) return AppOutcome<AppApproved>.No(closed);
        var stage = record.Stage;
        if (by.Role is not (AppActorRole.Owner or AppActorRole.TestDesigner) || !by.Fits)
            return No<AppApproved>(AppRefused.NotAllowed, "A scenario is approved by the owner, or by someone who designs tests and writes none of the change: never by whoever writes it, and never by LlamaTree itself. Nothing was changed.");
        if (!AppStage.All.Contains(stage) || !FactRules.Id(approval)) return No<AppApproved>(FactProblem.Invalid, "An approval is named by an id, and says where the run stands.");
        return Locked(() =>
        {
            var opened = OpenProposal(proposal);
            if (opened.Value is not { } p) return No<AppApproved>(opened.Code!, opened.Why!);
            if (p.By.Id == by.Id && (p.Base != null || stage != AppStage.Planning))
                return No<AppApproved>(AppRefused.SameReviewer, "A change to what is approved, and anything approved once writing has begun, is approved by someone other than whoever proposed it. Nothing was changed.");
            if (Collides(p.Spec.Id) is { } collision) return AppOutcome<AppApproved>.No(collision);
            if (Stale(record) is { } stale) return AppOutcome<AppApproved>.No(stale);
            // Everything is held against what the run recorded, never against what the folder holds: the version before, by its digest, is the one the run approved or nothing is shown or approved.
            var (preview, pin, recorded, head, unshown) = Shown(p, trusted, record);
            if (preview == null || pin is not { } next) return AppOutcome<AppApproved>.No(unshown!);
            if (p.Spec.Version > MaxVersions) return No<AppApproved>(AppRefused.TooMany, $"A scenario has at most {MaxVersions} versions.");
            if (preview.Identity != shown)
                return No<AppApproved>(AppRefused.ApprovalMismatch, "That approval is of something other than approving this change would keep now: the change, who asked for it and why, the version it is compared with, or the profile, driver or fixture it would run with, is not what was shown. An approval is of what was shown, by its identity: look at the change as it is and approve that.");
            var changes = preview.Changes;
            if (recorded != null && by.Role != AppActorRole.Owner)
            {
                // The two rules the run holds to as well: what the owner approved the owner replaces, and what is required is asked less of by the person only.
                if (recorded.Role == AppAuthorityRole.Owner)
                    return No<AppApproved>(AppRefused.NotAllowed, $"The owner approved {p.Spec.Id}. Another version of it is the owner's to approve; nothing was changed.");
                if (recorded.Required && !next.Spec.Required)
                    return No<AppApproved>(AppRefused.NotAllowed, $"{p.Spec.Id} is required. Only the person makes a required scenario optional; nothing was changed.");
                if (head == null)
                    return No<AppApproved>(AppRefused.NotAllowed, $"The store no longer holds version {recorded.Version} of {p.Spec.Id}, which this run approved, so nothing can be shown of how this differs from it. A version to follow one that is gone is the owner's to approve; nothing was changed.");
            }
            var less = changes.Where(c => c.Marked).Select(c => c.Where).ToList();
            if (less.Count > 0 && !weakens)
                return No<AppApproved>(AppRefused.Weakens, $"This change asks less of the application than the version before it, or something else in its place ({string.Join(", ", changes.Where(c => c.Marked).Take(5).Select(c => $"{AppText.Shown(c.Where, 120)}: {c.Mark}"))}{(less.Count > 5 ? ", …" : "")}).{(changes.FirstOrDefault(c => c.Marked && c.Why != null) is { } told ? " " + told.Why : "")} It is approved only by an approval that says so: nothing was changed.");
            var approved = next.Spec.Approve(by.Role, approval);
            if (approved.Problem is { } problem) return No<AppApproved>(FactProblem.Invalid, problem);
            var (reference, unreferenced) = ScenarioRef.Of(approved);
            if (reference == null) return No<AppApproved>(FactProblem.Invalid, unreferenced!);
            // What the run is told says what the scenario runs with, so that the run's own record anchors it.
            reference.Identity = next.Identity;
            // One approval of a scenario waits for the run at a time; the same one asked again is answered as it was.
            foreach (var other in Waiting().Where(w => w.Approving != null && w.Spec.Id == p.Spec.Id))
            {
                if (other.Id == p.Id && Intent(p).Value is { } given && given.Spec.Authority!.Approval == approval && given.ApprovedBy == by.Who && given.Identity == next.Identity)
                    return new AppOutcome<AppApproved>(new AppApproved(given, changes, reference) { Notes = next.Unruled });
                return No<AppApproved>(AppRefused.ApprovalPending, $"An approval of {p.Spec.Id} was given and is waiting for the run to record it. It is completed, or abandoned, before another is given.");
            }
            var kept = new AppKept(collection, approved, next.Environment, next.Identity, p.Base, p.Reason, p.Id, p.By, by.Who, stage, _time.GetUtcNow().UtcDateTime, p.Example, less, record.Revision, by.Role == AppActorRole.Owner ? by.Surface : null);
            Remove(Path.Combine(ProposalFolder(p.Id), ApprovedFolder));   // what a changed or broken earlier approval left
            Keep(Path.Combine(ProposalFolder(p.Id), ApprovedFolder), (ScenarioFile, approved.ToJson()), (KeptFile, Envelope(kept)));
            return new AppOutcome<AppApproved>(new AppApproved(kept, changes, reference) { Notes = next.Unruled });
        });
    }

    /// <summary>
    /// Defines a new scenario while the run is being planned: proposed and approved in one step by the owner or a
    /// test designer, who is independent of whoever will write the change. Once writing has begun, and for any
    /// change, this is refused as <see cref="Approve"/> refuses it. As with <see cref="Approve"/>, the version is
    /// among the approved ones once the run has recorded it and <see cref="Complete"/> is called.
    /// </summary>
    /// <param name="record">The run's record as whoever defines it read it; it says where the run stands (<see cref="AppRunRecord.Stage"/>), and nothing else does.</param>
    public AppOutcome<AppApproved> Define(AppActor by, string? json, string approval, AppTrusted trusted, AppRunRecord record, string? reason = null, string? example = null, IReadOnlyCollection<string>? examples = null) => Safely(() => DefineWhole(by, json, approval, trusted, record, reason, example, examples));

    private AppOutcome<AppApproved> DefineWhole(AppActor by, string? json, string approval, AppTrusted trusted, AppRunRecord record, string? reason, string? example, IReadOnlyCollection<string>? examples)
    {
        if (Closed(by, record) is { } closed) return AppOutcome<AppApproved>.No(closed);
        if (by.Role is not (AppActorRole.Owner or AppActorRole.TestDesigner) || !by.Fits)
            return No<AppApproved>(AppRefused.NotAllowed, "A scenario is defined by the owner, or by someone who designs tests and writes none of the change. A writer may propose one, with a reason, for someone else to approve.");
        if (record.Stage != AppStage.Planning)
            return No<AppApproved>(AppRefused.SameReviewer, "Writing has begun: what the work is held to is frozen. A scenario is added now as a proposal that someone other than whoever proposed it approves.");
        var proposed = Propose(by, json, reason, null, example, examples, record);
        if (proposed.Value is not { } p) return No<AppApproved>(proposed.Code!, proposed.Why!);
        // Whoever defines it wrote it: what they mean is the scenario as it is shown now.
        var shown = Diff(by, p.Id, trusted, record);
        var approved = shown.Value is { } preview ? Approve(by, p.Id, preview.Identity, approval, trusted, record) : No<AppApproved>(shown.Code!, shown.Why!);
        if (approved.Value == null) Remove(ProposalFolder(p.Id));
        return approved;
    }

    /// <summary>
    /// As <see cref="Define(AppActor, string?, string, AppTrusted, AppRunRecord, string?, string?, IReadOnlyCollection{string}?)"/>,
    /// for a caller written when the stage was said beside the record. What it says is not gone by: where the run
    /// stands is the record's to say, and a caller that says otherwise is refused. To be taken away once nothing calls it.
    /// </summary>
    [Obsolete("Where the run stands is said by the run's record (AppRunRecord.Of(run)), not by the caller: call Define without a stage.")]
    public AppOutcome<AppApproved> Define(AppActor by, string? json, string approval, AppTrusted trusted, string stage, AppRunRecord record) => Safely(() =>
        Closed(by, record) is { } closed ? AppOutcome<AppApproved>.No(closed)
        : stage != record.Stage ? No<AppApproved>(AppRefused.SameReviewer, $"The caller says the run is at \"{AppText.Shown(stage, 40)}\", and the run's record says {record.Stage}. Where a run stands is the run's to say; nothing was changed.")
            : Define(by, json, approval, trusted, record));

    /// <summary>
    /// Puts the version an approval was given for among the approved versions, once the run has recorded that
    /// approval: <paramref name="approved"/> is the run's own record (<see cref="EngineeringReferences.Approved"/>),
    /// and it has to hold exactly this scenario, version, digest and approval. Until it does nothing is kept
    /// (<see cref="AppRefused.UnapprovedForRun"/>).
    /// </summary>
    public AppOutcome<AppKept> Complete(AppActor by, string proposal, AppRunRecord record) => Safely(() => CompleteWhole(by, proposal, record));

    private AppOutcome<AppKept> CompleteWhole(AppActor by, string proposal, AppRunRecord record)
    {
        if (Closed(by, record) is { } closed) return AppOutcome<AppKept>.No(closed);
        if (by.Role == AppActorRole.Writer) return No<AppKept>(AppRefused.NotAllowed, "Whoever writes the change puts nothing among what is approved.");
        return Locked(() =>
        {
            var opened = OpenProposal(proposal);
            if (opened.Value is not { } p) return No<AppKept>(opened.Code!, opened.Why!);
            var kept = Completed(p, record);
            if (kept.Value != null) See(record.Revision);
            return kept;
        });
    }

    private AppOutcome<AppKept> Completed(AppProposal p, AppRunRecord record)
    {
        var intent = Intent(p);
        if (intent.Code != null) return intent;
        if (intent.Value is not { } kept) return No<AppKept>(AppRefused.UnknownProposal, "No approval was given for that change, so there is nothing of it to keep.");
        var id = kept.Spec.Id;
        if (AppCollection.Of(id) != collection || record.Scenario(id) is not { } recorded || !Is(kept, recorded, record) || record.Identity(recorded) == null)
            return No<AppKept>(AppRefused.UnapprovedForRun, $"The run has not recorded this approval of version {kept.Spec.Version} of {id}, with what it runs with. Nothing is put among what is approved before the run holds it: tell the run, and complete this then.");
        // What the store holds below it is held against the run's record too: nothing is kept on top of a version the run never approved.
        var chain = Chain(id);
        if (chain.Value is not { } versions) return No<AppKept>(chain.Code!, chain.Why!);
        if (Directory.Exists(VersionFolder(id, kept.Spec.Version)) || versions.Any(v => v.Spec.Version >= kept.Spec.Version))
            return No<AppKept>(AppRefused.AlreadyThere, $"Version {kept.Spec.Version} of {id} is there already, and is not written over.");
        if (versions.FirstOrDefault(v => record.Version(id, v.Spec.Version) is { } was && !Is(v, was, record)) is { } other)
            return No<AppKept>(AppRefused.NotAsRecorded, $"Version {other.Spec.Version} of {id} in the store is not what this run approved. Nothing is kept on top of it: it is set aside first (reconcile).");
        var (last, top) = (Versions(id).LastOrDefault(), versions.LastOrDefault()?.Spec.Version ?? 0);
        if (last == top && last + 1 == kept.Spec.Version)
        {
            if (versions.LastOrDefault()?.Spec.Digest != kept.Base)
                return No<AppKept>(AppRefused.StaleEditor, $"{id} is not at the version this approval was given against any more. It is not kept over that.");
        }
        else
        {
            // Over versions the run recorded and the store lost (before the approval, which was then the person's to give, or since): each lost one is marked in its place, so that this one follows something.
            if (kept.Base == null || record.Version(id, kept.Spec.Version - 1) is { } before && before.Digest != kept.Base)
                return No<AppKept>(AppRefused.StaleEditor, $"{id} is not at the version this approval was given against any more. It is not kept over that.");
            Mark(kept, record);
        }
        try
        {
            Directory.CreateDirectory(ScenarioFolder(id));
            _files.MoveDirectory(Path.Combine(ProposalFolder(p.Id), ApprovedFolder), VersionFolder(id, kept.Spec.Version));
        }
        catch (IOException) when (Directory.Exists(VersionFolder(id, kept.Spec.Version)))
        {
            return No<AppKept>(AppRefused.AlreadyThere, $"Version {kept.Spec.Version} of {id} is there already, and is not written over.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Moved whole or not at all: the approval is where it was, and the run's record of it stands.
            return No<AppKept>(AppRefused.Busy, $"The approval of version {kept.Spec.Version} of {id} could not be put among the versions (something else has a file of it open). Nothing was changed, and the run's record of it stands: try again, or reconcile.");
        }
        Remove(ProposalFolder(p.Id));
        return new AppOutcome<AppKept>(kept);
    }

    /// <summary>
    /// Forgets the approval given for the change <paramref name="proposal"/>, which the run refused or was never
    /// told: the change waits to be approved again. By the owner, a test designer or LlamaTree itself.
    /// </summary>
    /// <remarks>
    /// With the run's record as it is now (<paramref name="record"/>): an approval the run holds is not abandoned
    /// but completed (<see cref="AppRefused.AlreadyThere"/>), and a reading of the run older than one the store has
    /// acted on abandons nothing. What is abandoned is set aside, not destroyed: should a later reading of the run
    /// name it after all, <see cref="Reconcile"/> puts it among the versions. It is set aside whole or not at all:
    /// where it can't be moved (something else has a file of it open) nothing is changed
    /// (<see cref="AppRefused.Busy"/>). A test designer abandons an approval of their own, or one the run has gone
    /// on without (a reading later than the one it was given on); someone else's that the run may still record is
    /// the owner's or LlamaTree's to take back (<see cref="AppRefused.ApprovalPending"/>).
    /// </remarks>
    public AppOutcome<AppProposal> Abandon(AppActor by, string proposal, AppRunRecord record) => Safely(() => AbandonWhole(by, proposal, record));

    private AppOutcome<AppProposal> AbandonWhole(AppActor by, string proposal, AppRunRecord record)
    {
        if (Closed(by, record) is { } closed) return AppOutcome<AppProposal>.No(closed);
        if (by.Role == AppActorRole.Writer) return No<AppProposal>(AppRefused.NotAllowed, "An approval is taken back by the owner, a test designer or LlamaTree itself.");
        return Locked(() =>
        {
            if (Stale(record) is { } stale) return AppOutcome<AppProposal>.No(stale);
            var opened = OpenProposal(proposal);
            if (opened.Value is not { } p) return opened;
            var folder = Path.Combine(ProposalFolder(p.Id), ApprovedFolder);
            if (Intent(p).Value is { } given)
            {
                if (record.Scenario(given.Spec.Id) is { } recorded && Is(given, recorded, record))
                    return No<AppProposal>(AppRefused.AlreadyThere, $"The run recorded this approval of version {given.Spec.Version} of {given.Spec.Id}. It is completed, not abandoned.");
                // A test designer takes back an approval of their own, or one the run has gone on without. Someone else's that the run may still record
                // (this reading is no later than the one it was given on) is the owner's or LlamaTree's to take back: between the approval and the run's
                // recording of it nobody else removes it.
                if (by.Role == AppActorRole.TestDesigner && given.ApprovedBy.Id != by.Id && record.Revision <= given.Revision)
                    return No<AppProposal>(AppRefused.ApprovalPending, $"An approval of version {given.Spec.Version} of {given.Spec.Id} was given by someone else and is waiting for the run to record it. Until a later reading of the run shows it went on without it, the owner or LlamaTree itself takes it back; a test designer takes back only an approval of their own. Nothing was changed.");
            }
            // Set aside whole, or left where it is: an approval is never taken apart. One that can't be read is set aside like any other (the run may name it yet).
            if ((Directory.Exists(folder) || File.Exists(folder)) && Aside(folder, p.Spec.Id, V(p.Spec.Version)) == null)
                return No<AppProposal>(AppRefused.Busy, "The approval given for that change could not be set aside (something else has a file of it open), and an approval is not removed any other way. Nothing was changed: try again.");
            return new AppOutcome<AppProposal>(p with { Approving = null });
        });
    }

    /// <summary>
    /// Brings this collection back in step with its run, after LlamaTree stopped anywhere and before anything is
    /// run: by LlamaTree itself or the owner, with the run's own record (<see cref="EngineeringReferences.Approved"/>).
    /// An approval the run recorded and the store had not yet kept is kept; an approval the run never recorded is
    /// forgotten, and its change waits again; a version among the approved ones that the run never approved is set
    /// aside, out of the way and unread, whoever it says approved it; and what the run approved that the store
    /// does not hold as recorded is said. Nothing is ever completed because the files say it was approved.
    /// </summary>
    /// <remarks>
    /// <para>A reading of the run is acted on only if it is not older than one this store has acted on already
    /// (<see cref="AppRunRecord.Revision"/>; the newest is kept in the store, under its lock): a window that read
    /// the run earlier changes nothing (<see cref="AppRefused.StaleRecord"/>). And a reading that may simply not
    /// have seen an approval yet does not forget it: an approval is forgotten only when the run has gone on past
    /// the revision it was made on without recording it, which is when the run can no longer take it.</para>
    /// <para>The one way past that note: the owner, from the window (<see cref="AppActor.ByPerson"/>), reconciles
    /// with a reading of this store's own run (no other record is taken, by anyone: one made by hand does not
    /// exist, and one of another run or of none is refused), and the note is set to that reading's revision whatever it held. That is what clears
    /// a note written higher than the run ever was (a file anyone under this account can write), which would
    /// otherwise make every reading stale for ever. An owner who does it with a reading that really is old sets
    /// aside what a newer one named, and the next reconciling with the run as it is puts it back.</para>
    /// <para>Nothing done here destroys anything: a version or an approval the run does not name is moved under
    /// <see cref="SetAsideFolder"/>, and is put back, by this same call, whenever a reading of the run names it by
    /// digest and approval.</para>
    /// </remarks>
    public AppOutcome<AppReconciled> Reconcile(AppActor by, AppRunRecord record) => Safely(() => ReconcileWhole(by, record));

    private AppOutcome<AppReconciled> ReconcileWhole(AppActor by, AppRunRecord record)
    {
        if (Closed(by, record) is { } closed) return AppOutcome<AppReconciled>.No(closed);
        if (by.Role is not (AppActorRole.Host or AppActorRole.Owner) || !by.Fits) return No<AppReconciled>(AppRefused.NotAllowed, "A run's scenarios are brought back in step with it by LlamaTree itself, or by the owner.");
        return Locked(() =>
        {
            // The note of what was acted on is a file like the others, and can have been written higher than the run ever was: then every reading is
            // older than it, for ever. The person, from the window, says this reading is the run's, and the note is set to it. Nothing done below destroys anything.
            if (by.Role != AppActorRole.Owner && Stale(record) is { } stale) return AppOutcome<AppReconciled>.No(stale);
            See(record.Revision, whatever: by.Role == AppActorRole.Owner);
            var unread = new List<string>();
            var (completed, dropped, aside, missing, restored, waiting, ages) = (new List<AppKept>(), new List<string>(), new List<AppSetAside>(), new List<ScenarioRef>(), new List<AppKept>(), new List<string>(), new List<AppWaiting>());
            var mine = record.Approved.Where(r => AppCollection.Of(r.Id) == collection).ToList();
            // What was put among the versions and the run never approved goes first, newest first: nothing is completed on top of it.
            foreach (var id in Names().Order(StringComparer.Ordinal).ToList())
            {
                var held = mine.LastOrDefault(r => r.Id == id);
                foreach (var stray in Strays(id))
                    aside.Add(SetAside(id, 0, Path.Combine(ScenarioFolder(id), stray), stray, $"\"{AppText.Shown(stray, 80)}\" in the folder of {id} is no version of it by its exact name."));
                foreach (var version in Versions(id).OrderDescending())
                {
                    var folder = VersionFolder(id, version);
                    if (File.Exists(Path.Combine(folder, GoneFile)))
                    {
                        // The mark of a lost version says nothing itself: it stays only under a version the run holds.
                        if (held == null || version >= held.Version) Remove(folder);
                        continue;
                    }
                    if (held == null || version > held.Version)
                    {
                        aside.Add(SetAside(id, version, folder, V(version), held == null ? $"This run never approved a scenario called {id}." : $"This run approved version {held.Version} of {id}, and no version after it."));
                        continue;
                    }
                    // And what stands under a number the run recorded with other content, another approval or another identity: it is not what the run approved either.
                    var there = Open(folder, id, version);
                    if (there.Code is AppRefused.Unreadable or AppRefused.Busy)
                    {
                        if (there.Code == AppRefused.Busy) unread.Add($"version {version} of {id}");
                        continue;
                    }
                    if (there.Value is not { } kept || record.Version(id, version) is { } was && !Is(kept, was, record))
                        aside.Add(SetAside(id, version, folder, V(version), $"What the store holds as version {version} of {id} is not what this run approved under that number."));
                }
                if (!Directory.EnumerateFileSystemEntries(ScenarioFolder(id)).Any()) Remove(ScenarioFolder(id));
            }
            // What was set aside, by an older reading of the run or by anyone, and that this reading names: put back, lowest version first.
            foreach (var held in mine.OrderBy(r => r.Id, StringComparer.Ordinal))
                for (var version = 1; version <= held.Version; version++)
                {
                    if (Directory.Exists(VersionFolder(held.Id, version)) || record.Version(held.Id, version) is not { } was) continue;
                    foreach (var folder in Folders(Path.Combine(Top, SetAsideFolder)).Where(f => f.StartsWith($"{held.Id}.{V(version)}.", StringComparison.Ordinal)).Select(f => Path.Combine(Top, SetAsideFolder, f)))
                    {
                        if (Open(folder, held.Id, version).Value is not { } kept || !Is(kept, was, record)) continue;
                        try
                        {
                            Directory.CreateDirectory(ScenarioFolder(held.Id));
                            Mark(kept, record);
                            _files.MoveDirectory(folder, VersionFolder(held.Id, version));
                            restored.Add(kept);
                            break;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    }
                }
            // A version the run holds whose earlier versions the store lost has their places marked, so that it follows something and can be read.
            foreach (var held in mine)
                if (Versions(held.Id).LastOrDefault(v => !File.Exists(Path.Combine(VersionFolder(held.Id, v), GoneFile))) is var top and > 0 && Open(VersionFolder(held.Id, top), held.Id, top).Value is { } newest)
                    Mark(newest, record);
            foreach (var p in Waiting().Where(w => w.Approving != null).OrderBy(w => w.At).ToList())
            {
                var kept = Completed(p, record);
                var given = Intent(p).Value;
                if (kept.Value != null) completed.Add(kept.Value);
                // The run holds it and it could not be moved among the versions now: it waits where it is, and is said.
                else if (kept.Code == AppRefused.Busy) Wait(p, given, AppWaiting.Busy);
                else if (given != null && record.Revision <= given.Revision) Wait(p, given, AppWaiting.NotRecorded);   // this reading may not have seen it yet
                // The run went on without it: set aside whole, where a later reading that names it after all finds it. One that can't be set aside now waits.
                else if (Aside(Path.Combine(ProposalFolder(p.Id), ApprovedFolder), p.Spec.Id, V(p.Spec.Version)) != null) dropped.Add(p.Id);
                else Wait(p, given, AppWaiting.Busy);
            }
            void Wait(AppProposal p, AppKept? given, string why)
            {
                waiting.Add(p.Id);
                ages.Add(new AppWaiting(p.Id, p.Spec.Id, p.Spec.Version, given?.Spec.Authority?.Approval ?? p.Approving, given?.ApprovedBy, given?.Revision, given?.At,
                    given == null ? null : Since(given.At), given == null ? null : Math.Max(0, record.Revision - given.Revision), why));
            }
            // A change whose version is among the versions already (LlamaTree stopped between keeping it and clearing it away) waits for nothing.
            foreach (var p in Waiting().ToList())
                if (Chain(p.Spec.Id).Value is { } versions && versions.Any(v => v.Proposal == p.Id)) Remove(ProposalFolder(p.Id));
            foreach (var recorded in mine.OrderBy(r => r.Id, StringComparer.Ordinal))
                switch (Recorded(recorded, record))
                {
                    // A read that failed because something holds the file says nothing of whether the version is there.
                    case { Value: null, Code: AppRefused.Busy }: unread.Add($"version {recorded.Version} of {recorded.Id}"); break;
                    case { Value: null }: missing.Add(recorded); break;
                }
            var done = new AppReconciled(completed, dropped, aside, missing) { Restored = restored, Waiting = waiting, Held = ages };
            return unread.Count == 0 ? new AppOutcome<AppReconciled>(done)
                : new AppOutcome<AppReconciled>(done, AppRefused.Busy, $"Not everything could be looked at: {string.Join(", ", unread.Distinct(StringComparer.Ordinal).Take(10))} could not be read now (something else has a file of it open). Nothing of it was set aside or called missing; what could be done was done. Bring the store in step again.");
        });
    }

    /// <summary>Marks the place of every version below <paramref name="kept"/> that the store does not hold, by the digest the run or <paramref name="kept"/> knows it by.</summary>
    private void Mark(AppKept kept, AppRunRecord record)
    {
        for (var gone = 1; gone < kept.Spec.Version; gone++)
            if (!Directory.Exists(VersionFolder(kept.Spec.Id, gone)))
                Keep(VersionFolder(kept.Spec.Id, gone), (GoneFile, new JsonObject
                {
                    ["schema"] = Schema, ["collection"] = collection, ["scenario"] = kept.Spec.Id, ["version"] = gone, ["digest"] = gone == kept.Spec.Version - 1 ? kept.Base : record.Version(kept.Spec.Id, gone)?.Digest,
                }));
    }

    /// <summary>Moves <paramref name="folder"/> out of the way, under a name that says what it was; where it went, or null when it could not be moved.</summary>
    private string? Aside(string folder, string id, string was)
    {
        var to = Path.Combine(Top, SetAsideFolder, $"{id}.{was}.{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (Directory.Exists(folder)) _files.MoveDirectory(folder, to);
            else File.Move(folder, to);
            return to;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private AppSetAside SetAside(string id, int version, string folder, string was, string why) =>
        Aside(folder, id, was.Trim().TrimEnd('.') is { Length: > 0 } name && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? name : "stray") is { } to
            ? new AppSetAside(id, version, to, why + " It was set aside, and is no part of what is approved.")
            : new AppSetAside(id, version, null, why + " It could not be set aside; it is refused wherever it is read.");

    /// <summary>
    /// Turns the change <paramref name="proposal"/> down, or takes it back: the owner, a test designer, or whoever
    /// proposed it, each as who they are (an actor whose role and id don't go together is refused, as everywhere).
    /// Nothing approved is touched, and nothing with an approval is destroyed: a change an approval was given for
    /// (waiting for the run to record it, or recorded and not yet completed) is turned down by the owner only, and
    /// the approval is then set aside, where <see cref="Reconcile"/> finds it again should the run name it. Anyone
    /// else has the approval completed or abandoned first, with the run's record (<see cref="Complete"/>,
    /// <see cref="Abandon"/>).
    /// </summary>
    /// <remarks>It takes no record of the run, so it can't tell that who is asking was read from the run before the run changed: who may turn down what is decided by the actor as it is given.</remarks>
    public AppOutcome<AppProposal> Reject(AppActor by, string proposal) => Safely(() => RejectWhole(by, proposal));

    private AppOutcome<AppProposal> RejectWhole(AppActor by, string proposal)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppProposal>.No(closed);
        if (by.Role == AppActorRole.Host || !by.Fits) return No<AppProposal>(AppRefused.NotAllowed, "A change is turned down by the owner or a test designer, or taken back by whoever asked for it, each as who they are. Nothing was changed.");
        return Locked(() =>
        {
            var opened = OpenProposal(proposal);
            if (opened.Value is not { } p) return opened;
            if (by.Role is not (AppActorRole.Owner or AppActorRole.TestDesigner) && p.By.Id != by.Id) return No<AppProposal>(AppRefused.NotAllowed, "A change is turned down by the owner or a test designer, or taken back by whoever asked for it.");
            if (Unapproved(p.Id, p.Spec.Id, V(p.Spec.Version), by) is { } approved) return AppOutcome<AppProposal>.No(approved);
            Remove(ProposalFolder(p.Id));
            return opened;
        });
    }

    /// <summary>
    /// Takes the approval given for a change out of the change's folder before the change is removed, so that it
    /// is never destroyed with it: set aside, by the owner only. Null when there is none, or it is set aside; else why the change stays.
    /// </summary>
    private AppRefusal? Unapproved(string proposal, string id, string was, AppActor by)
    {
        var folder = Path.Combine(ProposalFolder(proposal), ApprovedFolder);
        if (!Directory.Exists(folder) && !File.Exists(folder)) return null;
        if (by.Role != AppActorRole.Owner)
            return new AppRefusal(AppRefused.ApprovalPending, "An approval was given for that change, and it is waiting for the run to record it or recorded already. Such a change is turned down by the owner only; anyone else has the approval completed or abandoned first, with the run's record. Nothing was changed.");
        return Aside(folder, id, was) != null ? null
            : new AppRefusal(AppRefused.Busy, "The approval given for that change could not be set aside, and a change is not removed with its approval in it. Nothing was changed: try again.");
    }

    /// <summary>
    /// The owner turns down every change that is waiting, or every one <paramref name="of"/> asked for (by the
    /// actor's id), whatever is waiting and however much of it, and whether or not it can still be read. Nothing
    /// approved is touched, and an approval given for one of them is set aside, not destroyed
    /// (<see cref="Reject"/>). The changes that could be read and were cleared come back.
    /// </summary>
    /// <remarks>
    /// Not always all of them: a change whose approval can't be set aside (something else has a file of it open)
    /// stays whole, approval and all, and then the answer holds both what was cleared and, under
    /// <see cref="AppRefused.Busy"/>, how many stayed, which and why. A handle held open under the same account
    /// blocks for as long as it is held; nothing is removed around it, and the call fails closed.
    /// </remarks>
    public AppOutcome<IReadOnlyList<AppProposal>> Clear(AppActor by, string? of = null) => Safely(() => ClearWhole(by, of));

    private AppOutcome<IReadOnlyList<AppProposal>> ClearWhole(AppActor by, string? of)
    {
        if (Closed(by) is { } closed) return AppOutcome<IReadOnlyList<AppProposal>>.No(closed);
        if (by.Role != AppActorRole.Owner || !by.Fits) return No<IReadOnlyList<AppProposal>>(AppRefused.NotAllowed, "Everything that is waiting is cleared by the owner only. A change is turned down one at a time by a test designer, or taken back by whoever asked for it.");
        return Locked(() =>
        {
            var (cleared, stayed) = (new List<AppProposal>(), new List<string>());
            foreach (var id in Folders(Path.Combine(Top, ProposalsFolder)).ToList())
            {
                var read = OpenProposal(id).Value;
                if (of != null && read?.By.Id != of) continue;
                // Under the one name Reconcile looks for: the scenario and version the approval itself says, where the change can't be read to say them.
                var (scenario, was) = read != null ? (read.Spec.Id, V(read.Spec.Version)) : Approved(Path.Combine(ProposalFolder(id), ApprovedFolder));
                if (Unapproved(id, scenario, was, by) != null)
                {
                    stayed.Add(read != null ? $"{id} (version {read.Spec.Version} of {AppText.Shown(read.Spec.Id, 80)})" : id);
                    continue;
                }
                if (read != null) cleared.Add(read);
                Remove(ProposalFolder(id));
            }
            return stayed.Count == 0 ? new AppOutcome<IReadOnlyList<AppProposal>>(cleared)
                : new AppOutcome<IReadOnlyList<AppProposal>>(cleared, AppRefused.Busy, $"{cleared.Count} cleared, and {stayed.Count} stayed: the approval given for {(stayed.Count == 1 ? "it" : "each")} could not be set aside (something else has a file of it open), and a change is not removed with its approval in it. Still waiting: {string.Join(", ", stayed.Take(10))}{(stayed.Count > 10 ? ", …" : "")}. Try again.");
        });
    }

    /// <summary>
    /// The scenario and the version an approval's own folder says it is of, read from its scenario file as text and
    /// believed only as a name to set it aside under (<see cref="Reconcile"/> reads it properly before it puts
    /// anything back); "unread" and "approval" where it says neither.
    /// </summary>
    private (string Id, string Was) Approved(string folder)
    {
        try
        {
            if (Text(Path.Combine(folder, ScenarioFile)) is { } text)
            {
                using var read = JsonDocument.Parse(text);
                if (read.RootElement.ValueKind == JsonValueKind.Object && read.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && FactRules.Name(id.GetString()!)
                    && read.RootElement.TryGetProperty("version", out var version) && Whole(version) is { } n and > 0 and <= MaxVersions && !Own.Contains(id.GetString()!, StringComparer.OrdinalIgnoreCase))
                    return (id.GetString()!, V(n));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException) { }
        return ("unread", "approval");
    }

    private static void Remove(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
