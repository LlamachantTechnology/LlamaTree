using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Sessions;
using LlamaTree.Teams;

namespace LlamaTree;

// Workflows and teams: a session runs a saved workflow with collaborators, picked in New Session or started for a
// session already at work (its menu's "Start workflow"). The lead's agent gives the task and hands in its own parts
// through the panel server's team tools; Teams.TeamRunner keeps the place and makes the hand-offs, and the team shows
// in a panel of the lead's session. Workflows are LlamaTree's own and those the person designed (Teams.WorkflowStore).
internal sealed partial class AppHost
{
    /// <summary>The teams and their hand-offs; kept in teams.json. Null until <see cref="StartPanels"/>.</summary>
    private TeamRunner? teams;

    /// <summary>The workflows a session can run; the person's are kept in workflows.json.</summary>
    private readonly WorkflowStore workflows = new(Path.Combine(SessionStore.AppDataFolder, "workflows.json"));

    /// <summary>The id of the panel that shows a lead's team.</summary>
    internal const string TeamPanelId = "team";

    private TeamRunner StartTeams()
    {
        var runner = new TeamRunner(new TeamStore(Path.Combine(SessionStore.AppDataFolder, "teams.json")), Driving, new TeamSnapshots(),
            Path.Combine(SessionStore.AppDataFolder, "team-notes"));
        runner.Keep(order.ToHashSet());
        runner.Store.Changed += lead => RunOnUi(() =>
        {
            ShowTeamPanel(lead);
            Post(TeamsMessage());
        });
        workflows.Changed += () => RunOnUi(() => Post(WorkflowsMessage()));
        foreach (var t in runner.Store.All()) ShowTeamPanel(t.Lead, runner);   // what was under way when the app closed shows as failed
        return runner;
    }

    private static JsonNode? Node(Workflow w) => JsonSerializer.SerializeToNode(w, Workflow.Json);

    /// <summary>The workflows the page offers: in New Session, in a session's "Start workflow", and in the designer.</summary>
    private object WorkflowsMessage() => new
    {
        type = "workflows",
        workflows = workflows.All().Select(Node),
        limits = new { roles = Workflow.MaxRoles, steps = Workflow.MaxSteps, name = Workflow.MaxName, about = Workflow.MaxAbout, does = Workflow.MaxDoes, @do = Workflow.MaxDo, passes = Workflow.MaxPasses, minutes = Workflow.MaxMinutes },
    };

    /// <summary>The teams as the page shows them: on the lead's tile, and on its collaborators'.</summary>
    private object TeamsMessage() => new
    {
        type = "teams",
        teams = (teams?.Store.All() ?? []).Select(t => teams!.Store.Read(t.Lead, x => new
        {
            lead = x.Lead,
            workflow = Node(x.Workflow),
            preview = TeamPrompts.Preview(x),
            phase = x.Phase,
            at = x.At,
            members = x.Members.Select(m => new { id = m.Id, name = m.Name, role = m.Role, lead = m.Lead, session = m.Session, state = m.State }).ToList(),
        })).Where(x => x != null),
    };

    private IReadOnlyCollection<string>? installedAgents;
    private DateTime installedAgentsAt;

    /// <summary>The agents a session here could start (their program is on the sessions' PATH), looked up at most once a minute.</summary>
    private async Task<IReadOnlyCollection<string>> InstalledAgentsAsync()
    {
        if (installedAgents != null && DateTime.UtcNow - installedAgentsAt < TimeSpan.FromMinutes(1)) return installedAgents;
        var ids = await Task.Run(() => Agents.All.Where(HeadlessAgent.CanStart).Select(a => a.Id).ToList());
        (installedAgents, installedAgentsAt) = (ids, DateTime.UtcNow);
        return ids;
    }

    /// <summary>The workflow with <paramref name="id"/>, or <see cref="ArgumentException"/> in words for the person.</summary>
    private Workflow WorkflowNamed(string id) =>
        workflows.Get(id) ?? throw new ArgumentException("That workflow isn't in the list any more: pick another.");

    /// <summary>
    /// Makes the team that runs <paramref name="workflow"/> for a session just added, and what its lead is told first:
    /// the briefing, and the task too when the session came with a first prompt.
    /// </summary>
    /// <param name="own">Its reviewers are given only the team's own changes, not everything changed in the folder.</param>
    private void AddTeam(TerminalSession lead, Workflow workflow, IReadOnlyCollection<string> installed, bool resumes, bool own)
    {
        var team = Team.Build(workflow, lead.Id, lead.Info.Command, installed);
        team.OwnChanges = own;
        var briefing = TeamPrompts.Briefing(team, lead.FirstPromptOnce);
        // A new conversation starts with it; a conversation picked to carry on gets it typed once its agent is up.
        if (resumes) lead.ResumePrompt = briefing;
        else lead.FirstPromptOnce = briefing;
        lead.SendPromptOnce = true;
        _ = teams!.CreateAsync(team, lead.Info.Directory);
    }

    /// <summary>
    /// Starts <paramref name="workflowId"/> for a session that's already there, in place of any it was running: its
    /// lead is briefed in its conversation as it stands (and given <paramref name="task"/>, when the person wrote one),
    /// and the changes are measured from the last commit, so what the session has done and not committed counts.
    /// Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    private async Task StartWorkflowAsync(string id, string workflowId, string? task, bool own)
    {
        if (teams == null) throw new ArgumentException("Workflows need LlamaTree's panels, which couldn't start.");
        if (serverSessions.ContainsKey(id)) throw new ArgumentException("Workflows aren't available yet for a session on a server: they need a lead on this computer.");
        if (!sessions.TryGetValue(id, out var s)) throw new ArgumentException("That session isn't here any more.");
        if (s.Agent == null) throw new ArgumentException("A workflow needs an AI agent as the lead, such as claude or codex. This session runs another command.");
        if (teams.Store.OfCollaborator(id) is { } part)
            throw new ArgumentException($"This session is a collaborator in another session's workflow ({part.Member.Role}). Start the workflow in a session of your own.");
        task = string.IsNullOrWhiteSpace(task) ? null : task.Trim();
        if (task?.Length > PanelSpec.MaxPrompt) throw new ArgumentException($"The task can be up to {PanelSpec.MaxPrompt} characters here: give the rest in the session once the workflow has started.");
        var team = Team.Build(WorkflowNamed(workflowId), id, s.Info.Command, await InstalledAgentsAsync());
        if (!sessions.ContainsKey(id)) throw new ArgumentException("That session isn't here any more.");
        team.OwnChanges = own;
        await teams.CreateAsync(team, s.Info.Directory, fromLastCommit: true);
        var briefing = TeamPrompts.Briefing(team, task);
        if (!s.IsRunning)
        {
            // Started first, in its conversation, and briefed once its agent is up.
            (s.ResumePrompt, s.SendPromptOnce) = (briefing, true);
            Post(new { type = "control.start", id, restart = true });
        }
        else Post(new { type = "control.prompt", id, text = briefing });
    }

    /// <summary>Ends a session's workflow. Its collaborators' sessions stay, as ordinary sessions.</summary>
    private void StopWorkflow(string id)
    {
        if (teams?.Remove(id) != true) return;
        panelStore.Close(id, TeamPanelId);
        Post(TeamsMessage());
    }

    /// <summary>A workflow an agent drafted (workflow_design), checked and shown to the person in the designer; nothing is saved.</summary>
    private void ShowWorkflowDraft(string session, JsonElement json)
    {
        var node = Node(Workflow.Read(json));
        RunOnUi(() => Post(new { type = "workflow.draft", session, workflow = node }));
    }

    private void ShowTeamPanel(string lead) => ShowTeamPanel(lead, teams);

    /// <summary>The lead's Team panel: the workflow's steps and the place, then each participant's name, role, state and answer, with a way to retry one that failed.</summary>
    private void ShowTeamPanel(string lead, TeamRunner? runner)
    {
        if (runner == null || !sessions.ContainsKey(lead)) return;
        var json = runner.Store.Read(lead, TeamPanel);
        if (json == null) return;
        try
        {
            using var doc = JsonDocument.Parse(json.ToJsonString());
            panelStore.Show(lead, doc.RootElement);
        }
        catch (PanelException ex)
        {
            AppLog.Warn("The team panel couldn't be shown: " + ex.Message);
        }
    }

    internal static JsonObject TeamPanel(Team t)
    {
        static string Clip(string? s, int max) => s == null ? "" : s.Length <= max ? s : s[..(max - 1)] + "…";
        var w = t.Workflow;
        var step = t.Step;
        var question = t.Question is { State: not TeamStep.Finished } q ? q : null;
        var total = w.Steps.Count;
        var place = t.Phase switch
        {
            Team.Idle => "waiting for a task",
            Team.Finished => "all steps done",
            Team.Paused => $"step {t.At + 1} of {total}: waiting for you to decide",
            Team.Failed => $"step {t.At + 1} of {total}: stopped, someone didn't finish",
            Team.LeadTurn => $"step {t.At + 1} of {total}: the lead's part",
            _ => $"step {Math.Min(t.At + 1, total)} of {total}: under way",
        };

        // The steps as a list, with where the workflow is.
        var lines = new List<string>();
        for (var i = 0; i < total; i++)
        {
            var s = w.Steps[i];
            var mark = t.Phase == Team.Idle ? "○" : t.Phase == Team.Finished || i < t.At ? "✓" : i == t.At ? "▶" : "○";
            var who = s.Kind == WorkflowStep.Pause ? "you decide"
                : string.Join(" + ", s.Parts.Select(p => t.Member(p.Role)?.Name ?? p.Role));
            var extra = w.Loops.FirstOrDefault(l => l.To == s.Id) is { } loop
                ? $" ↺ repeats from \"{w.Steps[w.IndexOf(loop.From)].Name}\" until clean, at most {loop.Max}×" : "";
            lines.Add($"{mark} **{i + 1}. {s.Name}** — {who}{extra}");
        }
        var details = string.Join("\n\n", lines);
        if (t.Task is { Length: > 0 } task) details += "\n\n**The task**\n\n" + Clip(task, 3000);
        foreach (var note in t.Notes) details += "\n\n" + Clip(note, 400);

        var items = new JsonArray
        {
            new JsonObject
            {
                ["key"] = "Workflow",
                ["title"] = Clip(w.Name, 80),
                ["subtitle"] = Clip(char.ToUpperInvariant(place[0]) + place[1..] + (step is { Pass: > 1 } && t.Phase is not (Team.Idle or Team.Finished) ? $" (time {step.Pass})" : ""), 300),
                ["details"] = Clip(details, PanelSpec.MaxDetails),
            },
        };
        // Always said: everyone can be idle between two steps too, so their own states don't tell whether it's over.
        var state = t.Phase switch
        {
            Team.Idle => ("Waiting for a task", "neutral"),
            Team.Finished => ("Finished", "success"),
            Team.Paused => ("Your decision", "warning"),
            Team.Failed => ("Stopped", "danger"),
            _ => ("Under way", "info"),
        };
        var badges = new JsonArray(new JsonObject { ["text"] = state.Item1, ["tone"] = state.Item2 });
        // It was to close them, and couldn't: the note in the details says why.
        if (t.Phase == Team.Finished && w.CloseWhenDone && t.Collaborators.Any(m => m.Session != null))
            badges.Add(new JsonObject { ["text"] = "Sessions still open", ["tone"] = "warning" });
        items[0]!["badges"] = badges;
        if (t.OwnChanges)
        {
            static string Files(int n) => n == 1 ? "1 file" : $"{n} files";
            static string List(string title, List<string> files) =>
                files.Count == 0 ? "" : $"**{title}**\n\n" + string.Join('\n', files.Take(100).Select(f => $"- `{f}`")) + (files.Count > 100 ? $"\n- and {files.Count - 100} more" : "") + "\n\n";
            var item = new JsonObject
            {
                ["key"] = "Reviews",
                ["title"] = "Only this session's changes",
                ["subtitle"] = t.Reviewed.Count + t.Others.Count + t.Missing.Count == 0 ? "The lead lists its files as it hands in work."
                    : $"{Files(t.Reviewed.Count)} in the review" + (t.Others.Count > 0 ? $" · {Files(t.Others.Count)} changed too, and left out" : ""),
            };
            var lists = List("In the review", t.Reviewed) + List("Changed too, and left out", t.Others) + List("Listed by the team, but not changed (or ignored by Git)", t.Missing);
            if (lists.Length > 0) item["details"] = Clip(lists + "To add a file or leave one out, tell the lead.", PanelSpec.MaxDetails);
            items.Add(item);
        }
        foreach (var m in t.Members)
        {
            var asked = question != null && question.Parts.Contains(m.Id) ? question : step;
            var mine = !m.Lead && asked != null && m.Step == asked.Id;
            var (label, tone) = m.Lead
                ? t.Phase == Team.LeadTurn || step is { LeadPart: true, LeadDone: false, State: TeamStep.Running } ? ("Its part now", "info") : ("Lead", "info")
                : m.State switch
                {
                    TeamMember.Working => ("Working", "info"),
                    TeamMember.Asking => ("Needs your answer", "warning"),
                    TeamMember.Blocked => ("Has a question", "warning"),
                    TeamMember.Done => ("Done", "success"),
                    TeamMember.Failed => ("Failed", "danger"),
                    _ => (m.Session == null ? "Not started" : "Ready", "neutral"),
                };
            var subtitle = m.Lead ? "Leads the team: give it the task in this session, and it reports back here."
                : m.State switch
                {
                    TeamMember.Failed => $"Unfinished: {m.Doing ?? "its step"}. {m.Error}",
                    TeamMember.Blocked => $"{m.Doing}: it has a question for you, which its lead asks you in the lead's session.",
                    TeamMember.Asking => $"{m.Doing}: it's waiting for your answer in its own session (a permission prompt, or a question as it starts, such as trusting the folder).",
                    TeamMember.Ready when m.Doing == null || !mine => "Starts when its turn comes, in a session of its own.",
                    TeamMember.Ready => $"{m.Doing}: waiting its turn.",
                    _ => (m.Doing ?? "") + (m.Verdict != null ? $" · verdict: {m.Verdict}" : ""),
                };
            var item = new JsonObject
            {
                ["key"] = Clip(m.Name, 40),
                ["title"] = Clip(m.Role, 150),
                ["subtitle"] = Clip(subtitle, 300),
                ["badges"] = new JsonArray(new JsonObject { ["text"] = label, ["tone"] = tone }),
            };
            if (!m.Lead && m.At is { } at) item["time"] = at.ToString("o");
            if (!m.Lead && m.State == TeamMember.Done && m.Result is { Length: > 0 } result) item["details"] = Clip(result, PanelSpec.MaxDetails);
            if (!m.Lead && m.State == TeamMember.Failed)
                item["buttons"] = new JsonArray(new JsonObject
                {
                    ["label"] = "Retry",
                    ["target"] = "here",
                    ["prompt"] = $"Retry {m.Name}'s failed step with team_retry (member: \"{m.Name}\"), wait for it with team_wait, then carry on from there.",
                });
            items.Add(item);
        }
        var failed = t.Members.Count(m => m.State == TeamMember.Failed);
        var busy = t.Members.Count(m => m.State is TeamMember.Working or TeamMember.Asking or TeamMember.Blocked);
        return new JsonObject
        {
            ["id"] = TeamPanelId,
            ["title"] = "Team",
            ["subtitle"] = Clip($"{t.Members.Count} participants · {place}", 120),
            ["badge"] = failed > 0 ? new JsonObject { ["text"] = $"{failed} failed", ["tone"] = "danger" }
                : t.Phase == Team.Paused ? new JsonObject { ["text"] = "Your decision", ["tone"] = "warning" }
                : busy > 0 ? new JsonObject { ["text"] = $"{busy} working", ["tone"] = "info" }
                : t.Phase == Team.Finished ? new JsonObject { ["text"] = "Finished", ["tone"] = "success" }
                : t.Phase is Team.Running or Team.LeadTurn ? new JsonObject { ["text"] = $"Step {Math.Min(t.At + 1, total)} of {total}", ["tone"] = "info" } : null,
            ["items"] = items,
        };
    }
}
