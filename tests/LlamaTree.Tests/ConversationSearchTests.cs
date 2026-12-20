using System.Text;
using System.Text.Json;
using LlamaTree.Sessions;

namespace LlamaTree.Tests;

/// <summary>Searching saved conversations for what was said in them: a prompt or an answer, not what a tool read.</summary>
public sealed class ConversationSearchTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ct-search-" + Guid.NewGuid().ToString("N")[..8]);
    private static readonly ConversationInfo Info = new("s1", @"D:\work", null, "Title", null, null, DateTime.Now, 0);

    public ConversationSearchTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Line(object o) => JsonSerializer.Serialize(o) + "\n";
    private static string User(object content) => Line(new { type = "user", message = new { role = "user", content } });
    private static string Assistant(params object[] content) => Line(new { type = "assistant", message = new { role = "assistant", content } });
    private static object Text(string t) => new { type = "text", text = t };

    private ContentMatch? Claude(string content, string text) => Search(content, text, new TranscriptSource("", ConversationReader.ClaudeLine));

    private ContentMatch? Search(string content, string text, TranscriptSource source)
    {
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return ConversationSearch.InFile(Info, source with { Path = path }, text);
    }

    [Fact]
    public void Finds_what_was_said_in_a_prompt_or_an_answer_whatever_its_case()
    {
        var transcript = User("Why does the Build fail on Linux?") + Assistant(Text("The PTY is opened with forkpty, which crashes."));

        var prompt = Claude(transcript, "build FAIL");
        Assert.NotNull(prompt);
        Assert.True(prompt.Prompt);
        Assert.Equal("Why does the Build fail on Linux?", prompt.Snippet);
        Assert.Equal(("s1", "claude"), (prompt.SessionId, prompt.Agent));

        var answer = Claude(transcript, "forkpty");
        Assert.NotNull(answer);
        Assert.False(answer.Prompt);

        Assert.Null(Claude(transcript, "macOS"));
    }

    [Fact]
    public void What_a_tool_read_or_ran_is_not_what_was_said()
    {
        var transcript = User("Look at the config") +
            Assistant(new { type = "tool_use", id = "t1", name = "Read", input = new { file_path = "appsettings.json" } }) +
            User(new object[] { new { type = "tool_result", tool_use_id = "t1", content = "ConnectionString=secret" } }) +
            Assistant(Text("It has one setting."));

        Assert.Null(Claude(transcript, "ConnectionString"));
        Assert.Null(Claude(transcript, "appsettings"));
        Assert.NotNull(Claude(transcript, "one setting"));
    }

    [Fact]
    public void Text_that_json_writes_escaped_is_still_found()
    {
        var transcript = User("Rename \"café\" to <naïve> in C:\\work\\menu.txt") + Assistant(Text("Done:\nrenamed."));

        Assert.NotNull(Claude(transcript, "\"café\""));
        Assert.NotNull(Claude(transcript, "<naïve>"));
        Assert.NotNull(Claude(transcript, @"C:\work\menu.txt"));
        Assert.NotNull(Claude(transcript, "é"));   // nothing for the bytes to be checked for first
    }

    [Fact]
    public void The_snippet_is_the_words_around_it_on_one_line()
    {
        var before = string.Join(" ", Enumerable.Repeat("before", 40));
        var after = string.Join(" ", Enumerable.Repeat("after", 60));
        var match = Claude(User("Hi") + Assistant(Text(before + "\n\nthe   needle\n" + after)), "needle");

        Assert.NotNull(match);
        Assert.StartsWith("…", match.Snippet);
        Assert.EndsWith("…", match.Snippet);
        Assert.Contains("before the needle after", match.Snippet);
        Assert.True(match.Snippet.Length < 230);
    }

    [Fact]
    public void A_last_line_without_a_line_break_and_a_half_written_one_are_handled()
    {
        Assert.NotNull(Claude(User("first") + Assistant(Text("the last word")).TrimEnd('\n'), "last word"));
        Assert.Null(Claude(User("first") + "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"cut off he", "cut off"));
    }

    [Fact]
    public void A_line_longer_than_what_is_read_at_once_is_read_whole()
    {
        var big = new string('x', 700_000);
        Assert.NotNull(Claude(User("first") + Assistant(Text(big)) + Assistant(Text("after the big one")), "after the big"));
        Assert.Null(Claude(User(big + " tail"), "tail"));   // past where a message is cut for the rail
    }

    [Fact]
    public void A_codex_rollout_is_searched()
    {
        var transcript =
            Line(new { type = "response_item", payload = new { type = "message", role = "user", content = new object[] { new { type = "input_text", text = "<environment_context>forkpty</environment_context>" } } } }) +
            Line(new { type = "response_item", payload = new { type = "message", role = "user", content = new object[] { new { type = "input_text", text = "Add a retry" } } } }) +
            Line(new { type = "response_item", payload = new { type = "message", role = "assistant", content = new object[] { new { type = "output_text", text = "Added three retries." } } } });
        var codex = new TranscriptSource("", CodexTranscript.Line);

        Assert.True(Search(transcript, "a retry", codex)?.Prompt);
        Assert.False(Search(transcript, "three retries", codex)?.Prompt);
        Assert.Null(Search(transcript, "forkpty", codex));   // context Codex added, not a prompt
    }

    [Fact]
    public void An_answer_grok_wrote_a_piece_at_a_time_is_searched_whole()
    {
        static string Chunk(string kind, string text) => Line(new { sessionUpdate = kind, content = new { type = "text", text } });
        var transcript = Chunk("user_message_chunk", "Explain the ") + Chunk("user_message_chunk", "relay") +
            Chunk("agent_message_chunk", "It for") + Chunk("agent_message_chunk", "wards mess") + Chunk("agent_message_chunk", "ages.");
        var grok = new TranscriptSource("", GrokTranscript.Line, WholeMessages: false);

        Assert.True(Search(transcript, "the relay", grok)?.Prompt);
        Assert.Equal("It forwards messages.", Search(transcript, "forwards messages", grok)?.Snippet);
        Assert.Null(Search(transcript, "backwards", grok));
    }

    [Theory]
    [InlineData("build fail", "build fail")]
    [InlineData("say \"hello there\" now", "hello there")]
    [InlineData("a/b", null)]
    [InlineData("café au lait", " au lait")]
    public void The_bytes_looked_for_first_are_the_longest_run_json_never_escapes(string text, string? hint) =>
        Assert.Equal(hint, ConversationSearch.Hint(text) is { } bytes ? Encoding.ASCII.GetString(bytes) : null);

    [Fact]
    public void Bytes_are_matched_whatever_the_case()
    {
        Assert.True(ConversationSearch.ContainsIgnoreCase("xx The BUILD failed"u8, "build fail"u8));
        Assert.True(ConversationSearch.ContainsIgnoreCase("bbuild"u8, "build"u8));
        Assert.False(ConversationSearch.ContainsIgnoreCase("the buil"u8, "build"u8));
        Assert.True(ConversationSearch.ContainsIgnoreCase("v 1.2"u8, "1.2"u8));
    }

    [Fact]
    public void Every_place_a_sessions_conversation_says_it_is_found_with_its_turn()
    {
        var path = Path.Combine(folder, "session.jsonl");
        File.WriteAllText(path,
            User("Set up the relay") + Assistant(Text("The relay is set up."), new { type = "tool_use", id = "t", name = "Bash", input = new { command = "relay --start" } }, Text("Nothing else changed.")) +
            User("Now test it") + Assistant(Text("Tested: the RELAY forwards.")), new UTF8Encoding(false));
        var conversation = ConversationReader.Read("s1", path);

        var (matches, total) = ConversationSearch.InConversation(conversation, "relay", 50);
        Assert.Equal(3, total);
        Assert.Equal([(0, true), (0, false), (1, false)], matches.Select(m => (m.Index, m.Prompt)));
        Assert.Equal("Tested: the RELAY forwards.", matches[2].Snippet);

        var (first, all) = ConversationSearch.InConversation(conversation, "relay", 2);
        Assert.Equal((2, 3), (first.Count, all));
        Assert.Equal(0, ConversationSearch.InConversation(conversation, "r", 50).Total);   // too short to search for
    }

    [Fact]
    public void A_missing_file_says_nothing()
    {
        Assert.Null(ConversationSearch.InFile(Info, new TranscriptSource(Path.Combine(folder, "none.jsonl"), ConversationReader.ClaudeLine), "anything"));
    }
}
