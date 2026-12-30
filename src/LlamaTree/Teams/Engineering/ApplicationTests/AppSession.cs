using System.Collections.Concurrent;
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
    public const string Expansion = "expansion", SharedBuildChanged = "sharedBuildChanged", NotAttended = "notAttended", CopyDiffers = "copyDiffers", ListTimeout = "listTimeout";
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

/// <summary>Whether a person is there to have asked for the application to be started. Which of the two a session is, is said by <see cref="AppSessionRequest.Attended"/> and by nothing anyone can write as a word.</summary>
internal static class AppSessionMode
{
    /// <summary>A person asked for this, now, and accepts that the code runs as them: as they accept it of their checks.</summary>
    public const string Attended = "attended";
    /// <summary>Nobody is there. Refused wherever nothing the system enforces keeps the application in (<see cref="AppSessionIsolation"/>).</summary>
    public const string Unattended = "unattended";
}

/// <summary>
/// How long each part of a session may take, each by itself, and how much of what a process prints is kept (its
/// start and its end). <paramref name="Prepare"/> is for everything before the build, the wait for what the session
/// needs to itself included; left out, it is <see cref="PrepareDefault"/>.
/// </summary>
internal sealed record AppSessionLimits(TimeSpan Build, TimeSpan Startup, TimeSpan Interaction, TimeSpan Cleanup, int KeepHead = 16_000, int KeepTail = 48_000, TimeSpan? Prepare = null)
{
    public static AppSessionLimits Default { get; } = new(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(30));

    /// <summary>Long enough for a session to wait its turn behind another's whole go, and not for ever.</summary>
    public static readonly TimeSpan PrepareDefault = TimeSpan.FromMinutes(20);

    public TimeSpan Preparing => Prepare ?? PrepareDefault;

    /// <summary>How long a driver that was told to stop is waited for before it is left behind: the time for cleaning up, and never more than ten seconds.</summary>
    public TimeSpan DriverStop => Cleanup < TimeSpan.FromSeconds(10) ? Cleanup : TimeSpan.FromSeconds(10);
}

/// <summary>What a session is asked to build, start and hold still for a driver.</summary>
/// <param name="Repo">The repository the commit is read from. Only its objects are read: nobody's working folder is used, built in or started from.</param>
/// <param name="Commit">The commit to build and run, by its whole id.</param>
/// <param name="Pinned">The approved scenario with the trusted profile it resolved to, as <see cref="AppScenarioStore.Use"/> or <see cref="AppScenarioStore.Current"/> gave it for the run.</param>
/// <param name="Trusted">The profiles, drivers and fixtures approved on this installation. What is built and started is asked of these again by the session (<see cref="AppTrusted.Build"/>, <see cref="AppTrusted.Launch"/>), never taken from <paramref name="Pinned"/> on its word.</param>
/// <param name="Approved">The run's own record of the approval (one of <see cref="EngineeringReferences.Approved"/>). A scenario that is not exactly this one, by id, version and digest, is refused.</param>
/// <param name="InvocationId">The id of this one go: given to the application as it starts, and what it has to say back to be taken for the one started.</param>
internal sealed record AppSessionRequest(string Repo, string Commit, AppPinned Pinned, AppTrusted Trusted, ScenarioRef Approved, string InvocationId, AppSessionLimits Limits)
{
    /// <summary>
    /// The journal's reservation this go is made under. The session holds the reservation against the go
    /// (<see cref="InvocationId"/>, <see cref="RunId"/>, <see cref="TaskId"/>, <see cref="AttemptId"/>,
    /// <see cref="Purpose"/>, the commit and the scenario) before it asks the journal's leave, and starts nothing
    /// without it. Null only for a go a person asked for to look at something (<see cref="CheckPurpose.Diagnostic"/>).
    /// </summary>
    public string? Reservation { get; init; }
    /// <summary>The packages already on this computer, offered to the builder to read from (<see cref="AppSessionEnvironment.For"/>). It writes its own in the session's folder.</summary>
    public string? PackageCache { get; init; }
    /// <summary>The port given for "{port}": 0 for one the system picks as the application starts, which is the usual and the safe way.</summary>
    public int Port { get; init; }
    /// <summary>Named resources whoever asks holds already: not taken again here, which would wait for itself. They are set aside with the session's own when it can't be put away.</summary>
    public IReadOnlyList<string> Held { get; init; } = [];
    /// <summary>The worktrees of the repository, beside <see cref="AppSessionRequest.Repo"/> itself: a session's folder is inside none of them.</summary>
    public IReadOnlyList<string> Checkouts { get; init; } = [];
    /// <summary>Where the application answers who it is.</summary>
    public string ReadinessPath { get; init; } = "/health";
    /// <summary>The person's word that they asked for this, now (<see cref="AppAttendance"/>). Null: nobody is there, and the session is refused wherever nothing the system enforces keeps the application in.</summary>
    public AppAttendance? Attended { get; init; }
    /// <summary>What the go is for (a <see cref="CheckPurpose"/>). A go with no reservation is only ever <see cref="CheckPurpose.Diagnostic"/>, said outright; a candidate's or a landing's has one.</summary>
    public string? Purpose { get; init; }
    /// <summary>The run, the task and the go at it this is made for, as the journal's reservation names them.</summary>
    public string? RunId { get; init; }
    public string? TaskId { get; init; }
    public string? AttemptId { get; init; }
    /// <summary>A build made once (<see cref="AppSessions.BuildOnceAsync"/>) for this session to start from in place of building its own: of the same commit and the same approved scenario and environment, or the session is refused.</summary>
    public AppSharedBuild? Build { get; init; }
}

/// <summary>
/// A person's word that they asked for an application to be built and started, now. It is a thing only the person's
/// own controls make, where a word in a request could be written by anyone who makes a request: a session with none
/// is one nobody attends, and there is no other way to say somebody does.
/// </summary>
/// <remarks>
/// Nothing in the language keeps other code in this program from calling <see cref="ByPerson"/>. What it gives is
/// one place to look for who does: every caller is a control of the person's, and a review of a new one is a review
/// of that.
/// </remarks>
internal sealed class AppAttendance
{
    private AppAttendance(string surface, DateTime at) => (Surface, At) = (surface, at);

    /// <summary>Where the person said it (a control's name), kept in what the session reports.</summary>
    public string Surface { get; }
    public DateTime At { get; }

    /// <summary>
    /// For the person's own controls only: the handler of a click, a key or a typed command of the person's. Nothing
    /// that runs by itself (a scheduler, a watch, a worker's request, a recovery) calls this.
    /// </summary>
    public static AppAttendance ByPerson(string surface) => new(surface, DateTime.UtcNow);

    /// <summary>The same, for one go: of this commit, for this approved scenario and environment.</summary>
    public static AppAttendance ByPerson(string surface, string invocationId, string commit, string identity) => new(surface, DateTime.UtcNow);
}

/// <summary>
/// Which build answered one go, and as which process, as the host saw it: what whoever judges goes compares them
/// by, in place of anything the application or a driver says. <paramref name="Check"/> is a value only the host can
/// make of the rest (<see cref="AppSessions.Vouches"/>): a go handed on unchanged is vouched for, and one changed in
/// any part is not.
/// </summary>
/// <remarks>
/// Two sessions that each build the same commit do not come to the same <paramref name="Build"/>: the folder a
/// build is made in gets into what it writes (program databases, generated files), and nothing here claims a build
/// can be repeated bit for bit. So goes are never compared by one digest per commit. They are compared go by go, by
/// this; and where several goes have to have met the very same build, they are started from one build made once
/// (<see cref="AppSessions.BuildOnceAsync"/>), and then <paramref name="Build"/> is the same in each.
/// </remarks>
/// <param name="Build">The digest of the files that were started from (<see cref="AppBuildManifest.Digest"/>), as they were before the driver and after it.</param>
/// <param name="Process">The digest of which process it was (<see cref="AppObserved.Process"/>).</param>
internal sealed record AppGoObserved(string InvocationId, string SessionId, string Commit, string Build, string Process, string Check)
{
    public string? Tree { get; init; }
    public string? Profile { get; init; }
    public string? Identity { get; init; }
    public string? Cleanup { get; init; }
    public string? Purpose { get; init; }
    public string? RunId { get; init; }
    public string? TaskId { get; init; }
    public string? AttemptId { get; init; }
    public long Sequence { get; init; }

    public JsonObject ToJson() => new() { ["invocation"] = InvocationId, ["session"] = SessionId, ["commit"] = Commit, ["build"] = Build, ["process"] = Process, ["check"] = Check };
}


/// <summary>
/// One go as the host vouches for it (<see cref="AppSessions.Vouched"/>): everything whoever judges goes needs of
/// it, and nothing a driver, an application or a request said.
/// </summary>
internal sealed class AppVouchedGo
{
    private AppVouchedGo(AppGoObserved go) => Go = go;

    /// <summary>The go as the session reported it, with the host's check value on it.</summary>
    public AppGoObserved Go { get; }
    public string InvocationId => Go.InvocationId;
    public string SessionId => Go.SessionId;
    public string Commit => Go.Commit;
    public string Tree => Go.Tree ?? "";
    public string Profile => Go.Profile ?? "";
    public string Identity => Go.Identity ?? "";
    public string Build => Go.Build;
    public string Process => Go.Process;
    public string Cleanup => Go.Cleanup ?? AppCleanup.NotRun;
    public string Purpose => Go.Purpose ?? "";
    public string? RunId => Go.RunId;
    public string? TaskId => Go.TaskId;
    public string? AttemptId => Go.AttemptId;
    public long Sequence => Go.Sequence;
}
/// <summary>
/// A build made once, for several sessions to start from (<see cref="AppSessions.BuildOnceAsync"/>): a session of
/// its own that was prepared and built and is never started. Sessions given it (<see cref="AppSessionRequest.Build"/>)
/// start their application in its copy, each with a store, a home and a port of its own, and each holds the copy
/// against what was built, file for file, before it starts and after its driver. Nothing keeps an application from
/// writing in the copy it shares: one that does is seen by the next look, in every session started from it.
/// Disposing it stops the sessions still started from it and removes the build.
/// </summary>
internal sealed class AppSharedBuild : IAsyncDisposable
{
    private readonly AppSession session;
    private readonly ConcurrentDictionary<AppSession, byte> users = new();
    private int closed;

    internal AppSharedBuild(AppSession session)
    {
        this.session = session;
        Report = session.Collect();
    }

    /// <summary>What the building session had to say when the build ended: <see cref="AppSessionStage.Built"/> and ok, or why not.</summary>
    public AppSessionReport Report { get; }
    public string Commit => Report.Build?.Commit ?? "";
    /// <summary>The digest of what was built (<see cref="AppObserved.Build"/>); empty when nothing was.</summary>
    public string Digest => Report.Observed.Build ?? "";
    /// <summary>The approved scenario and environment it was built for (<see cref="AppPinned.Identity"/>).</summary>
    internal string Identity => session.Identity;
    internal string? Copy => session.Folders?.Copy;
    /// <summary>Why nothing more is started from this build; null while it is as it was built.</summary>
    public string? Changed => null;
    internal bool Usable => Volatile.Read(ref closed) == 0 && Report.Stage == AppSessionStage.Built && Report.Outcome == AppSessionOutcome.Ok;

    internal bool Join(AppSession user)
    {
        if (!Usable) return false;
        users[user] = 0;
        if (Volatile.Read(ref closed) == 0) return true;
        users.TryRemove(user, out _);
        return false;
    }

    internal void Leave(AppSession user) => users.TryRemove(user, out _);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref closed, 1) != 0) return;
        foreach (var user in users.Keys) await user.StopAsync();
        await session.StopAsync();
    }
}

/// <summary>What the application wrote in the file it was given to say it is ready (<see cref="AppPlaceholder.Ready"/>): where it listens, its process and the go's id as it was told it.</summary>
internal sealed record AppSessionReported(string Url, int Port, int Pid, string Instance);

/// <summary>
/// What a driver is given: the application it may drive and nothing else. The address is the one the session
/// verified, on this computer; the driver goes nowhere else, and builds every address it asks from
/// <paramref name="Origin"/> with <see cref="AppPaths.Target"/>.
/// </summary>
/// <param name="Origin">Where the application answers (http://127.0.0.1:PORT/); null for one that has no address (a window).</param>
/// <param name="ProcessId">The application's process, started at <paramref name="StartedAt"/>.</param>
/// <param name="DriverFolder">A folder of the driver's own, empty, removed with the session: where a browser's profile goes.</param>
/// <param name="Environment">What a process the driver starts is started with (<see cref="AppSessionRole.Driver"/>).</param>
/// <param name="Owns">Whether a process is the application's: the one started or one it started. What a window is matched by.</param>
/// <param name="Done">
/// The driver says it saw one of its own duties done (<see cref="AppCleanupDuty.CloseBrowserContext"/>,
/// <see cref="AppCleanupDuty.CloseWindow"/>). A driver that fails before it says so does not by that alone leave the
/// session set aside: a window is the application's and goes with its processes, which the host sees ended; a
/// browser's own state is seen gone on Windows when the driver's folder could be removed whole, which a browser
/// still running would prevent. Elsewhere a folder is removed from under a running program, so there only the
/// driver's word shows it.
/// </param>
/// <param name="StopWithin">How long the driver has to end once its token is cancelled. One that doesn't is left behind: the session is put away without it and set aside.</param>
internal sealed record AppBound(Uri? Origin, string InvocationId, int ProcessId, DateTime StartedAt, string DriverFolder, IReadOnlyDictionary<string, string> Environment, Func<int, bool> Owns, Action<string> Done)
{
    public TimeSpan StopWithin { get; init; }
}

/// <summary>One file of what was built: its path from the copy's top, the SHA-256 of its contents, its size. A link that stays inside the copy is listed as itself ("link:" and where it points), never followed.</summary>
internal sealed record AppBuiltFile(string Path, string Digest, long Bytes);

/// <summary>
/// What was built to be started: every file of the copy after the build, the commit's own and what the build
/// wrote, with the file the launch names among them. Its <see cref="Digest"/> is what "the build" means in
/// evidence: one file changed, added or gone anywhere in the copy, and it is another.
/// </summary>
/// <param name="Entry">The file the launch names, from the copy's top.</param>
internal sealed record AppBuildManifest(string Entry, IReadOnlyList<AppBuiltFile> Files)
{
    public const string Record = "appBuild";
    /// <summary>The most files listed. A copy with more isn't listed, and so isn't proven.</summary>
    public const int MaxFiles = 20_000;

    public JsonObject ToJson() => new()
    {
        ["entry"] = Entry,
        ["files"] = new JsonArray([.. Files.Select(f => (JsonNode)new JsonObject { ["path"] = f.Path, ["digest"] = f.Digest, ["bytes"] = f.Bytes })]),
    };

    public string Digest => Canonical.Digest(Record, ToJson());

    /// <summary>
    /// The whole of <paramref name="copy"/> as it is now; null, with why, when the entry isn't there, when it can't
    /// all be read, or when something in it is a link that leads out of the copy or nowhere (which is refused, not
    /// passed over: what a program reads through it is not something that was built).
    /// </summary>
    public static AppBuildManifest? Of(string copy, string entry, out string? why, CancellationToken ct, TimeSpan? within = null) => Of(copy, entry, out why);

    public static AppBuildManifest? Of(string copy, string entry, out string? why)
    {
        why = null;
        try
        {
            if (!File.Exists(Path.Combine([copy, .. entry.Split('/')]))) { why = $"{entry} isn't in the copy."; return null; }
            var files = new List<AppBuiltFile>();
            var folders = new Stack<string>();
            folders.Push(copy);
            while (folders.Count > 0)
                foreach (var e in new DirectoryInfo(folders.Pop()).EnumerateFileSystemInfos())
                {
                    var name = Path.GetRelativePath(copy, e.FullName).Replace('\\', '/');
                    if (files.Count >= MaxFiles) { why = $"More than {MaxFiles} files are in the copy: too many to list, so what was started can't be said to be what was built."; return null; }
                    if (e.Attributes.HasFlag(FileAttributes.ReparsePoint) || e.LinkTarget != null)
                    {
                        FileSystemInfo? final = null;
                        try { final = e.ResolveLinkTarget(returnFinalTarget: true); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a link the system won't follow leads nowhere that can be vouched for */ }
                        if (final == null || !OriginPaths.Inside(final.FullName, copy))
                        { why = $"{name} is a link that leads out of the copy, or nowhere. What is read through it is not something that was built from this commit."; return null; }
                        files.Add(new AppBuiltFile(name, "link:" + e.LinkTarget, 0));
                    }
                    else if (e is DirectoryInfo) folders.Push(e.FullName);
                    else if (OriginPaths.HashOf(e.FullName) is { } hash) files.Add(new AppBuiltFile(name, "sha256:" + hash, ((FileInfo)e).Length));
                    else { why = $"{name} couldn't be read."; return null; }
                }
            return new AppBuildManifest(entry, [.. files.OrderBy(f => f.Path, StringComparer.Ordinal)]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { why = $"What was built couldn't be read: {ex.Message}"; return null; }
    }
}

/// <summary>How the build was made: from what, by which command, and what came of it.</summary>
/// <param name="Command">The profile's build as it was run; null when the profile builds nothing.</param>
/// <param name="Executable">The program it was, by its whole path: the one the trusted profile names, and no other found by name.</param>
/// <param name="CommandIdentity">A digest of the program (its path and contents), the arguments and the environment it ran with. The folder is in it, so it differs from session to session.</param>
/// <param name="Manifest">What was built to be started; its digest is <see cref="AppObserved.Build"/>.</param>
internal sealed record AppSessionBuild(string Commit, string Tree, AppCommand? Command, string? Executable, string? CommandIdentity, int? ExitCode, long DurationMs, AppBuildManifest? Manifest)
{
    /// <summary>
    /// A digest of what went into the build with no folder in it: the commit, its tree, the approved profile and
    /// the contents of the program that built. The same for every session that builds the same commit the same
    /// way. It says the same was asked for; whether the same came out is said only by the manifest's digest, and
    /// is not promised.
    /// </summary>
    public string? Inputs { get; init; }
    /// <summary>The contents of the program that built, as they were hashed immediately before it was started.</summary>
    public string? ExecutableDigest { get; init; }
    /// <summary>Whether the session started from a build made once for several (<see cref="AppSharedBuild"/>) and built nothing itself.</summary>
    public bool Shared { get; init; }
}

/// <summary>What was actually started: the command as handed to the system, where, and the process that came of it.</summary>
/// <param name="Executable">The program, by its whole path as the trusted profile resolved it. Nothing was looked for by name.</param>
/// <param name="Artifact">The built file the launch names, by its whole resolved path, with <paramref name="ArtifactDigest"/> its contents as they were when it was started.</param>
/// <param name="Group">An <see cref="AppProcessGroup"/>.</param>
internal sealed record AppSessionLaunch(AppCommand Command, string Executable, string Folder, int ProcessId, DateTime StartedAt, string Group, string Artifact, string ArtifactDigest)
{
    /// <summary>The contents of the program that was started, as they were hashed immediately before the start, with the file held against change while it was started where the system allows that (<see cref="AppSessionProcess.Start"/>).</summary>
    public string? ExecutableDigest { get; init; }
}

/// <summary>What was seen of the application being the one started.</summary>
/// <param name="Listener">An <see cref="AppListener"/>, with <paramref name="ListenerProcesses"/> who listens there.</param>
/// <param name="Echoed">Whether what answered said this go's id and the process's number back.</param>
/// <param name="WorkingFolder">"copy" when the process is seen to work in the copy, "other" when somewhere else, "notObservable" where this system doesn't say (and then <see cref="AppSessionReport.Unverified"/> says so).</param>
internal sealed record AppSessionReadiness(string? Origin, int? Port, int? ReportedPid, string Listener, IReadOnlyList<int> ListenerProcesses, bool Echoed, string WorkingFolder)
{
    /// <summary>Whether every listener on the port listens on this computer's own address alone. One that listens on every address can be reached from outside, and is not taken for ready.</summary>
    public bool Loopback { get; init; } = true;
}

/// <summary>Everything a session has to say of itself, for whoever makes evidence of it. It holds no verdict on the application.</summary>
/// <param name="Stage">An <see cref="AppSessionStage"/>: how far it got.</param>
/// <param name="Outcome">An <see cref="AppSessionOutcome"/>, with <paramref name="Reason"/> (an <see cref="AppSessionReason"/> or a code the trusted profiles refused under; null for ok) and <paramref name="Why"/> in words.</param>
/// <param name="Completion">An <see cref="AppCompletion"/>, as far as the session can say: a driver may still say less of its own go.</param>
/// <param name="Cleanup">An <see cref="AppCleanup"/>: <see cref="AppCleanup.NotRun"/> until the session is stopped or when nothing was started.</param>
/// <param name="Observed">The process and the build by their digests, each null where it wasn't seen. The process is said only by a session that came to nothing but ok.</param>
/// <param name="Leased">The named resources it held, in the one order they were taken in.</param>
/// <param name="Quarantined">What was set aside because whether it was put away isn't known.</param>
/// <param name="Timings">How long each part took, in milliseconds, by name.</param>
internal sealed record AppSessionReport(string SessionId, string InvocationId, string Stage, string Outcome, string? Reason, string? Why, string Completion, string Cleanup, AppObserved Observed,
    AppSessionBuild? Build, AppSessionLaunch? Launch, AppSessionReadiness? Readiness, IReadOnlyList<string> Leased, IReadOnlyList<string> Quarantined,
    string Output, string Error, long OutputDropped, string BuildOutput, long BuildOutputDropped, int? ExitCode, IReadOnlyDictionary<string, long> Timings, string Root)
{
    /// <summary>What the go was for (a <see cref="CheckPurpose"/>): <see cref="CheckPurpose.Diagnostic"/> for one made with no reservation.</summary>
    public string? Purpose { get; init; }
    /// <summary>The journal's reservation it was made under; null for a diagnostic go, which had none.</summary>
    public string? Reservation { get; init; }
    /// <summary>Where the person said they asked for it (<see cref="AppAttendance.Surface"/>); null when nobody did.</summary>
    public string? Attended { get; init; }
    /// <summary>What the journal answered when it was told the go ended, where it refused or couldn't be told; null when it took it, or was not to be told. The go's state in the journal is then not what this report says.</summary>
    public string? Journal { get; init; }
    /// <summary>What this session could not look at, in words: said, so that nobody takes it for looked at.</summary>
    public IReadOnlyList<string> Unverified { get; init; } = [];
    /// <summary>Which build answered this go and as which process, in a form the host vouches for; null unless the driver ran to its end against the one application and it was that application before and after.</summary>
    public AppGoObserved? Go { get; init; }

    public JsonObject ToJson() => new()
    {
        ["session"] = SessionId, ["invocation"] = InvocationId, ["stage"] = Stage, ["outcome"] = Outcome, ["reason"] = Reason, ["why"] = Why, ["completion"] = Completion, ["cleanup"] = Cleanup,
        ["purpose"] = Purpose, ["reservation"] = Reservation, ["attended"] = Attended, ["journal"] = Journal,
        ["observed"] = new JsonObject { ["process"] = Observed.Process, ["build"] = Observed.Build },
        ["go"] = Go?.ToJson(),
        ["build"] = Build == null ? null : new JsonObject
        {
            ["commit"] = Build.Commit, ["tree"] = Build.Tree, ["command"] = Build.Command?.ToJson(), ["executable"] = Build.Executable, ["executableDigest"] = Build.ExecutableDigest, ["commandIdentity"] = Build.CommandIdentity,
            ["inputs"] = Build.Inputs, ["shared"] = Build.Shared, ["exitCode"] = Build.ExitCode, ["durationMs"] = Build.DurationMs, ["manifest"] = Build.Manifest?.ToJson(), ["digest"] = Build.Manifest?.Digest,
        },
        ["launch"] = Launch == null ? null : new JsonObject
        {
            ["command"] = Launch.Command.ToJson(), ["executable"] = Launch.Executable, ["executableDigest"] = Launch.ExecutableDigest, ["folder"] = Launch.Folder, ["pid"] = Launch.ProcessId, ["startedAt"] = FactRules.Time(Launch.StartedAt),
            ["group"] = Launch.Group, ["artifact"] = Launch.Artifact, ["artifactDigest"] = Launch.ArtifactDigest,
        },
        ["readiness"] = Readiness == null ? null : new JsonObject
        {
            ["origin"] = Readiness.Origin, ["port"] = Readiness.Port, ["reportedPid"] = Readiness.ReportedPid, ["listener"] = Readiness.Listener, ["loopback"] = Readiness.Loopback,
            ["listenerProcesses"] = new JsonArray([.. Readiness.ListenerProcesses.Select(p => (JsonNode)p)]), ["echoed"] = Readiness.Echoed, ["workingFolder"] = Readiness.WorkingFolder,
        },
        ["leased"] = FactRules.Array(Leased), ["quarantined"] = FactRules.Array(Quarantined), ["unverified"] = FactRules.Array(Unverified), ["exitCode"] = ExitCode,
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
/// here is still that process (its number, the moment it started, its program); the copy is, file for file, what
/// was built; whatever listens on the port it reported is a process of the session's own group, by the system's
/// word, and listens on this computer's own address alone; and asked who it is, it says this go's id back, which
/// it was told as it started and nothing started earlier can know. A port that answers, a 200 or anything the
/// application says of its own build is none of that.</para>
/// <para>Stopping and starting take turns: a process is created and kept by the session as one step that a stop
/// waits for, so a stop that comes in that moment ends the process too, and a start that comes after a stop
/// creates nothing.</para>
/// <para>A folder of its own is not a sandbox, and none of this is a security boundary: see <see cref="AppSessionEnvironment"/>.</para>
/// </remarks>
internal sealed class AppSession : IAsyncDisposable
{
    private readonly AppSessions host;
    private readonly AppSessionRequest request;
    private readonly bool buildOnly;
    private readonly CancellationTokenSource stopping = new();
    private readonly SemaphoreSlim cleaning = new(1, 1), acting = new(1, 1);
    private readonly object gate = new();
    private readonly Dictionary<string, long> timings = new(StringComparer.Ordinal);
    private readonly HashSet<string> done = new(StringComparer.Ordinal);
    private readonly List<string> quarantined = [];

    private string stage = AppSessionStage.Created, cleanup = AppCleanup.NotRun;
    private string? outcome, reason, why;
    private AppPinned? pinned;
    private AppSessionFolders? folders;
    private Dictionary<string, string>? values;
    private string? tree, entry, ready, index, journalSaid;
    private IDisposable? lease;
    private List<string> leased = [], wanted = [];
    private AppSessionProcess? builder, app;
    private AppSessionBuild? built;
    private AppSessionLaunch? launched;
    private AppSessionReadiness? readiness;
    private AppSessionReported? reported;
    private AppObserved observed = new(null, null);
    private AppGoObserved? go;
    private HttpClient? http;
    private bool begun, cleaned, abandoned, driven, exercised, joined, driverLeft;

    internal AppSession(AppSessions host, AppSessionRequest request, bool buildOnly = false)
    {
        (this.host, this.request, this.buildOnly) = (host, request, buildOnly);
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
    /// <summary>The approved scenario and environment it runs (<see cref="AppPinned.Identity"/>), once the trusted profiles said so again; empty before.</summary>
    internal string Identity => pinned?.Identity ?? "";

    private bool Ended { get { lock (gate) return outcome != null; } }

    /// <summary>What the session came to, said once: the first thing that went wrong is what it came to.</summary>
    private void End(string to, string because, string words)
    {
        lock (gate) if (outcome == null) (outcome, reason, why) = (to, because, words);
    }

    private void Reach(string next) { lock (gate) stage = next; }

    private void Took(string what, Stopwatch watch) { lock (gate) timings[what] = watch.ElapsedMilliseconds; }

    private AppSessionLimits Limits => request.Limits;

    /// <summary>
    /// How long one limited part has taken, by the session's own clock. A limit is held by this as well as by a
    /// timer: when what was waited for ends, the clock is asked, and a part that took its limit or longer was out
    /// of time whatever it then ended as. A timer alone loses to whatever ends in the moment it fires.
    /// </summary>
    private TimeSpan Elapsed(string what, Stopwatch watch) => host.Clock?.Invoke(what, watch.Elapsed) ?? watch.Elapsed;

    /// <summary>Whether preparing is out of time now, said as that: asked as the session would become prepared, so one that got there just as its time was up is not prepared.</summary>
    private bool PreparedLate(Stopwatch watch)
    {
        if (Elapsed("prepare", watch) < Limits.Preparing) return false;
        lease?.Dispose();
        lease = null;
        End(AppSessionOutcome.Unavailable, AppSessionReason.PrepareTimeout, $"The session was not prepared within {Limits.Preparing.TotalSeconds:N0} s.");
        return true;
    }

    // ---------------------------------------------------------------- prepare

    /// <summary>
    /// Whether a link at <paramref name="path"/> (from the copy's top) that points to <paramref name="target"/>
    /// leads out of the copy, followed as the system would follow it: through the commit's other links
    /// (<paramref name="links"/>, each by its path from the top), part by part. A link read only as it is written
    /// can stay inside on paper and leave through another ("top/.." where "top" is a link to "."). One that goes
    /// round in a circle leads nowhere, which is not a file of the commit either.
    /// </summary>
    internal static bool LeadsOut(string path, string target, IReadOnlyDictionary<string, string> links)
    {
        static bool Whole(string t) => t.Length == 0 || t[0] is '/' or '\\' || t.Length > 1 && t[1] == ':';
        if (Whole(target)) return true;
        var at = path.Split('/').SkipLast(1).ToList();
        var left = new Stack<string>(target.Split('/', '\\').Reverse());
        var followed = 0;
        while (left.Count > 0)
        {
            var part = left.Pop();
            if (part is "" or ".") continue;
            if (part == "..")
            {
                if (at.Count == 0) return true;
                at.RemoveAt(at.Count - 1);
                continue;
            }
            if (links.TryGetValue(string.Join('/', at.Append(part)), out var through))
            {
                // Another link on the way: followed from where it is, with what is left of the way after it.
                if (++followed > 40 || Whole(through)) return true;
                foreach (var p in through.Split('/', '\\').Reverse()) left.Push(p);
                continue;
            }
            at.Add(part);
        }
        return false;
    }

    /// <summary>
    /// Why a filled-in command may not be started, as a reason and words; null when every path it names stays in
    /// the session's folder (or in <paramref name="also"/>, the copy of a build made once). A path is looked for
    /// wherever one can stand in an argument: the whole of it, and what follows each "=", ":", ";" and ",", so
    /// "-o:C:\x", "--output=C:\x" and "-p:A=1;OutDir=C:\x" are all seen. It is taken for a path when it is a whole
    /// one, or goes up with "..". An argument that names a file of more arguments ("@file") is refused whatever is
    /// in the file: nobody approved its contents, and nothing here reads them.
    /// </summary>
    /// <remarks>On macOS and Linux a whole argument that begins with "/" is a whole path, so a switch written "/p:…" is refused there as one; the profile writes it "-p:…".</remarks>
    internal static (string Reason, string Why)? Outside(AppCommand filled, string what, string root, string copy, string? also = null)
    {
        bool Within(string full) => OriginPaths.Inside(full, root) || also != null && OriginPaths.Inside(full, also);
        foreach (var argument in filled.Arguments)
        {
            if (argument.StartsWith('@'))
                return (AppSessionReason.ResponseFile, $"{what} names {argument}, a file of more arguments. Nobody approved what is in it, so nothing is started with it: the profile says every argument itself.");
            var texts = new List<string> { argument };
            for (var i = 0; i < argument.Length - 1; i++)
            {
                if (argument[i] is not ('=' or ':' or ';' or ',')) continue;
                // An address (http://…) is not a path, though after its colon it looks like one where paths begin with "/".
                if (argument[i] == ':' && argument.AsSpan(i + 1).StartsWith("//") && new[] { "http", "https", "ws", "wss" }.Any(s => argument.AsSpan(0, i).EndsWith(s, StringComparison.OrdinalIgnoreCase))) continue;
                texts.Add(argument[(i + 1)..]);
            }
            foreach (var text in texts.Select(t => t.Trim('"', '\'')))
            {
                if (text.Length == 0) continue;
                try
                {
                    if (Path.IsPathFullyQualified(text))
                    {
                        if (!Within(Path.GetFullPath(text)))
                            return (AppSessionReason.OutputOutsideRoot, $"{what} names {text}, which is outside the session's own folder. Everything it reads and writes by name is in that folder: the copy, the store, its temporary files.");
                    }
                    else if (text.Split('/', '\\').Contains("..") && !Within(Path.GetFullPath(Path.Combine(copy, text))))
                        return (AppSessionReason.EscapingPath, $"{what} names {text}, which leads out of the session's own folder.");
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException) { /* not a path */ }
            }
        }
        return null;
    }

    /// <summary>
    /// Why the journal's reservation is not leave for this go; null when it is, or when the go is one a person
    /// asked for to look at something, which needs none and says so. The reservation has to have been made for
    /// this very go: its id, its run, task and go at the task, what it is for, the commit, and the scenario by id,
    /// version and digest. Anything else names somebody else's leave.
    /// </summary>
    private string? Leave()
    {
        if (request.Reservation is not { } reservation)
            return request.Purpose == CheckPurpose.Diagnostic ? null
                : $"The go is for \"{request.Purpose ?? "nothing it says"}\" and names no reservation. Only a go a person asks for to look at something ({CheckPurpose.Diagnostic}) is started without the journal's leave, and what it reports says it was that.";
        if (host.Journal == null) return "The go names a reservation and there is no journal to ask leave of, so it isn't started.";
        if (request.RunId == null || request.TaskId == null || request.AttemptId == null || request.Purpose == null)
            return $"The go names the reservation {reservation} and doesn't say which run, task and go at it, or what it is for, so the reservation can't be held against it.";
        AppInvocation? kept;
        try { kept = host.Journal.Read().State.Invocation(reservation); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException) { return $"The journal couldn't be read to see what the reservation {reservation} was made for: {ex.Message}"; }
        if (kept == null) return $"No go is reserved under {reservation}: nothing is started that wasn't reserved first.";
        var spec = (pinned ?? request.Pinned).Spec;
        var other = kept.InvocationId != request.InvocationId ? "another go (its id differs)" : kept.RunId != request.RunId ? "another run" : kept.TaskId != request.TaskId ? "another task" : kept.AttemptId != request.AttemptId ? "another go at the task"
            : kept.Purpose != request.Purpose ? $"another purpose ({kept.Purpose})" : kept.Commit != request.Commit ? "another commit"
            : kept.Scenario != spec.Id || kept.ScenarioVersion != spec.Version || kept.Spec != spec.Digest ? "another scenario, or another version of it" : null;
        if (other != null) return $"The reservation {reservation} was made for {other}. A reservation gives leave to the one go it was made for.";
        return kept.State == InvocationState.Reserved ? null : $"The go under the reservation {reservation} is {kept.State} already. A go is started once.";
    }

    /// <summary>Why something this session needs to itself may not be used, in words; null when nothing it needs is set aside.</summary>
    private string? Aside() => host.Store.Quarantined().FirstOrDefault(q => wanted.Contains(q.Resource)) is { } aside
        ? $"\"{aside.Resource}\" was set aside after an earlier session ({aside.SessionId}): {aside.Why} Nothing that needs it is started until someone has looked and released it."
        : null;

    internal async Task PrepareAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        using var bound = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token, bound.Token);
        var token = linked.Token;
        var forLease = false;
        void Refuse(string because, string words) => End(AppSessionOutcome.Refused, because, words);
        try
        {
            var spec = request.Pinned.Spec;
            if (!spec.Pinned) { Refuse(AppSessionReason.NotPinned, "The scenario doesn't say which versions it runs with, or nobody approved it. Only an approved scenario says what may be built and started."); return; }
            if (request.Attended == null && AppSessionIsolation.Unavailable is { } open) { Refuse(AppSessionReason.IsolationUnavailable, open); return; }
            if (request.InvocationId.Length is 0 or > 80 || !request.InvocationId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') || !char.IsAsciiLetterOrDigit(request.InvocationId[0]))
            { Refuse(AppSessionReason.Invalid, "The go's id is letters, digits and . _ - (at most 80): it is given to the application as an argument and names the file it answers in."); return; }
            if (request.Port is < 0 or > 65535 || !request.ReadinessPath.StartsWith('/') || request.ReadinessPath.StartsWith("//", StringComparison.Ordinal) || request.ReadinessPath.Any(c => c <= ' ' || c == '\\')
                || new[] { Limits.Build, Limits.Startup, Limits.Interaction, Limits.Cleanup, Limits.Preparing }.Any(l => l <= TimeSpan.Zero || l > TimeSpan.FromDays(1)) || Limits.KeepHead < 0 || Limits.KeepTail < 1)
            { Refuse(AppSessionReason.Invalid, "The port is 0 to 65535, where the application answers who it is is a path on it, and each time limit is more than nothing and at most a day."); return; }
            bound.CancelAfter(Limits.Preparing);

            // Exactly what the run approved, and what the trusted profiles hold for it now: asked again here, never taken from the request on its word.
            var by = request.Approved;
            if (by.Id != spec.Id || by.Version != spec.Version || by.Digest != spec.Digest)
            { Refuse(AppSessionReason.NotApproved, $"The scenario {spec.Id} (version {spec.Version}) is not the one the run approved ({by.Id}, version {by.Version}), by its contents. Only what the run recorded as approved is built and started."); return; }
            var again = request.Trusted.Pin(spec);
            if (again.Value is not { } held) { Refuse(again.Code ?? AppSessionReason.NotApproved, again.Why ?? "The trusted profiles no longer hold what the scenario runs with."); return; }
            var asked = request.Pinned;
            if (held.Spec.Digest != spec.Digest || held.Identity != asked.Identity || held.Profile.Digest != asked.Profile.Digest || held.Driver.Digest != asked.Driver.Digest || held.Fixture.Digest != asked.Fixture.Digest)
            { Refuse(AppSessionReason.NotApproved, $"What the request says the scenario {spec.Id} runs with (its profile, driver or fixture) is not what the trusted profiles hold for it. Only theirs is built and started."); return; }
            pinned = held;
            var profile = held.Profile;

            if (!buildOnly && Leave() is { } noLeave) { Refuse(AppSessionReason.NotReserved, noLeave); return; }
            if (host.Store.Misplaced([request.Repo, .. request.Checkouts]) is { } misplaced) { Refuse(AppSessionReason.Misplaced, misplaced); return; }

            // What ties an answer to what was built: the file in the copy that the launch names.
            const string inCopy = "{" + AppPlaceholder.Copy + "}/";
            entry = profile.Launch.Executable.StartsWith(inCopy, StringComparison.Ordinal) ? profile.Launch.Executable[inCopy.Length..]
                : profile.Launch.Arguments.FirstOrDefault(a => a.StartsWith(inCopy, StringComparison.Ordinal))?[inCopy.Length..];
            if (entry == null || !FactRules.Path(entry) || entry.Split('/').Contains(".."))
            { Refuse(AppSessionReason.NoTarget, $"The profile {profile.Id} starts nothing that is named in the copy ({inCopy}…), so nothing would tie what answers to what was built from this commit. A launcher that starts something else can't be vouched for."); return; }
            var listens = profile.Kind is AppKind.Api or AppKind.Browser;
            if (listens && !profile.Launch.Arguments.Any(a => a.Contains("{" + AppPlaceholder.Ready + "}", StringComparison.Ordinal)))
            { Refuse(AppSessionReason.NoPrivateChannel, $"The profile {profile.Id} doesn't give the application the file to say where it listens in ({{{AppPlaceholder.Ready}}}). A port that answers says nothing of who answers, so nothing is started that way."); return; }

            // A build made once holds nothing to itself: it starts nothing. Everything else names what it needs, its asker's included.
            wanted = buildOnly ? [] : [.. held.Spec.Resources.Select(CheckLeases.KeyOf).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            if (Aside() is { } aside) { Refuse(AppSessionReason.Quarantined, aside); return; }

            if (!GitIds.Full(request.Commit)) { Refuse(AppSessionReason.CommitUnknown, "The commit is named by its whole id: a branch or a short name can come to mean another commit."); return; }
            var paths = new List<string>();
            if (!buildOnly && request.Build is { } from)
            {
                // Started from a build made once: of this very commit, for this very scenario and environment, and still there.
                if (from.Commit != request.Commit || from.Identity != held.Identity || from.Copy == null || !from.Join(this))
                { Refuse(AppSessionReason.Invalid, "The build this go was to be started from is of another commit or another approved scenario and environment, did not come to a build, or has been put away. A go is started from a build of exactly what it runs."); return; }
                joined = true;
                tree = from.Report.Build!.Tree;
            }
            else
            {
                // The commit, by its whole id, and its tree.
                var named = await GitService.RunAsync(request.Repo, ["rev-parse", "--verify", "-q", "--end-of-options", request.Commit + "^{commit}"], ct: token);
                var treeOf = named.Ok && named.Text.Trim() == request.Commit ? await GitService.RunAsync(request.Repo, ["rev-parse", "--verify", "-q", "--end-of-options", request.Commit + "^{tree}"], ct: token) : null;
                if (treeOf is not { Ok: true } || treeOf.Text.Trim() is not { Length: >= 40 } found)
                { Refuse(AppSessionReason.CommitUnknown, "That commit isn't in the repository, or Git couldn't read it."); return; }
                tree = found;

                // What the commit would bring that isn't its own files: another repository's, or a link out of the copy.
                var listed = await GitService.RunAsync(request.Repo, ["ls-tree", "-r", "-z", "--full-tree", tree], maxOutputBytes: 64 << 20, ct: token);
                if (!listed.Ok || listed.Truncated) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "Git couldn't list the commit's files" + (listed.Truncated ? ": there are too many." : ": " + listed.Error.Trim())); return; }
                var links = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var line in listed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                {
                    var tab = line.IndexOf('\t');
                    var meta = tab > 0 ? line[..tab].Split(' ') : [];
                    if (meta.Length != 3) continue;
                    var path = line[(tab + 1)..];
                    paths.Add(path);
                    if (meta[0] == "160000")
                    { Refuse(AppSessionReason.UnapprovedDependency, $"{path} is another repository the commit points to (a submodule). Its files are not the commit's, nobody approved them, and nothing is fetched for a build here."); return; }
                    if (meta[0] != "120000") continue;
                    if (links.Count >= 500) { Refuse(AppSessionReason.EscapingPath, "The commit holds more than 500 links: too many to follow each to where it leads."); return; }
                    var target = await GitService.RunAsync(request.Repo, ["cat-file", "blob", meta[2]], maxOutputBytes: 8192, ct: token);
                    if (!target.Ok || target.Truncated) { Refuse(AppSessionReason.EscapingPath, $"{path} is a link whose target couldn't be read, so where it leads isn't known."); return; }
                    links[path] = target.Text;
                }
                // Each followed as the system would follow it, through the others: one that stays inside as it is written can leave through another.
                if (links.FirstOrDefault(l => LeadsOut(l.Key, l.Value, links)) is { Key: { } leaving })
                { Refuse(AppSessionReason.EscapingPath, $"{leaving} is a link that leads out of the commit's own files, by itself or through another link, or leads nowhere. A copy with it in would reach whatever is there on this computer."); return; }
            }

            // The session's own folder, by its real path, with everything the application writes inside it. The copy is its own too, unless it starts from a build made once.
            var root = host.Store.RootOf(SessionId);
            var made = new AppSessionFolders(root, joined ? request.Build!.Copy! : Path.Combine(root, "copy"), Path.Combine(root, "store"), Path.Combine(root, "home"), Path.Combine(root, "tmp"), Path.Combine(root, "driver"), Path.Combine(root, "packages"));
            ready = Path.Combine(made.Store, $"ready-{request.InvocationId}.json");
            values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [AppPlaceholder.Copy] = made.Copy, [AppPlaceholder.Store] = made.Store, [AppPlaceholder.Fixture] = held.Spec.Fixture,
                [AppPlaceholder.Port] = request.Port.ToString(CultureInfo.InvariantCulture), [AppPlaceholder.Invocation] = request.InvocationId, [AppPlaceholder.Ready] = ready,
            };
            foreach (var (command, what) in new[] { (profile.Build, $"What builds the profile {profile.Id}"), (profile.Launch, $"What starts the profile {profile.Id}") })
            {
                if (command == null) continue;
                if (command.Problem(what) is { } unfit) { Refuse(unfit.Code, unfit.Why); return; }
                var filled = command.With(values);
                if (filled.Value is not { } whole) { Refuse(filled.Code!, filled.Why!); return; }
                if (Outside(whole, what, root, made.Copy, joined ? made.Copy : null) is { } outside) { Refuse(outside.Reason, outside.Why); return; }
            }

            // What it needs to itself, taken once, in one order, and held until the session is put away.
            leased = [.. wanted.Except(request.Held.Select(CheckLeases.KeyOf), StringComparer.Ordinal)];
            forLease = true;
            lease = await CheckLeases.AcquireAsync(leased, token, name => host.Waiting?.Invoke(name));
            forLease = false;
            // Looked at again now that it is held: whoever had it before may have been unable to put it away, and said so before giving it back.
            if (Aside() is { } since)
            {
                lease.Dispose();
                lease = null;
                Refuse(AppSessionReason.Quarantined, since);
                return;
            }

            folders = made;
            foreach (var folder in new[] { made.Copy, made.Store, made.Home, made.Temp, made.Driver, made.Packages }) if (!joined || folder != made.Copy) Directory.CreateDirectory(folder);
            host.Store.Write(Record(AppSessionRecorded.Prepared));
            if (joined) { host.Preparing?.Invoke(this); if (!PreparedLate(watch)) Reach(AppSessionStage.Prepared); return; }

            // The commit's files, written out through an index of the session's own: the repository's index, folder and branches aren't involved.
            index = Path.Combine(root, "copy.index");
            var env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index, ["GIT_WORK_TREE"] = made.Copy };
            var read = await GitService.RunAsync(request.Repo, ["read-tree", tree], environment: env, ct: token);
            if (!read.Ok) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The commit's files couldn't be read to be written out: " + read.Error.Trim()); return; }
            // A filter is a program of the person's own configuration that Git would run on the commit's files as it writes them, at the commit's asking (.gitattributes): not run here for anyone.
            if (paths.Count > 0)
            {
                var attributes = await GitService.RunAsync(request.Repo, ["check-attr", "--cached", "-z", "--stdin", "filter"], stdin: string.Join('\0', paths) + "\0", environment: env, maxOutputBytes: 64 << 20, ct: token);
                if (!attributes.Ok || attributes.Truncated) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "Git couldn't say whether the commit asks for its files to be passed through a filter: " + attributes.Error.Trim()); return; }
                var said = attributes.Text.Split('\0');
                for (var i = 0; i + 2 < said.Length; i += 3)
                    if (said[i + 2] is not ("unspecified" or "unset"))
                    { Refuse(AppSessionReason.Filter, $"The commit asks for {said[i]} to be passed through the filter \"{said[i + 2]}\" as it is written out (.gitattributes). A filter is a program from your own Git configuration, run at the commit's asking: nothing is written out through one here."); return; }
            }
            var written = await GitService.RunAsync(request.Repo, ["checkout-index", "-a", "-u"], environment: env, timeout: Limits.Preparing, ct: token);
            if (!written.Ok) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The commit's files couldn't be written out to build: " + written.Error.Trim()); return; }
            host.Preparing?.Invoke(this);
            if (!PreparedLate(watch)) Reach(AppSessionStage.Prepared);
        }
        catch (OperationCanceledException) when (bound.IsCancellationRequested && !ct.IsCancellationRequested && !stopping.IsCancellationRequested)
        {
            End(AppSessionOutcome.Unavailable, forLease ? AppSessionReason.LeaseTimeout : AppSessionReason.PrepareTimeout, forLease
                ? $"What the session needs to itself ({string.Join(", ", leased)}) was not free within {Limits.Preparing.TotalSeconds:N0} s. It holds nothing and has no place in the line."
                : $"The session was not prepared within {Limits.Preparing.TotalSeconds:N0} s.");
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the session was being prepared."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The session's folder couldn't be made, or what is kept of it couldn't be written: " + ex.Message); }
        finally { Took("prepareMs", watch); }
    }

    private AppSessionRecord Record(string state) => new(SessionId, request.InvocationId, request.Reservation, (folders ?? throw new InvalidOperationException("No folder yet.")).Root, state, Environment.ProcessId, AppSessions.HostStarted,
        app?.Pid, app?.StartedAt.Ticks, app?.Executable, app?.Group, reported?.Port ?? (request.Port > 0 ? request.Port : null), wanted, DateTime.UtcNow);

    // ---------------------------------------------------------------- build

    /// <summary>
    /// Runs the profile's build in the copy, within its own time, and lists the copy as the build left it. A
    /// profile that builds nothing has what the commit itself holds listed. A session that starts from a build
    /// made once builds nothing: it holds that build's copy against what was built, file for file.
    /// </summary>
    public async Task<AppSession> BuildAsync(CancellationToken ct = default)
    {
        if (Ended || Stage != AppSessionStage.Prepared) return this;
        var watch = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        try
        {
            if (joined)
            {
                var from = request.Build!.Report;
                built = from.Build! with { Shared = true };
                if (AppBuildManifest.Of(folders!.Copy, entry!, out var gone)?.Digest != from.Observed.Build)
                { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.TargetChanged, $"The build this go was to be started from is no longer, file for file, what was built{(gone != null ? $" ({gone})" : "")}. Nothing is started from it."); return this; }
                observed = observed with { Build = from.Observed.Build };
                Reach(AppSessionStage.Built);
                return this;
            }

            // What builds, asked of the trusted profiles now: the program by its full path, there, with the contents its digest says.
            var resolved = request.Trusted.Build(pinned!.Spec, values!);
            if (resolved.Code != null) { End(AppSessionOutcome.Refused, resolved.Code, resolved.Why ?? ""); return this; }
            var command = resolved.Value;
            string? program = null, identity = null;
            int? exit = null;
            if (command != null)
            {
                if (Outside(command, $"What builds the profile {pinned.Profile.Id}", folders!.Root, folders.Copy) is { } outside) { End(AppSessionOutcome.Refused, outside.Reason, outside.Why); return this; }
                var environment = AppSessionEnvironment.For(AppSessionRole.Builder, folders, host.Parent, request.PackageCache);
                await acting.WaitAsync();
                try
                {
                    linked.Token.ThrowIfCancellationRequested();
                    var started = AppSessionProcess.Start(command, folders.Copy, environment, Limits.KeepHead, Limits.KeepTail, out var problem, out var because, e => host.Environments?.Invoke(AppSessionRole.Builder, e));
                    if (started == null) { End(because == AppSessionReason.ExecutableChanged ? AppSessionOutcome.Refused : AppSessionOutcome.Unavailable, because!, problem!); return this; }
                    host.Created?.Invoke(this, AppSessionRole.Builder, started.Pid);
                    builder = started;
                }
                finally { acting.Release(); }
                var building = Stopwatch.StartNew();
                builder.Ask();   // nothing to ask a build: one that waits for an answer ends rather than hangs
                program = builder.Executable;
                identity = Canonical.Digest("appBuildCommand", new JsonObject
                {
                    ["executable"] = program, ["executableDigest"] = command.Digest, ["arguments"] = FactRules.Array(command.Arguments), ["environment"] = AppSessionEnvironment.Digest(environment),
                });
                // In time only when it ended before the timer and the clock agrees: a build that ends just as its time is up was not built in time.
                var within = await Task.WhenAny(builder.Exited, Task.Delay(Limits.Build, linked.Token)) == builder.Exited && Elapsed("build", building) < Limits.Build;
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
            built = new AppSessionBuild(request.Commit, tree!, command, program, identity, exit, watch.ElapsedMilliseconds, manifest)
            {
                ExecutableDigest = command?.Digest,
                Inputs = Canonical.Digest("appBuildInputs", new JsonObject { ["commit"] = request.Commit, ["tree"] = tree, ["profile"] = pinned.Profile.Digest, ["program"] = command?.Digest }),
            };
            if (manifest == null) { End(command != null ? AppSessionOutcome.BuildFailed : AppSessionOutcome.Refused, AppSessionReason.TargetMissing, $"What the profile starts was not there after the build, or the copy couldn't be listed: {unread}"); return this; }
            observed = observed with { Build = manifest.Digest };
            Reach(AppSessionStage.Built);
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the application was being built."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The build couldn't be run or looked at: " + ex.Message); }
        finally { Took("buildMs", watch); }
        return this;
    }

    // ---------------------------------------------------------------- start

    /// <summary>
    /// Starts the application: what the trusted profile says, resolved now and hashed again as it is started, in
    /// the copy, in a group of the session's own, with the journal's leave where the go was reserved (asked only
    /// after the reservation was held against this go once more). It is noted for a restart before it is done.
    /// </summary>
    public async Task<AppSession> StartAsync(CancellationToken ct = default)
    {
        if (Ended || buildOnly || Stage != AppSessionStage.Built) return this;
        var watch = Stopwatch.StartNew();
        try
        {
            if (ct.IsCancellationRequested || stopping.IsCancellationRequested) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped before the application was started."); return this; }
            if (request.Port > 0 && host.PortCheck && !AppSessionNative.Free(request.Port))
            {
                var there = AppSessionNative.Listener(request.Port, _ => false, []);
                End(AppSessionOutcome.Unavailable, AppSessionReason.PortTaken, $"Port {request.Port} is already listened on{(there.Processes.Count > 0 ? $" by process {string.Join(", ", there.Processes)}" : "")}, which this session didn't start. Nothing was started: whatever answers there is not this application.");
                return this;
            }
            // What is about to be started is still what was built.
            if (AppBuildManifest.Of(folders!.Copy, entry!, out _)?.Digest != built!.Manifest!.Digest)
            { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.TargetChanged, "What was built changed before it was started."); return this; }
            var resolved = request.Trusted.Launch(pinned!.Spec, values!);
            if (resolved.Value is not { } command) { End(AppSessionOutcome.Refused, resolved.Code ?? AppSessionReason.Invalid, resolved.Why ?? "The profile says nothing to start."); return this; }
            if (Outside(command, $"What starts the profile {pinned.Profile.Id}", folders.Root, folders.Copy, joined ? folders.Copy : null) is { } outside) { End(AppSessionOutcome.Refused, outside.Reason, outside.Why); return this; }

            // From here to the process being kept is one step, which a stop waits for.
            await acting.WaitAsync();
            try
            {
                if (ct.IsCancellationRequested || stopping.IsCancellationRequested) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped before the application was started."); return this; }
                if (Leave() is { } noLeave) { End(AppSessionOutcome.Refused, AppSessionReason.NotReserved, noLeave); return this; }
                host.Store.Write(Record(AppSessionRecorded.Launching));
                if (request.Reservation is { } reservation)
                {
                    JournalAnswer leave;
                    try { leave = host.Journal!.BeginInvocation(reservation); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
                    { End(AppSessionOutcome.Refused, AppSessionReason.NotReserved, $"The journal couldn't be asked leave to start this go: {ex.Message} Nothing is started without it."); return this; }
                    if (!leave.Ok || leave.Replayed) { End(AppSessionOutcome.Refused, AppSessionReason.NotReserved, $"The journal gave no leave to start this go ({leave.Code ?? "already started"}): {leave.Message ?? "it is noted as started already."} A go is started once."); return this; }
                    begun = true;
                }
                host.BeforeStart?.Invoke(this);
                var environment = AppSessionEnvironment.For(AppSessionRole.Application, folders, host.Parent);
                var started = AppSessionProcess.Start(command, folders.Copy, environment, Limits.KeepHead, Limits.KeepTail, out var problem, out var because, e => host.Environments?.Invoke(AppSessionRole.Application, e));
                if (started == null) { End(because == AppSessionReason.ExecutableChanged ? AppSessionOutcome.Refused : AppSessionOutcome.Unavailable, because!, problem!); return this; }
                host.Created?.Invoke(this, AppSessionRole.Application, started.Pid);
                app = started;
                var artifact = Path.Combine([folders.Copy, .. entry!.Split('/')]);
                launched = new AppSessionLaunch(command, app.Executable, folders.Copy, app.Pid, app.StartedAt, app.Group, artifact, built.Manifest.Files.First(f => f.Path == entry).Digest) { ExecutableDigest = command.Digest };
                host.Store.Write(Record(AppSessionRecorded.Running));
                Reach(AppSessionStage.Started);
            }
            finally { acting.Release(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The session couldn't be noted as its application was started: " + ex.Message); }
        finally { Took("startMs", watch); }
        return this;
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

    private bool CopyChanged() => AppBuildManifest.Of(folders!.Copy, entry!, out _)?.Digest != built!.Manifest!.Digest;

    /// <summary>
    /// The process as it is now, when it is still the one started; with <paramref name="files"/>, the copy held
    /// against what was built; and for a web application who listens, on which address, and whether it still says
    /// this go's id. Why not, as a session's end, or null.
    /// </summary>
    private async Task<(string Outcome, string Reason, string Why)?> IdentifyAsync(string when, CancellationToken ct, bool starting = false, bool files = true)
    {
        if (app!.Look() == null)
            return app.HasExited ? (AppSessionOutcome.Incomplete, AppSessionReason.ExitedDuringExercise, $"The application ended ({app.ExitCode}) {when}. It wrote last: {app.Error.End()}")
                : (AppSessionOutcome.UnprovenTarget, AppSessionReason.ProcessChanged, $"The process that was started is no longer the same one {when}: its number, the moment it started or the program it runs differs from what was started.");
        if (files && CopyChanged())
            return (AppSessionOutcome.UnprovenTarget, AppSessionReason.TargetChanged, $"The copy is no longer, file for file, what was built {when}: what ran can't be said to be that build.");
        var folder = (host.WorkingFolderOf ?? WorkingFolder)(app.Pid);
        var works = folder == null ? "notObservable" : OriginPaths.Inside(folder, folders!.Copy) && OriginPaths.Inside(folders.Copy, folder) ? "copy" : "other";
        if (readiness != null) readiness = readiness with { WorkingFolder = works };
        if (works == "other") return (AppSessionOutcome.UnprovenTarget, AppSessionReason.WrongWorkingFolder, $"The application works in {folder}, which is not the session's copy of the commit. What it reads from there is not what was built.");
        if (reported == null) return null;

        var origin = new Uri(reported.Url);
        var members = app.Members() ?? [];
        var listener = AppSessionNative.Listener(reported.Port, app.Owns, members);
        listener = host.Listeners?.Invoke(reported.Port, listener) ?? listener;
        var (answer, said) = await ChallengeAsync(origin, reported.Pid, ct);
        readiness = new AppSessionReadiness(origin.GetLeftPart(UriPartial.Authority), reported.Port, reported.Pid, listener.State, listener.Processes, answer == Echoed, works) { Loopback = listener.Loopback };
        var who = listener.Processes.Any(p => p != 0) ? $" (process {string.Join(", ", listener.Processes.Where(p => p != 0))})" : "";
        if (answer == Other)
            return (AppSessionOutcome.UnprovenTarget, AppSessionReason.ChallengeFailed, $"What answers at {readiness.Origin} {when} did not say this go's id back; it said: {said}. It is another process (who listens there: {listener.State}{who}), and nothing it answers counts for this build.");
        // Something the session didn't start listens there: whatever it answers, a redirect or this go's id itself, it is something else, said at once and asked nothing more.
        if (listener.State == AppListener.Foreign)
            return (AppSessionOutcome.UnprovenTarget, AppSessionReason.WrongListener, $"Port {reported.Port} is listened on by something this session didn't start{who}{(answer == Echoed ? ", though this go's id was said back" : $" (asked who it is, it answered: {said})")}: what answers stands in front of the application, or beside it.");
        if (answer != Echoed)
            return starting ? (AppSessionOutcome.StartupFailed, answer == Redirect ? AppSessionReason.Redirected : AppSessionReason.StartupTimeout, $"The application did not answer who it is {when} ({said}).")
                : (AppSessionOutcome.Inconclusive, AppSessionReason.ChallengeFailed, $"The application no longer answered who it is {when} ({said}), so whether it was still this build can't be said. Run the scenario again.");
        return listener.State switch
        {
            AppListener.Owned when listener.Loopback => null,
            AppListener.Owned => (starting ? AppSessionOutcome.StartupFailed : AppSessionOutcome.UnprovenTarget, AppSessionReason.NotLoopback, $"The application listens on port {reported.Port} on an address other computers can reach, not on this computer's own (127.0.0.1) alone. It is not driven like that: start it listening on 127.0.0.1."),
            AppListener.Unknown => (AppSessionOutcome.Inconclusive, AppSessionReason.ListenerUnknown, $"The application said this go's id back, and this computer wouldn't say which process listens on port {reported.Port}: {listener.Why} "
                + "Without that, something that passes requests on could stand in front of another build. Run it where the system lists listeners with their processes (Windows; Linux with /proc; macOS with lsof installed)."),
            _ => (AppSessionOutcome.UnprovenTarget, AppSessionReason.WrongListener, $"Nothing of this session is seen to listen on port {reported.Port} ({listener.State}), though this go's id was said back: what answers is not shown to be the application."),
        };
    }

    /// <summary>Where a process works, where this system says (Linux); null elsewhere, which the report then says was not looked at.</summary>
    private static string? WorkingFolder(int pid)
    {
        if (!OperatingSystem.IsLinux()) return null;
        try { return Directory.ResolveLinkTarget($"/proc/{pid}/cwd", returnFinalTarget: true)?.FullName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Waits, within the time for starting, until the application has said where it listens in the file it was
    /// given, and is shown to be the one that was started (see the class). Ends the session as what it found
    /// otherwise: it ended first, it didn't answer in time, it named an address that is not this computer's own,
    /// it answered with redirects, or what answers is something else.
    /// </summary>
    public async Task<AppSession> WaitReadyAsync(CancellationToken ct = default)
    {
        if (Ended || Stage != AppSessionStage.Started) return this;
        var watch = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        var token = linked.Token;
        var listens = pinned!.Profile.Kind is AppKind.Api or AppKind.Browser;
        var redirects = 0;
        string? last = null;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (app!.HasExited)
                {
                    // Everything it wrote is read before anything is said of it: its output ends when it and whatever held its output have ended.
                    await Task.WhenAny(Task.WhenAll(app.Exited, app.Drained), Task.Delay(3000, token));
                    token.ThrowIfCancellationRequested();
                    var there = request.Port > 0 ? AppSessionNative.Listener(request.Port, _ => false, []) : null;
                    if (there is { State: AppListener.Foreign })
                        End(AppSessionOutcome.StartupFailed, AppSessionReason.WrongListener, $"The application ended with {app.ExitCode} before it was ready, and port {request.Port} is listened on by process {string.Join(", ", there.Processes)}, which this session didn't start. Whatever answers there is not this application. It wrote: {app.Error.End()}");
                    else End(AppSessionOutcome.StartupFailed, AppSessionReason.EarlyExit, $"The application ended with {app.ExitCode} before it was ready. It wrote: {app.Error.End()} {app.Output.End(200)}".TrimEnd());
                    return this;
                }
                if (Elapsed("startup", watch) >= Limits.Startup)
                {
                    End(AppSessionOutcome.StartupFailed, AppSessionReason.StartupTimeout, $"The application was not ready within {Limits.Startup.TotalSeconds:N1} s{(last != null ? $" ({last})" : reported == null && listens ? ": it never said where it listens" : "")}.");
                    return this;
                }
                if (listens && reported == null)
                {
                    if (ReadReported() is not { } said) { await Task.Delay(50, token); continue; }
                    said = host.Reported?.Invoke(said) ?? said;
                    // On this computer's own address, by its number, on the port it says: anything else is not somewhere a driver is sent.
                    if (!Uri.TryCreate(said.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttp || url.Host != "127.0.0.1" || url.Port != said.Port || url.AbsolutePath != "/" || url.Query.Length > 0 || url.UserInfo.Length > 0)
                    { End(AppSessionOutcome.StartupFailed, AppSessionReason.NotLoopback, $"The application said it listens at {said.Url} (port {said.Port}), which is not a port of this computer's own address named as http://127.0.0.1:PORT. A driver is sent nowhere else, so it is not taken for ready."); return this; }
                    if (said.Instance != request.InvocationId)
                    { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.ChallengeFailed, "The file the application was given to answer in names another go than this one. It wasn't written by what was started for this go."); return this; }
                    if (said.Pid != app.Pid && !app.Owns(said.Pid))
                    { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.ProcessChanged, $"The application says it is process {said.Pid}, which is neither the process that was started ({app.Pid}) nor one that process started. A launcher that hands over to something else has to stay where it can be seen."); return this; }
                    reported = said;
                    host.Store.Write(Record(AppSessionRecorded.Running));
                }
                if (await IdentifyAsync("as it started", token, starting: true, files: false) is { } not)
                {
                    // Not answering yet is waited out; a redirect is, a few times; anything else is what it is.
                    if (not.Reason == AppSessionReason.StartupTimeout) { last = not.Why; await Task.Delay(100, token); continue; }
                    if (not.Reason == AppSessionReason.Redirected && ++redirects < 3) { last = not.Why; await Task.Delay(100, token); continue; }
                    if (not.Reason == AppSessionReason.Redirected) End(AppSessionOutcome.StartupFailed, AppSessionReason.Redirected, $"Asked who it is, the application answered with a redirect {redirects} times ({not.Why}). Nothing is followed to somewhere else, so it never said.");
                    else if (not.Reason == AppSessionReason.ExitedDuringExercise) continue;   // it ended: said above, with how
                    else End(not.Outcome, not.Reason, not.Why);
                    return this;
                }
                // And the copy, once, now that it answers: still what was built.
                if (CopyChanged()) { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.TargetChanged, "The copy is no longer, file for file, what was built as the application started: what runs can't be said to be that build."); return this; }
                // Ready only within its time: one that said who it is just as the time was up goes round once more, and is said to be out of time.
                if (Elapsed("startup", watch) >= Limits.Startup) { last = "it said who it is only as its time was up"; continue; }
                readiness ??= new AppSessionReadiness(null, null, null, AppListener.NotApplicable, [], false, "notObservable");
                observed = observed with
                {
                    Process = Canonical.Digest("appProcess", new JsonObject
                    {
                        ["pid"] = app.Pid, ["startedAt"] = app.StartedAt.Ticks.ToString(CultureInfo.InvariantCulture), ["executable"] = app.Executable, ["executableDigest"] = launched!.ExecutableDigest,
                        ["artifact"] = entry, ["artifactDigest"] = launched.ArtifactDigest, ["invocation"] = request.InvocationId,
                    }),
                };
                Reach(AppSessionStage.Ready);
                return this;
            }
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the application was starting."); return this; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "What is kept of the session couldn't be written as its application started: " + ex.Message); return this; }
        finally { Took("startupMs", watch); }
    }

    // ---------------------------------------------------------------- drive

    /// <summary>
    /// Runs <paramref name="driver"/> against the application, within the time for that. The application is shown
    /// to be the one started once more before the driver begins and once more when it has ended; if it ends under
    /// the driver, the driver is stopped. A driver that is told to stop and doesn't (<see cref="AppSessionLimits.DriverStop"/>)
    /// is left behind: the session says so, is put away without it, and is set aside with what it used, because
    /// what the driver still holds is not known. What it throws afterwards is looked at and dropped. What the
    /// driver saw is the driver's to keep: the session says only whether what it was looking at was this build all along.
    /// </summary>
    public async Task<AppSession> DriveAsync(Func<AppBound, CancellationToken, Task> driver, CancellationToken ct = default)
    {
        if (Ended || Stage != AppSessionStage.Ready) return this;
        var watch = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        var limit = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);   // disposed below only when the driver has ended: one left behind still reads it
        var ended = false;
        try
        {
            if (await IdentifyAsync("before it was driven", linked.Token) is { } before) { ended = true; End(before.Outcome, before.Reason, before.Why); return this; }
            var bound = new AppBound(reported == null ? null : new Uri(new Uri(reported.Url).GetLeftPart(UriPartial.Authority) + "/"), request.InvocationId, app!.Pid, app.StartedAt, folders!.Driver,
                AppSessionEnvironment.For(AppSessionRole.Driver, folders, host.Parent), app.Owns, duty => { lock (gate) done.Add(duty); }) { StopWithin = Limits.DriverStop };
            var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var whenTold = limit.Token.Register(() => told.TrySetResult());
            driven = true;
            limit.CancelAfter(Limits.Interaction);
            var sinceDriven = Stopwatch.StartNew();
            var driving = Task.Run(() => driver(bound, limit.Token), CancellationToken.None);
            var first = await Task.WhenAny(driving, app.Exited, told.Task);
            var exited = first == app.Exited;
            if (first != driving)
            {
                limit.Cancel();
                await Task.WhenAny(driving, Task.Delay(Limits.DriverStop));
            }
            (string Outcome, string Reason, string Why)? stopped = exited ? (AppSessionOutcome.Incomplete, AppSessionReason.ExitedDuringExercise, $"The application ended ({app.ExitCode}) while it was being driven. It wrote last: {app.Error.End()}")
                : linked.IsCancellationRequested ? (AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the application was being driven.")
                : first != driving || limit.IsCancellationRequested || Elapsed("interaction", sinceDriven) >= Limits.Interaction ? (AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, $"The driver was stopped after {Limits.Interaction.TotalSeconds:N0} s without finishing.") : null;
            if (!driving.IsCompleted)
            {
                // Told to stop, and it took no notice: nobody waits for it any longer. Whatever it throws one day is looked at here and dropped.
                _ = driving.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                lock (gate) driverLeft = true;
                var (o, r, w) = stopped!.Value;
                End(o, r, $"{w} The driver did not stop when it was told to and was left behind after {Limits.DriverStop.TotalSeconds:N0} s more: what it still holds open is not known, so the session and what it used are set aside.");
                return this;
            }
            ended = true;
            Exception? failed = null;
            try { await driving; }
            catch (OperationCanceledException) { }
            catch (Exception ex) { failed = ex; }
            if (stopped is { } how) { End(how.Outcome, how.Reason, how.Why); return this; }
            if (failed != null) { End(AppSessionOutcome.Incomplete, AppSessionReason.DriverFailed, $"The driver itself failed ({failed.GetType().Name}): {failed.Message}"); return this; }
            if (await IdentifyAsync("after it was driven", linked.Token) is { } after) { End(after.Outcome, after.Reason, after.Why); return this; }
            AppGoObserved? vouched = null;
            try { vouched = host.Vouch(request.InvocationId, SessionId, request.Commit, observed.Build!, observed.Process!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* said as no go vouched for */ }
            lock (gate)
            {
                if (outcome == null) (stage, exercised, go) = (AppSessionStage.Exercised, true, vouched);
            }
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the application was being driven."); }
        finally
        {
            if (ended || !driven) limit.Dispose();
            Took("interactionMs", watch);
        }
        return this;
    }

    // ---------------------------------------------------------------- collect

    /// <summary>What this session did not look at, in words, for the report: said so that nobody takes it for looked at.</summary>
    private List<string> Unverified()
    {
        var all = new List<string>
        {
            "Outbound network connections are not denied: nothing here keeps the build or the application from the network, and a build can fetch what it likes.",
            "The build and the application run as you: nothing here keeps them from your files or from the host's own folder.",
        };
        if (builder != null || launched != null)
            all.Add(OperatingSystem.IsWindows()
                ? "Between a process being created and being put in its job there is a moment: a process it started in that moment would not be in the job, and would not be ended or seen with it."
                : "The program's file is hashed immediately before it is started and is not held against being replaced in that moment on this system.");
        if (launched != null && readiness?.WorkingFolder is null or "notObservable")
            all.Add("The application's working folder is not seen on this system after the start: it was started in the copy, and whether it stayed there was not looked at. "
                + "It is not counted against the go, because what answers is held to the started process by who listens and by the go's id, and the copy is held to the build file for file.");
        return all;
    }

    /// <summary>What the session has to say of itself now. Asked after <see cref="StopAsync"/>, it says what was put away.</summary>
    public AppSessionReport Collect()
    {
        lock (gate)
        {
            var now = outcome ?? AppSessionOutcome.Ok;
            // A session nobody drove to its end has not completed a go, whatever else is true of it.
            var completion = outcome != null ? AppSessionOutcome.Completion(now) : exercised ? AppCompletion.Complete : AppCompletion.Incomplete;
            // Which process it was is said only by a session that came to nothing but ok: one that ended any other way was not looked at again after its driver, and vouches for no process.
            return new AppSessionReport(SessionId, request.InvocationId, stage, now, reason, why, completion, cleanup, outcome == null ? observed : observed with { Process = null },
                built, launched, readiness, leased, [.. quarantined], app?.Output.ToString() ?? "", app?.Error.ToString() ?? "", (app?.Output.Dropped ?? 0) + (app?.Error.Dropped ?? 0),
                builder == null ? "" : builder.Output + builder.Error.ToString(), (builder?.Output.Dropped ?? 0) + (builder?.Error.Dropped ?? 0), app?.ExitCode, new Dictionary<string, long>(timings), folders?.Root ?? "")
            {
                Purpose = request.Purpose, Reservation = request.Reservation, Attended = request.Attended?.Surface, Journal = journalSaid, Unverified = Unverified(), Go = outcome == null && exercised ? go : null,
            };
        }
    }

    // ---------------------------------------------------------------- stop

    /// <summary>
    /// Puts the session away, however far it got, and whoever asks: the one way out of every path. It waits for a
    /// process that is being created this moment to be kept, so that it is ended too. The application is asked to
    /// stop (its input is ended) and given a third of the time for cleaning up; then the session's own group is
    /// ended, and nothing outside it; the folder with the store and every profile in it is removed in what is left
    /// of the time, so that the whole takes the time for cleaning up and little more. What can't be seen to have
    /// been put away is set aside (<see cref="AppSessionStore.Quarantine"/>) with everything the session used, its
    /// own and its asker's, before what it held is given back: whoever is waiting for it finds it set aside. Where
    /// the go was begun in the journal and didn't finish, the journal is told, and what it answers is kept
    /// (<see cref="AppSessionReport.Journal"/>). Asked again, it does nothing more.
    /// </summary>
    public async Task<AppSession> StopAsync()
    {
        lock (gate)
        {
            if (!exercised && outcome == null && stage != AppSessionStage.Stopped) (outcome, reason, why) = (AppSessionOutcome.Interrupted, AppSessionReason.Stopped, $"The session was stopped when it was {stage}, before a driver had finished with the application.");
        }
        stopping.Cancel();   // never disposed: it holds no timer, and whatever is asked of a stopped session still reads it
        host.Stopping?.Invoke(this);
        // A process being created this moment is kept before anything is looked for; after this nothing more is created.
        await acting.WaitAsync();
        acting.Release();
        await cleaning.WaitAsync();
        try
        {
            if (cleaned || abandoned) return this;
            cleaned = true;
            var watch = Stopwatch.StartNew();
            TimeSpan Share(double of) => TimeSpan.FromTicks(Math.Max(TimeSpan.FromMilliseconds(50).Ticks, Math.Min((long)(Limits.Cleanup.Ticks * of), (Limits.Cleanup - watch.Elapsed).Ticks)));
            var processes = AppCleanup.NotRun;
            foreach (var (p, grace) in new[] { (app, 1.0 / 3), (builder, 0.0) })
            {
                if (p == null) continue;
                string how;
                try { how = await p.StopAsync(grace > 0 ? Share(grace) : TimeSpan.Zero, Share(1.0 / 4)); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException) { how = AppCleanup.Uncertain; }   // nothing here keeps the rest from being put away
                processes = processes is AppCleanup.NotRun or AppCleanup.Complete ? how : processes == AppCleanup.Failed || how == AppCleanup.Failed ? AppCleanup.Failed : AppCleanup.Uncertain;
            }
            // The port goes with the processes: once every process of the session is seen to have ended, nothing of it listens anywhere. (Another's listener on that port, there first or since, is not the session's to answer for.)
            http?.Dispose();
            app?.Dispose();
            builder?.Dispose();
            if (joined) request.Build!.Leave(this);
            var removed = folders == null || processes is AppCleanup.Failed or AppCleanup.Uncertain || host.Remove(folders.Root, Share(1));

            // What the driver had to close: its word, or what the host sees for itself. A window is the application's, and went with its processes. A browser's own state is in the
            // driver's folder, which on Windows can't be removed while a browser still has it open; elsewhere a folder is removed from under a running program, and only the word counts.
            var duties = driven ? pinned!.Driver.Cleanup.Where(d => d is AppCleanupDuty.CloseBrowserContext or AppCleanupDuty.CloseWindow).ToList() : [];
            string put;
            string? unclosed;
            lock (gate)
            {
                unclosed = duties.FirstOrDefault(d => !done.Contains(d) && !(processes == AppCleanup.Complete && (d == AppCleanupDuty.CloseWindow || OperatingSystem.IsWindows() && removed)));
                put = processes == AppCleanup.Failed ? AppCleanup.Failed
                    : processes == AppCleanup.Uncertain || !removed || driverLeft || unclosed != null ? AppCleanup.Uncertain
                    : processes == AppCleanup.NotRun && folders == null ? AppCleanup.NotRun : AppCleanup.Complete;
            }

            if (put is AppCleanup.Failed or AppCleanup.Uncertain)
            {
                var what = processes == AppCleanup.Failed ? "a process it started is still running" : processes == AppCleanup.Uncertain ? "whether everything it started has ended can't be seen"
                    : !removed ? "its folder couldn't be removed" : driverLeft ? "its driver did not stop when it was told to, and what that still holds open is not known" : $"its driver didn't say it did what it had to ({unclosed}), and nothing here shows it";
                var words = $"The session {SessionId} could not be put away: {what}. Look at what is left under {folders?.Root}, end it by hand if it is yours, and release this.";
                // Set aside before anything it held is given back: whoever waits for it is given it only after this is written.
                try
                {
                    foreach (var name in wanted.Append("session:" + SessionId)) { host.Store.Quarantine(name, SessionId, words); quarantined.Add(name); }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    lock (gate) why = $"{why} And what it used could not be set aside ({ex.Message}), so nothing keeps the next session from it.".TrimStart();
                }
                // What is kept of it stays while something of it may be left, for the next start to go by; with nothing running and no folder there is nothing left for it to find.
                if (removed && processes is AppCleanup.Complete or AppCleanup.NotRun) host.Store.Forget(SessionId);
            }
            else if (folders != null) host.Store.Forget(SessionId);
            lease?.Dispose();

            if (begun && Ended)
            {
                // The journal is told, and what it answers is not passed over: a go it still has as started is said to be that.
                try
                {
                    var told = host.Journal!.EndInvocation(request.Reservation!, InvocationState.Interrupted, why: $"The session ended as {Outcome} ({reason}) before its driver finished. Nothing is said of the application by it.");
                    if (!told.Ok) journalSaid = $"The journal did not take that the go under the reservation {request.Reservation} ended ({told.Code}): {told.Message} It still has the go as started.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
                {
                    journalSaid = $"The journal could not be told that the go under the reservation {request.Reservation} ended: {ex.Message} It still has the go as started.";
                }
            }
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
