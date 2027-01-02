using System.Security.Cryptography;
using System.Text.Json;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

internal sealed record AppBrowserStatus(string? Build, string? Engine, string? Why)
{
    public bool Installed => Why == null && Canonical.IsDigest(Build) && Version.TryParse(Engine, out var version)
        && version.Major > 0 && version.Revision >= 0;

    public bool Supports(AppPinned pin) => Installed && pin.Spec is { Driver: AppDriverName.Browser,
        Kind: AppKind.Browser, DriverVersion: AppBrowserDriver.Version } &&
        pin.Profile.Kind == AppKind.Browser && pin.Driver is { Id: AppDriverName.Browser, Kind: AppKind.Browser,
            Version: AppBrowserDriver.Version } && pin.Driver.Build == Build &&
        pin.Driver.Cleanup.Contains(AppCleanupDuty.CloseBrowserContext);
}

/// <summary>The adapter is installed beside LlamaTree by the operator. Nothing in a repository,
/// scenario, recorded result or web message chooses a program, browser or profile.</summary>
internal static class AppBrowserPackage
{
    private const string Missing = "Provision the separate Playwright driver and its matching Chromium build.";
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "drivers", "browser");
    private static readonly string Program = Path.Combine(Folder, OperatingSystem.IsWindows() ? "LlamaTree.Browser.exe" : "LlamaTree.Browser");
    private static readonly string Browsers = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LlamaTree", "Browsers");

    internal static bool Present(string program, string browsers)
    {
        if (!File.Exists(program) || !Path.IsPathFullyQualified(browsers) || !Directory.Exists(browsers)) return false;
        var home = Path.GetDirectoryName(program)!;
        return File.Exists(Path.Combine(home, "LlamaTree.Browser.dll")) &&
            File.Exists(Path.Combine(home, "Microsoft.Playwright.dll")) &&
            File.Exists(Path.Combine(home, ".playwright", "package", "browsers.json"));
    }

    public static AppBrowserStatus Status(BrowserRequest request, BrowserReply? reply)
    {
        if (request.Origin == null && reply is { State: "ready", Steps: 0, Counts.Length: 0, MaskedPng: null } &&
            reply.Matches(request) && new AppBrowserStatus(reply.Build, reply.Engine, null) is { Installed: true } ok)
            return ok;
        return new(null, null, reply?.State == "noSandbox"
            ? "Playwright could not start Chromium with the sandbox enabled."
            : "Playwright could not verify the matching Chromium build, launch and sandbox. Check the installation and OS dependencies.");
    }

    public static async Task<AppBrowserStatus> ProbeAsync(CancellationToken ct = default)
    {
        if (!Present(Program, Browsers)) return new(null, null, Missing);
        DirectoryInfo? folder = null;
        AppBrowserStatus result;
        try
        {
            folder = Directory.CreateTempSubdirectory("lt-browser-probe-");
            var root = folder.FullName;
            var environment = AppSessionEnvironment.For(AppSessionRole.Driver, new(root, root, root, root, root, root, root));
            var probe = BrowserRequest.Probe();
            result = Status(probe, await InvokeAsync(probe, new AppBound(null, probe.Invocation, null, null,
                root, environment, _ => false, _ => { }) { StopWithin = TimeSpan.FromSeconds(5) }, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            result = new(null, null, Missing);
        }
        finally
        {
            try { folder?.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { folder = null; }
        }
        return folder == null ? new(null, null, "The Playwright Chromium probe could not prepare or clean up its private profile.") : result;
    }

    public static async Task<BrowserReply?> InvokeAsync(BrowserRequest request, AppBound bound, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Present(Program, Browsers)) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(request.TimeoutSeconds));
        var token = timeout.Token;
        try
        {
            var environment = new Dictionary<string, string>(bound.Environment)
            {
                ["PLAYWRIGHT_BROWSERS_PATH"] = Browsers, ["PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD"] = "1",
            };
            using var file = File.OpenRead(Program);
            var digest = "sha256:" + Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
            using var child = AppSessionProcess.Start(new(Program, [], digest), bound.DriverFolder, environment,
                request.Capture ? 4 * 1024 * 1024 : 1024 * 1024, 1, out _, out _);
            if (child == null) return null;
            string cleanup;
            try
            {
                await child.SendAsync(JsonSerializer.SerializeToUtf8Bytes(request, BrowserRequest.Wire), token).ConfigureAwait(false);
                await child.Exited.WaitAsync(token).ConfigureAwait(false);
                await child.Drained.WaitAsync(token).ConfigureAwait(false);
            }
            finally
            {
                cleanup = await child.StopAsync(TimeSpan.Zero, bound.StopWithin / 2).ConfigureAwait(false);
            }
            return cleanup == AppCleanup.Complete && child.ExitCode == 0 && child.Output.Dropped == 0
                ? BrowserReply.Read(child.Output.ToString()) : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or JsonException) { return null; }
    }
}
