using System.Text.Json;

namespace LlamaTree.Teams.Engineering;

// The records of an engineering run: a goal worked on by a team as a graph of tasks, rather than a workflow's fixed
// steps (see Teams.Workflow for those, which stay as they are). The running app is the authority over all of it: an
// agent proposes a plan or hands in a result, and EngineeringScheduler decides what that changes. Everything here is
// plain data, saved as it is; nothing live (locks, processes, waiters) belongs in these.

/// <summary>Where a run as a whole stands. What's shown is derived from this and its tasks (<see cref="EngineeringScheduler.Status"/>).</summary>
internal static class RunPhase
{
    /// <summary>No plan accepted yet; work is handed out; the person paused it; they stopped it.</summary>
    public const string Planning = "planning", Active = "active", Paused = "paused", Cancelled = "cancelled";
}

/// <summary>What is shown for a run, worked out from its phase and tasks.</summary>
internal static class RunStatus
{
    public const string Planning = "planning", Active = "active", Paused = "paused", Cancelled = "cancelled";
    /// <summary>Nothing can go on until the person answers something.</summary>
    public const string WaitingForUser = "waitingForUser";
    /// <summary>Every piece of the change is in; the combined result is being built, checked and reviewed.</summary>
    public const string Verifying = "verifying";
    /// <summary>Something failed or was found that the run can't settle within its limits.</summary>
    public const string NeedsDecision = "needsDecision";
    /// <summary>Every task is accepted and every review clean. Not "verified": that needs the evidence of the checks, kept with it.</summary>
    public const string Finished = "finished";
}

internal static class TaskKind
{
    /// <summary>An agent changes files in a worktree of its own.</summary>
    public const string Implementation = "implementation";
    /// <summary>An agent reads the combined result and gives a verdict.</summary>
    public const string Review = "review";
    /// <summary>The app combines the pieces into one candidate; the app runs the approved checks on it. No agent does these.</summary>
    public const string Integration = "integration", Verification = "verification";

    public static bool ByHost(string kind) => kind is Integration or Verification;
}

internal static class WorkStatus
{
    public const string Pending = "pending", Ready = "ready", Reserved = "reserved", Running = "running", Blocked = "blocked",
        Submitted = "submitted", Accepted = "accepted", Interrupted = "interrupted", Failed = "failed", Cancelled = "cancelled";

    /// <summary>Someone has the task: it has an attempt under way, which keeps its worker and its files.</summary>
    public static bool Held(string status) => status is Reserved or Running or Blocked or Submitted;
}

internal static class AttemptStatus
{
    public const string Reserved = "reserved", Running = "running", Blocked = "blocked", Submitted = "submitted", Accepted = "accepted",
        Interrupted = "interrupted", Failed = "failed", Revoked = "revoked";

    public static bool Active(string status) => status is Reserved or Running or Blocked or Submitted;
}

/// <summary>The limits the person agreed to before the run started.</summary>
internal sealed class EngineeringLimits
{
    /// <summary>Tasks a plan may hold, the app's own (integration, checks, reviews) not counted.</summary>
    public int MaxTasks { get; set; } = 12;
    /// <summary>Collaborators' sessions that may have a task at the same time.</summary>
    public int MaxActive { get; set; } = 2;
    /// <summary>How long a worker may take over one task, not counting the time it waits for the person.</summary>
    public int TaskMinutes { get; set; } = 45;
    /// <summary>How long a worker may take to pick its task up, so one that never starts doesn't hold a place.</summary>
    public int LaunchMinutes { get; set; } = 10;
    /// <summary>Times a task that failed for a passing reason is given out again by itself.</summary>
    public int Retries { get; set; } = 1;
}

/// <summary>A part someone can take in the run, which the person chose: who writes, who reviews.</summary>
internal sealed class EngineeringRole
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>The agent's command, as resolved from what's installed and allowed. Never from a plan.</summary>
    public string Command { get; set; } = "";
    /// <summary>May change files (in a worktree of its own); a reviewer may not.</summary>
    public bool Writes { get; set; }
    /// <summary>Reviews the combined result: the app gives each of these a review task of its own.</summary>
    public bool Reviews { get; set; }
    /// <summary>How many sessions may take this role at once.</summary>
    public int Max { get; set; } = 1;
}

/// <summary>A session's place in the run: made when a task first needs one, and kept, so the same session takes the next task of its role.</summary>
internal sealed class EngineeringWorker
{
    public string Id { get; set; } = "";
    public string RoleId { get; set; } = "";
    /// <summary>Its session, once the app has started one for it.</summary>
    public string? SessionId { get; set; }
}

internal sealed class EngineeringTask
{
    /// <summary>The app's own id for it. A plan's labels (<see cref="Key"/>) are only names inside that plan.</summary>
    public string Id { get; set; } = "";
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Kind { get; set; } = TaskKind.Implementation;
    /// <summary>The tasks (ids) whose accepted output this one starts from.</summary>
    public List<string> DependsOn { get; set; } = [];
    /// <summary>What must be true for it to be done, in the plan's words.</summary>
    public List<string> Acceptance { get; set; } = [];
    public List<string> AllowedRoleIds { get; set; } = [];
    /// <summary>Where it may change files: paths from the repository's top, a folder ending in "/". None means anywhere.</summary>
    public List<string> WriteScopes { get; set; } = [];
    public int Priority { get; set; }
    /// <summary>Its place in the plan's order (dependencies first), which settles ties the same way every time.</summary>
    public int Order { get; set; }
    public string Status { get; set; } = WorkStatus.Pending;
    /// <summary>Goes up whenever its status changes: a claim made against an older one loses.</summary>
    public int TaskVersion { get; set; }
    public string? CurrentAttemptId { get; set; }
    public DateTime? ReadyAt { get; set; }
    /// <summary>The commit that holds its accepted result, which the tasks that depend on it start from.</summary>
    public string? OutputCommit { get; set; }
    /// <summary>Why it's ready and not started, or failed, in words for the board.</summary>
    public string? Note { get; set; }
}

/// <summary>One go at a task by one worker, from one exact starting point.</summary>
internal sealed class EngineeringAttempt
{
    public string AttemptId { get; set; } = "";
    public string TaskId { get; set; } = "";
    /// <summary>Which go at the task: 1, 2…</summary>
    public int Number { get; set; } = 1;
    /// <summary>The worker that has it; <see cref="EngineeringScheduler.Host"/> for what the app does itself.</summary>
    public string WorkerId { get; set; } = "";
    public string? RoleId { get; set; }
    /// <summary>The commits it starts from: the run's base, or the accepted outputs of what it depends on (several are combined first).</summary>
    public List<string> InputCommits { get; set; } = [];
    /// <summary>Known only to the worker it was given to: a result must carry it.</summary>
    public string HandoffId { get; set; } = "";
    public DateTime ReservedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    /// <summary>When it's overdue: to pick the task up while reserved, to finish once running. Null while it waits for the person.</summary>
    public DateTime? Deadline { get; set; }
    /// <summary>The time it had left when it stopped to wait for the person.</summary>
    public TimeSpan? Remaining { get; set; }
    /// <summary>Whether the app has been asked to look into it for being overdue (once).</summary>
    public bool Overdue { get; set; }
    public string? Summary { get; set; }
    /// <summary>A review's verdict: clean or findings. Never assumed.</summary>
    public string? Verdict { get; set; }
    public string? OutputCommit { get; set; }
    public string Status { get; set; } = AttemptStatus.Reserved;
    public string? Error { get; set; }
}

/// <summary>Something a worker needs from the person before it can go on. Its task stays the worker's meanwhile.</summary>
internal sealed class EngineeringQuestion
{
    public const string Open = "open", Answered = "answered", Withdrawn = "withdrawn";

    public string QuestionId { get; set; } = "";
    public string AttemptId { get; set; } = "";
    public string Text { get; set; } = "";
    public string Status { get; set; } = Open;
    public string? Answer { get; set; }
    public DateTime AskedAt { get; set; }
    public DateTime? AnsweredAt { get; set; }
}

/// <summary>Something for the app to do outside the run's state (start a session, combine commits), noted before it's done so it's done once.</summary>
internal sealed class EngineeringOperation
{
    public const string Launch = "launch", Integrate = "integrate", Verify = "verify", Reconcile = "reconcile", Stop = "stop";
    public const string PendingState = "pending", Done = "done";

    public string OperationId { get; set; } = "";
    public string Kind { get; set; } = "";
    public string AttemptId { get; set; } = "";
    public string State { get; set; } = PendingState;
}

/// <summary>What a request was answered, kept so the same request sent again (a dropped connection) gets the same answer and changes nothing.</summary>
internal sealed class EngineeringReceipt
{
    /// <summary>What was asked, as text: the same id with another body is refused.</summary>
    public string Body { get; set; } = "";
    public EngineeringResult Result { get; set; } = new();
}

/// <summary>The answer to a command: done, or refused with a code an agent can act on and words for a person.</summary>
internal sealed class EngineeringResult
{
    public bool Ok { get; set; } = true;
    public string? Code { get; set; }
    public string? Message { get; set; }
    /// <summary>What the command made or concerned: a task, an attempt, a question; for a claim that lost, who has the task.</summary>
    public string? TaskId { get; set; }
    public string? AttemptId { get; set; }
    public string? QuestionId { get; set; }
    public string? OwnerId { get; set; }
    /// <summary>For an accepted plan: its labels and the ids they were given.</summary>
    public Dictionary<string, string>? TaskIds { get; set; }
    /// <summary>Everything wrong with a plan that was refused.</summary>
    public List<string>? Errors { get; set; }
    /// <summary>The run's version once the command was applied.</summary>
    public int Version { get; set; }

    public static EngineeringResult Refused(string code, string message) => new() { Ok = false, Code = code, Message = message };
}

/// <summary>A run: the goal, who may take part, the plan as a graph of tasks, every attempt at them, and what's left for the app to do.</summary>
internal sealed class EngineeringRun
{
    public const int CurrentSchema = 1;

    public static readonly JsonSerializerOptions Json = Workflow.Json;

    public int SchemaVersion { get; set; } = CurrentSchema;
    public string RunId { get; set; } = "";
    public string LeadSessionId { get; set; } = "";
    /// <summary>The repository it works in, and the commit everything starts from, in full.</summary>
    public string RepoIdentity { get; set; } = "";
    public string BaseCommit { get; set; } = "";
    public string Goal { get; set; } = "";
    public List<string> Constraints { get; set; } = [];
    /// <summary>Goes up with each accepted plan; a plan sent against an older one is refused.</summary>
    public int PlanRevision { get; set; }
    /// <summary>Goes up with every change, so whoever watches can tell what it has seen.</summary>
    public int Version { get; set; }
    public string Phase { get; set; } = RunPhase.Planning;
    /// <summary>Whether ready tasks are handed out by themselves; otherwise workers claim them.</summary>
    public bool AutoAssign { get; set; } = true;
    public EngineeringLimits Limits { get; set; } = new();
    public List<EngineeringRole> Roles { get; set; } = [];
    public List<EngineeringWorker> Workers { get; set; } = [];
    public List<EngineeringTask> Tasks { get; set; } = [];
    public List<EngineeringAttempt> Attempts { get; set; } = [];
    public List<EngineeringQuestion> Questions { get; set; } = [];
    public List<EngineeringOperation> Operations { get; set; } = [];
    public Dictionary<string, EngineeringReceipt> Receipts { get; set; } = [];

    public EngineeringRole? Role(string id) => Roles.FirstOrDefault(r => r.Id == id);
    public EngineeringTask? TaskOf(string? id) => Tasks.FirstOrDefault(t => t.Id == id);
    public EngineeringAttempt? Attempt(string? id) => Attempts.FirstOrDefault(a => a.AttemptId == id);
    public EngineeringWorker? Worker(string? id) => Workers.FirstOrDefault(w => w.Id == id);

    /// <summary>The attempt a worker has under way, if any: it has at most one.</summary>
    public EngineeringAttempt? ActiveOf(string workerId) => Attempts.FirstOrDefault(a => a.WorkerId == workerId && AttemptStatus.Active(a.Status));

    /// <summary>A copy to try a change on: the run itself is only replaced once the change is whole.</summary>
    public EngineeringRun Copy() => JsonSerializer.Deserialize<EngineeringRun>(JsonSerializer.Serialize(this, Json), Json)!;
}
