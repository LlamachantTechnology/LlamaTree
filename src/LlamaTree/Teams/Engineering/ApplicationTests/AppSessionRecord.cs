using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Journal;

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
/// <remarks>
/// A record is something a later LlamaTree acts on, so it is kept where the build and the application are never
/// sent (<see cref="AppSessionStore.Host"/>) and carries a check value made with a key only the host's own folder
/// holds (<see cref="AppSessionStore.Write"/>). One without a valid check value is acted on in nothing. Neither is a
/// wall: the work under test runs as the person and can read that key if it goes looking, which is why what a
/// record says is checked again against what is there before anything is done on it (<see cref="AppSessions.RecoverAsync"/>).
/// </remarks>
/// <param name="Reservation">The journal's reservation the go was started under; null when it had none.</param>
/// <param name="HostPid">The LlamaTree that had it, with <paramref name="HostStarted"/> when that was started (ticks, UTC).</param>
/// <param name="Pid">The application's process, with <paramref name="Started"/> (ticks, UTC) and <paramref name="Executable"/>; null until it was started.</param>
/// <param name="Group">An <see cref="AppProcessGroup"/>; null until it was started.</param>
/// <param name="Resources">The named things it used to itself: those it held, and those its asker held for it.</param>
internal sealed record AppSessionRecord(string SessionId, string InvocationId, string? Reservation, string Root, string State, int HostPid, long HostStarted,
    int? Pid, long? Started, string? Executable, string? Group, int? Port, IReadOnlyList<string> Resources, DateTime At)
{
    public const int Schema = 1;

    private JsonObject ToJson() => new()
    {
        ["schema"] = Schema, ["session"] = SessionId, ["invocation"] = InvocationId, ["reservation"] = Reservation, ["root"] = Root, ["state"] = State,
        ["hostPid"] = HostPid, ["hostStarted"] = HostStarted, ["pid"] = Pid, ["started"] = Started, ["executable"] = Executable, ["group"] = Group, ["port"] = Port,
        ["resources"] = new JsonArray([.. Resources.Select(r => (JsonNode?)r)]), ["at"] = At.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>The record as text, with no check value: what anything but the host would write.</summary>
    public string ToText() => ToJson().ToJsonString();

    /// <summary>The record as the host keeps it: with a check value over every part of it, made with <paramref name="key"/>.</summary>
    public string ToText(byte[] key)
    {
        var o = ToJson();
        o["check"] = AppSessionStore.Check(key, "appSessionRecord", o.ToJsonString());
        return o.ToJsonString();
    }

    /// <summary>The record written as <paramref name="text"/>; null when it isn't one, whole, or when its check value is not the one <paramref name="key"/> makes of the rest of it.</summary>
    public static AppSessionRecord? Read(string text, byte[] key)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject whole || whole["check"] is not JsonValue check || !check.TryGetValue<string>(out var given)) return null;
            whole.Remove("check");
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(AppSessionStore.Check(key, "appSessionRecord", whole.ToJsonString())), Encoding.ASCII.GetBytes(given))) return null;
            return Read(whole.ToJsonString());
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or EncoderFallbackException) { return null; }
    }

    /// <summary>The record written as <paramref name="text"/>, whoever wrote it; null when it isn't one, whole.</summary>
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
            return record.SessionId is { Length: > 0 } && record.InvocationId != null && record.Root is { Length: > 0 } && AppSessionRecorded.All.Contains(record.State) && record.Pid == null == (record.Started == null) ? record : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or NullReferenceException or ArgumentException) { return null; }
    }
}

/// <summary>
/// Something set aside because whether it was put away isn't known: a named resource a session used, or the session
/// itself. Nothing that names it is started again until a person says it may be (<see cref="AppSessionStore.Release"/>).
/// </summary>
/// <param name="Resource">The resource's name as it is compared (<see cref="CheckLeases.KeyOf"/>), "session:" and a session's id, or one of the two that stand for many (<see cref="AppSessionStore.UnreadableRecords"/>, <see cref="AppSessionStore.UnreadableAside"/>).</param>
internal sealed record AppQuarantine(string Resource, string SessionId, string Why, DateTime At);

/// <summary>
/// Where the host keeps its sessions, in two places that are kept apart. <see cref="Folder"/> holds each session's
/// own folder: the copy, the store, everything its build and its application are given and write. <see cref="Host"/>
/// holds what the host itself goes by afterwards (each session's record, what is set aside, and the key records
/// are checked with): it is outside <see cref="Folder"/> and not above it, made for this account alone, and no
/// process a session starts is told of it. Every file is written whole under another name and moved into place.
/// </summary>
/// <remarks>
/// The same account can still write in <see cref="Host"/> if it goes looking: a folder of its own is not a sandbox.
/// So nothing is done on the word of what is found there alone (<see cref="AppSessions.RecoverAsync"/>).
/// </remarks>
internal sealed class AppSessionStore(string folder, string hostFolder)
{
    /// <summary>What stands, set aside, for every record that couldn't be read or wasn't the host's: one thing, however many there are.</summary>
    public const string UnreadableRecords = "sessions:unreadable-records";
    /// <summary>What stands for every file among what is set aside that couldn't be read.</summary>
    public const string UnreadableAside = "sessions:unreadable-set-aside";

    private static readonly JournalFiles Files = new();
    private readonly object gate = new();
    private byte[]? key;

    /// <summary>The folder sessions are made in, by its real path: what a session's own folder is made under, and what its processes name their files by.</summary>
    public string Folder { get; } = Path.GetFullPath(OriginPaths.Real(folder));

    /// <summary>The host's own folder, by its real path: records, what is set aside, and the key.</summary>
    public string Host { get; } = Path.GetFullPath(OriginPaths.Real(hostFolder));

    private string Kept => Path.Combine(Host, "records");
    private string Aside => Path.Combine(Host, "quarantine");

    public string RootOf(string sessionId) => Path.Combine(Folder, sessionId);
    public string RecordOf(string sessionId) => Path.Combine(Kept, sessionId + ".json");

    /// <summary>
    /// Why the two folders can't be used as they are, given the folders the work is done in; null when they can:
    /// each outside every checkout, and the host's own neither inside the sessions folder nor above it.
    /// </summary>
    public string? Misplaced(IEnumerable<string> checkouts)
    {
        checkouts = [.. checkouts];
        if (AppPlaces.Misplaced(Folder, checkouts, "A session's copy and what it builds") is { } sessions) return sessions + " Nothing is built or started in a folder the work is done in.";
        if (AppPlaces.Misplaced(Host, checkouts, "What the host keeps of its sessions") is { } host) return host;
        var (mine, theirs) = (JournalPaths.Final(Host), JournalPaths.Final(Folder));
        if (AppPlaces.Within(mine, theirs)) return $"What the host keeps of its sessions would be in {Host}, which is inside {Folder}, where applications are built and run. It is kept where they are never sent.";
        if (AppPlaces.Within(theirs, mine)) return $"{Folder}, where applications are built and run, is inside {Host}, where the host keeps what it goes by. The two are kept apart.";
        return null;
    }

    /// <summary>A check value over <paramref name="text"/> that only whoever has <paramref name="key"/> can make: HMAC-SHA-256, in hexadecimal, of what kind of thing it is and the text.</summary>
    internal static string Check(byte[] key, string kind, string text) => Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(kind + "\n" + text)));

    /// <summary>
    /// This installation's key: made once, at random, and kept in the host's own folder. It is given to no process
    /// and put in no environment. Throws when the folder can't be made or the key can't be read or written.
    /// </summary>
    internal byte[] Key()
    {
        lock (gate)
        {
            if (key != null) return key;
            Files.MakeFolder(Host);
            var path = Path.Combine(Host, "sessions.key");
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(path) && File.ReadAllBytes(path) is { Length: 32 } kept) return key = kept;
                    if (File.Exists(path)) throw new IOException($"{path} is not this installation's key: it is not 32 bytes. It is not replaced by itself, because everything kept under it would stop counting.");
                    var made = RandomNumberGenerator.GetBytes(32);
                    using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) file.Write(made);
                    return key = made;
                }
                catch (IOException) when (attempt < 5) { Thread.Sleep(20); }   // another window is writing it this moment: read what it wrote
            }
        }
    }

    /// <summary>
    /// The host's count of the goes it has started, one more each time: a later go has a greater number, in this
    /// window, in another window of the same installation and after a restart. Kept in the host's own folder and
    /// read and written with the file held by nobody else. A count that can't be read as a number is begun again
    /// from the clock, which is past any count. Throws when the file can't be had or written.
    /// </summary>
    internal long NextGo()
    {
        lock (gate)
        {
            Files.MakeFolder(Host);
            var path = Path.Combine(Host, "goes.count");
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    var kept = new byte[Math.Min(file.Length, 32)];
                    file.ReadExactly(kept);
                    var next = file.Length == 0 ? 1
                        : long.TryParse(Encoding.ASCII.GetString(kept), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count) && count < long.MaxValue ? count + 1
                        : DateTime.UtcNow.Ticks;
                    file.SetLength(0);
                    file.Write(Encoding.ASCII.GetBytes(next.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    file.Flush(flushToDisk: true);
                    return next;
                }
                catch (IOException) when (attempt < 100) { Thread.Sleep(20); }   // another window is counting this moment
            }
        }
    }

    private static void WriteWhole(string path, string text)
    {
        Files.MakeFolder(Path.GetDirectoryName(path)!);
        var next = path + "." + Guid.NewGuid().ToString("N")[..8] + ".new";
        File.WriteAllText(next, text, new UTF8Encoding(false));
        File.Move(next, path, overwrite: true);
    }

    /// <summary>Keeps <paramref name="record"/>, with the host's check value on it.</summary>
    public void Write(AppSessionRecord record)
    {
        var mine = Key();
        WriteWhole(RecordOf(record.SessionId), record.ToText(mine));
    }

    public void Forget(string sessionId)
    {
        try { File.Delete(RecordOf(sessionId)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Every record there is, with the session's id its file is named for. One that can't be read, that is of
    /// another session than its name says, or whose check value is not the host's is given as null: never taken
    /// for no record, and never for a record.
    /// </summary>
    public IReadOnlyList<(string SessionId, AppSessionRecord? Record)> Records()
    {
        if (!Directory.Exists(Kept)) return [];
        var all = new List<(string, AppSessionRecord?)>();
        byte[]? mine = null;
        try { mine = Key(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        foreach (var file in Directory.EnumerateFiles(Kept, "s-*.json").Order(StringComparer.Ordinal))
        {
            AppSessionRecord? record = null;
            try
            {
                var info = new FileInfo(file);
                if (mine != null && info.Length <= 64 * 1024 && info.LinkTarget == null) record = AppSessionRecord.Read(File.ReadAllText(file), mine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var id = Path.GetFileNameWithoutExtension(file);
            all.Add((id, record?.SessionId == id ? record : null));
        }
        return all;
    }

    private string AsideOf(string resource) => Path.Combine(Aside, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(resource)))[..24] + ".json");

    /// <summary>
    /// Sets <paramref name="resource"/> aside, saying why. One already set aside stays as it was first set aside,
    /// unless <paramref name="again"/>: then what is said of it is brought up to date (for the two that stand for many).
    /// </summary>
    public void Quarantine(string resource, string sessionId, string why, bool again = false)
    {
        var path = AsideOf(resource);
        if (File.Exists(path) && !again) return;
        WriteWhole(path, new JsonObject { ["resource"] = resource, ["session"] = sessionId, ["why"] = why, ["at"] = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture) }.ToJsonString());
    }

    /// <summary>
    /// Everything set aside. Files there that can't be read stand, all together, for one more thing set aside
    /// (<see cref="UnreadableAside"/>): something was, and what it was can't be told.
    /// </summary>
    public IReadOnlyList<AppQuarantine> Quarantined()
    {
        if (!Directory.Exists(Aside)) return [];
        var all = new List<AppQuarantine>();
        var unread = 0;
        foreach (var file in Directory.EnumerateFiles(Aside, "*.json").Order(StringComparer.Ordinal))
            try
            {
                if (new FileInfo(file).Length > 64 * 1024) { unread++; continue; }
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var o = doc.RootElement;
                all.Add(new AppQuarantine(o.GetProperty("resource").GetString()!, o.GetProperty("session").GetString()!, o.GetProperty("why").GetString()!, o.GetProperty("at").GetDateTime()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { unread++; }
        if (unread > 0) all.Add(new AppQuarantine(UnreadableAside, "", $"{unread} file(s) among what is set aside can't be read, so what they set aside can't be told. Look in {Aside}.", DateTime.MinValue));
        return all;
    }

    /// <summary>
    /// A person's word that <paramref name="resource"/> may be used again: they looked, and nothing of the session
    /// that used it is left. False when it wasn't set aside. Nothing in LlamaTree calls this by itself.
    /// </summary>
    public bool Release(string resource)
    {
        var path = AsideOf(resource);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }
}
