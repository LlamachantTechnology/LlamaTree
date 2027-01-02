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
/// One thing the system may refuse: to take this process through a junction or link at all. Windows does so for a
/// process that asked to be kept from redirections it has no reason to trust (a junction made by an account with
/// fewer rights than the process has: "the path cannot be traversed because it contains an untrusted mount
/// point"). Nothing can then be opened by that spelling, by this or by anything else in the process, so it has no
/// final name and comes to no journal (<see cref="NotFollowed"/>, <see cref="Identity"/>); the folder is given by a
/// name with no such junction in it.
/// Whether two names differ only by the case of their letters: on Windows they are taken as one. Elsewhere each part
/// of a folder's name is given as its own folder lists it (<see cref="Listed"/>), so that on a volume that does not
/// tell capitals apart (macOS by default) two spellings of one folder come to the one name the volume has for it,
/// and on a volume that does, two folders stay two. What is not undone is another way of composing the same letters
/// (an accent written as one character or as two), which such a volume may also take as one.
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
    /// Whether the system refuses to take this process through a junction or link on the way to <paramref name="path"/>
    /// (Windows: an untrusted mount point). Told apart from "no final name just now" so that the person is told what
    /// to do about it: reach the folder by its own name.
    /// </summary>
    internal static bool NotFollowed(string path)
    {
        if (!OperatingSystem.IsWindows()) return false;
        const uint shareAll = 7, openExisting = 3, backupSemantics = 0x02000000;
        const int untrustedMountPoint = 448;
        try
        {
            using var handle = CreateFile(path, 0, shareAll, IntPtr.Zero, openExisting, backupSemantics, IntPtr.Zero);
            return handle.IsInvalid && Marshal.GetLastPInvokeError() == untrustedMountPoint;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
    }

    private const string NotThrough = "The folder is reached through a junction or link that Windows does not let this program go through (an untrusted mount point: one made by an account with fewer rights than the program runs with). Give the folder by its own name, without the junction.";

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

    private enum Thing { Absent, Folder, File, Unknown }

    /// <summary>What is at <paramref name="path"/>, told apart from "that can't be told now": only a plain "not there" from the system is absence.</summary>
    private static Thing At(string path)
    {
        try { return File.GetAttributes(path).HasFlag(FileAttributes.Directory) ? Thing.Folder : Thing.File; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return Directory.Exists(Path.GetDirectoryName(path)) ? Thing.Absent : Thing.Unknown; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return Thing.Unknown; }
    }

    /// <summary>
    /// <paramref name="path"/> with each of its parts spelled as the folder above it lists it, where that folder has
    /// no entry spelled as given and exactly one that differs only by the case of its letters: the file system's own
    /// answer for a name it found without telling capitals apart. A part that is listed as given, that is not
    /// there, or whose folder can't be listed stays as given.
    /// </summary>
    internal static string Listed(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var root = Path.GetPathRoot(full) ?? "";
        var at = root;
        foreach (var part in full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part;
            try
            {
                string? other = null;
                var (exact, others) = (false, 0);
                foreach (var entry in Directory.EnumerateFileSystemEntries(at.Length == 0 ? "." : at))
                {
                    var listed = Path.GetFileName(entry);
                    if (string.Equals(listed, part, StringComparison.Ordinal)) { exact = true; break; }
                    if (string.Equals(listed, part, StringComparison.OrdinalIgnoreCase)) (other, others) = (listed, others + 1);
                }
                if (!exact && others == 1) name = other!;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            at = at.Length == 0 ? name : Path.Combine(at, name);
        }
        return at.Length == 0 ? full : at;
    }

    /// <summary>The final name of a folder that is there; null when the system won't give one.</summary>
    private static string? Surely(string folder)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return Asked(folder) is { } final ? Path.TrimEndingDirectorySeparator(final) : null;
            return Path.TrimEndingDirectorySeparator(Listed(OriginPaths.Real(folder, links: true)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    private static string? FirstLine(string file)
    {
        try { return File.ReadLines(file).FirstOrDefault() ?? ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Where the Git folder at <paramref name="own"/> says its working folder is (core.worktree in its config), as a
    /// full path; null when it says nothing of the kind or its config can't be read. That is Git's own note pointing
    /// back at a checkout whose ".git" is a file and which is no worktree: one made with a separate Git folder, and a
    /// submodule's.
    /// </summary>
    private static string? WorkTreeOf(string own)
    {
        try
        {
            var core = false;
            foreach (var raw in File.ReadLines(Path.Combine(own, "config")))
            {
                var line = raw.Trim();
                if (line.StartsWith('[')) { core = line.StartsWith("[core]", StringComparison.OrdinalIgnoreCase); continue; }
                if (!core || line.IndexOf('=') is not (> 0 and var eq) || !line[..eq].Trim().Equals("worktree", StringComparison.OrdinalIgnoreCase)) continue;
                var value = line[(eq + 1)..].Trim();
                if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1].Replace("\\\\", "\\").Replace("\\\"", "\"");
                return value.Length == 0 ? null : Path.GetFullPath(value, own);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }

    /// <summary>Whether the Git folder at <paramref name="own"/>, which is no worktree's, says that the checkout at <paramref name="at"/> (a final name) is its working folder.</summary>
    private static bool PointsBack(string own, string at) =>
        WorkTreeOf(own) is { } tree && At(tree) == Thing.Folder && Surely(tree) is { } named
        && string.Equals(named, at, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// What a repository is known by: the final name of the folder Git keeps it in, which all its worktrees share;
    /// for a folder in no checkout, the folder's own final name. Null, with why, whenever that can't be told for
    /// certain now: the folder isn't there or can't be reached, the system gives no final name, or one of Git's own
    /// files on the way can't be read, says nothing, or names a folder that isn't there (a worktree that was pruned,
    /// a path written by a Git that names folders another way). Nothing is guessed: a guess would be another name
    /// for the same repository.
    /// </summary>
    /// <remarks>
    /// A worktree is taken to be of a repository only when Git's own link holds both ways: the worktree's ".git"
    /// file names a folder under the repository's "worktrees", and that folder's "gitdir" file names this very
    /// worktree's ".git" back. A ".git" file is in the worktree, where whatever works there can rewrite it; the note
    /// that points back is in the repository's own folder, where it can't. A link that holds one way only says
    /// nothing, and there is then no identity to go by. The same goes for a checkout whose ".git" is a file and that
    /// is no worktree (a separate Git folder, a submodule): the Git folder it names has to say, in its own config,
    /// that this folder is its working folder (core.worktree). A ".git" file that merely names some repository's
    /// Git folder makes the folder nothing of that repository's. What this cannot tell is a folder made to look like a
    /// repository of its own (a ".git" folder made inside a checkout, a ".git" file changed into one): that comes to
    /// another identity, not to none, which is why the host gives the main checkout it knows
    /// (<see cref="EngineeringJournal.ProjectKey"/>, <see cref="MainCheckout"/>).
    /// </remarks>
    public static string? Identity(string folder, out string? why)
    {
        why = null;
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { why = "The repository's folder is not a path."; return null; }
        if (At(full) != Thing.Folder) { why = "The repository's folder is not there, or can't be reached now."; return null; }
        if (Surely(full) is not { } start) { why = NotFollowed(full) ? NotThrough : "The system gives no final name for the repository's folder now."; return null; }
        for (var at = start; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
        {
            var git = Path.Combine(at, ".git");
            switch (At(git))
            {
                case Thing.Absent: continue;
                case Thing.Unknown: why = "Whether a folder above the repository's is a checkout can't be told now."; return null;
                case Thing.Folder: return Surely(git) ?? No(out why, "The system gives no final name for the repository's Git folder now.");
            }
            // A worktree or a submodule: a file that says where its own folder is; a worktree's says in turn where the shared one is.
            if (FirstLine(git) is not { } line) return No(out why, "The checkout's .git file can't be read now.");
            if (!line.StartsWith("gitdir:", StringComparison.Ordinal) || line["gitdir:".Length..].Trim() is not { Length: > 0 } named) return No(out why, "The checkout's .git file doesn't say where its Git folder is.");
            string own;
            try { own = Path.GetFullPath(named, at); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return No(out why, "The checkout's .git file names something that is not a path here."); }
            if (At(own) != Thing.Folder) return No(out why, "The Git folder the checkout's .git file names is not there (a worktree that was removed, or a path written on another system), or can't be reached now.");
            var shared = Path.Combine(own, "commondir");
            var common = own;
            switch (At(shared))
            {
                case Thing.Absent: break;
                case Thing.File:
                    if (FirstLine(shared) is not { } said) return No(out why, "The worktree's commondir file can't be read now.");
                    if (said.Trim().Length == 0) return No(out why, "The worktree's commondir file says nothing.");
                    try { common = Path.GetFullPath(said.Trim(), own); }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return No(out why, "The worktree's commondir file names something that is not a path here."); }
                    if (At(common) != Thing.Folder) return No(out why, "The folder the worktree's commondir file names is not there, or can't be reached now.");
                    break;
                default: return No(out why, "The worktree's commondir can't be read now.");
            }
            if (Surely(common) is not { } repository) return No(out why, "The system gives no final name for the repository's Git folder now.");
            // No worktree: a Git folder kept apart from its checkout, which has to name this checkout back.
            if (ReferenceEquals(common, own))
                return PointsBack(own, at) ? repository : No(out why, "The checkout's .git file names a Git folder that does not name this folder back as its working folder: it is not shown to be a checkout of that repository.");
            // A worktree: the repository's own note of it has to name this very worktree back, and to lie where Git keeps such notes.
            var same = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (Surely(own) is not { } admin || !string.Equals(Path.GetDirectoryName(admin), Path.Combine(repository, "worktrees"), same))
                return No(out why, "The folder the checkout's .git file names is not one of the repository's notes of its worktrees, so this folder is not shown to be a worktree of it.");
            var back = Path.Combine(own, "gitdir");
            if (At(back) != Thing.File || FirstLine(back) is not { } points || points.Trim().Length == 0) return No(out why, "The repository has no note that names this worktree back (its gitdir file), or it can't be read now.");
            string theirs;
            try { theirs = Path.GetFullPath(points.Trim(), own); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return No(out why, "The repository's note of this worktree names something that is not a path here."); }
            if (!string.Equals(Path.GetFileName(theirs), ".git", same) || Path.GetDirectoryName(theirs) is not { Length: > 0 } tree || At(tree) != Thing.Folder || Surely(tree) is not { } named2
                || !string.Equals(named2, at, same))
                return No(out why, "The repository's note of this worktree names another folder: Git's link does not hold both ways, so this folder is not shown to be a worktree of it.");
            return repository;
        }
        return start;

        static string? No(out string? why, string said)
        {
            why = said;
            return null;
        }
    }

    /// <summary>
    /// What the repository whose main checkout is <paramref name="folder"/> is known by: the final name of the Git
    /// folder at the top of that very folder. Null, with why, when the folder has none of its own (it is a worktree,
    /// a folder inside a checkout, or no checkout), or that can't be told now. For the folder the host itself knows
    /// as the repository's main checkout, never one that work under test names.
    /// </summary>
    public static string? MainCheckout(string folder, out string? why)
    {
        why = null;
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { why = "The main checkout's folder is not a path."; return null; }
        if (At(full) != Thing.Folder || Surely(full) is not { } top) { why = NotFollowed(full) ? NotThrough : "The main checkout's folder is not there, or can't be reached now."; return null; }
        var git = Path.Combine(top, ".git");
        if (At(git) == Thing.File)
        {
            // A main checkout whose Git folder is kept elsewhere (a separate Git folder, a submodule's checkout): followed as carefully as a worktree's.
            if (FirstLine(git) is not { } line || !line.StartsWith("gitdir:", StringComparison.Ordinal) || line["gitdir:".Length..].Trim() is not { Length: > 0 } named)
            { why = "The .git file at the top of the folder given as the main checkout doesn't say where its Git folder is, or can't be read now."; return null; }
            string own;
            try { own = Path.GetFullPath(named, top); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { why = "The main checkout's .git file names something that is not a path here."; return null; }
            if (At(own) != Thing.Folder) { why = "The Git folder the main checkout's .git file names is not there, or can't be reached now."; return null; }
            if (At(Path.Combine(own, "commondir")) != Thing.Absent) { why = "The folder given as the repository's main checkout is a worktree of it, not its main checkout."; return null; }
            if (!PointsBack(own, top)) { why = "The Git folder the main checkout's .git file names does not name that folder back as its working folder."; return null; }
            if (Surely(own) is { } apart) return apart;
            why = "The system gives no final name for the repository's Git folder now.";
            return null;
        }
        if (At(git) != Thing.Folder) { why = "The folder given as the repository's main checkout has no Git folder of its own at its top."; return null; }
        if (Surely(git) is { } final) return final;
        why = "The system gives no final name for the repository's Git folder now.";
        return null;
    }

    /// <summary>
    /// Every folder the repository <paramref name="folder"/> belongs to is checked out in: its main checkout and each
    /// worktree Git has noted for it, by their final names. Read from the files Git keeps. Empty for a folder in no
    /// checkout; a worktree whose note can't be read is left out.
    /// </summary>
    public static IReadOnlyList<string> WorkTrees(string folder)
    {
        if (Repository(folder) is not { } found) return [];
        var all = new List<string> { found.WorkTree };
        try
        {
            if (string.Equals(Path.GetFileName(found.CommonDir), ".git", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                && Path.GetDirectoryName(found.CommonDir) is { Length: > 0 } main)
                all.Add(main);
            var noted = Path.Combine(found.CommonDir, "worktrees");
            if (Directory.Exists(noted))
                foreach (var admin in Directory.GetDirectories(noted))
                {
                    // Each says where its checkout's .git file is.
                    var note = Path.Combine(admin, "gitdir");
                    if (!File.Exists(note) || FirstLine(note) is not { Length: > 0 } line) continue;
                    try
                    {
                        if (Path.GetDirectoryName(Path.GetFullPath(line.Trim(), admin)) is { Length: > 0 } tree) all.Add(Final(tree));
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return [.. all.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)];
    }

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
