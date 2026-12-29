using LlamaTree.Git;

namespace LlamaTree.Teams;

/// <summary>What a team needs of the lead's folder: its changes as a snapshot others can read, and what differs between two.</summary>
internal interface ITeamChanges
{
    /// <summary>
    /// A commit holding <paramref name="directory"/>'s repository exactly as it is now, uncommitted edits and new files
    /// included, or null when the folder isn't in a Git repository (or the snapshot couldn't be made).
    /// </summary>
    Task<string?> SnapshotAsync(string directory);

    /// <summary>The commit <paramref name="directory"/>'s repository is on, or null when it isn't in one or has no commit yet.</summary>
    Task<string?> HeadAsync(string directory);

    /// <summary>The files that differ between two snapshots, a line each ("M src/a.cs", "A notes.txt (new file)"); empty when none do.</summary>
    Task<string> SummaryAsync(string directory, string from, string to);

    /// <summary>The files that differ between two snapshots, or null when that can't be told.</summary>
    Task<TeamChanged?> ChangedAsync(string directory, string from, string to);

    /// <summary>
    /// A snapshot that is <paramref name="from"/> with only <paramref name="files"/> (names from <see cref="ChangedAsync"/>)
    /// as they are in <paramref name="to"/>; <paramref name="from"/> itself for no files, null when it couldn't be made.
    /// </summary>
    Task<string?> OnlyAsync(string directory, string from, string to, IReadOnlyCollection<string> files);
}

/// <summary>
/// Snapshots made with Git, without touching the branch, the index or the working tree: the folder's files are added to
/// a copy of the index and written as a commit nothing refers to, so a reviewer in the same repository can read exactly
/// what the implementer had (<c>git diff base snapshot</c>), whether or not it was committed.
/// </summary>
internal sealed class TeamSnapshots : ITeamChanges
{
    /// <summary>Git's empty tree: what a repository with no commits is compared with.</summary>
    public const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    public const int MaxSummaryLines = 40;

    private static readonly IReadOnlyDictionary<string, string?> Identity = new Dictionary<string, string?>
    {
        ["GIT_AUTHOR_NAME"] = "LlamaTree", ["GIT_AUTHOR_EMAIL"] = "llamatree@localhost",
        ["GIT_COMMITTER_NAME"] = "LlamaTree", ["GIT_COMMITTER_EMAIL"] = "llamatree@localhost",
    };

    public async Task<string?> HeadAsync(string directory)
    {
        if (!Directory.Exists(directory) || await GitService.GetTopLevelAsync(directory) is not { } root) return null;
        var head = await GitService.RunAsync(root, ["rev-parse", "--verify", "-q", "HEAD^{commit}"]);
        return head.Ok && head.Text.Trim() is { Length: >= 40 } sha ? sha : null;
    }

    public async Task<string?> SnapshotAsync(string directory)
    {
        if (!Directory.Exists(directory)) return null;
        var root = await GitService.GetTopLevelAsync(directory);
        if (root == null) return null;
        var head = await GitService.RunAsync(root, ["rev-parse", "--verify", "-q", "HEAD^{commit}"]);
        var parent = head.Ok ? head.Text.Trim() : null;
        var temp = Path.Combine(Path.GetTempPath(), $"llamatree-team-{Guid.NewGuid():N}.index");
        try
        {
            // A copy of the repository's own index, so git already knows which files are unchanged (a new index would
            // have it read every file again), and what's staged counts as part of the work.
            var index = await GitService.RunAsync(root, ["rev-parse", "--git-path", "index"]);
            if (index.Ok && Path.GetFullPath(Path.Combine(root, index.Text.Trim())) is var real && File.Exists(real)) File.Copy(real, temp, true);
            var env = new Dictionary<string, string?>(Identity) { ["GIT_INDEX_FILE"] = temp };
            var add = await GitService.RunAsync(root, ["add", "-A", "--", "."], environment: env, timeout: TimeSpan.FromMinutes(3));
            if (!add.Ok) return null;
            var tree = await GitService.RunAsync(root, ["write-tree"], environment: env);
            if (!tree.Ok) return null;
            // Nothing differs from the last commit: that commit is the snapshot.
            if (parent != null && (await GitService.RunAsync(root, ["rev-parse", "--verify", "-q", parent + "^{tree}"])) is { Ok: true } was && was.Text.Trim() == tree.Text.Trim())
                return parent;
            var args = new List<string> { "commit-tree", "--no-gpg-sign", tree.Text.Trim(), "-m", "LlamaTree team snapshot" };
            if (parent != null) args.AddRange(["-p", parent]);
            var commit = await GitService.RunAsync(root, args, environment: env);
            return commit.Ok && commit.Text.Trim() is { Length: >= 40 } sha ? sha : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            foreach (var f in new[] { temp, temp + ".lock" })
                try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public async Task<TeamChanged?> ChangedAsync(string directory, string from, string to)
    {
        if (await GitService.GetTopLevelAsync(directory) is not { } root) return null;
        var prefix = await GitService.RunAsync(directory, ["rev-parse", "--show-prefix"]);
        if (!prefix.Ok || await DifferingAsync(root, from, to) is not { } entries) return null;
        return new TeamChanged(root, prefix.Text.Trim('\r', '\n'), entries.Select(e => e.Path).ToList());
    }

    public async Task<string?> OnlyAsync(string directory, string from, string to, IReadOnlyCollection<string> files)
    {
        if (files.Count == 0) return from;
        if (await GitService.GetTopLevelAsync(directory) is not { } root || await DifferingAsync(root, from, to) is not { } entries) return null;
        var temp = Path.Combine(Path.GetTempPath(), $"llamatree-team-{Guid.NewGuid():N}.index");
        try
        {
            // The starting point as an index, then the chosen files' entries from the other snapshot, whose contents
            // Git already has. Nothing is read from the folder, so an edit made meanwhile can't get in.
            var env = new Dictionary<string, string?>(Identity) { ["GIT_INDEX_FILE"] = temp };
            if (!(await GitService.RunAsync(root, ["read-tree", from], environment: env)).Ok) return null;
            var wanted = files.ToHashSet(StringComparer.Ordinal);
            // The deleted ones first: a file may have taken the place of a folder, or the other way round.
            var input = string.Concat(entries.Where(e => wanted.Contains(e.Path)).OrderBy(e => e.Mode != "000000").Select(e => $"{(e.Mode == "000000" ? "0" : e.Mode)} {e.Id}\t{e.Path}\0"));
            if (!(await GitService.RunAsync(root, ["update-index", "-z", "--index-info"], input, environment: env)).Ok) return null;
            var tree = await GitService.RunAsync(root, ["write-tree"], environment: env);
            if (!tree.Ok) return null;
            var args = new List<string> { "commit-tree", "--no-gpg-sign", tree.Text.Trim(), "-m", "LlamaTree team snapshot: the team's own changes" };
            if (from != EmptyTree) args.AddRange(["-p", from]);
            var commit = await GitService.RunAsync(root, args, environment: env);
            return commit.Ok && commit.Text.Trim() is { Length: >= 40 } sha ? sha : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        finally
        {
            foreach (var f in new[] { temp, temp + ".lock" })
                try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>What differs between two snapshots, with what each file is in the second (mode 000000: it's gone).</summary>
    private static async Task<List<(string Mode, string Id, string Path)>?> DifferingAsync(string root, string from, string to)
    {
        var diff = await GitService.RunAsync(root, ["diff", "--raw", "-z", "--no-abbrev", "--no-renames", "--no-ext-diff", "--ignore-submodules=none", from, to, "--"]);
        if (!diff.Ok) return null;
        // ":<mode before> <mode after> <id before> <id after> <status>", then the path, each ended by a NUL.
        var parts = diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var entries = new List<(string, string, string)>();
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            var about = parts[i].Split(' ');
            if (about.Length < 5) return null;
            entries.Add((about[1], about[3], parts[i + 1]));
        }
        return entries;
    }

    public async Task<string> SummaryAsync(string directory, string from, string to)
    {
        var root = await GitService.GetTopLevelAsync(directory);
        if (root == null) return "";
        var diff = await GitService.RunAsync(root, ["diff", "--name-status", "--no-renames", from, to, "--"]);
        if (!diff.Ok) return "";
        var lines = diff.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('\t', 2)).Where(p => p.Length == 2)
            .Select(p => p[0] switch
            {
                "A" => $"A {p[1]} (new file)",
                "D" => $"D {p[1]} (deleted)",
                _ => $"{p[0]} {p[1]}",
            }).ToList();
        return lines.Count <= MaxSummaryLines
            ? string.Join('\n', lines)
            : string.Join('\n', lines.Take(MaxSummaryLines)) + $"\n… and {lines.Count - MaxSummaryLines} more files";
    }
}
