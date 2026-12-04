using System.Text.Json;
using LlamaTree.Sessions;

namespace LlamaTree.Tests;

/// <summary>
/// A session's name following its conversation's name in Claude (/rename), and a name given in LlamaTree written to the
/// conversation, without the two undoing each other. Sets CLAUDE_CONFIG_DIR for the whole process, so not run in parallel.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class AgentNameTests : IDisposable
{
    private const string Id = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private readonly string config = Path.Combine(Path.GetTempPath(), "ct-name-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string? previousConfig = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
    private readonly string work;

    public AgentNameTests()
    {
        work = Directory.CreateDirectory(Path.Combine(config, "work")).FullName;
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", config);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", previousConfig);
        try { Directory.Delete(config, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Line(object o) => JsonSerializer.Serialize(o) + "\n";
    private static string User(string text) => Line(new { type = "user", cwd = "x", message = new { role = "user", content = text } });
    private static string AiTitle(string t) => Line(new { type = "ai-title", aiTitle = t, sessionId = Id });
    // What /rename writes.
    private static string CustomTitle(string t) =>
        Line(new { type = "custom-title", customTitle = t, sessionId = Id }) + Line(new { type = "agent-name", agentName = t, sessionId = Id });
    private static string Filler(int bytes) => Line(new { type = "assistant", message = new { role = "assistant", content = new string('x', bytes) } });

    private string Transcript => Path.Combine(ConversationIndex.ProjectsRoot, ConversationIndex.Encode(work), Id + ".jsonl");

    private ConversationInfo? Write(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Transcript)!);
        File.WriteAllText(Transcript, content);
        return Read();
    }

    private ConversationInfo? Read()
    {
        File.SetLastWriteTimeUtc(Transcript, DateTime.UtcNow.AddSeconds(Random.Shared.Next(1, 100_000)));   // past the read cache
        return ConversationIndex.Find(Id, work);
    }

    [Fact]
    public void A_name_given_with_rename_is_the_conversations_name_and_one_claude_made_up_is_not()
    {
        var made = Write(User("hi") + AiTitle("Greeting the user"));
        Assert.Equal("Greeting the user", made?.Title);
        Assert.Equal("", made?.Name);   // known to have none

        var named = Write(User("hi") + AiTitle("Greeting the user") + CustomTitle("github") + CustomTitle("daves app test") + AiTitle("Later"));
        Assert.Equal("daves app test", named?.Name);
        Assert.Equal("daves app test", named?.Title);
    }

    [Fact]
    public void In_a_long_conversation_only_a_name_in_its_latest_part_counts()
    {
        // Named early, then a long stretch that isn't read: it may have been renamed since, so the name isn't known.
        var unsure = Write(User("hi") + CustomTitle("old") + Filler(150_000) + Filler(150_000));
        Assert.Null(unsure?.Name);
        Assert.Equal("old", unsure?.Title);

        // Claude writes its name again at each prompt, which is what's normally at the end.
        var latest = Write(User("hi") + CustomTitle("old") + Filler(150_000) + CustomTitle("new") + Filler(1_000));
        Assert.Equal("new", latest?.Name);
    }

    [Fact]
    public void Naming_a_conversation_adds_what_rename_writes_to_its_end()
    {
        Assert.False(ConversationIndex.Rename(Id, work, "not saved yet"));

        Write(User("hi") + CustomTitle("github").TrimEnd('\n'));   // cut off without its last line break
        Assert.True(ConversationIndex.Rename(Id, work, "daves \"app\" test ü"));
        Assert.Equal("daves \"app\" test ü", Read()?.Name);

        var lines = File.ReadAllLines(Transcript);
        Assert.All(lines, l => JsonDocument.Parse(l).Dispose());   // every line whole
        using var title = JsonDocument.Parse(lines[^2]);
        using var agentName = JsonDocument.Parse(lines[^1]);
        Assert.Equal("custom-title", title.RootElement.GetProperty("type").GetString());
        Assert.Equal(Id, title.RootElement.GetProperty("sessionId").GetString());
        Assert.Equal("agent-name", agentName.RootElement.GetProperty("type").GetString());
        Assert.Equal("daves \"app\" test ü", agentName.RootElement.GetProperty("agentName").GetString());
    }

    [Fact]
    public void A_rename_in_claude_renames_the_session_once()
    {
        var s = new SessionInfo { Name = "github", AgentName = "" };
        Assert.False(s.TakeAgentName(""));
        Assert.False(s.TakeAgentName(null));
        Assert.True(s.TakeAgentName("daves app test"));
        Assert.Equal("daves app test", s.Name);

        // Renamed in LlamaTree afterwards (not passed on): Claude keeps writing its own name, which doesn't undo it.
        s.Rename("mine", agentNames: false);
        Assert.False(s.RenameConversation);
        Assert.False(s.TakeAgentName("daves app test"));
        Assert.Equal("mine", s.Name);
    }

    [Fact]
    public void A_session_from_before_notes_its_conversations_name_without_taking_it()
    {
        var s = new SessionInfo { Name = "named in LlamaTree" };   // AgentName null, as saved by an older version
        Assert.True(s.TakeAgentName("named in Claude long ago"));
        Assert.Equal("named in LlamaTree", s.Name);
        Assert.True(s.TakeAgentName("renamed now"));
        Assert.Equal("renamed now", s.Name);

        var unnamed = new SessionInfo { Name = "github" };
        Assert.True(unnamed.TakeAgentName(""));
        Assert.True(unnamed.TakeAgentName("daves app test"));
        Assert.Equal("daves app test", unnamed.Name);
    }

    [Fact]
    public void A_name_given_in_LlamaTree_is_written_once_the_conversation_is_free_and_comes_back_as_no_change()
    {
        var s = new SessionInfo { Name = "github", AgentName = "github" };
        Assert.False(s.Rename("github", agentNames: true));   // the same name: nothing to do
        Assert.True(s.Rename("daves app test", agentNames: true));
        Assert.True(s.RenameConversation);

        // While Claude runs it keeps writing the old name: nothing changes.
        Assert.False(s.TakeAgentName("github"));
        Assert.Equal("daves app test", s.Name);

        // Not saved yet: tried again later.
        Assert.False(s.NameConversation(_ => false));
        Assert.True(s.RenameConversation);

        var given = new List<string>();
        Assert.True(s.NameConversation(n => { given.Add(n); return true; }));
        Assert.Equal(["daves app test"], given);
        Assert.False(s.RenameConversation);
        Assert.False(s.NameConversation(n => { given.Add(n); return true; }));   // once

        // Claude reads it as the conversation's name and writes it back: no change, so no loop.
        Assert.False(s.TakeAgentName("daves app test"));
        Assert.Equal("daves app test", s.Name);
    }

    [Fact]
    public void A_rename_in_claude_after_one_in_LlamaTree_wins()
    {
        var s = new SessionInfo { Name = "github", AgentName = "" };
        s.Rename("from LlamaTree", agentNames: true);
        Assert.True(s.TakeAgentName("from Claude"));
        Assert.Equal("from Claude", s.Name);
        Assert.False(s.RenameConversation);
        Assert.False(s.NameConversation(_ => true));
    }

    [Fact]
    public void A_stopped_claude_session_renamed_names_its_conversation_and_follows_it_no_further()
    {
        Write(User("hi") + CustomTitle("github"));
        var session = new TerminalSession(new SessionInfo { Name = "github", Directory = work, Command = "claude", Conversation = Id, AgentName = "github" });
        Assert.True(session.Info.Rename("daves app test", session.Agent?.NamesConversations == true));
        Assert.True(session.NameConversation());
        Assert.Equal("daves app test", Read()?.Name);
        Assert.False(session.Info.TakeAgentName(Read()?.Name));
    }

    [Fact]
    public void Only_claudes_conversations_are_named()
    {
        Assert.True(Agents.For("claude")?.NamesConversations);
        Assert.False(Agents.For("codex")?.NamesConversations);
    }
}
