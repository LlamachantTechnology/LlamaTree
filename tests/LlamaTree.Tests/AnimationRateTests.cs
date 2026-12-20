using System.Runtime.CompilerServices;

namespace LlamaTree.Tests;

/// <summary>
/// While anything moves, WebView2 draws the window again on every frame the screen shows, so a LlamaTree window on a
/// 240 Hz monitor kept the graphics card busy with nothing but a breathing dot. The motion stays; it's drawn less often.
/// </summary>
public sealed class AnimationRateTests
{
    [Fact]
    public void Animations_that_never_end_step_at_a_set_rate_not_the_screens()
    {
        var js = Source("src/LlamaTree/wwwroot/app.js");
        Assert.Contains("const ANIM_FPS = 30;", js);
        Assert.Contains("if (a.effect?.getTiming().iterations !== Infinity) continue;", js);
        Assert.Contains("if (a.playState === 'running') { stepped.set(a, a.startTime ?? now); a.pause(); }", js);
        Assert.Contains("if (start !== undefined) a.currentTime = now - start;", js);
        Assert.Contains("}, 1000 / ANIM_FPS);", js);
    }

    [Fact]
    public void The_motion_itself_is_kept()
    {
        var css = Source("src/LlamaTree/wwwroot/app.css");
        Assert.Contains("animation: dot-rest 4s ease-in-out infinite;", css);   // idle still breathes
        Assert.DoesNotContain("window-away", css);
        Assert.DoesNotContain("animation-iteration-count: 4", css);
    }

    private static string Source(string path, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", path)).Replace("\r\n", "\n");
}
