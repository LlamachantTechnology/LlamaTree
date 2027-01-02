using System.Security.Cryptography;
using System.Text.Json;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

internal sealed record AppDesktopStatus(string? Build, string? Why)
{
    public bool Installed => Why == null && Canonical.IsDigest(Build);

    public bool Supports(AppPinned pin) => Installed && pin.Spec is { Driver: AppDriverName.Desktop,
        Kind: AppKind.Desktop, DriverVersion: AppDesktopDriver.Version } &&
        pin.Profile.Kind == AppKind.Desktop && pin.Driver is { Id: AppDriverName.Desktop,
            Kind: AppKind.Desktop, Version: AppDesktopDriver.Version } && pin.Driver.Build == Build &&
        pin.Driver.Cleanup.Contains(AppCleanupDuty.CloseWindow) && pin.Spec.Resources.Contains(AppPrivateDesktop.Lease) &&
        pin.Profile.Launch.Executable.StartsWith("{copy}/", StringComparison.Ordinal) &&
        pin.Profile.Launch.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
}

internal static class AppDesktopPackage
{
    public const string Missing = "Install the Windows UI Automation helper. An unlocked interactive Windows session with a disposable desktop is required.";
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "drivers", "desktop");
    private static readonly string Program = Path.Combine(Folder, "LlamaTree.Desktop.exe");
    private static bool Present => OperatingSystem.IsWindows() && File.Exists(Program) &&
        File.Exists(Path.Combine(Folder, "LlamaTree.Desktop.dll"));

    public static AppDesktopStatus Status(DesktopRequest request, DesktopReply? reply) =>
        request.Target?.Desktop == request.Desktop && request.RequiredBuild == null && request.Steps.Length == 0 &&
        request.Invocation == "probe" && DesktopRequest.PrivateName(request.Desktop) &&
        reply is { State: "ready", Steps: 0, Reads.Length: 0 } && reply.Matches(request) &&
        Canonical.IsDigest(reply.Build) ? new(reply.Build, null) :
            new(null, "Could not verify Windows Desktop runtime, unlocked interactive session and UI Automation control patterns. " +
                (reply?.State switch
                {
                    "ambiguous" => "The control or item was ambiguous.",
                    "dialog" => "The probe had an extra visible window.",
                    "ready" => "The probe identity or build changed.",
                    "unsupported" => "A required pattern was not available.",
                    "wrongWindow" => "Could not bind a non-elevated fixture window.",
                    "locked" => "The input desktop is not available.",
                    "timeout" => "The fixture did not become ready in time.",
                    "detached" => "The fixture control was detached.",
                    "focus" => "The window lost focus.",
                    "unavailable" => "The helper could not access the private desktop or UI Automation.",
                    null => "The helper returned no complete response.",
                    _ => "The fixture response did not match.",
                }));

    public static async Task<AppDesktopStatus> ProbeAsync(CancellationToken ct = default)
    {
        if (!Present) return new(null, Missing);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        DirectoryInfo? folder = null;
        AppDesktopStatus status;
        var clean = true;
        try
        {
            using var lease = await CheckLeases.AcquireAsync([AppPrivateDesktop.Lease], timeout.Token).ConfigureAwait(false);
            using var desktop = AppPrivateDesktop.Create();
            if (desktop == null) return new(null, Missing);
            folder = Directory.CreateTempSubdirectory("lt-desktop-probe-");
            var root = folder.FullName;
            var environment = AppSessionEnvironment.For(AppSessionRole.Driver, new(root, root, root, root, root, root, root));
            using var file = File.OpenRead(Program);
            var digest = "sha256:" + Convert.ToHexStringLower(await SHA256.HashDataAsync(file, timeout.Token).ConfigureAwait(false));
            using var fixture = AppSessionProcess.Start(new(Program, ["--fixture", desktop.Name], digest), root, environment,
                100, 100, out _, out _, desktop: desktop);
            if (fixture == null) return new(null, Missing);
            try
            {
                var request = DesktopRequest.Probe(new(desktop.Name, fixture.Pid, fixture.StartedAt.Ticks, fixture.Executable, digest));
                var bound = new AppBound(null, request.Invocation, fixture.Pid, fixture.StartedAt, root, environment,
                    fixture.Owns, _ => { }) { StopWithin = TimeSpan.FromSeconds(5), Desktop = request.Target };
                status = Status(request, await InvokeAsync(request, bound, timeout.Token).ConfigureAwait(false));
                if (fixture.Look() == null || !fixture.Owns(fixture.Pid)) status = new(null, "The probe window ended before verification.");
            }
            finally
            {
                clean = await fixture.StopAsync(TimeSpan.Zero, TimeSpan.FromSeconds(5)).ConfigureAwait(false) == AppCleanup.Complete;
            }
            clean &= desktop.Close();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { status = new(null, "Desktop busy or probe timed out."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            status = new(null, Missing);
        }
        finally
        {
            // On Windows the host may still be releasing its working directory after job exit.
            if (folder != null)
            {
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                while (true)
                {
                    try { Directory.Delete(folder.FullName, recursive: true); break; }
                    catch (DirectoryNotFoundException) { break; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        if (elapsed.Elapsed >= TimeSpan.FromSeconds(4)) { clean = false; break; }
                        await Task.Delay(60, CancellationToken.None).ConfigureAwait(false);
                    }
                }
            }
        }
        return clean ? status : new(null, "The desktop probe could not confirm cleanup. " + status.Why);
    }

    public static async Task<DesktopReply?> InvokeAsync(DesktopRequest request, AppBound bound, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Present || !AppPrivateDesktop.Interactive()) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(request.TimeoutSeconds));
        var token = timeout.Token;
        try
        {
            using var file = File.OpenRead(Program);
            var digest = "sha256:" + Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
            using var child = AppSessionProcess.Start(new(Program, [], digest), bound.DriverFolder, bound.Environment,
                2 * 1024 * 1024, 1, out _, out _);
            if (child == null) return null;
            string cleanup;
            try
            {
                await child.SendAsync(JsonSerializer.SerializeToUtf8Bytes(request, DesktopRequest.Wire), token).ConfigureAwait(false);
                await child.Exited.WaitAsync(token).ConfigureAwait(false);
                await child.Drained.WaitAsync(token).ConfigureAwait(false);
            }
            finally
            {
                cleanup = await child.StopAsync(TimeSpan.Zero, bound.StopWithin / 2).ConfigureAwait(false);
            }
            return cleanup == AppCleanup.Complete && child.ExitCode == 0 && child.Output.Dropped == 0 &&
                AppPrivateDesktop.Interactive() ? DesktopReply.Read(child.Output.ToString()) : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or JsonException) { return null; }
    }
}
