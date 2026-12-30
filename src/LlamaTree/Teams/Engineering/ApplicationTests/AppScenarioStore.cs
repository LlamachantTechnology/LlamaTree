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

    /// <summary>
    /// Whether the role is one this actor can have at all: only the person is the owner and only LlamaTree the
    /// host, and a test designer is a worker. Whether a worker really designs tests in a run is the run's to say
    /// (<see cref="Of"/>); this is what can be told from the two alone, and what is kept is held to it when it is
    /// read back, so that "approved by the owner" beside a worker's id is not taken for an approval.
    /// </summary>
    public bool Fits => FactRules.Id(Id) && Role switch
    {
        AppActorRole.Owner => Id == ReferenceActor.Person,
        AppActorRole.Host => Id == ReferenceActor.Host,
        AppActorRole.TestDesigner => Id.StartsWith("worker:", StringComparison.Ordinal) && Id.Length > "worker:".Length,
        AppActorRole.Writer => Id is not (ReferenceActor.Person or ReferenceActor.Host),
        _ => false,
    };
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
/// <param name="Digest">The <see cref="AppSpec.Digest"/> of what is proposed, as written. What an approval names is not this but the identity shown with the versions filled in (<see cref="AppPreview.Identity"/>).</param>
/// <param name="Example">The name of the acceptance example this scenario explains, if any. Explanation only (<see cref="AppKept.Example"/>).</param>
/// <param name="Approving">The id of an approval that was given for it and that the run has not been seen to record yet; null when none was given.</param>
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
/// <param name="Weakens">Where this version asks less than the one before it, or something else in its place (each an <see cref="AppChange.Where"/>), as the approver was shown and approved it knowing. Empty for a first version and for one that only asks more.</param>
/// <param name="Revision">The revision of the run's references the approver read (<see cref="AppRunRecord.Revision"/>): the run takes the approval only as one made on that revision (<see cref="ApproveScenario.ExpectedRevision"/>), so a later reading of the run that does not hold it says the run went on without it.</param>
internal sealed record AppKept(string Collection, AppSpec Spec, string Environment, string Identity, string? Base, string Reason, string Proposal, AppActor ProposedBy, AppActor ApprovedBy, string Stage, DateTime At, string? Example,
    IReadOnlyList<string> Weakens, int Revision = 0)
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
/// <param name="Weakens">Whether the change asks less of the application, or something else in place of what was asked (<see cref="AppDiff"/> says exactly which changes are marked). Said so that it is seen, and approved as that.</param>
internal sealed record AppChange(string Where, string Kind, string? Before, string? After, bool Weakens = false);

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
    /// <summary>Whether it asks less than the version before it anywhere: then it is approved only as that (<see cref="AppScenarioStore.Approve"/>'s <c>weakens</c>).</summary>
    public bool Weakens => Changes.Any(c => c.Weakens);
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
/// <param name="Revision">The revision of the run's references it was read at (<see cref="RunReferences.Revision"/>). A reading older than one the store has already acted on is not acted on.</param>
/// <param name="Approved">The last approval of each scenario (<see cref="EngineeringReferences.Approved"/>).</param>
/// <param name="Identities">
/// For each approval, under <see cref="Key"/>, the identity it was approved with (<see cref="AppKept.Identity"/>,
/// as <see cref="AppApproved"/> gave it when the run was told): the scenario and the profile, driver and fixture it
/// runs with. It is the run's side of the record that says this, never the store's: a scenario whose approval the
/// run's side has no identity for is not run. Kept by the caller beside the run until a reference carries it itself.
/// </param>
/// <param name="History">Every approval the run recorded, oldest first (<see cref="RunReferences.Scenarios"/>), by which earlier versions are known; null when only the last of each is known.</param>
internal sealed record AppRunRecord(int Revision, IReadOnlyList<ScenarioRef> Approved, IReadOnlyDictionary<string, string> Identities, IReadOnlyList<ScenarioRef>? History = null)
{
    /// <summary>A run that has approved nothing.</summary>
    public static AppRunRecord None { get; } = new(0, [], new Dictionary<string, string>());

    /// <summary>What <paramref name="run"/> says now, with the identities kept beside it.</summary>
    public static AppRunRecord Of(EngineeringRun run, IReadOnlyDictionary<string, string> identities) =>
        new(run.References?.Revision ?? 0, EngineeringReferences.Approved(run), identities, run.References == null ? [] : [.. run.References.Scenarios]);

    /// <summary>
    /// What <paramref name="run"/> says now, with what each approval runs with as the run's own references say it
    /// (<see cref="ScenarioRef.Identity"/>; of two approvals of one version, the later). An approval kept without
    /// one has none here, and is not run.
    /// </summary>
    public static AppRunRecord Of(EngineeringRun run)
    {
        var identities = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var reference in run.References?.Scenarios ?? [])
        {
            if (reference.Identity is { } identity) identities[Key(reference.Id, reference.Version)] = identity;
            else identities.Remove(Key(reference.Id, reference.Version));
        }
        return Of(run, identities);
    }

    /// <summary>The name an identity is kept under: the scenario and the version.</summary>
    public static string Key(string id, int version) => id + "@" + version.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The approval of <paramref name="id"/> the run holds now; null when it approved none.</summary>
    public ScenarioRef? Scenario(string id) => Approved.LastOrDefault(r => r.Id == id);

    /// <summary>The approval of that version the run recorded, if it is known.</summary>
    public ScenarioRef? Version(string id, int version) => Scenario(id) is { } now && now.Version == version ? now : (History ?? []).LastOrDefault(r => r.Id == id && r.Version == version);

    /// <summary>The identity the run's side holds for that approval; null when it holds none.</summary>
    public string? Identity(ScenarioRef approval) => Identities.TryGetValue(Key(approval.Id, approval.Version), out var identity) && Canonical.IsDigest(identity) ? identity : null;
}

/// <summary>What approving a proposal came to.</summary>
/// <param name="Kept">The version as it will be kept. It is not among the approved versions yet: that is <see cref="AppScenarioStore.Complete"/>'s, once the run has recorded <paramref name="Reference"/>.</param>
/// <param name="Changes">How it differs from the version before it; everything as added for a first version.</param>
/// <param name="Reference">What the run is told (<see cref="ApproveScenario"/>).</param>
internal sealed record AppApproved(AppKept Kept, IReadOnlyList<AppChange> Changes, ScenarioRef Reference)
{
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
/// What is sent, the seed, the profile and the order of steps are shown as changed and are not marked: whether
/// another request asks less is not something that can be told from the two texts. An unmarked change is not
/// thereby shown to ask as much; the mark says where to look first.
/// </remarks>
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
            if (a == b) continue;
            var weakens = before != null && name switch
            {
                "required" => before.Required && !after.Required,
                "intent" => before.Intent != AppIntent.Feature,
                "timeoutSeconds" => after.TimeoutSeconds > before.TimeoutSeconds,
                _ => false,
            };
            changes.Add(new AppChange(name, a == null ? AppChangeKind.Added : AppChangeKind.Changed, a, b, weakens));
        }
        var (old, steps) = (before?.Steps ?? [], after.Steps);
        var (expected, expects) = (before == null ? [] : AppActions.Expected(before), AppActions.Expected(after));
        foreach (var gone in old.Where(o => steps.All(s => s.Id != o.Id)))
            changes.Add(new AppChange("steps." + gone.Id, AppChangeKind.Removed, Step(gone), null, Weakens: true));
        foreach (var step in steps)
        {
            if (old.FirstOrDefault(o => o.Id == step.Id) is not { } earlier)
            {
                changes.Add(new AppChange("steps." + step.Id, AppChangeKind.Added, null, Step(step)));
                continue;
            }
            var (had, has) = (expected.Where(e => e.Step == step.Id).ToList(), expects.Where(e => e.Step == step.Id).ToList());
            bool Less(Func<AppExpected, bool> which) => Fewer(after.Driver, [.. had.Where(which)], [.. has.Where(which)]);
            if (earlier.Action != step.Action) changes.Add(new AppChange($"steps.{step.Id}.action", AppChangeKind.Changed, Canonical.Text(earlier.Action), Canonical.Text(step.Action)));
            if (earlier.Arguments != step.Arguments)
                changes.Add(new AppChange($"steps.{step.Id}.given", AppChangeKind.Changed, earlier.Arguments, step.Arguments, Weakens: Less(e => e.Id.StartsWith("capture.", StringComparison.Ordinal)) || Longer(earlier, step)));
            if (earlier.Expect != step.Expect)
                changes.Add(new AppChange($"steps.{step.Id}.expect", earlier.Expect == null ? AppChangeKind.Added : step.Expect == null ? AppChangeKind.Removed : AppChangeKind.Changed, earlier.Expect, step.Expect,
                    Weakens: Less(e => !e.Id.StartsWith("capture.", StringComparison.Ordinal))));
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
/// in step until the run passes it, which stops work and approves nothing.</para>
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
/// anywhere is approved only by an approval that says it was shown that.</para>
/// <para>Concurrency. A proposal names the approved version it was written against (<see cref="AppProposal.Base"/>),
/// and an approval names what it was shown by identity. Under the store's lock, at the moment of saving, the
/// approved version has to be that one still and the new version the one after it: an editor who read an earlier
/// version, and an approval of other content, are refused and nothing is written. One approval of a scenario
/// waits for the run at a time.</para>
/// <para>Whether a scenario is required is part of what is approved, and fixed there: nothing here changes it but
/// another approved version, and a machine that lacks a driver reports the scenario unavailable
/// (<see cref="AppRequirement"/>).</para>
/// </remarks>
internal sealed class AppScenarioStore(string runFolder, string collection, IEnumerable<string> checkouts, TimeProvider? time = null, JournalFiles? files = null)
{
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
    private AppRefusal? Unusable() =>
        !AppCollection.All.Contains(collection) ? new AppRefusal(FactProblem.Invalid, $"\"{collection}\" is not a collection of scenarios ({string.Join(", ", AppCollection.All)}).")
        : AppPlaces.Misplaced(Root, _checkouts, "The approved scenarios") is { } misplaced ? new AppRefusal(AppRefused.Misplaced, misplaced)
        : null;

    private AppRefusal? Closed(AppActor reader) =>
        Unusable() ?? (!AppActorRole.All.Contains(reader.Role) ? new AppRefusal(AppRefused.NotAllowed, "That is nobody a run's scenarios are given to or changed by. Nothing was changed.")
            : AppCollection.MayRead(collection, reader.Role) ? null
            : new AppRefusal(AppRefused.Withheld, $"The {collection} scenarios are not given to {(reader.Role == AppActorRole.Writer ? "whoever writes the change" : "that reader")}."));

    /// <summary>Why <paramref name="id"/> is no name a scenario of this collection can be kept under; null when it is one. Said of the name alone: nothing is looked up, so nothing is told of what either collection holds.</summary>
    private AppRefusal? Unkeepable(string id) =>
        !FactRules.Name(id) || id[^1] == '.' || Devices.Contains(id.Split('.')[0].ToLowerInvariant()) || collection == AppCollection.Withheld && Devices.Contains(id.Split('.').ElementAtOrDefault(1)?.ToLowerInvariant())
            ? new AppRefusal(FactProblem.Invalid, $"\"{AppText.Shown(id, 80)}\" is not a name a scenario can be kept under on every system.")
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
            return read != null && read.RootElement.ValueKind == JsonValueKind.Object && read.RootElement.TryGetProperty("revision", out var r) && r.TryGetInt32(out var seen) && seen > 0 ? seen : 0;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return 0; }
    }

    private void See(int revision)
    {
        if (revision <= Seen()) return;
        Directory.CreateDirectory(Top);
        _files.Write(Path.Combine(Top, SeenFile), new UTF8Encoding(false).GetBytes(new JsonObject { ["schema"] = Schema, ["revision"] = revision }.ToJsonString()));
    }

    private AppRefusal? Stale(AppRunRecord record) => record.Revision < Seen()
        ? new AppRefusal(AppRefused.StaleRecord, $"That reading of the run is of revision {record.Revision}, and this store has already acted on revision {Seen()}. Nothing is done on an older reading: read the run again.")
        : null;

    // ---------------------------------------------------------------- reading

    private static JsonObject Actor(AppActor a) => new() { ["role"] = a.Role, ["id"] = a.Id };

    private static AppActor Actor(FactObject o, string name)
    {
        var a = o.Object(name);
        var actor = new AppActor(a.Text("role", 50), a.Text("id", 400));
        a.Done();
        return actor.Fits ? actor : throw o.Invalid(name, "is not someone a run knows, or is given a role that is not theirs to have.");
    }

    private string? Text(string path) => _files.Read(path) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    private static JsonObject Envelope(AppKept kept) => new()
    {
        ["schema"] = Schema, ["collection"] = kept.Collection, ["scenario"] = kept.Spec.Id, ["version"] = kept.Spec.Version, ["digest"] = kept.Spec.Digest, ["environment"] = kept.Environment, ["identity"] = kept.Identity,
        ["base"] = kept.Base, ["reason"] = kept.Reason, ["proposal"] = kept.Proposal, ["proposedBy"] = Actor(kept.ProposedBy), ["approvedBy"] = Actor(kept.ApprovedBy), ["stage"] = kept.Stage,
        ["approvedAt"] = FactRules.Time(kept.At), ["example"] = kept.Example, ["weakens"] = FactRules.Array(kept.Weakens), ["revision"] = kept.Revision,
    };

    /// <summary>One version as the folder <paramref name="folder"/> holds it, held to itself: the scenario whole, pinned and approved, and what is kept with it of that very content, by someone who could have approved it.</summary>
    private AppOutcome<AppKept> Open(string folder, string id, int version)
    {
        AppOutcome<AppKept> Changed(string why) => No<AppKept>(AppRefused.ChangedSinceKept, $"Version {version} of {id} is not as it was kept: {why} It is not used, and no earlier version is used in its place.");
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
            var value = new AppKept(of, spec, environment, identity, o.TextOrNull("base", 80), o.Text("reason", MaxReason), o.Text("proposal", 80), Actor(o, "proposedBy"), Actor(o, "approvedBy"), o.Text("stage", 50), o.Time("approvedAt"),
                o.TextOrNull("example", 400), o.Texts("weakens", max: 400), o.Int("revision", 0));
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
    public AppOutcome<AppKept> Read(AppActor reader, string id, int? version = null)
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
    public AppOutcome<IReadOnlyList<AppKept>> Latest(AppActor reader)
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
    public AppOutcome<IReadOnlyList<AppKept>> Current(AppActor reader, AppRunRecord record)
    {
        if (Closed(reader) is { } closed) return AppOutcome<IReadOnlyList<AppKept>>.No(closed);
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
    public AppOutcome<AppPinned> Use(AppActor reader, string id, AppTrusted trusted, AppRunRecord record)
    {
        if (Closed(reader) is { } closed) return AppOutcome<AppPinned>.No(closed);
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
        var (scenario, written) = (Text(Path.Combine(folder, ScenarioFile)), Text(Path.Combine(folder, ProposalFile)));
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
    public IReadOnlyList<AppProposal> Proposals(AppActor reader) => Closed(reader) != null ? [] : [.. Waiting().OrderBy(p => p.At).ThenBy(p => p.Id, StringComparer.Ordinal)];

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
    public AppOutcome<AppPreview> Diff(AppActor reader, string proposal, AppTrusted trusted, AppRunRecord record)
    {
        if (Closed(reader) is { } closed) return AppOutcome<AppPreview>.No(closed);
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
        var changes = AppDiff.Between(held.Head?.Spec, next.Spec);
        // The version before is one the run recorded and the store lost: nothing of how this differs can be shown, and that is said as asking less.
        if (held.Recorded != null && held.Head == null)
            changes = [new AppChange(AppPreview.Gone, AppChangeKind.Removed, $"version {version} ({held.Recorded.Digest}), which the store no longer holds", null, Weakens: true),
                .. held.Recorded.Required && !next.Spec.Required ? [new AppChange("required", AppChangeKind.Changed, "true", "false", Weakens: true)] : Array.Empty<AppChange>(), .. changes.Where(c => c.Where != "required" || !c.Weakens)];
        var identity = Canonical.Digest("appScenarioShown", new JsonObject
        {
            ["identity"] = next.Identity, ["proposal"] = p.Id, ["by"] = Actor(p.By), ["reason"] = p.Reason, ["example"] = p.Example, ["base"] = p.Base, ["fromVersion"] = version,
            ["changes"] = new JsonArray([.. changes.Select(c => (JsonNode)new JsonObject { ["where"] = c.Where, ["kind"] = c.Kind, ["before"] = c.Before, ["after"] = c.After, ["weakens"] = c.Weakens })]),
        });
        return (new AppPreview(p, next.Spec, next.Environment, identity, version == 0 ? null : version, changes, AppText.Shown(p.Reason)), next, held.Recorded, held.Head, null);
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
    /// <param name="record">The run's record, when whoever asks has read it: the change is then written against the version the run holds, also when the store has lost that version. Without it, against the newest version the store holds; either way it is held to the run's record when it is shown and approved.</param>
    public AppOutcome<AppProposal> Propose(AppActor by, string? json, string? reason, string? @base, string? example = null, IReadOnlyCollection<string>? examples = null, AppRunRecord? record = null)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppProposal>.No(closed);
        if (by.Role == AppActorRole.Host || !by.Fits) return No<AppProposal>(AppRefused.NotAllowed, "A change to a run's scenarios is asked for by the owner, a test designer or a writer, who is named. LlamaTree itself asks for none.");
        var read = AppActions.Read(json);
        if (read.Value is not { } spec) return No<AppProposal>(read.Code!, read.Why!);
        if (spec.Authority != null) return No<AppProposal>(AppRefused.NotAllowed, "A proposed change says nothing of who approved it: that is said by whoever approves it, when they do.");
        if (Unkeepable(spec.Id) is { } unkeepable) return AppOutcome<AppProposal>.No(unkeepable);
        if (@base == null ? by.Role == AppActorRole.Writer && !FactRules.Words(reason) : !FactRules.Words(reason))
            return No<AppProposal>(AppRefused.ReasonRequired, "A change to what is approved says why, in words: whoever approves it has to be able to weigh it.");
        if (reason is { Length: > MaxReason }) return No<AppProposal>(AppRefused.ReasonRequired, $"The reason is said in at most {MaxReason} characters.");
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
    /// <param name="stage">An <see cref="AppStage"/>: where the run stands (<see cref="AppStage.Of"/>).</param>
    /// <param name="weakens">That the approver was shown that the change asks less (<see cref="AppPreview.Weakens"/>) and approves it as that. A change that asks less is refused without it.</param>
    /// <param name="record">The run's record as the approver read it: what the change is compared with and approved against (<see cref="Diff"/>), and whose revision the run is then told the approval was made on.</param>
    public AppOutcome<AppApproved> Approve(AppActor by, string proposal, string shown, string approval, AppTrusted trusted, string stage, AppRunRecord record, bool weakens = false)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppApproved>.No(closed);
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
            var less = changes.Where(c => c.Weakens).Select(c => c.Where).ToList();
            if (less.Count > 0 && !weakens)
                return No<AppApproved>(AppRefused.Weakens, $"This change asks less of the application than the version before it, or something else in its place ({string.Join(", ", less.Take(5))}{(less.Count > 5 ? ", …" : "")}). It is approved only by an approval that says so: nothing was changed.");
            var approved = next.Spec.Approve(by.Role, approval);
            if (approved.Problem is { } problem) return No<AppApproved>(FactProblem.Invalid, problem);
            var (reference, unreferenced) = ScenarioRef.Of(approved);
            if (reference == null) return No<AppApproved>(FactProblem.Invalid, unreferenced!);
            // What the run is told says what the scenario runs with, so that the run's own record anchors it.
            reference.Identity = next.Identity;
            // One approval of a scenario waits for the run at a time; the same one asked again is answered as it was.
            foreach (var other in Waiting().Where(w => w.Approving != null && w.Spec.Id == p.Spec.Id))
            {
                if (other.Id == p.Id && Intent(p).Value is { } given && given.Spec.Authority!.Approval == approval && given.ApprovedBy == by && given.Identity == next.Identity)
                    return new AppOutcome<AppApproved>(new AppApproved(given, changes, reference));
                return No<AppApproved>(AppRefused.ApprovalPending, $"An approval of {p.Spec.Id} was given and is waiting for the run to record it. It is completed, or abandoned, before another is given.");
            }
            var kept = new AppKept(collection, approved, next.Environment, next.Identity, p.Base, p.Reason, p.Id, p.By, by, stage, _time.GetUtcNow().UtcDateTime, p.Example, less, record.Revision);
            Remove(Path.Combine(ProposalFolder(p.Id), ApprovedFolder));   // what a changed or broken earlier approval left
            Keep(Path.Combine(ProposalFolder(p.Id), ApprovedFolder), (ScenarioFile, approved.ToJson()), (KeptFile, Envelope(kept)));
            return new AppOutcome<AppApproved>(new AppApproved(kept, changes, reference));
        });
    }

    /// <summary>
    /// Defines a new scenario while the run is being planned: proposed and approved in one step by the owner or a
    /// test designer, who is independent of whoever will write the change. Once writing has begun, and for any
    /// change, this is refused as <see cref="Approve"/> refuses it. As with <see cref="Approve"/>, the version is
    /// among the approved ones once the run has recorded it and <see cref="Complete"/> is called.
    /// </summary>
    public AppOutcome<AppApproved> Define(AppActor by, string? json, string approval, AppTrusted trusted, string stage, AppRunRecord record, string? reason = null, string? example = null, IReadOnlyCollection<string>? examples = null)
    {
        if (by.Role is not (AppActorRole.Owner or AppActorRole.TestDesigner))
            return No<AppApproved>(AppRefused.NotAllowed, "A scenario is defined by the owner, or by someone who designs tests and writes none of the change. A writer may propose one, with a reason, for someone else to approve.");
        if (stage != AppStage.Planning)
            return No<AppApproved>(AppRefused.SameReviewer, "Writing has begun: what the work is held to is frozen. A scenario is added now as a proposal that someone other than whoever proposed it approves.");
        var proposed = Propose(by, json, reason, null, example, examples, record);
        if (proposed.Value is not { } p) return No<AppApproved>(proposed.Code!, proposed.Why!);
        // Whoever defines it wrote it: what they mean is the scenario as it is shown now.
        var shown = Diff(by, p.Id, trusted, record);
        var approved = shown.Value is { } preview ? Approve(by, p.Id, preview.Identity, approval, trusted, stage, record) : No<AppApproved>(shown.Code!, shown.Why!);
        if (approved.Value == null) Remove(ProposalFolder(p.Id));
        return approved;
    }

    /// <summary>
    /// Puts the version an approval was given for among the approved versions, once the run has recorded that
    /// approval: <paramref name="approved"/> is the run's own record (<see cref="EngineeringReferences.Approved"/>),
    /// and it has to hold exactly this scenario, version, digest and approval. Until it does nothing is kept
    /// (<see cref="AppRefused.UnapprovedForRun"/>).
    /// </summary>
    public AppOutcome<AppKept> Complete(AppActor by, string proposal, AppRunRecord record)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppKept>.No(closed);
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
            Directory.Move(Path.Combine(ProposalFolder(p.Id), ApprovedFolder), VersionFolder(id, kept.Spec.Version));
        }
        catch (IOException) when (Directory.Exists(VersionFolder(id, kept.Spec.Version)))
        {
            return No<AppKept>(AppRefused.AlreadyThere, $"Version {kept.Spec.Version} of {id} is there already, and is not written over.");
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
    /// name it after all, <see cref="Reconcile"/> puts it among the versions.
    /// </remarks>
    public AppOutcome<AppProposal> Abandon(AppActor by, string proposal, AppRunRecord record)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppProposal>.No(closed);
        if (by.Role == AppActorRole.Writer) return No<AppProposal>(AppRefused.NotAllowed, "An approval is taken back by the owner, a test designer or LlamaTree itself.");
        return Locked(() =>
        {
            if (Stale(record) is { } stale) return AppOutcome<AppProposal>.No(stale);
            var opened = OpenProposal(proposal);
            if (opened.Value is not { } p) return opened;
            if (Intent(p).Value is { } given)
            {
                if (record.Scenario(given.Spec.Id) is { } recorded && Is(given, recorded, record))
                    return No<AppProposal>(AppRefused.AlreadyThere, $"The run recorded this approval of version {given.Spec.Version} of {given.Spec.Id}. It is completed, not abandoned.");
                Aside(Path.Combine(ProposalFolder(p.Id), ApprovedFolder), given.Spec.Id, V(given.Spec.Version));
            }
            Remove(Path.Combine(ProposalFolder(p.Id), ApprovedFolder));   // one that can't be read is no approval of anything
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
    /// <para>Nothing done here destroys anything: a version or an approval the run does not name is moved under
    /// <see cref="SetAsideFolder"/>, and is put back, by this same call, whenever a reading of the run names it by
    /// digest and approval.</para>
    /// </remarks>
    public AppOutcome<AppReconciled> Reconcile(AppActor by, AppRunRecord record)
    {
        if (Closed(by) is { } closed) return AppOutcome<AppReconciled>.No(closed);
        if (by.Role is not (AppActorRole.Host or AppActorRole.Owner)) return No<AppReconciled>(AppRefused.NotAllowed, "A run's scenarios are brought back in step with it by LlamaTree itself, or by the owner.");
        return Locked(() =>
        {
            if (Stale(record) is { } stale) return AppOutcome<AppReconciled>.No(stale);
            See(record.Revision);
            var (completed, dropped, aside, missing, restored, waiting) = (new List<AppKept>(), new List<string>(), new List<AppSetAside>(), new List<ScenarioRef>(), new List<AppKept>(), new List<string>());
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
                    if (there.Code == AppRefused.Unreadable) continue;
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
                            Directory.Move(folder, VersionFolder(held.Id, version));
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
                if (kept.Value != null) completed.Add(kept.Value);
                else if (Intent(p).Value is { } given && record.Revision <= given.Revision) waiting.Add(p.Id);   // this reading may not have seen it yet
                else
                {
                    if (Intent(p).Value is { } gone) Aside(Path.Combine(ProposalFolder(p.Id), ApprovedFolder), gone.Spec.Id, V(gone.Spec.Version));
                    Remove(Path.Combine(ProposalFolder(p.Id), ApprovedFolder));
                    dropped.Add(p.Id);
                }
            }
            // A change whose version is among the versions already (LlamaTree stopped between keeping it and clearing it away) waits for nothing.
            foreach (var p in Waiting().ToList())
                if (Chain(p.Spec.Id).Value is { } versions && versions.Any(v => v.Proposal == p.Id)) Remove(ProposalFolder(p.Id));
            foreach (var recorded in mine.OrderBy(r => r.Id, StringComparer.Ordinal))
                if (Recorded(recorded, record).Value == null) missing.Add(recorded);
            return new AppOutcome<AppReconciled>(new AppReconciled(completed, dropped, aside, missing) { Restored = restored, Waiting = waiting });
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
            if (Directory.Exists(folder)) Directory.Move(folder, to);
            else File.Move(folder, to);
            return to;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private AppSetAside SetAside(string id, int version, string folder, string was, string why) =>
        Aside(folder, id, was.Trim().TrimEnd('.') is { Length: > 0 } name && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? name : "stray") is { } to
            ? new AppSetAside(id, version, to, why + " It was set aside, and is no part of what is approved.")
            : new AppSetAside(id, version, null, why + " It could not be set aside; it is refused wherever it is read.");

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

    /// <summary>
    /// The owner turns down every change that is waiting, or every one <paramref name="of"/> asked for (by the
    /// actor's id): always possible, whatever is waiting and however much of it, and whether or not it can still
    /// be read. Nothing approved is touched. The changes that could be read come back.
    /// </summary>
    public AppOutcome<IReadOnlyList<AppProposal>> Clear(AppActor by, string? of = null)
    {
        if (Closed(by) is { } closed) return AppOutcome<IReadOnlyList<AppProposal>>.No(closed);
        if (by.Role != AppActorRole.Owner || !by.Fits) return No<IReadOnlyList<AppProposal>>(AppRefused.NotAllowed, "Everything that is waiting is cleared by the owner only. A change is turned down one at a time by a test designer, or taken back by whoever asked for it.");
        return Locked(() =>
        {
            var cleared = new List<AppProposal>();
            foreach (var id in Folders(Path.Combine(Top, ProposalsFolder)).ToList())
            {
                var read = OpenProposal(id).Value;
                if (of != null && read?.By.Id != of) continue;
                if (read != null) cleared.Add(read);
                Remove(ProposalFolder(id));
            }
            return new AppOutcome<IReadOnlyList<AppProposal>>(cleared);
        });
    }

    private static void Remove(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
