using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// What a process printed, kept within a limit whatever it prints: its beginning and its end, with how much was
/// left out between them. It is filled as the text comes, so the process is never kept waiting for someone to read,
/// and never holds more than the two limits.
/// </summary>
internal sealed class AppSessionOutput(int head, int tail)
{
    private readonly StringBuilder first = new();
    private readonly char[] last = new char[Math.Max(1, tail)];
    private int at, held;
    private long dropped;

    /// <summary>How many characters were left out of the middle.</summary>
    public long Dropped { get { lock (first) return dropped; } }

    public void Add(ReadOnlySpan<char> text)
    {
        lock (first)
        {
            var room = Math.Max(0, head - first.Length);
            if (room > 0 && held == 0)
            {
                var take = Math.Min(room, text.Length);
                first.Append(text[..take]);
                text = text[take..];
            }
            foreach (var c in text)
            {
                if (held == last.Length) dropped++;
                else held++;
                last[at] = c;
                at = (at + 1) % last.Length;
            }
        }
    }

    /// <summary>What is kept, with a note where something was left out.</summary>
    public override string ToString()
    {
        lock (first)
        {
            var all = new StringBuilder(first.ToString());
            if (dropped > 0) all.Append($"\n[… {dropped:N0} characters left out here …]\n");
            var from = (at - held + last.Length) % last.Length;
            for (var i = 0; i < held; i++) all.Append(last[(from + i) % last.Length]);
            return all.ToString();
        }
    }

    /// <summary>The last of it, at most <paramref name="characters"/>, on one line: for saying why something ended.</summary>
    public string End(int characters = 600)
    {
        var text = ToString().Trim();
        return (text.Length > characters ? "…" + text[^characters..] : text).ReplaceLineEndings(" ");
    }
}

/// <summary>
/// Which process one is, by more than its number: a number is given out again once its process has ended, so it says
/// nothing by itself. The three together are what is kept for after a restart and compared before anything is ended.
/// </summary>
/// <param name="StartedAt">When the system says it was started, in UTC.</param>
/// <param name="Executable">The program it runs, by its full path as the system says; empty where the system wouldn't say.</param>
internal sealed record AppProcessIdentity(int Pid, DateTime StartedAt, string Executable)
{
    /// <summary>How far apart two readings of one process's start may be. Windows keeps it exactly; elsewhere it is worked out from the time since the computer started, and two readings can differ a little.</summary>
    internal static TimeSpan Slack => OperatingSystem.IsWindows() ? TimeSpan.Zero : TimeSpan.FromSeconds(1);

    /// <summary>A program's path as it is compared: whole, with links followed to the file itself.</summary>
    public static string Program(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        try
        {
            var full = Path.GetFullPath(path);
            return File.ResolveLinkTarget(full, returnFinalTarget: true)?.FullName ?? full;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return path; }
    }

    /// <summary>The process that has the number <paramref name="pid"/> now; null when none has. One that can't be looked into is given with no program, which is the same as no other.</summary>
    public static AppProcessIdentity? Of(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return Of(p);
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>The same of a process already in hand; null when it has ended.</summary>
    public static AppProcessIdentity? Of(Process p)
    {
        try
        {
            if (p.HasExited) return null;
            var started = p.StartTime.ToUniversalTime();
            string program;
            try { program = Program(p.MainModule?.FileName); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { program = ""; }
            return new AppProcessIdentity(p.Id, started, program);
        }
        catch (InvalidOperationException) { return null; }   // ended between the two looks
        catch (Win32Exception) { return new AppProcessIdentity(p.Id, DateTime.MinValue, ""); }   // there, and not to be looked into: nobody's that is known
        catch (NotSupportedException) { return new AppProcessIdentity(p.Id, DateTime.MinValue, ""); }
    }

    /// <summary>Whether <paramref name="other"/> is this very process: the same number, started at the same moment, running the same program.</summary>
    public bool Same(AppProcessIdentity? other) => other != null && Pid == other.Pid && Executable.Length > 0
        && (StartedAt - other.StartedAt).Duration() <= Slack
        && string.Equals(Executable, other.Executable, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}

/// <summary>How a session knows which processes are its own.</summary>
internal static class AppProcessGroup
{
    /// <summary>Windows: a job the process was put in as it started. Everything it starts is in the job too, and the system ends them all when the job's handle is closed.</summary>
    public const string Job = "job";
    /// <summary>Unix: a session and process group of its own, which everything it starts stays in unless it leaves on purpose.</summary>
    public const string ProcessGroup = "processGroup";
}

/// <summary>
/// One process a session started, and everything that process starts: kept in a group that is the session's own,
/// its output read as it comes into a bounded place, stopped by asking first, and ended only as that group.
/// Nothing here ever looks a process up by its name, and none is ended by its number alone.
/// </summary>
/// <remarks>
/// <para>Windows: the process is put in a job (<see cref="AppSessionNative.NewJob"/>) straight after it is started.
/// Whatever it starts from then on is in the job, the job's list is what "the session's" means, and ending the job
/// ends exactly those. Between the start and the job there is a moment in which a process could start another that
/// is outside it; a .NET host does not, and one that did would be found by nothing here.</para>
/// <para>Unix: the process is started through setsid (or perl doing the same), which makes it the leader of a new
/// session and group under the same process id. The group is signalled as a group, and only while its leader is
/// still the process that was started; once the leader has gone and others remain, whose they are can no longer be
/// said for certain, and they are left alone and reported (<see cref="AppCleanup.Uncertain"/>). Written from the
/// documentation: not run where this was written.</para>
/// </remarks>
internal sealed partial class AppSessionProcess : IDisposable
{
    private readonly Process process;
    private readonly IntPtr job;
    /// <summary>Ends when everything the process wrote has been read (which is after it and everything holding its output has ended).</summary>
    public Task Drained => drained;
    private readonly Task drained;
    private int closed, abandoned;

    /// <summary>The program as it was found, by its full path with links followed: what the process is expected to be running.</summary>
    public string Executable { get; }
    public IReadOnlyList<string> Arguments { get; }
    public int Pid { get; }
    /// <summary>When the system says it was started, in UTC.</summary>
    public DateTime StartedAt { get; }
    /// <summary>An <see cref="AppProcessGroup"/>.</summary>
    public string Group { get; }
    public AppSessionOutput Output { get; }
    public AppSessionOutput Error { get; }
    /// <summary>Ends when the process does.</summary>
    public Task Exited { get; }

    private AppSessionProcess(Process process, IntPtr job, string executable, IReadOnlyList<string> arguments, string group, int keepHead, int keepTail, bool redirected = true)
    {
        (this.process, this.job, Executable, Arguments, Group) = (process, job, executable, arguments, group);
        (Pid, StartedAt) = (process.Id, process.StartTime.ToUniversalTime());
        (Output, Error) = (new AppSessionOutput(keepHead, keepTail), new AppSessionOutput(keepHead, keepTail));
        drained = redirected ? Task.WhenAll(Drain(process.StandardOutput, Output), Drain(process.StandardError, Error)) : Task.CompletedTask;
        Exited = process.WaitForExitAsync();
    }

    /// <summary>Reads what the process writes for as long as it writes, a piece at a time: the process is never held up, and nothing is kept beyond the limits.</summary>
    private static async Task Drain(StreamReader from, AppSessionOutput into)
    {
        var buffer = new char[4096];
        try
        {
            while (await from.ReadAsync(buffer.AsMemory()).ConfigureAwait(false) is > 0 and var n) into.Add(buffer.AsSpan(0, n));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
    }

    /// <summary>
    /// Starts <paramref name="command"/> (resolved by the trusted profiles: its executable a full path, with the
    /// digest of the contents it was approved or built with) in <paramref name="folder"/> with exactly
    /// <paramref name="environment"/>, as that one file and a list of arguments, in a group of the session's own.
    /// Nothing is looked for along PATH or in the working folder. Null, with why and an
    /// <see cref="AppSessionReason"/>, when the file isn't there, is no longer those contents, or no such group can
    /// be made: then nothing is left running.
    /// </summary>
    /// <remarks>
    /// The file is hashed again here, immediately before it is started, and held open against writing and
    /// replacing from before it is hashed until after the system has started it. On Windows that closes the gap
    /// between looking and starting: nobody can change or replace a file held so. On macOS and Linux no such hold
    /// exists (another process may still replace the file under its name in that moment), so there the gap is only
    /// made as short as it can be, and the process's own program is looked at again once it runs
    /// (<see cref="Look"/>).
    /// </remarks>
    /// <param name="started">Told what the process is started with, as it is handed to the system (a test asks).</param>
    /// <param name="desktop">A private Windows desktop for a GUI application, never for build commands.</param>
    /// <param name="build">Keep the Unix group leader alive through the builder's exit so it can stop leftover children in its own group.</param>
    public static AppSessionProcess? Start(AppCommand command, string folder, IReadOnlyDictionary<string, string> environment, int keepHead, int keepTail, out string? problem, out string? reason,
        Action<IReadOnlyDictionary<string, string>>? started = null, AppPrivateDesktop? desktop = null, bool build = false)
    {
        (problem, reason) = (null, null);
        var found = command.Executable;
        if (!Path.IsPathFullyQualified(found) || !File.Exists(found))
        {
            (problem, reason) = ($"\"{found}\" is not a program on this computer by its full path, or is no longer there.", AppSessionReason.ExecutableMissing);
            return null;
        }
        var program = AppProcessIdentity.Program(found);
        var psi = new ProcessStartInfo
        {
            WorkingDirectory = folder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        if (OperatingSystem.IsWindows()) psi.FileName = found;
        else
        {
            if (AppSessionNative.GroupLauncher() is not { } launcher)
            {
                (problem, reason) = ("Neither setsid nor perl is installed here, so the application can't be started in a process group of its own, and nothing could say afterwards which processes were its. Install util-linux (setsid) or perl.", AppSessionReason.NoProcessGroup);
                return null;
            }
            psi.FileName = launcher.Executable;
            foreach (var a in launcher.Before) psi.ArgumentList.Add(a);
            if (build)
            {
                // setsid (or the Perl equivalent) starts this supervisor in a new session. Its own group
                // cannot have been recycled. Signal group 0 from inside it, before the leader exits. Never
                // interpolate a program or argument into the script, and leave the builder's signals alone.
                psi.ArgumentList.Add("/bin/sh");
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add(""" "$@"; result=$?; trap '' TERM; kill -TERM 0 || exit 125; exit "$result" """);
                psi.ArgumentList.Add("llamatree-build");
            }
            psi.ArgumentList.Add(found);
        }
        foreach (var a in command.Arguments) psi.ArgumentList.Add(a);
        CheckRunner.Start(psi, environment);
        started?.Invoke(psi.Environment.ToDictionary(v => v.Key, v => v.Value ?? "", OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal));

        var process = new Process { StartInfo = psi };
        try
        {
            // Held open so that it can be read and run and not written or replaced, hashed, and started while it is still held.
            using var held = new FileStream(found, FileMode.Open, FileAccess.Read, FileShare.Read);
            var now = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(held));
            if (command.Digest == null || now != command.Digest)
            {
                process.Dispose();
                (problem, reason) = ($"{found} is not the file that was resolved to be started: its contents are other than they were a moment ago{(command.Digest == null ? " (no digest came with it)" : "")}. Nothing was started.", AppSessionReason.ExecutableChanged);
                return null;
            }
            if (desktop != null)
            {
                process.Dispose();
                return LaunchWindow(desktop, psi, program, command.Arguments, keepHead, keepTail);
            }
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            process.Dispose();
            (problem, reason) = ($"\"{found}\" couldn't be started: {ex.Message}", AppSessionReason.ExecutableMissing);
            return null;
        }
        var job = IntPtr.Zero;
        if (OperatingSystem.IsWindows())
        {
            job = AppSessionNative.NewJob();
            if (job == IntPtr.Zero || !Terminal.Native.AssignProcessToJobObject(job, process.Handle))
            {
                // Without the job nothing says which processes are the session's: the one just started here is ended, by the handle it was started with, and nothing is run.
                try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
                if (job != IntPtr.Zero) Terminal.Native.CloseHandle(job);
                process.Dispose();
                (problem, reason) = ("The application couldn't be put in a job of its own, so nothing could say afterwards which processes were its. It was ended at once and nothing was run.", AppSessionReason.NoProcessGroup);
                return null;
            }
        }
        return new AppSessionProcess(process, job, program, command.Arguments, OperatingSystem.IsWindows() ? AppProcessGroup.Job : AppProcessGroup.ProcessGroup, keepHead, keepTail);
    }

    public bool HasExited { get { try { return process.HasExited; } catch (InvalidOperationException) { return true; } } }

    /// <summary>How it ended; null while it runs.</summary>
    public int? ExitCode { get { try { return exit ??= process.HasExited ? process.ExitCode : null; } catch (InvalidOperationException) { return exit; } } }
    private int? exit;

    /// <summary>
    /// The process as the system has it now, when it is still the one that was started: the same number, the same
    /// start, and running the program that was asked for. Null when it has ended or is something else.
    /// </summary>
    public AppProcessIdentity? Look()
    {
        if (AppProcessIdentity.Of(process) is not { } now) return null;
        return new AppProcessIdentity(Pid, StartedAt, Executable).Same(now) ? now : null;
    }

    /// <summary>Every process of the group now; null when the system wouldn't say.</summary>
    public int[]? Members() => Volatile.Read(ref closed) != 0 ? [] : OperatingSystem.IsWindows() ? AppSessionNative.JobMembers(job) : AppSessionNative.GroupMembers(Pid);

    /// <summary>Whether <paramref name="pid"/> is a process of this group now: the one started, or one it started.</summary>
    public bool Owns(int pid)
    {
        if (Volatile.Read(ref closed) != 0) return false;
        if (OperatingSystem.IsWindows()) return AppSessionNative.JobMembers(job)?.Contains(pid) == true;
        // A group of its own only once the launcher has made it: until then the process is still in LlamaTree's, and nothing is said to be its.
        return AppSessionNative.GroupOf(Pid) == Pid && AppSessionNative.GroupOf(pid) == Pid;
    }

    /// <summary>Give a supervised helper its one request through the private pipe, after group assignment.</summary>
    public async Task SendAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        await process.StandardInput.BaseStream.WriteAsync(bytes, ct).ConfigureAwait(false);
        Ask();
    }

    /// <summary>Ends the process's input, which a program started to be stopped this way takes as being asked to stop. Nothing else is done.</summary>
    public void Ask()
    {
        try { process.StandardInput.Close(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { }
    }

    private async Task<bool> GoneAsync(TimeSpan within)
    {
        var until = Stopwatch.StartNew();
        while (true)
        {
            if (HasExited && Members() is { Length: 0 }) return true;
            if (until.Elapsed >= within) return false;
            await Task.Delay(40).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Stops it and everything it started: asked first (<see cref="Ask"/>) and given <paramref name="grace"/>, then
    /// the group is ended as a group and given <paramref name="end"/>. An <see cref="AppCleanup"/>:
    /// <see cref="AppCleanup.Complete"/> only when the process is seen to have ended and the group is seen to be
    /// empty; <see cref="AppCleanup.Uncertain"/> when the system wouldn't list the group, or what is left can no
    /// longer be said to be this session's; <see cref="AppCleanup.Failed"/> when something of it is known to be there still.
    /// </summary>
    public async Task<string> StopAsync(TimeSpan grace, TimeSpan end)
    {
        if (Volatile.Read(ref abandoned) != 0) return AppCleanup.Uncertain;
        if (Volatile.Read(ref closed) != 0) return AppCleanup.Complete;
        Ask();
        if (!await GoneAsync(grace).ConfigureAwait(false))
        {
            if (OperatingSystem.IsWindows()) Terminal.Native.TerminateJobObject(job, 1);   // exactly the job's processes
            else if (!HasExited && AppSessionNative.GroupOf(Pid) == Pid)
            {
                // The leader is still the process started here, so the group is this session's: asked to end, then ended.
                AppSessionNative.SignalGroup(Pid, AppSessionNative.SigTerm);
                if (!await GoneAsync(TimeSpan.FromMilliseconds(Math.Min(2000, end.TotalMilliseconds / 2))).ConfigureAwait(false)) AppSessionNative.SignalGroup(Pid, AppSessionNative.SigKill);
            }
            else if (!HasExited)
            {
                // Never got a group of its own: only the one process started here is ended, by the handle it was started with.
                try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            }
            // Else the leader has gone and others remain in its group: whose they are can't be said for certain, and nothing is sent to them.
            await GoneAsync(end).ConfigureAwait(false);
        }
        if (!HasExited) return AppCleanup.Failed;
        return Members() switch { null => AppCleanup.Uncertain, { Length: 0 } => AppCleanup.Complete, _ => OperatingSystem.IsWindows() ? AppCleanup.Failed : AppCleanup.Uncertain };
    }

    /// <summary>
    /// Lets go of the process without stopping it, as a host that ended without closing anything would have: for a
    /// test of what the next start finds. The job's handle is kept open, so its processes go on.
    /// </summary>
    internal void Abandon() => Volatile.Write(ref abandoned, 1);

    /// <summary>Closes what is held. On Windows that closes the job, which ends whatever of it is still there.</summary>
    public void Dispose()
    {
        if (Volatile.Read(ref abandoned) != 0 || Interlocked.Exchange(ref closed, 1) != 0) return;
        _ = ExitCode;   // kept, for whoever asks after this
        if (job != IntPtr.Zero) Terminal.Native.CloseHandle(job);
        process.Dispose();
        _ = drained;
    }
}
