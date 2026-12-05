using System.Text;
using LlamaTree.Sessions;

namespace LlamaTree.Git;

/// <summary>
/// Suggests a commit message for a repository's changes, like Visual Studio's "Generate commit message": an agent runs
/// headless (<see cref="AgentProfile.HeadlessCommand"/>) with the user's own sign-in. It describes what Commit would
/// take: the staged changes, or everything when nothing is staged.
/// <para>
/// The diff and the new files' text are whatever is in the change (a pull request's file, a vendored README), so they
/// can hold instructions meant for the agent. The writer is the session's own agent when it can change nothing (Claude,
/// Codex, Grok: <see cref="HeadlessAgent.Writers"/>), else the first of those installed. Antigravity and OpenCode keep
/// their tools, so text in a change could have them run commands (security finding N-M1): one writes only when none of
/// the three is installed, and only once the person says yes, each time (<see cref="HeadlessAgent.Choose"/>). Every run
/// is in an empty folder of the app's own (no repository settings or hooks), with no "@" for Claude Code to read a file
/// by, and the message is kept to <see cref="MaxMessageChars"/>.
/// </para>
/// </summary>
internal static partial class CommitMessageService
{
    private const int MaxDiffChars = 60_000;
    private const int MaxNewFileChars = 2_000;

    /// <param name="detail">"short" (one line), "standard" (a line, and brief points only when needed) or "detailed".</param>
    /// <param name="agent">The session's agent, which writes it if it can (see <see cref="Writer"/>).</param>
    /// <param name="allowed">The agent the person said yes to, when one that keeps its tools would write: without it,
    /// <see cref="HeadlessAgent.ConsentNeeded"/> is thrown before anything runs.</param>
    public static async Task<string> SuggestAsync(string dir, string? detail = null, AgentProfile? agent = null, string? allowed = null,
        CancellationToken ct = default)
    {
        detail = NormalizeDetail(detail);
        var choice = Writer(agent, HeadlessAgent.IsInstalled);
        var writer = HeadlessAgent.Allowed(choice, allowed);   // asked before the diff is even read
        var prompt = await BuildPromptAsync(dir, detail) ?? throw new InvalidOperationException("There are no changes to describe.");
        // Not run in the repository: the prompt has the diff, and there the writer would take the repository's own
        // agent settings (.claude/settings.json hooks, AGENTS.md) as the person's.
        var message = Finish(await HeadlessAgent.RunAsync(choice, allowed, prompt, "suggest a message", ct), detail);
        return message.Length > 0 ? message : throw new InvalidOperationException($"{writer.Name} didn't suggest a message. Try again.");
    }

    /// <summary>
    /// Who writes the message for a session: its agent when it's one of <see cref="HeadlessAgent.Writers"/> and installed,
    /// else the first of them installed, else (asking first) one that keeps its tools.
    /// </summary>
    /// <param name="installed">Whether an agent's headless command can be run here.</param>
    internal static HeadlessAgent.Choice Writer(AgentProfile? agent, Func<AgentProfile, bool> installed) =>
        HeadlessAgent.Choose(agent, HeadlessAgent.Writers, installed) ?? throw new InvalidOperationException(
            $"Suggest needs one of {string.Join(", ", HeadlessAgent.Writers.Select(a => $"{a.Name} ({a.Programs[0]})"))}, and none was found on PATH.");

    internal static string NormalizeDetail(string? detail) => detail is "short" or "detailed" ? detail : "standard";

    /// <summary>
    /// The longest message Suggest puts in the commit box. A detailed message is a few hundred characters; far more
    /// isn't one. Codex, read-only, can still read files (and an agent that keeps its tools, when the person lets one
    /// write), and text in a diff can ask it to quote one in its answer: the person reading the message before committing is what stops that,
    /// and a short message is one they can read.
    /// </summary>
    internal const int MaxMessageChars = 2000;

    /// <summary>The answer tidied and kept to <see cref="MaxMessageChars"/>; a short message is its summary line, whatever else came back.</summary>
    internal static string Finish(string answer, string detail)
    {
        var message = Cap(Clean(answer));
        return detail == "short" ? message.Split('\n')[0].Trim() : message;
    }

    /// <summary>At most <see cref="MaxMessageChars"/> of the message: whole lines where that keeps most of it, and "…" to show it was cut.</summary>
    internal static string Cap(string message)
    {
        if (message.Length <= MaxMessageChars) return message;
        var room = MaxMessageChars - 2;   // for the line break and the "…"
        var cut = message.LastIndexOf('\n', room);
        if (cut < room / 2) cut = char.IsHighSurrogate(message[room - 1]) ? room - 1 : room;   // one long line: not through a character
        return message[..cut].TrimEnd() + "\n…";
    }

    /// <summary>The request for the agent, or null when there is nothing to commit.</summary>
    internal static async Task<string?> BuildPromptAsync(string dir, string detail = "standard")
    {
        var status = await GitService.GetStatusAsync(dir);
        if (!status.IsRepo) throw new InvalidOperationException(status.Error ?? "Not a Git repository.");
        var staged = status.Staged.Count > 0;
        var files = staged ? status.Staged : status.Unstaged;
        if (files.Count == 0) return null;

        // With nothing staged the index matches HEAD, so the working tree diff is everything Commit All would take
        // (and works before the first commit, unlike diff HEAD). New files aren't in it; a few lines of each are added.
        var diffArgs = staged
            ? new[] { "diff", "--cached", "--no-ext-diff", "--no-textconv", "--no-color", "-U3", GitService.PlainSubmoduleDiff }
            : ["diff", "--no-ext-diff", "--no-textconv", "--no-color", "-U3", GitService.IgnoreSubmoduleFiles, GitService.PlainSubmoduleDiff];
        var diff = (await GitService.RunAsync(dir, diffArgs, maxOutputBytes: MaxDiffChars * 4)).Text;
        var sb = new StringBuilder(Math.Min(diff.Length, MaxDiffChars));
        Append(sb, diff);
        if (!staged)
        {
            foreach (var f in files.Where(f => f.Untracked))
            {
                if (sb.Length >= MaxDiffChars) break;
                sb.Append("\n--- new file: ").Append(f.Path).Append('\n');
                Append(sb, ReadStart(dir, f.Path));
            }
        }
        var truncated = sb.Length >= MaxDiffChars;

        var log = await GitService.RunAsync(dir, ["log", "-10", "--format=%s"]);
        var recent = log.Ok ? log.Text.Trim() : "";

        var p = new StringBuilder();
        p.AppendLine("Write a git commit message for the changes below.");
        p.AppendLine();
        p.AppendLine("Rules:");
        p.AppendLine("- Reply with the commit message only: no preamble, no quotes, no code fences.");
        p.AppendLine("- First line: a summary of at most 72 characters, in the imperative mood.");
        p.AppendLine(NormalizeDetail(detail) switch
        {
            "short" => "- Reply with that one line only: no body.",
            "detailed" => "- Then a blank line and a body wrapped at 72 characters: what changed and why, as far as the diff shows. Don't invent reasons.",
            _ => "- Usually that line is enough. Only if the change covers several separate things, add a blank line and at most three short \"- \" points, one line each. No paragraphs.",
        });
        p.AppendLine("- Follow the style of the recent commits (for example a \"feat:\" or \"fix:\" prefix) if they have one.");
        if (recent.Length > 0)
        {
            p.AppendLine();
            p.AppendLine("Recent commit subjects:");
            p.AppendLine(recent);
        }
        p.AppendLine();
        p.AppendLine($"Files ({files.Count}):");
        foreach (var f in files.Take(200)) p.AppendLine($"{(f.Untracked ? "A" : f.Status)} {f.Path}");
        if (files.Count > 200) p.AppendLine($"… and {files.Count - 200} more");
        p.AppendLine();
        p.AppendLine(truncated ? "Diff (cut short; the file list above is complete):" : "Diff:");
        p.Append(sb);
        return p.ToString();
    }

    private static void Append(StringBuilder sb, string text)
    {
        var room = MaxDiffChars - sb.Length;
        if (room <= 0) return;
        sb.Append(text.Length <= room ? text : text[..room]);
    }

    /// <summary>
    /// The start of a new file, for the agent. Only a plain file inside the repository is read: an untracked link
    /// (notes.txt -> ~/.ssh/id_rsa, say), or a file reached through a linked folder, would send whatever it leads to.
    /// </summary>
    internal static string ReadStart(string root, string relativePath)
    {
        try
        {
            if (!IsPlainFileInside(root, relativePath, out var path)) return "";   // a link, or gone already
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[MaxNewFileChars];
            var read = reader.ReadBlock(buffer, 0, buffer.Length);
            var text = new string(buffer, 0, read);
            if (text.Contains('\0')) return "(binary file)\n";
            return read == buffer.Length ? text + "\n…\n" : text + "\n";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";   // a folder (submodule), or gone already
        }
    }

    /// <summary>
    /// The path is below <paramref name="root"/> once resolved, and neither the file nor any folder between it and the
    /// root is a link (a symbolic link, junction or other reparse point).
    /// </summary>
    private static bool IsPlainFileInside(string root, string relativePath, out string fullPath)
    {
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        fullPath = Path.GetFullPath(Path.Combine(rootFull, relativePath));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullPath.StartsWith(rootFull + Path.DirectorySeparatorChar, comparison)) return false;
        for (var p = fullPath; p.Length > rootFull.Length; p = Path.GetDirectoryName(p)!)
        {
            FileSystemInfo info = p == fullPath ? new FileInfo(p) : new DirectoryInfo(p);
            if (info.Attributes is var a && ((int)a == -1 || a.HasFlag(FileAttributes.ReparsePoint)) || info.LinkTarget != null) return false;
        }
        return true;
    }

    /// <summary>Drops code fences or quotes the model sometimes wraps the message in.</summary>
    internal static string Clean(string text)
    {
        var lines = text.Replace("\r\n", "\n").Trim().Split('\n').ToList();
        if (lines.Count >= 2 && lines[0].StartsWith("```") && lines[^1].Trim() == "```")
            lines = lines[1..^1];
        var message = string.Join("\n", lines).Trim();
        if (message.Length >= 2 && message[0] == '"' && message[^1] == '"' && !message[1..^1].Contains('"'))
            message = message[1..^1].Trim();
        return WrapBody(message);
    }

    /// <summary>Wraps body lines at 72 characters, as git convention asks; models often write a paragraph as one line.</summary>
    internal static string WrapBody(string message)
    {
        var lines = message.Split('\n');
        var result = new List<string> { lines[0] };   // the summary line is left as it is
        foreach (var line in lines.Skip(1))
        {
            if (line.Length <= 72)
            {
                result.Add(line);
                continue;
            }
            // A list item's continuation lines line up under its text.
            var lead = line[..(line.Length - line.TrimStart().Length)];
            var bullet = ListItem().Match(line);
            var hanging = new string(' ', bullet.Success ? bullet.Length : lead.Length);
            var current = new StringBuilder(lead);
            var empty = true;
            foreach (var word in line.TrimStart().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!empty && current.Length + 1 + word.Length > 72)
                {
                    result.Add(current.ToString());
                    current.Clear().Append(hanging);
                    empty = true;
                }
                if (!empty) current.Append(' ');
                current.Append(word);
                empty = false;
            }
            result.Add(current.ToString());
        }
        return string.Join("\n", result);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*(?:[-*]|\d+[.)])\s+")]
    private static partial System.Text.RegularExpressions.Regex ListItem();
}
