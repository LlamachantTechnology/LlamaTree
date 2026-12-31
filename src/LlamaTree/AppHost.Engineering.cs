using System.Text.Json;
using LlamaTree.Panels;
using LlamaTree.Relay;
using LlamaTree.Sessions;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;
using LlamaTree.Terminal;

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
    private sealed class WorkerSessions(SessionControl control, AppHost app) : IWorkerSessions
    {
        public TokenUse? Used(string session) => Read(session).Totals;

        /// <summary>
        /// The session is found on the app's thread, as everywhere; its agent's transcript is read off it. Claude
        /// Code, Codex and Antigravity each name the conversation a session is in, and it is that conversation's
        /// transcript the totals are read from: the name goes with them, taken before and after the read, and left
        /// out when the session moved to another conversation in between. None of them says in so many words that a
        /// conversation began again, and no other agent writes down what it uses.
        /// </summary>
        public SessionRead Read(string session)
        {
            var found = Found(session);
            if (found is not { Agent.Conversations: { } store } s) return new SessionRead(null);
            var before = s.Info.Conversation;
            var used = store.Used(s);
            return new SessionRead(used, used != null && before == s.Info.Conversation ? before : null);
        }

        private TerminalSession? Found(string session)
        {
            if (Environment.CurrentManagedThreadId == app.appThread) return app.sessions.GetValueOrDefault(session);
            var done = new TaskCompletionSource<TerminalSession?>(TaskCreationOptions.RunContinuationsAsynchronously);
            app.RunOnUi(() => done.TrySetResult(app.sessions.GetValueOrDefault(session)));
            // The app's thread is busy (starting up, say): numbers can wait for the next time they're read.
            if (!done.Task.Wait(TimeSpan.FromSeconds(3))) throw new TimeoutException();
            return done.Task.Result;
        }

        /// <summary>The command the session has, as it was started: what a run compares with what it asked for. Null when it can't be read now.</summary>
        public string? CommandOf(string session) => StartOf(session)?.Command;

        /// <summary>
        /// The session's process: the command it was started with (the session's command can be edited in the window
        /// afterwards, which changes nothing of a process that is running), and which start of the session it is, by
        /// the count of its starts and when this one was. A session not started yet has its command as it stands.
        /// </summary>
        public SessionStart? StartOf(string session)
        {
            try { return Found(session) is { } s ? Of(s) : null; }
            catch (TimeoutException) { return null; }
        }

        /// <summary>The process <paramref name="s"/> has now, as <see cref="StartOf"/> gives it and as a run is told of it when it starts (<see cref="AppHost.StartProcess"/>).</summary>
        public static SessionStart Of(TerminalSession s) => new(s.StartedCommand ?? s.Info.Command, $"{s.Generation} {s.StartedUtc.Ticks}");

        public bool Running(string session) => control.Find(session) is { Running: true };

        public void Prompt(string session, string text) => app.RunOnUi(() => app.TypeWithOrWithoutWindow(session, text));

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
        var workers = new WorkerSessions(Driving, this);
        var (workspaces, changes) = (new GitWorkspaces(), new TeamSnapshots());
        var host = new ControlHost(this);
        EngineeringRuns? made = null;
        var runs = made = new EngineeringRuns(SessionStore.AppDataFolder, teams.Store,
            c => new EngineeringDispatch(c, workers, workspaces, changes, checks, what => made?.Troubled(c.Run.RunId, what))
            {
                // News of a request between two tasks goes as a message between their sessions: held to the same rules
                // and your answers as any other, and refused where the run keeps the two apart.
                // Whether one of a run's AIs can be started here: by the agents found installed when last looked (at most a minute before a run starts); all of them while that isn't known.
                Available = command => installedAgents is not { } known || (Agents.For(command) is { } agent && known.Contains(agent.Id)),
                Carry = (from, to, text) =>
                {
                    try { return relay.Send(from, to, text).Outcome != SendOutcome.Denied; }
                    catch (RelayException) { return false; }
                },
            }.Attach())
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
        // What a run kept as ready to take was checked for the branch as it was before LlamaTree closed: each is
        // offered again only once its branch is seen to be there still. Read in the background; it changes nothing kept.
        foreach (var run in runs.All.Where(r => EngineeringBoard.Result(r) != null).ToList())
        {
            var (id, folder) = (run.RunId, LandingFolder(run));
            _ = Task.Run(() => runs.RevalidateAsync(id, folder));
        }
        runs.KeepTime();
        return runs;
    }

    // ---------------------------------------------------------------- with no window open

    /// <summary>The size a session is started at when there's no window to say: a window that attaches later gives it its own.</summary>
    private const int NoWindowCols = 120, NoWindowRows = 40;

    /// <summary>Workers' sessions that couldn't be started without a window, to be started by the next one.</summary>
    private readonly HashSet<string> heldForWindow = [];

    /// <summary>
    /// Starts a run's worker session when no window is open to do it. An AI whose first prompt goes on its command line
    /// is started here, at a size of the app's choosing, and works on with nobody watching. One whose prompt has to be
    /// typed once it's up can't be: its task is held, saying so, until a window opens and starts it. On the app thread.
    /// </summary>
    private async void StartWithoutWindow(TerminalSession s)
    {
        try
        {
            if (webReady || s.IsRunning || !sessions.ContainsKey(s.Id)) return;
            if (s.FirstPromptOnce != null && CommandLineResolver.RunsDirectly(s.Info.Command, SessionEnvironment.Build()) && await AgentReady(s) && !webReady && !s.IsRunning)
            {
                tails[s.Id].Clear();
                using var size = JsonDocument.Parse($$"""{ "cols": {{NoWindowCols}}, "rows": {{NoWindowRows}} }""");
                StartProcess(s, size.RootElement);
                FollowAgent(s);
                NoteRunning(s, true);
                RunningChanged?.Invoke();
                return;
            }
            if (webReady || s.IsRunning) return;
            heldForWindow.Add(s.Id);
            if (engineering != null) await engineering.HeldAsync(s.Id, true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            AppLog.Warn($"engineering: \"{s.Info.Name}\" couldn't be started without a window: {ex.Message}");
            heldForWindow.Add(s.Id);
        }
    }

    /// <summary>
    /// Workers' sessions with a task under way that were never started: the window was asked to, and went before it did
    /// (or there was none). Their first prompt is still theirs to be given.
    /// </summary>
    private List<TerminalSession> UnstartedWorkers() => engineering is not { } runs ? []
        : [.. sessions.Values.Where(s => s.Info.Run != null && !s.IsRunning && s.FirstPromptOnce != null && runs.Working(s.Id))];

    /// <summary>The window has gone: a worker it was asked to start and didn't is started here, or held for the next window.</summary>
    private void WindowGoneForWorkers()
    {
        foreach (var s in UnstartedWorkers()) StartWithoutWindow(s);
    }

    /// <summary>A window's page is ready: the workers' sessions that waited for one are started by it.</summary>
    private void StartHeldForWindow()
    {
        foreach (var id in heldForWindow.Union(UnstartedWorkers().Select(s => s.Id)).ToList())
            if (sessions.TryGetValue(id, out var s) && !s.IsRunning) Post(new { type = "control.start", id });
            else heldForWindow.Remove(id);
    }

    /// <summary>A session is being started by the window: if it was held for one, its task's time runs again.</summary>
    private void NoLongerHeld(string id)
    {
        if (heldForWindow.Remove(id) && engineering is { } runs) _ = runs.HeldAsync(id, false);
    }

    /// <summary>Types a kept session's next task into it: by the page, as you would; or, with no window open, straight to its terminal.</summary>
    private void TypeWithOrWithoutWindow(string id, string text)
    {
        if (webReady || !sessions.TryGetValue(id, out var s) || !s.IsRunning) { new ControlHost(this).TypePrompt(id, text); return; }
        s.Write(text.Replace("\r", "").Replace('\n', ' '));
        _ = Task.Delay(700).ContinueWith(_ => RunOnUi(() => { if (s.IsRunning) s.Write("\r"); }), TaskScheduler.Default);
    }

    /// <summary>The folder whose branch a run's result would be taken onto: its lead's, or the repository's when that session is gone.</summary>
    private string LandingFolder(EngineeringRun run) => sessions.TryGetValue(run.LeadSessionId, out var led) ? led.Info.Directory : run.RepoIdentity;

    /// <summary>The runs as the page shows them: one for each lead (its latest that wasn't stopped), and whether a new one can be started.</summary>
    private object EngineeringMessage() => EngineeringMessage(engineering);

    internal static object EngineeringMessage(EngineeringRuns? runs) => new
    {
        type = "engineering",
        enabled = runs?.Enabled == true,
        runs = (runs?.All ?? []).Select(r => r.LeadSessionId).Distinct().Select(lead => EngineeringBoard.Shown(runs!.All, lead)).OfType<EngineeringRun>().Select(r => runs!.PageOf(r)),
        // The sessions with a run that's over, stopped ones included: what it left behind can be cleared up from their menu.
        finished = (runs?.All ?? []).Where(r => RunStatus.Over(EngineeringScheduler.Status(r))).Select(r => r.LeadSessionId).Distinct(),
        // Every limit the start dialog states before a run is started, so what it says is what the host holds to:
        // how many may write, how many of a run's sessions may have a task at once, how long a task may take, how
        // many constraints and checks and how long each constraint; and of the sessions all this profile's runs
        // share (sessions), how many have work now (sessionsBusy).
        limits = new
        {
            goal = EngineeringBoard.MaxGoal, reason = EngineeringBoard.MaxReason, answer = EngineeringBoard.MaxAnswer, writers = EngineeringBoard.MaxWriters,
            atOnce = EngineeringBoard.MaxAtOnce, taskMinutesMin = EngineeringBoard.MinTaskMinutes, taskMinutesMax = EngineeringBoard.MaxTaskMinutes,
            constraints = EngineeringBoard.MaxConstraints, constraint = EngineeringBoard.MaxConstraint, checks = EngineeringBoard.MaxChecks,
            sessions = runs?.MaxSessions ?? EngineeringFeature.DefaultMaxSessions, sessionsBusy = runs?.Busy ?? 0,
        },
    };

    /// <summary>The lead's Run panel: the run the window shows for it (see <see cref="EngineeringBoard.Shown"/>), or none once every run of its was stopped.</summary>
    private void ShowRunPanel(EngineeringRuns runs, string lead)
    {
        if (!sessions.ContainsKey(lead)) return;
        try
        {
            if (EngineeringBoard.Shown(runs.All, lead) is not { } run) { panelStore.Close(lead, EngineeringBoard.PanelId); return; }
            using var doc = JsonDocument.Parse(runs.PanelOf(run).ToJsonString());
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
        if (type is "engineering.options" or "engineering.options.save" or "engineering.attend" ||
            type.StartsWith("engineering.app.", StringComparison.Ordinal) || type.StartsWith("engineering.pr.", StringComparison.Ordinal))
            return await WorkflowRequestAsync(runs, type, msg);
        if (type == "engineering.start")
        {
            var id = Str(msg, "id");
            if (serverSessions.ContainsKey(id)) throw new ArgumentException("Engineering runs aren't available for a session on a server: they need a lead on this computer.");
            if (!sessions.TryGetValue(id, out var s)) throw new ArgumentException("That session isn't here any more.");
            if (s.Agent == null) throw new ArgumentException("A run needs an AI agent as the lead, such as claude or codex. This session runs another command.");
            var start = EngineeringBoard.Start(msg, await InstalledAgentsAsync());
            if (start.Applications != null) throw new ArgumentException("Preview and approve the local launch in the window.");
            if (msg.TryGetProperty("appApproval", out var approval) && approval.ValueKind != JsonValueKind.Null)
                start = start with { Applications = await ApprovedApplication(runs, approval, id) };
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

        // Each check as it would be taken, with the command in its parts as it would be started and everything that would stand in the way.
        if (type == "engineering.checks") return RepositoryProfiles.Preview(msg);

        if (type == "engineering.profile")
        {
            // What kind of repository the session is in, and the checks suggested for it: read from the names of its files, and nothing is run.
            var id = Str(msg, "id");
            if (!sessions.TryGetValue(id, out var s)) throw new ArgumentException("That session isn't here any more.");
            return EngineeringProfile(runs, s.Info.Directory);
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
        if (type == "engineering.read") return EngineeringRead(runs, msg);

        if (type == "engineering.record")
        {
            // The run written down to be checked again without LlamaTree; shown in its folder, sent nowhere.
            // The branch is looked at first: what the record says there was to take is what there is now, not what was last seen.
            // And the record is of the run as it is after that look (a branch seen to have moved takes a review of what was combined with it).
            var run = coordinator.Run;
            var record = await runs.RecordAsync(run.RunId, LandingFolder(run), DateTime.UtcNow);
            // "shared": the copy to give to someone else, with what is this computer's and what looks like a secret taken out.
            // Written beside the full record, which stays as it is; neither is sent anywhere.
            var shared = msg.TryGetProperty("shared", out var asked) && asked.ValueKind == JsonValueKind.True;
            if (shared) record = RecordRedaction.Shared(record);
            try
            {
                var path = runs.Store.WriteRecord(run.RunId, record.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), EngineeringRecord.Text(record), shared);
                ShowInFolder(path);
                return new { path };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ArgumentException("The record couldn't be written: " + ex.Message);
            }
        }

        if (type == "engineering.land")
        {
            // What would land on the lead's branch as it is now: the result, or the result combined with it and checked.
            _ = runs.Land(coordinator.Run.RunId, LandingFolder(coordinator.Run), new CheckRunner(runs.Store));
            return null;
        }

        if (type == "engineering.reviewLanding")
        {
            // "Review combined result": a reviewer of the run reads exactly what the latest check against the branch combined.
            return new { task = await runs.ReviewLandingAsync(coordinator.Run.RunId, LandingFolder(coordinator.Run)) };
        }

        if (type == "engineering.acceptance")
        {
            // A new version of the examples the run's result is held to, given by the person: the earlier ones stay kept.
            var kept = await runs.KeepExamplesAsync(coordinator.Run.RunId, LandingFolder(coordinator.Run), current => EngineeringBehaviour.Read(msg, current));
            return new { version = kept.Version, identity = kept.Identity };
        }

        if (type == "engineering.copyTake")
            return new { command = await runs.ConfirmTakeAsync(coordinator.Run.RunId, LandingFolder(coordinator.Run), Str(msg, "shown")) };

        if (type == "engineering.target")
        {
            // The run is about to be shown to be acted on: its branch is looked at again, and what was checked for it
            // as it was is offered only if it is still there. Nothing is changed; the page is sent again if that differs.
            await runs.RevalidateAsync(coordinator.Run.RunId, LandingFolder(coordinator.Run));
            return null;
        }

        if (type == "engineering.recover")
        {
            // A run held because it couldn't be saved when LlamaTree opened it again: tried once more.
            if (await runs.RecoverAsync(coordinator.Run.RunId) is { } still) throw new ArgumentException(still);
            return null;
        }

        var result = await coordinator.SendAsync(EngineeringDecision(msg));
        if (!result.Ok)
        {
            // Decided on something that is no longer what the run holds: the window is sent the run as it is now, so
            // what it shows, and what a new decision would be made on, is that.
            // So too when the run it was asked of had finished meanwhile: the window is sent the run as it ended.
            if (StaleDecision(result) || result.Code == EngineeringScheduler.RunOver) Post(EngineeringMessage());
            throw new ArgumentException(result.Message);
        }
        return null;
    }

    /// <summary>The kind of repository in <paramref name="directory"/> and the checks suggested for it (<see cref="RepositoryProfiles.Detect"/>). Part of the preview: refused, in words for the person, while that is off.</summary>
    internal static object EngineeringProfile(EngineeringRuns runs, string directory) =>
        runs.Enabled ? RepositoryProfiles.Detect(directory) : throw new ArgumentException("Engineering runs are a preview that's off for this profile.");

    /// <summary>
    /// What a check of a run printed, a piece at a time, for the window (an "engineering.read" message: the run, the
    /// log's reference under "artifact", and where to read from under "cursor"). Any log of that run is read
    /// (<see cref="EngineeringLogs.Of"/>: the checks tried before the work came in, each go at them on a result or on
    /// what would land, and each of those with a file broken on purpose), up to <see cref="EngineeringLogs.DesktopPage"/>
    /// characters at a time, and nothing else is: not another run's log, not something this run keeps that isn't a
    /// log, not anything that isn't a reference. The answer says which log it is (what), where it stands (state:
    /// "kept", or "expired" for one that is no longer on disk, which then has no text), whether it was cut short when
    /// it was kept (cut), and what must be said with it (note). Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    internal static object EngineeringRead(EngineeringRuns runs, JsonElement msg)
    {
        var coordinator = runs.Of(Str(msg, "run")) ?? throw new ArgumentException("That run isn't here any more.");
        var cursor = msg.TryGetProperty("cursor", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : 0;
        var page = EngineeringLogs.Read(coordinator.Run, runs.Store, OptStr(msg, "artifact"), cursor, EngineeringLogs.DesktopPage)
            ?? throw new ArgumentException("That isn't a log of this run's checks, so there is nothing to show for it.");
        return new { text = page.Text, next = page.Next, state = page.State, cut = page.Cut, note = page.Note, what = page.Log.What, kind = page.Log.Kind, characters = page.Characters };
    }

    /// <summary>Whether a decision was refused for what it was made on: the task isn't as it was shown, or the decision doesn't say what it was shown.</summary>
    internal static bool StaleDecision(EngineeringResult result) => result is { Ok: false, Code: EngineeringScheduler.StaleDecision or EngineeringScheduler.UnboundDecision };

    /// <summary>
    /// The command a decision made in the window is (an "engineering.decide" message): its action, the task or question
    /// it is about, the words written for it, and for what is decided on a task as it was shown (accept as it is, run
    /// or give out again, have it mended) what it was shown as, under "seen" (see <see cref="DecisionBinding"/>). A
    /// message without one, as a window from before this was asked for sends, is still made into its command, with
    /// nothing seen: the run refuses that (unbound_decision) rather than take it for the task as it happens to be now.
    /// Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    /// <summary>A whole number a decision carries under <paramref name="name"/>, typed or as a number; null when it is left out or empty.</summary>
    private static long? Whole(JsonElement msg, string name)
    {
        if (!msg.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null || (v.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(v.GetString()))) return null;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n is >= 0 and <= int.MaxValue * 100L ? n
            : v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString()!.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var typed) ? typed
            : throw new ArgumentException("A budget is a whole number, or left empty for none.");
    }

    internal static EngineeringCommand EngineeringDecision(JsonElement msg)
    {
        var words = (OptStr(msg, "text") ?? "").Trim();
        var seen = DecisionBinding.Read(msg);
        // What it was shown as names its task: a message that names another is two decisions in one, and is neither.
        if (seen != null && OptStr(msg, "task") is { Length: > 0 } named && named != seen.TaskId) throw new ArgumentException("That decision names one task and was shown for another, so it wasn't taken.");
        return Str(msg, "action") switch
        {
            "answer" => words.Length is > 0 and <= EngineeringBoard.MaxAnswer ? new AnswerQuestion(Str(msg, "question"), words)
                : throw new ArgumentException($"Write the answer (up to {EngineeringBoard.MaxAnswer} characters)."),
            "accept" => words.Length is > 0 and <= EngineeringBoard.MaxReason ? new AcceptException(Str(msg, "task"), words, seen)
                : throw new ArgumentException($"Say why it's accepted as it is (up to {EngineeringBoard.MaxReason} characters): the reason is kept with the run."),
            "applicationChoice" => new ApplicationChoice(Str(msg, "decisionId"), Str(msg, "binding"), Str(msg, "scenario"), OptStr(msg, "invocation"), words),
            "retry" => new Retry(Str(msg, "task"), seen),
            "fix" => words.Length <= EngineeringBoard.MaxReason ? new RequestFix(words.Length > 0 ? words : null, seen)
                : throw new ArgumentException($"What you add for whoever mends it can be up to {EngineeringBoard.MaxReason} characters."),
            "release" => new Release(Str(msg, "task"), seen),
            // For the run that was on show when it was asked: taken only by that run, and only while it is under way.
            "pause" => new Pause(OptStr(msg, "run")),
            "resume" => new Resume(OptStr(msg, "run")),
            "stop" => new Cancel(OptStr(msg, "run")),
            // The budget as it is to be from now (a number, or nothing for none), for the stop that was on show when it was decided.
            "raiseBudget" => new RaiseBudget(Whole(msg, "tokens"), Whole(msg, "minutes") is { } minutes ? (int)Math.Min(minutes, int.MaxValue) : null, BudgetBinding.Read(msg) ?? throw new ArgumentException("That doesn't say which budget stop it was decided on, so it wasn't taken.")),
            _ => throw new ArgumentException("LlamaTree doesn't know that decision."),
        };
    }
}
