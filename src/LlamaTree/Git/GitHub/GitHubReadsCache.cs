using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Git.GitHub;

/// <summary>
/// One page as it was read, kept so that it need not be read again while it hasn't changed: where it is (host,
/// repository, what of it, which page, the address), who read it, the validator GitHub gave it, and the answer with
/// its digest. It stands for the page only for the same reader, with that validator, while the answer is still what
/// its digest says.
/// </summary>
/// <param name="Repository">The repository by the id GitHub gives it.</param>
/// <param name="Resource">A <see cref="GitHubResource.Name"/>.</param>
/// <param name="Principal">Who read it (<see cref="GitHubPage.Principal"/>).</param>
/// <param name="Page">Which page of the list, from 1.</param>
/// <param name="Url">The path and query it was read from.</param>
/// <param name="Digest">The SHA-256 of <paramref name="Body"/>.</param>
/// <param name="Next">The page GitHub named as next when this one was read; checked again before it is followed.</param>
/// <param name="Seal">What says this installation kept it so (<see cref="GitHubHostSecret.Seal"/>): made with a secret that is not kept beside the page, so whoever can write the page can't make it.</param>
internal sealed record GitHubKeptPage(string Host, string Repository, string Resource, string Principal, int Page, string Url, string ETag, string Digest, string Body, string? Next = null, string? Seal = null)
{
    /// <summary>
    /// When the page was last read in full (to the second), under the seal with the rest; null in a page kept before this was kept,
    /// which is as old as can be. "Not changed" does not make a page newer: only its body read again does
    /// (<see cref="GitHubReadOptions.MaxKeptAge"/>).
    /// </summary>
    public DateTime? ReadAt { get; init; }
}

/// <summary>What is kept of a link's last reading.</summary>
/// <param name="Sequence">The number of the reading it is from; 0 when nothing is kept.</param>
internal sealed record GitHubKept(long Sequence, IReadOnlyList<GitHubKeptPage> Pages)
{
    public static readonly GitHubKept None = new(0, []);
}

/// <summary>Where the pages of each link's last reading are kept, by the link's fingerprint.</summary>
internal interface IGitHubPageStore
{
    /// <summary>What is kept for <paramref name="scope"/>; no pages when there are none, or they can't be read whole. The number of the last reading kept is said either way.</summary>
    GitHubKept Load(string scope);

    /// <summary>
    /// Keeps the pages of reading <paramref name="sequence"/> in place of what was kept. Null when kept; else a code
    /// for why not: <see cref="Late"/> when a reading that is not earlier is kept already, which the caller then doesn't go by.
    /// </summary>
    string? Save(string scope, long sequence, IReadOnlyList<GitHubKeptPage> pages);

    /// <summary>Forgets the pages kept for <paramref name="scope"/>, which is still read: the number of its last reading stays.</summary>
    void Drop(string scope);

    /// <summary>
    /// Forgets everything kept for <paramref name="scope"/>, the number of its last reading too: for a pull request that was unlinked
    /// and is read by nobody any more. What the journal names of it is removed under the watcher's lease where this window holds it; where
    /// the person ends the watch, the journal removes that in the same change (<see cref="EngineeringJournal.EndWatch"/>), so this is
    /// called first, while the pages can still be found, and with <paramref name="cursor"/> false: nothing is written to the journal here.
    /// </summary>
    void Forget(string scope, bool cursor = true);

    public const string Late = "late", NotOwner = "notOwner", NotSaved = "notSaved";
    /// <summary>Not kept because the person paused, stopped or forgot the watch the pages are of, a recovery holds it, the journal keeps no such watch, or the journal can't be gone by any more (damaged, a newer program's, another project's, none): whoever reads for it stops and looks at what the journal says.</summary>
    public const string Fenced = "fenced";
}

/// <summary>Keeps pages for as long as the process runs.</summary>
internal sealed class MemoryPageStore : IGitHubPageStore
{
    private readonly Dictionary<string, GitHubKept> kept = new(StringComparer.Ordinal);

    public GitHubKept Load(string scope)
    {
        lock (kept) return kept.GetValueOrDefault(scope, GitHubKept.None);
    }

    public string? Save(string scope, long sequence, IReadOnlyList<GitHubKeptPage> pages)
    {
        lock (kept)
        {
            if (kept.TryGetValue(scope, out var have) && have.Sequence >= sequence) return IGitHubPageStore.Late;
            kept[scope] = new(sequence, pages);
            return null;
        }
    }

    public void Drop(string scope)
    {
        lock (kept)
            if (kept.TryGetValue(scope, out var have)) kept[scope] = have with { Pages = [] };
    }

    public void Forget(string scope, bool cursor = true)
    {
        lock (kept) kept.Remove(scope);
    }
}

/// <summary>
/// Keeps pages across restarts: the pages themselves in the profile's temporary store (they hold other people's
/// words, and go when their time is up), and in the journal one cursor per link that names them by the store's id
/// and their digest with the number of the reading, written under the watcher's lease and for the watch the pages are
/// of (the scope is its link's fingerprint): the journal keeps it only while that watch is kept and the person has not
/// paused, stopped or forgotten it. So pages are kept for a watched pull request and for nothing else, and a reading
/// made for no watch is not kept (<see cref="IGitHubPageStore.Fenced"/>). A reading that ends after a
/// later one was kept is refused there (<see cref="JournalCode.Late"/>). Nothing GitHub sent is in the journal:
/// not a validator, not an address, not a word. When the pull request is unlinked the cursor is removed.
/// <para>
/// The journal first: the cursor names the pages by their digest ("v2 digest") and is written before anything is put
/// in the temporary store, so a window that ends between the two leaves a cursor that names nothing, which is read as
/// no pages, and never pages that nothing names. Pages a refused cursor would have named are not put anywhere. What
/// the cursor named before is removed once the new pages are in; should a window end before that, the next time pages
/// of the same pull request are kept, everything of that pull request's in the temporary store but the new pages is
/// removed (looked for once for each pull request by each store, by what the entries themselves say they are of, so
/// nothing of another pull request or another project is touched). Pages are found again by their digest: the store
/// makes its own ids, which are not known before it is given the pages. Pages that are the very ones kept before are not
/// put a second time; they go when their time in the temporary store is up, and are then read again.
/// </para>
/// <para>Cursors of earlier forms are read: "v1 id digest" names the store's id too, and "none" in either is no pages.</para>
/// </summary>
internal sealed class JournalPageStore(EngineeringJournal? journal, EngineeringTempStore temp, PullRequestWatchOwner? owner = null) : IGitHubPageStore
{
    /// <summary>What the temporary store is told the pages are for.</summary>
    /// <summary>Under an owner whose journal is opened when it can be (<see cref="PullRequestWatchOwner(Func{EngineeringJournal}, string, TimeSpan?)"/>): the owner's journal, whenever it is asked for.</summary>
    public JournalPageStore(PullRequestWatchOwner owner, EngineeringTempStore temp) : this(null, temp, owner ?? throw new ArgumentNullException(nameof(owner))) { }

    public const string Purpose = "github-pages";
    /// <summary>How long pages are kept: as long as the temporary store keeps anything.</summary>
    public static readonly TimeSpan Lifetime = EngineeringTempStore.MaxLifetime;
    private const string Nothing = "none";
    private const string Entries = "*.entry";

    /// <summary>The temporary store's ids of pages, by their digest, as this store put or found them: what saves looking through the store.</summary>
    private readonly Dictionary<string, string> ids = new(StringComparer.Ordinal);
    /// <summary>The pull requests whose leftovers were looked for already.</summary>
    private readonly HashSet<string> cleared = new(StringComparer.Ordinal);
    /// <summary>The temporary store's id of the pages this store last put for each pull request: found by it once the journal names them no more.</summary>
    private readonly Dictionary<string, string> last = new(StringComparer.Ordinal);

    /// <exception cref="JournalUnavailableException">There is none to go by now.</exception>
    public EngineeringJournal Journal => journal ?? Owner?.Journal ?? throw new JournalUnavailableException("No journal was given to keep pages under.");
    public EngineeringTempStore Temp { get; } = temp;
    public PullRequestWatchOwner? Owner { get; } = owner;

    /// <summary>The cursor a link's pages are kept under: its fingerprint, which is letters and digits.</summary>
    public static string CursorName(string scope) => "github.pages." + scope.Replace(':', '.');

    private (long Sequence, string? Id, string? Digest) Cursor(string scope)
    {
        JournalView view;
        try { view = Journal.Read(); }
        catch (JournalUnavailableException) { return (0, null, null); }
        if (view.Problem != null || view.State.Cursor(CursorName(scope)) is not { } cursor) return (0, null, null);
        return cursor.Value.Split(' ') switch
        {
            ["v2", var digest] when digest != Nothing => (cursor.Sequence, null, digest),
            ["v1", var id, var digest] when id != Nothing && digest != Nothing => (cursor.Sequence, id, digest),
            _ => (cursor.Sequence, null, null),
        };
    }

    /// <summary>Everything of pages that the temporary store holds whole and within its time, whichever pull request and project it is of.</summary>
    private List<TempEntry> Held()
    {
        var held = new List<TempEntry>();
        try
        {
            if (!Directory.Exists(Temp.Folder)) return held;
            foreach (var file in Directory.GetFiles(Temp.Folder, Entries))
            {
                try
                {
                    if (Temp.Find(Path.GetFileNameWithoutExtension(file)) is { Purpose: Purpose } entry) held.Add(entry);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return held;
    }

    /// <summary>The temporary store's id of the pages with <paramref name="digest"/>; null when it holds none.</summary>
    /// <remarks>
    /// Pages are found by their digest, since the store makes its own ids: where this store does not know the id, every entry of
    /// the temporary store is opened to ask what it is, which costs as much as the store is large. So it is done once for a digest:
    /// pages that were not there are not looked for again by this store until it puts pages itself (<see cref="Save"/>). Pages another
    /// window put meanwhile under that digest are then not found here, and are read from GitHub once more: that is all it costs.
    /// </remarks>
    private string? IdOf(string digest)
    {
        string? known;
        lock (ids)
        {
            ids.TryGetValue(digest, out known);
            if (known == null && missing.Contains(digest)) return null;
        }
        try
        {
            if (known != null && Temp.Find(known)?.Digest == digest) return known;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        var found = Held().FirstOrDefault(e => e.Digest == digest)?.Id;
        lock (ids)
        {
            if (found == null)
            {
                ids.Remove(digest);
                if (missing.Count >= 1000) missing.Clear();
                missing.Add(digest);
            }
            else ids[digest] = found;
        }
        return found;
    }

    /// <summary>The pull request the pages in an entry say they are of; null when it can't be read as pages.</summary>
    private readonly HashSet<string> missing = new(StringComparer.Ordinal);   // digests looked for in the whole store and not found (under the lock on ids)

    private string? ScopeOf(string id)
    {
        try
        {
            if (Temp.Read(id) is not { } bytes) return null;
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("scope", out var scope) && scope.ValueKind == JsonValueKind.String ? scope.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public GitHubKept Load(string scope)
    {
        var (sequence, id, digest) = Cursor(scope);
        if (digest == null) return new(sequence, []);
        id ??= IdOf(digest);
        if (id == null) return new(sequence, []);
        try
        {
            if (Temp.Find(id) is not { } entry || entry.Digest != digest || entry.Purpose != Purpose || Temp.Read(id) is not { } bytes) return new(sequence, []);
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            var root = doc.RootElement;
            if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("scope").GetString() != scope) return new(sequence, []);
            return new(sequence,
            [
                .. root.GetProperty("pages").EnumerateArray().Select(p => new GitHubKeptPage(p.GetProperty("host").GetString()!, p.GetProperty("repository").GetString()!, p.GetProperty("resource").GetString()!, p.GetProperty("principal").GetString()!,
                    p.GetProperty("page").GetInt32(), p.GetProperty("url").GetString()!, p.GetProperty("etag").GetString()!, p.GetProperty("digest").GetString()!, p.GetProperty("body").GetString()!,
                    p.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null,
                    p.TryGetProperty("seal", out var seal) && seal.ValueKind == JsonValueKind.String ? seal.GetString() : null)
                {
                    ReadAt = p.TryGetProperty("readAt", out var readAt) && readAt.ValueKind == JsonValueKind.Number && readAt.TryGetInt64(out var seconds) && seconds is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime : null,
                }),
            ]);
        }
        // What can't be read whole is as good as not kept: the pages are read again.
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IOException or UnauthorizedAccessException or NullReferenceException) { return new(sequence, []); }
    }

    public string? Save(string scope, long sequence, IReadOnlyList<GitHubKeptPage> pages)
    {
        // Under the watcher's lease or not at all: a store made with no owner, or whose owner does not hold the lease now, keeps nothing in the journal.
        if (Owner?.Lease is not { } lease) return IGitHubPageStore.NotOwner;
        var before = Cursor(scope);
        // As many pages as one thing in the temporary store holds; the rest are read again next time.
        var list = new JsonArray();
        long size = 1000;
        foreach (var p in pages)
        {
            var one = new JsonObject
            {
                ["host"] = p.Host, ["repository"] = p.Repository, ["resource"] = p.Resource, ["principal"] = p.Principal, ["page"] = p.Page, ["url"] = p.Url, ["etag"] = p.ETag, ["digest"] = p.Digest, ["body"] = p.Body, ["next"] = p.Next, ["seal"] = p.Seal,
            };
            if (p.ReadAt is { } readAt) one["readAt"] = new DateTimeOffset(DateTime.SpecifyKind(readAt, DateTimeKind.Utc)).ToUnixTimeSeconds();
            var length = Encoding.UTF8.GetByteCount(one.ToJsonString());
            if (size + length + 1 > EngineeringTempStore.MaxEntry) continue;
            size += length + 1;
            list.Add(one);
        }
        var bytes = Encoding.UTF8.GetBytes(new JsonObject { ["schema"] = 1, ["scope"] = scope, ["pages"] = list }.ToJsonString());
        // As the temporary store says what an entry holds.
        var digest = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

        // The journal first. Written for the watch (the scope is its link's fingerprint): the journal refuses it once the person paused or
        // stopped that watch, and then nothing was put anywhere.
        JournalAnswer answer;
        try { answer = Journal.Cursor(CursorName(scope), sequence, $"v2 {digest}", new JournalWrite(Under: lease, Watch: scope)); }
        catch (JournalUnavailableException) { answer = new JournalAnswer(false, JournalCode.Unavailable, null, 0); }
        if (!answer.Ok)
            return answer.Code switch
            {
                JournalCode.Late => IGitHubPageStore.Late,
                JournalCode.LeaseLost => IGitHubPageStore.NotOwner,
                JournalCode.PausedByPerson or JournalCode.StoppedByPerson or JournalCode.ForgottenByPerson or JournalCode.PersonOnly or JournalCode.Unknown
                    or JournalCode.Damaged or JournalCode.Newer or JournalCode.Sealed or JournalCode.OtherProject or JournalCode.Unavailable => IGitHubPageStore.Fenced,
                _ => IGitHubPageStore.NotSaved,
            };

        string? id = null;
        try
        {
            // The very pages that were kept before, and still there: they are the ones the cursor names, and are not put a second time.
            if (digest == before.Digest) id = IdOf(digest);
            if (id == null)
            {
                var entry = Temp.Put(Purpose, bytes, Lifetime);
                if (entry.Digest == digest) id = entry.Id;
                else Temp.Remove(entry.Id);   // not what the cursor names: nothing would ever find it
                lock (ids)
                {
                    if (id != null) ids[digest] = id;
                    missing.Clear();   // pages were put: what was not there may be now
                }
            }
            lock (ids)
            {
                if (id != null) last[scope] = id;
            }
        }
        // The pages not being kept only means they are read again. The reading's number is kept all the same.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }
        Clear(scope, before, id);
        return null;
    }

    /// <summary>
    /// Removes what the temporary store still holds of <paramref name="scope"/>'s pages beside the ones just put (<paramref name="keep"/>):
    /// what the cursor named before, and, the first time this store keeps pages of that pull request, everything else that says it is of it
    /// (what a window that ended in the middle left).
    /// </summary>
    private void Clear(string scope, (long Sequence, string? Id, string? Digest) before, string? keep)
    {
        try
        {
            if ((before.Id ?? (before.Digest == null ? null : IdOf(before.Digest))) is { } old && old != keep) Temp.Remove(old);
            bool first;
            lock (ids) first = cleared.Add(scope);
            if (!first) return;
            foreach (var entry in Held())
                if (entry.Id != keep && ScopeOf(entry.Id) == scope) Temp.Remove(entry.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Forgets the pages. The cursor stays as it is, with the number of the last reading: it names pages that are no longer there, which is read as none.</summary>
    public void Drop(string scope)
    {
        var (_, id, digest) = Cursor(scope);
        id ??= digest == null ? null : IdOf(digest);
        // What this store itself put last, too: the journal may name it no more (the person ended the watch in another window).
        string? mine;
        lock (ids) last.Remove(scope, out mine);
        foreach (var one in new[] { id, mine }.Where(i => i != null).Distinct())
        {
            try { Temp.Remove(one!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Forgets the pages, and removes the cursor (<see cref="EngineeringJournal.DropCursor"/>) where this window holds the watcher's
    /// lease: under it and for the watch, which the journal takes while the watch is kept and the person has not paused or stopped it.
    /// Where the person ends the watch the journal removes the cursor with that same change, whoever holds the lease, so nothing here
    /// is written as the person.
    /// </summary>
    public void Forget(string scope, bool cursor = true)
    {
        Drop(scope);
        if (!cursor || Owner?.Lease is not { } lease) return;
        try { Journal.DropCursor(CursorName(scope), new JournalWrite(Under: lease, Watch: scope)); }
        catch (JournalUnavailableException) { }
    }
}

/// <summary>
/// A secret of this installation, with which what LlamaTree keeps of GitHub's answers is sealed (HMAC-SHA-256), so that
/// a kept page can be told from one somebody wrote into the profile's temporary store. It is kept in a file of its own
/// in the host's data folder: not in the temporary store, not in the journal, and never put into the environment or the
/// arguments of anything LlamaTree starts. Whoever can read that file can seal; whoever can only write the store can't.
/// </summary>
internal sealed class GitHubHostSecret
{
    public const string FileName = "github-host.key";
    private readonly byte[] key;

    private GitHubHostSecret(byte[] key) => this.key = key;

    /// <summary>One that lasts as long as the process: nothing sealed with it is known after a restart.</summary>
    public static GitHubHostSecret OfThisProcess() => Process;

    private static readonly GitHubHostSecret Process = new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    /// <summary>The installation's own, read from <paramref name="dataFolder"/> or made there the first time. One that can't be read or made is one of this process alone.</summary>
    public static GitHubHostSecret Kept(string dataFolder)
    {
        var path = Path.Combine(dataFolder, FileName);
        for (var go = 0; go < 3; go++)
        {
            try
            {
                if (File.Exists(path))
                {
                    var text = File.ReadAllText(path).Trim();
                    if (text.Length == 64 && text.All(char.IsAsciiHexDigit)) return new(Convert.FromHexString(text));
                    return new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));   // not what was written here: never gone by, and never written over
                }
                Directory.CreateDirectory(dataFolder);
                var made = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(Encoding.ASCII.GetBytes(Convert.ToHexStringLower(made)));
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                return new(made);
            }
            catch (IOException) { }   // another window made it in the same moment: read theirs
            catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or NotSupportedException) { break; }
        }
        return new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    }

    private string Of(GitHubKeptPage p)
    {
        var said = new JsonArray(p.Host, p.Repository, p.Resource, p.Principal, p.Page, p.Url, p.ETag, p.Digest, p.Next);
        // When it was read is under the seal where it is said; a page from before it was said has the seal it had.
        if (p.ReadAt is { } readAt) said.Add(new DateTimeOffset(DateTime.SpecifyKind(readAt, DateTimeKind.Utc)).ToUnixTimeSeconds());
        return Hmac(said.ToJsonString());
    }

    private string Hmac(string said)
    {
        return "hmac-sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(key, Encoding.UTF8.GetBytes("llamatree.github.page\n" + said)));
    }

    /// <summary>The page with this installation's seal on it: over where it is, who read it, its validator and its body's digest.</summary>
    public GitHubKeptPage Seal(GitHubKeptPage page) => page with { Seal = Of(page) };

    /// <summary>Whether the page has this installation's seal for exactly what it says.</summary>
    public bool Sealed(GitHubKeptPage page) =>
        page.Seal is { } seal && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Of(page)), Encoding.UTF8.GetBytes(seal));
}
