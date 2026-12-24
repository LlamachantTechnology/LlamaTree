using System.Runtime.CompilerServices;

namespace LlamaTree.Tests;

/// <summary>
/// A terminal that can't be seen isn't drawn. Hidden with opacity or visibility alone, xterm still counted it as on
/// screen and drew every frame its agent wrote, so a dozen working sessions behind the open one kept the page and the
/// graphics card busy. content-visibility: hidden takes it off screen as xterm sees it, and it stops until it's back.
/// </summary>
public sealed class HiddenTerminalsTests
{
    [Fact]
    public void A_session_behind_the_open_one_is_not_drawn()
    {
        Assert.Contains(".tile.concealed { opacity: 0; pointer-events: none; content-visibility: hidden; }", Css());
    }

    [Fact]
    public void Terminals_under_a_tab_are_not_drawn()
    {
        Assert.Contains("#termPane.behind { visibility: hidden; content-visibility: hidden; }", Css());
    }

    private static string Css([CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src/LlamaTree/wwwroot/app.css")).Replace("\r\n", "\n");
}
