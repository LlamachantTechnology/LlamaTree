using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>Who listens on a port of this computer, as far as the system says.</summary>
internal static class AppListener
{
    /// <summary>Every process that listens there is one the session started.</summary>
    public const string Owned = "owned";
    /// <summary>A process the session didn't start listens there (alone, or beside one it did).</summary>
    public const string Foreign = "foreign";
    /// <summary>Nothing listens there.</summary>
    public const string None = "none";
    /// <summary>The system wouldn't say who listens there. Never taken for <see cref="Owned"/>.</summary>
    public const string Unknown = "unknown";
    /// <summary>The application has no listener to ask about (a window).</summary>
    public const string NotApplicable = "notApplicable";
}

/// <summary>What was found of who listens on a port: an <see cref="AppListener"/>, the processes, and for <see cref="AppListener.Unknown"/> why.</summary>
internal sealed record AppListenerSeen(string State, IReadOnlyList<int> Processes, string? Why = null, bool Loopback = true);

/// <summary>
/// What a session asks the system itself: who listens on a port, which processes are in a group, and to end one.
/// Windows' calls were run where this was written; Linux's and macOS's are written from their documentation and
/// have not been run.
/// </summary>
internal static class AppSessionNative
{
    // ---------------------------------------------------------------- who listens

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(byte[]? table, ref int size, bool order, int family, int kind, uint reserved);

    private const int TcpTableOwnerPidListener = 3, Inet = 2, Inet6 = 23;

    private static bool Loopback(IPAddress address) => IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    /// <summary>
    /// The listeners on <paramref name="port"/> in a table of them as Windows hands it over (a count, then a row
    /// each): each with its process, and whether the address it listens on is this computer's own (127.0.0.0/8,
    /// ::1). One that listens on every address (0.0.0.0, ::) or on a network's can be reached from outside.
    /// </summary>
    internal static IReadOnlyList<(int Pid, bool Loopback)> Rows(byte[] table, bool ipv6, int port)
    {
        // MIB_TCPROW_OWNER_PID: state, local address, local port, remote address, remote port, process. MIB_TCP6ROW_OWNER_PID: local address (16), scope, local port, remote…, state, process.
        var (row, addressAt, addressBytes, portAt, pidAt) = ipv6 ? (56, 0, 16, 20, 52) : (24, 4, 4, 8, 20);
        var found = new List<(int, bool)>();
        if (table.Length < 4) return found;
        var count = BitConverter.ToInt32(table, 0);
        for (var i = 0; i < count; i++)
        {
            var at = 4 + i * row;
            if (at + row > table.Length) break;
            // The port is kept as the network sends it: its high byte first, in the low two bytes of the field.
            if ((table[at + portAt] << 8 | table[at + portAt + 1]) != port) continue;
            found.Add((BitConverter.ToInt32(table, at + pidAt), Loopback(new IPAddress(table.AsSpan(at + addressAt, addressBytes)))));
        }
        return found;
    }

    /// <summary>Whether an address as Linux writes it in /proc/net/tcp (hexadecimal, each four bytes as they lie in memory) is this computer's own.</summary>
    internal static bool LoopbackHex(string address)
    {
        if (address.Length is not (8 or 32) || !address.All(char.IsAsciiHexDigit)) return false;
        var bytes = new byte[address.Length / 2];
        for (var word = 0; word < bytes.Length / 4; word++)
        {
            // Each word is printed as a number of this computer's: on the usual (little-endian) one, its bytes back to front.
            var value = uint.Parse(address.AsSpan(word * 8, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var four = BitConverter.GetBytes(value);
            four.CopyTo(bytes, word * 4);
        }
        return Loopback(new IPAddress(bytes));
    }

    /// <summary>Whether a listener's name as lsof writes it ("127.0.0.1:5000", "[::1]:5000", "*:5000") is on this computer's own address.</summary>
    internal static bool LoopbackName(string name)
    {
        var colon = name.LastIndexOf(':');
        if (colon <= 0) return false;
        var host = name[..colon].Trim('[', ']');
        return host == "localhost" || IPAddress.TryParse(host, out var address) && Loopback(address);
    }

    /// <summary>
    /// Who listens on <paramref name="port"/> of this computer (on any address of it), held against the processes
    /// the session started: <paramref name="owns"/> says whether one is among them, and <paramref name="members"/>
    /// lists them. With whether every one of them listens on this computer's own address alone.
    /// </summary>
    public static AppListenerSeen Listener(int port, Func<int, bool> owns, IReadOnlyList<int> members)
    {
        try
        {
            IReadOnlyList<(int Pid, bool Loopback)>? found = OperatingSystem.IsWindows() ? Windows(port) : OperatingSystem.IsLinux() ? Linux(port, members) : Lsof(port);
            if (found == null) return new AppListenerSeen(AppListener.Unknown, [], "The system gave no list of who listens on which port.");
            if (found.Count == 0) return new AppListenerSeen(AppListener.None, []);
            // 0 stands for a listener no process of the session holds (Linux, where only the session's own processes are looked into).
            return new AppListenerSeen(found.All(p => p.Pid != 0 && owns(p.Pid)) ? AppListener.Owned : AppListener.Foreign, [.. found.Select(p => p.Pid).Distinct()], Loopback: found.All(p => p.Loopback));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or FormatException or DllNotFoundException or EntryPointNotFoundException)
        {
            return new AppListenerSeen(AppListener.Unknown, [], $"Who listens on port {port} couldn't be read from the system ({ex.Message.TrimEnd('.')}).");
        }
    }

    /// <summary>Windows: the system's table of listeners with the process each belongs to, for IPv4 and IPv6.</summary>
    private static List<(int Pid, bool Loopback)>? Windows(int port)
    {
        var all = new List<(int, bool)>();
        foreach (var family in new[] { Inet, Inet6 })
        {
            var size = 0;
            GetExtendedTcpTable(null, ref size, false, family, TcpTableOwnerPidListener, 0);
            byte[] table;
            uint error;
            var tries = 0;
            do
            {
                table = new byte[size + 1024];
                size = table.Length;
                error = GetExtendedTcpTable(table, ref size, false, family, TcpTableOwnerPidListener, 0);
            } while (error == 122 /* ERROR_INSUFFICIENT_BUFFER: the table grew meanwhile */ && ++tries < 5);
            if (error != 0) return null;
            all.AddRange(Rows(table, family == Inet6, port));
        }
        return all;
    }

    /// <summary>
    /// Linux: the listening sockets on the port from /proc/net/tcp and tcp6, each by its inode, and which of the
    /// session's processes has that socket open (/proc/PID/fd). A listener none of them holds is given as process 0.
    /// </summary>
    private static List<(int Pid, bool Loopback)>? Linux(int port, IReadOnlyList<int> members)
    {
        var sockets = new List<(string Inode, bool Loopback)>();
        var read = false;
        foreach (var file in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            if (!File.Exists(file)) continue;
            read = true;
            foreach (var line in File.ReadLines(file).Skip(1))
            {
                var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 10 || f[3] != "0A") continue;   // 0A: listening
                var colon = f[1].LastIndexOf(':');
                if (colon >= 0 && int.Parse(f[1][(colon + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture) == port) sockets.Add((f[9], LoopbackHex(f[1][..colon])));
            }
        }
        if (!read) return null;
        var all = new List<(int, bool)>();
        foreach (var (inode, loopback) in sockets)
        {
            var holders = members.Where(pid =>
            {
                try { return Directory.EnumerateFileSystemEntries($"/proc/{pid}/fd").Any(fd => new FileInfo(fd).LinkTarget == $"socket:[{inode}]"); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            }).ToList();
            if (holders.Count == 0) all.Add((0, loopback));
            else all.AddRange(holders.Select(h => (h, loopback)));
        }
        return all;
    }

    /// <summary>macOS and the rest: lsof, where it is installed, asked for the listeners on the port with the address of each. Null where it isn't there or doesn't answer.</summary>
    private static List<(int Pid, bool Loopback)>? Lsof(int port)
    {
        var lsof = new[] { "/usr/sbin/lsof", "/usr/bin/lsof" }.FirstOrDefault(File.Exists);
        if (lsof == null) return null;
        var psi = new ProcessStartInfo(lsof) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-nP", "-iTCP:" + port.ToString(CultureInfo.InvariantCulture), "-sTCP:LISTEN", "-Fpn" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p == null) return null;
        var said = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(5000))
        {
            try { p.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }   // the lsof started just here
            return null;
        }
        // A "p" line names a process, and each "n" line after it one of its listeners. It ends with 1 when it found nothing, having printed nothing.
        var all = new List<(int, bool)>();
        var pid = 0;
        foreach (var line in said.Result.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.StartsWith('p') && int.TryParse(line.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var id)) pid = id;
            else if (line.StartsWith('n') && pid != 0) all.Add((pid, LoopbackName(line[1..])));
        }
        return all;
    }

    // Recovery of a shared runtime (dotnet, node, ...) needs evidence beyond its executable.
    // Ask only for this PID's cwd. The field terminator is NUL, with LF after each record.
    internal static async Task<(string? Path, string? Problem)> MacWorkingDirectoryAsync(int pid)
    {
        if (!OperatingSystem.IsMacOS() || pid <= 1) return (null, "Working directory lookup is unavailable.");
        try
        {
            var lsof = new[] { "/usr/sbin/lsof", "/usr/bin/lsof" }.FirstOrDefault(File.Exists);
            if (lsof == null) return (null, "No accessible system lsof executable.");
            var psi = new ProcessStartInfo(lsof)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            foreach (var a in new[] { "-nP", "-a", "-p", pid.ToString(CultureInfo.InvariantCulture), "-d", "cwd", "-Fpfn0" })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return (null, "Could not start lsof.");
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            async Task<int> ExitCode()
            {
                await p.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                return p.ExitCode;
            }
            try
            {
                // Let the exit and both pipe reads share the deadline. Blocking a worker on
                // WaitAll after exit could discard a complete reply still queued for reading.
                var output = p.StandardOutput.ReadToEndAsync(limit.Token);
                var errors = p.StandardError.ReadToEndAsync(limit.Token);
                return await ReadCwdAsync(pid, ExitCode(), output, errors, limit.Token).ConfigureAwait(false);
            }
            finally
            {
                if (!p.HasExited) p.Kill(); // only the lsof started above
            }
        }
        catch (Win32Exception ex) { return (null, $"Could not run lsof (OS error {ex.NativeErrorCode})."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return (null, $"Could not run lsof ({ex.GetType().Name}).");
        }
    }

    internal static async Task<(string? Path, string? Problem)> ReadCwdAsync(int pid, Task<int> exit,
        Task<string> output, Task<string> errors, CancellationToken deadline)
    {
        try
        {
            await Task.WhenAll(exit, output, errors).WaitAsync(deadline).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            var pending = new List<string>();
            if (!exit.IsCompletedSuccessfully) pending.Add("process");
            if (!output.IsCompletedSuccessfully) pending.Add("stdout");
            if (!errors.IsCompletedSuccessfully) pending.Add("stderr");
            return (null, $"lsof timed out waiting for {(pending.Count == 0 ? "completion" : string.Join(", ", pending))}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            return (null, $"Could not read lsof result ({ex.GetType().Name}).");
        }

        // Report only structural facts. Neither stream is trusted diagnostic text.
        var stderr = errors.Result;
        var detail = stderr.Contains("permission denied", StringComparison.OrdinalIgnoreCase) ? "permission denied" :
            stderr.Contains("operation not permitted", StringComparison.OrdinalIgnoreCase) ? "operation not permitted" :
            $"stderr length {stderr.Length}";
        if (exit.Result != 0) return (null, $"lsof exit code {exit.Result} ({detail}).");
        var result = ParseCwd(pid, output.Result);
        return result.Problem == null ? result : (null, $"lsof {result.Problem} ({detail}).");
    }

    internal static string? ReadWorkingDirectory(int pid, string output) => ParseCwd(pid, output).Path;

    private static (string? Path, string? Problem) ParseCwd(int pid, string output)
    {
        if (output.Length == 0) return (null, "returned empty output");
        if (output.Split('\0') is not [var process, var descriptor, var name, "\n"])
        {
            return (null, $"returned invalid framing (length {output.Length}, NUL {output.Count(c => c == '\0')}, LF {output.Count(c => c == '\n')})");
        }
        if (descriptor != "\nfcwd") return (null, "returned an unexpected descriptor");
        if (process != "p" + pid.ToString(CultureInfo.InvariantCulture)) return (null, "did not confirm the requested PID");
        if (!name.StartsWith("n/", StringComparison.Ordinal)) return (null, "did not return an absolute path");
        var path = name[1..];
        if (path.Any(char.IsControl) || path.Contains('\\') || path.Contains('\uFFFD') || path != path.TrimEnd()
            || path.Split('/').Any(part => part is "." or "..")) return (null, "returned an unsafe path");
        return (path, null);
    }

    /// <summary>Whether nothing listens on <paramref name="port"/> at 127.0.0.1 now: it can be listened on, alone.</summary>
    public static bool Free(int port)
    {
        try
        {
            var probe = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            probe.Start();
            probe.Stop();
            return true;
        }
        catch (SocketException) { return false; }
    }

    // ---------------------------------------------------------------- Windows: a job

    /// <summary>A job whose processes all end when its last handle is closed: so also when LlamaTree itself ends, however it ends. Zero when it couldn't be made.</summary>
    public static IntPtr NewJob()
    {
        var job = Terminal.Native.CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return IntPtr.Zero;
        var info = new Terminal.Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = Terminal.Native.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (Terminal.Native.SetInformationJobObject(job, Terminal.Native.JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<Terminal.Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>())) return job;
        Terminal.Native.CloseHandle(job);
        return IntPtr.Zero;
    }

    /// <summary>The processes in a job now; null when the system wouldn't say.</summary>
    public static int[]? JobMembers(IntPtr job)
    {
        // JOBOBJECT_BASIC_PROCESS_ID_LIST: two counts, then the ids, each the size of a pointer.
        var buffer = new byte[8 + 1024 * IntPtr.Size];
        if (!Terminal.Native.QueryInformationJobObject(job, Terminal.Native.JobObjectBasicProcessIdList, buffer, buffer.Length, out _)) return null;
        var count = Math.Min(BitConverter.ToInt32(buffer, 4), 1024);
        var ids = new int[count];
        for (var i = 0; i < count; i++) ids[i] = (int)(IntPtr.Size == 8 ? BitConverter.ToInt64(buffer, 8 + i * 8) : BitConverter.ToInt32(buffer, 8 + i * 4));
        return ids;
    }

    // ---------------------------------------------------------------- Unix: a process group

    /// <summary>
    /// The system's own library, by whichever of its names is there (glibc's, musl's, the plain one): found once.
    /// Where none is, nothing here throws: a group is then not known, and nothing is signalled.
    /// </summary>
    private static readonly Lazy<(IntPtr Kill, IntPtr GetPgid)> C = new(() =>
    {
        foreach (var name in OperatingSystem.IsMacOS() ? new[] { "/usr/lib/libSystem.B.dylib", "libSystem" } : ["libc", "libc.so.6", "libc.musl-x86_64.so.1", "libc.musl-aarch64.so.1", "libc.so"])
            if (NativeLibrary.TryLoad(name, typeof(AppSessionNative).Assembly, null, out var library) && NativeLibrary.TryGetExport(library, "kill", out var kill) && NativeLibrary.TryGetExport(library, "getpgid", out var getpgid))
                return (kill, getpgid);
        return (IntPtr.Zero, IntPtr.Zero);
    });

    /// <summary>What <see cref="GroupOf"/> answers where the system's library couldn't be found: not known, which is never taken for a group of the session's.</summary>
    public const int GroupUnknown = -2;

    public const int SigTerm = 15, SigKill = 9;

    /// <summary>The group a process is in; -1 when there is no such process, and <see cref="GroupUnknown"/> where that can't be asked.</summary>
    public static unsafe int GroupOf(int pid) => OperatingSystem.IsWindows() || C.Value.GetPgid == IntPtr.Zero ? GroupUnknown : ((delegate* unmanaged<int, int>)C.Value.GetPgid)(pid);

    /// <summary>Sends a signal to every process of the group <paramref name="group"/>, and to nothing else. False when the group has no process left.</summary>
    public static unsafe bool SignalGroup(int group, int signal) => group > 1 && !OperatingSystem.IsWindows() && C.Value.Kill != IntPtr.Zero && ((delegate* unmanaged<int, int, int>)C.Value.Kill)(-group, signal) == 0;

    /// <summary>
    /// The processes in the group <paramref name="group"/> now; null when that can't be listed. Linux: every
    /// process's own line in /proc. Elsewhere: ps, asked for each process and its group.
    /// </summary>
    public static int[]? GroupMembers(int group)
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                var found = new List<int>();
                foreach (var folder in Directory.EnumerateDirectories("/proc"))
                {
                    if (!int.TryParse(Path.GetFileName(folder), NumberStyles.None, CultureInfo.InvariantCulture, out var pid)) continue;
                    string stat;
                    try { stat = File.ReadAllText(Path.Combine(folder, "stat")); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }   // ended meanwhile
                    // "pid (name) state ppid pgrp …": the name may hold anything, so what follows its last bracket is read.
                    var rest = stat[(stat.LastIndexOf(')') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (rest.Length > 2 && rest[0] != "Z" && int.TryParse(rest[2], out var pgrp) && pgrp == group) found.Add(pid);
                }
                return [.. found];
            }
            var ps = new[] { "/bin/ps", "/usr/bin/ps" }.FirstOrDefault(File.Exists);
            if (ps == null) return null;
            var psi = new ProcessStartInfo(ps) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-axo", "pid=,pgid=,stat=" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return null;
            var said = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(5000))
            {
                try { p.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }   // the ps started just here
                return null;
            }
            return [.. said.Result.Split('\n').Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(f => f.Length >= 3 && !f[2].StartsWith('Z') && int.TryParse(f[0], out _) && int.TryParse(f[1], out var g) && g == group).Select(f => int.Parse(f[0], CultureInfo.InvariantCulture))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException) { return null; }
    }

    /// <summary>
    /// What a program is started through on Unix to be in a session and a group of its own, with the arguments that
    /// go before the program's own: setsid where it is installed, else perl doing the same. Each puts the program in
    /// its own place under the same process id, so what is observed of that process is the program. Null where
    /// neither is there: then nothing can be said to be the session's but the one process, and nothing is started.
    /// </summary>
    public static (string Executable, string[] Before)? GroupLauncher()
    {
        if (new[] { "/usr/bin/setsid", "/bin/setsid" }.FirstOrDefault(File.Exists) is { } setsid) return (setsid, []);
        if (new[] { "/usr/bin/perl", "/bin/perl" }.FirstOrDefault(File.Exists) is { } perl)
            return (perl, ["-e", "use POSIX qw(setsid); setsid() or exit 126; exec { $ARGV[0] } @ARGV or exit 127;"]);
        return null;
    }

    // ---------------------------------------------------------------- what kind of thing a name in a folder is

    // Linux: statx, whose answer is laid out the same on every kind of processor (the kind of thing and its marks are 16 bits at byte 28, the owner 32 bits at byte 20).
    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int StatX(int folder, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, byte[] answer);

    // macOS: lstat, with 64-bit file numbers (the only kind on Apple's own processors, and by this name on Intel's). The kind of thing is 16 bits at byte 4, the owner 32 bits at byte 16.
    [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
    private static extern int LStatArm([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte[] answer);

    [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)]
    private static extern int LStatIntel([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte[] answer);

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEUid();

    private const int HereFolder = -100, NotThroughALink = 0x100;

    /// <summary>What the system keeps of <paramref name="path"/> itself (not of what a link there leads to), asked without opening it: the kind of thing (the S_IFMT bits) and who owns it. Null where it won't say.</summary>
    private static (int Kind, uint Owner)? Kept(string path)
    {
        try
        {
            var answer = new byte[512];
            if (OperatingSystem.IsLinux()) return StatX(HereFolder, path, NotThroughALink, 0x1 | 0x8, answer) == 0 ? (BitConverter.ToUInt16(answer, 28) & 0xF000, BitConverter.ToUInt32(answer, 20)) : null;
            if (OperatingSystem.IsMacOS())
                return (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? LStatArm(path, answer) : LStatIntel(path, answer)) == 0 ? (BitConverter.ToUInt16(answer, 4) & 0xF000, BitConverter.ToUInt32(answer, 16)) : null;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { }
        return null;
    }

    /// <summary>
    /// How many names the file at <paramref name="path"/> has (itself, not what a link there leads to): more than one when it is also in another place under another
    /// name (a hard link), where whoever may use that place has the same file. Null where the system won't say. The macOS and Linux side is written from the
    /// documentation, and not run where this was written.
    /// </summary>
    public static long? Names(string path)
    {
        try
        {
            var answer = new byte[512];
            if (OperatingSystem.IsWindows())
            {
                using var file = CreateFileW(Whole(path), ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, AsItIs, IntPtr.Zero);
                return !file.IsInvalid && GetFileInformationByHandleEx(file, StandardInfo, answer, 24) ? BitConverter.ToUInt32(answer, 16) : null;
            }
            if (OperatingSystem.IsLinux()) return StatX(HereFolder, path, NotThroughALink, 0x4, answer) == 0 ? BitConverter.ToUInt32(answer, 16) : null;
            if (OperatingSystem.IsMacOS())
                return (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? LStatArm(path, answer) : LStatIntel(path, answer)) == 0 ? BitConverter.ToUInt16(answer, 6) : null;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { }
        return null;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is owned by another account than the one this runs as, on macOS and Linux; null where the system won't say.
    /// Written from the documentation, and not run where this was written.
    /// </summary>
    public static bool? OwnedByAnother(string path)
    {
        if (OperatingSystem.IsWindows()) return null;
        try { return Kept(path) is { } kept ? kept.Owner != GetEUid() : null; }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return null; }
    }

    /// <summary>
    /// What <paramref name="path"/> is, in words, when the system says it is something that must not be opened as
    /// a file: a pipe with a name (opening one nobody writes to waits for ever), a socket, a device. Null for a
    /// file, and null where the system won't say what it is (a system too old for the question, or one that denies
    /// it): a file is never called something else on a guess, and what is then opened is opened so that it
    /// can't wait (<see cref="OpenFile"/>), which finds a pipe or a device by what was opened. On Windows a folder
    /// holds none of those: a name the system keeps for a device ("NUL.txt", "COM1") is, as a name in a folder,
    /// an ordinary file, and is opened by its whole name, which is never the device. The macOS and Linux part is
    /// written from the documentation, and not run where this was written.
    /// </summary>
    public static string? Special(string path)
    {
        if (OperatingSystem.IsWindows()) return null;
        return Kept(path)?.Kind switch
        {
            0x1000 => "a pipe with a name",
            0xC000 => "a socket",
            0x2000 or 0x6000 => "a device",
            null or 0x8000 => null,
            _ => "something that is not a file",
        };
    }

    /// <summary>
    /// Opens the file at <paramref name="path"/> to read it from its beginning, in a way that can neither wait nor
    /// reach a device. On Windows by its whole name (<see cref="Whole"/>), under which a name the system keeps for
    /// a device is the file in the folder. On macOS and Linux without waiting (O_NONBLOCK), so that a file swapped
    /// for a pipe between the look and the open is opened at once and not waited on; what was opened is then asked
    /// what it is, and anything that can't be read from a place of one's choosing (a pipe, a socket, a terminal)
    /// is refused, with <paramref name="special"/> saying so. Throws as opening a file does.
    /// </summary>
    public static FileStream? OpenFile(string path, out string? special)
    {
        special = null;
        if (OperatingSystem.IsWindows()) return new FileStream(Whole(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        FileStream stream;
        try
        {
            // O_RDONLY | O_NONBLOCK | O_CLOEXEC, as each system numbers them.
            var fd = Open(path, OperatingSystem.IsMacOS() ? 0x0004 | 0x1000000 : 0x800 | 0x80000);
            if (fd < 0) throw new IOException($"{path} couldn't be opened (error {Marshal.GetLastPInvokeError()}).");
            stream = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(fd, ownsHandle: true), FileAccess.Read, 1);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            // No such call here: opened as any file is. What the system said it is was looked at before (Special).
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        }
        if (stream.CanSeek) return stream;
        stream.Dispose();
        special = "something that can't be read as a file is (a pipe, a socket or a device), put there after it was looked at";
        return null;
    }

    /// <summary>
    /// The processes of this computer whose own program file lies under <paramref name="folder"/>, as far as this account is told: on Windows and Linux; nothing
    /// elsewhere. A process whose file it is not told (another account's, the system's) is passed over, and so is one that runs a program from somewhere else on
    /// files of the folder (a runtime given a script): this finds what it finds and proves nothing by finding none.
    /// </summary>
    public static IReadOnlyList<(int Pid, string Image)> RunningFrom(string folder)
    {
        var found = new List<(int, string)>();
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return found;
        var under = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var how = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var process in System.Diagnostics.Process.GetProcesses())
            using (process)
            {
                try
                {
                    string? image = null;
                    if (OperatingSystem.IsWindows())
                    {
                        using var opened = OpenProcess(0x1000, false, process.Id);   // to ask a little of it, and no more
                        var name = new char[1024];
                        var size = name.Length;
                        if (!opened.IsInvalid && QueryFullProcessImageNameW(opened, 0, name, ref size)) image = new string(name, 0, size);
                    }
                    else image = File.ResolveLinkTarget($"/proc/{process.Id}/exe", returnFinalTarget: false)?.FullName;
                    if (image != null && image.StartsWith(under, how)) found.Add((process.Id, image));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or EntryPointNotFoundException or DllNotFoundException) { /* not told */ }
            }
        return found;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(Microsoft.Win32.SafeHandles.SafeProcessHandle process, uint flags, [Out] char[] name, ref int size);

    // ---------------------------------------------------------------- names in full, and removing a name without touching the file's marks

    /// <summary>
    /// <paramref name="path"/> written out in full for Windows's own calls (the "\\?\" form): as long as it likes, and with a name that ends in a dot or a
    /// blank, or that the system keeps for a device, taken as it is written. Elsewhere, and where it is in that form already, the path as it is.
    /// </summary>
    public static string Whole(string path)
    {
        if (!OperatingSystem.IsWindows() || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return path;
        if (path.StartsWith(@"\??\", StringComparison.Ordinal)) return @"\\?\" + path[4..];   // the system's own spelling of the same
        // Written out before the mark: after it the system takes every character as it stands, so a "/" would be part of a name, and "." and ".." would be
        // names. The parts are worked out here and not by the system's own rule for full paths, which also takes dots and blanks off the end of a name.
        if (!Path.IsPathFullyQualified(path)) path = Path.GetFullPath(path);
        path = path.Replace('/', '\\');
        var root = Path.GetPathRoot(path) ?? "";
        var parts = new List<string>();
        foreach (var part in path[root.Length..].Split('\\'))
        {
            if (part is "" or ".") continue;
            if (part != "..") parts.Add(part);
            else if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
        }
        path = root.TrimEnd('\\') + (parts.Count == 0 ? @"\" : @"\" + string.Join('\\', parts));
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstStreamW(string name, int level, byte[] found, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool FindNextStreamW(IntPtr search, byte[] found);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FindClose(IntPtr search);

    /// <summary>
    /// What the file at <paramref name="path"/> keeps under its name beside its contents, on Windows (alternate data streams), by their names; empty when nothing,
    /// and null where the system won't say or has none (other systems, a disk that keeps none).
    /// </summary>
    public static IReadOnlyList<string>? Streams(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var found = new byte[8 + 2 * 296];   // its size, and its name (":name:$DATA")
            var search = FindFirstStreamW(Whole(path), 0, found, 0);
            if (search == new IntPtr(-1)) return null;
            try
            {
                var names = new List<string>();
                do
                {
                    var name = System.Text.Encoding.Unicode.GetString(found, 8, found.Length - 8);
                    name = name[..Math.Max(0, name.IndexOf('\0'))];
                    if (name.Length > 0 && !name.Equals("::$DATA", StringComparison.OrdinalIgnoreCase)) names.Add(name);
                    Array.Clear(found);
                }
                while (FindNextStreamW(search, found));
                return names;
            }
            finally { FindClose(search); }
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return null; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(Microsoft.Win32.SafeHandles.SafeFileHandle file, int kind, byte[] information, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, int kind, byte[] information, uint size);

    private const uint Delete = 0x00010000, ReadAttributes = 0x80, WriteAttributes = 0x100, ShareAll = 7, OpenExisting = 3, AsItIs = 0x02000000 | 0x00200000;   // backup semantics, and a link opened as the link
    private const int BasicInfo = 0, StandardInfo = 1, DispositionInfo = 4, DispositionInfoEx = 21;

    /// <summary>
    /// Removes the name <paramref name="path"/> on Windows though the file is marked read only, without changing
    /// the mark: the mark belongs to the file, which may have another name somewhere else, and that name's file
    /// is to stay exactly as it was. Whether it was removed; false where this Windows or this disk can't do it
    /// (before Windows 10 1809, or not NTFS), and elsewhere.
    /// </summary>
    public static bool RemoveName(string path)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var file = CreateFileW(Whole(path), Delete, ShareAll, IntPtr.Zero, OpenExisting, AsItIs, IntPtr.Zero);
            if (file.IsInvalid) return false;
            return SetFileInformationByHandle(file, DispositionInfoEx, BitConverter.GetBytes(0x1u | 0x2u | 0x10u), 4);   // delete, as POSIX does it, though read only
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return false; }
    }

    /// <summary>
    /// The same where Windows can't remove a read-only name as it is: through one opening of the file, the mark is
    /// taken off, the name is given up, and the mark is put back before the opening is closed, so the file, if it
    /// has another name, is left marked as it was. Between the two the file is without its mark for a moment. Where
    /// the name can't be given up the mark is put back too. Whether the name was removed.
    /// </summary>
    public static bool RemoveNameAndPutMarksBack(string path)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var file = CreateFileW(Whole(path), Delete | ReadAttributes | WriteAttributes, ShareAll, IntPtr.Zero, OpenExisting, AsItIs, IntPtr.Zero);
            if (file.IsInvalid) return false;
            var was = new byte[40];   // FILE_BASIC_INFO: four times, then the marks as 32 bits at byte 32. A time of zero means "as it is".
            if (!GetFileInformationByHandleEx(file, BasicInfo, was, 40)) return false;
            var marks = BitConverter.ToUInt32(was, 32);
            byte[] With(uint attributes)
            {
                var basic = new byte[40];
                BitConverter.GetBytes(attributes == 0 ? 0x80u : attributes).CopyTo(basic, 32);   // none at all is said as "normal"
                return basic;
            }
            if ((marks & 0x1) != 0 && !SetFileInformationByHandle(file, BasicInfo, With(marks & ~0x1u), 40)) return false;
            var removed = SetFileInformationByHandle(file, DispositionInfo, [1], 1);
            if ((marks & 0x1) != 0) SetFileInformationByHandle(file, BasicInfo, With(marks), 40);
            return removed;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return false; }
    }
}
