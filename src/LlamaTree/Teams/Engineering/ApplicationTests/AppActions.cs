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
    /// <summary>Codes of what the review asks for, named here so that the tests of it compile; nothing answers with them yet.</summary>
    public const string CapturedValue = "captured_value", Weakens = "weakens", ApprovalPending = "approval_pending", UnapprovedForRun = "unapproved_for_run", NotAsRecorded = "not_as_recorded", NotThereYet = "not_there_yet";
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

/// <summary>
/// The actions and assertions scenarios are made of, by driver, and what holds a scenario to them. A step is only
/// ever one of these with what it is given checked by type: there is nothing here that takes a command line, a
/// script, a query, an address of somewhere else or an expression for an inspector, so no scenario can say one.
/// </summary>
/// <remarks>
/// <para>HTTP (<see cref="AppKind.Api"/>): <c>getJson</c> and <c>postJson</c>, each with a <c>path</c>; <c>postJson</c>
/// with the <c>body</c> it sends; either may <c>capture</c> fields of the reply under names. A step expects a
/// <c>status</c>, and may expect fields of the reply's <c>json</c> and <c>headers</c>.</para>
/// <para>Browser (<see cref="AppKind.Browser"/>): <c>navigate</c> to a path, <c>fill</c> a field found by its label (or
/// a test id), <c>click</c> something found by role and name (or a test id), <c>press</c> one of a closed list of
/// keys, <c>reload</c>, and <c>observe</c>, which only looks. A step expects things to be <c>visible</c> or
/// <c>absent</c>, each found by role and name, test id or text.</para>
/// <para>Desktop (<see cref="AppKind.Desktop"/>): <c>setValue</c>, <c>invoke</c> and <c>select</c>, each on a control
/// found by its automation id among those of the window LlamaTree started and owns (a scenario has no way to name
/// a window, a title, a process or a place on the screen), <c>reopen</c> and <c>observe</c>. A step expects
/// <c>values</c> of controls, and controls to be <c>visible</c> or <c>hidden</c>.</para>
/// <para>Every action may be given <c>timeoutSeconds</c> of its own, within the scenario's.</para>
/// </remarks>
internal static class AppActions
{
    /// <summary>What a click may be of.</summary>
    public static readonly IReadOnlyList<string> ClickRoles = ["button", "link", "checkbox", "radio", "tab", "menuitem", "option", "switch"];

    /// <summary>What may be looked for on a page by role.</summary>
    public static readonly IReadOnlyList<string> SeenRoles =
    [
        "alert", "button", "cell", "checkbox", "columnheader", "combobox", "dialog", "form", "heading", "img", "link", "list", "listitem", "main", "menuitem",
        "navigation", "option", "radio", "region", "row", "rowheader", "status", "switch", "tab", "table", "tabpanel", "textbox",
    ];

    /// <summary>The keys a scenario may press. Nothing else is typed but through <c>fill</c>.</summary>
    public static readonly IReadOnlyList<string> Keys =
        ["Enter", "Tab", "Escape", "Space", "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Backspace", "Delete", "Home", "End", "PageUp", "PageDown"];

    /// <summary>The longest label, name or text looked for, and the longest value typed.</summary>
    public const int MaxLabel = 200, MaxValue = 1000;
    /// <summary>The most things one step expects of one sort, the most a list may be said to hold, and the most parts a field's path has.</summary>
    public const int MaxTargets = 50, MaxCount = 10000, MaxFieldParts = 10;

    private static readonly AppArgument Timeout = new("timeoutSeconds", AppArgumentType.Seconds, Required: false);

    public static readonly IReadOnlyList<AppDriverActions> Drivers =
    [
        new(AppDriverName.Http, AppKind.Api,
        [
            new("getJson", false, [new("path", AppArgumentType.Path), new("capture", AppArgumentType.Captures, false), Timeout]),
            new("postJson", true, [new("path", AppArgumentType.Path), new("body", AppArgumentType.Json), new("capture", AppArgumentType.Captures, false), Timeout]),
        ],
        [new("status", AppExpectationType.Status, Required: true), new("json", AppExpectationType.JsonFields), new("headers", AppExpectationType.Headers)]),

        new(AppDriverName.Browser, AppKind.Browser,
        [
            new("navigate", false, [new("path", AppArgumentType.Path), Timeout]),
            new("fill", true, [new("label", AppArgumentType.Text, false, MaxLabel), new("testId", AppArgumentType.Name, false), new("value", AppArgumentType.Text, true, MaxValue), Timeout], [["label"], ["testId"]]),
            new("click", true, [new("role", AppArgumentType.Role, false), new("name", AppArgumentType.Text, false, MaxLabel), new("testId", AppArgumentType.Name, false), Timeout], [["role", "name"], ["testId"]]),
            new("press", true, [new("key", AppArgumentType.Key), Timeout]),
            new("reload", false, [Timeout]),
            new("observe", false, [Timeout]),
        ],
        [new("visible", AppExpectationType.Targets), new("absent", AppExpectationType.Targets)]),

        new(AppDriverName.Desktop, AppKind.Desktop,
        [
            new("setValue", true, [new("automationId", AppArgumentType.Name), new("value", AppArgumentType.Text, true, MaxValue), Timeout]),
            new("invoke", true, [new("automationId", AppArgumentType.Name), Timeout]),
            new("select", true, [new("automationId", AppArgumentType.Name), new("item", AppArgumentType.Text, true, MaxLabel), Timeout]),
            new("reopen", false, [Timeout]),
            new("observe", false, [Timeout]),
        ],
        [new("values", AppExpectationType.Values), new("visible", AppExpectationType.Names), new("hidden", AppExpectationType.Names)]),
    ];

    /// <summary>What the driver called <paramref name="driver"/> does; null when LlamaTree has no such driver.</summary>
    public static AppDriverActions? Of(string driver) => Drivers.FirstOrDefault(d => d.Driver == driver);

    /// <summary>
    /// The scenario written as <paramref name="json"/>, read strictly (<see cref="AppSpec.Read"/>: a newer version,
    /// a property twice, one this version doesn't have and a value left out are refused) and then held to its
    /// driver's actions (<see cref="Problem"/>); or the code it is refused under, and why.
    /// </summary>
    public static AppOutcome<AppSpec> Read(string? json)
    {
        var read = AppSpec.Read(json);
        if (read.Value is not { } spec) return AppOutcome<AppSpec>.No(read.Problem ?? FactProblem.Invalid, read.Why ?? "The scenario can't be read.");
        return Problem(spec) is { } refusal ? AppOutcome<AppSpec>.No(refusal) : new AppOutcome<AppSpec>(spec);
    }

    private static readonly Dictionary<string, string> Forbidden = new(StringComparer.OrdinalIgnoreCase)
    {
        ["selector"] = AppRefused.InspectorExpression, ["css"] = AppRefused.InspectorExpression, ["xpath"] = AppRefused.InspectorExpression, ["locator"] = AppRefused.InspectorExpression,
        ["eval"] = AppRefused.InspectorExpression, ["evaluate"] = AppRefused.InspectorExpression, ["expression"] = AppRefused.InspectorExpression,
        ["script"] = AppRefused.Script, ["javascript"] = AppRefused.Script, ["js"] = AppRefused.Script, ["code"] = AppRefused.Script, ["function"] = AppRefused.Script,
        ["sql"] = AppRefused.Sql, ["query"] = AppRefused.Sql, ["statement"] = AppRefused.Sql,
        ["command"] = AppRefused.Shell, ["commandLine"] = AppRefused.Shell, ["shell"] = AppRefused.Shell, ["exec"] = AppRefused.Shell, ["run"] = AppRefused.Shell, ["program"] = AppRefused.Shell,
        ["executable"] = AppRefused.Shell, ["args"] = AppRefused.Shell,
        ["url"] = AppRefused.ExternalUrl, ["href"] = AppRefused.ExternalUrl, ["origin"] = AppRefused.ExternalUrl, ["host"] = AppRefused.ExternalUrl, ["baseUrl"] = AppRefused.ExternalUrl,
    };

    /// <summary>
    /// The refusal for a property nothing here takes: under what it would have been, where its name says (a
    /// selector, a script, a query, a command, an address), and otherwise under <paramref name="otherwise"/>.
    /// </summary>
    public static AppRefusal Untaken(string where, string name, string otherwise)
    {
        var shown = name.Length > 80 ? name[..80] + "…" : name;
        return Forbidden.TryGetValue(name, out var code)
            ? new AppRefusal(code, $"{where}: \"{shown}\" is not something that is taken. Nothing is given a {What(code)} to run or to follow: only the typed actions of a driver, and what each is given.")
            : new AppRefusal(otherwise, $"{where}: \"{shown}\" is not part of it.");
    }

    private static string What(string code) => code switch
    {
        AppRefused.InspectorExpression => "selector or an expression for an inspector",
        AppRefused.Script => "script",
        AppRefused.Sql => "query for a database",
        AppRefused.Shell => "command line or a program",
        _ => "address of somewhere else",
    };

    private static readonly Regex Substituted = new(@"\{\{|\}\}|\$\{|\$\(|%[A-Za-z_][A-Za-z0-9_]*%", RegexOptions.CultureInvariant);

    /// <summary>The first thing in <paramref name="text"/> written to be filled in later ("{{", "${", "$(", "%NAME%"); null when there is none.</summary>
    public static string? Substitution(string text) => Substituted.Match(text) is { Success: true } m ? m.Value : null;

    private static AppRefusal Undeclared(string where, string found) =>
        new(AppRefused.UndeclaredSubstitution, $"{where} holds \"{found}\", which is written to be filled in later. Nothing fills it in: a scenario says what is sent and expected as it is, and only a name an earlier step captured stands for something, as one whole part of a path (\"/bookings/{{id}}\").");

    /// <summary>
    /// What keeps <paramref name="spec"/> from being a scenario its driver can be given, as a refusal; null when
    /// every step is an action of that driver, given what that action takes and nothing else, and expects only
    /// what that driver can see.
    /// </summary>
    public static AppRefusal? Problem(AppSpec spec)
    {
        if (spec.Problem is { } whole) return new AppRefusal(FactProblem.Invalid, whole);
        if (Of(spec.Driver) is not { } driver)
            return new AppRefusal(AppRefused.UnknownDriver, $"\"{spec.Driver}\" is not a driver LlamaTree has ({string.Join(", ", Drivers.Select(d => d.Driver))}). A scenario is driven by one of those, and by no program of its own.");
        if (spec.Kind != null && spec.Kind != driver.Kind)
            return new AppRefusal(AppRefused.KindMismatch, $"The scenario says it drives a {spec.Kind}, and the {driver.Driver} driver drives a {driver.Kind}: one never stands in for the other.");
        var captured = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in spec.Steps)
        {
            var where = $"Step \"{step.Id}\"";
            if (driver.Actions.FirstOrDefault(a => a.Name == step.Action) is not { } action)
            {
                var elsewhere = Drivers.Where(d => d != driver && d.Actions.Any(a => a.Name == step.Action)).Select(d => d.Driver).ToList();
                return new AppRefusal(AppRefused.UnknownAction, $"{where}: \"{step.Action}\" is not something the {driver.Driver} driver does ({string.Join(", ", driver.Actions.Select(a => a.Name))})."
                    + (elsewhere.Count > 0 ? $" The {string.Join(" and the ", elsewhere)} driver does, and this scenario is not driven by it." : ""));
            }
            var made = new List<string>();
            using (var given = JsonDocument.Parse(step.Arguments))
                if (Given(spec, where, action, given.RootElement, captured, made) is { } refused) return refused;
            if (step.Expect != null)
            {
                using var expect = JsonDocument.Parse(step.Expect);
                if (Expects(driver, where, expect.RootElement, captured) is { } refused) return refused;
            }
            foreach (var name in made) captured.Add(name);
        }
        return null;
    }

    // ---------------------------------------------------------------- what a step is given

    private static AppRefusal? Given(AppSpec spec, string where, AppAction action, JsonElement given, HashSet<string> captured, List<string> made)
    {
        foreach (var p in given.EnumerateObject())
        {
            if (action.Arguments.FirstOrDefault(a => a.Name == p.Name) is not { } argument)
                return Untaken($"{where} ({action.Name})", p.Name, AppRefused.UnknownArgument);
            var what = $"{where}: \"{p.Name}\"";
            var refused = argument.Type switch
            {
                AppArgumentType.Path => p.Value.ValueKind == JsonValueKind.String ? AppPaths.Problem(p.Value.GetString()!, captured, what) : new AppRefusal(AppRefused.InvalidArgument, $"{what} is not a text."),
                AppArgumentType.Json => Body(what, p.Value),
                AppArgumentType.Text => Text(what, p.Value, argument.Max, AppRefused.InvalidArgument),
                AppArgumentType.Name => Name(what, p.Value, AppRefused.InvalidArgument),
                AppArgumentType.Role => OneOf(what, p.Value, ClickRoles, "a role something is clicked by", AppRefused.InvalidArgument),
                AppArgumentType.Key => OneOf(what, p.Value, Keys, "a key a scenario may press", AppRefused.InvalidArgument),
                AppArgumentType.Seconds => Whole(p.Value) is { } seconds && seconds >= 1 && seconds <= spec.TimeoutSeconds ? null
                    : new AppRefusal(AppRefused.InvalidDuration, $"{what} is not a whole number of seconds from 1 to {spec.TimeoutSeconds}, which is what the whole scenario may take."),
                _ => Captures(what, p.Value, captured, made),
            };
            if (refused != null) return refused;
        }
        foreach (var argument in action.Arguments.Where(a => a.Required))
            if (!given.TryGetProperty(argument.Name, out _))
                return new AppRefusal(AppRefused.MissingArgument, $"{where}: {action.Name} needs \"{argument.Name}\", and it is not there.");
        if (action.Either is { } ways)
        {
            var whole = ways.Where(w => w.All(n => given.TryGetProperty(n, out _))).ToList();
            var said = ways.Where(w => w.Any(n => given.TryGetProperty(n, out _))).ToList();
            var how = string.Join(", or ", ways.Select(w => string.Join(" and ", w.Select(n => $"\"{n}\""))));
            if (whole.Count == 0) return new AppRefusal(AppRefused.MissingArgument, $"{where}: {action.Name} is told what to act on by {how}, and neither is there whole.");
            if (said.Count > 1) return new AppRefusal(AppRefused.InvalidArgument, $"{where}: {action.Name} is told what to act on in one way ({how}), not two: which of them is meant would be the driver's guess.");
        }
        return null;
    }

    private static int? Whole(JsonElement v) => v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) && d == decimal.Truncate(d) && d is >= int.MinValue and <= int.MaxValue ? (int)d : null;

    private static AppRefusal? Text(string what, JsonElement v, int max, string code, bool empty = false)
    {
        if (v.ValueKind != JsonValueKind.String) return new AppRefusal(code, $"{what} is not a text.");
        var s = v.GetString()!;
        if (!empty && string.IsNullOrWhiteSpace(s)) return new AppRefusal(code, $"{what} is empty.");
        if (s.Length > max) return new AppRefusal(code, $"{what} is longer than {max} characters.");
        if (s.Any(c => c < ' ' || c == 0x7f)) return new AppRefusal(code, $"{what} has a control character in it.");
        return Substitution(s) is { } found ? Undeclared(what, found) : null;
    }

    private static AppRefusal? Name(string what, JsonElement v, string code) =>
        v.ValueKind == JsonValueKind.String && FactRules.Name(v.GetString()) ? null : new AppRefusal(code, $"{what} is not a name (letters, digits, and . _ - between them).");

    private static AppRefusal? OneOf(string what, JsonElement v, IReadOnlyList<string> all, string a, string code) =>
        v.ValueKind == JsonValueKind.String && all.Contains(v.GetString()!) ? null : new AppRefusal(code, $"{what} is not {a} ({string.Join(", ", all)}).");

    /// <summary>What is sent: any JSON object or list, in which nothing is written to be filled in later.</summary>
    private static AppRefusal? Body(string what, JsonElement v)
    {
        if (v.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) return new AppRefusal(AppRefused.InvalidArgument, $"{what} is not a JSON object or list.");
        return Texts(v).Select(Substitution).FirstOrDefault(f => f != null) is { } found ? Undeclared(what, found) : null;
    }

    private static IEnumerable<string> Texts(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => [v.GetString()!],
        JsonValueKind.Array => v.EnumerateArray().SelectMany(Texts),
        JsonValueKind.Object => v.EnumerateObject().SelectMany(p => Texts(p.Value).Prepend(p.Name)),
        _ => [],
    };

    /// <summary>A name a value is kept under for later steps: a letter, then letters, digits and "_", at most 50.</summary>
    public static bool CaptureName(string? name) => name is { Length: > 0 and <= 50 } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static AppRefusal? Captures(string what, JsonElement v, HashSet<string> captured, List<string> made)
    {
        if (v.ValueKind != JsonValueKind.Object || !v.EnumerateObject().Any()) return new AppRefusal(AppRefused.InvalidArgument, $"{what} is not an object of names, each with the field of the reply that is kept under it.");
        foreach (var p in v.EnumerateObject())
        {
            if (!CaptureName(p.Name)) return new AppRefusal(AppRefused.InvalidArgument, $"{what}: \"{(p.Name.Length > 80 ? p.Name[..80] + "…" : p.Name)}\" is not a name a value is kept under (a letter, then letters, digits and _).");
            if (captured.Contains(p.Name) || made.Contains(p.Name)) return new AppRefusal(AppRefused.InvalidArgument, $"{what}: \"{p.Name}\" is kept by an earlier step already. A name stands for one value in a scenario.");
            if (p.Value.ValueKind != JsonValueKind.String || !AppExpect.FieldPath(p.Value.GetString())) return new AppRefusal(AppRefused.InvalidArgument, $"{what}: what is kept under \"{p.Name}\" is said as a field of the reply (\"id\", \"booking.id\").");
            made.Add(p.Name);
        }
        return null;
    }

    // ---------------------------------------------------------------- what a step expects

    private static AppRefusal? Expects(AppDriverActions driver, string where, JsonElement expect, HashSet<string> captured)
    {
        foreach (var p in expect.EnumerateObject())
        {
            if (driver.Expectations.FirstOrDefault(e => e.Name == p.Name) is not { } expectation)
                return Untaken($"{where}: what it expects", p.Name, AppRefused.UnknownExpectation);
            var what = $"{where}: the expected \"{p.Name}\"";
            var refused = expectation.Type switch
            {
                AppExpectationType.Status => Whole(p.Value) is >= 100 and <= 599 ? null : new AppRefusal(AppRefused.InvalidExpectation, $"{what} is not a status (a whole number from 100 to 599)."),
                AppExpectationType.JsonFields => Fields(what, p.Value, captured),
                AppExpectationType.Headers => Headers(what, p.Value),
                AppExpectationType.Targets => Targets(what, p.Value, counted: p.Name == "visible"),
                AppExpectationType.Values => Values(what, p.Value),
                _ => Names(what, p.Value),
            };
            if (refused != null) return refused;
        }
        if (!expect.EnumerateObject().Any()) return null;
        foreach (var required in driver.Expectations.Where(e => e.Required))
            if (!expect.TryGetProperty(required.Name, out _))
                return new AppRefusal(AppRefused.InvalidExpectation, $"{where}: a step of the {driver.Driver} driver that expects anything says the \"{required.Name}\" it expects. A reply that merely reads as JSON, or merely arrived, shows nothing.");
        return null;
    }

    private static AppRefusal No(string what, string why) => new(AppRefused.InvalidExpectation, $"{what} {why}");

    private static bool Scalar(JsonElement v) => v.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null;

    private static AppRefusal? Literal(string what, JsonElement v) =>
        !Scalar(v) ? No(what, "is not a text, a number, true, false or null.")
        : v.ValueKind == JsonValueKind.String && Substitution(v.GetString()!) is { } found ? Undeclared(what, found) : null;

    private static AppRefusal? Fields(string what, JsonElement v, HashSet<string> captured)
    {
        if (v.ValueKind != JsonValueKind.Object || !v.EnumerateObject().Any()) return No(what, "is not an object of fields, each with what it has to be.");
        foreach (var p in v.EnumerateObject())
        {
            var field = $"{what} field \"{(p.Name.Length > 80 ? p.Name[..80] + "…" : p.Name)}\"";
            if (!AppExpect.FieldPath(p.Name)) return No(field, $"is not a field of the reply: names of letters, digits, _ and -, with a point between one inside another, at most {MaxFieldParts} deep.");
            var refused = p.Value.ValueKind switch
            {
                JsonValueKind.Array => No(field, "is given a list. A list is expected by its \"items\" with the \"order\" said (\"exact\" or \"any\"), so that nothing is left to how a driver compares lists."),
                JsonValueKind.Object => Matcher(field, p.Value, captured),
                _ => Literal(field, p.Value),
            };
            if (refused != null) return refused;
        }
        return null;
    }

    private static readonly string[] Ways = ["absent", "equals", "captured", "items", "type"];

    private static AppRefusal? Matcher(string field, JsonElement m, HashSet<string> captured)
    {
        foreach (var p in m.EnumerateObject())
            if (!Ways.Contains(p.Name) && p.Name is not ("order" or "count" or "where")) return Untaken(field, p.Name, AppRefused.UnknownExpectation);
        var ways = Ways.Where(w => m.TryGetProperty(w, out _)).ToList();
        if (ways.Count != 1) return No(field, $"is compared in exactly one way ({string.Join(", ", Ways)}), and {(ways.Count == 0 ? "none" : "more than one")} is said.");
        bool Has(string name) => m.TryGetProperty(name, out _);
        var way = m.GetProperty(ways[0]);
        switch (ways[0])
        {
            case "absent":
                if (way.ValueKind != JsonValueKind.True || Has("order") || Has("count") || Has("where")) return No(field, "is expected not to be there by \"absent\": true, and nothing else.");
                return null;
            case "equals":
                if (Has("order") || Has("count") || Has("where")) return No(field, "is expected to equal one value, and nothing else is said with that.");
                return Literal(field, way);
            case "captured":
                if (Has("order") || Has("count") || Has("where")) return No(field, "is expected to be a captured value, and nothing else is said with that.");
                return Captured(field, way, captured);
            case "items":
                if (way.ValueKind != JsonValueKind.Array || way.GetArrayLength() > MaxCount) return No(field, "has \"items\" that are not a list.");
                if (!m.TryGetProperty("order", out var order) || order.ValueKind != JsonValueKind.String || order.GetString() is not (AppExpect.Exact or AppExpect.Any))
                    return No(field, "is a list expected by its items, and doesn't say their \"order\": \"exact\" (the same items in the same places) or \"any\" (the same items, each as often, in whatever order).");
                if (Has("count") || Has("where")) return No(field, "is expected by its items, which says how many there are already.");
                return way.EnumerateArray().Select(i => Literal(field + " item", i)).FirstOrDefault(r => r != null);
            default:
                if (way.ValueKind != JsonValueKind.String || !AppExpect.Types.Contains(way.GetString()!)) return No(field, $"has a \"type\" that is not one JSON has ({string.Join(", ", AppExpect.Types)}).");
                if (Has("order")) return No(field, "says an \"order\" with no \"items\".");
                if (Has("where") && !Has("count")) return No(field, "says which items are meant (\"where\") and not how many of them there have to be (\"count\").");
                if ((Has("count") || Has("where")) && way.GetString() != "array") return No(field, "says a \"count\", which only a list has.");
                if (Has("count") && Whole(m.GetProperty("count")) is not (>= 0 and <= MaxCount)) return No(field, $"has a \"count\" that is not a whole number from 0 to {MaxCount}.");
                if (m.TryGetProperty("where", out var filter))
                {
                    if (filter.ValueKind != JsonValueKind.Object || !filter.EnumerateObject().Any()) return No(field, "has a \"where\" that is not an object of fields of an item, each with the value it has to be.");
                    foreach (var f in filter.EnumerateObject())
                    {
                        if (!AppExpect.FieldPath(f.Name)) return No(field, "has a \"where\" that names something that is not a field.");
                        var refused = f.Value.ValueKind != JsonValueKind.Object ? Literal(field + " where", f.Value)
                            : f.Value.EnumerateObject().Count() == 1 && f.Value.TryGetProperty("captured", out var name) ? Captured(field + " where", name, captured)
                            : No(field, "has a \"where\" whose fields are each compared with one value, or with one captured (\"captured\").");
                        if (refused != null) return refused;
                    }
                }
                return null;
        }
    }

    private static AppRefusal? Captured(string what, JsonElement name, HashSet<string> captured) =>
        name.ValueKind == JsonValueKind.String && captured.Contains(name.GetString()!) ? null
        : new AppRefusal(AppRefused.UndeclaredSubstitution, $"{what} is compared with something captured that no earlier step captured. A name stands for a value only once a step before this one has kept it (\"capture\").");

    private static AppRefusal? Headers(string what, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object || !v.EnumerateObject().Any()) return No(what, "is not an object of header names, each with the text it has to be.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in v.EnumerateObject())
        {
            if (p.Name.Length is 0 or > 100 || !char.IsAsciiLetter(p.Name[0]) || !p.Name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return No(what, "names a header that is not one (letters, digits and -).");
            if (!seen.Add(p.Name)) return No(what, $"names the header {p.Name} twice: a header's name is the same in capitals or not.");
            if (Text($"{what} header {p.Name}", p.Value, MaxValue, AppRefused.InvalidExpectation) is { } refused) return refused;
        }
        return null;
    }

    private static AppRefusal? Targets(string what, JsonElement v, bool counted)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() is 0 or > MaxTargets) return No(what, $"is not a list of 1 to {MaxTargets} things on the page.");
        var n = 0;
        foreach (var t in v.EnumerateArray())
        {
            var target = $"{what} at {++n}";
            if (t.ValueKind != JsonValueKind.Object) return No(target, "is not an object that says what is looked for (a role and its name, a test id, a text).");
            foreach (var p in t.EnumerateObject())
            {
                var refused = p.Name switch
                {
                    "role" => OneOf($"{target}: \"role\"", p.Value, SeenRoles, "a role something is found on a page by", AppRefused.InvalidExpectation),
                    "name" or "text" or "contains" => Text($"{target}: \"{p.Name}\"", p.Value, p.Name == "name" ? MaxLabel : MaxValue, AppRefused.InvalidExpectation),
                    "testId" => Name($"{target}: \"testId\"", p.Value, AppRefused.InvalidExpectation),
                    "count" when counted => Whole(p.Value) is >= 0 and <= MaxCount ? null : No(target, $"has a \"count\" that is not a whole number from 0 to {MaxCount}."),
                    _ => Untaken(target, p.Name, AppRefused.UnknownExpectation),
                };
                if (refused != null) return refused;
            }
            bool Has(string name) => t.TryGetProperty(name, out _);
            if (!Has("role") && !Has("testId") && !Has("text") && !Has("contains")) return No(target, "says nothing to find it by: a role (and its name), a test id, or its text.");
            if (Has("name") && !Has("role")) return No(target, "says a name and no role: something is found by its role and the name it has under that role.");
            if (Has("text") && Has("contains")) return No(target, "says both the whole text and a part of it: one of the two.");
        }
        return null;
    }

    private static AppRefusal? Values(string what, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object || !v.EnumerateObject().Any() || v.EnumerateObject().Count() > MaxTargets) return No(what, $"is not an object of 1 to {MaxTargets} automation ids, each with the text its value has to be.");
        foreach (var p in v.EnumerateObject())
        {
            if (!FactRules.Name(p.Name)) return No(what, "names a control by something that is not an automation id (a name: letters, digits, and . _ - between them).");
            if (Text($"{what} of {p.Name}", p.Value, MaxValue, AppRefused.InvalidExpectation, empty: true) is { } refused) return refused;
        }
        return null;
    }

    private static AppRefusal? Names(string what, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() is 0 or > MaxTargets) return No(what, $"is not a list of 1 to {MaxTargets} automation ids.");
        var ids = v.EnumerateArray().Select(i => i.ValueKind == JsonValueKind.String ? i.GetString() : null).ToList();
        if (ids.Any(i => !FactRules.Name(i))) return No(what, "names a control by something that is not an automation id (a name: letters, digits, and . _ - between them).");
        return FactRules.Twice(ids!, i => i!) is { } twice ? No(what, $"names {twice} twice.") : null;
    }

    // ---------------------------------------------------------------- what evidence has to name

    /// <summary>
    /// Everything <paramref name="spec"/> expects, in the order a driver comes to it, each under the name evidence
    /// has to report it by exactly once: for HTTP "status", "header.NAME" (in lower case) and "json.FIELD", and
    /// "capture.NAME" for each value a step keeps (held when the field is there as a text or a number); for a
    /// browser "visible.N" and "absent.N", counted from 1 as written; for a desktop "value.ID", "visible.ID" and
    /// "hidden.ID". Empty for a scenario its driver can't be given.
    /// </summary>
    public static IReadOnlyList<AppExpected> Expected(AppSpec spec)
    {
        var all = new List<AppExpected>();
        if (Problem(spec) != null) return all;
        foreach (var step in spec.Steps)
        {
            using (var given = JsonDocument.Parse(step.Arguments))
                if (given.RootElement.TryGetProperty("capture", out var capture))
                    foreach (var c in capture.EnumerateObject()) all.Add(new AppExpected(step.Id, "capture." + c.Name, Canonical.Text(new System.Text.Json.Nodes.JsonObject { ["field"] = c.Value.GetString() })));
            if (step.Expect == null) continue;
            using var expect = JsonDocument.Parse(step.Expect);
            var e = expect.RootElement;
            if (spec.Driver == AppDriverName.Http)
            {
                if (e.TryGetProperty("status", out var status)) all.Add(new AppExpected(step.Id, "status", Canonical.Text(status)));
                if (e.TryGetProperty("headers", out var headers))
                    foreach (var h in headers.EnumerateObject().OrderBy(h => h.Name.ToLowerInvariant(), StringComparer.Ordinal)) all.Add(new AppExpected(step.Id, "header." + h.Name.ToLowerInvariant(), Canonical.Text(h.Value)));
                if (e.TryGetProperty("json", out var json))
                    foreach (var f in json.EnumerateObject()) all.Add(new AppExpected(step.Id, "json." + f.Name, Canonical.Text(f.Value)));
            }
            else if (spec.Driver == AppDriverName.Browser)
            {
                foreach (var list in new[] { "visible", "absent" })
                    if (e.TryGetProperty(list, out var targets))
                        all.AddRange(targets.EnumerateArray().Select((t, i) => new AppExpected(step.Id, $"{list}.{(i + 1).ToString(CultureInfo.InvariantCulture)}", Canonical.Text(t))));
            }
            else
            {
                if (e.TryGetProperty("values", out var values))
                    foreach (var v in values.EnumerateObject()) all.Add(new AppExpected(step.Id, "value." + v.Name, Canonical.Text(v.Value)));
                foreach (var list in new[] { "visible", "hidden" })
                    if (e.TryGetProperty(list, out var ids))
                        all.AddRange(ids.EnumerateArray().Select(i => new AppExpected(step.Id, $"{list}.{i.GetString()}", "true")));
            }
        }
        return all;
    }
}

/// <summary>
/// A path a scenario gives the HTTP driver or a browser: within the origin the application under test was started
/// on, which the host binds (for the booking sample <c>http://127.0.0.1:PORT</c>) and no scenario names. A path
/// begins with one "/", is ASCII with anything else percent-encoded, may have a query, and is refused when it could
/// be read as leading anywhere else, as written or once what is percent-encoded in it is read (twice over, for
/// what is encoded twice): an address with a scheme, "//host", a backslash, a "." or ".." part, a control
/// character, an encoded "/" or "\", "script:" anywhere, and anything written to be filled in later. A part that is
/// exactly "{name}" stands for the value an earlier step captured under that name, and is the only thing filled in.
/// </summary>
/// <summary>A shape only: text is given back as it is.</summary>
internal static class AppText
{
    public static string Shown(string? text, int max = 2000) => text ?? "";
}

internal static class AppPaths
{
    /// <summary>Shapes only: nothing fills a captured value in yet.</summary>
    public const int MaxRounds = 8, MaxCaptured = 200;
    public static AppOutcome<Uri> Target(Uri origin, string path, IReadOnlyDictionary<string, string>? captured = null) => AppOutcome<Uri>.No(AppRefused.NotThereYet, "Nothing fills a captured value into a path yet.");

    /// <summary>The longest path.</summary>
    public const int Max = 2000;

    private static readonly Regex Scheme = new(@"^[A-Za-z][A-Za-z0-9+.\-]*:", RegexOptions.CultureInvariant);
    private static readonly Regex Marks = new(@"\{\{|\}\}|\$\{|\$\(", RegexOptions.CultureInvariant);
    private static readonly Regex Unencoded = new(@"%(?![0-9A-Fa-f]{2})", RegexOptions.CultureInvariant);
    private static readonly Regex Named = new(@"%[A-Za-z_][A-Za-z0-9_]*%", RegexOptions.CultureInvariant);
    private static readonly UTF8Encoding Strict = new(false, true);

    /// <summary>Why <paramref name="path"/> is not one a driver is given, as a refusal; null when it is. <paramref name="captured"/>: the names earlier steps captured (none when null).</summary>
    public static AppRefusal? Problem(string path, IReadOnlySet<string>? captured = null, string what = "The path")
    {
        AppRefusal No(string code, string why) => new(code, $"{what} {why}");
        if (path.Length is 0 or > Max) return No(AppRefused.InvalidPath, $"is empty or longer than {Max} characters.");
        if (path.Any(c => c < ' ' || c == 0x7f)) return No(AppRefused.PathEscapes, "has a control character in it.");
        if (path.Contains("script:", StringComparison.OrdinalIgnoreCase)) return No(AppRefused.Script, "holds \"script:\". Nothing a scenario says is run as a script, in a page or anywhere else.");
        if (Scheme.IsMatch(path)) return path.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? No(AppRefused.Script, "is a \"data:\" address, which a page would run.")
            : No(AppRefused.ExternalUrl, "is an address with a scheme. A scenario says a path only, within the origin the application was started on: where that is, is the host's to say.");
        if (path.StartsWith("//", StringComparison.Ordinal) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith(@"/\", StringComparison.Ordinal) || path.StartsWith(@"\/", StringComparison.Ordinal))
            return No(AppRefused.ExternalUrl, "begins as the name of another host would (\"//host\").");
        if (path.Contains('\\')) return No(AppRefused.PathEscapes, "has a backslash in it, which some servers and browsers read as \"/\".");
        if (path[0] != '/') return No(AppRefused.InvalidPath, "doesn't begin with \"/\": it is said from the top of the application's own origin.");
        if (path.Contains('#')) return No(AppRefused.InvalidPath, "has a \"#\" in it: what follows one is never sent.");
        if (path.Any(c => c == ' ' || c > 0x7e)) return No(AppRefused.InvalidPath, "has a space or a character that isn't ASCII in it: those are written percent-encoded.");
        if (Marks.Match(path) is { Success: true } found) return Undeclared(what, found.Value);
        if (path.Contains("%7b", StringComparison.OrdinalIgnoreCase) || path.Contains("%7d", StringComparison.OrdinalIgnoreCase)) return Undeclared(what, "an encoded brace");
        // What stands for a captured value is one whole part of the path, and nothing else has a brace in it.
        var query = path.IndexOf('?');
        foreach (var part in (query < 0 ? path : path[..query]).Split('/'))
        {
            if (part.Length > 2 && part[0] == '{' && part[^1] == '}' && AppActions.CaptureName(part[1..^1]))
            {
                if (captured == null || !captured.Contains(part[1..^1])) return Undeclared(what, part);
            }
            else if (part.Contains('{') || part.Contains('}')) return Undeclared(what, part.Length > 80 ? part[..80] + "…" : part);
        }
        if (query >= 0 && (path[query..].Contains('{') || path[query..].Contains('}'))) return Undeclared(what, "a brace in the query");
        if (Shape(path, false) is { } raw) return No(raw.Code, raw.Why);
        // What is percent-encoded is read, and read again: a path that only leads elsewhere once decoded leads elsewhere.
        var form = path;
        for (var round = 0; round < 3 && form.Contains('%'); round++)
        {
            if (form.Contains("%2f", StringComparison.OrdinalIgnoreCase) || form.Contains("%5c", StringComparison.OrdinalIgnoreCase))
                return No(AppRefused.PathEscapes, "has an encoded \"/\" or \"\\\" in it, which is one part of a path to some readers and two to others.");
            if (Unencoded.IsMatch(form))
            {
                // A "%" that begins no encoded character: by now it is a plain one, unless the path was written so, and then it may be a name to be filled in.
                if (round > 0) break;
                return Named.Match(path) is { Success: true } named ? Undeclared(what, named.Value) : No(AppRefused.InvalidPath, "is not percent-encoded as a path is (\"%\" and two hexadecimal digits).");
            }
            if (Decoded(form) is not { } decoded) return No(AppRefused.InvalidPath, "has something percent-encoded in it that is not UTF-8.");
            if (Shape(decoded, true) is { } inside) return No(inside.Code, inside.Why);
            if (Marks.Match(decoded) is { Success: true } hidden) return Undeclared(what, hidden.Value);
            if (decoded.Contains('{') && !path.Contains('{') || decoded.Contains('}') && !path.Contains('}')) return Undeclared(what, "an encoded brace");
            form = decoded;
        }
        return null;
    }

    private static AppRefusal Undeclared(string what, string found) =>
        new(AppRefused.UndeclaredSubstitution, $"{what} holds \"{found}\", which is written to be filled in later. Only a name an earlier step captured stands for something, as one whole part of a path (\"/bookings/{{id}}\").");

    /// <summary>What a path may not be, as written or (<paramref name="read"/>) once what is percent-encoded in it is read.</summary>
    private static (string Code, string Why)? Shape(string form, bool read)
    {
        var once = read ? ", once what is percent-encoded in it is read" : "";
        if (form.Any(c => c < ' ' || c == 0x7f)) return (AppRefused.PathEscapes, $"has a control character in it{once}.");
        if (form.Contains('\\')) return (AppRefused.PathEscapes, $"has a backslash in it{once}.");
        if (form.Contains("script:", StringComparison.OrdinalIgnoreCase)) return (AppRefused.Script, $"holds \"script:\"{once}.");
        if (form.StartsWith("//", StringComparison.Ordinal) || form.Contains("://", StringComparison.Ordinal)) return (AppRefused.ExternalUrl, $"reads as an address of another host{once}.");
        var query = form.IndexOf('?');
        if ((query < 0 ? form : form[..query]).Split('/').Any(p => p is "." or "..")) return (AppRefused.PathEscapes, $"has a \".\" or \"..\" part{once}: it would leave the place it names.");
        // A letter or digit of any writing is a name; anything else beyond ASCII (a full-width point or slash) is taken by some readers for the ASCII one.
        if (form.Any(c => c > 0x7e && !char.IsLetterOrDigit(c) && char.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)))
            return (AppRefused.PathEscapes, $"has a character that is neither ASCII nor a letter or digit{once}, which some readers take for a point or a slash.");
        return null;
    }

    /// <summary><paramref name="text"/> with what is percent-encoded in it read as UTF-8; null when something in it is not encoded as that.</summary>
    private static string? Decoded(string text)
    {
        var read = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length;)
        {
            if (text[i] != '%')
            {
                read.Append(text[i++]);
                continue;
            }
            var bytes = new List<byte>();
            for (; i < text.Length && text[i] == '%'; i += 3)
            {
                if (i + 2 >= text.Length || !char.IsAsciiHexDigit(text[i + 1]) || !char.IsAsciiHexDigit(text[i + 2])) return null;
                bytes.Add(byte.Parse(text.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            }
            try { read.Append(Strict.GetString([.. bytes])); }
            catch (ArgumentException) { return null; }
        }
        return read.ToString();
    }
}

/// <summary>
/// How what was seen is compared with what a scenario expects of a field of JSON, said once so that no driver and
/// no judge compares in a way of its own.
/// <list type="bullet">
/// <item>A field is named from the top of the reply, a point between one object and the one inside it ("booking.id").</item>
/// <item>Missing is not null. A field that isn't there holds only <c>{"absent": true}</c>; a field that is there
/// as null holds <c>null</c> and <c>{"type": "null"}</c>, and is not absent.</item>
/// <item>A value written plainly (a text, a number, true, false, null) is expected exactly, and its sort is part of
/// it: the text "1" is not the number 1, and true is not "true".</item>
/// <item>Texts are compared character for character: nothing is trimmed and capitals count.</item>
/// <item>Numbers are compared by their digits in the canonical form (<see cref="Canonical.Number(string)"/>), never
/// through a rounded form: 1, 1.0 and 1e0 are the same number, 0.1 and 0.10000000000000001 are not. A number that
/// can't be kept exactly (more than <see cref="Canonical.MaxDigits"/> digits) equals nothing.</item>
/// <item>A list is expected by <c>{"items": […], "order": "exact"}</c> (the same values in the same places) or
/// <c>"order": "any"</c> (the same values, each as often, in whatever order); never by a list written plainly, so
/// the order always is said. Its length alone by <c>{"type": "array", "count": N}</c>, and how many of its items
/// have given fields by adding <c>"where"</c>.</item>
/// <item><c>{"type": T}</c> holds for any value of that sort: string, number, boolean, null, object, array.</item>
/// <item><c>{"captured": "name"}</c> holds for the value an earlier step kept under that name, compared as above.</item>
/// </list>
/// </summary>
internal static class AppExpect
{
    /// <summary>A shape only: the reader and the comparison still each have their own idea of a whole number.</summary>
    public static int? Whole(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : null;

    public const string Exact = "exact", Any = "any";

    public static readonly IReadOnlyList<string> Types = ["string", "number", "boolean", "null", "object", "array"];

    /// <summary>Whether <paramref name="path"/> names a field: names of letters, digits, "_" and "-", a point between one inside another.</summary>
    public static bool FieldPath(string? path) => path is { Length: > 0 and <= 400 } && path.Split('.') is { Length: <= AppActions.MaxFieldParts } parts
        && parts.All(p => p.Length is > 0 and <= 100 && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));

    /// <summary>The field of <paramref name="reply"/> at <paramref name="path"/>; null when it is not there (which a field that is there as null is not).</summary>
    public static JsonElement? Field(JsonElement reply, string path)
    {
        var at = reply;
        foreach (var part in path.Split('.'))
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(part, out at)) return null;
        return at;
    }

    /// <summary>The sort of JSON <paramref name="value"/> is, as a scenario names it.</summary>
    public static string TypeOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => "string", JsonValueKind.Number => "number", JsonValueKind.True or JsonValueKind.False => "boolean", JsonValueKind.Object => "object", JsonValueKind.Array => "array", _ => "null",
    };

    /// <summary>Whether two values written plainly are the same value. An object or a list is the same as nothing here.</summary>
    public static bool Same(JsonElement expected, JsonElement actual) => (expected.ValueKind, actual.ValueKind) switch
    {
        (JsonValueKind.String, JsonValueKind.String) => string.Equals(expected.GetString(), actual.GetString(), StringComparison.Ordinal),
        (JsonValueKind.Number, JsonValueKind.Number) => Canonical.Number(expected.GetRawText()) is { } number && number == Canonical.Number(actual.GetRawText()),
        (JsonValueKind.True, JsonValueKind.True) or (JsonValueKind.False, JsonValueKind.False) or (JsonValueKind.Null, JsonValueKind.Null) => true,
        _ => false,
    };

    /// <summary>
    /// Whether <paramref name="actual"/> (null for a field that isn't there) is what <paramref name="expected"/>
    /// says: a value written plainly, or one of the ways of comparing above. <paramref name="captured"/>: what
    /// earlier steps kept, each as JSON. Something expected in a way nothing here knows holds for nothing.
    /// </summary>
    public static bool Holds(JsonElement expected, JsonElement? actual, IReadOnlyDictionary<string, string>? captured = null)
    {
        if (expected.ValueKind == JsonValueKind.Array) return false;
        if (expected.ValueKind != JsonValueKind.Object) return actual is { } plain && Same(expected, plain);
        if (expected.TryGetProperty("absent", out var absent)) return absent.ValueKind == JsonValueKind.True && actual == null;
        if (actual is not { } seen) return false;
        if (expected.TryGetProperty("equals", out var equals)) return Same(equals, seen);
        if (expected.TryGetProperty("captured", out var name)) return Kept(name, captured, seen);
        if (expected.TryGetProperty("items", out var items))
        {
            if (seen.ValueKind != JsonValueKind.Array || items.ValueKind != JsonValueKind.Array || seen.GetArrayLength() != items.GetArrayLength() || !expected.TryGetProperty("order", out var order)) return false;
            var (want, have) = (items.EnumerateArray().ToList(), seen.EnumerateArray().ToList());
            if (order.ValueKind == JsonValueKind.String && order.GetString() == Exact) return want.Zip(have).All(p => Same(p.First, p.Second));
            if (order.ValueKind != JsonValueKind.String || order.GetString() != Any) return false;
            foreach (var w in want)
            {
                var at = have.FindIndex(h => Same(w, h));
                if (at < 0) return false;
                have.RemoveAt(at);
            }
            return true;
        }
        if (!expected.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || TypeOf(seen) != type.GetString()) return false;
        if (!expected.TryGetProperty("count", out var count)) return true;
        if (seen.ValueKind != JsonValueKind.Array || !count.TryGetInt32(out var n)) return false;
        if (!expected.TryGetProperty("where", out var where)) return seen.GetArrayLength() == n;
        return where.ValueKind == JsonValueKind.Object && seen.EnumerateArray().Count(item => where.EnumerateObject().All(f =>
            Field(item, f.Name) is { } field && (f.Value.ValueKind == JsonValueKind.Object ? f.Value.TryGetProperty("captured", out var kept) && Kept(kept, captured, field) : Same(f.Value, field)))) == n;
    }

    private static bool Kept(JsonElement name, IReadOnlyDictionary<string, string>? captured, JsonElement seen)
    {
        if (name.ValueKind != JsonValueKind.String || captured == null || !captured.TryGetValue(name.GetString()!, out var kept)) return false;
        try
        {
            using var value = JsonDocument.Parse(kept);
            return Same(value.RootElement, seen);
        }
        catch (JsonException) { return false; }
    }
}
