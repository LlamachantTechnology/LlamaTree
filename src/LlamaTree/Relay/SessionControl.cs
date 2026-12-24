namespace LlamaTree.Relay;

/// <summary>A session as session control knows it.</summary>
/// <param name="StartedBy">The session that started this one through <see cref="SessionControl.StartAsync"/>, if one did.</param>
/// <param name="IsAgent">It runs a coding agent (only those can use the tools, or be started).</param>
/// <param name="Server">The server it runs on (how it's reached), or null for this computer: its folders are that computer's.</param>
/// <param name="Agent">The id of the agent it runs (claude, codex...), or null for another command.</param>
/// <param name="Conversation">The conversation it's in (or reopens when started), if it has one of its own.</param>
/// <param name="Options">Its command as a session started from it would run it: its agent and options, without what picks a conversation.</param>
/// <param name="Borrowed">
/// <paramref name="StartedBy"/> didn't start it in the first place: it started it again (start_session with the
/// conversation it held) and drives it only until it stops, when it's as it was before (yours, say).
/// </param>
internal sealed record ControlSession(string Id, string Name, string Directory, string? Project, string? StartedBy, bool IsAgent, bool Running,
    string? Server = null, string? Agent = null, string? Conversation = null, string? Options = null, bool Borrowed = false);

/// <summary>A saved conversation a new session could resume: whose it is, the folder it was had in (if the agent says), and its title.</summary>
internal sealed record FoundConversation(string Id, string Agent, string? Folder, string Title);

/// <summary>What a session's agent was last asked and answered, from its conversation.</summary>
/// <param name="PendingTool">The tool call its last reply ends with, if any: what a permission prompt is about.</param>
/// <param name="PendingFull">That call's input in full, where its agent's conversation gives it: what whoever answers the prompt must have read.</param>
/// <param name="PendingId">An id of that very call (<see cref="SessionControl.PromptId"/>): an answer names it, so it can't land on a later prompt.</param>
internal sealed record SessionReport(string? LastPrompt, string? LastReply, string? PendingTool, string? PendingFull = null, string? PendingId = null);

/// <summary>What <see cref="SessionControl"/> needs of the app: its sessions, and doing things to them.</summary>
internal interface IControlHost
{
    IReadOnlyList<ControlSession> Sessions();

    /// <summary>
    /// Adds and starts a session running <paramref name="parent"/>'s agent with its options, in a new conversation that
    /// starts with <paramref name="prompt"/>; its id. Given <paramref name="conversation"/>, it reopens that saved
    /// conversation instead, and the prompt (if any) is typed once its agent is up. With <paramref name="within"/>, the
    /// folder must really be inside that one, links resolved, on the computer it runs on (a link inside an allowed folder
    /// can lead anywhere); the session is started in the folder as resolved. Throws <see cref="ControlException"/> when it isn't.
    /// With <paramref name="command"/>, it runs that agent instead (a team's collaborator, which the person chose).
    /// </summary>
    Task<string> StartAsync(string parent, string name, string directory, string prompt, string? within, string? conversation = null, string? command = null);

    /// <summary>
    /// Starts the stopped session <paramref name="id"/> again, in the conversation it holds, as one <paramref name="parent"/>
    /// started: it's <paramref name="parent"/>'s to drive, and held to <paramref name="within"/> (its folder must really
    /// be inside, links resolved, as for <see cref="StartAsync"/>). One <paramref name="parent"/> didn't start in the
    /// first place is only borrowed (<see cref="ControlSession.Borrowed"/>): once it stops (stopped, its agent quit,
    /// LlamaTree restarted) the host puts it back as it was, whose it was and the folder it was held to, if any.
    /// <paramref name="prompt"/> (if any) is typed once its agent is up. Its folder as resolved. Throws
    /// <see cref="ControlException"/> when it can't be (it's running after all, its folder leads elsewhere).
    /// </summary>
    Task<string> RestartAsync(string parent, string id, string prompt, string within);

    /// <summary>Gives a borrowed session back now, as it was before it was lent (it needn't have stopped); nothing for any other.</summary>
    void Return(string id);

    /// <summary>
    /// The saved conversation <paramref name="id"/>, whichever agent's it is, on the computer <paramref name="parent"/>
    /// runs on; null when no agent there has saved it. Throws <see cref="ControlException"/> when that can't be asked.
    /// </summary>
    Task<FoundConversation?> FindConversationAsync(string parent, string id);

    /// <summary>A new worktree of <paramref name="parent"/>'s repository on the new branch <paramref name="branch"/>; its folder. Throws <see cref="ControlException"/>.</summary>
    Task<string> AddWorktreeAsync(string parent, string branch);

    /// <summary>Types <paramref name="text"/> into the session's terminal and sends it, as you would.</summary>
    void TypePrompt(string id, string text);

    /// <summary>Sends keys to the session's terminal (Enter, Esc).</summary>
    void SendKeys(string id, string keys);

    void Stop(string id);

    /// <summary>Stops the session if it's running, and removes it from LlamaTree (its conversation is kept, as when you remove one).</summary>
    void Remove(string id);

    SessionReport? Report(string id);
}

/// <summary>A session wants to start another, and you're asked (see <see cref="SessionControl.Asked"/>).</summary>
/// <param name="Prompt">Its first prompt; resuming <paramref name="Conversation"/>, the prompt sent once it has reopened it, or empty for none.</param>
/// <param name="Conversation">The saved conversation it resumes, or null for a new one; <paramref name="ConversationTitle"/> is its title.</param>
/// <param name="Restarts">The stopped session that holds that conversation, started again instead of a new one (<paramref name="Name"/> is its name); or null.</param>
internal sealed record SpawnRequest(string Id, string From, string Name, string Directory, string? Branch, string Prompt,
    string? Conversation = null, string? ConversationTitle = null, string? Restarts = null);

/// <summary>One thing a session did to another (or tried to), for the Permissions log.</summary>
internal sealed record ControlLogEntry(DateTime At, string From, string? Target, string Action, string Detail, bool Ok);

/// <summary>Something an agent asked that it can't have; the message says why, for the agent.</summary>
internal sealed class ControlException(string message) : Exception(message);

/// <summary>
/// Lets a session's agent start sessions and drive them: type prompts into them, see what they're doing and what they
/// answered, wait for them, answer their permission prompts, interrupt and stop them. A session controls only the
/// sessions it started. Starting one goes by <see cref="ControlPolicy"/> (with no rule you're asked, and the call waits
/// for your answer), always runs the starter's own agent and options (never a command of the agent's choosing), in its
/// folder, a folder another session of its project uses, a folder inside either, or a new worktree; and is limited in
/// number and rate.
/// Everything is logged. While messages are paused (<see cref="RelayPolicy.Paused"/>) none of it works. Thread safe.
/// </summary>
internal sealed class SessionControl
{
    public const int MaxChildren = 20;
    public const int MaxStarted = 50;
    public const int MaxPrompt = 8000;
    public const int MaxName = 60;
    public const int PromptsPerMinute = 10;
    public const int SpawnsPerMinute = MaxChildren;
    public const int MaxLog = 300;
    public const int MaxReply = 6000;
    public static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(110);
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(110);

    /// <summary>After a prompt, how long a session may take to start working before waiting counts it as done anyway.</summary>
    public static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(20);

    /// <summary>As <see cref="StartGrace"/>, for a new session, whose agent has to start (and may ask to trust its folder) first.</summary>
    public static readonly TimeSpan FirstStartGrace = TimeSpan.FromSeconds(60);

    // The page's words for a session's state (see statusClass in app.js).
    public const string Working = "working", Asking = "asking", Idle = "running", Done = "attention", Exited = "exited";

    private readonly ControlPolicy policy;
    private readonly IControlHost host;
    private readonly Func<bool> paused;
    private readonly Func<DateTime> now;
    private readonly Lock gate = new();
    private readonly Dictionary<string, string> status = [];

    /// <summary>What the screen of each session that is asking shows, as the page read it (plain text).</summary>
    private readonly Dictionary<string, string> screens = [];

    /// <summary>The most of a screen that is kept and shown, in characters: its end, where a question is.</summary>
    public const int MaxScreen = 4000;

    /// <summary>The most keys one answer presses on a question's screen.</summary>
    public const int MaxKeys = 6;
    /// <summary>A session's last prompt (or start): when, whether it has been seen working since, and how long it may take to.</summary>
    private readonly Dictionary<string, (DateTime At, bool SawWorking, TimeSpan Grace)> prompted = [];

    /// <summary>Sessions being started for each session, not yet in the host's list.</summary>
    private readonly Dictionary<string, int> starting = [];

    /// <summary>The conversations being resumed right now (see <see cref="Reserve"/>), from the last check to the session being in the host's list.</summary>
    private readonly HashSet<string> resuming = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The stopped sessions started again whose process isn't running yet (the page starts it), and when each was: not
    /// started a second time meanwhile (see <see cref="StartingAgain"/>).
    /// </summary>
    private readonly Dictionary<string, DateTime> restarting = [];
    private readonly Dictionary<string, TaskCompletionSource> statusChanged = [];
    private readonly Dictionary<string, (SpawnRequest Request, TaskCompletionSource<bool> Answer)> asks = [];
    private readonly Dictionary<string, Queue<DateTime>> rate = [];
    private readonly List<ControlLogEntry> log = [];
    private int logVersion;

    public SessionControl(ControlPolicy policy, IControlHost host, Func<bool> paused, Func<DateTime>? now = null)
    {
        this.policy = policy;
        this.host = host;
        this.paused = paused;
        this.now = now ?? (() => DateTime.UtcNow);
    }

    public ControlPolicy Policy => policy;

    /// <summary>A session asked to start one and no rule says: ask the person, and answer with <see cref="AnswerSpawn"/>.</summary>
    public event Action<SpawnRequest>? Asked;

    /// <summary>A question from <see cref="Asked"/> is settled (answered, timed out or abandoned): close it if it's showing.</summary>
    public event Action<string>? Settled;

    /// <summary>The log changed.</summary>
    public event Action? Changed;

    // ---------------------------------------------------------------- state from the page

    /// <summary>The session's state as the page shows it (working, asking, running, attention, exited).</summary>
    public void SetStatus(string id, string state, string? screen = null)
    {
        TaskCompletionSource? tcs;
        lock (gate)
        {
            // What it shows while it asks, for the session that started it to read (see Summary): kept only as long as it asks.
            if (state == Asking && !string.IsNullOrWhiteSpace(screen)) screens[id] = screen.Length <= MaxScreen ? screen : screen[^MaxScreen..];
            else if (state != Asking) screens.Remove(id);
            if (state != Exited) restarting.Remove(id);   // the page says so only once its process is running
            if (status.TryGetValue(id, out var was) && was == state) return;
            status[id] = state;
            if (state == Working && prompted.TryGetValue(id, out var p)) prompted[id] = p with { SawWorking = true };
            statusChanged.Remove(id, out tcs);
        }
        tcs?.TrySetResult();
    }

    public string StatusOf(string id)
    {
        lock (gate) return status.GetValueOrDefault(id, Idle);
    }

    public List<SpawnRequest> Pending()
    {
        lock (gate) return asks.Values.Select(a => a.Request).ToList();
    }

    public int LogVersion { get { lock (gate) return logVersion; } }

    /// <summary>Newest first.</summary>
    public List<ControlLogEntry> Log()
    {
        lock (gate) return Enumerable.Reverse(log).ToList();
    }

    public void ClearLog()
    {
        lock (gate) { log.Clear(); logVersion++; }
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- starting a session

    /// <summary>
    /// Starts a session for <paramref name="from"/>: named <paramref name="name"/>, starting on <paramref name="prompt"/>,
    /// in <paramref name="directory"/> (default: the starter's folder) or, given <paramref name="branch"/>, in a new
    /// worktree on that new branch. Given <paramref name="conversation"/>, it resumes that saved conversation of the
    /// starter's agent instead, in the folder it was had in (which must be one it may use), named after it unless
    /// named, and the prompt is optional: sent once it has reopened it. A conversation a stopped session holds isn't
    /// opened in a second one: that session is started again instead, and is the starter's to drive (see
    /// <see cref="Resumable"/>): for good if the starter started it in the first place, otherwise borrowed, until it
    /// stops. Waits for your answer when no rule says. The session's id, folder and name, whether it's an existing one
    /// started again, and whether that one is only borrowed.
    /// </summary>
    public async Task<(string Id, string Directory, string Name, bool Restarted, bool Borrowed)> StartAsync(string from, string name, string prompt, string? directory, string? branch,
        string? conversation = null, CancellationToken cancel = default)
    {
        var me = Me(from);
        name = (name ?? "").Trim();
        prompt = (prompt ?? "").Trim();
        branch = string.IsNullOrWhiteSpace(branch) ? null : branch.Trim();
        conversation = string.IsNullOrWhiteSpace(conversation) ? null : conversation.Trim();
        FoundConversation? resume = null;
        ControlSession? held = null;   // the stopped session that has the conversation: started again, rather than a new one
        if (conversation != null)
        {
            if (branch != null) throw new ControlException("A resumed conversation carries on in the folder it was had in, so it can't go on a new branch: leave out branch.");
            (resume, held) = await Resumable(me, conversation);
            if (held != null) name = held.Name;   // it keeps its name (yours, which needn't fit what an agent may give)
            else if (name.Length == 0) name = NameFrom(resume.Title);
        }
        if (held == null)
        {
            if (name.Length == 0) throw new ControlException("Give the new session a name.");
            if (name.Length > MaxName) throw new ControlException($"A session's name can be up to {MaxName} characters.");
            if (name.Any(char.IsControl)) throw new ControlException("A session's name can't hold control characters.");
        }
        if (resume == null || prompt.Length > 0) CheckPrompt(prompt);   // resuming, a prompt is optional
        if (branch != null && !string.IsNullOrWhiteSpace(directory)) throw new ControlException("Give a folder or a new branch (for a new worktree), not both.");
        var (folder, within) = branch != null ? ($"a new worktree on the branch {branch}", null)
            : held != null ? ResumeFolder(me, resume!, held.Directory, directory)   // where that session is
            : resume?.Folder is { } had ? ResumeFolder(me, resume, had, directory)
            // Where it was had isn't known, so it can't be checked: any project's conversation could be read back by its id.
            : resume != null ? throw new ControlException($"Conversation {resume.Id} doesn't say which folder it was had in, so it can't be checked to be one a session " +
                "started from this one may use, and it isn't resumed from here. The person can resume it with \"Resume a different conversation…\".")
            : AllowedFolder(me, directory);
        CheckLimits(me);

        var decision = policy.Decide(ControlAbility.Spawn, me.Id, me.Project, me.StartedBy != null).Decision;
        // A rule lets it start sessions that run its own agent and options. A session started again keeps its own
        // command, so one with other options (a permission mode, say) is yours to say yes to each time.
        if (decision == RelayDecision.Allow && held != null && !string.Equals(held.Options, me.Options, StringComparison.Ordinal))
            decision = RelayDecision.Ask;
        if (decision == RelayDecision.Deny)
        {
            AddLog(from, null, "start", $"\"{name}\": not allowed", false);
            throw new ControlException("This session isn't allowed to start sessions. The person can change that in LlamaTree's Permissions.");
        }
        // Counted before asking, so a session can't line up question after question for the person.
        Take(from, SpawnsPerMinute, "start");
        if (decision == RelayDecision.Ask)
        {
            lock (gate)
            {
                if (asks.Values.Any(a => a.Request.From == from))
                    throw new ControlException("This session is already waiting for the person's answer about starting a session; wait for it before asking for another.");
            }
            if (!await AskAsync(new SpawnRequest(Guid.NewGuid().ToString("N")[..12], from, name, folder, branch, prompt, resume?.Id, resume?.Title, held?.Id), cancel))
                throw new ControlException("The person didn't allow it, so no session was started.");
        }
        // One at a time for a conversation, from the check below until its session is in the list: two resumes of it
        // at once would both find it free, and both open it (or both take the stopped session that holds it).
        var reserved = resume != null ? Reserve(me, resume) : null;
        try
        {
            if (resume != null) CheckStillResumable(me, conversation!, resume, held);
            me = Me(from);   // a while may have passed: still there, still within the limits
            // Held from here until the new session is in the list, so two at once can't both pass the limits.
            CheckLimits(me, hold: true);
        }
        catch
        {
            Release(reserved);
            throw;
        }
        string? dir = null;
        try
        {
            dir = branch != null ? await host.AddWorktreeAsync(from, branch) : folder;
            within ??= dir;   // a worktree it made: held to that
            string id;
            if (held != null) (id, dir) = (held.Id, await host.RestartAsync(from, held.Id, prompt, within));
            else id = await host.StartAsync(from, name, dir, prompt, within, resume?.Id);
            // Started again, it isn't running until the page has started it, and nothing else about it need have changed
            // (one this session started itself is as it was): marked, so a second start_session doesn't start it over the first.
            var pending = held != null && host.Sessions().FirstOrDefault(s => s.Id == id) is { Running: false };
            lock (gate)
            {
                if (pending) restarting[id] = now();
                // Resumed without a prompt, it has nothing to work on: idle is done.
                prompted[id] = (now(), prompt.Length == 0, FirstStartGrace);
                if (held != null) status.Remove(id);   // what it was doing when it stopped says nothing now
            }
            // One it didn't start itself (yours, say) is its to drive only until it stops.
            var borrowed = held != null && (held.Borrowed || held.StartedBy != me.Id);
            AddLog(from, id, "start", $"\"{name}\" {(borrowed ? "borrowed and started again, " : held != null ? "started again, " : "")}{(resume != null ? $"resuming {resume.Id} " : "")}in {dir}", true);
            return (id, dir, name, held != null, borrowed);
        }
        catch (ControlException e)
        {
            AddLog(from, null, "start", $"\"{name}\": {e.Message}", false);
            throw branch != null && dir != null
                ? new ControlException(e.Message + $" The new worktree {dir} was left as it is.")
                : e;
        }
        finally
        {
            lock (gate) if (--starting[from] == 0) starting.Remove(from);
            Release(reserved);
        }
    }

    /// <summary>The most prompts a minute a team's hand-offs may type for one lead (a step can ask eight collaborators at once).</summary>
    public const int HandoffsPerMinute = 40;

    /// <summary>
    /// Starts a collaborator of the team <paramref name="from"/> leads: a session running <paramref name="command"/>, the
    /// agent the person chose for it in New Session, starting on <paramref name="prompt"/>. It goes in the lead's folder,
    /// in a new worktree on <paramref name="branch"/>, or in <paramref name="directory"/>, a worktree made for it before.
    /// The person chose the team themselves, so they aren't asked again; a rule against the lead starting sessions still
    /// holds, as do the limits. Called by LlamaTree for the team (never with an agent's own choice of command or folder).
    /// </summary>
    public async Task<(string Id, string Directory)> StartMemberAsync(string from, string name, string command, string prompt, string? branch = null, string? directory = null)
    {
        var me = Me(from);
        name = (name ?? "").Trim();
        if (name.Length > MaxName) name = name[..MaxName];
        prompt = (prompt ?? "").Trim();
        CheckPrompt(prompt);
        if (policy.Decide(ControlAbility.Spawn, me.Id, me.Project, me.StartedBy != null).Decision == RelayDecision.Deny)
        {
            AddLog(from, null, "start", $"\"{name}\": not allowed", false);
            throw new ControlException("A rule in LlamaTree's Permissions stops this session starting sessions, so its collaborators can't be started. The person can change that under Permissions › Agents.");
        }
        Take(from, SpawnsPerMinute, "start");
        CheckLimits(me, hold: true);
        try
        {
            var dir = branch != null ? await host.AddWorktreeAsync(from, branch) : directory ?? me.Directory;
            var id = await host.StartAsync(from, name, dir, prompt, dir, command: command);
            lock (gate) prompted[id] = (now(), false, FirstStartGrace);
            AddLog(from, id, "start", $"\"{name}\" ({command}) in {dir}", true);
            return (id, dir);
        }
        catch (ControlException e)
        {
            AddLog(from, null, "start", $"\"{name}\": {e.Message}", false);
            throw;
        }
        finally
        {
            lock (gate) if (--starting[from] == 0) starting.Remove(from);
        }
    }

    /// <summary>
    /// Takes the conversation for one start (see <see cref="resuming"/>), until <see cref="Release"/>; refused while
    /// another start has it. Conversations are a computer's own, so the same id on another isn't the same one.
    /// </summary>
    private string Reserve(ControlSession me, FoundConversation resume)
    {
        var key = me.Server + "\n" + resume.Id;
        lock (gate)
        {
            if (!resuming.Add(key))
                throw new ControlException($"Conversation {resume.Id} is being resumed for another session right now, and two sessions can't be in one conversation. " +
                    "See which session has it with list_sessions.");
        }
        return key;
    }

    private void Release(string? reserved)
    {
        if (reserved == null) return;
        lock (gate) resuming.Remove(reserved);
    }

    /// <summary>
    /// What <see cref="Resumable"/> found, checked again just before the start (a while may have passed, waiting for
    /// your answer), with the conversation reserved: no session has opened it meanwhile, and the stopped session that
    /// holds it is as it was: still there, stopped, in that conversation, and not started or borrowed by another since.
    /// </summary>
    private void CheckStillResumable(ControlSession me, string asked, FoundConversation resume, ControlSession? held)
    {
        var all = host.Sessions();
        if (held == null)
        {
            bool Same(string? c) => c != null && (string.Equals(c, asked, StringComparison.OrdinalIgnoreCase) || string.Equals(c, resume.Id, StringComparison.OrdinalIgnoreCase));
            if (all.FirstOrDefault(s => s.Server == me.Server && Same(s.Conversation)) is { } open)
                throw new ControlException($"Conversation {resume.Id} was opened meanwhile, in \"{open.Name}\" (id {open.Id}), and two sessions can't be in one conversation, so no session was started.");
            return;
        }
        var still = all.FirstOrDefault(s => s.Id == held.Id);
        if (still == null || still.Running || !string.Equals(still.Conversation, held.Conversation, StringComparison.OrdinalIgnoreCase)
            || still.StartedBy != held.StartedBy || still.Borrowed != held.Borrowed)
            throw new ControlException($"\"{held.Name}\" changed meanwhile (it was started, removed, given another conversation, or taken by another session), so it wasn't started. Try again.");
        if (still.Borrowed && still.StartedBy != me.Id)
            throw new ControlException($"\"{held.Name}\" is borrowed by another session already, so it isn't this session's to start.");
        if (StartingAgain(still)) throw BeingStarted(still);
    }

    /// <summary>
    /// Whether the stopped session <paramref name="s"/> (as the host has it now) was started again and its process
    /// isn't up yet. Until it is, or <see cref="FirstStartGrace"/> has passed (a start that failed), it isn't started
    /// again: the second start would stop the first's process.
    /// </summary>
    private bool StartingAgain(ControlSession s)
    {
        lock (gate)
        {
            if (!restarting.TryGetValue(s.Id, out var at)) return false;
            if (!s.Running && now() - at < FirstStartGrace) return true;
            restarting.Remove(s.Id);
            return false;
        }
    }

    private static ControlException BeingStarted(ControlSession s) =>
        new($"\"{s.Name}\" (id {s.Id}) is being started again right now, so it isn't started a second time. Wait for it with wait_for_session, or try again in a minute if it didn't start.");

    /// <summary>
    /// A prompt is typed into a terminal as text, so it may hold no control characters (Esc would break out of the
    /// paste and send keys of its own: Shift+Tab, Enter on a prompt) other than new lines and tabs; and it can't be a
    /// command to the agent itself (/ for its own commands, ! for running a shell command without asking).
    /// </summary>
    private static void CheckPrompt(string prompt)
    {
        if (prompt.Length == 0) throw new ControlException("There's no prompt: say what the session should do.");
        if (prompt.Length > MaxPrompt) throw new ControlException($"A prompt can be up to {MaxPrompt} characters; this one is {prompt.Length}.");
        if (HasControl(prompt, "\n\t\r"))
            throw new ControlException("A prompt can't hold control characters (escape sequences and the like); send plain text.");
        if (prompt[0] is '/' or '!')
            throw new ControlException("A prompt can't start with / or ! (the agent's own commands, and running shell commands): only the person types those.");
    }

    /// <summary>
    /// Whether text to be typed into a terminal holds a control character (C0, DEL or C1: Esc and the keys it starts,
    /// Enter, Ctrl+C and the like) other than those in <paramref name="allowed"/>. Panels check what they type with it too.
    /// </summary>
    internal static bool HasControl(string text, string allowed = "") => text.Any(c => char.IsControl(c) && !allowed.Contains(c));

    /// <summary>
    /// The folder a new session may use: the starter's own, one another session of its project uses, or a folder inside
    /// either (a relative path is taken from the starter's folder), and the folder it's in. Only sessions on the
    /// starter's own computer count: another computer's folders say nothing about this one's. Paths are compared as text
    /// here, in the way of the computer the sessions are on, and can't climb out with ".."; the computer the session
    /// starts on then checks the folder really is inside, with links resolved (see IControlHost.StartAsync).
    /// </summary>
    private (string Folder, string Within) AllowedFolder(ControlSession me, string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return (me.Directory, me.Directory);
        directory = directory.Trim();
        static bool Rooted(string p) => p.StartsWith('/') || p.StartsWith('\\') || (p.Length >= 2 && char.IsAsciiLetter(p[0]) && p[1] == ':');
        var sep = me.Directory.StartsWith('/') ? '/' : '\\';   // the starter's computer's way
        if (!Rooted(directory)) directory = me.Directory.TrimEnd('\\', '/') + sep + directory;
        if (directory.Split('\\', '/').Any(part => part == ".."))
            throw new ControlException("A folder can't be given with \"..\": give its full path, or one inside this session's folder.");
        var want = Norm(directory);
        var allowed = host.Sessions().Where(s => s.Id == me.Id || (me.Project != null && s.Project == me.Project && s.Server == me.Server)).Select(s => s.Directory);
        foreach (var d in allowed)
        {
            var root = Norm(d);
            if (string.Equals(root, want, StringComparison.OrdinalIgnoreCase)) return (d.TrimEnd('\\', '/'), d);
            if (root.Length > 0 && want.Length > root.Length + 1 && want.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
                return (d.TrimEnd('\\', '/') + sep + want[(root.Length + 1)..].Replace('/', sep), d);
        }
        throw new ControlException("A new session can use this session's folder, a folder another session of its project uses, a folder inside " +
            $"either, or a new worktree (give branch instead); {directory} is none of these.");
    }

    /// <summary>A path as text to compare: separators made one kind, "." and empty parts dropped (keeping a leading / or \), no trailing one.</summary>
    private static string Norm(string p)
    {
        var lead = p.StartsWith('/') || p.StartsWith('\\') ? "/" : "";
        return lead + string.Join('/', p.Split('\\', '/').Where(x => x.Length > 0 && x != "."));
    }

    /// <summary>
    /// The saved conversation <paramref name="id"/> for a session of <paramref name="me"/>'s to resume: its agent's
    /// (a started session runs the starter's agent), and not one a running session is in (two sessions in one
    /// conversation would write over each other's turns). One a stopped session holds comes with that session, which is
    /// started again in place of a new one for <paramref name="me"/> to drive; unless it's another session's to drive
    /// (one that's still there started it), or it's the one that started <paramref name="me"/> (it can't be both ways).
    /// </summary>
    private async Task<(FoundConversation Found, ControlSession? Held)> Resumable(ControlSession me, string id)
    {
        if (!LlamaTree.Sessions.TerminalSession.IsConversationId(id))
            throw new ControlException($"\"{Clip(id, 80)}\" isn't a conversation id (a GUID, or OpenCode's ses_...).");
        var found = await host.FindConversationAsync(me.Id, id)
            ?? throw new ControlException($"There's no saved conversation {id} {(me.Server != null ? "on " + me.Server : "on this computer")}. " +
                "Give the id of one an agent has saved (a conversation that hasn't had a prompt yet isn't saved).");
        if (!string.Equals(found.Agent, me.Agent, StringComparison.OrdinalIgnoreCase))
            throw new ControlException($"Conversation {id} is {found.Agent}'s, and a session this one starts runs this one's agent ({me.Agent ?? "none"}), " +
                "so it can't be resumed from here. The person can resume it with \"Resume a different conversation…\".");
        bool Same(string? c) => c != null && (string.Equals(c, id, StringComparison.OrdinalIgnoreCase) || string.Equals(c, found.Id, StringComparison.OrdinalIgnoreCase));
        var all = host.Sessions();
        var open = all.Where(s => s.Server == me.Server && Same(s.Conversation)).OrderByDescending(s => s.Running).FirstOrDefault();   // a running one first
        if (open == null) return (found, null);
        if (open.Id == me.Id) throw new ControlException($"Conversation {id} is this session's own: it can't be resumed in another session as well.");
        if (open.Running)
            throw new ControlException($"Conversation {id} is open already, in \"{open.Name}\" (id {open.Id}, running), and two sessions can't be in one conversation. " +
                (open.StartedBy == me.Id
                    ? open.Borrowed ? "This session has it already, until it stops: drive it with send_prompt."
                    : "This session started it: drive it with send_prompt, or close_session it first to resume it in a new one."
                    : "Ask the person to carry on in that session, or message it with send_message."));
        if (StartingAgain(open)) throw BeingStarted(open);
        var held = $"Conversation {id} is held by \"{open.Name}\" (id {open.Id}, stopped), ";
        if (open.StartedBy is { } by && by != me.Id && all.FirstOrDefault(s => s.Id == by) is { } owner)
            throw new ControlException(held + $"which \"{owner.Name}\" started and drives, so it isn't this session's to start. Ask the person to start it, or message \"{owner.Name}\" with send_message.");
        // Up from this session through the ones that started it (no further than there are sessions, whatever the list says).
        var up = me;
        for (var i = 0; i < all.Count && up?.StartedBy is { } parent; i++)
        {
            if (parent == open.Id)
                throw new ControlException(held + "which started this session (or the one that did), so this session can't start and drive it. Ask the person to start it.");
            up = all.FirstOrDefault(s => s.Id == parent);
        }
        return (found, open);
    }

    /// <summary>A name for a session resuming a conversation: its title, on one line and short enough.</summary>
    private static string NameFrom(string title)
    {
        var name = string.Join(' ', new string(title.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0 || name == "(untitled)") return "Resumed conversation";
        return name.Length <= MaxName ? name : name[..(MaxName - 1)].TrimEnd() + "…";
    }

    /// <summary>
    /// The folder a resumed conversation carries on in: <paramref name="had"/>, the one it was had in, which must be one
    /// a new session may use (see <see cref="AllowedFolder"/>); a folder given as well must be that one.
    /// </summary>
    private (string Folder, string Within) ResumeFolder(ControlSession me, FoundConversation resume, string had, string? directory)
    {
        (string Folder, string Within) allowed;
        try { allowed = AllowedFolder(me, had); }
        catch (ControlException)
        {
            throw new ControlException($"Conversation {resume.Id} was had in {had}, which a session started from this one can't use (only this session's folder, " +
                "a folder another session of its project uses, or a folder inside either). The person can resume it with \"Resume a different conversation…\".");
        }
        if (!string.IsNullOrWhiteSpace(directory) && !string.Equals(Norm(AllowedFolder(me, directory).Folder), Norm(allowed.Folder), StringComparison.OrdinalIgnoreCase))
            throw new ControlException($"Conversation {resume.Id} was had in {had}, and carries on there: leave out directory, or give that folder.");
        return allowed;
    }

    /// <summary>
    /// Refuses a session past the limits. Counted with the ones being started (<see cref="starting"/>) and the ones just
    /// started whose process the page hasn't started yet. Reads the host's sessions first, then checks under the lock.
    /// </summary>
    private void CheckLimits(ControlSession me, bool hold = false)
    {
        var all = host.Sessions();
        lock (gate)
        {
            bool Live(ControlSession s) => s.Running || (prompted.TryGetValue(s.Id, out var p) && now() - p.At < p.Grace);
            if (all.Count(s => s.StartedBy == me.Id && Live(s)) + starting.GetValueOrDefault(me.Id) >= MaxChildren)
                throw new ControlException($"This session already has {MaxChildren} sessions it started running. Stop one (stop_session) first.");
            if (all.Count(s => s.StartedBy != null && Live(s)) + starting.Values.Sum() >= MaxStarted)
                throw new ControlException($"{MaxStarted} sessions started by agents are running already, the most LlamaTree allows. Wait for some to finish and be stopped.");
            if (hold) starting[me.Id] = starting.GetValueOrDefault(me.Id) + 1;
        }
    }

    /// <summary>Asks you through <see cref="Asked"/>, waiting up to <see cref="AskTimeout"/>; true if you allowed it.</summary>
    private async Task<bool> AskAsync(SpawnRequest request, CancellationToken cancel)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) asks[request.Id] = (request, answer);
        Asked?.Invoke(request);
        try
        {
            var done = await Task.WhenAny(answer.Task, Task.Delay(AskTimeout, cancel));
            if (done == answer.Task) return answer.Task.Result;
            cancel.ThrowIfCancellationRequested();
            AddLog(request.From, null, "start", $"\"{request.Name}\": no answer in time", false);
            throw new ControlException($"The person didn't answer within {AskTimeout.TotalSeconds:0} seconds, so no session was started. Tell them what you wanted to start, and try again when they're ready.");
        }
        finally
        {
            bool removed;
            lock (gate) removed = asks.Remove(request.Id);
            if (removed) Settled?.Invoke(request.Id);
        }
    }

    /// <summary>
    /// Your answer to a <see cref="SpawnRequest"/>. <paramref name="scope"/>: "once", or "session"/"project" to also make
    /// it the rule for the session or its project.
    /// </summary>
    public void AnswerSpawn(string requestId, bool allow, string scope)
    {
        (SpawnRequest Request, TaskCompletionSource<bool> Answer) ask;
        lock (gate)
        {
            if (!asks.Remove(requestId, out ask)) return;
        }
        var me = host.Sessions().FirstOrDefault(s => s.Id == ask.Request.From);
        var decision = allow ? RelayDecision.Allow : RelayDecision.Deny;
        if (scope == "session") policy.Set(ControlAbility.Spawn, ask.Request.From, decision);
        else if (scope == "project" && me?.Project != null) policy.Set(ControlAbility.Spawn, ControlPolicy.ProjectPrefix + me.Project, decision);
        if (!allow) AddLog(ask.Request.From, null, "start", $"\"{ask.Request.Name}\": you said no", false);
        Settled?.Invoke(requestId);
        ask.Answer.TrySetResult(allow);
    }

    // ---------------------------------------------------------------- driving the sessions it started

    /// <summary>The sessions <paramref name="from"/> started, with their states.</summary>
    public List<(ControlSession Session, string Status)> Children(string from) =>
        host.Sessions().Where(s => s.StartedBy == from).Select(s => (s, s.Running ? StatusOf(s.Id) : Exited)).ToList();

    /// <summary>
    /// Types a prompt into a session <paramref name="from"/> started, which must be idle. For a team's hand-off
    /// (<paramref name="handoff"/>) a session that isn't running is started again first, in its conversation.
    /// </summary>
    public void Prompt(string from, string target, string text, bool handoff = false)
    {
        var child = Child(from, target);
        text = (text ?? "").Trim();
        CheckPrompt(text);
        var stopped = !child.Running;
        switch (stopped ? Exited : StatusOf(child.Id))
        {
            case Exited when handoff: break;
            case Exited: throw new ControlException($"\"{child.Name}\" isn't running.");
            case Working: throw new ControlException($"\"{child.Name}\" is still working. Wait for it (wait_for_session) before sending another prompt.");
            case Asking: throw new ControlException($"\"{child.Name}\" is waiting for an answer to a prompt. See what it asks (get_session), then answer_prompt.");
        }
        lock (gate)
        {
            // Idle just after a prompt only means it hasn't started on it yet.
            if (prompted.TryGetValue(child.Id, out var p) && !p.SawWorking && now() - p.At < p.Grace)
                throw new ControlException($"\"{child.Name}\" hasn't started on its last prompt yet. Wait for it (wait_for_session) before sending another.");
        }
        if (handoff) Take(from, HandoffsPerMinute, "handoff");
        else Take(from, PromptsPerMinute, "prompt");
        lock (gate) prompted[child.Id] = (now(), false, stopped ? FirstStartGrace : StartGrace);
        host.TypePrompt(child.Id, text);   // the host starts a stopped session first
        AddLog(from, child.Id, "prompt", Clip(text, 200), true);
    }

    /// <summary>
    /// Why a session <paramref name="from"/> started can't take a hand-off now (it's working, at a prompt, or hasn't
    /// started on its last one), or null when it can: asked before a retry changes anything, so one that can't be
    /// sent isn't spent.
    /// </summary>
    public string? Unready(string from, string target)
    {
        var child = Child(from, target);
        if (!child.Running) return null;   // a hand-off starts it again
        switch (StatusOf(child.Id))
        {
            case Working: return $"\"{child.Name}\" is still working. Wait for it (wait_for_session), then retry.";
            case Asking: return $"\"{child.Name}\" is waiting for an answer to a prompt. See what it asks (get_session) and have it answered (answer_prompt), then retry.";
        }
        lock (gate)
        {
            if (prompted.TryGetValue(child.Id, out var p) && !p.SawWorking && now() - p.At < p.Grace)
                return $"\"{child.Name}\" hasn't started on its last prompt yet. Wait for it (wait_for_session), then retry.";
        }
        return null;
    }

    /// <summary>How a session <paramref name="from"/> started is doing, and what it last answered.</summary>
    public string Describe(string from, string target)
    {
        var child = Child(from, target);
        return Summary(child, child.Running ? StatusOf(child.Id) : Exited);
    }

    /// <summary>
    /// Waits until a session <paramref name="from"/> started stops working (done, asking something, or stopped), at most
    /// <paramref name="timeout"/>; then describes it, or says it's still working.
    /// </summary>
    public async Task<string> WaitAsync(string from, string target, TimeSpan timeout, CancellationToken cancel = default)
    {
        var child = Child(from, target);
        var until = DateTime.UtcNow + (timeout > MaxWait ? MaxWait : timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout);
        while (true)
        {
            Task changed;
            string state;
            bool settled;
            var current = Me(child.Id);   // not under the lock: the host reads its sessions on the UI thread, which takes the lock too
            lock (gate)
            {
                state = current.Running ? status.GetValueOrDefault(child.Id, Idle) : Exited;
                var p = prompted.GetValueOrDefault(child.Id, (At: DateTime.MinValue, SawWorking: true, Grace: StartGrace));
                // Just after a prompt it may not have started working yet: idle then doesn't mean done.
                settled = state is Exited or Asking || (state != Working && (p.SawWorking || now() - p.At > p.Grace));
                changed = (statusChanged.TryGetValue(child.Id, out var t) ? t : statusChanged[child.Id] = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            }
            if (settled) return Summary(current, state);
            var left = until - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) return $"\"{child.Name}\" is still working. Wait again with wait_for_session, or check on it with get_session.";
            // Woken by a change of state, or every few seconds for the start grace and a stopped process.
            await Task.WhenAny(changed, Task.Delay(left < TimeSpan.FromSeconds(5) ? left : TimeSpan.FromSeconds(5), cancel));
            cancel.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// For a team's hand-off: waits until a session <paramref name="from"/> started is done with its prompt (idle after
    /// working, or stopped), its state is no longer <paramref name="seen"/>, or <paramref name="timeout"/> has passed.
    /// A permission prompt isn't the end of it: the state says so, and the wait goes on.
    /// </summary>
    public async Task<(string State, bool Done)> WaitStateAsync(string from, string target, string? seen, TimeSpan timeout, CancellationToken cancel = default)
    {
        var child = Child(from, target);
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            Task changed;
            string state;
            bool done;
            var current = Me(child.Id);
            lock (gate)
            {
                state = current.Running ? status.GetValueOrDefault(child.Id, Idle) : Exited;
                var p = prompted.GetValueOrDefault(child.Id, (At: DateTime.MinValue, SawWorking: true, Grace: StartGrace));
                // Just started or prompted, it may not show as running or working yet: neither means it's done.
                var early = !p.SawWorking && now() - p.At <= p.Grace;
                done = state != Working && state != Asking && !early;
                changed = (statusChanged.TryGetValue(child.Id, out var t) ? t : statusChanged[child.Id] = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            }
            var left = until - DateTime.UtcNow;
            if (done || state != seen || left <= TimeSpan.Zero) return (state, done);
            await Task.WhenAny(changed, Task.Delay(left < PollEvery ? left : PollEvery, cancel));
            cancel.ThrowIfCancellationRequested();
        }
    }

    /// <summary>How often a wait looks again without a change of state: for the start grace, and a process that stopped.</summary>
    public TimeSpan PollEvery { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>What a session <paramref name="from"/> started was last asked and answered, from its conversation.</summary>
    public SessionReport? ReportOf(string from, string target) => host.Report(Child(from, target).Id);

    /// <summary>Types a note from LlamaTree itself into a running session (a team's lead, told its step finished); not for an agent's use.</summary>
    public void Tell(string id, string text)
    {
        if (Find(id) is { Running: true }) host.TypePrompt(id, text);
    }

    /// <summary>A session by its id, or null; no check of who asks (for LlamaTree's own use, not an agent's).</summary>
    public ControlSession? Find(string id) => host.Sessions().FirstOrDefault(s => s.Id == id);

    /// <summary>
    /// An id of one tool call of a conversation: where it stands in it, which tool, and its input. Two calls differ in
    /// it even when the first 200 characters shown of them are the same.
    /// </summary>
    public static string PromptId(int turn, int item, string? tool, string? input) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{turn}\n{item}\n{tool}\n{input}")))[..8].ToLowerInvariant();

    /// <summary>
    /// Answers the permission prompt of a session <paramref name="from"/> started: its first choice (yes) or Esc (no).
    /// <paramref name="prompt"/> is the id get_session gave for the prompt that was read: when the session has since
    /// come to another one, nothing is answered.
    /// </summary>
    public void Answer(string from, string target, bool approve, string? prompt = null) => Answer(from, target, approve, prompt, null);

    /// <summary>An id of what a screen shows: an answer chosen for one screen isn't pressed on another.</summary>
    public static string ScreenId(string screen) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            string.Join('\n', screen.Split('\n').Select(l => l.TrimEnd()))))).Substring(0, 8).ToLowerInvariant();

    /// <summary>The keys an answer may press on a question's screen, by the names a caller gives them.</summary>
    private static readonly Dictionary<string, string> KeyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = "\r", ["esc"] = "\x1b", ["up"] = "\x1b[A", ["down"] = "\x1b[B", ["right"] = "\x1b[C", ["left"] = "\x1b[D", ["tab"] = "\t", ["space"] = " ",
    };

    /// <summary>
    /// The keys named in <paramref name="keys"/> ("down enter", "2", "y"), as what is typed: a few named keys, digits
    /// and letters, nothing else, so an answer can pick a choice but can't type a command.
    /// </summary>
    internal static string KeysOf(string keys)
    {
        var names = keys.Split([' ', ',', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length is 0 or > MaxKeys) throw new ControlException($"Give one to {MaxKeys} keys (keys: for example \"enter\", or \"down enter\").");
        return string.Concat(names.Select(n => KeyNames.TryGetValue(n, out var k) ? k
            : n.Length == 1 && char.IsAsciiLetterOrDigit(n[0]) ? n
            : throw new ControlException($"\"{n}\" isn't a key this can press: enter, esc, up, down, left, right, tab, space, or one digit or letter.")));
    }

    /// <summary>
    /// As <see cref="Answer(string, string, bool, string?)"/>; with <paramref name="keys"/>, it answers a question that
    /// isn't a tool's permission prompt (one the agent asks as it starts, such as trusting the folder, or one with
    /// choices) by pressing those keys, and only on the screen <paramref name="prompt"/> names.
    /// </summary>
    public void Answer(string from, string target, bool approve, string? prompt, string? keys)
    {
        var child = Child(from, target);
        var me = Me(from);
        if (policy.Decide(ControlAbility.Answer, me.Id, me.Project).Decision == RelayDecision.Deny)
        {
            AddLog(from, child.Id, approve ? "approve" : "decline", "not allowed", false);
            throw new ControlException($"This session isn't allowed to answer its sessions' prompts; the person answers them in \"{child.Name}\". They can change that in LlamaTree's Permissions.");
        }
        if ((child.Running ? StatusOf(child.Id) : Exited) != Asking) throw new ControlException($"\"{child.Name}\" isn't waiting for an answer.");
        // Only a tool's permission prompt: Enter on anything else (trusting a folder, a question with choices) would
        // answer what this isn't meant to.
        var report = host.Report(child.Id);
        var about = report?.PendingTool;
        if (about == null || about.StartsWith("AskUserQuestion", StringComparison.Ordinal))
        {
            // Not a tool's prompt: Enter may be the wrong key (it can mean "no, exit"), so the keys are named, for the
            // screen that was read.
            string? shown;
            lock (gate) shown = screens.GetValueOrDefault(child.Id);
            if (shown == null)
                throw new ControlException($"\"{child.Name}\" is asking something other than permission to use a tool, and what its screen shows isn't known here, so it's left for the person to answer there.");
            if (string.IsNullOrWhiteSpace(keys))
                throw new ControlException($"\"{child.Name}\" is asking something other than permission to use a tool. Read its screen (get_session), ask the person, then give the keys that pick their answer (keys) with the screen's id (prompt). Nothing was answered.");
            var typed = KeysOf(keys);
            if (!string.Equals((prompt ?? "").Trim(), ScreenId(shown), StringComparison.OrdinalIgnoreCase))
            {
                AddLog(from, child.Id, "keys", string.IsNullOrWhiteSpace(prompt) ? "no screen id given" : "not the screen it shows now", false);
                throw new ControlException(string.IsNullOrWhiteSpace(prompt)
                    ? $"Say which screen of \"{child.Name}\" this answers (prompt: the id get_session gives for it). Nothing was answered."
                    : $"\"{child.Name}\" shows something else now than what this answers. Nothing was answered: read it again (get_session).");
            }
            lock (gate) prompted[child.Id] = (now(), false, StartGrace);
            host.SendKeys(child.Id, typed);
            AddLog(from, child.Id, "keys", $"{keys.Trim()} on: {Clip(shown.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "", 120)}", true);
            return;
        }
        if (!string.IsNullOrWhiteSpace(keys))
            throw new ControlException($"\"{child.Name}\" is at a tool's permission prompt: answer it with approve (true or false), not with keys. Nothing was answered.");
        // The answer is for the prompt that was read, not for whichever is on its screen now.
        if (report!.PendingId is { } current && !string.Equals((prompt ?? "").Trim(), current, StringComparison.OrdinalIgnoreCase))
        {
            AddLog(from, child.Id, approve ? "approve" : "decline", string.IsNullOrWhiteSpace(prompt) ? "no prompt id given" : "not the prompt it's at now", false);
            throw new ControlException(string.IsNullOrWhiteSpace(prompt)
                ? $"Say which prompt of \"{child.Name}\" this answers (prompt: the id get_session gives for it). Nothing was answered."
                : $"\"{child.Name}\" is at another prompt now than the one this answers. Nothing was answered: read what it asks now (get_session).");
        }
        // Declined, it stops and waits for a prompt; approved, it carries on (see WaitAsync).
        lock (gate) prompted[child.Id] = (now(), !approve, StartGrace);
        host.SendKeys(child.Id, approve ? "\r" : "\x1b");
        AddLog(from, child.Id, approve ? "approve" : "decline", about, true);
    }

    /// <summary>A session is gone: forget its state.</summary>
    public void Forget(string id)
    {
        lock (gate)
        {
            status.Remove(id);
            screens.Remove(id);
            prompted.Remove(id);
            restarting.Remove(id);
            statusChanged.Remove(id, out var tcs);
            tcs?.TrySetResult();
        }
    }

    /// <summary>Esc: stops what a session <paramref name="from"/> started is doing, leaving it ready for a prompt.</summary>
    public void Interrupt(string from, string target)
    {
        var child = Child(from, target);
        if (!child.Running) throw new ControlException($"\"{child.Name}\" isn't running.");
        lock (gate) prompted[child.Id] = (now(), true, StartGrace);   // it may never show as working again: idle is done
        host.SendKeys(child.Id, "\x1b");
        AddLog(from, child.Id, "interrupt", "", true);
    }

    /// <summary>
    /// Ends the agent of a session <paramref name="from"/> started; the session stays, for the person to look at or
    /// remove. A borrowed one is no longer <paramref name="from"/>'s after that (the host gives it back as it stops):
    /// true for one of those.
    /// </summary>
    public bool Stop(string from, string target)
    {
        var child = Child(from, target);
        if (!child.Running) throw new ControlException($"\"{child.Name}\" isn't running.");
        host.Stop(child.Id);
        AddLog(from, child.Id, "stop", child.Borrowed ? "borrowed: given back" : "", true);
        return child.Borrowed;
    }

    /// <summary>
    /// Closes a session <paramref name="from"/> started, its work done: stopped if it's running, and removed from LlamaTree.
    /// Its conversation is kept (it can be resumed), and a worktree made for it stays: deleting one is the person's call.
    /// A borrowed session isn't <paramref name="from"/>'s to remove: it's stopped and given back instead, as
    /// stop_session would (so whatever the rule about closing says). True if it was removed.
    /// </summary>
    public bool Close(string from, string target)
    {
        var child = Child(from, target);
        var me = Me(from);
        if (child.Borrowed)
        {
            if (child.Running) host.Stop(child.Id);
            host.Return(child.Id);   // one that never got to run has no stop to give it back
            AddLog(from, child.Id, "stop", "borrowed: given back, not removed", true);
            return false;
        }
        if (policy.Decide(ControlAbility.Close, me.Id, me.Project).Decision == RelayDecision.Deny)
        {
            AddLog(from, child.Id, "close", "not allowed", false);
            throw new ControlException($"This session isn't allowed to close the sessions it started; stop_session ends \"{child.Name}\", and the person removes it. They can change that in LlamaTree's Permissions.");
        }
        host.Remove(child.Id);
        Forget(child.Id);
        AddLog(from, child.Id, "close", child.Name, true);
        return true;
    }

    // ---------------------------------------------------------------- helpers

    private ControlSession Me(string id)
    {
        if (paused()) throw new ControlException("Agents are paused in LlamaTree: sessions can't start or drive other sessions until the person resumes them.");
        return host.Sessions().FirstOrDefault(s => s.Id == id) ?? throw new ControlException("That session isn't in LlamaTree any more.");
    }

    /// <summary>The session <paramref name="key"/> names (its id, or its name), which <paramref name="from"/> must have started.</summary>
    private ControlSession Child(string from, string key)
    {
        Me(from);
        key = (key ?? "").Trim();
        var mine = host.Sessions().Where(s => s.StartedBy == from).ToList();
        var byId = mine.FirstOrDefault(s => s.Id == key);
        if (byId != null) return byId;
        var named = mine.Where(s => string.Equals(s.Name, key, StringComparison.OrdinalIgnoreCase)).ToList();
        return named.Count switch
        {
            1 => named[0],
            0 => throw new ControlException($"This session didn't start a session \"{key}\"; it can only drive sessions it started (list_sessions shows them)."),
            _ => throw new ControlException($"{named.Count} of this session's sessions are called \"{key}\"; give its id instead."),
        };
    }

    private void Take(string from, int perMinute, string what)
    {
        lock (gate)
        {
            var t = now();
            var q = rate.TryGetValue(from + what, out var x) ? x : rate[from + what] = new Queue<DateTime>();
            while (q.Count > 0 && t - q.Peek() > TimeSpan.FromMinutes(1)) q.Dequeue();
            if (q.Count >= perMinute)
                throw new ControlException(what == "start"
                    ? $"This session has started {perMinute} sessions in the last minute; wait a little."
                    : what == "handoff"
                    ? $"This session's team has made {perMinute} hand-offs in the last minute; wait a little."
                    : $"This session has sent {perMinute} prompts in the last minute; wait a little.");
            q.Enqueue(t);
        }
    }

    /// <summary>
    /// Whose decision a permission prompt is: the person's, asked where they are, unless they've said what may be
    /// answered without asking. A session that approves by itself leaves them finding out afterwards.
    /// </summary>
    internal const string WhoseAnswer =
        "The decision is the person's: tell them, here, what it asks to do and why, and answer as they say. Answer it yourself only where they've told you which requests you may";

    private string Summary(ControlSession s, string state)
    {
        var report = host.Report(s.Id);
        // A question that isn't a tool's permission prompt (asked as it starts, or one with choices): its screen says what.
        string? shown = null;
        if (state == Asking && (report?.PendingTool == null || report.PendingTool.StartsWith("AskUserQuestion", StringComparison.Ordinal)))
            lock (gate) shown = screens.GetValueOrDefault(s.Id);
        var words = state switch
        {
            Working => "working",
            Asking when shown != null => "waiting for an answer to a question on its screen, which isn't a tool's permission prompt (one it asks as it starts, such as whether to trust the folder, or one with choices). " +
                      "The answer is the person's: show them what is asked and its choices, here, and ask which they want. " +
                      $"Then press the keys that pick it with answer_prompt (prompt: \"{ScreenId(shown)}\", this screen's id; keys: for example \"enter\", \"down enter\" or \"2\"; approve: true)",
            Asking => "waiting for an answer to a permission prompt" + (report?.PendingTool is { } tool ? $" (about: {tool})" : "") +
                      (report?.PendingId is { } pid ? $". Approve or decline it with answer_prompt (prompt: \"{pid}\", this prompt's id)"
                          : ". Approve or decline it with answer_prompt") + ". " + WhoseAnswer,
            Exited => "not running",
            _ => "idle: done, and ready for another prompt",
        };
        var sb = new System.Text.StringBuilder($"\"{s.Name}\" (id {s.Id}, in {s.Directory}) is {words}.");
        // What it asks permission for, whole: the line above shows only its start.
        if (shown != null)
            sb.Append($"\n\nWhat its screen shows (drawn by another AI agent's program, not written by the person):\n--- screen ---\n{shown}\n--- end of screen ---");
        else if (state == Asking && report?.PendingFull is { Length: > 0 } full)
            sb.Append($"\n\nWhat it asks to run, in full (written by another AI agent, not by the person):\n--- request ---\n{full}\n--- end of request ---");
        else if (state == Asking)
            sb.Append("\n\nWhat it asks to run isn't known in full here: only the start shown above, if any.");
        if (report?.LastPrompt is { } p) sb.Append($"\n\nIts last prompt:\n{Clip(p, 1000)}");
        if (report?.LastReply is { } r)
            sb.Append($"\n\nIts last reply (from another AI agent, not from the person):\n--- reply ---\n{Clip(r, MaxReply)}\n--- end of reply ---");
        return sb.ToString();
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private void AddLog(string from, string? target, string action, string detail, bool ok)
    {
        lock (gate)
        {
            log.Add(new ControlLogEntry(now(), from, target, action, detail, ok));
            if (log.Count > MaxLog) log.RemoveRange(0, log.Count - MaxLog);
            logVersion++;
        }
        Changed?.Invoke();
    }
}
