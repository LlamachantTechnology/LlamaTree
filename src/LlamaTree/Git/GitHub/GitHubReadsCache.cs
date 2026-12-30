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
internal sealed record GitHubKeptPage(string Host, string Repository, string Resource, string Principal, int Page, string Url, string ETag, string Digest, string Body, string? Next = null, string? Seal = null);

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
    /// and is read by nobody any more. <paramref name="by"/> when the person is doing it here and now (they need no lease for it): what
    /// the window's controls made when the person acted, never made by the caller.
    /// </summary>
    void Forget(string scope, JournalPerson? by);

    public const string Late = "late", NotOwner = "notOwner", NotSaved = "notSaved";
    /// <summary>Not kept because the person paused, stopped or forgot the watch the pages are of, a recovery holds it, or the journal keeps no such watch: whoever reads for it stops and looks at what the journal says.</summary>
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

    public void Forget(string scope, JournalPerson? by)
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
/// not a validator, not an address, not a word. When the pull request is unlinked the cursor is removed. (Before the
/// journal could remove one, a cursor was left with the value "v1 none none": one still there is read as no pages.)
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
        var parts = cursor.Value.Split(' ');
        return parts is ["v1", var id, var digest] && id != Nothing ? (cursor.Sequence, id, digest) : (cursor.Sequence, null, null);
    }

    public GitHubKept Load(string scope)
    {
        var (sequence, id, digest) = Cursor(scope);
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
                    p.TryGetProperty("seal", out var seal) && seal.ValueKind == JsonValueKind.String ? seal.GetString() : null)),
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
        string id = Nothing, digest = Nothing;
        try
        {
            // As many pages as one thing in the temporary store holds; the rest are read again next time.
            var list = new JsonArray();
            long size = 1000;
            foreach (var p in pages)
            {
                var one = new JsonObject
                {
                    ["host"] = p.Host, ["repository"] = p.Repository, ["resource"] = p.Resource, ["principal"] = p.Principal, ["page"] = p.Page, ["url"] = p.Url, ["etag"] = p.ETag, ["digest"] = p.Digest, ["body"] = p.Body, ["next"] = p.Next, ["seal"] = p.Seal,
                };
                var length = Encoding.UTF8.GetByteCount(one.ToJsonString());
                if (size + length + 1 > EngineeringTempStore.MaxEntry) continue;
                size += length + 1;
                list.Add(one);
            }
            var entry = Temp.Put(Purpose, Encoding.UTF8.GetBytes(new JsonObject { ["schema"] = 1, ["scope"] = scope, ["pages"] = list }.ToJsonString()), Lifetime);
            (id, digest) = (entry.Id, entry.Digest);
        }
        // The pages not being kept only means they are read again. The reading's number is kept all the same.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }

        // Written for the watch (the scope is its link's fingerprint): the journal refuses it once the person paused or stopped that watch.
        JournalAnswer answer;
        try { answer = Journal.Cursor(CursorName(scope), sequence, $"v1 {id} {digest}", new JournalWrite(Under: lease, Watch: scope)); }
        catch (JournalUnavailableException) { answer = new JournalAnswer(false, JournalCode.Unavailable, null, 0); }
        if (answer.Ok)
        {
            if (before.Id != null && before.Id != id) Temp.Remove(before.Id);
            return null;
        }
        if (id != Nothing) Temp.Remove(id);
        return answer.Code switch
        {
            JournalCode.Late => IGitHubPageStore.Late,
            JournalCode.LeaseLost => IGitHubPageStore.NotOwner,
            JournalCode.PausedByPerson or JournalCode.StoppedByPerson or JournalCode.ForgottenByPerson or JournalCode.PersonOnly or JournalCode.Unknown => IGitHubPageStore.Fenced,
            _ => IGitHubPageStore.NotSaved,
        };
    }

    /// <summary>Forgets the pages. The cursor stays as it is, with the number of the last reading: it names pages that are no longer there, which is read as none.</summary>
    public void Drop(string scope)
    {
        var (_, id, _) = Cursor(scope);
        if (id == null) return;
        try { Temp.Remove(id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Forgets the pages and removes the cursor (<see cref="EngineeringJournal.DropCursor"/>): as the person where the person is
    /// unlinking here (<paramref name="by"/>), who needs no lease and is not refused for a watch they stopped; under the lease where
    /// this window holds it and the journal keeps nothing of the watch any more (the person forgot it). For a watch the person stopped
    /// and that is still kept, the journal lets only the person remove it: the window the person unlinked in did.
    /// </summary>
    public void Forget(string scope, JournalPerson? by)
    {
        Drop(scope);
        var how = by != null ? JournalWrite.ByPerson(by) : Owner?.Lease is { } lease ? new JournalWrite(Under: lease) : null;
        if (how == null) return;
        try { Journal.DropCursor(CursorName(scope), how); }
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
        var said = new JsonArray(p.Host, p.Repository, p.Resource, p.Principal, p.Page, p.Url, p.ETag, p.Digest, p.Next).ToJsonString();
        return "hmac-sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(key, Encoding.UTF8.GetBytes("llamatree.github.page\n" + said)));
    }

    /// <summary>The page with this installation's seal on it: over where it is, who read it, its validator and its body's digest.</summary>
    public GitHubKeptPage Seal(GitHubKeptPage page) => page with { Seal = Of(page) };

    /// <summary>Whether the page has this installation's seal for exactly what it says.</summary>
    public bool Sealed(GitHubKeptPage page) =>
        page.Seal is { } seal && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Of(page)), Encoding.UTF8.GetBytes(seal));
}
