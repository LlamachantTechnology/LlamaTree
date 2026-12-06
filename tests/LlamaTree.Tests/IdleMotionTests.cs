using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace LlamaTree.Tests;

/// <summary>
/// An animation that never ends has the window drawn again at the screen's full rate, so a LlamaTree window left open on
/// a 240 Hz screen kept the graphics card about a third busy with nothing happening. Idle stays still, calling you
/// settles after a few beats, and what lasts holds still while another window is in use.
/// </summary>
public sealed partial class IdleMotionTests
{
    [Fact]
    public void An_idle_dot_doesnt_move()
    {
        var css = Source("src/LlamaTree/wwwroot/app.css");
        foreach (Match rule in Rule().Matches(css))
            if (rule.Groups["selector"].Value.Split(',').Any(s => Regex.IsMatch(s.Trim(), @"^\.dot\.running(::(before|after))?$")))
                Assert.DoesNotContain("infinite", rule.Groups["body"].Value);
        Assert.DoesNotContain("dot-rest", css);
    }

    [Fact]
    public void Calling_you_settles_after_a_few_beats_but_the_style_cards_keep_moving()
    {
        var css = Source("src/LlamaTree/wwwroot/app.css");
        Assert.Matches(@":where\(\.dot\.attention, \.dot\.asking, \.tile\.asking\)[^{]*\{\s*animation-iteration-count: 4 !important;", css);
        Assert.Contains(".dot-style .dot, .dot-style .dot::before, .dot-style .dot::after { animation-iteration-count: infinite !important; }", css);
    }

    [Fact]
    public void Motion_holds_still_while_another_window_is_in_use()
    {
        var css = Source("src/LlamaTree/wwwroot/app.css");
        Assert.Contains(":root.window-away *, :root.window-away *::before, :root.window-away *::after { animation-play-state: paused !important; }", css);
        var js = Source("src/LlamaTree/wwwroot/app.js");
        Assert.Contains("const windowAway = () => !document.hasFocus();", js);
        Assert.Contains("const floorHeld = () => document.hidden || windowAway();", js);
        Assert.Contains("if (!document.hidden && !windowAway()) rainFrame();", js);
        Assert.DoesNotContain("floorPause(document.hidden)", js);
    }

    /// <summary>A rule: its selector and its body (no nesting in app.css outside @media, whose rules match as their own).</summary>
    [GeneratedRegex(@"(?<selector>[^{}]+)\{(?<body>[^{}]*)\}")]
    private static partial Regex Rule();

    private static string Source(string path, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", path)).Replace("\r\n", "\n");
}
