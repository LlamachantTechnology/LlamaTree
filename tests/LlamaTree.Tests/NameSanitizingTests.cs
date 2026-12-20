using LlamaTree.Plugins;
using LlamaTree.Sessions;

namespace LlamaTree.Tests;

/// <summary>
/// Security findings N-M5 and L-R3: a name that comes from outside (a plugin's title, a name given in an agent with
/// /rename) is typed into other sessions' terminals in the "a message has come" line, so it's kept free of control
/// characters (Esc could end a bracketed paste, and the rest would be typed as keys) and short.
/// </summary>
public sealed class NameSanitizingTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ct-names-" + Guid.NewGuid().ToString("N")[..8]);

    public NameSanitizingTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (DirectoryNotFoundException) { }
    }

    private const string EndPaste = "\u001b[201~";

    [Fact]
    public void A_name_given_in_the_agent_loses_its_control_characters()
    {
        var s = new SessionInfo { Name = "github", Directory = @"C:\work\github", AgentName = "", Conversation = "c1" };

        Assert.True(s.TakeAgentName($"Check{EndPaste}out\r\u0007\u007f\u009b \u0000api"));

        Assert.Equal("Check[201~out api", s.Name);
        Assert.Equal("Check[201~out api", s.AgentName);
        Assert.False(s.TakeAgentName($"Check{EndPaste}out\r api"));   // the same name coming back changes nothing
    }

    [Fact]
    public void A_name_given_in_the_agent_is_cut_at_100_characters()
    {
        var s = new SessionInfo { Name = "github", Directory = @"C:\work\github", AgentName = "", Conversation = "c1" };

        s.TakeAgentName(new string('n', 99) + "😀" + "tail");

        Assert.Equal(new string('n', 99), s.Name);   // not half of the emoji
        Assert.True(s.Name.Length <= 100);
    }

    [Fact]
    public void A_name_that_is_only_control_characters_counts_as_none()
    {
        var s = new SessionInfo { Name = "github", Directory = @"C:\work\github", AgentName = "", Conversation = "c1" };

        s.TakeAgentName("\u001b\u0007\r\n");

        Assert.Equal("github", s.Name);
        Assert.Equal("", s.AgentName);
    }

    [Fact]
    public void A_name_noted_for_a_conversation_is_kept_clean_too()
    {
        var s = new SessionInfo { Name = "github", Conversation = "c1" };

        s.NoteAgentName($"old{EndPaste} name" + new string('x', 200));

        Assert.DoesNotContain('\u001b', s.AgentName!);
        Assert.Equal(100, s.AgentName!.Length);
    }

    [Fact]
    public void A_plugins_title_loses_its_control_characters_and_is_cut_at_100()
    {
        // Written as JSON escapes, as a plugin.json would have to.
        Plugin("escape", """{ "title": "Notes\u001b[201~\r\nrm -rf\u0000 \u009b" }""");
        Plugin("long", $"{{ \"title\": \"{new string('t', 300)}\" }}");
        Plugin("nothing", """{ "title": "\u001b\u0007" }""");

        var (plugins, problems) = PluginCatalog.Load(folder);

        Assert.True(problems.Count == 0, string.Join("; ", problems));
        Assert.Equal("Notes[201~rm -rf", plugins.Single(p => p.Id == "escape").Title);
        Assert.Equal(new string('t', 100), plugins.Single(p => p.Id == "long").Title);
        Assert.Equal("nothing", plugins.Single(p => p.Id == "nothing").Title);   // nothing left: its folder's name
    }

    private void Plugin(string name, string manifest)
    {
        var dir = Path.Combine(folder, name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, PluginCatalog.Manifest), manifest);
        File.WriteAllText(Path.Combine(dir, "index.html"), "<!doctype html>");
    }
}
