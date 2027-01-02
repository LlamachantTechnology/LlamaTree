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
/// <param name="Was">For <see cref="JournalCode.ProjectMoved"/>: the key of the journal this checkout had. For <see cref="JournalCode.ProjectsLost"/>: the key its files give now, where a journal of that very name is among the old ones; null where none is.</param>
/// <param name="Now">For <see cref="JournalCode.ProjectMoved"/> and <see cref="JournalCode.ProjectsLost"/>: the key its files give now, which the person's act names (<see cref="JournalActs.ProjectAs"/>, <see cref="JournalActs.ProjectFrom"/>).</param>
/// <param name="Old">For <see cref="JournalCode.ProjectsLost"/>: the journals that are there and are named for no checkout, each by its folder's name (a key). The first fifty.</param>
/// <param name="Revision">How many times what is remembered was changed: what the person's act says it saw (<see cref="JournalPerson.Seen"/>) and what setting the time back is made for (<see cref="JournalActs.TimeAt"/>).</param>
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
/// <para>With a key, a checkout that is not remembered is seen for the first time only where no journal lies in the
/// data folder that is named for no checkout. Where one does (this file was removed, or was set aside as unreadable
/// and written anew for another checkout), the checkout may be the one that journal was kept for, with its Git
/// files changed as well: the answer is <see cref="JournalCode.ProjectsLost"/> with those journals by their
/// folders' names, and the person says which it is (<see cref="Say"/>: one of them, carried over; or none, and
/// it starts with the journal its files give). A journal that is nobody's any more is said to be so once
/// (<see cref="Retire"/>) and is not asked about again. Without a key nothing here is proof of anything, and a
/// checkout that is not remembered is seen for the first time as before.</para>
/// <para>An entry that names a journal by anything but a key (a path, written by hand) makes the file one that
/// can't be gone by (<see cref="JournalCode.Damaged"/>); it never reaches a journal's constructor.</para>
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
    private sealed record Kept(List<Entry> Projects, List<(string Id, DateTime At)> Acts, DateTime? High)
    {
        /// <summary>Journals that are there and are nobody's any more, by the person's word: not asked about again.</summary>
        public List<string> Retired { get; init; } = [];
        public long Revision { get; init; }
        /// <summary>As <see cref="JournalState.PersonTimeSetAt"/> and <see cref="JournalState.PersonTimeWas"/>.</summary>
        public long? TimeSetAt { get; init; }
        public DateTime? TimeWas { get; init; }
    }

    private const int MaxOld = 50;

    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The checkout's folder as one name, by a digest: what its entry is found by.</summary>
    private static string Checkout(string mainCheckout)
    {
        var final = JournalPaths.Final(mainCheckout);
        return Digest("checkout\n" + (OperatingSystem.IsWindows() ? final.ToLowerInvariant() : final))[..40];
    }

    private JsonObject Said(Kept kept)
    {
        var o = new JsonObject
        {
            ["schema"] = 1, ["kind"] = Kind,
            ["projects"] = new JsonArray([.. kept.Projects.OrderBy(p => p.Checkout, StringComparer.Ordinal).Select(p => (JsonNode)new JsonObject { ["checkout"] = p.Checkout, ["identity"] = p.Identity, ["journal"] = p.Journal })]),
            ["acts"] = new JsonArray([.. kept.Acts.Select(a => (JsonNode)new JsonObject { ["id"] = a.Id, ["at"] = FactRules.Time(a.At) })]),
            ["high"] = kept.High is { } high ? FactRules.Time(high) : null,
        };
        if (kept.Revision > 0) o["revision"] = kept.Revision;
        if (kept.Retired.Count > 0) o["retired"] = new JsonArray([.. kept.Retired.Order(StringComparer.Ordinal).Select(r => (JsonNode)r)]);
        if (kept.TimeSetAt != null) o["timeSetAt"] = kept.TimeSetAt.Value;
        if (kept.TimeWas != null) o["timeWas"] = FactRules.Time(kept.TimeWas.Value);
        return o;
    }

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
            static long? Number(JsonElement of, string name) => !of.TryGetProperty(name, out var v) ? 0 : v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n is >= 0 and <= JournalState.MaxNumber ? n : null;
            if (Number(o, "revision") is not { } revision || Number(o, "timeSetAt") is not { } timeSetAt) return (null, JournalCode.Damaged, unreadable);
            var kept = new Kept([], [], Time(o, "high")) { Revision = revision, TimeSetAt = o.TryGetProperty("timeSetAt", out _) ? timeSetAt : null, TimeWas = Time(o, "timeWas") };
            if (o.TryGetProperty("retired", out var retired))
            {
                if (retired.ValueKind != JsonValueKind.Array || retired.GetArrayLength() > MaxProjects) return (null, JournalCode.Damaged, unreadable);
                foreach (var r in retired.EnumerateArray())
                {
                    if (r.ValueKind != JsonValueKind.String || r.GetString() is not { } name || !EngineeringJournal.IsProject(name)) return (null, JournalCode.Damaged, unreadable);
                    kept.Retired.Add(name);
                }
            }
            foreach (var p in projects.EnumerateArray())
            {
                if (Text(p, "checkout") is not { } checkout || Text(p, "identity") is not { } identity || Text(p, "journal") is not { } journal || kept.Projects.Any(e => e.Checkout == checkout)) return (null, JournalCode.Damaged, unreadable);
                // A journal is named by a key. Anything else here (a path, written by hand) is not gone by, and never reaches a journal.
                if (!EngineeringJournal.IsProject(journal) || !EngineeringJournal.IsProject(identity)) return (null, JournalCode.Damaged, unreadable);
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

    private Kept Save(Kept kept)
    {
        kept = kept with { Revision = kept.Revision + 1 };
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
        return kept;
    }

    /// <summary>The journals that lie in the data folder and are named for no checkout, nor said to be nobody's: by their folders' names, the first <see cref="MaxOld"/>.</summary>
    private List<string> Unnamed(Kept kept)
    {
        var root = System.IO.Path.Combine(_folder, EngineeringJournal.FolderName);
        var named = kept.Projects.Select(p => p.Journal).Concat(kept.Retired).ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        try
        {
            if (!Directory.Exists(root)) return [];
            // A folder with a journal's file or its copy in it: one that was only ever locked holds nothing that could be lost.
            return [.. Directory.EnumerateDirectories(root).Select(d => (Folder: d, Name: System.IO.Path.GetFileName(d)))
                .Where(d => EngineeringJournal.IsProject(d.Name) && !named.Contains(d.Name) && Directory.EnumerateFiles(d.Folder, EngineeringJournal.FileName + "*").Any())
                .Select(d => d.Name).Order(StringComparer.Ordinal).Take(MaxOld)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// Why what the person did is not taken now, or null: it is of another time than now, was used, or (see
    /// <see cref="JournalCode.TimeAhead"/>) the latest time the person was seen to act here is ahead of the clock.
    /// </summary>
    private ProjectAnswer? NotTaken(Kept kept, JournalPerson by, DateTime now, bool setsTime = false)
    {
        var age = now - by.At;
        if (age > EngineeringJournal.PersonActFor || age < -EngineeringJournal.PersonActFor || kept.Acts.Any(a => a.Id == by.Id))
            return new ProjectAnswer(null, JournalCode.PersonActSpent, "What the window's controls made when the person acted is more than two minutes from now by this computer's clock, or was used already. The person acts again.", Revision: kept.Revision);
        if (setsTime) return null;
        if (kept.High is { } high && high - by.At > EngineeringJournal.PersonActFor)
            return new ProjectAnswer(null, JournalCode.TimeAhead,
                $"The latest time the person was seen to act on what is remembered of the checkouts' journals ({FactRules.Time(high)}) is ahead of this computer's clock ({FactRules.Time(now)}) by more than the two minutes an act is good for: the clock was ahead once, or is behind now. So that nothing old is taken as new, nothing the person says here is taken while that is so. To go on: where this computer's clock is right, the person sets that time back (SetTime, with what the window's controls make for that at the revision given here), and acts again.",
                Revision: kept.Revision);
        if (kept.TimeSetAt is { } setAt && (by.Seen ?? -1) < setAt && kept.TimeWas is { } was && now - was <= EngineeringJournal.PersonActFor)
            return new ProjectAnswer(null, JournalCode.PersonActSpent, $"What the window's controls made when the person acted does not say that it was made since the time here was set back (at revision {setAt}): it was made before that, or by a control that did not say which revision the window had read (JournalPerson.Seen). The person acts again.", Revision: kept.Revision);
        return null;
    }

    /// <summary>What the person did, kept as used, with the latest time the person was seen to act.</summary>
    private static Kept Used(Kept kept, JournalPerson by, DateTime now, out bool full)
    {
        var reference = kept.High is { } high && high > now ? high : now;
        var latest = by.At > reference ? by.At : reference;
        kept.Acts.Add((by.Id, by.At));
        if (kept.Acts.Count > MaxActs) kept.Acts.RemoveAll(a => latest - a.At > EngineeringJournal.PersonActFor && a.Id != by.Id);
        full = kept.Acts.Count > 4 * MaxActs;
        return kept with { High = latest };
    }

    /// <summary>
    /// The person sets the time here back to this computer's clock: the way on after <see cref="JournalCode.TimeAhead"/>.
    /// As <see cref="EngineeringJournal.SetPersonTime"/>: <paramref name="by"/> is made now for
    /// <see cref="JournalActs.PersonTime"/> on <see cref="JournalActs.TimeAt"/> of the revision an answer here gave
    /// (<see cref="ProjectAnswer.Revision"/>), and from then on what the person says here must say it saw that
    /// revision or a later one (<see cref="JournalPerson.Seen"/>) until the clock has passed the time it had been at.
    /// </summary>
    public ProjectAnswer SetTime(JournalPerson by)
    {
        if (by == null) return new ProjectAnswer(null, JournalCode.PersonOnly, "Setting the time back is the person's to do, with what the window's own controls made when the person acted.");
        return Locked(() =>
        {
            var (kept, code, problem) = Load();
            if (kept == null) return new ProjectAnswer(null, code, problem);
            if (by.Act != JournalActs.PersonTime || by.Subject != JournalActs.TimeAt(kept.Revision))
                return new ProjectAnswer(null, JournalCode.Invalid, "What the window's controls made when the person acted is of another act, or for another revision of what is remembered. It is taken only for what it names.", Revision: kept.Revision);
            var now = _time.GetUtcNow().UtcDateTime;
            if (NotTaken(kept, by, now, setsTime: true) is { } not) return not;
            if (kept.High is not { } high || high - now <= EngineeringJournal.PersonActFor) return new ProjectAnswer(null, Revision: kept.Revision);
            kept = Used(kept with { High = now, TimeSetAt = kept.Revision + 1, TimeWas = kept.TimeWas is { } was && was > high ? was : high }, by, now, out _);
            return new ProjectAnswer(null, Revision: Save(kept).Revision);
        });
    }

    /// <summary>
    /// The person says that an old journal is nobody's any more (<see cref="JournalCode.ProjectsLost"/>,
    /// <see cref="ProjectAnswer.Old"/>): it is not asked about again. Its files stay where they are.
    /// <paramref name="by"/> is made for <see cref="JournalActs.RetireJournal"/> on the journal's folder name.
    /// </summary>
    public ProjectAnswer Retire(string journal, JournalPerson by)
    {
        if (by == null) return new ProjectAnswer(null, JournalCode.PersonOnly, "Whose an old journal is, is the person's to say, with what the window's own controls made when the person acted.");
        if (!EngineeringJournal.IsProject(journal) || by.Act != JournalActs.RetireJournal || by.Subject != journal)
            return new ProjectAnswer(null, JournalCode.Invalid, "What the window's controls made when the person acted is of another act, or of another journal. It is taken only for what it names.");
        return Locked(() =>
        {
            var (kept, code, problem) = Load();
            if (kept == null) return new ProjectAnswer(null, code, problem);
            var now = _time.GetUtcNow().UtcDateTime;
            if (NotTaken(kept, by, now) is { } not) return not;
            if (kept.Retired.Contains(journal)) return new ProjectAnswer(null, Revision: kept.Revision);
            if (!Unnamed(kept).Contains(journal) || kept.Retired.Count >= MaxProjects)
                return new ProjectAnswer(null, JournalCode.WrongState, "That is not a journal that lies here named for no checkout.", Revision: kept.Revision);
            kept.Retired.Add(journal);
            kept = Used(kept, by, now, out var full);
            if (full) return new ProjectAnswer(null, JournalCode.Full, "More was said by the person in two minutes than is kept. Try again shortly.", Revision: kept.Revision);
            return new ProjectAnswer(null, Revision: Save(kept).Revision);
        });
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
                // With a key: not "first seen" while a journal lies here that is named for no checkout. This checkout may be the one it was kept for.
                if (_seal != null && Unnamed(kept) is { Count: > 0 } old)
                    return new ProjectAnswer(null, JournalCode.ProjectsLost,
                        $"Nothing is remembered of a journal for this checkout, and {(old.Count == 1 ? "a journal lies" : "journals lie")} here that {(old.Count == 1 ? "is" : "are")} named for no checkout ({string.Join(", ", old.Take(5))}{(old.Count > 5 ? ", …" : "")}): what was remembered was removed or written anew, and this checkout may be the one such a journal was kept for (where its Git files were changed as well, they would not say so). No journal is gone by for it until the person says which it is: one of those, which is carried over, or none of them, and it has the journal its files give.",
                        // (Where the key its files give is the name of one of them, that is said: it is the one to offer first.)
                        Was: Unnamed(kept with { Projects = [.. kept.Projects.Where(p => p.Journal != key)], Retired = [.. kept.Retired.Where(r => r != key)] }).Contains(key!) || old.Contains(key!) ? key : null, Now: key, Old: old, Revision: kept.Revision);
                kept.Projects.Add(new Entry(checkout, key!, key!));
                return new ProjectAnswer(key, Revision: Save(kept).Revision);
            }
            return entry.Identity == key ? new ProjectAnswer(entry.Journal, Revision: kept.Revision)
                : new ProjectAnswer(null, JournalCode.ProjectMoved,
                    "This checkout had a journal, and its Git files now say it is another repository than the one that journal was kept for: its Git folder was moved or kept apart, the checkout was replaced, or something wrote in it. No journal is gone by for it until the person says which it is: the same project, whose journal is carried over, or another, which starts anew.",
                    Was: entry.Journal, Now: key, Revision: kept.Revision);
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
    /// <param name="from">
    /// After <see cref="JournalCode.ProjectsLost"/>: the old journal this checkout goes on with, by its folder's name
    /// (one of <see cref="ProjectAnswer.Old"/>), with <paramref name="carryOver"/>. <paramref name="by"/> is then made
    /// for <see cref="JournalActs.ProjectFrom"/> of the key the files give now and that name.
    /// </param>
    public ProjectAnswer Say(string mainCheckout, bool carryOver, JournalPerson by, string? from = null)
    {
        if (by == null) return new ProjectAnswer(null, JournalCode.PersonOnly, "Which project a checkout is, is the person's to say, with what the window's own controls made when the person acted.");
        if (from != null && (!carryOver || !EngineeringJournal.IsProject(from))) return new ProjectAnswer(null, JournalCode.Invalid, "An old journal a checkout goes on with is named by its folder's name, and is carried over.");
        if (!EngineeringJournal.TryProjectKey(mainCheckout, mainCheckout, out var key, out var why)) return new ProjectAnswer(null, JournalCode.Unavailable, why);
        if (by.Act != JournalActs.ProjectIs || by.Subject != (from != null ? JournalActs.ProjectFrom(key!, from) : JournalActs.ProjectAs(key!, carryOver)))
            return new ProjectAnswer(null, JournalCode.Invalid, "What the window's controls made when the person acted is of another act, or for another answer about this checkout. It is taken only for what it names.");
        string checkout;
        try { checkout = Checkout(mainCheckout); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return new ProjectAnswer(null, JournalCode.Unavailable, "The main checkout's folder can't be found by its own name."); }
        return Locked(() =>
        {
            var (kept, code, problem) = Load();
            if (code == JournalCode.Sealed) return new ProjectAnswer(null, code, problem);
            // What can't be read is written anew by the person's word, for this checkout: there is then nothing remembered to carry over
            // (an old journal that lies here can still be named).
            if (kept == null)
            {
                if (carryOver && from == null) return new ProjectAnswer(null, JournalCode.WrongState, "What this checkout's journal was is not known any more, so there is none to carry over. The person says it starts anew, names the old journal it goes on with, or puts back what was remembered.");
                if (File.Exists(Path) && JsonFile.Quarantine(Path) == null) return new ProjectAnswer(null, JournalCode.NotSaved, "What was remembered could not be set aside, so it was left where it is.");
                kept = new Kept([], [], null);
            }
            var now = _time.GetUtcNow().UtcDateTime;
            if (NotTaken(kept, by, now) is { } not) return not;
            var entry = kept.Projects.FirstOrDefault(p => p.Checkout == checkout);
            if (from != null && !Unnamed(kept).Contains(from, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
                return new ProjectAnswer(null, JournalCode.WrongState, "That is not a journal that lies here named for no checkout, so it is not this checkout's to go on with.", Revision: kept.Revision);
            if (carryOver && from == null && entry == null) return new ProjectAnswer(null, JournalCode.WrongState, "Nothing is remembered of a journal for this checkout, so there is none to carry over.", Revision: kept.Revision);
            var journal = from ?? (carryOver ? entry!.Journal : key!);
            kept.Projects.RemoveAll(p => p.Checkout == checkout);
            kept.Projects.Add(new Entry(checkout, key!, journal));
            kept = Used(kept, by, now, out var full);
            if (full) return new ProjectAnswer(null, JournalCode.Full, "More was said by the person in two minutes than is kept. Try again shortly.", Revision: kept.Revision);
            return new ProjectAnswer(journal, Revision: Save(kept).Revision);
        });
    }
}
