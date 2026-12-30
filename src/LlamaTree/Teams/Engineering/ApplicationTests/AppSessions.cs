using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>What a new start of LlamaTree did about a session an earlier one left behind.</summary>
internal static class AppRecovery
{
    /// <summary>Nothing of it was running: its folder was removed.</summary>
    public const string Cleaned = "cleaned";
    /// <summary>Its application was still running, and was shown to be that very process (its number, the moment it started and its program all as kept): it was ended, and the folder removed.</summary>
    public const string Terminated = "terminated";
    /// <summary>Whose the process with its number is can't be said, or what it left can't be removed: nothing was ended, and it is set aside.</summary>
    public const string Quarantined = "quarantined";
    /// <summary>A LlamaTree that is still running has it: left alone.</summary>
    public const string Live = "live";
}

/// <summary>One session an earlier LlamaTree left behind, and what was done about it (an <see cref="AppRecovery"/>), with why in words.</summary>
internal sealed record AppSessionRecovered(string SessionId, string? InvocationId, string? Reservation, string Action, string Why);

/// <summary>
/// The host's supervisor of running applications: it makes each session (<see cref="AppSession"/>) in a folder of
/// the host's own, and at a new start puts away what an earlier LlamaTree left (<see cref="RecoverAsync"/>).
/// </summary>
/// <remarks>
/// <para>What the journal is asked, and nothing else of it: <see cref="EngineeringJournal.BeginInvocation"/> once,
/// before a reserved go's application is started (only its yes starts anything);
/// <see cref="EngineeringJournal.EndInvocation"/> as interrupted when a begun go's session ends before its driver
/// did, and at a new start for a go found noted as started; <see cref="EngineeringJournal.Read"/> to find that.
/// Reserving a go, and saying it finished with its evidence, are whoever makes the evidence's to do.</para>
/// <para>Which process a session's application was is kept beside the session's folder
/// (<see cref="AppSessionRecord"/>), not in the journal, whose record of a go has no place for it.</para>
/// </remarks>
/// <param name="folder">Where sessions are made: the host's own, outside the repository and every worktree, and removed session by session.</param>
internal sealed class AppSessions(string folder, string hostFolder, EngineeringJournal? journal = null)
{
    /// <summary>The sessions this LlamaTree has now, by id: a new start's look at what was left behind never takes one of these for left behind.</summary>
    internal static readonly ConcurrentDictionary<string, byte> Live = new(StringComparer.Ordinal);

    /// <summary>When this LlamaTree was started (ticks, UTC): with its process's number, which LlamaTree a session is.</summary>
    internal static readonly long HostStarted = Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks;

    public AppSessionStore Store { get; } = new(folder, hostFolder);
    public EngineeringJournal? Journal => journal;

    /// <summary>Told when a session finds something it needs in use and begins to wait for it, with the resource's name as it is compared.</summary>
    public Action<string>? Waiting { get; set; }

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

    /// <summary>Builds once, for several sessions to start from.</summary>
    public Task<AppSharedBuild> BuildOnceAsync(AppSessionRequest request, CancellationToken ct = default) => throw new NotSupportedException("Building once for several goes is not there yet.");

    /// <summary>Whether <paramref name="go"/> is what a session of this host said of a go, unchanged.</summary>
    public bool Vouches(AppGoObserved? go) => false;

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

    /// <summary>
    /// At a new start: every session an earlier LlamaTree left without putting it away. A go the journal has noted
    /// as started is ended there as interrupted, and is never started again. The application's process is ended
    /// only when the process that has its number now is that very one: started at the moment that was kept, and
    /// running the program that was kept. A number alone names nothing after a restart, and a process that has it
    /// and differs in either is somebody else's: it is left alone, and the session is set aside with what it held
    /// (<see cref="AppSessionStore.Quarantine"/>) for a person to look at. Sessions a running LlamaTree has are left alone.
    /// </summary>
    public async Task<IReadOnlyList<AppSessionRecovered>> RecoverAsync(CancellationToken ct = default)
    {
        var all = new List<AppSessionRecovered>();
        foreach (var (id, record) in Store.Records())
        {
            ct.ThrowIfCancellationRequested();
            if (Live.ContainsKey(id)) { all.Add(new AppSessionRecovered(id, record?.InvocationId, record?.Reservation, AppRecovery.Live, "This LlamaTree has it.")); continue; }
            if (record == null)
            {
                const string unread = "What was kept of this session can't be read, so which process and which folder were its isn't known. Nothing was ended or removed.";
                Store.Quarantine("session:" + id, id, unread);
                all.Add(new AppSessionRecovered(id, null, null, AppRecovery.Quarantined, unread));
                continue;
            }
            if (record.HostPid != Environment.ProcessId && AppProcessIdentity.Of(record.HostPid) is { } other && (other.StartedAt.Ticks - record.HostStarted is var apart) && Math.Abs(apart) <= AppProcessIdentity.Slack.Ticks)
            { all.Add(new AppSessionRecovered(id, record.InvocationId, record.Reservation, AppRecovery.Live, $"The LlamaTree that started it (process {record.HostPid}) is still running.")); continue; }

            // The journal first: whatever becomes of the process, the go is over and is not started again.
            if (record.Reservation is { } reservation && journal?.Read().State.Invocation(reservation) is { State: InvocationState.Started })
                journal.EndInvocation(reservation, InvocationState.Interrupted, why: "LlamaTree closed while this go's application was running, so the go did not end. Nothing is said of the application by it, and it is not started again under this reservation.");

            var (action, why) = await PutAwayAsync(record);
            if (action != AppRecovery.Quarantined && string.Equals(Path.GetFullPath(record.Root), Store.RootOf(id), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                if (Remove(record.Root)) Store.Forget(id);
                else (action, why) = (AppRecovery.Quarantined, "Its folder couldn't be removed, so something may still be using it.");
            }
            else if (action != AppRecovery.Quarantined) (action, why) = (AppRecovery.Quarantined, "The folder it names is not the one a session with its id has here. Nothing is removed on a record's word.");
            if (action == AppRecovery.Quarantined)
                foreach (var name in record.Resources.Append("session:" + id)) Store.Quarantine(name, id, $"{why} Look at what is left under {record.Root}, and release this when nothing of it is.");
            all.Add(new AppSessionRecovered(id, record.InvocationId, record.Reservation, action, why));
        }
        return all;
    }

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
            try
            {
                // That very process, and with it what it started: on Unix its group while it still leads it, on Windows its descendants.
                if (!OperatingSystem.IsWindows() && record.Group == AppProcessGroup.ProcessGroup && AppSessionNative.GroupOf(pid) == pid) AppSessionNative.SignalGroup(pid, AppSessionNative.SigKill);
                else p.Kill(entireProcessTree: OperatingSystem.IsWindows());
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or TimeoutException or AggregateException)
            {
                if (!p.HasExited) return (AppRecovery.Quarantined, $"Its application (process {pid}) is still running and couldn't be ended ({ex.Message.TrimEnd('.')}).");
            }
            return (AppRecovery.Terminated, $"Its application was still running as process {pid}, started at the moment and from the program that were kept. It was ended.");
        }
    }

    private static bool Remove(string folder)
    {
        for (var attempt = 0; ; attempt++)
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
                if (attempt >= 30) return false;
                Thread.Sleep(100);
            }
    }
}
