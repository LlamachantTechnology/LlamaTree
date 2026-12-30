using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// Why a scenario, a trusted profile or a change to what is approved was refused, as a code a program can go by. A
/// file that isn't read at all is refused under the code its reader gives (a <see cref="FactProblem"/>).
/// </summary>
internal static class AppRefused
{
    // ---- what a scenario says ----
    /// <summary>The driver is none LlamaTree has.</summary>
    public const string UnknownDriver = "unknown_driver";
    /// <summary>The scenario says it drives one kind of thing and names a driver, or a profile, of another: a browser test never stands in for a desktop one.</summary>
    public const string KindMismatch = "kind_mismatch";
    /// <summary>The action is not one the scenario's driver has.</summary>
    public const string UnknownAction = "unknown_action";
    /// <summary>A step is given something its action doesn't take.</summary>
    public const string UnknownArgument = "unknown_argument";
    /// <summary>A step isn't given something its action needs.</summary>
    public const string MissingArgument = "missing_argument";
    /// <summary>Something a step is given is of the wrong sort, empty, too long, or holds a control character.</summary>
    public const string InvalidArgument = "invalid_argument";
    /// <summary>A time a step may take is not a whole number of seconds within the scenario's own.</summary>
    public const string InvalidDuration = "invalid_duration";
    /// <summary>A step expects something its driver can't look at.</summary>
    public const string UnknownExpectation = "unknown_expectation";
    /// <summary>What a step expects is not written as that expectation is: a status that is none, a list with no order said, two ways of comparing at once.</summary>
    public const string InvalidExpectation = "invalid_expectation";
    /// <summary>A path is not written as one: it doesn't begin with "/", is too long, has a space, a "#" or a character that isn't ASCII in it, or is percent-encoded wrongly.</summary>
    public const string InvalidPath = "invalid_path";
    /// <summary>A path leads out of what it is given to: a backslash, a "." or ".." part, a control character, or any of those percent-encoded.</summary>
    public const string PathEscapes = "path_escapes";
    /// <summary>An address of somewhere else: a scheme and a host, or "//host".</summary>
    public const string ExternalUrl = "external_url";
    /// <summary>Something that would be run as a script: "javascript:" and its like, "script:" anywhere in a path, a property that holds code.</summary>
    public const string Script = "script";
    /// <summary>Something an inspector would evaluate: a selector, an XPath, an expression.</summary>
    public const string InspectorExpression = "inspector_expression";
    /// <summary>A command line, a shell or a program named by the scenario.</summary>
    public const string Shell = "shell";
    /// <summary>A query for a database.</summary>
    public const string Sql = "sql";
    /// <summary>Something to be filled in later that nothing declared: "{{…}}", "${…}", "$(…)", "%NAME%", or "{name}" where no earlier step captured that name.</summary>
    public const string UndeclaredSubstitution = "undeclared_substitution";

    // ---- what the trusted profiles say ----
    /// <summary>The place is inside the repository or a worktree, or one of them is inside it.</summary>
    public const string Misplaced = "misplaced";
    public const string UnknownProfile = "unknown_profile", UnknownFixture = "unknown_fixture";
    /// <summary>The profile, driver or fixture is known, and not in the version the scenario says.</summary>
    public const string UnknownVersion = "unknown_version";
    /// <summary>The profile doesn't start the application for that driver.</summary>
    public const string DriverNotOffered = "driver_not_offered";
    /// <summary>The profile can't be started from that fixture.</summary>
    public const string FixtureNotOffered = "fixture_not_offered";
    /// <summary>The scenario names its resources and leaves out one its profile or driver needs to itself.</summary>
    public const string ResourceMissing = "resource_missing";
    /// <summary>What is started is not an executable said by a bare name, a full path or a path inside the copy.</summary>
    public const string LaunchTarget = "launch_target";
    /// <summary>The scenario doesn't say which versions it runs with, so nothing says what would be started.</summary>
    public const string NotPinned = "not_pinned";
    /// <summary>The host didn't give a value for something a profile's command leaves to it.</summary>
    public const string UnresolvedPlaceholder = "unresolved_placeholder";
    /// <summary>What is kept is no longer what was kept: a file changed, went, or doesn't come to its digest.</summary>
    public const string ChangedSinceKept = "changed_since_kept";
    /// <summary>The profile, driver or fixture a scenario was approved with is not what the trusted store holds under that version now.</summary>
    public const string EnvironmentChanged = "environment_changed";
    public const string Unreadable = "unreadable";

    // ---- changing what is approved ----
    /// <summary>Whoever asked may not do that: a writer accepting a change, anyone but the owner or a test designer approving.</summary>
    public const string NotAllowed = "not_allowed";
    /// <summary>Whoever proposed a change is asked to approve it.</summary>
    public const string SameReviewer = "same_reviewer";
    public const string ReasonRequired = "reason_required";
    /// <summary>The change was written against a version that is no longer the approved one.</summary>
    public const string StaleEditor = "stale_editor";
    /// <summary>The version is not the one after the approved one.</summary>
    public const string StaleVersion = "stale_version";
    /// <summary>The approval is of other content than what it is given for.</summary>
    public const string ApprovalMismatch = "approval_mismatch";
    public const string UnknownProposal = "unknown_proposal", UnknownScenario = "unknown_scenario", UnknownExample = "unknown_example";
    /// <summary>The name is another scenario's but for its capitals, or is in the other collection already.</summary>
    public const string NameCollision = "name_collision";
    /// <summary>The collection is not one this reader is given.</summary>
    public const string Withheld = "withheld";
    /// <summary>That version is there already. Nothing kept is written over.</summary>
    public const string AlreadyThere = "already_there";
    public const string Busy = "busy", TooMany = "too_many";
}

/// <summary>A refusal: the code (an <see cref="AppRefused"/> or a <see cref="FactProblem"/>) and why, in words.</summary>
internal sealed record AppRefusal(string Code, string Why);

/// <summary>What was asked for, or the code it was refused under and why in words. Never both.</summary>
internal sealed record AppOutcome<T>(T? Value, string? Code = null, string? Why = null) where T : class
{
    public static AppOutcome<T> No(string code, string why) => new(null, code, why);
    public static AppOutcome<T> No(AppRefusal refusal) => new(null, refusal.Code, refusal.Why);
}

/// <summary>The drivers scenarios are written for. Each drives one kind of thing (<see cref="AppKind"/>), and none stands in for another.</summary>
internal static class AppDriverName
{
    public const string Http = "http", Browser = "browser", Desktop = "desktop";
}

/// <summary>What sort of thing an action is given.</summary>
internal static class AppArgumentType
{
    /// <summary>A path within the application's own origin (<see cref="AppPaths"/>).</summary>
    public const string Path = "path";
    /// <summary>A JSON object or list, sent as it is written.</summary>
    public const string Json = "json";
    /// <summary>Some words, with no control character in them.</summary>
    public const string Text = "text";
    /// <summary>A name (letters, digits, and . _ - between them): a test id, an automation id.</summary>
    public const string Name = "name";
    /// <summary>One of <see cref="AppActions.ClickRoles"/>.</summary>
    public const string Role = "role";
    /// <summary>One of <see cref="AppActions.Keys"/>.</summary>
    public const string Key = "key";
    /// <summary>A whole number of seconds, from 1 to the scenario's own.</summary>
    public const string Seconds = "seconds";
    /// <summary>An object of names, each with the field of the reply (<see cref="AppExpect.Field"/>) kept under it for later steps.</summary>
    public const string Captures = "captures";
}

/// <summary>One thing an action is given.</summary>
/// <param name="Type">An <see cref="AppArgumentType"/>.</param>
/// <param name="Max">The most characters of a text.</param>
internal sealed record AppArgument(string Name, string Type, bool Required = true, int Max = 0);

/// <summary>One thing a driver does.</summary>
/// <param name="Changes">Whether it may change what the application keeps. One that doesn't only looks, and may be done again; one that does is never done twice for one step.</param>
/// <param name="Either">Where the action is told what to act on in one of several ways: each list is one way, and exactly one of them is given, whole.</param>
internal sealed record AppAction(string Name, bool Changes, IReadOnlyList<AppArgument> Arguments, IReadOnlyList<IReadOnlyList<string>>? Either = null);

/// <summary>What sort of thing a step can expect.</summary>
internal static class AppExpectationType
{
    /// <summary>The reply's status: a whole number from 100 to 599.</summary>
    public const string Status = "status";
    /// <summary>Fields of the reply's JSON, each with what it has to be (<see cref="AppExpect"/>).</summary>
    public const string JsonFields = "jsonFields";
    /// <summary>Headers of the reply by name, each with the text it has to be.</summary>
    public const string Headers = "headers";
    /// <summary>Things on the page, each by role and name, by test id or by its text.</summary>
    public const string Targets = "targets";
    /// <summary>Controls by automation id, each with the text its value has to be.</summary>
    public const string Values = "values";
    /// <summary>Controls by automation id.</summary>
    public const string Names = "names";
}

/// <summary>One thing a driver can be asked to see.</summary>
/// <param name="Type">An <see cref="AppExpectationType"/>.</param>
/// <param name="Required">Whether every step of this driver that expects anything has to say it.</param>
internal sealed record AppExpectation(string Name, string Type, bool Required = false);

/// <summary>What one driver does and can be asked to see: all of it, and nothing else is taken.</summary>
internal sealed record AppDriverActions(string Driver, string Kind, IReadOnlyList<AppAction> Actions, IReadOnlyList<AppExpectation> Expectations);

/// <summary>One thing a scenario expects, as evidence has to name it (<see cref="AppAssertion.Step"/>, <see cref="AppAssertion.Id"/>) and with what it holds as expected.</summary>
internal sealed record AppExpected(string Step, string Id, string Expected);

/// <summary>The actions and assertions scenarios are made of, by driver. A shape only: nothing is held to anything yet.</summary>
internal static class AppActions
{
    public static readonly IReadOnlyList<AppDriverActions> Drivers = [];

    public static AppDriverActions? Of(string driver) => null;

    public static AppOutcome<AppSpec> Read(string? json) => AppOutcome<AppSpec>.No("not_there_yet", "Approved scenarios are not there yet.");

    public static AppRefusal Untaken(string where, string name, string otherwise) => new("not_there_yet", "Approved scenarios are not there yet.");

    public static string? Substitution(string text) => null;

    public static AppRefusal? Problem(AppSpec spec) => new("not_there_yet", "Approved scenarios are not there yet.");

    public static bool CaptureName(string? name) => false;

    public static IReadOnlyList<AppExpected> Expected(AppSpec spec) => [];
}

/// <summary>A path a scenario gives the HTTP driver or a browser. A shape only.</summary>
internal static class AppPaths
{
    public const int Max = 2000;

    public static AppRefusal? Problem(string path, IReadOnlySet<string>? captured = null, string what = "The path") => null;
}

/// <summary>How what was seen is compared with what a scenario expects. A shape only.</summary>
internal static class AppExpect
{
    public const string Exact = "exact", Any = "any";

    public static readonly IReadOnlyList<string> Types = [];

    public static bool FieldPath(string? path) => false;

    public static JsonElement? Field(JsonElement reply, string path) => null;

    public static bool Holds(JsonElement expected, JsonElement? actual, IReadOnlyDictionary<string, string>? captured = null) => false;
}
