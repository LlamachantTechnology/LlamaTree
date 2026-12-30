using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>How far a session had got when its record was last written.</summary>
internal static class AppSessionRecorded
{
    /// <summary>Its folder is made and nothing of the application was started.</summary>
    public const string Prepared = "prepared";
    /// <summary>The application was about to be started: whether it was isn't known from the record alone.</summary>
    public const string Launching = "launching";
    /// <summary>The application was started, and the record says which process it was.</summary>
    public const string Running = "running";

    public static readonly IReadOnlyList<string> All = [Prepared, Launching, Running];
}

/// <summary>
/// What is kept of a session while it lives, for the next start of LlamaTree to go by should this one end without
/// putting the session away: which go it was, where its folder is, which LlamaTree had it, and which process the
/// application was. A process is kept by its number, the moment it was started and the program it ran, all three:
/// the number alone is given out again by the system and names nothing (<see cref="AppProcessIdentity"/>).
/// </summary>
/// <param name="Reservation">The journal's reservation the go was started under; null when it had none.</param>
/// <param name="HostPid">The LlamaTree that had it, with <paramref name="HostStarted"/> when that was started (ticks, UTC).</param>
/// <param name="Pid">The application's process, with <paramref name="Started"/> (ticks, UTC) and <paramref name="Executable"/>; null until it was started.</param>
/// <param name="Group">An <see cref="AppProcessGroup"/>; null until it was started.</param>
/// <param name="Resources">The named things it held to itself.</param>
internal sealed record AppSessionRecord(string SessionId, string InvocationId, string? Reservation, string Root, string State, int HostPid, long HostStarted,
    int? Pid, long? Started, string? Executable, string? Group, int? Port, IReadOnlyList<string> Resources, DateTime At)
{
    public const int Schema = 1;

    public string ToText() => new JsonObject
    {
        ["schema"] = Schema, ["session"] = SessionId, ["invocation"] = InvocationId, ["reservation"] = Reservation, ["root"] = Root, ["state"] = State,
        ["hostPid"] = HostPid, ["hostStarted"] = HostStarted, ["pid"] = Pid, ["started"] = Started, ["executable"] = Executable, ["group"] = Group, ["port"] = Port,
        ["resources"] = new JsonArray([.. Resources.Select(r => (JsonNode?)r)]), ["at"] = At.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
    }.ToJsonString();

    /// <summary>The record written as <paramref name="text"/>; null when it isn't one, whole.</summary>
    public static AppSessionRecord? Read(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var o = doc.RootElement;
            if (o.ValueKind != JsonValueKind.Object || o.GetProperty("schema").GetInt32() != Schema) return null;
            string? Text(string name) => o.GetProperty(name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
            int? Int(string name) => o.GetProperty(name) is { ValueKind: JsonValueKind.Number } v ? v.GetInt32() : null;
            long? Long(string name) => o.GetProperty(name) is { ValueKind: JsonValueKind.Number } v ? v.GetInt64() : null;
            var record = new AppSessionRecord(Text("session")!, Text("invocation")!, Text("reservation"), Text("root")!, Text("state")!, Int("hostPid")!.Value, Long("hostStarted")!.Value,
                Int("pid"), Long("started"), Text("executable"), Text("group"), Int("port"), [.. o.GetProperty("resources").EnumerateArray().Select(r => r.GetString()!)],
                DateTime.Parse(Text("at")!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
            return record.SessionId is { Length: > 0 } && record.Root is { Length: > 0 } && AppSessionRecorded.All.Contains(record.State) && record.Pid == null == (record.Started == null) ? record : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or NullReferenceException or ArgumentException) { return null; }
    }
}

/// <summary>
/// Something set aside because whether it was put away isn't known: a named resource a session held, or the session
/// itself. Nothing that names it is started again until a person says it may be (<see cref="AppSessionStore.Release"/>).
/// </summary>
/// <param name="Resource">The resource's name as it is compared (<see cref="CheckLeases.KeyOf"/>), or "session:" and the session's id.</param>
internal sealed record AppQuarantine(string Resource, string SessionId, string Why, DateTime At);

/// <summary>
/// Where the host keeps its sessions: each session's folder, the record of each beside it, and what is set aside.
/// One folder of the host's own, outside every checkout. Every file is written whole under another name and moved
/// into place.
/// </summary>
internal sealed class AppSessionStore(string folder, string hostFolder)
{
    /// <summary>The folder, by its real path: what a session's own folder is made under, and what its processes name their files by.</summary>
    public string Folder { get; } = Path.GetFullPath(OriginPaths.Real(folder));

    /// <summary>Where the host keeps what it goes by itself.</summary>
    public string Host { get; } = Path.GetFullPath(hostFolder);

    private string Aside => Path.Combine(Folder, "quarantine");

    public string RootOf(string sessionId) => Path.Combine(Folder, sessionId);
    public string RecordOf(string sessionId) => Path.Combine(Folder, sessionId + ".json");

    private static void WriteWhole(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var next = path + ".new";
        File.WriteAllText(next, text, new UTF8Encoding(false));
        File.Move(next, path, overwrite: true);
    }

    public void Write(AppSessionRecord record) => WriteWhole(RecordOf(record.SessionId), record.ToText());

    public void Forget(string sessionId)
    {
        try { File.Delete(RecordOf(sessionId)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Every record there is, with the session's id its file is named for; a record that can't be read is given as null, and is never taken for no record.</summary>
    public IReadOnlyList<(string SessionId, AppSessionRecord? Record)> Records()
    {
        if (!Directory.Exists(Folder)) return [];
        var all = new List<(string, AppSessionRecord?)>();
        foreach (var file in Directory.EnumerateFiles(Folder, "s-*.json").Order(StringComparer.Ordinal))
        {
            AppSessionRecord? record = null;
            try { record = AppSessionRecord.Read(File.ReadAllText(file)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var id = Path.GetFileNameWithoutExtension(file);
            all.Add((id, record?.SessionId == id ? record : null));
        }
        return all;
    }

    private string AsideOf(string resource) => Path.Combine(Aside, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(resource)))[..24] + ".json");

    /// <summary>Sets <paramref name="resource"/> aside, saying why. One already set aside stays as it was first set aside.</summary>
    public void Quarantine(string resource, string sessionId, string why)
    {
        var path = AsideOf(resource);
        if (File.Exists(path)) return;
        WriteWhole(path, new JsonObject { ["resource"] = resource, ["session"] = sessionId, ["why"] = why, ["at"] = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture) }.ToJsonString());
    }

    /// <summary>Everything set aside. A file there that can't be read stands for something set aside all the same, under its file's name.</summary>
    public IReadOnlyList<AppQuarantine> Quarantined()
    {
        if (!Directory.Exists(Aside)) return [];
        var all = new List<AppQuarantine>();
        foreach (var file in Directory.EnumerateFiles(Aside, "*.json").Order(StringComparer.Ordinal))
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var o = doc.RootElement;
                all.Add(new AppQuarantine(o.GetProperty("resource").GetString()!, o.GetProperty("session").GetString()!, o.GetProperty("why").GetString()!, o.GetProperty("at").GetDateTime()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                all.Add(new AppQuarantine("unreadable:" + Path.GetFileNameWithoutExtension(file), "", "What was set aside here can't be read.", DateTime.MinValue));
            }
        return all;
    }

    /// <summary>
    /// A person's word that <paramref name="resource"/> may be used again: they looked, and nothing of the session
    /// that held it is left. False when it wasn't set aside. Nothing in LlamaTree calls this by itself.
    /// </summary>
    public bool Release(string resource)
    {
        var path = AsideOf(resource);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }
}
