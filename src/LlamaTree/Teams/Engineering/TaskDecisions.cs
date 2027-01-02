namespace LlamaTree.Teams.Engineering;

// A question one task's owner puts to another's, and the answer that settles it: "Which error code does the UI show
// for a duplicate booking?", asked by whoever has the UI task of whoever has the API task, without the lead taking
// part. It is kept with the run and changed only by the functions here; the relay carries the news of it, and nothing
// the relay does (delivering, reading, dropping a message) changes it. Everything here is plain data and pure
// functions over it: the list of decisions and the run go in, a new list comes out, and neither is changed.

/// <summary>Where a request between two tasks stands.</summary>
internal static class DecisionState
{
    /// <summary>Asked, and waiting for the owner of the other task.</summary>
    public const string Open = "open";
    /// <summary>Answered, once, by whoever had the other task when it was asked and still had it.</summary>
    public const string Resolved = "resolved";
    /// <summary>Taken back: by whoever asked, or because the plan or either task's owner changed before it was answered.</summary>
    public const string Withdrawn = "withdrawn";
    /// <summary>An answer came from whoever had the other task before, after that task had moved on: the answer was not taken.</summary>
    public const string Stale = "stale";
    /// <summary>Not for a peer to settle: it is the lead's (scope, ownership) or the person's (what is wanted isn't clear).</summary>
    public const string Escalated = "escalated";
}

/// <summary>What kind of question a request is, as whoever asks or answers says it is. Nothing is guessed from its words.</summary>
internal static class DecisionKind
{
    /// <summary>Something the two tasks' owners can settle between them, each inside what its task may already change.</summary>
    public const string Peer = "peer";
    /// <summary>Settling it would change what a task covers or who has it: that is the lead's, through the plan.</summary>
    public const string Scope = "scope";
    /// <summary>What is wanted isn't clear from the goal or the plan: that is the person's, through a question to them.</summary>
    public const string Ambiguous = "ambiguous";

    public static bool Known(string? kind) => kind is Peer or Scope or Ambiguous;
}

/// <summary>Who a request that isn't for a peer goes to.</summary>
internal static class DecisionTarget
{
    public const string Peer = "peer", Lead = "lead", Person = "person";
}

/// <summary>
/// One request from the owner of a task to the owner of another, with what was decided. Who asked and who was asked
/// are kept as the tasks and the very goes at them (<see cref="FromAttemptId"/>, <see cref="ToAttemptId"/>), which no
/// peer is shown: a peer sees the other by <see cref="FromAlias"/> and <see cref="ToAlias"/> (see
/// <see cref="TaskDecisions.View"/>). It holds for the plan and the starting commits it was asked under, and for no other.
/// It has no field a task's scope, roles or owner could be changed through: a decision is words, and what a task may
/// change stays what the plan says.
/// </summary>
internal sealed record TaskDecision
{
    public string RequestId { get; init; } = "";
    public string FromTaskId { get; init; } = "";
    public string FromAttemptId { get; init; } = "";
    /// <summary>What the asking task is called in this run, for the one who is asked.</summary>
    public string FromAlias { get; init; } = "";
    public string ToTaskId { get; init; } = "";
    public string ToAttemptId { get; init; } = "";
    /// <summary>What the asked task is called in this run: the name the request was sent to.</summary>
    public string ToAlias { get; init; } = "";
    /// <summary>The plan it was asked under.</summary>
    public int PlanRevision { get; init; }
    /// <summary>What the asked go started from (see <see cref="TaskDecisions.InputOf"/>): an answer is for that, and nothing later.</summary>
    public string InputRevision { get; init; } = "";
    /// <summary>What the asking go started from.</summary>
    public string FromInputRevision { get; init; } = "";
    public string State { get; init; } = DecisionState.Open;
    /// <summary>A <see cref="DecisionKind"/>: as asked, or as whoever was asked said it is.</summary>
    public string Kind { get; init; } = DecisionKind.Peer;
    /// <summary>For one that is <see cref="DecisionState.Escalated"/>: <see cref="DecisionTarget.Lead"/> or <see cref="DecisionTarget.Person"/>.</summary>
    public string? EscalatedTo { get; init; }
    public string Question { get; init; } = "";
    /// <summary>What was decided; null until it is <see cref="DecisionState.Resolved"/>.</summary>
    public string? Decision { get; init; }
    /// <summary>Why it was withdrawn, is stale or was passed on, in words for whoever asked.</summary>
    public string? Note { get; init; }
    public DateTime AskedAt { get; init; }
    /// <summary>When it left <see cref="DecisionState.Open"/>.</summary>
    public DateTime? SettledAt { get; init; }
    /// <summary>Whether whoever it is for (the asked task's owner, the lead or the person) is still to be told of it.</summary>
    public bool NotifyPending { get; init; }
    /// <summary>Whether whoever asked is still to be told what became of it.</summary>
    public bool OutcomePending { get; init; }
}

/// <summary>A request as a peer is shown it: the two tasks by their names in the run, and nothing that names a go at them or a hand-off.</summary>
internal sealed record PeerDecision(string RequestId, string From, string To, string Kind, string State, string Question, string? Decision, string? EscalatedTo, string? Note);

/// <summary>Something to be done to the run's decisions. Who is calling is the session LlamaTree knows made the call, never a name the caller gives.</summary>
internal abstract record DecisionCommand(string RequestId);

/// <summary>The owner of a task (whoever <paramref name="CallerSession"/> is at work for) asks the owner of the task called <paramref name="ToAlias"/>.</summary>
/// <param name="RequestId">The app's own id for the request, the same when the same call is made again.</param>
internal sealed record OpenDecision(string RequestId, string CallerSession, string ToAlias, string Question, string Kind = DecisionKind.Peer) : DecisionCommand(RequestId);

/// <summary>The owner of the asked task answers. With a <paramref name="Kind"/> other than peer, it says the question isn't one for it, and why.</summary>
internal sealed record ResolveDecision(string RequestId, string CallerSession, string Decision, string Kind = DecisionKind.Peer) : DecisionCommand(RequestId);

/// <summary>Whoever asked takes the request back.</summary>
internal sealed record WithdrawDecision(string RequestId, string CallerSession) : DecisionCommand(RequestId);

/// <summary>The app has told whoever was to be told (<see cref="DecisionNotice.Request"/> or <see cref="DecisionNotice.Outcome"/>).</summary>
internal sealed record NoteNotified(string RequestId, string What) : DecisionCommand(RequestId);

/// <summary>
/// What a command came to: the decisions as they now are (the very list given when nothing changed), and for a
/// refusal a code an agent can act on with words for it. <paramref name="Changed"/> says whether there is anything to
/// save; a refusal can change something too (an answer that came too late leaves the request stale).
/// </summary>
internal sealed record DecisionResult(IReadOnlyList<TaskDecision> Decisions, bool Ok, string? Code = null, string? Message = null, TaskDecision? Decision = null, bool Changed = false, bool Replayed = false);

/// <summary>
/// News of a request that is still to be given: to the asked task's owner or the lead by a message to
/// <paramref name="ToSession"/>, or to the person through the question flow (<paramref name="ToSession"/> null, and
/// <paramref name="AttemptId"/> the go whose question it becomes). For the app only: it names a go, which no peer is shown.
/// </summary>
/// <param name="What"><see cref="Request"/> or <see cref="Outcome"/>.</param>
/// <param name="FromSession">The session the news is about (who asked, or who answered), when it is still at work; else null.</param>
internal sealed record DecisionNotice(string RequestId, string What, string Target, string? ToSession, string? FromSession, string? AttemptId, string Text)
{
    public const string Request = "request", Outcome = "outcome";

    /// <summary>The same for the same news however often it is worked out: what was sent under it isn't sent again.</summary>
    public string Key => RequestId + ":" + What;
}

/// <summary>
/// The rules of requests between tasks. A request is opened by the owner of a task for the owner of another, named by
/// its name in the run. It is answered once, by whoever was asked, and only while that same go still has the same
/// task under the same plan from the same starting point: a session given another task since, a reply that comes after
/// a replan or a stop, or one for a go that has ended, changes nothing but to mark the request stale. A request whose
/// plan or owners changed is withdrawn (<see cref="Reconcile"/>). Telling people is apart from deciding
/// (<see cref="Notices"/>, <see cref="NoteNotified"/>): saved first, told after, and told once for each request.
/// </summary>
internal static class TaskDecisions
{
    public const int MaxQuestion = 4000, MaxDecision = 4000;
    /// <summary>How many requests one go at a task may have open at once.</summary>
    public const int MaxOpen = 5;

    private static readonly StringComparison Loose = StringComparison.OrdinalIgnoreCase;

    // ---------------------------------------------------------------- names and standing

    /// <summary>What <paramref name="task"/> is called among the run's peers: the plan's label for it when it has one of its own, else the app's id for the task.</summary>
    public static string Alias(EngineeringRun run, EngineeringTask task) =>
        !string.IsNullOrWhiteSpace(task.Key) && run.Tasks.Count(t => string.Equals(t.Key, task.Key, Loose)) == 1 ? task.Key : task.Id;

    /// <summary>The task of the run that <paramref name="alias"/> names, or null when none or more than one does.</summary>
    public static EngineeringTask? Named(EngineeringRun run, string? alias)
    {
        var name = (alias ?? "").Trim();
        if (name.Length == 0) return null;
        var found = run.Tasks.Where(t => string.Equals(Alias(run, t), name, Loose)).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    /// <summary>What a go at a task started from: the one commit it was checked out at, or until that is known the commits it was given.</summary>
    public static string InputOf(EngineeringAttempt attempt) => attempt.StartCommit ?? string.Join("+", attempt.InputCommits);

    /// <summary>Whether the go <paramref name="attemptId"/> still has <paramref name="taskId"/>, under way, from <paramref name="input"/>.</summary>
    private static bool Has(EngineeringRun run, string taskId, string attemptId, string input) =>
        run.TaskOf(taskId) is { } task && task.CurrentAttemptId == attemptId && WorkStatus.Held(task.Status) &&
        run.Attempt(attemptId) is { } attempt && attempt.TaskId == taskId && AttemptStatus.Active(attempt.Status) && InputOf(attempt) == input;

    /// <summary>Why the run is no longer the one <paramref name="d"/> was asked in; null while it is.</summary>
    private static string? RunMoved(EngineeringRun run, TaskDecision d) =>
        run.Phase == RunPhase.Cancelled ? "The run was stopped."
        : run.PlanRevision != d.PlanRevision ? "The plan has changed since it was asked."
        : null;

    private static bool AskerHas(EngineeringRun run, TaskDecision d) => Has(run, d.FromTaskId, d.FromAttemptId, d.FromInputRevision);
    private static bool AskedHas(EngineeringRun run, TaskDecision d) => Has(run, d.ToTaskId, d.ToAttemptId, d.InputRevision);

    /// <summary>Why <paramref name="d"/> can no longer be answered as it was asked; null while it can.</summary>
    public static string? Obsolete(EngineeringRun run, TaskDecision d) =>
        RunMoved(run, d)
        ?? (!AskerHas(run, d) ? $"Whoever asked no longer has the task \"{d.FromAlias}\" as it was when they asked." : null)
        ?? (d.State == DecisionState.Open && !AskedHas(run, d) ? $"The task \"{d.ToAlias}\" is no longer with whoever had it when this was asked, or no longer starts from the same commit." : null);

    /// <summary>A request as a peer may see it.</summary>
    public static PeerDecision View(TaskDecision d) => new(d.RequestId, d.FromAlias, d.ToAlias, d.Kind, d.State, d.Question, d.Decision, d.EscalatedTo, d.Note);

    /// <summary>The requests the go <paramref name="session"/> is at work on asked or was asked, as a peer may see them.</summary>
    public static IReadOnlyList<PeerDecision> For(IReadOnlyList<TaskDecision> decisions, EngineeringRun run, string session) =>
        run.ActiveIn(session) is { } mine ? Of(decisions, run, mine) : [];

    /// <summary>
    /// The requests the go <paramref name="mine"/> asked or was asked, as a peer may see them: what its status and its
    /// brief show it. One put to it by a go it is kept apart from (<see cref="ReviewContact.Between"/>) isn't among
    /// them while that lasts, whatever state it is in and however it came to be kept: what a reviewer may not be sent
    /// it may not read here either.
    /// </summary>
    public static IReadOnlyList<PeerDecision> Of(IReadOnlyList<TaskDecision> decisions, EngineeringRun run, EngineeringAttempt mine) =>
        [.. decisions.Where(d => d.FromAttemptId == mine.AttemptId || (d.ToAttemptId == mine.AttemptId && Apart(run, d) == null)).Select(View)];

    /// <summary>Why whoever was asked <paramref name="d"/> may not have it from whoever asked, as the run stands; null when nothing is against it.</summary>
    private static string? Apart(EngineeringRun run, TaskDecision d) =>
        run.Attempt(d.FromAttemptId) is { } from && run.Attempt(d.ToAttemptId) is { } to ? ReviewContact.Between(run, from, to, run.Limits.IndependentReview) : null;

    /// <summary>
    /// The other tasks someone has now, by their names in the run: who there is for the go <paramref name="mine"/> to
    /// ask. A task whose owner it is kept apart from, either way, isn't among them, with a session or before it has one.
    /// </summary>
    public static IReadOnlyList<string> Peers(EngineeringRun run, EngineeringAttempt mine) =>
        [.. run.Tasks.Where(t => t.Id != mine.TaskId && !TaskKind.ByHost(t.Kind) && WorkStatus.Held(t.Status) && run.Attempt(t.CurrentAttemptId) is { } theirs && AttemptStatus.Active(theirs.Status)
            && ReviewContact.Between(run, mine, theirs, run.Limits.IndependentReview) == null && ReviewContact.Between(run, theirs, mine, run.Limits.IndependentReview) == null)
            .Select(t => Alias(run, t))];

    // ---------------------------------------------------------------- commands

    public static DecisionResult Apply(IReadOnlyList<TaskDecision> decisions, EngineeringRun run, DecisionCommand command, DateTime at, bool independentReview = false) => command switch
    {
        OpenDecision c => Open(decisions, run, c, at, independentReview),
        ResolveDecision c => Resolve(decisions, run, c, at),
        WithdrawDecision c => Withdraw(decisions, run, c, at),
        NoteNotified c => Notified(decisions, c.RequestId, c.What),
        _ => No(decisions, "unknown_command", "That isn't something done to a request."),
    };

    private static DecisionResult No(IReadOnlyList<TaskDecision> decisions, string code, string message, TaskDecision? d = null) => new(decisions, false, code, message, d);

    private static IReadOnlyList<TaskDecision> With(IReadOnlyList<TaskDecision> decisions, TaskDecision changed) =>
        [.. decisions.Select(d => d.RequestId == changed.RequestId ? changed : d)];

    /// <summary>
    /// Opens a request from the task <see cref="OpenDecision.CallerSession"/> is at work on to the owner of the task
    /// named. Sent again under the same id with the same words, it is the request already there and nothing changes.
    /// One marked as changing scope or ownership goes to the lead and one marked as unclear to the person, and neither
    /// to the peer. Refused when the caller has no task under way, when nobody has the task named, when the two may not
    /// be in touch (<see cref="ReviewContact"/>), and when the caller would then wait on someone who waits on it.
    /// </summary>
    public static DecisionResult Open(IReadOnlyList<TaskDecision> decisions, EngineeringRun run, OpenDecision c, DateTime at, bool independentReview = false)
    {
        var question = (c.Question ?? "").Trim();
        if (string.IsNullOrWhiteSpace(c.RequestId)) return No(decisions, "no_request_id", "A request needs an id.");
        if (run.Phase == RunPhase.Cancelled) return No(decisions, "cancelled", "This run was stopped.");
        if (question.Length == 0) return No(decisions, "empty", "Say what needs deciding.");
        if (question.Length > MaxQuestion) return No(decisions, "too_long", $"A request can be up to {MaxQuestion} characters; this one is {question.Length}.");
        if (!DecisionKind.Known(c.Kind)) return No(decisions, "bad_kind", $"A request is \"{DecisionKind.Peer}\", \"{DecisionKind.Scope}\" (it would change what a task covers or who has it) or \"{DecisionKind.Ambiguous}\" (what is wanted isn't clear).");
        if (run.ActiveIn(c.CallerSession) is not { } mine || run.TaskOf(mine.TaskId) is not { } from || from.CurrentAttemptId != mine.AttemptId)
            return No(decisions, "not_working", "This session has no task of the run under way, so it has nothing to ask another task's owner about.");

        if (decisions.FirstOrDefault(d => d.RequestId == c.RequestId) is { } same)
            return same.FromAttemptId == mine.AttemptId && string.Equals(same.ToAlias, (c.ToAlias ?? "").Trim(), Loose) && same.Question == question
                ? new DecisionResult(decisions, true, Decision: same, Replayed: true)
                : No(decisions, "request_id_taken", "Another request has that id.");

        if (Named(run, c.ToAlias) is not { } to)
            return No(decisions, "no_such_task", $"No task of this run is called \"{(c.ToAlias ?? "").Trim()}\". The run's status lists its tasks by name.");
        if (to.Id == from.Id) return No(decisions, "own_task", "That is your own task.");
        if (TaskKind.ByHost(to.Kind)) return No(decisions, "no_owner", $"LlamaTree does \"{Alias(run, to)}\" itself: there is nobody to ask.");
        if (!WorkStatus.Held(to.Status) || run.Attempt(to.CurrentAttemptId) is not { } theirs || !AttemptStatus.Active(theirs.Status))
            return No(decisions, "no_owner", $"Nobody has the task \"{Alias(run, to)}\" now. If your task can't go on without it settled, say so to the lead.");
        // By the two goes and what each is there to do, so before whoever was asked has a session as much as after; and by the sessions, as a message is.
        if ((ReviewContact.Between(run, mine, theirs, independentReview) ?? (theirs.SessionId is { } session ? ReviewContact.Refusal(run, c.CallerSession, session, independentReview) : null)) is { } apart)
            return No(decisions, "kept_apart", apart);
        if (decisions.Count(d => d.State == DecisionState.Open && d.FromAttemptId == mine.AttemptId) >= MaxOpen)
            return No(decisions, "too_many", $"This task has {MaxOpen} requests waiting already: wait for one to be settled, or take one back.");

        var made = new TaskDecision
        {
            RequestId = c.RequestId, FromTaskId = from.Id, FromAttemptId = mine.AttemptId, FromAlias = Alias(run, from),
            ToTaskId = to.Id, ToAttemptId = theirs.AttemptId, ToAlias = Alias(run, to),
            PlanRevision = run.PlanRevision, InputRevision = InputOf(theirs), FromInputRevision = InputOf(mine),
            Kind = c.Kind, Question = question, AskedAt = at, NotifyPending = true,
        };
        if (c.Kind != DecisionKind.Peer)
            made = made with { State = DecisionState.Escalated, EscalatedTo = c.Kind == DecisionKind.Scope ? DecisionTarget.Lead : DecisionTarget.Person, SettledAt = at };
        else if (WaitCycle(decisions, from.Id, to.Id) is { } cycle)
            return No(decisions, "circular_wait", "That would have each of you waiting on the other: " +
                string.Join(" waits on ", cycle.Select(id => run.TaskOf(id) is { } t ? $"\"{Alias(run, t)}\"" : "a task no longer in the plan")) +
                ". Answer what you were asked first, or put the question to the lead.");
        return new DecisionResult([.. decisions, made], true, Decision: made, Changed: true);
    }

    /// <summary>
    /// The answer to a request, taken once and only from whoever was asked, while that same go still has the same task
    /// under the same plan from the same starting point. From whoever was asked but too late (its session has another
    /// task now, the plan changed, the run was stopped, the go ended), the request becomes stale and the answer is not
    /// kept. From anyone else nothing changes. The same answer sent again is the one already kept.
    /// </summary>
    public static DecisionResult Resolve(IReadOnlyList<TaskDecision> decisions, EngineeringRun run, ResolveDecision c, DateTime at)
    {
        var text = (c.Decision ?? "").Trim();
        if (decisions.FirstOrDefault(d => d.RequestId == c.RequestId) is not { } d) return No(decisions, "no_such_request", "There is no request with that id.");
        // Whoever was asked: the session that go was started in. A session reused for another task is still that
        // session, and is told its answer came too late; any other session is told the request isn't its to answer.
        var asked = run.Attempt(d.ToAttemptId)?.SessionId == c.CallerSession;
        var mine = run.ActiveIn(c.CallerSession);
        if (d.State == DecisionState.Resolved)
            return asked && mine?.AttemptId == d.ToAttemptId && d.Decision == text && c.Kind == DecisionKind.Peer
                ? new DecisionResult(decisions, true, Decision: d, Replayed: true)
                : No(decisions, "already_resolved", "That request has been answered already, and is answered once.", d);
        if (d.State == DecisionState.Escalated && asked && mine?.AttemptId == d.ToAttemptId && d.Kind == c.Kind && d.Note == text && c.Kind != DecisionKind.Peer)
            return new DecisionResult(decisions, true, Decision: d, Replayed: true);
        if (d.State != DecisionState.Open)
            return No(decisions, d.State, d.State switch
            {
                DecisionState.Withdrawn => "That request was withdrawn" + (d.Note == null ? "." : ": " + d.Note),
                DecisionState.Stale => "That request went stale before it was answered" + (d.Note == null ? "." : ": " + d.Note),
                _ => d.EscalatedTo == DecisionTarget.Lead ? "That request is with the lead: it isn't a peer's to settle." : "That request is with the person: it isn't a peer's to settle.",
            }, d);
        if (!asked) return No(decisions, "not_yours", "That request wasn't put to this session's task.", d);

        if (RunMoved(run, d) is { } moved) return Late(moved);
        if (mine?.AttemptId != d.ToAttemptId || !AskedHas(run, d))
            return Late($"This session no longer has the task \"{d.ToAlias}\" as it was when this was asked.");
        if (!AskerHas(run, d))
        {
            var gone = d with { State = DecisionState.Withdrawn, SettledAt = at, NotifyPending = false, Note = $"Whoever asked no longer has the task \"{d.FromAlias}\" as it was when they asked." };
            return new DecisionResult(With(decisions, gone), false, DecisionState.Withdrawn, "That request was withdrawn: " + gone.Note, gone, Changed: true);
        }
        if (!DecisionKind.Known(c.Kind)) return No(decisions, "bad_kind", $"An answer is \"{DecisionKind.Peer}\", or says the question is one of \"{DecisionKind.Scope}\" or is \"{DecisionKind.Ambiguous}\".", d);
        if (text.Length == 0) return No(decisions, "empty", c.Kind == DecisionKind.Peer ? "Say what you decided." : "Say why it isn't yours to settle.", d);
        if (text.Length > MaxDecision) return No(decisions, "too_long", $"An answer can be up to {MaxDecision} characters; this one is {text.Length}.", d);

        var settled = c.Kind == DecisionKind.Peer
            ? d with { State = DecisionState.Resolved, Decision = text, SettledAt = at, NotifyPending = false, OutcomePending = true }
            // Not a peer's to settle, so not settled: the lead or the person is told, and whoever asked that it went there.
            : d with { State = DecisionState.Escalated, Kind = c.Kind, EscalatedTo = c.Kind == DecisionKind.Scope ? DecisionTarget.Lead : DecisionTarget.Person, Note = text, SettledAt = at, NotifyPending = true, OutcomePending = true };
        return new DecisionResult(With(decisions, settled), true, Decision: settled, Changed: true);

        DecisionResult Late(string why)
        {
            var stale = d with { State = DecisionState.Stale, SettledAt = at, NotifyPending = false, OutcomePending = AskerHas(run, d) && RunMoved(run, d) == null, Note = why };
            return new DecisionResult(With(decisions, stale), false, "stale_request", "Your answer wasn't taken: " + why, stale, Changed: true);
        }
    }

    /// <summary>Whoever asked takes an open request back. Taken back already, nothing changes.</summary>
    public static DecisionResult Withdraw(IReadOnlyList<TaskDecision> decisions, EngineeringRun run, WithdrawDecision c, DateTime at)
    {
        if (decisions.FirstOrDefault(d => d.RequestId == c.RequestId) is not { } d) return No(decisions, "no_such_request", "There is no request with that id.");
        if (run.ActiveIn(c.CallerSession)?.AttemptId != d.FromAttemptId) return No(decisions, "not_yours", "That request isn't this session's task's to take back.", d);
        if (d.State == DecisionState.Withdrawn) return new DecisionResult(decisions, true, Decision: d, Replayed: true);
        if (d.State != DecisionState.Open) return No(decisions, d.State, "That request is no longer waiting, so there is nothing to take back.", d);
        var back = d with { State = DecisionState.Withdrawn, SettledAt = at, NotifyPending = false, OutcomePending = false, Note = "Whoever asked took it back." };
        return new DecisionResult(With(decisions, back), true, Decision: back, Changed: true);
    }

    /// <summary>
    /// Notes that the news of a request was given (<see cref="DecisionNotice.Request"/> or <see cref="DecisionNotice.Outcome"/>).
    /// Noted already, nothing changes: the same news is given once, however often the app comes back to it.
    /// It never settles a request: only <see cref="Resolve"/> does.
    /// </summary>
    public static DecisionResult Notified(IReadOnlyList<TaskDecision> decisions, string requestId, string what)
    {
        if (decisions.FirstOrDefault(d => d.RequestId == requestId) is not { } d) return No(decisions, "no_such_request", "There is no request with that id.");
        var noted = what switch
        {
            DecisionNotice.Request when d.NotifyPending => d with { NotifyPending = false },
            DecisionNotice.Outcome when d.OutcomePending => d with { OutcomePending = false },
            _ => d,
        };
        return ReferenceEquals(noted, d) ? new DecisionResult(decisions, true, Decision: d, Replayed: true) : new DecisionResult(With(decisions, noted), true, Decision: noted, Changed: true);
    }

    // ---------------------------------------------------------------- when the run changes

    /// <summary>
    /// Brings the requests in line with the run as it now is, to be called whenever a plan is accepted, a task changes
    /// hands or ends, or the run is stopped, and when LlamaTree starts: an open request whose plan, asker or asked task
    /// has changed is withdrawn, with why; one passed on that nobody was told of yet and whose asker is gone is
    /// withdrawn too; and news for an asker who is no longer there is no longer owed.
    /// </summary>
    public static DecisionResult Reconcile(IReadOnlyList<TaskDecision> decisions, EngineeringRun run, DateTime at)
    {
        var changed = false;
        var next = new List<TaskDecision>(decisions.Count);
        foreach (var d in decisions)
        {
            var now = d;
            var there = AskerHas(run, d) && RunMoved(run, d) == null;
            if ((d.State == DecisionState.Open || (d.State == DecisionState.Escalated && d.NotifyPending)) && Obsolete(run, d) is { } why)
                now = d with { State = DecisionState.Withdrawn, SettledAt = at, NotifyPending = false, OutcomePending = there, Note = why };
            // One that waits on someone it may not reach (kept by something that didn't look, or asked before the other was there to review) would wait for good: taken back, with why.
            else if (d.State == DecisionState.Open && Apart(run, d) is { } apart)
                now = d with { State = DecisionState.Withdrawn, SettledAt = at, NotifyPending = false, OutcomePending = there, Note = "It wasn't passed on. " + apart };
            else if (d.OutcomePending && !there)
                now = d with { OutcomePending = false };
            changed |= !ReferenceEquals(now, d);
            next.Add(now);
        }
        return changed ? new DecisionResult(next, true, Changed: true) : new DecisionResult(decisions, true);
    }

    /// <summary>
    /// The news still to be given, worked out from what is kept, so it is the same after a restart: each open request
    /// to the asked task's owner, each one passed on to the lead or the person, and each outcome to whoever asked.
    /// Only what still holds for the run as it is: news of a request that <see cref="Reconcile"/> would withdraw, or
    /// for a go whose session isn't known yet, isn't here. Give each, then note it (<see cref="NoteNotified"/>).
    /// </summary>
    public static IReadOnlyList<DecisionNotice> Notices(IReadOnlyList<TaskDecision> decisions, EngineeringRun run)
    {
        var notices = new List<DecisionNotice>();
        foreach (var d in decisions)
        {
            var askerSession = AskerHas(run, d) && RunMoved(run, d) == null ? run.Attempt(d.FromAttemptId)?.SessionId : null;
            if (d.NotifyPending && d.State == DecisionState.Open && Obsolete(run, d) == null && Apart(run, d) == null && run.Attempt(d.ToAttemptId)?.SessionId is { } to)
                notices.Add(new DecisionNotice(d.RequestId, DecisionNotice.Request, DecisionTarget.Peer, to, askerSession, d.ToAttemptId,
                    $"Request {d.RequestId} from the task \"{d.FromAlias}\" to yours (\"{d.ToAlias}\"): {d.Question}\n" +
                    $"Answer it with engineering_decide (requestId {d.RequestId}, and your decision): a message in reply does not settle it. " +
                    "If answering would change what a task covers or who has it, or what is wanted isn't clear, say so there (kind \"scope\" or \"ambiguous\", with why) instead of deciding."));
            if (d.NotifyPending && d.State == DecisionState.Escalated && askerSession != null)
            {
                var said = d.Note == null ? "" : $"\nWhoever was asked says: {d.Note}";
                if (d.EscalatedTo == DecisionTarget.Lead)
                    notices.Add(new DecisionNotice(d.RequestId, DecisionNotice.Request, DecisionTarget.Lead, run.LeadSessionId, askerSession, d.FromAttemptId,
                        $"Request {d.RequestId} from the task \"{d.FromAlias}\" about \"{d.ToAlias}\" would change what a task covers or who has it, which is yours to decide through the plan (engineering_plan; engineering_status lists it under requests): {d.Question}{said}"));
                else
                    notices.Add(new DecisionNotice(d.RequestId, DecisionNotice.Request, DecisionTarget.Person, null, askerSession, d.FromAttemptId,
                        $"The task \"{d.FromAlias}\" needs to know something about \"{d.ToAlias}\" that the goal and the plan don't say: {d.Question}{said}"));
            }
            if (d.OutcomePending && askerSession != null)
                notices.Add(new DecisionNotice(d.RequestId, DecisionNotice.Outcome, DecisionTarget.Peer, askerSession,
                    d.State == DecisionState.Resolved && AskedHas(run, d) ? run.Attempt(d.ToAttemptId)?.SessionId : null, d.FromAttemptId, d.State switch
                    {
                        DecisionState.Resolved => $"Request {d.RequestId}, which you put to the task \"{d.ToAlias}\", was answered: {d.Decision}\nIt changes nothing about what your task may change: that stays what the plan says.",
                        DecisionState.Escalated => $"Request {d.RequestId}, which you put to the task \"{d.ToAlias}\", isn't theirs to settle and went to {(d.EscalatedTo == DecisionTarget.Lead ? "the lead" : "the person")}" + (d.Note == null ? "." : ": " + d.Note),
                        DecisionState.Stale => $"Request {d.RequestId}, which you put to the task \"{d.ToAlias}\", wasn't answered in time" + (d.Note == null ? "." : ": " + d.Note) + " Ask again (engineering_ask_peer) if you still need it.",
                        _ => $"Request {d.RequestId}, which you put to the task \"{d.ToAlias}\", was withdrawn" + (d.Note == null ? "." : ": " + d.Note) + " Ask again (engineering_ask_peer) if you still need it.",
                    }));
        }
        return notices;
    }

    // ---------------------------------------------------------------- waiting in a circle

    /// <summary>
    /// The circle of waiting that a request from <paramref name="fromTaskId"/> to <paramref name="toTaskId"/> would
    /// close, as the tasks in order (the asking one first and last), or null when it closes none. A task waits on
    /// another while it has an open request to it for a peer's answer.
    /// </summary>
    public static IReadOnlyList<string>? WaitCycle(IReadOnlyList<TaskDecision> decisions, string fromTaskId, string toTaskId)
    {
        var waits = decisions.Where(d => d.State == DecisionState.Open && d.Kind == DecisionKind.Peer).ToLookup(d => d.FromTaskId, d => d.ToTaskId);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<string>? Walk(string at, List<string> path)
        {
            if (at == fromTaskId) return [.. path, at];
            if (!seen.Add(at)) return null;
            path.Add(at);
            foreach (var next in waits[at].Distinct())
                if (Walk(next, path) is { } found) return found;
            path.RemoveAt(path.Count - 1);
            return null;
        }
        return Walk(toTaskId, [fromTaskId]);
    }

    /// <summary>The open requests that are part of a circle of waiting as things stand (none, unless they were kept by something that didn't look).</summary>
    public static IReadOnlyList<TaskDecision> Circular(IReadOnlyList<TaskDecision> decisions) =>
        [.. decisions.Where(d => d.State == DecisionState.Open && d.Kind == DecisionKind.Peer && WaitCycle([.. decisions.Where(o => o.RequestId != d.RequestId)], d.FromTaskId, d.ToTaskId) != null)];
}

/// <summary>
/// Who in a run may not write to whom while a candidate is being reviewed. Always: two reviewers of one candidate, in
/// either direction, until every review of it is in (each review is made on its own). With the run's independent-review
/// option on, also whoever wrote (anyone in a role that changes files) and the lead writing to a reviewer, so that a
/// review rests on the candidate and nothing its authors add to it. The same answer for a message sent now and for one
/// that waited and is about to be delivered: it looks only at the run as it stands.
/// </summary>
internal static class ReviewContact
{
    public const string Reviewers = "You and that session each review the same candidate, and each review is made on its own: nothing passes between you until every review of it is in.";
    public const string Author = "That session is reviewing work this session wrote, and this run keeps its reviews independent: nothing goes from an author to a reviewer until every review of the candidate is in.";
    public const string Lead = "That session is reviewing this run's candidate, and this run keeps its reviews independent: nothing goes from the lead to a reviewer until every review of the candidate is in.";

    /// <summary>Whether a review of the run's candidate is still to come in.</summary>
    public static bool Outstanding(EngineeringRun run) => run.Tasks.Any(t => t.Kind == TaskKind.Review && t.Status != WorkStatus.Accepted);

    /// <summary>
    /// Whether a review of what would land (<see cref="TaskKind.CombinedReview"/>) is still to come in: asked for, and
    /// neither in nor taken back. Such a review is made when the run is over, so it is looked for whether or not the run is live.
    /// </summary>
    public static bool CombinedOutstanding(EngineeringRun run) =>
        run.Phase == RunPhase.Active && run.Tasks.Any(t => t.Kind == TaskKind.CombinedReview && (WorkStatus.Held(t.Status) || t.Status is WorkStatus.Ready or WorkStatus.Pending));

    private static bool Is(EngineeringRun run, string session, Func<EngineeringRole, bool> role) =>
        run.Workers.Any(w => w.SessionId == session && run.Role(w.RoleId) is { } r && role(r));

    /// <summary>Whether a go is there to review: its task is a review (of the candidate, or of what would land), or its role reviews.</summary>
    private static bool Reviews(EngineeringRun run, EngineeringAttempt a) => run.TaskOf(a.TaskId)?.Kind is TaskKind.Review or TaskKind.CombinedReview || run.Role(a.RoleId ?? "")?.Reviews == true;

    /// <summary>Whether <paramref name="session"/> reviews in the run: its place in the run is a reviewer's, or a go at a review was made in it.</summary>
    private static bool Reviewer(EngineeringRun run, string session) =>
        Is(run, session, r => r.Reviews) || run.Attempts.Any(a => a.SessionId == session && run.TaskOf(a.TaskId)?.Kind is TaskKind.Review or TaskKind.CombinedReview);

    /// <summary>Whether <paramref name="session"/> is where a review that is still to come in is being made, or will be read from: a reviewer of the candidate while the run is live, whoever has a review of what would land.</summary>
    private static bool Reviewing(EngineeringRun run, string session) =>
        (EngineeringFeature.Live(run) && Outstanding(run) && Is(run, session, r => r.Reviews))
        || (CombinedOutstanding(run) && run.Attempts.Any(a => a.SessionId == session && AttemptStatus.Active(a.Status) && run.TaskOf(a.TaskId)?.Kind == TaskKind.CombinedReview));

    /// <summary>
    /// The same rule as <see cref="Refusal(EngineeringRun, string, string, bool)"/>, by the two goes and what each is
    /// there to do instead of by their sessions: why nothing from the go <paramref name="from"/> may reach the go
    /// <paramref name="to"/>, or null. It holds from the moment a go is given out, so before a reviewer's session is
    /// started as much as after: what a request between tasks is opened, shown and told by.
    /// </summary>
    public static string? Between(EngineeringRun run, EngineeringAttempt from, EngineeringAttempt to, bool independent)
    {
        if (from.AttemptId == to.AttemptId || !Reviews(run, to)) return null;
        var review = run.TaskOf(to.TaskId)?.Kind == TaskKind.CombinedReview ? CombinedOutstanding(run) : EngineeringFeature.Live(run) && Outstanding(run);
        if (!review) return null;
        if (Reviews(run, from)) return Reviewers;
        if (!independent) return null;
        return run.Role(from.RoleId ?? "")?.Writes == true ? Author : null;
    }

    /// <summary>
    /// Why a message from the session <paramref name="from"/> to the session <paramref name="to"/> isn't carried, as
    /// <paramref name="run"/> stands, in words for the sender; null when the run has nothing against it. With
    /// <paramref name="independent"/> off this is what a run has always refused, and nothing more.
    /// </summary>
    public static string? Refusal(EngineeringRun run, string from, string to, bool independent)
    {
        if (from == to || !Reviewing(run, to)) return null;
        if (Reviewer(run, from)) return Reviewers;
        if (!independent) return null;
        return from == run.LeadSessionId ? Lead : Is(run, from, r => r.Writes) ? Author : null;
    }

    /// <summary>The same over every run there is: the first that has something against it. <paramref name="independent"/> says whether a run has the option on.</summary>
    public static string? Refusal(IEnumerable<EngineeringRun> runs, string from, string to, Func<EngineeringRun, bool> independent) =>
        runs.Select(run => Refusal(run, from, to, independent(run))).FirstOrDefault(why => why != null);
}
