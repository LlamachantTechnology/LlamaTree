using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Platform;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>What <see cref="JournalProjects"/> answers: the key of the journal to open, or why there is none to go by.</summary>
/// <param name="Key">The project's key: what <see cref="EngineeringJournal"/> is opened with. Null when refused.</param>
/// <param name="Code">Null, or <see cref="JournalCode.Unavailable"/>, <see cref="JournalCode.ProjectMoved"/>, <see cref="JournalCode.Damaged"/>, <see cref="JournalCode.Sealed"/>, <see cref="JournalCode.Busy"/>, or a refusal of what the person gave.</param>
/// <param name="Was">For <see cref="JournalCode.ProjectMoved"/>: the key of the journal this checkout had.</param>
/// <param name="Now">For <see cref="JournalCode.ProjectMoved"/>: the key its files give now, which the person's act names (<see cref="JournalActs.ProjectAs"/>).</param>
internal sealed record ProjectAnswer(string? Key, string? Code = null, string? Why = null, string? Was = null, string? Now = null, IReadOnlyList<string>? Old = null, long Revision = 0)
{
    public bool Ok => Code == null;
}

/// <summary>
/// Which journal each main checkout has, remembered outside the checkout: in the profile's data folder, in one file
/// (<see cref="FileName"/>), sealed with the host's key where there is one. A project's key is made from what the
/// checkout's own Git files say (<see cref="EngineeringJournal.ProjectKey(string, string)"/>), and anything that
/// writes in the checkout can make them say something else: put the <c>.git</c> folder aside and leave a file that
/// names a made-up folder, and the project would quietly have another, empty journal. So the key a checkout was
/// first given is kept here, by the checkout's folder, and when its files later give another the answer is
/// <see cref="JournalCode.ProjectMoved"/>: no journal is gone by for it until the person says which it is
/// (<see cref="Say"/>): the same project, whose journal is carried over, or another, which starts anew.
/// </summary>
/// <remarks>
/// <para>The honest causes look the same and get the same question: <c>git init --separate-git-dir</c>, a Git folder
/// that was moved, a checkout replaced by another repository's. A folder that merely holds a config naming the
/// checkout back proves nothing here; only the person's word moves a checkout from one journal to another.</para>
/// <para>What is kept: a digest of the checkout's folder as the file system names it (never the path), the key its
/// files gave, and the key of its journal. Limits, stated: a checkout seen here for the first time is given the key
/// its files give, whatever they are; and with this file removed every checkout is seen for the first time, so a
/// checkout whose Git files were changed as well then has an empty journal, which gives no leave until the person
/// has acted (<see cref="JournalState.Unbegun"/>). Opened with a key, a file that is not sealed with it says
/// nothing and is not written over without the person (<see cref="JournalCode.Damaged"/>).</para>
/// </remarks>
internal sealed class JournalProjects
{
    public const string FileName = "engineering-journal-projects.json", LockName = "engineering-journal-projects.lock";
    private const string Kind = "llamatree-engineering-journal-projects";
    private const int MaxProjects = 2000, MaxActs = 200;

    private readonly string _folder;
    private readonly JournalSeal? _seal;
    private readonly TimeProvider _time;
    private readonly JournalFiles _files;

    public JournalProjects(string dataFolder, JournalSeal? seal = null, TimeProvider? time = null, JournalFiles? files = null) =>
        (_folder, _seal, _time, _files) = (dataFolder, seal, time ?? TimeProvider.System, files ?? new JournalFiles());

    public string Path => System.IO.Path.Combine(_folder, FileName);

    private sealed record Entry(string Checkout, string Identity, string Journal);
    private sealed record Kept(List<Entry> Projects, List<(string Id, DateTime At)> Acts, DateTime? High);

    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The checkout's folder as one name, by a digest: what its entry is found by.</summary>
    private static string Checkout(string mainCheckout)
    {
        var final = JournalPaths.Final(mainCheckout);
        return Digest("checkout\n" + (OperatingSystem.IsWindows() ? final.ToLowerInvariant() : final))[..40];
    }

    private JsonObject Said(Kept kept) => new()
    {
        ["schema"] = 1, ["kind"] = Kind,
        ["projects"] = new JsonArray([.. kept.Projects.OrderBy(p => p.Checkout, StringComparer.Ordinal).Select(p => (JsonNode)new JsonObject { ["checkout"] = p.Checkout, ["identity"] = p.Identity, ["journal"] = p.Journal })]),
        ["acts"] = new JsonArray([.. kept.Acts.Select(a => (JsonNode)new JsonObject { ["id"] = a.Id, ["at"] = FactRules.Time(a.At) })]),
        ["high"] = kept.High is { } high ? FactRules.Time(high) : null,
    };

    private string Seal(JsonObject said) => JournalState.SealOf(_seal!.Key, "projects\n" + Canonical.Digest(Kind, said));

    /// <summary>What is kept; with a problem's code when the file is there and says nothing that can be gone by.</summary>
    private (Kept? Kept, string? Code, string? Why) Load()
    {
        const string unreadable = "What is remembered of which journal each checkout has can't be read, or is not sealed with this host's key. No checkout is given a journal on it; the person says which project a checkout is, which writes it anew for that checkout.";
        try
        {
            if (!File.Exists(Path)) return (new Kept([], [], null), null, null);
            if (new FileInfo(Path).Length > FactObject.MaxBytes) return (null, JournalCode.Damaged, unreadable);
            using var doc = JsonDocument.Parse(File.ReadAllText(Path));
            var o = doc.RootElement;
            static string? Text(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 and <= 100 } s ? s : null;
            static DateTime? Time(JsonElement of, string name) =>
                Text(of, name) is { } t && DateTime.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at.ToUniversalTime() : null;
            if (o.ValueKind != JsonValueKind.Object || Text(o, "kind") != Kind || !o.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != 1
                || !o.TryGetProperty("projects", out var projects) || projects.ValueKind != JsonValueKind.Array || projects.GetArrayLength() > MaxProjects
                || !o.TryGetProperty("acts", out var acts) || acts.ValueKind != JsonValueKind.Array || acts.GetArrayLength() > 4 * MaxActs)
                return (null, JournalCode.Damaged, unreadable);
            var kept = new Kept([], [], Time(o, "high"));
            foreach (var p in projects.EnumerateArray())
            {
                if (Text(p, "checkout") is not { } checkout || Text(p, "identity") is not { } identity || Text(p, "journal") is not { } journal || kept.Projects.Any(e => e.Checkout == checkout)) return (null, JournalCode.Damaged, unreadable);
                kept.Projects.Add(new Entry(checkout, identity, journal));
            }
            foreach (var a in acts.EnumerateArray())
            {
                if (Text(a, "id") is not { } id || Time(a, "at") is not { } at) return (null, JournalCode.Damaged, unreadable);
                kept.Acts.Add((id, at));
            }
            var seal = Text(o, "seal");
            if (_seal == null)
                return seal == null ? (kept, null, null)
                    : (null, JournalCode.Sealed, "What is remembered of which journal each checkout has is sealed with a host's key, and was opened here without one. It is neither read nor written this way.");
            // With a key, nothing unsealed is gone by.
            return seal != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(seal), Encoding.UTF8.GetBytes(Seal(Said(kept)))) ? (kept, null, null) : (null, JournalCode.Damaged, unreadable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException or NotSupportedException)
        {
            return (null, JournalCode.Damaged, unreadable);
        }
    }

    private void Save(Kept kept)
    {
        var said = Said(kept);
        if (_seal != null) said["seal"] = Seal(Said(kept));
        _files.MakeFolder(_folder);
        var temp = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, said.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        try { File.Move(temp, Path, overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (Exception inner) when (inner is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private ProjectAnswer Locked(Func<ProjectAnswer> work)
    {
        try
        {
            _files.MakeFolder(_folder);
            var path = System.IO.Path.Combine(_folder, LockName);
            IDisposable? held = null;
            for (var i = 0; i < 200 && (held = _files.Lock(path)) == null; i++) Thread.Sleep(15);
            if (held == null) return new ProjectAnswer(null, JournalCode.Busy, "Another window or process is changing what is remembered of the checkouts' journals. Ask again.");
            using (held) return work();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ProjectAnswer(null, JournalCode.NotSaved, "What is remembered of the checkouts' journals could not be read or written, so no journal is gone by for this checkout just now.");
        }
    }

    /// <summary>
    /// The key of the journal for <paramref name="repository"/> (a folder in the main checkout or in a worktree of
    /// it), whose main checkout the host knows to be <paramref name="mainCheckout"/>. A checkout seen for the first
    /// time is remembered with the key its files give.
    /// </summary>
    public ProjectAnswer For(string repository, string mainCheckout)
    {
        if (!EngineeringJournal.TryProjectKey(repository, mainCheckout, out var key, out var why)) return new ProjectAnswer(null, JournalCode.Unavailable, why);
        string checkout;
        try { checkout = Checkout(mainCheckout); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return new ProjectAnswer(null, JournalCode.Unavailable, "The main checkout's folder can't be found by its own name."); }
        return Locked(() =>
        {
            var (kept, code, problem) = Load();
            if (kept == null) return new ProjectAnswer(null, code, problem, Now: key);
            if (kept.Projects.FirstOrDefault(p => p.Checkout == checkout) is not { } entry)
            {
                if (kept.Projects.Count >= MaxProjects) return new ProjectAnswer(null, JournalCode.Full, $"The journals of {MaxProjects} checkouts are remembered, which is as many as there may be.");
                kept.Projects.Add(new Entry(checkout, key!, key!));
                Save(kept);
                return new ProjectAnswer(key);
            }
            return entry.Identity == key ? new ProjectAnswer(entry.Journal)
                : new ProjectAnswer(null, JournalCode.ProjectMoved,
                    "This checkout had a journal, and its Git files now say it is another repository than the one that journal was kept for: its Git folder was moved or kept apart, the checkout was replaced, or something wrote in it. No journal is gone by for it until the person says which it is: the same project, whose journal is carried over, or another, which starts anew.",
                    Was: entry.Journal, Now: key);
        });
    }

    /// <summary>
    /// The person says which project a main checkout is, after <see cref="JournalCode.ProjectMoved"/> (or where what
    /// was remembered can't be read): with <paramref name="carryOver"/> it is the project it was, and goes on with
    /// the journal it had; without, it is another, and has the journal its files give (a new one, or that
    /// repository's own). Only the person: <paramref name="by"/> is made for <see cref="JournalActs.ProjectIs"/> on
    /// <see cref="JournalActs.ProjectAs"/> of the key the files give now (<see cref="ProjectAnswer.Now"/>), is good
    /// for two minutes and for one use.
    /// </summary>
    // (A shape only, for the tests of the eighth review: nothing goes by it yet.)
    public ProjectAnswer SetTime(JournalPerson by) => new(null, JournalCode.Invalid, "The time is not set back yet.");
    public ProjectAnswer Retire(string journal, JournalPerson by) => new(null, JournalCode.Invalid, "No journal is said to be nobody's yet.");

    public ProjectAnswer Say(string mainCheckout, bool carryOver, JournalPerson by, string? from = null)
    {
        if (by == null) return new ProjectAnswer(null, JournalCode.PersonOnly, "Which project a checkout is, is the person's to say, with what the window's own controls made when the person acted.");
        if (!EngineeringJournal.TryProjectKey(mainCheckout, mainCheckout, out var key, out var why)) return new ProjectAnswer(null, JournalCode.Unavailable, why);
        if (by.Act != JournalActs.ProjectIs || by.Subject != JournalActs.ProjectAs(key!, carryOver))
            return new ProjectAnswer(null, JournalCode.Invalid, "What the window's controls made when the person acted is of another act, or for another answer about this checkout. It is taken only for what it names.");
        string checkout;
        try { checkout = Checkout(mainCheckout); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return new ProjectAnswer(null, JournalCode.Unavailable, "The main checkout's folder can't be found by its own name."); }
        return Locked(() =>
        {
            var (kept, code, problem) = Load();
            if (code == JournalCode.Sealed) return new ProjectAnswer(null, code, problem);
            // What can't be read is written anew by the person's word, for this checkout: there is then nothing to carry over.
            if (kept == null)
            {
                if (carryOver) return new ProjectAnswer(null, JournalCode.WrongState, "What this checkout's journal was is not known any more, so there is none to carry over. The person says it starts anew, or puts back what was remembered.");
                if (File.Exists(Path) && JsonFile.Quarantine(Path) == null) return new ProjectAnswer(null, JournalCode.NotSaved, "What was remembered could not be set aside, so it was left where it is.");
                kept = new Kept([], [], null);
            }
            var now = _time.GetUtcNow().UtcDateTime;
            var reference = kept.High is { } high && high > now ? high : now;
            var age = reference - by.At;
            if (age > EngineeringJournal.PersonActFor || age < -EngineeringJournal.PersonActFor || kept.Acts.Any(a => a.Id == by.Id))
                return new ProjectAnswer(null, JournalCode.PersonActSpent, "What the window's controls made when the person acted is more than two minutes old, or was used already. The person acts again.");
            var entry = kept.Projects.FirstOrDefault(p => p.Checkout == checkout);
            if (carryOver && entry == null) return new ProjectAnswer(null, JournalCode.WrongState, "Nothing is remembered of a journal for this checkout, so there is none to carry over.");
            var journal = carryOver ? entry!.Journal : key!;
            kept.Projects.RemoveAll(p => p.Checkout == checkout);
            kept.Projects.Add(new Entry(checkout, key!, journal));
            var latest = by.At > reference ? by.At : reference;
            kept.Acts.Add((by.Id, by.At));
            if (kept.Acts.Count > MaxActs) kept.Acts.RemoveAll(a => latest - a.At > EngineeringJournal.PersonActFor);
            if (kept.Acts.Count > 4 * MaxActs) return new ProjectAnswer(null, JournalCode.Full, "More was said by the person in two minutes than is kept. Try again shortly.");
            Save(kept with { High = latest });
            return new ProjectAnswer(journal);
        });
    }
}
