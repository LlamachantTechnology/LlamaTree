using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>What kind of work a scenario is there to hold to account, in the words a scenario file uses.</summary>
internal static class AppIntent
{
    /// <summary>Something is wrong on the starting commit: the scenario must fail there, for the reason it names, and hold on the result.</summary>
    public const string BugFix = "bugFix";
    /// <summary>Nothing is to behave differently: the scenario must hold on the starting commit and on the result.</summary>
    public const string Refactor = "refactor";
    /// <summary>Something new: the scenario says what it is to do, and must hold on the result.</summary>
    public const string Feature = "feature";

    public static readonly IReadOnlyList<string> All = [BugFix, Refactor, Feature];

    /// <summary>The same kind of work as the person's examples call it (an <see cref="AcceptanceKind"/>); null for a word that is none of the three.</summary>
    public static string? Acceptance(string intent) => intent switch { BugFix => AcceptanceKind.BugFix, Refactor => AcceptanceKind.Refactor, Feature => AcceptanceKind.Feature, _ => null };
}

/// <summary>What a scenario drives: something a browser test never stands in for a desktop one in.</summary>
internal static class AppKind
{
    /// <summary>A service, over HTTP.</summary>
    public const string Api = "api";
    /// <summary>A page, in a real browser.</summary>
    public const string Browser = "browser";
    /// <summary>A window on the desktop, through its controls.</summary>
    public const string Desktop = "desktop";

    public static readonly IReadOnlyList<string> All = [Api, Browser, Desktop];
}

/// <summary>Who may approve a scenario. Whoever writes the change is not among them: no work approves what it is held to.</summary>
internal static class AppAuthorityRole
{
    /// <summary>The person the run is for.</summary>
    public const string Owner = "owner";
    /// <summary>Someone who designs the tests and writes none of the change.</summary>
    public const string TestDesigner = "testDesigner";

    public static readonly IReadOnlyList<string> All = [Owner, TestDesigner];
}

/// <summary>
/// Who approved a scenario, by reference: the approval itself (who, when) is kept where approvals are. It is of one
/// content, by that content's digest, and is no part of that content: approving the same scenario again leaves its
/// digest, and every piece of evidence of it, as they were; changing the scenario leaves this approval of something else.
/// </summary>
/// <param name="Role">An <see cref="AppAuthorityRole"/>.</param>
/// <param name="Approval">The id of the approval.</param>
/// <param name="Digest">The <see cref="AppSpec.Digest"/> of what was approved.</param>
internal sealed record AppAuthority(string Role, string Approval, string Digest);

/// <summary>
/// One thing a scenario does, and what must be seen for it. What it is given depends on the driver, and is kept as it
/// was written, in the canonical form: which of it a driver understands is for whoever reads scenarios for that
/// driver to hold it to.
/// </summary>
/// <param name="Id">The step's name, once in its scenario: what evidence names it by.</param>
/// <param name="Action">What is done ("postJson"): one of the typed actions of the scenario's driver.</param>
/// <param name="Arguments">Everything else the step says but what it expects, as canonical JSON (an object): for the HTTP driver its path and body.</param>
/// <param name="Expect">What must be seen, as canonical JSON (an object), written before the work was done and by someone else; null for a step that only does something.</param>
internal sealed record AppStep(string Id, string Action, string Arguments, string? Expect);

/// <summary>
/// A scenario for the running application, as approved: what is done, in order, and what must be seen, with the
/// profile that says what is started, the driver that does it and the fixture it starts from. Its
/// <see cref="Digest"/> is of all of that (and not of who approved it), so that one expectation changed, another
/// seed, another version of the driver or of the approved program is another scenario, which evidence and an
/// approval of this one say nothing of.
/// A file as a person writes it leaves out the versions and who approved it; the host fills those in when it is
/// approved (<see cref="Pinned"/>), and only a pinned scenario is one evidence can be of.
/// </summary>
/// <param name="Id">The scenario's name ("booking.overlap"), which stays the same through its versions.</param>
/// <param name="Version">1 for the first approved; one more each time it changes.</param>
/// <param name="Intent">An <see cref="AppIntent"/>.</param>
/// <param name="Required">Whether the result is held to it, or it only warns. Part of the digest: required made optional is another scenario.</param>
/// <param name="Profile">The approved profile that says what is built and started. The scenario never says a program itself.</param>
/// <param name="Driver">What drives the application ("http").</param>
/// <param name="Fixture">The seed it starts from, by name.</param>
/// <param name="TimeoutSeconds">How long the whole of it may take.</param>
/// <param name="Steps">What is done, in this order.</param>
/// <param name="Kind">An <see cref="AppKind"/>; null where the file doesn't say.</param>
/// <param name="ProfileVersion">Which version of the profile it was approved with; null until pinned. Likewise <paramref name="DriverVersion"/> and <paramref name="FixtureVersion"/>.</param>
/// <param name="Authority">Who approved it, and what exactly; null until someone has. Not part of <see cref="Digest"/>.</param>
/// <param name="Resources">The named things it needs to itself while it runs. A set.</param>
internal sealed record AppSpec(string Id, int Version, string Intent, bool Required, string Profile, string Driver, string Fixture, int TimeoutSeconds, IReadOnlyList<AppStep> Steps,
    string? Kind, int? ProfileVersion, int? DriverVersion, int? FixtureVersion, AppAuthority? Authority, IReadOnlyList<string> Resources)
{
    /// <summary>The version of the scenario file that is written, and the newest that is read.</summary>
    public const int Schema = 1;
    /// <summary>What kind of record this is, in its digest.</summary>
    public const string Record = "appSpec";
    /// <summary>The longest a scenario may be given, and the most steps it may have.</summary>
    public const int MaxTimeoutSeconds = 3600, MaxSteps = 200;

    /// <summary>Whether everything it runs with is said by version and someone approved it: only then can evidence be of it.</summary>
    public bool Pinned => ProfileVersion != null && DriverVersion != null && FixtureVersion != null && Authority != null;

    /// <summary>What keeps this from being a whole scenario, in words; null when it is one.</summary>
    public string? Problem =>
        !FactRules.Name(Id) ? "The scenario's id is not a name (letters, digits, and . _ - between them)."
        : Version <= 0 ? "The scenario's version has to be 1 or more."
        : !AppIntent.All.Contains(Intent) ? $"\"{Intent}\" is not a kind of work a scenario is for ({string.Join(", ", AppIntent.All)})."
        : !FactRules.Name(Profile) || !FactRules.Name(Driver) || !FactRules.Name(Fixture) ? "The profile, the driver and the fixture are each named by a name."
        : TimeoutSeconds is <= 0 or > MaxTimeoutSeconds ? $"The time it may take is from 1 to {MaxTimeoutSeconds} seconds."
        : Steps.Count is 0 or > MaxSteps ? $"A scenario has from 1 to {MaxSteps} steps."
        : Steps.Any(s => !FactRules.Name(s.Id) || !FactRules.Name(s.Action)) ? "Each step has a name and an action that is a name."
        : FactRules.Twice(Steps, s => s.Id) is { } twice ? $"Two steps are called \"{twice}\": evidence couldn't say which it is of."
        : Steps.Any(s => !Canonical.IsCanonical(s.Arguments, anObject: true) || s.Expect != null && !Canonical.IsCanonical(s.Expect, anObject: true)) ? $"What a step is given and what it expects are each kept as a JSON object in the canonical form, with no number that can't be kept exactly: {Canonical.NumberRule}"
        : Steps.All(s => s.Expect is null or "{}") ? "No step expects anything: there is nothing for the application to be held to."
        : Kind != null && !AppKind.All.Contains(Kind) ? $"\"{Kind}\" is not something a scenario drives ({string.Join(", ", AppKind.All)})."
        : ProfileVersion is <= 0 || DriverVersion is <= 0 || FixtureVersion is <= 0 ? "A version it runs with has to be 1 or more."
        : Authority != null && (!AppAuthorityRole.All.Contains(Authority.Role) || !FactRules.Id(Authority.Approval)) ? "A scenario is approved by the owner or a test designer, by an approval that is named: never by whoever writes the change."
        : Authority != null && Authority.Digest != Digest ? "The approval kept with the scenario is of other content than this: something was changed after it was approved."
        : Resources.Any(r => !FactRules.Name(r)) || FactRules.Twice(Resources, r => r) != null ? "Each resource is named by a name, once."
        : null;

    /// <summary>This scenario as approved by <paramref name="role"/> under <paramref name="approval"/>: the approval is of the content as it is now.</summary>
    public AppSpec Approve(string role, string approval) => this with { Authority = new AppAuthority(role, approval, Digest) };

    /// <summary>As it is kept: every property written, what the file left out as null, the steps in their order, the resources in one order.</summary>
    public JsonObject ToJson()
    {
        var o = Content();
        o["authority"] = Authority == null ? null : new JsonObject { ["role"] = Authority.Role, ["approval"] = Authority.Approval, ["digest"] = Authority.Digest };
        return o;
    }

    /// <summary>What is approved: everything but who approved it.</summary>
    private JsonObject Content() => new()
    {
        ["schema"] = Schema, ["id"] = Id, ["version"] = Version, ["kind"] = Kind, ["intent"] = Intent, ["required"] = Required,
        ["profile"] = Profile, ["profileVersion"] = ProfileVersion, ["driver"] = Driver, ["driverVersion"] = DriverVersion, ["fixture"] = Fixture, ["fixtureVersion"] = FixtureVersion,
        ["timeoutSeconds"] = TimeoutSeconds, ["resources"] = FactRules.Set(Resources),
        ["steps"] = new JsonArray([.. Steps.Select(s =>
        {
            // A step is written as it was: what it is given beside its name and action, and what it expects where it expects anything.
            var step = FactRules.Node(s.Arguments)!.AsObject();
            step["id"] = s.Id;
            step["action"] = s.Action;
            if (s.Expect != null) step["expect"] = FactRules.Node(s.Expect);
            return (JsonNode)step;
        })]),
    };

    /// <summary>
    /// The scenario's identity: a digest of its content (<see cref="Canonical.Digest"/>), which is everything but
    /// <see cref="Authority"/>. What approvals, evidence and decisions name it by.
    /// </summary>
    public string Digest => Canonical.Digest(Record, Content());

    /// <summary>
    /// The scenario written as <paramref name="json"/>, or why it isn't read. A file may leave out the kind, the
    /// three versions, who approved it and the resources; nothing else, and it may hold nothing this version doesn't
    /// know: a scenario says no program, script or judge of its own.
    /// </summary>
    public static FactRead<AppSpec> Read(string? json) => FactObject.Read(json, "The scenario", Schema, o =>
    {
        var (id, version, kind, intent, required) = (o.Text("id"), o.Int("version", int.MinValue), o.TextIfAny("kind"), o.Text("intent"), o.Bool("required"));
        var (profile, profileVersion, driver, driverVersion) = (o.Text("profile"), o.IntIfAny("profileVersion", int.MinValue), o.Text("driver"), o.IntIfAny("driverVersion", int.MinValue));
        var (fixture, fixtureVersion, timeout) = (o.Text("fixture"), o.IntIfAny("fixtureVersion", int.MinValue), o.Int("timeoutSeconds", int.MinValue));
        var resources = o.Texts("resources", optional: true);
        AppAuthority? authority = null;
        if (o.ObjectIfAny("authority") is { } a)
        {
            authority = new AppAuthority(a.Text("role"), a.Text("approval"), a.Text("digest"));
            a.Done();
        }
        var steps = o.List("steps", s =>
        {
            var (step, action, expect) = (s.Text("id"), s.Text("action"), s.JsonObjectIfAny("expect"));
            // Everything else the step says is what it is given, kept as written.
            var given = new JsonObject();
            foreach (var p in s.Rest()) given[p.Name] = JsonNode.Parse(p.Value.GetRawText());
            return new AppStep(step, action, s.Bounded("step", Canonical.Text(given)), expect);
        });
        o.Done();
        var spec = new AppSpec(id, version, intent, required, profile, driver, fixture, timeout, steps, kind, profileVersion, driverVersion, fixtureVersion, authority, [.. resources.Order(StringComparer.Ordinal)]);
        return spec.Problem is { } problem ? throw o.NotWhole(problem) : spec;
    });
}
