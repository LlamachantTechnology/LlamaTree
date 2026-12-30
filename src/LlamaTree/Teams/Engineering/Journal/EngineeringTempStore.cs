using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>What is kept of one thing in the temporary store.</summary>
/// <param name="Id">The id the store made for it: 32 letters and digits, and the only way to it.</param>
/// <param name="Purpose">What it is for, as a name.</param>
/// <param name="Digest">The SHA-256 of its contents.</param>
/// <param name="ExpiresAt">When it ends, as written down when it was put in: from then it is not handed out, and is deleted when found.</param>
internal sealed record TempEntry(string Id, string Purpose, string Digest, long Bytes, DateTime CreatedAt, DateTime ExpiresAt);

/// <summary>
/// The protected temporary store of one profile: for what is allowed to be kept for a short while and belongs
/// neither in a run nor in the journal (the words of a reply waiting to be confirmed, a cut of a log). Each thing is
/// one file under the profile's data folder, for this account only where the system has such a thing, named by an
/// id the store makes, with when it ends written at its head. Nothing is handed out past that, or with contents that
/// are not what its digest says; what is found past its time is deleted. No id leads to a file outside the folder,
/// and the folder is never inside a checkout it is told of.
/// </summary>
/// <remarks>
/// A file is written whole under another name and then given its own, so an id either has all of what was put in or
/// nothing. When it ends is judged by the time of day, which is all another window has; the store that put it in
/// also counts the time that passed, so a clock set back keeps nothing longer for it, and for anyone else a time of
/// day before the thing was made is a clock that was moved, and the thing is withheld and deleted.
/// </remarks>
internal sealed class EngineeringTempStore(string dataFolder, TimeProvider? time = null, JournalFiles? files = null, string? repository = null)
{
    public const string FolderName = "engineering-temp";
    /// <summary>The most one thing holds (1 MiB), and the most things at once.</summary>
    public const int MaxEntry = 1 << 20, MaxEntries = 500;
    /// <summary>The longest anything is kept.</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(24);

    private const string Extension = ".entry", Unfinished = ".tmp";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly JournalFiles _files = files ?? new JournalFiles();
    /// <summary>What this store put in: when, by the count of time passed, and for how long.</summary>
    private readonly Dictionary<string, (long At, TimeSpan For)> _mine = new(StringComparer.Ordinal);

    public string Folder => Path.Combine(dataFolder, FolderName);
    private string? Repository => repository;

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private static bool IsId(string? id) => id is { Length: 32 } && id.AsSpan().IndexOfAnyExcept("0123456789abcdef") < 0;

    private string FileOf(string id) => Path.Combine(Folder, id + Extension);

    private static string Stamp(DateTime at) => FactRules.Time(at);

    /// <summary>
    /// Keeps <paramref name="content"/> for <paramref name="lifetime"/> and says under which id.
    /// </summary>
    /// <param name="purpose">What it is for: a name (letters, digits, ".", "_", "-").</param>
    /// <param name="checkouts">The folders the work is done in. The store refuses to keep anything when it lies inside one of them.</param>
    /// <exception cref="ArgumentException">The purpose is not a name, the content is more than <see cref="MaxEntry"/>, or the lifetime is nothing or more than <see cref="MaxLifetime"/>.</exception>
    /// <exception cref="InvalidOperationException">The store is inside a checkout, or holds <see cref="MaxEntries"/> things that are not past their time.</exception>
    public TempEntry Put(string purpose, byte[] content, TimeSpan lifetime, IEnumerable<string>? checkouts = null)
    {
        if (!FactRules.Name(purpose)) throw new ArgumentException("What it is kept for is said as a name.", nameof(purpose));
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxEntry) throw new ArgumentException($"At most {MaxEntry} bytes are kept as one thing.", nameof(content));
        if (lifetime <= TimeSpan.Zero || lifetime > MaxLifetime) throw new ArgumentException("It is kept for more than no time and at most a day.", nameof(lifetime));
        var real = OriginPaths.Real(Path.GetFullPath(Folder));
        foreach (var checkout in checkouts ?? [])
            if (OriginPaths.Inside(real, OriginPaths.Real(Path.GetFullPath(checkout))))
                throw new InvalidOperationException("The temporary store is inside a folder the work is done in, where what is kept for a moment could be changed or committed. Nothing was kept: the profile's data folder belongs outside every checkout.");

        _files.MakeFolder(Folder);
        if (Directory.GetFiles(Folder, "*" + Extension).Length >= MaxEntries)
        {
            Sweep();
            if (Directory.GetFiles(Folder, "*" + Extension).Length >= MaxEntries)
                throw new InvalidOperationException($"The temporary store holds {MaxEntries} things already, none past its time. It is a place for what is in hand: remove what is done with.");
        }

        var now = Now;
        var entry = new TempEntry(Guid.NewGuid().ToString("N"), purpose, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(content)), content.Length, now, now + lifetime);
        var head = new JsonObject
        {
            ["schema"] = 1, ["id"] = entry.Id, ["purpose"] = entry.Purpose, ["digest"] = entry.Digest, ["bytes"] = entry.Bytes, ["createdAt"] = Stamp(entry.CreatedAt), ["expiresAt"] = Stamp(entry.ExpiresAt),
        }.ToJsonString();
        var path = FileOf(entry.Id);
        lock (_mine) _mine[entry.Id] = (_time.GetTimestamp(), lifetime);
        _files.Write(path + Unfinished, [.. Encoding.UTF8.GetBytes(head + "\n"), .. content]);
        _files.Replace(path + Unfinished, path, null);
        return entry;
    }

    /// <summary>The head and the contents of the file at <paramref name="path"/>; null when it is not a whole entry (under the id <paramref name="id"/>, when one is given).</summary>
    private (TempEntry Entry, byte[] Content)? Open(string path, string? id)
    {
        try
        {
            if (_files.Read(path) is not { } bytes) return null;
            var end = Array.IndexOf(bytes, (byte)'\n');
            if (end <= 0 || end > 2000) return null;
            using var head = JsonDocument.Parse(bytes.AsMemory(0, end));
            var o = head.RootElement;
            if (o.GetProperty("schema").GetInt32() != 1) return null;
            DateTime Time(string name) => DateTime.Parse(o.GetProperty(name).GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
            var entry = new TempEntry(o.GetProperty("id").GetString()!, o.GetProperty("purpose").GetString()!, o.GetProperty("digest").GetString()!, o.GetProperty("bytes").GetInt64(), Time("createdAt"), Time("expiresAt"));
            if (!IsId(entry.Id) || id != null && entry.Id != id || !FactRules.Name(entry.Purpose)) return null;
            return (entry, bytes[(end + 1)..]);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    private bool Past(TempEntry entry)
    {
        var now = Now;
        if (now >= entry.ExpiresAt || entry.ExpiresAt - entry.CreatedAt > MaxLifetime) return true;
        (long At, TimeSpan For) mine;
        lock (_mine)
            if (!_mine.TryGetValue(entry.Id, out mine)) return now < entry.CreatedAt;
        return _time.GetElapsedTime(mine.At, _time.GetTimestamp()) >= mine.For;
    }

    private bool Drop(string path)
    {
        try
        {
            _files.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The whole entry under <paramref name="id"/> while it may be handed out; otherwise null, with the file deleted when it is past its time or not what its digest says.</summary>
    private (TempEntry Entry, byte[] Content)? Whole(string id)
    {
        if (!IsId(id)) return null;
        var path = FileOf(id);
        if (!File.Exists(path)) return null;
        if (Open(path, id) is not { } found || Past(found.Entry) || found.Content.LongLength != found.Entry.Bytes
            || "sha256:" + Convert.ToHexStringLower(SHA256.HashData(found.Content)) != found.Entry.Digest)
        {
            Drop(path);
            lock (_mine) _mine.Remove(id);
            return null;
        }
        return found;
    }

    /// <summary>What was put in under <paramref name="id"/>; null when there is nothing, it is past its time, or it is not what was put in.</summary>
    public byte[]? Read(string id) => Whole(id)?.Content;

    /// <summary>What is kept of the thing under <paramref name="id"/>, without its contents; null as for <see cref="Read"/>.</summary>
    public TempEntry? Find(string id) => Whole(id)?.Entry;

    /// <summary>Deletes the thing under <paramref name="id"/> now. False when there was none.</summary>
    public bool Remove(string id)
    {
        if (!IsId(id) || !File.Exists(FileOf(id))) return false;
        lock (_mine) _mine.Remove(id);
        return Drop(FileOf(id));
    }

    /// <summary>
    /// Deletes everything past its time, and every file left half written for longer than anything may be kept (a
    /// younger one may be someone's who is still writing). Says how many files went.
    /// </summary>
    public int Sweep()
    {
        if (!Directory.Exists(Folder)) return 0;
        var gone = 0;
        foreach (var path in Directory.GetFiles(Folder))
        {
            var name = Path.GetFileName(path);
            if (name.EndsWith(Extension, StringComparison.Ordinal))
            {
                if (Open(path, name[..^Extension.Length]) is not { } found || Past(found.Entry)) gone += Drop(path) ? 1 : 0;
            }
            else if (name.EndsWith(Extension + Unfinished, StringComparison.Ordinal))
            {
                // By what it says of itself; one that says nothing, by when the system says it was written.
                var made = Open(path, null)?.Entry.CreatedAt ?? File.GetLastWriteTimeUtc(path) + (Now - DateTime.UtcNow);
                if (Now - made >= MaxLifetime) gone += Drop(path) ? 1 : 0;
            }
        }
        return gone;
    }
}
