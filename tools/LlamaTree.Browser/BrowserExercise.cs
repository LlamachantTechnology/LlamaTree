using System.Diagnostics;
using System.Text.Json;
using LlamaTree.Teams.Engineering.ApplicationTests;
using Microsoft.Playwright;

/// <summary>One page in one non-persistent context. The only network traffic admitted
/// is a request made by the page itself to the numeric origin assigned by the host.</summary>
internal sealed class BrowserExercise(IBrowserContext context, BrowserRequest request)
{
    private readonly Uri origin = new(request.Origin!);
    private IPage page = null!;
    private int denied;
    public bool Blocked => Volatile.Read(ref denied) != 0;
    private void Block() => Interlocked.Exchange(ref denied, 1);
    public List<BrowserCount> Counts { get; } = [];
    public int Completed { get; private set; }
    public byte[]? Screenshot { get; private set; }

    // Close the page (and its routed sockets) while the context is still alive.
    public Task ClosePageAsync() => page is { IsClosed: false } ? page.CloseAsync() : Task.CompletedTask;

    private bool Allowed(string url) => BrowserRequest.SameOrigin(origin, url);

    private async Task Route(IRoute route)
    {
        // Do not Continue: a redirect could otherwise leave the origin without
        // another interception. Relay only this intercepted request, once.
        try
        {
            var r = route.Request;
            if (!Blocked && Allowed(r.Url) && r.Frame.Page == page && r.Frame == page.MainFrame &&
                r.Method is "GET" or "POST" or "HEAD")
            {
                var reply = await route.FetchAsync(new() { MaxRedirects = 0, MaxRetries = 0, Timeout = 8000 });
                try
                {
                    if (reply.Status is not (>= 300 and < 400) && Allowed(reply.Url) &&
                        !reply.Headers.ContainsKey("content-disposition"))
                    {
                        var response = new RouteFulfillOptions { Response = reply };
                        if (r.IsNavigationRequest)
                        {
                            // Preserve any policy the application sent. The additional policy
                            // permits the fixture's own HTTP calls and no WebSocket or worker.
                            const string policy = "content-security-policy";
                            var headers = new Dictionary<string, string>(reply.Headers, StringComparer.OrdinalIgnoreCase);
                            var original = headers.TryGetValue(policy, out var value) ? value + ", " : "";
                            headers[policy] = original + $"connect-src {origin.GetLeftPart(UriPartial.Authority)}; worker-src 'none'";
                            response.Headers = headers;
                        }
                        await route.FulfillAsync(response);
                        return;
                    }
                }
                finally { await reply.DisposeAsync(); }
            }
        }
        catch (PlaywrightException) { }
        Block();
        try { await route.AbortAsync(); }
        catch (PlaywrightException) { }
    }

    public async Task<string> RunAsync()
    {
        if (!Allowed(origin.AbsoluteUri) || origin.AbsolutePath != "/" || request.Steps[0].Action != "navigate") return "blocked";
        try
        {
            page = await context.NewPageAsync();
            context.Page += (_, _) => Block();
            page.Download += (_, _) => Block();
            page.Popup += (_, _) => Block();
            page.FrameAttached += (_, _) => Block();
            page.FrameNavigated += (_, frame) => { if (!Allowed(frame.Url)) Block(); };
            page.Dialog += (sender, dialog) => { Block(); _ = dialog.DismissAsync(); };
            await context.RouteAsync("**/*", Route);
            // Let Chromium reject sockets before a connection. A routed Playwright mock
            // can acknowledge a socket in the page and race closing the context.
            var protocol = await context.NewCDPSessionAsync(page);
            protocol.Event("Network.webSocketCreated").OnEvent += (_, _) => Block();
            protocol.Event("Audits.issueAdded").OnEvent += (_, message) =>
            {
                if (message?.GetProperty("issue").GetProperty("code").GetString() == "ContentSecurityPolicyIssue") Block();
            };
            await protocol.SendAsync("Audits.enable");
            await protocol.SendAsync("Network.enable");
            await protocol.SendAsync("Network.setBlockedURLs", new() { ["urls"] = new[] { "ws://*", "wss://*" } });
            var mismatch = false;
            foreach (var step in request.Steps)
            {
                if (Blocked) return "blocked";
                var seconds = step.Arguments.TryGetProperty("timeoutSeconds", out var t)
                    ? t.GetInt32() : Math.Min(10, request.TimeoutSeconds);
                var watch = Stopwatch.StartNew();
                var limit = TimeSpan.FromSeconds(seconds);
                var action = await Act(step, seconds * 1000).WaitAsync(limit);
                if (Blocked || !Allowed(page.Url)) return "blocked";
                if (action != null) return action;
                if (step.Targets.Length > 0)
                {
                    // A single observation round must satisfy all requirements at once.
                    // Allow an asynchronous UI update, without resubmitting the action.
                    BrowserCount[] observed;
                    while (true)
                    {
                        var left = limit - watch.Elapsed;
                        if (left <= TimeSpan.Zero) return "timeout";
                        observed = await Task.WhenAll(step.Targets.Select(t => Observe(step.Id, t))).WaitAsync(left);
                        if (Blocked) return "blocked";
                        if (observed.Select(c => c.Visible).SequenceEqual(step.Targets.Select(t => t.Count))) break;
                        if (limit - watch.Elapsed < TimeSpan.FromMilliseconds(120)) { mismatch = true; break; }
                        await Task.Delay(50);
                    }
                    Counts.AddRange(observed);
                }
                Completed++;
            }
            if (Blocked || !Allowed(page.Url)) return "blocked";
            if (mismatch && request.Capture)
            {
                // Only retain a masked layout. In addition to the field masks, hide
                // page text, images, generated content and backgrounds at capture.
                try
                {
                    var bytes = await page.ScreenshotAsync(new()
                    {
                        Timeout = 2500, Type = ScreenshotType.Png, Animations = ScreenshotAnimations.Disabled,
                        Mask = [page.Locator("input, textarea, select, [contenteditable], [data-private], iframe, object, embed, img, canvas, video, svg")],
                        Style = """
                            *, *::before, *::after {
                              color: transparent !important; -webkit-text-fill-color: transparent !important;
                              text-shadow: none !important; background: #fff !important;
                              border-color: #aaa !important; box-shadow: none !important;
                              list-style: none !important; outline: 1px solid #aaa !important;
                            }
                            *::before, *::after { content: none !important; }
                            """,
                    });
                    if (bytes.Length <= 2 * 1024 * 1024) Screenshot = bytes;
                }
                catch (PlaywrightException) { }
                catch (TimeoutException) { }
            }
            return "complete";
        }
        catch (TimeoutException) { return "timeout"; }
        catch (PlaywrightException) { return "detached"; }
    }

    private static string? Field(JsonElement args, string key) =>
        args.TryGetProperty(key, out var value) ? value.GetString() : null;

    private ILocator ByRole(JsonElement args) => page.GetByRole(Enum.Parse<AriaRole>(Field(args, "role")!, true),
        new() { Name = Field(args, "name"), Exact = true });

    // With AcceptDownloads off Chromium can discard the request before a Download
    // event reaches us. Refuse activation of a download link before sending input.
    private const string DownloadLink = "a[download], area[download]";

    private async Task<string?> Act(BrowserStep step, int ms)
    {
        var args = step.Arguments;
        switch (step.Action)
        {
            case "navigate":
                var url = new Uri(origin, Field(args, "path")!).AbsoluteUri;
                if (!Allowed(url)) return "blocked";
                return await page.GotoAsync(url, new() { Timeout = ms }) is { Ok: true } ? null : "unavailable";
            case "reload":
                return await page.ReloadAsync(new() { Timeout = ms }) is { Ok: true } ? null : "unavailable";
            case "press":
                var key = Field(args, "key")!;
                if (key is "Enter" or "Space" && await page.EvaluateAsync<bool>(
                    "selector => !!document.activeElement?.closest(selector)", DownloadLink)) return "blocked";
                await page.Keyboard.PressAsync(key);
                return null;
            case "fill":
            case "click":
                var locator = Field(args, "testId") is { } id ? page.GetByTestId(id)
                    : step.Action == "fill" ? page.GetByLabel(Field(args, "label")!, new() { Exact = true }) : ByRole(args);
                if (await locator.CountAsync() > 1) return "ambiguous";
                await locator.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = ms });
                if (await locator.CountAsync() != 1) return "ambiguous";
                // Do not silently retarget an action if the form is replaced.
                var element = await locator.ElementHandleAsync(new() { Timeout = ms });
                if (step.Action == "fill") await element.FillAsync(Field(args, "value")!, new() { Timeout = ms });
                else
                {
                    if (await element.EvaluateAsync<bool>("(element, selector) => !!element.closest(selector)", DownloadLink))
                        return "blocked";
                    await element.ClickAsync(new() { Timeout = ms });
                }
                return await element.EvaluateAsync<bool>("e => e.isConnected") ? null : "detached";
            case "observe": return null;
            default: return "blocked";
        }
    }

    private async Task<BrowserCount> Observe(string step, BrowserTarget target)
    {
        var match = target.Match;
        ILocator? found = Field(match, "role") == null ? null : ByRole(match);
        if (Field(match, "testId") is { } id)
        {
            var byId = page.GetByTestId(id);
            found = found?.And(byId) ?? byId;
        }
        var exact = Field(match, "text");
        var contains = Field(match, "contains");
        found ??= page.GetByText(exact ?? contains!, new() { Exact = exact != null });
        var visible = found.Filter(new() { Visible = true });
        var count = exact == null && contains == null ? await visible.CountAsync()
            : (await visible.AllInnerTextsAsync()).Count(s => exact != null ? s == exact : s.Contains(contains!, StringComparison.Ordinal));
        return new(step, target.Id, count);
    }
}
