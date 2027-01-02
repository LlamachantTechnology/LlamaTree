using System.Text.Json;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// Whether engineering runs are on for a profile, and which sessions are spoken for. They're a preview, off unless the
/// profile's data folder says otherwise, and with them off everything else (workflows, their tools, saved teams) is
/// exactly as it was. A session works in one team at a time, of either kind: it can't lead a run while it leads or
/// takes part in a workflow, nor the other way round.
/// </summary>
internal static class EngineeringFeature
{
    /// <summary>The file in the profile's data folder that turns the preview on: { "preview": true }.</summary>
    public const string FileName = "engineering.json";

    /// <summary>On only when <paramref name="dataFolder"/> has the file and it says so; anything else (no file, one that can't be read) is off.</summary>
    public static bool Enabled(string dataFolder)
    {
        try
        {
            var path = Path.Combine(dataFolder, FileName);
            if (!File.Exists(path)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("preview", out var on) && on.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    /// <summary>How many sessions this profile's runs may have at work between them, unless the file says otherwise ("maxSessions").</summary>
    public const int DefaultMaxSessions = 4, MostSessions = 16;

    /// <summary>The sessions all of a profile's runs may have at work at once: "maxSessions" in the file, between 1 and <see cref="MostSessions"/>, else <see cref="DefaultMaxSessions"/>.</summary>
    public static int MaxSessions(string dataFolder)
    {
        try
        {
            var path = Path.Combine(dataFolder, FileName);
            if (!File.Exists(path)) return DefaultMaxSessions;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("maxSessions", out var n) && n.TryGetInt32(out var max)
                ? Math.Clamp(max, 1, MostSessions) : DefaultMaxSessions;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return DefaultMaxSessions;
        }
    }

    /// <summary>A run that still has a claim on its sessions: not stopped, and not over.</summary>
    public static bool Live(EngineeringRun run) => !RunStatus.Over(EngineeringScheduler.Status(run));

    /// <summary>The live run <paramref name="session"/> leads or works in, or null.</summary>
    public static EngineeringRun? RunOf(string session, IEnumerable<EngineeringRun> runs) =>
        runs.FirstOrDefault(r => Live(r) && (r.LeadSessionId == session || r.Workers.Any(w => w.SessionId == session)))
        // A run that is over still has whoever is reviewing what would land for it: that session is in it until its review is in or taken back.
        ?? runs.FirstOrDefault(r => r.Phase == RunPhase.Active && r.Tasks.Any(t => t.Kind == TaskKind.CombinedReview && r.Attempt(t.CurrentAttemptId) is { } a && AttemptStatus.Active(a.Status) && a.SessionId == session));

    /// <summary>
    /// The runs <paramref name="session"/> led that are over (stopped ones too), the latest first: what it may still
    /// read, and nothing more. A run's workers aren't in this: being over, it has no claim on them, and they none on it.
    /// </summary>
    public static IReadOnlyList<EngineeringRun> LedAndOver(string session, IEnumerable<EngineeringRun> runs) =>
        [.. runs.Where(r => r.LeadSessionId == session && !Live(r)).OrderByDescending(r => r.StartedAt ?? DateTime.MinValue).ThenByDescending(r => r.EndedAt ?? DateTime.MinValue)];

    /// <summary>Why <paramref name="session"/> can't lead a new run now, in words for the person; null when it can.</summary>
    public static string? WhyNotLead(string session, TeamStore teams, IEnumerable<EngineeringRun> runs)
    {
        if (teams.IsLead(session)) return "This session is running a workflow. End that workflow first (its menu › Workflow › End this workflow).";
        if (teams.OfCollaborator(session) is { } part) return $"This session is a collaborator in another session's workflow ({part.Member.Role}). Start the run in a session of your own.";
        if (RunOf(session, runs) is { } run)
            return run.LeadSessionId == session ? "This session is leading an engineering run already. Stop that run first." : "This session is working in another session's engineering run.";
        return null;
    }

    /// <summary>Why <paramref name="session"/> can't start a workflow now; null when no engineering run has it.</summary>
    public static string? WhyNotWorkflow(string session, IEnumerable<EngineeringRun> runs) =>
        RunOf(session, runs) is not { } run ? null
        : run.LeadSessionId == session ? "This session is leading an engineering run. Stop that run before starting a workflow."
        : "This session is working in another session's engineering run.";
}
