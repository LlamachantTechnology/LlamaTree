using System.Text.Json;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Tests;

public sealed class EngineeringDesktopDriverTests
{
    [Fact]
    public async Task No_desktop_package_explains_the_interactive_requirement_and_keeps_HTTP()
    {
        using var home = new TempFolder();
        using var output = new StringWriter();
        var file = Path.Combine(home.Path, EngineeringFeature.FileName);
        File.WriteAllText(file, """{"preview":true}""");
        Assert.Equal(EngineeringCli.Done, await EngineeringCli.RunAsync(["--engineering-drivers"], home.Path, output));
        Assert.Contains("Native desktop unavailable", output.ToString());
        Assert.Contains("interactive", output.ToString());
        Assert.Contains("HTTP v1 installed", output.ToString());
        Assert.Equal(file, Assert.Single(Directory.EnumerateFileSystemEntries(home.Path)));
        var unavailable = Assert.Throws<ArgumentException>(() =>
            ApplicationEditor.StartPreview(AppSpecs.Trusted(), AppSpecs.Window().ToJsonString()));
        Assert.Contains("UI Automation", unavailable.Message);
        Assert.NotNull(ApplicationEditor.StartPreview(AppSpecs.Trusted(), AppSpecs.Booking()));
    }

    private static readonly AppPinned Window = AppJudging.Pinned(AppSpecs.Window());
    private static readonly AppDesktopStatus Ready = new(Window.Driver.Build, null);
    private static readonly DesktopTarget Target = new("LT-" + new string('a', 32), 123, DateTime.UtcNow.Ticks,
        Path.GetFullPath("Booking.Desktop.exe"), AppJudging.Sha("fixture"));

    [Fact]
    public void Probe_is_specific_to_the_desktop_build_lease_and_cleanup()
    {
        var prompt = DesktopRequest.Probe(Target);
        var ready = new DesktopReply(1, prompt.Invocation, prompt.Nonce, Target, Ready.Build!, "ready", 0, []);
        var status = AppDesktopPackage.Status(prompt, ready);
        Assert.True(status.Supports(Window));
        var browser = AppJudging.Pinned(AppSpecs.Page());
        Assert.False(status.Supports(browser));
        Assert.Equal([true, false], ApplicationChecks.Available([browser, Window], null, status).Select(r => r.Blocks));
        Assert.False(status.Supports(Window with { Driver = Window.Driver with { Cleanup = [] } }));
        Assert.False(status.Supports(Window with { Spec = Window.Spec with { Resources = [] } }));
        var trusted = AppSpecs.Trusted();
        var preview = ApplicationEditor.StartPreview(trusted, AppSpecs.Window().ToJsonString(), desktop: status);
        Assert.Equal(preview.Identity, Assert.Single(ApplicationEditor.Confirm(trusted, [preview], null, status).Scenarios).ExpectedIdentity);
        Assert.Throws<ArgumentException>(() => ApplicationEditor.Confirm(trusted, [preview], null,
            status with { Build = AppJudging.Sha("changed") }));
        foreach (var bad in new DesktopReply?[] { null, ready with { Protocol = 2 }, ready with { Nonce = "old" },
            ready with { Target = null }, ready with { Target = Target with { Pid = 5 } }, ready with { State = "locked" }, ready with { Build = "" } })
            Assert.False(AppDesktopPackage.Status(prompt, bad).Installed);
        var json = JsonSerializer.Serialize(ready);
        Assert.NotNull(DesktopReply.Read(json));
        Assert.Null(DesktopReply.Read(json + json));
        Assert.Null(DesktopReply.Read(json.Replace("{", "{\"State\":\"ready\",")));
        Assert.Null(DesktopReply.Read(json.Replace("{", "{\"Verdict\":true,")));
    }

    private static AppBound Bound => new(null, "go-1", Target.Pid, new DateTime(Target.Start, DateTimeKind.Utc),
        "unused", new Dictionary<string, string>(), p => p == Target.Pid, _ => { }) { Desktop = Target };

    private static DesktopReply Observed(DesktopRequest r) => new(1, r.Invocation, r.Nonce, Target, Ready.Build!,
        "complete", r.Steps.Length, [
            new("submit", "value.BookingResult", "overlap", null),
            new("submit", "visible.BookingResult", null, true),
            new("again", "value.BookingCount", "2", null),
            new("again", "hidden.BookingError", null, false),
            new("look", "visible.BookingList", null, true)]);

    [Fact]
    public async Task Window_has_to_still_belong_to_this_go_and_every_read_must_arrive_in_order()
    {
        var calls = 0;
        async Task<AppDesktopDelivery> Drive(AppBound bound, Func<DesktopReply, DesktopReply> change, AppPinned? pin = null)
        {
            var driver = new AppDesktopDriver(pin ?? Window, (request, _, _) =>
            {
                ++calls;
                return Task.FromResult<DesktopReply?>(change(Observed(request)));
            });
            await driver.DriveAsync(bound, default);
            return Assert.IsType<AppDesktopDelivery>(driver.Delivery);
        }

        foreach (var bad in new[] { Bound with { Desktop = null }, Bound with { ProcessId = 1 },
            Bound with { StartedAt = DateTime.UtcNow.AddDays(-1) }, Bound with { Owns = _ => false },
            Bound with { Desktop = Target with { Desktop = "Default" } } })
            Assert.Equal(AppCompletion.Unavailable, (await Drive(bad, r => r)).Completion);
        Assert.Equal(AppCompletion.Unavailable, (await Drive(Bound, r => r, AppJudging.Pinned(AppSpecs.Page()))).Completion);
        Assert.Equal(0, calls);
        Func<DesktopReply, DesktopReply>[] changes = [
            r => r with { Nonce = "old" }, r => r with { Invocation = "other" }, r => r with { Build = AppJudging.Sha("other") },
            r => r with { Target = Target with { Start = Target.Start + 1 } }, r => r with { Target = Target with { Digest = AppJudging.Sha("other") } },
            r => r with { Steps = 4 }, r => r with { Reads = r.Reads[..^1] }, r => r with { Reads = [r.Reads[1], ..r.Reads[1..]] },
            r => r with { State = "focus" }, r => r with { State = "dialog" }, r => r with { State = "ambiguous" },
            r => r with { Reads = [r.Reads[0] with { Visible = true }, ..r.Reads[1..]] }];
        foreach (var change in changes)
        {
            var bad = await Drive(Bound, change);
            Assert.NotEqual(AppCompletion.Complete, bad.Completion);
            Assert.Empty(bad.Assertions);
        }
        var alive = true;
        var ended = await Drive(Bound with { Owns = _ => alive }, r => { alive = false; return r; });
        Assert.NotEqual(AppCompletion.Complete, ended.Completion);
        var good = await Drive(Bound, r => r);
        Assert.Equal(AppCompletion.Complete, good.Completion);
        Assert.Equal(["held", "held", "failed", "held", "held"], good.Assertions.Select(a => a.Outcome));
        Assert.DoesNotContain("overlap", good.ToJson().ToJsonString());
    }
}
