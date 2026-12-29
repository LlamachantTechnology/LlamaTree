namespace LlamaTree.Teams;

/// <summary>The files that differ between two commits, from the repository's top folder, with forward slashes.</summary>
/// <param name="Root">The repository's top folder.</param>
/// <param name="Prefix">The asked folder's place in it: "" at the top, else "src/app/".</param>
internal sealed record TeamChanged(string Root, string Prefix, IReadOnlyList<string> Files);

/// <summary>
/// Which changes a team's reviewers are given when that's only its own: the files the lead and the collaborators say
/// they changed. Several sessions can work in one folder, and nothing on disk tells whose a change is.
/// </summary>
/// <param name="Baseline">Where the task's changes are measured from; null when that isn't known yet.</param>
/// <param name="Files">Files or folders as they were named: absolute, or from the lead's folder or the repository's top.</param>
/// <param name="LeftOut">Those taken out again, although a folder in <paramref name="Files"/> may hold them.</param>
internal sealed record TeamScope(string? Baseline, IReadOnlyList<string> Files, IReadOnlyList<string> LeftOut)
{
    public const int MaxFiles = 2000, MaxName = 1000;

    private static readonly StringComparison Compare =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>The team's, or null when its reviewers are given everything.</summary>
    public static TeamScope? Of(Team t) => t.OwnChanges ? new TeamScope(t.Baseline, [.. t.Files], [.. t.LeftOut]) : null;

    /// <summary>
    /// The changed files that are the team's, the others, and the names that fit no changed file (misspelt, not changed
    /// after all, or ignored by Git).
    /// </summary>
    public (List<string> Mine, List<string> Others, List<string> Missing) Split(TeamChanged changed, string folder)
    {
        var mine = new HashSet<string>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var name in Files)
        {
            var found = Matches(name, changed, folder);
            if (found.Count == 0) missing.Add(name);
            else mine.UnionWith(found);
        }
        foreach (var name in LeftOut) mine.ExceptWith(Matches(name, changed, folder));
        return (changed.Files.Where(mine.Contains).ToList(), changed.Files.Where(f => !mine.Contains(f)).ToList(), missing);
    }

    /// <summary>The changed files <paramref name="name"/> stands for: that file, or everything in that folder.</summary>
    private static List<string> Matches(string name, TeamChanged changed, string folder)
    {
        List<string> At(string? path) => path == null ? [] : changed.Files.Where(f => f.Equals(path, Compare) || f.StartsWith(path + "/", Compare)).ToList();
        var n = Slashes(name);
        if (Path.IsPathRooted(name)) return At(Under(n, folder) is { } inside ? Tidy(changed.Prefix + inside) : Under(n, changed.Root) is { } fromTop ? Tidy(fromTop) : null);
        // From the lead's folder; else from the repository's top, which is how Git lists them.
        var here = At(Tidy(changed.Prefix + n));
        return here.Count > 0 || changed.Prefix.Length == 0 ? here : At(Tidy(n));
    }

    private static string Slashes(string path) => OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path;

    private static string? Under(string path, string folder)
    {
        var top = Slashes(folder).TrimEnd('/') + "/";
        return path.StartsWith(top, Compare) ? path[top.Length..] : null;
    }

    /// <summary>Without "." and ".."; null for one that leads out of the repository, or is the whole of it.</summary>
    private static string? Tidy(string path)
    {
        var parts = new List<string>();
        foreach (var p in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (p == ".") continue;
            if (p != "..") parts.Add(p);
            else if (parts.Count == 0) return null;
            else parts.RemoveAt(parts.Count - 1);
        }
        return parts.Count == 0 ? null : string.Join('/', parts);
    }
}
