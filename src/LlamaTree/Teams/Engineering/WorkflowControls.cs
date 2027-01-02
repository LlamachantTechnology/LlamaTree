using System.Text.Json;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering;

internal sealed record WorkflowChoice(long Revision = 0, bool PullRequests = false, bool Applications = false);

// Local opt-ins are separate from both the preview preferences and repository contents.
// The caller must recheck the project and trust before accepting an edit or starting work.
internal sealed class WorkflowOptions(EngineeringStore store, string repo)
{
    private readonly JournalFiles files = new();
    private readonly string path = Path.Combine(store.DataFolder, "workflow-options",
        EngineeringApplications.Digest(Path.TrimEndingDirectorySeparator(Path.GetFullPath(repo))) + ".json");

    public WorkflowChoice Get()
    {
        if (!EngineeringFeature.Enabled(store.DataFolder) || files.Read(path) is not { } bytes) return new();
        try
        {
            if (JsonSerializer.Deserialize<WorkflowChoice>(bytes) is { Revision: > 0 } kept) return kept;
        }
        catch (JsonException) { }
        throw new ArgumentException("Project choices are unreadable. Check the saved settings.");
    }

    public WorkflowChoice Set(WorkflowChoice before, bool pullRequests, bool applications)
    {
        if (!EngineeringFeature.Enabled(store.DataFolder)) throw new ArgumentException("Engineering Runs preview is off.");
        files.MakeFolder(Path.GetDirectoryName(path)!);
        using var turn = files.Lock(path + ".lock") ?? throw new ArgumentException("Another window is saving project choices.");
        if (Get() != before) throw new ArgumentException("Project choices changed. Read them again.");
        var next = new WorkflowChoice(checked(before.Revision + 1), pullRequests, applications);
        var temp = path + ".new";
        files.Write(temp, JsonSerializer.SerializeToUtf8Bytes(next));
        files.Replace(temp, path, null);
        return next;
    }
}

// A confirmation names host-kept data, never a command, grant or destination supplied by the web view.
internal sealed class WorkflowPreviews(TimeProvider clock)
{
    private sealed record Pending(string Session, string Run, string Repository, int Version, string Kind, string Shown, object Value, long At);
    private readonly Dictionary<string, Pending> issued = new();

    public string Keep(EngineeringRun run, string kind, string shown, object value)
    {
        lock (issued)
        {
            while (issued.Count >= 32) issued.Remove(issued.First().Key);
            string id = Guid.NewGuid().ToString("N");
            issued[id] = new(run.LeadSessionId, run.RunId, run.RepoIdentity, run.Version, kind, shown, value, clock.GetTimestamp());
            return id;
        }
    }

    public T Take<T>(EngineeringRun run, string kind, string id, string shown)
    {
        lock (issued)
        {
            if (!issued.Remove(id, out var p) || p.Kind != kind || p.Shown != shown || p.Session != run.LeadSessionId ||
                p.Run != run.RunId || p.Repository != run.RepoIdentity || p.Version != run.Version || clock.GetElapsedTime(p.At) >= EngineeringJournal.PersonActFor ||
                p.Value is not T value) throw new ArgumentException("This preview changed, expired or was already used. Review it again.");
            return value;
        }
    }
}

internal static class WorkflowRequests
{
    public static string Field(JsonElement msg, string name, int max = 256)
    {
        if (msg.ValueKind == JsonValueKind.Object && msg.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } s && s.Length <= max)
            return s;
        throw new ArgumentException($"Check the {name} field.");
    }

    public static bool Flag(JsonElement msg, string name) =>
        msg.TryGetProperty(name, out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? flag.GetBoolean() : throw new ArgumentException($"Choose {name} explicitly.");

    public static void Validate(JsonElement msg, EngineeringRun run, bool local, bool trusted)
    {
        if (!local || !trusted || msg.ValueKind != JsonValueKind.Object || msg.GetRawText().Length > 128 * 1024 ||
            msg.EnumerateObject().GroupBy(p => p.Name).Any(g => g.Count() > 1) || Field(msg, "actor") != "person" ||
            Field(msg, "id") != run.LeadSessionId || Field(msg, "run") != run.RunId ||
            !msg.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out int v) || v != run.Version)
            throw new ArgumentException("Reopen this trusted local project and review the current run.");
    }
}

internal sealed record WorkflowPreview(string Id, string Action, JsonElement Shown);

internal sealed class WorkflowActions(string dataFolder, WorkflowPreviews previews)
{
    private static string Fingerprint(JsonElement shown)
    {
        if (shown.ValueKind != JsonValueKind.Object || shown.GetRawText().Length > 100_000)
            throw new ArgumentException("The complete preview does not fit. Keep the change locally.");
        return EngineeringApplications.Digest(shown);
    }

    private void Enabled()
    {
        if (!EngineeringFeature.Enabled(dataFolder)) throw new ArgumentException("Engineering Runs preview is off.");
    }

    public WorkflowPreview Show(EngineeringRun run, string action, object preview, object saved)
    {
        Enabled();
        var shown = JsonSerializer.SerializeToElement(preview, JsonSerializerOptions.Web);
        return new(previews.Keep(run, action, Fingerprint(shown), saved), action, shown);
    }

    public T Confirm<T>(EngineeringRun run, JsonElement message)
    {
        Enabled();
        // The host already checked the actual local session and project, independently of this message.
        WorkflowRequests.Validate(message, run, local: true, trusted: true);
        if (!message.TryGetProperty("shown", out var shown)) throw new ArgumentException("The preview is missing.");
        return previews.Take<T>(run, WorkflowRequests.Field(message, "action"), WorkflowRequests.Field(message, "preview"), Fingerprint(shown));
    }
}
