using System.Text.Json;
using LlamaTree.Teams.Engineering.ApplicationTests;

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
    /// <summary>Every task is accepted, every review clean, and the agreed checks passed on the very candidate that was reviewed.</summary>
    public const string Verified = "verified";
    /// <summary>As verified, but for something the person accepted as it is (a failed check, a finding), kept with their reason.</summary>
    public const string AcceptedWithException = "acceptedWithException";

    /// <summary>
    /// Only ever shown, never what a run's rules go by: the run is over with a result, as <see cref="Verified"/> says
    /// of its tasks, and the result is not called verified (no review was requested; a review found nothing without
    /// the guard its role requires; what the checks rest on is less than verified needs). What the result is called
    /// is the decision's to say (<see cref="ResultDecision"/>); this keeps the run's state from saying more than that.
    /// </summary>
    public const string NotVerified = "finishedNotVerified";

    /// <summary>The run is over, one way or another, and has no more claim on its sessions.</summary>
    public static bool Over(string status) => status is Verified or AcceptedWithException or Cancelled;

    /// <summary>
    /// The run's state as every place shows it (the window, the lead's tool, the record): <paramref name="status"/>,
    /// but for a run that is over with a result that isn't called verified (<paramref name="label"/>, a
    /// <see cref="ResultLabel"/>), which is shown as <see cref="NotVerified"/> and never as "verified".
    /// </summary>
    public static string Shown(string status, string label) => status == Verified && label != ResultLabel.Verified ? NotVerified : status;
}

internal static class TaskKind
{
    /// <summary>An agent changes files in a worktree of its own.</summary>
    public const string Implementation = "implementation";
    /// <summary>An agent reads the combined result and gives a verdict.</summary>
    public const string Review = "review";
    /// <summary>The app combines the pieces into one candidate; the app runs the approved checks on it. No agent does these.</summary>
    public const string Integration = "integration", Verification = "verification";
    /// <summary>
    /// An agent mends the candidate after its checks failed or a reviewer found something: in a worktree of its own, from
    /// the candidate exactly. What it hands in is the next candidate, checked and reviewed afresh. Added by the app, never by a plan.
    /// </summary>
    public const string Fix = "fix";
    /// <summary>
    /// An agent reads what would land on a branch that moved (the run's result combined with it, a commit of its own)
    /// and gives a verdict: asked for by the person once the run has a result, for one go at landing
    /// (<see cref="EngineeringTask.LandingId"/>). It is given out, started and handed in as a review is, and settles
    /// nothing about the run's own result: the run stays over while it is made.
    /// </summary>
    public const string CombinedReview = "combinedReview";

    public static bool ByHost(string kind) => kind is Integration or Verification;
    /// <summary>Whether a task of this kind reads and changes nothing: a review of the candidate, or of what would land.</summary>
    public static bool Reads(string kind) => kind is Review or CombinedReview;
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

    /// <summary>
    /// Whether a worker's hand-in is still to be frozen: it has handed in work that changes files, and LlamaTree has
    /// not yet kept its folder as a commit. Its folder is its own meanwhile, and nothing is its result.
    /// </summary>
    public static bool CapturePending(EngineeringAttempt a) => a is { Status: Submitted, FrozenCommit: null };

    /// <summary>
    /// Whether a worker's hand-in is frozen and waits for the worker to confirm it: the commit is kept, and becomes the
    /// task's result only when the worker sends back the token it was given for exactly that commit and tree.
    /// </summary>
    public static bool Frozen(EngineeringAttempt a) => a is { Status: Submitted, FrozenCommit: not null, FrozenTree: not null };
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
    /// <summary>Times the app has the candidate mended by itself after failed checks or a reviewer's findings, before it's left to the person.</summary>
    public int FixRounds { get; set; } = 2;
    /// <summary>Times the lead may change the plan once the run has one.</summary>
    public int Replans { get; set; } = 3;
    /// <summary>
    /// Whether someone who writes keeps their session from one task to the next: it's given its next task where it
    /// is, with its folder put at the commit that task starts from. A reviewer's never is: each review is a fresh one.
    /// </summary>
    public bool KeepSessions { get; set; } = true;
    /// <summary>
    /// Whether the run keeps its reviews independent: while a review of the candidate is still to come in, nothing goes
    /// to a reviewer from anyone who wrote or from the lead (see <see cref="ReviewContact"/>), by a message or by an
    /// answer to a request between tasks. Off unless the person asked for it: then only two reviewers are kept apart.
    /// </summary>
    public bool IndependentReview { get; set; }
    /// <summary>
    /// How many goes at the checks the run may make to look for the tasks a failure comes from (<see cref="FailureIsolation"/>),
    /// all its diagnoses together. 0: it doesn't look. None of them is a go a result rests on.
    /// </summary>
    public int DiagnosticGoes { get; set; } = 8;
    /// <summary>
    /// How many writers work at once (<see cref="RunMode"/>): "auto", "one" or "team". A run kept before there were
    /// modes says nothing here and is a team, with the limits it has. (Format 4.)
    /// </summary>
    public string Mode { get; set; } = RunMode.Team;
    /// <summary>
    /// The run's budget, where the person chose one when it started (<see cref="RunBudget"/>): tokens as the usage
    /// ledger counts them, and minutes by the clock from when the run began. Null: none of that kind. Reached, no new
    /// work is given out and the run is the person's to decide on. (Format 4.)
    /// </summary>
    public long? TokenBudget { get; set; }
    public int? BudgetMinutes { get; set; }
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
    /// <summary>For a <see cref="TaskKind.CombinedReview"/>: the go at landing whose combined commit it is a review of.</summary>
    public string? LandingId { get; set; }
    /// <summary>
    /// For a task that mends a failure LlamaTree isolated: the workers who wrote the tasks concerned, who are offered it
    /// first. Anyone its roles allow takes it when none of them is there and free. Null otherwise.
    /// </summary>
    public List<string>? OfferFirst { get; set; }
    /// <summary>The commit that holds its accepted result, which the tasks that depend on it start from.</summary>
    public string? OutputCommit { get; set; }
    /// <summary>Why it's ready and not started, or failed, in words for the board.</summary>
    public string? Note { get; set; }
    /// <summary>The person's reason for accepting it as it is, though a check failed or a reviewer found something.</summary>
    public string? Exception { get; set; }
    /// <summary>
    /// What exactly that reason was given for: the task as the person was shown it when they accepted it (the go at
    /// it, the commit, the checks' results or the review). Null with no <see cref="Exception"/>, and in a run kept
    /// before this was noted: then what was accepted is known by the task alone.
    /// </summary>
    public DecisionBinding? ExceptionFor { get; set; }
    /// <summary>When it was accepted. Null as <see cref="ExceptionFor"/> is.</summary>
    public DateTime? ExceptionAt { get; set; }
}

/// <summary>
/// Something the person accepted as it was (a failed check, a reviewer's finding) that no longer stands, because the
/// candidate it was accepted for was sent back to be mended or the plan was changed: kept as what was decided then,
/// with what it was decided on, and never applied to the candidate that came after.
/// </summary>
internal sealed class SupersededDecision
{
    /// <summary>The task it was about, by id and by its title as it was.</summary>
    public string TaskId { get; set; } = "";
    public string What { get; set; } = "";
    /// <summary>The person's reason, as they wrote it.</summary>
    public string Reason { get; set; } = "";
    /// <summary>What exactly it was given for, as the person was shown it (see <see cref="EngineeringTask.ExceptionFor"/>). Null where that wasn't noted.</summary>
    public DecisionBinding? For { get; set; }
    /// <summary>When it was accepted. Null where that wasn't noted.</summary>
    public DateTime? At { get; set; }
    /// <summary>When it stopped standing, and why, in words for the person.</summary>
    public DateTime SupersededAt { get; set; }
    public string Why { get; set; } = "";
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
    /// <summary>
    /// The session started for this go, once there is one. A worker's place is kept from task to task, its session
    /// isn't: so what a session may see and hand in is the go it was started for, never the next one its place is given.
    /// </summary>
    public string? SessionId { get; set; }
    /// <summary>The commits it starts from: the run's base, or the accepted outputs of what it depends on (several are combined first).</summary>
    public List<string> InputCommits { get; set; } = [];
    /// <summary>The worktree made for it, and the one commit it was checked out at (several inputs are combined first).</summary>
    public string? Worktree { get; set; }
    public string? StartCommit { get; set; }
    /// <summary>For a review whose session was started so that it can't change files: how, in words. Null when it was only told not to.</summary>
    public string? Guard { get; set; }
    /// <summary>For a review: whether its folder was compared with what it was given once it had handed in, and found the same.</summary>
    public bool FolderUnchanged { get; set; }
    /// <summary>
    /// What this go was started with: what its role required of the AI, which of the run's AIs was used, what was asked
    /// of it and what the launch gave, and any fallback (<see cref="ProviderChoice"/>). Null where that wasn't noted:
    /// a run kept before it was, or a go no session was started for. (Format 4.)
    /// </summary>
    public LaunchRecord? Launch { get; set; }
    /// <summary>Known only to the worker it was given to: a result must carry it.</summary>
    public string HandoffId { get; set; } = "";
    /// <summary>When its task became ready to be given out for this go. Null when that isn't known (a run kept before this was noted, or a task given by hand before it was ready).</summary>
    public DateTime? ReadyAt { get; set; }
    public DateTime ReservedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    /// <summary>When it was handed in.</summary>
    public DateTime? SubmittedAt { get; set; }
    /// <summary>When it was over, however it ended (accepted, failed, interrupted, taken back). Null while it is under way, and in a run kept before this was noted: not known.</summary>
    public DateTime? EndedAt { get; set; }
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
    /// <summary>The tree of <see cref="OutputCommit"/>: the files themselves, whatever commit holds them. Null when not noted (a run kept before it was, or a review).</summary>
    public string? OutputTree { get; set; }
    /// <summary>
    /// For a worker that changes files and has handed in: the commit LlamaTree froze its folder as, kept under the
    /// run's ref for this attempt, and that commit's tree. Set once and never changed: a hand-in sent again is offered
    /// this very commit, never the folder as it has become since. It is not the result until the worker has confirmed
    /// it (<see cref="ConfirmResult"/>); then <see cref="OutputCommit"/> and <see cref="OutputTree"/> are these.
    /// Null while the folder is still to be frozen (<see cref="AttemptStatus.CapturePending"/>), and for a review.
    /// </summary>
    public string? FrozenCommit { get; set; }
    public string? FrozenTree { get; set; }
    /// <summary>
    /// What the folder was read as inside the worker's own call to hand in, before that call was noted or answered:
    /// the only commit and tree that can be frozen for the hand-in. Null for a hand-in made without that (by an
    /// earlier LlamaTree), which is never frozen from the folder as it has become since.
    /// </summary>
    public string? PreparedCommit { get; set; }
    public string? PreparedTree { get; set; }
    /// <summary>The files that differ in what was frozen from where the task started (the first of them), and how many in all. Null where that wasn't read.</summary>
    public List<string>? FrozenChanged { get; set; }
    public int? FrozenChangedCount { get; set; }
    /// <summary>When the folder was frozen.</summary>
    public DateTime? FrozenAt { get; set; }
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

/// <summary>What one go at a profile of checks came to (see <see cref="CheckRunner"/>).</summary>
internal static class CheckOutcome
{
    public const string Passed = "passed";
    /// <summary>A check failed on the candidate.</summary>
    public const string Failed = "failed";
    /// <summary>It fails on the candidate, and on the commit the run started from too: not this run's doing, and still not passing.</summary>
    public const string ExistingFailure = "existingFailure";
    /// <summary>Nothing can be said: a tool is missing, it ran out of time, no tests ran, or the checks changed the files they were checking.</summary>
    public const string Incomplete = "incomplete";
    /// <summary>
    /// It fails on the candidate, and the commit the run started from doesn't pass either, though not in a way that can
    /// be told to be the same: it stops at an earlier step there, or the step says something else, or couldn't be run.
    /// Not passing, and whether it's this run's doing isn't known.
    /// </summary>
    public const string UnclassifiedFailure = "unclassifiedFailure";
    /// <summary>
    /// The checks ended well, having run fewer tests than they ran on the commit the run started from: tests were
    /// removed or are no longer found. That may be meant; it isn't taken as a pass without the person saying so.
    /// </summary>
    public const string FewerTests = "fewerTests";
}

/// <summary>
/// What one set of checks came to before any work was handed in, on the commit the run started from: whether they pass
/// there at all, how many tests they ran, and whether they notice a source file being broken.
/// </summary>
internal sealed class PreflightCheck
{
    public string ProfileId { get; set; } = "";
    public int ProfileVersion { get; set; }
    /// <summary>How the checks came out on the starting commit as it is (a <see cref="CheckOutcome"/>).</summary>
    public string Outcome { get; set; } = CheckOutcome.Incomplete;
    public string? Note { get; set; }
    public int? Tests { get; set; }
    public string? LogRef { get; set; }
    /// <summary>The file that was broken in a copy to see whether the checks notice; null when none was tried.</summary>
    public string? Broke { get; set; }
    /// <summary>What this go was for (<see cref="CheckPurpose.Baseline"/>). Null in a run kept before this was noted.</summary>
    public string? Purpose { get; set; }
    /// <summary>
    /// How long the go waited for something another go at some checks was using (<see cref="CheckProfile.Resources"/>),
    /// and what for. Null when not known: a run kept before this was noted, or a result taken over from an earlier
    /// trying and not run again. Never "didn't wait": that is 0.
    /// </summary>
    public long? WaitedMs { get; set; }
    public string? WaitedFor { get; set; }
    /// <summary>Whether the checks stopped passing with that file broken. Null when it wasn't tried, or couldn't be told.</summary>
    public bool? Noticed { get; set; }
    public string? BrokenLogRef { get; set; }
    /// <summary>
    /// Every time a file was broken on purpose for these checks, in the order they were tried, each with its own
    /// output. Null in a run kept before each was noted: then <see cref="Broke"/> and <see cref="BrokenLogRef"/> are
    /// all that is known (see <see cref="EngineeringLogs.Probes(PreflightCheck, string)"/>).
    /// </summary>
    public List<EngineeringProbe>? Probes { get; set; }
    /// <summary>
    /// For each step, whether it itself stopped ending well with that file broken (the later ones were run all the
    /// same): null for one that wasn't seen either way. Null in a run kept before this was noted.
    /// </summary>
    public List<bool?>? NoticedSteps { get; set; }
    /// <summary>What each step did on the starting commit as it is, every step run whether or not an earlier one failed. Null when not known.</summary>
    public List<StepEvidence>? Steps { get; set; }
    /// <summary>The tree and the machine it was run on: it stands for no other.</summary>
    public string? Tree { get; set; }
    public string? EnvironmentId { get; set; }
    /// <summary>
    /// Which rules read what the checks showed here (<see cref="CheckPolicy.Version"/> then), as
    /// <see cref="EngineeringEvidence.PolicyVersion"/> says of a result: a run that isn't over holds nothing against
    /// one read by earlier rules, and tries the checks there again. 1 in a run kept before this was noted.
    /// </summary>
    public int PolicyVersion { get; set; } = CheckPolicy.Version;
    /// <summary>Why there is nothing here to compare with, when the checks couldn't be tried at all (LlamaTree's own trouble, not the checks').</summary>
    public string? Unavailable { get; set; }
}

/// <summary>
/// One time a file was broken on purpose in a copy of a commit and the checks run on that copy, every step of them, to
/// see which steps notice: which file, what the go came to, what each step did, and where what it printed is kept.
/// </summary>
internal sealed class EngineeringProbe
{
    /// <summary>Its own id, which tells it from every other try of the run.</summary>
    public string Id { get; set; } = "";
    /// <summary>Which try it was for its checks on that commit: 1, then 2.</summary>
    public int Number { get; set; } = 1;
    /// <summary>The file that was made into nonsense, from the top of the repository.</summary>
    public string File { get; set; } = "";
    /// <summary>The commit the copy was made of.</summary>
    public string Commit { get; set; } = "";
    /// <summary>What the checks as a whole came to on the copy (a <see cref="CheckOutcome"/>): failed is what a check that reads the copy should come to.</summary>
    public string Outcome { get; set; } = CheckOutcome.Incomplete;
    /// <summary>The artifact holding what the checks printed on the copy. Null when it couldn't be kept, which <see cref="Note"/> then says.</summary>
    public string? LogRef { get; set; }
    public string? Note { get; set; }
    /// <summary>Whether a step that runs tests stopped before any test ran.</summary>
    public bool BeforeTests { get; set; }
    /// <summary>What each step did on the copy. Empty when that wasn't noted (a run kept before each try was).</summary>
    public List<ProbeStep> Steps { get; set; } = [];
    public DateTime? At { get; set; }
}

/// <summary>What one step of the checks did on a copy with a file broken on purpose.</summary>
internal sealed class ProbeStep
{
    /// <summary>Its place among the checks' steps, from 0.</summary>
    public int Step { get; set; }
    public string Command { get; set; } = "";
    /// <summary>The check row it is (<see cref="CheckStep.Id"/>), when rows have ids.</summary>
    public string? CheckId { get; set; }
    public bool Ran { get; set; }
    /// <summary>What it came to there (a <see cref="StepOutcome"/>); null when it didn't run to its end.</summary>
    public string? Outcome { get; set; }
    /// <summary>Whether it itself stopped ending well, or ran fewer tests: it reads the copy. Null when that couldn't be seen.</summary>
    public bool? Noticed { get; set; }
    /// <summary>
    /// Whether it stopped with no test run: it read the copy, and its tests were never reached, so nothing is shown of
    /// where they take their code from. Null in a run kept before this was noted for each step: then the try's own
    /// <see cref="EngineeringProbe.BeforeTests"/> is all that is known.
    /// </summary>
    public bool? BeforeTests { get; set; }
}

/// <summary>How a step's tests are known.</summary>
internal static class Counting
{
    /// <summary>From a report file the step wrote: each test by name, with what became of it.</summary>
    public const string Report = "report";
    /// <summary>From names the step printed.</summary>
    public const string Names = "names";
    /// <summary>From a number the step printed: how many, and not which.</summary>
    public const string Count = "count";
}

/// <summary>What one step of a go at the checks did, and what it showed about the tests it ran.</summary>
internal sealed class StepEvidence
{
    public int Step { get; set; }
    public string Command { get; set; } = "";
    /// <summary>Whether the step is there to run tests.</summary>
    public bool Tests { get; set; }
    /// <summary>Whether it ran to its end. False: an earlier step stopped the go, it isn't installed, or its time ran out.</summary>
    public bool Ran { get; set; }
    public int? ExitCode { get; set; }
    public long DurationMs { get; set; }
    /// <summary>Tests that ran to a result (passed or failed); null when nothing says.</summary>
    public int? Executed { get; set; }
    public int? Passed { get; set; }
    public int? Failed { get; set; }
    public int? Skipped { get; set; }
    /// <summary>How that is known (a <see cref="Counting"/>); null when it isn't.</summary>
    public string? Counted { get; set; }
    /// <summary>The artifact naming each test (see <see cref="TestCount.NamesText"/>): a line each, "+" passed, "-" failed, "~" skipped, then all of its name. Null when only a count is known.</summary>
    public string? NamesRef { get; set; }
    /// <summary>Why its report or count can't be relied on (none written, one from before the step, one that can't be read or isn't whole).</summary>
    public string? Problem { get; set; }
    /// <summary>Whether part of what it printed was dropped for length.</summary>
    public bool Truncated { get; set; }
    /// <summary>Whether a line it printed was too long to keep whole and was shortened.</summary>
    public bool Clipped { get; set; }
    /// <summary>
    /// What the step came to, from its exit code and what it showed of its tests together (a <see cref="StepOutcome"/>):
    /// <see cref="ExitCode"/> stays what the command itself ended with. Null in a run kept before this was noted.
    /// </summary>
    public string? Outcome { get; set; }
    /// <summary>Where its exit code and its report don't agree (ended with 0 and lists a failure, or ended badly and lists none), in words; else null.</summary>
    public string? Conflict { get; set; }
    /// <summary>Why its tests are known by number only though it showed each of them (too many to keep by name, or the names couldn't be kept); else null.</summary>
    public string? CountOnlyWhy { get; set; }
    /// <summary>A file outside the copy that the runner said it tested, when it says: the step tested something else.</summary>
    public string? Elsewhere { get; set; }
    /// <summary>Whether the runner named what it tested, all of it inside the copy.</summary>
    public bool InCopy { get; set; }
    /// <summary>The folder the run was started in, when what the step printed names it; else null.</summary>
    public string? Mentioned { get; set; }
    /// <summary>
    /// Where the step's tests took their code from, as four facts kept apart (built, tests ran, code loaded, behaviour
    /// covered): from what its processes loaded where that is observed, else from files broken in a copy. Null where
    /// nothing was looked at, and in a run kept before this was noted.
    /// </summary>
    public StepOrigin? Origin { get; set; }
}

/// <summary>
/// What one session used for a run, in tokens, from its agent's own transcript. A worker's session is the run's from
/// its first word; the lead's was there before, so it's counted from when the run first looked at it.
/// </summary>
internal sealed class EngineeringUsage
{
    public string Session { get; set; } = "";
    /// <summary>Its role in the run ("Writer", "Reviewer"), or "Lead".</summary>
    public string Role { get; set; } = "";
    /// <summary>Its agent's name, when known.</summary>
    public string? Agent { get; set; }
    public bool Lead { get; set; }
    /// <summary>Used for this run: sent to the model (what was read from its cache included, and counted apart), and written by it.</summary>
    public long Sent { get; set; }
    public long Cached { get; set; }
    public long Written { get; set; }
    /// <summary>Its conversation's totals when last read, which the next reading is measured from.</summary>
    public long SeenSent { get; set; }
    public long SeenCached { get; set; }
    public long SeenWritten { get; set; }
    public DateTime At { get; set; }
}

internal sealed class EngineeringPreflight
{
    /// <summary>Its own id: a result judged against it says which. Null in a run kept before this was noted.</summary>
    public string? Id { get; set; }
    /// <summary>Where the plan's tasks may write, which the file broken on purpose was picked from: other scopes, another file.</summary>
    public string? Scopes { get; set; }
    public int PlanRevision { get; set; }
    public DateTime At { get; set; }
    public List<PreflightCheck> Checks { get; set; } = [];
}

/// <summary>One command of a check: the program and its arguments apart, never a line for a shell to read.</summary>
internal sealed class CheckStep
{
    /// <summary>
    /// Its own id among the run's checks, which stays the same whatever its command says and wherever it stands in the
    /// list: two rows with the same command are two checks. Null in a run kept before rows had ids.
    /// </summary>
    public string? Id { get; set; }
    public string Executable { get; set; } = "";
    public List<string> Arguments { get; set; } = [];
    public int TimeoutSeconds { get; set; } = 600;
    /// <summary>
    /// How to read from its output how many tests ran: a pattern whose first group is a number (each match is added
    /// up). Without one, its output isn't looked at for that.
    /// </summary>
    public string? CountPattern { get; set; }
    /// <summary>
    /// Whether this step is there to run tests. One that is must be seen, in its own output, to have run at least one:
    /// a test command that finds no tests ends as if all was well, and a count from another step doesn't stand in for it.
    /// </summary>
    public bool Tests { get; set; }
    /// <summary>The fewest tests a step that is there to run tests must be seen to run.</summary>
    public int MinTests { get; set; } = 1;
    /// <summary>A pattern whose first group is the name of a test that ran: each match is one test, known by name.</summary>
    public string? NamePattern { get; set; }
    /// <summary>The kind of report file the step writes (<see cref="TestReports.Trx"/>, <see cref="TestReports.JUnit"/>); null: none.</summary>
    public string? Report { get; set; }
    /// <summary>Where it writes it, from the top of the copy; * stands for any part of a file's name. The step must write it itself, each go.</summary>
    public string? ReportPath { get; set; }
    /// <summary>
    /// How many report files the step writes each go, when the person says (its shards: a runner that splits its tests
    /// over several processes writes one each). A go that wrote another number isn't relied on. Null: not said, and
    /// every file it wrote at <see cref="ReportPath"/> is read, however many.
    /// </summary>
    public int? ReportFiles { get; set; }
    /// <summary>
    /// For a step that runs Python or Node tests: the application's module (Python) or specifier (Node) whose place the
    /// step's own interpreter is asked for (<see cref="ModuleProbe"/>, a preview). Null: not asked.
    /// </summary>
    public string? OriginModule { get; set; }

    /// <summary>Whether anything says how this step's tests are to be known.</summary>
    public bool Countable => CountPattern != null || NamePattern != null || Report != null;

    /// <summary>
    /// Whether the command looks like one that runs tests through something LlamaTree can't read the result of by
    /// itself (<c>npm test</c>, <c>go test</c>, <c>mvn test</c>, <c>make test</c>): the person is asked which it is.
    /// </summary>
    public bool LooksLikeTests()
    {
        var program = Path.GetFileNameWithoutExtension(Executable).ToLowerInvariant();
        var words = Arguments.Select(a => a.ToLowerInvariant()).ToList();
        // Wide on purpose: being asked once too often costs a click, and not being asked lets a command that ran no test pass.
        static bool Hints(string w) => w.Contains("test") || w.Contains("spec") || w is "t" or "check" or "verify" or "ci"
            || w is "mocha" or "jest" or "vitest" or "ava" or "tap" or "karma" or "cypress" or "playwright" or "phpunit" or "ctest" or "behave" or "cucumber" or "nose2" or "tox" or "nox";
        return Hints(program) || words.Any(Hints);
    }

    /// <summary>
    /// Marks the step as one that runs tests when its command is a test runner LlamaTree knows how to read
    /// (<c>dotnet test</c>, pytest, <c>cargo test</c>, jest, vitest), with how its output says how many passed. Any
    /// other command is left as it is: it passes by its exit code alone.
    /// </summary>
    public CheckStep Recognised()
    {
        var program = Path.GetFileNameWithoutExtension(Executable).ToLowerInvariant();
        string? Arg(int i) => Arguments.Count > i ? Arguments[i].ToLowerInvariant() : null;
        var pattern = program switch
        {
            // VSTest: "Passed!  - Failed: 0, Passed: 30, ..."; Microsoft.Testing.Platform: "... succeeded: 30, ...".
            "dotnet" when Arg(0) is "test" or "vstest" => @"(?i)\b(?:passed|succeeded):\s*(\d+)",
            "pytest" or "py.test" => @"\b(\d+) passed\b",
            "python" or "python3" or "py" when Arg(0) == "-m" && Arg(1) == "pytest" => @"\b(\d+) passed\b",
            "uv" or "poetry" or "pipenv" or "hatch" when Arg(0) == "run" && (Arg(1) is "pytest" or "py.test" || (Arg(1) is "python" or "python3" && Arg(2) == "-m" && Arg(3) == "pytest")) => @"\b(\d+) passed\b",
            // Node's own runner: "# pass 3" (TAP) or "ℹ pass 3" (spec).
            "node" when Arguments.Any(a => a == "--test") => @"(?m)^(?:# |ℹ )pass (\d+)",
            "cargo" when Arg(0) is "test" or "nextest" => @"(?:test result: \w+\. |\b)(\d+) (?:tests run: \d+ )?passed\b",
            "jest" or "vitest" => @"(?m)^\s*Tests:?\s+.*?(\d+) passed",
            "npx" or "pnpm" or "yarn" when Arg(0) is "jest" or "vitest" => @"(?m)^\s*Tests:?\s+.*?(\d+) passed",
            _ => null,
        };
        if (pattern != null) (Tests, CountPattern) = (true, pattern);
        return this;
    }
}

/// <summary>A named set of checks the person approved for the run. A model can ask for one by name; it can't add to it.</summary>
internal sealed class CheckProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Goes up when its steps change: a result under an older one says nothing about this one.</summary>
    public int Version { get; set; } = 1;
    public List<CheckStep> Steps { get; set; } = [];
    /// <summary>
    /// What these checks use that can't be used twice at once (a database, a port), each by a name the person gives
    /// it: a go waits its turn for each, whichever run it belongs to. None: goes may overlap.
    /// </summary>
    public List<string> Resources { get; set; } = [];
    /// <summary>Whether a go in which no test was seen to run counts as nothing (incomplete) rather than a pass. Needs a step with a <see cref="CheckStep.CountPattern"/>.</summary>
    public bool RequireTests { get; set; }
}

/// <summary>What a profile of checks came to on one exact candidate. It says nothing about any other commit, plan, profile version or machine.</summary>
internal sealed class EngineeringEvidence
{
    public string EvidenceId { get; set; } = "";
    /// <summary>The run the checks were run for. A result is kept only by that run. Null in a run kept before this was noted, and for a result nobody ran (a test's).</summary>
    public string? RunId { get; set; }
    public string ProfileId { get; set; } = "";
    public int ProfileVersion { get; set; }
    public string CandidateCommit { get; set; } = "";
    public string TreeId { get; set; } = "";
    public int PlanRevision { get; set; }
    /// <summary>The go at the checks it was recorded for. Null in a run kept before this was noted.</summary>
    public string? AttemptId { get; set; }
    /// <summary>The machine and tools it ran with, as a short fingerprint.</summary>
    public string EnvironmentId { get; set; } = "";
    /// <summary>
    /// The version of the rules it was judged by (<see cref="CheckPolicy.Version"/>). A run kept by a LlamaTree that
    /// didn't note this is given 1 when it is opened: a pass under older rules is said to be one, and never promoted.
    /// </summary>
    public int PolicyVersion { get; set; } = CheckPolicy.Version;
    public string Outcome { get; set; } = CheckOutcome.Incomplete;
    /// <summary>The exit code of the step that decided it; null when none ran to its end.</summary>
    public int? ExitCode { get; set; }
    /// <summary>How many tests were seen to run; null when nothing says.</summary>
    public int? Tests { get; set; }
    public long DurationMs { get; set; }
    /// <summary>What this go was for (a <see cref="CheckPurpose"/>): the candidate's own checks, or what would land. Null in a run kept before this was noted.</summary>
    public string? Purpose { get; set; }
    /// <summary>
    /// How long it waited for something another go at some checks was using (<see cref="CheckProfile.Resources"/>),
    /// the comparison run inside it included, and what for. Part of <see cref="DurationMs"/>. Null in a run kept
    /// before this was noted: not known, which is not "didn't wait" (that is 0).
    /// </summary>
    public long? WaitedMs { get; set; }
    public string? WaitedFor { get; set; }
    /// <summary>The artifact holding everything the checks printed.</summary>
    public string? LogRef { get; set; }
    /// <summary>What it came to, in words for the board.</summary>
    public string? Note { get; set; }
    public DateTime At { get; set; }
    /// <summary>What each step did. Null in a run kept before this was noted: not known.</summary>
    public List<StepEvidence>? Steps { get; set; }
    /// <summary>The commit a failure was compared with, when one was.</summary>
    public string? BaselineCommit { get; set; }
    /// <summary>The trying of the checks on the starting commit this was judged against (<see cref="EngineeringPreflight.Id"/>).</summary>
    public string? BaselineId { get; set; }
    /// <summary>Why it is what it is, a line for each thing that decided it or limits what it says.</summary>
    public List<string>? Reasons { get; set; }
    /// <summary>
    /// Why no copy with a file broken on purpose was made for this go, though it ended well: another of the run's sets
    /// of checks had already failed on the same commit, with its output kept, which decides what the checks come to
    /// whatever these would have shown. Null when they were made, or weren't called for. (Format 4.)
    /// </summary>
    public string? ProbesSkipped { get; set; }
    /// <summary>Tests that ran before and didn't run here, by name, as far as names are known (the first of them).</summary>
    public List<string>? Missing { get; set; }
    /// <summary>Whether the tests are known by how many only, and not which: the same number can be other tests.</summary>
    public bool? CountOnly { get; set; }
    /// <summary>For each step, whether it was seen to stop ending well with a source file broken (see <see cref="PreflightCheck.NoticedSteps"/>), as this was judged.</summary>
    public List<bool?>? NoticedSteps { get; set; }
    /// <summary>Whether, with the file broken, a step that runs tests stopped before any test ran: it read the copy, and its tests were never reached.</summary>
    public bool? NoticedBeforeTests { get; set; }
    /// <summary>The source file broken in a copy of this candidate to see which steps notice, when that was tried: "a, then b" when a second was tried after the first.</summary>
    public string? Broke { get; set; }
    /// <summary>What the checks printed with the last of those files broken. Each try's own output is in <see cref="Probes"/>.</summary>
    public string? BrokenLogRef { get; set; }
    /// <summary>
    /// Every time a file was broken on purpose in a copy of this candidate, in the order they were tried, each with
    /// its own output: a second try never takes the place of the first. Null in a run kept before each was noted:
    /// then <see cref="Broke"/> and <see cref="BrokenLogRef"/> are all that is known (see <see cref="EngineeringLogs.Probes(EngineeringEvidence)"/>).
    /// </summary>
    public List<EngineeringProbe>? Probes { get; set; }
    /// <summary>
    /// What the work changes of the things that judge it (its own assertions, skipped tests, filters, snapshots and
    /// runner settings), from its diff (<see cref="PatchFlags"/>): for the person and the reviewer to look at, and
    /// never by itself why a go isn't a pass. Empty: nothing was flagged. Null: the diff wasn't read, or couldn't be.
    /// </summary>
    public List<PatchFlag>? Flags { get; set; }

    /// <summary>Whether this is about exactly <paramref name="tree"/>, under this plan, this version of the profile and this environment. Anything else is stale.</summary>
    public bool Covers(string tree, int planRevision, CheckProfile profile, string environmentId) =>
        TreeId == tree && PlanRevision == planRevision && ProfileId == profile.Id && ProfileVersion == profile.Version && EnvironmentId == environmentId;
}

/// <summary>Something for the app to do outside the run's state (start a session, combine commits), noted before it's done so it's done once.</summary>
internal sealed class EngineeringOperation
{
    public const string Launch = "launch", Capture = "capture", Integrate = "integrate", Verify = "verify", Reconcile = "reconcile", Stop = "stop";
    /// <summary>Look for the tasks a failed go at the candidate's checks comes from. Noted for that go's attempt; what it finds is a diagnosis and never a result.</summary>
    public const string Diagnose = "diagnose";
    /// <summary>The run reached its budget with this go in hand: its session is stopped and what its folder holds is kept. (Format 4.)</summary>
    public const string Budget = "budget";
    public const string PendingState = "pending", Done = "done";

    public string OperationId { get; set; } = "";
    public string Kind { get; set; } = "";
    public string AttemptId { get; set; } = "";
    public string State { get; set; } = PendingState;
    /// <summary>
    /// What it was noted for: the plan as it stood, the task, and the one commit the attempt started from (when it is
    /// one). Whoever carries it out hands these back with what came of it, and a result for anything else is dropped.
    /// Null in a run kept before these were noted.
    /// </summary>
    public int? PlanRevision { get; set; }
    public string? TaskId { get; set; }
    public string? InputCommit { get; set; }
}

/// <summary>What a request was answered, kept so the same request sent again (a dropped connection) gets the same answer and changes nothing.</summary>
internal sealed class EngineeringReceipt
{
    /// <summary>What was asked, as text: the same id with another body is refused.</summary>
    public string Body { get; set; } = "";
    /// <summary>Who asked (a worker's id, or the lead), as LlamaTree knows them from their session. Null: kept before this was noted, and not known.</summary>
    public string? Actor { get; set; }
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
    /// <summary>
    /// For a decision of the person's that was refused because the task isn't as they were shown it (stale_decision),
    /// or said nothing of what it was made on (unbound_decision): the task as it is now, to be read and decided on again.
    /// </summary>
    public DecisionBinding? Current { get; set; }
    /// <summary>For a request between tasks (<see cref="TaskDecision"/>): its id in the run, and where it stands once the command was applied.</summary>
    public string? DecisionId { get; set; }
    public string? DecisionState { get; set; }
    /// <summary>The run's version once the command was applied.</summary>
    public int Version { get; set; }

    /// <summary>
    /// Whether a command that was refused changed the run all the same, so that it is to be saved: an answer to a
    /// request between tasks that came too late leaves the request marked as stale. Nothing else that is refused
    /// changes anything. Never kept.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Changed { get; set; }

    /// <summary>Whether this is the answer kept from the first time the same request was sent: the run wasn't changed for it. Never kept.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Replayed { get; set; }

    public static EngineeringResult Refused(string code, string message) => new() { Ok = false, Code = code, Message = message };
}

/// <summary>A stretch in which a run waited for the person to decide something: when it began, and when it went on (null while it waits).</summary>
internal sealed class DecisionWait
{
    public DateTime From { get; set; }
    public DateTime? To { get; set; }
}

/// <summary>A run: the goal, who may take part, the plan as a graph of tasks, every attempt at them, and what's left for the app to do.</summary>
internal sealed class EngineeringRun
{
    // 2: a pass rests on what each step did, which a LlamaTree writing 1 doesn't know to keep.
    // 3: checks have ids of their own, a pass says which rules gave it, what is still to be done says what it was
    //    noted for, and an answer already given says who asked: a LlamaTree writing 2 would drop all of these.
    // 4: the requests between tasks and what was decided on them, the choice to keep reviews independent, what each
    //    session used reading by reading, and each go at the checks with what it was for and how long it waited:
    //    a LlamaTree writing 3 would drop all of these. Format 4 has not been released, so what came after is under
    //    it too: the person's kept examples and what applying them came to, what a go flagged in the work's own tests,
    //    and a review of what would land on a branch that moved (a kind of task, and what a landing keeps of it).
    public const int CurrentSchema = 4;

    public static readonly JsonSerializerOptions Json = Workflow.Json;

    public int SchemaVersion { get; set; } = CurrentSchema;
    /// <summary>
    /// The format the run was in when this LlamaTree first opened it, when that was an earlier one: what such a run
    /// never noted is unknown, and is shown as unknown. Null for a run begun in this format.
    /// </summary>
    public int? UpgradedFrom { get; set; }
    public string RunId { get; set; } = "";
    public string LeadSessionId { get; set; } = "";
    /// <summary>The repository it works in, and the commit everything starts from, in full.</summary>
    public string RepoIdentity { get; set; } = "";
    public string BaseCommit { get; set; } = "";
    public string Goal { get; set; } = "";
    /// <summary>
    /// Set only for the run of a demonstration (<see cref="EngineeringDemo"/>): what every place that shows the run says of
    /// it first, that its sessions were scripted and its repository made for the occasion. Null for every other run.
    /// </summary>
    public string? Demo { get; set; }
    /// <summary>When the person started it. Null for a run kept before this was recorded.</summary>
    public DateTime? StartedAt { get; set; }
    public List<string> Constraints { get; set; } = [];
    /// <summary>Goes up with each accepted plan; a plan sent against an older one is refused.</summary>
    public int PlanRevision { get; set; }
    /// <summary>Goes up with every change, so whoever watches can tell what it has seen.</summary>
    public int Version { get; set; }
    /// <summary>How many times the candidate has been sent back to be mended.</summary>
    public int FixRound { get; set; }
    /// <summary>How many times the person had to step in: an answer, a task given out again, something accepted as it is, a mending asked for.</summary>
    public int Interventions { get; set; }
    /// <summary>When it came to its end (verified, accepted as it is, or stopped). Null while it's under way, and again if it's taken up after.</summary>
    public DateTime? EndedAt { get; set; }
    public string Phase { get; set; } = RunPhase.Planning;
    /// <summary>Whether ready tasks are handed out by themselves; otherwise workers claim them.</summary>
    public bool AutoAssign { get; set; } = true;
    public EngineeringLimits Limits { get; set; } = new();
    public List<EngineeringRole> Roles { get; set; } = [];
    /// <summary>The checks the person approved, fixed when the run starts.</summary>
    public List<CheckProfile> Checks { get; set; } = [];
    /// <summary>What the checks came to, every go kept.</summary>
    public List<EngineeringEvidence> Evidence { get; set; } = [];
    /// <summary>What was prepared to land on the person's branch, each time they asked; the last is the one that counts.</summary>
    public List<EngineeringLanding> Landings { get; set; } = [];
    /// <summary>
    /// The person's acceptance examples as they were kept for this run (<see cref="AcceptanceStore"/>), each version
    /// with its identity, oldest first: the last is the one the result is held to. The files themselves are outside
    /// the run and every worktree; this is what was recorded of them. Empty: the run has none, and nothing about
    /// behaviour is asked of it.
    /// </summary>
    public List<AcceptanceSet> Acceptance { get; set; } = [];
    /// <summary>
    /// Each time a version of the examples was applied to a commit (the starting commit, a candidate, a mended result,
    /// what would land), every one kept: which of them count is <see cref="AcceptanceRules.Judge"/>'s to say.
    /// </summary>
    public List<BehaviourEvidence> Behaviour { get; set; } = [];
    /// <summary>
    /// Each time a go at the candidate's checks failed: what LlamaTree found when it looked for the tasks the failure
    /// comes from, or why it didn't look. Never evidence, and read by no label. (Format 4, like the fields above.)
    /// </summary>
    public List<EngineeringDiagnosis> Diagnoses { get; set; } = [];
    /// <summary>
    /// How many writers may work at once under the run's mode and why (<see cref="WriterMode"/>), each time that
    /// changed, oldest first (the last <see cref="MaxModeChoices"/>): the last is what holds now. Said wherever the run
    /// is shown, and read by nothing that judges the result. Empty in a run nothing was asked of yet. (Format 4.)
    /// </summary>
    public List<ModeChoice> ModeChoices { get; set; } = [];
    /// <summary>Each time the run reached its budget, oldest first; the last, while the person hasn't raised it, is in force (<see cref="RunBudget.Stopped"/>). (Format 4.)</summary>
    public List<BudgetStop> BudgetStops { get; set; } = [];
    public const int MaxModeChoices = 30;
    /// <summary>The checks tried on the starting commit while the work is under way; null until that's done.</summary>
    public EngineeringPreflight? Preflight { get; set; }
    /// <summary>
    /// What each of the run's sessions has used, as its agent's own totals were read one reading after another
    /// (<see cref="UsageLedger"/>): a late or repeated reading adds nothing, a conversation that began again is
    /// counted on top, and a session whose agent doesn't say is here with nothing counted, which is unknown and not none.
    /// </summary>
    public List<SessionUsage> Ledger { get; set; } = [];
    /// <summary>
    /// What a LlamaTree writing format 3 or earlier kept of the sessions' use. Only read: opened, it is carried into
    /// <see cref="Ledger"/> and no longer written. Null in a run of this format.
    /// </summary>
    public List<EngineeringUsage>? Usage { get; set; }
    /// <summary>
    /// Each go at the checks, with what it was for (<see cref="CheckPurpose"/>), what it took and how long it waited
    /// for something shared. A run kept before these were noted has none for what it did then
    /// (<see cref="RunTimings.Kept"/> tells those from its evidence, as far as that goes).
    /// </summary>
    public List<CheckInvocation> CheckGoes { get; set; } = [];
    /// <summary>
    /// Each stretch the run stood waiting for the person to decide something (<see cref="RunStatus.NeedsDecision"/>),
    /// from when it came to wait to when it went on; the last one has no end while it still waits. A run kept before
    /// this was noted has none for the time before, which is then unknown.
    /// </summary>
    public List<DecisionWait> DecisionWaits { get; set; } = [];
    public List<EngineeringWorker> Workers { get; set; } = [];
    public List<EngineeringTask> Tasks { get; set; } = [];
    public List<EngineeringAttempt> Attempts { get; set; } = [];
    public List<EngineeringQuestion> Questions { get; set; } = [];
    /// <summary>
    /// The requests one task's owner put to another's, each with what became of it, oldest first. Changed only through
    /// <see cref="TaskDecisions"/>, inside the run's own turn; a message between sessions carries the news of one and
    /// never changes it. Empty in a run kept before these were.
    /// </summary>
    public List<TaskDecision> Decisions { get; set; } = [];
    /// <summary>
    /// What the person accepted as it was for a candidate that has since been sent back or planned anew, oldest first:
    /// history, shown in the run's record, and never what the result as it is now was accepted with (that is each
    /// task's own <see cref="EngineeringTask.Exception"/>).
    /// </summary>
    public List<SupersededDecision> SupersededDecisions { get; set; } = [];
    public List<EngineeringOperation> Operations { get; set; } = [];
    /// <summary>
    /// The answers already given, each under who asked and the id they gave (<see cref="ReceiptKey"/>): two workers that
    /// pick the same id don't meet. One kept before who asked was noted is under the bare id, with no
    /// <see cref="EngineeringReceipt.Actor"/>.
    /// </summary>
    public Dictionary<string, EngineeringReceipt> Receipts { get; set; } = [];

    /// <summary>
    /// What the run keeps of a linked pull request, of the scenarios approved for its running application with what was
    /// seen of them, and of the runs started to repair what it published: by reference only, and changed only through
    /// <see cref="ReferenceCommand"/>s in the run's own turn. Null on a run nothing of the kind was set up for, and so on
    /// every run kept before this was: it is then not written at all, asked nothing, and given credit for nothing.
    /// (Format 4, like the fields above; the part has a version of its own, <see cref="RunReferences.CurrentVersion"/>.)
    /// </summary>
    public RunReferences? References { get; set; }
    public PullRequests.RepairOrder? Repair { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] internal WorkflowDisplay Workflows { get; private set; } = new();
    public ApplicationHistory? Applications { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public ApplicationChecks? ApplicationChecks { get; set; }

    /// <summary>What an answer to <paramref name="actor"/>'s request <paramref name="requestId"/> is kept under.</summary>
    public static string ReceiptKey(string actor, string requestId) => actor + "|" + requestId;

    /// <summary>The answer <paramref name="actor"/> was given to its request <paramref name="requestId"/>, if one is kept.</summary>
    public EngineeringReceipt? Receipt(string actor, string requestId) => Receipts.GetValueOrDefault(ReceiptKey(actor, requestId)) is { } r && r.Actor == actor ? r : null;

    public EngineeringRole? Role(string id) => Roles.FirstOrDefault(r => r.Id == id);
    public EngineeringTask? TaskOf(string? id) => Tasks.FirstOrDefault(t => t.Id == id);
    public EngineeringAttempt? Attempt(string? id) => Attempts.FirstOrDefault(a => a.AttemptId == id);
    public EngineeringWorker? Worker(string? id) => Workers.FirstOrDefault(w => w.Id == id);

    /// <summary>The task whose result is the candidate: what the checks are run on (the combined pieces, or the latest mending of them). Null before there's a plan.</summary>
    public EngineeringTask? CandidateTask() => Tasks.FirstOrDefault(t => t.Kind == TaskKind.Verification) is { DependsOn.Count: 1 } checks ? TaskOf(checks.DependsOn[0]) : null;

    /// <summary>The session at work on <paramref name="attempt"/>, if one was started for it.</summary>
    public string? SessionOf(EngineeringAttempt attempt) => attempt.SessionId;

    /// <summary>The go under way that <paramref name="session"/> was started for, if any.</summary>
    public EngineeringAttempt? ActiveIn(string session) => Attempts.FirstOrDefault(a => a.SessionId == session && AttemptStatus.Active(a.Status));

    /// <summary>The attempt a worker has under way, if any: it has at most one.</summary>
    public EngineeringAttempt? ActiveOf(string workerId) => Attempts.FirstOrDefault(a => a.WorkerId == workerId && AttemptStatus.Active(a.Status));

    /// <summary>A copy to try a change on: the run itself is only replaced once the change is whole.</summary>
    public EngineeringRun Copy()
    {
        var copy = JsonSerializer.Deserialize<EngineeringRun>(JsonSerializer.Serialize(this, Json), Json)!;
        copy.ApplicationChecks = ApplicationChecks;
        copy.Workflows = Workflows;
        return copy;
    }
}
