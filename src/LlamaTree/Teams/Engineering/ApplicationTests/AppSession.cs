using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Git;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>How far a session has got. It only ever moves down this list, and <see cref="AppSession.StopAsync"/> can be asked for from anywhere in it.</summary>
internal static class AppSessionStage
{
    public const string Created = "created";
    /// <summary>The commit is resolved, its clean copy is made in the session's own folder, and what it needs to itself is held.</summary>
    public const string Prepared = "prepared";
    /// <summary>The profile's build ran in the copy, and what it built is listed and hashed.</summary>
    public const string Built = "built";
    /// <summary>The application's process was started, in a group of the session's own.</summary>
    public const string Started = "started";
    /// <summary>The process that answers is the one that was started, from what was built, and it echoed this go's id.</summary>
    public const string Ready = "ready";
    /// <summary>The driver ran to its end, and the application was the same one before and after.</summary>
    public const string Exercised = "exercised";
    /// <summary>Everything was put away, as far as <see cref="AppSessionReport.Cleanup"/> says.</summary>
    public const string Stopped = "stopped";

    public static readonly IReadOnlyList<string> All = [Created, Prepared, Built, Started, Ready, Exercised, Stopped];
}

/// <summary>What a session came to, apart from anything the driver saw. Only <see cref="Ok"/> leaves what a driver saw to be gone by.</summary>
internal static class AppSessionOutcome
{
    /// <summary>Nothing went wrong with building, starting, identifying or stopping the application. It says nothing of whether the application is right.</summary>
    public const string Ok = "ok";
    /// <summary>Not started, because of what was asked: a path that leaves the session's folder, a dependency nobody approved, nobody attending.</summary>
    public const string Refused = "refused";
    /// <summary>Not started, because of this computer: the program isn't installed, the port is taken.</summary>
    public const string Unavailable = "unavailable";
    /// <summary>The profile's build didn't end well in its time.</summary>
    public const string BuildFailed = "buildFailed";
    /// <summary>The application ended, or didn't say it was ready, within its time.</summary>
    public const string StartupFailed = "startupFailed";
    /// <summary>Something answered, and it isn't shown to be what was built and started for this go. Never a pass, and no finding against the application either.</summary>
    public const string UnprovenTarget = "unprovenTarget";
    /// <summary>What answered couldn't be attributed either way on this computer. <see cref="AppSessionReport.Why"/> says what would settle it.</summary>
    public const string Inconclusive = "inconclusive";
    /// <summary>Stopped: by whoever asked, by a time limit on the driver, or by LlamaTree closing.</summary>
    public const string Interrupted = "interrupted";
    /// <summary>The driver didn't get to its end: the application ended under it, or the driver itself failed.</summary>
    public const string Incomplete = "incomplete";

    public static readonly IReadOnlyList<string> All = [Ok, Refused, Unavailable, BuildFailed, StartupFailed, UnprovenTarget, Inconclusive, Interrupted, Incomplete];

    /// <summary>The same as evidence says how a go ended (<see cref="AppCompletion"/>).</summary>
    public static string Completion(string outcome) => outcome switch
    {
        Ok => AppCompletion.Complete,
        Refused or Unavailable or BuildFailed or StartupFailed => AppCompletion.Unavailable,
        UnprovenTarget or Inconclusive => AppCompletion.Unreliable,
        Interrupted => AppCompletion.Interrupted,
        _ => AppCompletion.Incomplete,
    };
}

/// <summary>Why, in one word, a session came to what it did: what a program tells cases apart by. The words for a person are in <see cref="AppSessionReport.Why"/>.</summary>
internal static class AppSessionReason
{
    // ---- refused ----
    public const string NotPinned = "notPinned", Invalid = "invalid", IsolationUnavailable = "isolationUnavailable", Quarantined = "quarantined", CommitUnknown = "commitUnknown",
        UnapprovedDependency = "unapprovedDependency", EscapingPath = "escapingPath", OutputOutsideRoot = "outputOutsideRoot", NoTarget = "noTarget", NoPrivateChannel = "noPrivateChannel", NotReserved = "notReserved", Misplaced = "misplaced", NotApproved = "notApproved", ResponseFile = "responseFile", Filter = "filter";
    public const string PrepareTimeout = "prepareTimeout", LeaseTimeout = "leaseTimeout", NotLoopback = "notLoopback", ExecutableChanged = "executableChanged";
    // ---- unavailable ----
    public const string CopyFailed = "copyFailed", ExecutableMissing = "executableMissing", PortTaken = "portTaken", NoProcessGroup = "noProcessGroup";
    // ---- the build ----
    public const string BuildExit = "buildExit", BuildTimeout = "buildTimeout", TargetMissing = "targetMissing", BuildChangedSources = "buildChangedSources";
    // ---- starting ----
    public const string EarlyExit = "earlyExit", StartupTimeout = "startupTimeout", Redirected = "redirected", WrongListener = "wrongListener";
    // ---- which process it is ----
    public const string ChallengeFailed = "challengeFailed", ProcessChanged = "processChanged", TargetChanged = "targetChanged", WrongWorkingFolder = "wrongWorkingFolder", ListenerUnknown = "listenerUnknown";
    // ---- while it ran ----
    public const string Cancelled = "cancelled", Stopped = "stopped", InteractionTimeout = "interactionTimeout", ExitedDuringExercise = "exitedDuringExercise", DriverFailed = "driverFailed";
}

/// <summary>Whether a person is there to have asked for the application to be started.</summary>
internal static class AppSessionMode
{
    /// <summary>A person asked for this, now, and accepts that the code runs as them: as they accept it of their checks.</summary>
    public const string Attended = "attended";
    /// <summary>Nobody is there. Refused wherever nothing the system enforces keeps the application in (<see cref="AppSessionIsolation"/>).</summary>
    public const string Unattended = "unattended";
}

/// <summary>How long each part of a session may take, each by itself, and how much of what a process prints is kept (its start and its end).</summary>
internal sealed record AppSessionLimits(TimeSpan Build, TimeSpan Startup, TimeSpan Interaction, TimeSpan Cleanup, int KeepHead = 16_000, int KeepTail = 48_000, TimeSpan? Prepare = null)
{
    public static AppSessionLimits Default { get; } = new(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(30));
}

/// <summary>What a session is asked to build, start and hold still for a driver.</summary>
/// <param name="Repo">The repository the commit is read from. Only its objects are read: nobody's working folder is used, built in or started from.</param>
/// <param name="Commit">The commit to build and run, by its whole id.</param>
/// <param name="Pinned">The approved scenario with the trusted profile it resolved to (<see cref="AppScenarioStore.Use"/>): what is built and started is that profile's, and nothing the commit says.</param>
/// <param name="InvocationId">The id of this one go: given to the application as it starts, and what it has to say back to be taken for the one started.</param>
internal sealed record AppSessionRequest(string Repo, string Commit, AppPinned Pinned, AppTrusted Trusted, ScenarioRef Approved, string InvocationId, AppSessionLimits Limits)
{
    /// <summary>The journal's reservation this go is made under: the session asks the journal's leave before it starts the application, and starts nothing without it.</summary>
    public string? Reservation { get; init; }
    /// <summary>The packages already on this computer, for the builder (<see cref="AppSessionEnvironment.For"/>).</summary>
    public string? PackageCache { get; init; }
    /// <summary>The port given for "{port}": 0 for one the system picks as the application starts, which is the usual and the safe way.</summary>
    public int Port { get; init; }
    /// <summary>Named resources whoever asks holds already: not taken again here, which would wait for itself.</summary>
    public IReadOnlyList<string> Held { get; init; } = [];
    /// <summary>The worktrees of the repository, beside <see cref="AppSessionRequest.Repo"/> itself: a session's folder is inside none of them.</summary>
    public IReadOnlyList<string> Checkouts { get; init; } = [];
    /// <summary>Where the application answers who it is.</summary>
    public string ReadinessPath { get; init; } = "/health";
    /// <summary>The person's word that they asked for this, now (<see cref="AppAttendance"/>). Null: nobody is there, and the session is refused wherever nothing the system enforces keeps the application in.</summary>
    public AppAttendance? Attended { get; init; }
    /// <summary>What the go is for (a <see cref="CheckPurpose"/>). A go with no reservation is only ever <see cref="CheckPurpose.Diagnostic"/>, said outright.</summary>
    public string? Purpose { get; init; }
    /// <summary>The run, the task and the go at it this is made for, as the journal's reservation names them.</summary>
    public string? RunId { get; init; }
    public string? TaskId { get; init; }
    public string? AttemptId { get; init; }
    /// <summary>A build made once (<see cref="AppSessions.BuildOnceAsync"/>) for this session to start from in place of building its own.</summary>
    public AppSharedBuild? Build { get; init; }
}

/// <summary>A person's word that they asked for an application to be built and started, now.</summary>
internal sealed class AppAttendance
{
    private AppAttendance(string surface, DateTime at) => (Surface, At) = (surface, at);

    /// <summary>Where the person said it (a control's name).</summary>
    public string Surface { get; }
    public DateTime At { get; }

    /// <summary>
    /// For the person's own controls only: the handler of a click, a key or a typed command of the person's. Nothing
    /// that runs by itself (a scheduler, a watch, a worker's request, a recovery) calls this.
    /// </summary>
    public static AppAttendance ByPerson(string surface) => new(surface, DateTime.UtcNow);
}

/// <summary>Which build answered one go, and as which process, as the host saw it; with a check value only the host can make.</summary>
internal sealed record AppGoObserved(string InvocationId, string SessionId, string Commit, string Build, string Process, string Check);

/// <summary>A build made once, for several sessions to start from.</summary>
internal sealed class AppSharedBuild : IAsyncDisposable
{
    internal AppSharedBuild() { }
    public string Commit => "";
    public string Digest => "";
    public AppSessionReport Report => throw new NotSupportedException("Not there yet.");
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>What the application wrote in the file it was given to say it is ready (<see cref="AppPlaceholder.Ready"/>): where it listens, its process and the go's id as it was told it.</summary>
internal sealed record AppSessionReported(string Url, int Port, int Pid, string Instance);

/// <summary>
/// What a driver is given: the application it may drive and nothing else. The address is the one the session
/// verified, on this computer; the driver goes nowhere else.
/// </summary>
/// <param name="Origin">Where the application answers (http://127.0.0.1:PORT/); null for one that has no address (a window).</param>
/// <param name="ProcessId">The application's process, started at <paramref name="StartedAt"/>.</param>
/// <param name="DriverFolder">A folder of the driver's own, empty, removed with the session: where a browser's profile goes.</param>
/// <param name="Environment">What a process the driver starts is started with (<see cref="AppSessionRole.Driver"/>).</param>
/// <param name="Owns">Whether a process is the application's: the one started or one it started. What a window is matched by.</param>
/// <param name="Done">The driver says it saw one of its own duties done (<see cref="AppCleanupDuty.CloseBrowserContext"/>, <see cref="AppCleanupDuty.CloseWindow"/>).</param>
internal sealed record AppBound(Uri? Origin, string InvocationId, int ProcessId, DateTime StartedAt, string DriverFolder, IReadOnlyDictionary<string, string> Environment, Func<int, bool> Owns, Action<string> Done);

/// <summary>One file of what was built: its path from the copy's top, the SHA-256 of its contents, its size.</summary>
internal sealed record AppBuiltFile(string Path, string Digest, long Bytes);

/// <summary>
/// What was built to be started: the file the launch names in the copy (an entry assembly, a program) and every
/// file beside and below it (what it loads, its settings, its static files). Its <see cref="Digest"/> is what
/// "the build" means in evidence: one file changed, added or gone, and it is another.
/// </summary>
/// <param name="Entry">The file the launch names, from the copy's top.</param>
internal sealed record AppBuildManifest(string Entry, IReadOnlyList<AppBuiltFile> Files)
{
    public const string Record = "appBuild";
    /// <summary>The most files listed. A target with more isn't listed, and so isn't proven.</summary>
    public const int MaxFiles = 5000;

    public JsonObject ToJson() => new()
    {
        ["entry"] = Entry,
        ["files"] = new JsonArray([.. Files.Select(f => (JsonNode)new JsonObject { ["path"] = f.Path, ["digest"] = f.Digest, ["bytes"] = f.Bytes })]),
    };

    public string Digest => Canonical.Digest(Record, ToJson());

    /// <summary>The target as it is in <paramref name="copy"/> now; null, with why, when the entry isn't there or it can't all be read.</summary>
    public static AppBuildManifest? Of(string copy, string entry, out string? why)
    {
        why = null;
        try
        {
            var file = Path.Combine([copy, .. entry.Split('/')]);
            if (!File.Exists(file)) { why = $"{entry} isn't in the copy."; return null; }
            var folder = Path.GetDirectoryName(file)!;
            var files = new List<AppBuiltFile>();
            foreach (var f in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
            {
                if (files.Count >= MaxFiles) { why = $"More than {MaxFiles} files are beside {entry}: too many to list, so what was started can't be said to be what was built."; return null; }
                if (OriginPaths.HashOf(f) is not { } hash) { why = $"{Path.GetRelativePath(copy, f)} couldn't be read."; return null; }
                files.Add(new AppBuiltFile(Path.GetRelativePath(copy, f).Replace('\\', '/'), "sha256:" + hash, new FileInfo(f).Length));
            }
            return new AppBuildManifest(entry, [.. files.OrderBy(f => f.Path, StringComparer.Ordinal)]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { why = $"What was built couldn't be read: {ex.Message}"; return null; }
    }
}

/// <summary>How the build was made: from what, by which command, and what came of it.</summary>
/// <param name="Command">The profile's build as it was run; null when the profile builds nothing.</param>
/// <param name="Executable">The program it resolved to, by its whole path.</param>
/// <param name="CommandIdentity">A digest of the program (its path and contents), the arguments and the environment it ran with.</param>
/// <param name="Manifest">What was built to be started; its digest is <see cref="AppObserved.Build"/>.</param>
internal sealed record AppSessionBuild(string Commit, string Tree, AppCommand? Command, string? Executable, string? CommandIdentity, int? ExitCode, long DurationMs, AppBuildManifest? Manifest)
{
    public string? Inputs { get; init; }
    public string? ExecutableDigest { get; init; }
    public bool Shared { get; init; }
}

/// <summary>What was actually started: the command as handed to the system, where, and the process that came of it.</summary>
/// <param name="Artifact">The built file the launch names, by its whole resolved path, with <paramref name="ArtifactDigest"/> its contents as they were when it was started.</param>
/// <param name="Group">An <see cref="AppProcessGroup"/>.</param>
internal sealed record AppSessionLaunch(AppCommand Command, string Executable, string Folder, int ProcessId, DateTime StartedAt, string Group, string Artifact, string ArtifactDigest)
{
    public string? ExecutableDigest { get; init; }
}

/// <summary>What was seen of the application being the one started.</summary>
/// <param name="Listener">An <see cref="AppListener"/>, with <paramref name="ListenerProcesses"/> who listens there.</param>
/// <param name="Echoed">Whether what answered said this go's id and the process's number back.</param>
/// <param name="WorkingFolder">"copy" when the process is seen to work in the copy, "other" when somewhere else, "notObservable" where this system doesn't say.</param>
internal sealed record AppSessionReadiness(string? Origin, int? Port, int? ReportedPid, string Listener, IReadOnlyList<int> ListenerProcesses, bool Echoed, string WorkingFolder)
{
    public bool Loopback { get; init; } = true;
}

/// <summary>Everything a session has to say of itself, for whoever makes evidence of it. It holds no verdict on the application.</summary>
/// <param name="Stage">An <see cref="AppSessionStage"/>: how far it got.</param>
/// <param name="Outcome">An <see cref="AppSessionOutcome"/>, with <paramref name="Reason"/> (an <see cref="AppSessionReason"/>, null for ok) and <paramref name="Why"/> in words.</param>
/// <param name="Completion">An <see cref="AppCompletion"/>, as far as the session can say: a driver may still say less of its own go.</param>
/// <param name="Cleanup">An <see cref="AppCleanup"/>: <see cref="AppCleanup.NotRun"/> until the session is stopped or when nothing was started.</param>
/// <param name="Observed">The process and the build by their digests, each null where it wasn't seen.</param>
/// <param name="Leased">The named resources it held, in the one order they were taken in.</param>
/// <param name="Quarantined">What was set aside because whether it was put away isn't known.</param>
/// <param name="Timings">How long each part took, in milliseconds, by name.</param>
internal sealed record AppSessionReport(string SessionId, string InvocationId, string Stage, string Outcome, string? Reason, string? Why, string Completion, string Cleanup, AppObserved Observed,
    AppSessionBuild? Build, AppSessionLaunch? Launch, AppSessionReadiness? Readiness, IReadOnlyList<string> Leased, IReadOnlyList<string> Quarantined,
    string Output, string Error, long OutputDropped, string BuildOutput, long BuildOutputDropped, int? ExitCode, IReadOnlyDictionary<string, long> Timings, string Root)
{
    /// <summary>What the go was for, the reservation it was made under and where the person asked for it.</summary>
    public string? Purpose { get; init; }
    public string? Reservation { get; init; }
    public string? Attended { get; init; }
    /// <summary>What the journal answered when it was told the go ended, where it refused.</summary>
    public string? Journal { get; init; }
    /// <summary>What this session could not look at, in words.</summary>
    public IReadOnlyList<string> Unverified { get; init; } = [];
    /// <summary>Which build answered this go and as which process; null unless the driver ran to its end against the one application.</summary>
    public AppGoObserved? Go { get; init; }

    public JsonObject ToJson() => new()
    {
        ["session"] = SessionId, ["invocation"] = InvocationId, ["stage"] = Stage, ["outcome"] = Outcome, ["reason"] = Reason, ["why"] = Why, ["completion"] = Completion, ["cleanup"] = Cleanup,
        ["observed"] = new JsonObject { ["process"] = Observed.Process, ["build"] = Observed.Build },
        ["build"] = Build == null ? null : new JsonObject
        {
            ["commit"] = Build.Commit, ["tree"] = Build.Tree, ["command"] = Build.Command?.ToJson(), ["executable"] = Build.Executable, ["commandIdentity"] = Build.CommandIdentity,
            ["exitCode"] = Build.ExitCode, ["durationMs"] = Build.DurationMs, ["manifest"] = Build.Manifest?.ToJson(), ["digest"] = Build.Manifest?.Digest,
        },
        ["launch"] = Launch == null ? null : new JsonObject
        {
            ["command"] = Launch.Command.ToJson(), ["executable"] = Launch.Executable, ["folder"] = Launch.Folder, ["pid"] = Launch.ProcessId, ["startedAt"] = FactRules.Time(Launch.StartedAt),
            ["group"] = Launch.Group, ["artifact"] = Launch.Artifact, ["artifactDigest"] = Launch.ArtifactDigest,
        },
        ["readiness"] = Readiness == null ? null : new JsonObject
        {
            ["origin"] = Readiness.Origin, ["port"] = Readiness.Port, ["reportedPid"] = Readiness.ReportedPid, ["listener"] = Readiness.Listener,
            ["listenerProcesses"] = new JsonArray([.. Readiness.ListenerProcesses.Select(p => (JsonNode)p)]), ["echoed"] = Readiness.Echoed, ["workingFolder"] = Readiness.WorkingFolder,
        },
        ["leased"] = FactRules.Array(Leased), ["quarantined"] = FactRules.Array(Quarantined), ["exitCode"] = ExitCode,
        ["outputDropped"] = OutputDropped, ["buildOutputDropped"] = BuildOutputDropped,
        ["timings"] = new JsonObject(Timings.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => KeyValuePair.Create(t.Key, (JsonNode?)t.Value))),
    };
}

/// <summary>
/// One application built from one commit, started and held still for one go of a driver, by the host. The host
/// does every part itself (<see cref="AppSessions"/> makes it): the clean copy, the build, the start, saying which
/// process it is, and putting it all away. The application under test, the commit and the scenario say none of it.
/// </summary>
/// <remarks>
/// <para>In order: <see cref="AppSessions.PrepareAsync"/>, <see cref="BuildAsync"/>, <see cref="StartAsync"/>,
/// <see cref="WaitReadyAsync"/>, <see cref="DriveAsync"/>, <see cref="Collect"/>, <see cref="StopAsync"/>, and
/// disposing it, which stops it if nobody did. A part asked for after the session came to something other than ok
/// does nothing: what it came to stands, and stopping is all that is left.</para>
/// <para>The application is taken for the one that was started only on all of these together: the process started
/// here is still that process (its number, the moment it started, its program); what the launch names in the copy
/// is, file for file, what was built; whatever listens on the port it reported is a process of the session's own
/// group, by the system's word; and asked who it is, it says this go's id back, which it was told as it started and
/// nothing started earlier can know. A port that answers, a 200 or anything the application says of its own build
/// is none of that.</para>
/// <para>A folder of its own is not a sandbox, and none of this is a security boundary: see <see cref="AppSessionEnvironment"/>.</para>
/// </remarks>
internal sealed class AppSession : IAsyncDisposable
{
    private readonly AppSessions host;
    private readonly AppSessionRequest request;
    private readonly CancellationTokenSource stopping = new();
    private readonly SemaphoreSlim cleaning = new(1, 1);
    private readonly object gate = new();
    private readonly Dictionary<string, long> timings = new(StringComparer.Ordinal);
    private readonly HashSet<string> done = new(StringComparer.Ordinal);
    private readonly List<string> quarantined = [];

    private string stage = AppSessionStage.Created, cleanup = AppCleanup.NotRun;
    private string? outcome, reason, why;
    private AppSessionFolders? folders;
    private string? tree, entry, ready, index;
    private AppCommand? build, launch;
    private IDisposable? lease;
    private List<string> leased = [];
    private AppSessionProcess? builder, app;
    private AppSessionBuild? built;
    private AppSessionLaunch? launched;
    private AppSessionReadiness? readiness;
    private AppSessionReported? reported;
    private AppObserved observed = new(null, null);
    private HttpClient? http;
    private bool begun, cleaned, abandoned, driven;

    internal AppSession(AppSessions host, AppSessionRequest request)
    {
        (this.host, this.request) = (host, request);
        SessionId = "s-" + Guid.NewGuid().ToString("N")[..16];
    }

    public string SessionId { get; }
    public string InvocationId => request.InvocationId;
    /// <summary>An <see cref="AppSessionStage"/>.</summary>
    public string Stage { get { lock (gate) return stage; } }
    /// <summary>An <see cref="AppSessionOutcome"/>: ok for as long as nothing went wrong.</summary>
    public string Outcome { get { lock (gate) return outcome ?? AppSessionOutcome.Ok; } }
    /// <summary>The session's own folder, once it is prepared; null before, and when it was refused first.</summary>
    public AppSessionFolders? Folders => folders;

    private bool Ended { get { lock (gate) return outcome != null; } }

    /// <summary>What the session came to, said once: the first thing that went wrong is what it came to.</summary>
    private void End(string to, string because, string words)
    {
        lock (gate) if (outcome == null) (outcome, reason, why) = (to, because, words);
    }

    private void Reach(string next) { lock (gate) stage = next; }

    private void Took(string what, Stopwatch watch) { lock (gate) timings[what] = watch.ElapsedMilliseconds; }

    private AppSessionLimits Limits => request.Limits;
    private string Mode => request.Attended != null ? AppSessionMode.Attended : AppSessionMode.Unattended;

    // ---------------------------------------------------------------- prepare

    /// <summary>Whether a link at <paramref name="path"/> (from the copy's top) that points to <paramref name="target"/> leads out of the copy.</summary>
    internal static bool LeadsOut(string path, string target, IReadOnlyDictionary<string, string> links) => LeadsOut(path, target);

    internal static bool LeadsOut(string path, string target)
    {
        if (target.Length == 0 || target[0] is '/' or '\\' || target.Length > 1 && target[1] == ':') return true;
        var depth = path.Split('/').Length - 1;
        foreach (var part in target.Split('/', '\\'))
        {
            if (part is "" or ".") continue;
            if (part == "..") { if (--depth < 0) return true; }
            else depth++;
        }
        return false;
    }

    /// <summary>
    /// Why a filled-in command may not be started, as a reason and words; null when every path it names stays in
    /// the session's folder. An argument is taken for a path when it is a whole one, or goes up with "..", by
    /// itself or after an "=".
    /// </summary>
    internal static (string Reason, string Why)? Outside(AppCommand filled, string what, string root, string copy)
    {
        foreach (var argument in filled.Arguments)
            foreach (var text in argument.Contains('=') ? new[] { argument, argument[(argument.IndexOf('=') + 1)..] } : [argument])
            {
                if (text.Length == 0) continue;
                try
                {
                    if (Path.IsPathFullyQualified(text))
                    {
                        if (!OriginPaths.Inside(Path.GetFullPath(text), root))
                            return (AppSessionReason.OutputOutsideRoot, $"{what} names {text}, which is outside the session's own folder. Everything it reads and writes by name is in that folder: the copy, the store, its temporary files.");
                    }
                    else if (text.Split('/', '\\').Contains("..") && !OriginPaths.Inside(Path.GetFullPath(Path.Combine(copy, text)), root))
                        return (AppSessionReason.EscapingPath, $"{what} names {text}, which leads out of the session's own folder.");
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { /* not a path */ }
            }
        return null;
    }

    internal async Task PrepareAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        var token = linked.Token;
        void Refuse(string because, string words) => End(AppSessionOutcome.Refused, because, words);
        try
        {
            var (spec, profile) = (request.Pinned.Spec, request.Pinned.Profile);
            if (!spec.Pinned) { Refuse(AppSessionReason.NotPinned, "The scenario doesn't say which versions it runs with, or nobody approved it. Only an approved scenario says what may be built and started."); return; }
            if (Mode is not (AppSessionMode.Attended or AppSessionMode.Unattended)) { Refuse(AppSessionReason.Invalid, $"\"{Mode}\" is not a way a session is run ({AppSessionMode.Attended}, {AppSessionMode.Unattended})."); return; }
            if (Mode == AppSessionMode.Unattended && AppSessionIsolation.Unavailable is { } open) { Refuse(AppSessionReason.IsolationUnavailable, open); return; }
            if (request.InvocationId.Length is 0 or > 80 || !request.InvocationId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') || !char.IsAsciiLetterOrDigit(request.InvocationId[0]))
            { Refuse(AppSessionReason.Invalid, "The go's id is letters, digits and . _ - (at most 80): it is given to the application as an argument and names the file it answers in."); return; }
            if (request.Port is < 0 or > 65535 || !request.ReadinessPath.StartsWith('/') || request.ReadinessPath.StartsWith("//", StringComparison.Ordinal) || request.ReadinessPath.Any(c => c <= ' ' || c == '\\')
                || new[] { Limits.Build, Limits.Startup, Limits.Interaction, Limits.Cleanup }.Any(l => l <= TimeSpan.Zero) || Limits.KeepHead < 0 || Limits.KeepTail < 1)
            { Refuse(AppSessionReason.Invalid, "The port is 0 to 65535, where the application answers who it is is a path on it, and each time limit is more than nothing."); return; }

            if (AppPlaces.Misplaced(host.Store.Folder, [request.Repo, .. request.Checkouts], "A session's copy and what it builds") is { } misplaced) { Refuse(AppSessionReason.Misplaced, misplaced + " Nothing is built or started in a folder the work is done in."); return; }

            // What ties an answer to what was built: the file in the copy that the launch names.
            const string inCopy = "{" + AppPlaceholder.Copy + "}/";
            entry = profile.Launch.Executable.StartsWith(inCopy, StringComparison.Ordinal) ? profile.Launch.Executable[inCopy.Length..]
                : profile.Launch.Arguments.FirstOrDefault(a => a.StartsWith(inCopy, StringComparison.Ordinal))?[inCopy.Length..];
            if (entry == null || !FactRules.Path(entry) || entry.Split('/').Contains(".."))
            { Refuse(AppSessionReason.NoTarget, $"The profile {profile.Id} starts nothing that is named in the copy ({inCopy}…), so nothing would tie what answers to what was built from this commit. A launcher that starts something else can't be vouched for."); return; }
            var listens = profile.Kind is AppKind.Api or AppKind.Browser;
            if (listens && !profile.Launch.Arguments.Any(a => a.Contains("{" + AppPlaceholder.Ready + "}", StringComparison.Ordinal)))
            { Refuse(AppSessionReason.NoPrivateChannel, $"The profile {profile.Id} doesn't give the application the file to say where it listens in ({{{AppPlaceholder.Ready}}}). A port that answers says nothing of who answers, so nothing is started that way."); return; }

            var wanted = spec.Resources.Select(CheckLeases.KeyOf).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (host.Store.Quarantined().FirstOrDefault(q => wanted.Contains(q.Resource)) is { } aside)
            { Refuse(AppSessionReason.Quarantined, $"\"{aside.Resource}\" was set aside after an earlier session ({aside.SessionId}): {aside.Why} Nothing that needs it is started until someone has looked and released it."); return; }

            // The commit, by its whole id, and its tree.
            if (!GitIds.Full(request.Commit)) { Refuse(AppSessionReason.CommitUnknown, "The commit is named by its whole id: a branch or a short name can come to mean another commit."); return; }
            var named = await GitService.RunAsync(request.Repo, ["rev-parse", "--verify", "-q", "--end-of-options", request.Commit + "^{commit}"], ct: token);
            var treeOf = named.Ok && named.Text.Trim() == request.Commit ? await GitService.RunAsync(request.Repo, ["rev-parse", "--verify", "-q", "--end-of-options", request.Commit + "^{tree}"], ct: token) : null;
            if (treeOf is not { Ok: true } || treeOf.Text.Trim() is not { Length: >= 40 } found)
            { Refuse(AppSessionReason.CommitUnknown, "That commit isn't in the repository, or Git couldn't read it."); return; }
            tree = found;

            // What the commit would bring that isn't its own files: another repository's, or a link out of the copy.
            var listed = await GitService.RunAsync(request.Repo, ["ls-tree", "-r", "-z", "--full-tree", tree], maxOutputBytes: 64 << 20, ct: token);
            if (!listed.Ok || listed.Truncated) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "Git couldn't list the commit's files" + (listed.Truncated ? ": there are too many." : ": " + listed.Error.Trim())); return; }
            var links = 0;
            foreach (var line in listed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var tab = line.IndexOf('\t');
                var meta = tab > 0 ? line[..tab].Split(' ') : [];
                if (meta.Length != 3) continue;
                var path = line[(tab + 1)..];
                if (meta[0] == "160000")
                { Refuse(AppSessionReason.UnapprovedDependency, $"{path} is another repository the commit points to (a submodule). Its files are not the commit's, nobody approved them, and nothing is fetched for a build here."); return; }
                if (meta[0] != "120000") continue;
                if (++links > 500) { Refuse(AppSessionReason.EscapingPath, "The commit holds more than 500 links: too many to follow each to where it leads."); return; }
                var target = await GitService.RunAsync(request.Repo, ["cat-file", "blob", meta[2]], maxOutputBytes: 8192, ct: token);
                if (!target.Ok || target.Truncated || LeadsOut(path, target.Text))
                { Refuse(AppSessionReason.EscapingPath, $"{path} is a link that leads out of the commit's own files. A copy with it in would reach whatever is there on this computer."); return; }
            }

            // The session's own folder, by its real path, with the copy and everything the application writes inside it.
            var root = host.Store.RootOf(SessionId);
            folders = new AppSessionFolders(root, Path.Combine(root, "copy"), Path.Combine(root, "store"), Path.Combine(root, "home"), Path.Combine(root, "tmp"), Path.Combine(root, "driver"), Path.Combine(root, "packages"));
            ready = Path.Combine(folders.Store, $"ready-{request.InvocationId}.json");
            var values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [AppPlaceholder.Copy] = folders.Copy, [AppPlaceholder.Store] = folders.Store, [AppPlaceholder.Fixture] = spec.Fixture,
                [AppPlaceholder.Port] = request.Port.ToString(CultureInfo.InvariantCulture), [AppPlaceholder.Invocation] = request.InvocationId, [AppPlaceholder.Ready] = ready,
            };
            foreach (var (command, what) in new[] { (profile.Build, $"What builds the profile {profile.Id}"), (profile.Launch, $"What starts the profile {profile.Id}") })
            {
                if (command == null) continue;
                if (command.Problem(what) is { } unfit) { Refuse(unfit.Code, unfit.Why); return; }
                var filled = command.With(values);
                if (filled.Value is not { } whole) { Refuse(filled.Code!, filled.Why!); return; }
                if (Outside(whole, what, root, folders.Copy) is { } outside) { Refuse(outside.Reason, outside.Why); return; }
                if (command == profile.Launch) launch = whole;
                else build = whole;
            }

            // What it needs to itself, taken once, in one order, and held until the session is put away.
            leased = [.. wanted.Except(request.Held.Select(CheckLeases.KeyOf), StringComparer.Ordinal)];
            lease = await CheckLeases.AcquireAsync(leased, token, name => host.Waiting?.Invoke(name));

            foreach (var folder in new[] { folders.Copy, folders.Store, folders.Home, folders.Temp, folders.Driver }) Directory.CreateDirectory(folder);
            host.Store.Write(Record(AppSessionRecorded.Prepared));
            // The commit's files, written out through an index of the session's own: the repository's index, folder and branches aren't involved.
            index = Path.Combine(root, "copy.index");
            var env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index, ["GIT_WORK_TREE"] = folders.Copy };
            var read = await GitService.RunAsync(request.Repo, ["read-tree", tree], environment: env, ct: token);
            var written = read.Ok ? await GitService.RunAsync(request.Repo, ["checkout-index", "-a", "-u"], environment: env, timeout: TimeSpan.FromMinutes(10), ct: token) : read;
            if (!written.Ok) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The commit's files couldn't be written out to build: " + written.Error.Trim()); return; }
            Reach(AppSessionStage.Prepared);
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the session was being prepared."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The session's folder couldn't be made: " + ex.Message); }
        finally { Took("prepareMs", watch); }
    }

    private AppSessionRecord Record(string state) => new(SessionId, request.InvocationId, request.Reservation, folders!.Root, state, Environment.ProcessId, AppSessions.HostStarted,
        app?.Pid, app?.StartedAt.Ticks, app?.Executable, app?.Group, reported?.Port ?? (request.Port > 0 ? request.Port : null), leased, DateTime.UtcNow);

    // ---------------------------------------------------------------- build

    /// <summary>
    /// Runs the profile's build in the copy, within its own time, and lists what it built to be started. A profile
    /// that builds nothing has what the commit itself holds listed.
    /// </summary>
    public async Task<AppSession> BuildAsync(CancellationToken ct = default)
    {
        if (Ended || Stage != AppSessionStage.Prepared) return this;
        var watch = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        try
        {
            string? program = null, identity = null;
            int? exit = null;
            if (build != null)
            {
                var environment = AppSessionEnvironment.For(AppSessionRole.Builder, folders!, host.Parent, request.PackageCache);
                builder = AppSessionProcess.Start(build, folders!.Copy, environment, Limits.KeepHead, Limits.KeepTail, out var problem, out var missing, e => host.Environments?.Invoke(AppSessionRole.Builder, e));
                if (builder == null) { End(AppSessionOutcome.Unavailable, missing ? AppSessionReason.ExecutableMissing : AppSessionReason.NoProcessGroup, problem!); return this; }
                builder.Ask();   // nothing to ask a build: one that waits for an answer ends rather than hangs
                program = builder.Executable;
                identity = Canonical.Digest("appBuildCommand", new JsonObject
                {
                    ["executable"] = program, ["executableDigest"] = OriginPaths.HashOf(program), ["arguments"] = FactRules.Array(build.Arguments), ["environment"] = AppSessionEnvironment.Digest(environment),
                });
                var within = await Task.WhenAny(builder.Exited, Task.Delay(Limits.Build, linked.Token)) == builder.Exited;
                exit = builder.ExitCode;
                // Whatever the build left running is the session's, and is ended with it: nothing of it holds the copy while the application runs.
                var left = await builder.StopAsync(TimeSpan.Zero, Limits.Cleanup);
                linked.Token.ThrowIfCancellationRequested();
                if (!within) { End(AppSessionOutcome.BuildFailed, AppSessionReason.BuildTimeout, $"The build was stopped after {Limits.Build.TotalSeconds:N0} s without finishing. It wrote last: {builder.Output.End()}"); return this; }
                if (exit != 0) { End(AppSessionOutcome.BuildFailed, AppSessionReason.BuildExit, $"The build ended with {exit}. It wrote last: {builder.Output.End()} {builder.Error.End()}".TrimEnd()); return this; }
                if (left != AppCleanup.Complete) { End(AppSessionOutcome.Inconclusive, AppSessionReason.ProcessChanged, "Something the build started is still running, or can't be seen to have ended, so what it left in the copy may still change."); return this; }
                // What was built has to be built from the commit's files as they are: a build that rewrites them built something else.
                var env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index, ["GIT_WORK_TREE"] = folders.Copy };
                var changed = await GitService.RunAsync(request.Repo, ["diff-files", "--name-only", "-z"], environment: env, maxOutputBytes: 1 << 20, ct: linked.Token);
                if (!changed.Ok || changed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 })
                {
                    End(AppSessionOutcome.UnprovenTarget, AppSessionReason.BuildChangedSources, changed.Ok
                        ? $"The build changed files of the commit it was building ({string.Join(", ", changed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries).Take(5))}), so what it built isn't that commit."
                        : "Git couldn't confirm the commit's files were left as they were: " + changed.Error.Trim());
                    return this;
                }
            }
            var manifest = AppBuildManifest.Of(folders!.Copy, entry!, out var unread);
            built = new AppSessionBuild(request.Commit, tree!, build, program, identity, exit, watch.ElapsedMilliseconds, manifest);
            if (manifest == null) { End(build != null ? AppSessionOutcome.BuildFailed : AppSessionOutcome.Refused, AppSessionReason.TargetMissing, $"What the profile starts was not there after the build: {unread}"); return this; }
            observed = observed with { Build = manifest.Digest };
            Reach(AppSessionStage.Built);
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the application was being built."); }
        finally { Took("buildMs", watch); }
        return this;
    }

    // ---------------------------------------------------------------- start

    /// <summary>
    /// Starts the application: what the profile says, in the copy, in a group of the session's own, with the
    /// journal's leave where the go was reserved. It is noted for a restart before it is done.
    /// </summary>
    public Task<AppSession> StartAsync(CancellationToken ct = default)
    {
        if (Ended || Stage != AppSessionStage.Built) return Task.FromResult(this);
        var watch = Stopwatch.StartNew();
        try
        {
            if (ct.IsCancellationRequested || stopping.IsCancellationRequested) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped before the application was started."); return Task.FromResult(this); }
            if (request.Port > 0 && host.PortCheck && !AppSessionNative.Free(request.Port))
            {
                var there = AppSessionNative.Listener(request.Port, _ => false, []);
                End(AppSessionOutcome.Unavailable, AppSessionReason.PortTaken, $"Port {request.Port} is already listened on{(there.Processes.Count > 0 ? $" by process {string.Join(", ", there.Processes)}" : "")}, which this session didn't start. Nothing was started: whatever answers there is not this application.");
                return Task.FromResult(this);
            }
            // What is about to be started is still what was built.
            if (AppBuildManifest.Of(folders!.Copy, entry!, out _)?.Digest != built!.Manifest!.Digest)
            { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.TargetChanged, "What was built changed before it was started."); return Task.FromResult(this); }

            host.Store.Write(Record(AppSessionRecorded.Launching));
            if (request.Reservation is { } reservation)
            {
                if (host.Journal == null) { End(AppSessionOutcome.Refused, AppSessionReason.NotReserved, "The go names a reservation and there is no journal to ask leave of, so it isn't started."); return Task.FromResult(this); }
                var leave = host.Journal.BeginInvocation(reservation);
                if (!leave.Ok || leave.Replayed) { End(AppSessionOutcome.Refused, AppSessionReason.NotReserved, $"The journal gave no leave to start this go ({leave.Code ?? "already started"}): {leave.Message ?? "it is noted as started already."} A go is started once."); return Task.FromResult(this); }
                begun = true;
            }
            var environment = AppSessionEnvironment.For(AppSessionRole.Application, folders, host.Parent);
            app = AppSessionProcess.Start(launch!, folders.Copy, environment, Limits.KeepHead, Limits.KeepTail, out var problem, out var missing, e => host.Environments?.Invoke(AppSessionRole.Application, e));
            if (app == null) { End(AppSessionOutcome.Unavailable, missing ? AppSessionReason.ExecutableMissing : AppSessionReason.NoProcessGroup, problem!); return Task.FromResult(this); }
            host.Store.Write(Record(AppSessionRecorded.Running));
            var artifact = Path.Combine([folders.Copy, .. entry!.Split('/')]);
            launched = new AppSessionLaunch(launch!, app.Executable, folders.Copy, app.Pid, app.StartedAt, app.Group, artifact, built.Manifest.Files.First(f => f.Path == entry).Digest);
            Reach(AppSessionStage.Started);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The session couldn't be noted before its application was started, so it wasn't: " + ex.Message); }
        finally { Took("startMs", watch); }
        return Task.FromResult(this);
    }

    // ---------------------------------------------------------------- ready

    private AppSessionReported? ReadReported()
    {
        try
        {
            using var file = new FileStream(ready!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > 64 * 1024) return null;
            using var doc = JsonDocument.Parse(file);
            var o = doc.RootElement;
            return o.ValueKind == JsonValueKind.Object && o.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String && o.TryGetProperty("port", out var port) && port.TryGetInt32(out var p)
                && o.TryGetProperty("pid", out var pid) && pid.TryGetInt32(out var id) && o.TryGetProperty("instance", out var instance) && instance.ValueKind == JsonValueKind.String
                ? new AppSessionReported(url.GetString()!, p, id, instance.GetString()!) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    private const string Echoed = "echoed", Other = "other", Redirect = "redirect", NotYet = "notYet";

    /// <summary>Asks what listens at <paramref name="origin"/> who it is, carrying this go's id, following nothing. What came of it, and for an answer that isn't this application's, what it said.</summary>
    private async Task<(string Result, string? Said)> ChallengeAsync(Uri origin, int pid, CancellationToken ct)
    {
        http ??= new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(2) }) { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 64 * 1024 };
        try
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, new Uri(origin, request.ReadinessPath));
            ask.Headers.TryAddWithoutValidation("LlamaTree-Invocation", request.InvocationId);
            using var reply = await http.SendAsync(ask, ct);
            var status = (int)reply.StatusCode;
            if (status is >= 300 and < 400) return (Redirect, $"{status} to {reply.Headers.Location}");
            if (status != 200) return (NotYet, status.ToString(CultureInfo.InvariantCulture));
            var text = await reply.Content.ReadAsStringAsync(ct);
            try
            {
                using var doc = JsonDocument.Parse(text);
                var o = doc.RootElement;
                var same = o.ValueKind == JsonValueKind.Object && o.TryGetProperty("instance", out var instance) && instance.ValueKind == JsonValueKind.String && instance.GetString() == request.InvocationId
                    && o.TryGetProperty("pid", out var said) && said.TryGetInt32(out var id) && id == pid;
                return same ? (Echoed, null) : (Other, text.Length > 200 ? text[..200] + "…" : text);
            }
            catch (JsonException) { return (Other, "200, and nothing that says who answers"); }
        }
        catch (HttpRequestException ex) { return (NotYet, ex.Message); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (NotYet, "no answer in time"); }
    }

    /// <summary>The process as it is now, when it is still the one started; and for a web application who listens and whether it still says this go's id. Why not, as a session's end, or null.</summary>
    private async Task<(string Outcome, string Reason, string Why)?> IdentifyAsync(string when, CancellationToken ct, bool starting = false)
    {
        if (app!.Look() == null)
            return app.HasExited ? (AppSessionOutcome.Incomplete, AppSessionReason.ExitedDuringExercise, $"The application ended ({app.ExitCode}) {when}. It wrote last: {app.Error.End()}")
                : (AppSessionOutcome.UnprovenTarget, AppSessionReason.ProcessChanged, $"The process that was started is no longer the same one {when}: its number, the moment it started or the program it runs differs from what was started.");
        if (AppBuildManifest.Of(folders!.Copy, entry!, out _)?.Digest != built!.Manifest!.Digest)
            return (AppSessionOutcome.UnprovenTarget, AppSessionReason.TargetChanged, $"What was built is no longer, file for file, what it was {when}: what ran can't be said to be that build.");
        var folder = (host.WorkingFolderOf ?? WorkingFolder)(app.Pid);
        var works = folder == null ? "notObservable" : OriginPaths.Inside(folder, folders.Copy) && OriginPaths.Inside(folders.Copy, folder) ? "copy" : "other";
        if (readiness != null) readiness = readiness with { WorkingFolder = works };
        if (works == "other") return (AppSessionOutcome.UnprovenTarget, AppSessionReason.WrongWorkingFolder, $"The application works in {folder}, which is not the session's copy of the commit. What it reads from there is not what was built.");
        if (reported == null) return null;

        var origin = new Uri(reported.Url);
        var members = app.Members() ?? [];
        var listener = AppSessionNative.Listener(reported.Port, app.Owns, members);
        var (answer, said) = await ChallengeAsync(origin, reported.Pid, ct);
        readiness = new AppSessionReadiness(origin.GetLeftPart(UriPartial.Authority), reported.Port, reported.Pid, listener.State, listener.Processes, answer == Echoed, works);
        var who = listener.Processes.Count > 0 ? $" (process {string.Join(", ", listener.Processes.Where(p => p != 0))})" : "";
        if (answer == Other)
            return (AppSessionOutcome.UnprovenTarget, AppSessionReason.ChallengeFailed, $"What answers at {readiness.Origin} {when} did not say this go's id back; it said: {said}. It is another process (who listens there: {listener.State}{who}), and nothing it answers counts for this build.");
        if (answer != Echoed)
            return starting ? (AppSessionOutcome.StartupFailed, answer == Redirect ? AppSessionReason.Redirected : AppSessionReason.StartupTimeout, $"The application did not answer who it is {when} ({said}).")
                : (AppSessionOutcome.Inconclusive, AppSessionReason.ChallengeFailed, $"The application no longer answered who it is {when} ({said}), so whether it was still this build can't be said. Run the scenario again.");
        return listener.State switch
        {
            AppListener.Owned => null,
            AppListener.Unknown => (AppSessionOutcome.Inconclusive, AppSessionReason.ListenerUnknown, $"The application said this go's id back, and this computer wouldn't say which process listens on port {reported.Port}: {listener.Why} "
                + "Without that, something that passes requests on could stand in front of another build. Run it where the system lists listeners with their processes (Windows; Linux with /proc; macOS with lsof installed)."),
            _ => (AppSessionOutcome.UnprovenTarget, AppSessionReason.WrongListener, $"Port {reported.Port} is listened on by something this session didn't start{who} ({listener.State}), though this go's id was said back: what answers stands in front of the application, or beside it."),
        };
    }

    /// <summary>Where a process works, where this system says (Linux); null elsewhere.</summary>
    private static string? WorkingFolder(int pid)
    {
        if (!OperatingSystem.IsLinux()) return null;
        try { return Directory.ResolveLinkTarget($"/proc/{pid}/cwd", returnFinalTarget: true)?.FullName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Waits, within the time for starting, until the application has said where it listens in the file it was
    /// given, and is shown to be the one that was started (see the class). Ends the session as what it found
    /// otherwise: it ended first, it didn't answer in time, it answered with redirects, or what answers is
    /// something else.
    /// </summary>
    public async Task<AppSession> WaitReadyAsync(CancellationToken ct = default)
    {
        if (Ended || Stage != AppSessionStage.Started) return this;
        var watch = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        var token = linked.Token;
        var listens = request.Pinned.Profile.Kind is AppKind.Api or AppKind.Browser;
        var redirects = 0;
        string? last = null;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (app!.HasExited)
                {
                    await Task.WhenAny(app.Exited, Task.Delay(2000, token));
                    await Task.Delay(50, token);   // what it wrote last is read
                    var there = request.Port > 0 ? AppSessionNative.Listener(request.Port, _ => false, []) : null;
                    if (there is { State: AppListener.Foreign })
                        End(AppSessionOutcome.StartupFailed, AppSessionReason.WrongListener, $"The application ended with {app.ExitCode} before it was ready, and port {request.Port} is listened on by process {string.Join(", ", there.Processes)}, which this session didn't start. Whatever answers there is not this application. It wrote: {app.Error.End()}");
                    else End(AppSessionOutcome.StartupFailed, AppSessionReason.EarlyExit, $"The application ended with {app.ExitCode} before it was ready. It wrote: {app.Error.End()} {app.Output.End(200)}".TrimEnd());
                    return this;
                }
                if (watch.Elapsed >= Limits.Startup)
                {
                    End(AppSessionOutcome.StartupFailed, AppSessionReason.StartupTimeout, $"The application was not ready within {Limits.Startup.TotalSeconds:N1} s{(last != null ? $" ({last})" : reported == null && listens ? ": it never said where it listens" : "")}.");
                    return this;
                }
                if (listens && reported == null)
                {
                    if (ReadReported() is not { } said) { await Task.Delay(50, token); continue; }
                    said = host.Reported?.Invoke(said) ?? said;
                    // On this computer, by its number, and as the go that was started: anything else is not something a driver is sent to.
                    if (!Uri.TryCreate(said.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttp || url.Host != "127.0.0.1" || url.Port != said.Port || url.AbsolutePath != "/" || url.Query.Length > 0 || url.UserInfo.Length > 0)
                    { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.WrongListener, $"The application said it listens at {said.Url}, which is not a port of this computer named as http://127.0.0.1:PORT. A driver is sent nowhere else."); return this; }
                    if (said.Instance != request.InvocationId)
                    { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.ChallengeFailed, "The file the application was given to answer in names another go than this one. It wasn't written by what was started for this go."); return this; }
                    if (said.Pid != app.Pid && !app.Owns(said.Pid))
                    { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.ProcessChanged, $"The application says it is process {said.Pid}, which is neither the process that was started ({app.Pid}) nor one that process started. A launcher that hands over to something else has to stay where it can be seen."); return this; }
                    reported = said;
                    host.Store.Write(Record(AppSessionRecorded.Running));
                }
                if (await IdentifyAsync("as it started", token, starting: true) is { } not)
                {
                    // Not answering yet is waited out; a redirect is, a few times; anything else is what it is.
                    if (not.Reason == AppSessionReason.StartupTimeout) { last = not.Why; await Task.Delay(100, token); continue; }
                    if (not.Reason == AppSessionReason.Redirected && ++redirects < 3) { last = not.Why; await Task.Delay(100, token); continue; }
                    if (not.Reason == AppSessionReason.Redirected) End(AppSessionOutcome.StartupFailed, AppSessionReason.Redirected, $"Asked who it is, the application answered with a redirect {redirects} times ({not.Why}). Nothing is followed to somewhere else, so it never said.");
                    else if (not.Reason == AppSessionReason.ExitedDuringExercise) continue;   // it ended: said above, with how
                    else End(not.Outcome, not.Reason, not.Why);
                    return this;
                }
                readiness ??= new AppSessionReadiness(null, null, null, AppListener.NotApplicable, [], false, "notObservable");
                observed = observed with
                {
                    Process = Canonical.Digest("appProcess", new JsonObject
                    {
                        ["pid"] = app.Pid, ["startedAt"] = app.StartedAt.Ticks.ToString(CultureInfo.InvariantCulture), ["executable"] = app.Executable, ["executableDigest"] = OriginPaths.HashOf(app.Executable),
                        ["artifact"] = entry, ["artifactDigest"] = launched!.ArtifactDigest, ["invocation"] = request.InvocationId,
                    }),
                };
                Reach(AppSessionStage.Ready);
                return this;
            }
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the application was starting."); return this; }
        finally { Took("startupMs", watch); }
    }

    // ---------------------------------------------------------------- drive

    /// <summary>
    /// Runs <paramref name="driver"/> against the application, within the time for that. The application is shown
    /// to be the one started once more before the driver begins and once more when it has ended; if it ends under
    /// the driver, the driver is stopped. What the driver saw is the driver's to keep: the session says only
    /// whether what it was looking at was this build all along.
    /// </summary>
    public async Task<AppSession> DriveAsync(Func<AppBound, CancellationToken, Task> driver, CancellationToken ct = default)
    {
        if (Ended || Stage != AppSessionStage.Ready) return this;
        var watch = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
        try
        {
            if (await IdentifyAsync("before it was driven", linked.Token) is { } before) { End(before.Outcome, before.Reason, before.Why); return this; }
            var bound = new AppBound(reported == null ? null : new Uri(new Uri(reported.Url).GetLeftPart(UriPartial.Authority) + "/"), request.InvocationId, app!.Pid, app.StartedAt, folders!.Driver,
                AppSessionEnvironment.For(AppSessionRole.Driver, folders, host.Parent), app.Owns, duty => { lock (gate) done.Add(duty); });
            driven = true;
            limit.CancelAfter(Limits.Interaction);
            var driving = Task.Run(() => driver(bound, limit.Token), CancellationToken.None);
            var first = await Task.WhenAny(driving, app.Exited);
            if (first != driving) limit.Cancel();
            Exception? failed = null;
            try { await driving; }
            catch (OperationCanceledException) { }
            catch (Exception ex) { failed = ex; }
            if (first != driving) { End(AppSessionOutcome.Incomplete, AppSessionReason.ExitedDuringExercise, $"The application ended ({app.ExitCode}) while it was being driven. It wrote last: {app.Error.End()}"); return this; }
            linked.Token.ThrowIfCancellationRequested();
            if (limit.IsCancellationRequested) { End(AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, $"The driver was stopped after {Limits.Interaction.TotalSeconds:N0} s without finishing."); return this; }
            if (failed != null) { End(AppSessionOutcome.Incomplete, AppSessionReason.DriverFailed, $"The driver itself failed ({failed.GetType().Name}): {failed.Message}"); return this; }
            if (await IdentifyAsync("after it was driven", linked.Token) is { } after) { End(after.Outcome, after.Reason, after.Why); return this; }
            lock (gate) (stage, exercised) = (AppSessionStage.Exercised, true);
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the application was being driven."); }
        finally { Took("interactionMs", watch); }
        return this;
    }

    // ---------------------------------------------------------------- collect

    /// <summary>What the session has to say of itself now. Asked after <see cref="StopAsync"/>, it says what was put away.</summary>
    public AppSessionReport Collect()
    {
        lock (gate)
        {
            var now = outcome ?? AppSessionOutcome.Ok;
            // A session nobody drove to its end has not completed a go, whatever else is true of it.
            var completion = outcome != null ? AppSessionOutcome.Completion(now) : exercised ? AppCompletion.Complete : AppCompletion.Incomplete;
            return new AppSessionReport(SessionId, request.InvocationId, stage, now, reason, why, completion, cleanup, outcome is null or AppSessionOutcome.Incomplete or AppSessionOutcome.Interrupted ? observed : observed with { Process = null },
                built, launched, readiness, leased, [.. quarantined], app?.Output.ToString() ?? "", app?.Error.ToString() ?? "", (app?.Output.Dropped ?? 0) + (app?.Error.Dropped ?? 0),
                builder == null ? "" : builder.Output + builder.Error.ToString(), (builder?.Output.Dropped ?? 0) + (builder?.Error.Dropped ?? 0), app?.ExitCode, new Dictionary<string, long>(timings), folders?.Root ?? "");
        }
    }

    private bool exercised;

    // ---------------------------------------------------------------- stop

    private static bool Remove(string folder, TimeSpan within)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (!Directory.Exists(folder)) return true;
                foreach (var f in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                Directory.Delete(folder, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (watch.Elapsed >= within) return false;
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>
    /// Puts the session away, however far it got, and whoever asks: the one way out of every path. The application
    /// is asked to stop (its input is ended) and given half the time for cleaning up; then the session's own group
    /// is ended, and nothing outside it. The folder with the store and every profile in it is removed, what was
    /// held is given back, and where the go was begun in the journal and didn't finish, the journal is told. What
    /// can't be seen to have been put away is set aside (<see cref="AppSessionStore.Quarantine"/>), and nothing
    /// that names it is started again by itself. Asked again, it does nothing more.
    /// </summary>
    public async Task<AppSession> StopAsync()
    {
        lock (gate)
        {
            if (!exercised && outcome == null && stage != AppSessionStage.Stopped) (outcome, reason, why) = (AppSessionOutcome.Interrupted, AppSessionReason.Stopped, $"The session was stopped when it was {stage}, before a driver had finished with the application.");
        }
        stopping.Cancel();   // never disposed: it holds no timer, and whatever is asked of a stopped session still reads it
        await cleaning.WaitAsync();
        try
        {
            if (cleaned || abandoned) return this;
            cleaned = true;
            var watch = Stopwatch.StartNew();
            var half = TimeSpan.FromTicks(Math.Max(1, Limits.Cleanup.Ticks / 2));
            var processes = AppCleanup.NotRun;
            foreach (var p in new[] { app, builder })
            {
                if (p == null) continue;
                var how = await p.StopAsync(half, half);
                processes = processes is AppCleanup.NotRun or AppCleanup.Complete ? how : processes == AppCleanup.Failed || how == AppCleanup.Failed ? AppCleanup.Failed : AppCleanup.Uncertain;
            }
            // The port goes with the processes: once every process of the session is seen to have ended, nothing of it listens anywhere. (Another's listener on that port, there first or since, is not the session's to answer for.)
            http?.Dispose();
            app?.Dispose();
            builder?.Dispose();
            var removed = folders == null || processes is AppCleanup.Failed or AppCleanup.Uncertain || Remove(folders.Root, half);
            lease?.Dispose();

            var duties = driven ? request.Pinned.Driver.Cleanup.Where(d => d is AppCleanupDuty.CloseBrowserContext or AppCleanupDuty.CloseWindow).ToList() : [];
            string put;
            lock (gate)
                put = processes == AppCleanup.Failed ? AppCleanup.Failed
                    : processes == AppCleanup.Uncertain || !removed || duties.Any(d => !done.Contains(d)) ? AppCleanup.Uncertain
                    : processes == AppCleanup.NotRun && folders == null ? AppCleanup.NotRun : AppCleanup.Complete;

            if (put is AppCleanup.Failed or AppCleanup.Uncertain)
            {
                var what = processes == AppCleanup.Failed ? "a process it started is still running" : processes == AppCleanup.Uncertain ? "whether everything it started has ended can't be seen"
                    : !removed ? "its folder couldn't be removed" :"its driver didn't say it closed what it opened";
                var words = $"The session {SessionId} could not be put away: {what}. Look at what is left under {folders?.Root}, end it by hand if it is yours, and release this.";
                try
                {
                    foreach (var name in leased.Append("session:" + SessionId)) { host.Store.Quarantine(name, SessionId, words); quarantined.Add(name); }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            else if (folders != null) host.Store.Forget(SessionId);

            if (begun && Ended)
                host.Journal!.EndInvocation(request.Reservation!, InvocationState.Interrupted, why: $"The session ended as {Outcome} ({reason}) before its driver finished. Nothing is said of the application by it.");
            AppSessions.Live.TryRemove(SessionId, out _);
            lock (gate) (cleanup, stage) = (put, AppSessionStage.Stopped);
            Took("cleanupMs", watch);
        }
        finally { cleaning.Release(); }
        return this;
    }

    /// <summary>
    /// Lets go of everything without putting any of it away, as a LlamaTree that ended without warning would have,
    /// where the system doesn't end its processes for it: for a test of what the next start finds.
    /// </summary>
    internal void Abandon()
    {
        abandoned = true;
        app?.Abandon();
        builder?.Abandon();
        lease?.Dispose();
        AppSessions.Live.TryRemove(SessionId, out _);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }
}
