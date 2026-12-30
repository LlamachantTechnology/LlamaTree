using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// What the host itself fills into a trusted profile's command when it starts something: written "{name}" in the
/// executable or an argument. Nothing else is filled in, and nothing a scenario or the repository under test says is.
/// </summary>
internal static class AppPlaceholder
{
    /// <summary>The clean copy of the commit under test.</summary>
    public const string Copy = "copy";
    /// <summary>The folder the application keeps its data in for this one go.</summary>
    public const string Store = "store";
    /// <summary>The scenario's fixture, by name. Filled in from the scenario when the host says nothing else.</summary>
    public const string Fixture = "fixture";
    /// <summary>The port on this computer the host chose.</summary>
    public const string Port = "port";
    /// <summary>The id of this one go.</summary>
    public const string Invocation = "invocation";
    /// <summary>The file the application says in, privately, that it is ready and where it listens.</summary>
    public const string Ready = "ready";

    public static readonly IReadOnlyList<string> All = [Copy, Store, Fixture, Port, Invocation, Ready];
}

/// <summary>What has to be put away after a go, as a profile or a driver says it of itself: each is something the host does and then says whether it saw done (<see cref="AppCleanup"/>).</summary>
internal static class AppCleanupDuty
{
    public const string StopProcess = "stopProcess", RemoveStore = "removeStore", ReleasePort = "releasePort", CloseBrowserContext = "closeBrowserContext", CloseWindow = "closeWindow";

    public static readonly IReadOnlyList<string> All = [StopProcess, RemoveStore, ReleasePort, CloseBrowserContext, CloseWindow];
}

/// <summary>
/// Something that is started: one executable and its arguments, each argument one text. It is handed to the
/// system as that list and never as a line for a shell to take apart, so nothing in an argument is ever a second
/// command.
/// </summary>
internal sealed record AppCommand(string Executable, IReadOnlyList<string> Arguments)
{
    /// <summary>The longest executable or argument, and the most arguments.</summary>
    public const int MaxText = 1000, MaxArguments = 100;

    private static readonly string[] Shells = ["sh", "bash", "zsh", "dash", "ksh", "fish", "csh", "tcsh", "cmd", "powershell", "pwsh", "wscript", "cscript", "mshta", "osascript"];
    private static readonly string[] Scripts = [".cmd", ".bat", ".ps1", ".sh", ".vbs", ".js"];
    private static readonly Regex Placeholder = new(@"\{([^{}]*)\}", RegexOptions.CultureInvariant);

    /// <summary>
    /// What keeps this from being a command a trusted profile may hold, as a refusal; null when it is one. The
    /// executable is a program's bare name, a full path, or a path inside the copy ("{copy}/…"); it is no shell and
    /// no script for one, and holds nothing a shell would act on. Only the host's own placeholders are filled in.
    /// </summary>
    public AppRefusal? Problem(string what)
    {
        if (Executable.Length is 0 or > MaxText || string.IsNullOrWhiteSpace(Executable)) return new AppRefusal(AppRefused.LaunchTarget, $"{what} names no executable, or one longer than {MaxText} characters.");
        if (Arguments.Count > MaxArguments || Arguments.Any(a => a.Length > MaxText)) return new AppRefusal(AppRefused.LaunchTarget, $"{what} has more than {MaxArguments} arguments, or one longer than {MaxText} characters.");
        if (Arguments.Prepend(Executable).Any(t => t.Any(c => c < ' ' || c == 0x7f))) return new AppRefusal(AppRefused.LaunchTarget, $"{what} has a control character in it.");
        if (Executable.IndexOfAny(['|', '&', ';', '<', '>', '`', '"', '\'', '*', '?']) >= 0 || Executable.Contains("$(", StringComparison.Ordinal))
            return new AppRefusal(AppRefused.Shell, $"{what} names as its executable something a shell would act on. An executable is one program, and its arguments are said apart, each one text.");
        var rooted = Executable.StartsWith('/') || Executable.Length > 2 && char.IsAsciiLetter(Executable[0]) && Executable[1] == ':' && Executable[2] is '\\' or '/';
        var copied = Executable.StartsWith("{" + AppPlaceholder.Copy + "}/", StringComparison.Ordinal);
        if (!rooted && !copied && Executable.Any(char.IsWhiteSpace))
            return new AppRefusal(AppRefused.Shell, $"{what} gives a command line where the executable belongs (\"{Shown(Executable)}\"). Nothing here takes a line apart: the executable is one program, and each argument one text of its own.");
        var file = OriginPaths.NameOf(Executable).ToLowerInvariant();
        var name = file.EndsWith(".exe", StringComparison.Ordinal) ? file[..^4] : file;
        if (Shells.Contains(name) || Scripts.Any(s => file.EndsWith(s, StringComparison.Ordinal)))
            return new AppRefusal(AppRefused.Shell, $"{what} would start a shell or a script for one ({Shown(file)}), which runs whatever it is given. A profile names the program itself.");
        foreach (var text in Arguments.Prepend(Executable))
        {
            if (AppActions.Substitution(text) is { } found)
                return new AppRefusal(AppRefused.UndeclaredSubstitution, $"{what} holds \"{found}\", which is written to be filled in by a shell or a template. Only what the host itself gives is filled in ({string.Join(", ", AppPlaceholder.All.Select(p => "{" + p + "}"))}).");
            foreach (Match m in Placeholder.Matches(text))
                if (!AppPlaceholder.All.Contains(m.Groups[1].Value))
                    return new AppRefusal(AppRefused.UndeclaredSubstitution, $"{what} holds \"{Shown(m.Value)}\", which is not something the host fills in ({string.Join(", ", AppPlaceholder.All.Select(p => "{" + p + "}"))}).");
        }
        if (copied ? !FactRules.Path(Executable[("{" + AppPlaceholder.Copy + "}/").Length..]) || Executable.IndexOf('{', 1) >= 0
            : !rooted && (Executable.Contains('/') || Executable.Contains('\\') || Executable.Contains('{')))
            return new AppRefusal(AppRefused.LaunchTarget, $"{what} names its executable by a path that is neither full nor inside the copy (\"{Shown(Executable)}\"). It is a program's bare name, a full path, or {{copy}}/ and a path that stays inside the copy.");
        return null;
    }

    private static string Shown(string text) => text.Length > 80 ? text[..80] + "…" : text;

    /// <summary>
    /// This command with what the host gives filled in: each placeholder by its value, inside the one argument it
    /// stands in, which stays one argument whatever the value holds. Refused when a value is not given.
    /// </summary>
    public AppOutcome<AppCommand> With(IReadOnlyDictionary<string, string> values)
    {
        string? missing = null;
        string Fill(string text) => Placeholder.Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var value) && value.Length > 0 && !value.Any(c => c < ' ' || c == 0x7f) ? value : (missing ??= m.Value));
        var prefix = "{" + AppPlaceholder.Copy + "}/";
        var executable = Executable.StartsWith(prefix, StringComparison.Ordinal) && values.TryGetValue(AppPlaceholder.Copy, out var copy) && copy.Length > 0
            ? Path.Combine([copy, .. Executable[prefix.Length..].Split('/')]) : Fill(Executable);
        var filled = new AppCommand(executable, [.. Arguments.Select(Fill)]);
        return missing != null ? AppOutcome<AppCommand>.No(AppRefused.UnresolvedPlaceholder, $"The host gave no value for {missing}, or one with a control character in it. Nothing is started with a part of its command left open.")
            : new AppOutcome<AppCommand>(filled);
    }

    public JsonObject ToJson() => new() { ["executable"] = Executable, ["arguments"] = FactRules.Array(Arguments) };
}

/// <summary>A file kept beside the trusted profiles (a template, a seed), by its name there and the SHA-256 of its contents.</summary>
internal sealed record AppFileRef(string Name, string Digest);

/// <summary>
/// What is built and started for a scenario, as the owner approved it: never said by a scenario or by the
/// repository under test. One version of it is one content; a change is another version.
/// </summary>
/// <param name="Kind">An <see cref="AppKind"/>: what it starts.</param>
/// <param name="Drivers">The drivers it may be driven by, each of that kind.</param>
/// <param name="Build">What builds it in the copy; null when nothing has to be built.</param>
/// <param name="Launch">What starts it.</param>
/// <param name="Fixtures">The seeds it can be started from, by name.</param>
/// <param name="Resources">The named things it needs to itself while it runs. A set.</param>
/// <param name="Cleanup">What has to be put away after it, each an <see cref="AppCleanupDuty"/>. A set.</param>
/// <param name="Files">The files it refers to, kept beside it. A set, by name.</param>
internal sealed record AppProfile(string Id, int Version, string Kind, IReadOnlyList<string> Drivers, AppCommand? Build, AppCommand Launch, IReadOnlyList<string> Fixtures,
    IReadOnlyList<string> Resources, IReadOnlyList<string> Cleanup, IReadOnlyList<AppFileRef> Files)
{
    public const string Record = "appProfile";

    public JsonObject ToJson() => new()
    {
        ["id"] = Id, ["version"] = Version, ["kind"] = Kind, ["drivers"] = FactRules.Set(Drivers), ["build"] = Build?.ToJson(), ["launch"] = Launch.ToJson(),
        ["fixtures"] = FactRules.Set(Fixtures), ["resources"] = FactRules.Set(Resources), ["cleanup"] = FactRules.Set(Cleanup), ["files"] = AppTrusted.Files(Files),
    };

    /// <summary>A digest of all of it: another program, argument, fixture or file is another digest.</summary>
    public string Digest => Canonical.Digest(Record, ToJson());
}

/// <summary>One version of a driver as it is installed with LlamaTree: which it is, and the digest of its own build.</summary>
/// <param name="Build">The digest of the driver's own build.</param>
/// <param name="Resources">What it needs to itself while it runs (a desktop session, say). A set.</param>
internal sealed record AppDriverVersion(string Id, int Version, string Kind, string Build, IReadOnlyList<string> Resources, IReadOnlyList<string> Cleanup)
{
    public const string Record = "appDriver";

    public JsonObject ToJson() => new() { ["id"] = Id, ["version"] = Version, ["kind"] = Kind, ["build"] = Build, ["resources"] = FactRules.Set(Resources), ["cleanup"] = FactRules.Set(Cleanup) };

    public string Digest => Canonical.Digest(Record, ToJson());
}

/// <summary>One version of a seed an application is started from: its name, and the files that are its contents.</summary>
internal sealed record AppFixture(string Id, int Version, IReadOnlyList<AppFileRef> Files)
{
    public const string Record = "appFixture";

    public JsonObject ToJson() => new() { ["id"] = Id, ["version"] = Version, ["files"] = AppTrusted.Files(Files) };

    public string Digest => Canonical.Digest(Record, ToJson());
}

/// <summary>
/// A scenario with everything it runs with said by version, and what those versions are: what an approval is
/// given for, and what a go is of.
/// </summary>
/// <param name="Spec">The scenario with its kind, its three versions and its resources filled in. Not yet approved, unless it was read back from the store.</param>
/// <param name="Environment">
/// A digest of the profile, the driver and the fixture as the trusted store holds them under those versions, each
/// by the digest of its whole content (the program and its arguments, the driver's build, the files referred to).
/// What <see cref="AppEvidence.Environment"/> begins from.
/// </param>
/// <param name="Identity">
/// The digest that is persisted with an approved scenario: of the scenario's own <see cref="AppSpec.Digest"/> and
/// <paramref name="Environment"/> together. One expectation, the seed, the driver's version or the approved
/// program changed, and it is another.
/// </param>
internal sealed record AppPinned(AppSpec Spec, AppProfile Profile, AppDriverVersion Driver, AppFixture Fixture, string Environment, string Identity)
{
    public const string EnvironmentRecord = "appEnvironment", IdentityRecord = "appScenario";

    /// <summary>The identity of a scenario by its digest and that of what it runs with.</summary>
    public static string IdentityOf(string spec, string environment) => Canonical.Digest(IdentityRecord, new JsonObject { ["spec"] = spec, ["environment"] = environment });

    /// <summary>What has to be put away after a go at it: the profile's duties and the driver's, as a set.</summary>
    public IReadOnlyList<string> Cleanup => [.. Profile.Cleanup.Concat(Driver.Cleanup).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The actions it is allowed, which are the ones its steps are: each a typed action of its driver.</summary>
    public IReadOnlyList<string> Actions => [.. Spec.Steps.Select(s => s.Action).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}

/// <summary>The trusted profiles of this installation. A shape only: nothing is read or resolved yet.</summary>
internal sealed record AppTrusted(IReadOnlyList<AppProfile> Profiles, IReadOnlyList<AppDriverVersion> Drivers, IReadOnlyList<AppFixture> Fixtures)
{
    public const int Schema = 1;
    public const string CatalogFile = "catalog.json";

    internal static JsonArray Files(IEnumerable<AppFileRef> files) => new([.. files.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => (JsonNode)new JsonObject { ["name"] = f.Name, ["digest"] = f.Digest })]);

    public JsonObject ToJson() => new() { ["schema"] = Schema };

    public AppRefusal? Problem => null;

    public static AppOutcome<AppTrusted> Read(string? json) => AppOutcome<AppTrusted>.No("not_there_yet", "Approved scenarios are not there yet.");

    public static AppOutcome<AppTrusted> Load(string folder, IEnumerable<string> checkouts) => AppOutcome<AppTrusted>.No("not_there_yet", "Approved scenarios are not there yet.");

    public AppOutcome<AppPinned> Pin(AppSpec spec) => AppOutcome<AppPinned>.No("not_there_yet", "Approved scenarios are not there yet.");

    public AppOutcome<AppCommand> Launch(AppSpec spec, IReadOnlyDictionary<string, string> values) => AppOutcome<AppCommand>.No("not_there_yet", "Approved scenarios are not there yet.");

    public AppOutcome<AppCommand> Build(AppSpec spec, IReadOnlyDictionary<string, string> values) => AppOutcome<AppCommand>.No("not_there_yet", "Approved scenarios are not there yet.");
}

/// <summary>Where what is approved may be kept. A shape only.</summary>
internal static class AppPlaces
{
    public static string? Misplaced(string folder, IEnumerable<string> checkouts, string what) => null;
}
