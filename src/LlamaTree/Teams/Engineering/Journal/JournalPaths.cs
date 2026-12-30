using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>
/// A folder by the one name it has however it was reached, and the repository a folder belongs to. What the journal
/// and the temporary store compare folders by: everything they promise is promised per file, so two spellings of one
/// folder must come to one file.
/// </summary>
/// <remarks>
/// On Windows the name is asked of the system for the opened folder (GetFinalPathNameByHandle), which follows
/// junctions and links at every level, gives a substituted or mapped drive as what it stands for, and gives every
/// part by its long name. Elsewhere links are followed part by part (<see cref="OriginPaths.Real(string, bool?)"/>).
/// Whether two names differ only by the case of their letters is not asked of the file system: on Windows they are
/// taken as one, elsewhere as two.
/// </remarks>
internal static class JournalPaths
{
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    /// <summary>The name the system has for what is at <paramref name="path"/>, which must be there; null when it can't be opened.</summary>
    private static string? Asked(string path)
    {
        const uint shareAll = 7, openExisting = 3, backupSemantics = 0x02000000;
        using var handle = CreateFile(path, 0, shareAll, IntPtr.Zero, openExisting, backupSemantics, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var buffer = new StringBuilder(1024);
        var n = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (n > buffer.Capacity)
        {
            buffer = new StringBuilder((int)n + 1);
            n = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        }
        if (n == 0 || n > buffer.Capacity) return null;
        var final = buffer.ToString();
        if (final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + final[8..];
        return final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..] : final;
    }

    /// <summary>
    /// <paramref name="path"/> in full, by the one name it has however it was reached. For a path that isn't there
    /// (yet), the nearest folder above it that is there is named so, and the rest is as given.
    /// </summary>
    public static string Final(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!OperatingSystem.IsWindows()) return Path.TrimEndingDirectorySeparator(OriginPaths.Real(full, links: true));
        try
        {
            var rest = new List<string>();
            for (var at = full; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
            {
                if ((Directory.Exists(at) || File.Exists(at)) && Asked(at) is { } final)
                    return Path.TrimEndingDirectorySeparator(rest.Count == 0 ? final : Path.Combine([final, .. Enumerable.Reverse(rest)]));
                rest.Add(Path.GetFileName(at));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        // Not to be opened: as given, without the device prefix, which names the same folder.
        if (full.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + full[8..];
        return full.StartsWith(@"\\?\", StringComparison.Ordinal) || full.StartsWith(@"\\.\", StringComparison.Ordinal) ? full[4..] : full;
    }

    public static IReadOnlyList<string> WorkTrees(string folder) => [];

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or lies in it, both by their final names.</summary>
    public static bool Inside(string path, string folder) => OriginPaths.Inside(Final(path), Final(folder));

    /// <summary>
    /// The folder <paramref name="folder"/> is checked out in (the nearest one at or above it that has a ".git"), and
    /// the repository's own folder, which every worktree of one repository shares (Git's "common dir"). Read from
    /// the files Git keeps, without running Git. Null when the folder is in no checkout.
    /// </summary>
    public static (string WorkTree, string CommonDir)? Repository(string folder)
    {
        try
        {
            for (var at = Final(folder); !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
            {
                var git = Path.Combine(at, ".git");
                if (Directory.Exists(git)) return (at, Final(git));
                if (!File.Exists(git)) continue;
                // A worktree or a submodule: a file that says where its own folder is; a worktree's says in turn where the shared one is.
                var line = File.ReadLines(git).FirstOrDefault() ?? "";
                if (!line.StartsWith("gitdir:", StringComparison.Ordinal)) return (at, Final(git));
                var own = Path.GetFullPath(line["gitdir:".Length..].Trim(), at);
                var shared = Path.Combine(own, "commondir");
                return (at, Final(File.Exists(shared) && File.ReadLines(shared).FirstOrDefault() is { Length: > 0 } common ? Path.GetFullPath(common.Trim(), own) : own));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }
}
