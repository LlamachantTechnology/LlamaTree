using System.Diagnostics;
using System.Runtime.InteropServices;
using LlamaTree.Terminal;

namespace LlamaTree.Updates;

/// <summary>
/// macOS updates. The release's disk image for this Mac (LlamaTree-&lt;version&gt;-macos-&lt;arm64|x64&gt;.dmg) is checked
/// against the signed SHA256SUMS like any update (see <see cref="UpdateService"/>), and then as Gatekeeper would check
/// it, since nothing it downloads is: the image and the app in it must be signed by our Developer ID team and the app
/// notarized by Apple (as tools/install/install.sh checks them). The new LlamaTree.app is copied beside the running one
/// while the app is still open, so a failure can be shown, and the two are swapped once the app and its session host
/// have closed; it then reopens. The copy that was there is only deleted once the new one is in its place (see
/// <see cref="FinishCommands"/>), and one left aside by a swap that was cut short moves itself back when it's opened
/// (see <see cref="RecoverInterruptedSwap"/>).
/// <para>
/// Only a copy that can be replaced updates itself: an app bundle (not a copy run from source) whose folder this user
/// can write to, which also rules out one run straight from its disk image or from App Translocation's read-only copy.
/// </para>
/// </summary>
internal static class MacUpdate
{
    /// <summary>Our Developer ID team (Llamachant Technology Ltd.), as on the certificate the app is signed with.</summary>
    internal const string Team = "N83JJRC3Y5";

    /// <summary>
    /// What our signature must be, in codesign's terms: Apple's designated requirement for a Developer ID application
    /// (Apple's anchor, the Developer ID intermediate and leaf extensions), issued to our team.
    /// </summary>
    internal const string Requirement =
        "anchor apple generic and certificate 1[field.1.2.840.113635.100.6.2.6] exists and " +
        "certificate leaf[field.1.2.840.113635.100.6.1.13] exists and certificate leaf[subject.OU] = \"" + Team + "\"";

    /// <summary>This copy's LlamaTree.app, or null when it isn't running from an app bundle.</summary>
    public static string? Bundle => BundleOf(AppContext.BaseDirectory);

    /// <summary>The app bundle a program folder is in (…/LlamaTree.app/Contents/MacOS), or null.</summary>
    internal static string? BundleOf(string programFolder)
    {
        var macOS = Path.TrimEndingDirectorySeparator(programFolder);
        if (Path.GetFileName(macOS) != "MacOS") return null;
        var contents = Path.GetDirectoryName(macOS);
        if (contents == null || Path.GetFileName(contents) != "Contents") return null;
        var bundle = Path.GetDirectoryName(contents);
        return bundle != null && bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? bundle : null;
    }

    public static InstallKind Detect() =>
        Bundle is { } bundle && Path.GetDirectoryName(bundle) is { } folder && Writable(folder) && Writable(bundle) ? InstallKind.Mac : InstallKind.None;

    /// <summary>
    /// The release's disk image for this Mac: Apple silicon's even when this copy is the Intel build running under
    /// Rosetta, so such a copy moves to the native build.
    /// </summary>
    public static string AssetName(Version version) => $"LlamaTree-{version}-macos-{(AppleSilicon() ? "arm64" : "x64")}.dmg";

    private static bool AppleSilicon()
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64) return true;
        if (!OperatingSystem.IsMacOS()) return false;
        try
        {
            int value = 0;
            var size = (nint)sizeof(int);
            return sysctlbyname("hw.optional.arm64", ref value, ref size, IntPtr.Zero, 0) == 0 && value == 1;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    [DllImport("/usr/lib/libSystem.B.dylib")]
    private static extern int sysctlbyname(string name, ref int oldp, ref nint oldlenp, IntPtr newp, nint newlen);

    /// <summary>
    /// Checks the downloaded disk image, and copies its LlamaTree.app beside the running one (checked again there).
    /// Returns the shell commands that, once <paramref name="processes"/> (the session host and its window) have
    /// exited, swap the new copy in and reopen the app. Throws, saying why, having left the running copy as it was.
    /// </summary>
    public static async Task<string> PrepareAsync(string image, int[] processes, CancellationToken ct = default)
    {
        var app = Bundle ?? throw new InvalidOperationException("This copy of LlamaTree isn't an app bundle, so it can't update itself.");
        var folder = Path.GetDirectoryName(app)!;

        if (!await SignedByUsAsync(image, deep: false, ct))
            throw new InvalidOperationException($"The downloaded disk image isn't signed by {Publisher.Name}'s Developer ID ({Team}), so nothing was installed.");

        var staging = Path.Combine(folder, StagingPrefix + Guid.NewGuid().ToString("N")[..8]);
        var mount = Path.Combine(Path.GetTempPath(), "llamatree-update-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(mount);
        var attached = false;
        try
        {
            await AttachAsync(image, mount, ct);
            attached = true;
            var inImage = Path.Combine(mount, "LlamaTree.app");
            if (!Directory.Exists(inImage)) throw new InvalidOperationException("The downloaded disk image isn't laid out as expected, so nothing was installed.");
            if (!await SignedByUsAsync(inImage, deep: true, ct))
                throw new InvalidOperationException($"The LlamaTree.app in the update isn't signed by {Publisher.Name}'s Developer ID ({Team}), so it wasn't installed.");
            var (accepted, why) = await RunAsync("/usr/sbin/spctl", ["--assess", "--type", "execute", inImage], ct);
            if (!accepted)
                throw new InvalidOperationException($"macOS doesn't accept the LlamaTree.app in the update (it should be notarized by Apple), so it wasn't installed.\n{Tail(why)}");

            Directory.CreateDirectory(staging);
            var copy = Path.Combine(staging, "LlamaTree.app");
            // ditto keeps the signatures, some of which are in extended attributes.
            var (copied, error) = await RunAsync("/usr/bin/ditto", [inImage, copy], ct);
            if (!copied) throw new InvalidOperationException($"The update couldn't be copied beside LlamaTree.\n{Tail(error)}");
            if (!await SignedByUsAsync(copy, deep: true, ct))
                throw new InvalidOperationException("The copied update doesn't check out as the one that was downloaded, so it wasn't installed.");
            var log = UpdateLog;
            try { AppLog.CreateFolder(log.Folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return FinishCommands(app, staging, log.FilePath, processes);
        }
        catch
        {
            try { Directory.Delete(staging, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
        finally
        {
            if (attached) await DetachAsync(mount);
            try { Directory.Delete(mount); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The start of the name of the folder, beside the app, an update is copied into.</summary>
    internal const string StagingPrefix = ".llamatree-update-";

    /// <summary>The folder in that one the app that was there is moved to, under its own name, while the new one takes its place.</summary>
    internal const string Kept = "previous";

    /// <summary>
    /// What the swap says of itself, beside the app's logs (llamatree-update.log), written as they are: it runs after
    /// the app has closed, so there's no one to tell.
    /// </summary>
    private static AppLog UpdateLog => new(AppLog.DefaultFolder, "update");

    /// <summary>
    /// The swap, in POSIX sh: waits for <paramref name="processes"/> to exit (at most <paramref name="tries"/> fifths of
    /// a second: two minutes), moves <paramref name="app"/> aside into <paramref name="staging"/>, moves the copy there
    /// into its place, and opens the app. What it never does is delete the only copy:
    /// <list type="bullet">
    /// <item>still running when the wait is up: nothing is swapped;</item>
    /// <item>the new copy in place: the folder, with the old copy in it, is deleted, and only then;</item>
    /// <item>the new copy can't go in: the old one is moved back, and only the unused new copy is deleted;</item>
    /// <item>the old one can't be moved back either: it stays in the folder, <paramref name="log"/> says where, and it's
    /// opened from there (see <see cref="RecoverInterruptedSwap"/>).</item>
    /// </list>
    /// A hang-up or a request to end is ignored during the swap, so only a kill or the power going can stop it between
    /// the two moves; that leaves the old copy in the folder, as the last case does.
    /// </summary>
    internal static string FinishCommands(string app, string staging, string log, int[] processes, string open = "/usr/bin/open", int tries = 600)
    {
        var q = CommandLineResolver.ShellQuote;
        var running = processes.Length == 0 ? "false" : string.Join(" || ", processes.Select(p => $"kill -0 {p} 2>/dev/null"));
        return $$"""
            app={{q(app)}}
            staging={{q(staging)}}
            log={{q(log)}}
            new="$staging/LlamaTree.app"
            kept="$staging/{{Kept}}"
            old="$kept"/{{q(Path.GetFileName(app))}}
            say() { { printf '%s update %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$1" >> "$log"; } 2>/dev/null; }
            running() { {{running}}; }
            unused() { rm -rf "$new"; rmdir "$kept" "$staging" 2>/dev/null; }
            i=0
            while running && [ $i -lt {{tries}} ]; do sleep 0.2; i=$((i+1)); done
            trap '' HUP INT TERM
            if running; then
                say "WARN LlamaTree was still running, so the update wasn't installed."
                unused
            elif ! { mkdir -p "$kept" && mv "$app" "$old"; }; then
                say "WARN $app couldn't be moved aside, so the update wasn't installed."
                unused
            elif mv "$new" "$app"; then
                rm -rf "$staging"
            elif mv "$old" "$app"; then
                say "WARN The update couldn't be put in place, so the LlamaTree that was there was put back."
                unused
            else
                say "ERROR The update couldn't be put in place, and the LlamaTree that was there couldn't be put back. It is kept at $old: move it back to $app, or open it where it is and it moves itself back."
                app=$old
            fi
            trap - HUP INT TERM
            exec {{q(open)}} "$app"
            """.ReplaceLineEndings("\n");
    }

    /// <summary>
    /// Runs <paramref name="finish"/> (see <see cref="FinishCommands"/>) in a session of its own, so nothing that ends
    /// the app ends it too.
    /// </summary>
    public static void FinishAfterExit(string finish)
    {
        ProcessStartInfo psi;
        if (File.Exists("/usr/bin/perl"))
        {
            // macOS has no setsid command; perl's POSIX::setsid does the same.
            psi = new ProcessStartInfo("/usr/bin/perl");
            foreach (var a in new[] { "-MPOSIX", "-e", "POSIX::setsid(); exec @ARGV", "/bin/sh", "-c", finish }) psi.ArgumentList.Add(a);
        }
        else
        {
            psi = new ProcessStartInfo("/bin/sh");
            foreach (var a in new[] { "-c", finish }) psi.ArgumentList.Add(a);
        }
        psi.UseShellExecute = false;
        Process.Start(psi)?.Dispose();
    }

    /// <summary>
    /// Where an app kept aside by a swap belongs: for &lt;folder&gt;/.llamatree-update-…/previous/&lt;name&gt;.app,
    /// &lt;folder&gt;/&lt;name&gt;.app. Null for an app anywhere else.
    /// </summary>
    internal static string? HomeOf(string bundle)
    {
        bundle = Path.TrimEndingDirectorySeparator(bundle);
        var kept = Path.GetDirectoryName(bundle);
        var staging = Path.GetDirectoryName(kept);
        var folder = Path.GetDirectoryName(staging);
        if (folder == null || Path.GetFileName(kept) != Kept || !Path.GetFileName(staging)!.StartsWith(StagingPrefix, StringComparison.Ordinal)) return null;
        return Path.Combine(folder, Path.GetFileName(bundle));
    }

    /// <summary>After <paramref name="process"/> has exited (at most 30 seconds on), opens <paramref name="app"/>.</summary>
    internal static string ReopenCommands(string app, int process, string open = "/usr/bin/open") =>
        $"i=0; while kill -0 {process} 2>/dev/null && [ $i -lt 150 ]; do sleep 0.2; i=$((i+1)); done; " +
        $"exec {CommandLineResolver.ShellQuote(open)} {CommandLineResolver.ShellQuote(app)}";

    /// <summary>
    /// At the app's start: when this copy is one a swap moved aside and never got back to (the swap was killed between
    /// its two moves, or couldn't move it back) and nothing is where it belongs, moves it back there and opens it from
    /// there. True when it did, and this process should end. When it can't be moved it says so in the update's log and
    /// runs where it is.
    /// </summary>
    public static bool RecoverInterruptedSwap()
    {
        if (Bundle is not { } bundle || HomeOf(bundle) is not { } home || Directory.Exists(home) || File.Exists(home)) return false;
        var log = UpdateLog;
        try { Directory.Move(bundle, home); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write("ERROR", $"An update was cut short, and LlamaTree couldn't be moved back from {bundle} to {home}: {AppLog.Describe(ex)}");
            return false;
        }
        log.Write("WARN", $"An update was cut short: LlamaTree was moved back from {bundle} to {home}.");
        // What's left of the update: the copy that never went in, and the folders, if empty.
        var kept = Path.GetDirectoryName(bundle)!;
        var staging = Path.GetDirectoryName(kept)!;
        var unused = Path.Combine(staging, "LlamaTree.app");
        try
        {
            if (Directory.Exists(unused)) Directory.Delete(unused, true);
            Directory.Delete(kept);
            Directory.Delete(staging);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        FinishAfterExit(ReopenCommands(home, Environment.ProcessId));
        return true;
    }

    /// <summary>Whether <paramref name="path"/> (a disk image, or an app with everything in it) is signed by our team.</summary>
    private static async Task<bool> SignedByUsAsync(string path, bool deep, CancellationToken ct)
    {
        string[] args = deep ? ["--verify", "--deep", "--strict", "-R=" + Requirement, path] : ["--verify", "--strict", "-R=" + Requirement, path];
        return (await RunAsync("/usr/bin/codesign", args, ct)).Ok;
    }

    // macOS 27 has diskutil image attach, and calls hdiutil attach and detach deprecated; older versions have only hdiutil.
    private static async Task<bool> HasDiskutilImageAsync(CancellationToken ct) => (await RunAsync("/usr/sbin/diskutil", ["image", "--help"], ct)).Ok;

    private static async Task AttachAsync(string image, string mount, CancellationToken ct)
    {
        var (ok, error) = await HasDiskutilImageAsync(ct)
            ? await RunAsync("/usr/sbin/diskutil", ["image", "attach", "--readOnly", "--nobrowse", "--mountPoint", mount, image], ct)
            : await RunAsync("/usr/bin/hdiutil", ["attach", image, "-nobrowse", "-readonly", "-noautoopen", "-mountpoint", mount], ct);
        if (!ok) throw new InvalidOperationException($"The downloaded disk image couldn't be opened.\n{Tail(error)}");
    }

    /// <summary>Ejects the image at <paramref name="mount"/>; forcibly when something still has a file open in it.</summary>
    private static async Task DetachAsync(string mount)
    {
        if (await HasDiskutilImageAsync(default))
        {
            // By its whole disk: once unmounted, the mount point no longer names it.
            var (_, info) = await RunAsync("/usr/sbin/diskutil", ["info", mount], default);
            var disk = WholeDisk(info) ?? mount;   // not found: by its mount point, which works while it's mounted
            if ((await RunAsync("/usr/sbin/diskutil", ["eject", disk], default)).Ok) return;
            await RunAsync("/usr/sbin/diskutil", ["unmountDisk", "force", disk], default);
            await RunAsync("/usr/sbin/diskutil", ["eject", disk], default);
        }
        else if (!(await RunAsync("/usr/bin/hdiutil", ["detach", mount, "-quiet"], default)).Ok)
        {
            await RunAsync("/usr/bin/hdiutil", ["detach", mount, "-force", "-quiet"], default);
        }
    }

    /// <summary>The whole disk ("disk5") in what <c>diskutil info</c> says of a volume, or null.</summary>
    internal static string? WholeDisk(string info) =>
        info.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("Part of Whole:", StringComparison.Ordinal))?["Part of Whole:".Length..].Trim()
            is { Length: > 0 } disk ? disk : null;

    /// <summary>Runs a program to the end (at most five minutes): whether it succeeded, and all it printed.</summary>
    private static async Task<(bool Ok, string Output)> RunAsync(string program, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{Path.GetFileName(program)} didn't start.");
        var output = p.StandardOutput.ReadToEndAsync(ct);
        var errors = p.StandardError.ReadToEndAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { }
            return (false, $"{Path.GetFileName(program)} took too long.");
        }
        return (p.ExitCode == 0, ((await output) + (await errors)).Trim());
    }

    /// <summary>The last few lines of a program's output, for a message.</summary>
    private static string Tail(string output) => string.Join('\n', output.Split('\n').TakeLast(6));

    /// <summary>
    /// Whether this user may change what's in <paramref name="folder"/>, by asking the system (access(2)), not by
    /// writing a file to find out: the app bundle is signed, and a stray file in it would break that.
    /// </summary>
    private static bool Writable(string folder)
    {
        try { return access(folder, 2 /* W_OK */) == 0; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    [DllImport("/usr/lib/libSystem.B.dylib", SetLastError = true)]
    private static extern int access(string path, int mode);
}
