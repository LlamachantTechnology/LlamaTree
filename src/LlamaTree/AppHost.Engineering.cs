using System.Text.Json;
using LlamaTree.Panels;
using LlamaTree.Relay;
using LlamaTree.Sessions;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;

namespace LlamaTree;

// Engineering runs in the app: the runs of this profile, opened before any agent's call is taken, and what carries out
// what they decide (sessions through the same control, rules and limits as a workflow's collaborators), and the person's
// side of one: starting it, its board beside the lead's terminal, and the decisions that are theirs alone. A preview,
// off unless the profile turns it on (EngineeringFeature).
internal sealed partial class AppHost
{
    /// <summary>This profile's engineering runs. Null until <see cref="StartPanels"/>.</summary>
    private EngineeringRuns? engineering;

    /// <summary>A run's workers' sessions, started and stopped as a workflow's collaborators are: by LlamaTree, for the lead.</summary>
    private sealed class WorkerSessions(SessionControl control) : IWorkerSessions
    {
        public async Task<string> StartAsync(string lead, string name, string command, string brief, string directory, SessionWork work, Func<string, Task> bound) =>
            (await control.StartMemberAsync(lead, name, command, brief, directory: directory, work: work, bound: bound)).Id;

        public void Stop(string lead, string session)
        {
            try { control.Stop(lead, session); }
            catch (ControlException) { /* gone already, or no longer the lead's: there's nothing left to stop */ }
        }
    }

    private EngineeringRuns StartEngineering(TeamRunner teams)
    {
        var store = new EngineeringStore(SessionStore.AppDataFolder);
        var checks = new CheckRunner(store);
        var workers = new WorkerSessions(Driving);
        var (workspaces, changes) = (new GitWorkspaces(), new TeamSnapshots());
        var host = new ControlHost(this);
        var runs = new EngineeringRuns(SessionStore.AppDataFolder, teams.Store, c => new EngineeringDispatch(c, workers, workspaces, changes, checks).Attach())
        {
            Known = () => [.. host.Sessions().Select(s => (s.Id, s.Name))],
        };
        // Held before anything else happens: what was under way when LlamaTree closed isn't started again by itself.
        // Not on this thread's own queue, which is waiting here.
        foreach (var problem in Task.Run(runs.OpenAsync).GetAwaiter().GetResult()) AppLog.Warn("engineering: " + problem);
        runs.Changed += run => RunOnUi(() =>
        {
            ShowRunPanel(runs, run.LeadSessionId);
            Post(EngineeringMessage(runs));
        });
        foreach (var lead in runs.All.Select(r => r.LeadSessionId).Distinct().ToList()) ShowRunPanel(runs, lead);
        runs.KeepTime();
        return runs;
    }

    /// <summary>The runs as the page shows them: one for each lead (its latest that wasn't stopped), and whether a new one can be started.</summary>
    private object EngineeringMessage() => EngineeringMessage(engineering);

    private static object EngineeringMessage(EngineeringRuns? runs) => new
    {
        type = "engineering",
        enabled = runs?.Enabled == true,
        runs = (runs?.All ?? []).Select(r => r.LeadSessionId).Distinct().Select(lead => EngineeringBoard.Shown(runs!.All, lead)).OfType<EngineeringRun>().Select(EngineeringBoard.Page),
        // The sessions with a run that's over, stopped ones included: what it left behind can be cleared up from their menu.
        finished = (runs?.All ?? []).Where(r => RunStatus.Over(EngineeringScheduler.Status(r))).Select(r => r.LeadSessionId).Distinct(),
        limits = new
        {
            goal = EngineeringBoard.MaxGoal, reason = EngineeringBoard.MaxReason, answer = EngineeringBoard.MaxAnswer, writers = EngineeringBoard.MaxWriters,
            sessions = runs?.MaxSessions ?? EngineeringFeature.DefaultMaxSessions,
        },
    };

    /// <summary>The lead's Run panel: the run the window shows for it (see <see cref="EngineeringBoard.Shown"/>), or none once every run of its was stopped.</summary>
    private void ShowRunPanel(EngineeringRuns runs, string lead)
    {
        if (!sessions.ContainsKey(lead)) return;
        try
        {
            if (EngineeringBoard.Shown(runs.All, lead) is not { } run) { panelStore.Close(lead, EngineeringBoard.PanelId); return; }
            using var doc = JsonDocument.Parse(EngineeringBoard.Panel(run).ToJsonString());
            panelStore.Show(lead, doc.RootElement);
        }
        catch (PanelException ex)
        {
            AppLog.Warn("The run panel couldn't be shown: " + ex.Message);
        }
    }

    /// <summary>
    /// What the person does about a run, from the window: start one in a session, decide what only they can (answer a
    /// worker's question, accept something as it is, give a task out again, pause, carry on, stop), and read what the
    /// checks printed. Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    private async Task<object?> EngineeringRequestAsync(string type, JsonElement msg)
    {
        var runs = engineering ?? throw new ArgumentException("Engineering runs need LlamaTree's panels, which couldn't start.");
        if (type == "engineering.start")
        {
            var id = Str(msg, "id");
            if (serverSessions.ContainsKey(id)) throw new ArgumentException("Engineering runs aren't available for a session on a server: they need a lead on this computer.");
            if (!sessions.TryGetValue(id, out var s)) throw new ArgumentException("That session isn't here any more.");
            if (s.Agent == null) throw new ArgumentException("A run needs an AI agent as the lead, such as claude or codex. This session runs another command.");
            var start = EngineeringBoard.Start(msg, await InstalledAgentsAsync());
            var from = await CandidateBuilder.BaseAsync(s.Info.Directory);
            var run = await runs.StartAsync(id, s.Info.Directory, start);
            var brief = EngineeringPrompts.LeadBrief(run);
            if (!s.IsRunning)
            {
                (s.ResumePrompt, s.SendPromptOnce) = (brief, true);
                Post(new { type = "control.start", id, restart = true });
            }
            else Post(new { type = "control.prompt", id, text = brief });
            return new { runId = run.RunId, leftOut = from.LocalEdits };
        }

        if (type == "engineering.cleanup")
        {
            // What the finished runs a session led left behind; with "remove", those of them the person picked are removed first.
            var lead = Str(msg, "id");
            var over = runs.All.Where(r => r.LeadSessionId == lead && RunStatus.Over(EngineeringScheduler.Status(r))).ToList();
            var changes = new TeamSnapshots();
            var done = new List<Removed>();
            if (msg.TryGetProperty("remove", out var picked) && picked.ValueKind == JsonValueKind.Array)
            {
                var chosen = picked.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object).Select(p => (Run: OptStr(p, "run") ?? "", Attempt: OptStr(p, "attempt") ?? "")).ToList();
                var withIgnored = msg.TryGetProperty("ignored", out var ig) && ig.ValueKind == JsonValueKind.True;
                foreach (var run in over)
                    done.AddRange(await EngineeringCleanup.RemoveAsync(run, [.. chosen.Where(c => c.Run == run.RunId).Select(c => c.Attempt)], withIgnored, changes));
            }
            var left = new List<Leftover>();
            foreach (var run in over) left.AddRange(await EngineeringCleanup.PreviewAsync(run, changes));
            return new
            {
                items = left.Select(l => new { run = l.RunId, attempt = l.AttemptId, task = l.Task, folder = l.Folder, branch = l.Branch, removable = l.Removable, note = l.Note, ignored = l.Ignored }),
                done = done.Select(d => new { run = d.RunId, attempt = d.AttemptId, ok = d.Ok, message = d.Message }),
            };
        }

        var coordinator = runs.Of(Str(msg, "run")) ?? throw new ArgumentException("That run isn't here any more.");
        if (type == "engineering.read")
        {
            // Only what the run's checks printed, a piece at a time.
            var artifact = Str(msg, "artifact");
            if (coordinator.Run.Evidence.All(e => e.LogRef != artifact) || runs.Store.ReadArtifact(coordinator.Run.RunId, artifact) is not { } text)
                throw new ArgumentException("That output isn't kept any more.");
            var at = msg.TryGetProperty("cursor", out var c) && c.TryGetInt32(out var n) ? Math.Clamp(n, 0, text.Length) : 0;
            var end = Math.Min(text.Length, at + 60_000);
            return new { text = text[at..end], next = end < text.Length ? end : (int?)null };
        }

        var words = (OptStr(msg, "text") ?? "").Trim();
        EngineeringCommand command = Str(msg, "action") switch
        {
            "answer" => words.Length is > 0 and <= EngineeringBoard.MaxAnswer ? new AnswerQuestion(Str(msg, "question"), words)
                : throw new ArgumentException($"Write the answer (up to {EngineeringBoard.MaxAnswer} characters)."),
            "accept" => words.Length is > 0 and <= EngineeringBoard.MaxReason ? new AcceptException(Str(msg, "task"), words)
                : throw new ArgumentException($"Say why it's accepted as it is (up to {EngineeringBoard.MaxReason} characters): the reason is kept with the run."),
            "retry" => new Retry(Str(msg, "task")),
            "fix" => words.Length <= EngineeringBoard.MaxReason ? new RequestFix(words.Length > 0 ? words : null)
                : throw new ArgumentException($"What you add for whoever mends it can be up to {EngineeringBoard.MaxReason} characters."),
            "release" => new Release(Str(msg, "task")),
            "pause" => new Pause(),
            "resume" => new Resume(),
            "stop" => new Cancel(),
            _ => throw new ArgumentException("LlamaTree doesn't know that decision."),
        };
        var result = await coordinator.SendAsync(command);
        if (!result.Ok) throw new ArgumentException(result.Message);
        return null;
    }
}
