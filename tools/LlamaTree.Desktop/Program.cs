using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Desktop;

internal static class Program
{
    private static string Build()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var name in new[] { Environment.ProcessPath!, Assembly.GetExecutingAssembly().Location,
            Path.Combine(AppContext.BaseDirectory, "LlamaTree.Desktop.runtimeconfig.json"),
            Path.Combine(AppContext.BaseDirectory, "LlamaTree.Desktop.deps.json") })
        {
            using var file = File.OpenRead(name);
            hash.AppendData(SHA256.HashData(file));
        }
        return "sha256:" + Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--fixture", var name]) return ProbeWindow.Run(name);
            if (args.Length != 0) return 2;
            var request = JsonSerializer.Deserialize<DesktopRequest>(Console.OpenStandardInput(), DesktopRequest.Wire);
            if (request == null || request.Protocol != DesktopRequest.Version || request.Target is not { } target ||
                request.Desktop != target.Desktop || !DesktopRequest.PrivateName(request.Desktop) ||
                request.TimeoutSeconds is < 1 or > 3600 || request.Steps.Length > 200) return 2;
            var build = Build();
            var probe = request.RequiredBuild == null && request.Invocation == "probe" && request.Steps.Length == 0;
            if (!probe && (request.RequiredBuild != build || request.Steps.Length == 0)) return 2;

            DesktopReply Reply(string state) => new(request.Protocol, request.Invocation, request.Nonce, target, build, state, 0, []);
            var result = Reply("unavailable");
            // No COM apartment, HWND or UIA object on the worker before it joins the private desktop.
            var worker = new Thread(() =>
            {
                try
                {
                    if (!AppPrivateDesktop.Attach(request.Desktop)) return;
                    using var exercise = new WindowExercise(target, request.TimeoutSeconds);
                    if (probe)
                    {
                        exercise.CheckPatterns();
                        result = Reply("ready");
                    }
                    else
                    {
                        var reads = exercise.Run(request.Steps);
                        result = Reply("complete") with { Steps = request.Steps.Length, Reads = reads };
                    }
                }
                catch (DesktopStop stop) { result = Reply(stop.Reason); }
                catch (System.Windows.Automation.ElementNotAvailableException) { result = Reply("detached"); }
                catch (Exception) { result = Reply("unavailable"); }
            }) { IsBackground = true };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            if (!worker.Join(TimeSpan.FromSeconds(request.TimeoutSeconds))) return 3;
            JsonSerializer.Serialize(Console.OpenStandardOutput(), result, DesktopRequest.Wire);
            return 0;
        }
        catch (Exception) { return 2; }
    }
}
