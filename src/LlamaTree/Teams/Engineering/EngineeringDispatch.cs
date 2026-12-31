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

    /// <summary>What the session's conversation has used in all, from its agent's transcript; null when the session is gone or its agent doesn't say.</summary>
    Sessions.TokenUse? Used(string session) => null;

    /// <summary>
    /// The same, with which conversation the totals are of where the session's agent gives its conversations a name
    /// of their own, and whether the agent itself says the conversation began again. Without either, a count that
    /// goes down can't be told from a late reading, and is kept apart as an estimate.
    /// </summary>
    SessionRead Read(string session) => new(Used(session));

    /// <summary>The command line the session was started with, as it was started; null when that isn't known.</summary>
    string? CommandOf(string session) => null;

    /// <summary>
    /// The process the session has now: the command it was started with, and a stamp that is another one each time
    /// the session is started. Null when it can't be read now. A session layer that can't tell one start from the
    /// next gives no stamp, and the command alone is gone by.
    /// </summary>
    SessionStart? StartOf(string session) => CommandOf(session) is { } command ? new SessionStart(command, null) : null;
}

/// <summary>A session's process (<see cref="IWorkerSessions.StartOf"/>).</summary>
/// <param name="Command">The command it was started with, whatever the session's command has been edited to since.</param>
/// <param name="Stamp">Different for each start of the session. Null: its layer doesn't say.</param>
internal sealed record SessionStart(string Command, string? Stamp);

/// <summary>What a session's agent says its conversation has used (<see cref="IWorkerSessions.Read"/>).</summary>
/// <param name="Totals">The conversation's totals so far. Null: the session is gone, or its agent doesn't say.</param>
/// <param name="Conversation">The conversation's own id, where its agent has one. Null: not known.</param>
/// <param name="Restarted">Whether the agent itself says the conversation began again since it was last read.</param>
internal sealed record SessionRead(Sessions.TokenUse? Totals, string? Conversation = null, bool Restarted = false);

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

/// <summary>
/// What a worker is told when it's given a task. The tools it names are the run's own; everything else it needs is in
/// its folder. What is typed into a session has to fit one prompt (<see cref="SessionControl.MaxPrompt"/>), and a run
/// may legally hold more than that: so what a worker can't do without (which task, which attempt, the id to hand in
/// with, what it may and may not change, how to hand in) is given its room first, and the goal, the constraints, what
/// the task is accepted by and where it may write share what is left. Whatever doesn't fit is said to be missing, and
/// the whole brief (<see cref="Whole"/>) is the worker's to read a page at a time (engineering_brief).
/// </summary>
internal static class EngineeringPrompts
{
    /// <summary>The most a part of a brief may take to say that some of it is left out.</summary>
    private const int Note = 120;

    /// <summary>What is sent to the session: at most one prompt long, never cut where it says how to hand in.</summary>
    /// <param name="guard">For a review started so that it can't change files: how, in words.</param>
    /// <param name="next">Whether this goes to a session that has done a task of this run already, in the same folder.</param>
    public static string Brief(EngineeringRun run, EngineeringTask task, EngineeringAttempt attempt, string? guard = null, bool next = false) =>
        Compose(run, task, attempt, guard ?? attempt.Guard, next, SessionControl.MaxPrompt);

    /// <summary>
    /// The complete brief of <paramref name="attempt"/>, with nothing left out: what its session reads through
    /// engineering_brief. Worked out from the run alone, so it reads the same whoever asks and whenever.
    /// </summary>
    public static string Whole(EngineeringRun run, EngineeringTask task, EngineeringAttempt attempt) =>
        Compose(run, task, attempt, attempt.Guard, attempt.SessionId != null && run.Attempts.Any(a => a.AttemptId != attempt.AttemptId && a.SessionId == attempt.SessionId), null);

    /// <summary>Which brief a page is of: a short name for its exact text, so pages read one after another are known to be of the same one.</summary>
    public static string VersionOf(string brief) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(brief)))[..12].ToLowerInvariant();

    /// <param name="max">How long it may be; null for the whole of it.</param>
    private static string Compose(EngineeringRun run, EngineeringTask task, EngineeringAttempt attempt, string? guard, bool next, int? max)
    {
        var writes = task.Kind is TaskKind.Implementation or TaskKind.Fix;
        var head = (next
                ? $"[LlamaTree engineering run {run.RunId}] Your next task in the same run. What you handed in before is recorded. Your folder has been put at the commit this task starts from, so nothing of the earlier task is in it unless this one builds on it: read it afresh. "
                : $"[LlamaTree engineering run {run.RunId}] You've been given one task of a run that several AI agents are working on. LlamaTree hands out the tasks and checks the result itself. ")
            + (TaskKind.Reads(task.Kind)
                ? (task.Kind == TaskKind.CombinedReview
                    ? "Your task is a review of what would land on the person's branch: this folder holds the run's result combined with that branch as it has moved on since the run began, a commit that passed the run's checks and that nobody has read as a whole. Read the combination itself (what the two do together, not only the run's own changes), change no files, and give a verdict."
                    : "Your task is a review: read the candidate in this folder, change no files, and give a verdict.") +
                  (guard != null ? $" Your session was started so that it can't change files ({guard}): don't try to work round that, and if something you need can't be done without writing, say so in what you hand in." : "") + "\n\n"
                : task.Kind == TaskKind.Fix
                ? "Your task is to mend the run's combined result: this folder is a worktree of your own holding it exactly, and nobody else writes here. Change only what the mending needs.\n\n"
                : "This folder is a worktree of your own, at the exact commit the task starts from. Nobody else writes here.\n\n");
        // An earlier go at this very task was stopped at the run's budget with work in hand: where that is kept, for whoever takes it up.
        var before = writes ? run.BudgetStops.SelectMany(s => s.Recoverable).LastOrDefault(k => k.TaskId == task.Id && k.AttemptId != attempt.AttemptId && k.Commit != null) : null;
        var title = (before == null ? "" : $"An earlier go at this task was stopped when the run reached its budget, before it was handed in. What it had written is kept as commit {before.Commit} ({before.Ref}): nothing of it is in your folder. Look at it with git show, and take from it what is right (git cherry-pick -n, or git checkout {before.Commit} -- <file>).\n")
            + $"\nTask: {task.Title}\n";
        var outside = !writes || task.WriteScopes.Count == 0 ? ""
            : ". A change outside is refused." + (task.Kind == TaskKind.Fix ? " That is everywhere the plan's tasks could write: if it can't be mended within that, don't reach outside, ask the person with engineering_question.\n" : "\n");
        var tail = $"\ntaskId {task.Id} · attemptId {attempt.AttemptId} · handoffId {attempt.HandoffId}\n"
            + "When you're done, hand in with engineering_submit (taskId, attemptId, handoffId, a summary"
            + (TaskKind.Reads(task.Kind) ? $", and verdict: \"{EngineeringScheduler.Clean}\" or \"{EngineeringScheduler.Findings}\"). "
                : "). You needn't commit. Handing in takes two calls. The first reads your folder once, during that call and before it answers, and answers with the commit and tree it was frozen as and a captureToken: that answer is a provisional receipt, and nothing is recorded yet. "
                    + "Then call engineering_submit again with the same taskId, attemptId and handoffId and that captureToken: only then is exactly that commit recorded as your result, and the answer says so. "
                    + "So finish writing before the first call: what you write once it has answered is not part of your result, and what you write while it is under way may or may not be (the answer says exactly what was frozen). "
                    + (run.Limits.KeepSessions ? "Your session stays: if the run has another task for you, it's given to you here. " : ""))
            + "If you need a decision from the person first, ask with engineering_question. If something has to be settled with whoever has another task, ask them with engineering_ask_peer (engineering_status lists who there is under peers). Only what you hand in through those tools counts: what you write here in the conversation doesn't.";
        const string shortened = "\nThis brief is shortened to fit one message, and says above where. Before you start, read the whole of it with engineering_brief, a page at a time: what is left out here binds you as much as what is not.\n";

        // What shares the room that is left, in the order it is given room: what the task may change and is accepted
        // by before the run's goal and constraints, each with a least share none of the others can take from it.
        var checks = task.Kind == TaskKind.Fix ? run.Checks.SelectMany(c => c.Steps).Select(EngineeringBoard.Line).ToList() : [];
        (IReadOnlyList<string> Items, Func<int, string, string> Line, bool Partial, int Least, string Missing)[] parts =
        [
            (writes ? task.WriteScopes : [], (i, s) => (i > 0 ? ", " : "") + s, false, 1200, " … and {0} more, which the whole brief lists"),
            (task.Acceptance, (_, s) => $"- {s}\n", true, 1400, "- … {0} more or longer in the whole brief\n"),
            (checks, (i, s) => (i > 0 ? "; " : "") + s, false, 500, " … and {0} more in the whole brief"),
            ([run.Goal], (_, s) => s, true, 1000, " (shortened: the whole brief has the rest)"),
            (run.Constraints, (i, s) => $"Constraint {i + 1}: {s}\n", true, 1400, "Constraint: … {0} more or longer in the whole brief\n"),
        ];
        var given = new string[parts.Length];
        var cut = false;
        for (var squeezed = false; ; squeezed = true)
        {
            // Squeezed: even the least shares don't fit (a title or a guard longer than any LlamaTree makes), so each part only says it's left out.
            var room = max is { } m ? Math.Max(0, m - head.Length - title.Length - outside.Length - tail.Length - shortened.Length - 400) : int.MaxValue;
            var needs = parts.Select(p => p.Items.Select((s, i) => p.Line(i, s).Length).Sum()).ToArray();
            var least = parts.Select((p, i) => squeezed ? 0 : Math.Min(needs[i], p.Least)).ToArray();
            cut = false;
            for (var i = 0; i < parts.Length; i++)
            {
                var share = max == null ? int.MaxValue : squeezed ? 0 : Math.Max(least[i], Math.Min(needs[i], room - least.Skip(i + 1).Sum()));
                given[i] = Fit(parts[i].Items, parts[i].Line, parts[i].Partial, share, parts[i].Missing, out var shorter);
                room -= Math.Min(room, given[i].Length);
                cut |= shorter;
            }
            var b = new StringBuilder(head);
            b.Append("Goal of the run: ").Append(given[3]).Append('\n').Append(given[4]).Append(title);
            if (task.Acceptance.Count > 0) b.Append("Accepted when:\n").Append(given[1]);
            if (checks.Count > 0) b.Append("The checks LlamaTree runs on what you hand in, which you can run here yourself: ").Append(given[2]).Append('\n');
            if (writes) b.Append(task.WriteScopes.Count == 0 ? "You may change files anywhere in the repository.\n" : "You may change files only under: " + given[0] + outside);
            if (cut) b.Append(shortened);
            // In the whole brief only: what this go at the task asked another task or was asked by one, as a peer may see it.
            if (max == null && TaskDecisions.Of(run.Decisions, run, attempt) is { Count: > 0 } requests)
                b.Append("Requests between your task and others (answer one put to yours with engineering_decide; none of them changes what a task may change):\n")
                    .Append(string.Concat(requests.Select(r => $"- Request {r.RequestId}: \"{r.From}\" asked \"{r.To}\" ({EngineeringBoard.RequestText(r)}): {r.Question}{(r.Decision != null ? " Decided: " + r.Decision : "")}{(r.Note != null ? " " + r.Note : "")}\n")));
            b.Append(tail);
            if (max is not { } most || b.Length <= most) return b.ToString();
            // Never cut where it says which task this is and how to hand in: whatever else must go, that stays whole.
            if (squeezed) return b.ToString(0, Math.Max(0, most - shortened.Length - tail.Length)) + shortened + tail;
        }
    }

    /// <summary>
    /// As many of <paramref name="items"/> as fit in <paramref name="room"/> characters, each written by
    /// <paramref name="line"/>: whole ones first, then (where a part of one is still of use) the start of the next. When
    /// any is left out or shortened, <paramref name="missing"/> says how many, in at most <see cref="Note"/> characters.
    /// </summary>
    private static string Fit(IReadOnlyList<string> items, Func<int, string, string> line, bool partial, int room, string missing, out bool shorter)
    {
        var lines = items.Select((s, i) => line(i, s)).ToList();
        shorter = lines.Sum(l => (long)l.Length) > room;
        if (!shorter) return string.Concat(lines);
        var (b, left, shown) = (new StringBuilder(), room - Note, 0);
        for (; shown < lines.Count && lines[shown].Length <= left; shown++)
        {
            b.Append(lines[shown]);
            left -= lines[shown].Length;
        }
        // The start of one that doesn't fit whole, where that still tells something: never of a path, which would read as another path.
        var spare = left - line(shown, "…").Length;
        if (partial && spare >= 200) b.Append(line(shown, items[shown][..Math.Min(items[shown].Length, spare)] + "…"));
        return b.Append(string.Format(missing, items.Count - shown)).ToString();
    }

    /// <summary>What the lead is told when the person starts a run in its session: typed into its conversation as it stands.</summary>
    public static string LeadBrief(EngineeringRun run)
    {
        var head = $"[LlamaTree engineering run {run.RunId}] The person has started an engineering run in this session, with you as its lead. You plan; LlamaTree does the rest: "
            + "it starts a session for each task in a worktree of its own, records what each produced, combines the pieces, runs the checks the person approved and has the result reviewed. "
            + "You don't edit files for the run, start sessions, or prompt the workers; you can message them (send_message).\n\n";
        var tail = "Taking part: " + string.Join("; ", run.Roles.Select(r => $"\"{r.Id}\" ({r.Title}, {(r.Writes ? "writes" : r.Reviews ? "reviews" : "reads")})")) + ".\n"
            + $"Limits: up to {run.Limits.MaxTasks} tasks, {run.Limits.MaxActive} sessions at once.\n\n"
            + "Call engineering_status, then give the plan with engineering_plan (expectedPlanRevision 0): tasks that change files, each with what it's accepted by, the roles that may take it, "
            + "what it depends on and where it may write. Then wait with engineering_wait, or return to the person. The run's state is LlamaTree's, not this conversation's: read it rather than remember it.";
        const string shortened = "The goal or the constraints are shortened here to fit one message: engineering_status has the whole of both, and they bind the plan as much as what is shown.\n";
        // The goal and the constraints share what is left once how to go on has its room: each at least half of it.
        var room = Math.Max(0, SessionControl.MaxPrompt - head.Length - tail.Length - shortened.Length - "Goal: \n".Length);
        var constraints = string.Concat(run.Constraints.Select((c, i) => $"Constraint {i + 1}: {c}\n"));
        var goal = Fit([run.Goal], (_, s) => s, true, Math.Max(room / 2, room - constraints.Length), " (shortened: engineering_status has the whole goal)", out var cutGoal);
        var listed = Fit(run.Constraints, (i, s) => $"Constraint {i + 1}: {s}\n", true, Math.Max(0, room - goal.Length), "Constraint: … {0} more or longer in engineering_status\n", out var cutList);
        var text = head + $"Goal: {goal}\n" + listed + (cutGoal || cutList ? shortened : "") + tail;
        return text.Length <= SessionControl.MaxPrompt ? text : text[..Math.Max(0, SessionControl.MaxPrompt - tail.Length)] + tail;
    }
}

/// <summary>
/// Carries out what a run's scheduler has decided and noted (<see cref="EngineeringRun.Operations"/>): making a worker's
/// folder and starting its session, freezing what it produced once it has handed in, combining the pieces, running the
/// checks, stopping sessions. Each is done once, after the intent is saved, outside the run's own queue, and its outcome
/// goes back as a command, saved together with the step's being done (<see cref="Finish"/>); nothing here changes the
/// run directly. A step that fails fails its attempt with the reason, and the work is left where it is.
/// </summary>
/// <param name="trouble">Told when the run's changes can't be saved though they keep being given again, in words for the person; and told null once one is saved.</param>
internal sealed class EngineeringDispatch(EngineeringCoordinator coordinator, IWorkerSessions sessions, IWorkspaces workspaces, ITeamChanges changes, CheckRunner checks, Action<string?>? trouble = null)
{
    private readonly HashSet<string> taken = [];
    private readonly HashSet<string> told = [];   // "session/task": a free worker told once that a task is ready to take
    private readonly Dictionary<string, CancellationTokenSource> checking = [];   // a go at the checks under way, by its attempt
    private readonly Lock gate = new();
    private int running;
    private bool ended;

    /// <summary>Follows the run from here on: whatever it notes to be done is carried out.</summary>
    public void Attach()
    {
        // Off the run's own queue (and off whoever started the run): a step may wait for Git, a check or the window.
        coordinator.Committed += changed => { Task.Run(PumpAsync); };
        // A worker's call to hand in comes through here, so its folder is read inside that call (HandInAsync).
        coordinator.HandIn = HandInAsync;
        coordinator.Sample = SampleAsync;
        coordinator.Started = StartedAsync;
        _ = Task.Run(PumpAsync);
    }

    private int sampling;

    /// <summary>
    /// Reads what the sessions have used once more because the clock asked (a run with a token budget, see
    /// <see cref="EngineeringRuns.TickAsync"/>): a writer quietly at work hands nothing in and ends nothing, and what
    /// it uses is seen only by reading. One reading at a time: where one takes longer than the clock's step, the next
    /// step's is left out, not begun beside it. Counted as under way meanwhile, as any reading is.
    /// </summary>
    internal async Task SampleAsync()
    {
        if (Interlocked.CompareExchange(ref sampling, 1, 0) != 0) return;
        lock (gate) running++;
        try { await TallyAsync(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* numbers, not the run's result: read again at the next look */ }
        finally
        {
            lock (gate) running--;
            Volatile.Write(ref sampling, 0);
        }
    }

    /// <summary>Carries out everything pending that isn't already being carried out, and returns once those are done (others may have been noted meanwhile).</summary>
    public async Task PumpAsync()
    {
        Release(coordinator.Run);
        // A run an earlier LlamaTree left under way with its checks passed: run again, by the rules as they are.
        if (!RunStatus.Over(EngineeringScheduler.Status(coordinator.Run)))
            foreach (var old in coordinator.Run.Tasks.Where(t => EngineeringScheduler.OnEarlierRules(coordinator.Run, t)).Select(t => t.Id).ToList())
                await coordinator.SendAsync(new Recheck(old));
        Baseline(coordinator.Run);
        StopUnwanted(coordinator.Run);
        Preflight(coordinator.Run);
        _ = EnsureExamples(coordinator.Run);
        Offer(coordinator.Run);
        await NotifyAsync(coordinator.Run);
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
                await FinishAsync(op, new Fail(op.AttemptId, "LlamaTree couldn't carry out a step for it: " + ex.Message));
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
        // What the run used, read a last time now that nobody is writing any more.
        lock (gate) running++;
        _ = Task.Run(async () =>
        {
            try { await TallyAsync(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* numbers, not the run's result */ }
            finally
            {
                lock (gate) running--;
            }
        }, CancellationToken.None);
    }

    /// <summary>Whose turn it is to add a worktree, for each repository, whichever run asks.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Provisioning = new(StringComparer.OrdinalIgnoreCase);

    private bool baselined;

    /// <summary>
    /// A first look at what the sessions have used, as soon as the run is this dispatcher's: the lead's session was
    /// there before the run, and what it had used by now is where its count starts, so its planning is the run's.
    /// </summary>
    private void Baseline(EngineeringRun run)
    {
        lock (gate)
        {
            if (baselined || RunStatus.Over(EngineeringScheduler.Status(run))) return;
            baselined = true;
            running++;
        }
        _ = Task.Run(async () =>
        {
            try { await TallyAsync(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* numbers, not the run's result */ }
            finally
            {
                lock (gate) running--;
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Reads what the sessions have used, beside whatever else is going on and in nobody's way: after a hand-in has
    /// been frozen, never before it or between its steps, since reading transcripts takes time in which the folder
    /// could still be written to. Counted as under way meanwhile, so a run isn't taken to be at rest.
    /// </summary>
    private void TallySoon()
    {
        lock (gate) running++;
        _ = Task.Run(async () =>
        {
            try { await TallyAsync(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* numbers, not the run's result */ }
            finally
            {
                lock (gate) running--;
            }
        }, CancellationToken.None);
    }

    /// <summary>The order readings of what the sessions used are begun in: later than any before, also one begun before LlamaTree was last closed.</summary>
    private static long reads;

    /// <summary>
    /// Reads what each of the run's sessions has used so far from its agent's own transcript, and has what's new
    /// recorded: once work that was handed in is frozen, and once more when the run is over. Each reading carries the
    /// number taken when the reading began, before any transcript was opened: two that are under way at once may
    /// reach the run in either order, and it is the number that tells which totals are the later
    /// (<see cref="UsageLedger"/>). A session whose agent doesn't write down what it uses is read too, with no
    /// totals, once: it is kept as not known, and the run's numbers say so.
    /// </summary>
    internal async Task TallyAsync()
    {
        var run = coordinator.Run;
        var at = DateTime.UtcNow;
        long sequence, last;
        do { last = Interlocked.Read(ref reads); sequence = Math.Max(last + 1, at.Ticks); }
        while (Interlocked.CompareExchange(ref reads, sequence, last) != last);
        var readings = await Task.Run(() =>
        {
            var found = new List<UsageReading>();
            void Read(string session, string role, string? agent, bool lead)
            {
                if (found.Any(s => s.Session == session)) return;
                var read = sessions.Read(session);
                var known = run.Ledger.FirstOrDefault(u => u.Session == session);
                // Nothing to say that isn't kept already: no totals for one that is known (as counted or as not known), or the very totals last read of the same conversation.
                if (read.Totals is not { } used ? known != null : known?.Seen is { } seen && (seen.Sent, seen.Cached, seen.Written) == (used.Sent, used.Cached, used.Written) && (read.Conversation ?? known.Conversation) == known.Conversation && !read.Restarted) return;
                found.Add(new UsageReading(session, sequence, at, read.Totals, read.Conversation, read.Restarted, lead, role, agent));
            }
            Read(run.LeadSessionId, "Lead", null, true);
            foreach (var a in run.Attempts)
                if (a.SessionId is { } session && run.Role(a.RoleId ?? "") is { } role)
                    Read(session, role.Title, LlamaTree.Sessions.Agents.For(role.Command)?.Name, false);
            return found;
        });
        if (readings.Count > 0) await coordinator.SendAsync(new RecordUsage(readings));
    }

    /// <summary>
    /// Stops each go at the checks nobody is waiting for any more: the run was stopped, or its attempt is over (the plan
    /// changed, the person had them run again). Its result would be refused anyway; this spares the machine, and keeps
    /// two goes from running at once.
    /// </summary>
    private void StopUnwanted(EngineeringRun run)
    {
        lock (gate)
        {
            foreach (var (attemptId, stop) in checking)
                if (!Wanted(run, attemptId)) stop.Cancel();
            // And each search for where a failure comes from that nothing waits for any more.
            foreach (var (id, stop) in diagnosing)
                if (run.Diagnoses.FirstOrDefault(d => d.Id == id) is not { State: EngineeringDiagnosis.Pending }) stop.Cancel();
        }
    }

    private readonly Dictionary<string, CancellationTokenSource> diagnosing = [];   // a search for where a failure comes from, by its diagnosis

    /// <summary>For a test to hold a diagnosis at the moment it is about to be run, and let it go when it chooses.</summary>
    internal Func<EngineeringDiagnosis, Task>? BeforeDiagnosis { get; set; }

    /// <summary>
    /// Looks for the tasks the failed go at the checks comes from (<see cref="FailureIsolation"/>): the identical tree
    /// once more, then combinations of the tasks' commits, each a go marked diagnostic and none of them evidence for
    /// the run. What it finds is recorded for exactly that failed go; cut off, it comes to nothing.
    /// </summary>
    private async Task<EngineeringCommand?> DiagnoseAsync(EngineeringRun run, EngineeringAttempt attempt)
    {
        if (EngineeringIsolation.Waiting(run, attempt.AttemptId) is not { } d || run.Evidence.FirstOrDefault(e => e.EvidenceId == d.EvidenceId) is not { } failed
            || run.Checks.FirstOrDefault(p => p.Id == failed.ProfileId && p.Version == failed.ProfileVersion) is not { } profile) return null;
        using var stop = new CancellationTokenSource();
        lock (gate) diagnosing[d.Id] = stop;
        try
        {
            if (BeforeDiagnosis is { } hold) await hold(d).WaitAsync(stop.Token);
            using var asked = CheckRunner.Begin(CheckPurpose.Diagnostic, CheckPurpose.Diagnostic);
            var report = await FailureIsolation.DiagnoseAsync(checks, coordinator.Run, profile, failed, new IsolationBudget(MaxGoes: d.Budget), stop.Token);
            return new RecordDiagnosis(attempt.AttemptId, d.EvidenceId, d.PlanRevision, EngineeringIsolation.Kept(report), asked.Goes);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return null;   // nothing waits for it: it is simply not had
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return null;   // it couldn't be run: not had, and the result is mended without it
        }
        finally
        {
            lock (gate) diagnosing.Remove(d.Id);
        }
    }

    private readonly Verifier verifier = new(checks);

    /// <summary>For a test to hold the starting commit's results back at the moment they are ready, and let them go when it chooses.</summary>
    internal Func<EngineeringPreflight, Task>? BeforeBaselineKept { get; set; }

    private CancellationTokenSource? preflight;
    private Task baseline = Task.CompletedTask;   // the trying of the checks on the starting commit that is under way, or the last one
    private string? baselineFor;                  // what that trying was started for: it isn't started for the same again by itself
    private string? baselineTrouble;              // why the last one left nothing in the run, when it didn't
    private readonly Dictionary<string, string> environments = [];

    /// <summary>The tools were looked at afresh when the checks were tried on the starting commit: that is what they are now.</summary>
    private void Saw(PreflightCheck tried)
    {
        if (tried.EnvironmentId != null) lock (environments) environments[tried.ProfileId + "/" + tried.ProfileVersion] = tried.EnvironmentId;
    }

    private string EnvironmentOf(CheckProfile profile)
    {
        lock (environments)
            return environments.TryGetValue(profile.Id + "/" + profile.Version, out var known) ? known : environments[profile.Id + "/" + profile.Version] = CheckRunner.EnvironmentOf(profile);
    }

    /// <summary>Where the plan's tasks may write, as one text: the file broken on purpose is picked from there.</summary>
    internal static List<string> Scopes(EngineeringRun run) =>
        [.. run.Tasks.Where(t => t.Kind == TaskKind.Implementation).SelectMany(t => t.WriteScopes).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal)];

    /// <summary>
    /// Whether the run holds a trying of its checks on its starting commit that stands for the checks, the plan,
    /// this machine and the rules as they are now. One from another version of the checks, other write scopes or
    /// another machine's tools doesn't; nor does one that couldn't be made, nor one read by earlier rules (a run kept
    /// by an earlier LlamaTree): what that one read of the tests there may not be all of them.
    /// </summary>
    internal bool Usable(EngineeringRun run) => run.Preflight is { } p && p.Scopes == string.Join("\n", Scopes(run))
        && run.Checks.All(c => p.Checks.Any(x => x.ProfileId == c.Id && x.ProfileVersion == c.Version && x.Unavailable == null && x.Steps != null && x.EnvironmentId == EnvironmentOf(c)
            && x.PolicyVersion >= CheckPolicy.Version));

    /// <summary>
    /// Once a run has its plan, its checks are tried on the commit it started from, beside the writers and not in their
    /// way: so that checks that can't be run here, that already fail, or that don't notice broken code are known while
    /// the work is under way and not after it; and so that the candidate's own checks have something to be held
    /// against. They wait for it (<see cref="VerifyAsync"/>). Tried again when the checks, the plan's write scopes or
    /// this machine's tools change, and after LlamaTree was closed in the middle of it; stopped with the run.
    /// </summary>
    private void Preflight(EngineeringRun run) => _ = EnsureBaseline(run, null);

    /// <summary>
    /// The trying of the checks on the starting commit that whoever asks can wait for: the one under way, a new one
    /// when the run holds none that stands, or nothing to wait for. <paramref name="asker"/>: the go at the candidate's
    /// checks that needs it, for which it is tried once more when an earlier trying failed; null when nobody waits, and
    /// then it isn't tried twice for the same plan and checks.
    /// </summary>
    private Task EnsureBaseline(EngineeringRun run, string? asker)
    {
        lock (gate)
        {
            if (run.Phase == RunPhase.Cancelled) { preflight?.Cancel(); return baseline; }
            if (!baseline.IsCompleted) return baseline;
            // What couldn't be run to its end there (out of time, a tool missing) is tried again each time a candidate is to be held against it, and not in between.
            var unfinished = asker != null && run.Preflight?.Checks.Any(c => c.Outcome == CheckOutcome.Incomplete
                && (c.Steps == null || c.Steps.Any(s => !s.Ran) || c.Steps.Count < (run.Checks.FirstOrDefault(p => p.Id == c.ProfileId)?.Steps.Count ?? 0))) == true;
            if (run.Checks.Count == 0 || (Usable(run) && !unfinished)) return Task.CompletedTask;
            if (asker == null && (RunStatus.Over(EngineeringScheduler.Status(run)) || !run.Tasks.Any(t => t.Kind == TaskKind.Implementation))) return Task.CompletedTask;
            var wanted = string.Join("|", [.. run.Checks.Select(c => c.Id + "/" + c.Version + "/" + EnvironmentOf(c)), string.Join("\n", Scopes(run)), asker ?? ""]);
            if (wanted == baselineFor) return baseline;
            (baselineFor, baselineTrouble) = (wanted, null);
            preflight = new CancellationTokenSource();
            running++;   // under way like any step, so a run isn't taken to be at rest in the middle of it
            var stop = preflight.Token;
            return baseline = Task.Run(() => BaselineAsync(run, stop), CancellationToken.None);
        }
    }

    private async Task BaselineAsync(EngineeringRun run, CancellationToken stop)
    {
        try
        {
            var scopes = Scopes(run);
            var result = new EngineeringPreflight { Id = Guid.NewGuid().ToString("N")[..12], Scopes = string.Join("\n", scopes), PlanRevision = run.PlanRevision, At = DateTime.UtcNow };
            // Each go made for this is noted with what it was for: the starting commit as it is, or a copy of it with a file broken.
            using var asked = CheckRunner.Begin(CheckPurpose.Baseline, CheckPurpose.Baseline, run.BaseCommit);
            foreach (var profile in run.Checks)
            {
                var earlier = run.Preflight?.Checks.FirstOrDefault(p => p.ProfileId == profile.Id && p.PolicyVersion >= CheckPolicy.Version);   // never one read by earlier rules
                try
                {
                    var tried = await verifier.BaselineAsync(run, profile, scopes, earlier, stop);
                    // How long the go on the starting commit waited for something shared, when one was made now: a
                    // result taken over from an earlier trying didn't keep it, and stays unknown.
                    tried.Purpose = CheckPurpose.Baseline;
                    if (asked.Goes.LastOrDefault(g => g.ProfileId == profile.Id && g.Purpose == CheckPurpose.Baseline) is { } go) (tried.WaitedMs, tried.WaitedFor) = (go.WaitedMs, go.WaitedFor);
                    else if (earlier != null) (tried.WaitedMs, tried.WaitedFor) = (earlier.WaitedMs, earlier.WaitedFor);
                    result.Checks.Add(tried);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    // LlamaTree's own trouble, not the checks': said as such, so the candidate's checks don't wait for ever.
                    var why = "LlamaTree couldn't try the checks there: " + ex.Message;
                    result.Checks.Add(new PreflightCheck { ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = CheckOutcome.Incomplete, Note = why, Unavailable = why, EnvironmentId = EnvironmentOf(profile) });
                }
            }
            foreach (var tried in result.Checks) Saw(tried);
            if (run.ApplicationChecks is { } apps) await apps.PreflightAsync(run, stop);
            if (BeforeBaselineKept is { } hold) await hold(result).WaitAsync(stop);
            // Kept in the run before anything is held against it. A save that fails is tried a few times, then said.
            for (var again = 0; ; again++)
            {
                var kept = await coordinator.SendAsync(new RecordPreflight(result, asked.Goes));
                if (kept.Ok) break;
                if (kept.Code != "not_saved" || again >= 2)
                {
                    lock (gate) baselineTrouble = "what they came to couldn't be kept (" + kept.Message.TrimEnd('.') + ")";
                    break;
                }
                await Task.Delay(SaveAgainAfter[again], stop);
            }
        }
        catch (OperationCanceledException)
        {
            lock (gate) baselineTrouble = "trying them was stopped";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (gate) baselineTrouble = "LlamaTree couldn't try them (" + ex.Message.TrimEnd('.') + ")";
        }
        finally
        {
            lock (gate) running--;
        }
    }

    // ---------------------------------------------------------------- the person's kept examples

    private readonly BehaviourRunner behaviour = new(checks.Store, checks.Temp);
    /// <summary>What applies the kept examples, for a test to say which commits' files can't be read.</summary>
    internal BehaviourRunner Behaviour => behaviour;
    private Task examples = Task.CompletedTask;   // the applying of the kept examples that is under way, or the last one
    private string? examplesFor;                  // what that was started for: not started for the same again by itself
    private CancellationTokenSource? applying;
    private bool underWay;                        // whether that applying is still under way: until it says itself, as it ends, that it isn't

    /// <summary>For a test to hold the kept examples back at the moment they are about to be applied outside a go at the checks, and let them go when it chooses.</summary>
    internal Func<IReadOnlyList<(string Commit, string Role)>, Task>? BeforeExamples { get; set; }

    /// <summary>
    /// Applies the run's kept examples wherever they are still to be applied (<see cref="EngineeringBehaviour.Needed"/>):
    /// to the commit the run started from as soon as the run is this dispatcher's, before any work is handed out
    /// (<see cref="LaunchAsync"/> waits for it); and again to the starting commit, the result and what would land
    /// when the person kept a new version, or when the kept files are found changed, which is looked at here each
    /// time. Each in a fresh copy of its commit. What whoever asks can wait for; done at once for a run with no examples.
    /// </summary>
    private Task EnsureExamples(EngineeringRun run)
    {
        lock (gate)
        {
            if (run.Phase == RunPhase.Cancelled) { applying?.Cancel(); return examples; }
            if (run.Acceptance.Count == 0) return Task.CompletedTask;
            if (underWay) return examples;
            var changed = behaviour.Changed(run);
            var needed = EngineeringBehaviour.Needed(run, changed);
            if (needed.Count == 0) return Task.CompletedTask;
            // By version too: the same examples kept again as a new version are applied again (nothing shown under the
            // earlier one counts for it), and are not taken for the applying that was done for that one.
            // And by how many results the run holds: a commit asked for again after a go that never got to its files is
            // applied again, and is not taken for the applying that came to that.
            var wanted = run.Acceptance[^1].Version + "|" + run.Acceptance[^1].Identity + "|" + (changed != null) + "|" + run.Behaviour.Count + "|" + string.Join("|", needed.Select(n => n.Commit));
            if (wanted == examplesFor) return examples;
            examplesFor = wanted;
            applying = new CancellationTokenSource();
            running++;   // under way like any step, so a run isn't taken to be at rest in the middle of it
            underWay = true;
            var stop = applying.Token;
            return examples = Task.Run(async () =>
            {
                var again = false;
                try
                {
                    if (BeforeExamples is { } hold) await hold(needed).WaitAsync(stop);
                    var applied = new List<BehaviourEvidence>();
                    foreach (var (commit, role) in needed) applied.Add(await behaviour.ApplyAsync(run, run.Acceptance[^1], commit, role, stop));
                    // What couldn't be kept isn't in the run, so it wasn't done: not noted as done for these, and
                    // applied again the next time the run is looked at here.
                    if (await coordinator.SendAsync(new RecordBehaviour(applied)) is { Ok: false, Code: "not_saved" or "failed" })
                    {
                        lock (gate) if (examplesFor == wanted) examplesFor = null;
                    }
                    else again = true;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Left to be applied: nothing is offered to take meanwhile, and the result says nothing is shown of it.
                    // Not noted as done for these, so the next time the run is looked at here they are tried again.
                    lock (gate) if (examplesFor == wanted) examplesFor = null;
                }
                finally
                {
                    lock (gate)
                    {
                        underWay = false;
                        // What is still to be applied is looked at here, as this ends. The look at the run that
                        // followed the keeping came while this was still under way and started nothing, so a commit
                        // to be tried again, or a version kept meanwhile, would wait for whatever happens next in
                        // the run. Begun before this one is counted as over: the run isn't at rest between the two.
                        // (Not after a result that couldn't be kept: that is for the next look at the run.)
                        try { if (again) _ = EnsureExamples(coordinator.Run); }
                        catch (Exception ex) when (ex is not OutOfMemoryException) { /* left for the next look at the run */ }
                        finally { running--; }
                    }
                }
            }, CancellationToken.None);
        }
    }

    /// <summary>
    /// The kept examples applied for a go at the checks on <paramref name="candidate"/>: to the starting commit when
    /// that is still to be done under the examples as they are now, and to the candidate itself, each time unless the
    /// very same examples were already applied to that very commit. None for a run with no examples.
    /// </summary>
    private async Task<List<BehaviourEvidence>> AppliedAsync(string candidate, CancellationToken ct)
    {
        var applied = new List<BehaviourEvidence>();
        if (coordinator.Run.Acceptance.Count == 0) return applied;
        await EnsureExamples(coordinator.Run).WaitAsync(ct);   // what is under way already isn't done twice
        var run = coordinator.Run;
        foreach (var (commit, role) in EngineeringBehaviour.Needed(run, behaviour.Changed(run), also: candidate).Where(n => n.Role != BehaviourRole.Landing))
            applied.Add(await behaviour.ApplyAsync(run, run.Acceptance[^1], commit, role, ct));
        return applied;
    }

    private static bool Wanted(EngineeringRun run, string attemptId) =>
        run.Phase != RunPhase.Cancelled && run.Attempt(attemptId) is { } a && AttemptStatus.Active(a.Status) && run.TaskOf(a.TaskId)?.CurrentAttemptId == a.AttemptId;

    /// <summary>Where workers take their own tasks: each free one whose session is still there is told, once for each task, that one is ready.</summary>
    private void Offer(EngineeringRun run)
    {
        if (run.AutoAssign || run.Phase != RunPhase.Active) return;
        var now = DateTime.UtcNow;
        foreach (var t in run.Tasks.Where(t => EngineeringScheduler.Claimable(run, t, now)))
            foreach (var w in run.Workers.Where(w => t.AllowedRoleIds.Contains(w.RoleId) && w.SessionId != null && run.ActiveOf(w.Id) == null))
            {
                // Offered first to whoever wrote the tasks a failure was found to come from: nobody else is told while one of them can take it.
                if (!EngineeringScheduler.First(run, t, w) && run.Workers.Any(o => EngineeringScheduler.First(run, t, o))) continue;
                if (!sessions.Running(w.SessionId!))
                {
                    _ = coordinator.SendAsync(new SessionGone(w.Id, w.SessionId!));   // nobody there to take it
                    continue;
                }
                lock (gate) if (!told.Add(w.SessionId + "/" + t.Id + "/" + t.TaskVersion)) continue;
                
                    sessions.Prompt(w.SessionId!, $"[LlamaTree engineering run {run.RunId}] A task is ready that you may take: \"{t.Title}\". To take it, call engineering_claim with taskId {t.Id}; you're then given it here. If nobody takes it within {run.Limits.LaunchMinutes} minutes, LlamaTree gives it out itself.");
            }
    }

    // ---------------------------------------------------------------- news of requests between tasks

    /// <summary>
    /// How the news of a request between tasks is carried from the session it is about to the session it is for: the
    /// app's relay, where there is one, so it arrives as any message between sessions does and is held to the same
    /// rules. Whether it was taken (delivered, or waiting for the person to allow it); false when it was refused or
    /// couldn't be sent now, and is then tried again later. Null: LlamaTree types it into the session itself.
    /// </summary>
    public Func<string, string, string, bool>? Carry { get; set; }

    /// <summary>How long news that couldn't be given is left before it is tried again.</summary>
    internal static readonly TimeSpan TellAgainAfter = TimeSpan.FromMinutes(1);

    private readonly HashSet<string> noticed = [];             // the news given since LlamaTree started: not given twice by this process
    private readonly Dictionary<string, long> untold = [];     // news that couldn't be given, with when it was last tried

    /// <summary>
    /// Gives the news the run's requests between tasks still owe (<see cref="TaskDecisions.Notices"/>): worked out from
    /// what is kept, after it was saved, so a request that was saved and never told of (LlamaTree closed in between)
    /// is told of when the run is opened again. To a worker or the lead it goes as a message to their session; what
    /// is the person's becomes a question of the asking task, in the run's own way of asking them. Each is then noted
    /// as given (<see cref="PeerNotified"/>), and is given once. Telling settles nothing: only an answer through the
    /// run's tool does.
    /// </summary>
    private async Task NotifyAsync(EngineeringRun run)
    {
        if (run.Decisions.Count == 0 || coordinator.Held != null) return;
        foreach (var notice in TaskDecisions.Notices(run.Decisions, run))
        {
            // The same news is the same request, told to the same kind of reader, in the state it is in.
            var key = $"{notice.Key}:{notice.Target}:{run.Decisions.FirstOrDefault(d => d.RequestId == notice.RequestId)?.State}";
            lock (gate)
            {
                if (untold.TryGetValue(key, out var tried) && Environment.TickCount64 - tried < TellAgainAfter.TotalMilliseconds) continue;
                if (!noticed.Add(key)) continue;
                running++;
            }
            var given = false;
            try
            {
                given = notice.Target == DecisionTarget.Person ? await AskPersonAsync(run, notice) : Tell(run, notice);
                if (given) await Send(new PeerNotified(notice.RequestId, notice.What));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* left owed, and tried again */ }
            finally
            {
                lock (gate)
                {
                    running--;
                    if (given) untold.Remove(key);
                    else
                    {
                        noticed.Remove(key);
                        untold[key] = Environment.TickCount64;
                    }
                }
            }
        }
    }

    /// <summary>Tells a session of a request or of what became of one: as a message from the session it is about when that one is still at work, else as LlamaTree's own news.</summary>
    private bool Tell(EngineeringRun run, DecisionNotice notice)
    {
        if (notice.ToSession is not { } to) return false;
        var text = $"[LlamaTree engineering run {run.RunId}] {notice.Text}";
        if (notice.FromSession is { } from && Carry is { } carry) return carry(from, to, text);
        sessions.Prompt(to, text);
        return true;
    }

    /// <summary>
    /// Puts to the person what a request between tasks left to them, as a question of the task that asked: the run's
    /// own question, which stops that task's time until they answer in the window. Under an id made from the
    /// request's, so asking again (LlamaTree closed before it could note that it had asked) is the same question.
    /// </summary>
    private async Task<bool> AskPersonAsync(EngineeringRun run, DecisionNotice notice) =>
        run.Attempt(notice.AttemptId) is { } asking && (await Send(new AskQuestion("decision:" + notice.RequestId, asking.WorkerId, asking.AttemptId, notice.Text))).Ok;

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
        // What the step came to, as the command that records it: given with the step's being done, in one change.
        EngineeringCommand? outcome = null;
        switch (op.Kind)
        {
            case EngineeringOperation.Launch:
                await LaunchAsync(run, op, task, attempt);
                return;   // done by the session being bound, or by failing
            case EngineeringOperation.Capture:
                // Nothing comes between the hand-in and the folder being read: what the sessions used is counted after.
                try { outcome = await CaptureAsync(run, task, attempt); }
                finally { TallySoon(); }
                break;
            case EngineeringOperation.Integrate:
                outcome = await IntegrateAsync(run, attempt);
                break;
            case EngineeringOperation.Verify:
                outcome = await VerifyAsync(run, attempt);
                break;
            case EngineeringOperation.Diagnose:
                outcome = await DiagnoseAsync(run, attempt);
                break;
            case EngineeringOperation.Stop:
                if (run.SessionOf(attempt) is { } session) sessions.Stop(run.LeadSessionId, session);
                break;
            case EngineeringOperation.Budget:
                // The run reached its budget with this in hand. Its session is stopped, so its folder stops changing, and
                // what the folder holds is kept as a commit under the run's own references before anything else: nothing
                // is deleted, nothing is recorded as its result, and its task is held until the person raises the budget.
                // A go LlamaTree closed on before this was done is held already (interrupted when it opened again), with
                // its folder as it was: what it holds is kept as a commit all the same, since that is what the stop promised.
                if (attempt.WorkerId != EngineeringScheduler.Host && task.CurrentAttemptId == attempt.AttemptId
                    && (attempt.Status is AttemptStatus.Reserved or AttemptStatus.Running or AttemptStatus.Blocked
                        || (attempt.Status == AttemptStatus.Interrupted && RunBudget.Stopped(run)?.Recoverable.Any(k => k.AttemptId == attempt.AttemptId && k.Commit == null) == true)))
                {
                    if (BeforeBudgetKept is { } hold) await hold(attempt);
                    outcome = await BudgetHoldAsync(run, task, attempt);
                }
                break;
            case EngineeringOperation.Reconcile:
                // Past its time. Its session is stopped, so its folder stops changing, and its task is held for the person:
                // what it did is still there to look at, and nobody else is given the task until they say.
                if (attempt is { Overdue: true } && AttemptStatus.Active(attempt.Status) && attempt.WorkerId != EngineeringScheduler.Host && task.CurrentAttemptId == attempt.AttemptId)
                {
                    if (run.SessionOf(attempt) is { } late) sessions.Stop(run.LeadSessionId, late);
                    outcome = new Interrupt(attempt.AttemptId, AttemptStatus.Frozen(attempt)
                        ? $"Its folder was frozen as commit {attempt.FrozenCommit![..Math.Min(12, attempt.FrozenCommit.Length)]} when it handed in, and it didn't confirm that within {run.Limits.LaunchMinutes} minutes, so nothing was recorded as its result and its session was stopped. That commit is kept, and what it did is in {attempt.Worktree}."
                        : attempt.StartedAt == null
                        ? $"It didn't start within {run.Limits.LaunchMinutes} minutes."
                        : $"It wasn't handed in within {run.Limits.TaskMinutes} minutes, so its session was stopped. What it did is in {attempt.Worktree}.");
                }
                break;
        }
        await FinishAsync(op, outcome);
        // Put back as not handed in, and its session is there: it is told, where it works, to hand in again.
        if (outcome is HandInAgain again && coordinator.Run.Attempt(again.AttemptId) is { Status: AttemptStatus.Running } back && coordinator.Run.SessionOf(back) is { } there && sessions.Running(there))
            sessions.Prompt(there, $"[LlamaTree engineering run {run.RunId}] Your hand-in of \"{task.Title}\" wasn't taken, and nothing is recorded for it: {again.Why} Check that your folder holds what you mean to hand in, then call engineering_submit again as for a first hand-in (taskId {task.Id}, attemptId {back.AttemptId}, your handoffId, and a summary).");
    }

    /// <summary>For a test: awaited before a go that was in hand at the budget is stopped and kept.</summary>
    internal Func<EngineeringAttempt, Task>? BeforeBudgetKept { get; set; }

    /// <summary>The name a go's work is kept under when the run's budget was reached with it in hand (<see cref="CandidateBuilder.RefOf"/>).</summary>
    internal static string BudgetName(string attemptId) => "budget-" + attemptId;

    private async Task<EngineeringCommand> BudgetHoldAsync(EngineeringRun run, EngineeringTask task, EngineeringAttempt attempt)
    {
        if (run.SessionOf(attempt) is { } session) sessions.Stop(run.LeadSessionId, session);
        if (TaskKind.Reads(task.Kind)) return new BudgetHeld(attempt.AttemptId, null, null, "Its review wasn't in. Its session was stopped, and the review is made afresh when the run goes on.");
        if (attempt.Worktree == null || attempt.StartCommit == null) return new BudgetHeld(attempt.AttemptId, null, null, "It hadn't been given its folder yet, so there was nothing to keep.");
        // One at a time with a hand-in of the same go (HandInAsync, CaptureAsync): both read the folder into a commit,
        // each for a reference of its own, and neither is begun while the other is at it.
        var turn = Freezing.GetOrAdd(run.RepoIdentity + "\n" + run.RunId + "\n" + attempt.AttemptId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync();
        try { return await BudgetKeepAsync(run, attempt); }
        finally { turn.Release(); }
    }

    /// <summary>What <paramref name="attempt"/>'s folder holds, read and kept as a commit for the budget's stop: inside the go's own turn at its folder.</summary>
    private async Task<EngineeringCommand> BudgetKeepAsync(EngineeringRun run, EngineeringAttempt attempt)
    {
        if (await changes.SnapshotAsync(attempt.Worktree!) is not { } now)
            return new BudgetHeld(attempt.AttemptId, null, null, $"Its session was stopped. What its folder held couldn't be read to be kept as a commit; the folder is left as it was, in {attempt.Worktree}.");
        var same = await GitService.RunAsync(run.RepoIdentity, ["rev-parse", "-q", now + "^{tree}", attempt.StartCommit! + "^{tree}"]);
        if (same.Ok && same.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var a, var b] && a == b)
            return new BudgetHeld(attempt.AttemptId, null, null, "Its session was stopped. It had changed nothing yet, so there was nothing to keep.");
        var name = BudgetName(attempt.AttemptId);
        var had = await CandidateBuilder.RetainedAsync(run.RepoIdentity, run.RunId, name);
        if (had != now && await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, name, now, had) is { } notKept)
            return new BudgetHeld(attempt.AttemptId, null, null, $"Its session was stopped. What it had written couldn't be kept as a commit ({notKept.TrimEnd('.')}); the folder is left as it was, in {attempt.Worktree}.");
        return new BudgetHeld(attempt.AttemptId, now, CandidateBuilder.RefOf(run.RunId, name),
            $"Its session was stopped. What it had written is kept as that commit, and its folder is left as it was, in {attempt.Worktree}. Nothing is recorded as its result: it can be taken up again once the budget is raised.");
    }

    /// <summary>How long after a save that failed the same result is given again: further apart each time, then at the last of these for as long as it takes.</summary>
    internal static readonly IReadOnlyList<TimeSpan> SaveAgainAfter = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];

    /// <summary>
    /// Records what a step came to and that the step is done, as one saved change (<see cref="Finish"/>): a step marked
    /// done whose result was never kept would leave its task waiting for good, with nothing noted to do for it. When
    /// the change can't be saved (a file another program holds open for a moment, a disk that's full), the result is
    /// in hand and is given again until it's kept: the step counts as under way meanwhile. It ends when the change is
    /// saved, when the run refuses it, or when the run is closed (the step is then still noted, and carried out afresh
    /// when LlamaTree next starts).
    /// </summary>
    /// <summary>How many times a save fails in a row before the person is told.</summary>
    internal const int TellAfter = 2;

    private async Task FinishAsync(EngineeringOperation op, EngineeringCommand? outcome)
    {
        var finish = new Finish(op.OperationId, outcome);
        var told = false;
        for (var again = 0; ; again++)
        {
            var answer = await Send(finish);
            if (answer.Code != "not_saved") break;
            // A moment's trouble isn't worth a word; trouble that lasts is, since nothing else will say why the run stands still.
            if (again >= TellAfter && trouble != null)
            {
                told = true;
                trouble("LlamaTree can't save this run, so it can't go on: " + answer.Message + " It keeps trying; nothing is lost while LlamaTree stays open.");
            }
            await Task.Delay(SaveAgainAfter[Math.Min(again, SaveAgainAfter.Count - 1)]);
        }
        if (told) trouble!(null);
    }

    /// <summary>How often the command a session was started with is read before it is taken as not known, and how long between.</summary>
    private const int Looks = 3;
    internal TimeSpan LookAgainAfter { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>What <paramref name="session"/>'s process was started with, looked at again a few times when it can't be read (the window is busy); null when it still can't.</summary>
    private async Task<SessionStart?> StartOfAsync(string session)
    {
        SessionStart? ran = null;
        for (var look = 0; look < Looks && (ran = sessions.StartOf(session)) == null; look++)
            if (look + 1 < Looks) await Task.Delay(LookAgainAfter);
        return ran;
    }

    /// <summary>
    /// A hand-in as it is sent to the run: where the go's guard is counted, with what its session's process was
    /// started with, read again now (<see cref="StartedWithout.HandIn"/>), as one change with the hand-in
    /// (<see cref="HandedIn"/>). The session that calls is the one handing in, so what is read is of the process that
    /// hands in: a session the person started again with another command in the window since its guard was seen
    /// doesn't hand in under the guard of the process before it. One change, so that a guard seen to be lost is never
    /// left unkept beside a hand-in that was kept: when it can't be saved the hand-in is refused (not_saved), and the
    /// worker sends it again. A start without the guard that was seen as it happened and couldn't be kept yet
    /// (<see cref="StartedAsync"/>) goes with the hand-in in the same way, in place of what is read now.
    /// </summary>
    private async Task<EngineeringCommand> AsSeenAsync(SubmitResult hand)
    {
        var run = coordinator.Run;
        if (run.Attempt(hand.AttemptId) is not { Launch.Asked: not null } a || a.WorkerId != hand.WorkerId || a.HandoffId != hand.HandoffId || !AttemptStatus.Active(a.Status)) return hand;
        if (unkept.TryGetValue(a.AttemptId, out var lost)) return new HandedIn(hand, lost);
        if (!a.Launch.Seen || run.SessionOf(a) is not { } session) return hand;
        var now = await StartOfAsync(session);
        // Started without it meanwhile, and seen as it started: that, which is for good, and not what the process is now.
        return new HandedIn(hand, unkept.TryGetValue(a.AttemptId, out lost) ? lost : new StartedWithout(a.AttemptId, now?.Command, now?.Stamp, HandIn: true));
    }

    /// <summary>Starts of a session without the guard its go counts on, seen as they happened and not yet kept by the run: by attempt.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, StartedWithout> unkept = new(StringComparer.Ordinal);

    /// <summary>
    /// LlamaTree has started a process of <paramref name="session"/> (<see cref="EngineeringCoordinator.Started"/>):
    /// every process of a session is started by LlamaTree itself, the first and each one after the person starts the
    /// session again, so each is seen here as it starts and none has to be looked for. Where the go the session has
    /// under way counts on a guard and this process wasn't started with it, the run is told now
    /// (<see cref="StartedWithout.Restart"/>): the session has run without its guard, and a later start with it, before
    /// it hands in, doesn't give the guard back. Given again until it is kept, as a step's result is
    /// (<see cref="FinishAsync"/>); and a hand-in that comes before it is kept carries it (<see cref="AsSeenAsync"/>).
    /// A start with the guard says nothing here: the launch is looked at where it is credited, and again at the hand-in.
    /// </summary>
    internal async Task StartedAsync(string session, SessionStart start)
    {
        if (coordinator.Run.ActiveIn(session) is not { Launch: { Asked: { } asked } launch } a || LaunchRecord.Carries(start.Command, asked, launch.Command)) return;
        var seen = new StartedWithout(a.AttemptId, start.Command, start.Stamp, Restart: true);
        unkept[a.AttemptId] = seen;
        lock (gate) running++;
        try
        {
            for (var again = 0; ; again++)
            {
                var answer = await Send(seen);
                // A run that is held takes nothing until it is recovered: the hand-in, which it then takes, carries this.
                if (answer.Code == EngineeringCoordinator.Quarantined) return;
                if (answer.Code != "not_saved") break;
                await Task.Delay(SaveAgainAfter[Math.Min(again, SaveAgainAfter.Count - 1)]);
            }
            unkept.TryRemove(new KeyValuePair<string, StartedWithout>(a.AttemptId, seen));
        }
        finally { lock (gate) running--; }
    }

    private async Task LaunchAsync(EngineeringRun run, EngineeringOperation op, EngineeringTask task, EngineeringAttempt attempt)
    {
        Task GiveUp(string why) => FinishAsync(op, new Fail(attempt.AttemptId, why));
        if (attempt.Status != AttemptStatus.Reserved || run.Worker(attempt.WorkerId) is not { } worker || run.Role(worker.RoleId) is not { } role)
        {
            await Send(new OperationDone(op.OperationId));
            return;
        }
        // The person's examples are applied to the commit the run started from before any work is handed out.
        await EnsureExamples(coordinator.Run);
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
        if (!TaskKind.Reads(task.Kind) && run.Limits.KeepSessions && await ContinueAsync(run, op, task, attempt, worker, start)) return;

        // Which of the run's AIs fills the role for this go, by what the role needs (ProviderChoice). A reviewer's session
        // is started so that it can't change files, where one of them has a way LlamaTree has seen work for its command:
        // the role's own, or else another, which is kept as a fallback. Where none has, the review is still made, by a
        // session told to change nothing, with the guard kept as missing: its folder is compared afterwards as ever.
        if (ProviderChoice.Pick(run, role, TaskKind.Reads(task.Kind), Available ?? (_ => true)) is not { } pick)
        {
            await GiveUp($"None of the AIs chosen for this run can be started here now ({string.Join(", ", run.Roles.Select(r => r.Command).Distinct())}), so there is nobody to give it to.");
            return;
        }
        // What the brief says of the guard is what was asked for; what the run keeps is that it isn't had until the launch has been seen.
        var (command, guard) = (pick.Launch, pick.Record.Given);
        var launch = ProviderChoice.BeforeLaunch(pick.Record);
        string folder;
        // One at a time in a repository: Git reads the other worktrees' entries while it adds one, and an entry
        // another "git worktree add" has only half written makes it give up ("failed to read .../commondir").
        var turn = Provisioning.GetOrAdd(run.RepoIdentity, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync();
        try { folder = await workspaces.ProvisionAsync(run.RepoIdentity, run.RunId, attempt.AttemptId, start); }
        catch (InvalidOperationException ex) { await GiveUp("Its worktree couldn't be made: " + ex.Message); return; }
        finally { turn.Release(); }
        if (!(await Send(new Provisioned(attempt.AttemptId, folder, start, launch.Asked != null ? null : guard, launch))).Ok)
        {
            await Send(new OperationDone(op.OperationId));   // stopped or taken back meanwhile: the folder stays, nothing starts in it
            return;
        }
        try
        {
            var started = await sessions.StartAsync(run.LeadSessionId, $"{role.Title}: {task.Title}", command, EngineeringPrompts.Brief(run, task, attempt, guard), folder,
                new SessionWork(run.RunId, attempt.AttemptId), async session =>
                {
                    // Saved as this attempt's before it exists. Refused (the run was stopped meanwhile), it isn't started.
                    var bound = await Send(new OperationDone(op.OperationId, session));
                    if (!bound.Ok) throw new ControlException(bound.Message ?? "The run no longer wants this session.");
                });
            // What the launch actually gave: the guard is had only when the command the session was started with is
            // read and carries what was asked. Read again a few times when it can't be (the window is busy); still not
            // read, it isn't known to have been given, and that is not given.
            if (launch.Asked != null)
            {
                var ran = await StartOfAsync(started);
                await Send(new StartedWithout(attempt.AttemptId, ran?.Command, ran?.Stamp));
            }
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
        // The same session as before: what it was started with is what this go has too.
        if (!(await Send(new Provisioned(attempt.AttemptId, folder, start, Launch: before.Launch))).Ok || !(await Send(new OperationDone(op.OperationId, session))).Ok)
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

    /// <summary>Whether a command's AI can be started here now (the app: whether it is installed). Null: every one is taken to be.</summary>
    public Func<string, bool>? Available { get; set; }

    /// <summary>For a test to hold a hand-in at the moment before its folder is read (inside the worker's call), and let it go when it chooses.</summary>
    internal Func<EngineeringAttempt, Task>? BeforeFreeze { get; set; }

    /// <summary>For a test to hold a hand-in once its folder is frozen and the commit kept, before the run is told of it.</summary>
    internal Func<EngineeringAttempt, string, Task>? BeforeFrozenKept { get; set; }

    /// <summary>Whose turn it is to freeze a hand-in, for each attempt, whichever dispatcher asks: one folder is never read by two at once.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Freezing = new(StringComparer.Ordinal);

    /// <summary>
    /// A worker's first call to hand in, taken here so that what it hands in is bound inside that call: for work
    /// that changes files, the folder is read once into a commit, that commit is kept under the run's ref for the
    /// attempt and noted on it (<see cref="Prepared"/>), and only then is the hand-in itself noted
    /// (<paramref name="hand"/>), all before the call is answered. So what is frozen for the hand-in is the folder as
    /// it was read during the call that made it, and never as it became afterwards. Anything that isn't a first
    /// hand-in of the caller's own work at files (a review, a call sent again, someone else's attempt) goes to the run
    /// as it is, which answers or refuses it by its own rules, and nothing is read for it.
    /// </summary>
    /// <remarks>
    /// One folder is read by one call at a time, and the hand-in is noted before the next may read: a second call
    /// made at the same moment finds the first's hand-in standing and reads nothing. A commit kept by an earlier call
    /// that came to nothing is replaced by this one's. When the folder can't be read or the commit can't be kept,
    /// the hand-in is noted with nothing read for it and the attempt then fails saying so, and its session ends:
    /// nothing certain can be handed in from it, and the same call sent again is told the same.
    /// </remarks>
    public async Task<EngineeringResult> HandInAsync(SubmitResult hand)
    {
        bool First(EngineeringRun r, out EngineeringAttempt attempt)
        {
            attempt = r.Attempt(hand.AttemptId)!;
            return r.Phase != RunPhase.Cancelled && attempt is { Worktree: not null, StartCommit: not null } && attempt.WorkerId == hand.WorkerId && attempt.HandoffId == hand.HandoffId && attempt.TaskId == hand.TaskId
                && attempt.Status is AttemptStatus.Reserved or AttemptStatus.Running or AttemptStatus.Blocked
                && r.TaskOf(attempt.TaskId) is { Kind: TaskKind.Implementation or TaskKind.Fix } task && task.CurrentAttemptId == attempt.AttemptId
                && !string.IsNullOrWhiteSpace(hand.Summary) && r.Receipt(EngineeringScheduler.Actor(hand), hand.RequestId) == null;
        }
        var run = coordinator.Run;
        if (!First(run, out _)) return await Send(await AsSeenAsync(hand));
        var turn = Freezing.GetOrAdd(run.RepoIdentity + "\n" + run.RunId + "\n" + hand.AttemptId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync();
        try
        {
            if (!First(coordinator.Run, out var attempt)) return await Send(hand);   // handed in meanwhile, by a call made at the same moment
            async Task<EngineeringResult> Refuse(string why)
            {
                if (coordinator.Run.SessionOf(attempt) is { } session) sessions.Stop(run.LeadSessionId, session);   // nothing more is written to what's kept to be looked at
                var noted = await Send(hand);
                if (noted.Ok) await Send(new Fail(attempt.AttemptId, why));
                return noted;   // whoever answers the call reads from the run that the attempt failed, and why
            }
            if (BeforeFreeze is { } hold) await hold(attempt);
            if (await changes.SnapshotAsync(attempt.Worktree!) is not { } read)
                return await Refuse($"What's in {attempt.Worktree} couldn't be read, so nothing was frozen and nothing is recorded as this task's result. The folder is left as it is.");
            // Kept first: a result that is then refused is still worth looking at. Whatever an earlier call that came to nothing left is replaced.
            var had = await CandidateBuilder.RetainedAsync(run.RepoIdentity, run.RunId, attempt.AttemptId);
            if (had != read && await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, attempt.AttemptId, read, had) is { } notKept)
                return await Refuse($"The folder was read as commit {read}, and that couldn't be kept for the run, so nothing was frozen and nothing is recorded as this task's result. {notKept} The folder is left as it is in {attempt.Worktree}.");
            if (await CandidateBuilder.TreeOfAsync(run.RepoIdentity, read) is not { } tree)
                return await Refuse($"What was read of this folder (commit {read}) couldn't be read back, so nothing is recorded as this task's result. The work is kept in {attempt.Worktree}.");
            var bound = await Send(new Prepared(attempt.AttemptId, read, tree));
            return bound.Ok ? await Send(hand) : bound;
        }
        finally { turn.Release(); }
    }

    /// <summary>
    /// What a worker produced, once it has handed in. A reviewer's session is stopped first and its folder compared
    /// with what it was given (<see cref="ReviewedAsync"/>). The folder of someone who writes was read inside its own
    /// call to hand in (<see cref="HandInAsync"/>), into a commit kept under the run's ref for the attempt: that
    /// commit, and no other, is checked here (it builds on what the task started from, and changes only what the task
    /// may) and frozen. It is not yet the result: the worker is told which commit and tree it is, and confirms them
    /// (<see cref="ConfirmResult"/>), so its session stays until then. Gives the command that notes what was frozen,
    /// or fails the attempt with why not; null when there's nothing of this attempt's to do.
    /// </summary>
    /// <remarks>
    /// The folder is never read here. A first go at this step may have been cut short (LlamaTree closed, or the note
    /// of it couldn't be saved): the commit read in the call is still kept and noted, and is frozen now. A hand-in
    /// that has no such commit noted (made by an earlier LlamaTree, which read the folder later), or for which the run
    /// no longer keeps it, is not certain: nothing is frozen from the folder as it has become since. It is put back as
    /// not handed in and its worker told to hand in again (<see cref="HandInAgain"/>); with its session gone, the
    /// task is held for the person.
    /// </remarks>
    private async Task<EngineeringCommand?> CaptureAsync(EngineeringRun run, EngineeringTask task, EngineeringAttempt attempt)
    {
        if (attempt.Status != AttemptStatus.Submitted || task.CurrentAttemptId != attempt.AttemptId) return null;
        void End() { if (run.SessionOf(attempt) is { } session) sessions.Stop(run.LeadSessionId, session); }
        EngineeringCommand Refuse(string why)
        {
            End();   // nothing more is written to what's kept to be looked at
            return new Fail(attempt.AttemptId, why);
        }
        if (TaskKind.Reads(task.Kind))
        {
            End();
            return await ReviewedAsync(run, attempt);
        }
        if (attempt.Worktree == null || attempt.StartCommit == null) return Refuse("LlamaTree has no record of the folder this was worked on in.");
        var turn = Freezing.GetOrAdd(run.RepoIdentity + "\n" + run.RunId + "\n" + attempt.AttemptId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync();
        try
        {
            // As the attempt is now: the call that handed it in may have failed it since this step was taken up.
            if (coordinator.Run.Attempt(attempt.AttemptId) is not { Status: AttemptStatus.Submitted, Worktree: not null, StartCommit: not null } now) return null;
            attempt = now;
            var output = await CandidateBuilder.RetainedAsync(run.RepoIdentity, run.RunId, attempt.AttemptId);
            if (attempt.PreparedCommit == null || output != attempt.PreparedCommit)
            {
                var why = "LlamaTree can't be certain what this folder held at the call that handed it in ("
                    + (attempt.PreparedCommit == null ? "the folder wasn't read inside that call" : $"it was read as commit {attempt.PreparedCommit}, and the run {(output == null ? "keeps no commit" : "keeps " + output)} for it")
                    + "), so nothing was frozen and nothing is recorded as this task's result. The folder isn't read now in its place: it may have changed since.";
                return run.SessionOf(attempt) is { } session && sessions.Running(session)
                    ? new HandInAgain(attempt.AttemptId, why + " Its worker is asked to hand in again.")
                    : new Interrupt(attempt.AttemptId, why + $" Its session is gone, so nobody can hand it in again: what it did is in {attempt.Worktree}.");
            }
            if (await CandidateBuilder.TreeOfAsync(run.RepoIdentity, output) is not { } tree)
                return Refuse($"What was frozen for this hand-in (commit {output}) couldn't be read back, so nothing is recorded as this task's result. The work is kept in {attempt.Worktree}.");
            if (await CandidateBuilder.CheckOutputAsync(run.RepoIdentity, attempt.StartCommit, output, task.WriteScopes) is { } refused)
                return Refuse(refused + $" The work is kept in {attempt.Worktree}.");
            if (BeforeFrozenKept is { } kept) await kept(attempt, output);
            // Which files it changes, by name: shown to the worker with the token, wherever it is shown that.
            var differ = await GitService.RunAsync(run.RepoIdentity, ["diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--name-only", "-z", attempt.StartCommit, output, "--"], maxOutputBytes: 1 << 20);
            var names = differ is { Ok: true, Truncated: false } ? differ.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries) : null;
            return new Freeze(attempt.AttemptId, output, tree, names?.Take(Panels.EngineeringTools.MaxNamed).ToList(), names?.Length);
        }
        finally { turn.Release(); }
    }

    /// <summary>
    /// A review counts only if the folder it was made in is still exactly what it was given to review. That holds for
    /// any agent, with or without a way of starting it so it can't write: its session is stopped by now, and its folder
    /// is compared with the commit it started at. One that changed anything is refused, with what it changed kept to
    /// look at; files Git is told to ignore (what a build leaves) don't count.
    /// </summary>
    private async Task<EngineeringCommand> ReviewedAsync(EngineeringRun run, EngineeringAttempt attempt)
    {
        if (attempt.Worktree == null || attempt.StartCommit == null) return new Capture(attempt.AttemptId, null);   // it was given no folder of its own
        if (await changes.SnapshotAsync(attempt.Worktree) is not { } now)
            return new Fail(attempt.AttemptId, $"LlamaTree couldn't confirm the reviewer left {attempt.Worktree} as it was given, so its review isn't counted. Give it out again.");
        var trees = await GitService.RunAsync(run.RepoIdentity, ["rev-parse", "-q", now + "^{tree}", attempt.StartCommit + "^{tree}"]);
        if (trees.Ok && trees.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var a, var b] && a == b)
            return new Capture(attempt.AttemptId, null, Unchanged: true);
        await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, attempt.AttemptId, now);   // kept to look at; the folder stays too
        var files = await GitService.RunAsync(run.RepoIdentity, ["diff", "--name-only", "-z", attempt.StartCommit, now], maxOutputBytes: 1 << 20);
        var names = files.Ok ? files.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
        return new Fail(attempt.AttemptId, "The reviewer changed what it was reviewing"
            + (names.Length > 0 ? $" ({string.Join(", ", names.Take(5))}{(names.Length > 5 ? $", and {names.Length - 5} more" : "")})" : "")
            + $", so its review isn't counted: what it read may not be the candidate. Its folder is kept in {attempt.Worktree}. Give the review out again.");
    }

    private async Task<EngineeringCommand?> IntegrateAsync(EngineeringRun run, EngineeringAttempt attempt)
    {
        if (attempt.Status != AttemptStatus.Running) return null;
        // A first go at this step may have got as far as keeping the candidate (LlamaTree closed, or its record couldn't be saved): that's the one.
        if (await CandidateBuilder.RetainedAsync(run.RepoIdentity, run.RunId, attempt.AttemptId) is { } kept) return new Capture(attempt.AttemptId, kept, OutputTree: await CandidateBuilder.TreeOfAsync(run.RepoIdentity, kept));
        var candidate = await CandidateBuilder.CombineAsync(run.RepoIdentity, attempt.InputCommits);
        if (candidate.Status != CombineStatus.Clean) return new Fail(attempt.AttemptId, Why(candidate, "The pieces"));
        if (await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, attempt.AttemptId, candidate.Commit!) is { } notKept) return new Fail(attempt.AttemptId, notKept);
        return new Capture(attempt.AttemptId, candidate.Commit, OutputTree: candidate.Tree);
    }

    private async Task<EngineeringCommand?> VerifyAsync(EngineeringRun run, EngineeringAttempt attempt)
    {
        if (attempt.Status != AttemptStatus.Running || attempt.InputCommits.Count != 1) return null;
        using var stop = new CancellationTokenSource();
        lock (gate) checking[attempt.AttemptId] = stop;
        try
        {
            if (!Wanted(coordinator.Run, attempt.AttemptId)) return null;   // over between being noted and being carried out
            // The candidate's checks are held against the same checks on the starting commit, so those come first:
            // tried while the writers worked, and waited for here until they are in the run, however early the work
            // came in. What they are held against is read only now, after the wait.
            await EnsureBaseline(coordinator.Run, attempt.AttemptId).WaitAsync(stop.Token);
            // What was under way may have been for the plan as it was before: then once more, for the plan as it is.
            if (!Usable(coordinator.Run)) await EnsureBaseline(coordinator.Run, attempt.AttemptId + "/again").WaitAsync(stop.Token);
            var now = coordinator.Run;
            if (!Wanted(now, attempt.AttemptId)) return null;
            string? trouble;
            lock (gate) trouble = baselineTrouble;
            var tried = Usable(now) ? now.Preflight : null;
            var scopes = Scopes(now);
            var evidence = new List<EngineeringEvidence>();
            // Each go made for this is noted with what it was for: the candidate's own, the comparison inside it, a copy with a file broken.
            using var asked = CheckRunner.Begin(CheckPurpose.Candidate);
            foreach (var profile in now.Checks)
            {
                var before = tried?.Checks.FirstOrDefault(p => p.ProfileId == profile.Id && p.ProfileVersion == profile.Version)
                    ?? now.Preflight?.Checks.FirstOrDefault(p => p.ProfileId == profile.Id && p.ProfileVersion == profile.Version && p.Unavailable != null);
                // Once one set has failed on this commit, with its output kept, the copies with a file broken aren't made for the sets after it: they couldn't change what the checks come to.
                var e = await verifier.CandidateAsync(now, profile, attempt.InputCommits[0], before, before == null ? trouble ?? "the checks weren't tried there" : null, scopes, stop.Token,
                    decided: evidence.FirstOrDefault(d => Verifier.Decides(d, attempt.InputCommits[0])));
                e.BaselineId = before == null ? null : now.Preflight?.Id;
                evidence.Add(e);
            }
            // The person's examples, applied to this very candidate in a copy of its own: what the checks are held to besides.
            var applied = await AppliedAsync(attempt.InputCommits[0], stop.Token);
            var application = now.ApplicationChecks == null ? null : await now.ApplicationChecks.CandidateAsync(now, attempt, evidence, stop.Token);
            return new RecordChecks(attempt.AttemptId, evidence, asked.Goes, applied, application);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return null;   // stopped because nobody waits for it: there's nothing to record
        }
        finally
        {
            lock (gate) checking.Remove(attempt.AttemptId);
        }
    }

    private static string Why(Candidate c, string what) => c.Status == CombineStatus.Conflict
        ? $"{what} can't be put together as they are: they change the same lines in {string.Join(", ", c.Conflicts.Take(10))}. Both sides are kept ({c.Ours?[..10]} and {c.Theirs?[..10]})."
        : $"{what} couldn't be combined: {c.Error}";
}
