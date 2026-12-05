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
