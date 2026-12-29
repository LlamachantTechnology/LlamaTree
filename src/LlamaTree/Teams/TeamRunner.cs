using LlamaTree.Relay;

namespace LlamaTree.Teams;

/// <summary>
/// Runs a team's workflow and keeps its place. The lead's agent gives the task (team_run) and hands in its own parts;
/// this decides which step comes next (repeats, skipped steps and pauses included), starts each collaborator with its
/// own agent when its turn comes, gives it the changes as a snapshot and what came before, waits for the answers and
/// keeps them (see <see cref="TeamStore"/>). Collaborators are sessions the lead started, through
/// <see cref="SessionControl"/>, so the same limits, permissions, pause and log apply, and the lead can look at or stop
/// them like any helper. One step runs at a time for a team. A failed participant stops its step where it is; retrying
/// runs only what hasn't finished. Thread safe.
/// </summary>
internal sealed class TeamRunner
{
    private readonly TeamStore store;
    private readonly SessionControl control;
    private readonly ITeamChanges changes;
    private readonly string? notes;
    private readonly Lock gate = new();
    private readonly Dictionary<string, (Task Task, CancellationTokenSource Cancel)> running = [];
    /// <summary>The leads whose work is to be looked at again as soon as the run under way ends.</summary>
    private readonly HashSet<string> again = [];

    /// <summary>The collaborators asked now, by hand-off: each gets its answer when it hands one in with team_answer.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<(string Answer, string? Verdict, bool Question)>> handedIn = new();

    /// <summary>The collaborators that handed in a question in place of an answer, by lead and member: each carries on when the lead gives the person's answer (team_reply).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<string>> replies = new();

    /// <summary>The leads waiting in team_wait now, and those that have read where their workflow stands since it last stopped.</summary>
    private readonly Dictionary<string, int> waiting = [];
    private readonly HashSet<string> collected = [];

    /// <summary>
    /// How long after the collaborators stop their lead is told so, when it wasn't waiting and hasn't asked since: a lead
    /// that ended its turn (to tell the person a collaborator needs an answer, say) would otherwise never learn the
    /// results came in. Zero: never.
    /// </summary>
    public TimeSpan TellLeadAfter { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a lead must have been idle, at a part of its own it hasn't handed in, before it's reminded to: one that
    /// gives its report and stops would otherwise leave the workflow unfinished for good. Zero: never.
    /// </summary>
    public TimeSpan RemindLeadAfter { get; set; } = TimeSpan.FromMinutes(1);

    /// <param name="notes">The folder what's handed in is kept under, in full, a folder for each lead; null to keep no files (tests).</param>
    public TeamRunner(TeamStore store, SessionControl control, ITeamChanges changes, string? notes = null)
    {
        this.store = store;
        this.control = control;
        this.changes = changes;
        this.notes = notes;
    }

    public TeamStore Store => store;

    /// <summary>How long a collaborator may take over one step before it counts as failed (it can be retried); null: as its workflow says.</summary>
    public TimeSpan? MemberTimeout { get; set; }

    /// <summary>
    /// How long one permission prompt of a collaborator may go unanswered before its step counts as failed. The time
    /// at a prompt isn't counted against <see cref="MemberTimeout"/>: the collaborator isn't working then.
    /// </summary>
    public TimeSpan PromptWait { get; set; } = TimeSpan.FromHours(4);

    /// <summary>How long to keep looking for a finished collaborator's answer in its conversation, which is saved a moment after it stops.</summary>
    public TimeSpan ReplyWait { get; set; } = TimeSpan.FromSeconds(40);

    public TimeSpan ReplyPoll { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How long a collaborator must stay idle, saying nothing more, before what it last said counts as its answer.</summary>
    public TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(12);

    /// <summary>How long a collaborator may sit idle without having taken its hand-off (at a question of its own as it starts) before its step fails.</summary>
    public TimeSpan StartWait { get; set; } = TimeSpan.FromMinutes(10);

    // ---------------------------------------------------------------- making and removing teams

    /// <summary>
    /// Keeps a new team (in place of any its session had), and notes where its first task's changes are measured from:
    /// <paramref name="fromLastCommit"/> for a workflow started on a session already at work, so what it has done and not
    /// committed counts; else the folder as it is now.
    /// </summary>
    public async Task CreateAsync(Team team, string directory, bool fromLastCommit = false)
    {
        Stop(team.Lead);
        store.Add(team);
        var baseline = (fromLastCommit ? await changes.HeadAsync(directory) : null) ?? await changes.SnapshotAsync(directory);
        if (baseline != null) store.Update(team.Lead, t => { t.Baseline ??= baseline; });
    }

    /// <summary>Ends a session's workflow: what's under way is abandoned, and its collaborators' sessions stay as ordinary ones.</summary>
    public bool Remove(string lead)
    {
        Stop(lead);
        var removed = store.Remove(lead);
        if (removed) ClearNotes(lead);
        return removed;
    }

    private void Stop(string lead)
    {
        CancellationTokenSource? cancel;
        lock (gate) cancel = running.TryGetValue(lead, out var r) ? r.Cancel : null;
        try { cancel?.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>The sessions that still exist: a removed lead's team goes (its step is abandoned), a removed collaborator is started afresh when next asked.</summary>
    public void Keep(IReadOnlyCollection<string> sessions)
    {
        List<(string Lead, CancellationTokenSource Cancel)> gone;
        lock (gate) gone = running.Where(r => !sessions.Contains(r.Key)).Select(r => (r.Key, r.Value.Cancel)).ToList();
        foreach (var (_, c) in gone)
            try { c.Cancel(); } catch (ObjectDisposedException) { }
        foreach (var lead in store.All().Select(t => t.Lead).Where(l => !sessions.Contains(l))) ClearNotes(lead);
        store.Keep(sessions);
    }

    public bool IsLead(string session) => store.IsLead(session);

    private bool Busy(string lead)
    {
        lock (gate) return running.ContainsKey(lead);
    }

    // ---------------------------------------------------------------- what's handed in, kept in files

    private string? NotesFolder(string lead) => notes == null ? null : Path.Combine(notes, lead);

    /// <summary>Keeps <paramref name="text"/> in full for the team to read; the file, or null when nothing is kept.</summary>
    private string? Keep(string lead, string name, string text)
    {
        if (NotesFolder(lead) is not { } folder) return null;
        try
        {
            Platform.PrivateFiles.CreateDirectory(folder);
            var file = Path.Combine(folder, name + ".md");
            File.WriteAllText(file, text);
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private void ClearNotes(string lead)
    {
        if (NotesFolder(lead) is not { } folder) return;
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string FileName(Team t, TeamStep s, TeamMember m) =>
        $"{t.Count + 1:000}-{Slug(s.Name)}{(s.Pass > 1 ? "-" + s.Pass : "")}-{Slug(m.Name)}";

    // ---------------------------------------------------------------- the lead's tools

    // ---------------------------------------------------------------- the changes a team is given

    /// <summary>
    /// The lead's folder as it is now, for the team to read: everything, or with <paramref name="scope"/> (the team's as
    /// it stands, unless one is given) only the team's own files on top of where the task began.
    /// </summary>
    private async Task<string?> SnapshotAsync(string lead, string folder, TeamScope? scope = null)
    {
        var given = scope != null;
        scope ??= store.Read(lead, TeamScope.Of);
        var whole = await changes.SnapshotAsync(folder);
        if (scope == null || whole == null) return whole;
        var from = scope.Baseline ?? await changes.HeadAsync(folder) ?? TeamSnapshots.EmptyTree;
        if (await changes.ChangedAsync(folder, from, whole) is not { } changed) return null;
        var (mine, others, missing) = scope.Split(changed, folder);
        if (!given)
            store.Update(lead, t =>
            {
                t.Baseline ??= from;
                (t.Reviewed, t.Others, t.Missing) = (mine, others, missing);
            });
        return await changes.OnlyAsync(folder, from, whole, mine);
    }

    /// <summary>Notes the files someone in the team says it changed (<paramref name="files"/>) and those to take out again. Inside <see cref="TeamStore.Update"/>.</summary>
    private static void Note(Team t, IReadOnlyList<string>? files, IReadOnlyList<string>? leaveOut = null)
    {
        if (!t.OwnChanges) return;
        static void Move(IReadOnlyList<string>? names, List<string> into, List<string> outOf)
        {
            foreach (var name in (names ?? []).Select(Text).OfType<string>().Where(n => n.Length <= TeamScope.MaxName && !n.Any(char.IsControl)))
            {
                outOf.Remove(name);
                if (!into.Contains(name) && into.Count < TeamScope.MaxFiles) into.Add(name);
            }
        }
        Move(files, t.Files, t.LeftOut);
        Move(leaveOut, t.LeftOut, t.Files);
    }

    /// <summary>
    /// Whether what the lead hands in must say which files it changed (an empty list will do): the reviewers would
    /// otherwise be given nothing, and nobody would know why.
    /// </summary>
    private static bool NeedsFiles(Team t, bool begins, bool notes)
    {
        if (!t.OwnChanges) return false;
        static WorkflowPart? Lead(WorkflowStep? s) => s?.Parts.FirstOrDefault(p => p.Role == "lead");
        if (begins)
        {
            var first = t.Workflow.Steps.FirstOrDefault();
            // With notes, its work is done already; without, it's needed only when collaborators read the changes first.
            return notes ? Lead(first)?.Access != WorkflowPart.Read : Lead(first) == null && first?.Parts.Any(p => p.Changes) == true;
        }
        return notes && t.Step is { LeadPart: true, LeadDone: false, State: TeamStep.Running } && t.Phase is Team.Running or Team.LeadTurn && Lead(t.Current)?.Access != WorkflowPart.Read;
    }

    /// <summary>What the lead reads: where the workflow stands, with what has come in since it last looked.</summary>
    /// <param name="scope">It has just said which files are its own: it's told what that makes of the review.</param>
    private string Told(string lead, bool everything = false, bool scope = false)
    {
        string? part = null;
        List<string> atQuestion = [];
        var told = store.Update(lead, t =>
        {
            var text = everything ? TeamPrompts.Status(t) : TeamPrompts.Where(t);
            if ((everything || scope || t.Phase is Team.LeadTurn or Team.Finished) && TeamPrompts.Scope(t) is { } own) text = own + "\n\n" + text;
            t.Shown = t.Count;
            if (t.Phase == Team.LeadTurn) part = t.Step?.Id;
            atQuestion = t.Collaborators.Where(m => m.State is TeamMember.Asking or TeamMember.Blocked).Select(m => m.Id).ToList();
            return text;
        }) ?? throw NoTeam();
        if (part != null) _ = RemindLeadAsync(lead, part);   // it knows it has a part to hand in: see that it does
        // What it reads here says which collaborators are at a question: it has then been told of those.
        lock (gate)
            foreach (var id in atQuestion)
                if (askingNow.TryGetValue(lead + "/" + id, out var at)) askingRead.Add(at);
        return told;
    }

    /// <summary>team_status: the team, its steps, the place it has reached and what each has done.</summary>
    public string Status(string lead)
    {
        var text = Told(lead, everything: true);
        lock (gate) if (!running.ContainsKey(lead)) collected.Add(lead);
        return text;
    }

    /// <summary>
    /// team_run: gives the workflow its task (<paramref name="task"/>), or hands in the lead's own part of the step it
    /// is at (<paramref name="notes"/>: what it did or found; <paramref name="verdict"/> when its part gives one;
    /// <paramref name="assignments"/>: a piece of their own for collaborators of the step to come), or the person's
    /// decision at a pause. The workflow then carries on by itself as far as it can. Returns where it stands.
    /// </summary>
    /// <param name="files">For a team whose reviewers are given only its own changes: the files the lead changed.</param>
    /// <param name="leaveOut">Files to take out of the review again.</param>
    public async Task<string> RunAsync(string lead, string? task, string? notes, IReadOnlyList<(string To, string Work)>? assignments = null, string? verdict = null,
        IReadOnlyList<string>? files = null, IReadOnlyList<string>? leaveOut = null)
    {
        var folder = Folder(lead);
        if (!store.IsLead(lead)) throw NoTeam();
        task = Text(task);
        notes = Text(notes);
        // A long task is kept whole in a file, since a hand-off carries only so much of it.
        var taskFile = task is { Length: > TeamPrompts.MaxTask } ? Keep(lead, "000-task", task) : null;

        // A run that has brought the workflow to a pause, its end or a failure is only ending: the lead, told so, may
        // act before it has quite gone, and isn't to be told that collaborators are still at work.
        Task? ending;
        lock (gate) ending = running.TryGetValue(lead, out var r) ? r.Item1 : null;
        if (ending != null && store.Read(lead, t => t.Phase is Team.Paused or Team.Finished or Team.Failed && t.Question?.State != TeamStep.Running))
            try { await ending.WaitAsync(TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }

        store.Update(lead, t =>
        {
            var begins = task != null && (t.Phase is Team.Idle or Team.Finished || t.Task == null || !Same(task, t.Task));
            if (Busy(lead) && (begins || t.Question?.State == TeamStep.Running || t.Step is not { LeadPart: true, LeadDone: false }))
                throw new ControlException("Collaborators are still at work: call team_wait for their results first.");
            if (files == null && NeedsFiles(t, begins, notes != null))
                throw new ControlException("The person chose that this workflow reviews only this session's own changes, so say which files those are: call team_run again, the same way, with files " +
                                           "(every file you created, changed, renamed or deleted for this task; [] if there are none). Nothing was handed in yet.");
            if (begins)
            {
                // A new task's changes are measured from where the last one's hand-offs left the folder.
                (t.Task, t.TaskFile, t.At, t.Phase, t.Verdict, t.Step) = (task, taskFile, 0, Team.Running, null, null);
                t.Baseline = t.LastSnapshot ?? t.Baseline;
                foreach (var names in new[] { t.Files, t.LeftOut, t.Reviewed, t.Others, t.Missing }) names.Clear();
                t.Passes.Clear();
                t.Log.Clear();
                t.Notes.Clear();
                t.Pieces.Clear();
                t.Shown = t.Count;
                Note(t, files, leaveOut);
                Advance(t);   // to the first step: the notes given with the task are the lead's part of it, when it has one
                if (notes == null) return 0;
            }
            else Note(t, files, leaveOut);
            switch (t.Phase)
            {
                case Team.Idle or Team.Finished:
                    throw new ControlException("Give the task (task): the team isn't on one.");
                case Team.Failed:
                    throw new ControlException("The last step stopped because someone failed: retry with team_retry, or give a new task.");
                case Team.Paused:
                {
                    if (notes == null) throw new ControlException("This is a pause for the person: once they've decided, call team_run with notes (what they decided).");
                    var s = t.Step!;
                    s.State = TeamStep.Finished;
                    Log(t, s, t.LeadMember, "The person's decision: " + notes, null, null);
                    (t.At, t.Phase) = (t.At + 1, Team.Running);
                    break;
                }
                default:
                {
                    if (t.Step is not { LeadPart: true, LeadDone: false, State: TeamStep.Running } s)
                    {
                        if (begins)
                        {
                            // The task's first step is the collaborators': the notes go to them, as what came before.
                            Log(t, new TeamStep { Id = "notes", Name = "The lead's notes" }, t.LeadMember, notes, null, null);
                            return 0;
                        }
                        throw new ControlException("It isn't your turn: collaborators are at work. Call team_wait for their results.");
                    }
                    if (notes == null) throw new ControlException("Hand in your part with notes (what you did or found).");
                    (s.LeadDone, s.LeadNotes, s.LeadVerdict) = (true, notes, TeamPrompts.Verdict(verdict));
                    Log(t, s, t.LeadMember, notes, s.LeadVerdict, Keep(lead, FileName(t, s, t.LeadMember), notes));
                    break;
                }
            }
            if (assignments is { Count: > 0 })
                foreach (var (to, work) in assignments)
                {
                    var m = Named(t, to);
                    if (Text(work) is not { } piece) throw new ControlException($"{m.Name} needs its piece of the work (work).");
                    if (!t.Pieces.TryAdd(m.Id, piece)) throw new ControlException($"{m.Name} is given two pieces: put them in one.");
                }
            return 0;
        });
        // Which files that makes, looked at now: the lead is told at once of one it misspelt or may have forgotten.
        var scoped = (files ?? leaveOut) != null && store.Read(lead, t => t.OwnChanges);
        if (scoped) await SnapshotAsync(lead, folder);
        if (await AdvanceAsync(lead, folder)) Execute(lead, folder);
        return Told(lead, scope: scoped);
    }

    /// <summary>team_ask: a question or piece of work for some collaborators at once, outside the workflow's own steps.</summary>
    /// <param name="files">More files of the team's own, for one whose reviewers are given only those.</param>
    public string Ask(string lead, IReadOnlyList<string> to, string? prompt, bool includeChanges = true, IReadOnlyList<string>? files = null)
    {
        var folder = Folder(lead);
        if (!store.IsLead(lead)) throw NoTeam();
        if (Busy(lead)) throw new ControlException("Collaborators are still at work: call team_wait for their results before asking something else.");
        var text = Text(prompt) ?? throw new ControlException("Say what to ask (prompt).");
        store.Update(lead, t =>
        {
            var members = to.Count == 0 || to.Any(x => string.Equals(x.Trim(), "all", StringComparison.OrdinalIgnoreCase))
                ? t.Collaborators.ToList()
                : to.Select(x => Named(t, x)).Distinct().ToList();
            var s = new TeamStep { Id = NewId(), Name = "A question from the lead", Changes = includeChanges, Started = DateTime.UtcNow, Parts = members.Select(m => m.Id).ToList() };
            foreach (var m in members) s.Pieces[m.Id] = text;
            Note(t, files);
            t.Question = s;
            Reset(t, s);
            return 0;
        });
        Execute(lead, folder);
        return Told(lead);
    }

    /// <summary>team_retry: runs the failed participants of the last step again (or the one named), then the rest of the workflow.</summary>
    public string Retry(string lead, string? member)
    {
        var folder = Folder(lead);
        if (!store.IsLead(lead)) throw NoTeam();
        if (Busy(lead)) throw new ControlException("Collaborators are still at work: call team_wait first.");
        List<TeamMember> Failed(Team t, TeamStep s)
        {
            var failed = t.Members.Where(m => m.Step == s.Id && m.State == TeamMember.Failed).ToList();
            if (Text(member) is not { } name) return failed;
            var one = Named(t, name);
            if (!failed.Contains(one)) throw new ControlException($"{one.Name} didn't fail in the last step, so there's nothing of its to retry.");
            return [one];
        }
        static TeamStep FailedStep(Team t) => t.Question is { State: TeamStep.Failed } q ? q : t.Step is { State: TeamStep.Failed } w ? w
            : throw new ControlException("Nobody failed in the last step, so there's nothing to retry.");

        // A session that timed out may still be at work, or at a prompt: its hand-off couldn't be typed, and the retry
        // would be spent (the step failed again at once). Looked at before anything changes, so the failure stays as it is.
        var sessions = store.Read(lead, t => Failed(t, FailedStep(t)).Where(m => m.Session != null).Select(m => m.Session!).ToList()) ?? throw NoTeam();
        var mine = control.Children(lead).Select(c => c.Session.Id).ToHashSet();
        foreach (var id in sessions.Where(mine.Contains))
            if (control.Unready(lead, id) is { } why)
                throw new ControlException(why + " Nothing was changed: what failed, and the others' results, are as they were.");

        store.Update(lead, t =>
        {
            var s = FailedStep(t);
            var failed = Failed(t, s);
            foreach (var m in failed) (m.State, m.Error, m.Result, m.Verdict) = (TeamMember.Ready, null, null, null);
            s.State = TeamStep.Running;
            if (s == t.Step) t.Phase = Team.Running;
            return 0;
        });
        Execute(lead, folder);
        return Told(lead);
    }

    /// <summary>team_wait: waits for the collaborators at work, at most <paramref name="timeout"/>, then says where the workflow stands.</summary>
    public async Task<string> WaitAsync(string lead, TimeSpan timeout, CancellationToken cancel = default)
    {
        if (!store.IsLead(lead)) throw NoTeam();
        Task? task;
        Task question;
        lock (gate)
        {
            task = running.TryGetValue(lead, out var r) ? r.Task : null;
            waiting[lead] = waiting.GetValueOrDefault(lead) + 1;
            question = (asked.TryGetValue(lead, out var a) ? a : asked[lead] = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
        try
        {
            // Until they're done, the time is up, or one of them comes to a question the person must answer.
            // Not at all when a collaborator's question is already there to read.
            var pending = store.Read(lead, t => t.Collaborators.Any(m => m.State == TeamMember.Blocked));
            if (task != null && timeout > TimeSpan.Zero && !pending) await Task.WhenAny(task, question, Task.Delay(timeout, cancel));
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
        // Told of a workflow that has come to rest (its turn, a pause, the end, a failure), the lead has the results, even
        // if the run that brought it there hasn't quite gone: it isn't then told a second time that they're waiting.
        if (store.Read(lead, t => t.Phase != Team.Running && t.Question?.State != TeamStep.Running))
            lock (gate) collected.Add(lead);
        return Told(lead);
    }

    /// <summary>
    /// team_reply: the person's answer to the question a collaborator handed in (<paramref name="member"/>: which one,
    /// when more than one has asked). It goes to that collaborator, which carries on with the same part of the same step.
    /// </summary>
    public string Reply(string lead, string? member, string? answer)
    {
        if (!store.IsLead(lead)) throw NoTeam();
        var text = Text(answer) ?? throw new ControlException("Give the person's answer (answer).");
        var id = store.Read(lead, t =>
        {
            var blocked = t.Collaborators.Where(m => m.State == TeamMember.Blocked).ToList();
            if (Text(member) is { } name)
            {
                var one = Named(t, name);
                return blocked.Contains(one) ? one.Id : throw new ControlException($"{one.Name} hasn't asked anything that waits for an answer.");
            }
            return blocked.Count switch
            {
                1 => blocked[0].Id,
                0 => throw new ControlException("No collaborator is waiting for an answer to a question."),
                _ => throw new ControlException("More than one collaborator has a question: say whose this answers (member)."),
            };
        }) ?? throw NoTeam();
        if (!replies.TryGetValue(lead + "/" + id, out var said) || !said.TrySetResult(text))
            throw new ControlException("That question isn't waiting for an answer any more.");
        // Answered, it's at work again from this moment: a team_wait that follows waits for it, and doesn't come
        // straight back as it does for a question still to be read.
        store.Update(lead, t =>
        {
            if (t.Member(id) is { State: TeamMember.Blocked } m) (m.State, m.Question) = (TeamMember.Working, null);
        });
        return "Given to it: it carries on with its part. Call team_wait for the rest.";
    }

    // ---------------------------------------------------------------- for the lead and its collaborators

    /// <summary>The most team_read gives at once, in characters: agents cut a longer tool result short themselves.</summary>
    internal const int MaxRead = 20_000;

    /// <summary>
    /// team_read: what the session's own team has kept whole (the task, everything handed in): a list of it, or
    /// <paramref name="file"/>'s text from the character <paramref name="from"/> on. The files are outside the agents'
    /// folders, where some ask the person before they read; through here nobody has to.
    /// </summary>
    public string Read(string session, string? file, int from = 0)
    {
        var folder = NotesFolder(TeamOf(session) ?? throw new ControlException("This session isn't in a team, so there's nothing for it to read here."));
        List<FileInfo> kept;
        try { kept = folder != null && Directory.Exists(folder) ? [.. new DirectoryInfo(folder).GetFiles("*.md").OrderBy(f => f.Name, StringComparer.Ordinal)] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new ControlException("What the team has kept can't be read: " + ex.Message); }
        string Listed() => string.Join('\n', kept.Select(f => "- " + Path.GetFileNameWithoutExtension(f.Name)));
        if (kept.Count == 0) return "Nothing has been kept for this team yet.";
        if (Text(file) is not { } asked) return "Kept for this team, oldest first (team_read with file reads one):\n" + Listed();

        // Only ever one of the names listed, so a path can't lead out of the team's folder.
        if (asked.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) asked = asked[..^3];
        var found = kept.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f.Name).Equals(asked, StringComparison.OrdinalIgnoreCase))
            ?? throw new ControlException("This team has nothing kept by that name. What there is:\n" + Listed());
        string text;
        try { text = File.ReadAllText(found.FullName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new ControlException("It can't be read: " + ex.Message); }
        from = Math.Clamp(from, 0, text.Length);
        if (from > 0 && from < text.Length && char.IsLowSurrogate(text[from])) from--;
        var end = Math.Min(text.Length, from + MaxRead);
        if (end < text.Length && char.IsLowSurrogate(text[end])) end--;   // not in the middle of an emoji
        return text[from..end] + (end < text.Length ? $"\n… (characters {from} to {end} of {text.Length}: call team_read again with from {end} for more)" : "");
    }

    /// <summary>The lead of the team <paramref name="session"/> is in, as its lead or a collaborator; null when it's in none.</summary>
    private string? TeamOf(string session) =>
        store.IsLead(session) ? session
        : store.OfCollaborator(session)?.Team.Lead
        // Just started for a member: it can be at work before the team has noted which session it is.
        ?? store.All().Select(t => t.Lead).FirstOrDefault(lead =>
            store.Read(lead, t => t.Collaborators.Any(m => m.Session == null && m.State is TeamMember.Working or TeamMember.Asking or TeamMember.Blocked))
            && control.Children(lead).Any(c => c.Session.Id == session));

    // ---------------------------------------------------------------- a collaborator's tool

    /// <summary>
    /// team_answer: a collaborator hands in its answer to hand-off <paramref name="handoff"/>, which is then its result,
    /// whether or not its conversation can be read (each agent saves it its own way, and some change how).
    /// </summary>
    /// <param name="question">In place of an answer: what the collaborator needs the person to decide before it can finish. Its part stays open, and the answer comes back to it.</param>
    /// <param name="files">For a team whose reviewers are given only its own changes: the files this collaborator changed in the shared folder.</param>
    public string Answer(string session, string? handoff, string? answer, string? verdict = null, string? question = null, IReadOnlyList<string>? files = null)
    {
        var asks = Text(question);
        var text = asks == null ? Text(answer) ?? throw new ControlException("Give your answer in full (answer).")
            : Text(answer) is { } so ? $"{asks}\n\nDone so far:\n{so}" : asks;
        var marker = System.Text.RegularExpressions.Regex.Match(handoff ?? "", "[0-9a-f]{8}").Value;
        if (marker.Length == 0) throw new ControlException("Say which hand-off you're answering (handoff: the id in its first line, [LlamaTree team hand-off <id>]).");
        foreach (var lead in store.All().Select(t => t.Lead))
        {
            var found = store.Read(lead, t => t.Collaborators.FirstOrDefault(m => m.Handoff == marker) is { } m ? new { m.Session, m.State, Writes = t.OwnChanges && TeamPrompts.WritesHere(t, m) } : null);
            if (found == null) continue;
            if (found.Session != null && found.Session != session) throw new ControlException($"Hand-off {marker} was given to another session.");
            if (found.State is TeamMember.Done or TeamMember.Failed || !handedIn.TryGetValue(marker, out var waiting))
                throw new ControlException($"Hand-off {marker} isn't waiting for an answer any more{(found.State == TeamMember.Done ? ": its answer is already in" : "")}.");
            if (found.Writes && files == null && asks == null)
                throw new ControlException("This team's reviewers are given only the files the team says it changed: call team_answer again, the same way, with files (every file you created, changed, renamed or deleted; [] if there are none). Nothing was handed in yet.");
            // Before the answer: the workflow goes on, and may look at the folder, the moment that's in.
            if (found.Writes && files != null) store.Update(lead, t => Note(t, files));
            if (!waiting.TrySetResult((text, TeamPrompts.Verdict(verdict), asks != null)))
                throw new ControlException($"Hand-off {marker} isn't waiting for an answer any more: something was handed in for it already.");
            return asks != null
                ? "Handed in as a question: LlamaTree gives it to the lead, who asks the person. Stop here and wait: the answer comes to you as a new hand-off, and your part stays open until then."
                : "Handed in: LlamaTree gives your answer to the lead. You're done with this hand-off; stop here and wait.";
        }
        throw new ControlException($"There's no team hand-off {marker}.");
    }

    // ---------------------------------------------------------------- keeping the place

    private static ControlException NoTeam() => new("This session isn't running a workflow. The person starts one for it: in New session, or with Start workflow in the session's menu.");

    private static string NewId() => Guid.NewGuid().ToString("N")[..8];

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool Same(string a, string b) => string.Equals(string.Join(' ', a.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
        string.Join(' ', b.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), StringComparison.OrdinalIgnoreCase);

    /// <summary>The lead's folder, which also checks the lead is still there.</summary>
    private string Folder(string lead) =>
        (control.Find(lead) ?? throw new ControlException("That session isn't in LlamaTree any more.")).Directory;

    /// <summary>The collaborator <paramref name="key"/> names: by its name, its id, or its role when only one has it.</summary>
    private static TeamMember Named(Team t, string key)
    {
        key = (key ?? "").Trim();
        var all = t.Collaborators.ToList();
        var found = all.Where(m => string.Equals(m.Name, key, StringComparison.OrdinalIgnoreCase) || m.Id == key).ToList();
        if (found.Count == 0) found = all.Where(m => string.Equals(m.Role, key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count == 1) return found[0];
        if (t.LeadMember is { } l && (string.Equals(l.Name, key, StringComparison.OrdinalIgnoreCase) || key is "lead" or "you" or "me"))
            throw new ControlException("That's this session, the lead: do your own part yourself, and hand over only the collaborators' parts.");
        throw new ControlException($"There's no{(found.Count > 1 ? " single" : "")} collaborator \"{key}\". The collaborators: {string.Join(", ", all.Select(m => $"{m.Name} ({m.Role})"))}.");
    }

    /// <summary>The step's collaborators wait their turn, with nothing left of the step before. Inside <see cref="TeamStore.Update"/>.</summary>
    private static void Reset(Team t, TeamStep s)
    {
        foreach (var m in s.Parts.Select(t.Member).OfType<TeamMember>())
            (m.Step, m.State, m.Result, m.ResultFile, m.Verdict, m.Error, m.Doing, m.At) = (s.Id, TeamMember.Ready, null, null, null, null, TeamPrompts.Label(s, null), null);
    }

    private static List<string> NotDone(Team t, TeamStep s) => s.Answered ? [] :
        s.Parts.Select(t.Member).OfType<TeamMember>().Where(m => !(m.Step == s.Id && m.State == TeamMember.Done)).Select(m => m.Id).ToList();

    /// <summary>Keeps what <paramref name="m"/> handed in at <paramref name="s"/>, for the steps to come and the lead.</summary>
    private static void Log(Team t, TeamStep s, TeamMember m, string? text, string? verdict, string? file)
    {
        t.Log.Add(new TeamOutput
        {
            N = ++t.Count, Step = s.Id, Def = s.Def, Aside = s == t.Question, StepName = s.Name, Pass = s.Pass, Member = m.Id, Name = m.Name, Role = m.Role,
            Text = TeamPrompts.Plain(text, 8000, file), File = file, Verdict = verdict, Snapshot = s.Changes && !m.Lead ? s.Snapshot : null,
        });
        if (t.Log.Count > Team.MaxLog) t.Log.RemoveRange(0, t.Log.Count - Team.MaxLog);
    }

    private const int Rest = 0, Legs = 1, Look = 2;

    /// <summary>
    /// Moves the workflow on as far as it goes without anyone acting: past finished steps, round repeats, over skipped
    /// steps, up to a step someone has to act in. Says whether collaborators are now to be asked (<see cref="Legs"/>), the
    /// folder is to be looked at first (<see cref="Look"/>: a step is skipped when nothing has changed), or nothing more
    /// happens until the lead or the person acts. Inside <see cref="TeamStore.Update"/>.
    /// </summary>
    private static int Advance(Team t)
    {
        while (true)
        {
            if (t.Phase is Team.Idle or Team.Paused or Team.Finished) return Rest;
            var s = t.Step;
            if (s == null || s.State == TeamStep.Finished)
            {
                var begun = Begin(t);
                if (begun != Legs) return begun;
                continue;
            }
            if (s.State == TeamStep.Failed)
            {
                t.Phase = Team.Failed;
                return Rest;
            }
            if (NotDone(t, s).Count > 0)
            {
                t.Phase = Team.Running;
                return Legs;
            }
            if (!s.Answered)
            {
                s.Answered = true;
                foreach (var m in s.Parts.Select(t.Member).OfType<TeamMember>()) Log(t, s, m, m.Result, m.Verdict, m.ResultFile);
            }
            if (s.LeadPart && !s.LeadDone)
            {
                t.Phase = Team.LeadTurn;
                return Rest;
            }
            Complete(t, s);
        }
    }

    /// <summary>The step is over: its verdicts are taken together, and the place moves on (out of a repeat that's clean, or back to its start).</summary>
    private static void Complete(Team t, TeamStep s)
    {
        s.State = TeamStep.Finished;
        t.Phase = Team.Running;
        var w = t.Workflow;
        var def = t.Current;
        var judged = def?.Parts.Where(p => p.Verdict).ToList() ?? [];
        if (judged.Count > 0)
            // One that didn't say counts as findings: better one look too many than a fix nobody checked.
            t.Verdict = judged.All(p => (p.Role == "lead" ? s.LeadVerdict : t.Member(p.Role)?.Verdict) == TeamStep.Clean) ? TeamStep.Clean : TeamStep.Findings;
        var loop = w.LoopOf(t.At);
        if (loop != null && judged.Count > 0 && t.Verdict == TeamStep.Clean) t.At = w.IndexOf(loop.To) + 1;
        else if (loop != null && t.At == w.IndexOf(loop.To)) t.At = w.IndexOf(loop.From);
        else t.At++;
    }

    /// <summary>Makes the workflow's next step the team's, going round or leaving repeats and over skipped steps on the way.</summary>
    private static int Begin(Team t)
    {
        var w = t.Workflow;
        while (true)
        {
            if (t.At >= w.Steps.Count)
            {
                t.Phase = Team.Finished;
                return Rest;
            }
            var def = w.Steps[t.At];
            var loop = w.LoopOf(t.At);
            if (loop != null && t.At == w.IndexOf(loop.From))
            {
                // Round again only while there's something to fix, and not more often than the workflow allows.
                var passes = t.Passes.GetValueOrDefault(loop.From);
                if (t.Verdict == TeamStep.Clean || passes >= loop.Max)
                {
                    if (passes >= loop.Max && t.Verdict == TeamStep.Findings)
                        t.Notes.Add($"The steps \"{def.Name}\" to \"{w.Steps[w.IndexOf(loop.To)].Name}\" ran {(loop.Max == 1 ? "once" : loop.Max + " times")}, as often as the workflow allows, and findings remain: what's still disputed goes to the person.");
                    else if (passes == 0)
                        t.Notes.Add($"The steps \"{def.Name}\" to \"{w.Steps[w.IndexOf(loop.To)].Name}\" weren't needed: the review found nothing to fix.");
                    t.At = w.IndexOf(loop.To) + 1;
                    continue;
                }
                t.Passes[loop.From] = passes + 1;
            }
            if (def.SkipIf == WorkflowStep.IfClean && t.Verdict == TeamStep.Clean)
            {
                t.Notes.Add($"The step \"{def.Name}\" was skipped: the last review found nothing.");
                Skip(t, loop);
                continue;
            }
            if (def.SkipIf == WorkflowStep.IfUnchanged)
            {
                if (t.LookedAt != t.At) return Look;
                t.LookedAt = -1;
                if (t.Looked != null && t.Looked == t.Baseline)
                {
                    t.Notes.Add($"The step \"{def.Name}\" was skipped: no file has changed since the task began.");
                    Skip(t, loop);
                    continue;
                }
            }
            var s = new TeamStep
            {
                Id = NewId(), Def = def.Id, Name = def.Name, Started = DateTime.UtcNow,
                Pass = loop != null ? Math.Max(1, t.Passes.GetValueOrDefault(loop.From)) : 1,
            };
            t.Step = s;
            if (def.Kind == WorkflowStep.Pause)
            {
                t.Phase = Team.Paused;
                return Rest;
            }
            s.Parts = def.Parts.Where(p => p.Role != "lead" && t.Member(p.Role) != null).Select(p => p.Role).ToList();
            s.LeadPart = def.Parts.Any(p => p.Role == "lead");
            s.Changes = def.Parts.Any(p => p.Role != "lead" && p.Changes);
            foreach (var (id, piece) in t.Pieces.Where(p => s.Parts.Contains(p.Key))) s.Pieces[id] = piece;
            t.Pieces.Clear();
            Reset(t, s);
            t.Phase = Team.Running;
            return Legs;
        }

        static void Skip(Team t, WorkflowLoop? loop)
        {
            if (loop != null && t.At == t.Workflow.IndexOf(loop.To)) t.At = t.Workflow.IndexOf(loop.From);
            else t.At++;
        }
    }

    /// <summary>Moves the workflow on (see <see cref="Advance"/>), looking at the folder when a step depends on it. True when collaborators are to be asked.</summary>
    private async Task<bool> AdvanceAsync(string lead, string folder)
    {
        while (true)
        {
            var next = store.Update(lead, t => t.Question?.State == TeamStep.Running ? Legs : Advance(t));
            if (next != Look)
            {
                if (next == Rest) CloseWhenDone(lead);
                return next == Legs;
            }
            var now = await SnapshotAsync(lead, folder);
            store.Update(lead, t => (t.Looked, t.LookedAt) = (now, t.At));
        }
    }

    /// <summary>
    /// Closes the collaborators' sessions of a workflow that is complete and asks for that. Their answers are already
    /// the team's, their conversations are kept, and a worktree one worked in stays; a new task starts them afresh.
    /// </summary>
    private void CloseWhenDone(string lead)
    {
        var open = store.Read(lead, t => t.Phase == Team.Finished && t.Workflow.CloseWhenDone
            ? t.Collaborators.Where(m => m.Session != null).Select(m => (m.Id, m.Name, Session: m.Session!)).ToList()
            : null);
        if (open is not { Count: > 0 }) return;
        var closed = new List<string>();
        var kept = new List<string>();
        string? why = null;
        foreach (var m in open)
        {
            if (control.Children(lead).All(c => c.Session.Id != m.Session)) { closed.Add(m.Id); continue; }   // gone already
            try
            {
                // A borrowed session isn't removed: it's stopped and given back, and is no longer the team's either way.
                control.Close(lead, m.Session);
                closed.Add(m.Id);
            }
            catch (ControlException ex)
            {
                kept.Add(m.Name);
                why ??= ex.Message;
            }
        }
        store.Update(lead, t =>
        {
            foreach (var id in closed)
                if (t.Member(id) is { } m) m.Session = null;
            var note = kept.Count == 0
                ? "The collaborators' sessions were closed, as this workflow says. Their conversations are kept, and so is any worktree one worked in."
                : $"This workflow closes its collaborators' sessions when it's done, but {string.Join(" and ", kept)} couldn't be closed: {why}";
            if (!t.Notes.Contains(note)) t.Notes.Add(note);
        });
    }

    /// <summary>Tells a lead that wasn't waiting that its collaborators have stopped, unless it reads the results by itself first.</summary>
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
            control.Tell(lead, "[LlamaTree] Your team has come to a point that needs you, while you weren't waiting for it. Call team_wait for the results and what to do next.");
        }
        catch (Exception ex) when (ex is ControlException or InvalidOperationException) { }
    }

    /// <summary>The lead's parts, by step, that are watched until they're handed in (once each).</summary>
    private readonly HashSet<string> reminding = [];

    /// <summary>
    /// Reminds a lead that has stopped without handing in its part of the step, once a step. It's easily forgotten at the
    /// last one, where the report to the person feels like the end, and the workflow would then never finish.
    /// </summary>
    private async Task RemindLeadAsync(string lead, string stepId)
    {
        if (RemindLeadAfter <= TimeSpan.Zero) return;
        lock (gate) if (!reminding.Add(stepId)) return;
        try
        {
            DateTime? idleSince = null;
            while (true)
            {
                await Task.Delay(RemindLeadAfter / 4);
                if (!store.Read(lead, t => t.Phase == Team.LeadTurn && t.Step?.Id == stepId)) return;
                // At work, or asking the person something: not stopped. Nor is it while its own question is with the team.
                if (Busy(lead) || control.StatusOf(lead) is SessionControl.Working or SessionControl.Asking) idleSince = null;
                else if (DateTime.UtcNow - (idleSince ??= DateTime.UtcNow) >= RemindLeadAfter) break;
            }
            control.Tell(lead, "[LlamaTree] Your part of the team's workflow hasn't been handed in, so the workflow is still waiting for it. If you've done it, call team_run with notes (a short summary is enough); " +
                               "don't repeat a report the person already has. If you're waiting for the person, or haven't finished, there's nothing to do about this now: hand it in when it's done.");
        }
        catch (Exception ex) when (ex is ControlException or InvalidOperationException) { }
    }

    /// <summary>The questions whose lead has been told that their collaborator needs the person (once each): a hand-off and which of its questions.</summary>
    private readonly HashSet<string> askingTold = [];

    /// <summary>The question each collaborator is at now, by lead and member, and those its lead has read of (team_wait, team_status).</summary>
    private readonly Dictionary<string, string> askingNow = [];
    private readonly HashSet<string> askingRead = [];

    /// <summary>What a lead waiting in team_wait is woken by when one of its collaborators comes to a question.</summary>
    private readonly Dictionary<string, TaskCompletionSource> asked = [];

    /// <summary>A collaborator of <paramref name="lead"/> has come to a question: a lead waiting in team_wait hears of it now, not when its wait is up.</summary>
    private void WakeLead(string lead)
    {
        TaskCompletionSource? signal;
        lock (gate) asked.Remove(lead, out signal);
        signal?.TrySetResult();
    }

    /// <summary>
    /// Tells a lead that isn't waiting that a collaborator needs the person, once for each question of a hand-off
    /// (<paramref name="question"/>: which one). The step can't end until that's answered, so a lead that had ended
    /// its turn would otherwise hear nothing at all, and one told of the first question nothing of the next.
    /// </summary>
    private async Task TellAskingAsync(string lead, string memberId, string marker, string question)
    {
        var key = marker + "#" + question;
        lock (gate) askingNow[lead + "/" + memberId] = key;
        WakeLead(lead);
        if (TellLeadAfter <= TimeSpan.Zero) return;
        lock (gate) if (!askingTold.Add(key)) return;
        try
        {
            // Not if it answers meanwhile, or the lead is waiting (team_wait says so) or no longer has the step. Nor once
            // the lead has read of this question: it's then putting it to the person, and a notice typed into its
            // session would land in whatever it has open for their answer.
            for (var look = 0; look < 6; look++)
            {
                await Task.Delay(TellLeadAfter);
                if (!store.Read(lead, t => t.Member(memberId) is { } m && m.Handoff == marker && m.State is TeamMember.Asking or TeamMember.Blocked)) return;
                lock (gate) if (waiting.ContainsKey(lead) || !running.ContainsKey(lead) || askingRead.Contains(key)) return;
                var state = control.StatusOf(lead);
                // Asking the person something itself: nothing is typed into that. Looked at again, however long it takes.
                if (state == SessionControl.Asking) { look--; continue; }
                if (state != SessionControl.Working) break;
            }
            lock (gate) if (askingRead.Contains(key)) return;
            var name = store.Read(lead, t => t.Member(memberId)?.Name) ?? "A collaborator";
            if (store.Read(lead, t => t.Member(memberId)?.State == TeamMember.Blocked))
                control.Tell(lead, $"[LlamaTree] {name}, in your team, has handed in a question for the person, and its part stays open until it's answered. " +
                                   "Call team_wait to read it, ask the person, then give their answer with team_reply.");
            else control.Tell(lead, $"[LlamaTree] {name}, in your team, is waiting for the person at a question in its own session, so the team's step can't finish until it's answered. " +
                               $"Read what it asks (get_session), put it to the person here, and answer as they say (answer_prompt). team_wait shows the answers already in.");
        }
        catch (Exception ex) when (ex is ControlException or InvalidOperationException) { }
    }

    // ---------------------------------------------------------------- asking the collaborators

    private void Execute(string lead, string folder)
    {
        lock (gate)
        {
            // Never two at once for a team: one asked for while another is ending is run when that has ended.
            if (running.ContainsKey(lead))
            {
                again.Add(lead);
                return;
            }
            collected.Remove(lead);
            var cancel = new CancellationTokenSource();
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            running[lead] = (done.Task, cancel);
            _ = Task.Run(async () =>
            {
                try { await ExecuteAsync(lead, folder, cancel.Token); }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    store.Update(lead, t =>
                    {
                        var s = t.Question is { State: TeamStep.Running } q ? q : t.Step;
                        if (s == null) return;
                        (s.State, s.Warning) = (TeamStep.Failed, "The step stopped: " + ex.Message);
                        if (s == t.Step) t.Phase = Team.Failed;
                    });
                }
                finally
                {
                    bool watched, more;
                    lock (gate)
                    {
                        running.Remove(lead);
                        watched = waiting.ContainsKey(lead);
                        more = again.Remove(lead) && !cancel.IsCancellationRequested;
                    }
                    cancel.Dispose();
                    if (more) Execute(lead, folder);
                    done.TrySetResult();
                    if (!watched && !more) _ = TellLeadAsync(lead);
                }
            });
        }
    }

    /// <summary>Asks the collaborators of each step in turn, until the workflow needs the lead or the person, ends, or someone fails.</summary>
    private async Task ExecuteAsync(string lead, string folder, CancellationToken cancel)
    {
        var head = await changes.HeadAsync(folder);   // a repository with a commit: worktrees can be made of it
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            if (!await AdvanceAsync(lead, folder)) return;
            var next = store.Read(lead, t =>
            {
                var s = t.Question is { State: TeamStep.Running } q ? q : t.Step;
                if (s == null) return null;
                var def = s.Def == null ? null : t.Workflow.Steps.FirstOrDefault(x => x.Id == s.Def);
                return new
                {
                    s.Id, Todo = NotDone(t, s), s.Changes, HasSnapshot = s.Snapshot != null,
                    // A step in which nobody is to change a file: said so afterwards if one changed all the same.
                    Still = def != null && def.Parts.All(p => p.Access == WorkflowPart.Read),
                    Minutes = t.Workflow.Minutes,
                };
            });
            if (next == null || next.Todo.Count == 0) return;

            // The step reads the folder as it is when its turn comes (after whoever changed files before it). Someone
            // retried on their own is given the snapshot the others of the step had.
            string? before = null;
            TeamScope? scope = null;
            if ((next.Changes && !next.HasSnapshot) || next.Still)
            {
                before = await SnapshotAsync(lead, folder);
                scope = store.Read(lead, TeamScope.Of);
                if (next.Changes && !next.HasSnapshot)
                    store.Update(lead, t =>
                    {
                        if ((t.Question?.Id == next.Id ? t.Question : t.Step) is not { } s || s.Id != next.Id) return;
                        s.Snapshot = before;
                        if (before == null) return;
                        // No note of where the task began (the folder wasn't a repository then): the last commit stands in,
                        // so the changes are the uncommitted ones.
                        t.Baseline ??= head ?? TeamSnapshots.EmptyTree;
                        s.Base = t.Baseline;
                        t.LastSnapshot = before;
                    });
            }
            var summary = store.Read(lead, t => (t.Question?.Id == next.Id ? t.Question : t.Step) is { Snapshot: { } to } s && (s.Base ?? TeamSnapshots.EmptyTree) is var from && from != to ? (from, to) : ((string, string)?)null) is { } range
                ? await changes.SummaryAsync(folder, range.Item1, range.Item2) : "";

            var timeout = MemberTimeout ?? TimeSpan.FromMinutes(next.Minutes);
            var results = await Task.WhenAll(next.Todo.Select(id => LegAsync(lead, next.Id, id, folder, summary, head != null, timeout, cancel)));

            // Of a team's own changes alone, the same files again: what other sessions change meanwhile is no concern of it.
            var after = next.Still && before != null ? await SnapshotAsync(lead, folder, scope) : null;
            var changed = after != null && after != before ? await changes.SummaryAsync(folder, before!, after) : "";
            var failed = results.Any(ok => !ok);
            store.Update(lead, t =>
            {
                if ((t.Question?.Id == next.Id ? t.Question : t.Step) is not { } s || s.Id != next.Id) return;
                if (changed.Length > 0)
                {
                    s.Warning = "files changed in the lead's folder during this step, in which nobody was to change any:\n" + changed;
                    t.Notes.Add($"During the step \"{s.Name}\", in which nobody was to change any file, these changed in the lead's folder:\n{changed}");
                }
                if (failed)
                {
                    s.State = TeamStep.Failed;
                    if (s == t.Step) t.Phase = Team.Failed;
                }
                else if (s == t.Question)
                {
                    (s.State, s.Answered) = (TeamStep.Finished, true);
                    foreach (var m in s.Parts.Select(t.Member).OfType<TeamMember>()) Log(t, s, m, m.Result, m.Verdict, m.ResultFile);
                }
            });
            if (failed) return;
        }
    }

    /// <summary>One participant's part of the step: asked, waited for, and its answer kept. False if it failed (its state says why).</summary>
    /// <param name="inRepository">The lead's folder is in a repository with a commit, so a worktree can be made for this participant.</param>
    private async Task<bool> LegAsync(string lead, string stepId, string memberId, string folder, string summary, bool inRepository, TimeSpan timeout, CancellationToken cancel)
    {
        var marker = NewId();
        var answered = new TaskCompletionSource<(string Answer, string? Verdict, bool Question)>(TaskCreationOptions.RunContinuationsAsynchronously);
        handedIn[marker] = answered;
        try
        {
            var leadName = control.Find(lead)?.Name ?? "Lead";
            var ask = store.Update(lead, t =>
            {
                if ((t.Question?.Id == stepId ? t.Question : t.Step) is not { } s || s.Id != stepId || t.Member(memberId) is not { } m) return null;
                var part = s.Def == null ? null : t.Workflow.Steps.FirstOrDefault(x => x.Id == s.Def)?.Parts.FirstOrDefault(p => p.Role == m.Id);
                (m.State, m.Handoff, m.Error, m.Result, m.ResultFile, m.Verdict, m.At) = (TeamMember.Working, marker, null, null, null, null, DateTime.UtcNow);
                m.Question = null;
                m.Doing = TeamPrompts.Label(s, (part?.Changes ?? s.Changes) ? s.Snapshot : null);
                // Whoever changes files apart from the others gets a worktree of its own (in a repository), so writers don't collide.
                var apart = part?.Access == WorkflowPart.Apart && inRepository;
                var name = $"{(leadName.Length > 24 ? leadName[..24] : leadName)} · {m.Name} ({m.Role})";
                if (name.Length > SessionControl.MaxName) name = name[..SessionControl.MaxName];
                return new
                {
                    m.Session, m.Command, m.Directory, m.Branch, Name = name, Apart = apart, Slug = Slug(leadName) + "-" + Slug(m.Name),
                    // Its session is where its part needs it: its own worktree for work apart, the lead's folder to change files there.
                    Fits = part == null || part.Access == WorkflowPart.Read || apart == (m.Branch != null),
                    Verdict = part?.Verdict == true, File = FileName(t, s, m),
                    Prompt = (Func<string?, string?, string>)((dir, branch) =>
                    {
                        // The hand-off names its own worktree, which is only known once it's made.
                        var view = new TeamMember { Id = m.Id, Name = m.Name, Role = m.Role, Does = m.Does, Directory = dir, Branch = branch };
                        var team = new Team
                        {
                            Lead = t.Lead, Workflow = t.Workflow, Task = t.Task, TaskFile = t.TaskFile, At = t.At, Log = t.Log, Members = t.Members.Select(x => x.Id == m.Id ? view : x).ToList(),
                            OwnChanges = t.OwnChanges, Files = t.Files,
                        };
                        return TeamPrompts.Handoff(team, s, view, marker, folder, summary, NotesFolder(lead));
                    }),
                };
            });
            if (ask == null) return false;
            // Written under the team's lock: it reads the others' names and answers.
            string Prompt(string? dir, string? branch) => store.Read(lead, _ => ask.Prompt(dir, branch)) ?? throw NoTeam();

            // Its session: the one it has, or a new one running its own agent, in the lead's folder or a worktree of its own.
            var id = ask.Fits && ask.Session != null && control.Children(lead).Any(c => c.Session.Id == ask.Session) ? ask.Session : null;
            if (id != null) control.Prompt(lead, id, Prompt(ask.Directory, ask.Branch), handoff: true);
            else
            {
                var reuse = ask.Apart && ask.Branch != null && ask.Directory != null && Directory.Exists(ask.Directory);
                var branch = ask.Apart && !reuse ? $"team/{ask.Slug}-{NewId()[..4]}" : null;
                (string Id, string Directory) started;
                if (branch != null)
                    // Its worktree is made as it starts, so the hand-off names the branch, and the folder as the one it's in.
                    started = await control.StartMemberAsync(lead, ask.Name, ask.Command, Prompt("", branch), branch);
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
            var until = DateTime.UtcNow + timeout;
            string? seen = null, reply;
            string? verdict = null;
            DateTime? idleSince = null, askingSince = null;
            var prompts = 0;   // the permission prompts it has come to in this hand-off
            var questions = 0;   // and the questions for the person it has handed in
            string? heard = null;
            var heardAt = DateTime.MinValue;
            // Waits at most `time`, or until the collaborator hands in its answer (team_answer): whichever comes first.
            async Task Pause(TimeSpan time)
            {
                if (!answered.Task.IsCompleted) await Task.WhenAny(Task.Delay(time, cancel), answered.Task);
                cancel.ThrowIfCancellationRequested();
            }
            // What it handed in is a question for the person, not its answer: its part isn't done. The lead is given the
            // question and the step stays open; the answer (team_reply) goes to it as a hand-off of its own, and the wait
            // for its answer starts again with the work time it had left.
            async Task BlockedAsync(string question)
            {
                var remaining = until - (askingSince ?? DateTime.UtcNow);
                var key = lead + "/" + memberId;
                var said = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                replies[key] = said;
                try
                {
                    var kept = Keep(lead, $"{ask.File}-question-{questions += 1}", question);
                    store.Update(lead, t =>
                    {
                        if (t.Member(memberId) is { } m && m.Handoff == marker) (m.State, m.Question, m.At) = (TeamMember.Blocked, TeamPrompts.Plain(question, 6000, kept), DateTime.UtcNow);
                    });
                    _ = TellAskingAsync(lead, memberId, marker, "question" + questions);
                    var first = await Task.WhenAny(said.Task, Task.Delay(PromptWait, cancel));
                    cancel.ThrowIfCancellationRequested();
                    if (first != said.Task) throw new ControlException($"its question wasn't answered within {PromptWait.TotalMinutes:0.#} minutes. Its session is still there to look at.");
                }
                finally
                {
                    replies.TryRemove(key, out _);
                }
                // It may still be ending the turn it asked in: the answer is typed once it's idle.
                for (var look = 0; control.Unready(lead, id!) != null; look++)
                {
                    if (look >= 150) throw new ControlException("its session didn't come to rest after its question, so the answer couldn't be given to it. Its session is still there to look at.");
                    await Task.Delay(ReplyPoll, cancel);
                }
                var next = NewId();
                handedIn.TryRemove(marker, out _);
                answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                handedIn[next] = answered;
                store.Update(lead, t =>
                {
                    if (t.Member(memberId) is { } m && m.Handoff == marker) (m.State, m.Handoff, m.Question) = (TeamMember.Working, next, null);
                });
                marker = next;
                control.Prompt(lead, id!, TeamPrompts.Reply(marker, said.Task.Result, ask.Verdict), handoff: true);
                until = DateTime.UtcNow + remaining;
                (seen, idleSince, heard, askingSince) = (null, null, null, null);
            }
            while (true)
            {
                // Handed in with team_answer: that's its answer, however its conversation is saved.
                if (answered.Task.IsCompleted)
                {
                    bool asks;
                    (reply, verdict, asks) = answered.Task.Result;
                    if (!asks && !TeamPrompts.IsQuestion(reply)) break;
                    await BlockedAsync(reply);
                    continue;
                }
                // The time it sits at a permission prompt isn't its own: its limit stands still from when the prompt shows
                // until it's answered, and the prompt has a limit of its own.
                var left = until - (askingSince ?? DateTime.UtcNow);
                var asked = askingSince is { } since ? DateTime.UtcNow - since : TimeSpan.Zero;
                if (asked >= PromptWait) throw new ControlException($"its permission prompt wasn't answered within {PromptWait.TotalMinutes:0.#} minutes. Its session is still there to look at.");
                if (left <= TimeSpan.Zero) throw new ControlException($"it didn't finish within {timeout.TotalMinutes:0.#} minutes of work. Its session is still there to look at.");
                if (askingSince != null) left = PromptWait - asked;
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
                    if (state == SessionControl.Asking) askingSince ??= DateTime.UtcNow;
                    else if (askingSince is { } from)
                    {
                        until += DateTime.UtcNow - from;
                        askingSince = null;
                    }
                    var shown = state == SessionControl.Asking ? TeamMember.Asking : TeamMember.Working;
                    if (store.Update(lead, t => t.Member(memberId) is { } m && m.Handoff == marker && m.State != shown && (m.State = shown) == TeamMember.Asking))
                        _ = TellAskingAsync(lead, memberId, marker, (prompts += 1).ToString());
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
                        if (!TeamPrompts.IsQuestion(reply)) break;
                        await BlockedAsync(reply);
                        continue;
                    }
                    if (report.LastReply != heard) (heard, heardAt) = (report.LastReply, DateTime.UtcNow);
                    await Pause(ReplyPoll);
                    continue;
                }
                if (took && idle >= ReplyWait) throw new ControlException("it took the hand-off and stopped without an answer (it may have been interrupted). Its session shows what it did.");
                if (!took && idle >= StartWait) throw new ControlException($"it hasn't taken the hand-off: its session has been waiting at a question of its own for {StartWait.TotalMinutes:0.#} minutes (trusting the folder, signing in or the like). Answer it in its session, then retry.");
                if (!took && idle >= ReplyWait)
                    if (store.Update(lead, t => t.Member(memberId) is { } m && m.Handoff == marker && m.State != TeamMember.Asking && (m.State = TeamMember.Asking) == TeamMember.Asking))
                        _ = TellAskingAsync(lead, memberId, marker, "start");
                await Pause(ReplyPoll);
            }

            // Its answer in full, for whoever reads it next; and, for work in a worktree of its own, a snapshot of it, so
            // its changes are identified whether or not it committed them.
            var file = Keep(lead, ask.File, reply!);
            var own = store.Read(lead, t => t.Member(memberId) is { Branch: not null, Directory: { } d } ? d : null);
            var mine = own != null ? await changes.SnapshotAsync(own) : null;
            if (ask.Verdict) verdict ??= TeamPrompts.VerdictIn(reply);
            store.Update(lead, t =>
            {
                if (t.Member(memberId) is not { } m || m.Handoff != marker) return;
                (m.State, m.Result, m.ResultFile, m.Verdict, m.At) = (TeamMember.Done, TeamPrompts.Plain(reply, 20_000, file), file, ask.Verdict ? verdict : null, DateTime.UtcNow);
                if (mine != null && (t.Question?.Id == stepId ? t.Question : t.Step) is { } s) s.Snapshots[m.Id] = mine;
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
