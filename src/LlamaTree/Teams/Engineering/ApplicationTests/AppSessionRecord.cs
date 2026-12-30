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
/// So nothing is done on the word of what is found there alone (<see cref="AppSessions.RecoverAsync"/>). And it
/// can read there: the folder and the key are kept for this account alone, by a list of their own that the host
/// sets and checks (<see cref="AppOwnOnly"/>, <see cref="Key"/>), which keeps other accounts and groups out and
/// does nothing against code that runs as this account, as the build and the application do. Such code can read
/// the key and give a go the host never ran the host's check value. That is a stated limit of a host that runs
/// what it tests as the person: only running it as another account, or keeping the key where this account's
/// processes can't read it, closes it.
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
    /// This installation's key: made once, at random, and kept in the host's own folder for this account alone
    /// (<see cref="AppOwnOnly"/>): the folder and the file each by a list of their own that names nobody else,
    /// wherever the folder lies. It is given to no process and put in no environment. A file that is there already
    /// is the key only when nobody but this account (and the system and its administrators, whom nothing keeps
    /// out) may read it: one that others may read is not taken, is not replaced by itself, and then there is no
    /// key, so nothing is kept and nothing vouched for until a person has looked. The same holds for a file of
    /// the right length that was there before the host ever made one. Throws when the folder can't be made, the
    /// key can't be read or written, or it is not the host's alone (<see cref="IOException"/>, saying which).
    /// </summary>
    /// <remarks>
    /// What this does not keep out: code that runs as the same account. The build and the application run as the
    /// person, are told nothing of this folder, and can still go looking for it and read the key; with it a go
    /// the host never ran can be given the host's check value. Only a host that runs them as another account, or
    /// keeps the key where a process of this account can't read it, closes that. So the check value tells a report
    /// that was passed along and altered from one that wasn't, and what another account on this computer wrote
    /// from what the host wrote; it is not proof against the candidate's own code.
    /// <para>
    /// And what is not looked at: the folder above the host's folder. Whoever may rename or remove things there can put another folder in this one's place; the
    /// host then finds a folder with no key and makes a new one, and everything kept under the old key stops counting (nothing is vouched for that wasn't), or
    /// finds one that is another's or a link and refuses it. The files set aside and the count are not written under a check value either: the same account can
    /// change them, and so can whoever can replace the folder. A folder that is a link, a key that is a link, and a key that has another name somewhere else
    /// (a hard link) are refused as they are found, before anything behind them is looked at or changed.
    /// </para>
    /// </remarks>
    internal byte[] Key()
    {
        lock (gate)
        {
            if (key != null) return key;
            var path = Path.Combine(Host, "sessions.key");
            // The folder, and a key that is there, are looked at before anything is made or changed, and refused as they are when they are anyone else's to use.
            AppOwnOnly.MakeFolder(Host, $"what the host keeps, its key ({path}) first of all");
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        // A key that is a link is some other file's name, and one that has another name somewhere else is in that place too: whoever may use that
                        // place has the key, whatever this name's own list says.
                        if (new FileInfo(path) is { } it && (it.Attributes.HasFlag(FileAttributes.ReparsePoint) || it.LinkTarget != null))
                            throw new KeyRefused($"{path} is not taken for this installation's key: it is a link to a file somewhere else, and who may use that is not something this folder decides. It is not changed or replaced by itself: look at who made it, and move it away; what was kept under it stops counting.");
                        if (AppSessionNative.Names(path) is > 1 and var names)
                            throw new KeyRefused($"{path} is not taken for this installation's key: the file has {names} names, so it is somewhere else as well (a hard link), and whoever may use that place has it too. It is not changed or replaced by itself: look at who made it, and move it away; what was kept under it stops counting.");
                        if (AppOwnOnly.Wider(path) is { } others)
                            throw new KeyRefused($"{path} is not taken for this installation's key: {others}. A key anyone else can read, write or take over vouches for nothing. It is not changed or replaced by itself, because everything kept under it would stop counting and whoever could read it would still have it: look at who made it; if it is yours and nobody else had it, {AppOwnOnly.HowToKeep(path, isFolder: false)}; otherwise move it away, and what was kept under it stops counting.");
                        if (File.ReadAllBytes(path) is { Length: 32 } kept) return key = kept;
                        throw new IOException($"{path} is not this installation's key: it is not 32 bytes. It is not replaced by itself, because everything kept under it would stop counting.");
                    }
                    var made = RandomNumberGenerator.GetBytes(32);
                    AppOwnOnly.WriteNew(path, made);
                    // The count of goes begins with the key: from then on an installation with a key and no count has lost its count.
                    Counted(count => { if (!File.Exists(count)) WriteCount(count, 0); return 0; });
                    return key = made;
                }
                catch (IOException ex) when (ex is not KeyRefused && attempt < 5) { Thread.Sleep(20); }   // another window is writing it this moment: read what it wrote
            }
        }
    }

    /// <summary>The key is there and is not taken: not a moment's trouble with a file, so it is not tried again.</summary>
    private sealed class KeyRefused(string why) : IOException(why);

    /// <summary>Why this installation has no key to go by, in words that name the key; null when it has one (which is then made, if there was none).</summary>
    internal string? NoKey()
    {
        try { Key(); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message.Contains("sessions.key", StringComparison.Ordinal) ? ex.Message : $"This installation's key ({Path.Combine(Host, "sessions.key")}) can't be had: {ex.Message}"; }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> Given = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private string CountFile => Path.Combine(Host, "goes.count");

    /// <summary>Does <paramref name="with"/> the count's file while no other window of the installation has its turn: the turn is a file beside it, held by one at a time.</summary>
    private long Counted(Func<string, long> with)
    {
        AppOwnOnly.MakeFolder(Host, $"what the host keeps (its count of goes, beside its key, {Path.Combine(Host, "sessions.key")})");
        for (var attempt = 0; ; attempt++)
        {
            FileStream turn;
            try { turn = new FileStream(CountFile + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 500) { Thread.Sleep(10); continue; }   // another window is counting this moment
            using (turn) return with(CountFile);
        }
    }

    /// <summary>Writes the count whole under another name, has it on the disk, and moves it into place: at no moment is the count's file there and empty or half written.</summary>
    private static void WriteCount(string path, long count)
    {
        var next = path + "." + Guid.NewGuid().ToString("N")[..8] + ".new";
        try
        {
            using (var file = new FileStream(next, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(Encoding.ASCII.GetBytes(count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                file.Flush(flushToDisk: true);
            }
            File.Move(next, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(next); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Whether this installation has been used before: it has a key, a record, or something set aside.</summary>
    private bool Used()
    {
        if (File.Exists(Path.Combine(Host, "sessions.key"))) return true;
        foreach (var folder in new[] { Kept, Aside })
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) return true;
        return false;
    }

    /// <summary>
    /// The host's count of the goes it has started, one more each time: a later go has a greater number, in this
    /// window, in another window of the same installation and after a restart. Kept in the host's own folder, read
    /// and written by one window at a time, and written whole under another name and moved into place, so a
    /// LlamaTree that ends while counting leaves the count as it was or as it is to be, never empty. It never goes
    /// backwards by itself: a count that can't be read as a number, or that is empty or gone on an installation
    /// that has been used (it has a key, a record or something set aside; the count is made with the key), is
    /// begun again from the clock, which is past any count; only an installation with nothing in it begins at
    /// one. And no window gives a number that is not greater than the last it gave. Throws when the file can't be
    /// had or written.
    /// </summary>
    /// <remarks>
    /// What stays open: a count lost twice, with this computer's clock set back in between past the first loss,
    /// begins again below what was given before, in a LlamaTree started since (one still running remembers).
    /// </remarks>
    internal long NextGo()
    {
        lock (gate)
            return Counted(path =>
            {
                long? kept = null;
                var there = File.Exists(path);
                if (there)
                {
                    var text = new FileInfo(path).Length <= 32 ? File.ReadAllText(path, Encoding.ASCII) : "";
                    if (long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count)) kept = count;
                }
                // The count is at its end. It does not begin again, from the clock or from anything: a number given after this one would be lower than it. The same
                // where this window gave the last number there is and the file has since gone: what was given is not forgotten with the file.
                if (kept == long.MaxValue || Given.TryGetValue(path, out var given) && given == long.MaxValue)
                    throw new IOException($"The host's count of goes ({path}) is at its end and gives no further number, so no go is started. It is not begun again by itself; a person has to look at how it came to be so.");
                var next = kept is { } before ? before + 1 : there || Used() ? DateTime.UtcNow.Ticks : 1;
                if (Given.TryGetValue(path, out var last) && next <= last) next = last + 1;
                WriteCount(path, next);
                Given[path] = next;
                return next;
            });
    }

    private void WriteWhole(string path, string text)
    {
        AppOwnOnly.MakeFolder(Host, $"what the host keeps (beside its key, {Path.Combine(Host, "sessions.key")})");   // this account's alone, by a list of its own; what is made under it takes who may use it from there
        Files.MakeFolder(Path.GetDirectoryName(path)!);
        var next = path + "." + Guid.NewGuid().ToString("N")[..8] + ".new";
        File.WriteAllText(next, text, new UTF8Encoding(false));
        File.Move(next, path, overwrite: true);
    }

    /// <summary>Keeps <paramref name="record"/>, with the host's check value on it.</summary>
    public void Write(AppSessionRecord record)
    {
        var mine = Key();   // which makes the host's folder this account's alone before anything is kept in it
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
        var unread = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Aside, "*.json").Order(StringComparer.Ordinal))
            try
            {
                if (new FileInfo(file).Length > 64 * 1024) { unread.Add(file); continue; }
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var o = doc.RootElement;
                // A file that names nothing where the resource, the session or the reason is to be sets something aside and doesn't say what: it is not nothing.
                if (o.GetProperty("resource").GetString() is not { Length: > 0 } resource || o.GetProperty("session").GetString() is not { } session || o.GetProperty("why").GetString() is not { } said) { unread.Add(file); continue; }
                all.Add(new AppQuarantine(resource, session, said, o.GetProperty("at").GetDateTime()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { unread.Add(file); }
        if (unread.Count > 0)
            all.Add(new AppQuarantine(UnreadableAside, "", $"{unread.Count} file(s) among what is set aside can't be read, so what they set aside can't be told: {string.Join(", ", unread.Take(20).Select(Path.GetFileName))}{(unread.Count > 20 ? " and more" : "")}, in {Aside}. Look at them; when you have, releasing this takes them away.", DateTime.MinValue));
        unreadable = unread;
        return all;
    }

    /// <summary>
    /// A person's word that <paramref name="resource"/> may be used again: they looked, and nothing of the session
    /// that used it is left. False when it wasn't set aside. Nothing in LlamaTree calls this by itself.
    /// </summary>
    private List<string> unreadable = [];

    /// <summary>
    /// Takes away the files among what is set aside that couldn't be read when they were last looked at
    /// (<see cref="Quarantined"/>, which is asked again here): for the person, who has looked at them. Whether
    /// there were any. One that can be read by now is left.
    /// </summary>
    public bool ReleaseUnreadable()
    {
        if (!Quarantined().Any(q => q.Resource == UnreadableAside)) return false;
        foreach (var file in unreadable) File.Delete(file);
        return true;
    }

    public bool Release(string resource)
    {
        var path = AsideOf(resource);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }
}

/// <summary>
/// Keeping a folder or a file of the host's for this account alone, said to the system outright and not left to
/// where the folder happens to lie. On Windows a folder under the account's own is usually kept from other people
/// by what it inherits, and not always: what it inherits is whatever was set above it (on some computers a group
/// that other programs run as may read there). So the host's folder and its key each carry a list of their own,
/// with nothing inherited, that names this account and nobody else. On macOS and Linux it is the mode: the folder
/// for its owner alone (0700), the file too (0600).
/// </summary>
/// <remarks>
/// What is found is looked at before anything of it is changed (<see cref="Wider"/>). A key that is there already
/// and is anyone else's to use in any way, or belongs to anyone else, is never tightened and then trusted, and
/// neither is the folder such a key is in: whoever could use it until now may have read the key, and tightening
/// would only hide that it was so. It is refused as it is, with how to put it right, until a person has looked. A
/// folder others could use that holds no key yet is tightened and used: nothing in it vouches for anything, since
/// no record counts without the key (what it may hold of counts and things set aside can at worst hold a go
/// back). The same rule as the journal has for its own folders.
/// </remarks>
internal static class AppOwnOnly
{
    private const UnixFileMode Folder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, Kept = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// The folder, made if it isn't there, for this account alone. One that is there already is looked at first
    /// and changed only if it was nobody else's: then what it merely took from the folder above is replaced by a
    /// list of its own; so is one that others could use and that holds no key yet. One that others could use and that holds a key, or that belongs to someone else, is left exactly as it is,
    /// and this throws (<see cref="IOException"/>) saying who and how to put it right.
    /// </summary>
    /// <param name="what">What the folder is for, for the words of a refusal.</param>
    public static void MakeFolder(string folder, string what)
    {
        var there = Directory.Exists(folder);
        // A folder that is a link is somewhere else: nothing behind it is looked at, made or changed, and who may use it is not asked of what it leads to.
        if (new DirectoryInfo(folder) is { } asIs && (asIs.Exists || asIs.LinkTarget != null) && (asIs.Attributes.HasFlag(FileAttributes.ReparsePoint) || asIs.LinkTarget != null))
            throw new IOException($"{folder} is not used for {what}: it is a link to a folder somewhere else. What is kept there is not gone by, and nothing is made or changed in it or behind it. It is not changed by itself: look at who made it, and put a folder of your own in its place, or move it away, and start again.");
        // A folder that anyone else can use and that holds a key already: whoever that is could have read the key, and tightening the folder now would only hide
        // that. One that holds no key yet has nothing in it that vouches for anything (no record counts without the key), so it is kept for this account alone
        // from now on, as the journal keeps its own folders. One that belongs to someone else can't be kept from them by a list of who may use it, and is refused.
        if (there && Wider(folder) is { } wider && (File.Exists(Path.Combine(folder, "sessions.key")) || Wider(folder, ownerOnly: true) != null))
            throw new IOException($"{folder} is not used for {what}: {wider}. Whoever that is could have read or changed what is kept there, so nothing in it is gone by and nothing is made in it. "
                + $"It is not changed by itself. Look at who made it and what is in it; if it is yours, {HowToKeep(folder, isFolder: true)}, or move it away, and start again.");
        if (!OperatingSystem.IsWindows())
        {
            if (!there) Directory.CreateDirectory(folder, Folder);
            else if (File.GetUnixFileMode(folder) != Folder) File.SetUnixFileMode(folder, Folder);
            return;
        }
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var info = new DirectoryInfo(folder);
        if (there)
        {
            var now = info.GetAccessControl();
            var rules = now.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
            if (now.AreAccessRulesProtected && rules.Count > 0 && rules.All(r => r.IdentityReference.Equals(me) && r.AccessControlType == System.Security.AccessControl.AccessControlType.Allow)) return;
        }
        var mine = new System.Security.AccessControl.DirectorySecurity();
        mine.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        mine.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(me, System.Security.AccessControl.FileSystemRights.FullControl,
            System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.None,
            System.Security.AccessControl.AccessControlType.Allow));
        if (there) info.SetAccessControl(mine);
        else
        {
            if (info.Parent is { Exists: false } above) above.Create();
            System.IO.FileSystemAclExtensions.Create(info, mine);
        }
    }

    /// <summary>
    /// How a person keeps <paramref name="path"/> for their account alone, in words, for a refusal. On Windows the command is one line that does it whatever the
    /// list of who may use it looks like: what comes from the folder above is taken off, this account is given all of it, and every other name the list itself
    /// gives anything to is taken off by its own identifier, as it is found on the path this moment (a name given by the list itself stays through the first two;
    /// one that only came from the folder above is gone with the first, and is not named again).
    /// </summary>
    public static string HowToKeep(string path, bool isFolder)
    {
        if (!OperatingSystem.IsWindows()) return $"keep it for your account alone (chmod {(isFolder ? "700" : "600")} \"{path}\", and chown it if it is someone else's)";
        var others = "";
        try { others = string.Concat(Others(path, out _, itself: true).Select(o => $" \"*{o.Value}\"")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SystemException) { /* said without them: the command then does what it can */ }
        return $"take everyone else off it (icacls \"{path}\" /inheritance:r /grant:r \"%USERNAME%:{(isFolder ? "(OI)(CI)(F)" : "(F)")}\"{(others.Length > 0 ? $" && icacls \"{path}\" /remove:g" + others : "")}, and /setowner \"%USERNAME%\" first if it is someone else's)";
    }

    /// <summary>Everyone but this account, the system and this computer's administrators whom the list of <paramref name="path"/> allows anything, given by the list itself or taken from the folder above; and whom it belongs to, where that is none of the three.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static List<System.Security.Principal.IdentityReference> Others(string path, out System.Security.Principal.IdentityReference? owner, bool itself = false)
    {
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var fixedOnes = new[] { me, new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null), new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null) };
        System.Security.AccessControl.FileSystemSecurity acl = Directory.Exists(path) ? new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl();
        owner = acl.GetOwner(typeof(System.Security.Principal.SecurityIdentifier)) is { } whose && !fixedOnes.Contains(whose) ? whose : null;
        return acl.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>()
            .Where(r => r.AccessControlType == System.Security.AccessControl.AccessControlType.Allow && r.FileSystemRights != 0 && !fixedOnes.Contains(r.IdentityReference) && !(itself && r.IsInherited))
            .Select(r => r.IdentityReference).Distinct().ToList();
    }

    /// <summary>Makes <paramref name="file"/>, which must not be there, holding <paramref name="bytes"/>, this account's alone from the moment it exists.</summary>
    public static void WriteNew(string file, byte[] bytes)
    {
        if (!OperatingSystem.IsWindows())
        {
            using var made = new FileStream(file, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = Kept });
            made.Write(bytes);
            made.Flush(flushToDisk: true);
            return;
        }
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var mine = new System.Security.AccessControl.FileSecurity();
        mine.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        mine.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(me, System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
        using var stream = System.IO.FileSystemAclExtensions.Create(new FileInfo(file), FileMode.CreateNew, System.Security.AccessControl.FileSystemRights.Write | System.Security.AccessControl.FileSystemRights.Read,
            FileShare.None, 4096, FileOptions.None, mine);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>
    /// Who else than this account <paramref name="path"/> (a file or a folder) is for, in words; null when nobody.
    /// On Windows: it belongs to someone other than this account, the system itself or this computer's
    /// administrators; or anyone but those three is allowed anything at all on it, to read it or not (to write
    /// it, remove it, say who may use it, take it over), whether the list says so itself or takes it from the
    /// folder above. The system and the administrators are not counted because nothing a list says keeps them
    /// out. On macOS and Linux: its mode gives its group or everyone anything, or it belongs to another account.
    /// Nothing is changed by asking. With <paramref name="ownerOnly"/>, only whom it belongs to is asked.
    /// </summary>
    public static string? Wider(string path, bool ownerOnly = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(path);
            if (!ownerOnly && (mode & ~Folder) != 0) return $"its mode ({mode}) lets others than its owner use it";
            return AppSessionNative.OwnedByAnother(path) == true ? "it belongs to another account" : null;
        }
        var said = new List<string>();
        var others = Others(path, out var owner).Select(Named).Distinct(StringComparer.Ordinal).ToList();
        if (owner != null) said.Add($"it belongs to {Named(owner)}");
        if (others.Count > 0 && !ownerOnly) said.Add($"{string.Join(", ", others)} may use it");
        return said.Count == 0 ? null : string.Join(", and ", said);
    }

    private static string Named(System.Security.Principal.IdentityReference who)
    {
        try { return OperatingSystem.IsWindows() ? who.Translate(typeof(System.Security.Principal.NTAccount)).Value : who.Value; }
        catch (Exception ex) when (ex is System.Security.Principal.IdentityNotMappedException or SystemException) { return who.Value; }
    }
}
