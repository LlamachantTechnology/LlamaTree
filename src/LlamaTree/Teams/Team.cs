using System.Text.Json;
using LlamaTree.Platform;
using LlamaTree.Sessions;

namespace LlamaTree.Teams;

/// <summary>What a participant does in a team. Roles say what each AI does; the workflow says when (see <see cref="TeamWorkflows"/>).</summary>
internal static class TeamRoles
{
    public const string Lead = "lead", Implementer = "implementer", Reviewer = "reviewer", TestWriter = "test-writer", TestReviewer = "test-reviewer", Custom = "custom";

    public const int MaxNote = 400;

    /// <summary>Each role: its id, the name shown for it, and what it does, as a participant is told.</summary>
    public static readonly IReadOnlyList<(string Id, string Name, string Does)> All =
    [
        (Lead, "Lead developer", "leads the work: plans it, makes the main changes, and reports back to the person"),
        (Implementer, "Implementer", "writes the change"),
        (Reviewer, "Code reviewer", "reviews the changes for bugs, risks and missed requirements, and changes no files"),
        (TestWriter, "Test writer", "writes or updates the tests for the change, and runs them"),
        (TestReviewer, "Test reviewer", "reviews the tests (what they cover, what they miss, whether they would catch a regression), and changes no files"),
        (Custom, "Custom", "follows the instruction the person gave for it"),
    ];

    public static bool Known(string? role) => All.Any(r => r.Id == role);

    public static string Name(string role) => All.FirstOrDefault(r => r.Id == role).Name ?? role;

    /// <summary>What the member does, in words: its role's, or its own instruction for a custom role.</summary>
    public static string Does(TeamMember m) => m.Role == Custom && !string.IsNullOrWhiteSpace(m.RoleNote)
        ? m.RoleNote!.Trim().TrimEnd('.')
        : All.FirstOrDefault(r => r.Id == m.Role).Does ?? "helps with the task";

    /// <summary>Whether the role changes files (so it acts before reviewers, and gets a worktree of its own when working in parallel).</summary>
    public static bool Writes(string role) => role is Lead or Implementer or TestWriter;
}

/// <summary>How a team collaborates: when each AI acts, what it receives, and where its result goes.</summary>
internal static class TeamWorkflows
{
    public const string Review = "review", Compare = "compare", Parallel = "parallel", Sequence = "sequence", Custom = "custom";

    public const int MaxInstructions = 2000;

    public static readonly IReadOnlyList<(string Id, string Name)> All =
    [
        (Review, "Review each other's changes"),
        (Compare, "Compare approaches"),
        (Parallel, "Work in parallel"),
        (Sequence, "Work in sequence"),
        (Custom, "Custom instructions"),
    ];

    public static bool Known(string? workflow) => All.Any(w => w.Id == workflow);

    public static string Name(string workflow) => All.FirstOrDefault(w => w.Id == workflow).Name ?? workflow;
}

/// <summary>One participant of a team: the lead (the session the person talks to) or a collaborator LlamaTree starts for it.</summary>
internal sealed class TeamMember
{
    public const string Ready = "ready", Working = "working", Asking = "asking", Done = "done", Failed = "failed";

    /// <summary>Its id in the team: "lead", or "m1", "m2"…</summary>
    public string Id { get; set; } = "";
    /// <summary>The name shown for it: its agent's ("Codex"), numbered when the team has two of one.</summary>
    public string Name { get; set; } = "";
    /// <summary>The command it runs, an agent's with any options ("codex", "claude --model opus").</summary>
    public string Command { get; set; } = "";
    public string Role { get; set; } = TeamRoles.Reviewer;
    /// <summary>For a custom role: the person's short instruction.</summary>
    public string? RoleNote { get; set; }
    public bool Lead { get; set; }
    /// <summary>Its session: the lead's own, or the one LlamaTree started for a collaborator (null until its first step).</summary>
    public string? Session { get; set; }
    /// <summary>Where a collaborator works: the lead's folder, or a worktree made for it (<see cref="Branch"/>).</summary>
    public string? Directory { get; set; }
    public string? Branch { get; set; }
    /// <summary>ready (nothing asked yet), working, asking (it waits on a permission prompt), done or failed.</summary>
    public string State { get; set; } = Ready;
    /// <summary>The step it was last given, in a few words: "Review of snapshot 1a2b3c4".</summary>
    public string? Doing { get; set; }
    /// <summary>What it answered: its findings, proposal or report.</summary>
    public string? Result { get; set; }
    /// <summary>Why its step failed.</summary>
    public string? Error { get; set; }
    /// <summary>The marker of the hand-off it was last sent, which its answer is matched to.</summary>
    public string? Handoff { get; set; }
    /// <summary>The step (<see cref="TeamStep.Id"/>) its state and result belong to.</summary>
    public string? Step { get; set; }
    public DateTime? At { get; set; }
}

/// <summary>One hand-off round: who was asked what, in which order, about which snapshot of the changes.</summary>
internal sealed class TeamStep
{
    public const string Running = "running", Finished = "done", Failed = "failed";
    public const string Review = "review", Recheck = "recheck", Propose = "propose", Work = "work", Sequence = "sequence", Ask = "ask";

    public string Id { get; set; } = "";
    public string Kind { get; set; } = Ask;
    public string State { get; set; } = Running;
    /// <summary>The lead's notes for this step: what it changed, fixed or disagrees with, or its own step's output.</summary>
    public string? Notes { get; set; }
    /// <summary>Member ids, a stage at a time: a stage's members run together, and each stage waits for the one before.</summary>
    public List<List<string>> Stages { get; set; } = [];
    /// <summary>What each member was asked, when that's its own (an assignment, or a question from the lead).</summary>
    public Dictionary<string, string> Pieces { get; set; } = [];
    /// <summary>The snapshot the changes are measured from, and the one this step covers (commits; null outside a repository).</summary>
    public string? Base { get; set; }
    public string? Snapshot { get; set; }
    /// <summary>The snapshot the step before covered, for a recheck: what changed since is the fixes.</summary>
    public string? Previous { get; set; }
    /// <summary>A member's own snapshot, for one working in a worktree of its own.</summary>
    public Dictionary<string, string> Snapshots { get; set; } = [];
    /// <summary>Anything the person should know about the step ("files changed while approaches were compared").</summary>
    public string? Warning { get; set; }
    /// <summary>Whether collaborators may read the changes (a snapshot is taken for them).</summary>
    public bool Changes { get; set; } = true;
    public DateTime Started { get; set; }
}

/// <summary>A session's team: its participants and roles, how they collaborate, and what each has done so far.</summary>
internal sealed class Team
{
    /// <summary>The lead's session id: the session the person opened and talks to.</summary>
    public string Lead { get; set; } = "";
    public string Workflow { get; set; } = TeamWorkflows.Review;
    /// <summary>For custom instructions: the hand-offs in the person's words.</summary>
    public string? Instructions { get; set; }
    /// <summary>Everyone, the lead included, in the person's order (which a sequence follows).</summary>
    public List<TeamMember> Members { get; set; } = [];
    /// <summary>The task the team is on, as the lead gave it.</summary>
    public string? Task { get; set; }
    /// <summary>The snapshot the current task's changes are measured from: the folder as it was when the task began.</summary>
    public string? Baseline { get; set; }
    /// <summary>The latest snapshot a step covered.</summary>
    public string? LastSnapshot { get; set; }
    /// <summary>Review rounds run for the current task: one review and one recheck by default.</summary>
    public int Rounds { get; set; }
    /// <summary>In a sequence: the place in <see cref="Members"/> of whoever acts next.</summary>
    public int Position { get; set; }
    /// <summary>The step under way, or the last one.</summary>
    public TeamStep? Step { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public TeamMember LeadMember => Members.First(m => m.Lead);
    [System.Text.Json.Serialization.JsonIgnore] public IEnumerable<TeamMember> Collaborators => Members.Where(m => !m.Lead);
    public TeamMember? Member(string id) => Members.FirstOrDefault(m => m.Id == id);
}

/// <summary>A team as the New Session dialog describes it; <see cref="Read"/> checks it.</summary>
internal sealed record TeamSpec(string Workflow, string? Instructions, string LeadRole, string? LeadNote, IReadOnlyList<(string Command, string Role, string? Note)> Collaborators, int LeadPlace)
{
    /// <summary>The most collaborators beside the lead (a session may start twenty sessions; a team stays readable well short of that).</summary>
    public const int MaxCollaborators = 8;

    /// <summary>
    /// The team in an added session's "team" object: { workflow, instructions, leadRole, leadNote, leadPlace, collaborators:
    /// [{ command, role, note }] }. Throws <see cref="ArgumentException"/>, in words for the person, when it can't be one.
    /// </summary>
    public static TeamSpec Read(JsonElement e)
    {
        static string? Text(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : null;
        if (e.ValueKind != JsonValueKind.Object) throw new ArgumentException("The team isn't described.");
        var workflow = Text(e, "workflow") ?? TeamWorkflows.Review;
        if (!TeamWorkflows.Known(workflow)) throw new ArgumentException($"There's no way of collaborating called \"{workflow}\".");
        var instructions = Text(e, "instructions") is { Length: > 0 } text ? text : null;
        if (workflow == TeamWorkflows.Custom && instructions == null) throw new ArgumentException("Describe how the collaborators should work together.");
        if (instructions?.Length > TeamWorkflows.MaxInstructions) throw new ArgumentException($"The instructions can be up to {TeamWorkflows.MaxInstructions} characters.");
        if (workflow != TeamWorkflows.Custom) instructions = null;
        var list = new List<(string, string, string?)>();
        if (e.TryGetProperty("collaborators", out var cs) && cs.ValueKind == JsonValueKind.Array)
            foreach (var c in cs.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object))
            {
                var command = Text(c, "command") ?? "";
                if (Agents.For(command) == null) throw new ArgumentException(command.Length == 0 ? "Choose an AI for each collaborator." : $"\"{command}\" isn't an AI agent LlamaTree can start as a collaborator.");
                var (role, note) = Role(Text(c, "role"), Text(c, "note"));
                list.Add((command, role, note));
            }
        if (list.Count == 0) throw new ArgumentException("Add at least one collaborator, or choose \"No, use one AI\".");
        if (list.Count > MaxCollaborators) throw new ArgumentException($"A team can have up to {MaxCollaborators} collaborators beside the lead.");
        var (leadRole, leadNote) = Role(Text(e, "leadRole") ?? TeamRoles.Lead, Text(e, "leadNote"));
        var place = e.TryGetProperty("leadPlace", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? Math.Clamp(n, 0, list.Count) : 0;
        return new TeamSpec(workflow, instructions, leadRole, leadNote, list, place);
    }

    private static (string Role, string? Note) Role(string? role, string? note)
    {
        if (!TeamRoles.Known(role)) throw new ArgumentException(string.IsNullOrEmpty(role) ? "Choose a role for each participant." : $"There's no role \"{role}\".");
        if (role != TeamRoles.Custom) return (role!, null);
        if (string.IsNullOrWhiteSpace(note)) throw new ArgumentException("Give a custom role a short instruction.");
        if (note.Length > TeamRoles.MaxNote) throw new ArgumentException($"A custom role's instruction can be up to {TeamRoles.MaxNote} characters.");
        if (note.Any(char.IsControl)) throw new ArgumentException("A custom role's instruction is one line of plain text.");
        return (role!, note);
    }

    /// <summary>The team for the session <paramref name="lead"/> running <paramref name="leadCommand"/>.</summary>
    public Team Build(string lead, string leadCommand)
    {
        var team = new Team { Lead = lead, Workflow = Workflow, Instructions = Instructions };
        var n = 0;
        foreach (var (command, role, note) in Collaborators)
            team.Members.Add(new TeamMember { Id = "m" + ++n, Command = Clean(command), Role = role, RoleNote = note });
        team.Members.Insert(LeadPlace, new TeamMember { Id = "lead", Command = leadCommand, Role = LeadRole, RoleNote = LeadNote, Lead = true, Session = lead });
        // Named after their agents, numbered when there are two of one ("Claude", "Claude 2").
        foreach (var group in team.Members.GroupBy(m => Agents.For(m.Command)?.Name ?? m.Command))
        {
            var i = 0;
            foreach (var m in group.OrderBy(m => !m.Lead)) m.Name = ++i == 1 ? group.Key : $"{group.Key} {i}";
        }
        return team;
    }

    /// <summary>The agent and its options, without anything that picks a conversation: a collaborator gets one of its own.</summary>
    private static string Clean(string command) => TerminalSession.StripContinue(TerminalSession.TakeConversation(command).Command);
}

/// <summary>
/// Every team, kept in teams.json beside sessions.json, so a reopened session has its participants, roles, workflow and
/// results as they were. Thread safe; <see cref="Changed"/> is raised after the lock is released, with the lead's id.
/// </summary>
internal sealed class TeamStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Lock gate = new();
    private readonly Dictionary<string, Team> teams = [];
    private readonly string? path;

    /// <param name="path">teams.json, or null to keep nothing (tests).</param>
    public TeamStore(string? path)
    {
        this.path = path;
        if (path == null) return;
        foreach (var t in (JsonFile.Read<List<Team?>>(path, Options) ?? []).OfType<Team>())
        {
            if (string.IsNullOrEmpty(t.Lead) || t.Members.Count(m => m.Lead) != 1 || !TeamWorkflows.Known(t.Workflow)) continue;
            // Whatever was under way when LlamaTree closed didn't finish: it shows as failed, to be retried.
            foreach (var m in t.Members.Where(m => m.State is TeamMember.Working or TeamMember.Asking))
                (m.State, m.Error) = (TeamMember.Failed, "LlamaTree closed before it finished.");
            if (t.Step?.State == TeamStep.Running) t.Step.State = TeamStep.Failed;
            teams[t.Lead] = t;
        }
    }

    public event Action<string>? Changed;

    /// <summary>The team <paramref name="lead"/> leads, or null. The object is shared: change it only inside <see cref="Update"/>.</summary>
    public Team? Get(string lead)
    {
        lock (gate) return teams.GetValueOrDefault(lead);
    }

    public bool IsLead(string session)
    {
        lock (gate) return teams.ContainsKey(session);
    }

    /// <summary>The team a collaborator's session belongs to, with its member, or null.</summary>
    public (Team Team, TeamMember Member)? OfCollaborator(string session)
    {
        lock (gate)
            foreach (var t in teams.Values)
                if (t.Members.FirstOrDefault(m => !m.Lead && m.Session == session) is { } m) return (t, m);
        return null;
    }

    public List<Team> All()
    {
        lock (gate) return [.. teams.Values];
    }

    public void Add(Team team)
    {
        lock (gate) { teams[team.Lead] = team; Save(); }
        Changed?.Invoke(team.Lead);
    }

    /// <summary>Changes a team under the lock, saves it, and tells <see cref="Changed"/>. Nothing happens for a team that's gone.</summary>
    public T? Update<T>(string lead, Func<Team, T> change)
    {
        T result;
        lock (gate)
        {
            if (!teams.TryGetValue(lead, out var team)) return default;
            result = change(team);
            Save();
        }
        Changed?.Invoke(lead);
        return result;
    }

    public void Update(string lead, Action<Team> change) => Update(lead, t => { change(t); return 0; });

    /// <summary>Reads from a team under the lock (its members change on other threads).</summary>
    public T? Read<T>(string lead, Func<Team, T> read)
    {
        lock (gate) return teams.TryGetValue(lead, out var team) ? read(team) : default;
    }

    /// <summary>
    /// Sessions that are gone take their part with them: a lead its whole team, a collaborator its session (it's started
    /// again, fresh, the next time it's asked something).
    /// </summary>
    public void Keep(IReadOnlyCollection<string> sessions)
    {
        var changed = new List<string>();
        lock (gate)
        {
            foreach (var gone in teams.Keys.Where(k => !sessions.Contains(k)).ToList())
            {
                teams.Remove(gone);
                changed.Add(gone);
            }
            foreach (var t in teams.Values)
                foreach (var m in t.Members.Where(m => !m.Lead && m.Session != null && !sessions.Contains(m.Session)))
                {
                    m.Session = null;
                    changed.Add(t.Lead);
                }
            if (changed.Count > 0) Save();
        }
        foreach (var lead in changed.Distinct()) Changed?.Invoke(lead);
    }

    private void Save()
    {
        if (path == null) return;
        try
        {
            PrivateFiles.CreateDirectory(Path.GetDirectoryName(path)!);
            JsonFile.Write(path, JsonSerializer.Serialize(teams.Values.ToList(), Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The team carries on; it just won't be back after a restart.
        }
    }
}
