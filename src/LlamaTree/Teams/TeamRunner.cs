using LlamaTree.Relay;

namespace LlamaTree.Teams;

/// <summary>
/// Makes a team's hand-offs: the lead's agent says what step comes next (team_run, team_ask), and this decides who is
/// asked what and in which order by the team's workflow, starts each collaborator with its own agent when its turn
/// comes, gives reviewers a snapshot of the changes, waits for the answers and keeps them (see <see cref="TeamStore"/>).
/// Collaborators are sessions the lead started, through <see cref="SessionControl"/>, so the same limits, permissions,
/// pause and log apply, and the lead can look at or stop them like any helper. One step runs at a time for a team.
/// A failed participant stops its step where it is; retrying runs only what hasn't finished. Thread safe.
/// </summary>
internal sealed class TeamRunner
{
    private readonly TeamStore store;
    private readonly SessionControl control;
    private readonly ITeamChanges changes;
    private readonly Lock gate = new();
    private readonly Dictionary<string, (Task Task, CancellationTokenSource Cancel)> running = [];

    /// <summary>The collaborators asked now, by hand-off: each gets its answer when it hands one in with team_answer.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<string>> handedIn = new();

    /// <summary>The leads waiting in team_wait now, and those that have read their last step's results.</summary>
    private readonly Dictionary<string, int> waiting = [];
    private readonly HashSet<string> collected = [];

    /// <summary>
    /// How long after a step ends its lead is told so, when it wasn't waiting for it and hasn't asked since: a lead that
    /// ended its turn (to tell the person a collaborator needs an answer, say) would otherwise never learn the results
    /// came in. Zero: never.
    /// </summary>
    public TimeSpan TellLeadAfter { get; set; } = TimeSpan.FromSeconds(30);

    public TeamRunner(TeamStore store, SessionControl control, ITeamChanges changes)
    {
        this.store = store;
        this.control = control;
        this.changes = changes;
    }

    public TeamStore Store => store;

    /// <summary>How long a collaborator may take over one step before it counts as failed (it can be retried).</summary>
    public TimeSpan MemberTimeout { get; set; } = TimeSpan.FromMinutes(45);

    /// <summary>How long to keep looking for a finished collaborator's answer in its conversation, which is saved a moment after it stops.</summary>
    public TimeSpan ReplyWait { get; set; } = TimeSpan.FromSeconds(40);

    public TimeSpan ReplyPoll { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How long a collaborator must stay idle, saying nothing more, before what it last said counts as its answer.</summary>
    public TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(12);

    /// <summary>How long a collaborator may sit idle without having taken its hand-off (at a question of its own as it starts) before its step fails.</summary>
    public TimeSpan StartWait { get; set; } = TimeSpan.FromMinutes(10);

    // ---------------------------------------------------------------- making and removing teams

    /// <summary>Keeps a new team, and notes its folder as it is now: what its first task's changes are measured from.</summary>
    public async Task CreateAsync(Team team, string directory)
    {
        store.Add(team);
        var baseline = await changes.SnapshotAsync(directory);
        if (baseline != null) store.Update(team.Lead, t => { t.Baseline ??= baseline; });
    }

    /// <summary>The sessions that still exist: a removed lead's team goes (its step is abandoned), a removed collaborator is started afresh when next asked.</summary>
    public void Keep(IReadOnlyCollection<string> sessions)
    {
        List<CancellationTokenSource> gone;
        lock (gate) gone = running.Where(r => !sessions.Contains(r.Key)).Select(r => r.Value.Cancel).ToList();
        foreach (var c in gone) c.Cancel();
        store.Keep(sessions);
    }

    public bool IsLead(string session) => store.IsLead(session);

    private bool Busy(string lead)
    {
        lock (gate) return running.ContainsKey(lead);
    }

    // ---------------------------------------------------------------- the lead's tools

    /// <summary>team_status: the team, how it collaborates, and what each has done so far.</summary>
    public string Status(string lead)
    {
        var text = store.Read(lead, t => TeamPrompts.Status(t, withGuide: true)) ?? throw NoTeam();
        lock (gate) if (!running.ContainsKey(lead)) collected.Add(lead);
        return text;
    }

    /// <summary>
    /// team_run: the next step of the team's workflow. <paramref name="task"/> starts a task (left out, the step carries
    /// on with the one the team is on: the recheck, or the rest of a sequence); <paramref name="notes"/> are the lead's
    /// own (what it changed or fixed, or its step's output); <paramref name="assignments"/> are the pieces of parallel
    /// work; <paramref name="again"/> allows a review round past the one review and one recheck. Starts the step and
    /// returns at once; team_wait waits for it.
    /// </summary>
    public async Task<string> RunAsync(string lead, string? task, string? notes, IReadOnlyList<(string To, string Work)>? assignments = null, bool again = false)
    {
        var folder = Folder(lead);
        if (store.Read(lead, t => t.Workflow) is not { } workflow) throw NoTeam();
        if (Busy(lead)) throw new ControlException("A step is still under way: call team_wait for its results before starting the next.");
        task = Text(task);
        notes = Text(notes);
        if (workflow == TeamWorkflows.Custom)
            throw new ControlException("This team follows the person's own instructions rather than a fixed workflow: hand work over with team_ask (team_status shows the instructions).");

        string? done = null;
        var step = store.Update(lead, t =>
        {
            // The same task again is the task carried on, where the workflow has more of it to come.
            var carriesOn = task == null || (t.Task != null && Same(task, t.Task) && workflow switch
            {
                TeamWorkflows.Review => t.Rounds > 0,
                TeamWorkflows.Sequence => t.Position > 0 && t.Position < t.Members.Count,
                _ => false,
            });
            if (carriesOn && t.Task == null) throw new ControlException("Give the task (task): the team hasn't been given one yet.");
            if (!carriesOn)
            {
                // A new task's changes are measured from where the last one's hand-offs left the folder.
                (t.Task, t.Rounds, t.Position) = (task, 0, 0);
                t.Baseline = t.LastSnapshot ?? t.Baseline;
            }
            var s = new TeamStep { Id = NewId(), Notes = notes, Started = DateTime.UtcNow };
            var collaborators = t.Collaborators.ToList();
            switch (workflow)
            {
                case TeamWorkflows.Review:
                {
                    if (t.Rounds >= 2 && !again)
                        throw new ControlException("This task has had its review and its recheck. Report to the person now, with any disagreements that remain; another round needs them to ask for it (then call team_run with again: true).");
                    s.Kind = t.Rounds == 0 ? TeamStep.Review : TeamStep.Recheck;
                    if (s.Kind == TeamStep.Recheck) s.Previous = t.LastSnapshot;
                    // Whoever changes files acts first, one at a time (they share the folder); the reviewers then all read the same snapshot.
                    foreach (var w in collaborators.Where(m => TeamRoles.Writes(m.Role))) s.Stages.Add([w.Id]);
                    if (collaborators.Where(m => !TeamRoles.Writes(m.Role)).Select(m => m.Id).ToList() is { Count: > 0 } reviewers) s.Stages.Add(reviewers);
                    break;
                }
                case TeamWorkflows.Compare:
                    s.Kind = TeamStep.Propose;
                    s.Stages.Add(collaborators.Select(m => m.Id).ToList());
                    break;
                case TeamWorkflows.Parallel:
                {
                    s.Kind = TeamStep.Work;
                    if (assignments is not { Count: > 0 })
                        throw new ControlException($"Say who does what (assignments: for each, to and work). The collaborators: {string.Join(", ", collaborators.Select(m => m.Name))}.");
                    foreach (var (to, work) in assignments)
                    {
                        var m = Named(t, to);
                        if (Text(work) is not { } piece) throw new ControlException($"{m.Name} needs its piece of the work (work).");
                        if (!s.Pieces.TryAdd(m.Id, piece)) throw new ControlException($"{m.Name} is given two pieces: put them in one.");
                    }
                    s.Stages.Add(s.Pieces.Keys.ToList());
                    break;
                }
                default:   // a sequence: from whoever is next up to the lead's own turn, or the end
                {
                    s.Kind = TeamStep.Sequence;
                    if (t.Position < t.Members.Count && t.Members[t.Position].Lead)
                    {
                        if (notes == null)
                            throw new ControlException($"It's your own turn (number {t.Position + 1} of {t.Members.Count}): do your step, then call team_run with notes (your step's output) to carry on.");
                        t.Position++;
                    }
                    foreach (var m in t.Members.Skip(t.Position).TakeWhile(m => !m.Lead)) s.Stages.Add([m.Id]);
                    if (s.Stages.Count == 0)
                    {
                        done = "The sequence is complete: you were the last to act. Report to the person: what was done at each step, which checks ran, and what remains unresolved.";
                        return null;
                    }
                    break;
                }
            }
            if (s.Stages.Count == 0) throw new ControlException("There's nobody to hand this step to.");
            return Begin(t, s);
        });
        if (done != null) return done;
        if (step == null) throw NoTeam();
        Execute(lead, folder);
        return Started(lead, step);
    }

    /// <summary>team_ask: a question or piece of work for some collaborators at once, outside the workflow's own steps.</summary>
    public string Ask(string lead, IReadOnlyList<string> to, string? prompt, bool includeChanges = true)
    {
        var folder = Folder(lead);
        if (!store.IsLead(lead)) throw NoTeam();
        if (Busy(lead)) throw new ControlException("A step is still under way: call team_wait for its results before asking something else.");
        var text = Text(prompt) ?? throw new ControlException("Say what to ask (prompt).");
        var step = store.Update(lead, t =>
        {
            var members = to.Count == 0 || to.Any(x => string.Equals(x.Trim(), "all", StringComparison.OrdinalIgnoreCase))
                ? t.Collaborators.ToList()
                : to.Select(x => Named(t, x)).Distinct().ToList();
            var s = new TeamStep { Id = NewId(), Kind = TeamStep.Ask, Changes = includeChanges, Started = DateTime.UtcNow };
            foreach (var m in members) s.Pieces[m.Id] = text;
            s.Stages.Add(members.Select(m => m.Id).ToList());
            return Begin(t, s);
        }) ?? throw NoTeam();
        Execute(lead, folder);
        return Started(lead, step);
    }

    /// <summary>team_retry: runs the failed participants of the last step again (or the one named), then the rest of the step.</summary>
    public string Retry(string lead, string? member)
    {
        var folder = Folder(lead);
        if (!store.IsLead(lead)) throw NoTeam();
        if (Busy(lead)) throw new ControlException("A step is still under way: call team_wait first.");
        var step = store.Update(lead, t =>
        {
            var s = t.Step ?? throw new ControlException("Nothing has been handed to the collaborators yet, so there's nothing to retry.");
            var failed = t.Members.Where(m => m.Step == s.Id && m.State == TeamMember.Failed).ToList();
            if (Text(member) is { } name)
            {
                var one = Named(t, name);
                if (!failed.Contains(one)) throw new ControlException($"{one.Name} didn't fail in the last step, so there's nothing of its to retry.");
                failed = [one];
            }
            // A step also stops short when LlamaTree closed in the middle of it: whoever hadn't been asked yet is still to come.
            var pending = s.Stages.SelectMany(x => x).Select(t.Member).OfType<TeamMember>().Any(m => m.State != TeamMember.Done);
            if (failed.Count == 0 && !(s.State == TeamStep.Failed && pending))
                throw new ControlException("Nobody failed in the last step, so there's nothing to retry.");
            foreach (var m in failed) (m.State, m.Error, m.Result) = (TeamMember.Ready, null, null);
            s.State = TeamStep.Running;
            return s;
        }) ?? throw NoTeam();
        Execute(lead, folder);
        return Started(lead, step);
    }

    /// <summary>team_wait: waits for the step under way, at most <paramref name="timeout"/>, then says where it stands.</summary>
    public async Task<string> WaitAsync(string lead, TimeSpan timeout, CancellationToken cancel = default)
    {
        if (!store.IsLead(lead)) throw NoTeam();
        Task? task;
        lock (gate)
        {
            task = running.TryGetValue(lead, out var r) ? r.Task : null;
            waiting[lead] = waiting.GetValueOrDefault(lead) + 1;
        }
        try
        {
            if (task != null && timeout > TimeSpan.Zero) await Task.WhenAny(task, Task.Delay(timeout, cancel));
        }
        finally
        {
            lock (gate)
            {
                if ((waiting[lead] -= 1) <= 0) waiting.Remove(lead);
                if (!running.ContainsKey(lead)) collected.Add(lead);
            }
        }
        cancel.ThrowIfCancellationRequested();
        return store.Read(lead, t => t.Step is { } s ? TeamPrompts.Results(t, s) : "Nothing has been handed to the collaborators yet: start with team_run (or team_ask).") ?? throw NoTeam();
    }

    // ---------------------------------------------------------------- a collaborator's tool

    /// <summary>
    /// Whether <paramref name="session"/> gets team_answer: a team's collaborator, or a session a lead started (a new
    /// collaborator's agent asks for its tools as it starts, before its session is noted as the member's).
    /// </summary>
    public bool MayAnswer(string session) =>
        store.OfCollaborator(session) != null || (control.Find(session)?.StartedBy is { } by && store.IsLead(by));

    /// <summary>
    /// team_answer: a collaborator hands in its answer to hand-off <paramref name="handoff"/>, which is then its result,
    /// whether or not its conversation can be read (each agent saves it its own way, and some change how).
    /// </summary>
    public string Answer(string session, string? handoff, string? answer)
    {
        var text = Text(answer) ?? throw new ControlException("Give your answer in full (answer).");
        var marker = System.Text.RegularExpressions.Regex.Match(handoff ?? "", "[0-9a-f]{8}").Value;
        if (marker.Length == 0) throw new ControlException("Say which hand-off you're answering (handoff: the id in its first line, [LlamaTree team hand-off <id>]).");
        foreach (var lead in store.All().Select(t => t.Lead))
        {
            var found = store.Read(lead, t => t.Collaborators.FirstOrDefault(m => m.Handoff == marker) is { } m ? new { m.Session, m.State } : null);
            if (found == null) continue;
            if (found.Session != null && found.Session != session) throw new ControlException($"Hand-off {marker} was given to another session.");
            if (found.State is TeamMember.Done or TeamMember.Failed || !handedIn.TryGetValue(marker, out var waiting))
                throw new ControlException($"Hand-off {marker} isn't waiting for an answer any more{(found.State == TeamMember.Done ? ": its answer is already in" : "")}.");
            waiting.TrySetResult(text);
            return "Handed in: LlamaTree gives your answer to the lead. You're done with this hand-off; stop here and wait.";
        }
        throw new ControlException($"There's no team hand-off {marker}.");
    }

    // ---------------------------------------------------------------- running a step

    private static ControlException NoTeam() => new("This session doesn't lead a team. A team is chosen in New Session, with \"Yes, add collaborators\".");

    private static string NewId() => Guid.NewGuid().ToString("N")[..8];

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool Same(string a, string b) => string.Equals(string.Join(' ', a.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
        string.Join(' ', b.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), StringComparison.OrdinalIgnoreCase);

    /// <summary>The lead's folder, which also checks the lead is still there and agents aren't paused.</summary>
    private string Folder(string lead) =>
        (control.Find(lead) ?? throw new ControlException("That session isn't in LlamaTree any more.")).Directory;

    /// <summary>The collaborator <paramref name="key"/> names: by its name, its id, or its role when only one has it.</summary>
    private static TeamMember Named(Team t, string key)
    {
        key = (key ?? "").Trim();
        var all = t.Collaborators.ToList();
        var found = all.Where(m => string.Equals(m.Name, key, StringComparison.OrdinalIgnoreCase) || m.Id == key).ToList();
        if (found.Count == 0) found = all.Where(m => string.Equals(TeamRoles.Name(m.Role), key, StringComparison.OrdinalIgnoreCase) || m.Role == key).ToList();
        if (found.Count == 1) return found[0];
        if (t.LeadMember is { } l && (string.Equals(l.Name, key, StringComparison.OrdinalIgnoreCase) || key is "lead" or "you" or "me"))
            throw new ControlException("That's this session, the lead: do your own part yourself, and hand over only the collaborators' parts.");
        throw new ControlException($"There's no{(found.Count > 1 ? " single" : "")} collaborator \"{key}\". The collaborators: {string.Join(", ", all.Select(m => $"{m.Name} ({TeamRoles.Name(m.Role)})"))}.");
    }

    /// <summary>Makes <paramref name="s"/> the team's step, its participants waiting their turn. Inside <see cref="TeamStore.Update"/>.</summary>
    private static TeamStep Begin(Team t, TeamStep s)
    {
        t.Step = s;
        foreach (var m in s.Stages.SelectMany(x => x).Select(t.Member).OfType<TeamMember>())
            (m.Step, m.State, m.Result, m.Error, m.Doing, m.At) = (s.Id, TeamMember.Ready, null, null, TeamPrompts.Label(s, m, null), null);
        return s;
    }

    private string Started(string lead, TeamStep step) => store.Read(lead, t =>
    {
        var names = step.Stages.Select(stage => string.Join(" and ", stage.Select(id => t.Member(id)?.Name)));
        return $"Started: {string.Join(", then ", names)}. Each is asked by LlamaTree in its own session, with its own AI. " +
               "Call team_wait for the results (again if it says they're still working); carry on with your own work meanwhile if you have any.";
    }) ?? throw NoTeam();

    /// <summary>Tells a lead that wasn't waiting that its step has ended, unless it reads the results by itself first.</summary>
    private async Task TellLeadAsync(string lead)
    {
        if (TellLeadAfter <= TimeSpan.Zero) return;
        try
        {
            // While its agent is still working it may yet ask by itself; told once it's idle, or after a few looks.
            for (var look = 0; look < 6; look++)
            {
                await Task.Delay(TellLeadAfter);
                lock (gate) if (collected.Contains(lead) || running.ContainsKey(lead)) return;
                if (control.StatusOf(lead) != SessionControl.Working) break;
            }
            if (!store.IsLead(lead)) return;
            control.Tell(lead, "[LlamaTree] Your team's step has ended while you weren't waiting for it. Call team_wait for the results, then carry on from where the workflow is.");
        }
        catch (Exception ex) when (ex is ControlException or InvalidOperationException) { }
    }

    /// <summary>The hand-offs whose lead has been told that their collaborator needs the person (once each).</summary>
    private readonly HashSet<string> askingTold = [];

    /// <summary>
    /// Tells a lead that isn't waiting that a collaborator needs the person, once per hand-off. The step can't end until
    /// that's answered, so a lead that had ended its turn would otherwise hear nothing at all.
    /// </summary>
    private async Task TellAskingAsync(string lead, string memberId, string marker)
    {
        if (TellLeadAfter <= TimeSpan.Zero) return;
        lock (gate) if (!askingTold.Add(marker)) return;
        try
        {
            // Not if it answers meanwhile, or the lead is waiting (team_wait says so) or no longer has the step.
            for (var look = 0; look < 6; look++)
            {
                await Task.Delay(TellLeadAfter);
                if (!store.Read(lead, t => t.Member(memberId) is { } m && m.Handoff == marker && m.State == TeamMember.Asking)) return;
                lock (gate) if (waiting.ContainsKey(lead) || !running.ContainsKey(lead)) return;
                if (control.StatusOf(lead) != SessionControl.Working) break;
            }
            var name = store.Read(lead, t => t.Member(memberId)?.Name) ?? "A collaborator";
            control.Tell(lead, $"[LlamaTree] {name}, in your team, is waiting for the person at a question in its own session, so the team's step can't finish until it's answered. " +
                               $"Call team_wait to see the answers already in, and tell the person what {name} needs.");
        }
        catch (Exception ex) when (ex is ControlException or InvalidOperationException) { }
    }

    private void Execute(string lead, string folder)
    {
        var cancel = new CancellationTokenSource();
        lock (gate)
        {
            // Never two at once for a team: the tools check first, and this holds when two calls race.
            if (running.ContainsKey(lead)) return;
            collected.Remove(lead);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            running[lead] = (done.Task, cancel);
            _ = Task.Run(async () =>
            {
                try { await ExecuteAsync(lead, folder, cancel.Token); }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    store.Update(lead, t => { if (t.Step is { } s) (s.State, s.Warning) = (TeamStep.Failed, "The step stopped: " + ex.Message); });
                }
                finally
                {
                    bool watched;
                    lock (gate)
                    {
                        running.Remove(lead);
                        watched = waiting.ContainsKey(lead);
                    }
                    cancel.Dispose();
                    done.TrySetResult();
                    if (!watched) _ = TellLeadAsync(lead);
                }
            });
        }
    }

    private async Task ExecuteAsync(string lead, string folder, CancellationToken cancel)
    {
        var taken = -1;   // the stage the snapshot was taken for
        string? before = null;
        var head = await changes.HeadAsync(folder);   // a repository with a commit: worktrees can be made of it
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            // The first stage with someone still to finish: a retry carries on from there.
            var next = store.Read(lead, t =>
            {
                if (t.Step is not { } s) return null;
                for (var i = 0; i < s.Stages.Count; i++)
                    if (s.Stages[i].Select(t.Member).OfType<TeamMember>().Where(m => m.State != TeamMember.Done).Select(m => m.Id).ToList() is { Count: > 0 } todo)
                        return new { Stage = i, Todo = todo, s.Changes, HasSnapshot = s.Snapshot != null, All = todo.Count == s.Stages[i].Count };
                return new { Stage = -1, Todo = new List<string>(), s.Changes, HasSnapshot = true, All = true };
            });
            if (next == null) return;
            if (next.Stage < 0) break;

            // Each stage reads the folder as it is when its turn comes (after whoever changed files before it). Someone
            // retried on their own is given the snapshot the others of their stage had.
            if (next.Changes && taken != next.Stage && (next.All || !next.HasSnapshot))
            {
                var snapshot = await changes.SnapshotAsync(folder);
                before ??= snapshot;
                store.Update(lead, t =>
                {
                    if (t.Step is not { } s) return;
                    s.Snapshot = snapshot;
                    if (snapshot == null) return;
                    // No note of where the task began (the folder wasn't a repository then): the last commit stands in,
                    // so the changes are the uncommitted ones.
                    t.Baseline ??= head ?? TeamSnapshots.EmptyTree;
                    s.Base = t.Baseline;
                    t.LastSnapshot = snapshot;
                });
            }
            taken = next.Stage;
            var summary = store.Read(lead, t => t.Step is { Snapshot: { } to } s && (s.Base ?? TeamSnapshots.EmptyTree) is var from && from != to ? (from, to) : ((string, string)?)null) is { } range
                ? await changes.SummaryAsync(folder, range.Item1, range.Item2) : "";

            var results = await Task.WhenAll(next.Todo.Select(id => LegAsync(lead, id, folder, summary, head != null, cancel)));
            if (results.Any(ok => !ok))
            {
                store.Update(lead, t => { if (t.Step is { } s) s.State = TeamStep.Failed; });
                return;
            }
        }

        // Everyone has answered.
        string? after = null;
        if (store.Read(lead, t => t.Step?.Kind) == TeamStep.Propose) after = await changes.SnapshotAsync(folder);
        var changed = before != null && after != null && before != after ? await changes.SummaryAsync(folder, before, after) : "";
        store.Update(lead, t =>
        {
            if (t.Step is not { } s) return;
            s.State = TeamStep.Finished;
            switch (s.Kind)
            {
                case TeamStep.Review or TeamStep.Recheck:
                    t.Rounds++;
                    break;
                case TeamStep.Sequence:
                    t.Position += s.Stages.Count;
                    break;
                case TeamStep.Propose when changed.Length > 0:
                    s.Warning = "files changed in the lead's folder while the approaches were being compared, before the person chose one:\n" + changed;
                    break;
                case TeamStep.Propose when before != null:
                    s.Warning = "no file changed in the lead's folder while the approaches were compared.";
                    break;
            }
        });
    }

    /// <summary>One participant's part of the step: asked, waited for, and its answer kept. False if it failed (its state says why).</summary>
    /// <param name="inRepository">The lead's folder is in a repository with a commit, so a worktree can be made for this participant.</param>
    private async Task<bool> LegAsync(string lead, string memberId, string folder, string summary, bool inRepository, CancellationToken cancel)
    {
        var marker = NewId();
        var answered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        handedIn[marker] = answered;
        try
        {
            var leadName = control.Find(lead)?.Name ?? "Lead";
            var ask = store.Update(lead, t =>
            {
                if (t.Step is not { } s || t.Member(memberId) is not { } m) return null;
                // What reviewers found before, for whoever fixes it: the answers of those that don't change files.
                var findings = s.Kind == TeamStep.Recheck && TeamRoles.Writes(m.Role)
                    ? string.Join("\n\n", t.Collaborators.Where(x => !TeamRoles.Writes(x.Role) && x.Result != null).Select(x => $"{x.Name} ({TeamRoles.Name(x.Role)}):\n{x.Result}"))
                    : null;
                (m.State, m.Handoff, m.Error, m.Result, m.At) = (TeamMember.Working, marker, null, null, DateTime.UtcNow);
                m.Doing = TeamPrompts.Label(s, m, s.Changes ? s.Snapshot : null);
                // In parallel work, whoever changes files gets a worktree of its own (in a repository), so writers don't collide.
                var apart = t.Workflow == TeamWorkflows.Parallel && (TeamRoles.Writes(m.Role) || m.Role == TeamRoles.Custom) && inRepository;
                var name = $"{(leadName.Length > 24 ? leadName[..24] : leadName)} · {m.Name} ({TeamRoles.Name(m.Role)})";
                return new
                {
                    m.Session, m.Command, m.Directory, m.Branch, Name = name, Apart = apart, Slug = Slug(leadName) + "-" + Slug(m.Name),
                    Prompt = (Func<string?, string?, string>)((dir, branch) =>
                    {
                        // The hand-off names its own worktree, which is only known once it's made.
                        var view = new TeamMember { Id = m.Id, Name = m.Name, Role = m.Role, RoleNote = m.RoleNote, Directory = dir, Branch = branch, Result = m.Result };
                        var team = new Team { Lead = t.Lead, Workflow = t.Workflow, Instructions = t.Instructions, Task = t.Task, Position = t.Position, Members = t.Members.Select(x => x.Id == m.Id ? view : x).ToList() };
                        return TeamPrompts.Handoff(team, s, view, marker, folder, summary, findings);
                    }),
                };
            });
            if (ask == null) return false;
            // Written under the team's lock: it reads the others' names and answers.
            string Prompt(string? dir, string? branch) => store.Read(lead, _ => ask.Prompt(dir, branch)) ?? throw NoTeam();

            // Its session: the one it has, or a new one running its own agent, in the lead's folder or a worktree of its own.
            var id = ask.Session != null && control.Children(lead).Any(c => c.Session.Id == ask.Session) ? ask.Session : null;
            if (id != null) control.Prompt(lead, id, Prompt(ask.Directory, ask.Branch), handoff: true);
            else
            {
                var reuse = ask.Apart && ask.Branch != null && ask.Directory != null && Directory.Exists(ask.Directory);
                var branch = ask.Apart && !reuse ? $"team/{ask.Slug}-{NewId()[..4]}" : null;
                (string Id, string Directory) started;
                if (branch != null)
                {
                    // The worktree first, so the hand-off can say where it is.
                    // Its worktree is made as it starts, so the hand-off names the branch, and the folder as the one it's in.
                    started = await control.StartMemberAsync(lead, ask.Name, ask.Command, Prompt("", branch), branch);
                }
                else started = await control.StartMemberAsync(lead, ask.Name, ask.Command, Prompt(reuse ? ask.Directory : null, reuse ? ask.Branch : null), null, reuse ? ask.Directory : null);
                id = started.Id;
                store.Update(lead, t =>
                {
                    if (t.Member(memberId) is not { } m) return;
                    (m.Session, m.Directory) = (started.Id, started.Directory);
                    if (branch != null) m.Branch = branch;
                    else if (!reuse) m.Branch = null;
                });
            }

            // Until it's done with the prompt; a permission prompt on the way shows, and the wait goes on.
            var until = DateTime.UtcNow + MemberTimeout;
            string? seen = null, reply;
            DateTime? idleSince = null;
            string? heard = null;
            var heardAt = DateTime.MinValue;
            // Waits at most `time`, or until the collaborator hands in its answer (team_answer): whichever comes first.
            async Task Pause(TimeSpan time)
            {
                if (!answered.Task.IsCompleted) await Task.WhenAny(Task.Delay(time, cancel), answered.Task);
                cancel.ThrowIfCancellationRequested();
            }
            while (true)
            {
                // Handed in with team_answer: that's its answer, however its conversation is saved.
                if (answered.Task.IsCompleted)
                {
                    reply = answered.Task.Result;
                    break;
                }
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) throw new ControlException($"it didn't finish within {MemberTimeout.TotalMinutes:0} minutes{(seen == SessionControl.Asking ? " (it was waiting for an answer to a permission prompt)" : "")}. Its session is still there to look at.");
                (string State, bool Done) waited;
                using (var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    var wait = control.WaitStateAsync(lead, id, seen, left < TimeSpan.FromMinutes(1) ? left : TimeSpan.FromMinutes(1), stop.Token);
                    if (await Task.WhenAny(wait, answered.Task) != wait)
                    {
                        stop.Cancel();
                        try { await wait; } catch (OperationCanceledException) { }
                        continue;
                    }
                    waited = await wait;
                }
                var (state, done) = waited;
                if (state != seen)
                {
                    seen = state;
                    var shown = state == SessionControl.Asking ? TeamMember.Asking : TeamMember.Working;
                    if (store.Update(lead, t => t.Member(memberId) is { } m && m.Handoff == marker && m.State != shown && (m.State = shown) == TeamMember.Asking))
                        _ = TellAskingAsync(lead, memberId, marker);
                }
                if (!done)
                {
                    (idleSince, heard) = (null, null);
                    continue;
                }
                if (answered.Task.IsCompleted) continue;
                if (state == SessionControl.Exited) throw new ControlException("its agent stopped before it answered (it may not be installed or signed in: its session shows what happened).");

                // Idle. Its answer is the reply to this very hand-off in its conversation. An agent that's idle without
                // having taken the hand-off hasn't finished: it's at a question of its own (trusting the folder, signing
                // in, an update), which only the person can answer, in its session. That shows, and the wait goes on.
                var report = control.ReportOf(lead, id);
                var took = report?.LastPrompt?.Contains(TeamPrompts.HandoffTag + marker, StringComparison.Ordinal) == true;
                idleSince ??= DateTime.UtcNow;
                var idle = DateTime.UtcNow - idleSince.Value;
                if (took && !string.IsNullOrWhiteSpace(report!.LastReply))
                {
                    // An agent says things on the way, and looks idle for a moment between two steps of its work. Its
                    // answer is what it last said once it has stayed idle, saying nothing more, for a while.
                    if (report.LastReply == heard && DateTime.UtcNow - heardAt >= Settle)
                    {
                        reply = heard;
                        break;
                    }
                    if (report.LastReply != heard) (heard, heardAt) = (report.LastReply, DateTime.UtcNow);
                    await Pause(ReplyPoll);
                    continue;
                }
                if (took && idle >= ReplyWait) throw new ControlException("it took the hand-off and stopped without an answer (it may have been interrupted). Its session shows what it did.");
                if (!took && idle >= StartWait) throw new ControlException($"it hasn't taken the hand-off: its session has been waiting at a question of its own for {StartWait.TotalMinutes:0} minutes (trusting the folder, signing in or the like). Answer it in its session, then retry.");
                if (!took && idle >= ReplyWait)
                    if (store.Update(lead, t => t.Member(memberId) is { } m && m.Handoff == marker && m.State != TeamMember.Asking && (m.State = TeamMember.Asking) == TeamMember.Asking))
                        _ = TellAskingAsync(lead, memberId, marker);
                await Pause(ReplyPoll);
            }

            // Work in a worktree of its own: a snapshot of it, so its changes are identified whether or not it committed them.
            var own = store.Read(lead, t => t.Member(memberId) is { Branch: not null, Directory: { } d } ? d : null);
            var mine = own != null ? await changes.SnapshotAsync(own) : null;
            store.Update(lead, t =>
            {
                if (t.Member(memberId) is not { } m || m.Handoff != marker) return;
                (m.State, m.Result, m.At) = (TeamMember.Done, TeamPrompts.Plain(reply, 20_000), DateTime.UtcNow);
                if (mine != null && t.Step is { } s) s.Snapshots[m.Id] = mine;
            });
            return true;
        }
        catch (ControlException ex)
        {
            store.Update(lead, t =>
            {
                if (t.Member(memberId) is { } m && m.Handoff == marker) (m.State, m.Error, m.At) = (TeamMember.Failed, char.ToUpperInvariant(ex.Message[0]) + ex.Message[1..], DateTime.UtcNow);
            });
            return false;
        }
        finally
        {
            handedIn.TryRemove(marker, out _);
        }
    }

    private static string Slug(string name)
    {
        var slug = System.Text.RegularExpressions.Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "team" : slug.Length > 20 ? slug[..20].Trim('-') : slug;
    }
}
