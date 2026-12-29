using System.Text.Json;
using System.Text.Json.Serialization;
using LlamaTree.Platform;
using LlamaTree.Sessions;

namespace LlamaTree.Teams;

/// <summary>One participant of a running team: the lead (the session the person talks to) or a collaborator LlamaTree starts for it.</summary>
internal sealed class TeamMember
{
    public const string Ready = "ready", Working = "working", Asking = "asking", Blocked = "blocked", Done = "done", Failed = "failed";

    /// <summary>Its id in the team, which is its role's in the workflow: "lead", or "r1", "r2"…</summary>
    public string Id { get; set; } = "";
    /// <summary>The name shown for it: its agent's ("Codex"), numbered when the team has two of one.</summary>
    public string Name { get; set; } = "";
    /// <summary>The command it runs, an agent's with any options ("codex", "claude --model opus").</summary>
    public string Command { get; set; } = "";
    /// <summary>Its role's name ("Code reviewer") and what it does, from the workflow.</summary>
    public string Role { get; set; } = "";
    public string? Does { get; set; }
    public bool Lead { get; set; }
    /// <summary>Its session: the lead's own, or the one LlamaTree started for a collaborator (null until its first step).</summary>
    public string? Session { get; set; }
    /// <summary>Where a collaborator works: the lead's folder, or a worktree made for it (<see cref="Branch"/>).</summary>
    public string? Directory { get; set; }
    public string? Branch { get; set; }
    /// <summary>ready (nothing asked yet), working, asking (it waits on a permission prompt), blocked (it handed in a question for the person), done or failed.</summary>
    public string State { get; set; } = Ready;
    /// <summary>The step it was last given, in a few words: "Review of snapshot 1a2b3c4".</summary>
    public string? Doing { get; set; }
    /// <summary>What it answered: its findings, proposal or report.</summary>
    public string? Result { get; set; }
    /// <summary>Its answer in full, in a file, when it's longer than a hand-off can carry.</summary>
    public string? ResultFile { get; set; }
    /// <summary>The verdict its answer ended in, when its part asks for one: "clean" or "findings".</summary>
    public string? Verdict { get; set; }
    /// <summary>The question for the person it handed in in place of an answer, while its part waits for theirs (<see cref="Blocked"/>).</summary>
    public string? Question { get; set; }
    /// <summary>Why its step failed.</summary>
    public string? Error { get; set; }
    /// <summary>The marker of the hand-off it was last sent, which its answer is matched to.</summary>
    public string? Handoff { get; set; }
    /// <summary>The step (<see cref="TeamStep.Id"/>) its state and result belong to.</summary>
    public string? Step { get; set; }
    public DateTime? At { get; set; }

    [JsonIgnore] public string RoleLower => Role.Length > 0 ? char.ToLowerInvariant(Role[0]) + Role[1..] : "participant";
    /// <summary>What it does, in words, without a full stop.</summary>
    [JsonIgnore] public string DoesWords => string.IsNullOrWhiteSpace(Does) ? "helps with the task" : Does.Trim().TrimEnd('.');
}

/// <summary>A step of the workflow as it runs (or ran): who was asked, about which snapshot of the changes.</summary>
internal sealed class TeamStep
{
    public const string Running = "running", Finished = "done", Failed = "failed";
    public const string Clean = "clean", Findings = "findings";

    public string Id { get; set; } = "";
    /// <summary>The workflow's step (<see cref="WorkflowStep.Id"/>) this runs; null for a question outside the workflow (team_ask).</summary>
    public string? Def { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Which time round, for a step in a repeat: 1, 2…</summary>
    public int Pass { get; set; } = 1;
    public string State { get; set; } = Running;
    /// <summary>The collaborators asked (member ids), all at the same time.</summary>
    public List<string> Parts { get; set; } = [];
    /// <summary>What each member was asked, when that's its own: a piece the lead gave it, or a question from the lead.</summary>
    public Dictionary<string, string> Pieces { get; set; } = [];
    /// <summary>Whether the lead has a part of its own in this step, whether it has handed it in, and with what.</summary>
    public bool LeadPart { get; set; }
    public bool LeadDone { get; set; }
    public string? LeadNotes { get; set; }
    public string? LeadVerdict { get; set; }
    /// <summary>Whether every collaborator of the step has answered.</summary>
    public bool Answered { get; set; }
    /// <summary>The snapshot the changes are measured from, and the one this step covers (commits; null outside a repository).</summary>
    public string? Base { get; set; }
    public string? Snapshot { get; set; }
    /// <summary>A member's own snapshot, for one working in a worktree of its own.</summary>
    public Dictionary<string, string> Snapshots { get; set; } = [];
    /// <summary>Anything the person should know about the step ("files changed while approaches were compared").</summary>
    public string? Warning { get; set; }
    /// <summary>Whether collaborators may read the changes (a snapshot is taken for them).</summary>
    public bool Changes { get; set; } = true;
    public DateTime Started { get; set; }
}

/// <summary>What one participant handed in at a step that's over: kept so later steps (and the person) can read it.</summary>
internal sealed class TeamOutput
{
    /// <summary>Its place among everything handed in for the team, counted from 1.</summary>
    public int N { get; set; }
    public string Step { get; set; } = "";
    public string? Def { get; set; }
    /// <summary>An answer to a question of the lead's, outside the workflow's steps.</summary>
    public bool Aside { get; set; }
    public string StepName { get; set; } = "";
    public int Pass { get; set; } = 1;
    public string Member { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Text { get; set; } = "";
    public string? File { get; set; }
    public string? Verdict { get; set; }
    public string? Snapshot { get; set; }
}

/// <summary>A session's team: the workflow it runs, its participants, the place it has reached, and what each has done so far.</summary>
internal sealed class Team
{
    /// <summary>No task yet; collaborators at work; the lead's own part awaited; a pause for the person; a step that failed; all steps done.</summary>
    public const string Idle = "idle", Running = "running", LeadTurn = "lead", Paused = "pause", Failed = "failed", Finished = "done";

    public const int MaxLog = 60;

    /// <summary>The lead's session id: the session the person talks to.</summary>
    public string Lead { get; set; } = "";
    /// <summary>The workflow it runs, as it was when it started (a saved workflow changed since doesn't change a team at work).</summary>
    public Workflow Workflow { get; set; } = new();
    /// <summary>Everyone, the lead included, in the workflow's order.</summary>
    public List<TeamMember> Members { get; set; } = [];
    /// <summary>The task the team is on, as the lead gave it; in full in <see cref="TaskFile"/> when it's long.</summary>
    public string? Task { get; set; }
    public string? TaskFile { get; set; }
    /// <summary>The snapshot the current task's changes are measured from: the folder as it was when the task began.</summary>
    public string? Baseline { get; set; }
    /// <summary>The latest snapshot a step covered.</summary>
    public string? LastSnapshot { get; set; }
    /// <summary>
    /// Reviewers are given only the files the team says it changed (<see cref="Files"/>, less <see cref="LeftOut"/>), not
    /// everything that changed in the folder, where other sessions may be at work: the person's choice as it started.
    /// </summary>
    public bool OwnChanges { get; set; }
    /// <summary>Those files (or folders) for this task, as they were named, and those taken out again. See <see cref="TeamScope"/>.</summary>
    public List<string> Files { get; set; } = [];
    public List<string> LeftOut { get; set; } = [];
    /// <summary>As the folder was last looked at: the changed files in the review, the other changed ones, and the names that fit none.</summary>
    public List<string> Reviewed { get; set; } = [];
    public List<string> Others { get; set; } = [];
    public List<string> Missing { get; set; } = [];
    /// <summary>The place: the workflow's step under way, or next (its count once all are done).</summary>
    public int At { get; set; }
    public string Phase { get; set; } = Idle;
    /// <summary>How many times each repeat has been gone round for this task, by its first step's id.</summary>
    public Dictionary<string, int> Passes { get; set; } = [];
    /// <summary>The latest verdicts taken together: clean, findings, or null when nobody has given one yet.</summary>
    public string? Verdict { get; set; }
    /// <summary>The step under way, or the last one.</summary>
    public TeamStep? Step { get; set; }
    /// <summary>A question the lead put to collaborators outside the steps (team_ask): under way, or the last one.</summary>
    public TeamStep? Question { get; set; }
    /// <summary>How many things have been handed in for the team, and how many of them the lead has been shown.</summary>
    public int Count { get; set; }
    public int Shown { get; set; }
    /// <summary>The folder as it was last looked at for a step that's skipped when nothing has changed, and the step it was looked at for.</summary>
    public string? Looked { get; set; }
    public int LookedAt { get; set; } = -1;
    /// <summary>What was handed in for the task so far, oldest first.</summary>
    public List<TeamOutput> Log { get; set; } = [];
    /// <summary>What the lead gave each collaborator to do in the step to come (member id to its piece).</summary>
    public Dictionary<string, string> Pieces { get; set; } = [];
    /// <summary>The steps skipped or cut short on the way, in words, for the report.</summary>
    public List<string> Notes { get; set; } = [];

    [JsonIgnore] public TeamMember LeadMember => Members.First(m => m.Lead);
    [JsonIgnore] public IEnumerable<TeamMember> Collaborators => Members.Where(m => !m.Lead);
    public TeamMember? Member(string id) => Members.FirstOrDefault(m => m.Id == id);
    /// <summary>The workflow's step the team is at, or null once all are done.</summary>
    [JsonIgnore] public WorkflowStep? Current => At >= 0 && At < Workflow.Steps.Count ? Workflow.Steps[At] : null;

    /// <summary>
    /// The team that runs <paramref name="workflow"/> for the session <paramref name="lead"/>, whose command is
    /// <paramref name="leadCommand"/>. A role left to "another AI" takes one of <paramref name="installed"/> (agent ids,
    /// or null when nobody has looked) that isn't the lead's and isn't taken yet, as far as there are any. Throws
    /// <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    public static Team Build(Workflow workflow, string lead, string leadCommand, IReadOnlyCollection<string>? installed = null)
    {
        var leadAgent = Agents.For(leadCommand) ?? throw new ArgumentException("A workflow needs an AI agent as the lead: choose one as the command, such as claude or codex.");
        var team = new Team { Lead = lead, Workflow = workflow.Copy() };
        var own = Clean(leadCommand);
        var available = Agents.All.Where(a => installed == null || installed.Contains(a.Id)).ToList();
        var taken = new HashSet<string> { leadAgent.Id };
        // Those the workflow names are theirs first, so "another AI" doesn't take one of them.
        foreach (var r in team.Workflow.Roles.Where(r => !r.Lead && r.Agent is not (null or WorkflowRole.Other)))
            if (Agents.For(r.Agent) is { } named) taken.Add(named.Id);
        foreach (var r in team.Workflow.Roles)
        {
            string command;
            if (r.Lead || r.Agent == null) command = own;
            else if (r.Agent == WorkflowRole.Other)
            {
                // Another AI than those already in the team where one is installed; else any but the lead's; else the lead's own.
                var pick = available.FirstOrDefault(a => !taken.Contains(a.Id)) ?? available.FirstOrDefault(a => a.Id != leadAgent.Id);
                command = pick?.Programs[0] ?? own;
                if (pick != null) taken.Add(pick.Id);
            }
            else
            {
                var agent = Agents.For(r.Agent) ?? throw new ArgumentException($"\"{r.Agent}\" isn't an AI agent LlamaTree can start as a collaborator.");
                if (installed != null && !installed.Contains(agent.Id))
                    throw new ArgumentException($"This workflow gives the role {r.Title} to {agent.Name}, which isn't installed on this computer (its command wasn't found). Install it, or change the workflow.");
                command = Clean(r.Agent);
            }
            team.Members.Add(new TeamMember { Id = r.Id, Command = command, Role = r.Title, Does = r.Does, Lead = r.Lead, Session = r.Lead ? lead : null });
        }
        // Named after their agents, numbered when there are two of one ("Claude", "Claude 2"), the lead first.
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
/// Every team, kept in teams.json beside sessions.json, so a reopened session has its workflow, participants, place and
/// results as they were. Thread safe; <see cref="Changed"/> is raised after the lock is released, with the lead's id.
/// </summary>
internal sealed class TeamStore
{
    private static readonly JsonSerializerOptions Options = Workflow.Json;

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
            if (string.IsNullOrEmpty(t.Lead) || t.Members.Count(m => m.Lead) != 1 || t.Workflow?.Steps is not { Count: > 0 }) continue;
            // Whatever was under way when LlamaTree closed didn't finish: it shows as failed, to be retried. A step
            // that was waiting only for the lead's own part still is.
            var cut = false;
            foreach (var m in t.Members.Where(m => m.State is TeamMember.Working or TeamMember.Asking or TeamMember.Blocked))
                (m.State, m.Error, cut) = (TeamMember.Failed, "LlamaTree closed before it finished.", true);
            if (t.Step is { State: TeamStep.Running } s && (cut || t.Phase == Team.Running))
                (s.State, t.Phase) = (TeamStep.Failed, Team.Failed);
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

    public bool Remove(string lead)
    {
        lock (gate)
        {
            if (!teams.Remove(lead)) return false;
            Save();
        }
        Changed?.Invoke(lead);
        return true;
    }

    /// <summary>Changes a team under the lock, saves it, and tells <see cref="Changed"/>. Nothing happens for a team that's gone.</summary>
    public T? Update<T>(string lead, Func<Team, T> change)
    {
        T result;
        lock (gate)
        {
            if (!teams.TryGetValue(lead, out var team)) return default;
            try { result = change(team); }
            finally { Save(); }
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
