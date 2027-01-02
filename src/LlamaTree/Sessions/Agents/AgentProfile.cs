namespace LlamaTree.Sessions;

/// <summary>What a session's start knows, for its agent to build the command line from.</summary>
/// <param name="Conversation">The session's own conversation (<see cref="SessionInfo.Conversation"/>).</param>
/// <param name="ResumeOnce">After an update, the conversation the session was in (see <see cref="TerminalSession.ResumeOnce"/>).</param>
/// <param name="Theme">"light" or "dark": the agent is started in colours that match the terminal, if it can be.</param>
/// <param name="Panels">How the agent reaches the app's panel server, or null when panels are unavailable.</param>
/// <param name="NewConversation">Start a new conversation (a session started from a panel), whatever the session was in.</param>
/// <param name="FirstPrompt">The prompt that new conversation starts with, when it can go on the command line exactly.</param>
/// <param name="Server">Where the agent serves its own API for this start (see <see cref="AgentProfile.NewServer"/>), or null.</param>
/// <param name="Name">The session's name, for a new conversation the app starts to be given (claude --name); null when
/// it can't go on the command line (an agent too old for the option, or a name that wouldn't arrive exactly).</param>
internal sealed record Launch(
    string Directory, string? Conversation = null, string? ResumeOnce = null, string? Theme = null, PanelLink? Panels = null,
    bool NewConversation = false, string? FirstPrompt = null, AgentServer? Server = null, string? Name = null);

/// <summary>
/// How the page tells, from the terminal's screen, that an agent is asking you something (JavaScript regex sources, tried
/// on each line on screen).
/// </summary>
/// <param name="Choice">A line of the menu it asks with, such as a picked numbered choice.</param>
/// <param name="PromptRule">With <paramref name="PromptLine"/>: the rule above its prompt box. While the prompt box is on
/// screen it wants a prompt, so menu-like text above it doesn't count.</param>
/// <param name="PromptLine">The first line of its prompt box, under <paramref name="PromptRule"/>.</param>
internal sealed record AskingScreen(string Choice, string? PromptRule = null, string? PromptLine = null);

/// <summary>The colour the page marks an agent's things with (CSS colours), one for each theme so text stays readable.</summary>
internal sealed record AgentColor(string Dark, string Light);

/// <summary>
/// One coding agent's command-line interface, in parts: how its command line reads (<see cref="Command"/>), how it
/// reaches panels (<see cref="Panels"/>), and where its conversations are (<see cref="Conversations"/>). The rest of the
/// app goes through the methods below, which are the same for every agent. Any other command (a shell, a dev server)
/// has no profile and just runs. To support another agent, add a profile to <see cref="Agents.All"/>.
/// </summary>
internal abstract class AgentProfile
{
    /// <summary>The id the page and <see cref="ConversationInfo.Agent"/> use: "claude".</summary>
    public abstract string Id { get; }

    /// <summary>The name shown for it: "Claude".</summary>
    public abstract string Name { get; }

    /// <summary>The program names that start it ("claude", "claude.exe"), compared without case.</summary>
    public abstract IReadOnlyList<string> Programs { get; }

    /// <summary>Its colour, for its tag among the conversations to resume; null leaves the tag plain.</summary>
    public virtual AgentColor? Color => null;

    /// <summary>How the session follows it to another conversation, in words: "through /clear and /resume".</summary>
    public abstract string Follows { get; }

    /// <summary>
    /// How its screen shows it's asking you something, or null. An agent that reports its state itself (an OSC 7501
    /// sequence with state=blocked, as Codex sends) is taken at its word instead, once it has.
    /// </summary>
    public virtual AskingScreen? Asks => null;

    // ---------------------------------------------------------------- its parts

    /// <summary>How its command line reads.</summary>
    public abstract CommandShape Command { get; }

    /// <summary>How it reaches the panel server.</summary>
    public virtual PanelConnection Panels => PanelConnection.None;

    /// <summary>Its saved conversations, or null when the app doesn't follow them (its sessions just run as typed).</summary>
    public virtual IConversationStore? Conversations => null;

    /// <summary>
    /// The command typed at its prompt that replaces the conversation with a summary ("/compact"), which the context
    /// meter offers; null for an agent with no meter.
    /// </summary>
    public virtual string? CompactCommand => null;

    /// <summary>Anything only this agent adds to an interactive start (Claude's theme --settings), after the first prompt.</summary>
    public virtual IEnumerable<string> ExtraArguments(Launch launch, ParsedCommand parsed) => [];

    /// <summary>Anything only this agent adds to its environment for a start (OpenCode's server password).</summary>
    protected virtual void ExtraEnvironment(IDictionary<string, string> env, Launch launch) { }

    /// <summary>
    /// Where a start of <paramref name="command"/> serves the agent's own API on this computer (OpenCode's --port), which
    /// the app reads its conversation and state from; null for an agent with none, or a command that isn't its
    /// interactive interface.
    /// </summary>
    public virtual AgentServer? NewServer(string command) => null;

    /// <summary>
    /// Follows <paramref name="server"/> while <paramref name="running"/> says its session runs, telling
    /// <paramref name="report"/> what the agent is doing as an OSC 7501 state would ("working", "blocked", "done",
    /// "idle"); for an agent with no server, nothing.
    /// </summary>
    public virtual Task Follow(AgentServer server, Func<bool> running, Action<string> report) => Task.CompletedTask;

    // ---------------------------------------------------------------- a session that only reads

    /// <summary>
    /// <paramref name="command"/> with the agent's own options that keep an interactive session from changing files
    /// (a team's reviewer or planner, whose parts only read), or null when the agent has none the app has seen work, or
    /// the command already sets them its own way. What that amounts to differs: see <see cref="ReadOnlyWords"/>.
    /// </summary>
    public virtual string? ReadOnlyCommand(string command) => null;

    /// <summary>
    /// How this agent's own command line is read to tell whether a session was started with what <see cref="ReadOnlyCommand"/>
    /// adds (<see cref="GuardOptions"/>); null when it has no such guard. The one list of what sets the same thing
    /// another way: <see cref="ReadOnlyCommand"/> leaves such a command alone, and a session started with one isn't counted as guarded.
    /// </summary>
    public virtual GuardOptions? Guard => null;

    /// <summary>What <see cref="ReadOnlyCommand"/> does, for the person and the session itself: "its file-editing tools are off".</summary>
    public virtual string ReadOnlyWords => "";

    /// <summary>
    /// Why <see cref="ReadOnlyCommand"/> gives nothing for <paramref name="command"/>, in words for the person; null when it
    /// gives one. It describes what a start could be held to, and changes nothing about how anything is started.
    /// </summary>
    public virtual string? ReadOnlyWhyNot(string command) =>
        ReadOnlyCommand(command) != null ? null : $"LlamaTree has seen no way of starting {Name} so that it can't change files";

    /// <summary>
    /// Why a session started with <paramref name="command"/> can't change files, when the command itself says so (a
    /// read-only sandbox, a mode that only plans); null when nothing in it does, which is all the app can tell.
    /// </summary>
    public virtual string? CannotEditWhy(string command) => null;

    // ---------------------------------------------------------------- one-off prompts

    /// <summary>
    /// A command that answers one prompt read from standard input (as <see cref="HeadlessInput"/> writes it) on standard
    /// output (read with <see cref="HeadlessAnswer"/>), changing nothing (Suggest writes commit messages with it), or null.
    /// </summary>
    public virtual string? HeadlessCommand => null;

    /// <summary>
    /// Whether <see cref="HeadlessCommand"/> keeps what it was asked as a conversation of the agent's own, there being no
    /// switch to save nothing (agy, grok, opencode). Such a run goes in a folder of the app's own, as every run does
    /// (<see cref="HeadlessAgent.ScratchFolder"/>), so no session takes it for its conversation; and it comes after the
    /// agents that keep nothing in <see cref="HeadlessAgent.Writers"/>.
    /// </summary>
    public virtual bool HeadlessSavesConversation => false;

    /// <summary>The prompt as <see cref="HeadlessCommand"/> reads it on standard input: as it is, unless the agent wants it wrapped.</summary>
    public virtual string HeadlessInput(string prompt) => prompt;

    /// <summary>The answer in what <see cref="HeadlessCommand"/> printed: all of it, unless the agent wraps it.</summary>
    public virtual string HeadlessAnswer(string output) => output;

    /// <summary>
    /// Whether <see cref="HeadlessCommand"/> runs with no tools at all, so the model can't read a file or run anything
    /// (claude -p --tools ""). A read-only sandbox isn't enough: codex exec -s read-only still reads any file. No tools
    /// doesn't mean the program reads nothing itself: see <see cref="HeadlessReadsMentions"/>.
    /// </summary>
    public virtual bool HeadlessHasNoTools => false;

    /// <summary>
    /// Whether <see cref="HeadlessCommand"/> can change nothing, whatever it is sent: no tools (claude -p --tools ""),
    /// every tool denied (grok --deny "*") or a read-only sandbox (codex exec -s read-only, which can still read files).
    /// Suggest runs one of these without asking; an agent that keeps its tools (agy, opencode run) runs only when the
    /// person says so, each time (see <see cref="HeadlessAgent.Choose"/>).
    /// </summary>
    public virtual bool HeadlessChangesNothing => false;

    /// <summary>
    /// Whether the agent's program itself puts a file's text into the prompt wherever the prompt says @path, tools or
    /// no tools (Claude Code does). <see cref="HeadlessAgent.RunAsync"/> then sends no "@" at all
    /// (<see cref="HeadlessAgent.WithoutMentions"/>).
    /// </summary>
    public virtual bool HeadlessReadsMentions => false;

    /// <summary>Environment variables <see cref="HeadlessCommand"/> is run with, on top of a session's.</summary>
    public virtual IReadOnlyDictionary<string, string> HeadlessEnvironment { get; } = new Dictionary<string, string>();

    // ---------------------------------------------------------------- the same for every agent

    /// <summary>
    /// Whether the app picks a new conversation's id and starts the agent in it (claude --session-id). Otherwise the
    /// agent picks it, and the session learns it from <see cref="LiveConversation"/>.
    /// </summary>
    public bool ChoosesConversationId => Command.NewConversationWithId != null && Conversations != null;

    /// <summary>
    /// Whether the app can look after this command's conversation (the session's <see cref="SessionInfo.Conversation"/>):
    /// the interactive interface, with no options that pick a conversation of their own.
    /// </summary>
    public bool CanTrackConversation(string command) => Conversations != null && ParsedCommand.Parse(Command, command).CanTrack;

    /// <summary>Whether starting this command again carries on a conversation it picks itself, rather than starting a new one.</summary>
    public bool CarriesOnConversation(string command) => ParsedCommand.Parse(Command, command).CarriesOn;

    /// <summary>
    /// The command without the option that resumes a particular conversation, and that conversation, so the session keeps
    /// it itself: "claude --resume X --model opus" becomes ("claude --model opus", X). Anything else comes back unchanged, with no id.
    /// </summary>
    public (string Command, string? Conversation) TakeConversation(string command) =>
        Conversations == null ? (command, null) : ParsedCommand.Parse(Command, command).TakeConversation();

    /// <summary>The command without an option that carries on the folder's latest conversation (the app picks it instead).</summary>
    public string StripContinue(string command) => ParsedCommand.StripContinue(Command, command);

    /// <summary>The command line for this start of <paramref name="command"/> (see <see cref="CommandBuilder.Build"/>).</summary>
    public string CommandLine(string command, Launch launch) => Start(command, launch).Line;

    /// <summary>The command line for this start of <paramref name="command"/>, and what it did about the conversation's name (see <see cref="CommandBuilder.Start"/>).</summary>
    public BuiltCommand Start(string command, Launch launch) => CommandBuilder.Start(this, command, launch, new StoreFacts(Conversations, launch.Directory));

    /// <summary>Anything the agent needs in its environment for this start (e.g. the panel token).</summary>
    public void AddEnvironment(IDictionary<string, string> env, Launch launch)
    {
        Panels.AddEnvironment(env, launch.Panels);
        ExtraEnvironment(env, launch);
    }

    /// <summary>Whether it reads the panel server from a file written for the session (Claude's --mcp-config).</summary>
    public bool PanelsFromFile => Panels.NeedsConfigFile;

    /// <inheritdoc cref="IConversationStore.Live"/>
    /// <remarks>The id is read from the agent's files, and goes on a command line later: only one that's a conversation id is taken.</remarks>
    public string? LiveConversation(TerminalSession session, int[] processIds, IReadOnlySet<string> others) =>
        Conversations?.Live(session, processIds, others) is { } id && TerminalSession.IsConversationId(id) ? id : null;

    /// <inheritdoc cref="IConversationStore.List"/>
    public List<ConversationInfo> ListConversations(string? directory, int max) => Conversations?.List(directory, max) ?? [];

    /// <inheritdoc cref="IConversationStore.Find"/>
    public ConversationInfo? FindConversation(string id, string directory) => Conversations?.Find(id, directory);

    /// <inheritdoc cref="IConversationStore.Renames"/>
    public bool NamesConversations => Conversations?.Renames == true;

    /// <inheritdoc cref="IConversationStore.Rename"/>
    public bool RenameConversation(string id, string directory, string name) => Conversations?.Rename(id, directory, name) == true;

    /// <inheritdoc cref="IConversationStore.Shows"/>
    public bool ShowsConversation => Conversations?.Shows == true;

    /// <inheritdoc cref="IConversationStore.ReadLive"/>
    public Conversation? ReadConversation(TerminalSession session, int[] processIds) => Conversations?.ReadLive(session, processIds);

    /// <inheritdoc cref="IConversationStore.ReadSaved"/>
    public Conversation? ReadSavedConversation(TerminalSession session) => Conversations?.ReadSaved(session);

    /// <summary>What the page needs to know about it.</summary>
    public object Describe() => new
    {
        id = Id, name = Name, programs = Programs, color = Color, choosesId = ChoosesConversationId, follows = Follows,
        ownConversation = Command.OwnConversationPattern, @continue = Command.ContinuePattern, showsConversation = ShowsConversation, asks = Asks,
        suggests = HeadlessChangesNothing, compact = Conversations != null ? CompactCommand : null,
        renames = NamesConversations,
    };

    /// <summary>The start's questions answered from the agent's store (or, without one, as for a conversation never saved).</summary>
    private sealed class StoreFacts(IConversationStore? store, string directory) : IConversationFacts
    {
        public bool IsSaved(string id) => store?.IsSaved(id, directory) == true;
        public string? ResumeTarget(string id) => store == null ? null : store.ResumeTarget(id);
        public bool FolderHasConversation() => store?.FolderHasConversation(directory) != false;
    }
}

/// <summary>The agents the app knows.</summary>
internal static class Agents
{
    public static readonly ClaudeAgent Claude = new();
    public static readonly CodexAgent Codex = new();
    public static readonly AntigravityAgent Antigravity = new();
    public static readonly GrokAgent Grok = new();
    public static readonly OpenCodeAgent OpenCode = new();

    public static IReadOnlyList<AgentProfile> All { get; } = [Claude, Codex, Antigravity, Grok, OpenCode];

    /// <summary>The agent <paramref name="command"/> starts, from its first word, or null for any other command.</summary>
    public static AgentProfile? For(string? command)
    {
        var program = (command ?? "").Trim().Split(' ', 2)[0];
        return All.FirstOrDefault(a => a.Programs.Contains(program, StringComparer.OrdinalIgnoreCase));
    }
}

/// <summary>
/// An agent's options, as far as telling whether its read-only guard is on a command line needs them: read as the
/// agent's own program reads them, and no further. An option in none of these lists is one LlamaTree doesn't know:
/// it may take what follows as its value, or undo the guard, so a command that has one isn't counted as carrying it.
/// Names are compared to the letter, as the programs do.
/// </summary>
/// <param name="Names">The guard's option under each of its names (--sandbox, -s): any of them a second time is a second saying of it.</param>
/// <param name="Undo">Options that set the same thing another way, or may (a profile, a bypass).</param>
/// <param name="Flags">Options that take no value.</param>
/// <param name="Valued">Options that take the next argument as their value, whatever it is.</param>
/// <param name="Several">Options that take one value or more, up to the next option.</param>
/// <param name="Optional">Options that take the next argument as their value when it isn't an option.</param>
/// <param name="GuardTakesSeveral">Whether the guard's own option takes more values than the one asked, up to the next option.</param>
/// <param name="UndoneBy">For an option with a value: whether that value sets the same thing another way (codex -c sandbox_mode=…).</param>
internal sealed record GuardOptions(IReadOnlyList<string> Names, IReadOnlyList<string> Undo, IReadOnlyList<string> Flags, IReadOnlyList<string> Valued,
    IReadOnlyList<string> Several, IReadOnlyList<string> Optional, bool GuardTakesSeveral = false, Func<string, string, bool>? UndoneBy = null);
