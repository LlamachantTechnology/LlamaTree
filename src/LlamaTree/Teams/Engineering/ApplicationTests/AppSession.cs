using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.PullRequests;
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
    /// <summary>The repository has an object that stands in for another (a replace ref, a graft); the copy holds more files than are listed; something in the copy is not a file, a folder or a link; the port the go was given can't be had on this computer.</summary>
    public const string StandIn = "standIn", TooManyFiles = "tooManyFiles", SpecialFile = "specialFile", PortUnavailable = "portUnavailable";
    /// <summary>A file a builder reads by itself was found in a folder above the copy, where the host put none.</summary>
    public const string ConfigAbove = "configAbove";
    /// <summary>The session was asked to be driven a second time: one session is one go by one driver. The word of a refused call (<see cref="AppSessionReport.Refusals"/>), never of what a session came to.</summary>
    public const string AlreadyDriven = "alreadyDriven";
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

    internal static string Duration(TimeSpan limit) => limit < TimeSpan.FromSeconds(1)
        ? FormattableString.Invariant($"{limit.TotalMilliseconds:0.####} ms")
        : FormattableString.Invariant($"{limit.TotalSeconds:0.#######} s");

    /// <summary>How long a driver that was told to stop is waited for before it is left behind: the time for cleaning up, and never more than ten seconds.</summary>
    public TimeSpan DriverStop => Cleanup < TimeSpan.FromSeconds(10) ? Cleanup : TimeSpan.FromSeconds(10);
}

/// <summary>What a session is asked to build, start and hold still for a driver.</summary>
/// <param name="Repo">The repository the commit is read from. Only its objects are read: nobody's working folder is used, built in or started from.</param>
/// <param name="Commit">The commit to build and run, by its whole id.</param>
/// <param name="Pinned">The approved scenario with the trusted profile it resolved to, as <see cref="AppScenarioStore.Use"/> or <see cref="AppScenarioStore.Current"/> gave it for the run.</param>
/// <param name="Trusted">The profiles, drivers and fixtures approved on this installation. What is built and started is asked of these again by the session (<see cref="AppTrusted.Build"/>, <see cref="AppTrusted.Launch"/>), never taken from <paramref name="Pinned"/> on its word.</param>
/// <param name="Approved">The run's own record of the approval (one of <see cref="EngineeringReferences.Approved"/>). A scenario that is not exactly this one, by id, version and digest, is refused; so is one whose record names no <see cref="ScenarioRef.Identity"/>, or another than what the trusted profiles hold for it now: it is built and run only under what the run recorded it was approved to run with.</param>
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
    /// <summary>
    /// How the journal is asked leave to start the go: under the lease its caller holds
    /// (<see cref="JournalWrite.Under"/>) and, where the go is started for a pull request that is watched, naming
    /// that watch (<see cref="JournalWrite.Watch"/>). Null only for a go with no <see cref="Reservation"/>: a
    /// reserved go with no lease said is refused before anything is copied. The lease is the caller's, whoever
    /// holds the run's: the session acquires none, renews none and releases none, and gives this to the journal
    /// as it was given, once, when it asks leave. A lease that is no longer the caller's by then is refused there
    /// (<see cref="JournalCode.LeaseLost"/>) and nothing is started. Ending a go as interrupted is not asked under it.
    /// </summary>
    public JournalWrite? Under { get; init; }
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
/// <para>It is given for one go: the go's id, the commit, and the approved scenario and environment
/// (<see cref="AppPinned.Identity"/>) it was asked for. A session takes it only for exactly those, only within
/// <see cref="Life"/> of its being given, by the session's own clock, and only once: the same word handed in again,
/// carried into another request or kept for later is nobody's word. A build made once
/// (<see cref="AppSessions.BuildOnceAsync"/>) takes one like any session, so the goes started from it each need
/// their own.</para>
/// <para>Nothing in the language keeps other code in this program from calling <see cref="ByPerson(string, string, string, string)"/>.
/// What it gives is one place to look for who does: every caller is a control of the person's, and a review of a
/// new one is a review of that.</para>
/// </remarks>
internal sealed class AppAttendance
{
    /// <summary>
    /// How long a person's word is good for after they gave it. The word is looked at as the session begins to be prepared, so this bounds the time from the click to
    /// the beginning of preparing, and not to the application's start: the wait for what the session needs, the copy, the build and the start all come after, each
    /// with its own limit, and can together take far longer.
    /// </summary>
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(2);

    private readonly string? invocation, commit, identity, release;
    private int used;

    private AppAttendance(string surface, string? invocation, string? commit, string? identity, string? release = null) =>
        (Surface, At, this.invocation, this.commit, this.identity, this.release) = (surface, DateTime.UtcNow, invocation, commit, identity, release);

    /// <summary>Where the person said it (a control's name), kept in what the session reports.</summary>
    public string Surface { get; }
    public DateTime At { get; }

    /// <summary>A word given for nothing in particular. No session takes it: it says only where something was said, and is kept for what shows that.</summary>
    public static AppAttendance ByPerson(string surface) => new(surface, null, null, null);

    /// <summary>
    /// For the person's own controls only: their word that the one thing set aside under <paramref name="resource"/>
    /// may be used again, given after they looked at what it names. Nothing that runs by itself calls this: what
    /// is set aside stays so until a person says otherwise. It is no word for a go, and no session takes it.
    /// </summary>
    public static AppAttendance ToRelease(string surface, string resource) => new(surface, null, null, null, resource);

    /// <summary>Why this is not the person's word to release <paramref name="resource"/>; null when it is, and then it has been used and is good for nothing more.</summary>
    internal string? TakeToRelease(string resource, Func<TimeSpan, TimeSpan> clock)
    {
        if (release == null) return "The person's word was given for a go, or for nothing in particular, and not to release something that is set aside.";
        if (release != resource) return "The person's word was given to release something else that is set aside. It is their word for what they looked at, and for nothing else.";
        var age = clock(DateTime.UtcNow - At);
        if (age < TimeSpan.Zero || age >= Life) return $"The person's word was given more than {Life.TotalMinutes:N0} minutes ago (or the clock was set back since): ask again.";
        return Interlocked.Exchange(ref used, 1) == 0 ? null : "The person's word to release this was used already. It is good once: ask again.";
    }

    /// <summary>
    /// For the person's own controls only: the handler of a click, a key or a typed command of the person's, for
    /// the one go they asked for (its id, the commit, the approved scenario and environment). Nothing that runs by
    /// itself (a scheduler, a watch, a worker's request, a recovery) calls this.
    /// </summary>
    public static AppAttendance ByPerson(string surface, string invocationId, string commit, string identity, bool maskedFailure = false) =>
        new(surface, invocationId, commit, identity) { MaskedFailure = maskedFailure };

    internal bool MaskedFailure { get; private init; }

    /// <summary>
    /// Why this is not the person's word for the go named; null when it is, and then it has been used and is good
    /// for nothing more. A word that is refused for what it names is not used up by that.
    /// </summary>
    /// <param name="clock">How long ago it was given, by the clock of whoever asks, given how long it really was.</param>
    internal string? Take(string invocationId, string commitId, string identityOf, Func<TimeSpan, TimeSpan> clock)
    {
        if (invocation == null) return "The person's word was given for no go in particular. A session is started only on their word for that very go.";
        if (invocation != invocationId || commit != commitId || identity != identityOf)
            return "The person's word was given for another go, another commit or another approved scenario and environment than this one. It is their word for what they asked for, and for nothing else.";
        var age = clock(DateTime.UtcNow - At);
        if (age < TimeSpan.Zero || age >= Life) return $"The person's word was given more than {Life.TotalMinutes:N0} minutes ago (or the clock was set back since). It is good for what they asked for then, not for later: ask again.";
        return Interlocked.Exchange(ref used, 1) == 0 ? null : "The person's word for this go was used already. It is good for one session: ask again.";
    }
}

/// <summary>
/// Which build answered one go, and as which process, as the host saw it: what whoever judges goes compares them
/// by, in place of anything the application or a driver says, with the rest of what a judge needs of the go: the
/// commit's tree, the profile and the approved identity, how the session was put away, what the go was for and whose
/// (run, task, go at it), and where it comes among the host's goes. <paramref name="Check"/> is a value only the host can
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
    /// <summary>The commit's tree, as the host read it when it copied the commit out.</summary>
    public string? Tree { get; init; }
    /// <summary>The trusted profile the go was built and started by, by its id.</summary>
    public string? Profile { get; init; }
    /// <summary>The approved scenario and environment it ran (<see cref="AppPinned.Identity"/>), as the trusted profiles held it when the session was prepared and as the run recorded it.</summary>
    public string? Identity { get; init; }
    /// <summary>An <see cref="AppCleanup"/>: how the session was put away. In a go read before its session was stopped it is <see cref="AppGoCleanup.NotYet"/>, which is none of those: nothing is known yet of how it will be put away, and it is not to be read as nothing having been started.</summary>
    public string? Cleanup { get; init; }
    /// <summary>What the go was for (a <see cref="CheckPurpose"/>), with the run, the task and the go at it where the journal reserved it; each of those null for a go a person asked for to look at something.</summary>
    public string? Purpose { get; init; }
    public string? RunId { get; init; }
    public string? TaskId { get; init; }
    public string? AttemptId { get; init; }
    /// <summary>Where the go comes among the goes this installation's host started (<see cref="AppSessionStore.NextGo"/>): taken as its application was started, and greater for a later one.</summary>
    public long Sequence { get; init; }
    /// <summary>Whether the go went as a go does: its driver ran to its end, in time, against the one application. False for a go that was started and did not, which says no build and no process.</summary>
    public bool Whole { get; init; } = true;
    /// <summary>For a go that did not end whole: an <see cref="AppHostTrouble"/> where the host itself saw the application not run as it should; null otherwise.</summary>
    public string? Trouble { get; init; }

    /// <summary>Everything the host's check value is made of: every part of the go but the value itself.</summary>
    internal JsonObject Signed() => new()
    {
        ["invocation"] = InvocationId, ["session"] = SessionId, ["commit"] = Commit, ["tree"] = Tree, ["profile"] = Profile, ["identity"] = Identity, ["build"] = Build, ["process"] = Process,
        ["cleanup"] = Cleanup, ["purpose"] = Purpose, ["run"] = RunId, ["task"] = TaskId, ["attempt"] = AttemptId, ["sequence"] = Sequence, ["whole"] = Whole, ["trouble"] = Trouble,
    };

    public JsonObject ToJson()
    {
        var all = Signed();
        all["check"] = Check;
        return all;
    }
}

/// <summary>
/// One go as the host vouches for it: everything whoever judges goes needs of it, and nothing a driver, an
/// application or a request said. There is one way to come by one, <see cref="AppSessions.Vouched"/>, which gives
/// it only for a go whose every part is under the host's check value: which go and session, the commit and its
/// tree, the profile and the approved identity, which build and which process answered, how the session was put
/// away, what the go was for and whose it was, and where it comes among the host's goes.
/// </summary>
internal sealed class AppVouchedGo : IAppVouched
{
    private AppVouchedGo(AppGoObserved go) => Go = go;

    /// <summary>The go, when <paramref name="host"/> vouches for it; null when it doesn't.</summary>
    /// <summary>The go, when <paramref name="host"/> vouches for it and it is of the kind asked for (one that ended whole, or one that was started and did not); null otherwise.</summary>
    internal static AppVouchedGo? Of(AppSessions host, AppGoObserved? go, bool whole) => go != null && go.Whole == whole && host.Vouches(go) ? new AppVouchedGo(go) : null;

    /// <summary>The go as the session reported it, with the host's check value on it.</summary>
    public AppGoObserved Go { get; }
    public string InvocationId => Go.InvocationId;
    public string SessionId => Go.SessionId;
    public string Commit => Go.Commit;
    public string Tree => Go.Tree ?? "";
    /// <summary>The trusted profile's id (what <see cref="AppSpec.Profile"/> names).</summary>
    public string Profile => Go.Profile ?? "";
    /// <summary>The <see cref="AppPinned.Identity"/> it ran under.</summary>
    public string Identity => Go.Identity ?? "";
    /// <summary>Which build answered (<see cref="AppObserved.Build"/>) and as which process (<see cref="AppObserved.Process"/>).</summary>
    public string? Build => Go.Build.Length > 0 ? Go.Build : null;
    public string? Process => Go.Process.Length > 0 ? Go.Process : null;
    public AppObserved Observed => new(Process, Build);
    /// <summary>An <see cref="AppCleanup"/>.</summary>
    public string Cleanup => Go.Cleanup ?? AppCleanup.NotRun;
    /// <summary>A <see cref="CheckPurpose"/>.</summary>
    public string Purpose => Go.Purpose ?? "";
    public string RunId => Go.RunId ?? "";
    public string TaskId => Go.TaskId ?? "";
    public string AttemptId => Go.AttemptId ?? "";
    /// <summary>The host's own count (<see cref="AppGoObserved.Sequence"/>): a later go has a greater one.</summary>
    public long Sequence => Go.Sequence;
    /// <summary>Whether the go ended whole (<see cref="AppGoObserved.Whole"/>), and where it didn't, what the host saw of the application (<see cref="AppGoObserved.Trouble"/>).</summary>
    public bool Whole => Go.Whole;
    public string? Trouble => Go.Trouble;
}

/// <summary>
/// A build made once, for several sessions to start from (<see cref="AppSessions.BuildOnceAsync"/>): a session of
/// its own that was prepared and built and is never started. Sessions given it (<see cref="AppSessionRequest.Build"/>)
/// start their application in its copy, each with a store, a home and a port of its own, and each holds the copy
/// against what was built, file for file, before it starts and after its driver. Nothing keeps an application from
/// writing in the copy it shares. One that does spoils the build for every go: whichever go's look finds the copy
/// changed says so with a reason of its own (<see cref="AppSessionReason.SharedBuildChanged"/>), naming the goes
/// whose application ran since the copy was last seen as built, and from then on nothing is started from this
/// build (<see cref="Changed"/>): whoever asked builds again. Disposing it stops the sessions still started from it
/// and removes the build.
/// </summary>
internal sealed class AppSharedBuild : IAsyncDisposable
{
    private readonly AppSession session;
    private readonly ConcurrentDictionary<AppSession, byte> users = new();
    private readonly object watch = new();
    private readonly HashSet<string> running = new(StringComparer.Ordinal);
    private readonly List<string> since = [];
    private string? changed;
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
    /// <summary>Why nothing more is started from this build, in words that name the go that found it changed and the goes that ran since it was last whole; null while it is as it was built.</summary>
    public string? Changed { get { lock (watch) return changed; } }
    internal bool Usable => Volatile.Read(ref closed) == 0 && Report.Stage == AppSessionStage.Built && Report.Outcome == AppSessionOutcome.Ok && Changed == null;

    internal bool Join(AppSession user)
    {
        if (!Usable) return false;
        users[user] = 0;
        if (Volatile.Read(ref closed) == 0) return true;
        users.TryRemove(user, out _);
        return false;
    }

    internal void Leave(AppSession user)
    {
        users.TryRemove(user, out _);
        lock (watch)
            if (running.Remove(user.InvocationId)) since.Add(user.InvocationId);
    }

    /// <summary>A go's application was started in the copy.</summary>
    internal void Started(string invocationId) { lock (watch) running.Add(invocationId); }

    /// <summary>A go's look found the copy to be, file for file, what was built: whatever ran before this moment left it whole.</summary>
    internal void Whole() { lock (watch) since.Clear(); }

    /// <summary>
    /// A go's look found the copy changed: said once, by the first to find it, and the same to everyone after.
    /// Which go wrote can't be seen; what is known is which goes' applications ran since the copy was last seen
    /// whole, and those are named.
    /// </summary>
    internal string Spoiled(string foundBy, string when, string? detail)
    {
        lock (watch)
        {
            if (changed != null) return changed;
            var suspects = running.Concat(since).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            return changed = $"The build made once for several goes (session {Report.SessionId}) is no longer, file for file, what was built{(detail != null ? $" ({detail})" : "")}: the go {foundBy} found it so {when}. "
                + (suspects.Count > 0
                    ? $"Since it was last seen as built, the application of {(suspects.Count == 1 ? "this go" : "these goes")} ran in it: {string.Join(", ", suspects)}. What changed it wrote in the folder every go is started in."
                    : "No go's application ran in it since it was last seen as built, so something else changed it.")
                + " Nothing more is started from this build, and what answered from it since can't be said to be what was built: build again, and don't try this build again.";
        }
    }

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
/// <param name="Owns">Whether a process is the application's: the one started or one it started. What a window is matched by. Once the session is being put away, or the driver was left behind, the answer is no for every process.</param>
/// <param name="Done">
/// The driver says it saw one of its own duties done (<see cref="AppCleanupDuty.CloseBrowserContext"/>,
/// <see cref="AppCleanupDuty.CloseWindow"/>). A driver that fails before it says so does not by that alone leave the
/// session set aside: a window is the application's and goes with its processes, which the host sees ended; a
/// browser's own state is seen gone on Windows when the driver's folder could be removed whole, which a browser
/// still running would prevent. Elsewhere a folder is removed from under a running program, so there only the
/// driver's word shows it. The word is taken only while the driver is waited for: from a driver that was left behind,
/// and from anyone once the session is being put away, it is refused (it throws <see cref="InvalidOperationException"/>).
/// What can't be taken back from a driver that was left behind is what it was given as plain values (the address, the
/// folder's name, the environment): the application behind the address is ended, the folder is removed and looked
/// for again when the driver ends, and the port is set aside so that no later go is driven on it meanwhile.
/// </param>
/// <remarks>
/// For whoever writes a driver: what the driver delivers is the driver's, and the host says nothing of it. One thing
/// the judge holds a driver to is said here because every driver meets it: an assertion about a field that is not
/// there is written with "absent: true". A missing field reported as a present null is another observation, and
/// is judged as one.
/// </remarks>
/// <param name="ProcessId">Which process the application is, for a driver that drives a window (a profile of kind <see cref="AppKind.Desktop"/>), which finds the window by it. Null for a driver of a service or of a page (<see cref="AppKind.Api"/>, <see cref="AppKind.Browser"/>): those are given where the application answers and have no use for its process.</param>
/// <param name="StartedAt">When that process was started, with <paramref name="ProcessId"/> and null where it is.</param>
/// <param name="Owns">Whether a process is the application's or one it started; says no to everything where <paramref name="ProcessId"/> is null.</param>
/// <param name="StopWithin">How long the driver has to end once its token is cancelled. One that doesn't is left behind: the session is put away without it and set aside.</param>
internal sealed record AppBound(Uri? Origin, string InvocationId, int? ProcessId, DateTime? StartedAt, string DriverFolder, IReadOnlyDictionary<string, string> Environment, Func<int, bool> Owns, Action<string> Done)
{
    public TimeSpan StopWithin { get; init; }
    public DesktopTarget? Desktop { get; init; }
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
    /// <remarks>
    /// What it costs: every file of the copy is read and hashed, each time. A session lists its copy five times for
    /// one go (after the build, as the start has its turn, when the application is ready, before the driver and
    /// after it), so a go costs five readings of everything that was built, at most <see cref="MaxFiles"/> files a
    /// time. It stops when <paramref name="ct"/> says so (thrown as that), and gives
    /// up, with why, when it has taken <paramref name="within"/> by <paramref name="clock"/>: the session gives it
    /// the limit of the part it belongs to. Both count in the middle of a file too (<see cref="Listed"/>).
    /// </remarks>
    public static AppBuildManifest? Of(string copy, string entry, out string? why, CancellationToken ct, TimeSpan? within = null, Func<TimeSpan, TimeSpan>? clock = null) =>
        Of(copy, entry, out why, out _, ct, within, clock);

    public static AppBuildManifest? Of(string copy, string entry, out string? why) => Of(copy, entry, out why, out _, CancellationToken.None);

    /// <param name="late">Whether nothing is listed only because it took too long: which says nothing of the copy.</param>
    internal static AppBuildManifest? Of(string copy, string entry, out string? why, out bool late, CancellationToken ct, TimeSpan? within = null, Func<TimeSpan, TimeSpan>? clock = null)
    {
        var listed = Listed(copy, entry, out why, out var reason, ct, within, clock);
        late = reason == AppSessionReason.ListTimeout;
        return listed;
    }

    /// <summary>
    /// <see cref="Of(string, string, out string?, CancellationToken, TimeSpan?, Func{TimeSpan, TimeSpan}?)"/>, saying
    /// also why nothing is listed where that is nothing a build did wrong.
    /// </summary>
    /// <remarks>
    /// The limit and the stop are looked at before each file and again as each piece of a file is read (a megabyte
    /// at a time), so one very large file is given up or stopped in the middle like the listing between two files.
    /// Only a file, a folder or a link is ever opened or gone into: a pipe with a name, a socket or a device in the
    /// copy is refused as soon as it is seen (opening a pipe nobody writes to would wait for ever). A file is opened
    /// so that it can't wait and is asked what it is once open, so one swapped for a pipe between the look and the
    /// open is refused too and never waited on (<see cref="AppSessionNative.OpenFile"/>). On Windows a name the
    /// system keeps for a device ("NUL.txt", "COM1") is, in a folder, an ordinary file, and is listed as one.
    /// </remarks>
    /// <param name="reason">Why nothing is listed where that says nothing of what was built, as an <see cref="AppSessionReason"/>: it took too long (<see cref="AppSessionReason.ListTimeout"/>), there are more files than are listed (<see cref="AppSessionReason.TooManyFiles"/>), or something there is not a file, a folder or a link (<see cref="AppSessionReason.SpecialFile"/>). Null otherwise.</param>
    internal static AppBuildManifest? Listed(string copy, string entry, out string? why, out string? reason, CancellationToken ct, TimeSpan? within = null, Func<TimeSpan, TimeSpan>? clock = null)
    {
        (why, reason) = (null, null);
        var watch = Stopwatch.StartNew();
        bool Late() => within is { } limit && (clock?.Invoke(watch.Elapsed) ?? watch.Elapsed) >= limit;
        try
        {
            if (!File.Exists(Path.Combine([copy, .. entry.Split('/')]))) { why = $"{entry} isn't in the copy."; return null; }
            // The file that is started has nothing kept beside its contents under its own name (an alternate data stream, on Windows): what is listed and held is the
            // contents, and a stream beside them is read by whoever names it and is in no digest. Other files' streams are not looked for, and that is said in the report.
            if (AppSessionNative.Streams(Path.Combine([copy, .. entry.Split('/')])) is { Count: > 0 } streams)
            {
                (why, reason) = ($"{entry}, the file that is started, has more kept under its name than its contents (alternate data streams: {string.Join(", ", streams.Take(5))}). They are in no digest, so the copy isn't listed, and nothing is started from a copy that isn't.", AppSessionReason.SpecialFile);
                return null;
            }
            var files = new List<AppBuiltFile>();
            var folders = new Stack<string>();
            var buffer = new byte[1 << 20];
            folders.Push(copy);
            while (folders.Count > 0)
                foreach (var e in new DirectoryInfo(folders.Pop()).EnumerateFileSystemInfos())
                {
                    ct.ThrowIfCancellationRequested();
                    if (Late()) { (why, reason) = ($"the copy was not listed in time: {files.Count} files in {AppSessionLimits.Duration(within!.Value)}, and there are more", AppSessionReason.ListTimeout); return null; }
                    var name = Path.GetRelativePath(copy, e.FullName).Replace('\\', '/');
                    // A name that ends in a dot or a blank is, to Windows, the name without it wherever it is not asked for in a special way: "bin." would be listed
                    // as what is in "bin", and read as it. Nothing a build makes is called so; one that is there is refused, by name.
                    if (OperatingSystem.IsWindows() && e.Name.Length > 0 && e.Name[^1] is '.' or ' ')
                    {
                        var written = Path.GetRelativePath(copy, Path.GetDirectoryName(e.FullName)!).Replace('\\', '/') is var inFolder && inFolder == "." ? e.Name : inFolder + "/" + e.Name;
                        (why, reason) = ($"\"{written}\" has a name that ends in a dot or a blank, which Windows reads as the name without it: what would be listed under it is what another name holds. The copy isn't listed, and nothing is started from a copy that isn't.", AppSessionReason.SpecialFile);
                        return null;
                    }
                    if (files.Count >= MaxFiles) { (why, reason) = ($"More than {MaxFiles} files are in the copy: too many to list, so what was started can't be said to be what was built.", AppSessionReason.TooManyFiles); return null; }
                    // On Windows every link says so in what the folder keeps of it; asking further would be asking by a name that, for "NUL.txt" or "COM1", is a device.
                    if (e.Attributes.HasFlag(FileAttributes.ReparsePoint) || !OperatingSystem.IsWindows() && e.LinkTarget != null)
                    {
                        FileSystemInfo? final = null;
                        try { final = e.ResolveLinkTarget(returnFinalTarget: true); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a link the system won't follow leads nowhere that can be vouched for */ }
                        if (final == null || !OriginPaths.Inside(final.FullName, copy))
                        { why = $"{name} is a link that leads out of the copy, or nowhere. What is read through it is not something that was built from this commit."; return null; }
                        files.Add(new AppBuiltFile(name, "link:" + e.LinkTarget, 0));
                    }
                    else if (e is DirectoryInfo) folders.Push(e.FullName);
                    else if (AppSessionNative.Special(e.FullName) is { } kind)
                    {
                        (why, reason) = ($"{name} is {kind}, and not a file, a folder or a link. It is not opened, so the copy isn't listed, and nothing is started from a copy that isn't.", AppSessionReason.SpecialFile);
                        return null;
                    }
                    else
                    {
                        // Read a piece at a time, so that the limit and a stop count in the middle of a large file too.
                        string? hash = null;
                        try
                        {
                            // Opened so that it can neither wait nor be a device (by its whole name on Windows, without waiting elsewhere), and what was opened is a file.
                            using var stream = AppSessionNative.OpenFile(e.FullName, out var swapped);
                            if (stream == null)
                            {
                                (why, reason) = ($"{name} is {swapped}. It is not read, so the copy isn't listed, and nothing is started from a copy that isn't.", AppSessionReason.SpecialFile);
                                return null;
                            }
                            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
                            for (int read; (read = stream.Read(buffer, 0, buffer.Length)) > 0;)
                            {
                                sha.AppendData(buffer, 0, read);
                                ct.ThrowIfCancellationRequested();
                                if (Late()) { (why, reason) = ($"the copy was not listed in time: {files.Count} files in {AppSessionLimits.Duration(within!.Value)}, and {name} was still being read", AppSessionReason.ListTimeout); return null; }
                            }
                            hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { /* said below */ }
                        if (hash == null) { why = $"{name} couldn't be read."; return null; }
                        files.Add(new AppBuiltFile(name, "sha256:" + hash, ((FileInfo)e).Length));
                    }
                }
            return new AppBuildManifest(entry, [.. files.OrderBy(f => f.Path, StringComparer.Ordinal)]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { why = $"What was built couldn't be read: {ex.Message}"; return null; }
    }
}

/// <summary>A call the session did not do, with its answer: the word for why (an <see cref="AppSessionReason"/>), which call it was, when, and the same in words.</summary>
internal sealed record AppRefusedCall(string Code, string Call, DateTime At, string Why);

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
    /// <summary>Where the person said they asked for it (<see cref="AppAttendance.Surface"/>), when their word was taken for this go; null when nobody did, and when the session ended before the word was looked at or the word was not taken.</summary>
    public string? Attended { get; init; }
    /// <summary>What the journal answered when it was told the go ended, where it refused or couldn't be told; null when it took it, or was not to be told. The go's state in the journal is then not what this report says.</summary>
    public string? Journal { get; init; }
    /// <summary>What this session could not look at, in words: said, so that nobody takes it for looked at.</summary>
    public IReadOnlyList<string> Unverified { get; init; } = [];
    /// <summary>What a builder, a runtime or a package tool reads by itself that stood in the folders above the sessions' folder as the session began, each by its path and what it held.</summary>
    public IReadOnlyList<AppBuiltFile> ReadAbove { get; init; } = [];
    /// <summary>
    /// What was asked of the session and not done, each with a word of its own, beside what the session came to: a call that was refused changes nothing of the
    /// outcome or of a go that is vouched for, so whoever made the call reads its answer here. Empty when everything asked was done or is said by the outcome.
    /// </summary>
    public IReadOnlyList<AppRefusedCall> Refusals { get; init; } = [];
    /// <summary>Which build answered this go and as which process, in a form the host vouches for; null unless the driver ran to its end, within its time, against the one application and it was that application before and after. Read after the session was stopped, it says how the session was put away (<see cref="AppGoObserved.Cleanup"/>). Whoever judges goes is given it through <see cref="AppSessions.Vouched"/> and by no other way.</summary>
    public AppGoObserved? Go { get; init; }
    /// <summary>For a go whose application was started and that did not end whole: what the host says of it, in the same vouched form, with no build and no process. Null for a whole go, for one that started nothing, and before the session was stopped.</summary>
    public AppGoObserved? NotWhole { get; init; }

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
        ["refusals"] = new JsonArray([.. Refusals.Select(r => (JsonNode)new JsonObject { ["code"] = r.Code, ["call"] = r.Call, ["at"] = r.At.ToString("O", CultureInfo.InvariantCulture), ["why"] = r.Why })]),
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
/// creates nothing. Preparing is one such step too: a stop that comes while a session is being prepared cancels
/// what that waits for and puts away what was made only when it has ended, and the session is not prepared after it.</para>
/// <para>The copy is the commit's files byte for byte: written with nothing that changes a file on its way out (the
/// person's line-ending setting, attributes, filters, hooks), and held against the commit, file by file, before
/// anything is built from it and again after the build.</para>
/// <para>A folder of its own is not a sandbox, and none of this is a security boundary: see <see cref="AppSessionEnvironment"/>.</para>
/// </remarks>
internal sealed partial class AppSession : IAsyncDisposable
{
    private readonly AppSessions host;
    private readonly AppSessionRequest request;
    private readonly bool buildOnly;
    private readonly CancellationTokenSource stopping = new();
    private readonly SemaphoreSlim cleaning = new(1, 1), acting = new(1, 1);
    private readonly object gate = new();
    private readonly Dictionary<string, long> timings = new(StringComparer.Ordinal);
    private readonly HashSet<string> done = new(StringComparer.Ordinal);
    private readonly List<AppRefusedCall> refusals = [];
    private int driveCalls;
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
    private AppPrivateDesktop? desktop;
    private AppSessionBuild? built;
    private AppSessionLaunch? launched;
    private AppSessionReadiness? readiness;
    private AppSessionReported? reported;
    private AppObserved observed = new(null, null);
    private AppGoObserved? go, notWhole;
    private bool unresponsive;
    private HttpClient? http;
    private bool begun, cleaned, abandoned, driven, exercised, joined, driverLeft, deaf, putAwayWhole, attended;
    private List<AppBuiltFile> above = [];
    private long sequence;
    private int leftSteps, leftSeen, drives;
    /// <summary>The driver that was started, from the moment it was, and what ends when <see cref="DriveAsync"/> has returned: what putting the session away waits for.</summary>
    private Task? driverTask;
    private readonly TaskCompletionSource driveReturned = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool putAway;
    private string? empty;
    private List<(string Path, string Mode, string Blob)> committed = [];
    private Dictionary<string, string> committedLinks = new(StringComparer.Ordinal);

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

    private void Reach(string next) { lock (gate) if (stage != AppSessionStage.Stopped) stage = next; }

    private void Took(string what, Stopwatch watch) { lock (gate) timings[what] = watch.ElapsedMilliseconds; }

    private AppSessionLimits Limits => request.Limits;

    /// <summary>
    /// How long one limited part has taken, by the session's own clock. A limit is held by this as well as by a
    /// timer: when what was waited for ends, the clock is asked, and a part that took its limit or longer was out
    /// of time whatever it then ended as. A timer alone loses to whatever ends in the moment it fires.
    /// </summary>
    private TimeSpan Elapsed(string what, Stopwatch watch) => Elapsed(what, watch.Elapsed);

    private TimeSpan Elapsed(string what, TimeSpan really) => host.Clock?.Invoke(what, really) ?? really;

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
    /// one, when it begins at a top without being whole ("\Users\x" and "/Users/x" on Windows, which are on
    /// whatever drive the program is on, and "C:x", which is wherever that drive's own folder is), or goes up with
    /// "..". An argument that names a file of more arguments ("@file", "-rsp:file") is refused whatever is in the
    /// file: nobody approved its contents, and nothing here reads them. One that holds something to be filled in
    /// later ("$(Name)", "@(Items)", "%(Detail)", "%NAME%") is refused too: what it comes to is decided by the builder or the system, from
    /// what the candidate's own files or the environment say, and is nothing the approval saw. Every argument is
    /// looked at as the builder will see it, with every quote in it taken away first, wherever it stands; and one
    /// in which a character is written as a percent sign and two hexadecimal digits ("%2e", "%5C", "%3A"), which
    /// MSBuild turns back into the character, is refused outright.
    /// </summary>
    /// <remarks>
    /// <para>A whole argument that begins with "/" is a path on every system, so a switch written "/p:…" is refused as one; the profile writes it "-p:…".</para>
    /// <para>What stays open, said plainly, because it is in the commit's own files and not in the command: a file
    /// of arguments or of properties MSBuild reads by itself from inside the copy (Directory.Build.rsp, MSBuild.rsp,
    /// Directory.Build.props and .targets, Directory.Packages.props), a global.json or a nuget.config in the copy,
    /// and a property in the candidate's projects that says where packages or output go (RestorePackagesPath,
    /// OutDir set in a project file). They are the commit's own, are what it is built with, and none of them is
    /// looked at here. The build runs as the person and is kept in by nothing the system enforces
    /// (<see cref="AppSessionEnvironment"/>): only a profile whose command turns those off ("-noAutoResponse", a
    /// "--configfile" in the session's folder) closes them, and only as far as the builder honours it. The same
    /// files in a folder ABOVE the copy are not the commit's: in the sessions' folder they are refused, and above
    /// it they are held as found when the session began and said in the report (<see cref="Above"/>).</para>
    /// </remarks>

    internal static (string Reason, string Why)? Outside(AppCommand filled, string what, string root, string copy, string? also = null)
    {
        bool Within(string full) => OriginPaths.Inside(full, root) || also != null && OriginPaths.Inside(full, also);
        static bool Separates(char c) => c is '=' or ':' or ';' or ',';
        var first = true;
        foreach (var written in filled.Arguments)
        {
            // Looked at as the builder will see it: a double quote, around the whole, around a part or in the middle of a name, is taken away by whatever reads the
            // argument (the builder's own reading of a switch and of a property's value), so every test below is of the argument without any. A single quote is a
            // character like any other in a name (a folder called "a person's own" is one folder), and is taken away only where it stands around a whole text.
            var unquoted = written.Replace("\"", "");
            var argument = unquoted.Length >= 2 && unquoted[0] == '\'' && unquoted[^1] == '\'' ? unquoted[1..^1] : unquoted;
            // A package manager started as the profile reader asks for it: node by its whole path, and as its first argument the manager's own script in that
            // installation of node. That script is the program that was named, as much as node is; it is outside the session's folder as node is, and is no output.
            var own = first && OwnScript(filled.Executable, argument);
            first = false;
            if (own) continue;
            if (argument.TrimStart().StartsWith('@') || argument.TrimStart('-', '/').StartsWith("rsp:", StringComparison.OrdinalIgnoreCase) && argument.Length > 0 && argument[0] is '-' or '/')
                return (AppSessionReason.ResponseFile, $"{what} names {argument}, a file of more arguments. Nobody approved what is in it, so nothing is started with it: the profile says every argument itself.");
            // A percent sign and two hexadecimal digits is a character written another way, which MSBuild turns back into the character after anything here has looked:
            // "%2e%2e" is "..", "%5C" a separator, "%3A" a drive's colon. No argument of a build or a start needs one, so one is refused outright.
            if (Escaped().IsMatch(argument))
                return (AppSessionReason.Expansion, $"{what} holds {written}, in which a character is written as a percent sign and two digits (%2e, %5C, %3A …). The builder turns that back into the character after the argument was looked at, so what it names is not what was looked at, and nothing is started with it: the profile writes the character itself.");
            if (argument.Contains("$(", StringComparison.Ordinal) || argument.Contains("@(", StringComparison.Ordinal) || argument.Contains("%(", StringComparison.Ordinal) || Expanded().IsMatch(argument))
                return (AppSessionReason.Expansion, $"{what} holds {argument}, part of which is filled in later by the builder or the system ($(…), @(…), %(…) or %…%), from whatever they then hold. Nobody approved what it comes to, so nothing is started with it: the profile says every path itself.");
            var texts = new List<string> { argument };
            // A short switch can take a path without a delimiter (-o/tmp, -I../inc). Keep the whole argument
            // too. An ambiguous drive-relative spelling (-oD:x) still needs the program's own option reader.
            var attached = argument.Length > 2 && argument[0] == '-' && char.IsAsciiLetter(argument[1]) &&
                (argument[2] is '/' or '\\' || argument.AsSpan(2).StartsWith("..") || Path.IsPathFullyQualified(argument[2..]));
            if (attached) texts.Add(argument[2..]);
            for (var i = 0; i < argument.Length - 1; i++)
            {
                if (!Separates(argument[i])) continue;
                // An address (http://…) is not a path, though after its colon it looks like one where paths begin with "/".
                if (argument[i] == ':' && argument.AsSpan(i + 1).StartsWith("//") && new[] { "http", "https", "ws", "wss" }.Any(s => argument.AsSpan(0, i).EndsWith(s, StringComparison.OrdinalIgnoreCase))) continue;
                // A drive's colon ("C:\x", "C:x") where a text begins is part of the path, not the end of a switch's name: what follows it is not a path of its own.
                if (argument[i] == ':' && i >= 1 && char.IsAsciiLetter(argument[i - 1]) && (i == 1 || attached && i == 3 || Separates(argument[i - 2]) || char.IsWhiteSpace(argument[i - 2]) || argument[i - 2] == '\'')) continue;
                texts.Add(argument[(i + 1)..]);
            }
            // A value is what follows the blanks and tabs before it: the builder takes those away, and what is left is the path.
            // Every kind of blank the system knows is taken away, as the builder does (a no-break space before ".." is no part of a name to it). A text in single
            // quotes is what stands in them, also where something follows the closing one ("'C:\x';y").
            foreach (var text in texts.Select(t => t.Trim()).Select(t => t.Length >= 2 && t[0] == '\'' && t.IndexOf('\'', 1) is > 0 and var close ? t[1..close].Trim() : t))
            {
                if (text.Length == 0) continue;
                // A file of more arguments named as a value ("--cfg=@args.rsp"), a name the program or a shell fills in from the environment ("$HOME/x", "${TMP}"),
                // and the person's own folder written short ("~/x"): each is somewhere nobody approved, decided by the program when it runs.
                if (text[0] == '@' && text.Length > 1 && text != argument)
                    return (AppSessionReason.ResponseFile, $"{what} names {text} in {argument}, a file of more arguments. Nobody approved what is in it, so nothing is started with it: the profile says every argument itself.");
                if (EnvironmentName().IsMatch(text))
                    return (AppSessionReason.Expansion, $"{what} holds {text}, part of which a program fills in from the environment ($NAME, ${{NAME}}). Nobody approved what it comes to, so nothing is started with it: the profile says every path itself.");
                if (text == "~" || text.StartsWith("~/", StringComparison.Ordinal) || text.StartsWith("~\\", StringComparison.Ordinal))
                    return (AppSessionReason.OutputOutsideRoot, $"{what} names {text}, which a program takes for the person's own folder. That is outside the session's own folder.");
                // A part that is ".." once the blanks around it are taken away, and is not written so: the builder and the system take those blanks away at
                // different moments, and what the path comes to depends on which of them reads it. Nothing that stays in the session's folder needs one.
                if (text.Split('/', '\\').Any(part => part != ".." && part.Trim() == ".."))
                    return (AppSessionReason.EscapingPath, $"{what} names {text.Trim()}, in which a part is \"..\" with blanks around it. What that comes to depends on who reads it, and it can lead out of the session's own folder.");
                // On Unix the filesystem can keep a backslash in a name, while a builder can read it as a
                // separator. Both interpretations have to stay inside, including mixed-separator traversals.
                foreach (var path in !OperatingSystem.IsWindows() && text.Contains('\\') ? new[] { text, text.Replace('\\', '/') } : new[] { text })
                {
                    try
                    {
                        if (Path.IsPathFullyQualified(path))
                        {
                            if (!Within(Path.GetFullPath(path)))
                                return (AppSessionReason.OutputOutsideRoot, $"{what} names {text}, which is outside the session's own folder. Everything it reads and writes by name is in that folder: the copy, the store, its temporary files.");
                        }
                        else if (Path.IsPathRooted(path))
                            return (AppSessionReason.OutputOutsideRoot, $"{what} names {text}, which begins at the top of a drive without saying which, or on a drive without saying where from. Where that is depends on where the program happens to be, and nothing says it is the session's own folder: the profile names a whole path in that folder.");
                        else if (text.Split('/', '\\').Contains("..") && !Within(Path.GetFullPath(Path.Combine(copy, path))))
                            return (AppSessionReason.EscapingPath, $"{what} names {text}, which leads out of the session's own folder.");
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException) { /* not a path */ }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// The names a builder, a runtime or a package tool reads by itself from the folders above where it works, going up: MSBuild (Directory.Build.props, .targets and
    /// .rsp, Directory.Packages.props, Directory.Solution.props and .targets, MSBuild.rsp), the dotnet host and its tools (global.json, the folder .config for
    /// dotnet-tools.json), NuGet (nuget.config, in any case), editors and analysers (.editorconfig, .globalconfig), node and npm, yarn and pnpm (the folder
    /// node_modules, package.json, .npmrc, .yarnrc and what begins so, pnpm-workspace.yaml, .pnpmfile.cjs), TypeScript (tsconfig.json), deno and bun (deno.json,
    /// deno.jsonc, bunfig.toml), cargo (Cargo.toml, the folder .cargo), go (go.mod, go.work), Maven and Gradle (pom.xml, gradle.properties, and what begins
    /// settings.gradle or build.gradle), Python's tools (pyproject.toml, setup.cfg, tox.ini, pytest.ini, conftest.py) and what many programs read for their
    /// environment (.env). What is not on it is not looked at (<see cref="NotReadGoingUp"/>).
    /// </summary>
    internal static readonly IReadOnlyList<string> ReadGoingUp =
    [
        "Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props", "Directory.Solution.props", "Directory.Solution.targets", "MSBuild.rsp",
        "global.json", ".config", "nuget.config", ".editorconfig", ".globalconfig",
        "node_modules", "package.json", ".npmrc", ".yarnrc", "pnpm-workspace.yaml", ".pnpmfile.cjs", "tsconfig.json", "deno.json", "deno.jsonc", "bunfig.toml",
        "Cargo.toml", ".cargo", "go.mod", "go.work", "pom.xml", "gradle.properties", "settings.gradle", "build.gradle",
        "pyproject.toml", "setup.cfg", "tox.ini", "pytest.ini", "conftest.py", ".env",
    ];

    /// <summary>Names that count by how they begin: .yarnrc.yml, settings.gradle.kts, build.gradle.kts.</summary>
    private static readonly string[] BeginsGoingUp = [".yarnrc", "settings.gradle", "build.gradle"];

    /// <summary>What is looked up going up by tools whose names are not on the list, in words for the report: nothing here finds those.</summary>
    internal const string NotReadGoingUp = "Not looked for above the copy: what other tools read going up, by names that are not on the list, among them Bazel (WORKSPACE, MODULE.bazel, .bazelrc), "
        + "CMake (CMakePresets.json), Ruby (Gemfile, .ruby-version), PHP (composer.json), Babel, ESLint, Prettier and Jest (their own files), version pickers (.nvmrc, .node-version, .tool-versions, "
        + "rust-toolchain), Python's own packages (an __init__.py or a .pth file in a folder above), git's own files (.gitattributes, .gitignore, .git), and any folder a program searches because the "
        + "environment says so (PATH, NODE_PATH, PYTHONPATH). And nothing in the person's own settings that is not in a folder above the copy (their ~/.gitconfig, ~/.m2, ~/.gradle, ~/.cargo, ~/.nuget).";

    /// <summary>Whether a builder reads <paramref name="name"/> by itself going up.</summary>
    private static bool GoingUp(string name) => ReadGoingUp.Contains(name, StringComparer.OrdinalIgnoreCase) || BeginsGoingUp.Any(b => name.StartsWith(b, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Everything a builder reads by itself (<see cref="ReadGoingUp"/>, compared without regard to case, and what
    /// begins as one of <see cref="BeginsGoingUp"/>) that stands in a folder above <paramref name="copy"/>, from the folder the copy is in up
    /// to the top of the drive (or <paramref name="top"/>, for a test), nearest first. Inside the copy the same
    /// names are the commit's own and are not looked at. A folder that can't be listed is asked for each name by
    /// itself, which misses a name that only begins as one of them (.yarnrc.yml), and is given in <paramref name="unlisted"/> so that it can be said.
    /// Of the folder ".config" only dotnet-tools.json in it counts, and is what is given.
    /// </summary>
    internal static IReadOnlyList<string> FoundAbove(string copy, string? top = null, List<string>? unlisted = null)
    {
        static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        var found = new List<string>();
        top = top == null ? null : Path.GetFullPath(top);
        for (var folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(copy))); folder != null; folder = Path.GetDirectoryName(folder))
        {
            List<string> here;
            try { here = [.. Directory.EnumerateFileSystemEntries(folder).Where(entry => Path.GetFileName(entry) is { } name && GoingUp(name)).Order(StringComparer.Ordinal)]; }
            catch (DirectoryNotFoundException) { here = []; }   // not there (yet): nothing is in it
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                here = [.. ReadGoingUp.Select(name => Path.Combine(folder, name)).Where(asked => File.Exists(asked) || Directory.Exists(asked))];
                unlisted?.Add(folder);
            }
            foreach (var entry in here)
            {
                if (!Path.GetFileName(entry).Equals(".config", StringComparison.OrdinalIgnoreCase)) found.Add(entry);
                else if (Path.Combine(entry, "dotnet-tools.json") is var tools && File.Exists(tools)) found.Add(tools);
            }
            if (top != null && Same(folder, top)) break;
        }
        return found;
    }

    /// <summary>The most a file above may hold to be held by its contents, and the most entries a folder above may have to be held by its listing.</summary>
    internal const long HeldAboveBytes = 256L << 20;
    internal const int HeldAboveEntries = 20_000;

    /// <summary>
    /// What one of them holds, as it is compared. A file: the digest of all of it, whatever its size up to <see cref="HeldAboveBytes"/>; a larger one is not held, and
    /// says so ("notHeld:tooLarge"), never taken for the same by its size and time. A folder (node_modules, .cargo): the digest of a listing of everything in it,
    /// links not followed, up to <see cref="HeldAboveEntries"/> entries ("listing:…"): a file by its path, its size and when it was last written, a folder by its
    /// path alone, a link by its path and where it leads. A folder's own time is left out because looking changes it (the system brings up to date what a folder
    /// shows of the folders in it when one of them is let go of, and a listing opens each), so that a listing never changes what the next one holds. What goes
    /// unseen by that: a folder's time set to another by hand, and a file put in a folder and taken out again between two looks; neither leaves anything
    /// there to be read. Every file that is added, removed, renamed, of another size or written at another time is still seen. What a file in it
    /// holds is not read, so a file changed with its size and time kept is not seen. A folder with more is not held ("notHeld:tooMany"), and one that can't be
    /// listed neither ("notHeld:unlisted"). What can't be read is "unread".
    /// </summary>
    internal static string HeldAbove(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                var lines = new List<string>();
                var open = new Stack<string>();
                open.Push(path);
                try
                {
                    while (open.Count > 0)
                        foreach (var entry in new DirectoryInfo(open.Pop()).EnumerateFileSystemInfos())
                        {
                            if (lines.Count >= HeldAboveEntries) return "notHeld:tooMany";
                            var link = entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || entry.LinkTarget != null;
                            // A folder's line holds no time, and a link's none either: what a folder shows of when the folders in it were written is brought up to date by the system
                            // when one of them is let go of, and this listing opens each. With the time in the line, one listing changed what the next one held.
                            var held = link ? "link|" + entry.LinkTarget : entry is FileInfo file ? $"{file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{file.LastWriteTimeUtc.Ticks}" : "folder";
                            lines.Add($"{Path.GetRelativePath(path, entry.FullName).Replace('\\', '/')}|{held}");
                            if (entry is DirectoryInfo && !link) open.Push(entry.FullName);
                        }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "notHeld:unlisted"; }
                lines.Sort(StringComparer.Ordinal);
                return $"listing:{lines.Count}:sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', lines))));
            }
            var info = new FileInfo(path);
            if (info.Length > HeldAboveBytes) return "notHeld:tooLarge";
            using var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            return "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(read));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "unread"; }
    }

    /// <summary>
    /// Why nothing is prepared, built or started now, as a reason and words, for what a builder would read by
    /// itself above the copy; null when nothing stands against it. Asked as the session begins
    /// (<paramref name="begin"/>), before each build and before each start.
    /// <list type="bullet">
    /// <item>In the sessions' folder (the session's own folder included) nothing of the kind is ever the host's,
    /// and the folder outlives every session: a candidate's build can have left a file there for every build
    /// after it. One found there is refused, by name.</item>
    /// <item>Above the sessions' folder such a file is the person's own (their global.json, their .editorconfig, a
    /// nuget.config at the top of a drive), in folders no candidate's process is given anything to write in. It is
    /// held as it was found when the session began, by its path and what it holds, and said in the report
    /// (<see cref="AppSessionReport.ReadAbove"/>); one that has changed, come or gone since is refused.</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// Stated limits. What stands above the sessions' folder is read by the build and is not approved by anyone:
    /// the report names it, and nothing more. A candidate's process runs as the person and can write there all
    /// the same, between two sessions, and the next session then begins with what it left: only a host that runs
    /// candidates as another account closes that. The look is before the build and before the start, not while
    /// they run. And a person's own settings for their tools in their own folder (.npmrc, .yarnrc, .cargo) are
    /// held like the rest, never refused, though the tools read them for every build anywhere.
    /// </remarks>
    internal const string NotListedAbove = "notListed";

    private (string Reason, string Why)? Above(string copy, bool begin = false)
    {
        var unlisted = new List<string>();
        var found = FoundAbove(copy, host.AboveTop, unlisted);
        var sessions = host.Store.Folder;
        if (found.FirstOrDefault(f => OriginPaths.Inside(f, sessions)) is { } planted)
            return (AppSessionReason.ConfigAbove, $"{planted} stands in the sessions' folder ({sessions}), above the copy of the commit and not in the project. A builder, a runtime or a package tool reads a file of that name by itself "
                + "from the folders above where it works, so the build or the application would be run with what it says, which is in no commit and which nobody approved. The host puts nothing of the kind there: "
                + "an earlier build may have. Nothing is prepared, built or started while it is there: look at who put it there, and take it away.");
        // A folder above that can't be listed is said as that: a name that only begins as one of them may be in it, and was not found.
        var now = found.Select(f => new AppBuiltFile(f, HeldAbove(f), 0)).Concat(unlisted.Select(f => new AppBuiltFile(f, NotListedAbove, 0))).ToList();
        if (begin)
        {
            lock (gate) above = now;
            return null;
        }
        List<AppBuiltFile> was;
        lock (gate) was = above;
        var (first, how) = now.FirstOrDefault(n => was.All(w => w.Path != n.Path)) is { } come ? (come.Path, "was not there when the session began")
            : was.FirstOrDefault(w => now.All(n => n.Path != w.Path)) is { } gone ? (gone.Path, "was there when the session began and is gone")
            : now.FirstOrDefault(n => was.Any(w => w.Path == n.Path && w.Digest != n.Digest)) is { } changed ? (changed.Path, "has changed since the session began")
            : (null, "");
        return first == null ? null
            : (AppSessionReason.ConfigAbove, $"{first}, in a folder above the sessions' folder ({sessions}) and not in the project, {how}. A builder, a runtime or a package tool reads a file of that name by itself from the folders "
                + "above where it works. What stood there as the session began is the person's own and is said in the report; what changes under a session is not what it began with, so nothing more is built or started in it. Run it again when it is as you mean it to be.");
    }

    [GeneratedRegex("%[0-9A-Fa-f]{2}")]
    private static partial Regex Escaped();

    [GeneratedRegex("%[A-Za-z_][A-Za-z0-9_()]*%")]
    private static partial Regex Expanded();

    [GeneratedRegex(@"\$(?:[A-Za-z_]|\{)")]
    private static partial Regex EnvironmentName();

    /// <summary>
    /// Whether <paramref name="argument"/> is the script of a package manager in the same installation of node as <paramref name="executable"/>, which is node by its
    /// whole path: under "node_modules" in node's own folder, or, where node is in a "bin" folder, under "lib/node_modules" beside that. Which script it is, and
    /// what the manager may then be told, is the profile reader's rule (<see cref="AppCommand.Problem"/>), asked before this; here it is only not taken for a
    /// place the command writes to.
    /// </summary>
    private static bool OwnScript(string executable, string argument)
    {
        try
        {
            if (!Path.IsPathFullyQualified(executable) || !Path.IsPathFullyQualified(argument) || !argument.EndsWith(".js", StringComparison.OrdinalIgnoreCase)) return false;
            if (!Path.GetFileNameWithoutExtension(executable).Equals("node", StringComparison.OrdinalIgnoreCase)) return false;
            var (folder, full) = (Path.GetDirectoryName(Path.GetFullPath(executable))!, Path.GetFullPath(argument));
            if (OriginPaths.Inside(full, Path.Combine(folder, "node_modules"))) return true;
            return Path.GetFileName(folder).Equals("bin", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(folder) is { } above && OriginPaths.Inside(full, Path.Combine(above, "lib", "node_modules"));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException) { return false; }
    }

    /// <summary>
    /// Why the journal's reservation is not leave for this go; null when it is, or when the go is one a person
    /// asked for to look at something, which needs none and says so. The reservation has to have been made for
    /// this very go: its id, its run, task and go at the task, what it is for, the commit, and the scenario by id,
    /// version and digest. Anything else names somebody else's leave. And the caller has to say the lease it asks
    /// under (<see cref="AppSessionRequest.Under"/>), and it has to be the run's own by its name (<see cref="JournalLeases.Run"/>):
    /// the journal gives leave to start to nobody else, and under no other lease.
    /// </summary>
    private string? Leave()
    {
        if (request.Reservation is not { } reservation)
            return request.Purpose == CheckPurpose.Diagnostic ? null
                : $"The go is for \"{request.Purpose ?? "nothing it says"}\" and names no reservation. Only a go a person asks for to look at something ({CheckPurpose.Diagnostic}) is started without the journal's leave, and what it reports says it was that.";
        if (host.Journal == null) return "The go names a reservation and there is no journal to ask leave of, so it isn't started.";
        if (request.RunId == null || request.TaskId == null || request.AttemptId == null || request.Purpose == null)
            return $"The go names the reservation {reservation} and doesn't say which run, task and go at it, or what it is for, so the reservation can't be held against it.";
        // The journal gives leave to start only to the holder of a lease, asking under it. The session takes none of its own: whoever asks for the go holds the run's, and
        // says it. Whether it is still theirs is the journal's to answer, when it is asked; with none said, nothing is copied or built for a go that could not be started.
        if (request.Under?.Under == null)
            return $"The go names the reservation {reservation} and no lease to ask the journal's leave under. A reserved go is started only by whoever holds the lease it is asked for under ({JournalCode.Unfenced}); the session takes none of its own.";
        // And the lease has to be the run's own, by its name: the journal gives leave for a run's goes under no other. A caller that names another (the lease of another
        // run, or one for other work) is told so here, before anything is copied or built, and not at the start by the journal.
        if (request.Under.Under.Name != JournalLeases.Run(request.RunId))
            return $"The go names the reservation {reservation} and asks under the lease \"{request.Under.Under.Name}\". A go of the run {request.RunId} is started only under that run's own lease, \"{JournalLeases.Run(request.RunId)}\": a lease by another name is leave for none of its goes, whoever holds it.";
        JournalView view;
        try { view = host.Journal.Read(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException) { return $"The journal couldn't be read to see what the reservation {reservation} was made for: {ex.Message}"; }
        // A journal that can't be gone by now gives no leave, whatever it seems to hold: one that couldn't be read (busy, or not there for this repository), and one brought back from the copy
        // before it that the runs were not yet asked about and the person has not yet seen.
        if (view.Problem != null) return $"The journal can't be gone by now ({view.Problem}): {view.Why} Nothing is built or started under a reservation until it can.";
        if (view.State.Unreconciled || view.State.Recovered != null)
            return $"The journal was brought back from the copy before it, and what it holds has not been looked at since ({JournalCode.Recovering}). Nothing is built or started under the reservation {reservation} until it has.";
        // Whether the lease is the caller's, by the journal's own test of it (the name's holder and number as the journal has them): asked here, where nothing has
        // been copied or built yet, and not only at the start, when the journal is asked to begin the go. No candidate is built for a go that has no leave.
        var (under, has) = (request.Under.Under, view.State.Lease(request.Under.Under.Name));
        if (has == null || has.Holder != under.Holder || has.Epoch != under.Epoch)
            return $"The go names the reservation {reservation} and asks under the lease \"{under.Name}\", which the journal does not have as this holder's ({JournalCode.LeaseLost}): it ran out and was taken, was given back, or was never theirs. Nothing is built or started under it.";
        var kept = view.State.Invocation(reservation);
        if (kept == null) return $"No go is reserved under {reservation}: nothing is started that wasn't reserved first.";
        var spec = (pinned ?? request.Pinned).Spec;
        var other = kept.InvocationId != request.InvocationId ? "another go (its id differs)" : kept.RunId != request.RunId ? "another run" : kept.TaskId != request.TaskId ? "another task" : kept.AttemptId != request.AttemptId ? "another go at the task"
            : kept.Purpose != request.Purpose ? $"another purpose ({kept.Purpose})" : kept.Commit != request.Commit ? "another commit"
            : kept.Scenario != spec.Id || kept.ScenarioVersion != spec.Version || kept.Spec != spec.Digest ? "another scenario, or another version of it" : null;
        if (other != null) return $"The reservation {reservation} was made for {other}. A reservation gives leave to the one go it was made for.";
        return kept.State == InvocationState.Reserved ? null : $"The go under the reservation {reservation} is {kept.State} already. A go is started once.";
    }

    /// <summary>The scenario by the name it is set aside under: a session that couldn't be put away sets it aside, and no later go of it is started, whatever that go names, until a person has looked.</summary>
    private string ScenarioKey => "scenario:" + (pinned ?? request.Pinned).Spec.Id;

    /// <summary>
    /// Why something this session needs may not be used, in words; null when nothing it needs is set aside: what
    /// it needs to itself, the scenario it runs, and the port it was given by number or
    /// (<paramref name="port"/>) the one its application took. A build made once runs no scenario and takes no port.
    /// </summary>
    private string? Aside(int? port = null)
    {
        // A file among what is set aside that can't be read set something aside, and what can't be told: it may be anything this session needs. Until a person has looked, nothing is prepared.
        var all = host.Store.Quarantined();
        if (all.FirstOrDefault(q => q.Resource == AppSessionStore.UnreadableAside) is { } unread)
            return $"{unread.Why} What they set aside may be something this session needs, so nothing is prepared or started until a person has looked and put that right.";
        if (buildOnly) return null;
        var mine = wanted.Append(ScenarioKey).ToHashSet(StringComparer.Ordinal);
        if (request.Port > 0) mine.Add("port:" + request.Port);
        if (port is { } taken) mine.Add("port:" + taken);
        return all.FirstOrDefault(q => mine.Contains(q.Resource)) is { } aside
            ? $"\"{aside.Resource}\" was set aside after an earlier session ({aside.SessionId}): {aside.Why} Nothing that needs it is started until someone has looked and released it."
            : null;
    }

    /// <summary>
    /// Git asked something of the repository, as the copy's own commands are asked (<see cref="PullRequestHeads.GitAsync"/>, with the host's options): every object read as it is,
    /// never as a replace ref or a graft would have it, with no hook, no prompt and no fetch. Everything the session reads of the commit is read this way: its id, its
    /// tree, the list of its files, where its links lead, what its attributes ask.
    /// </summary>
    private Task<GitResult> ReadGitAsync(IEnumerable<string> args, CancellationToken ct, IReadOnlyDictionary<string, string?>? environment = null, string? stdin = null, int? max = null) =>
        PullRequestHeads.GitAsync(host.Git, request.Repo, args, ct, max: max, environment: environment, stdin: stdin);

    /// <summary>
    /// Why nothing is copied out of this repository, or vouched for from it; null when it may be: it has an object that stands in for another (a ref under refs/replace, a
    /// grafts file with something in it), or that can't be told. The session's own git reads every object as it is; a repository that is set up to show other files than
    /// a commit holds is one whose commits are not, to anything else that reads it, what was built here.
    /// </summary>
    private async Task<string?> StandInAsync(CancellationToken ct) =>
        await PullRequestCombinations.StandInsAsync(host.Git, request.Repo, ct) is not { } said ? null
            : $"{(said.IndexOf(',') is > 0 and var comma ? said[..comma] : said)}, so a commit's id can show other files than the commit holds, or whether it does can't be told. "
              + "Nothing is copied out or started from it, and no go in it is vouched for, until that is taken away (git replace -d, or the file info/grafts in its folder).";

    /// <summary>Git for the copy: with no hooks, no attributes file of the person's, no prompt and no fetch (<see cref="PullRequestHeads.GitAsync"/>), and with nothing changing a file's bytes on its way out.</summary>
    private Task<GitResult> CopyGitAsync(IEnumerable<string> args, CancellationToken ct, IReadOnlyDictionary<string, string?>? environment = null, string? stdin = null, int? max = null, TimeSpan? timeout = null) =>
        PullRequestHeads.GitAsync(host.Git, request.Repo, args, ct, timeout, max, environment, stdin, settings: [("core.autocrlf", "false"), ("core.safecrlf", "false")]);

    /// <summary>
    /// Which of the commit's files are not, in the copy, the bytes the commit holds (the first few, by name); empty
    /// when all are; null with why when it couldn't be told. Git hashes each file as it lies, with no conversion,
    /// and that is held against the commit's own name for it; a link is held against where the commit says it leads.
    /// </summary>
    private async Task<(IReadOnlyList<string>? Differ, string? Why)> CopyDiffersAsync(CancellationToken ct)
    {
        var differ = new List<string>();
        var hashed = new List<(string Path, string Blob)>();
        foreach (var (path, mode, blob) in committed)
        {
            var file = Path.Combine([folders!.Copy, .. path.Split('/')]);
            if (path.Contains('\n')) { differ.Add(path); continue; }
            FileSystemInfo there = Directory.Exists(file) && !File.Exists(file) ? new DirectoryInfo(file) : new FileInfo(file);
            if (there.LinkTarget is { } leads)
            {
                // A real link: where it leads is what the commit holds of it. (Where links are written as files, the file's bytes are that, and it is hashed with the rest.)
                if (mode != "120000" || !committedLinks.TryGetValue(path, out var kept) || leads.Replace('\\', '/') != kept.Replace('\\', '/')) differ.Add(path);
                continue;
            }
            if (there is not FileInfo { Exists: true }) { differ.Add(path); continue; }
            hashed.Add((path, blob));
        }
        if (hashed.Count > 0)
        {
            var asked = await CopyGitAsync(["hash-object", "--no-filters", "--stdin-paths"], ct, stdin: string.Concat(hashed.Select(h => Path.Combine([folders!.Copy, .. h.Path.Split('/')]) + "\n")), max: 64 << 20, timeout: Limits.Preparing);
            var said = asked.Ok && !asked.Truncated ? asked.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
            if (said.Length != hashed.Count) return (null, asked.Ok ? "Git didn't say what each file of the copy holds." : asked.Error.Trim());
            for (var i = 0; i < said.Length; i++)
                if (said[i] != hashed[i].Blob) differ.Add(hashed[i].Path);
        }
        return ([.. differ.Order(StringComparer.Ordinal)], null);
    }

    /// <summary>The last of preparing: not when a stop came in the meantime (which waits for this, and then puts away what was made), and not when the time for it is up.</summary>
    private void Prepared(Stopwatch watch)
    {
        if (stopping.IsCancellationRequested) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the session was being prepared."); return; }
        if (!PreparedLate(watch)) Reach(AppSessionStage.Prepared);
    }

    /// <summary>
    /// Prepares the session (<see cref="AppSessions.PrepareAsync"/>). The whole of it is one step that a stop waits
    /// for: a stop that comes meanwhile cancels what is being waited for here, and puts away what was made only
    /// when this has ended, so nothing is made after it was put away and the session doesn't become prepared again.
    /// </summary>
    internal async Task PrepareAsync(CancellationToken ct)
    {
        await acting.WaitAsync(CancellationToken.None);
        try { await PrepareHeldAsync(ct); }
        finally { acting.Release(); }
    }

    private async Task PrepareHeldAsync(CancellationToken ct)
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
            host.SchedulePreparationTimeout(bound, Limits.Preparing);

            // Exactly what the run approved, and what the trusted profiles hold for it now: asked again here, never taken from the request on its word.
            var by = request.Approved;
            if (by.Id != spec.Id || by.Version != spec.Version || by.Digest != spec.Digest)
            { Refuse(AppSessionReason.NotApproved, $"The scenario {spec.Id} (version {spec.Version}) is not the one the run approved ({by.Id}, version {by.Version}), by its contents. Only what the run recorded as approved is built and started."); return; }
            // And under what the run recorded it was approved to run with: a record that names none says nothing of that, and nothing is built or started on it.
            if (by.Identity == null)
            { Refuse(AppSessionReason.NotApproved, $"The run's record of approving the scenario {spec.Id} doesn't say what it was approved to run with (its profile, driver, fixture and environment, as one digest). A scenario is built and started only as the run recorded it."); return; }
            var again = request.Trusted.Pin(spec);
            if (again.Value is not { } held) { Refuse(again.Code ?? AppSessionReason.NotApproved, again.Why ?? "The trusted profiles no longer hold what the scenario runs with."); return; }
            var asked = request.Pinned;
            if (held.Spec.Digest != spec.Digest || held.Identity != asked.Identity || held.Profile.Digest != asked.Profile.Digest || held.Driver.Digest != asked.Driver.Digest || held.Fixture.Digest != asked.Fixture.Digest)
            { Refuse(AppSessionReason.NotApproved, $"What the request says the scenario {spec.Id} runs with (its profile, driver or fixture) is not what the trusted profiles hold for it. Only theirs is built and started."); return; }
            if (held.Identity != by.Identity)
            { Refuse(AppSessionReason.NotApproved, $"What the scenario {spec.Id} runs with now (its profile, driver, fixture and environment) is not what the run recorded it was approved to run with. Only that is built and started."); return; }
            pinned = held;
            // The person's word, where there is one: for this very go, given just now, and good once.
            if (request.Attended is { } word && word.Take(request.InvocationId, request.Commit, held.Identity, age => Elapsed("attendance", age)) is { } notTheirs)
            { Refuse(AppSessionReason.NotAttended, notTheirs); return; }
            attended = request.Attended != null;   // the word was taken: only from here on does a report say a person asked
            var profile = held.Profile;

            // The journal's leave, for a build made once as for a go: a candidate's build is run only under the reservation made for it, and only a person's own look needs none.
            if (Leave() is { } noLeave) { Refuse(AppSessionReason.NotReserved, noLeave); return; }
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
            // Before anything of the repository is read for a copy: one where an object stands in for another is not copied from at all.
            if (await StandInAsync(token) is { } standIn) { Refuse(AppSessionReason.StandIn, standIn); return; }
            var paths = new List<string>();
            if (!buildOnly && request.Build is { } from)
            {
                // Started from a build made once: of this very commit, for this very scenario and environment, and still there.
                if (from.Changed is { } spoiled) { End(AppSessionOutcome.Unavailable, AppSessionReason.SharedBuildChanged, spoiled); return; }
                if (from.Commit != request.Commit || from.Identity != held.Identity || from.Copy == null || !from.Join(this))
                { Refuse(AppSessionReason.Invalid, "The build this go was to be started from is of another commit or another approved scenario and environment, did not come to a build, or has been put away. A go is started from a build of exactly what it runs."); return; }
                joined = true;
                tree = from.Report.Build!.Tree;
            }
            else
            {
                // The commit, by its whole id, and its tree.
                var named = await ReadGitAsync(["rev-parse", "--verify", "-q", "--end-of-options", request.Commit + "^{commit}"], token);
                var treeOf = named.Ok && named.Text.Trim() == request.Commit ? await ReadGitAsync(["rev-parse", "--verify", "-q", "--end-of-options", request.Commit + "^{tree}"], token) : null;
                if (treeOf is not { Ok: true } || treeOf.Text.Trim() is not { Length: >= 40 } found)
                { Refuse(AppSessionReason.CommitUnknown, "That commit isn't in the repository, or Git couldn't read it."); return; }
                tree = found;

                // What the commit would bring that isn't its own files: another repository's, or a link out of the copy.
                var listed = await ReadGitAsync(["ls-tree", "-r", "-z", "--full-tree", tree], token, max: 64 << 20);
                if (!listed.Ok || listed.Truncated) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "Git couldn't list the commit's files" + (listed.Truncated ? ": there are too many." : ": " + listed.Error.Trim())); return; }
                var links = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var line in listed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                {
                    var tab = line.IndexOf('\t');
                    var meta = tab > 0 ? line[..tab].Split(' ') : [];
                    if (meta.Length != 3) continue;
                    var path = line[(tab + 1)..];
                    paths.Add(path);
                    committed.Add((path, meta[0], meta[2]));
                    if (meta[0] == "160000")
                    { Refuse(AppSessionReason.UnapprovedDependency, $"{path} is another repository the commit points to (a submodule). Its files are not the commit's, nobody approved them, and nothing is fetched for a build here."); return; }
                    if (meta[0] != "120000") continue;
                    if (links.Count >= 500) { Refuse(AppSessionReason.EscapingPath, "The commit holds more than 500 links: too many to follow each to where it leads."); return; }
                    var target = await ReadGitAsync(["cat-file", "blob", meta[2]], token, max: 8192);
                    if (!target.Ok || target.Truncated) { Refuse(AppSessionReason.EscapingPath, $"{path} is a link whose target couldn't be read, so where it leads isn't known."); return; }
                    links[path] = target.Text;
                    committedLinks[path] = target.Text;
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

            // And the journal's leave, asked again now that the wait is over, before anything of the commit is written out: it may have been a long wait.
            if (Leave() is { } noLonger)
            {
                lease.Dispose();
                lease = null;
                Refuse(AppSessionReason.NotReserved, noLonger);
                return;
            }

            // And the folders above where the copy will be, for what a builder would read there by itself: refused in the sessions' folder, held as it is found above it.
            if (Above(made.Copy, begin: true) is { } readAbove)
            {
                lease.Dispose();
                lease = null;
                Refuse(readAbove.Reason, readAbove.Why);
                return;
            }

            folders = made;
            foreach (var folder in new[] { made.Copy, made.Store, made.Home, made.Temp, made.Driver, made.Packages }) if (!joined || folder != made.Copy) Directory.CreateDirectory(folder);
            host.Store.Write(Record(AppSessionRecorded.Prepared));
            if (joined) { host.Preparing?.Invoke(this); Prepared(watch); return; }

            // The commit's files, written out through an index of the session's own: the repository's index, folder and branches aren't involved. They are written as the commit
            // holds them, byte for byte: with the attributes of a tree that has none (so nothing the commit or the person's configuration says changes line endings, expands an
            // identifier, re-encodes a file or passes it through a program), with the person's own setting for line endings off, and with no hook.
            index = Path.Combine(root, "copy.index");
            var env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index, ["GIT_WORK_TREE"] = made.Copy };
            if (await PullRequestCombinations.OwnAttributesAsync(host.Git, request.Repo, token) is not { } own)
            { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The repository's own attributes file (info/attributes in its folder) couldn't be read, so the commit's files can't be written out knowing nothing changes them."); return; }
            if (own.Count > 0)
            { Refuse(AppSessionReason.Filter, "This repository has attributes of its own in no commit (info/attributes in its folder). Git can't be told to leave them out, and they could change the commit's files as they are written out or start a program: nothing is written out here."); return; }
            empty = await PullRequestCombinations.EmptyTreeAsync(host.Git, request.Repo, token);
            if (empty == null) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "Git couldn't be told to write the commit's files without attributes, so they are not written out."); return; }
            var read = await CopyGitAsync(["read-tree", tree!], token, env);
            if (!read.Ok) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The commit's files couldn't be read to be written out: " + read.Error.Trim()); return; }
            // A filter is a program of the person's own configuration that Git would run on the commit's files as it writes them, at the commit's asking (.gitattributes). None is run
            // here; a commit that asks for one is refused all the same, and said as that, because its files as the commit holds them are then not what it means to be built from.
            if (paths.Count > 0)
            {
                var attributes = await ReadGitAsync(["check-attr", "--cached", "-z", "--stdin", "filter"], token, env, string.Join('\0', paths) + "\0", 64 << 20);
                if (!attributes.Ok || attributes.Truncated) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "Git couldn't say whether the commit asks for its files to be passed through a filter: " + attributes.Error.Trim()); return; }
                var said = attributes.Text.Split('\0');
                for (var i = 0; i + 2 < said.Length; i += 3)
                    if (said[i + 2] is not ("unspecified" or "unset"))
                    { Refuse(AppSessionReason.Filter, $"The commit asks for {said[i]} to be passed through the filter \"{said[i + 2]}\" as it is written out (.gitattributes). A filter is a program from your own Git configuration, run at the commit's asking: nothing is written out through one here."); return; }
            }
            var written = await CopyGitAsync(["--attr-source=" + empty, "checkout-index", "-a", "-u"], token, env, timeout: Limits.Preparing);
            if (!written.Ok)
            {
                End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, written.ExitCode == 129 ? "This git can't write files out without the commit's own attributes: that needs git 2.41 or later."
                    : "The commit's files couldn't be written out to build: " + written.Error.Trim());
                return;
            }
            host.Preparing?.Invoke(this);
            // And held against the commit before anything is built from it or started in it, whether or not the profile builds: every file, by what it holds.
            var (differ, unsaid) = await CopyDiffersAsync(token);
            if (differ == null) { End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, "The copy couldn't be held against the commit: " + unsaid); return; }
            if (differ.Count > 0)
            {
                End(AppSessionOutcome.Unavailable, AppSessionReason.CopyDiffers, $"{differ.Count} file{(differ.Count == 1 ? "" : "s")} of the copy {(differ.Count == 1 ? "is" : "are")} not what the commit holds, byte for byte "
                    + $"({string.Join(", ", differ.Take(5))}{(differ.Count > 5 ? ", …" : "")}). Nothing is built from a copy that is not the commit, or started in one.");
                return;
            }
            Prepared(watch);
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

    /// <summary>
    /// The copy held against what was built, file for file, within <paramref name="within"/>: null when it is that,
    /// and otherwise what the session ends as. A copy that couldn't be listed in time is said as that, which says
    /// nothing of the build. Where the copy is a build made once for several goes, a change is that build spoiled
    /// for all of them, and is said so, with the goes that ran in it (<see cref="AppSharedBuild.Spoiled"/>).
    /// </summary>
    private (string Outcome, string Reason, string Why)? Held(string when, TimeSpan within, CancellationToken ct)
    {
        var now = AppBuildManifest.Of(folders!.Copy, entry!, out var unread, out var late, ct, within, really => Elapsed("list", really));
        if (late) return (AppSessionOutcome.Inconclusive, AppSessionReason.ListTimeout, $"Whether the copy is still what was built couldn't be seen {when}: {unread}. Nothing is said of the build by that; run it again, or give it longer.");
        if (now?.Digest == built!.Manifest!.Digest)
        {
            if (joined) request.Build!.Whole();
            return null;
        }
        return joined ? (AppSessionOutcome.UnprovenTarget, AppSessionReason.SharedBuildChanged, request.Build!.Spoiled(request.InvocationId, when, unread))
            : (AppSessionOutcome.UnprovenTarget, AppSessionReason.TargetChanged, $"The copy is no longer, file for file, what was built {when}{(unread != null ? $" ({unread})" : "")}: what is there can't be said to be that build.");
    }

    private AppSessionRecord Record(string state) => new(SessionId, request.InvocationId, request.Reservation, (folders ?? throw new InvalidOperationException("No folder yet.")).Root, state, Environment.ProcessId, AppSessions.HostStarted,
        app?.Pid, app?.StartedAt.Ticks, app?.Executable, app?.Group, reported?.Port ?? (request.Port > 0 ? request.Port : null), buildOnly ? wanted : [.. wanted, ScenarioKey], DateTime.UtcNow);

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
                if (Held("before anything was started from it", Limits.Build, linked.Token) is { } not) { End(not.Outcome, not.Reason, not.Why); return this; }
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
                    // The journal's leave, asked again with the start of the builder in hand: the commit's build runs as the person, and is not run for a go that has no leave now.
                    if (Leave() is { } noLeave) { End(AppSessionOutcome.Refused, AppSessionReason.NotReserved, noLeave); return this; }
                    // And the folders above the copy, for what the builder would read there by itself.
                    if (Above(folders!.Copy) is { } readAbove) { End(AppSessionOutcome.Refused, readAbove.Reason, readAbove.Why); return this; }
                    var started = AppSessionProcess.Start(command, folders.Copy, environment, Limits.KeepHead, Limits.KeepTail, out var problem, out var because, e => host.Environments?.Invoke(AppSessionRole.Builder, e), build: true);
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
                // What was built has to be built from the commit's files as they are: a build that rewrites them built something else. Each is held against the commit again, by what it holds.
                var (changed, unsaid) = await CopyDiffersAsync(linked.Token);
                if (changed is not { Count: 0 })
                {
                    End(AppSessionOutcome.UnprovenTarget, AppSessionReason.BuildChangedSources, changed != null
                        ? $"The build changed files of the commit it was building ({string.Join(", ", changed.Take(5))}), so what it built isn't that commit."
                        : "Git couldn't confirm the commit's files were left as they were: " + unsaid);
                    return this;
                }
            }
            var manifest = AppBuildManifest.Listed(folders!.Copy, entry!, out var unread, out var unlisted, linked.Token, Limits.Build, really => Elapsed("list", really));
            var late = unlisted == AppSessionReason.ListTimeout;
            built = new AppSessionBuild(request.Commit, tree!, command, program, identity, exit, watch.ElapsedMilliseconds, manifest)
            {
                ExecutableDigest = command?.Digest,
                Inputs = Canonical.Digest("appBuildInputs", new JsonObject { ["commit"] = request.Commit, ["tree"] = tree, ["profile"] = pinned.Profile.Digest, ["program"] = command?.Digest }),
            };
            if (late) { End(AppSessionOutcome.Inconclusive, AppSessionReason.ListTimeout, $"What was built couldn't be listed: {unread}. Nothing is started from a build that wasn't listed whole; run it again, or give the build longer."); return this; }
            // More files than are listed, or something in the copy that is no file: the copy can't be listed, which is nothing the build did wrong and is not said as a build that failed.
            if (unlisted != null) { End(AppSessionOutcome.Unavailable, unlisted, $"What was built can't be listed, so nothing is started from it: {unread}"); return this; }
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
            var folders = this.folders!;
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
                    try { leave = host.Journal!.BeginInvocation(reservation, request.Under); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
                    { End(AppSessionOutcome.Refused, AppSessionReason.NotReserved, $"The journal couldn't be asked leave to start this go: {ex.Message} Nothing is started without it."); return this; }
                    if (!leave.Ok || leave.Replayed) { End(AppSessionOutcome.Refused, AppSessionReason.NotReserved, $"The journal gave no leave to start this go ({leave.Code ?? "already started"}): {leave.Message ?? "it is noted as started already."} A go is started once."); return this; }
                    begun = true;
                }
                host.BeforeStart?.Invoke(this);
                // The folders above the copy once more, for what the application's runtime would read there by itself: the build ran since they were looked at.
                if (Above(folders!.Copy) is { } readAbove) { End(AppSessionOutcome.Refused, readAbove.Reason, readAbove.Why); return this; }
                // Where this go comes among the host's: counted now, before the last look, because counting can wait (for another window that is counting) and nothing that waits
                // is to stand between that look and the process. A go that is counted and then not started leaves a number nobody has.
                try { sequence = host.Store.NextGo(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A go the host can't count is one it could say nothing of afterwards, how it was put away included: it is not started.
                    End(AppSessionOutcome.Unavailable, AppSessionReason.CopyFailed, $"The host couldn't count this go among its goes ({ex.Message}), so it could not vouch for anything about it afterwards. Nothing was started.");
                    return this;
                }
                var environment = AppSessionEnvironment.For(AppSessionRole.Application, folders, host.Parent);
                // What is about to be started is still what was built: looked at with the start in hand, as the last thing before the process is made, so nothing that
                // waited for its turn, asked the journal or was asked anything stands between the look and the start. (Between the look and the system making the process
                // there is still a moment, as there is for the program's own file: see what the report says was not looked at.)
                using (var held = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token))
                    if (Held("as it was about to be started", Limits.Startup, held.Token) is { } not) { End(not.Outcome, not.Reason, not.Why); return this; }
                if (pinned.Profile.Kind == AppKind.Desktop)
                {
                    if (!new AppDesktopStatus(pinned.Driver.Build, null).Supports(pinned) ||
                        !wanted.Contains(AppPrivateDesktop.Lease) || (desktop = AppPrivateDesktop.Create()) == null)
                    {
                        End(AppSessionOutcome.Unavailable, AppSessionReason.DriverFailed, AppDesktopPackage.Missing);
                        return this;
                    }
                }
                var started = AppSessionProcess.Start(command, folders.Copy, environment, Limits.KeepHead, Limits.KeepTail, out var problem, out var because, e => host.Environments?.Invoke(AppSessionRole.Application, e), desktop);
                if (started == null) { End(because == AppSessionReason.ExecutableChanged ? AppSessionOutcome.Refused : AppSessionOutcome.Unavailable, because!, problem!); return this; }
                host.Created?.Invoke(this, AppSessionRole.Application, started.Pid);
                app = started;
                if (joined) request.Build!.Started(request.InvocationId);
                var artifact = Path.Combine([folders.Copy, .. entry!.Split('/')]);
                launched = new AppSessionLaunch(command, app.Executable, folders.Copy, app.Pid, app.StartedAt, app.Group, artifact, built!.Manifest!.Files.First(f => f.Path == entry).Digest) { ExecutableDigest = command.Digest };
                host.Store.Write(Record(AppSessionRecorded.Running));
                Reach(AppSessionStage.Started);
            }
            finally { acting.Release(); }
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped before the application was started."); }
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

    /// <summary>What the host says of a go that did not end whole where it saw nothing of the application to name: the judge's "other" (AppHostTrouble.Other).</summary>
    internal const string OtherTrouble = AppHostTrouble.Other;

    private const string Echoed = "echoed", Other = "other", Redirect = "redirect", NotYet = "notYet";

    /// <summary>Asks what listens at <paramref name="origin"/> who it is, carrying this go's id, following nothing. What came of it, and for an answer that isn't this application's, what it said.</summary>
    private async Task<(string Result, string? Said)> ChallengeAsync(Uri origin, int pid, CancellationToken ct)
    {
        var (result, said) = await AskAsync(origin, pid, ct);
        return host.Challenged?.Invoke(result) is { } put && put != result ? (put, "as a test has it") : (result, said);
    }

    private async Task<(string Result, string? Said)> AskAsync(Uri origin, int pid, CancellationToken ct)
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
        if (files && Held(when, starting ? Limits.Startup : Limits.Interaction, ct) is { } changed) return changed;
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
                    if (there != null) there = host.Listeners?.Invoke(request.Port, there) ?? there;
                    if (there is { State: AppListener.Foreign })
                        End(AppSessionOutcome.StartupFailed, AppSessionReason.WrongListener, $"The application ended with {app.ExitCode} before it was ready, and port {request.Port} is listened on by process {string.Join(", ", there.Processes)}, which this session didn't start. Whatever answers there is not this application. It wrote: {app.Error.End()}");
                    // The port it was given can't be had, and nothing is seen to listen on it: something holds it without listening, or the system keeps it back. Tried by the host
                    // itself, now. That is the port's doing, and is not said as the application having failed to start.
                    else if (request.Port > 0 && !AppSessionNative.Free(request.Port))
                        End(AppSessionOutcome.Unavailable, AppSessionReason.PortUnavailable, $"The application ended with {app.ExitCode} before it was ready, and port {request.Port}, which it was given, can't be had on this computer now, though nothing is seen to listen on it. Nothing is said of the application by that: give the go another port. It wrote: {app.Error.End()}");
                    else End(AppSessionOutcome.StartupFailed, AppSessionReason.EarlyExit, $"The application ended with {app.ExitCode} before it was ready. It wrote: {app.Error.End()} {app.Output.End(200)}".TrimEnd());
                    return this;
                }
                if (Elapsed("startup", watch) >= Limits.Startup)
                {
                    // It never said who it is, and this computer wouldn't say which process listens on its port: with neither, nothing is known of the application, and nothing is said against it.
                    if (readiness is { Listener: AppListener.Unknown, Echoed: false })
                        End(AppSessionOutcome.Inconclusive, AppSessionReason.ListenerUnknown, $"The application was not seen to be ready within {Limits.Startup.TotalSeconds:N1} s{(last != null ? $" ({last})" : "")}, and this computer wouldn't say which process listens on port {readiness.Port}. With neither an answer nor a listener that can be named, nothing is known of it.");
                    else End(AppSessionOutcome.StartupFailed, AppSessionReason.StartupTimeout, $"The application was not ready within {Limits.Startup.TotalSeconds:N1} s{(last != null ? $" ({last})" : reported == null && listens ? ": it never said where it listens" : "")}.");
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
                    // A port set aside with a driver that was left behind may still be asked by that driver: an application that took it is not driven beside that.
                    if (Aside(said.Port) is { } aside) { End(AppSessionOutcome.Unavailable, AppSessionReason.Quarantined, aside); return this; }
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
                // It has said who it is. Whether that was within its time is settled here, before the host lists the copy: the time that takes is the host's own, with a limit of
                // its own, and is not counted against the application.
                var inTime = Elapsed("startup", watch) < Limits.Startup;
                if (!inTime) { last = "it said who it is only as its time was up"; continue; }
                // And the copy, once, now that it answers: still what was built.
                if (Held("as the application started", Limits.Startup, token) is { } changed) { End(changed.Outcome, changed.Reason, changed.Why); return this; }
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
        // One session is one go by one driver. A call that is asked once a driver was started (while it drives, after its go ended, after the session was put away),
        // or of a session that was put away without one, runs nothing and is answered by a word of its own in the report (Refusals). It changes nothing else: a go
        // that is running goes on and is vouched for what it does, one that ended stays as it ended, vouched for or failed, and what a session put away reported stands.
        var call = Interlocked.Increment(ref driveCalls);
        if (Volatile.Read(ref drives) != 0) { RefuseCall(AppSessionReason.AlreadyDriven, call, "A driver was started in this session already: one session is one go by one driver. This driver was not run, and nothing of the session or of its go was changed by the asking."); return this; }
        if (Stage == AppSessionStage.Stopped) { RefuseCall(AppSessionReason.Stopped, call, "The session was put away before any driver was started. This driver was not run."); return this; }
        if (Ended || Stage != AppSessionStage.Ready) return this;
        if (Interlocked.Exchange(ref drives, 1) != 0) { RefuseCall(AppSessionReason.AlreadyDriven, call, "A driver was started in this session at the same moment: one session is one go by one driver. This driver was not run."); return this; }
        var watch = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        var limit = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);   // disposed below only when the driver has ended: one left behind still reads it
        var ended = false;
        Task? driving = null;
        try
        {
            if (await IdentifyAsync("before it was driven", linked.Token) is { } before) { ended = true; End(before.Outcome, before.Reason, before.Why); return this; }
            // Which process the application is, is told only to a driver that drives a window, which finds its window by that. A driver of a service or a page is given where
            // it answers and has no use for the process; with it, it could end the application itself.
            var byProcess = pinned!.Profile.Kind == AppKind.Desktop;
            var bound = new AppBound(reported == null ? null : new Uri(new Uri(reported.Url).GetLeftPart(UriPartial.Authority) + "/"), request.InvocationId, byProcess ? app!.Pid : null, byProcess ? app!.StartedAt : null, folders!.Driver,
                AppSessionEnvironment.For(AppSessionRole.Driver, folders, host.Parent), pid => byProcess && !Deaf && app!.Owns(pid), Done)
            {
                StopWithin = Limits.DriverStop,
                Desktop = desktop == null ? null : new(desktop.Name, app!.Pid, app.StartedAt.Ticks, app.Executable, launched!.ExecutableDigest!),
            };
            var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var whenTold = limit.Token.Register(() => told.TrySetResult());
            driven = true;
            limit.CancelAfter(Limits.Interaction);
            var sinceDriven = Stopwatch.StartNew();
            // Started and kept in one step, under the lock a stop takes before it decides anything: a stop that came first starts no driver.
            lock (gate)
            {
                if (deaf) { ended = true; throw new OperationCanceledException(); }
                driverTask = driving = Task.Run(() => driver(bound, limit.Token), CancellationToken.None);
            }
            var first = await Task.WhenAny(driving, app!.Exited, told.Task);
            var exited = first == app.Exited;
            if (first != driving)
            {
                limit.Cancel();
                await Task.WhenAny(driving, Task.Delay(Limits.DriverStop));
            }
            (string Outcome, string Reason, string Why)? stopped = exited ? (AppSessionOutcome.Incomplete, AppSessionReason.ExitedDuringExercise, $"The application ended ({app.ExitCode}) while it was being driven. It wrote last: {app.Error.End()}")
                : linked.IsCancellationRequested ? (AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the application was being driven.")
                : first != driving || limit.IsCancellationRequested || Elapsed("interaction", sinceDriven) >= Limits.Interaction ? (AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, $"The driver was stopped after {AppSessionLimits.Duration(Limits.Interaction)} without finishing.") : null;
            // A driver out of time: the application is asked who it is once more, so that the host can say whether it had stopped answering (what it then says of the go, see Trouble).
            if (stopped?.Reason == AppSessionReason.InteractionTimeout && reported != null)
            {
                // Three askings, a second apart, with the process still running at each: only an application that answers none of them is said to have stopped answering.
                // One that was slow for a moment answers the next, and nothing is said of it.
                var unanswered = 0;
                for (; unanswered < 3 && !app.HasExited; unanswered++)
                {
                    if (unanswered > 0) await Task.Delay(1000, linked.Token);
                    if ((await ChallengeAsync(new Uri(reported.Url), reported.Pid, linked.Token)).Result != NotYet) break;
                }
                unresponsive = unanswered == 3 && !app.HasExited;
            }
            if (!driving.IsCompleted)
            {
                // Told to stop, and it took no notice: nobody waits for it any longer. Whatever it throws one day is looked at here and dropped.
                // From now on it is told nothing and its word is not taken (see Done); when it does end, what it left in the meantime is looked for (LeftStep).
                LeaveDriver(driving);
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
            // And the repository, once more: a stand-in that came while the go was under way was not there when the copy was written, and nobody saw when it came.
            if (await StandInAsync(linked.Token) is { } standIn) { End(AppSessionOutcome.UnprovenTarget, AppSessionReason.StandIn, "As the go ended: " + standIn); return this; }
            AppGoObserved? vouched = null;
            try
            {
                // Everything whoever judges the go needs of it, under the host's check value; how it was put away is said again, under a value of its own, when it has been (StopAsync).
                if (sequence > 0)
                    vouched = host.Vouch(new AppGoObserved(request.InvocationId, SessionId, request.Commit, observed.Build!, observed.Process!, "")
                    {
                        Tree = tree, Profile = pinned!.Spec.Profile, Identity = pinned.Identity, Cleanup = AppGoCleanup.NotYet, Purpose = request.Purpose,
                        RunId = request.RunId, TaskId = request.TaskId, AttemptId = request.AttemptId, Sequence = sequence,
                    });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* said as no go vouched for */ }
            lock (gate)
            {
                if (outcome == null) (stage, exercised, go) = (AppSessionStage.Exercised, true, vouched);
            }
        }
        catch (OperationCanceledException) { End(AppSessionOutcome.Interrupted, AppSessionReason.Cancelled, "Stopped while the application was being driven."); }
        finally
        {
            // However this ended, once a driver was started: one that is not seen to have ended is left behind, and said so, whatever was being waited for when the end
            // came (a stop while the application was being asked who it is, a failure of the host's own). The session, its scenario and its port are then set aside as
            // it is put away, and nothing the driver still reads is taken from under it.
            if (driving is { IsCompleted: false }) LeaveDriver(driving);
            else if (driving != null && !Left) ended = true;
            if (ended || !driven) limit.Dispose();
            Took("interactionMs", watch);
            driveReturned.TrySetResult();
        }
        return this;
    }

    /// <summary>Keeps the answer to a call that was not done (<see cref="AppSessionReport.Refusals"/>), and nothing else.</summary>
    private void RefuseCall(string code, int call, string words)
    {
        lock (gate) refusals.Add(new AppRefusedCall(code, $"DriveAsync, call {call}", DateTime.UtcNow, words));
    }

    private bool Left { get { lock (gate) return driverLeft; } }

    /// <summary>
    /// Marks the driver as left behind, once: told to stop, it has not ended, and nobody waits for it any longer. From now on it is told nothing and its word is not
    /// taken (<see cref="Done"/>); when it does end, whatever it throws is looked at and dropped, and what it left in the meantime is looked for (<see cref="LeftStep"/>).
    /// </summary>
    private void LeaveDriver(Task driving)
    {
        lock (gate)
        {
            if (driverLeft) return;
            (driverLeft, deaf) = (true, true);
        }
        bool away;
        lock (gate) away = putAway;
        AppSessions.Left[SessionId] = 0;
        _ = driving.ContinueWith(t => { _ = t.Exception; LeftStep(1); }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        if (away) LeftStep(2);   // put away already, by whoever did not wait: nothing is kept of the driver once it has ended
    }

    /// <summary>Whether the driver is told and believed nothing any more: it was left behind, or the session is being put away.</summary>
    private bool Deaf { get { lock (gate) return deaf; } }

    /// <summary>
    /// What <see cref="AppBound.Done"/> is: the driver's word that it did one of its duties. Taken while the driver
    /// is being waited for and for as long as the session is not being put away; refused, by throwing, from a driver
    /// that was left behind and from anyone once the session is put away. A word that comes then is nobody's to
    /// go by: what was decided, was decided without it.
    /// </summary>
    private void Done(string duty)
    {
        lock (gate)
        {
            if (deaf) throw new InvalidOperationException("The session this driver was given has been put away, or the driver was left behind when it did not stop: its word is not taken any more.");
            done.Add(duty);
        }
    }

    /// <summary>
    /// One of the two things that have to have happened before a driver that was left behind is looked after: it
    /// has ended (1), and the session was put away (2). When both have, the session's folder is looked at again. If
    /// it is there again, the driver wrote in it after it was removed: it is said, and what is kept of the session
    /// stays, so that the next look at what was left behind (<see cref="AppSessions.RecoverAsync"/>) finds the
    /// folder and removes it. If it is not, and everything else was put away, nothing is left to find. Until then
    /// that look leaves the session alone.
    /// </summary>
    private void LeftStep(int step)
    {
        int now;
        lock (gate) now = leftSteps |= step;
        if (now != 3 || Interlocked.Exchange(ref leftSeen, 1) != 0) return;
        try
        {
            if (folders != null && Directory.Exists(folders.Root))
                host.Store.Quarantine("session:" + SessionId, SessionId, $"The session {SessionId} was put away without its driver, which did not stop when it was told to. That driver has ended since, and the session's folder ({folders.Root}) is there again: "
                    + "the driver wrote in it after it was removed. The next look at what was left behind removes it; release this when you have seen that nothing of it is left.", again: true);
            else if (putAwayWhole) host.Store.Forget(SessionId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* what is kept stays as it is, and is found by the next look */ }
        finally { AppSessions.Left.TryRemove(SessionId, out _); }
    }

    /// <summary>
    /// What the host itself saw of the application in a go that did not end whole (an <see cref="AppHostTrouble"/>),
    /// from how the session ended. The first three become a finding against the candidate, so each is given only on what the host itself observed, never on a driver's word.
    /// <list type="bullet">
    /// <item><see cref="AppHostTrouble.Ended"/>: <see cref="AppSessionReason.ExitedDuringExercise"/> where no driver had been started: the process was found ended after it was ready and before its driver began, so nothing but the application and the system had a hand in it.</item>
    /// <item><see cref="AppHostTrouble.EndedUnderDriver"/>: <see cref="AppSessionReason.ExitedDuringExercise"/> from the moment the driver was started: the process ended while its driver was running, or was found ended when the driver had. The driver runs as the person and can end the application whether or not it is told which process it is, so this is not said as the application having ended by itself. (The host can't see a driver end at the very moment the application does, so an end found just after the driver did is said this way too.)</item>
    /// <item><see cref="AppHostTrouble.NotReady"/>: a <see cref="AppSessionOutcome.StartupFailed"/> session whose reason is
    /// <see cref="AppSessionReason.EarlyExit"/>, <see cref="AppSessionReason.StartupTimeout"/> or <see cref="AppSessionReason.Redirected"/>
    /// (it ended first, never said who it is in its time, or answered only with redirects).</item>
    /// <item><see cref="AppHostTrouble.Unresponsive"/>: <see cref="AppSessionReason.InteractionTimeout"/> where the application, still running and asked who it is as the driver's time ran out and twice more, a second apart, answered none of the three (one unanswered asking is a slow moment, and is <see cref="OtherTrouble"/>): the host's own asking, at the limit, came to no answer in time, a refused connection or a status other than 200.</item>
    /// <item><see cref="OtherTrouble"/>: everything else. An application that listens where other computers can reach it, a driver out of time with the application answering, a driver that failed, a stop, a listener that is not the session's or a port something else
    /// holds (<see cref="AppSessionReason.WrongListener"/>, also where the application ended first), a copy or a shared build that changed, a process that is not the one started,
    /// a listing out of time, a port set aside, a port that can't be had though nothing is seen to listen on it (<see cref="AppSessionReason.PortUnavailable"/>), an application that never said who it is on a computer that won't say who listens (<see cref="AppSessionReason.ListenerUnknown"/>), a copy with more files than are listed.</item>
    /// </list>
    /// </summary>
    private string Trouble()
    {
        lock (gate)
            return reason switch
            {
                AppSessionReason.ExitedDuringExercise => driven ? AppHostTrouble.EndedUnderDriver : AppHostTrouble.Ended,
                AppSessionReason.EarlyExit or AppSessionReason.StartupTimeout or AppSessionReason.Redirected => AppHostTrouble.NotReady,
                AppSessionReason.InteractionTimeout when unresponsive => AppHostTrouble.Unresponsive,
                _ => OtherTrouble,
            };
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
        if (launched != null)
            all.Add("The copy is held against what was built as the last thing before the application's process is made, and the files are not held against change in the moment between: "
                + "it is looked at again when the application is ready, before the driver and after it.");
        all.Add("What the commit's own files tell the builder is not looked at: what it reads by itself from inside the copy (Directory.Build.rsp, Directory.Build.props and .targets, global.json, a nuget.config of the commit's), and where a project says packages or output go. Those are the commit's own. Files of those names in the sessions' folder are refused; above it they are held as they were found when the session began, looked at again before anything is built and before anything is started, and not while it runs.");
        all.Add(NotReadGoingUp);
        if (builder != null || launched != null)
            all.Add($"Cleanup \"{AppCleanup.Complete}\" means: nothing is left in the session's own group of processes (its job on Windows, its process group elsewhere), no program from the session's folder was seen still running, and its folder is gone. "
                + "A process the application or its build had made outside that group (through a service of the system's, a scheduled task, another program that starts things for it) is not ended and, unless its own program file is in the session's folder, not seen.");
        if (launched != null && OperatingSystem.IsWindows())
            all.Add("What a file keeps under its name beside its contents (an alternate data stream) is in no digest. The file that is started is refused when it has one; the other files of the copy are not asked.");
        // Said of what was done: a session that built nothing does not say "before the build".
        var again = (builder != null, launched != null) switch { (true, true) => "was the same before the build and before the start", (true, false) => "was the same before the build", (false, true) => "was the same before the start", _ => "was not looked at again, since nothing was built or started" };
        foreach (var held in above)
            all.Add(held.Digest == NotListedAbove ? $"{held.Path}, a folder above the sessions' folder, can't be listed: it was asked for each name a builder reads by itself, and a name that only begins as one of them was not found if it is there."
                : held.Digest.StartsWith("notHeld:", StringComparison.Ordinal) ? $"{held.Path} stands in a folder above the sessions' folder and is read by the build or the application by itself. It is not in the commit, nobody approved it for this run, and it is NOT HELD ({held.Digest}: {(held.Digest.EndsWith("tooLarge", StringComparison.Ordinal) ? $"a file of more than {HeldAboveBytes >> 20} MiB" : held.Digest.EndsWith("tooMany", StringComparison.Ordinal) ? $"a folder with more than {HeldAboveEntries:N0} entries" : "a folder that can't be listed")}): whether it changed while the session ran was not looked at."
                : held.Digest.StartsWith("listing:", StringComparison.Ordinal) ? $"{held.Path}, a folder, stands in a folder above the sessions' folder and is read by the build or the application by itself. It is not in the commit and nobody approved it for this run: it is held by a listing of what is in it (each file by its path, size and time of writing, each folder by its path, {held.Digest}), which {again}. What its files hold was not read."
                : $"{held.Path} stands in a folder above the sessions' folder and is read by the build or the application by itself. It is not in the commit and nobody approved it for this run: it was there as the session began ({held.Digest}) and {again}.");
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
                Purpose = request.Purpose, Reservation = request.Reservation, Attended = attended ? request.Attended?.Surface : null, ReadAbove = above, Refusals = [.. refusals], Journal = journalSaid, Unverified = Unverified(), Go = outcome == null && exercised ? go : null, NotWhole = outcome != null ? notWhole : null,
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
        // A driver that was started is ended or marked as left behind before anything is decided about how the session was put away. Whoever drives is told to stop by
        // the cancelling above and gives its driver the time for that; it is waited for that long and a little more. A driver still running then is marked here, by the
        // one who stops, so that nothing below is decided as if there were none: the session, its scenario and its port are set aside.
        if (Volatile.Read(ref drives) != 0 && !driveReturned.Task.IsCompleted) await Task.WhenAny(driveReturned.Task, Task.Delay(Limits.DriverStop + TimeSpan.FromSeconds(5)));
        Task? pending;
        lock (gate) (deaf, pending) = (true, driverTask);   // from here on no driver is started, and a driver's word changes nothing and is not taken
        if (pending is { IsCompleted: false }) LeaveDriver(pending);
        host.StopTurn?.Invoke(this);
        await cleaning.WaitAsync();
        try
        {
            if (cleaned || abandoned) return this;
            cleaned = true;
            lock (gate) deaf = true;
            var watch = Stopwatch.StartNew();
            TimeSpan Share(double of) => TimeSpan.FromTicks(Math.Max(TimeSpan.FromMilliseconds(50).Ticks, Math.Min((long)(Limits.Cleanup.Ticks * of), (Limits.Cleanup - watch.Elapsed).Ticks)));
            var processes = AppCleanup.NotRun;
            string? stray = null;
            foreach (var (p, grace) in new[] { (app, 1.0 / 3), (builder, 0.0) })
            {
                if (p == null) continue;
                string how;
                try { how = await p.StopAsync(grace > 0 ? Share(grace) : TimeSpan.Zero, Share(1.0 / 4)); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException) { how = AppCleanup.Uncertain; }   // nothing here keeps the rest from being put away
                processes = processes is AppCleanup.NotRun or AppCleanup.Complete ? how : processes == AppCleanup.Failed || how == AppCleanup.Failed ? AppCleanup.Failed : AppCleanup.Uncertain;
            }
            // And a look past the session's own group: a program whose own file is in the session's folder and that still runs is something the application or
            // its build started where the group does not reach (through a service of the system's, a scheduled task). It is not ended here, being none the
            // session started itself; the session is set aside and says which.
            var still = folders == null ? [] : AppSessionNative.RunningFrom(folders.Root);
            if (still.Count > 0)
            {
                // Once more after a moment: a process that was ended this instant can still be in the system's list.
                await Task.Delay(300);
                still = AppSessionNative.RunningFrom(folders!.Root);
            }
            if (still.Count > 0)
            {
                stray = string.Join(", ", still.Take(5).Select(p => $"{p.Image} (process {p.Pid})"));
                if (processes != AppCleanup.Failed) processes = AppCleanup.Uncertain;
            }
            // The port goes with the processes: once every process of the session is seen to have ended, nothing of it listens anywhere. (Another's listener on that port, there first or since, is not the session's to answer for.)
            http?.Dispose();
            app?.Dispose();
            if (desktop?.Close() == false && processes != AppCleanup.Failed) processes = AppCleanup.Uncertain;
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
                var what = processes == AppCleanup.Failed ? "a process it started is still running" : stray != null ? $"a program from its own folder still runs outside the group the session ends, started by something the session did not start itself: {stray}. It was not ended"
                    : processes == AppCleanup.Uncertain ? "whether everything it started has ended can't be seen"
                    : !removed ? "its folder couldn't be removed" : driverLeft ? "its driver did not stop when it was told to, and what that still holds open is not known" : $"its driver didn't say it did what it had to ({unclosed}), and nothing here shows it";
                var words = $"The session {SessionId} could not be put away: {what}. Look at what is left under {folders?.Root}, end it by hand if it is yours, and release this.";
                // Set aside before anything it held is given back: whoever waits for it is given it only after this is written.
                try
                {
                    // With what it needed to itself and itself: the scenario, so that no later go of it is started while what this one left is not known, whatever that go names;
                    // and, where its driver was left behind and may still ask it, the port that driver was given.
                    var aside = wanted.Append("session:" + SessionId).ToList();
                    if (!buildOnly) aside.Add(ScenarioKey);
                    if (driverLeft && (reported?.Port ?? (request.Port > 0 ? request.Port : (int?)null)) is { } port) aside.Add("port:" + port);
                    foreach (var name in aside) { host.Store.Quarantine(name, SessionId, words); quarantined.Add(name); }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    lock (gate) why = $"{why} And what it used could not be set aside ({ex.Message}), so nothing keeps the next session from it.".TrimStart();
                }
                // What is kept of it stays while something of it may be left, for the next start to go by; with nothing running and no folder there is nothing left for it to find.
                // Where a driver was left behind it stays too, until that driver has ended: the driver may make the folder again (LeftStep).
                putAwayWhole = removed && processes is AppCleanup.Complete or AppCleanup.NotRun;
                if (putAwayWhole && !driverLeft) host.Store.Forget(SessionId);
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
            // The go, where the host vouches for one, says how it was put away too, under the host's check value: whoever judges it is given that and not what anyone says of it.
            AppGoObserved? vouched;
            lock (gate) vouched = go;
            if (vouched != null)
            {
                try { vouched = host.Vouch(vouched with { Cleanup = put }); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { vouched = null; }
            }
            AppSessions.Live.TryRemove(SessionId, out _);
            // And of a go whose application was started and that did not end whole, the host says that much, in the same form: which go, of what, how it was put away, and what it
            // saw of the application. The build it made, and no process: nothing that answered is vouched for.
            AppGoObserved? started = null;
            if (vouched == null && launched != null && sequence > 0 && Ended)
            {
                try
                {
                    started = host.Vouch(new AppGoObserved(request.InvocationId, SessionId, request.Commit, observed.Build ?? "", "", "")
                    {
                        Tree = tree, Profile = pinned!.Spec.Profile, Identity = pinned.Identity, Cleanup = put, Purpose = request.Purpose,
                        RunId = request.RunId, TaskId = request.TaskId, AttemptId = request.AttemptId, Sequence = sequence, Whole = false, Trouble = Trouble(),
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* said as nothing the host vouches for */ }
            }
            lock (gate) (cleanup, stage, go, notWhole) = (put, AppSessionStage.Stopped, vouched, started);
            Took("cleanupMs", watch);
        }
        finally { cleaning.Release(); }
        bool left;
        lock (gate) (putAway, left) = (true, driverLeft);
        if (left) LeftStep(2);
        return this;
    }

    /// <summary>
    /// Lets go of everything without putting any of it away, as a LlamaTree that ended without warning would have,
    /// where the system doesn't end its processes for it: for a test of what the next start finds.
    /// </summary>
    internal void Abandon()
    {
        abandoned = true;
        desktop?.Dispose();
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

/// <summary>What the host says of how a go's session was put away, beside the words of <see cref="AppCleanup"/>.</summary>
internal static class AppGoCleanup
{
    /// <summary>The session is not put away yet: the go was read while its application was still running.</summary>
    public const string NotYet = "notYet";
}
