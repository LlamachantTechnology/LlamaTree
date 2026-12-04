using LlamaTree.Sessions;
using LlamaTree.Terminal;

namespace LlamaTree.Tests;

/// <summary>
/// A new Claude conversation LlamaTree starts is given the session's name (claude --name), so Claude calls it what the
/// tab does: on the command line when Claude takes the option, owed like a rename when it doesn't. Replaces the help
/// reader for the whole process, so not run in parallel.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class NewConversationNameTests : IDisposable
{
    private const string Id = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string Other = "7a0720aa-9c97-e122-c53e-11d15fd075aa";
    private readonly Func<AgentProfile, string, CancellationToken, Task<string>> help = NameOptionSupport.Help;

    public NewConversationNameTests() => NameOptionSupport.Reset();

    public void Dispose()
    {
        NameOptionSupport.Help = help;
        NameOptionSupport.Reset();
    }

    private static BuiltCommand Start(string command, string? name, string? conversation = Id, bool saved = false,
        bool newConversation = false, string? firstPrompt = null) =>
        ClaudeAgent.PrepareStart(command, null, () => true, conversation: conversation, isSaved: _ => saved,
            newConversation: newConversation, firstPrompt: firstPrompt, name: name);

    // ---------------------------------------------------------------- the command line

    [Fact]
    public void A_new_conversation_is_given_the_sessions_name()
    {
        var start = Start("claude --model opus", "DevOps 2");
        Assert.Equal("claude --model opus --session-id " + Id + " --name " + Platforms.Command("\"DevOps 2\"", "'DevOps 2'"), start.Line);
        Assert.True(start.Nameable);
        Assert.True(start.Named);
    }

    [Fact]
    public void A_name_is_quoted_as_one_argument()
    {
        Assert.EndsWith(" --name " + Platforms.Command("\"say \\\"hi\\\" it's 50%\"", "'say \"hi\" it'\\''s 50%'"),
            Start("claude", "say \"hi\" it's 50%").Line);
    }

    [Fact]
    public void A_session_started_from_a_panel_is_named_too_with_its_prompt_first()
    {
        var start = Start("claude --continue", "DevOps 2", newConversation: true, firstPrompt: "fix it");
        Assert.Equal("claude " + Platforms.Command("\"fix it\"", "'fix it'") + " --session-id " + Id + " --name " + Platforms.Command("\"DevOps 2\"", "'DevOps 2'"), start.Line);
        Assert.True(start.Named);
    }

    [Theory]
    [InlineData("claude --name mine")]
    [InlineData("claude -n mine")]
    [InlineData("claude --name=mine --model opus")]
    public void A_command_that_names_its_conversation_itself_keeps_its_name(string command)
    {
        var start = Start(command, "DevOps 2");
        Assert.Equal(command + " --session-id " + Id, start.Line);
        Assert.False(start.Nameable);
        Assert.False(start.Named);
    }

    [Fact]
    public void A_saved_conversation_is_reopened_without_a_name()
    {
        var start = Start("claude", "DevOps 2", saved: true);
        Assert.Equal("claude --resume " + Id, start.Line);
        Assert.False(start.Nameable);
    }

    [Theory]
    [InlineData("claude --continue", null)]               // carries on the folder's latest
    [InlineData("claude --resume " + Other, Id)]          // picks its own
    [InlineData("claude --session-id " + Other, Id)]
    [InlineData("claude -p hello", Id)]                   // one printed answer
    public void Anything_but_a_new_conversation_the_app_starts_is_left_unnamed(string command, string? conversation)
    {
        var start = Start(command, "DevOps 2", conversation);
        Assert.DoesNotContain("--name", start.Line);
        Assert.False(start.Nameable);
        Assert.False(start.Named);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void With_no_name_to_give_the_conversation_could_be_named_but_isnt(string? name)
    {
        var start = Start("claude", name);
        Assert.Equal("claude --session-id " + Id, start.Line);
        Assert.True(start.Nameable);
        Assert.False(start.Named);
    }

    [Fact]
    public void Other_agents_conversations_arent_named()
    {
        Assert.Empty(Agents.Codex.Command.NameOptions);
        Assert.Empty(Agents.Grok.Command.NameOptions);
        var grok = CommandBuilder.Start(Agents.Grok, "grok", new Launch("", Id, Name: "DevOps 2"), new Unsaved());
        Assert.DoesNotContain("--name", grok.Line);
        Assert.False(grok.Nameable);
        var codex = CommandBuilder.Start(Agents.Codex, "codex", new Launch("", Name: "DevOps 2"), new Unsaved());
        Assert.Equal("codex", codex.Line);
        Assert.False(codex.Nameable);
    }

    private sealed class Unsaved : IConversationFacts
    {
        public bool IsSaved(string id) => false;
        public string? ResumeTarget(string id) => id;
        public bool FolderHasConversation() => false;
    }

    // ---------------------------------------------------------------- names that can go on a command line

    [Theory]
    [InlineData("DevOps 2", true, true)]
    [InlineData("R&D 50%", true, true)]         // an .exe gets its arguments exactly
    [InlineData("DevOps 2", false, true)]
    [InlineData("R&D", false, false)]           // through cmd (claude.cmd): its operators,
    [InlineData("50%", false, false)]           // its variables
    [InlineData("say \"hi\"", false, false)]    // and quotes aren't safe
    [InlineData("", true, false)]
    [InlineData("-x", true, false)]             // would read as an option
    [InlineData("two\nlines", true, false)]
    public void A_name_goes_on_the_command_line_only_if_it_arrives_exactly(string name, bool direct, bool expected) =>
        Assert.Equal(expected, TerminalSession.CanBeArgument(name, direct, windows: true));

    [Fact]
    public void A_shell_takes_any_one_line_name() =>
        Assert.True(TerminalSession.CanBeArgument("R&D 50% \"x\"", direct: false, windows: false));

    // ---------------------------------------------------------------- what the session notes

    [Fact]
    public void A_name_given_at_the_start_is_the_agents_so_its_coming_back_changes_nothing_and_a_rename_is_taken()
    {
        var s = new SessionInfo { Name = "DevOps 2", Directory = @"C:\src\DevOps", Conversation = Id, AgentName = "" };
        s.StartedNewConversation(named: true);
        Assert.Equal(("DevOps 2", Id), (s.AgentName, s.AgentNameOf));
        Assert.Null(s.RenamedTo);
        Assert.False(s.TakeAgentName("DevOps 2"));   // Claude saving the name it was given
        Assert.True(s.TakeAgentName("release prep"));   // /rename
        Assert.Equal("release prep", s.Name);
    }

    [Fact]
    public void Renamed_here_before_the_first_prompt_the_session_keeps_that_name_and_its_conversation_gets_it()
    {
        var s = new SessionInfo { Name = "DevOps 2", Conversation = Id, AgentName = "" };
        s.StartedNewConversation(named: true);
        Assert.True(s.Rename("mine", agentNames: true));   // while Claude runs, nothing saved yet
        Assert.False(s.TakeAgentName("DevOps 2"));   // the first prompt saves it under the name it started with
        Assert.Equal("mine", s.Name);
        var given = new List<(string, string)>();
        Assert.True(s.NameConversation((id, name) => { given.Add((id, name)); return true; }));   // before the next start
        Assert.Equal([(Id, "mine")], given);
        Assert.Equal("mine", s.AgentName);
    }

    [Fact]
    public void Renamed_and_started_again_with_nothing_saved_the_new_name_is_the_one_given()
    {
        var s = new SessionInfo { Name = "DevOps 2", Conversation = Id, AgentName = "" };
        s.StartedNewConversation(named: true);
        s.Rename("mine", agentNames: true);
        Assert.False(s.NameConversation((_, _) => false));   // nothing saved to name
        s.StartedNewConversation(named: true);   // claude --session-id ... --name mine
        Assert.Equal("mine", s.AgentName);
        Assert.Null(s.RenamedTo);   // passed on by the command line
        Assert.False(s.TakeAgentName("mine"));
    }

    [Fact]
    public void A_rename_owed_to_another_conversation_stays_owed_when_this_one_is_named()
    {
        var s = new SessionInfo { Name = "mine", Conversation = Id, AgentName = "", RenamedTo = "mine", RenamedConversation = Other };
        s.StartedNewConversation(named: true);
        Assert.Equal(("mine", Other), (s.RenamedTo, s.RenamedConversation));
    }

    [Fact]
    public void A_claude_without_the_option_is_owed_the_name_like_a_rename()
    {
        var s = new SessionInfo { Name = "DevOps 2", Conversation = Id, AgentName = "" };
        s.StartedNewConversation(named: false);
        Assert.Equal(("DevOps 2", Id), (s.RenamedTo, s.RenamedConversation));
        Assert.Equal("", s.AgentName);
        s.TakeAgentName("");   // saved with no name yet
        Assert.Equal("DevOps 2", s.Name);
        Assert.Equal(("DevOps 2", Id), (s.RenamedTo, s.RenamedConversation));
        var given = new List<(string, string)>();
        Assert.False(s.NameConversation((_, _) => false));   // not saved yet: tried again later
        Assert.True(s.NameConversation((id, name) => { given.Add((id, name)); return true; }));
        Assert.Equal([(Id, "DevOps 2")], given);
        Assert.Equal("DevOps 2", s.AgentName);
        Assert.Null(s.RenamedTo);
    }

    [Fact]
    public void An_owed_name_gives_way_to_a_rename_in_claude_and_never_replaces_a_rename_already_waiting()
    {
        var s = new SessionInfo { Name = "DevOps 2", Conversation = Id, AgentName = "" };
        s.StartedNewConversation(named: false);
        Assert.True(s.TakeAgentName("release prep"));   // /rename before the name was written
        Assert.Equal("release prep", s.Name);
        Assert.Null(s.RenamedTo);

        var waiting = new SessionInfo { Name = "mine", Conversation = Id, AgentName = "", RenamedTo = "mine", RenamedConversation = Other };
        waiting.StartedNewConversation(named: false);
        Assert.Equal(("mine", Other), (waiting.RenamedTo, waiting.RenamedConversation));
    }

    // ---------------------------------------------------------------- whether claude takes --name

    [Theory]
    [InlineData("  -n, --name <name>      Set a display name for this session", true)]
    [InlineData("  --name-prefix <text>\n  --no-name\n  --model <model>", false)]
    [InlineData("", false)]
    public void Help_that_lists_the_option_means_it_is_taken(string helpText, bool expected) =>
        Assert.Equal(expected, NameOptionSupport.Lists(helpText, "--name"));

    [Fact]
    public async Task Help_is_asked_once_for_a_program_and_unknown_until_then()
    {
        var asked = 0;
        NameOptionSupport.Help = (_, program, _) => { asked++; return Task.FromResult(program + " [options]\n  -n, --name <name>  Set a display name"); };
        var env = SessionEnvironment.Build();
        Assert.Null(NameOptionSupport.Known(Agents.Claude, "claude --model opus", env));
        await NameOptionSupport.EnsureAsync(Agents.Claude, "claude --model opus");
        await NameOptionSupport.EnsureAsync(Agents.Claude, "claude");
        Assert.True(NameOptionSupport.Known(Agents.Claude, "claude", env));
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task An_older_claude_doesnt_take_it()
    {
        NameOptionSupport.Help = (_, _, _) => Task.FromResult("Usage: claude [options]\n  --model <model>");
        await NameOptionSupport.EnsureAsync(Agents.Claude, "claude");
        Assert.False(NameOptionSupport.Known(Agents.Claude, "claude", SessionEnvironment.Build()));
    }

    [Fact]
    public async Task Help_that_cant_be_had_leaves_it_unknown_and_is_asked_for_again()
    {
        var asked = 0;
        NameOptionSupport.Help = (_, _, _) => { asked++; throw new InvalidOperationException("claude wasn't found on PATH"); };
        var env = SessionEnvironment.Build();
        await NameOptionSupport.EnsureAsync(Agents.Claude, "claude");
        Assert.Null(NameOptionSupport.Known(Agents.Claude, "claude", env));
        await NameOptionSupport.EnsureAsync(Agents.Claude, "claude");
        Assert.Equal(2, asked);
    }

    [Fact]
    public async Task Agents_without_the_option_are_never_asked()
    {
        NameOptionSupport.Help = (_, _, _) => throw new Xunit.Sdk.XunitException("asked");
        await NameOptionSupport.EnsureAsync(Agents.Codex, "codex");
        await NameOptionSupport.EnsureAsync(null, "bash");
        Assert.Null(NameOptionSupport.Known(Agents.Codex, "codex", SessionEnvironment.Build()));
    }
}
