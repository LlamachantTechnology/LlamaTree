using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Tests;

// Only compiled with -p:DesktopValidation=true. These are ordinary Facts, never skip on a failed probe.
public partial class EngineeringApplicationSessionTests
{
    private static async Task<AppDesktopStatus> RequireDesktop()
    {
        var status = await AppDesktopPackage.ProbeAsync();
        Assert.True(status.Installed, "Native desktop unavailable. " + status.Why);
        return status;
    }

    [Fact]
    public async Task LiveDesktop_unlocked_session_exposes_real_control_patterns() => await RequireDesktop();

    private static void SameCaption(string desktop, int target, int decoy)
    {
        Assert.True(DesktopRequest.PrivateName(desktop));
        var handle = OpenDesktopW(desktop, 0, false, 0x41);
        Assert.NotEqual(0, handle);
        try
        {
            var found = new HashSet<int>();
            Assert.True(EnumDesktopWindows(handle, (window, _) =>
            {
                GetWindowThreadProcessId(window, out var pid);
                if ((pid == target || pid == decoy) && IsWindowVisible(window))
                {
                    var caption = new System.Text.StringBuilder(64);
                    if (GetWindowTextW(window, caption, caption.Capacity) > 0 && caption.ToString() == "Bookings")
                        found.Add(pid);
                }
                return true;
            }, 0));
            Assert.True(found.SetEquals([target, decoy]), "Both distinct fixture processes must have a visible Bookings window.");
        }
        finally { Assert.True(CloseDesktop(handle)); }
    }

    private delegate bool EachWindow(nint window, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint OpenDesktopW(string name, uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern bool EnumDesktopWindows(nint desktop, EachWindow callback, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, System.Text.StringBuilder caption, int length);

    private Scenario NativeScenario(AppDesktopStatus status, bool adjacent)
    {
        var trusted = AppSpecs.Trusted(c =>
        {
            c["drivers"]![2]!["build"] = status.Build;
            var profile = c["profiles"]![2]!;
            profile["build"] = new JsonObject
            {
                ["executable"] = Dotnet.Value.Name, ["digest"] = Dotnet.Value.Digest,
                ["arguments"] = Texts("build", "{copy}/src/Booking.Desktop/Booking.Desktop.csproj", "-nologo",
                    "-v:q", "-m:1", "-nodeReuse:false", "-p:UseSharedCompilation=false"),
            };
            profile["launch"]!["arguments"] = Texts("--store", "{store}", "--seed", "{fixture}");
        });
        var spec = AppSpecs.Window();
        var start = adjacent ? "2030-01-15T12:00:00Z" : "2030-01-15T10:00:00Z";
        var end = adjacent ? "2030-01-15T13:00:00Z" : "2030-01-15T11:00:00Z";
        var outcome = adjacent ? $"Booked {start} to {end}." : "That time overlaps an existing booking.";
        var count = adjacent ? "2 bookings" : "1 booking";
        spec["steps"] = JsonNode.Parse($$$$"""
            [
              {"id":"start","action":"setValue","automationId":"BookingStart","value":"{{{{start}}}}"},
              {"id":"end","action":"setValue","automationId":"BookingEnd","value":"{{{{end}}}}"},
              {"id":"submit","action":"invoke","automationId":"BookingSubmit","expect":{"values":{"BookingResult":"{{{{outcome}}}}"},"visible":["BookingResult"]}},
              {"id":"again","action":"reopen","expect":{"values":{"BookingCount":"{{{{count}}}}"}}},
              {"id":"pick","action":"select","automationId":"BookingList","item":"2030-01-15T09:00:00Z to 2030-01-15T12:00:00Z"},
              {"id":"see","action":"observe","expect":{"visible":["BookingList"],"hidden":["BookingError"]}}
            ]
            """);
        var store = new AppScenarioStore(Path.Combine(temp.Path, "run-desktop"), AppSpecs.RunId, AppCollection.Disclosed, [sample.Repo]);
        var run = new AppSpecs.RunRecord();
        var given = AppSpecs.Ok(store.Define(AppSpecs.Owner, spec.ToJsonString(), "approval-1", trusted, run.At(AppStage.Planning)));
        AppSpecs.Ok(AppSpecs.Recording(store, run, given, AppSpecs.Owner));
        var pin = AppSpecs.Ok(store.Use(AppSpecs.Host, given.Kept.Spec.Id, trusted, run.Now));
        var reference = run.Approved.Single();
        reference.Identity = pin.Identity;
        Assert.True(status.Supports(pin));
        return new Scenario(pin, trusted, reference);
    }

    [Theory]
    [InlineData("correction", false, "held")]
    [InlineData("message-only", false, "failed")]
    [InlineData("correction", true, "held")]
    public async Task LiveDesktop_booking_and_reopen_use_only_the_owned_window(string variant, bool adjacent, string saved)
    {
        var scenario = NativeScenario(await RequireDesktop(), adjacent);
        var request = await RequestAsync(variant, scenario);
        var driver = new AppDesktopDriver(scenario.Pinned);
        var report = await RunAsync(Host(), request, async (bound, ct) =>
        {
            if (!adjacent) { await driver.DriveAsync(bound, ct); return; }
            // A second instance of precisely the same GUI, in its own job with an independent empty store.
            // Wait for its form, leave it open across all the actions, and check its field and store again.
            using var other = new TempFolder();
            var p = other.Path;
            var target = Assert.IsType<DesktopTarget>(bound.Desktop);
            using var desktop = Assert.IsType<AppPrivateDesktop>(AppPrivateDesktop.Open(target.Desktop));
            var env = AppSessionEnvironment.For(AppSessionRole.Application, new(p, p, p, p, p, p, p));
            using var decoy = AppSessionProcess.Start(new(target.Image, ["--store", p], target.Digest), p, env,
                1000, 1000, out var problem, out _, desktop: desktop);
            Assert.True(decoy != null, problem);
            try
            {
                Assert.NotEqual(target.Pid, decoy.Pid);
                var observed = AppSpecs.Window();
                observed["steps"] = JsonNode.Parse("""
                    [{"id":"read","action":"observe","expect":{"values":{"BookingStart":"","BookingCount":"0 bookings"}}}]
                    """);
                var pin = AppSpecs.Ok(scenario.Trusted.Pin(AppSpecs.Ok(AppActions.Read(observed.ToJsonString()))));
                pin = pin with { Spec = pin.Spec.Approve(AppAuthorityRole.Owner, "approval-2") };
                async Task Unchanged()
                {
                    var inspect = new AppDesktopDriver(pin);
                    await inspect.DriveAsync(bound with
                    {
                        InvocationId = NewGo(), ProcessId = decoy.Pid, StartedAt = decoy.StartedAt, Owns = decoy.Owns,
                        Desktop = target with { Pid = decoy.Pid, Start = decoy.StartedAt.Ticks },
                    }, ct);
                    Assert.True(inspect.Delivery?.Completion == AppCompletion.Complete, inspect.Delivery?.Reason);
                    Assert.Equal(["held", "held"], inspect.Delivery.Assertions.Select(a => a.Outcome));
                    Assert.False(File.Exists(Path.Combine(p, "bookings.json")));
                    SameCaption(target.Desktop, target.Pid, decoy.Pid);
                }
                await Unchanged();
                await driver.DriveAsync(bound, ct);
                await Unchanged();
            }
            finally
            {
                Assert.Equal(AppCleanup.Complete, await decoy.StopAsync(TimeSpan.Zero, TimeSpan.FromSeconds(5)));
                Assert.True(decoy.HasExited);
                Assert.Empty(decoy.Members()!);
            }
        });
        Assert.True(report.Outcome == AppSessionOutcome.Ok, report.Why + "\n" + report.BuildOutput + report.Error);
        Assert.Equal(AppCleanup.Complete, report.Cleanup);
        Assert.False(Directory.Exists(report.Root));
        Assert.Contains("desktop-session", report.Leased);
        Assert.True(Canonical.IsDigest(report.Observed.Process) && Canonical.IsDigest(report.Observed.Build));
        Assert.True(driver.Delivery?.Completion == AppCompletion.Complete, driver.Delivery?.Reason);
        // A fixed accessible name would also be a mismatch in the misleading build.
        // Require the actual displayed number that makes this a persistence failure.
        var count = Assert.Single(driver.Delivery.Assertions, a => a.Id == "value.BookingCount");
        Assert.Equal(adjacent || variant == "message-only" ? "2 bookings" : "1 booking",
            JsonNode.Parse(count.Actual)!.GetValue<string>());
        Assert.Equal(["held", "held", saved, "held", "held"], driver.Delivery.Assertions.Select(a => a.Outcome));
    }
}
