using System.Text.Json;
using LlamaTree.Platform;

namespace LlamaTree.Sessions;

internal sealed class SessionInfo
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Directory { get; set; } = "";
    public string Command { get; set; } = "claude";
    /// <summary>Id of the project this session belongs to, or null for none (shown whichever projects are selected).</summary>
    public string? Project { get; set; }
    /// <summary>
    /// The Claude conversation this session reopens (a session id), chosen by the app when the session is made and
    /// followed when Claude moves to another one (/clear, /resume). The app starts Claude with --resume for it, or with
    /// --session-id before anything has been saved. Null until known, e.g. for a session made with --continue.
    /// </summary>
    public string? Conversation { get; set; }
    /// <summary>
    /// The agent's name for the session's conversation (<see cref="ConversationInfo.Name"/>) as last seen or given, ""
    /// for none. Only a different one renames the session (<see cref="TakeAgentName"/>). Null for a session from before
    /// LlamaTree followed these names, until its agent's is first seen: that one is noted, not taken, so it doesn't undo
    /// a name given in LlamaTree since.
    /// </summary>
    public string? AgentName { get; set; }
    /// <summary>
    /// The conversation <see cref="AgentName"/> is the name of. A different name in the same conversation is a rename
    /// made in the agent (/rename); the name of another one is only the session having moved there (/resume, /clear).
    /// Null when not noted (saved before this was kept): taken to be the one the session is in.
    /// </summary>
    public string? AgentNameOf { get; set; }
    /// <summary>
    /// The name the session was given in LlamaTree that its conversation hasn't been given yet, or null for none.
    /// That's done while its agent isn't running (<see cref="TerminalSession.NameConversation"/>), straight away or
    /// before it next starts.
    /// </summary>
    public string? RenamedTo { get; set; }
    /// <summary>
    /// The conversation <see cref="RenamedTo"/> is for: the one the session was in when it was renamed, wherever it has
    /// moved since. Null while the session's conversation wasn't known then; it's the one the session turns out to be in.
    /// </summary>
    public string? RenamedConversation { get; set; }
    /// <summary>
    /// The repository Git Changes shows, when the person picked one other than the folder's own (e.g. a session one
    /// folder above several repositories). Null for the default: the folder's repository, or the first one inside it.
    /// </summary>
    public string? GitRepo { get; set; }
    /// <summary>
    /// For a session that runs on a server: how it's reached (user@server, or a Host from the SSH config). Null for one
    /// on this computer. A server's session is run by that server's LlamaTree; this one keeps where it goes among the
    /// others, its project, and what it was last seen as (shown while the server can't be reached).
    /// </summary>
    public string? Server { get; set; }
    /// <summary>
    /// A colour of its own as #rrggbb (its name strip, cursor and border, to tell it from the others), or null for its
    /// project's. Kept on this computer, as its project is, for a session on a server too.
    /// </summary>
    public string? Color { get; set; }
    /// <summary>The session's id on <see cref="Server"/>.</summary>
    public string? RemoteId { get; set; }
    /// <summary>The session whose agent started this one (start_session), which may drive it; null for one you made.</summary>
    public string? StartedBy { get; set; }
    /// <summary>
    /// For a session another session's agent started in a folder it was allowed: that allowed folder, as it resolved then.
    /// Its process starts only if its folder is really inside it at that moment, and in that very folder (see
    /// Terminal.ConfinedFolder); null for any other session.
    /// </summary>
    public string? Within { get; set; }
    /// <summary>For a session started for a task of an engineering run: the run and the attempt at the task. Null for any other.</summary>
    public string? Run { get; set; }
    public string? Attempt { get; set; }
    /// <summary>
    /// Set while the session is borrowed: a stopped session another session's agent started again (start_session with
    /// the conversation it holds) without having started it in the first place, such as a tab of your own. Until it
    /// stops, <see cref="StartedBy"/> is that session and <see cref="Within"/> the folder it was allowed; this keeps what
    /// they were, put back by <see cref="GiveBack"/> when it stops or LlamaTree restarts. Null for any other session.
    /// </summary>
    public SessionLoan? Borrowed { get; set; }

    /// <summary>
    /// Lends the session to <paramref name="to"/> from here on (the caller then sets <see cref="StartedBy"/>, and
    /// <see cref="Within"/> and <see cref="Directory"/> as it holds it), keeping what they are now. Nothing changes for
    /// one that's lent already (what's kept is still how it was before), or that <paramref name="to"/> started itself.
    /// </summary>
    public void Lend(string? to, bool keepFolder = true)
    {
        if (Borrowed == null && (to == null || StartedBy != to)) Borrowed = new SessionLoan(StartedBy, Within, keepFolder ? Directory : null);
    }

    /// <summary>
    /// Lent to a session other than <paramref name="to"/>, which holds it until it stops: not <paramref name="to"/>'s to
    /// take as well (whose it goes back to would be lost, and two would drive it).
    /// </summary>
    public bool LentToAnother(string to) => Borrowed != null && StartedBy != to;

    /// <summary>Ends a loan (see <see cref="Borrowed"/>): the session is as it was before it. False when it wasn't borrowed.</summary>
    public bool GiveBack()
    {
        if (Borrowed is not { } was) return false;
        (StartedBy, Within, Directory, Borrowed) = (was.StartedBy, was.Within, was.Directory ?? Directory, null);
        return true;
    }

    /// <summary>
    /// When an agent session starts: "always" as soon as LlamaTree opens, "running" as LlamaTree opens if it was
    /// running as LlamaTree last closed (<see cref="WasRunning"/>), "click" when it's first opened, or null for whatever
    /// its project says (<see cref="ProjectInfo.StartWithApp"/>; with no project, when it's first opened). Sessions saved
    /// before projects had the setting have null or their own choice, and projects start with none, so none change.
    /// </summary>
    public string? StartWithApp { get; set; }
    /// <summary>
    /// Whether the session was in use: set as it starts, cleared when you stop it or its program quits on its own. LlamaTree
    /// closing (or signing out, which may end it without warning) leaves it, so it says what was running at the end.
    /// </summary>
    public bool WasRunning { get; set; }
    /// <summary>
    /// The session's Ctrl+1…9: kept for its lifetime, so closing another doesn't move it (see <see cref="SessionSlots"/>).
    /// 0 for none (all nine were taken when it was made, or you took it off); null only in a file saved before sessions
    /// had one, until it's given one as LlamaTree opens.
    /// </summary>
    public int? Slot { get; set; }
    /// <summary>Pinned: listed first in its project's group.</summary>
    public bool Pinned { get; set; }

    /// <summary>
    /// Follows the agent's name for the session's conversation, <paramref name="name"/> ("" for none, null if not known).
    /// <para>
    /// A new name in the conversation the last one was seen in is a rename made in the agent (/rename): it becomes the
    /// session's <see cref="Name"/>, and being the newest rename, one made in LlamaTree for that conversation and not
    /// yet passed on (<see cref="RenamedTo"/>) is dropped. Its own name coming back after LlamaTree gave it changes nothing.
    /// </para>
    /// <para>
    /// A name seen because the session moved to another conversation (/resume, /clear) is that conversation's own, not
    /// a rename: the session takes it when there is one, and a rename still to be passed on stays, for the conversation
    /// it was made in. It all ends as it would had that rename been written at once, so moving back to that conversation
    /// gives the session the name it was given here, not the one still saved there.
    /// </para>
    /// </summary>
    /// <remarks>The name is the agent's, so it's kept as <see cref="SafeName.Clean"/> leaves it: no control characters, and short.</remarks>
    /// <returns>Whether anything changed (to be saved).</returns>
    public bool TakeAgentName(string? name)
    {
        if (name == null) return false;
        name = SafeName.Clean(name);
        // Renamed before its conversation was known (claude --continue): the name now seen there is one it already had.
        var learned = RenamedTo != null && RenamedConversation == null && Conversation != null;
        if (learned) RenamedConversation = Conversation;
        if (name == AgentName && AgentNameOf == Conversation) return learned;
        var moved = learned || (AgentNameOf != null && AgentNameOf != Conversation);
        var seenBefore = AgentName != null;
        var differs = name != AgentName;
        AgentName = name;
        AgentNameOf = Conversation;
        // First seen for a session from before: noted, and taken only while the session still has the name LlamaTree
        // gave it (its folder's), so a name you gave it here isn't undone.
        if (!seenBefore)
        {
            if (name.Length > 0 && HasDefaultName()) Name = name;
            return true;
        }
        var owedHere = RenamedTo != null && RenamedConversation == Conversation;
        if (moved)
        {
            if (owedHere) Name = RenamedTo!;
            else if (name.Length > 0) Name = name;
        }
        else if (differs && name.Length > 0)
        {
            Name = name;
            if (owedHere) ForgetRename();
        }
        return true;
    }

    /// <summary>
    /// Renames the session in LlamaTree to <paramref name="name"/>; the conversation it's in is to be named the same too
    /// (<see cref="NameConversation"/>) when <paramref name="agentNames"/> says its agent's conversations can be. Only
    /// the latest such rename is kept: one still owed to a conversation the session has left since is given up.
    /// </summary>
    /// <returns>Whether the name changed.</returns>
    public bool Rename(string name, bool agentNames)
    {
        if (name == Name) return false;
        Name = name;
        RenamedTo = agentNames ? name : null;
        RenamedConversation = agentNames ? Conversation : null;
        return true;
    }

    /// <summary>
    /// Notes <paramref name="name"/> as the agent's name for the conversation the session is in now, without taking it:
    /// for a session made on a conversation that has one, so the first name a later /rename gives it is taken.
    /// </summary>
    public void NoteAgentName(string name) => (AgentName, AgentNameOf) = (SafeName.Clean(name), Conversation);

    /// <summary>
    /// Follows a start of a new conversation the app could name on the command line (<see cref="BuiltCommand.Nameable"/>).
    /// <paramref name="named"/>: the agent was given the session's name for it (claude --name), so that's the agent's
    /// name from now on: its coming back changes nothing, a later /rename is taken, and a rename made here to that very
    /// name has been passed on. Otherwise (an agent too old for the option, or a name that can't go on a command line)
    /// the name is owed like a rename made here, written once something is saved and the agent isn't running, unless
    /// a rename is already waiting.
    /// </summary>
    public void StartedNewConversation(bool named)
    {
        if (named)
        {
            NoteAgentName(Name);
            if (RenamedTo == Name && (RenamedConversation ?? Conversation) == Conversation) ForgetRename();
        }
        else if (RenamedTo == null && !string.IsNullOrWhiteSpace(Name))
            (RenamedTo, RenamedConversation) = (Name, Conversation);
    }

    /// <summary>Whether the session's name is still one LlamaTree made up: its folder's name, perhaps with a number ("github 2").</summary>
    internal bool HasDefaultName()
    {
        var folder = Path.GetFileName(Directory.TrimEnd('/', '\\'));
        if (folder.Length == 0) return false;
        var name = Name.Trim();
        if (name.Equals(folder, StringComparison.OrdinalIgnoreCase)) return true;
        var space = name.LastIndexOf(' ');
        return space > 0 && name[..space].Equals(folder, StringComparison.OrdinalIgnoreCase)
            && name[(space + 1)..] is { Length: >= 1 and <= 3 } n && n.All(char.IsAsciiDigit);
    }

    /// <summary>Gives up a rename that was still to be passed on to its conversation.</summary>
    public void ForgetRename() => (RenamedTo, RenamedConversation) = (null, null);

    /// <summary>
    /// Gives the conversation the session was renamed in the name it was given here (<see cref="RenamedTo"/>), with
    /// <paramref name="rename"/>, which names a conversation (its id, then the name) and says whether it could: not
    /// while nothing is saved in it yet. The session's own conversation is then tried again later; one the session has
    /// left with nothing saved in it has nothing to name, so the rename is given up. Where the session is still in
    /// that conversation the name is then the agent's, so it coming back changes nothing.
    /// </summary>
    /// <returns>Whether it was named.</returns>
    public bool NameConversation(Func<string, string, bool> rename)
    {
        if (RenamedTo is not { } name || (RenamedConversation ?? Conversation) is not { } id) return false;
        var named = rename(id, name);
        if (!named && id == Conversation) return false;
        ForgetRename();
        if (named && id == Conversation) (AgentName, AgentNameOf) = (name, id);
        return named;
    }

    /// <summary>A <see cref="StartWithApp"/> from the page: "always", "running", "click", or null (its project's) for anything else.</summary>
    public static string? StartWithAppValue(string? value) => value is "always" or "running" or "click" ? value : null;

    /// <summary>
    /// Whether this session starts as soon as LlamaTree opens: by its own <see cref="StartWithApp"/>, or else
    /// <paramref name="projectSetting"/>, its project's.
    /// </summary>
    public bool StartsWithApp(string? projectSetting = null) => (StartWithApp ?? projectSetting) switch
    {
        "always" => true,
        "running" => WasRunning,
        _ => false,
    };
}

/// <summary>
/// Each session's Ctrl+1…9 (<see cref="SessionInfo.Slot"/>): a new session takes the lowest one free and keeps it until
/// it's closed, which frees it for the next new one; you can give a session another one, or none.
/// </summary>
internal static class SessionSlots
{
    public const int Count = 9;

    /// <summary>The lowest slot none of <paramref name="sessions"/> has, or 0 when all nine are taken.</summary>
    public static int Free(IEnumerable<SessionInfo> sessions)
    {
        var taken = sessions.Select(s => s.Slot ?? 0).ToHashSet();
        for (var n = 1; n <= Count; n++) if (!taken.Contains(n)) return n;
        return 0;
    }

    /// <summary>
    /// As LlamaTree opens: a slot that isn't 0…9, or that an earlier session already has, is dropped, and each session
    /// without one (saved before sessions had them) gets the lowest free, in the order they're shown (by project, in
    /// <paramref name="projectOrder"/>, then their own order, no project last), so they keep the keys they had.
    /// </summary>
    /// <returns>Whether any changed, so the file is saved.</returns>
    public static bool Settle(IReadOnlyList<SessionInfo> sessions, IEnumerable<string> projectOrder)
    {
        var changed = false;
        var seen = new HashSet<int>();
        foreach (var s in sessions)
        {
            if (s.Slot is not { } n) continue;
            if (n is < 0 or > Count || (n > 0 && !seen.Add(n))) (s.Slot, changed) = (null, true);
        }
        var place = projectOrder.Select((p, i) => (p, i)).DistinctBy(x => x.p).ToDictionary(x => x.p, x => x.i);
        int Place(SessionInfo s) => s.Project is { } p && place.TryGetValue(p, out var i) ? i : int.MaxValue;
        foreach (var s in sessions.Select((s, i) => (s, i)).OrderBy(x => Place(x.s)).ThenBy(x => x.i).Select(x => x.s))
        {
            if (s.Slot != null) continue;
            s.Slot = Free(sessions);
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Gives <paramref name="session"/> slot <paramref name="slot"/> (0, or anything outside 1…9, for none). The session
    /// that had it takes this one's old slot in exchange, so neither key goes to two sessions.
    /// </summary>
    public static void Assign(IEnumerable<SessionInfo> sessions, SessionInfo session, int slot)
    {
        if (slot is < 1 or > Count) { session.Slot = 0; return; }
        if (sessions.FirstOrDefault(s => s != session && s.Slot == slot) is { } holder) holder.Slot = session.Slot ?? 0;
        session.Slot = slot;
    }
}

/// <summary>How a borrowed session was before it was lent (see <see cref="SessionInfo.Borrowed"/>).</summary>
/// <param name="StartedBy">The session that started it; null for one you made.</param>
/// <param name="Within">The folder it was held to, if any.</param>
/// <param name="Directory">Its folder as it was written; null when that isn't kept here (a session on a server: its folder is the server's).</param>
internal sealed record SessionLoan(string? StartedBy, string? Within, string? Directory);

internal sealed partial class ProjectInfo
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>A chosen colour as #rrggbb, or null for the automatic one (derived from the id).</summary>
    public string? Color { get; set; }
    /// <summary>
    /// When its agent sessions start, for those without a setting of their own (see
    /// <see cref="SessionInfo.StartWithApp"/>): "always", "running", or null for when each is first opened.
    /// </summary>
    public string? StartWithApp { get; set; }

    /// <summary>A <see cref="StartWithApp"/> from the page or the file: "always", "running", or null for anything else.</summary>
    public static string? StartWithAppValue(string? value) => value is "always" or "running" ? value : null;

    [System.Text.RegularExpressions.GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial System.Text.RegularExpressions.Regex HexColor();

    /// <summary>The colour as lowercase #rrggbb, or null if it isn't one (which means automatic).</summary>
    public static string? NormalizeColor(string? color) =>
        color != null && HexColor().IsMatch(color) ? color.ToLowerInvariant() : null;
}

/// <summary>Persists the project list (in display order) to projects.json, next to sessions.json.</summary>
internal static class ProjectStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(SessionStore.AppDataFolder, "projects.json");

    public static List<ProjectInfo> Load() => Load(FilePath);

    internal static List<ProjectInfo> Load(string path)
    {
        // A corrupt file is set aside and the copy before it used (see JsonFile); at worst it loses the grouping, never
        // the sessions themselves.
        var projects = (JsonFile.Read<List<ProjectInfo?>>(path) ?? [])
            .OfType<ProjectInfo>()
            .Where(p => !string.IsNullOrWhiteSpace(p.Id) && !string.IsNullOrWhiteSpace(p.Name))
            .DistinctBy(p => p.Id)
            .ToList();
        // The page puts the colour straight into a style, so only a plain #rrggbb ever reaches it.
        foreach (var p in projects)
        {
            p.Color = ProjectInfo.NormalizeColor(p.Color);
            p.StartWithApp = ProjectInfo.StartWithAppValue(p.StartWithApp);
        }
        return projects;
    }

    public static void Save(IEnumerable<ProjectInfo> projects) => Save(FilePath, projects);

    internal static void Save(string path, IEnumerable<ProjectInfo> projects)
    {
        Platform.PrivateFiles.CreateDirectory(Path.GetDirectoryName(path)!);
        JsonFile.Write(path, JsonSerializer.Serialize(projects, Options));
    }
}

/// <summary>
/// Persists the configured sessions to %APPDATA%\LlamaTree\sessions.json
/// (or the folder named by LLAMATREE_DATA, for separate profiles/testing).
/// </summary>
internal static class SessionStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string AppDataFolder => AppProfile.CustomFolder ?? AppProfile.RoamingFolder;

    private static string FilePath => Path.Combine(AppDataFolder, "sessions.json");

    public static List<SessionInfo> Load() => Load(FilePath);

    /// <summary>
    /// The saved sessions. A corrupt file doesn't stop the app from starting, and isn't saved over: it's set aside and
    /// the copy before it (sessions.json.bak) used, if there is one (see JsonFile). Entries that are null or have no
    /// id, folder or command are dropped, as is a second one with the same id.
    /// </summary>
    internal static List<SessionInfo> Load(string path)
    {
        var sessions = (JsonFile.Read<List<SessionInfo?>>(path, Options) ?? [])
            .OfType<SessionInfo>()
            .Where(s => !string.IsNullOrWhiteSpace(s.Id) && s.Directory != null && s.Command != null)
            .DistinctBy(s => s.Id)
            .ToList();
        foreach (var s in sessions)
        {
            s.Name ??= "";
            s.Color = ProjectInfo.NormalizeColor(s.Color);   // it goes straight into a style, as a project's does
        }
        return sessions;
    }

    public static void Save(IEnumerable<SessionInfo> sessions)
    {
        Platform.PrivateFiles.CreateDirectory(AppDataFolder);
        Save(FilePath, sessions);
    }

    /// <summary>Writes the sessions in one step, keeping the file they replace as sessions.json.bak.</summary>
    internal static void Save(string path, IEnumerable<SessionInfo> sessions) =>
        JsonFile.Write(path, JsonSerializer.Serialize(sessions, Options));
}
