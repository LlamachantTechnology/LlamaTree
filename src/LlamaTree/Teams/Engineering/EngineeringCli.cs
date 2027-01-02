using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// What of engineering runs can be asked for from a command line, without a window and without a session: a demonstration
/// played, a record replayed, and a copy of a record made to share. Each prints what it did in words, and ends with a number a script
/// can read. All of it is part of the preview: with that off for the profile, each says so and does nothing.
/// </summary>
internal static class EngineeringCli
{
    public const string Replay = "--engineering-replay", Share = "--engineering-share", Demo = "--engineering-demo", Drivers = "--engineering-drivers";

    /// <summary>How each ends: as asked; with a difference or less than a full comparison; unable to (what was asked for is missing or wrong); or refused because the preview is off.</summary>
    public const int Done = 0, Differs = 1, Cannot = 2, Off = 3;

    public const string OffText = "Engineering runs are a preview that's off for this profile. To turn it on, put a file named engineering.json holding { \"preview\": true } in LlamaTree's data folder";

    public static bool Is(string[] args) => args.Length > 0 && args[0] is Replay or Share or Demo or Drivers;

    public const string Usage = """
        LlamaTree --engineering-drivers
            Lists the application drivers built into this installation. Starts no application or check.
        LlamaTree --engineering-demo [--dotnet] [--keep]
            Plays a demonstration of an engineering run with scripted sessions and real Git, in a repository made for
            it under the temporary folder, and deletes it afterwards (--keep: leaves it to look at). No AI is started.
            Its project's test is a script, and its repair ends checked and reviewed, not verified. --dotnet: the same
            story of a real .NET project, which reaches verified; needs the .NET SDK, and runs dotnet restore, which
            may download test packages unless they are cached.
        LlamaTree --engineering-replay <record.json> --repo <folder> [--run]
            Says what replaying a run's record needs and would run; with --run, runs the record's commands on the
            record's commit in a new copy and compares what they come to with the record. Lands nothing.
        LlamaTree --engineering-share <record.json>
            Writes record.shared.json and record.shared.md beside a record, with what looks like a secret and this
            computer's details taken out. Sends nothing anywhere.
        """;

    /// <param name="dataFolder">The profile's data folder: where its preview switch is read.</param>
    public static async Task<int> RunAsync(string[] args, string dataFolder, TextWriter output, CancellationToken ct = default)
    {
        if (!EngineeringFeature.Enabled(dataFolder))
        {
            output.WriteLine($"{OffText} ({dataFolder}).");
            return Off;
        }
        string? Value(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
        switch (args)
        {
            case [Drivers]:
                var browser = await AppBrowserPackage.ProbeAsync(ct);
                output.WriteLine($"HTTP v{AppHttpDriver.Version} installed. Running it requires a trusted local profile and launch approval.");
                output.WriteLine(browser.Installed
                    ? $"Browser v{AppBrowserDriver.Version} installed. Playwright {BrowserRequest.Playwright}, Chromium {browser.Engine}, build {browser.Build}. Requires a trusted local profile and launch approval."
                    : $"Browser unavailable. {browser.Why}");
                var desktop = await AppDesktopPackage.ProbeAsync(ct);
                output.WriteLine(desktop.Installed
                    ? $"Native desktop v{AppDesktopDriver.Version} installed. Windows UI Automation, build {desktop.Build}. Requires a desktop-session lease and approved launch."
                    : $"Native desktop unavailable. {desktop.Why}");
                return Done;
            case [Replay, { Length: > 0 } record, ..] when !record.StartsWith("--", StringComparison.Ordinal) && Value("--repo") is { Length: > 0 } repo:
            {
                var report = await EngineeringReplay.ReplayAsync(record, repo, args.Contains("--run"), ct);
                output.Write(EngineeringReplay.Text(report));
                return report["state"]!.GetValue<string>() switch { EngineeringReplay.Preview or EngineeringReplay.Matched => Done, EngineeringReplay.Blocked => Cannot, _ => Differs };
            }
            case [Demo, .. var options] when options.All(o => o is "--keep" or "--dotnet") && options.Distinct().Count() == options.Length:
            {
                var dotnet = options.Contains("--dotnet");
                output.Write(EngineeringDemo.Opening(dotnet));
                var told = await EngineeringDemo.RunAsync(keep: options.Contains("--keep"), say: output.Write, ct, dotnet: dotnet);
                output.Write(EngineeringDemo.Closing(told));
                return told.Ok ? Done : told.Problem != null ? Cannot : Differs;
            }
            case [Share, { Length: > 0 } record]:
                return Shared(record, output);
            default:
                output.WriteLine(Usage);
                return Cannot;
        }
    }

    /// <summary>A copy to share of the record at <paramref name="path"/>, written beside it; the record itself is left as it is.</summary>
    private static int Shared(string path, TextWriter output)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject record || record["format"] == null || record["run"] == null)
            {
                output.WriteLine("That file isn't a run's record (record.json).");
                return Cannot;
            }
            if (record["shared"] is JsonValue already && already.TryGetValue<bool>(out var was) && was)
            {
                output.WriteLine("That file is already a copy made to share.");
                return Cannot;
            }
            var shared = RecordRedaction.Shared(record);
            var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var (json, text) = (Path.Combine(folder, "record.shared.json"), Path.Combine(folder, "record.shared.md"));
            File.WriteAllText(json, shared.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.WriteAllText(text, EngineeringRecord.Text(shared));
            output.WriteLine($"Written: {json}");
            output.WriteLine($"Written: {text}");
            output.WriteLine(shared["redacted"]?["text"]?.GetValue<string>());
            output.WriteLine("The record itself is as it was. Nothing was sent anywhere: read the copy before you give it to anyone, since what looks like a secret is found by rule and a rule can miss one.");
            return Done;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            output.WriteLine("The copy couldn't be written: " + ex.Message);
            return Cannot;
        }
    }
}
