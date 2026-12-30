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
internal sealed record AppCommand(string Executable, IReadOnlyList<string> Arguments, string? Digest = null)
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

/// <summary>
/// The trusted profiles of this installation: what may be built and started for a scenario, which drivers there
/// are in which versions, and which seeds. Kept by the host in LlamaTree's data folder, outside the repository
/// and every worktree (<see cref="Load"/> refuses any other place), read strictly, and the only thing a scenario's
/// profile, driver and fixture names are ever resolved against. The repository under test supplies none of it:
/// a candidate can't choose what judges it or what is started in its name.
/// </summary>
/// <remarks>
/// One file, <see cref="CatalogFile"/>, with the files it refers to beside it, each hashed again when it is loaded.
/// A profile's command is an executable and a list of arguments. A command line in one text ("command", or a
/// text where the list belongs) is refused and never taken apart, and so is a shell as the executable.
/// </remarks>
internal sealed record AppTrusted(IReadOnlyList<AppProfile> Profiles, IReadOnlyList<AppDriverVersion> Drivers, IReadOnlyList<AppFixture> Fixtures)
{
    public const int Schema = 1;
    public const string CatalogFile = "catalog.json";

    internal static JsonArray Files(IEnumerable<AppFileRef> files) => new([.. files.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => (JsonNode)new JsonObject { ["name"] = f.Name, ["digest"] = f.Digest })]);

    public JsonObject ToJson() => new()
    {
        ["schema"] = Schema,
        ["profiles"] = new JsonArray([.. Profiles.Select(p => (JsonNode)p.ToJson())]),
        ["drivers"] = new JsonArray([.. Drivers.Select(d => (JsonNode)d.ToJson())]),
        ["fixtures"] = new JsonArray([.. Fixtures.Select(f => (JsonNode)f.ToJson())]),
    };

    private static bool Names(IEnumerable<string> names) => names.All(FactRules.Name) && FactRules.Twice(names, n => n) == null;

    private static bool FileName(string name) => name.Length is > 0 and <= 200 && name == Path.GetFileName(name) && name is not ("." or "..") && !name.Equals(CatalogFile, StringComparison.OrdinalIgnoreCase)
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static bool Kept(IReadOnlyList<AppFileRef> files) => files.All(f => FileName(f.Name) && Canonical.IsDigest(f.Digest)) && FactRules.Twice(files, f => f.Name.ToLowerInvariant()) == null;

    /// <summary>What keeps this from being whole, as a refusal; null when it is.</summary>
    public AppRefusal? Problem
    {
        get
        {
            static AppRefusal No(string why) => new(FactProblem.Invalid, why);
            foreach (var d in Drivers)
            {
                if (!FactRules.Name(d.Id) || d.Version <= 0) return No("A driver is named by a name, with a version of 1 or more.");
                if (AppActions.Of(d.Id) is not { } known) return new AppRefusal(AppRefused.UnknownDriver, $"\"{d.Id}\" is not a driver LlamaTree has ({string.Join(", ", AppActions.Drivers.Select(a => a.Driver))}).");
                if (d.Kind != known.Kind) return new AppRefusal(AppRefused.KindMismatch, $"The {d.Id} driver drives a {known.Kind}, and is listed as driving a {d.Kind}.");
                if (!Canonical.IsDigest(d.Build)) return No($"The {d.Id} driver's build is named by its digest.");
                if (!Names(d.Resources) || d.Cleanup.Any(c => !AppCleanupDuty.All.Contains(c))) return No($"The {d.Id} driver's resources are names, each once, and what it puts away is said in the words there are for that ({string.Join(", ", AppCleanupDuty.All)}).");
            }
            foreach (var f in Fixtures)
                if (!FactRules.Name(f.Id) || f.Version <= 0 || !Kept(f.Files)) return No("A fixture is named by a name, with a version of 1 or more, and its files each by a plain file name, once, and the digest of its contents.");
            foreach (var p in Profiles)
            {
                if (!FactRules.Name(p.Id) || p.Version <= 0) return No("A profile is named by a name, with a version of 1 or more.");
                if (!AppKind.All.Contains(p.Kind)) return No($"\"{p.Kind}\" is not something a profile starts ({string.Join(", ", AppKind.All)}).");
                if (p.Drivers.Count == 0 || !Names(p.Drivers)) return No($"The profile {p.Id} says which drivers it may be driven by, each once.");
                foreach (var driver in p.Drivers)
                {
                    if (AppActions.Of(driver) is not { } known) return new AppRefusal(AppRefused.UnknownDriver, $"The profile {p.Id} names \"{driver}\", which is not a driver LlamaTree has.");
                    if (known.Kind != p.Kind) return new AppRefusal(AppRefused.KindMismatch, $"The profile {p.Id} starts a {p.Kind}, and the {driver} driver drives a {known.Kind}: one never stands in for the other.");
                }
                if (p.Fixtures.Count == 0 || !Names(p.Fixtures) || !Names(p.Resources)) return No($"The profile {p.Id} names its fixtures (at least one) and its resources by names, each once.");
                if (p.Cleanup.Any(c => !AppCleanupDuty.All.Contains(c)) || FactRules.Twice(p.Cleanup, c => c) != null) return No($"What the profile {p.Id} puts away is said in the words there are for that ({string.Join(", ", AppCleanupDuty.All)}), each once.");
                if (!Kept(p.Files)) return No($"The files of the profile {p.Id} are each named by a plain file name, once, and the digest of its contents.");
                if ((p.Build?.Problem($"What builds the profile {p.Id}") ?? p.Launch.Problem($"What starts the profile {p.Id}")) is { } command) return command;
            }
            if (FactRules.Twice(Profiles, p => p.Id + "/" + p.Version) is { } profile) return No($"The profile {profile} is there twice: one version is one content.");
            if (FactRules.Twice(Drivers, d => d.Id + "/" + d.Version) is { } twice) return No($"The driver {twice} is there twice: one version is one content.");
            if (FactRules.Twice(Fixtures, f => f.Id + "/" + f.Version) is { } fixture) return No($"The fixture {fixture} is there twice: one version is one content.");
            return null;
        }
    }

    /// <summary>The trusted profiles written as <paramref name="json"/>, or the code they are refused under and why.</summary>
    public static AppOutcome<AppTrusted> Read(string? json)
    {
        var read = FactObject.Read(json, "The trusted profiles", Schema, o =>
        {
            var profiles = o.List("profiles", p =>
            {
                var (id, version, kind, drivers) = (p.Text("id"), p.Int("version", int.MinValue), p.Text("kind"), p.Texts("drivers"));
                var build = p.Json("build") == "null" ? null : Command(p, "build");
                var launch = Command(p, "launch");
                var profile = new AppProfile(id, version, kind, drivers, build, launch, p.Texts("fixtures"), p.Texts("resources"), p.Texts("cleanup"), Refs(p));
                Known(p, $"The profile {id}");
                return profile;
            });
            var drivers = o.List("drivers", d =>
            {
                var driver = new AppDriverVersion(d.Text("id"), d.Int("version", int.MinValue), d.Text("kind"), d.Text("build"), d.Texts("resources"), d.Texts("cleanup"));
                Known(d, $"The driver {driver.Id}");
                return driver;
            });
            var fixtures = o.List("fixtures", f =>
            {
                var fixture = new AppFixture(f.Text("id"), f.Int("version", int.MinValue), Refs(f));
                Known(f, $"The fixture {fixture.Id}");
                return fixture;
            });
            Known(o, "The trusted profiles");
            var trusted = new AppTrusted(profiles, drivers, fixtures);
            return trusted.Problem is { } problem ? throw new FactRefused(problem.Code, problem.Why) : trusted;
        });
        return read.Value != null ? new AppOutcome<AppTrusted>(read.Value) : AppOutcome<AppTrusted>.No(read.Problem ?? FactProblem.Invalid, read.Why ?? "The trusted profiles can't be read.");
    }

    private static IReadOnlyList<AppFileRef> Refs(FactObject o) => o.List("files", f => new AppFileRef(f.Text("name"), f.Text("digest")));

    /// <summary>Refuses whatever of <paramref name="o"/> nothing took: as what it would have been where its name says (a command line, a script, a query), and otherwise as no part of the record.</summary>
    private static void Known(FactObject o, string where)
    {
        foreach (var p in o.Rest())
        {
            var refusal = AppActions.Untaken(where, p.Name, FactProblem.Unknown);
            throw new FactRefused(refusal.Code, refusal.Why);
        }
    }

    private static AppCommand Command(FactObject profile, string name)
    {
        const string line = "is a command line in one text. Nothing here takes a line apart or gives one to a shell: what is started is an executable and a list of arguments, each one text.";
        if (profile.Json(name).StartsWith('"')) throw new FactRefused(AppRefused.Shell, $"The profile's \"{name}\" {line}");
        var c = profile.Object(name);
        var executable = c.Text("executable", AppCommand.MaxText);
        c.TextIfAny("digest", 80);   // a shape only: read and not yet held to anything
        var written = c.Json("arguments");
        if (written.StartsWith('"')) throw new FactRefused(AppRefused.Shell, $"The \"arguments\" of the profile's \"{name}\" {line}");
        using var arguments = JsonDocument.Parse(written);
        if (arguments.RootElement.ValueKind != JsonValueKind.Array || arguments.RootElement.EnumerateArray().Any(a => a.ValueKind != JsonValueKind.String))
            throw c.Invalid("arguments", "is not a list of texts.");
        Known(c, $"The profile's \"{name}\"");
        return new AppCommand(executable, [.. arguments.RootElement.EnumerateArray().Select(a => a.GetString()!)]);
    }

    /// <summary>
    /// The trusted profiles kept in <paramref name="folder"/>, which has to be outside every folder in
    /// <paramref name="checkouts"/> (the repository and each worktree) as they really are, with every file they
    /// refer to hashed again; or the code they are refused under and why.
    /// </summary>
    public static AppOutcome<AppTrusted> Load(string folder, IEnumerable<string> checkouts)
    {
        if (AppPlaces.Misplaced(folder, checkouts, "The trusted profiles") is { } misplaced) return AppOutcome<AppTrusted>.No(AppRefused.Misplaced, misplaced);
        string json;
        try { json = File.ReadAllText(Path.Combine(folder, CatalogFile)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return AppOutcome<AppTrusted>.No(AppRefused.Unreadable, $"The trusted profiles can't be read: {ex.Message}"); }
        var read = Read(json);
        if (read.Value is not { } trusted) return read;
        foreach (var file in trusted.Profiles.SelectMany(p => p.Files).Concat(trusted.Fixtures.SelectMany(f => f.Files)))
            if (OriginPaths.HashOf(Path.Combine(folder, file.Name)) is not { } now || "sha256:" + now != file.Digest)
                return AppOutcome<AppTrusted>.No(AppRefused.ChangedSinceKept, $"{file.Name}, kept with the trusted profiles, is not there or is no longer what its digest says. Nothing is started or seeded from a file that changed after it was approved.");
        return read;
    }

    private static T? Version<T>(IEnumerable<T> all, Func<T, string> id, Func<T, int> version, string name, int? wanted) where T : class =>
        all.Where(x => id(x) == name && (wanted == null || version(x) == wanted)).OrderBy(version).LastOrDefault();

    /// <summary>
    /// <paramref name="spec"/> with everything it runs with said by version: held to its driver's actions, its
    /// profile, driver and fixture found here (in the versions it says, or the newest where it says none), the
    /// profile started by that driver from that fixture, and the resources they need named. Or the code it is
    /// refused under and why. A scenario already pinned comes back as it is when all of that still holds.
    /// </summary>
    public AppOutcome<AppPinned> Pin(AppSpec spec)
    {
        static AppOutcome<AppPinned> No(string code, string why) => AppOutcome<AppPinned>.No(code, why);
        if (AppActions.Problem(spec) is { } untyped) return AppOutcome<AppPinned>.No(untyped);
        var kind = AppActions.Of(spec.Driver)!.Kind;
        if (Version(Profiles, p => p.Id, p => p.Version, spec.Profile, spec.ProfileVersion) is not { } profile)
            return Profiles.Any(p => p.Id == spec.Profile) ? No(AppRefused.UnknownVersion, $"The profile {spec.Profile} is not approved in version {spec.ProfileVersion}.")
                : No(AppRefused.UnknownProfile, $"No profile called {spec.Profile} is approved on this installation. A scenario names a profile the owner approved; it never says a program itself.");
        if (Version(Drivers, d => d.Id, d => d.Version, spec.Driver, spec.DriverVersion) is not { } driver)
            return No(Drivers.Any(d => d.Id == spec.Driver) ? AppRefused.UnknownVersion : AppRefused.UnknownDriver, $"The {spec.Driver} driver is not installed{(spec.DriverVersion is { } v ? $" in version {v}" : "")}.");
        if (profile.Kind != kind) return No(AppRefused.KindMismatch, $"The profile {profile.Id} starts a {profile.Kind}, and the {spec.Driver} driver drives a {kind}: one never stands in for the other.");
        if (!profile.Drivers.Contains(spec.Driver)) return No(AppRefused.DriverNotOffered, $"The profile {profile.Id} is not approved to be driven by the {spec.Driver} driver ({string.Join(", ", profile.Drivers)}).");
        if (Version(Fixtures, f => f.Id, f => f.Version, spec.Fixture, spec.FixtureVersion) is not { } fixture)
            return Fixtures.Any(f => f.Id == spec.Fixture) ? No(AppRefused.UnknownVersion, $"The fixture {spec.Fixture} is not kept in version {spec.FixtureVersion}.")
                : No(AppRefused.UnknownFixture, $"No fixture called {spec.Fixture} is kept on this installation.");
        if (!profile.Fixtures.Contains(spec.Fixture)) return No(AppRefused.FixtureNotOffered, $"The profile {profile.Id} can't be started from the fixture {spec.Fixture} ({string.Join(", ", profile.Fixtures)}).");
        var needed = profile.Resources.Concat(driver.Resources).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (spec.Resources.Count > 0 && needed.Except(spec.Resources).FirstOrDefault() is { } missing)
            return No(AppRefused.ResourceMissing, $"The scenario names the resources it needs to itself and leaves out {missing}, which its profile or its driver needs.");
        var pinned = spec with
        {
            Kind = kind, ProfileVersion = profile.Version, DriverVersion = driver.Version, FixtureVersion = fixture.Version,
            Resources = [.. spec.Resources.Concat(needed).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
        };
        // Filling the versions in changes the content, so an approval of what was there before is of something else: it is left out, never carried over.
        if (pinned.Authority is { } by && by.Digest != pinned.Digest) pinned = pinned with { Authority = null };
        if (pinned.Problem is { } problem) return No(FactProblem.Invalid, problem);
        var environment = Canonical.Digest(AppPinned.EnvironmentRecord, new JsonObject
        {
            ["profile"] = new JsonObject { ["id"] = profile.Id, ["version"] = profile.Version, ["digest"] = profile.Digest },
            ["driver"] = new JsonObject { ["id"] = driver.Id, ["version"] = driver.Version, ["digest"] = driver.Digest },
            ["fixture"] = new JsonObject { ["id"] = fixture.Id, ["version"] = fixture.Version, ["digest"] = fixture.Digest },
        });
        return new AppOutcome<AppPinned>(new AppPinned(pinned, profile, driver, fixture, environment, AppPinned.IdentityOf(pinned.Digest, environment)));
    }

    /// <summary>
    /// What starts the application for <paramref name="spec"/>, which has to say its versions: the approved
    /// profile's executable and its arguments as a list, with what the host gives filled in
    /// (<paramref name="values"/>, by <see cref="AppPlaceholder"/>). Nothing of it comes from the scenario but the
    /// profile's name and the fixture's.
    /// </summary>
    public AppOutcome<AppCommand> Launch(AppSpec spec, IReadOnlyDictionary<string, string> values) => Resolved(spec, values, p => p.Launch);

    /// <summary>What builds the application for <paramref name="spec"/>, as <see cref="Launch"/>; a value of null when the profile builds nothing.</summary>
    public AppOutcome<AppCommand> Build(AppSpec spec, IReadOnlyDictionary<string, string> values) => Resolved(spec, values, p => p.Build);

    private AppOutcome<AppCommand> Resolved(AppSpec spec, IReadOnlyDictionary<string, string> values, Func<AppProfile, AppCommand?> which)
    {
        if (spec.ProfileVersion == null || spec.DriverVersion == null || spec.FixtureVersion == null)
            return AppOutcome<AppCommand>.No(AppRefused.NotPinned, "The scenario doesn't say which versions of its profile, driver and fixture it runs with, so nothing says what would be started.");
        var pinned = Pin(spec);
        if (pinned.Value is not { } p) return AppOutcome<AppCommand>.No(pinned.Code!, pinned.Why!);
        if (which(p.Profile) is not { } command) return new AppOutcome<AppCommand>(null);
        var given = new Dictionary<string, string>(values, StringComparer.Ordinal);
        given.TryAdd(AppPlaceholder.Fixture, spec.Fixture);
        return command.With(given);
    }
}

/// <summary>Where what is approved may be kept: never where the work is done.</summary>
/// <summary>Shapes only: nothing looks at the file a profile starts yet.</summary>
internal static class AppExecutables
{
    public static bool Native(string path) => false;
    public static string? DigestOf(string path) => OriginPaths.HashOf(path) is { } hash ? "sha256:" + hash : null;
    public static AppOutcome<AppFileRef> Resolve(string name, IEnumerable<string> checkouts, string? path = null) => AppOutcome<AppFileRef>.No(AppRefused.NotThereYet, "Nothing resolves a name yet.");
}

internal static class AppPlaces
{
    /// <summary>Shapes only: the folders are the ones passed, compared as before.</summary>
    public static bool Within(string path, string folder) => OriginPaths.Inside(path, folder);
    public static IReadOnlyList<string> Known(IEnumerable<string> checkouts) => [.. checkouts];

    /// <summary>
    /// Why <paramref name="folder"/> is no place to keep <paramref name="what"/>, given the folders the work is
    /// done in (the repository and each worktree): null when it is outside all of them and none of them is inside
    /// it. Every folder is compared as it really is: one reached through a link, or named with a device prefix,
    /// is the folder it leads to (<see cref="OriginPaths.Real(string, bool?)"/>, with links followed on every system).
    /// </summary>
    public static string? Misplaced(string folder, IEnumerable<string> checkouts, string what)
    {
        static string Really(string path) => OriginPaths.Real(Path.GetFullPath(path), links: true);
        var kept = Really(folder);
        foreach (var c in checkouts.Where(c => !string.IsNullOrWhiteSpace(c)))
        {
            if (OriginPaths.Inside(kept, Really(c))) return $"{what} would be kept in {folder}, which is inside {c}, a folder the work is done in. They are kept where the work can't change them as part of itself.";
            if (OriginPaths.Inside(Really(c), kept)) return $"{c}, a folder the work is done in, is inside {folder}, where {what.ToLowerInvariant()} would be kept.";
        }
        return null;
    }
}
