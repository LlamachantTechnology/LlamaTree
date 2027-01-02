using LlamaTree.Git;
using LlamaTree.Terminal;

namespace LlamaTree.Sessions;

/// <summary>
/// How a session's agent reaches the app's panel server: Claude reads <paramref name="ConfigFile"/> (--mcp-config); Codex
/// is given <paramref name="Url"/>, and <paramref name="Token"/> through its environment.
/// </summary>
internal sealed record PanelLink(string? ConfigFile, string Url, string Token);

/// <summary>Runtime state for one configured session: its pseudo console process and its git watcher.</summary>
internal sealed partial class TerminalSession : IDisposable
{
    private IPtyProcess? process;
    private GitWatcher? watcher;
    private readonly object gitLock = new();
    private int gitGeneration;
    private bool disposed;
    private bool foreground = true;   // until the page says otherwise

    /// <summary>
    /// Whether the session is on screen (selected, or in a side-by-side pane, with the window open): Git status is then
    /// polled every 15 seconds, otherwise every minute. Either way the file watcher picks up changes as they happen.
    /// </summary>
    public void SetForeground(bool value)
    {
        lock (gitLock)
        {
            if (foreground == value) return;
            foreground = value;
            watcher?.SetForeground(value);
        }
    }
    private int statusRunning;
    private int statusDirty;

    public TerminalSession(SessionInfo info) => Info = info;

    public SessionInfo Info { get; }
    public string Id => Info.Id;
    public bool IsRunning => process != null;
    public string? RepoRoot { get; private set; }

    /// <summary>The repositories Git Changes can switch between (see <see cref="GitService.FindRepositoriesAsync"/>); <see cref="RepoRoot"/> is one of them.</summary>
    public IReadOnlyList<string> Repositories { get; private set; } = [];

    /// <summary>
    /// A conversation to reopen at the next start, once: set after an update restarted the app, so a plain "claude"
    /// session carries on where it was instead of starting a new conversation.
    /// </summary>
    public string? ResumeOnce { get; set; }

    /// <summary>Counts processes started; <see cref="Exited"/> carries the number of the one that exited.</summary>
    public int Generation { get; private set; }

    /// <summary>
    /// Whether it was lent to another session's agent (<see cref="SessionInfo.Borrowed"/>) when its program last ended,
    /// so it isn't closed for quitting. Set as it ends, before the loan is given back.
    /// </summary>
    public bool ExitedLent { get; set; }

    /// <summary>Raised on a background thread.</summary>
    public event Action<TerminalSession, string>? Output;
    /// <summary>(session, exit code, generation of the process that exited). Raised on a background thread.</summary>
    public event Action<TerminalSession, int, int>? Exited;
    public event Action<TerminalSession, GitStatus>? StatusChanged;

    /// <summary>
    /// The prompt a new conversation starts with, once: set when a panel's button started this session. Claude gets
    /// it on its command line when that can be done exactly (an .exe); otherwise it is kept in <see cref="PromptToType"/>.
    /// </summary>
    public string? FirstPromptOnce { get; set; }

    /// <summary>
    /// A prompt to send once, after the conversation the session reopens: set when another session's agent resumed a
    /// conversation in a new session (start_session with a conversation), or a team handed a stopped collaborator its
    /// next step, or briefed a lead in a conversation picked to carry on. Unlike <see cref="FirstPromptOnce"/> it
    /// doesn't start a new conversation; it's typed like <see cref="PromptToType"/>.
    /// </summary>
    public string? ResumePrompt { get; set; }

    /// <summary>A first prompt that couldn't go on the command line: typed into the terminal once Claude has connected to the app.</summary>
    public string? PromptToType { get; set; }

    /// <summary>
    /// Whether <see cref="PromptToType"/> is sent as well as typed: a team's hand-offs are (nobody is there to press
    /// Enter in a collaborator's session), while a panel's prompt waits for the person. Cleared once it's typed.
    /// </summary>
    public bool SendPromptOnce { get; set; }

    /// <summary>
    /// The session's command as it was when the current process (or the last one) was started: the command can be
    /// edited while the process runs, and this is what the process has. Null before the first start.
    /// </summary>
    public string? StartedCommand { get; private set; }

    /// <summary>When the current process started (UTC): a Codex conversation started after it is this session's (see <see cref="CodexConversations.Live"/>).</summary>
    public DateTime StartedUtc { get; private set; }

    /// <summary>Where the current process serves its agent's own API (OpenCode's), or null; see <see cref="AgentProfile.NewServer"/>.</summary>
    public AgentServer? Server { get; private set; }

    /// <param name="theme">"light" or "dark": the agent is started in the theme that matches the terminal, if it can be.</param>
    /// <param name="panels">How the session's agent reaches the app's panel server, or null when panels are unavailable.</param>
    public void Start(int cols, int rows, string? theme = null, PanelLink? panels = null)
    {
        if (process != null) return;
        if (Info.StartedBy != null && Info.Within == null)
            throw new IOException("An agent started this session before LlamaTree held such sessions to their folder, so it isn't started. Remove it, and start it again if it's still needed.");
        NameConversation();   // a name given here while it ran, before the agent reads its conversation
        var generation = ++Generation;
        var p = PtyProcess.Create();
        p.Output += text => Output?.Invoke(this, text);
        p.Exited += code =>
        {
            // If Stop/restart already took this process, its late exit must not be reported against the next one.
            if (Interlocked.CompareExchange(ref process, null, p) != p) return;
            p.Dispose();
            Exited?.Invoke(this, code, generation);
        };
        process = p;
        try
        {
            var env = SessionEnvironment.Build();
            var firstPrompt = FirstPromptOnce;
            var onCommandLine = firstPrompt != null && CommandLineResolver.RunsDirectly(Info.Command, env);
            var command = StartedCommand = Info.Command;
            Server = null;
            if (Agent is { } agent)
            {
                var server = agent.NewServer(command);
                var launch = new Launch(Info.Directory, Info.Conversation, ResumeOnce, theme, panels,
                    NewConversation: firstPrompt != null, FirstPrompt: onCommandLine ? firstPrompt : null, Server: server,
                    Name: NameForCommandLine(agent, env));
                var start = agent.Start(command, launch);
                command = start.Line;
                // A new conversation takes the session's name: given on the command line, or else owed like a rename.
                if (start.Nameable) Info.StartedNewConversation(start.Named);
                agent.AddEnvironment(env, launch);
                Server = server;
            }
            ResumeOnce = null;
            FirstPromptOnce = null;
            PromptToType = onCommandLine ? null : firstPrompt ?? ResumePrompt;
            ResumePrompt = null;
            if (PromptToType == null) SendPromptOnce = false;   // on the command line: sent as it starts
            StartedUtc = DateTime.UtcNow;
            p.Start(command, Info.Directory, env, cols, rows, Info.Within);
        }
        catch
        {
            process = null;
            p.Dispose();
            throw;
        }
    }

    public void Write(string data) => process?.Write(data);

    /// <summary>
    /// The session's name as a new conversation's (<see cref="Launch.Name"/>), when it can go on the agent's command
    /// line: the agent is known to take the option (<see cref="NameOptionSupport"/>) and the name would arrive exactly
    /// (<see cref="CanBeArgument"/>). Null otherwise; the name is then owed to the conversation instead.
    /// </summary>
    private string? NameForCommandLine(AgentProfile agent, IReadOnlyDictionary<string, string> env) =>
        agent.Command.NameOptions.Count > 0 && NameOptionSupport.Known(agent, Info.Command, env) == true &&
        CanBeArgument(Info.Name.Trim(), CommandLineResolver.RunsDirectly(Info.Command, env)) ? Info.Name.Trim() : null;

    /// <summary>
    /// Whether <paramref name="name"/> reaches a program exactly as an option's value: not empty, one line, and not
    /// starting with a dash (it would read as an option). On Windows a command that isn't run directly
    /// (<paramref name="direct"/>: npm's claude.cmd) goes through cmd, which would expand % and trip on quotes and
    /// its own operators, so a name with any of those doesn't.
    /// </summary>
    internal static bool CanBeArgument(string name, bool direct, bool? windows = null) =>
        name.Length > 0 && !name.StartsWith('-') && !name.Any(char.IsControl) &&
        (direct || !(windows ?? OperatingSystem.IsWindows()) || name.IndexOfAny(['%', '"', '^', '!', '&', '|', '<', '>']) < 0);

    /// <summary>
    /// Gives the saved conversation the session was renamed in the name it was given in LlamaTree (see
    /// <see cref="SessionInfo.NameConversation"/>), only while its agent isn't running: a running one keeps its own name
    /// in memory and writes it again at each prompt.
    /// </summary>
    /// <returns>Whether it did.</returns>
    public bool NameConversation() =>
        !IsRunning && Agent is { } agent &&
        Info.NameConversation((id, name) => agent.RenameConversation(id, Info.Directory, name));


    /// <summary>The agent the session's command runs, or null for any other command.</summary>
    public AgentProfile? Agent => Agents.For(Info.Command);

    /// <summary>
    /// A conversation id the agents use: a GUID, or OpenCode's "ses_" and letters and digits
    /// (ses_debee343cffeBUP0e53Xg6Dt6K). Both go on a command line as they are.
    /// </summary>
    internal static bool IsConversationId(string? id) => id != null && (Guid.TryParse(id, out _) && IsPlainId(id) || OpenCodeId().IsMatch(id));

    /// <summary>A regex source for <see cref="IsConversationId"/>'s ids, to find one in a command.</summary>
    internal const string ConversationIdPattern = "[0-9A-Fa-f-]{36}|ses_[A-Za-z0-9]{20,40}";

    /// <summary>Letters, digits, dashes and underscores only, so it can go on a command line as it is.</summary>
    internal static bool IsPlainId(string id) => PlainId().IsMatch(id);

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9_-]{1,100}$")]
    private static partial System.Text.RegularExpressions.Regex PlainId();

    [System.Text.RegularExpressions.GeneratedRegex("^ses_[A-Za-z0-9]{20,40}$")]
    private static partial System.Text.RegularExpressions.Regex OpenCodeId();

    /// <summary>Whether the app can look after this command's conversation (see <see cref="AgentProfile.CanTrackConversation"/>).</summary>
    internal static bool CanTrackConversation(string command) => Agents.For(command)?.CanTrackConversation(command) == true;

    /// <summary>See <see cref="AgentProfile.TakeConversation"/>.</summary>
    internal static (string Command, string? Conversation) TakeConversation(string command) =>
        Agents.For(command)?.TakeConversation(command) ?? (command, null);

    /// <summary>See <see cref="AgentProfile.StripContinue"/>.</summary>
    internal static string StripContinue(string command) => Agents.For(command)?.StripContinue(command) ?? command;

    /// <summary>Whether this session carries on a conversation when it starts again, rather than starting a new one.</summary>
    internal static bool CarriesOnConversation(SessionInfo info) =>
        (IsConversationId(info.Conversation) && CanTrackConversation(info.Command)) || CarriesOnConversation(info.Command);

    /// <summary>Whether starting this command again carries on a conversation it picks itself (claude --continue, codex resume).</summary>
    internal static bool CarriesOnConversation(string command) => Agents.For(command)?.CarriesOnConversation(command) == true;

    /// <summary>
    /// Whether the app should give this session a conversation of its own: one whose agent lets the app choose the id
    /// (<see cref="AgentProfile.ChoosesConversationId"/>), without one, that doesn't carry on the folder's latest
    /// (claude --continue learns its conversation once Claude has picked it).
    /// </summary>
    internal static bool NeedsOwnConversation(SessionInfo info) =>
        info.Conversation == null && Agents.For(info.Command) is { ChoosesConversationId: true } agent &&
        agent.CanTrackConversation(info.Command) && !agent.CarriesOnConversation(info.Command);


    /// <summary>The running processes in this session's terminal (empty when it isn't running).</summary>
    public int[] ProcessIds() => process?.ProcessIds() ?? [];

    public void Resize(int cols, int rows) => process?.Resize(cols, rows);

    /// <summary>Kills the running process, if any. Does not raise <see cref="Exited"/>.</summary>
    /// <returns>False if nothing was running (it had already exited).</returns>
    public bool Stop()
    {
        var p = Interlocked.Exchange(ref process, null);
        p?.Dispose();
        return p != null;
    }

    public async Task InitGitAsync()
    {
        int generation;
        lock (gitLock)
        {
            if (disposed) return;
            generation = ++gitGeneration;
            watcher?.Dispose();
            watcher = null;
        }
        var repos = await GitService.FindRepositoriesAsync(Info.Directory);
        var root = ChooseRepository(repos, Info.GitRepo);
        var external = root != null ? await GitService.GetExternalGitDirAsync(root) : null;
        lock (gitLock)
        {
            // A newer refresh started while git was answering, or the session was removed: installing a watcher (or
            // recording this answer's repository root) now would orphan the watcher, with its file watcher and 15 s poll
            // running for the rest of the app's life, and could replace the newer setup's root.
            if (disposed || generation != gitGeneration) return;
            Repositories = repos;
            RepoRoot = root;
            // Watch the session folder even if it isn't a repo yet, so a later `git init` is picked up.
            if (Directory.Exists(Info.Directory))
            {
                watcher = new GitWatcher(RepoRoot ?? Info.Directory, external, foreground);
                watcher.Changed += () => _ = RefreshStatusAsync();
            }
        }
        await RefreshStatusAsync();
    }

    /// <summary>
    /// Stops watching the folder until the next <see cref="InitGitAsync"/>: a folder being watched can't be moved on
    /// Windows. A refresh still under way finds itself outdated and installs nothing.
    /// </summary>
    public void StopGitWatch()
    {
        lock (gitLock)
        {
            gitGeneration++;
            watcher?.Dispose();
            watcher = null;
        }
    }

    /// <summary>The picked repository while it is still there; otherwise the folder's own repository, or the first one inside it.</summary>
    internal static string? ChooseRepository(IReadOnlyList<string> repos, string? picked) =>
        repos.FirstOrDefault(r => string.Equals(r, picked, StringComparison.OrdinalIgnoreCase)) ?? repos.FirstOrDefault();

    /// <summary>Shows another of <see cref="Repositories"/> in Git Changes; false if it isn't one of them.</summary>
    public async Task<bool> SelectRepositoryAsync(string root)
    {
        var match = Repositories.FirstOrDefault(r => string.Equals(r, root, StringComparison.OrdinalIgnoreCase));
        if (match == null) return false;
        // The default needs no remembering, so a session whose folder later becomes a repository simply follows it.
        Info.GitRepo = string.Equals(match, Repositories[0], StringComparison.OrdinalIgnoreCase) ? null : match;
        await InitGitAsync();
        return true;
    }

    /// <summary>Recomputes git status; overlapping requests are coalesced into one follow-up run.</summary>
    public async Task RefreshStatusAsync()
    {
        Interlocked.Exchange(ref statusDirty, 1);
        if (Interlocked.Exchange(ref statusRunning, 1) == 1) return;
        try
        {
            while (Interlocked.Exchange(ref statusDirty, 0) == 1)
            {
                if (RepoRoot == null)
                {
                    RepoRoot = await GitService.GetTopLevelAsync(Info.Directory);
                }
                var status = await GitService.GetStatusAsync(RepoRoot ?? Info.Directory);
                StatusChanged?.Invoke(this, status);
            }
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke(this, new GitStatus(false, ex.Message, null, null, 0, 0, [], []));
        }
        finally
        {
            Interlocked.Exchange(ref statusRunning, 0);
        }
    }

    public void Dispose()
    {
        Output = null;
        Exited = null;
        StatusChanged = null;
        lock (gitLock)
        {
            disposed = true;
            watcher?.Dispose();
            watcher = null;
        }
        Stop();
    }
}
