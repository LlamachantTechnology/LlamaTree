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
    /// Renamed in LlamaTree, and its conversation not named the same yet: that's done while its agent isn't running
    /// (<see cref="TerminalSession.NameConversation"/>), straight away or before it next starts.
    /// </summary>
    public bool RenameConversation { get; set; }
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
    /// Follows the agent's name for the session's conversation, <paramref name="name"/> ("" for none, null if not known):
    /// a new one becomes the session's <see cref="Name"/>, and the newest rename, so one made in LlamaTree and not yet
    /// passed on is dropped. Its own name coming back after LlamaTree gave it changes nothing.
    /// </summary>
    /// <returns>Whether anything changed (to be saved).</returns>
    public bool TakeAgentName(string? name)
    {
        if (name == null || name == AgentName) return false;
        var seenBefore = AgentName != null;
        AgentName = name;
        if (seenBefore && name.Length > 0)
        {
            Name = name;
            RenameConversation = false;
        }
        return true;
    }

    /// <summary>
    /// Renames the session in LlamaTree to <paramref name="name"/>; its conversation is to be named the same too
    /// (<see cref="NameConversation"/>) when <paramref name="agentNames"/> says its agent's conversations can be.
    /// </summary>
    /// <returns>Whether the name changed.</returns>
    public bool Rename(string name, bool agentNames)
    {
        if (name == Name) return false;
        Name = name;
        RenameConversation = agentNames;
        return true;
    }

    /// <summary>
    /// Gives the conversation the session's name when it was renamed here since (<see cref="RenameConversation"/>), with
    /// <paramref name="rename"/>, which names it and says whether it could (not while the conversation isn't saved yet).
    /// That name is then the agent's, so it coming back changes nothing.
    /// </summary>
    /// <returns>Whether it was named.</returns>
    public bool NameConversation(Func<string, bool> rename)
    {
        if (!RenameConversation || !rename(Name)) return false;
        RenameConversation = false;
        AgentName = Name;
        return true;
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
        foreach (var s in sessions) s.Name ??= "";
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
