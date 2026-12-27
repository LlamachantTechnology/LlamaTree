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
}

/// <summary>The folders a run's workers work in.</summary>
internal interface IWorkspaces
{
    /// <summary>A new worktree of <paramref name="repo"/> for one attempt, checked out at exactly <paramref name="commit"/>; its folder. Throws <see cref="InvalidOperationException"/> in words for the person.</summary>
    Task<string> ProvisionAsync(string repo, string runId, string attemptId, string commit);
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
}

/// <summary>What a worker is told when it's given a task. The tools it names are the run's own; everything else it needs is in its folder.</summary>
internal static class EngineeringPrompts
{
    public static string Brief(EngineeringRun run, EngineeringTask task, EngineeringAttempt attempt)
    {
        var b = new StringBuilder();
        b.Append($"[LlamaTree engineering run {run.RunId}] You've been given one task of a run that several AI agents are working on. LlamaTree hands out the tasks and checks the result itself. ");
        b.Append(task.Kind == TaskKind.Review
            ? "Your task is a review: read the candidate in this folder, change no files, and give a verdict.\n\n"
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
        b.Append(task.Kind == TaskKind.Review ? $", and verdict: \"{EngineeringScheduler.Clean}\" or \"{EngineeringScheduler.Findings}\"). " : "). You needn't commit: LlamaTree records the folder as it is. ");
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
    private readonly Lock gate = new();
    private int running;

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
        string folder;
        try { folder = await workspaces.ProvisionAsync(run.RepoIdentity, run.RunId, attempt.AttemptId, start); }
        catch (InvalidOperationException ex) { await GiveUp("Its worktree couldn't be made: " + ex.Message); return; }
        if (!(await Send(new Provisioned(attempt.AttemptId, folder, start))).Ok)
        {
            await Send(new OperationDone(op.OperationId));   // stopped or taken back meanwhile: the folder stays, nothing starts in it
            return;
        }
        try
        {
            await sessions.StartAsync(run.LeadSessionId, $"{role.Title}: {task.Title}", role.Command, EngineeringPrompts.Brief(run, task, attempt), folder,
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

    /// <summary>What a worker produced, recorded by the app once it has handed in: its session stopped first, then its folder as it is.</summary>
    private async Task CaptureAsync(EngineeringRun run, EngineeringTask task, EngineeringAttempt attempt)
    {
        if (attempt.Status != AttemptStatus.Submitted || task.CurrentAttemptId != attempt.AttemptId) return;
        // It has said it's done: stopped, so that what's recorded is all there is.
        if (run.SessionOf(attempt) is { } session) sessions.Stop(run.LeadSessionId, session);
        if (task.Kind == TaskKind.Review)
        {
            await Send(new Capture(attempt.AttemptId, null));
            return;
        }
        if (attempt.Worktree == null || attempt.StartCommit == null) { await Send(new Fail(attempt.AttemptId, "LlamaTree has no record of the folder this was worked on in.")); return; }
        var output = await changes.SnapshotAsync(attempt.Worktree);
        if (output == null) { await Send(new Fail(attempt.AttemptId, $"What's in {attempt.Worktree} couldn't be recorded. The folder is left as it is.")); return; }
        // Kept first: a refused result is still worth looking at.
        if (await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, attempt.AttemptId, output) is { } notKept) { await Send(new Fail(attempt.AttemptId, notKept)); return; }
        if (await CandidateBuilder.CheckOutputAsync(run.RepoIdentity, attempt.StartCommit, output, task.WriteScopes) is { } refused)
        {
            await Send(new Fail(attempt.AttemptId, refused + $" The work is kept in {attempt.Worktree}."));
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
