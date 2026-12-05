using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Sessions;
using LlamaTree.Teams;

namespace LlamaTree;

// Teams: a session opened with collaborators (New Session › "Yes, add collaborators"). The lead's agent asks for each
// hand-off through the panel server's team tools; Teams.TeamRunner makes them, and the team shows in a panel of the
// lead's session.
internal sealed partial class AppHost
{
    /// <summary>The teams and their hand-offs; kept in teams.json. Null until <see cref="StartPanels"/>.</summary>
    private TeamRunner? teams;

    /// <summary>The id of the panel that shows a lead's team.</summary>
    internal const string TeamPanelId = "team";

    private TeamRunner StartTeams()
    {
        var runner = new TeamRunner(new TeamStore(Path.Combine(SessionStore.AppDataFolder, "teams.json")), Driving, new TeamSnapshots());
        runner.Keep(order.ToHashSet());
        runner.Store.Changed += lead => RunOnUi(() =>
        {
            ShowTeamPanel(lead);
            Post(TeamsMessage());
        });
        foreach (var t in runner.Store.All()) ShowTeamPanel(t.Lead, runner);   // what was under way when the app closed shows as failed
        return runner;
    }

    /// <summary>The teams as the page shows them: on the lead's tile, and on its collaborators'.</summary>
    private object TeamsMessage() => new
    {
        type = "teams",
        teams = (teams?.Store.All() ?? []).Select(t => teams!.Store.Read(t.Lead, x => new
        {
            lead = x.Lead,
            workflow = x.Workflow,
            workflowName = TeamWorkflows.Name(x.Workflow),
            preview = TeamPrompts.Preview(x),
            members = x.Members.Select(m => new { id = m.Id, name = m.Name, role = TeamRoles.Name(m.Role), lead = m.Lead, session = m.Session, state = m.State }).ToList(),
        })).Where(x => x != null),
    };

    /// <summary>
    /// Makes the team an added session asked for (its "team" object), and what its lead is told first: the briefing, and
    /// the task too when the session came with a first prompt. Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    private void AddTeam(TerminalSession lead, TeamSpec spec, bool resumes)
    {
        if (teams == null) throw new ArgumentException("Collaborators need LlamaTree's panels, which couldn't start.");
        if (lead.Agent == null) throw new ArgumentException("Collaborators need an AI agent as the lead: choose one as the command.");
        var team = spec.Build(lead.Id, lead.Info.Command);
        var briefing = TeamPrompts.Briefing(team);
        if (lead.FirstPromptOnce is { Length: > 0 } task)
            briefing = TeamPrompts.Plain(briefing[..briefing.LastIndexOf("For now,", StringComparison.Ordinal)] + "The person's task:\n" + task, Relay.SessionControl.MaxPrompt);
        // A new conversation starts with it; a conversation picked to carry on gets it typed once its agent is up.
        if (resumes) lead.PromptAfterStart = briefing;
        else lead.FirstPromptOnce = briefing;
        lead.SendPromptOnce = true;
        _ = teams.CreateAsync(team, lead.Info.Directory);
    }

    private void ShowTeamPanel(string lead) => ShowTeamPanel(lead, teams);

    /// <summary>The lead's Team panel: each participant's name, role, state and answer, with a way to retry one that failed.</summary>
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
        var step = t.Step;
        var items = new JsonArray
        {
            new JsonObject
            {
                ["key"] = "Workflow",
                ["title"] = TeamWorkflows.Name(t.Workflow),
                ["subtitle"] = Clip(TeamPrompts.Preview(t), 300),
                ["details"] = t.Task is { Length: > 0 } task ? "**The task**\n\n" + Clip(task, 4000) : null,
            },
        };
        foreach (var m in t.Members)
        {
            var mine = !m.Lead && step != null && m.Step == step.Id;
            var (label, tone) = m.Lead ? ("Lead", "info") : m.State switch
            {
                TeamMember.Working => ("Working", "info"),
                TeamMember.Asking => ("Needs your answer", "warning"),
                TeamMember.Done => ("Done", "success"),
                TeamMember.Failed => ("Failed", "danger"),
                _ => (m.Session == null ? "Not started" : "Ready", "neutral"),
            };
            var subtitle = m.Lead ? "Leads the team: give it the task in this session, and it reports back here."
                : m.State switch
                {
                    TeamMember.Failed => $"Unfinished: {m.Doing ?? "its step"}. {m.Error}",
                    TeamMember.Asking => $"{m.Doing}: it's waiting for your answer in its own session (a permission prompt, or a question as it starts, such as trusting the folder).",
                    TeamMember.Ready when m.Doing == null || !mine => "Starts when its turn comes, in a session of its own.",
                    TeamMember.Ready => $"{m.Doing}: waiting its turn.",
                    _ => m.Doing ?? "",
                };
            var item = new JsonObject
            {
                ["key"] = Clip(m.Name, 40),
                ["title"] = TeamRoles.Name(m.Role) + (m.Role == TeamRoles.Custom ? ": " + Clip(m.RoleNote, 150) : ""),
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
        var busy = t.Members.Count(m => m.State is TeamMember.Working or TeamMember.Asking);
        var stage = step == null ? "waiting for a task" : step.State switch
        {
            TeamStep.Running => "under way",
            TeamStep.Failed => "stopped: someone didn't finish",
            _ => "last step done",
        };
        return new JsonObject
        {
            ["id"] = TeamPanelId,
            ["title"] = "Team",
            ["subtitle"] = Clip($"{t.Members.Count} participants · {stage}", 120),
            ["badge"] = failed > 0 ? new JsonObject { ["text"] = $"{failed} failed", ["tone"] = "danger" }
                : busy > 0 ? new JsonObject { ["text"] = $"{busy} working", ["tone"] = "info" } : null,
            ["items"] = items,
        };
    }
}
