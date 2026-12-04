using System.Diagnostics;
using System.Text;
using LlamaTree.Terminal;

namespace LlamaTree.Sessions;

/// <summary>
/// Runs an agent once, headless, with a prompt on its standard input and its answer on standard output
/// (<see cref="AgentProfile.HeadlessCommand"/>: claude -p with no tools, or codex exec read-only). It runs with the
/// user's own sign-in, in the same clean environment sessions get. The commit message suggester and the plugins' ask
/// request use it. What it's sent isn't the person's own words (a diff, sessions' conversations), so only an agent of
/// <see cref="Writers"/> is run, whichever agent the session has.
/// </summary>
internal static class HeadlessAgent
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The agents that may be run headless, best first: those with no tools (<see cref="AgentProfile.HeadlessHasNoTools"/>:
    /// Claude), then Codex, whose read-only sandbox can change nothing. Not the session's own agent, and never
    /// Antigravity, Grok or OpenCode (<see cref="AgentProfile.HeadlessSavesConversation"/>): opencode run keeps its
    /// tools, so text in a diff could have it run commands (security finding N-M1), and each of the three keeps what
    /// it's sent as a conversation of its own.
    /// </summary>
    internal static IReadOnlyList<AgentProfile> Writers { get; } = Agents.All.Where(a => a.HeadlessCommand != null && !a.HeadlessSavesConversation)
        .OrderByDescending(a => a.HeadlessHasNoTools).ToList();

    /// <summary>The first of <see cref="Writers"/> that's installed, or null when none is.</summary>
    /// <param name="installed">Whether an agent's headless command can be run here.</param>
    internal static AgentProfile? Writer(Func<AgentProfile, bool> installed) => Writers.FirstOrDefault(installed);

    /// <summary>Who writes a suggested commit message, for the button's tooltip: the first installed, checked once a run.</summary>
    public static string FallbackName => fallback.Value.Name;
    private static readonly Lazy<AgentProfile> fallback = new(() => Writer(IsInstalled) ?? Writers[0]);

    /// <summary>
    /// The folder runs that save a conversation went in, while Antigravity, Grok and OpenCode still wrote commit
    /// messages: the app's own, empty. A conversation had there is no session's (see <see cref="OpenCodeConversations"/>).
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

    /// <param name="agent">One of <see cref="Writers"/>; any other is refused before anything is started.</param>
    /// <param name="dir">The folder to run in: one the user already trusts, such as a session's.</param>
    /// <param name="task">What the agent was asked to do, for the error when it can't: "suggest a message", "answer".</param>
    public static async Task<string> RunAsync(AgentProfile agent, string dir, string prompt, string task, CancellationToken ct)
    {
        if (!Writers.Contains(agent))
            throw new InvalidOperationException($"{agent.Name} isn't used to {task}: run this way it would keep its tools.");
        var output = await RunCommandAsync(agent, agent.HeadlessCommand!, dir, agent.HeadlessInput(prompt), task, ct);
        try { return agent.HeadlessAnswer(output); }
        catch (InvalidOperationException ex) { throw new InvalidOperationException($"{agent.Name} couldn't {task}: {ex.Message}"); }
    }

    /// <summary>Runs another of the agent's own commands (such as "agy mcp list") the same way, with <paramref name="input"/> on its standard input.</summary>
    public static async Task<string> RunCommandAsync(AgentProfile agent, string command, string dir, string input, string task, CancellationToken ct)
    {
        var env = SessionEnvironment.Build();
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
