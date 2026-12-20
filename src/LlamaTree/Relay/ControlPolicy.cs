using System.Text.Json;
using System.Text.Json.Serialization;
using LlamaTree.Platform;

namespace LlamaTree.Relay;

/// <summary>What a session may do to other sessions, beyond messaging them (see <see cref="SessionControl"/>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ControlAbility>))]
internal enum ControlAbility
{
    /// <summary>Start new sessions (which it then controls). With no rule, you're asked each time.</summary>
    Spawn,

    /// <summary>Answer the permission prompts of the sessions it started. With no rule, it may.</summary>
    Answer,

    /// <summary>Close (remove from LlamaTree) the sessions it started, once their work is done. With no rule, it may.</summary>
    Close,
}

/// <summary>
/// A rule for one ability. <see cref="Scope"/> is a session id, "project:&lt;id&gt;" for every session in a project, or
/// <see cref="ControlPolicy.Everyone"/>.
/// </summary>
internal sealed record ControlRule(ControlAbility Ability, string Scope, RelayDecision Decision);

/// <summary>
/// Which session may start sessions and answer their prompts, kept in control.json. The most specific rule decides: the
/// session's own, then its project's, then everyone's; with none, starting a session asks you and answering prompts is
/// allowed. A session that was itself started by another goes only by its own rule for starting sessions, so a project
/// rule doesn't let sessions multiply: each generation needs your say. Thread safe.
/// </summary>
internal sealed class ControlPolicy
{
    public const string Everyone = "*";
    public const string ProjectPrefix = "project:";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string? path;
    private readonly Lock gate = new();
    private readonly List<ControlRule> rules;

    /// <summary>
    /// control.json is there but hasn't been read (locked, no access), so it may hold your rules and isn't saved over:
    /// it's read again before the next change (see <see cref="Reread"/>). <see cref="unsaved"/> are the changes made meanwhile.
    /// </summary>
    private bool unread;
    private readonly List<Action> unsaved = [];

    /// <param name="path">Where the rules are kept; null keeps them in memory only (tests).</param>
    public ControlPolicy(string? path)
    {
        this.path = path;
        rules = path == null ? [] : Load(path, out Damaged);
        unread = Damaged && File.Exists(path);
        // Kept, so it's still so after a restart (the damaged file is set aside by now); one that couldn't be read is left alone.
        if (Damaged && !unread) Save();
    }

    /// <summary>
    /// control.json was there but couldn't be read: the rules it held aren't known, so nobody may answer prompts or close
    /// sessions (see <see cref="Load"/>) until you say otherwise in Permissions.
    /// </summary>
    public readonly bool Damaged;

    /// <summary>Raised after any change, on whichever thread made it.</summary>
    public event Action? Changed;

    public static RelayDecision Default(ControlAbility ability) => ability == ControlAbility.Spawn ? RelayDecision.Ask : RelayDecision.Allow;

    public List<ControlRule> Rules()
    {
        lock (gate) return [.. rules];
    }

    /// <summary>What <paramref name="session"/> gets for <paramref name="ability"/>, and the rule that says so (null: none).</summary>
    /// <param name="startedByAnother">The session was started by another session (see the class summary).</param>
    public (RelayDecision Decision, ControlRule? Rule) Decide(ControlAbility ability, string session, string? project, bool startedByAnother = false)
    {
        lock (gate)
        {
            ControlRule? Find(string scope) => rules.FirstOrDefault(r => r.Ability == ability && r.Scope == scope);
            var rule = Find(session);
            if (rule == null && !(startedByAnother && ability == ControlAbility.Spawn))
                rule = (project != null ? Find(ProjectPrefix + project) : null) ?? Find(Everyone);
            return (rule?.Decision ?? Default(ability), rule);
        }
    }

    /// <summary>Sets the rule; <see cref="RelayDecision.Ask"/> removes it, so the next one down decides.</summary>
    public void Set(ControlAbility ability, string scope, RelayDecision decision)
    {
        if (string.IsNullOrWhiteSpace(scope) || scope == ProjectPrefix) throw new ArgumentException("A rule is for a session, \"project:<id>\" or \"*\".");
        lock (gate)
        {
            if (unread) Reread();
            void Change()
            {
                rules.RemoveAll(r => r.Ability == ability && r.Scope == scope);
                if (decision != RelayDecision.Ask) rules.Add(new ControlRule(ability, scope, decision));
            }
            Change();
            if (unread) unsaved.Add(Change);
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Reads again the file that couldn't be read at the start, before a change is saved. Readable now, its rules are
    /// the rules (not the ones stood in for them), with the changes made meanwhile on top, so nothing you took back
    /// since comes back. Still unreadable, it stays as it is and nothing is saved (see <see cref="Save"/>). Under the gate.
    /// </summary>
    private void Reread()
    {
        var kept = Read(path!, out var damaged);
        if (damaged && File.Exists(path)) return;
        unread = false;
        if (kept != null)
        {
            rules.Clear();
            rules.AddRange(kept);
            foreach (var change in unsaved) change();
        }
        unsaved.Clear();   // (set aside as damaged, or gone: what's here is saved as it is)
    }

    /// <summary>Drops the rules of sessions and projects no longer there.</summary>
    public void Keep(IEnumerable<string> sessions, IEnumerable<string> projects)
    {
        var keep = sessions.Concat(projects.Select(p => ProjectPrefix + p)).Append(Everyone).ToHashSet();
        lock (gate)
        {
            if (rules.RemoveAll(r => !keep.Contains(r.Scope)) == 0) return;
            Save();
        }
        Changed?.Invoke();
    }

    private static List<ControlRule> Load(string path, out bool damaged)
    {
        // A damaged file is set aside and loses the rules: starting sessions asks again, which is the safe way round (so
        // not the older copy, which could hold a rule since taken back). Null rules are dropped.
        var read = Read(path, out damaged);
        if (damaged)
        {
            // With no rule, answering prompts and closing sessions are allowed, and a rule against them may be what was
            // lost: until you say, nobody may (shown in Permissions as rules for every session, yours to change).
            const string told = "control.json couldn't be read, so sessions can't answer the prompts of the sessions they start, or close them, until you allow it again in Permissions.";
            AppLog.Warn(told);
            JsonFile.Note(told);
            return [new(ControlAbility.Answer, Everyone, RelayDecision.Deny), new(ControlAbility.Close, Everyone, RelayDecision.Deny)];
        }
        return read ?? [];
    }

    /// <summary>The rules the file holds; null when there's no file, or it's <paramref name="damaged"/>.</summary>
    private static List<ControlRule>? Read(string path, out bool damaged)
    {
        var read = JsonFile.Read<List<ControlRule>>(path, out damaged, Options, useBackup: false);
        // A file that holds null isn't one this wrote (no rules is []): what it held isn't known either.
        if (read == null && !damaged && File.Exists(path))
        {
            damaged = true;
            JsonFile.SetAside(path);
        }
        return read?.Where(r => r != null && !string.IsNullOrWhiteSpace(r.Scope) && r.Decision != RelayDecision.Ask)
            .DistinctBy(r => (r.Ability, r.Scope)).ToList();
    }

    private void Save()
    {
        if (path == null) return;
        if (unread)
        {
            // It may hold the rules you set: writing these over it would lose them for good.
            AppLog.Warn("control.json couldn't be read when LlamaTree started and still can't be, so it isn't saved over: this change lasts until LlamaTree closes.");
            return;
        }
        try
        {
            Platform.PrivateFiles.CreateDirectory(Path.GetDirectoryName(path)!);
            // Flushed to the disk, then swapped in. No older copy is kept: it could hold a rule since taken back.
            JsonFile.Write(path, JsonSerializer.Serialize(rules, Options), keepBackup: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kept for this run; written next time something changes.
        }
    }
}
