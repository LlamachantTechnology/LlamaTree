using System.Text.Json;
using System.Text.Json.Serialization;
using LlamaTree.Platform;

namespace LlamaTree.Relay;

/// <summary>
/// A rule about sessions messaging others: <see cref="From"/> is a session id, or <see cref="RelayPolicy.Anyone"/> for
/// every session (the global level); <see cref="To"/> is a session id,
/// <see cref="RelayPolicy.SameProject"/> (any session in its project) or <see cref="RelayPolicy.Anyone"/> (any session).
/// </summary>
internal sealed record RelayRule(string From, string To, RelayDecision Decision);

[JsonConverter(typeof(JsonStringEnumConverter<RelayDecision>))]
internal enum RelayDecision { Ask, Allow, Deny }

/// <summary>
/// Which session may message which, kept in relay.json. A message from A to B follows the most specific rule A has:
/// for B itself, then for any session in A's project (when B is in it), then for any session; then the same two for every
/// session (the global rules, from <see cref="Anyone"/>); with none, you're asked.
/// Rules go one way: A may message B says nothing about B messaging A. Thread safe.
/// </summary>
internal sealed class RelayPolicy
{
    public const string SameProject = "project";
    public const string Anyone = "*";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string? path;
    private readonly Lock gate = new();
    private List<RelayRule> rules;
    private bool paused;

    /// <summary>
    /// relay.json is there but hasn't been read (locked, no access), so it may hold your rules and isn't saved over:
    /// it's read again before the next change (see <see cref="Reread"/>). <see cref="unsaved"/> are the changes made meanwhile.
    /// </summary>
    private bool unread;
    private readonly List<Action> unsaved = [];

    /// <param name="path">Where the rules are kept; null keeps them in memory only (tests).</param>
    public RelayPolicy(string? path)
    {
        this.path = path;
        var damaged = false;
        (rules, paused) = path == null ? (new List<RelayRule>(), false) : Load(path, out damaged);
        unread = damaged && File.Exists(path);
        // Kept, so it's still paused after a restart (the damaged file is set aside by now); one that couldn't be read is left alone.
        if (damaged && !unread) Save();
    }

    /// <summary>Raised after any change, on whichever thread made it.</summary>
    public event Action? Changed;

    /// <summary>While paused no session can message another, whatever the rules say.</summary>
    public bool Paused
    {
        get { lock (gate) return paused; }
        set
        {
            lock (gate)
            {
                if (paused == value) return;
                Change(() => paused = value);   // resumed, with the rules the file holds if it can be read by now
            }
            Changed?.Invoke();
        }
    }

    public List<RelayRule> Rules()
    {
        lock (gate) return [.. rules];
    }

    /// <summary>What a message from <paramref name="from"/> to <paramref name="to"/> gets, and the rule that says so (null: none, so ask).</summary>
    public (RelayDecision Decision, RelayRule? Rule) Decide(string from, string to, bool sameProject)
    {
        lock (gate)
        {
            RelayRule? Find(string f, string t) => rules.FirstOrDefault(r => r.From == f && r.To == t);
            var rule = Find(from, to)
                ?? (sameProject ? Find(from, SameProject) : null)
                ?? Find(from, Anyone)
                ?? (sameProject ? Find(Anyone, SameProject) : null)
                ?? Find(Anyone, Anyone);
            return (rule?.Decision ?? RelayDecision.Ask, rule);
        }
    }

    /// <summary>Sets the rule from → to; <see cref="RelayDecision.Ask"/> removes it, so the next one down decides.</summary>
    public void Set(string from, string to, RelayDecision decision)
    {
        if (!Valid(from, to)) throw new ArgumentException("A rule is from a session (or every session, \"*\") to another session, \"project\" or \"*\".");
        lock (gate)
        {
            Change(() =>
            {
                rules.RemoveAll(r => r.From == from && r.To == to);
                if (decision != RelayDecision.Ask) rules.Add(new RelayRule(from, to, decision));
            });
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Makes a change of yours and saves it. A file that couldn't be read at the start is read again first: readable
    /// now, its rules and pause are the ones (not what stood in for them), with the changes made meanwhile on top, so
    /// nothing you took back since comes back. Still unreadable, it stays as it is and nothing is saved (see
    /// <see cref="Save"/>). Under the gate.
    /// </summary>
    private void Change(Action change)
    {
        if (unread) Reread();
        change();
        if (unread) unsaved.Add(change);
        Save();
    }

    private void Reread()
    {
        var kept = Read(path!, out var damaged);
        if (damaged && File.Exists(path)) return;
        unread = false;
        if (kept is { } k)
        {
            (rules, paused) = k;
            foreach (var change in unsaved) change();
        }
        unsaved.Clear();   // (set aside as damaged, or gone: what's here is saved as it is)
    }

    /// <summary>Drops every rule from or to sessions no longer in <paramref name="sessions"/>.</summary>
    public void KeepSessions(IEnumerable<string> sessions)
    {
        var keep = sessions.ToHashSet();
        lock (gate)
        {
            if (rules.RemoveAll(r => (r.From != Anyone && !keep.Contains(r.From)) || (r.To is not (SameProject or Anyone) && !keep.Contains(r.To))) == 0) return;
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>From a session or every session; to another session, a project or anyone (every session to one session isn't a rule).</summary>
    private static bool Valid(string? from, string? to) =>
        !string.IsNullOrEmpty(from) && !string.IsNullOrEmpty(to) && from != SameProject && (from == Anyone ? to is SameProject or Anyone : from != to);

    private sealed record Saved(bool? Paused, List<RelayRule> Rules);

    private static (List<RelayRule>, bool) Load(string path, out bool damaged)
    {
        // A damaged file is set aside and loses the rules: every session asks again, which is the safe way round (so not
        // the older copy, which could hold a rule since taken back). Null rules are dropped.
        if (Read(path, out damaged) is { } kept) return kept;
        if (!damaged) return ([], false);
        // Whether you had paused the agents is lost with it: paused, until you resume them.
        const string told = "relay.json couldn't be read, so agents are paused (no messages between sessions, and none starting or driving another) until you resume them.";
        AppLog.Warn(told);
        JsonFile.Note(told);
        return ([], true);
    }

    /// <summary>What the file holds; null when there's no file, or it's <paramref name="damaged"/>.</summary>
    private static (List<RelayRule> Rules, bool Paused)? Read(string path, out bool damaged)
    {
        var s = JsonFile.Read<Saved>(path, out damaged, Options, useBackup: false);
        // A file that holds null, or an object without its rules ({}), isn't one this wrote (no rules is "rules": []):
        // what it held isn't known either.
        if (!damaged && s?.Rules == null && File.Exists(path))
        {
            damaged = true;
            JsonFile.SetAside(path);
        }
        if (damaged || s?.Rules == null) return null;
        // Every file this writes says whether agents are paused: one that doesn't isn't one this wrote, so paused, until you resume them.
        if (s.Paused == null)
        {
            const string told = "relay.json doesn't say whether agents are paused, so they are (no messages between sessions, and none starting or driving another) until you resume them.";
            AppLog.Warn(told);
            JsonFile.Note(told);
        }
        return (s.Rules.Where(r => r != null && Valid(r.From, r.To) && r.Decision != RelayDecision.Ask)
            .DistinctBy(r => (r.From, r.To)).ToList(), s.Paused ?? true);
    }

    private void Save()
    {
        if (path == null) return;
        if (unread)
        {
            // It may hold the rules you set: writing these over it would lose them for good.
            AppLog.Warn("relay.json couldn't be read when LlamaTree started and still can't be, so it isn't saved over: this change lasts until LlamaTree closes.");
            return;
        }
        try
        {
            Platform.PrivateFiles.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new Saved(paused, rules), Options));
            File.Move(temp, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kept for this run; written next time something changes.
        }
    }
}
