using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>What a new start of LlamaTree did about a session an earlier one left behind.</summary>
internal static class AppRecovery
{
    /// <summary>Nothing of it was running: its folder was removed.</summary>
    public const string Cleaned = "cleaned";
    /// <summary>Its application was still running, was that very process (its number, the moment it started and its program all as kept) and was shown to be the session's own: its group was ended, and the folder removed. Never on Windows, where no process is ended at a new start.</summary>
    public const string Terminated = "terminated";
    /// <summary>Whose the process with its number is can't be said, what it left can't be removed, or what was kept of it is not the host's or doesn't fit what is there: nothing was ended, and it is set aside.</summary>
    public const string Quarantined = "quarantined";
    /// <summary>A LlamaTree that is still running has it: left alone.</summary>
    public const string Live = "live";
}

/// <summary>Whether the LlamaTree that started a session is still running, as far as this one can tell.</summary>
internal static class AppHostState
{
    /// <summary>A process has its number and was started at its moment.</summary>
    public const string Live = "live";
    /// <summary>No process has its number, or the one that has was started at another moment.</summary>
    public const string Gone = "gone";
    /// <summary>A process has its number and the system won't say when it was started (it is another account's, or the system's own). It may be that LlamaTree: never taken for gone.</summary>
    public const string Unknown = "unknown";

    /// <summary>Asked of the system, for the process <paramref name="pid"/> that was started at <paramref name="started"/> (ticks, UTC).</summary>
    public static string Of(int pid, long started) => Of(pid, started, p => p.StartTime);

    internal static string Of(int pid, long started, Func<Process, DateTime> startTime)
    {
        Process p;
        try { p = Process.GetProcessById(pid); }
        catch (ArgumentException) { return Gone; }
        using (p)
            try
            {
                if (p.HasExited) return Gone;
                return Math.Abs(startTime(p).ToUniversalTime().Ticks - started) <= AppProcessIdentity.Slack.Ticks ? Live : Gone;
            }
            catch (InvalidOperationException) { return Gone; }   // it ended between the two looks
            catch (Exception ex) when (ex is Win32Exception or NotSupportedException or UnauthorizedAccessException) { return Unknown; }
    }
}

/// <summary>One session an earlier LlamaTree left behind, and what was done about it (an <see cref="AppRecovery"/>), with why in words.</summary>
internal sealed record AppSessionRecovered(string SessionId, string? InvocationId, string? Reservation, string Action, string Why);

/// <summary>
/// The host's supervisor of running applications: it makes each session (<see cref="AppSession"/>) in a folder of
/// the host's own, and at a new start puts away what an earlier LlamaTree left (<see cref="RecoverAsync"/>).
/// </summary>
/// <remarks>
/// <para>What the journal is asked, and nothing else of it: <see cref="EngineeringJournal.BeginInvocation"/> once,
/// before a reserved go's application is started, under the lease its caller said (<see cref="AppSessionRequest.Under"/>;
/// only its yes starts anything, and the host holds no lease of its own);
/// <see cref="EngineeringJournal.EndInvocation"/> as interrupted when a begun go's session ends before its driver
/// did, and at a new start for a go found noted as started; <see cref="EngineeringJournal.Read"/> to find that, and
/// to hold a reservation against the go or the build made once that names it, before anything is copied out: a
/// journal that can't be read, or was brought back and not yet looked at, gives no leave for either.
/// Reserving a go, and saying it finished with its evidence, are whoever makes the evidence's to do.</para>
/// <para>Which process a session's application was is kept in the host's own folder, apart from the sessions' folders
/// (<see cref="AppSessionRecord"/>, <see cref="AppSessionStore.Host"/>), not in the journal, whose record of a go has no place for it.</para>
/// </remarks>
/// <param name="folder">Where sessions are made: outside the repository and every worktree, and removed session by session. Builds and applications are given folders under it and work there.</param>
/// <param name="hostFolder">Where the host keeps what it goes by afterwards (each session's record, what is set aside, the key records and reports are checked with): with the host's other data, outside <paramref name="folder"/> and not above it, outside every checkout, made for this account alone. No process a session starts is told of it. The same account can still read and write there: it is kept apart, not locked away.</param>
internal sealed class AppSessions(string folder, string hostFolder, EngineeringJournal? journal = null, PullRequestHeadsOptions? git = null)
{
    /// <summary>The sessions this LlamaTree has now, by id: a new start's look at what was left behind never takes one of these for left behind.</summary>
    /// <summary>
    /// What every git command a session of this host starts is given (<see cref="PullRequestHeadsOptions"/>): the
    /// app's own unless whoever made the host gave another, as a test does to keep git's settings and the folder with
    /// no hooks in it its own. Given when the host is made, and read from nowhere else.
    /// </summary>
    internal PullRequestHeadsOptions Git { get; } = git ?? PullRequestHeadsOptions.Default;

    internal static readonly ConcurrentDictionary<string, byte> Live = new(StringComparer.Ordinal);

    /// <summary>When this LlamaTree was started (ticks, UTC): with its process's number, which LlamaTree a session is.</summary>
    internal static readonly long HostStarted = Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks;

    /// <summary>The sessions of this LlamaTree that were put away without their driver, which did not stop when told and has not ended yet: a look at what was left behind leaves these alone too, because the driver may still write where the session was.</summary>
    internal static readonly ConcurrentDictionary<string, byte> Left = new(StringComparer.Ordinal);

    public AppSessionStore Store { get; } = new(folder, hostFolder);
    public EngineeringJournal? Journal => journal;

    /// <summary>Told when a session finds something it needs in use and begins to wait for it, with the resource's name as it is compared.</summary>
    public Action<string>? Waiting { get; set; }

    /// <summary>For a test that controls when the preparation clock advances during contention.</summary>
    internal Action<CancellationTokenSource, TimeSpan> SchedulePreparationTimeout { get; init; } =
        static (source, delay) => source.CancelAfter(delay);

    /// <summary>The environment LlamaTree runs in, in place of this process's own (a test gives one).</summary>
    internal IReadOnlyDictionary<string, string>? Parent { get; init; }

    /// <summary>Told, for a test, what each process is started with, as it is handed to the system: the role, and the environment whole.</summary>
    internal Action<string, IReadOnlyDictionary<string, string>>? Environments { get; init; }

    /// <summary>For a test: what the application wrote of where it listens, changed on its way in, as it would be if something else had written it.</summary>
    internal Func<AppSessionReported, AppSessionReported>? Reported { get; init; }

    /// <summary>For a test: where a process works, in place of what the system says.</summary>
    internal Func<int, string?>? WorkingFolderOf { get; init; }

    /// <summary>For a test: whether a port that was asked for by number is looked at before anything is started. Without it the application finds the port taken itself.</summary>
    internal bool PortCheck { get; init; } = true;

    /// <summary>For a test: who listens on a port, changed on its way in.</summary>
    internal Func<int, AppListenerSeen, AppListenerSeen>? Listeners { get; init; }

    /// <summary>For a test: told when a session has created a process for a role and has not yet kept it.</summary>
    internal Action<AppSession, string, int>? Created { get; init; }

    /// <summary>For a test: whether a folder may be removed; false is a folder that couldn't be.</summary>
    internal Func<string, bool>? Removing { get; init; }

    /// <summary>For a test: the session's own clock for one of its limits ("prepare", "build", "startup", "interaction"), given how long it has really been.</summary>
    internal Func<string, TimeSpan, TimeSpan>? Clock { get; init; }

    /// <summary>For a test: told when a stop has been asked for and is about to wait its turn.</summary>
    internal Action<AppSession>? Stopping { get; init; }

    /// <summary>For a test: told when a stop has had its turn, after whatever was being prepared, built or started when it was asked for, and is about to put the session away.</summary>
    internal Action<AppSession>? StopTurn { get; init; }

    /// <summary>For a test: the folder at which the look above a copy for files a builder reads by itself ends, in place of the top of the drive.</summary>
    internal string? AboveTop { get; init; }

    /// <summary>
    /// The person says that what was set aside under <paramref name="resource"/> may be used again, after looking
    /// at what it names (<see cref="AppAttendance.ToRelease"/>). Why it was not released, in words; null when it
    /// was. Only their word for that very thing, given just now and not used before, releases it; nothing that
    /// runs by itself has such a word. The one thing that stands for files among what is set aside that can't be
    /// read (<see cref="AppSessionStore.UnreadableAside"/>, which names them) is released by taking those files
    /// away: the person has looked at them, and what they set aside, if anything, is theirs to have judged.
    /// </summary>
    public string? Release(string resource, AppAttendance? by)
    {
        if (by == null) return $"What is set aside ({resource}) is released only on a person's word for it, given after they looked. No word was given.";
        try
        {
            if (!Store.Quarantined().Any(q => q.Resource == resource)) return $"Nothing is set aside under {resource}.";
            if (by.TakeToRelease(resource, age => Clock?.Invoke("attendance", age) ?? age) is { } notTheirs) return notTheirs;
            return (resource == AppSessionStore.UnreadableAside ? Store.ReleaseUnreadable() : Store.Release(resource)) ? null : $"Nothing is set aside under {resource} any more.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $"What is set aside under {resource} couldn't be released: {ex.Message}"; }
    }

    /// <summary>For a test: told as a session is about to become prepared, everything for it done.</summary>
    internal Action<AppSession>? Preparing { get; init; }

    /// <summary>For a test: told as a start has its turn, with the journal's leave, before the application's process is made.</summary>
    internal Action<AppSession>? BeforeStart { get; init; }

    /// <summary>For a test: whether the LlamaTree a record names is still running (an <see cref="AppHostState"/>), in place of asking the system.</summary>
    internal Func<int, long, string>? HostState { get; init; }

    /// <summary>
    /// What a go this host vouches for says, for whoever judges it; null for one it does not vouch for (see
    /// <see cref="Vouches"/>). This is the one way to an <see cref="AppVouchedGo"/>: a judge that counts only what
    /// it is given here counts no go the host didn't run, and none that was altered on the way.
    /// </summary>
    public AppVouchedGo? Vouched(AppGoObserved? go) => AppVouchedGo.Of(this, go, whole: true);

    /// <summary>
    /// The host's word about a go whose application it started, however the go ended: for a go that ended whole,
    /// that go (<see cref="Vouched"/>); for one that did not, which go it was, of what, how it was put away and
    /// what the host itself saw of the application (<see cref="IAppVouched.Trouble"/>, as <see cref="AppSession"/>
    /// maps how it ended), with the build the host made where it made one and no process, under the same check value and counted by the same count. Null for a session that
    /// started no application (refused, not prepared, a build that failed), for one not yet stopped, for a go the
    /// host could not count, and for a report this host does not vouch for or that was altered. Whoever judges
    /// goes lists every go this gives, and classes a candidate that does not run by this and nothing a report says.
    /// </summary>
    public IAppVouched? Started(AppSessionReport? report) => report == null ? null : Vouched(report.Go) ?? AppVouchedGo.Of(this, report.NotWhole, whole: false);

    /// <summary>For a test: what asking the application who it is came to, changed on its way in.</summary>
    internal Func<string, string>? Challenged { get; init; }

    /// <summary>
    /// Builds once, for several sessions to start from (<see cref="AppSessionRequest.Build"/>): the commit copied
    /// out and built as any session builds it, and never started. It runs the commit's build as the person, so it
    /// is given leave exactly as a session is: the person's word (<see cref="AppSessionRequest.Attended"/>), the
    /// scenario as the run recorded it, and the journal's reservation, made for the go the request names and not
    /// yet started, or no reservation at all for a look a person asked for (<see cref="CheckPurpose.Diagnostic"/>).
    /// A journal that can't be read, is busy, or was brought back and not yet looked at gives no leave, and then
    /// nothing is copied out or built. The build begins no go: the reservation is as it was, for the go itself to
    /// be started under. It holds nothing to itself, because it starts nothing. What comes back always says how the
    /// build went (<see cref="AppSharedBuild.Report"/>); disposing it removes the build.
    /// </summary>
    public async Task<AppSharedBuild> BuildOnceAsync(AppSessionRequest request, CancellationToken ct = default)
    {
        var session = new AppSession(this, request with { Build = null }, buildOnly: true);
        Live[session.SessionId] = 0;
        await session.PrepareAsync(ct);
        await session.BuildAsync(ct);
        return new AppSharedBuild(session);
    }

    private string CheckOf(AppGoObserved go) => AppSessionStore.Check(Store.Key(), "appGo", go.Signed().ToJsonString());

    /// <summary>What a session of this host saw answer one go, with the host's check value on every part of it. Throws when the host's key can't be read or made.</summary>
    internal AppGoObserved Vouch(AppGoObserved go) => go with { Check = CheckOf(go) };

    /// <summary>
    /// Whether <paramref name="go"/> is what a session of this installation's host said of a go, unchanged in
    /// every part (which go and session, the commit and tree, the profile and identity, the build and process, how
    /// it was put away, what it was for and whose, and where it comes among the host's goes): its check value is
    /// the one only the host's key makes of the rest. What whoever judges goes asks, through <see cref="Vouched"/>,
    /// before it counts one. The key is in the host's own folder, which the same account can read: this tells a
    /// report passed along and altered from one that wasn't, and is not proof against code that runs as the person
    /// and goes looking for the key.
    /// </summary>
    public bool Vouches(AppGoObserved? go)
    {
        if (go is not { Check.Length: > 0 }) return false;
        try { return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(CheckOf(go)), Encoding.UTF8.GetBytes(go.Check)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Makes a session for <paramref name="request"/> and prepares it: the commit resolved, a clean copy of its
    /// files in a folder of the session's own, what it needs to itself held. What comes back is always a session:
    /// where it was refused it says so (<see cref="AppSession.Outcome"/>), and stopping it is all that is left.
    /// Never throws for what the repository, the profile or the application does.
    /// </summary>
    public async Task<AppSession> PrepareAsync(AppSessionRequest request, CancellationToken ct = default)
    {
        var session = new AppSession(this, request);
        Live[session.SessionId] = 0;
        await session.PrepareAsync(ct);
        return session;
    }

    /// <summary>
    /// The whole of it for one go: prepare, build, start, wait until the application is shown to be the one
    /// started, run <paramref name="driver"/>, and put everything away whatever happened on the way. What the
    /// session has to say of itself comes back, with what was put away.
    /// </summary>
    public async Task<AppSessionReport> RunAsync(AppSessionRequest request, Func<AppBound, CancellationToken, Task> driver, CancellationToken ct = default)
    {
        var session = await PrepareAsync(request, ct);
        try
        {
            await session.BuildAsync(ct);
            await session.StartAsync(ct);
            await session.WaitReadyAsync(ct);
            await session.DriveAsync(driver, ct);
        }
        finally
        {
            await session.DisposeAsync();
        }
        return session.Collect();
    }

    private static bool SameFolder(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// At a new start: every session an earlier LlamaTree left without putting it away. Nothing is done on a
    /// record's word alone, and everything a record says is held against what is there before anything is done:
    /// <list type="bullet">
    /// <item>A record that can't be read, or that doesn't carry the host's check value, is acted on in nothing: no
    /// process is ended, nothing is removed from a session's folder, the journal is told nothing. All of them
    /// together are one thing set aside, saying how many (<see cref="AppSessionStore.UnreadableRecords"/>); those
    /// that name no folder here are junk and are removed.</item>
    /// <item>A session whose LlamaTree can't be told running or gone (a process has its number and the system
    /// won't say when it was started) may be in use: nothing of it is removed, and it is set aside.</item>
    /// <item>A record whose folder is not the one a session with its id has here or is a link to somewhere else, or whose reservation the journal
    /// has for another go, is set aside, and nothing else is done on it.</item>
    /// <item>Only then is a go the journal has as started ended there as interrupted; it is never started again.</item>
    /// <item>On Windows no process is ended here at all. A session's processes are in a job that ends with the
    /// LlamaTree that held it, so a process still running with the recorded number, start and program is not
    /// something that LlamaTree left: it is left alone, the session is set aside, and the person is told.</item>
    /// <item>On macOS and Linux, where a group outlives its LlamaTree, the group is ended only when its leader is
    /// that very process (number, start, program) and is shown to be the session's: its program is a file under
    /// the session's own folder, or its working directory is shown to be inside that folder. Otherwise it is left alone and set aside.</item>
    /// </list>
    /// Sessions a running LlamaTree has are left alone.
    /// </summary>
    public async Task<IReadOnlyList<AppSessionRecovered>> RecoverAsync(CancellationToken ct = default)
    {
        var all = new List<AppSessionRecovered>();
        var unread = new List<string>();
        var records = Store.Records();
        // With no key to go by, no record can be told from one the host did not write: every one would read as junk. Nothing is removed, ended or noted then, and the
        // key is said as the reason. The records stay as they are for when the key is the host's again.
        if (records.Count > 0 && Store.NoKey() is { } noKey)
            return [new AppSessionRecovered(AppSessionStore.UnreadableRecords, null, null, AppRecovery.Quarantined, $"{records.Count} record(s) of sessions were not looked at, and nothing was ended, removed or noted: {noKey}")];
        foreach (var (id, record) in records)
        {
            ct.ThrowIfCancellationRequested();
            if (Live.ContainsKey(id)) { all.Add(new AppSessionRecovered(id, record?.InvocationId, record?.Reservation, AppRecovery.Live, "This LlamaTree has it.")); continue; }
            if (Left.ContainsKey(id))
            {
                all.Add(new AppSessionRecovered(id, record?.InvocationId, record?.Reservation, AppRecovery.Live, "This LlamaTree put it away without its driver, which did not stop when it was told to and has not ended: it may still write where the session was, so nothing of it is touched until it has."));
                continue;
            }
            if (record == null) { unread.Add(id); continue; }
            // Whether the LlamaTree that started it still runs. Where that can't be told (the system won't say when that process started), it may: nothing of the session is removed, and it is set aside.
            var hosted = record.HostPid == Environment.ProcessId ? AppHostState.Gone : (HostState ?? AppHostState.Of)(record.HostPid, record.HostStarted);
            if (hosted == AppHostState.Live)
            { all.Add(new AppSessionRecovered(id, record.InvocationId, record.Reservation, AppRecovery.Live, $"The LlamaTree that started it (process {record.HostPid}) is still running.")); continue; }
            if (hosted != AppHostState.Gone)
            {
                var unknown = SetAside(id, record, $"Whether the LlamaTree that started it (process {record.HostPid}) is still running can't be told: a process has that number, and this account may not see when it was started. "
                    + "If it is that LlamaTree, the session is in use. Nothing of it was ended, removed or noted.");
                all.Add(new AppSessionRecovered(id, record.InvocationId, record.Reservation, unknown.Action, unknown.Why));
                continue;
            }
            var (action, why) = await RecoverOneAsync(id, record);
            all.Add(new AppSessionRecovered(id, record.InvocationId, record.Reservation, action, why));
        }
        if (unread.Count > 0)
        {
            // Junk that names nothing here is removed; what names a folder that is there stays, for a person to look at. One thing is set aside for all of them, saying how many there were this time.
            var junk = 0;
            foreach (var id in unread.Where(id => !Directory.Exists(Store.RootOf(id))))
            {
                Store.Forget(id);
                junk++;
            }
            var why = $"{unread.Count} record(s) of sessions can't be read, or were not written by this installation's host. Nothing was ended, nothing was removed from a session's folder and the journal was told nothing on their word. "
                + (junk > 0 ? $"Those that named no folder here were removed ({junk}). " : "") + (unread.Count > junk ? $"The rest name folders under {Store.Folder} that are there: look at them, and release this when nothing of them is left." : "Release this when you have seen it.");
            Store.Quarantine(AppSessionStore.UnreadableRecords, "", why, again: true);
            all.Add(new AppSessionRecovered(AppSessionStore.UnreadableRecords, null, null, AppRecovery.Quarantined, why));
        }
        return all;
    }

    /// <summary>Sets a session an earlier LlamaTree left aside, with everything its record says it used, and does nothing else about it.</summary>
    private (string Action, string Why) SetAside(string id, AppSessionRecord record, string why)
    {
        foreach (var name in record.Resources.Append("session:" + id)) Store.Quarantine(name, id, $"{why} Look at what is left under {Store.RootOf(id)}, and release this when nothing of it is.");
        return (AppRecovery.Quarantined, why);
    }

    /// <summary>Whether <paramref name="folder"/> is a link to somewhere else (a symbolic link, a junction) and not a folder of its own; false when it isn't there.</summary>
    internal static bool IsLink(string folder)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            return info.Exists && (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget != null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return true; }   // what can't be looked at is not gone through
    }

    private async Task<(string Action, string Why)> RecoverOneAsync(string id, AppSessionRecord record)
    {
        (string, string) Aside(string why) => SetAside(id, record, why);
        // Where it says it was: the one folder a session with its id has here. Nothing is looked for, ended or removed anywhere a record merely names.
        if (!SameFolder(record.Root, Store.RootOf(id)))
            return Aside($"The folder it names ({record.Root}) is not the one a session with its id has here. Nothing is ended, removed or noted on a record that says so.");
        // And a folder of its own: a session's folder is made here as a folder. One that is a link leads somewhere no session made, and nothing is removed through it or of it.
        if (IsLink(record.Root))
            return Aside($"Its folder ({record.Root}) is a link to somewhere else, which is not how a session's folder is made. Nothing is ended, removed or noted on it, and nothing where it leads is touched.");
        // Whose go it says it was: the journal's reservation has to have been made for this very go.
        AppInvocation? kept = null;
        if (record.Reservation is { } reservation)
        {
            if (journal == null) return Aside($"It names the reservation {reservation}, and there is no journal here to hold that against. Nothing is done on it.");
            try { kept = journal.Read().State.Invocation(reservation); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException) { return Aside($"The journal couldn't be read to see whose the reservation {reservation} is ({ex.Message.TrimEnd('.')}). Nothing is done on it."); }
            if (kept == null || kept.InvocationId != record.InvocationId)
                return Aside($"The reservation it names ({reservation}) is not one the journal has for its go: {(kept == null ? "the journal has none under that id" : "the journal has it for another go")}. Nothing is ended or noted on it.");
        }

        // The journal now: whatever becomes of the process, the go is over and is not started again.
        var journalSaid = "";
        if (kept is { State: InvocationState.Started })
            try
            {
                var told = journal!.EndInvocation(kept.Reservation, InvocationState.Interrupted, why: "LlamaTree closed while this go's application was running, so the go did not end. Nothing is said of the application by it, and it is not started again under this reservation.");
                if (!told.Ok) journalSaid = $" The journal did not take that the go ended ({told.Code}): {told.Message}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException) { journalSaid = $" The journal could not be told that the go ended: {ex.Message}"; }

        var (action, why) = await PutAwayAsync(record);
        why += journalSaid;
        if (action == AppRecovery.Quarantined) return Aside(why);
        if (!Remove(record.Root, TimeSpan.FromSeconds(3))) return Aside("Its folder couldn't be removed, so something may still be using it." + journalSaid);
        Store.Forget(id);
        return (action, why);
    }

    /// <summary>What becomes of the process a record names, the record having been held against the journal and its folder already (see <see cref="RecoverAsync"/>).</summary>
    private static async Task<(string Action, string Why)> PutAwayAsync(AppSessionRecord record)
    {
        if (record.Pid is not { } pid)
            return record.State != AppSessionRecorded.Launching ? (AppRecovery.Cleaned, "Nothing of it had been started.")
                // Windows ends a job's processes with the LlamaTree that held the job; elsewhere nothing does, and what was started, if anything, isn't known.
                : OperatingSystem.IsWindows() ? (AppRecovery.Cleaned, "Its application was about to be started when LlamaTree closed; whatever was started ended with it.")
                : (AppRecovery.Quarantined, "Its application was about to be started when LlamaTree closed, and whether it was, and as which process, wasn't kept.");
        var kept = new AppProcessIdentity(pid, new DateTime(record.Started!.Value, DateTimeKind.Utc), record.Executable ?? "");
        Process p;
        try { p = Process.GetProcessById(pid); }
        catch (ArgumentException) { return (AppRecovery.Cleaned, $"Its application (process {pid}) is no longer running."); }
        using (p)
        {
            // On Windows the handle is taken before the process is looked at, and everything after goes through it: the number can't come to mean another process in between.
            try { if (OperatingSystem.IsWindows()) _ = p.Handle; }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                if (ex is InvalidOperationException) return (AppRecovery.Cleaned, $"Its application (process {pid}) is no longer running.");
                return (AppRecovery.Quarantined, $"A process has the number {pid} now and can't be looked into, so it is not known to be this session's application. It was left alone: a number alone says nothing of whose a process is.");
            }
            var now = AppProcessIdentity.Of(p);
            if (now == null) return (AppRecovery.Cleaned, $"Its application (process {pid}) is no longer running.");
            if (!kept.Same(now))
                return (AppRecovery.Quarantined, $"A process has the number {pid} now, and it is not this session's application: "
                    + (kept.Executable.Length == 0 || !string.Equals(kept.Executable, now.Executable, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                        ? "it runs another program." : "it was started at another moment.")
                    + " It was left alone: a number alone says nothing of whose a process is.");
            if (OperatingSystem.IsWindows())
                return (AppRecovery.Quarantined, $"A process with the number, the start and the program that were kept is still running ({pid}). On Windows a session's processes end with the LlamaTree that started them, so this is not something that LlamaTree left behind, "
                    + "and a new start ends no process here. It was left alone: look at it, and end it yourself if it is yours to end.");

            // macOS and Linux: that very process, still leading the group it was started in, and shown to be the session's by more than what a record says of it.
            if (record.Group != AppProcessGroup.ProcessGroup || AppSessionNative.GroupOf(pid) != pid)
                return (AppRecovery.Quarantined, $"Its application (process {pid}) is still running and does not lead a group of its own, so which processes are the session's can't be said. It was left alone.");
            var (works, problem) = OperatingSystem.IsLinux()
                ? (WorksIn(pid), "Could not read the process working directory from /proc.")
                : await AppSessionNative.MacWorkingDirectoryAsync(pid);
            if (!OriginPaths.Inside(now.Executable, record.Root) && !(works != null && OriginPaths.Inside(works, record.Root)))
                return (AppRecovery.Quarantined, $"A process with the number, the start and the program that were kept is still running ({pid}), and nothing shows it to be this session's: its program is not a file of the session's folder, "
                    + (works != null ? "and it works outside that folder." : "and its working folder is unknown. " + problem)
                    + " It was left alone. A shared program does not establish ownership.");
            try
            {
                // Looking up a working folder can take time. Recheck the original process, the
                // identity now at this PID and its group before sending anything to that group.
                if (p.HasExited || !kept.Same(AppProcessIdentity.Of(pid)) || AppSessionNative.GroupOf(pid) != pid)
                    return (AppRecovery.Quarantined, $"The identity or group of process {pid} could no longer be confirmed. Nothing was signalled.");
                AppSessionNative.SignalGroup(pid, AppSessionNative.SigKill);
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or TimeoutException or AggregateException)
            {
                if (!p.HasExited) return (AppRecovery.Quarantined, $"Its application (process {pid}) is still running and couldn't be ended ({ex.Message.TrimEnd('.')}).");
            }
            return (AppRecovery.Terminated, $"Its application was still running as process {pid}: the leader of its own group, started at the moment and from the program that were kept, and working in the session's own folder. Its group was ended.");
        }
    }

    private static string? WorksIn(int pid)
    {
        try { return Directory.ResolveLinkTarget($"/proc/{pid}/cwd", returnFinalTarget: true)?.FullName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Removes <paramref name="folder"/> and everything in it, trying again for <paramref name="within"/> while something holds it. Whether it is gone. A link in it is removed as a
    /// link: nothing it points at is listed, marked or removed. The same when the folder itself is a link. Nothing is marked beforehand: a file's marks (read only, hidden) are changed
    /// only when removing that very file has just failed for them. A file that has another name somewhere else (a hard link), whose marks are that other name's too, is removed as
    /// a name without its marks changed where Windows can do that (10 1809 and later, on NTFS), and elsewhere with the mark taken off for the moment of removing and put back through
    /// the same opening of the file, so what the other name shows is as it was. Every path is taken by its whole name, so one longer than 260 characters, and a name that ends in
    /// a dot or a blank, are removed like any other.
    /// </summary>
    internal bool Remove(string folder, TimeSpan within)
    {
        if (Removing?.Invoke(folder) == false) return false;
        var watch = Stopwatch.StartNew();
        // By its whole name, on Windows: a path of any length, and names that end in a dot or a blank, are then what they are written as.
        var whole = AppSessionNative.Whole(folder);
        while (true)
            try
            {
                if (!Directory.Exists(whole)) return true;
                if (IsLink(whole)) { RemoveLink(whole); return true; }
                return RemoveTree(whole, watch, within);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (watch.Elapsed >= within) return false;
                Thread.Sleep(100);
            }
    }

    /// <summary>
    /// Removes a tree without calling itself: the folders still to be emptied are kept in a list, so a tree as deep as the file system allows costs memory and no
    /// stack. The time is looked at with every entry: a tree that can't be removed within it is left as far as it got, and that is said (false).
    /// </summary>
    private static bool RemoveTree(string top, Stopwatch watch, TimeSpan within)
    {
        // The folder on top is emptied of files and links, once; the folders in it are put on top of it, and it is removed when they are gone. (A folder something
        // was written into meanwhile is then not empty, and the whole is tried again by whoever asked.)
        var open = new Stack<(string Folder, bool Emptied)>();
        open.Push((top, false));
        while (open.Count > 0)
        {
            if (watch.Elapsed >= within) return false;
            var (folder, emptied) = open.Pop();
            if (!emptied)
            {
                open.Push((folder, true));
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                {
                    if (watch.Elapsed >= within) return false;
                    if (entry is not DirectoryInfo inner) RemoveFile(entry.FullName);
                    else if (inner.Attributes.HasFlag(FileAttributes.ReparsePoint) || inner.LinkTarget != null) RemoveLink(inner.FullName);   // the link, and nothing behind it
                    else open.Push((inner.FullName, false));
                }
                continue;
            }
            try { Directory.Delete(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && OperatingSystem.IsWindows() && File.GetAttributes(folder).HasFlag(FileAttributes.ReadOnly))
            {
                // A folder has one name: its mark is its own.
                File.SetAttributes(folder, File.GetAttributes(folder) & ~FileAttributes.ReadOnly);
                Directory.Delete(folder);
            }
        }
        return true;
    }

    /// <summary>
    /// Removes a link to a folder as a link. One marked read only is not removed as it is; the mark is then taken off the link itself, which is the link's own
    /// (the system reads and writes a link's marks on the link, never on what it points at), and it is removed.
    /// </summary>
    private static void RemoveLink(string link)
    {
        try { Directory.Delete(link); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && OperatingSystem.IsWindows() && new DirectoryInfo(link) is { } it
            && it.Attributes.HasFlag(FileAttributes.ReparsePoint) && it.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            it.Attributes &= ~FileAttributes.ReadOnly;
            Directory.Delete(link);
        }
    }


    /// <summary>
    /// Removes one name. A file that has another name somewhere else is removed here as a name like any other, and is no failure by being so: only its marks are not to
    /// change, so where the name can't be removed as it is (it is marked read only), it is removed in a way that leaves the mark, or puts it back.
    /// </summary>
    private static void RemoveFile(string file)
    {
        try { File.Delete(file); return; }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows()) { /* marked read only, perhaps: now that removing it as it is has failed */ }
        if (AppSessionNative.RemoveName(file) || AppSessionNative.RemoveNameAndPutMarksBack(file)) return;
        throw new UnauthorizedAccessException($"{file} couldn't be removed.");
    }
}
