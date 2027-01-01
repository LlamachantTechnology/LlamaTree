using System.Text;
using System.Text.Json;
using LlamaTree.Git;
using LlamaTree.Panels;
using LlamaTree.Gallery;
using LlamaTree.Plugins;
using LlamaTree.Relay;
using LlamaTree.Sessions;
using LlamaTree.Teams;
using LlamaTree.Terminal;
using LlamaTree.Updates;
using LlamaTree.Hosting;
using LlamaTree.Platform;

namespace LlamaTree;

/// <summary>
/// The app behind the page (xterm.js terminals + Monaco diffs): its sessions in pseudo terminals, git, panels and
/// plugins, bridged to the page through JSON messages. It runs in the session host (see <see cref="SessionHost"/>),
/// so sessions carry on while no window is open; the window that shows the page attaches to it (<see cref="IHostWindow"/>).
/// Everything here runs on the host's app thread.
/// </summary>
internal sealed partial class AppHost
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHostWindow window;
    private readonly Dictionary<string, TerminalSession> sessions = [];
    private readonly List<string> order = [];
    private readonly List<ProjectInfo> projects = ProjectStore.Load();
    private readonly Dictionary<string, StringBuilder> pendingOutput = [];
    /// <summary>Each session's recent output, shown by a window that attaches while it runs.</summary>
    private readonly Dictionary<string, OutputTail> tails = [];
    /// <summary>Sessions to redraw at their next resize: a window has just attached, and its terminals start empty.</summary>
    private readonly HashSet<string> repaint = [];
    /// <summary>Sessions that wrote something while no window was open (under <see cref="pendingOutput"/>'s lock): one that has ended since is still shown what it wrote.</summary>
    private readonly HashSet<string> unseen = [];
    private readonly System.Threading.Timer flushTimer;
    private int flushQueued;
    private volatile bool webReady;   // read by sessions' output threads too
    private bool shutDown;
    private CancellationTokenSource? contentSearch;   // the search of conversations' content under way, ended by the next
    private UpdateInfo? update;
    /// <summary>
    /// The count of users (see <see cref="TelemetryService"/>): one request an hour, if you've said yes. Started when the
    /// page is first ready, it looks 20 seconds later (so it never competes with the start) and then every ten minutes.
    /// </summary>
    private readonly System.Threading.Timer countTimer;
    private bool countStarted;

    /// <summary>The window title: shown in the taskbar, Alt+Tab and the Dock.</summary>
    public static string Title => $"LlamaTree {UpdateService.CurrentVersion}";

    /// <summary>Whether any session's program is running.</summary>
    public bool AnyRunning => sessions.Values.Any(s => s.IsRunning);

    /// <summary>
    /// Sessions the first window starts straight away rather than when each is first opened (see
    /// <see cref="SessionInfo.StartWithApp"/>): told to that window's page once, so a later window doesn't start one you stopped.
    /// </summary>
    private readonly HashSet<string> startWithApp = [];

    /// <summary>Keeps <see cref="SessionInfo.WasRunning"/>, saving it when it changes.</summary>
    private void NoteRunning(TerminalSession s, bool running)
    {
        if (s.Info.WasRunning == running || !sessions.ContainsKey(s.Id)) return;
        s.Info.WasRunning = running;
        SaveSessions();
    }

    /// <summary>A session started or ended (on the app thread).</summary>
    public event Action? RunningChanged;

    /// <summary>The app should end: the sessions were stopped on the way out, or an update is about to install.</summary>
    public event Action? QuitRequested;

    /// <summary>
    /// How the window reached this host when it's on another computer (its SSH target), else null. Then nothing opens on
    /// this machine's desktop (no one is looking at it): a file opens on the window's computer, which is sent a copy,
    /// and a folder in the page's folder browser. This copy isn't updated from the window: a server updates its
    /// LlamaTree as it does its other packages.
    /// </summary>
    public string? Remote { get; set; }

    /// <summary>Files on their way from a window on another computer, pasted into a session.</summary>
    private readonly ServerFiles.Uploads uploads = new(ServerFiles.UploadFolder);

    /// <summary>Opens a folder: in the file manager, or for a window on another computer, in the page's folder browser.</summary>
    private void OpenFolder(string path)
    {
        if (Remote != null) Post(new { type = "files.browse", path });
        else Desktop.OpenExternal(path);
    }

    /// <summary>Shows a file or folder in the folder it's in.</summary>
    private void ShowInFolder(string path)
    {
        if (Remote != null) Post(new { type = "files.browse", path = Path.GetDirectoryName(path) ?? path, select = Path.GetFileName(path) });
        else Desktop.ShowInFolder(path);
    }

    /// <summary>Opens a file for viewing (never running it): here, or on a window's computer, which is sent a copy. Off the app thread.</summary>
    private void OpenFile(string path)
    {
        if (Remote != null) window.SendFile(path);
        else Desktop.OpenFileForViewing(path);
    }

    /// <summary>Each session's conversation, noted just before an update restarts the app (see <see cref="TerminalSession.ResumeOnce"/>).</summary>
    private static string ResumeFile => Path.Combine(SessionStore.AppDataFolder, "resume-after-update.json");

    public AppHost(IHostWindow window)
    {
        this.window = window;
        appThread = Environment.CurrentManagedThreadId;   // made on the host's app thread
        Terminal.SessionEnvironment.Warm();   // macOS, Linux: the login shell's environment, read while the page loads
        // Output is sent to the page in batches, at most 60 times a second.
        flushTimer = new System.Threading.Timer(_ =>
        {
            lock (pendingOutput) if (pendingOutput.Count == 0) return;
            if (Interlocked.Exchange(ref flushQueued, 1) == 0) RunOnUi(() => { flushQueued = 0; FlushOutput(); });
        }, null, 16, 16);
        conversationTimer = new System.Threading.Timer(_ => RunOnUi(FollowConversations), null, 10_000, 10_000);
        countTimer = new System.Threading.Timer(_ => RunOnUi(() => _ = TelemetryService.PingIfDueAsync(CountUsage())), null, Timeout.Infinite, Timeout.Infinite);

        var saved = SessionStore.Load();
        // Each session's Ctrl+1…9: those saved before sessions had one get the keys they had, by where they were shown.
        var tidied = SessionSlots.Settle(saved, projects.Select(p => p.Id));
        foreach (var info in saved)
        {
            // A session whose project no longer exists (e.g. projects.json was lost) just has no project.
            if (info.Project != null && !projects.Any(p => p.Id == info.Project)) info.Project = null;
            tidied |= info.GiveBack();   // borrowed as LlamaTree last ran: its owner's again
            if (info.Server != null)
            {
                AddServerSession(info);   // run by its server's LlamaTree (see AppHost.Servers)
                continue;
            }
            tidied |= TidyConversation(info);
            AddSessionRuntime(info);
            if (info.StartsWithApp(projects.FirstOrDefault(p => p.Id == info.Project)?.StartWithApp)) startWithApp.Add(info.Id);
            // Any other isn't running until it's opened, and isn't in use if the app closes before then.
            else if (info.WasRunning) (info.WasRunning, tidied) = (false, true);
        }
        ApplyResumeAfterUpdate();
        foreach (var s in sessions.Values.Where(s => TerminalSession.NeedsOwnConversation(s.Info)))
        {
            tidied = true;
            if (GiveOwnConversation(s)) newConversations.Add(s.Id);
        }
        if (tidied) SaveSessions();
        StartPanels();
    }

    // ---------------------------------------------------------------- each session's own conversation

    /// <summary>
    /// A session keeps its conversation itself rather than in its command: "claude --resume X" becomes "claude" with
    /// conversation X (sessions saved before the app did this). An id that isn't a valid session id is dropped.
    /// </summary>
    private static bool TidyConversation(SessionInfo info)
    {
        if (info.Conversation != null && !TerminalSession.IsConversationId(info.Conversation)) { info.Conversation = null; return true; }
        if (info.Conversation != null) return false;
        var (command, conversation) = TerminalSession.TakeConversation(info.Command);
        if (conversation == null) return false;
        (info.Command, info.Conversation) = (command, conversation);
        return true;
    }

    /// <summary>Sessions that just got a new conversation in place of one the app never knew (told to the page once).</summary>
    private readonly List<string> newConversations = [];

    /// <summary>
    /// Gives a session saved before sessions had a conversation of its own (1.1.0) one now. Until then a plain claude
    /// started yet another new conversation each time the app started, under the session's old name, and the app only
    /// learned it once something was typed into it. An update from an older version noted the conversation it was in.
    /// </summary>
    /// <returns>True if it's a new conversation: the one the session was in isn't known.</returns>
    internal static bool GiveOwnConversation(TerminalSession s)
    {
        var noted = TerminalSession.IsConversationId(s.ResumeOnce) ? s.ResumeOnce : null;
        s.Info.Conversation = noted ?? Guid.NewGuid().ToString();
        return noted == null;
    }

    /// <summary>
    /// Puts the sessions named that have no project (none, or one that's gone) into a project. One given a project
    /// meanwhile, say by dragging it while the dialog was open, keeps it.
    /// </summary>
    /// <returns>How many were moved.</returns>
    internal static int GiveProject(IEnumerable<SessionInfo> sessions, IEnumerable<string> ids, IReadOnlySet<string> projects, string project)
    {
        var wanted = ids.ToHashSet();
        var moved = 0;
        foreach (var s in sessions.Where(s => wanted.Contains(s.Id) && (s.Project == null || !projects.Contains(s.Project))))
        {
            s.Project = project;
            moved++;
        }
        return moved;
    }

    private readonly System.Threading.Timer conversationTimer;
    private bool following;

    /// <summary>
    /// Follows the conversation each running Claude is in, so the session reopens that one: it changes with /clear or
    /// /resume inside Claude, and a session started with --continue only learns its conversation once Claude has picked
    /// it. Only conversations Claude has saved count (an unsaved one can't be resumed).
    /// The name the conversation is given there (/rename) becomes the session's.
    /// </summary>
    private async void FollowConversations()
    {
        if (following) return;
        var running = sessions.Values.Where(s => s.IsRunning && TerminalSession.CanTrackConversation(s.Info.Command))
            .Select(s => (Session: s, Others: OthersConversations(s))).ToList();
        if (running.Count == 0) return;
        following = true;
        try
        {
            // Off the window's thread: finding each session's processes reads the process table (on macOS, runs ps).
            // Each session on its own: one agent's files it can't make sense of mustn't stop the others being followed.
            var live = await Task.Run(() => running.Select(r => (r.Session, Id: Safely(() => r.Session.Agent?.LiveConversation(r.Session, r.Session.ProcessIds(), r.Others)))).ToList());
            var changed = false;
            // Two sessions started together in one folder could both see the same new conversation (Codex's are told
            // apart only by folder and time): the first takes it.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (s, id) in live)
                if (id != null && seen.Add(id)) changed |= AdoptConversation(s, id);
            // A name given in the agent (Claude's /rename) becomes the session's. Read after the conversations are
            // caught up, so a session moved to another (/resume) takes that one's name.
            var named = await Task.Run(() => running.Select(r => (r.Session, Name: Safely(() => AgentName(r.Session)))).ToList());
            foreach (var (s, name) in named) changed |= TakeAgentName(s, name);
            if (changed) { SaveSessions(); Post(SessionList()); }
        }
        finally
        {
            following = false;
        }
    }

    /// <summary>
    /// What reading one session's agent files gave, or null when that failed: a file it can't make sense of is logged
    /// and that session is skipped this round, instead of ending the round for every session.
    /// </summary>
    private static string? Safely(Func<string?> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Once for each failure, not every round while the file stays as it is.
            var what = "Following a session's conversation failed: " + AppLog.Describe(ex);
            if (Interlocked.Exchange(ref lastFollowError, what) != what) AppLog.Error(what);
            return null;
        }
    }

    private static string? lastFollowError;

    /// <summary>Makes <paramref name="live"/> the session's conversation (dropping --continue, which it no longer needs).</summary>
    private bool AdoptConversation(TerminalSession s, string? live)
    {
        if (!sessions.ContainsKey(s.Id) || live == null || live == s.Info.Conversation || !TerminalSession.IsConversationId(live) || !TerminalSession.CanTrackConversation(s.Info.Command)) return false;
        s.Info.Conversation = live;
        s.Info.Command = TerminalSession.StripContinue(s.Info.Command);
        return true;
    }

    /// <summary>
    /// The name the session's conversation was given in its agent (<see cref="ConversationInfo.Name"/>): "" for none,
    /// null while that isn't known (not saved yet, or an agent that doesn't keep such names apart).
    /// </summary>
    private static string? AgentName(TerminalSession s) =>
        s.Agent is { } agent && s.Info.Conversation is { } id ? agent.FindConversation(id, s.Info.Directory)?.Name?.Trim() : null;

    /// <summary>See <see cref="SessionInfo.TakeAgentName"/>.</summary>
    private bool TakeAgentName(TerminalSession s, string? name) => sessions.ContainsKey(s.Id) && s.Info.TakeAgentName(name);

    /// <summary>Catches up on the session's conversation right now (before it's stopped or restarted).</summary>
    private void CatchUpConversation(TerminalSession s)
    {
        if (s.IsRunning && AdoptConversation(s, LiveConversation(s))) SaveSessions();
    }

    /// <summary>The saved conversation the running session's agent is in now, or null when that isn't known.</summary>
    private string? LiveConversation(TerminalSession s) => s.Agent?.LiveConversation(s, s.ProcessIds(), OthersConversations(s));

    /// <summary>
    /// The conversation the rail and the Conversation tab show for a session, as it is on disk now: the one its agent is
    /// in, or null when its agent's conversations can't be read or there's none yet.
    /// </summary>
    private async Task<Conversation?> ShownConversationAsync(TerminalSession s)
    {
        if (s.Agent is not { ShowsConversation: true } agent) return null;
        // Follow the agent to the conversation it's in now, so a new session's first prompt, or the conversation
        // after /new or /clear, shows straight away rather than once the next round of following finds it.
        var pids = s.ProcessIds();
        var others = OthersConversations(s);
        var live = s.IsRunning ? await Task.Run(() => agent.LiveConversation(s, pids, others)) : null;
        if (AdoptConversation(s, live)) { SaveSessions(); Post(SessionList()); }
        // A stopped session shows the conversation it would resume, so a prompt can still be jumped to in it.
        return await Task.Run(() => agent.ReadConversation(s, pids) ?? (s.IsRunning ? null : agent.ReadSavedConversation(s)));
    }

    /// <summary>The conversations the other sessions are in, which <paramref name="s"/> can't be in.</summary>
    private HashSet<string> OthersConversations(TerminalSession s) =>
        sessions.Values.Where(x => x != s).Select(x => x.Info.Conversation).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- panels

    private readonly PanelStore panelStore = new(Path.Combine(SessionStore.AppDataFolder, "panels.json"));

    /// <summary>Messages between sessions, through the panel server's tools; which session may message which is kept in relay.json.</summary>
    private readonly RelayHub relay = new(new RelayPolicy(Path.Combine(SessionStore.AppDataFolder, "relay.json")),
        path: Path.Combine(SessionStore.AppDataFolder, "relay-messages.json"));

    /// <summary>Your answers about plugins (see PluginGrants), kept in plugin-grants.json.</summary>
    private readonly PluginGrants grants = new(Path.Combine(SessionStore.AppDataFolder, "plugin-grants.json"));
    private readonly PluginData pluginData = new(Path.Combine(SessionStore.AppDataFolder, "plugin-data"));

    /// <summary>Sessions starting and driving others (start_session and the rest); what each may do is kept in control.json.</summary>
    private SessionControl? control;

    /// <summary>The host's app thread, where everything here runs (see ControlHost.OnUi).</summary>
    private readonly int appThread;

    private SessionControl Driving => control ??= new SessionControl(
        new ControlPolicy(Path.Combine(SessionStore.AppDataFolder, "control.json")), new ControlHost(this), () => relay.Policy.Paused);

    /// <summary>What may be done, what's being asked, and the log's version, as the page reads them.</summary>
    private object ControlState() => new
    {
        rules = Driving.Policy.Rules().Select(r => new { ability = r.Ability.ToString().ToLowerInvariant(), scope = r.Scope, decision = r.Decision.ToString().ToLowerInvariant() }),
        pending = Driving.Pending().Select(SpawnAsk),
        logVersion = Driving.LogVersion,
    };

    private static object SpawnAsk(SpawnRequest r) => new
    {
        id = r.Id, from = r.From, name = r.Name, directory = r.Directory, branch = r.Branch, prompt = r.Prompt,
        conversation = r.Conversation, conversationTitle = r.ConversationTitle, restarts = r.Restarts,
    };

    /// <summary>What a server says it does (see SessionHost's welcome): resume a conversation in a session added there (findConversation, addSessions' resumePrompt).</summary>
    internal const string ResumeStart = "resume-start";

    /// <summary>What a server says it does: hold a stopped session of its own to a folder, to be started again by a session's agent (adoptSession).</summary>
    internal const string RestartHeld = "restart-held";

    /// <summary>
    /// Makes the stopped session <paramref name="s"/> one a session's agent may start again (start_session with the
    /// conversation it holds): held to <paramref name="within"/>, as a session an agent starts is, its folder checked
    /// against that with links resolved (see <see cref="PathText.Confine"/>), and <paramref name="prompt"/> typed once
    /// it's up in its conversation. For <paramref name="by"/>, the session whose agent asks (null when that's on
    /// another computer, which says <paramref name="borrowed"/>): one it didn't start itself is only borrowed, as it
    /// was again once it stops (see <see cref="SessionInfo.Borrowed"/>). Throws <see cref="InvalidOperationException"/>.
    /// </summary>
    private static void HoldToRestart(TerminalSession s, string within, string? prompt, string? by, bool borrowed)
    {
        if (s.IsRunning) throw new InvalidOperationException($"\"{s.Info.Name}\" is running, so it isn't started again.");
        if (by != null && s.Info.LentToAnother(by)) throw new InvalidOperationException($"\"{s.Info.Name}\" is borrowed by another session already, so it isn't started again for this one.");
        if (s.Info.Conversation == null || !TerminalSession.CanTrackConversation(s.Info.Command))
            throw new InvalidOperationException($"\"{s.Info.Name}\" has no conversation of its own to reopen.");
        var confined = PathText.Confine(s.Info.Directory, within)
            ?? throw new InvalidOperationException($"{s.Info.Directory} isn't inside {within} (a folder on the way leads elsewhere, or isn't there), so the session can't be started there.");
        if (borrowed) s.Info.Lend(by);
        (s.Info.Directory, s.Info.Within) = (confined.Folder, confined.Root);
        if (by != null) s.Info.StartedBy = by;
        s.FirstPromptOnce = null;   // one it never got to would start a new conversation
        s.ResumePrompt = string.IsNullOrWhiteSpace(prompt) ? null : prompt.Trim();
    }

    /// <summary>
    /// A session stopped (or isn't its borrower's to drive any more): one that was borrowed is as it was before, its
    /// owner's (see <see cref="SessionInfo.Borrowed"/>). On the app thread.
    /// </summary>
    private void GiveBack(SessionInfo info)
    {
        if (!info.GiveBack()) return;
        SaveSessions();
        Post(SessionList());
    }

    /// <summary>The session <paramref name="id"/> is going: what it borrowed stays, its owner's again. Not saved here.</summary>
    private void GiveBackFrom(string id)
    {
        foreach (var info in sessions.Values.Select(s => s.Info).Concat(serverSessions.Values.Select(x => x.Info)))
            if (info.Borrowed != null && info.StartedBy == id) info.GiveBack();
    }

    /// <summary>
    /// The saved conversation <paramref name="id"/> of whichever agent has it (any folder; <paramref name="directory"/>
    /// is where to look first), for start_session to resume; null when none has.
    /// </summary>
    internal static FoundConversation? FindConversation(string id, string directory)
    {
        if (!TerminalSession.IsConversationId(id)) return null;
        foreach (var agent in Agents.All)
            if (agent.FindConversation(id, directory) is { } c)
                return new FoundConversation(c.SessionId, agent.Id, c.Cwd, c.Title);
        return null;
    }

    /// <summary>
    /// The app's sessions as <see cref="SessionControl"/> sees and changes them, here and on servers. It calls from the
    /// panel server's threads (a session here) or the app thread (a session on a server, see AppHost.Servers), and
    /// everything is done on the app thread.
    /// </summary>
    private sealed class ControlHost(AppHost app) : IControlHost, IBindingHost
    {
        private T OnUi<T>(Func<T> f)
        {
            if (Environment.CurrentManagedThreadId == app.appThread) return f();
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            app.RunOnUi(() =>
            {
                try { done.SetResult(f()); }
                catch (Exception ex) { done.SetException(ex); }
            });
            return done.Task.GetAwaiter().GetResult();
        }

        private void OnUi(Action a) => OnUi(() => { a(); return 0; });

        private Task<T> OnUiAsync<T>(Func<Task<T>> f) => OnUi(f);

        public IReadOnlyList<ControlSession> Sessions() => OnUi(() => app.order.Select(id => app.sessions.TryGetValue(id, out var s)
            ? new ControlSession(s.Id, s.Info.Name.Length > 0 ? s.Info.Name : s.Id, s.Info.Directory, s.Info.Project, s.Info.StartedBy, s.Agent != null, s.IsRunning, null,
                s.Agent?.Id, s.Info.Conversation, CommandLike(s.Info.Command), s.Info.Borrowed != null)
            : app.serverSessions[id] is var x
                ? new ControlSession(x.Info.Id, x.Info.Name.Length > 0 ? x.Info.Name : x.Info.Id, x.Info.Directory, x.Info.Project, x.Info.StartedBy, Agents.For(x.Info.Command) != null, x.Running, x.Info.Server,
                    Agents.For(x.Info.Command)?.Id, x.Info.Conversation, CommandLike(x.Info.Command), x.Info.Borrowed != null)
                : null!).ToList());

        /// <summary>The starter's own agent and options, never a command of the agent's choosing, in a conversation of its own.</summary>
        private static string CommandLike(string command) => TerminalSession.StripContinue(TerminalSession.TakeConversation(command).Command);

        public Task<string> StartAsync(string parent, string name, string directory, string prompt, string? within, string? conversation = null, string? command = null) =>
            StartAsync(parent, name, directory, prompt, within, conversation, command, null, null);

        public Task<string> StartBoundAsync(string parent, string name, string directory, string prompt, string within, string command, SessionWork work, Func<string, Task> bound) =>
            StartAsync(parent, name, directory, prompt, within, null, command, work, bound);

        private Task<string> StartAsync(string parent, string name, string directory, string prompt, string? within, string? conversation, string? command,
            SessionWork? work, Func<string, Task>? bound) => OnUiAsync(async () =>
        {
            if (work != null && app.serverSessions.ContainsKey(parent)) throw new ControlException("Engineering runs aren't available yet for a session on a server: open the lead on this computer.");
            if (app.serverSessions.TryGetValue(parent, out var sp))
            {
                if (command != null) throw new ControlException("Collaborators aren't available yet for a session on a server: open the lead on this computer.");
                // A session on a server starts one on the same server: its folders are there.
                // The server checks the folder is really inside the allowed one (within), links resolved there; one too old
                // to check isn't asked to start it there at all.
                var c = app.ServerFor(sp.Info.Server!);
                await c.WhenSettledAsync(TimeSpan.FromSeconds(30));
                if (within != null && c.IsOnline && !c.Supports("confined-start"))
                    throw new ControlException($"LlamaTree on {c.Target} is too old to check where a new session's folder leads, so a session can't be started there. Update it first (the server's badge or its sessions' menu).");
                var before = app.serverSessions.Keys.ToHashSet();
                app.addingTo[c.Target] = sp.Info.Project;
                JsonElement made;
                try
                {
                    await c.WhenSettledAsync(TimeSpan.FromSeconds(30));
                    if (conversation != null && c.IsOnline && !c.Supports(ResumeStart)) throw TooOldToResume(c);
                    // Resuming, the prompt is typed once the conversation has reopened (a "prompt" starts a new one).
                    made = await c.RequestAsync(conversation == null
                        ? new { type = "addSessions", sessions = new object[] { new { directory, name, command = CommandLike(sp.Info.Command), prompt, within } } }
                        : new { type = "addSessions", sessions = new object[] { new { directory, name, command = CommandLike(sp.Info.Command), conversation, resumePrompt = prompt, within } } });
                }
                catch (InvalidOperationException ex) { throw new ControlException(ex.Message); }
                finally { app.addingTo.Remove(c.Target); }
                // The session the server says it made (it's in its session list by now); a server from before it said
                // so: the one new session of it here.
                var added = StartedOnServer(made, rid => app.FindServerSession(c.Target, rid),
                    app.serverSessions.Values.Where(x => !before.Contains(x.Info.Id) && x.Info.Server == sp.Info.Server));
                if (added == null) throw new ControlException($"{c.Target} didn't add the session.");
                added.Info.StartedBy = parent;
                app.SaveSessions();
                app.Post(app.SessionList());
                app.Post(new { type = "control.start", id = added.Info.Id });   // the page starts it, at its tile's size
                return added.Info.Id;
            }
            var p = app.sessions.GetValueOrDefault(parent) ?? throw new ControlException("That session isn't in LlamaTree any more.");
            if (!Directory.Exists(directory)) throw new ControlException($"{directory} doesn't exist.");
            // Every session an agent starts is held to a folder: the one it was allowed, resolved once here, the folder
            // checked against that very value, which is what's kept (and checked again as its process starts).
            var confined = PathText.Confine(directory, within ?? throw new ControlException("A started session needs the folder it's allowed."))
                ?? throw new ControlException($"{directory} isn't inside {within} (a folder on the way leads elsewhere, or isn't there), so a session can't be started there.");
            var info = new SessionInfo
            {
                Name = name, Directory = confined.Folder, Command = CommandLike(command ?? p.Info.Command), Project = p.Info.Project, StartedBy = parent,
                Within = confined.Root, AgentName = "",   // a new conversation: a name given in it later is taken
            };
            // A collaborator's agent is the person's choice (New Session), checked to be an agent when the team was made.
            if (command != null && Agents.For(info.Command) == null) throw new ControlException($"\"{command}\" isn't an AI agent LlamaTree can start.");
            if (conversation != null)
            {
                // Reopens the conversation (as one picked in the resume picker); a prompt is typed once its agent is up.
                if (!TerminalSession.CanTrackConversation(info.Command)) throw new ControlException("This session's agent can't resume a conversation from LlamaTree.");
                info.Conversation = conversation;
            }
            else if (TerminalSession.NeedsOwnConversation(info)) info.Conversation = Guid.NewGuid().ToString();
            if (work != null)
            {
                // The task is told which session is its own before there is a session: one that can't be noted isn't started.
                (info.Run, info.Attempt) = (work.Run, work.Attempt);
                await bound!(info.Id);
                if (!app.sessions.ContainsKey(parent)) throw new ControlException("That session isn't in LlamaTree any more.");
            }
            var session = app.AddSessionRuntime(info);
            if (conversation == null) session.FirstPromptOnce = prompt;
            else if (prompt.Length > 0) session.ResumePrompt = prompt;
            session.SendPromptOnce = command != null;   // a hand-off is sent, not left for someone to press Enter on
            app.SaveSessions();
            app.Post(app.SessionList());
            app.Post(new { type = "control.start", id = info.Id });   // the page starts it, at its tile's size
            if (work != null && !app.webReady) app.StartWithoutWindow(session);   // a run's worker, and no window to start it
            return info.Id;
        });

        public Task<string> RestartAsync(string parent, string id, string prompt, string within) => OnUiAsync(async () =>
        {
            if (app.serverSessions.TryGetValue(id, out var x))
            {
                // On a server: its LlamaTree holds it to the folder (checked there, where its links lead); whose it is, is
                // kept here. One this session didn't start is borrowed, here and there, until it stops.
                var c = app.ServerFor(x.Info.Server!);
                await c.WhenSettledAsync(TimeSpan.FromSeconds(30));
                if (c.IsOnline && !c.Supports(RestartHeld))
                    throw new ControlException($"LlamaTree on {c.Target} is too old to have a session's agent start a stopped session again. Update it first (the server's badge or its sessions' menu).");
                if (x.Info.LentToAnother(parent)) throw new ControlException($"\"{x.Info.Name}\" is borrowed by another session already, so it isn't started again for this one.");
                var borrowed = x.Info.Borrowed != null || x.Info.StartedBy != parent;
                JsonElement held;
                try { held = await c.RequestAsync(new { type = "adoptSession", id = x.Info.RemoteId, within, resumePrompt = prompt, borrowed }); }
                catch (InvalidOperationException ex) { throw new ControlException(ex.Message); }
                x.Info.Lend(parent, keepFolder: false);
                x.Info.StartedBy = parent;
                app.SaveSessions();
                app.Post(app.SessionList());
                app.Post(new { type = "control.start", id, restart = true });
                return held.ValueKind == JsonValueKind.String ? held.GetString()! : x.Info.Directory;
            }
            var s = app.sessions.GetValueOrDefault(id) ?? throw new ControlException("That session isn't in LlamaTree any more.");
            try { HoldToRestart(s, within, prompt, parent, borrowed: true); }   // lent only if it isn't one parent started
            catch (InvalidOperationException ex) { throw new ControlException(ex.Message); }
            app.SaveSessions();
            app.Post(app.SessionList());
            app.Post(new { type = "control.start", id, restart = true });   // the page starts it, as it would when you press Enter in it
            return s.Info.Directory;
        });

        public Task<FoundConversation?> FindConversationAsync(string parent, string id) => OnUiAsync(async () =>
        {
            if (app.serverSessions.TryGetValue(parent, out var sp))
            {
                // Its conversations are on its server: that LlamaTree looks.
                var c = app.ServerFor(sp.Info.Server!);
                await c.WhenSettledAsync(TimeSpan.FromSeconds(30));
                if (c.IsOnline && !c.Supports(ResumeStart)) throw TooOldToResume(c);
                JsonElement found;
                try { found = await c.RequestAsync(new { type = "findConversation", id, directory = sp.Info.Directory }); }
                catch (InvalidOperationException ex) { throw new ControlException(ex.Message); }
                if (found.ValueKind != JsonValueKind.Object) return null;
                string? Text(string key) => found.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                return Text("id") is { } fid && Text("agent") is { } agent ? new FoundConversation(fid, agent, Text("folder"), Text("title") ?? "") : null;
            }
            var p = app.sessions.GetValueOrDefault(parent) ?? throw new ControlException("That session isn't in LlamaTree any more.");
            var directory = p.Info.Directory;
            return await Task.Run(() => FindConversation(id, directory));
        });

        private static ControlException TooOldToResume(ServerConnection c) =>
            new($"LlamaTree on {c.Target} is too old to resume a conversation in a session started there. Update it first (the server's badge or its sessions' menu).");

        public Task<string> AddWorktreeAsync(string parent, string branch) => OnUiAsync(async () =>
        {
            if (app.serverSessions.TryGetValue(parent, out var sp)) return await ServerWorktreeAsync(sp, branch);
            var p = app.sessions.GetValueOrDefault(parent) ?? throw new ControlException("That session isn't in LlamaTree any more.");
            var root = await GitService.GetTopLevelAsync(p.RepoRoot ?? p.Info.Directory)
                ?? throw new ControlException("This session's folder isn't in a Git repository, so there's no worktree to make; give a folder instead.");
            root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var slug = System.Text.RegularExpressions.Regex.Replace(branch, "[^A-Za-z0-9._-]+", "-").Trim('-', '.');
            var path = $"{root}-{(slug.Length > 0 ? slug : "worktree")}";
            for (var i = 2; Directory.Exists(path) || File.Exists(path); i++) path = $"{root}-{slug}-{i}";
            var result = await GitService.AddWorktreeAsync(root, path, branch, null);
            if (!result.Ok) throw new ControlException(string.IsNullOrWhiteSpace(result.Error) ? "git couldn't make the worktree." : result.Error.Trim());
            return path;
        });

        /// <summary>
        /// A new worktree of a server session's repository, beside it on the server (its folder's name with the branch's
        /// after it, numbered if that's taken), made by the server's LlamaTree as for its own sessions.
        /// </summary>
        private async Task<string> ServerWorktreeAsync(ServerSession sp, string branch)
        {
            var root = sp.RepoRoot?.TrimEnd('/')
                ?? throw new ControlException("This session's folder isn't in a Git repository (or its server hasn't said yet), so there's no worktree to make; give a folder instead.");
            var c = app.ServerFor(sp.Info.Server!);
            var slug = System.Text.RegularExpressions.Regex.Replace(branch, "[^A-Za-z0-9._-]+", "-").Trim('-', '.');
            var name = root[(root.LastIndexOf('/') + 1)..] + "-" + (slug.Length > 0 ? slug : "worktree");
            var parentDir = root[..Math.Max(root.LastIndexOf('/'), 1)];
            try
            {
                // What's already beside it there, to pick a free name.
                var listing = await c.RequestAsync(new { type = "fs.list", path = parentDir });
                var taken = listing.TryGetProperty("entries", out var entries)
                    ? entries.EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToHashSet(StringComparer.Ordinal) : [];
                var pick = name;
                for (var i = 2; taken.Contains(pick); i++) pick = $"{name}-{i}";
                var path = parentDir.TrimEnd('/') + "/" + pick;
                var made = await c.RequestAsync(new { type = "worktree.add", id = sp.Info.RemoteId, branch, path, @base = (string?)null });
                return made.ValueKind == JsonValueKind.String ? made.GetString()! : path;
            }
            catch (InvalidOperationException ex) { throw new ControlException(ex.Message); }
        }

        // Typed by the page, as you would: a session on a server gets it there. A session here that isn't running (a
        // team's collaborator, stopped since its last step) is started first, and gets the prompt once its agent is up.
        public void TypePrompt(string id, string text) => app.RunOnUi(() =>
        {
            if (app.sessions.GetValueOrDefault(id) is { IsRunning: false } stopped)
            {
                (stopped.ResumePrompt, stopped.SendPromptOnce) = (text, true);
                app.Post(new { type = "control.start", id, restart = true });
                return;
            }
            app.Post(new { type = "control.prompt", id, text });
        });

        public void SendKeys(string id, string keys) => app.RunOnUi(() =>
        {
            if (app.sessions.GetValueOrDefault(id) is { } s) s.Write(keys);
            else if (app.serverSessions.GetValueOrDefault(id) is { } x && app.servers.GetValueOrDefault(x.Info.Server!) is { IsOnline: true } c)
                c.Send(JsonSerializer.Serialize(new { type = "input", id = x.Info.RemoteId, data = keys }, JsonOptions));
        });

        public void Stop(string id) => app.RunOnUi(() =>
        {
            if (app.serverSessions.GetValueOrDefault(id) is { } x)
            {
                if (app.servers.GetValueOrDefault(x.Info.Server!) is { IsOnline: true } c)
                    _ = c.RequestAsync(new { type = "stop", id = x.Info.RemoteId }).ContinueWith(_ => { }, TaskScheduler.Default);
                return;
            }
            if (app.sessions.GetValueOrDefault(id) is not { } s) return;
            app.CatchUpConversation(s);
            app.NoteRunning(s, false);
            app.GiveBack(s.Info);
            if (!s.Stop()) return;
            app.FlushOutput();
            app.Post(new { type = "exited", id, code = (int?)null });
            app.RunningChanged?.Invoke();
        });

        public void Return(string id) => OnUi(() =>
        {
            if (app.sessions.GetValueOrDefault(id) is { } s) app.GiveBack(s.Info);
            else if (app.serverSessions.GetValueOrDefault(id) is { Info.Borrowed: not null } x)
            {
                // Its server holds it to the folder until it stops there, or is told it's given back.
                if (app.servers.GetValueOrDefault(x.Info.Server!) is { IsOnline: true } c)
                    _ = c.RequestAsync(new { type = "returnSession", id = x.Info.RemoteId }).ContinueWith(_ => { }, TaskScheduler.Default);
                app.GiveBack(x.Info);
            }
        });

        public void Remove(string id) => OnUi(() =>
        {
            if (app.sessions.GetValueOrDefault(id) is { } s)
            {
                app.RemoveSession(s);
                return;
            }
            if (app.serverSessions.GetValueOrDefault(id) is not { } x) return;
            // Removed on its server too, as when you close it (one that can't be reached keeps it, and shows it again).
            if (app.servers.GetValueOrDefault(x.Info.Server!) is { IsOnline: true } c)
                _ = c.RequestAsync(new { type = "removeSession", id = x.Info.RemoteId }).ContinueWith(_ => { }, TaskScheduler.Default);
            app.ForgetServerSession(x);
            app.ForgetPanels(id);
            app.SaveSessions();
            app.Post(app.SessionList());
        });

        public SessionReport? Report(string id)
        {
            // A session on a server: its conversation is there (what it shows comes through its terminal and status).
            // The session's process is read on the app thread, as everywhere; its conversation file off it.
            var (s, running, pids) = OnUi(() => app.sessions.GetValueOrDefault(id) is { } x ? ((TerminalSession?)x, x.IsRunning, (int[]?)x.ProcessIds()) : (null, false, null));
            var agent = s?.Agent;
            if (s == null || agent == null) return null;
            var conv = (running && pids != null ? agent.ReadConversation(s, pids) : null) ?? agent.ReadSavedConversation(s);
            if (conv?.Turns.LastOrDefault() is not { } turn) return null;
            var said = turn.Items.Where(i => i.Kind == "text").Select(i => i.Text).ToList();
            var last = turn.Items.LastOrDefault();
            return new SessionReport(turn.Prompt, said.Count > 0 ? string.Join("\n\n", said) : null,
                last?.Kind == "tool" ? $"{last.Tool}: {last.Text}" : null);
        }
    }

    private List<RelayPeer> RelayPeers()
    {
        // A session counts in a project only while that project exists (as the page shows it), for plugins' projects too.
        string? ProjectOf(SessionInfo s) => projects.Any(p => p.Id == s.Project) ? s.Project : null;
        var list = order.Where(sessions.ContainsKey).Select(id => sessions[id]).Where(s => s.Agent != null).Select(s => new RelayPeer(
            s.Id, s.Info.Name.Length > 0 ? s.Info.Name : s.Id, ProjectOf(s.Info), projects.FirstOrDefault(p => p.Id == s.Info.Project)?.Name,
            s.Agent?.Name, s.IsRunning)).ToList();
        // Sessions on servers too: their tool calls are answered here while their server is connected (AppHost.Servers).
        list.AddRange(order.Where(serverSessions.ContainsKey).Select(id => serverSessions[id]).Where(x => Agents.For(x.Info.Command) != null).Select(x => new RelayPeer(
            x.Info.Id, x.Info.Name.Length > 0 ? x.Info.Name : x.Info.Id, ProjectOf(x.Info), projects.FirstOrDefault(p => p.Id == x.Info.Project)?.Name,
            Agents.For(x.Info.Command)?.Name, x.Running)));
        // Plugins allowed to message sessions take part too, as "plugin:<id>" (see PluginGrants.RelayGate).
        list.AddRange(plugins.Values.Where(p => p.Access.Contains("message") && grants.State(p.Id, "message") == "allow")
            .Select(p => new RelayPeer(PluginGrants.PeerPrefix + p.Id, p.Title, null, null, "Plugin", true, p.Inbox)));
        return list;
    }

    /// <summary>Your answers about plugins, as the page reads them.</summary>
    private object GrantsMessage() => new
    {
        type = "plugins.grants",
        grants = grants.Snapshot().ToDictionary(x => x.Key, x => new
        {
            allowed = grants.Allowed(x.Key), denied = x.Value.Denied, projects = x.Value.Projects, hidden = x.Value.Hidden, changed = x.Value.Changed,
        }),
    };

    /// <summary>The rules, whether messages are paused, what's waiting for your answer, and each session's unread count.</summary>
    private object RelayState() => new
    {
        paused = relay.Policy.Paused,
        rules = relay.Policy.Rules().Select(r => new { from = r.From, to = r.To, decision = r.Decision.ToString().ToLowerInvariant() }),
        waiting = relay.Waiting().Select(w => new { from = w.From, to = w.To, count = w.Count }),
        unread = sessions.Keys.Select(id => (id, n: relay.Unread(id))).Where(x => x.n > 0).ToDictionary(x => x.id, x => x.n),
        logVersion = relay.LogVersion,
    };

    private static RelayDecision ParseDecision(string s) => s switch
    {
        "allow" => RelayDecision.Allow,
        "deny" => RelayDecision.Deny,
        "ask" => RelayDecision.Ask,
        _ => throw new ArgumentException($"There's no decision \"{s}\"."),
    };
    private PanelServer? panelServer;
    private PanelMcp? mcp;   // the tools sessions call (panels, messages), here and on servers (see AppHost.Servers)

    private static string PanelConfigFolder => Path.Combine(SessionStore.AppDataFolder, "panels");

    private static string PluginFolder => Path.Combine(SessionStore.AppDataFolder, "plugins");

    /// <summary>Themes of your own (see <see cref="Themes.ThemeCatalog"/>); the app's own are in wwwroot/themes.</summary>
    private static string ThemeFolder => Path.Combine(SessionStore.AppDataFolder, "themes");
    private static string BuiltInThemeFolder => Path.Combine(AppFiles.Folder, "wwwroot", "themes");

    /// <summary>Where Get plugins unpacks a plugin before it goes in the plugins folder (beside it, so it moves rather than copies).</summary>
    private static string GalleryStaging => Path.Combine(SessionStore.AppDataFolder, "downloads");
    private readonly Dictionary<string, PluginInfo> plugins = [];

    /// <summary>
    /// Reads the plugins folder and gives each plugin its address, where the window serves its folder (see
    /// <see cref="IHostWindow.ServePlugin"/>).
    /// </summary>
    private (List<PluginInfo> Found, List<string> Problems) LoadPlugins()
    {
        var (found, problems) = PluginCatalog.Load(PluginFolder);
        AddServerPlugins(found, problems);   // and connected servers' (see AppHost.Servers)
        foreach (var gone in plugins.Keys.Except(found.Select(p => p.Id)).ToList())
        {
            window.StopServingPlugin(gone);
            plugins.Remove(gone);
        }
        foreach (var p in found)
        {
            if (!plugins.TryGetValue(p.Id, out var had) || had.Folder != p.Folder)
                window.ServePlugin(p);
            plugins[p.Id] = p;
        }
        return (found, problems);
    }

    private void StartPanels()
    {
        panelStore.KeepOwners(order);
        panelStore.Changed += change => RunOnUi(() => Post(PanelsMessage(change)));
        relay.Policy.KeepSessions(order);
        // Check the answers against the plugins folder before anything goes by them; servers' plugins join at the first
        // plugins.list, and until then are allowed nothing (PluginGrants.State).
        grants.Reconcile(PluginCatalog.Load(PluginFolder).Plugins);
        relay.Gate = grants.RelayGate;
        // What an engineering run keeps apart stays apart whichever way a message is sent, and for one that waited
        // for your answer too. The runs are read when a message is sent: they are opened below.
        relay.Refusal = (from, to) => engineering?.Contact(from.Id, to.Id);
        relay.SetPeers(RelayPeers());
        // Answers about plugins change which plugins take part in messages, so the peers are read again too.
        grants.Changed += () => RunOnUi(() => { relay.SetPeers(RelayPeers()); Post(GrantsMessage()); });
        // The state first, so the page has the message waiting by the time it asks you about it.
        relay.Asked += ask => RunOnUi(() => { Post(new { type = "relay", state = RelayState() }); Post(new { type = "relay.ask", from = ask.From, to = ask.To }); });
        relay.Delivered += m => RunOnUi(() => Post(new { type = "relay.message", to = m.To, from = m.From, unread = relay.Unread(m.To) }));
        relay.Changed += () => RunOnUi(() => Post(new { type = "relay", state = RelayState() }));
        relay.Policy.Changed += () => RunOnUi(() => Post(new { type = "relay", state = RelayState() }));
        Driving.Policy.Keep(order, projects.Select(p => p.Id));
        Driving.Asked += r => RunOnUi(() => Post(new { type = "control.ask", request = SpawnAsk(r) }));
        Driving.Settled += id => RunOnUi(() => Post(new { type = "control.settled", id }));
        Driving.Changed += () => RunOnUi(() => Post(new { type = "control", state = ControlState() }));
        Driving.Policy.Changed += () => RunOnUi(() => Post(new { type = "control", state = ControlState() }));
        teams = StartTeams();
        engineering = StartEngineering(teams);   // its runs are read and held before any agent's call is taken
        mcp = new PanelMcp(panelStore, relay, Driving, teams, ShowWorkflowDraft, engineering);
        // A first prompt that couldn't go on the command line is typed once Claude is up (it connects as it starts).
        mcp.Initialized += id => RunOnUi(async () =>
        {
            Post(new { type = "agent.ready", id });   // the page tells a session it woke of its messages once it's up
            if (!sessions.TryGetValue(id, out var s) || s.PromptToType is not { } prompt) return;
            s.PromptToType = null;
            var send = s.SendPromptOnce;   // a team's hand-off or briefing: sent too
            s.SendPromptOnce = false;
            await Task.Delay(1500);
            Post(new { type = "typePrompt", id, text = prompt, send });
        });
        // A session's token is in its --mcp-config file: only this user may read it (folders from before were 0755).
        PrivateFiles.Tighten(SessionStore.AppDataFolder);
        PrivateFiles.Tighten(PanelConfigFolder, "mcp-*.json");
        try { panelServer = PanelServer.TryStart(mcp); }
        catch (Exception ex) { AppLog.Error("Panels couldn't start (sessions start without them): " + AppLog.Describe(ex)); }
        // Shown among another computer's sessions: its window answers the sessions' tool calls while it's attached.
        if (panelServer != null) panelServer.ForwardToolCall = (session, m) => Remote != null && !IsTeamToolCall(m) ? window.ForwardToolCall(session, m) : null;
    }

    /// <summary>Whether a tools/call is for a team tool: those are answered here, where the team and its sessions are.</summary>
    private static bool IsTeamToolCall(JsonElement message) =>
        message.TryGetProperty("params", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("name", out var n) &&
        n.ValueKind == JsonValueKind.String && n.GetString()!.StartsWith("team_", StringComparison.Ordinal);

    private object PanelsMessage(PanelChange? change = null) => new
    {
        type = "panels",
        panels = panelStore.Snapshot(),
        closed = panelStore.Closed().Select(p => new { owner = p.Owner, id = p.Id, title = p.Title }),
        changed = change?.Id == null ? null : new { owner = change.Owner, id = change.Id, created = change.Created },
    };

    /// <summary>
    /// For an agent whose panels are registered in its own settings: registers the bridge before its first session
    /// starts (see <see cref="Panels.PanelRegistration"/>). False if the session was removed meanwhile.
    /// </summary>
    /// <summary>
    /// What a start waits for: the panel server registered (<see cref="PanelsReady"/>), and, for a session that would
    /// start a new conversation, whether its agent can be given the session's name for it (<see cref="NameOptionSupport"/>,
    /// asked once for each program). False if the session was removed meanwhile.
    /// </summary>
    private async Task<bool> AgentReady(TerminalSession s)
    {
        if (!await PanelsReady(s)) return false;
        if (s.Agent is { ChoosesConversationId: true } agent && s.Info.Conversation != null)
            await NameOptionSupport.EnsureAsync(agent, s.Info.Command);
        return sessions.TryGetValue(s.Id, out var now) && now == s;
    }

    /// <summary>
    /// Starts the session's process, saving what the start noted about its conversation's name (given on the command
    /// line, owed, or a rename passed on; see <see cref="TerminalSession.Start"/>).
    /// </summary>
    private void StartProcess(TerminalSession s, JsonElement msg)
    {
        // Its conversation is being rewritten for the new folder: what it wrote meanwhile would be lost in the swap.
        if (movingSessions.Contains(s.Id))
            throw new InvalidOperationException($"“{s.Info.Name}” is moving to another folder. Start it again once the move has finished.");
        var i = s.Info;
        var before = (i.AgentName, i.AgentNameOf, i.RenamedTo, i.RenamedConversation);
        StartAndTell(
            () => s.Start(Int(msg, "cols"), Int(msg, "rows"), OptStr(msg, "theme"), PanelLinkFor(s)),
            // Every process of a session is started here. A run whose reviewer this is counts on what it is started
            // with, each time: told now, so a start without its guard is known of even if the next one has it again.
            // Whatever session it is: the runs know which sessions have a go of theirs under way.
            () => { if (engineering is { } runs) _ = runs.StartedAsync(s.Id, WorkerSessions.Of(s)); },
            () => { if (before != (i.AgentName, i.AgentNameOf, i.RenamedTo, i.RenamedConversation) && sessions.ContainsKey(s.Id)) SaveSessions(); });
    }

    /// <summary>
    /// The order a session's process is started in: <paramref name="start"/>; then, only when that didn't throw (the
    /// process is running), <paramref name="started"/>, which tells whoever counts on what the session was started
    /// with; then <paramref name="keep"/>, which saves what the start noted and is done whether or not it started.
    /// Telling comes first and nothing stands between it and the start, so a save that throws (a full disk) can't leave
    /// a process running that nobody was told of; and keeping is done though telling throws.
    /// </summary>
    internal static void StartAndTell(Action start, Action started, Action keep)
    {
        var running = false;
        try
        {
            start();
            running = true;
        }
        finally
        {
            try { if (running) started(); }
            finally { keep(); }
        }
    }

    private async Task<bool> PanelsReady(TerminalSession s)
    {
        if (panelServer == null || s.Agent is not { Panels: Sessions.PanelConnection.Registered } agent) return true;
        await Panels.PanelRegistration.EnsureAsync(agent, s.Info.Directory);
        return sessions.TryGetValue(s.Id, out var now) && now == s;
    }

    /// <summary>
    /// How the session reaches the panel server (this run's port and the session's token), writing Claude's --mcp-config
    /// file; null if panels are unavailable.
    /// </summary>
    private PanelLink? PanelLinkFor(TerminalSession s)
    {
        if (panelServer == null) return null;
        var link = new PanelLink(null, panelServer.Url, panelServer.TokenFor(s.Id));
        if (s.Agent?.PanelsFromFile != true) return link;   // configured on its command line, if at all
        try
        {
            PrivateFiles.CreateDirectory(PanelConfigFolder);
            var path = Path.Combine(PanelConfigFolder, $"mcp-{s.Id}.json");
            PrivateFiles.WriteAllText(path, panelServer.ConfigJson(s.Id));   // 0600: it holds the session's token
            return link with { ConfigFile = path };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void ForgetPanels(string sessionId)
    {
        panelServer?.Forget(sessionId);
        var kept = KeptIds;
        panelStore.KeepOwners(kept);
        relay.Policy.KeepSessions(kept);
        Driving.Policy.Keep(kept, projects.Select(p => p.Id));
        Driving.Forget(sessionId);
        teams?.Keep(kept);   // a lead takes its team with it; a collaborator is started afresh when next asked
        try { File.Delete(Path.Combine(PanelConfigFolder, $"mcp-{sessionId}.json")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>After an update, sessions carry on in the conversations they were in (read once, then deleted).</summary>
    private void ApplyResumeAfterUpdate()
    {
        try
        {
            var file = new FileInfo(ResumeFile);
            if (!file.Exists) return;
            var fresh = DateTime.UtcNow - file.LastWriteTimeUtc < TimeSpan.FromMinutes(30);   // an old note is stale
            var map = fresh ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file.FullName)) : null;
            file.Delete();
            foreach (var (id, conversation) in map ?? [])
                if (sessions.TryGetValue(id, out var s)) s.ResumeOnce = conversation;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Sessions just start as they normally would.
        }
    }

    /// <summary>
    /// The accent colour and app mode, as a message for the page (Windows reports both; elsewhere the page follows the
    /// system's light or dark). The window sends it too, when Windows says they've changed.
    /// </summary>
    public static string AccentMessage() =>
        JsonSerializer.Serialize(new { type = "accent", palette = AccentColors.Read(), lightApps = AccentColors.AppsUseLightTheme() }, JsonOptions);

    /// <summary>A window has attached: it serves the plugins again, and shows the sessions once its page says it's ready.</summary>
    public void Attached()
    {
        webReady = false;
        foreach (var p in plugins.Values) window.ServePlugin(p);
    }

    /// <summary>The window has gone: sessions run on, their output kept in <see cref="tails"/> for the next one.</summary>
    public void Detached()
    {
        webReady = false;
        lock (pendingOutput) pendingOutput.Clear();
        uploads.AbandonAll();
        WindowGoneForWorkers();
    }

    /// <summary>The app is ending: stop the sessions, each noting the conversation it's in so it reopens there. Once only.</summary>
    public void Shutdown()
    {
        if (shutDown) return;
        shutDown = true;
        flushTimer.Dispose();
        conversationTimer.Dispose();
        countTimer.Dispose();
        foreach (var s in sessions.Values) CatchUpConversation(s);   // so each reopens where it was
        foreach (var s in sessions.Values) s.Dispose();
        panelServer?.Dispose();
        DisposeServers();
        relay.Flush();   // unread and waiting messages, for next time
    }

    /// <summary>
    /// What closing the window asks when sessions are running: keep them running without the window, or stop them. Stopping
    /// loses nothing: Claude keeps every conversation and the sessions come back with the app (a Claude session starts
    /// when it's first opened), so say that (and which of them carry on their conversation) rather than that they'll be
    /// "terminated".
    /// </summary>
    internal static string CloseMessage(IReadOnlyCollection<TerminalSession> running)
    {
        var n = running.Count;
        var carryOn = running.Count(s => TerminalSession.CarriesOnConversation(s.Info));
        var fresh = n - carryOn;
        var sessionsAre = n == 1 ? "1 session is" : $"{n} sessions are";
        var restart = (carryOn, fresh) switch
        {
            (_, 0) => n == 1
                ? "It comes back the next time you open LlamaTree and picks up where it left off."
                : "They come back the next time you open LlamaTree and pick up where they left off.",
            (0, _) => n == 1
                ? "It comes back the next time you open LlamaTree, with a new conversation (the current one can be reopened with \"Resume a different conversation…\")."
                : "They come back the next time you open LlamaTree, with new conversations (the current ones can be reopened with \"Resume a different conversation…\").",
            _ => $"They come back the next time you open LlamaTree: {carryOn} pick{(carryOn == 1 ? "s" : "")} up where {(carryOn == 1 ? "it" : "they")} left off, " +
                 $"{fresh} start{(fresh == 1 ? "s" : "")} a new conversation (the current one can be reopened with \"Resume a different conversation…\").",
        };
        return $"{sessionsAre} running.\n\n" +
               $"Kept running, {(n == 1 ? "it carries" : "they carry")} on without the window and {(n == 1 ? "is" : "are")} here when you open LlamaTree again.\n\n" +
               $"Stopping {(n == 1 ? "it" : "them")} loses nothing: Claude keeps every conversation. {restart} Anything Claude is in the middle of will be interrupted.";
    }

    // ---------------------------------------------------------------- sessions

    private TerminalSession AddSessionRuntime(SessionInfo info)
    {
        info.Slot ??= SessionSlots.Free(Infos());   // a new session: the lowest Ctrl+1…9 free (saved ones have theirs)
        var s = new TerminalSession(info);
        var tail = tails[info.Id] = new OutputTail();
        s.Output += (session, text) =>
        {
            tail.Append(text);
            lock (pendingOutput)
            {
                if (!webReady)
                {
                    unseen.Add(session.Id);   // no page to send it to: the tail keeps it for the next window
                    return;
                }
                if (!pendingOutput.TryGetValue(session.Id, out var sb)) pendingOutput[session.Id] = sb = new StringBuilder();
                sb.Append(text);
            }
        };
        s.Exited += (session, code, generation) => RunOnUi(() =>
        {
            // A process that exited just as the session was restarted must not mark the new one as exited. Both this
            // check and restart run on the UI thread, so the comparison can't race a Start.
            if (generation != session.Generation) return;
            FlushOutput();
            // Lent to another session's agent when it ended: never closed for quitting (see RemoveSession).
            session.ExitedLent = session.Info.Borrowed != null;
            Post(new { type = "exited", id = session.Id, code, lent = session.ExitedLent });
            GiveBack(session.Info);   // borrowed by another session's agent until it stopped
            RunningChanged?.Invoke();
            // Quit on its own (/exit): no longer in use. Not straight away: signing out ends the sessions' programs
            // too, perhaps before this app, and those still count as running when it closed.
            if (code == 0)
                _ = Task.Delay(TimeSpan.FromSeconds(10)).ContinueWith(_ => RunOnUi(() =>
                {
                    if (generation == session.Generation && !session.IsRunning) NoteRunning(session, false);
                }), TaskScheduler.Default);
        });
        s.StatusChanged += (session, status) => RunOnUi(() => Post(StatusMessage(session, status)));
        sessions[info.Id] = s;
        order.Add(info.Id);
        _ = s.InitGitAsync();
        return s;
    }

    /// <summary>
    /// For an agent that serves its own API (OpenCode), follows it while this start of the session runs: the page is told
    /// what it's doing ("agent.state", taken as an OSC 7501 state), and its conversation is read from it.
    /// </summary>
    private void FollowAgent(TerminalSession s)
    {
        if (s.Server is not { } server || s.Agent is not { } agent) return;
        var id = s.Id;
        _ = Task.Run(() => agent.Follow(server, () => s.IsRunning && s.Server == server,
            state => RunOnUi(() => { if (s.Server == server) Post(new { type = "agent.state", id, state }); })));
    }

    /// <summary>
    /// Moves the session's folder on disk to <paramref name="to"/> (see <see cref="FolderMove"/>), and every session here
    /// in that folder or inside it with it, their agents' saved conversations included. Their programs hold the folder, so
    /// running ones are stopped first, and only when <paramref name="stop"/> says the person agreed; otherwise nothing
    /// happens and the page is told which are running.
    /// </summary>
    private async Task MoveSessionFolderAsync(TerminalSession s, string to, bool stop)
    {
        // One move at a time: a second one, of the folder the first has just put in place, could take the same
        // sessions, and the first's end would let them start while the second still rewrites their conversations.
        // Checked and taken on the app's thread before anything is awaited, so two can't both get past it.
        await folderMoves.RunAsync(() => MoveOneSessionFolderAsync(s, to, stop));
    }

    /// <summary>The folder move under way (<see cref="MoveSessionFolderAsync"/>), conversations included: one at a time.</summary>
    private readonly OneAtATime folderMoves = new("Another folder is still moving. Try again once it has finished.");

    private async Task MoveOneSessionFolderAsync(TerminalSession s, string to, bool stop)
    {
        var from = PathText.TrimEnd(Path.GetFullPath(s.Info.Directory));
        if (FolderMove.Problem(from, to) is { } problem) throw new InvalidOperationException(problem);
        to = PathText.TrimEnd(Path.GetFullPath(to));
        var moving = sessions.Values.Where(x => FolderMove.Inside(x.Info.Directory, from)).ToList();
        // A session another session's agent started is held to the folder it was allowed (see SessionInfo.Within).
        string Moved(string path) => FolderMove.Inside(path, from) ? FolderMove.Rebase(path, from, to) : path;
        if (moving.FirstOrDefault(x => x.Info.Within is { } within && !FolderMove.Inside(Moved(x.Info.Directory), Moved(within))) is { } held)
            throw new InvalidOperationException($"“{held.Info.Name}” was started by another session and has to stay inside {held.Info.Within}, so the folder can't move there.");
        var running = moving.Where(x => x.IsRunning).ToList();
        if (running.Count > 0 && !stop)
            throw new InvalidOperationException($"Stop {string.Join(", ", running.Select(x => $"“{x.Info.Name}”"))} first: {(running.Count == 1 ? "its program has" : "their programs have")} the folder open.");
        foreach (var x in running)
        {
            CatchUpConversation(x);
            NoteRunning(x, false);
            GiveBack(x.Info);
            if (x.Stop()) Post(new { type = "exited", id = x.Id, code = (int?)null });
        }
        if (running.Count > 0)
        {
            FlushOutput();
            RunningChanged?.Invoke();
        }
        // Every session's Git watch lets go: one in another worktree of a repository being moved watches inside it too.
        foreach (var x in sessions.Values) x.StopGitWatch();
        // None of them starts until the move, conversations included, has finished (see StartProcess).
        foreach (var x in moving) movingSessions.Add(x.Id);
        try
        {
            await FolderMove.MoveAsync(from, to);
            foreach (var x in moving)
            {
                x.Info.Directory = Moved(x.Info.Directory);
                if (x.Info.Within is { } within) x.Info.Within = Moved(within);
                if (x.Info.Borrowed is { } lent)
                    x.Info.Borrowed = new SessionLoan(lent.StartedBy, lent.Within is { } w ? Moved(w) : null, lent.Directory is { } d ? Moved(d) : null);
            }
            // A session a folder above may show a repository in it (see SessionInfo.GitRepo).
            foreach (var x in sessions.Values) if (x.Info.GitRepo is { } repo) x.Info.GitRepo = Moved(repo);
            SaveSessions();
            Post(SessionList());
            // The conversations can take a moment (a long one is rewritten); the session's place is already saved.
            await Task.Run(() =>
            {
                foreach (var agent in Agents.All)
                    if (agent.Conversations is { MovesWithFolder: true } store) store.MoveFolder(from, to);
            });
        }
        finally
        {
            foreach (var x in moving) movingSessions.Remove(x.Id);
            foreach (var x in sessions.Values.ToList()) _ = x.InitGitAsync();
        }
    }

    /// <summary>The sessions whose folder is moving, which can't start until it has (see MoveFolder).</summary>
    private readonly HashSet<string> movingSessions = [];

    /// <summary>
    /// Removes a session here: its process ends, its panels go with it (its conversation stays, to resume).
    /// <paramref name="quit"/>: the page closes it because its program quit on its own (/exit), which a session still
    /// running can't have. It goes at once, but stays saved, with its panels, for <see cref="QuitGrace"/>: signing out
    /// ends the sessions' programs too, perhaps before this app, and those must come back with it. Meanwhile Undo
    /// (reopenSession) brings it back.
    /// </summary>
    private bool RemoveSession(TerminalSession s, bool quit = false)
    {
        if (quit && s.IsRunning) return false;   // started again meanwhile
        // Lent when it quit: close_session promises a borrowed tab is never removed, and quitting must not do it either.
        if (quit && s.ExitedLent) return false;
        CatchUpConversation(s);
        var at = order.IndexOf(s.Id);
        s.Dispose();
        sessions.Remove(s.Id);
        order.Remove(s.Id);
        tails.Remove(s.Id);
        repaint.Remove(s.Id);
        GiveBackFrom(s.Id);
        RunningChanged?.Invoke();
        if (quit)
        {
            var closed = quitClosed[s.Id] = new QuitClosed(s.Info, at);
            _ = Task.Delay(QuitGrace).ContinueWith(_ => RunOnUi(() =>
            {
                if (quitClosed.GetValueOrDefault(s.Id) != closed) return;   // brought back meanwhile
                quitClosed.Remove(s.Id);
                SaveSessions();
                ForgetPanels(s.Id);
            }), TaskScheduler.Default);
        }
        else
        {
            SaveSessions();
            ForgetPanels(s.Id);
        }
        Post(SessionList());
        return true;
    }

    /// <summary>A session closed because its program quit, until <see cref="QuitGrace"/> has passed: where it was in the list.</summary>
    private sealed record QuitClosed(SessionInfo Info, int At);

    private readonly Dictionary<string, QuitClosed> quitClosed = [];

    /// <summary>How long a session closed because its program quit stays saved (and can be brought back): see RemoveSession.</summary>
    internal static readonly TimeSpan QuitGrace = TimeSpan.FromSeconds(10);

    /// <summary>The sessions whose settings and panels are kept: those here, and those just closed because their program quit.</summary>
    private HashSet<string> KeptIds => [.. order, .. quitClosed.Keys];

    /// <summary>Brings back a session closed because its program quit, where it was, while it still can be (Undo).</summary>
    private void ReopenSession(string id)
    {
        if (!quitClosed.Remove(id, out var closed))
            throw new InvalidOperationException("It can't be brought back now. Resume its conversation from New session.");
        // Its Ctrl+number went to the next new session once it closed: if one took it meanwhile, it gets a free one.
        if (closed.Info.Slot is > 0 and var slot && Infos().Any(i => i.Slot == slot)) closed.Info.Slot = null;
        AddSessionRuntime(closed.Info);
        order.Remove(id);
        order.Insert(Math.Clamp(closed.At, 0, order.Count), id);
        SaveSessions();
        Post(SessionList());
    }

    private void SaveSessions() => SessionStore.Save(WithClosed(Infos().ToList(), quitClosed.Values.Select(c => (c.Info, c.At))));

    /// <summary>Every session's saved details, local and on servers, in their order.</summary>
    private IEnumerable<SessionInfo> Infos() => order.Select(id => sessions.TryGetValue(id, out var s) ? s.Info : serverSessions[id].Info);

    /// <summary>A session's saved details by the id in <paramref name="msg"/>, whether it runs here or on a server.</summary>
    private SessionInfo InfoOf(JsonElement msg) =>
        sessions.TryGetValue(Str(msg, "id"), out var s) ? s.Info
        : serverSessions.TryGetValue(Str(msg, "id"), out var ss) ? ss.Info
        : throw new KeyNotFoundException("Unknown session");

    /// <summary>
    /// The sessions to save: <paramref name="kept"/>, with the ones just closed because their program quit put back where
    /// they were (see RemoveSession).
    /// </summary>
    internal static List<T> WithClosed<T>(List<T> kept, IEnumerable<(T Item, int At)> closed)
    {
        foreach (var (item, at) in closed.OrderBy(c => c.At)) kept.Insert(Math.Clamp(at, 0, kept.Count), item);
        return kept;
    }

    private object SessionList()
    {
        relay.SetPeers(RelayPeers());   // the list goes out whenever sessions or projects change
        grants.Keep(KeptIds, projects.Select(p => p.Id).ToHashSet());
        return SessionListMessage();
    }

    private object SessionListMessage() => new
    {
        type = "sessions",
        agents = Agents.All.Select(a => a.Describe()),
        suggestFallback = HeadlessAgent.FallbackName,
        projects = projects.Select(p => new { id = p.Id, name = p.Name, color = p.Color, startWithApp = p.StartWithApp }),
        sessions = order.Select(id => sessions.TryGetValue(id, out var s) ? (s.Info, s.IsRunning) : (serverSessions[id].Info, serverSessions[id].Running)).Select(x => new
        {
            id = x.Info.Id,
            name = x.Info.Name,
            directory = x.Info.Directory,
            command = x.Info.Command,
            project = x.Info.Project,
            color = x.Info.Color,
            conversation = x.Info.Conversation,
            running = x.Item2,
            server = x.Info.Server,
            startedBy = x.Info.StartedBy,
            borrowed = x.Info.Borrowed != null,   // startedBy only drives it until it stops (see SessionInfo.Borrowed)
            startWithApp = x.Info.StartWithApp,
            slot = x.Info.Slot ?? 0,
            pinned = x.Info.Pinned,
            autoStart = startWithApp.Contains(x.Info.Id),   // start now, rather than when first opened
        }),
        servers = ServersState(),
    };

    /// <summary>A project id from the page, or null for "no project" (empty or unknown ids included).</summary>
    private string? ProjectId(JsonElement e, string name = "project") =>
        OptStr(e, name) is { Length: > 0 } id && projects.Any(p => p.Id == id) ? id : null;

    private static string ProjectName(JsonElement msg) =>
        Str(msg, "name").Trim() is { Length: > 0 } name ? (name.Length > 60 ? name[..60] : name)
            : throw new ArgumentException("A project needs a name.");

    private static object StatusMessage(TerminalSession s, GitStatus st) => new
    {
        type = "git.status",
        id = s.Id,
        isRepo = st.IsRepo,
        error = st.Error,
        root = s.RepoRoot,
        repos = s.Repositories,
        head = st.HeadId,
        branch = st.Branch,
        upstream = st.Upstream,
        ahead = st.Ahead,
        behind = st.Behind,
        staged = st.Staged,
        unstaged = st.Unstaged,
        // The repository's own settings that can run programs, for the question above Git Changes; null when there are none.
        trust = st.Trust == null ? null : new
        {
            repo = st.Trust.Repo, hash = st.Trust.Hash, trusted = st.Trust.Trusted,
            keys = st.Trust.Keys.Select(k => new { key = k.Key, value = k.Value, where = k.Where }),
        },
    };

    private void FlushOutput()
    {
        if (!webReady) return;
        List<(string Id, string Data)> batch;
        lock (pendingOutput)
        {
            if (pendingOutput.Count == 0) return;
            batch = pendingOutput.Where(kv => kv.Value.Length > 0).Select(kv => (kv.Key, kv.Value.ToString())).ToList();
            pendingOutput.Clear();
        }
        foreach (var (id, data) in batch) Post(new { type = "output", id, data });
    }

    // ---------------------------------------------------------------- bridge

    private void Post(object message) => window.PostJson(JsonSerializer.Serialize(message, JsonOptions));

    /// <summary>Runs <paramref name="action"/> on the UI thread, later (never inline); dropped once the window has closed.</summary>
    private void RunOnUi(Action action) => window.RunOnUi(action);

    /// <summary>A message from the app page, which the window has made sure came from it (and not from a plugin's frame).</summary>
    public async void Receive(string json)
    {
        JsonElement msg;
        try
        {
            msg = JsonDocument.Parse(json).RootElement;
        }
        catch (JsonException)
        {
            return;
        }

        var type = Str(msg, "type");
        var reqId = msg.TryGetProperty("reqId", out var r) ? r.GetInt32() : (int?)null;
        try
        {
            var result = await HandleAsync(type, msg);
            if (reqId != null) Post(new { type = "reply", reqId, ok = true, result });
        }
        catch (Exception ex)
        {
            // A code lets the page tell a refusal it can do something about (trust the repository) from a failure.
            if (reqId != null) Post(new { type = "reply", reqId, ok = false, error = ex.Message, code = ex is RepoTrustRequiredException ? "needsTrust" : null });
        }
    }

    private async Task<object?> HandleAsync(string type, JsonElement msg)
    {
        if (await TryForwardAsync(type, msg) is (true, var forwarded)) return forwarded;
        switch (type)
        {
            case "ready":
                window.PostJson(AccentMessage());   // first: with Windows' app mode the page knows its theme before sessions start
                Post(SessionList());
                startWithApp.Clear();   // told to this window's page, the first: a later one starts none of them
                // Sessions that ran on while no window was open: what they showed, and a redraw at the page's size.
                foreach (var s in order.Where(sessions.ContainsKey).Select(id => sessions[id]).Where(s => s.IsRunning))
                {
                    if (tails[s.Id].ToString() is { Length: > 0 } shown) Post(new { type = "replay", id = s.Id, data = shown });
                    repaint.Add(s.Id);
                }
                // One that ran and ended with nobody watching: what it wrote last, and that it has ended.
                List<string> ended;
                lock (pendingOutput)
                {
                    ended = [.. unseen.Where(id => sessions.TryGetValue(id, out var s) && !s.IsRunning)];
                    unseen.Clear();
                }
                foreach (var id in ended)
                    if (tails[id].ToString() is { Length: > 0 } wrote)
                        Post(new { type = "replay", id, data = wrote + "\u001b[0m\u001b[999;1H\r\n\u001b[90m[It ran and ended while no window was open: this is the last of what it wrote. Press Enter to start it again]\u001b[0m\r\n" });
                webReady = true;   // after the replay, so live output follows it
                ServersPageReady();
                Post(PanelsMessage());
                Post(TeamsMessage());
                Post(WorkflowsMessage());
                Post(EngineeringMessage());
                StartHeldForWindow();
                if (newConversations.Count > 0)
                {
                    Post(new { type = "newConversations", ids = newConversations });
                    newConversations.Clear();
                }
                // A damaged sessions.json (or another of the app's files) that was set aside, told once.
                foreach (var text in Platform.JsonFile.TakeProblems()) Post(new { type = "fileProblem", text });
                foreach (var s in sessions.Values) _ = s.RefreshStatusAsync();
                if (!countStarted)
                {
                    countStarted = true;
                    countTimer.Change(TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(10));
                }
                return null;

            case "start":
            {
                var s = Get(msg);
                if (!await AgentReady(s)) return new { prompted = false };
                if (s.IsRunning) return new { prompted = false };   // started meanwhile with no window open
                NoLongerHeld(s.Id);
                tails[s.Id].Clear();
                var prompted = s.FirstPromptOnce != null;   // starts on a prompt: its first output is work, not start-up
                try { StartProcess(s, msg); }
                catch { GiveBack(s.Info); throw; }   // borrowed, and it didn't start: nothing to drive
                FollowAgent(s);
                NoteRunning(s, true);
                RunningChanged?.Invoke();
                return new { prompted };
            }
            case "input":
                Get(msg).Write(Str(msg, "data"));
                return null;

            case "resize":
            {
                var s = Get(msg);
                int cols = Int(msg, "cols"), rows = Int(msg, "rows");
                if (repaint.Remove(s.Id) && rows > 2)
                {
                    // A terminal told the size it already has hears nothing, so a program that ran on without a window
                    // is shrunk by a row and given its size back: it redraws its whole screen in the new terminal.
                    s.Resize(cols, rows - 1);
                    await Task.Delay(80);
                }
                s.Resize(cols, rows);
                return null;
            }

            case "restart":
            {
                var s = Get(msg);
                if (!await AgentReady(s)) return new { prompted = false };
                CatchUpConversation(s);   // a session with its own conversation restarts in the one it's in now
                // Restarting to pick up a new theme: carry on in the exact conversation the session is in.
                if (Bool(msg, "resume") && s.IsRunning && LiveConversation(s) is { } live)
                    s.ResumeOnce = live;
                // Restarted by you while it runs, a borrowed session has stopped: yours again. (Not for a new theme;
                // and one an agent starts again isn't running: that's the start it was lent for.)
                if (s.IsRunning && !Bool(msg, "resume")) GiveBack(s.Info);
                s.Stop();
                tails[s.Id].Clear();
                var prompted = s.FirstPromptOnce != null;
                try { StartProcess(s, msg); }
                catch { GiveBack(s.Info); throw; }
                FollowAgent(s);
                NoteRunning(s, true);
                RunningChanged?.Invoke();
                return new { prompted };
            }
            case "app.closeInfo":
            {
                // Asked by the page when the window is closing, before it asks you whether to keep sessions running.
                var running = sessions.Values.Where(s => s.IsRunning).ToList();
                return new { running = running.Count, message = running.Count > 0 ? CloseMessage(running) : null };
            }
            case "app.close":
            {
                // Your answer: the window closes either way; stopping the sessions also ends the app.
                var stop = Bool(msg, "stop");
                RunOnUi(() =>
                {
                    window.Close();
                    if (stop) QuitRequested?.Invoke();
                });
                return null;
            }
            case "stop":
            {
                // Stopping disposes the process without raising Exited, so tell the page itself (code null = stopped).
                var s = Get(msg);
                CatchUpConversation(s);
                NoteRunning(s, false);
                GiveBack(s.Info);   // borrowed by another session's agent until it stopped
                if (s.Stop())
                {
                    FlushOutput();
                    Post(new { type = "exited", id = s.Id, code = (int?)null });
                    RunningChanged?.Invoke();
                }
                return null;
            }

            case "addSessions":
            {
                var items = msg.GetProperty("sessions").EnumerateArray()
                    .Select(item => (Dir: Str(item, "directory"), Name: Str(item, "name"), Command: Str(item, "command"), Project: ProjectId(item),
                        Prompt: OptStr(item, "prompt")?.Trim() is { Length: > 0 and <= PanelSpec.MaxPrompt } p ? p : null,
                        Conversation: OptStr(item, "conversation") is { } conv && TerminalSession.IsConversationId(conv) ? conv : null,
                        ResumePrompt: OptStr(item, "resumePrompt")?.Trim() is { Length: > 0 and <= PanelSpec.MaxPrompt } rp ? rp : null,
                        Within: OptStr(item, "within"), StartWithApp: SessionInfo.StartWithAppValue(OptStr(item, "startWithApp")),
                        // A workflow picked in New Session: looked up here, before anything is added.
                        Workflow: OptStr(item, "workflow") is { Length: > 0 } wf ? WorkflowNamed(wf) : null))
                    .ToList();
                IReadOnlyCollection<string> installed = [];
                if (items.Any(i => i.Workflow != null))
                {
                    if (teams == null) throw new ArgumentException("Workflows need LlamaTree's panels, which couldn't start.");
                    installed = await InstalledAgentsAsync();
                    // Whether each can start as it is (its lead is an agent, the AIs it names are installed), in words when not.
                    foreach (var i in items.Where(i => i.Workflow != null))
                        Team.Build(i.Workflow!, "new", string.IsNullOrWhiteSpace(i.Command) ? "claude" : i.Command.Trim(), installed);
                }
                // All or nothing: check every folder before adding any. Adding as we went left the earlier sessions
                // added but unsaved and unshown after a failure, and a retry then added them a second time.
                for (var i = 0; i < items.Count; i++)
                {
                    if (!Directory.Exists(items[i].Dir)) throw new DirectoryNotFoundException(items[i].Dir);
                    // Started by another session (start_session on another computer): it must really be inside the
                    // folder it was allowed, links resolved here, where they lead; that folder is resolved once, and the
                    // value checked against is the one kept (see PathText.Confine).
                    if (items[i].Within is { } within)
                    {
                        var confined = PathText.Confine(items[i].Dir, within)
                            ?? throw new InvalidOperationException($"{items[i].Dir} isn't inside {within} (a folder on the way leads elsewhere, or isn't there), so a session can't be started there.");
                        items[i] = items[i] with { Dir = confined.Folder, Within = confined.Root };
                    }
                }
                var made = new List<string>();
                foreach (var item in items)
                {
                    var info = new SessionInfo
                    {
                        Name = string.IsNullOrWhiteSpace(item.Name) ? Path.GetFileName(PathText.TrimEnd(item.Dir)) : item.Name.Trim(),
                        Directory = item.Dir,
                        Command = string.IsNullOrWhiteSpace(item.Command) ? "claude" : item.Command.Trim(),
                        Project = item.Project,
                        Within = item.Within,   // as resolved and checked above; checked again at each start
                        StartWithApp = item.StartWithApp,
                        // A name given in its conversation from now on is taken (one it has already is noted below).
                        AgentName = "",
                    };
                    TidyConversation(info);   // a "claude --resume X" typed as the command: conversation X
                    var resumes = item.Conversation != null && TerminalSession.CanTrackConversation(info.Command);
                    if (resumes)
                    {
                        info.Conversation = item.Conversation;   // picked in the resume picker, or by start_session on another computer
                        info.Command = TerminalSession.StripContinue(info.Command);
                    }
                    // A new Claude session gets a conversation of its own from the start, so it always reopens that one,
                    // even with other sessions in the same folder. One that should carry on the folder's latest
                    // (--continue) learns its conversation once Claude has picked it.
                    if (TerminalSession.NeedsOwnConversation(info)) info.Conversation = Guid.NewGuid().ToString();
                    var added = AddSessionRuntime(info);
                    // A conversation picked (or typed as --resume X) keeps the name it has: only a later /rename is taken.
                    if (AgentName(added) is { } name) info.NoteAgentName(name);
                    added.FirstPromptOnce = item.Prompt;   // from a panel's button: its first start is a new conversation with this prompt
                    if (resumes) added.ResumePrompt = item.ResumePrompt;   // typed once the conversation has reopened
                    if (item.Workflow != null) AddTeam(added, item.Workflow, installed, resumes: item.Conversation != null && info.Conversation == item.Conversation);
                    made.Add(info.Id);
                }
                SaveSessions();
                Post(SessionList());
                return made;
            }
            case "adoptSession":
            {
                // start_session on another computer starts a stopped session here again, in the conversation it holds:
                // held to the folder it was allowed (the page there then starts it). Its folder as resolved. Borrowed
                // (not one the asking session started), it's held so only until it stops.
                var s = Get(msg);
                HoldToRestart(s, Str(msg, "within"), OptStr(msg, "resumePrompt") is { Length: <= PanelSpec.MaxPrompt } rp ? rp : null,
                    by: null, borrowed: Bool(msg, "borrowed"));
                SaveSessions();
                Post(SessionList());
                return s.Info.Directory;
            }
            case "returnSession":
                // A session borrowed from another computer that never started here (or was closed there): as it was.
                GiveBack(Get(msg).Info);
                return null;
            case "updateSession":
            {
                var s = Get(msg);
                var name = OptStr(msg, "name")?.Trim();
                if (msg.TryGetProperty("command", out var c) && !string.IsNullOrWhiteSpace(c.GetString()))
                {
                    // A --resume typed into the command becomes the session's conversation.
                    var (command, conversation) = TerminalSession.TakeConversation(c.GetString()!.Trim());
                    // Another agent can't open the old one's conversation.
                    if (Agents.For(command) != s.Agent) { s.Info.Conversation = null; s.Info.ForgetRename(); }
                    s.Info.Command = command;
                    if (conversation != null) s.Info.Conversation = conversation;
                    // A command that is now a plain claude (e.g. --continue taken out) gets a conversation of its own
                    // right away, rather than a new one at every start until the next time the app starts: the one it's
                    // in if it's running, otherwise a new one.
                    CatchUpConversation(s);
                    if (TerminalSession.NeedsOwnConversation(s.Info)) s.Info.Conversation = Guid.NewGuid().ToString();
                }
                // The conversation to reopen: one picked from the saved ones, or "new" for a fresh one.
                if (OptStr(msg, "conversation") is { } pick && TerminalSession.CanTrackConversation(s.Info.Command))
                {
                    // Codex picks a new conversation's id itself; the session learns it once Codex has started it.
                    s.Info.Conversation = pick == "new" ? (s.Agent?.ChoosesConversationId == true ? Guid.NewGuid().ToString() : null)
                        : TerminalSession.IsConversationId(pick) ? pick : throw new ArgumentException("That isn't a conversation id.");
                    s.Info.Command = TerminalSession.StripContinue(s.Info.Command);
                }
                // Renamed here: its conversation is named the same, now if its agent isn't running, else before it next starts.
                if (!string.IsNullOrEmpty(name) && name != s.Info.Name)
                {
                    var names = s.Agent?.NamesConversations == true;
                    // The name is for the conversation it's in right now, which the follower may not have caught up on.
                    if (names) CatchUpConversation(s);
                    s.Info.Rename(name, names);
                    s.NameConversation();
                }
                if (msg.TryGetProperty("project", out _)) s.Info.Project = ProjectId(msg);
                if (msg.TryGetProperty("color", out _)) s.Info.Color = ProjectInfo.NormalizeColor(OptStr(msg, "color"));   // "" for its project's
                if (msg.TryGetProperty("startWithApp", out _)) s.Info.StartWithApp = SessionInfo.StartWithAppValue(OptStr(msg, "startWithApp"));
                SaveSessions();
                Post(SessionList());
                return null;
            }
            case "moveSession":
                await MoveSessionFolderAsync(Get(msg), Str(msg, "directory").Trim(), Bool(msg, "stop"));
                return null;
            case "session.shortcut":
            {
                // Its Ctrl+1…9, or 0 for none; the session that had that one takes this one's in exchange.
                SessionSlots.Assign(Infos(), InfoOf(msg), msg.TryGetProperty("slot", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var slot) ? slot : 0);
                SaveSessions();
                Post(SessionList());
                return null;
            }
            case "session.pin":
            {
                InfoOf(msg).Pinned = Bool(msg, "pinned");
                SaveSessions();
                Post(SessionList());
                return null;
            }

            // ---- projects (a grouping of sessions; deleting one never removes sessions)
            case "projects.add":
            {
                var project = new ProjectInfo
                {
                    Name = ProjectName(msg), Color = ProjectInfo.NormalizeColor(OptStr(msg, "color")),
                    StartWithApp = ProjectInfo.StartWithAppValue(OptStr(msg, "startWithApp")),
                };
                var known = projects.Select(p => p.Id).ToHashSet();
                projects.Add(project);
                ProjectStore.Save(projects);
                // From No project's "Make a project of these sessions": they go into it. Projects first, so a failure
                // saving the sessions leaves them in No project rather than in a project that isn't there.
                if (msg.TryGetProperty("sessions", out var ids) && ids.ValueKind == JsonValueKind.Array)
                {
                    var all = sessions.Values.Select(s => s.Info).Concat(serverSessions.Values.Select(s => s.Info));
                    if (GiveProject(all, ids.EnumerateArray().Select(x => x.GetString()).OfType<string>(), known, project.Id) > 0) SaveSessions();
                }
                Post(SessionList());
                return project.Id;
            }
            case "projects.rename":
            {
                var project = projects.FirstOrDefault(p => p.Id == Str(msg, "id")) ?? throw new KeyNotFoundException("Unknown project");
                project.Name = ProjectName(msg);
                // Sent only by the edit dialog: a missing "color" leaves it alone, null or "" means automatic.
                if (msg.TryGetProperty("color", out _)) project.Color = ProjectInfo.NormalizeColor(OptStr(msg, "color"));
                // Likewise: when its sessions without a setting of their own start, from the next time LlamaTree opens.
                if (msg.TryGetProperty("startWithApp", out _)) project.StartWithApp = ProjectInfo.StartWithAppValue(OptStr(msg, "startWithApp"));
                ProjectStore.Save(projects);
                Post(SessionList());
                return null;
            }
            case "projects.remove":
            {
                var id = Str(msg, "id");
                if (projects.RemoveAll(p => p.Id == id) == 0) return null;
                // Its sessions are kept and simply have no project any more. Sessions first: if saving projects
                // then fails, the sessions are already ungrouped rather than pointing at a missing project.
                foreach (var s in sessions.Values.Where(s => s.Info.Project == id)) s.Info.Project = null;
                SaveSessions();
                ProjectStore.Save(projects);
                Post(SessionList());
                return null;
            }
            case "projects.reorder":
            {
                var ids = msg.GetProperty("ids").EnumerateArray().Select(x => x.GetString()!).ToList();
                if (ids.Count == projects.Count && ids.ToHashSet().SetEquals(projects.Select(p => p.Id)))
                {
                    var byId = projects.ToDictionary(p => p.Id);
                    projects.Clear();
                    projects.AddRange(ids.Select(i => byId[i]));
                    ProjectStore.Save(projects);
                    Post(SessionList());
                }
                return null;
            }
            case "removeSession":
                return RemoveSession(Get(msg), Bool(msg, "quit"));
            case "reopenSession":
                ReopenSession(Str(msg, "id"));
                return null;
            case "panels.scope":
                panelStore.SetScope(Str(msg, "owner"), Str(msg, "id"), Str(msg, "scope"));
                return null;
            case "panels.check":
            {
                // Refused when the panel changed under the tick: the page then gets the panel as it now is.
                var done = panelStore.SetChecked(Str(msg, "owner"), Str(msg, "id"), Str(msg, "path"), Bool(msg, "checked"), Int(msg, "version"));
                if (!done) Post(PanelsMessage());
                return done;
            }
            case "panels.reopen":
                if (!panelStore.Reopen(Str(msg, "owner"), Str(msg, "id"))) throw new InvalidOperationException("That panel can't be reopened any more.");
                return null;
            case "panels.close":
                panelStore.Close(Str(msg, "owner"), Str(msg, "id"));
                return null;

            // ---- messages between sessions (see RelayHub): the rules, and your answers
            case "relay.state":
                return RelayState();
            case "relay.set":
                // to: a session id, "project" or "*"; decision: allow, deny or ask (no rule).
                relay.Policy.Set(Str(msg, "from"), Str(msg, "to"), ParseDecision(Str(msg, "decision")));
                return null;
            case "relay.answer":
            {
                // Your answer to a session asking to message another. scope: "once" (this time only: delivered when
                // allowed, dropped when not), or a rule: "session" (that session), "project" (its project), "*" (anyone),
                // or for every session "all-project" (the same project) or "all" (anyone).
                var from = Str(msg, "from");
                var to = Str(msg, "to");
                var allow = Bool(msg, "allow");
                var (ruleFrom, ruleTo) = Str(msg, "scope") switch
                {
                    "once" => (null, null),
                    RelayPolicy.SameProject => (from, RelayPolicy.SameProject),
                    RelayPolicy.Anyone => (from, RelayPolicy.Anyone),
                    "all-project" => (RelayPolicy.Anyone, RelayPolicy.SameProject),
                    "all" => (RelayPolicy.Anyone, RelayPolicy.Anyone),
                    _ => (from, to),
                };
                if (ruleFrom == null) relay.AnswerOnce(from, to, allow);
                else
                {
                    relay.Policy.Set(ruleFrom, ruleTo!, allow ? RelayDecision.Allow : RelayDecision.Deny);
                    relay.AnswerOnce(from, to, allow);   // what waits, if the rule didn't settle it (a broader rule a closer one overrides)
                }
                return null;
            }
            // ---- sessions starting and driving others (SessionControl)
            case "control.state":
                return ControlState();
            case "control.status":
                Driving.SetStatus(Str(msg, "id"), Str(msg, "status"));
                return null;
            case "git.foreground":
            {
                // The sessions on screen: their Git status is polled more often than the rest's.
                var ids = msg.TryGetProperty("ids", out var arr) && arr.ValueKind == JsonValueKind.Array
                    ? arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToHashSet() : [];
                foreach (var x in sessions.Values) x.SetForeground(ids.Contains(x.Id));
                return null;
            }
            case "control.answer":
                Driving.AnswerSpawn(Str(msg, "id"), Bool(msg, "allow"), OptStr(msg, "scope") ?? "once");
                return null;
            case "control.set":
                Driving.Policy.Set(Str(msg, "ability") switch
                {
                    "spawn" => ControlAbility.Spawn,
                    "answer" => ControlAbility.Answer,
                    "close" => ControlAbility.Close,
                    var a => throw new ArgumentException($"There's no ability \"{a}\"."),
                }, Str(msg, "scope"), ParseDecision(Str(msg, "decision")));
                return null;
            case "control.log":
                return Driving.Log().Select(e => new { at = e.At, from = e.From, target = e.Target, action = e.Action, detail = e.Detail, ok = e.Ok });
            case "control.clearLog":
                Driving.ClearLog();
                return null;
            case "relay.pause":
                relay.Policy.Paused = Bool(msg, "paused");
                return null;
            case "relay.unread":
                return relay.Unread(Str(msg, "id"));
            case "relay.log":
                return relay.Log().Select(e => new
                {
                    id = e.Message.Id, from = e.Message.From, to = e.Message.To, text = e.Message.Text, sent = e.Message.Sent, replyTo = e.Message.ReplyTo,
                    thread = e.Message.Thread, turn = e.Message.Turn, status = e.Status.ToString().ToLowerInvariant(), at = e.At,
                });
            case "relay.clearLog":
                relay.ClearLog();
                return null;

            // ---- plugins' messages, asked by the page for a plugin it checked may (the plugin's id is the frame's own)
            case "relay.pluginTargets":
                return relay.Others(PluginGrants.PeerPrefix + Str(msg, "plugin")).Where(o => o.Decision == RelayDecision.Allow && !o.Peer.Id.StartsWith(PluginGrants.PeerPrefix))
                    .Select(o => new { id = o.Peer.Id, name = o.Peer.Name, project = o.Peer.ProjectName, agent = o.Peer.Agent, running = o.Peer.Running });
            case "relay.pluginSend":
            {
                var r = relay.Send(PluginGrants.PeerPrefix + Str(msg, "plugin"), Str(msg, "to"), Str(msg, "text"), OptStr(msg, "replyTo"));
                return new { outcome = r.Outcome.ToString().ToLowerInvariant(), id = r.Message?.Id };
            }
            case "relay.pluginRead":
                return relay.Read(PluginGrants.PeerPrefix + Str(msg, "plugin")).Select(m => new
                {
                    id = m.Id, from = m.From, fromName = relay.Peer(m.From)?.Name, text = m.Text, sent = m.Sent, replyTo = m.ReplyTo, turn = m.Turn,
                });

            // ---- your answers about plugins (see PluginGrants)
            case "plugins.grants":
                return GrantsMessage();
            case "plugins.grant":
            {
                var id = Str(msg, "id");
                grants.Set(id, Str(msg, "kind"), Str(msg, "state"), plugins.GetValueOrDefault(id)?.ManifestHash);
                return null;
            }
            case "plugins.projects":
                grants.SetProjects(Str(msg, "id"), msg.TryGetProperty("projects", out var pj) && pj.ValueKind == JsonValueKind.Array
                    ? pj.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList() : null);
                return null;
            case "plugins.hidden":
                grants.SetHidden(Str(msg, "id"), Str(msg, "sessionId"), Bool(msg, "hidden"));
                return null;
            case "plugins.forget":
                grants.Forget(Str(msg, "id"));
                return null;
            case "plugins.data.get":
                // What a plugin saved for itself (PluginData): the page asks for the plugin whose request it's answering.
                return new { data = await Task.Run(() => pluginData.Get(Str(msg, "id"))) };
            case "plugins.data.set":
            {
                var id = Str(msg, "id");
                var data = msg.TryGetProperty("data", out var d) ? d.Clone() : default;
                await Task.Run(() => pluginData.Set(id, data));
                return null;
            }
            case "plugins.grants.import":
            {
                // Answers the page kept itself before they were kept here; taken only into an empty store. Never from a
                // --remote window: what its page kept is about the plugins on that computer, not this one's of the same id.
                if (Remote != null || !msg.TryGetProperty("grants", out var g) || g.ValueKind != JsonValueKind.Object) return null;
                List<string> List(JsonElement e, string name) => e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
                    ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList() : [];
                grants.Import(g.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Object).ToDictionary(p => p.Name, p => new PluginGrant(
                    List(p.Value, "allowed"), List(p.Value, "denied"),
                    p.Value.TryGetProperty("projects", out var pr) && pr.ValueKind == JsonValueKind.Array ? List(p.Value, "projects") : null,
                    List(p.Value, "hidden"), null)));
                return null;
            }
            case "reorder":
            {
                var ids = msg.GetProperty("ids").EnumerateArray().Select(x => x.GetString()!).Where(id => sessions.ContainsKey(id) || serverSessions.ContainsKey(id)).Distinct().ToList();
                if (ids.Count == order.Count)
                {
                    order.Clear();
                    order.AddRange(ids);
                    SaveSessions();
                }
                return null;
            }
            case "worktree.add":
            {
                // A new worktree of the session's repository, on a new branch; the page then adds a session there.
                var root = GitDir(msg);
                var path = Str(msg, "path").Trim();
                var result = NeedsTrust(await GitService.AddWorktreeAsync(root, path, Str(msg, "branch").Trim(), OptStr(msg, "base")?.Trim()));
                if (!result.Ok) throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Error) ? "git couldn't create the worktree." : result.Error.Trim());
                return Path.GetFullPath(path);
            }
            case "worktrees":
            {
                var dir = Str(msg, "directory");
                return Directory.Exists(dir) ? await GitService.GetWorktreesAsync(dir) : new List<WorktreeInfo>();
            }
            case "worktree.overview":
                // The Project view's rows for the session's repository: every worktree, how far each is from the base
                // branch, and what's changed in it.
                return await GitService.GetWorktreeOverviewAsync(GitDir(msg));
            case "worktree.contents":
            {
                // For Remove worktree's confirmation: what is changed in it, and the ignored files git would delete with it.
                var root = Str(msg, "root").Trim();
                if (!Directory.Exists(root)) throw new InvalidOperationException("The repository folder is gone.");
                return await GitService.GetWorktreeContentsAsync(root, Str(msg, "path").Trim())
                    ?? throw new InvalidOperationException("Couldn't read what is in the worktree.");
            }
            case "worktree.remove":
            {
                // The repository is named rather than a session: the page has already removed the sessions in the
                // worktree (a process with its folder as working directory would keep it), and it may have been the
                // only one. Their processes can take a moment to let go of the folder, hence the retries. Ignored files
                // are deleted only when the page says the person was shown them and agreed (deleteIgnored).
                var root = Str(msg, "root").Trim();
                if (!Directory.Exists(root)) throw new InvalidOperationException("The repository folder is gone.");
                var deleteIgnored = Bool(msg, "deleteIgnored");
                GitResult result = null!;
                for (var attempt = 0; attempt < 6; attempt++)
                {
                    result = await GitService.RemoveWorktreeAsync(root, Str(msg, "path").Trim(), deleteIgnored);
                    if (result.Ok || !result.Error.Contains("failed to delete", StringComparison.OrdinalIgnoreCase) && !result.Error.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)) break;
                    await Task.Delay(500);
                }
                if (!result.Ok) throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Error) ? "git couldn't remove the worktree." : result.Error.Trim());
                return null;
            }
            case "conversation":
            {
                // The conversation the session's agent is in: a light outline for the rail, or everything for the
                // Conversation tab (full). Nothing is sent again while the page already has this version, and a page
                // that has `count` turns of this conversation only gets its last one (which may have grown) and newer.
                var full = Bool(msg, "full");
                var conv = await ShownConversationAsync(Get(msg));
                if (conv == null) return new { found = false };
                var same = OptStr(msg, "sessionId") == conv.SessionId;
                if (same && msg.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number && v.GetInt64() == conv.Version)
                    return new { found = true, unchanged = true };
                var from = same ? Math.Clamp(Int(msg, "count") - 1, 0, conv.Turns.Count) : 0;
                return new
                {
                    found = true,
                    sessionId = conv.SessionId,
                    version = conv.Version,
                    from,
                    turns = conv.Turns.Skip(from).Select(t => full
                        ? (object)new { index = t.Index, time = t.Time, prompt = t.Prompt, items = t.Items }
                        : new
                        {
                            index = t.Index,
                            time = t.Time,
                            prompt = Preview(t.Prompt, 300),
                            // Markdown with its line breaks: the page turns it into plain text for the hover card.
                            reply = t.Items.FirstOrDefault(i => i.Kind == "text")?.Text is { } r ? (r.Length <= 1200 ? r : r[..1200]) : null,
                            tools = t.Items.Count(i => i.Kind == "tool"),
                        }),
                };
            }
            case "conversation.find":
            {
                // Where the session's own conversation says the text, for the Find tab, which asks each session in
                // turn: its prompts and answers as the rail and the Conversation tab have them, a stopped session's too.
                var text = Str(msg, "text");
                var s = Get(msg);
                var conv = await ShownConversationAsync(s);
                if (conv == null) return new { found = false };
                var (matches, total) = await Task.Run(() => ConversationSearch.InConversation(conv, text, 50));
                // The conversation's own title, to tell it by: a session keeps its name through /clear and resuming another.
                var title = total == 0 ? null : await Task.Run(() => s.Agent?.FindConversation(conv.SessionId, s.Info.Directory)?.Title);
                return new { found = true, sessionId = conv.SessionId, title, matches, total };
            }
            case "lastReply":
            {
                // The agent's latest reply as it wrote it (Markdown), to copy. Read from the agent's files now rather
                // than taken from what the page last fetched, so a reply that has only just finished is the one copied.
                var reply = (await ShownConversationAsync(Get(msg)))?.LastReply();
                return reply == null ? new { found = false } : new { found = true, text = reply.Text, earlier = reply.Earlier };
            }
            // ---- workflows and teams (see AppHost.Teams)
            case "workflows.save":
                // From the designer: checked here, in words for the form when it can't run.
                return workflows.Save(Workflow.Read(msg.GetProperty("workflow"))).Id;
            case "workflows.delete":
                return workflows.Delete(Str(msg, "id"));
            case "team.start":
                await StartWorkflowAsync(Str(msg, "id"), Str(msg, "workflow"), OptStr(msg, "task"));
                return null;
            case "team.stop":
                StopWorkflow(Str(msg, "id"));
                return null;
            case "engineering.options" or "engineering.options.save" or "engineering.pr.link" or "engineering.pr.refresh"
                or "engineering.pr.checkRepair" or "engineering.pr.assessRepair"
                or "engineering.pr.plan" or "engineering.pr.confirm" or "engineering.pr.pause" or "engineering.pr.resume"
                or "engineering.pr.stop" or "engineering.pr.revoke" or "engineering.pr.inspect" or "engineering.pr.recover"
                or "engineering.app.preview" or "engineering.app.save" or "engineering.app.inspect" or "engineering.app.artifact":
            case "engineering.start" or "engineering.acceptance" or "engineering.reviewLanding" or "engineering.decide" or "engineering.read" or "engineering.cleanup" or "engineering.land" or "engineering.target" or "engineering.copyTake" or "engineering.attend" or "engineering.recover" or "engineering.record" or "engineering.checks" or "engineering.profile":
                return await EngineeringRequestAsync(type, msg);
            case "agents.installed":
                // The agents a session here could start (their program is on the sessions' PATH), for the welcome screen.
                return await Task.Run(() => Agents.All.Where(HeadlessAgent.CanStart).Select(a => a.Id).ToList());
            case "conversations":
            {
                // Every agent's, latest first; only one agent's when the page asks for it (a session switching conversation).
                var dir = OptStr(msg, "directory");
                var agent = OptStr(msg, "agent");
                var max = string.IsNullOrWhiteSpace(dir) ? 300 : 100;
                return await Task.Run(() => Agents.All.Where(a => agent == null || a.Id == agent)
                    .SelectMany(a => a.ListConversations(dir, max))
                    .OrderByDescending(c => c.Modified).Take(max).ToList());
            }
            case "conversations.search":
            {
                // Which of the conversations that list holds say the text, in a prompt or an answer. It's asked as the
                // person types, so a newer search ends the one before it.
                var text = Str(msg, "text");
                var dir = OptStr(msg, "directory");
                var agent = OptStr(msg, "agent");
                var max = string.IsNullOrWhiteSpace(dir) ? 300 : 100;
                contentSearch?.Cancel();
                var stop = (contentSearch = new CancellationTokenSource()).Token;
                return await Task.Run(() => ConversationSearch.Find(Agents.All.Where(a => agent == null || a.Id == agent), dir, max, text, stop));
            }
            case "findConversation":
            {
                // A conversation for start_session on another computer to resume here: whose it is, where, and its title.
                var id = Str(msg, "id");
                var dir = OptStr(msg, "directory") ?? "";
                var c = await Task.Run(() => FindConversation(id, dir));
                return c == null ? null : new { id = c.Id, agent = c.Agent, folder = c.Folder, title = c.Title };
            }
            case "conversationInfo":
            {
                // The session's own conversation for its tooltips, running or not: saved is false until Claude has saved it.
                var s = Get(msg);
                if (s.Info.Conversation is not { } id) return null;
                var c = await Task.Run(() => s.Agent?.FindConversation(id, s.Info.Directory));
                return new { id, saved = c != null, title = c?.Title, started = c?.Started, modified = c?.Modified };
            }
            case "context":
            {
                // How full the session's conversation is, for the meter on its tile: read from its agent's own files, so
                // only a session whose agent says, with a conversation of its own, has one.
                var s = Get(msg);
                if (s.Agent is not { CompactCommand: not null, Conversations: { } store } || s.Info.Conversation is not { } id) return new { found = false };
                var usage = await Task.Run(() => store.Context(s));
                if (usage == null || usage.Limit <= 0) return new { found = false };
                return new { found = true, conversation = id, tokens = usage.Tokens, limit = usage.Limit, learned = usage.Learned, limitIs = usage.LimitIs, compactions = usage.Compactions, compactedAt = usage.CompactedAt, model = usage.Model };
            }
            case "openFolder":
                OpenFolder(Get(msg).Info.Directory);
                return null;
            case "terminal.paths":
            {
                // Which of the paths in a terminal's output are there (relative ones from the session's folder), to
                // underline as links. Off the UI thread: a mapped drive can be slow to answer.
                var dir = Get(msg).Info.Directory;
                var texts = msg.GetProperty("paths").EnumerateArray().Select(p => p.GetString() ?? "").Take(200).ToArray();
                return await Task.Run(() => texts.Select(t => TerminalPaths.Resolve(t, dir) is { } f ? new { path = f.Path, folder = f.IsFolder } : null).ToArray());
            }
            case "terminal.openPath":
            {
                // A path link: open it (a file never runs: see OpenFileForViewing), or show it in its folder.
                var found = TerminalPaths.Resolve(Str(msg, "path"), Get(msg).Info.Directory)
                    ?? throw new InvalidOperationException("That file or folder isn't there any more.");
                var inFolder = msg.TryGetProperty("inFolder", out var f) && f.ValueKind == JsonValueKind.True;
                if (inFolder) ShowInFolder(found.Path);
                else if (found.IsFolder) OpenFolder(found.Path);
                else await Task.Run(() => OpenFile(found.Path));
                return null;
            }

            // ---- a server's files, for a window on another computer (see ServerFiles)
            case "fs.list":
                return await Task.Run(() => ServerFiles.List(Str(msg, "path")));
            case "fs.open":
            {
                var path = ServerFiles.Resolve(Str(msg, "path"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                if (Directory.Exists(path)) OpenFolder(path);
                else if (File.Exists(path)) await Task.Run(() => OpenFile(path));
                else throw new InvalidOperationException("That file or folder isn't there any more.");
                return null;
            }
            case "upload.begin":
                uploads.Begin(Str(msg, "token"), Str(msg, "name"));
                return null;
            case "upload.data":
                uploads.Write(Str(msg, "token"), Str(msg, "data"));
                return null;
            case "upload.end":
                return uploads.End(Str(msg, "token"));

            // ---- plugins
            case "plugins.list":
            {
                // Read the plugins folder again, so a plugin added or changed shows without restarting.
                var (found, problems) = LoadPlugins();
                grants.Reconcile(found);   // a plugin whose plugin.json changed is asked again
                relay.SetPeers(RelayPeers());
                return new { folder = PluginFolder, plugins = found.Select(p => new { id = p.Id, title = p.Title, description = p.Description, url = window.PluginBase(p.Id) + p.Entry, placement = p.Placement,
                    menu = p.Menu.Select(i => new { label = i.Label, command = i.Command, where = i.Where }), access = p.Access, inbox = p.Inbox, icon = p.Icon,
                    background = p.Background, toolbar = p.Toolbar is { } t ? new { icon = t.Icon, tooltip = t.Tooltip, command = t.Command } : null }), problems };
            }
            case "plugins.openFolder":
                Directory.CreateDirectory(PluginFolder);
                OpenFolder(PluginFolder);
                return null;
            // What a plugin allowed to see sessions asks for. Only the app's page asks (as for everything here); it checks
            // the plugin was allowed before it does.
            case "plugins.folders":
                // The top-level folders of the session's repository, with their file counts.
                return await GitService.GetTopFoldersAsync(GitDir(msg));
            case "plugins.activity":
            {
                // What each session has done: the events of its conversation (the one its Claude is in, or the saved one it
                // would resume). The page says which version of each it has, and gets only what's new since; a different
                // conversation starts it over.
                var ids = msg.TryGetProperty("ids", out var list) && list.ValueKind == JsonValueKind.Array
                    ? list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList() : [];
                var have = msg.TryGetProperty("have", out var h) && h.ValueKind == JsonValueKind.Object ? h.Clone() : default;
                var asked = ids.Select(id => (id, s: sessions.GetValueOrDefault(id))).ToList();
                return await Task.Run(() => asked.Select(a => ActivityOf(a.id, a.s, have)).ToList());
            }
            case "plugins.ask":
            {
                // A question about sessions, answered by an agent run headless over their conversations (see SessionAssistant).
                // The page names the sessions, with what their status dots show; a stopped session's saved conversation is read.
                // Characters that don't show (tag characters, zero-width ones, direction controls) are written out, here
                // where it's sent and so in the dialog that asks the person too (SessionAssistant.Shown).
                var question = SessionAssistant.Shown(Str(msg, "question"));
                var history = msg.TryGetProperty("history", out var hist) && hist.ValueKind == JsonValueKind.Array
                    ? hist.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Select(x => new AssistantExchange(Str(x, "question"), Str(x, "answer"))).ToList()
                    : [];
                var about = msg.TryGetProperty("sessions", out var list) && list.ValueKind == JsonValueKind.Array
                    ? list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && sessions.ContainsKey(Str(x, "id"))).Select(x => x.Clone()).ToList()
                    : [];
                // Without Claude Code, another agent answers only once the person says yes, to this question: the page
                // asks (the plugin can't: only the app's page sends this, naming the plugin whose frame asked) and sends
                // back the one-use token it was given, good for this plugin, question and sessions only. That's checked
                // before any conversation is read; and with such an agent no history goes (SessionAssistant.HistoryFor).
                string[] request = ["plugins.ask", Str(msg, "plugin"), question, .. about.Select(x => Str(x, "id"))];
                var allowed = HeadlessAgent.Consent.Redeem(OptStr(msg, "allow"), request);
                try
                {
                    HeadlessAgent.Allowed(SessionAssistant.WriterFor(HeadlessAgent.IsInstalled), allowed);
                    var briefs = await Task.Run(() => about.Select(x => BriefOf(sessions[Str(x, "id")], Str(x, "name"), OptStr(x, "project"), Str(x, "status"))).ToList());
                    var a = await SessionAssistant.AskAsync(question, history, briefs, DateTime.Now, allowed);
                    return new { answer = a.Answer, writer = a.Writer, sessions = a.Sessions };
                }
                catch (HeadlessAgent.ConsentNeeded c) { return ConsentQuestion(c.Agent, request, question); }
            }

            // ---- themes
            case "themes.list":
            {
                // Read again each time, so a theme added or changed shows without restarting.
                var (themes, problems) = Themes.ThemeCatalog.Load(BuiltInThemeFolder, ThemeFolder);
                // The names a theme can set, for the page to write every one out when it saves a theme.
                var names = new { colors = Themes.ThemeCatalog.ColorNames, terminal = Themes.ThemeCatalog.TerminalNames, diff = Themes.ThemeCatalog.DiffNames };
                return new { folder = ThemeFolder, themes, problems, names };
            }
            case "themes.save":
                // A copy of the theme on screen, as a new file in the themes folder.
                return Themes.ThemeCatalog.Save(ThemeFolder, BuiltInThemeFolder, msg.GetProperty("theme"));
            case "themes.openFolder":
                Directory.CreateDirectory(ThemeFolder);
                OpenFolder(ThemeFolder);
                return null;
            case "logs.openFolder":
                // The app's log (see AppLog): the host's, and the window's beside it. A server's window browses the server's.
                OpenFolder(AppLog.CreateFolder(AppLog.Current?.Folder ?? AppLog.DefaultFolder));
                return null;

            // ---- Get plugins and Get themes (see GalleryService): the catalogs, read only when the page asks
            case "gallery.plugins":
            {
                var (offered, problems) = await GalleryService.PluginsAsync(Bool(msg, "refresh"));
                var (here, _) = PluginCatalog.Load(PluginFolder);
                return new
                {
                    repository = GalleryService.PluginsRepository, appVersion = Updates.UpdateService.CurrentVersion.ToString(), problems,
                    plugins = offered.Select(p =>
                    {
                        var have = here.FirstOrDefault(h => h.Id == p.Id);
                        var haveOne = have != null || Directory.Exists(Path.Combine(PluginFolder, p.Id));
                        return new
                        {
                            id = p.Id, title = p.Title, description = p.Description, version = p.Version, minAppVersion = p.MinAppVersion, placement = p.Placement,
                            access = p.Access, inbox = p.Inbox, icon = p.Icon, author = p.Author, installed = have?.Version,
                            state = GalleryService.StateOf(p.Version, p.MinAppVersion, haveOne, have?.Version),
                        };
                    }),
                };
            }
            case "gallery.themes":
            {
                var (offered, problems) = await GalleryService.ThemesAsync(Bool(msg, "refresh"));
                var (here, _) = Themes.ThemeCatalog.Load(BuiltInThemeFolder, ThemeFolder);
                return new
                {
                    repository = GalleryService.ThemesRepository, appVersion = Updates.UpdateService.CurrentVersion.ToString(), problems,
                    themes = offered.Select(t =>
                    {
                        var have = here.FirstOrDefault(h => h.Id == t.Id);
                        var haveOne = have != null || File.Exists(Path.Combine(ThemeFolder, t.Id + ".json"));
                        return new
                        {
                            id = t.Id, version = t.Version, minAppVersion = t.MinAppVersion, description = t.Description, author = t.Author, theme = t.Theme,
                            installed = have?.Version, state = GalleryService.StateOf(t.Version, t.MinAppVersion, haveOne, have?.Version, have?.BuiltIn == true),
                        };
                    }),
                };
            }
            case "gallery.installPlugin":
            {
                var id = Str(msg, "id");
                var (offered, _) = await GalleryService.PluginsAsync(false);
                var p = offered.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("That plugin isn't in the catalog any more.");
                await GalleryService.InstallPluginAsync(p, PluginFolder, GalleryStaging);
                return null;
            }
            case "gallery.removePlugin":
            {
                var id = Str(msg, "id");
                await Task.Run(() => GalleryService.RemovePlugin(PluginFolder, id));
                grants.Forget(id);   // installed again, it asks again
                pluginData.Forget(id);   // and starts with nothing kept
                return null;
            }
            case "gallery.installTheme":
            {
                var id = Str(msg, "id");
                var (offered, _) = await GalleryService.ThemesAsync(false);
                var t = offered.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("That theme isn't in the catalog any more.");
                GalleryService.InstallTheme(t, ThemeFolder, BuiltInThemeFolder);
                return null;
            }
            case "gallery.removeTheme":
                GalleryService.RemoveTheme(ThemeFolder, Str(msg, "id"));
                return null;

            // ---- git
            case "git.refresh":
            {
                var s = Get(msg);
                await s.InitGitAsync();
                return null;
            }
            case "git.selectRepo":
            {
                var s = Get(msg);
                if (!await s.SelectRepositoryAsync(Str(msg, "root")))
                    throw new InvalidOperationException("That repository isn't in the session's folder any more. Refresh and try again.");
                SaveSessions();
                return null;
            }
            case "git.trust":
            {
                // Trust (or stop trusting) the repository's own settings, as the page showed them: if they've changed
                // since (hash), nothing is trusted and the page asks again with the new ones.
                if (!await RepoTrust.SetAsync(GitDir(msg), Bool(msg, "trusted"), OptStr(msg, "hash")))
                    throw new InvalidOperationException("The repository's settings changed after they were shown. Look at them again before trusting it.");
                // Every worktree of the repository shares the answer, so every session's Git Changes follows.
                foreach (var x in sessions.Values) _ = x.RefreshStatusAsync();
                return null;
            }
            case "git.diff":
                return await GitService.GetDiffAsync(GitDir(msg), Str(msg, "mode"), Str(msg, "path"),
                    OptStr(msg, "origPath"), OptStr(msg, "commit"), OptStr(msg, "parent"));

            case "git.log":
                return await GitService.GetLogAsync(GitDir(msg), Bool(msg, "all"));

            case "git.focus":
                return await BranchFocusService.GetAsync(GitDir(msg), OptStr(msg, "ref"), OptStr(msg, "merge"), OptStr(msg, "name"))
                    ?? throw new InvalidOperationException("No branch by that name, open or merged into the main branch.");

            case "git.focusMany":
            {
                var refs = msg.TryGetProperty("refs", out var rs) && rs.ValueKind == JsonValueKind.Array
                    ? rs.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList() : [];
                return await BranchFocusService.GetManyAsync(GitDir(msg), refs);
            }

            case "git.review":
                return await ReviewService.GetAsync(GitDir(msg), Str(msg, "ref"));

            case "git.reviewSummary":
                return await ReviewService.SummariesAsync(GitDir(msg));

            case "git.reviewList":
                return await ReviewService.ListAsync(GitDir(msg));

            case "git.reviewUpdate":
            {
                var dir = GitDir(msg);
                var refName = Str(msg, "ref");
                switch (Str(msg, "op"))
                {
                    case "start":
                        await ReviewService.StartAsync(dir, refName);
                        return true;
                    case "forget":
                        await ReviewService.ForgetAsync(dir, Str(msg, "branch"));
                        return true;
                    case "viewed":
                        await ReviewService.SetViewedAsync(dir, refName, Str(msg, "path"), OptStr(msg, "blob"));
                        return true;
                    case "add":
                        return await ReviewService.AddCommentAsync(dir, refName, Str(msg, "path"), Int(msg, "line"), OptStr(msg, "lineText"), Str(msg, "text"));
                    case "edit":
                        await ReviewService.EditCommentAsync(dir, refName, Str(msg, "commentId"), OptStr(msg, "text"), OptStr(msg, "state"));
                        return true;
                    case "delete":
                        await ReviewService.DeleteCommentAsync(dir, refName, Str(msg, "commentId"));
                        return true;
                    case "reviewed":
                    {
                        var sent = msg.TryGetProperty("sent", out var ids) && ids.ValueKind == JsonValueKind.Array
                            ? ids.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToHashSet() : [];
                        await ReviewService.MarkReviewedAsync(dir, refName, sent, Bool(msg, "approve"));
                        return true;
                    }
                    default:
                        throw new InvalidOperationException("Unknown review change.");
                }
            }

            case "git.mainline":
            {
                var include = msg.TryGetProperty("include", out var inc) && inc.ValueKind == JsonValueKind.Array
                    ? inc.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList() : [];
                var count = msg.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 300;
                return await MainLineService.GetAsync(GitDir(msg), count, include);
            }

            case "git.inflight":
            {
                // seen: { "<main worktree path>": "<commit id>" }, what the page remembers "since you last looked" by.
                var seen = new Dictionary<string, string>();
                if (msg.TryGetProperty("seen", out var map) && map.ValueKind == JsonValueKind.Object)
                    foreach (var kv in map.EnumerateObject())
                        if (kv.Value.ValueKind == JsonValueKind.String) seen[kv.Name] = kv.Value.GetString()!;
                return await InFlightService.GetAsync(GitDir(msg), seen: seen);
            }

            case "git.commitDetails":
                return await GitService.GetCommitDetailsAsync(GitDir(msg), Str(msg, "sha"));

            case "git.stage":
            case "git.unstage":
            {
                var s = Get(msg);
                var paths = msg.GetProperty("paths").EnumerateArray().Select(x => x.GetString()!).ToList();
                var result = type == "git.stage"
                    ? await GitService.StageAsync(GitDir(msg), paths)
                    : await GitService.UnstageAsync(GitDir(msg), paths);
                NeedsTrust(result);
                await s.RefreshStatusAsync();
                if (!result.Ok) throw new InvalidOperationException(result.Error);
                return null;
            }
            case "git.undo":
            {
                var s = Get(msg);
                var staged = msg.GetProperty("staged").GetBoolean();
                // The files as the confirmation dialog showed them: whether each is untracked (deleted on undo) or
                // renamed may have changed while it was open, and then the undo is refused.
                var confirmed = msg.GetProperty("files").EnumerateArray()
                    .Select(f => new FileChange(Str(f, "path"), OptStr(f, "origPath"), Str(f, "status"), Bool(f, "untracked"), Bool(f, "inHead")))
                    .ToList();
                var alsoUnstaged = msg.TryGetProperty("alsoUnstaged", out var au) && au.ValueKind == JsonValueKind.Array
                    ? au.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                    : [];
                try
                {
                    return await GitService.UndoConfirmedAsync(GitDir(msg), staged, confirmed, OptStr(msg, "head"), alsoUnstaged);
                }
                finally
                {
                    await s.RefreshStatusAsync();
                }
            }
            case "git.commit":
            {
                var s = Get(msg);
                var result = NeedsTrust(await GitService.CommitAsync(GitDir(msg), Str(msg, "message"), msg.GetProperty("all").GetBoolean()));
                await s.RefreshStatusAsync();
                if (!result.Ok) throw new InvalidOperationException(string.IsNullOrEmpty(result.Error) ? result.Text : result.Error);
                return result.Text.Trim();
            }
            case "git.branches":
                return (await GitService.GetBranchesAsync(GitDir(msg))).Select(b => new
                {
                    name = b.Name, remote = b.Remote, upstream = b.Upstream, ahead = b.Ahead, behind = b.Behind, gone = b.Gone, worktree = b.Worktree,
                });
            case "git.checkout":
            {
                // The branch picker: switch to a local branch, or to a remote one's local branch (made if needed).
                var s = Get(msg);
                var result = await GitService.CheckoutBranchAsync(GitDir(msg), Str(msg, "branch"), Bool(msg, "remote"), Bool(msg, "stash"));
                if (result.NeedsTrust) throw new RepoTrustRequiredException(result.Message);
                await s.RefreshStatusAsync();
                if (!result.Ok) throw new InvalidOperationException(result.Message);
                return result.Message;
            }
            case "git.createBranch":
            {
                // Visual Studio's New Branch: from a branch or commit, switched to unless unticked, with the changes
                // brought along or stashed first.
                var s = Get(msg);
                var result = await GitService.CreateBranchAsync(GitDir(msg), Str(msg, "branch").Trim(), OptStr(msg, "base"),
                    Bool(msg, "checkout"), Bool(msg, "stash"));
                if (result.NeedsTrust) throw new RepoTrustRequiredException(result.Message);
                await s.RefreshStatusAsync();
                if (!result.Ok) throw new InvalidOperationException(result.Message);
                return result.Message;
            }
            case "app.version":
                return UpdateService.CurrentVersion.ToString();
            case "notices.check":
                return (await NoticeService.CheckAsync()).Select(n => new { id = n.Id, kind = n.Kind, text = n.Text, linkLabel = n.LinkLabel, linkUrl = n.LinkUrl, color = n.Color });
            case "count.state":
                // Whether you've said yes to being counted (null: not asked yet), for the question along the top and the version menu.
                return CountMessage(TelemetryService.Load());
            case "count.set":
            {
                var state = TelemetryService.SetEnabled(Bool(msg, "enabled"));
                if (state.Enabled == true) _ = TelemetryService.PingIfDueAsync(CountUsage());   // this hour's, now that there's a yes
                return CountMessage(state);
            }
            case "update.check":
            {
                // The page decides when to ask (at start, then every 15 minutes, or from the menu).
                if (Remote != null) return new { current = UpdateService.CurrentVersion.ToString(), available = false };
                update = await UpdateService.CheckAsync();
                return new
                {
                    current = UpdateService.CurrentVersion.ToString(),
                    available = update != null,
                    version = update?.Version.ToString(),
                    name = update?.Name,
                    pageUrl = update?.PageUrl,
                    notes = update?.Notes,
                    canInstall = update?.CanInstall == true,
                    // A Linux package is installed first, after the system asks for an administrator's password.
                    asksPassword = UpdateService.Install is InstallKind.Deb or InstallKind.Rpm,
                };
            }
            case "update.install":
            {
                var info = update ?? throw new InvalidOperationException("Check for updates first.");
                if (!info.CanInstall) throw new InvalidOperationException("This copy of LlamaTree can't install the update itself: get the new version from its release page.");
                var installer = await UpdateService.DownloadAsync(info);
                // The update waits for both the window and this host to end: the installer can't replace files either has open.
                int[] processes = window.ProcessId is { } w ? [Environment.ProcessId, w] : [Environment.ProcessId];
                if (UpdateService.Install == InstallKind.Windows)
                {
                    NoteConversationsForResume();
                    UpdateService.InstallAfterExit(installer, processes);
                }
                else
                {
                    // Installed (or unpacked, or on a Mac copied beside the app) now, while a failure can still be shown;
                    // the app reopens once it has closed.
                    var mac = UpdateService.Install == InstallKind.Mac;
                    string finish;
                    try { finish = mac ? await MacUpdate.PrepareAsync(installer, processes) : await LinuxUpdate.PrepareAsync(UpdateService.Install, installer, processes); }
                    finally { try { Directory.Delete(Path.GetDirectoryName(installer)!, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
                    NoteConversationsForResume();
                    if (mac) MacUpdate.FinishAfterExit(finish);
                    else LinuxUpdate.FinishAfterExit(finish);
                }
                // Close once this reply is on its way, and end the host: setup waits for both.
                RunOnUi(() => { window.Close(); QuitRequested?.Invoke(); });
                return null;
            }
            case "git.suggestMessage":
                // Visual Studio-style "Generate commit message": the session's agent (or the first installed that can
                // change nothing) describes what Commit would take. One that keeps its tools writes only once the person
                // says yes: the page is answered with { consent } and asks, then sends back its one-use token as "allow".
            {
                string[] request = ["git.suggestMessage", Str(msg, "id"), OptStr(msg, "detail") ?? ""];
                try
                {
                    return await CommitMessageService.SuggestAsync(GitDir(msg), OptStr(msg, "detail"), Get(msg).Agent,
                        HeadlessAgent.Consent.Redeem(OptStr(msg, "allow"), request));
                }
                catch (HeadlessAgent.ConsentNeeded c) { return ConsentQuestion(c.Agent, request); }
            }
            case "git.pr":
            {
                // The open pull request for the session's branch (GitHub or Azure DevOps), plus links for its menu.
                var s = Get(msg);
                var root = GitDir(msg);
                var branch = (await GitService.GetStatusAsync(root)).Branch;
                if (branch == null || branch.StartsWith('(')) return null;
                var host = await PullRequestService.GetHostAsync(root, branch);
                if (host == null) return null;
                PullRequestInfo? pr = null;
                try { pr = await PullRequestService.FindAsync(host, branch); }
                catch (Exception) { /* offline, timed out or refused: just no chip */ }
                return new
                {
                    branch,
                    host = host.IsGitHub ? "GitHub" : "Azure DevOps",
                    webUrl = host.WebUrl,
                    pullRequestsUrl = host.PullRequestsUrl,
                    newUrl = host.NewPullRequestUrl(branch),
                    pr = pr == null ? null : new { number = pr.Number, title = pr.Title, url = pr.Url, draft = pr.IsDraft },
                };
            }
            case "git.branchPr":
            {
                // In flight: the open pull request for any branch (not only the session's), and the link to open one.
                var root = GitDir(msg);
                var branch = Str(msg, "branch");
                var host = await PullRequestService.GetHostAsync(root, branch);
                if (host == null) return null;
                PullRequestInfo? pr = null;
                try { pr = await PullRequestService.FindAsync(host, branch); }
                catch (Exception) { /* offline, timed out or refused: no pull request shown */ }
                return new
                {
                    branch,
                    host = host.IsGitHub ? "GitHub" : "Azure DevOps",
                    newUrl = host.NewPullRequestUrl(branch),
                    pr = pr == null ? null : new { number = pr.Number, title = pr.Title, url = pr.Url, draft = pr.IsDraft },
                };
            }
            case "git.pushBranch":
            {
                var s = Get(msg);
                var result = await GitService.PushBranchAsync(GitDir(msg), Str(msg, "branch"));
                NeedsTrust(result);
                foreach (var x in sessions.Values) _ = x.RefreshStatusAsync();   // whichever worktree has it checked out
                var text = string.Join('\n', new[] { result.Error, result.Text.Trim() }.Where(t => !string.IsNullOrWhiteSpace(t)));
                if (!result.Ok) throw new InvalidOperationException(text.Length > 0 ? text : "push failed");
                return text;
            }
            case "git.branchDeleteInfo":
                // For Delete branch's confirm dialog: a local branch, or with remote set, a remote one ("origin/feature/x").
                return Bool(msg, "remote")
                    ? await GitService.RemoteBranchDeleteInfoAsync(GitDir(msg), Str(msg, "branch"))
                    : await GitService.BranchDeleteInfoAsync(GitDir(msg), Str(msg, "branch"));
            case "git.deleteBranch":
            {
                var dir = GitDir(msg);
                var branch = Str(msg, "branch");
                // The remote branch the dialog named, when it showed one: the delete is held to exactly that.
                var shown = OptStr(msg, "remoteName") is { } remoteName && OptStr(msg, "remoteRef") is { } remoteRef && OptStr(msg, "remoteTip") is { } remoteTip
                    ? new RemoteBranchTarget(remoteName, remoteRef, remoteTip) : null;
                if (Bool(msg, "remote"))
                {
                    // The name alone can mean another remote and branch by now, so nothing is deleted on its word.
                    if (shown == null) throw new InvalidOperationException($"The page didn't say which remote branch it showed for {branch}. Nothing was deleted; try again.");
                    var pushed = NeedsTrust(await GitService.DeleteRemoteBranchAsync(dir, branch, shown));
                    foreach (var x in sessions.Values) _ = x.RefreshStatusAsync();
                    if (!pushed.Ok) throw new InvalidOperationException(pushed.Error.Trim().Length > 0 ? pushed.Error.Trim() : "The push failed.");
                    return new { ok = true, message = $"Deleted {branch} on the remote.", deleted = false, remoteDeleted = true, remoteError = (string?)null };
                }
                var result = await GitService.DeleteBranchAsync(dir, branch, Bool(msg, "deleteRemote"), OptStr(msg, "tip"), shown);
                if (result.NeedsTrust) throw new RepoTrustRequiredException(result.Message);
                // Whichever worktree tracked it, and every history that showed it, follow.
                foreach (var x in sessions.Values) _ = x.RefreshStatusAsync();
                if (!result.Ok) throw new InvalidOperationException(result.Message);
                return result;
            }
            case "git.fetch":
            case "git.pull":
            case "git.push":
            {
                var s = Get(msg);
                var dir = GitDir(msg);
                var result = type switch
                {
                    "git.fetch" => await GitService.FetchAsync(dir),
                    "git.pull" => await GitService.PullAsync(dir),
                    _ => await GitService.PushAsync(dir),
                };
                NeedsTrust(result);
                await s.RefreshStatusAsync();   // ahead/behind and history follow
                // git reports progress and results on stderr; stdout carries the rest (e.g. pull's file summary).
                var text = string.Join('\n', new[] { result.Error, result.Text.Trim() }.Where(t => !string.IsNullOrWhiteSpace(t)));
                if (!result.Ok) throw new InvalidOperationException(text.Length > 0 ? text : $"{type[4..]} failed");
                return text;
            }
            case "openFile":
            {
                var root = GitDir(msg);
                var path = Str(msg, "path");
                var full = GitService.FullPathInRepo(root, path) ?? throw new InvalidOperationException("That file is outside the repository.");
                if (!File.Exists(full)) return null;
                if (GitService.ExistingPathInRepo(root, path) == null)
                    throw new InvalidOperationException("That file is outside the repository (it is reached through a link).");
                await Task.Run(() => OpenFile(full));
                return null;
            }
            case "git.openFolder":
            {
                // A folder of the Git Changes tree. If its changes are deletions it may be gone: the nearest folder
                // above it that's still there, at most the repository's own.
                var root = GitDir(msg);
                var path = Str(msg, "path").TrimEnd('/', '\\');
                if (GitService.FullPathInRepo(root, path) == null) throw new InvalidOperationException("That folder is outside the repository.");
                while (path.Length > 0 && !Directory.Exists(Path.Combine(root, path))) path = Path.GetDirectoryName(path) ?? "";
                var target = path.Length == 0 ? root
                    : GitService.ExistingPathInRepo(root, path) ?? throw new InvalidOperationException("That folder is outside the repository (it is reached through a link).");
                OpenFolder(target);
                return null;
            }
        }
        return null;
    }

    private void NoteConversationsForResume()
    {
        // Sessions with their own conversation keep it in sessions.json; the note is for the others (e.g. a command
        // with its own options the app doesn't look after).
        foreach (var s in sessions.Values) CatchUpConversation(s);
        var map = new Dictionary<string, string>();
        foreach (var s in sessions.Values)
        {
            if (s.IsRunning && LiveConversation(s) is { } live) map[s.Id] = live;
            // A Claude session starts when it's first opened, so one not opened since the last update still has that
            // update's note to use: it's passed on rather than lost.
            else if (!s.IsRunning && s.ResumeOnce != null) map[s.Id] = s.ResumeOnce;
        }
        try { File.WriteAllText(ResumeFile, JsonSerializer.Serialize(map)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* sessions start fresh instead */ }
    }

    private TerminalSession Get(JsonElement msg) =>
        sessions.TryGetValue(Str(msg, "id"), out var s) ? s : throw new KeyNotFoundException("Unknown session");

    /// <summary>
    /// One session's part of a plugins.activity answer: the events of the conversation its Claude is in (or the saved one
    /// it would resume), from the version the page has (<paramref name="have"/>: id → { conversation, version }) on.
    /// </summary>
    private static object ActivityOf(string id, TerminalSession? s, JsonElement have)
    {
        string? conversation = null, path = null;
        if (s != null)
        {
            if (s.IsRunning && ConversationReader.FindLiveSession(s.ProcessIds()) is { } live)
            {
                conversation = live.SessionId;
                path = ConversationReader.FindTranscript(live.SessionId, live.Cwd);
            }
            if (path == null && s.Info.Conversation is { } saved)
            {
                conversation = saved;
                path = ConversationReader.FindTranscript(saved, s.Info.Directory);
            }
        }
        if (path == null) return new { id, found = false, conversation, version = 0L, from = 0, events = Array.Empty<ActivityEvent>() };
        var data = ActivityReader.Read(path);
        var from = 0;
        if (have.ValueKind == JsonValueKind.Object && have.TryGetProperty(id, out var mine) && OptStr(mine, "conversation") == conversation &&
            mine.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number)
            from = (int)Math.Clamp(v.GetInt64(), 0, data.Events.Count);
        return new { id, found = true, conversation, version = data.Version, from, events = data.Events.Skip(from).ToArray() };
    }

    /// <summary>A session as the assistant is told about it: its conversation is the one its agent is in, or the saved one while it's stopped.</summary>
    private static SessionBrief BriefOf(TerminalSession s, string name, string? project, string status)
    {
        var agent = s.Agent;
        var conv = agent == null ? null : (s.IsRunning ? agent.ReadConversation(s, s.ProcessIds()) : null) ?? agent.ReadSavedConversation(s);
        return new SessionBrief(s.Id, name.Length > 0 ? name : s.Id, project, s.Info.Directory, status, agent, conv);
    }

    /// <summary>A command refused until the repository is trusted becomes the error the page asks about.</summary>
    private static GitResult NeedsTrust(GitResult result) => result.NeedsTrust ? throw new RepoTrustRequiredException(result.Error) : result;

    private string GitDir(JsonElement msg)
    {
        var s = Get(msg);
        return s.RepoRoot ?? s.Info.Directory;
    }

    /// <summary>The count's state for the page: enabled is null until you've answered.</summary>
    private static object CountMessage(CountState s) => new { enabled = s.Enabled, lastSent = s.LastSent?.ToString("yyyy-MM-dd'T'HH:00'Z'") };

    /// <summary>What the count says about use: how many projects and sessions are open. Read on the UI thread.</summary>
    private CountUsage CountUsage() => new(projects.Count, sessions.Count);

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static string? OptStr(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>
    /// The answer that has the page ask the person: who would answer, whether it keeps its tools (so it could change files
    /// and run commands too), the one-use token to send back as "allow" once they say yes (see HeadlessAgent.Consent), and
    /// for a plugin's question, the question as it would be sent, for the dialog to show.
    /// </summary>
    private static object ConsentQuestion(AgentProfile agent, IReadOnlyList<string> request, string? question = null) =>
        new { consent = new { name = agent.Name, tools = !agent.HeadlessChangesNothing, token = HeadlessAgent.Consent.Issue(agent, request), question } };

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>The start of a text on one line, for the conversation rail's hover cards.</summary>
    private static string? Preview(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= max ? text : text[..max] + "…";
    }
}
