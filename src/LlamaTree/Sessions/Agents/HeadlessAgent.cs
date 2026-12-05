using System.Diagnostics;
using System.Text;
using LlamaTree.Terminal;

namespace LlamaTree.Sessions;

/// <summary>
/// Runs an agent once, headless, with a prompt on its standard input and its answer on standard output
/// (<see cref="AgentProfile.HeadlessCommand"/>: claude -p with no tools, codex exec read-only, agy -p, grok -p or opencode run).
/// It runs with the user's own sign-in, in the same clean environment sessions get, in a folder of the app's own
/// (<see cref="ScratchFolder"/>). The commit message suggester and the plugins' ask request use it. What it's sent isn't
/// the person's own words (a diff, sessions' conversations, a plugin's question), so the prompt reaches Claude Code with
/// no "@" in it (<see cref="WithoutMentions"/>): it would read the file an @path names.
/// </summary>
internal static class HeadlessAgent
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The agents that can answer, best first: those with no tools (<see cref="AgentProfile.HeadlessHasNoTools"/>: Claude),
    /// then those that save no conversation (Codex, read-only), then the rest (Antigravity, Grok, OpenCode), each group in
    /// <see cref="Agents.All"/> order. Used when the session's own agent can't answer: the person's choice is that their
    /// session's agent writes, and else whatever is installed. opencode run keeps its tools (security finding N-M1), so
    /// it comes last.
    /// </summary>
    internal static IReadOnlyList<AgentProfile> Writers { get; } = Agents.All.Where(a => a.HeadlessCommand != null)
        .OrderByDescending(a => a.HeadlessHasNoTools).ThenBy(a => a.HeadlessSavesConversation).ToList();

    /// <summary>
    /// The agent that answers for a session: its own when it can and is installed, else the first of <see cref="Writers"/>
    /// that's installed; null when none is.
    /// </summary>
    /// <param name="installed">Whether an agent's headless command can be run here.</param>
    internal static AgentProfile? Writer(AgentProfile? agent, Func<AgentProfile, bool> installed) =>
        agent?.HeadlessCommand != null && installed(agent) ? agent : Writers.FirstOrDefault(installed);

    /// <summary>Who writes for a session whose own agent can't: the first installed, checked once a run.</summary>
    public static string FallbackName => fallback.Value.Name;
    private static readonly Lazy<AgentProfile> fallback = new(() => Writer(null, IsInstalled) ?? Writers[0]);

    /// <summary>
    /// The folder every <see cref="RunAsync"/> run is in: the app's own, empty. Never a session's folder or a repository:
    /// the prompt carries all the agent needs (the diff, the conversations), and an agent run in a folder takes that
    /// folder's own settings as the person's. claude -p shows no trust question, so a repository's
    /// .claude/settings.json hooks would run there, and Codex would follow its AGENTS.md (review B2).
    /// It's also why a run that saves a conversation (Antigravity, Grok, OpenCode) isn't taken by a session for its own:
    /// a conversation had there is no session's (see <see cref="OpenCodeConversations"/>).
    /// </summary>
    internal static string ScratchFolder()
    {
        var folder = Path.Combine(AppProfile.CustomFolder ?? AppProfile.LocalFolder, "headless");
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Whether the agent's headless command can be run: its program is on the PATH sessions get.</summary>
    public static bool IsInstalled(AgentProfile agent) => agent.HeadlessCommand is { } command && CanRun(command);

    /// <summary>Whether a session could start the agent: its program ("claude") is on the PATH sessions get.</summary>
    public static bool CanStart(AgentProfile agent) => CanRun(agent.Programs[0]);

    private static bool CanRun(string command)
    {
        var env = SessionEnvironment.Build();
        try
        {
            if (OperatingSystem.IsWindows()) CommandLineResolver.Resolve(command, env);
            else CommandLineResolver.ResolveArgv(command, env);
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (InvalidOperationException) { return true; }   // found, but can't be run safely: RunAsync says why
    }

    /// <param name="agent">An agent with a <see cref="AgentProfile.HeadlessCommand"/>; any other is refused before anything is started.</param>
    /// <param name="task">What the agent was asked to do, for the error when it can't: "suggest a message", "answer".</param>
    /// <remarks>It runs in <see cref="ScratchFolder"/>, whatever the prompt is about: there is no folder to pass.</remarks>
    public static async Task<string> RunAsync(AgentProfile agent, string prompt, string task, CancellationToken ct)
    {
        var psi = WriterStartInfo(agent, task, SessionEnvironment.Build());
        var output = await RunAsync(agent, psi, agent.HeadlessInput(Input(agent, prompt)), task, ct);
        try { return Answer(agent, agent.HeadlessAnswer(output)); }
        catch (InvalidOperationException ex) { throw new InvalidOperationException($"{agent.Name} couldn't {task}: {ex.Message}"); }
    }

    /// <summary>
    /// How <see cref="RunAsync"/> starts <paramref name="agent"/>: its <see cref="AgentProfile.HeadlessCommand"/>, in
    /// <see cref="ScratchFolder"/>, with <see cref="AgentProfile.HeadlessEnvironment"/>. An agent with no headless command is refused.
    /// </summary>
    /// <param name="env">The environment sessions get (<see cref="SessionEnvironment.Build"/>); its PATH finds the program.</param>
    internal static ProcessStartInfo WriterStartInfo(AgentProfile agent, string task, IReadOnlyDictionary<string, string> env)
    {
        if (agent.HeadlessCommand == null)
            throw new InvalidOperationException($"{agent.Name} can't {task}: it has no way to answer once.");
        return StartInfo(agent, agent.HeadlessCommand!, ScratchFolder(), task, env, agent.HeadlessEnvironment);
    }

    /// <summary>The "@" the prompt is sent with, for an agent that reads @path: U+FF20, the full-width one.</summary>
    internal const char MentionStandIn = '＠';

    /// <summary>
    /// The text with every "@" written as <see cref="MentionStandIn"/>, so nothing in it names a file for Claude Code to
    /// read. With no tools at all, claude -p still replaces @path in its prompt with that file's text: a plugin's
    /// question, a line of a conversation or of a diff could have ~/.ssh/id_ed25519 sent to the model and written into
    /// the answer (security finding H1, review B1).
    /// <para>
    /// Every "@" goes, not only one before something that looks like a path. What counts as a mention is Claude Code's
    /// to decide and has changed (in 2.1.337: at the start, or after white space or one of 。、？！, then a word or a
    /// quoted path), but each form starts with this one character, and Claude Code doesn't take the full-width one for
    /// it. A zero-width character after the "@" was the other choice: it works today only because the name it leaves
    /// isn't a file's, and it would stay, unseen, in a commit message. The stand-in reads the same to the model
    /// (an address, a decorator, a diff's "@@") and <see cref="WithMentions"/> puts "@" back in what it answers.
    /// </para>
    /// </summary>
    internal static string WithoutMentions(string text) => text.Replace('@', MentionStandIn);

    /// <summary>An answer to a prompt sent <see cref="WithoutMentions"/>, with "@" where the stand-in was copied from it.</summary>
    internal static string WithMentions(string text) => text.Replace(MentionStandIn, '@');

    /// <summary>The prompt as it's sent to <paramref name="agent"/>: all of it <see cref="WithoutMentions"/> for one that reads @path.</summary>
    internal static string Input(AgentProfile agent, string prompt) => agent.HeadlessReadsMentions ? WithoutMentions(prompt) : prompt;

    private static string Answer(AgentProfile agent, string answer) => agent.HeadlessReadsMentions ? WithMentions(answer) : answer;

    /// <summary>Runs another of the agent's own commands (such as "agy mcp list") the same way, with <paramref name="input"/> on its standard input.</summary>
    public static Task<string> RunCommandAsync(AgentProfile agent, string command, string dir, string input, string task, CancellationToken ct) =>
        RunAsync(agent, StartInfo(agent, command, dir, task, SessionEnvironment.Build(), null), input, task, ct);

    /// <summary>How a command of the agent's is started: in <paramref name="dir"/>, with nothing but <paramref name="env"/> and <paramref name="environment"/> around it.</summary>
    /// <param name="environment">Variables set on top of <paramref name="env"/>.</param>
    internal static ProcessStartInfo StartInfo(AgentProfile agent, string command, string dir, string task, IReadOnlyDictionary<string, string> env,
        IReadOnlyDictionary<string, string>? environment)
    {
        var psi = new ProcessStartInfo
        {
            WorkingDirectory = Directory.Exists(dir) ? dir : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        try
        {
            if (OperatingSystem.IsWindows())
                (psi.FileName, psi.Arguments) = SplitProgram(CommandLineResolver.Resolve(command, env));
            else
            {
                var argv = CommandLineResolver.ResolveArgv(command, env);   // /bin/sh -c "<command>"
                psi.FileName = argv[0];
                foreach (var a in argv[1..]) psi.ArgumentList.Add(a);
            }
        }
        catch (FileNotFoundException)
        {
            throw new InvalidOperationException($"{agent.Name} ({agent.Programs[0]}) wasn't found on PATH, so it can't {task}.");
        }
        // The same clean environment sessions get, not this app's (which may have been started from a Claude session).
        psi.Environment.Clear();
        foreach (var (name, value) in env) psi.Environment[name] = value;
        if (environment != null)
            foreach (var (name, value) in environment) psi.Environment[name] = value;
        return psi;
    }

    private static async Task<string> RunAsync(AgentProfile agent, ProcessStartInfo psi, string input, string task, CancellationToken ct)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(Timeout);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {agent.Name}.");
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timer.Token);
            var stderr = process.StandardError.ReadToEndAsync(timer.Token);
            await process.StandardInput.WriteAsync(input.AsMemory(), timer.Token);
            process.StandardInput.Close();
            var output = await stdout;
            var error = await stderr;
            await process.WaitForExitAsync(timer.Token);
            if (process.ExitCode != 0)
            {
                var why = (error.Trim().Length > 0 ? error : output).Trim();
                throw new InvalidOperationException($"{agent.Name} couldn't {task}: " + (why.Length > 400 ? why[..400] + "…" : why));
            }
            return output;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"{agent.Name} didn't answer within {Timeout.TotalMinutes:0} minutes.");
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    /// <summary>CommandLineResolver gives a whole command line; the program is its first (possibly quoted) token.</summary>
    internal static (string Program, string Arguments) SplitProgram(string line)
    {
        if (line.StartsWith('"'))
        {
            var end = line.IndexOf('"', 1);
            return (line[1..end], line[(end + 1)..].TrimStart());
        }
        var space = line.IndexOf(' ');
        return space < 0 ? (line, "") : (line[..space], line[(space + 1)..]);
    }
}
