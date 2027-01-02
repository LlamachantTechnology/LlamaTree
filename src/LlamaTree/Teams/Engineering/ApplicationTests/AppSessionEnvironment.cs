namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>Whom a session starts a process for. Each is given an environment of its own (<see cref="AppSessionEnvironment.For"/>).</summary>
internal static class AppSessionRole
{
    /// <summary>What builds the application in the copy.</summary>
    public const string Builder = "builder";
    /// <summary>The application under test.</summary>
    public const string Application = "application";
    /// <summary>What drives it (a browser, a helper), where the driver starts a process of its own.</summary>
    public const string Driver = "driver";

    public static readonly IReadOnlyList<string> All = [Builder, Application, Driver];
}

/// <summary>
/// The folders of one session, all under <paramref name="Root"/>, which is the session's alone and is removed with it.
/// </summary>
/// <param name="Root">The session's folder, by its real path.</param>
/// <param name="Copy">The clean copy of the commit: where the build runs and the application is started.</param>
/// <param name="Store">Where the application keeps its data for this one go, seeded from the fixture: thrown away after it.</param>
/// <param name="Home">What the builder and the application are told is the person's home and application data. Empty to begin with.</param>
/// <param name="Temp">Their temporary folder.</param>
/// <param name="Driver">The driver's own home (a browser's profile is made here): never the person's, never the application's.</param>
/// <param name="Packages">Where the builder keeps the packages it restores: the session's own, never the person's.</param>
internal sealed record AppSessionFolders(string Root, string Copy, string Store, string Home, string Temp, string Driver, string Packages);

/// <summary>
/// The environment a session's processes are started with: built up from nothing. A variable is there because it is
/// listed here with the reason it is needed, or because the host sets it itself; everything else of the environment
/// LlamaTree runs in is left out, whatever it is called. That is the other way round from
/// <see cref="CheckRunner.StepEnvironment"/>, which passes everything on but what it knows to withhold: a check is
/// the person's own command on their own machine, and this starts code a writer has just changed, alone.
/// </summary>
/// <remarks>
/// <para>Left out by not being listed: whatever agents, Git, GitHub, cloud tools and package feeds sign in with,
/// the person's home and application data (so their browser's profile, their saved sessions and every program's
/// private settings), and whatever a shell or an IDE put there. As a second lock, a name that looks like a
/// credential is never passed on even if it comes to be listed or a driver asks for it (<see cref="Denied"/>).</para>
/// <para>This is not a sandbox, and a folder of one's own is not one either: the processes run as the person, and can
/// open any file and any address the person can. What is here keeps credentials and private state from being handed
/// over; it stops nothing that goes looking. The host can't close the network to a process: it gives the builder,
/// the application and the driver a proxy that isn't there (<see cref="NoProxy"/>), which keeps programs that ask
/// the environment how to reach the network from reaching it, and nothing more. Code that isn't trusted needs a
/// boundary the system enforces, and where there is none a session nobody attends is refused
/// (<see cref="AppSessionIsolation"/>).</para>
/// <para>What building and running the work under test can do, as the person, with all of the above in force. The
/// copy is the candidate's own files, and a build reads them as instructions: Directory.Build.props and .targets
/// and every project file run their targets and Exec tasks as programs; nuget.config names where packages are
/// asked for; global.json picks the SDK; a .rsp file beside a project adds arguments to the compiler; an analyzer
/// or a source generator the project names is loaded and run. The application then runs whatever was built. Each
/// of those can read and write any file the person can, start any program, and open any address: outbound
/// connections are NOT denied by anything here (the proxy that isn't there turns away only programs that ask the
/// environment). The folder of packages the person already has is named to the builder as somewhere to read from
/// (<c>RestoreFallbackFolders</c>), and the builder writes its own into the session's folder; that keeps a build
/// from changing the person's packages by the ordinary way, and nothing keeps one from writing there that goes
/// looking. Packages are not fetched from the network unless the build finds its own way to it: no profile can
/// ask for that yet.</para>
/// </remarks>
internal static class AppSessionEnvironment
{
    /// <summary>A proxy on this computer where nothing listens (the discard port): a program that asks the environment how to reach the network is told to go through it, and is refused there.</summary>
    public const string NoProxy = "http://127.0.0.1:9";

    /// <summary>
    /// What is passed on from the environment LlamaTree runs in, when it is there, and why each is needed. Nothing
    /// here is a credential or a place credentials are kept. <c>Builder</c>: for the builder only.
    /// </summary>
    public static readonly IReadOnlyList<(string Name, string Why, bool Builder)> Inherited =
    [
        ("PATH", "Where the profile's program is found (dotnet, node). It names folders, and holds no secret.", false),
        ("PATHEXT", "Windows: how a program's bare name is completed (.EXE).", false),
        ("SystemRoot", "Windows: where the system's own libraries are. Without it a process can't open a socket.", false),
        ("windir", "Windows: the same folder under its older name, which some libraries still ask for.", false),
        ("SystemDrive", "Windows: the drive the system is on.", false),
        ("ProgramFiles", "Windows: where the SDK and its packs are installed. A build looks there.", false),
        ("ProgramFiles(x86)", "Windows: the same for 32-bit programs and reference assemblies.", false),
        ("ProgramW6432", "Windows: the same as a 32-bit process is told it.", false),
        ("CommonProgramFiles", "Windows: shared components of installed programs.", false),
        ("CommonProgramFiles(x86)", "Windows: the same for 32-bit programs.", false),
        ("CommonProgramW6432", "Windows: the same as a 32-bit process is told it.", false),
        ("ProgramData", "Windows: machine-wide settings of installed tools (the SDK's workloads).", false),
        ("PROCESSOR_ARCHITECTURE", "Windows: which kind of processor: a build picks its target by it.", false),
        ("NUMBER_OF_PROCESSORS", "Windows: how many processors: a build and a runtime size themselves by it.", false),
        ("OS", "Windows: project files ask it to tell Windows from the rest.", false),
        ("ComSpec", "Windows: the command interpreter a build's own steps are run through. The builder only: the application and the driver are given no way to a shell by name.", true),
        ("DOTNET_ROOT", "Where the .NET runtime is, when it isn't in the usual place.", false),
        ("DOTNET_ROOT(x86)", "The same for a 32-bit runtime.", false),
        ("DOTNET_ROOT_X64", "The same for an x64 runtime.", false),
        ("DOTNET_ROOT_ARM64", "The same for an Arm64 runtime.", false),
        ("LANG", "The language and character set, so that text is read and written as on this computer.", false),
        ("LC_ALL", "The same, where it is set for everything.", false),
        ("LC_CTYPE", "The same for the character set alone.", false),
        ("TZ", "The time zone.", false),
    ];

    private static readonly string[] DeniedPrefixes =
    [
        "GIT_", "GH_", "GITHUB_", "GITLAB_", "ANTHROPIC_", "CLAUDE_", "OPENAI_", "CODEX_", "GEMINI_", "XAI_", "GROK_", "OPENCODE_", "OPENROUTER_", "LLAMATREE_",
        "AWS_", "AZURE_", "ARM_", "GOOGLE_", "GCLOUD_", "GCP_", "CLOUDSDK_", "DOCKER_", "KUBE", "NPM_", "NUGET_", "SSH_", "GPG_", "VAULT_", "HF_", "SYSTEM_ACCESSTOKEN",
    ];
    private static readonly string[] DeniedSuffixes = ["_TOKEN", "_KEY", "_SECRET", "_PASSWORD", "_PASSWD", "_CREDENTIALS", "_CREDENTIAL", "_PAT", "_APIKEY", "_AUTH"];
    private static readonly HashSet<string> DeniedNames = new(StringComparer.OrdinalIgnoreCase) { "SSH_AUTH_SOCK", "KUBECONFIG", "NETRC", "PGPASSWORD", "PGPASSFILE", "MYSQL_PWD", "TOKEN", "PASSWORD", "SECRET" };

    /// <summary>
    /// Whether a variable of this name is never passed on, whoever asks: one that agents, Git, GitHub, a cloud, a
    /// package feed or an SSH agent sign in with, or whose name ends as a credential's does (a token, a key, a secret,
    /// a password). With everything <see cref="CheckRunner.Withheld"/> keeps from a check.
    /// </summary>
    public static bool Denied(string name) =>
        DeniedNames.Contains(name) || DeniedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
        || DeniedSuffixes.Any(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase)) || CheckRunner.Withheld(name);

    private static StringComparer Names => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Everything a process started for <paramref name="role"/> runs with, whole.
    /// </summary>
    /// <param name="parent">The environment LlamaTree runs in (this process's when not given): only what <see cref="Inherited"/> lists is taken from it.</param>
    /// <param name="packageCache">
    /// For the builder: the folder of packages already on this computer, which is the dependencies the person has
    /// let onto it, named as somewhere to read from and never as where the build keeps its own (those go in the
    /// session's folder). A build takes its packages from there; one that needs another is told the network isn't there
    /// (<see cref="NoProxy"/>) and fails saying which. Null: the builder has no packages but the SDK's own.
    /// </param>
    /// <param name="extra">What a driver adds for its own process (where its browser is installed). A name that is <see cref="Denied"/> is left out all the same.</param>
    public static Dictionary<string, string> For(string role, AppSessionFolders folders, IReadOnlyDictionary<string, string>? parent = null, string? packageCache = null, IReadOnlyDictionary<string, string>? extra = null)
    {
        if (!AppSessionRole.All.Contains(role)) throw new ArgumentException($"\"{role}\" is not whom a session starts a process for.", nameof(role));
        var from = new Dictionary<string, string>(Names);
        if (parent != null) foreach (var (name, value) in parent) from[name] = value;
        else foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables()) from[e.Key.ToString() ?? ""] = e.Value?.ToString() ?? "";

        var all = new Dictionary<string, string>(Names);
        foreach (var (name, _, builder) in Inherited)
            if ((!builder || role == AppSessionRole.Builder) && !Denied(name) && from.TryGetValue(name, out var value) && value.Length > 0) all[name] = value;

        // A home of its own, empty to begin with: nothing of the person's settings, sign-ins, browser or application data is under it.
        var home = role == AppSessionRole.Driver ? folders.Driver : folders.Home;
        (all["HOME"], all["USERPROFILE"]) = (home, home);
        (all["APPDATA"], all["LOCALAPPDATA"]) = (Path.Combine(home, "AppData", "Roaming"), Path.Combine(home, "AppData", "Local"));
        (all["XDG_CONFIG_HOME"], all["XDG_DATA_HOME"], all["XDG_CACHE_HOME"]) = (Path.Combine(home, ".config"), Path.Combine(home, ".local", "share"), Path.Combine(home, ".cache"));
        // Temporary files in the session's folder, so that they go with it.
        (all["TEMP"], all["TMP"], all["TMPDIR"]) = (folders.Temp, folders.Temp, folders.Temp);
        // .NET's tools: their own files in that home, no first-run notice, nothing reported to anyone, no development
        // certificate made and trusted on the person's account, and English, so that what they print can be read.
        (all["DOTNET_CLI_HOME"], all["DOTNET_NOLOGO"], all["DOTNET_CLI_TELEMETRY_OPTOUT"], all["DOTNET_GENERATE_ASPNET_CERTIFICATE"]) = (home, "1", "1", "false");
        (all["DOTNET_CLI_UI_LANGUAGE"], all["VSLANG"]) = ("en", "1033");
        // No way out that the environment can name: asked how to reach the network, a program is sent to a proxy that isn't there. This computer itself is reached directly.
        foreach (var name in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" }) (all[name], all[name.ToLowerInvariant()]) = (NoProxy, NoProxy);
        (all["NO_PROXY"], all["no_proxy"]) = ("127.0.0.1,localhost,::1", "127.0.0.1,localhost,::1");

        if (role == AppSessionRole.Builder)
        {
            // A build that leaves a worker or a compiler running behind it leaves a process holding the copy: each does its work in the one process and ends with it.
            (all["MSBUILDDISABLENODEREUSE"], all["UseSharedCompilation"], all["DOTNET_CLI_USE_MSBUILD_SERVER"]) = ("1", "false", "0");
            // Its own packages in the session's own folder; the person's only to read from, where they were offered. MSBuild takes a variable for a property a project doesn't set.
            all["NUGET_PACKAGES"] = folders.Packages;
            if (!string.IsNullOrWhiteSpace(packageCache)) all["RestoreFallbackFolders"] = packageCache;
        }
        foreach (var (name, value) in extra ?? new Dictionary<string, string>())
            if (role == AppSessionRole.Driver && !Denied(name)) all[name] = value;
        return all;
    }

    /// <summary>A digest of an environment, by every name and value in one order: what a build's command is identified with, without the values being kept anywhere.</summary>
    public static string Digest(IReadOnlyDictionary<string, string> environment)
    {
        var o = new System.Text.Json.Nodes.JsonObject();
        foreach (var (name, value) in environment.OrderBy(v => v.Key, StringComparer.Ordinal)) o[name] = value;
        return Facts.Canonical.Digest("appSessionEnvironment", o);
    }
}

/// <summary>
/// Whether this computer can keep a session's processes from the network and from the person's files by something
/// the system enforces. A worktree, a copy in a folder of its own and an environment with the credentials left out
/// are none of that: they are tidiness, and the code still runs as the person.
/// </summary>
internal static class AppSessionIsolation
{
    /// <summary>
    /// Why no such boundary is in force here; null where one is. LlamaTree has none on any system yet (no container,
    /// no network namespace, no restricted account is set up by it), so this always says why, and a session nobody
    /// attends is refused. It is here to be answered truthfully by whatever comes to provide one, never to be told yes.
    /// </summary>
    public static string? Unavailable =>
        "LlamaTree can't keep a started application from the network or from your files on this computer: it has no container, network namespace or restricted account to run it in. "
        + "A copy in a folder of its own is not a sandbox. So an application is only built and started here while you are there to have asked for it; run unattended, it is refused.";
}
