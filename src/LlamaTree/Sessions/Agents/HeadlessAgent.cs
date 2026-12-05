using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using LlamaTree.Terminal;

namespace LlamaTree.Sessions;

/// <summary>
/// Runs an agent once, headless, with a prompt on its standard input and its answer on standard output
/// (<see cref="AgentProfile.HeadlessCommand"/>: claude -p with no tools, codex exec read-only, agy -p, grok -p or opencode run).
/// It runs with the user's own sign-in, in the same clean environment sessions get, in a folder of the app's own
/// (<see cref="ScratchFolder"/>). The commit message suggester and the plugins' ask request use it. What it's sent isn't
/// the person's own words (a diff, sessions' conversations, a plugin's question), so an agent that keeps its tools is
/// run only when the person says so, each time (<see cref="Choose"/>), and the prompt reaches Claude Code with no "@"
/// in it (<see cref="WithoutMentions"/>): it would read the file an @path names.
/// </summary>
internal static class HeadlessAgent
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The agents that write a commit message without asking, best first: those that can change nothing
    /// (<see cref="AgentProfile.HeadlessChangesNothing"/>) and keep nothing (Claude with no tools, Codex read-only), then
    /// Grok, every tool denied, which keeps the run as a conversation. Antigravity and OpenCode keep their tools: text in
    /// a diff could have them run commands (security finding N-M1), so they write only when the person says so, each
    /// time (<see cref="Choose"/>).
    /// </summary>
    internal static IReadOnlyList<AgentProfile> Writers { get; } = Agents.All.Where(a => a.HeadlessCommand != null && a.HeadlessChangesNothing)
        .OrderBy(a => a.HeadlessSavesConversation).ThenByDescending(a => a.HeadlessHasNoTools).ToList();

    /// <summary>Who answers, and whether the person is asked first.</summary>
    /// <param name="AsksFirst">The agent isn't one of the safe ones: it runs only when the person says so, that time.</param>
    internal sealed record Choice(AgentProfile Agent, bool AsksFirst);

    /// <summary>
    /// Who answers for <paramref name="agent"/>'s session (null: no session's): that agent when it's one of
    /// <paramref name="safe"/> and installed, else the first of <paramref name="safe"/> installed. With none installed,
    /// an installed agent that keeps its tools, <paramref name="agent"/> first, then those that change nothing, but only
    /// once the person says so (<see cref="Choice.AsksFirst"/>). Null when no agent that can answer is installed.
    /// </summary>
    /// <param name="installed">Whether an agent's headless command can be run here.</param>
    internal static Choice? Choose(AgentProfile? agent, IReadOnlyList<AgentProfile> safe, Func<AgentProfile, bool> installed)
    {
        if (agent != null && safe.Contains(agent) && installed(agent)) return new(agent, false);
        if (safe.FirstOrDefault(installed) is { } first) return new(first, false);
        var others = Agents.All.Where(a => a.HeadlessCommand != null && !safe.Contains(a))
            .OrderByDescending(a => a == agent).ThenByDescending(a => a.HeadlessChangesNothing);
        return others.FirstOrDefault(installed) is { } other ? new(other, true) : null;
    }

    /// <summary>
    /// The agent of <paramref name="choice"/>, when it may run: one that asks first, or that keeps its tools however it
    /// was chosen, runs only when <paramref name="allowed"/> names it (the person said yes to that agent, this time).
    /// Otherwise <see cref="ConsentNeeded"/> is thrown, which the page turns into the question.
    /// </summary>
    internal static AgentProfile Allowed(Choice choice, string? allowed) =>
        !(choice.AsksFirst || !choice.Agent.HeadlessChangesNothing) || choice.Agent.Id == allowed ? choice.Agent : throw new ConsentNeeded(choice.Agent);

    /// <summary>
    /// The person's yes to an agent, for one request: the page is sent a token with the question (<see cref="Issue"/>), and
    /// sends it back with the same request once the person says yes. A token is good once, for a few minutes, and only
    /// for the request it was issued for (what's asked, by whom, about what), so a yes can't be replayed for another
    /// question, plugin or agent.
    /// </summary>
    internal static class Consent
    {
        internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

        /// <summary>
        /// The most tokens kept for one requester (the operation and who asks: a plugin, a session's Suggest): past it, that
        /// requester's oldest goes. One requester asking in a loop never pushes out another's.
        /// </summary>
        internal const int MaxPerRequester = 4;

        private static readonly ConcurrentDictionary<string, (string Agent, string Requester, string Request, DateTime Until)> issued = new();
        private static readonly Lock issuing = new();

        /// <param name="request">What the yes is for: the operation, who asks, and everything else that makes it this
        /// request, each part whole (kept as a hash of their JSON array, so no two different lists are the same request).</param>
        public static string Issue(AgentProfile agent, IReadOnlyList<string> request)
        {
            var requester = Key(request.Take(2).ToList());
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            lock (issuing)
            {
                foreach (var (old, t) in issued)
                    if (t.Until < DateTime.UtcNow) issued.TryRemove(old, out _);
                var theirs = issued.Where(x => x.Value.Requester == requester).OrderBy(x => x.Value.Until).ToList();
                foreach (var (old, _) in theirs.Take(Math.Max(0, theirs.Count - MaxPerRequester + 1)))
                    issued.TryRemove(old, out _);
                issued[token] = (agent.Id, requester, Key(request), DateTime.UtcNow + Lifetime);
            }
            return token;
        }

        /// <summary>
        /// The id of the agent <paramref name="token"/> says yes to, when it was issued for <paramref name="request"/> and is
        /// still good; else null. It's used up either way.
        /// </summary>
        public static string? Redeem(string? token, IReadOnlyList<string> request) =>
            token != null && issued.TryRemove(token, out var t) && t.Request == Key(request) && t.Until > DateTime.UtcNow ? t.Agent : null;

        private static string Key(IReadOnlyList<string> request) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(request))));
    }

    /// <summary>The agent that would answer keeps its tools: the person is asked before it runs.</summary>
    internal sealed class ConsentNeeded(AgentProfile agent)
        : InvalidOperationException($"{agent.Name} would answer with its tools, so it runs only when you say so.")
    {
        public AgentProfile Agent { get; } = agent;
    }

    /// <summary>Who writes for a session whose own agent isn't one of <see cref="Writers"/>: the first installed, checked once a run.</summary>
    public static string FallbackName => fallback.Value.Name;
    private static readonly Lazy<AgentProfile> fallback = new(() => Choose(null, Writers, IsInstalled)?.Agent ?? Writers[0]);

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

    /// <param name="choice">Who answers, from <see cref="Choose"/>.</param>
    /// <param name="allowed">The agent the person said yes to this time, if they were asked: one that asks first runs only
    /// then (<see cref="Allowed"/>), and nothing is started otherwise.</param>
    /// <param name="task">What the agent was asked to do, for the error when it can't: "suggest a message", "answer".</param>
    /// <remarks>It runs in <see cref="ScratchFolder"/>, whatever the prompt is about: there is no folder to pass.</remarks>
    public static async Task<string> RunAsync(Choice choice, string? allowed, string prompt, string task, CancellationToken ct)
    {
        var agent = Allowed(choice, allowed);
        var psi = WriterStartInfo(agent, task, SessionEnvironment.Build());
        var output = await RunAsync(agent, psi, agent.HeadlessInput(Input(agent, prompt)), task, ct).ConfigureAwait(false);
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

    /// <summary>
    /// Runs another of the agent's own commands (such as "agy mcp list", "opencode --help") the same way, with nothing on
    /// its standard input: it's never sent a prompt, so it needs no yes (<see cref="Allowed"/>). A prompt goes only
    /// through <see cref="RunAsync(Choice, string?, string, string, CancellationToken)"/>.
    /// </summary>
    public static Task<string> RunCommandAsync(AgentProfile agent, string command, string dir, string task, CancellationToken ct) =>
        RunAsync(agent, StartInfo(agent, command, dir, task, SessionEnvironment.Build(), null), "", task, ct);

    /// <summary>
    /// <see cref="RunCommandAsync"/> for a caller that can't await, such as what a session's start asks on the app's
    /// thread: the calling thread waits, at most <paramref name="timeout"/>, and nothing is awaited. (Waiting for
    /// RunCommandAsync's task instead would hang a thread whose awaits come back to it, as the host's do.) The command
    /// gets nothing on its standard input.
    /// </summary>
    public static string RunCommand(AgentProfile agent, string command, string dir, string task, TimeSpan timeout)
    {
        var psi = StartInfo(agent, command, dir, task, SessionEnvironment.Build(), null);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {agent.Name}.");
        try
        {
            process.StandardInput.Close();
            // Read on threads of their own: the command can't fill one pipe while the other is read, and a pipe something
            // it started keeps open can't hold this thread past the timeout.
            string output = "", error = "";
            Thread[] readers = [ReadAll(process.StandardOutput, text => output = text), ReadAll(process.StandardError, text => error = text)];
            var watch = Stopwatch.StartNew();
            TimeSpan Left() => timeout - watch.Elapsed is { Ticks: > 0 } left ? left : TimeSpan.Zero;
            if (!process.WaitForExit(Left()) || !readers.All(r => r.Join(Left())))
                throw new InvalidOperationException($"{agent.Name} didn't answer within {timeout.TotalSeconds:0} seconds.");
            if (process.ExitCode != 0) throw Failed(agent, task, output, error);
            return output;
        }
        finally
        {
            Kill(process);
        }
    }

    /// <summary>Reads all of <paramref name="from"/> on a thread of its own, which ends once the pipe does.</summary>
    private static Thread ReadAll(StreamReader from, Action<string> done)
    {
        var thread = new Thread(() =>
        {
            try { done(from.ReadToEnd()); }
            catch (Exception) { }   // the pipe closed under it (the run timed out): nothing to say, and nothing to end the app for
        }) { IsBackground = true, Name = "LlamaTree command output" };
        thread.Start();
        return thread;
    }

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
            await process.StandardInput.WriteAsync(input.AsMemory(), timer.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            var output = await stdout.ConfigureAwait(false);
            var error = await stderr.ConfigureAwait(false);
            await process.WaitForExitAsync(timer.Token).ConfigureAwait(false);
            if (process.ExitCode != 0) throw Failed(agent, task, output, error);
            return output;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"{agent.Name} didn't answer within {Timeout.TotalMinutes:0} minutes.");
        }
        finally
        {
            Kill(process);
        }
    }

    /// <summary>The error for a command that ended with a failure: what it wrote, shortened.</summary>
    private static InvalidOperationException Failed(AgentProfile agent, string task, string output, string error)
    {
        var why = (error.Trim().Length > 0 ? error : output).Trim();
        return new InvalidOperationException($"{agent.Name} couldn't {task}: " + (why.Length > 400 ? why[..400] + "…" : why));
    }

    /// <summary>Ends the command, and anything it started, if it's still running.</summary>
    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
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
