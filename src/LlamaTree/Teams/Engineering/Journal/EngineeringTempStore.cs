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
/// and the folder is never inside the checkout of the repository it serves or one it is told of, by whatever link or
/// spelling it is reached (<see cref="JournalPaths.Final"/>).
/// </summary>
/// <remarks>
/// A file is written whole under another name and then given its own, so an id either has all of what was put in or
/// nothing; a put that fails takes its half-written file away at once, and what a window that ended left half
/// written is cleared when a store is first used. Nothing is handed out once the time of day is past the end
/// written in an entry. Whether it is deleted then goes by more than the time of day, because a clock can be set
/// forward: the store that put it in counts the time that passed, a store that didn't counts from when it first
/// saw the entry, and only when that count says its time is over (or the time of day is more than the longest
/// lifetime past its end) is it deleted. Until then it is withheld and left alone, and is there again if the clock
/// is put right.
/// <para>
/// Only two things delete an entry: its contents not being what its head says, and its time being over. A file that
/// can't be read just now (another program has it, the system says no) is neither: the error is the answer, and the
/// file stays. For a window that didn't put the entry in, a time of day before the entry was made means a clock was
/// moved, here or where it was made. By up to <see cref="ClockSlack"/> that is an ordinary correction and changes
/// nothing: the entry still ends at the time written in it, so it is handed out at most that much longer than it
/// was to be kept. By more, the time of day can't say how old the entry is: it is withheld, and left for when the
/// clock is right again. It is deleted on such a reading only when the clock is more than the longest lifetime
/// behind the entry, so that nothing stays for ever; no clock an entry can be read by is that far off.
/// </para>
/// <para>
/// The store looks for the checkout of the repository it is given, and of nothing else: the folders above the
/// store are not searched for a ".git", because a person's own folder may itself be a repository (of settings, say)
/// and the profile's data folder is rightly inside that.
/// </para>
/// </remarks>
/// <param name="repository">The folder the work is done in, or any folder in its checkout. The store keeps nothing when it lies inside that checkout, whatever <see cref="Put"/> is told.</param>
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
    /// <summary>What this store found that it didn't put in: when it first saw it, by the count of time passed, and how long the entry then still had (all of its lifetime, when the time of day already said it was over).</summary>
    private readonly Dictionary<string, (long At, TimeSpan For)> _seen = new(StringComparer.Ordinal);
    private bool _swept;

    /// <summary>How long a half-written file is taken to be someone's who is still writing it. A put takes moments.</summary>
    private static readonly TimeSpan Writing = TimeSpan.FromMinutes(1);

    /// <summary>The first time the store is used, what is past its time or was left half written is cleared out, unasked.</summary>
    private void Opened()
    {
        lock (_mine)
        {
            if (_swept) return;
            _swept = true;
        }
        try { Sweep(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>How far before an entry was made another window's time of day may be, and the entry still be handed out: what a clock is corrected by, not what it is set wrong by.</summary>
    public static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(2);

    public string Folder => Path.Combine(dataFolder, FolderName);

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private static bool IsId(string? id) => id is { Length: 32 } && id.AsSpan().IndexOfAnyExcept("0123456789abcdef") < 0;

    private string FileOf(string id) => Path.Combine(Folder, id + Extension);

    private static string Stamp(DateTime at) => FactRules.Time(at);

    /// <summary>
    /// Keeps <paramref name="content"/> for <paramref name="lifetime"/> and says under which id.
    /// </summary>
    /// <param name="purpose">What it is for: a name (letters, digits, ".", "_", "-").</param>
    /// <param name="checkouts">More folders the work is done in. The store refuses to keep anything when it lies inside one of them, or inside its own repository's checkout.</param>
    /// <exception cref="ArgumentException">The purpose is not a name, the content is more than <see cref="MaxEntry"/>, or the lifetime is nothing or more than <see cref="MaxLifetime"/>.</exception>
    /// <exception cref="InvalidOperationException">The store is inside a checkout, or holds <see cref="MaxEntries"/> things that are not past their time.</exception>
    public TempEntry Put(string purpose, byte[] content, TimeSpan lifetime, IEnumerable<string>? checkouts = null)
    {
        if (!FactRules.Name(purpose)) throw new ArgumentException("What it is kept for is said as a name.", nameof(purpose));
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxEntry) throw new ArgumentException($"At most {MaxEntry} bytes are kept as one thing.", nameof(content));
        if (lifetime <= TimeSpan.Zero || lifetime > MaxLifetime) throw new ArgumentException("It is kept for more than no time and at most a day.", nameof(lifetime));
        var real = JournalPaths.Final(Folder);
        // Its own repository's checkout, and every other worktree of that repository: each is as much a place where work is done.
        IEnumerable<string> own = repository == null ? [] : [JournalPaths.Repository(repository)?.WorkTree ?? repository, .. JournalPaths.WorkTrees(repository)];
        foreach (var checkout in own.Concat(checkouts ?? []))
            if (OriginPaths.Inside(real, JournalPaths.Final(checkout)))
                throw new InvalidOperationException("The temporary store is inside a folder the work is done in, where what is kept for a moment could be changed or committed. Nothing was kept: the profile's data folder belongs outside every checkout.");

        _files.MakeFolder(Folder);
        Opened();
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
        try
        {
            _files.Write(path + Unfinished, [.. Encoding.UTF8.GetBytes(head + "\n"), .. content]);
            _files.Replace(path + Unfinished, path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing of it stays: not the words, half written, for as long as anything may be kept.
            Drop(path + Unfinished);
            lock (_mine) _mine.Remove(entry.Id);
            throw;
        }
        return entry;
    }

    /// <summary>The head and the contents of the file at <paramref name="path"/>; null when it is not a whole entry (under the id <paramref name="id"/>, when one is given).</summary>
    /// <exception cref="IOException">The file is there and couldn't be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file is there and the system refused to let it be read.</exception>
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
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException) { return null; }
    }

    private enum Standing { Kept, Withheld, Over }

    /// <summary>Whether the entry may be handed out now, may not but is not to be touched, or is over and to be deleted.</summary>
    private Standing Of(TempEntry entry)
    {
        var (now, count) = (Now, _time.GetTimestamp());
        var lifetime = entry.ExpiresAt - entry.CreatedAt;
        if (lifetime > MaxLifetime || lifetime <= TimeSpan.Zero) return Standing.Over;
        // So far past its end that no clock it can be read by is that wrong, or so far before its making: nothing stays for ever.
        if (now >= entry.ExpiresAt + MaxLifetime || now < entry.CreatedAt - MaxLifetime) return Standing.Over;
        var past = now >= entry.ExpiresAt;
        lock (_mine)
        {
            if (_mine.TryGetValue(entry.Id, out var mine))
                return _time.GetElapsedTime(mine.At, count) >= mine.For ? Standing.Over : past ? Standing.Withheld : Standing.Kept;
            // Not this store's: counted from when it was first seen. Seen already past its end, or before it was made,
            // the time of day can't say how much of its time is left (a clock set forward, or back, says the same): it
            // is taken to have all of its lifetime left, and is over when it has been watched for that long.
            if (!_seen.TryGetValue(entry.Id, out var seen)) _seen[entry.Id] = seen = (count, past || now < entry.CreatedAt ? lifetime : entry.ExpiresAt - now);
            if (_time.GetElapsedTime(seen.At, count) >= seen.For) return Standing.Over;
            return past || now < entry.CreatedAt - ClockSlack ? Standing.Withheld : Standing.Kept;
        }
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

    private static bool AsSaid((TempEntry Entry, byte[] Content) found) =>
        found.Content.LongLength == found.Entry.Bytes && "sha256:" + Convert.ToHexStringLower(SHA256.HashData(found.Content)) == found.Entry.Digest;

    /// <summary>
    /// The whole entry under <paramref name="id"/> while it may be handed out; otherwise null, with the file deleted
    /// when it is past its time or not what its head says, and with nothing deleted when it couldn't be read (the
    /// error is passed on) or is withheld for a clock that was moved.
    /// </summary>
    private (TempEntry Entry, byte[] Content)? Whole(string id)
    {
        if (!IsId(id)) return null;
        Opened();
        var path = FileOf(id);
        if (!File.Exists(path)) return null;
        var found = Open(path, id);
        var standing = found is { } whole && AsSaid(whole) ? Of(whole.Entry) : Standing.Over;
        if (standing == Standing.Kept) return found;
        if (standing == Standing.Withheld) return null;
        Drop(path);
        lock (_mine)
        {
            _mine.Remove(id);
            _seen.Remove(id);
        }
        return null;
    }

    /// <summary>What was put in under <paramref name="id"/>; null when there is nothing, it is past its time, it is withheld, or it is not what was put in.</summary>
    /// <exception cref="IOException">It is there and couldn't be read just now. Nothing was deleted: ask again.</exception>
    /// <exception cref="UnauthorizedAccessException">It is there and the system refused to let it be read. Nothing was deleted.</exception>
    public byte[]? Read(string id) => Whole(id)?.Content;

    /// <summary>What is kept of the thing under <paramref name="id"/>, without its contents; null and errors as for <see cref="Read"/>.</summary>
    public TempEntry? Find(string id) => Whole(id)?.Entry;

    /// <summary>Deletes the thing under <paramref name="id"/> now. False when there was none.</summary>
    public bool Remove(string id)
    {
        if (!IsId(id) || !File.Exists(FileOf(id))) return false;
        lock (_mine) _mine.Remove(id);
        return Drop(FileOf(id));
    }

    /// <summary>
    /// Deletes everything whose time is over (see the class for when that is) or that is not what its head says, and
    /// every file left half written (one written within the last minute may be someone's who is still writing). A
    /// file that can't be read just now is left for the next time. Says how many files went.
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
                try
                {
                    if (Open(path, name[..^Extension.Length]) is not { } found || !AsSaid(found) || Of(found.Entry) == Standing.Over) gone += Drop(path) ? 1 : 0;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            else if (name.EndsWith(Extension + Unfinished, StringComparison.Ordinal))
            {
                try
                {
                    // By what it says of itself; one that says nothing, by when the system says it was written.
                    // By when the system says it was last written, which is the system's time whatever clock the store goes by;
                    // and by what it says of itself, should the system's note of it be wrong.
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) >= Writing || Open(path, null) is { } half && Now - half.Entry.CreatedAt >= MaxLifetime) gone += Drop(path) ? 1 : 0;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return gone;
    }
}
