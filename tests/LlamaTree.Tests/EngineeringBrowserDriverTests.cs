using System.Text.Json;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Tests;

public sealed class EngineeringBrowserDriverTests
{
    [Fact]
    public async Task Missing_browser_explains_what_to_provision_without_creating_a_profile_or_starting_a_go()
    {
        using var home = new TempFolder();
        var file = Path.Combine(home.Path, EngineeringFeature.FileName);
        File.WriteAllText(file, """{"preview":true}""");
        using var output = new StringWriter();
        Assert.Equal(EngineeringCli.Done, await EngineeringCli.RunAsync(["--engineering-drivers"], home.Path, output));
        Assert.Contains("Browser unavailable.", output.ToString());
        Assert.Contains("Playwright", output.ToString());
        Assert.Contains("Chromium", output.ToString());
        Assert.Contains("HTTP v1 installed", output.ToString());
        Assert.Equal(file, Assert.Single(Directory.EnumerateFileSystemEntries(home.Path)));

        var why = Assert.Throws<ArgumentException>(() =>
            ApplicationEditor.StartPreview(AppSpecs.Trusted(), AppSpecs.Page().ToJsonString()));
        Assert.Contains("Chromium", why.Message);
        Assert.NotNull(ApplicationEditor.StartPreview(AppSpecs.Trusted(), AppSpecs.Booking()));
    }

    private static readonly AppPinned Page = AppJudging.Pinned(AppSpecs.Page());
    private static readonly Uri Origin = new("http://127.0.0.1:32156/");
    private static readonly AppBrowserStatus Ready = new(Page.Driver.Build, "140.0.1234.1", null);

    private static AppBound Bound(Action<string>? closed = null) =>
        new(Origin, "invocation-1", null, null, "unused", new Dictionary<string, string>(), _ => false, closed ?? (_ => { }));

    private static BrowserReply Reply(BrowserRequest input) =>
        new(input.Protocol, input.Invocation, input.Nonce, "complete", Ready.Engine!, Ready.Build!, true, input.Steps.Length,
            [.. input.Steps.SelectMany(s => s.Targets.Select(t => new BrowserCount(s.Id, t.Id, t.Count)))]);

    private static AppBrowserDriver Driver(Func<BrowserRequest, BrowserReply> answer, bool capture = false, AppPinned? pin = null) =>
        new(pin ?? Page, capture, (request, _, _) => Task.FromResult<BrowserReply?>(answer(request)));

    [Fact]
    public async Task Actions_are_data_and_only_counts_for_this_invocation_become_assertions()
    {
        var closed = new List<string>();
        var driver = Driver(request =>
        {
            Assert.Equal(Origin.AbsoluteUri, request.Origin);
            Assert.Equal(Page.Driver.Build, request.RequiredBuild);
            Assert.False(request.Capture);
            Assert.Equal(["navigate", "fill", "fill", "press", "click", "reload", "observe"], request.Steps.Select(s => s.Action));
            Assert.Equal("Start (UTC)", request.Steps[1].Arguments.GetProperty("label").GetString());
            Assert.Equal("booking-end", request.Steps[2].Arguments.GetProperty("testId").GetString());
            Assert.Equal("Enter", request.Steps[3].Arguments.GetProperty("key").GetString());
            Assert.Equal("button", request.Steps[4].Arguments.GetProperty("role").GetString());
            var answer = Reply(request);
            Assert.Equal([1, 1, 1, 0, 1], answer.Counts.Select(c => c.Visible));
            answer.Counts[2] = answer.Counts[2] with { Visible = 2 };
            return answer;
        });
        await driver.DriveAsync(Bound(closed.Add), default);
        var delivery = Assert.IsType<AppBrowserDelivery>(driver.Delivery);
        Assert.Equal(AppCompletion.Complete, delivery.Completion);
        Assert.Equal([AppCleanupDuty.CloseBrowserContext], closed);
        var duplicate = Assert.Single(delivery.Assertions, a => a.Outcome == AssertionOutcome.Failed);
        Assert.Equal(("again", "visible.2", "2"), (duplicate.Step, duplicate.Id, duplicate.Actual));
        Assert.Equal(4, delivery.Assertions.Count(a => a.Outcome == AssertionOutcome.Held));
        Assert.DoesNotContain("2030-01-15", delivery.ToJson().ToJsonString());
        await Assert.ThrowsAsync<InvalidOperationException>(() => driver.DriveAsync(Bound(), default));
    }

    [Fact]
    public async Task An_unapproved_wrong_kind_or_off_origin_request_never_reaches_a_browser()
    {
        var calls = 0;
        foreach (var pin in new[] { AppJudging.Pinned(), AppJudging.Pinned(AppSpecs.Window()),
            Page with { Spec = Page.Spec with { Authority = null } },
            Page with { Driver = Page.Driver with { Version = 9 } } })
        {
            var driver = Driver(input => { calls++; return Reply(input); }, pin: pin);
            await driver.DriveAsync(Bound(), default);
            Assert.Equal(AppCompletion.Unavailable, driver.Delivery!.Completion);
        }
        foreach (var url in new[] { "http://localhost:32156/", "http://127.0.0.1/", "http://127.0.0.1:32156/page", "https://127.0.0.1:32156/" })
        {
            var driver = Driver(input => { calls++; return Reply(input); });
            await driver.DriveAsync(Bound() with { Origin = new Uri(url) }, default);
            Assert.Equal(AppCompletion.Unavailable, driver.Delivery!.Completion);
        }
        Assert.Equal(0, calls);
        var good = Driver(Reply);
        await good.DriveAsync(Bound(), default);
        Assert.All(good.Delivery!.Assertions, a => Assert.Equal(AssertionOutcome.Held, a.Outcome));
        Assert.Equal(AppCompletion.Complete, good.Delivery.Completion);
    }

    [Fact]
    public async Task Partial_replayed_foreign_ambiguous_or_blocked_results_cannot_establish_behavior()
    {
        Func<BrowserReply, BrowserReply>[] changes =
        [
            r => r with { Protocol = 2 }, r => r with { Invocation = "other" }, r => r with { Nonce = "old" },
            r => r with { Build = AppJudging.Sha("other") }, r => r with { Closed = false }, r => r with { Steps = r.Steps - 1 },
            r => r with { Counts = r.Counts[..^1] }, r => r with { Counts = [.. r.Counts, r.Counts[0]] },
            r => r with { Counts = [r.Counts[1], .. r.Counts[1..]] },
            r => r with { Counts = [r.Counts[0] with { Visible = -1 }, .. r.Counts[1..]] },
            r => r with { State = "ambiguous" }, r => r with { State = "detached" }, r => r with { State = "blocked" },
            r => r with { State = "timeout" }, r => r with { State = "PRIVATE-PAGE-TEXT" }
        ];
        foreach (var change in changes)
        {
            var driver = Driver(input => change(Reply(input)));
            await driver.DriveAsync(Bound(), default);
            Assert.NotEqual(AppCompletion.Complete, driver.Delivery!.Completion);
            Assert.DoesNotContain(driver.Delivery.Assertions, a => a.Outcome != AssertionOutcome.NotObserved);
            Assert.DoesNotContain("PRIVATE-PAGE-TEXT", driver.Delivery.ToJson().ToJsonString());
        }
        var positive = Driver(Reply);
        await positive.DriveAsync(Bound(), default);
        Assert.Equal(AppCompletion.Complete, positive.Delivery!.Completion);
        Assert.Equal(5, positive.Delivery.Assertions.Count);
    }

    [Fact]
    public void Only_a_whole_sandbox_probe_credits_the_matching_browser_build()
    {
        var probe = BrowserRequest.Probe();
        var ready = Reply(probe) with { State = "ready" };
        Assert.True(AppBrowserPackage.Status(probe, ready).Supports(Page));
        Assert.False(AppBrowserPackage.Status(probe, ready).Supports(AppJudging.Pinned(AppSpecs.Window())));
        Assert.False(Ready.Supports(Page with { Driver = Page.Driver with { Build = AppJudging.Sha("other") } }));
        Assert.False(Ready.Supports(Page with { Driver = Page.Driver with { Cleanup = [] } }));
        foreach (var bad in new BrowserReply?[] { null, ready with { State = "unavailable" }, ready with { State = "noSandbox" },
            ready with { Nonce = "stale" }, ready with { Engine = "" }, ready with { Closed = false }, ready with { Build = "" } })
            Assert.False(AppBrowserPackage.Status(probe, bad).Supports(Page));

        var json = JsonSerializer.Serialize(ready);
        Assert.NotNull(BrowserReply.Read(json));
        Assert.Null(BrowserReply.Read(json + json));
        Assert.Null(BrowserReply.Read(json.Replace("{", "{\"State\":\"ready\",")));
        Assert.Null(BrowserReply.Read(json.Replace("{", "{\"Verdict\":true,")));
    }

    [Fact]
    public void Previews_and_required_checks_use_the_exact_installed_build_and_never_cover_desktop()
    {
        var local = AppSpecs.Trusted();
        var preview = ApplicationEditor.StartPreview(local, AppSpecs.Page().ToJsonString(), browser: Ready);
        Assert.Equal(preview.Identity, Assert.Single(ApplicationEditor.Confirm(local, [preview], Ready).Scenarios).ExpectedIdentity);
        Assert.Throws<ArgumentException>(() => ApplicationEditor.Confirm(local, [preview], null));
        Assert.Throws<ArgumentException>(() => ApplicationEditor.Confirm(local, [preview], Ready with { Build = AppJudging.Sha("changed") }));
        Assert.Throws<ArgumentException>(() => ApplicationEditor.StartPreview(local, AppSpecs.Window().ToJsonString(), browser: Ready));
        var desktop = AppJudging.Pinned(AppSpecs.Window());
        Assert.Equal([false, true, true], ApplicationChecks.Available([AppJudging.Pinned(), Page, desktop], null).Select(a => a.Blocks));
        Assert.Equal([false, false, true], ApplicationChecks.Available([AppJudging.Pinned(), Page, desktop], Ready).Select(a => a.Blocks));
        Assert.True(Assert.Single(ApplicationChecks.Available([Page], Ready with { Build = AppJudging.Sha("wrong") })).Blocks);
    }

    [Theory]
    [InlineData("http://127.0.0.1:32156/read", true)]
    [InlineData("http://127.0.0.1:32157/read", false)]
    [InlineData("http://user@127.0.0.1:32156/", false)]
    [InlineData("https://127.0.0.1:32156/", false)]
    [InlineData("http://localhost:32156/", false)]
    [InlineData("file:///local", false)]
    [InlineData("data:text/html,ok", false)]
    public void Only_the_bound_origin_is_allowed(string url, bool allowed) =>
        Assert.Equal(allowed, BrowserRequest.SameOrigin(Origin, url));

    [Fact]
    public async Task Browser_controls_are_distinct_local_pages_with_a_second_origin_that_can_count_leaks()
    {
        await using var pages = new BrowserFixturePages();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { BaseAddress = pages.Origin };
        Assert.Contains("first render", await client.GetStringAsync("stale"));
        Assert.Contains("fresh render", await client.GetStringAsync("stale"));
        Assert.Contains("localStorage", await client.GetStringAsync("storage"));
        Assert.Contains("remove()", await client.GetStringAsync("detached"));
        Assert.Equal(2, (await client.GetStringAsync("duplicate")).Split("Name").Length - 1);
        Assert.Contains("Success", await client.GetStringAsync("banner"));
        Assert.Contains(pages.Other.AbsoluteUri, await client.GetStringAsync("blocked"));
        using var response = await client.GetAsync("redirect");
        Assert.Equal(pages.Other, response.Headers.Location);
        Assert.Equal(0, pages.OtherHits);
        Assert.Contains("unexpected", await client.GetStringAsync(pages.Other));
        Assert.Equal(1, pages.OtherHits);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Only_a_consented_masked_failure_can_have_a_picture(bool consent, bool failed)
    {
        var driver = Driver(request =>
        {
            Assert.Equal(consent, request.Capture);
            var reply = Reply(request);
            if (failed) reply.Counts[0] = reply.Counts[0] with { Visible = 0 };
            return reply with { MaskedPng = AppKeeping.Png() };
        }, consent);
        await driver.DriveAsync(Bound(), default);
        Assert.Equal(consent && failed, driver.Delivery!.Screenshot != null);
        Assert.Equal(failed ? AssertionOutcome.Failed : AssertionOutcome.Held, driver.Delivery.Assertions[0].Outcome);
        Assert.DoesNotContain("image", driver.Delivery.ToJson().ToJsonString());
    }

    [Fact]
    public void Missing_package_library_or_browser_directory_cannot_start_a_probe()
    {
        using var temp = new TempFolder();
        var program = Path.Combine(temp.Path, "LlamaTree.Browser.exe");
        var browsers = Path.Combine(temp.Path, "browsers");
        var package = Directory.CreateDirectory(Path.Combine(temp.Path, ".playwright", "package"));
        foreach (var file in new[] { program, Path.Combine(temp.Path, "LlamaTree.Browser.dll"), Path.Combine(package.FullName, "browsers.json") })
            File.WriteAllText(file, "fixture");
        Assert.False(AppBrowserPackage.Present(program, temp.Path));
        File.WriteAllText(Path.Combine(temp.Path, "Microsoft.Playwright.dll"), "fixture");
        Assert.False(AppBrowserPackage.Present(program, browsers));
        Directory.CreateDirectory(browsers);
        Assert.True(AppBrowserPackage.Present(program, browsers));
        Assert.False(AppBrowserPackage.Status(BrowserRequest.Probe(), null).Installed);
    }

    [Fact]
    public async Task Masked_screenshot_consent_is_a_separate_choice_for_this_browser_launch_only()
    {
        using var home = new TempFolder();
        var run = new EngineeringRun { RunId = "run1", RepoIdentity = home.Path };
        var apps = new ApplicationChecks(new EngineeringStore(home.Path), run, AppSpecs.Trusted());
        apps.AskPerson(() => { });
        foreach (var (pin, allow) in new[] { (Page, true), (Page, false), (AppJudging.Pinned(), false) })
        {
            var id = Guid.NewGuid().ToString("N");
            var request = new AppSessionRequest(home.Path, AppJudging.Result, pin, AppSpecs.Trusted(), new ScenarioRef(),
                id, AppSessionLimits.Default) { Purpose = CheckPurpose.Candidate };
            var reply = apps.Attend!(request, default);
            Assert.Equal(pin == Page, apps.Pending!.Browser);
            Assert.False(apps.Answer("other", true, true));
            Assert.False(apps.Answer(id, false, true));
            if (pin != Page) Assert.False(apps.Answer(id, true, true));
            Assert.True(apps.Answer(id, true, allow));
            Assert.Equal(allow, (await reply)!.MaskedFailure);
            Assert.False(apps.Answer(id, true, true));
        }
    }
}
