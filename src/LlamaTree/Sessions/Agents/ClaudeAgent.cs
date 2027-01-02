using LlamaTree.Terminal;

namespace LlamaTree.Sessions;

/// <summary>
/// Claude Code. The app gives a new session's conversation its id (--session-id) and the session's name (--name), reopens it with --resume, and follows
/// Claude to another one (/clear, /resume) through ~/.claude/sessions/&lt;pid&gt;.json (see <see cref="ClaudeConversationStore"/>).
/// Panels reach it through an --mcp-config file written for each session.
/// </summary>
/// <param name="themeFile">The settings file for a theme (<see cref="ThemeSettingsFile"/>; tests give their own).</param>
internal sealed class ClaudeAgent(Func<string?, string?>? themeFile = null) : AgentProfile
{
    public override string Id => "claude";
    public override string Name => "Claude";
    public override IReadOnlyList<string> Programs { get; } = ["claude", "claude.exe"];
    public override AgentColor Color { get; } = new("#d97757", "#c15f3c");   // Claude's coral
    public override string Follows => "through /clear and /resume";

    public override CommandShape Command { get; } = new()
    {
        PrintOptions = ["-p", "--print"],
        ContinueOptions = ["-c", "--continue"],
        ContinueNeedsAConversation = true,
        Resume = new(["--resume", "-r"]),
        OwnConversationOptions = ["--session-id", "--fork-session"],
        NewConversationWithId = "--session-id",
        NameOptions = ["--name", "-n"],
        OwnConversationPattern = @"\s+(?:-r|--resume|--session-id|--fork-session)(?:=\S+|\s+[^-\s]\S*)?(?=\s|$)",
    };

    /// <summary>The --mcp-config file, with the panel tools allowed without asking (the first prompt goes before these option lists).</summary>
    public override PanelConnection Panels { get; } = new PanelConnection.ConfigFile("--mcp-config",
        file => "--mcp-config " + CommandLineResolver.QuotePath(file) + " --allowedTools mcp__" + LlamaTree.Panels.PanelMcp.ServerName);

    public override IConversationStore Conversations { get; } = new ClaudeConversationStore();

    /// <summary>
    /// Claude's file tools taken away (--disallowedTools; checked with Claude Code 2.1.358: asked to write a file, it
    /// says the tool is off and writes nothing). Its shell stays, under the session's own permissions, so a command
    /// that writes still asks unless the person's settings let it through. A command that picks its tools itself is
    /// left alone.
    /// </summary>
    public override string? ReadOnlyCommand(string command)
    {
        var parsed = ParsedCommand.Parse(Command, command);
        return !parsed.IsInteractive || parsed.Has(Guard.Names.Concat(Guard.Undo)) ? null
            : command.Trim() + " --disallowedTools Edit,Write,NotebookEdit";
    }

    /// <summary>Claude Code's options as its own help lists them (2.1.358). One that prints and ends (-p), runs in the background or only prints help is in none of the lists: that is no session a guard holds.</summary>
    public override GuardOptions Guard { get; } = new(
        Names: ["--disallowedTools", "--disallowed-tools"],
        Undo: ["--tools"],
        Flags: ["--allow-account-switch", "--allow-dangerously-skip-permissions", "--ax-screen-reader", "--bare", "--brief", "--chrome", "-c", "--continue", "--dangerously-skip-permissions", "--desktop",
            "--disable-slash-commands", "--exclude-dynamic-system-prompt-sections", "--fork-session", "--forward-subagent-text", "--ide", "--include-hook-events", "--include-partial-messages", "--no-chrome",
            "--no-session-persistence", "--replay-user-messages", "--restricted", "--safe-mode", "--strict-mcp-config", "--tmux", "--verbose"],
        Valued: ["--agent", "--agents", "--append-system-prompt", "--autocompact", "--debug-file", "--effort", "--environment", "--fallback-model", "--input-format", "--json-schema", "--max-budget-usd", "--model",
            "-n", "--name", "--output-format", "--permission-mode", "--permission-prompts", "--plugin-dir", "--plugin-url", "--remote-control-session-name-prefix", "--session-id", "--setting-sources", "--settings",
            "--system-prompt", "--system-prompt-snapshot"],
        Several: ["--add-dir", "--allowedTools", "--allowed-tools", "--betas", "--file", "--mcp-config"],
        Optional: ["--cloud", "-d", "--debug", "--from-pr", "--prompt-suggestions", "--remote-control", "-r", "--resume", "--teleport", "-w", "--worktree"],
        GuardTakesSeveral: true);

    public override string ReadOnlyWords => "its file-editing tools are off; a shell command that writes still goes by its own permission settings";

    public override string? ReadOnlyWhyNot(string command)
    {
        if (ReadOnlyCommand(command) != null) return null;
        return !ParsedCommand.Parse(Command, command).IsInteractive ? "this command isn't Claude's interactive interface, so its file tools can't be taken away for a session"
            : "this command picks Claude's tools itself (--disallowedTools or --tools), so LlamaTree doesn't add its own and can't say what they come to";
    }

    /// <summary>Plan mode changes no files (--permission-mode plan): such a command isn't one for someone who writes.</summary>
    public override string? CannotEditWhy(string command)
    {
        var tokens = ParsedCommand.Parse(Command, command).Tokens;
        for (var i = 1; i < tokens.Count; i++)
            if (tokens[i].Equals("--permission-mode=plan", StringComparison.OrdinalIgnoreCase) || (tokens[i].Equals("--permission-mode", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count && tokens[i + 1].Equals("plan", StringComparison.OrdinalIgnoreCase)))
                return "this command starts Claude in plan mode, which changes no files";
        return null;
    }

    public override string CompactCommand => "/compact";

    /// <summary>
    /// Haiku with no tools or MCP servers, not saved (so it doesn't appear among the conversations to resume), and with
    /// no settings but the person's own: --setting-sources user leaves out a folder's .claude/settings.json and
    /// settings.local.json, whose hooks claude -p would run with no trust question (review B2), and disableAllHooks
    /// turns off the person's own hooks too, which have no business with a diff. Both checked with Claude Code 2.1.337.
    /// The JSON is quoted the one way a program started directly, cmd and /bin/sh all read alike.
    /// </summary>
    public override string HeadlessCommand => "claude -p --model haiku --tools \"\" --strict-mcp-config --setting-sources user " +
        "--settings \"{\\\"disableAllHooks\\\":true}\" --no-session-persistence --output-format text";
    public override bool HeadlessHasNoTools => true;
    public override bool HeadlessChangesNothing => true;

    /// <summary>
    /// Even with no tools, claude -p reads the file named by an @path in the prompt and sends its text along (checked
    /// with Claude Code 2.1.337: @path, @"a path", after a space or 。、？！, with / or \). So the prompt goes without
    /// any "@" (<see cref="HeadlessAgent.WithoutMentions"/>), and Claude Code is told not to read mentions as well.
    /// </summary>
    public override bool HeadlessReadsMentions => true;

    /// <summary>CLAUDE_CODE_DISABLE_FILE_MENTIONS: newer Claude Code (2.1.337 has it) then leaves an @path as text. Older ones ignore it.</summary>
    public override IReadOnlyDictionary<string, string> HeadlessEnvironment { get; } =
        new Dictionary<string, string> { ["CLAUDE_CODE_DISABLE_FILE_MENTIONS"] = "1" };

    /// <summary>
    /// Claude asks by putting a menu where its prompt box was: a permission prompt, a question (AskUserQuestion), a plan
    /// to approve, the folder trust check. Each has a picked numbered choice ("❯ 1. Yes") or an "Esc to cancel" hint.
    /// </summary>
    public override AskingScreen Asks { get; } = new(@"^\s*[>❯›] ?\d+\. |\bEsc to cancel\b", @"^\s*─{8,}", @"^[>!❯](\s|$)");

    /// <summary>
    /// A settings file naming Claude's theme to match the app's terminals (Claude can't ask the terminal itself: the
    /// console layer swallows the question), unless the command passes its own --settings.
    /// </summary>
    public override IEnumerable<string> ExtraArguments(Launch launch, ParsedCommand parsed)
    {
        if (!parsed.Has("--settings") && (themeFile ?? ThemeSettingsFile)(launch.Theme) is { } settings)
            yield return "--settings " + CommandLineResolver.QuotePath(settings);
    }

    /// <summary>
    /// The command line for a start of a claude session (see <see cref="CommandBuilder.Build"/>), with Claude's saved
    /// conversations given as functions so it can be checked without any.
    /// </summary>
    /// <param name="resumeId">After an update, the conversation the session was in.</param>
    /// <param name="hasConversation">Whether the folder has a saved conversation (--continue is dropped otherwise).</param>
    /// <param name="themeSettings">The theme's settings file.</param>
    /// <param name="mcpConfig">The file connecting Claude to the app's panel server.</param>
    internal static string PrepareCommand(string command, string? resumeId, Func<bool> hasConversation, string? themeSettings = null,
        string? mcpConfig = null, bool newConversation = false, string? firstPrompt = null,
        string? conversation = null, Func<string, bool>? isSaved = null) =>
        PrepareStart(command, resumeId, hasConversation, themeSettings, mcpConfig, newConversation, firstPrompt, conversation, isSaved).Line;

    /// <summary><see cref="PrepareCommand"/>, with the session's <paramref name="name"/> for a new conversation (see <see cref="CommandBuilder.Start"/>).</summary>
    internal static BuiltCommand PrepareStart(string command, string? resumeId, Func<bool> hasConversation, string? themeSettings = null,
        string? mcpConfig = null, bool newConversation = false, string? firstPrompt = null,
        string? conversation = null, Func<string, bool>? isSaved = null, string? name = null)
    {
        var agent = new ClaudeAgent(_ => themeSettings);
        var launch = new Launch("", conversation, resumeId, null,
            mcpConfig == null ? null : new PanelLink(mcpConfig, "", ""), newConversation, firstPrompt, Name: name);
        // A session resumed after an update was in that conversation, so Claude had saved it.
        return CommandBuilder.Start(agent, command, launch, new Facts(id => id == resumeId || isSaved?.Invoke(id) == true, hasConversation));
    }

    private sealed class Facts(Func<string, bool> isSaved, Func<bool> hasConversation) : IConversationFacts
    {
        public bool IsSaved(string id) => isSaved(id);
        public string? ResumeTarget(string id) => id;
        public bool FolderHasConversation() => hasConversation();
    }

    /// <summary>The settings file that sets Claude's theme to "light" or "dark", written once into the app's data folder.</summary>
    internal static string? ThemeSettingsFile(string? theme)
    {
        if (theme is not ("light" or "dark")) return null;
        try
        {
            var path = Path.Combine(SessionStore.AppDataFolder, $"claude-theme-{theme}.json");
            var content = $$"""{"theme":"{{theme}}"}""";
            if (!File.Exists(path) || File.ReadAllText(path) != content) File.WriteAllText(path, content);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;   // Claude just uses its own theme setting
        }
    }
}
