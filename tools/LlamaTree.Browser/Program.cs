using System.Security.Cryptography;
using System.Text.Json;
using LlamaTree.Teams.Engineering.ApplicationTests;
using Microsoft.Playwright;

// Read a single host-authored request after the supervisor has assigned the process to
// its job. Keep diagnostics from the browser, Playwright and the page off both pipes.
try
{
    var request = await JsonSerializer.DeserializeAsync<BrowserRequest>(Console.OpenStandardInput(), BrowserRequest.Wire);
    if (request == null || request.Protocol != BrowserRequest.Version || request.TimeoutSeconds is < 1 or > 3600 ||
        request.Steps.Length > 200 || (request.Origin == null) != (request.Steps.Length == 0)) return 2;
    var answer = await Run(request);
    await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), answer, BrowserRequest.Wire);
    return 0;
}
catch (Exception ex) when (ex is not OutOfMemoryException) { return 1; }

static string Build(string executable, string manifest)
{
    using var identity = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    foreach (var name in new[] { typeof(BrowserRequest).Assembly.Location, typeof(Playwright).Assembly.Location, manifest, executable })
    {
        using var file = File.OpenRead(name);
        identity.AppendData(SHA256.HashData(file));
    }
    return "sha256:" + Convert.ToHexStringLower(identity.GetHashAndReset());
}

static async Task<BrowserReply> Run(BrowserRequest request)
{
    var state = "unavailable";
    string version = "", build = "";
    var closed = false;
    BrowserExercise? exercise = null;
    try
    {
        using var driver = await Playwright.CreateAsync();
        var binary = driver.Chromium.ExecutablePath;
        var location = Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH");
        if (string.IsNullOrEmpty(location) || !Path.IsPathFullyQualified(location) ||
            !Path.GetFullPath(binary).StartsWith(Path.TrimEndingDirectorySeparator(location) + Path.DirectorySeparatorChar,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new InvalidDataException();

        var root = Path.Combine(AppContext.BaseDirectory, ".playwright", "package");
        var manifest = Path.Combine(root, "browsers.json");
        using var package = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "package.json")));
        var packageVersion = package.RootElement.GetProperty("version").GetString();
        // The pinned .NET 1.58.0 package ships the 1.58.1 Node driver.
        var managed = System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Playwright).Assembly.Location);
        if (managed.FileVersion != BrowserRequest.Playwright || packageVersion != "1.58.1")
            throw new InvalidDataException();
        using var browsers = JsonDocument.Parse(File.ReadAllBytes(manifest));
        var pinned = browsers.RootElement.GetProperty("browsers").EnumerateArray()
            .Single(b => b.GetProperty("name").GetString() == "chromium").GetProperty("browserVersion").GetString();
        build = Build(binary, manifest);
        if (request.Origin != null && request.RequiredBuild != build) throw new InvalidDataException();

        state = "noSandbox";
        await using (var browser = await driver.Chromium.LaunchAsync(new()
        {
            ExecutablePath = binary, ChromiumSandbox = true, Headless = true, Timeout = 12000,
            Args = ["--disable-background-networking", "--disable-component-update", "--disable-sync",
                "--disable-extensions", "--disable-default-apps", "--disable-quic",
                "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
                "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
                "--proxy-server=http://127.0.0.1:1", "--proxy-bypass-list=<-loopback>"],
        }))
        {
            version = browser.Version;
            if (version != pinned) throw new InvalidDataException();
            var cdp = await browser.NewBrowserCDPSessionAsync();
            var command = await cdp.SendAsync("Browser.getBrowserCommandLine");
            if (command == null || command.Value.GetProperty("arguments").EnumerateArray().Any(a =>
                a.GetString() is "--no-sandbox" or "--disable-setuid-sandbox" or "--disable-seccomp-filter-sandbox" or "--disable-gpu-sandbox"))
                throw new InvalidDataException();
            await cdp.DetachAsync();
            await using (var context = await browser.NewContextAsync(new()
            {
                AcceptDownloads = false, ServiceWorkers = ServiceWorkerPolicy.Block,
                Permissions = [], ViewportSize = new() { Width = 1024, Height = 768 },
            }))
            {
                if (request.Origin == null)
                {
                    var probe = await context.NewPageAsync();
                    if (probe.Url != "about:blank" || !await probe.EvaluateAsync<bool>("() => document.readyState === 'complete'"))
                        throw new InvalidDataException();
                    state = "ready";
                }
                else
                {
                    state = "unavailable";
                    exercise = new BrowserExercise(context, request);
                    // A refused action can interrupt navigation. Record that separately
                    // from whether disposing the page, context and browser succeeds.
                    try { state = await exercise.RunAsync(); }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { state = "unavailable"; }
                    await exercise.ClosePageAsync();
                }
            }
        }
        closed = true;
    }
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
        if (state is "ready" or "complete") state = "unavailable";
    }
    if (exercise?.Blocked == true) state = "blocked";
    return new(request.Protocol, request.Invocation, request.Nonce, state, version, build, closed,
        exercise?.Completed ?? 0, state == "complete" ? exercise!.Counts.ToArray() : [],
        state == "complete" ? exercise!.Screenshot : null);
}
