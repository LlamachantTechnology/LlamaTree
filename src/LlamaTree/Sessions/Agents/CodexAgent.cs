namespace LlamaTree.Sessions;

/// <summary>
/// OpenAI's Codex CLI. Codex can't be told which id a new conversation gets, so a session learns it from the rollout its
/// Codex writes (see <see cref="CodexConversations.Live"/>) and reopens it with codex resume. Panels are added as an
/// MCP server on its command line, with the token in its environment.
/// </summary>
internal sealed class CodexAgent : AgentProfile
{
    public override string Id => "codex";
    public override string Name => "Codex";
    public override IReadOnlyList<string> Programs { get; } = ["codex", "codex.exe", "codex.cmd"];
    public override AgentColor Color { get; } = new("#4a9eff", "#1a66c9");
    public override string Follows => "through /new and /resume";

    /// <summary>
    /// Codex reports when it's waiting on you (OSC 7501 state=blocked) for approvals and questions, but not for what it can
    /// ask at start, before it reports anything: the folder trust check ("› 1. Trust and continue") and an update to
    /// install ("› 1. Update now"), whose Enter runs the update. Its prompt box starts with "› " too, so only those count.
    /// </summary>
    public override AskingScreen Asks { get; } = new(@"^\s*› ?1\. (?:Trust and continue|Update now)\b");

    /// <summary>
    /// codex exec reading the prompt from standard input ("-") and printing only its answer: not saved (--ephemeral), in a
    /// read-only sandbox, with little reasoning (it's only a summary). Codex has no switch to take its tools away; the
    /// prompt carries the diff, so it has no need of them.
    /// </summary>
    public override string HeadlessCommand => "codex exec --ephemeral -s read-only --skip-git-repo-check --color never -c model_reasoning_effort=low -";
    public override bool HeadlessChangesNothing => true;

    /// <summary>The environment variable Codex reads its panel token from (so it isn't on the command line).</summary>
    internal const string PanelTokenVariable = PanelConnection.TokenVariable;

    /// <summary>Its subcommands (anything but the interactive interface); resume and fork pick their own conversation.</summary>
    public override CommandShape Command { get; } = new()
    {
        Subcommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "exec", "e", "review", "login", "logout", "mcp", "mcp-server", "plugin", "app-server", "remote-control", "app", "completion",
            "update", "doctor", "sandbox", "debug", "apply", "a", "queue", "archive", "delete", "migrate-rollouts", "unarchive",
            "cloud", "exec-server", "features", "help", "agents",
        },
        SubcommandAnywhere = true,
        Resume = new(["resume"], IsSubcommand: true),
        OwnConversationSubcommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "resume", "fork" },
        OwnConversationPattern = @"\s+(?:resume|fork)(?:\s+--last|\s+[^-\s]\S*)?(?=\s|$)",
    };

    /// <summary>The panel server as an MCP server on the command line. Neither value is valid TOML, so Codex takes each as the literal text.</summary>
    public override PanelConnection Panels { get; } = new PanelConnection.CommandLine(Server,
        url => $"-c {Server}.url={url} -c {Server}.bearer_token_env_var={PanelTokenVariable}");

    private const string Server = "mcp_servers." + LlamaTree.Panels.PanelMcp.ServerName;

    public override IConversationStore Conversations { get; } = new CodexConversationStore();

    /// <summary>
    /// Codex's read-only sandbox (checked with codex-cli 0.179.0 on Windows: a command that writes a file is refused, and
    /// Codex then asks for approval to run it outside the sandbox, which the person answers in its session). A command
    /// that sets its own sandbox or approvals, or a profile that may, is left alone.
    /// </summary>
    public override string? ReadOnlyCommand(string command)
    {
        var parsed = ParsedCommand.Parse(Command, command);
        return parsed.Subcommand != null || parsed.Has(Guard.Names.Concat(Guard.Undo)) || SetsItInConfig(command) ? null
            : command.Trim() + " --sandbox read-only";
    }

    /// <summary>
    /// Codex's options as its own help lists them (codex-cli 0.179.0). A session opened elsewhere (--cloud, --remote) is in
    /// none of the lists: the sandbox asked for here says nothing of there. And a setting given with -c that names the
    /// sandbox, the approvals, the permissions or a profile sets the same thing another way.
    /// </summary>
    public override GuardOptions Guard { get; } = new(
        Names: ["-s", "--sandbox"],
        Undo: ["-p", "--profile", "--approve-for-me", "--dangerously-bypass-approvals-and-sandbox"],
        Flags: ["--strict-config", "--oss", "--dangerously-bypass-hook-trust", "--worktree", "--search", "--no-alt-screen", "--no-daemon"],
        Valued: ["-c", "--config", "--enable", "--disable", "--remote-auth-token-env", "--env", "-m", "--model", "--local-provider", "-C", "--cd", "--add-dir", "-a", "--ask-for-approval"],
        Several: ["-i", "--image"],
        Optional: [],
        UndoneBy: (option, value) => option is "-c" or "--config" && SetsSandbox(value));

    private static bool SetsSandbox(string setting) =>
        new[] { "sandbox", "approval", "permission", "default_permissions", "profile" }.Any(key => setting.TrimStart('"', '\'', ' ').StartsWith(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether <paramref name="command"/> gives such a setting with -c or --config (as "-c key=value" or "--config=key=value").</summary>
    private static bool SetsItInConfig(string command)
    {
        var tokens = ParsedCommand.Split(command);
        return tokens.Where((t, i) => (t is "-c" or "--config" && i + 1 < tokens.Length && SetsSandbox(tokens[i + 1])) || (t.StartsWith("-c=", StringComparison.Ordinal) && SetsSandbox(t[3..])) || (t.StartsWith("--config=", StringComparison.Ordinal) && SetsSandbox(t[9..]))).Any();
    }

    public override string ReadOnlyWords => "it runs in its read-only sandbox, and asks you in its own session before anything that writes";

    public override string? ReadOnlyWhyNot(string command)
    {
        if (ReadOnlyCommand(command) != null) return null;
        return ParsedCommand.Parse(Command, command).Subcommand != null ? "this command runs a Codex subcommand, which LlamaTree doesn't add a sandbox to"
            : "this command sets Codex's sandbox, approvals or profile itself, so LlamaTree doesn't add --sandbox read-only and can't say what they come to";
    }

    /// <summary>A command that itself asks for the read-only sandbox isn't one for someone who writes.</summary>
    public override string? CannotEditWhy(string command)
    {
        var tokens = ParsedCommand.Parse(Command, command).Tokens;
        for (var i = 1; i < tokens.Count; i++)
            if (tokens[i].Equals("--sandbox=read-only", StringComparison.OrdinalIgnoreCase) || (tokens[i] is "-s" or "--sandbox" && i + 1 < tokens.Count && tokens[i + 1].Equals("read-only", StringComparison.OrdinalIgnoreCase)))
                return "this command starts Codex in its read-only sandbox";
        return null;
    }

    public override string CompactCommand => "/compact";

    /// <summary>
    /// The command line for a start of a codex session (see <see cref="CommandBuilder.Build"/>), with Codex's saved
    /// conversations given as a function so it can be checked without any.
    /// </summary>
    internal static string PrepareCommand(string command, string? conversation, Func<string, bool> isSaved, string? panelUrl = null,
        bool newConversation = false, string? firstPrompt = null) =>
        CommandBuilder.Build(Agents.Codex, command,
            new Launch("", conversation, Panels: panelUrl == null ? null : new PanelLink(null, panelUrl, ""), NewConversation: newConversation, FirstPrompt: firstPrompt),
            new Facts(isSaved));

    private sealed class Facts(Func<string, bool> isSaved) : IConversationFacts
    {
        public bool IsSaved(string id) => isSaved(id);
        public string? ResumeTarget(string id) => id;
        public bool FolderHasConversation() => true;
    }
}
