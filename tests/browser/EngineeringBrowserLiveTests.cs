using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Tests;

// Included by -p:BrowserValidation=true. Use normal Facts, including on a missing installation.
public sealed class EngineeringBrowserLiveTests(BookingSample sample) : IClassFixture<BookingSample>
{
    private static async Task<AppBrowserStatus> RequireBrowser()
    {
        var status = await AppBrowserPackage.ProbeAsync();
        Assert.True(status.Installed, "Browser unavailable. " + status.Why);
        return status;
    }

    [Fact]
    public async Task Provisioned_Chromium_must_start_sandboxed_and_close() => await RequireBrowser();

    private static async Task<AppBrowserDelivery> Drive(AppBrowserStatus installed, Uri origin, JsonArray steps, bool capture = false)
    {
        var catalog = AppSpecs.Trusted(c => c["drivers"]![1]!["build"] = installed.Build);
        var page = AppSpecs.Page();
        page["steps"] = steps.DeepClone();
        var pin = AppSpecs.Ok(catalog.Pin(AppSpecs.Ok(AppActions.Read(page.ToJsonString()))));
        pin = pin with { Spec = pin.Spec.Approve(AppAuthorityRole.Owner, "approval-1") };
        Assert.True(installed.Supports(pin));
        using var temp = new TempFolder();
        var p = temp.Path;
        var env = AppSessionEnvironment.For(AppSessionRole.Driver, new(p, p, p, p, p, p, p));
        var closed = new List<string>();
        var bound = new AppBound(origin, Guid.NewGuid().ToString("N"), null, null, p, env, _ => false, closed.Add)
            { StopWithin = TimeSpan.FromSeconds(10) };
        var driver = new AppBrowserDriver(pin, capture);
        await driver.DriveAsync(bound, default);
        Assert.True(closed.Count > 0, $"Missing browser cleanup acknowledgment ({driver.Delivery?.Reason}).");
        Assert.Equal([AppCleanupDuty.CloseBrowserContext], closed);
        return Assert.IsType<AppBrowserDelivery>(driver.Delivery);
    }

    private static void Pass(AppBrowserDelivery got)
    {
        Assert.Equal(AppCompletion.Complete, got.Completion);
        Assert.NotEmpty(got.Assertions);
        Assert.All(got.Assertions, a => Assert.Equal(AssertionOutcome.Held, a.Outcome));
        Assert.Null(got.Screenshot);
    }

    private static JsonArray Booking(bool adjacent)
    {
        var steps = AppSpecs.Page()["steps"]!.DeepClone().AsArray();
        steps[3]!["key"] = "Tab"; // Only one submission.
        if (adjacent)
        {
            steps[1]!["value"] = "2030-01-15T12:00";
            steps[2]!["value"] = "2030-01-15T13:00";
            steps[4]!["expect"]!["visible"]![0]!["contains"] = "Booked";
            var after = steps[5]!["expect"]!["visible"]!.AsArray();
            after[0]!["text"] = "2";
            after[1]!["count"] = 2;
            after.Add(new JsonObject { ["role"] = "listitem", ["text"] = "2030-01-15T12:00:00Z to 2030-01-15T13:00:00Z" });
        }
        return steps;
    }

    [Fact]
    public async Task Green_suite_and_correct_banner_cannot_hide_a_second_persisted_row()
    {
        var installed = await RequireBrowser();
        var tests = await sample.OwnTestsAsync("message-only");
        Assert.True(tests.ExitCode == 0 && tests.Passed > 0 && tests.Failed == 0);
        await using (var wrong = await sample.StartAsync("message-only"))
        {
            var result = await Drive(installed, wrong.Address, Booking(false));
            Assert.Equal(AppCompletion.Complete, result.Completion);
            Assert.Equal(AssertionOutcome.Held, result.Assertions.Single(a => a.Step == "book").Outcome);
            var extra = Assert.Single(result.Assertions, a => a.Step == "again" && a.Id == "visible.2");
            Assert.Equal((AssertionOutcome.Failed, "2"), (extra.Outcome, extra.Actual));
        }
        foreach (var adjacent in new[] { false, true })
        {
            await using var good = await sample.StartAsync("correction");
            Pass(await Drive(installed, good.Address, Booking(adjacent)));
        }
    }

    private static JsonArray Steps(string json) => JsonNode.Parse(json)!.AsArray();

    [Fact]
    public async Task Reload_is_fresh_and_context_storage_is_never_reused()
    {
        var installed = await RequireBrowser();
        await using var pages = new BrowserFixturePages();
        for (var i = 0; i < 2; i++)
            Pass(await Drive(installed, pages.Origin, Steps("""
                [{"id":"open","action":"navigate","path":"/storage","expect":{"visible":[{"role":"status","text":"fresh"}]}},
                 {"id":"again","action":"reload","expect":{"visible":[{"role":"status","text":"used"}]}}]
                """)));
        Pass(await Drive(installed, pages.Origin, Steps("""
            [{"id":"open","action":"navigate","path":"/stale","expect":{"visible":[{"text":"first render"}]}},
             {"id":"again","action":"reload","expect":{"visible":[{"text":"fresh render"}]}}]
            """)));
    }

    [Fact]
    public async Task Scripted_success_is_not_proof_and_only_a_masked_failure_can_keep_a_picture()
    {
        var installed = await RequireBrowser();
        await using var pages = new BrowserFixturePages();
        foreach (var consent in new[] { false, true })
        {
            var result = await Drive(installed, pages.Origin, Steps("""
                [{"id":"start","action":"navigate","path":"/banner"},
                 {"id":"book","action":"click","role":"button","name":"Book","expect":{"visible":[{"role":"status","text":"Success"},{"role":"listitem","count":1}]}}]
                """), consent);
            Assert.Equal(AppCompletion.Complete, result.Completion);
            Assert.Equal([AssertionOutcome.Held, AssertionOutcome.Failed], result.Assertions.Select(a => a.Outcome));
            Assert.Equal(consent, result.Screenshot != null);
            Assert.DoesNotContain("PRIVATE-FIXTURE", result.ToJson().ToJsonString());
        }
    }

    [Fact]
    public async Task Keyboard_activation_blocks_a_download_but_allows_an_ordinary_link()
    {
        var installed = await RequireBrowser();
        await using var pages = new BrowserFixturePages();
        var steps = Steps("""
            [{"id":"open","action":"navigate","path":"/download"},
             {"id":"focus","action":"press","key":"Tab"},
             {"id":"follow","action":"press","key":"Enter","timeoutSeconds":2,"expect":{"visible":[{"text":"ready"}]}}]
            """);
        var download = await Drive(installed, pages.Origin, steps);
        Assert.Equal(AppCompletion.Incomplete, download.Completion);
        Assert.Equal("blocked", download.Reason);
        Assert.Empty(download.Assertions);
        steps[0]!["path"] = "/ordinary";
        Pass(await Drive(installed, pages.Origin, steps));
        Assert.Equal(0, pages.OtherHits);
    }

    [Theory]
    [InlineData("websocket", "observe", "blocked")]
    [InlineData("duplicate", "fill", "ambiguous")]
    [InlineData("detached", "click", "detached")]
    [InlineData("blocked", "observe", "blocked")]
    [InlineData("redirect", "observe", "blocked")]
    [InlineData("popup", "click", "blocked")]
    [InlineData("download", "click", "blocked")]
    public async Task Refusals_are_not_product_defects(string path, string action, string reason)
    {
        var installed = await RequireBrowser();
        await using var pages = new BrowserFixturePages();
        var steps = Steps("""
            [{"id":"open","action":"navigate","path":"/"},
             {"id":"act","action":"observe","timeoutSeconds":2,"expect":{"visible":[{"text":"ready"}]}}]
            """);
        steps[0]!["path"] = "/" + path;
        var act = steps[1]!.AsObject();
        act["action"] = action;
        if (action == "fill") { act["label"] = "Name"; act["value"] = "fixture"; }
        if (action == "click")
        {
            act["role"] = path == "download" ? "link" : "button";
            act["name"] = path == "download" ? "Save" : path == "popup" ? "Open" : "Book";
        }
        var result = await Drive(installed, pages.Origin, steps);
        Assert.Equal(AppCompletion.Incomplete, result.Completion);
        Assert.Equal(reason, result.Reason);
        Assert.Empty(result.Assertions);
        Assert.Equal(0, pages.OtherHits);
    }
}
