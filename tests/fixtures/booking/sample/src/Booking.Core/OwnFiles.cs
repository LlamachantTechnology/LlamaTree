namespace BookingSample;

/// <summary>
/// A file one of these programs writes because whoever started it asked for one (where the service listens, what the
/// window's controls are called). Such a file is a new one, directly in the folder the program keeps its bookings in:
/// the program writes nowhere else, and never over a file that is there.
/// </summary>
public static class OwnFiles
{
    /// <summary>Why <paramref name="path"/> can't be written, or null.</summary>
    public static string? Refusal(string folder, string path)
    {
        var (full, top) = (Path.GetFullPath(path), Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        var same = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetDirectoryName(full), top, same)) return $"{full} isn't a file in {top}, the folder given with --store.";
        if (Path.GetFileName(full).StartsWith("bookings.", StringComparison.OrdinalIgnoreCase)) return $"{Path.GetFileName(full)} is a name the store keeps its own files under.";
        if (File.Exists(full) || Directory.Exists(full) || new FileInfo(full).LinkTarget != null || File.Exists(full + ".new"))
            return $"{full} is there already, and isn't this program's to write over.";
        return null;
    }

    /// <summary>Writes <paramref name="text"/> to a file that isn't there yet: whole or not at all, and an error if one has appeared since it was looked for.</summary>
    public static void WriteNew(string path, string text)
    {
        var next = path + ".new";
        using (var file = new FileStream(next, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(file))
            writer.Write(text);
        try
        {
            File.Move(next, path, overwrite: false);
        }
        catch (IOException)
        {
            File.Delete(next);
            throw;
        }
    }
}
