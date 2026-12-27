using System.Text;
using LlamaTree.Git;
using LlamaTree.Relay;

namespace LlamaTree.Teams.Engineering;

/// <summary>The sessions of a run's workers, as the dispatcher needs them: started for a task, and stopped.</summary>
internal interface IWorkerSessions
{
    /// <summary>
    /// Starts a session of <paramref name="lead"/>'s run in <paramref name="directory"/>, running <paramref name="command"/>
    /// and starting on <paramref name="brief"/>. <paramref name="bound"/> is told its id before it's started, and when
    /// that throws no session is started. Its id. Throws <see cref="ControlException"/> in words for the person.
    /// </summary>
    Task<string> StartAsync(string lead, string name, string command, string brief, string directory, SessionWork work, Func<string, Task> bound);

    /// <summary>Stops the session, if it's there and running. Its conversation and its folder stay.</summary>
    void Stop(string lead, string session);

    /// <summary>Whether the session is there and its agent running: one that is can be given its next task where it is.</summary>
    bool Running(string session) => false;

    /// <summary>Types <paramref name="text"/> into a running session and sends it, as LlamaTree itself (a kept session's next task).</summary>
    void Prompt(string session, string text) { }
}

/// <summary>The folders a run's workers work in.</summary>
internal interface IWorkspaces
{
    /// <summary>A new worktree of <paramref name="repo"/> for one attempt, checked out at exactly <paramref name="commit"/>; its folder. Throws <see cref="InvalidOperationException"/> in words for the person.</summary>
    Task<string> ProvisionAsync(string repo, string runId, string attemptId, string commit);

    /// <summary>
    /// Puts <paramref name="folder"/>, a worktree made for an earlier attempt whose result is recorded, at exactly
    /// <paramref name="commit"/> on a branch of this attempt's own, with nothing of the earlier work left in it (files
    /// Git ignores stay). Throws <see cref="InvalidOperationException"/> in words for the person.
    /// </summary>
    Task ReuseAsync(string folder, string runId, string attemptId, string commit) => throw new InvalidOperationException("This folder can't be used again here.");
}

/// <summary>Worktrees beside the repository, each on a branch of its own named by the app's ids: team/eng-&lt;run&gt;-&lt;attempt&gt;.</summary>
internal sealed class GitWorkspaces : IWorkspaces
{
    public async Task<string> ProvisionAsync(string repo, string runId, string attemptId, string commit)
    {
        var root = Path.GetFullPath(repo).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var path = $"{root}-eng-{runId}-{attemptId}";
        if (Directory.Exists(path) || File.Exists(path)) throw new InvalidOperationException($"{path} is there already, so no worktree was made in it.");
        var made = await GitService.AddWorktreeAsync(root, path, $"team/eng-{runId}-{attemptId}", commit);
        if (!made.Ok) throw new InvalidOperationException(string.IsNullOrWhiteSpace(made.Error) ? "git couldn't make the worktree." : made.Error.Trim());
        // What the worker is handed is what the task was planned from, or it's handed nothing.
        var head = await GitService.RunAsync(path, ["rev-parse", "--verify", "-q", "HEAD^{commit}"]);
        if (!head.Ok || head.Text.Trim() != commit) throw new InvalidOperationException($"The new worktree {path} isn't at the commit the task starts from. It was left as it is.");
        return path;
    }

    public async Task ReuseAsync(string folder, string runId, string attemptId, string commit)
    {
        // What was in it is recorded already (the caller saw to that): cleared, then on a new branch at the new start.
        foreach (var args in new string[][] { ["reset", "-q", "--hard"], ["clean", "-q", "-fd"], ["checkout", "-q", "-B", EngineeringCleanup.BranchOf(runId, attemptId), commit] })
            if (await GitService.RunAsync(folder, args, timeout: TimeSpan.FromMinutes(2)) is { Ok: false } failed)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(failed.Error) ? $"git {args[0]} failed in {folder}." : failed.Error.Trim());
        var head = await GitService.RunAsync(folder, ["rev-parse", "--verify", "-q", "HEAD^{commit}"]);
        var left = await GitService.RunAsync(folder, ["status", "--porcelain"]);
        if (!head.Ok || head.Text.Trim() != commit || !left.Ok || left.Text.Trim().Length > 0)
            throw new InvalidOperationException($"{folder} couldn't be put at the commit the task starts from.");
    }
}

/// <summary>What a worker is told when it's given a task. The tools it names are the run's own; everything else it needs is in its folder.</summary>
internal static class EngineeringPrompts
{
    /// <param name="guard">For a review started so that it can't change files: how, in words.</param>
    /// <param name="next">Whether this goes to a session that has done a task of this run already, in the same folder.</param>
    public static string Brief(EngineeringRun run, EngineeringTask task, EngineeringAttempt attempt, string? guard = null, bool next = false)
    {
        var b = new StringBuilder();
        b.Append(next
            ? $"[LlamaTree engineering run {run.RunId}] Your next task in the same run. What you handed in before is recorded. Your folder has been put at the commit this task starts from, so nothing of the earlier task is in it unless this one builds on it: read it afresh. "
            : $"[LlamaTree engineering run {run.RunId}] You've been given one task of a run that several AI agents are working on. LlamaTree hands out the tasks and checks the result itself. ");
        b.Append(task.Kind == TaskKind.Review
            ? "Your task is a review: read the candidate in this folder, change no files, and give a verdict." +
              (guard != null ? $" Your session was started so that it can't change files ({guard}): don't try to work round that, and if something you need can't be done without writing, say so in what you hand in." : "") + "\n\n"
            : task.Kind == TaskKind.Fix
            ? "Your task is to mend the run's combined result: this folder is a worktree of your own holding it exactly, and nobody else writes here. Change only what the mending needs.\n\n"
            : "This folder is a worktree of your own, at the exact commit the task starts from. Nobody else writes here.\n\n");
        b.Append($"Goal of the run: {Limit(run.Goal, 1200)}\n");
        foreach (var c in run.Constraints.Take(10)) b.Append($"Constraint: {Limit(c, 300)}\n");
        b.Append($"\nTask: {task.Title}\n");
        if (task.Acceptance.Count > 0) b.Append("Accepted when:\n" + string.Concat(task.Acceptance.Select(a => $"- {a}\n")));
        if (task.Kind == TaskKind.Fix && run.Checks.Sum(c => c.Steps.Count) > 0)
            b.Append("The checks LlamaTree runs on what you hand in, which you can run here yourself: " + string.Join("; ", run.Checks.SelectMany(c => c.Steps).Select(EngineeringBoard.Line)) + "\n");
        if (task.Kind is TaskKind.Implementation or TaskKind.Fix)
            b.Append(task.WriteScopes.Count == 0 ? "You may change files anywhere in the repository.\n"
                : $"You may change files only under: {string.Join(", ", task.WriteScopes)}. A change outside is refused."
                  + (task.Kind == TaskKind.Fix ? " That is everywhere the plan's tasks could write: if it can't be mended within that, don't reach outside, ask the person with engineering_question.\n" : "\n"));
        b.Append($"\ntaskId {task.Id} · attemptId {attempt.AttemptId} · handoffId {attempt.HandoffId}\n");
        b.Append("When you're done, hand in with engineering_submit (taskId, attemptId, handoffId, a summary");
        b.Append(task.Kind == TaskKind.Review ? $", and verdict: \"{EngineeringScheduler.Clean}\" or \"{EngineeringScheduler.Findings}\"). "
            : run.Limits.KeepSessions ? "). You needn't commit: LlamaTree records the folder as it is the moment you hand in, so finish writing first, and change nothing in it afterwards. Your session stays: if the run has another task for you, it's given to you here. "
            : "). You needn't commit: LlamaTree records the folder as it is. ");
        b.Append("If you need a decision from the person first, ask with engineering_question. Only what you hand in through those tools counts: what you write here in the conversation doesn't.");
        var text = b.ToString();
        return text.Length <= SessionControl.MaxPrompt ? text : text[..SessionControl.MaxPrompt];
    }

    /// <summary>What the lead is told when the person starts a run in its session: typed into its conversation as it stands.</summary>
    public static string LeadBrief(EngineeringRun run)
    {
        var b = new StringBuilder();
        b.Append($"[LlamaTree engineering run {run.RunId}] The person has started an engineering run in this session, with you as its lead. You plan; LlamaTree does the rest: ");
        b.Append("it starts a session for each task in a worktree of its own, records what each produced, combines the pieces, runs the checks the person approved and has the result reviewed. ");
        b.Append("You don't edit files for the run, start sessions, or prompt the workers; you can message them (send_message).\n\n");
        b.Append($"Goal: {Limit(run.Goal, 2000)}\n");
        foreach (var c in run.Constraints.Take(10)) b.Append($"Constraint: {Limit(c, 300)}\n");
        b.Append("Taking part: " + string.Join("; ", run.Roles.Select(r => $"\"{r.Id}\" ({r.Title}, {(r.Writes ? "writes" : r.Reviews ? "reviews" : "reads")})")) + ".\n");
        b.Append($"Limits: up to {run.Limits.MaxTasks} tasks, {run.Limits.MaxActive} sessions at once.\n\n");
        b.Append("Call engineering_status, then give the plan with engineering_plan (expectedPlanRevision 0): tasks that change files, each with what it's accepted by, the roles that may take it, ");
        b.Append("what it depends on and where it may write. Then wait with engineering_wait, or return to the person. The run's state is LlamaTree's, not this conversation's: read it rather than remember it.");
        var text = b.ToString();
        return text.Length <= SessionControl.MaxPrompt ? text : text[..SessionControl.MaxPrompt];
    }

    private static string Limit(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}

/// <summary>
/// Carries out what a run's scheduler has decided and noted (<see cref="EngineeringRun.Operations"/>): making a worker's
/// folder and starting its session, recording what it produced once it has handed in, combining the pieces, running the
/// checks, stopping sessions. Each is done once, after the intent is saved, outside the run's own queue, and its outcome
/// goes back as a command; nothing here changes the run directly. A step that fails fails its attempt with the reason,
/// and the work is left where it is.
/// </summary>
internal sealed class EngineeringDispatch(EngineeringCoordinator coordinator, IWorkerSessions sessions, IWorkspaces workspaces, ITeamChanges changes, CheckRunner checks)
{
    private readonly HashSet<string> taken = [];
    private readonly HashSet<string> told = [];   // "session/task": a free worker told once that a task is ready to take
    private readonly Lock gate = new();
    private int running;
    private bool ended;

    /// <summary>Follows the run from here on: whatever it notes to be done is carried out.</summary>
    public void Attach()
    {
        // Off the run's own queue (and off whoever started the run): a step may wait for Git, a check or the window.
        coordinator.Committed += changed => { Task.Run(PumpAsync); };
        _ = Task.Run(PumpAsync);
    }

    /// <summary>Carries out everything pending that isn't already being carried out, and returns once those are done (others may have been noted meanwhile).</summary>
    public async Task PumpAsync()
    {
        Release(coordinator.Run);
        Offer(coordinator.Run);
        List<EngineeringOperation> todo;
        lock (gate)
        {
            todo = [.. coordinator.Run.Operations.Where(o => o.State == EngineeringOperation.PendingState && taken.Add(o.OperationId))];
            running += todo.Count;
        }
        await Task.WhenAll(todo.Select(async op =>
        {
            try { await CarryOutAsync(op); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Nothing is left half noted: the attempt fails with what went wrong, for the person to see.
                await coordinator.SendAsync(new Fail(op.AttemptId, "LlamaTree couldn't carry out a step for it: " + ex.Message));
                await coordinator.SendAsync(new OperationDone(op.OperationId));
            }
            finally
            {
                lock (gate) running--;
            }
        }));
    }

    /// <summary>Once a run is over, the sessions it kept for a next task are stopped: there won't be one. Their folders and conversations stay.</summary>
    private void Release(EngineeringRun run)
    {
        if (!RunStatus.Over(EngineeringScheduler.Status(run))) { lock (gate) ended = false; return; }
        lock (gate)
        {
            if (ended) return;
            ended = true;
        }
        foreach (var session in run.Attempts.Select(a => a.SessionId).OfType<string>().Distinct().Where(sessions.Running)) sessions.Stop(run.LeadSessionId, session);
    }

    /// <summary>Where workers take their own tasks: each free one whose session is still there is told, once for each task, that one is ready.</summary>
    private void Offer(EngineeringRun run)
    {
        if (run.AutoAssign || run.Phase != RunPhase.Active) return;
        var now = DateTime.UtcNow;
        foreach (var t in run.Tasks.Where(t => EngineeringScheduler.Claimable(run, t, now)))
            foreach (var w in run.Workers.Where(w => t.AllowedRoleIds.Contains(w.RoleId) && w.SessionId != null && run.ActiveOf(w.Id) == null))
            {
                if (!sessions.Running(w.SessionId!))
                {
                    _ = coordinator.SendAsync(new SessionGone(w.Id, w.SessionId!));   // nobody there to take it
                    continue;
                }
                lock (gate) if (!told.Add(w.SessionId + "/" + t.Id + "/" + t.TaskVersion)) continue;
                
                    sessions.Prompt(w.SessionId!, $"[LlamaTree engineering run {run.RunId}] A task is ready that you may take: \"{t.Title}\". To take it, call engineering_claim with taskId {t.Id}; you're then given it here. If nobody takes it within {run.Limits.LaunchMinutes} minutes, LlamaTree gives it out itself.");
            }
    }

    /// <summary>Whether nothing is pending or under way: for tests, and for knowing a stopped run has come to rest.</summary>
    public bool Idle
    {
        get
        {
            lock (gate) return running == 0 && coordinator.Run.Operations.All(o => o.State != EngineeringOperation.PendingState);
        }
    }

    private Task<EngineeringResult> Send(EngineeringCommand command) => coordinator.SendAsync(command);

    private async Task CarryOutAsync(EngineeringOperation op)
    {
        var run = coordinator.Run;
        var attempt = run.Attempt(op.AttemptId);
        var task = run.TaskOf(attempt?.TaskId);
        // Whoever was at work on a task a new plan dropped is still to be stopped, though the task is gone.
        if (attempt != null && task == null && op.Kind == EngineeringOperation.Stop && run.SessionOf(attempt) is { } dropped)
            sessions.Stop(run.LeadSessionId, dropped);
        if (attempt == null || task == null)
        {
            await Send(new OperationDone(op.OperationId));
            return;
        }
        switch (op.Kind)
        {
            case EngineeringOperation.Launch:
                await LaunchAsync(run, op, task, attempt);
                return;   // done by the session being bound, or by failing
            case EngineeringOperation.Capture:
                await CaptureAsync(run, task, attempt);
                break;
            case EngineeringOperation.Integrate:
                await IntegrateAsync(run, attempt);
                break;
            case EngineeringOperation.Verify:
                await VerifyAsync(run, attempt);
                break;
            case EngineeringOperation.Stop:
                if (run.SessionOf(attempt) is { } session) sessions.Stop(run.LeadSessionId, session);
                break;
            case EngineeringOperation.Reconcile:
                // Past its time. Its session is stopped, so its folder stops changing, and its task is held for the person:
                // what it did is still there to look at, and nobody else is given the task until they say.
                if (attempt is { Overdue: true } && AttemptStatus.Active(attempt.Status) && attempt.WorkerId != EngineeringScheduler.Host && task.CurrentAttemptId == attempt.AttemptId)
                {
                    if (run.SessionOf(attempt) is { } late) sessions.Stop(run.LeadSessionId, late);
                    await Send(new Interrupt(attempt.AttemptId, attempt.StartedAt == null
                        ? $"It didn't start within {run.Limits.LaunchMinutes} minutes."
                        : $"It wasn't handed in within {run.Limits.TaskMinutes} minutes, so its session was stopped. What it did is in {attempt.Worktree}."));
                }
                break;
        }
        await Send(new OperationDone(op.OperationId));
    }

    private async Task LaunchAsync(EngineeringRun run, EngineeringOperation op, EngineeringTask task, EngineeringAttempt attempt)
    {
        async Task GiveUp(string why)
        {
            await Send(new Fail(attempt.AttemptId, why));
            await Send(new OperationDone(op.OperationId));
        }
        if (attempt.Status != AttemptStatus.Reserved || run.Worker(attempt.WorkerId) is not { } worker || run.Role(worker.RoleId) is not { } role)
        {
            await Send(new OperationDone(op.OperationId));
            return;
        }
        // One commit to start from: what it depends on, combined when that's several.
        var start = attempt.InputCommits.Count == 1 ? attempt.InputCommits[0] : null;
        if (start == null)
        {
            var combined = await CandidateBuilder.CombineAsync(run.RepoIdentity, attempt.InputCommits);
            if (combined.Status != CombineStatus.Clean) { await GiveUp(Why(combined, "What this task depends on")); return; }
            if (await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, "in-" + attempt.AttemptId, combined.Commit!) is { } notKept) { await GiveUp(notKept); return; }
            start = combined.Commit!;
        }
        // Someone who writes and has handed in a task of this run already takes this one in the session it has, where it is.
        if (task.Kind != TaskKind.Review && run.Limits.KeepSessions && await ContinueAsync(run, op, task, attempt, worker, start)) return;

        // A reviewer's session is started so that it can't change files, where its AI has a way LlamaTree has seen work.
        var (command, guard) = (role.Command, (string?)null);
        if (task.Kind == TaskKind.Review && LlamaTree.Sessions.Agents.For(role.Command) is { } agent && agent.ReadOnlyCommand(role.Command) is { } readOnly)
            (command, guard) = (readOnly, agent.ReadOnlyWords);
        string folder;
        try { folder = await workspaces.ProvisionAsync(run.RepoIdentity, run.RunId, attempt.AttemptId, start); }
        catch (InvalidOperationException ex) { await GiveUp("Its worktree couldn't be made: " + ex.Message); return; }
        if (!(await Send(new Provisioned(attempt.AttemptId, folder, start, guard))).Ok)
        {
            await Send(new OperationDone(op.OperationId));   // stopped or taken back meanwhile: the folder stays, nothing starts in it
            return;
        }
        try
        {
            await sessions.StartAsync(run.LeadSessionId, $"{role.Title}: {task.Title}", command, EngineeringPrompts.Brief(run, task, attempt, guard), folder,
                new SessionWork(run.RunId, attempt.AttemptId), async session =>
                {
                    // Saved as this attempt's before it exists. Refused (the run was stopped meanwhile), it isn't started.
                    var bound = await Send(new OperationDone(op.OperationId, session));
                    if (!bound.Ok) throw new ControlException(bound.Message ?? "The run no longer wants this session.");
                });
        }
        catch (ControlException ex)
        {
            await GiveUp("Its session couldn't be started: " + ex.Message);
        }
    }

    /// <summary>
    /// Gives <paramref name="attempt"/> to the session its worker already has, when that session did a task of this run
    /// before, handed it in, and is still running: whatever is in its folder beyond what was recorded is kept as a
    /// commit, the folder is put at the commit this task starts from, and the brief is typed into the session. False
    /// when there's no such session (or its folder couldn't be used again): a new one is started as ever.
    /// </summary>
    private async Task<bool> ContinueAsync(EngineeringRun run, EngineeringOperation op, EngineeringTask task, EngineeringAttempt attempt, EngineeringWorker worker, string start)
    {
        if (run.Attempts.LastOrDefault(a => a.WorkerId == worker.Id && a.AttemptId != attempt.AttemptId && a.SessionId != null) is not { Status: AttemptStatus.Accepted, Worktree: { } folder, OutputCommit: { } recorded, SessionId: { } session } before
            || !sessions.Running(session) || !Directory.Exists(folder))
            return false;
        // Written since it handed in: not part of what was recorded, and not lost either.
        if (await changes.SnapshotAsync(folder) is not { } now) return Fresh();
        var same = await GitService.RunAsync(run.RepoIdentity, ["rev-parse", "-q", now + "^{tree}", recorded + "^{tree}"]);
        if (!(same.Ok && same.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var x, var y] && x == y)
            && await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, EngineeringCleanup.LeftName(before.AttemptId), now) != null)
            return Fresh();
        try { await workspaces.ReuseAsync(folder, run.RunId, attempt.AttemptId, start); }
        catch (InvalidOperationException) { return Fresh(); }
        if (!(await Send(new Provisioned(attempt.AttemptId, folder, start))).Ok || !(await Send(new OperationDone(op.OperationId, session))).Ok)
        {
            await Send(new OperationDone(op.OperationId));   // stopped or taken back meanwhile
            return true;
        }
        sessions.Prompt(session, EngineeringPrompts.Brief(run, task, coordinator.Run.Attempt(attempt.AttemptId) ?? attempt, next: true));
        return true;

        bool Fresh()
        {
            // Its folder is left as it is to be looked at, and its session ends: the task gets a new one of each.
            sessions.Stop(run.LeadSessionId, session);
            return false;
        }
    }

    /// <summary>
    /// What a worker produced, recorded by the app once it has handed in: its folder as it is. A reviewer's session is
    /// stopped first, and so is anyone's whose session isn't kept for a next task, or whose result is refused.
    /// </summary>
    private async Task CaptureAsync(EngineeringRun run, EngineeringTask task, EngineeringAttempt attempt)
    {
        if (attempt.Status != AttemptStatus.Submitted || task.CurrentAttemptId != attempt.AttemptId) return;
        void End() { if (run.SessionOf(attempt) is { } session) sessions.Stop(run.LeadSessionId, session); }
        async Task Refuse(string why)
        {
            End();   // nothing more is written to what's kept to be looked at
            await Send(new Fail(attempt.AttemptId, why));
        }
        if (task.Kind == TaskKind.Review || !run.Limits.KeepSessions) End();
        if (task.Kind == TaskKind.Review)
        {
            await Send(new Capture(attempt.AttemptId, null));
            return;
        }
        if (attempt.Worktree == null || attempt.StartCommit == null) { await Refuse("LlamaTree has no record of the folder this was worked on in."); return; }
        var output = await changes.SnapshotAsync(attempt.Worktree);
        if (output == null) { await Refuse($"What's in {attempt.Worktree} couldn't be recorded. The folder is left as it is."); return; }
        // Kept first: a refused result is still worth looking at.
        if (await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, attempt.AttemptId, output) is { } notKept) { await Refuse(notKept); return; }
        if (await CandidateBuilder.CheckOutputAsync(run.RepoIdentity, attempt.StartCommit, output, task.WriteScopes) is { } refused)
        {
            await Refuse(refused + $" The work is kept in {attempt.Worktree}.");
            return;
        }
        await Send(new Capture(attempt.AttemptId, output));
    }

    private async Task IntegrateAsync(EngineeringRun run, EngineeringAttempt attempt)
    {
        if (attempt.Status != AttemptStatus.Running) return;
        var candidate = await CandidateBuilder.CombineAsync(run.RepoIdentity, attempt.InputCommits);
        if (candidate.Status != CombineStatus.Clean) { await Send(new Fail(attempt.AttemptId, Why(candidate, "The pieces"))); return; }
        if (await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, attempt.AttemptId, candidate.Commit!) is { } notKept) { await Send(new Fail(attempt.AttemptId, notKept)); return; }
        await Send(new Capture(attempt.AttemptId, candidate.Commit));
    }

    private async Task VerifyAsync(EngineeringRun run, EngineeringAttempt attempt)
    {
        if (attempt.Status != AttemptStatus.Running || attempt.InputCommits.Count != 1) return;
        var evidence = new List<EngineeringEvidence>();
        foreach (var profile in run.Checks)
            evidence.Add(await checks.RunAsync(run.RepoIdentity, run, profile, attempt.InputCommits[0], run.BaseCommit));
        await Send(new RecordChecks(attempt.AttemptId, evidence));
    }

    private static string Why(Candidate c, string what) => c.Status == CombineStatus.Conflict
        ? $"{what} can't be put together as they are: they change the same lines in {string.Join(", ", c.Conflicts.Take(10))}. Both sides are kept ({c.Ours?[..10]} and {c.Theirs?[..10]})."
        : $"{what} couldn't be combined: {c.Error}";
}
