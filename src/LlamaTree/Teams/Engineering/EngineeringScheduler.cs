using System.Text.Json;

namespace LlamaTree.Teams.Engineering;

/// <summary>Something that happened to a run, or that someone asks of it. One with a <see cref="RequestId"/> is answered once: sent again, it gets the same answer.</summary>
internal abstract record EngineeringCommand(string? RequestId = null);

/// <summary>The lead's plan, against the plan revision it was made for.</summary>
internal sealed record SubmitPlan(string RequestId, int ExpectedPlanRevision, PlanProposal Plan) : EngineeringCommand(RequestId);
/// <summary>A worker takes a ready task itself. The same step as being given it: one of two that ask wins.</summary>
/// <param name="ExpectedTaskVersion">
/// The task's version as the worker read it (engineering_status shows it on what is ready): a claim made against an
/// earlier state of the task loses. Null from a caller that doesn't say: the claim is for the task as it is now.
/// </param>
internal sealed record ClaimTask(string RequestId, string WorkerId, string TaskId, int? ExpectedTaskVersion = null) : EngineeringCommand(RequestId);
/// <summary>The worker an attempt was given to has read its brief: its time starts now.</summary>
internal sealed record Acknowledge(string AttemptId) : EngineeringCommand;
/// <summary>A worker needs something from the person before it can go on.</summary>
internal sealed record AskQuestion(string RequestId, string WorkerId, string AttemptId, string Text) : EngineeringCommand(RequestId);
/// <summary>The person's answer, given in the app.</summary>
internal sealed record AnswerQuestion(string QuestionId, string Text) : EngineeringCommand;
/// <summary>
/// A worker hands its result in: for a review, with its verdict, and that is the whole of it. For work that changes
/// files this is the first of two steps: LlamaTree freezes the folder as a commit it keeps (<see cref="Freeze"/>), and
/// nothing is the task's result until the worker has confirmed that commit (<see cref="ConfirmResult"/>).
/// </summary>
internal sealed record SubmitResult(string RequestId, string WorkerId, string TaskId, string AttemptId, string HandoffId, string Summary, string? Verdict = null) : EngineeringCommand(RequestId);
/// <summary>
/// A worker's hand-in (<paramref name="Hand"/>) together with what LlamaTree read of its session's process as it
/// handed in (<paramref name="Seen"/>), where the go's guard is counted: one change, saved once. So a guard seen to be
/// lost then is never kept apart from the review it is lost for: when the save fails neither is kept, and the
/// hand-in is refused. It is answered, and kept to be answered again, as the hand-in alone is: what was read is
/// LlamaTree's own, and no part of what the worker asked. A hand-in that is refused by the worker it is from still
/// leaves what was seen of its session kept.
/// </summary>
internal sealed record HandedIn(SubmitResult Hand, StartedWithout Seen) : EngineeringCommand;
/// <summary>
/// The app has recorded what an attempt came to, so what depends on it can start: its own combining, with the commit
/// it made, or a review once it was handed in. Never the work of someone who writes: that is recorded only by its
/// worker's confirmation of what was frozen (<see cref="ConfirmResult"/>), and a capture for it is refused.
/// </summary>
/// <param name="Unchanged">For a review: its folder was compared with what it was given once it had handed in, and was the same.</param>
/// <param name="OutputTree">The tree of <paramref name="OutputCommit"/>, when whoever recorded it read it.</param>
internal sealed record Capture(string AttemptId, string? OutputCommit, bool Unchanged = false, string? OutputTree = null) : EngineeringCommand;
/// <summary>
/// The app has frozen the folder of a worker that handed in: <paramref name="Commit"/> holds it exactly as it was read,
/// is kept under the run's ref for the attempt, builds on what the task started from and changes only what the task
/// may. Not yet the task's result: the worker is told which commit and tree, and confirms them.
/// </summary>
/// <param name="Changed">The files that differ in it from where the task started, by name (the first of them, when there are very many), so the worker can be shown them wherever it is shown the token. Null where that wasn't read.</param>
/// <param name="ChangedCount">How many files differ in all.</param>
internal sealed record Freeze(string AttemptId, string Commit, string Tree, IReadOnlyList<string>? Changed = null, int? ChangedCount = null) : EngineeringCommand;
/// <summary>
/// The app read a worker's folder into <paramref name="Commit"/> inside the worker's own call to hand in, before that
/// call is noted or answered: what the hand-in that follows is bound to. Only that commit and tree can then be frozen
/// for it (<see cref="Freeze"/>).
/// </summary>
internal sealed record Prepared(string AttemptId, string Commit, string Tree) : EngineeringCommand;
/// <summary>
/// A hand-in that is noted, and for which what the folder held at the call that made it isn't certain (no commit was
/// read inside that call, or the run doesn't keep the one that was), is put back as not handed in: nothing is frozen
/// from the folder as it has become since, and the worker hands in again.
/// </summary>
internal sealed record HandInAgain(string AttemptId, string Why) : EngineeringCommand;
/// <summary>
/// The second step of handing in work that changes files: the worker sends back the token it was given for what was
/// frozen (<see cref="EngineeringScheduler.CaptureToken"/>). Only then, and only if the attempt is still its task's
/// own, is that commit and tree recorded as the result.
/// </summary>
internal sealed record ConfirmResult(string RequestId, string WorkerId, string TaskId, string AttemptId, string HandoffId, string Token) : EngineeringCommand(RequestId);
/// <summary>
/// What the agreed checks came to on the candidate: one piece of evidence for each profile. Only all of them passing, on
/// exactly the commit the checks were given, accepts the task.
/// </summary>
/// <param name="Behaviour">What applying the person's kept examples came to, where the run keeps any: on the candidate, and on the starting commit when that was still to be done.</param>
internal sealed record RecordChecks(string AttemptId, IReadOnlyList<EngineeringEvidence> Evidence, IReadOnlyList<CheckInvocation>? Goes = null, IReadOnlyList<BehaviourEvidence>? Behaviour = null, ApplicationAssessment? Application = null) : EngineeringCommand;
/// <summary>
/// The person's acceptance examples were kept as a new version (<see cref="AcceptanceStore.Keep"/>): from now it is the
/// one the result is held to. Earlier versions stay, and what was shown under them no longer counts. Theirs alone: no
/// agent can send it.
/// </summary>
internal sealed record KeepAcceptance(AcceptanceSet Set) : EngineeringCommand;
/// <summary>
/// What applying the kept examples to commits of the run came to (<see cref="BehaviourRunner"/>), outside a go at the
/// checks: on the starting commit before the work, and again wherever a new version or changed files left something to be run.
/// </summary>
internal sealed record RecordBehaviour(IReadOnlyList<BehaviourEvidence> Evidence) : EngineeringCommand;
/// <summary>The person accepts a failed check or a reviewer's finding as it is, and says why. Theirs alone: no agent can send it.</summary>
/// <param name="Seen">What the person was shown when they decided (see <see cref="DecisionBinding"/>): taken only while the task is still exactly that.</param>
internal sealed record AcceptException(string TaskId, string Reason, DecisionBinding? Seen = null) : EngineeringCommand;
/// <summary>An attempt failed. One that failed for a passing reason is given out again, within the run's limit.</summary>
internal sealed record Fail(string AttemptId, string Reason, bool Transient = false) : EngineeringCommand;
/// <summary>An attempt's session was lost, or the app restarted: what became of it isn't known until someone looks.</summary>
internal sealed record Interrupt(string AttemptId, string Reason) : EngineeringCommand;
/// <summary>An interrupted task has been looked into, its work kept, and may be given out again.</summary>
/// <param name="Seen">The task as the person was shown it: taken only while it is still exactly that.</param>
internal sealed record Release(string TaskId, DecisionBinding? Seen = null) : EngineeringCommand;
/// <summary>The person lets a failed task be tried again.</summary>
/// <param name="Seen">The task as the person was shown it: taken only while it is still exactly that.</param>
internal sealed record Retry(string TaskId, DecisionBinding? Seen = null) : EngineeringCommand;
/// <summary>
/// The checks of a run still under way passed by the rules of an earlier LlamaTree, which kept nothing of what each
/// step did: what that pass rests on isn't known, so they are run again. LlamaTree's own, on opening such a run.
/// </summary>
internal sealed record Recheck(string TaskId) : EngineeringCommand;
/// <summary>The person has the candidate mended: what failed or was found goes to someone who writes, and the result is checked and reviewed again.</summary>
/// <param name="Seen">The failed checks or the finding the person was looking at when they asked: taken only while that is still what is wrong.</param>
internal sealed record RequestFix(string? Note = null, DecisionBinding? Seen = null) : EngineeringCommand;
/// <summary>The app has made the folder an attempt works in, checked out at exactly <paramref name="StartCommit"/>.</summary>
/// <param name="Launch">What the session is started with: what its role required, which AI, what was asked and given, any fallback. Null from a caller that doesn't say.</param>
internal sealed record Provisioned(string AttemptId, string Worktree, string StartCommit, string? Guard = null, LaunchRecord? Launch = null) : EngineeringCommand;
/// <summary>
/// What was seen of the launch of <paramref name="AttemptId"/>'s session, after it was started: the command it was
/// started with (<paramref name="Command"/>), or null when that couldn't be read. Only a command that carries what
/// was asked of it to keep it from changing files gives the go its guard; one that doesn't, and one that couldn't be
/// read, leave the guard missing, with why. Taken whenever it comes, also after the go has handed in.
/// <paramref name="Stamp"/> says which start of the session that was (<see cref="SessionStart"/>).
/// With <paramref name="HandIn"/>, it is what was read of the session as it handed its work in: a guard that was
/// counted stays counted only if the process that hands in was started with it, and one lost then stays lost.
/// With <paramref name="Restart"/>, it is a process of the session as LlamaTree started it, told when it is started
/// and not read afterwards: one started without the guard loses it for the go, for good, whether or not the launch
/// had been seen by then; one started with it changes nothing.
/// </summary>
internal sealed record StartedWithout(string AttemptId, string? Command, string? Stamp = null, bool HandIn = false, bool Restart = false) : EngineeringCommand;
/// <summary>An attempt's session can't be started until LlamaTree's window is open: its time stands still meanwhile, and its task says why.</summary>
internal sealed record Hold(string AttemptId, string Note) : EngineeringCommand;
/// <summary>What an attempt was held for is over: its time runs again.</summary>
internal sealed record Unhold(string AttemptId) : EngineeringCommand;
/// <summary>A free worker's kept session has ended: it has none now, so a task waiting for it to take is given out instead.</summary>
internal sealed record SessionGone(string WorkerId, string Session) : EngineeringCommand;
/// <summary>Something the app was to do is done; for a start, with the session it made.</summary>
internal sealed record OperationDone(string OperationId, string? SessionId = null) : EngineeringCommand;
/// <summary>
/// What a step the app carried out came to, and the step done, as one change: so a result is never kept with its step
/// still to be done, nor a step marked done whose result was never kept. <paramref name="Outcome"/> is the command that
/// records the result (<see cref="Capture"/>, <see cref="Freeze"/>, <see cref="RecordChecks"/>, <see cref="Fail"/>, <see cref="Interrupt"/>);
/// null when the step has nothing to record.
/// </summary>
internal sealed record Finish(string OperationId, EngineeringCommand? Outcome = null) : EngineeringCommand;
/// <summary>What the checks came to on the commit the run started from, tried while the work is under way.</summary>
/// <param name="Goes">Each go at the checks that was made for it, with what it was for (kept in <see cref="EngineeringRun.CheckGoes"/>); the same on <see cref="RecordChecks"/> and <see cref="RecordLanding"/>.</param>
internal sealed record RecordPreflight(EngineeringPreflight Preflight, IReadOnlyList<CheckInvocation>? Goes = null) : EngineeringCommand;
/// <summary>
/// What the run's sessions have used, read again: each reading with the order it was taken in, when, which
/// conversation it is of where its agent names one, and its totals (none for a session whose agent doesn't say).
/// Kept as the run's numbers through <see cref="UsageLedger"/>, and nothing else about the run changes.
/// </summary>
internal sealed record RecordUsage(IReadOnlyList<UsageReading> Readings) : EngineeringCommand;
/// <summary>
/// A go at preparing what would land on the person's branch is about to begin, and is noted before any of its work:
/// for the run's result <paramref name="Result"/>, under the plan and the checks as they stand, with the branch as it
/// was seen (<paramref name="Branch"/> at <paramref name="Tip"/>). From then on it is the current go, and nothing
/// offered before it is.
/// </summary>
internal sealed record OfferLanding(string LandingId, string Result, string? Branch = null, string Tip = "") : EngineeringCommand;
/// <summary>
/// The person, or the lead for them, asks for a review of exactly what the latest go at landing combined
/// (<paramref name="LandingId"/>): a task of kind <see cref="TaskKind.CombinedReview"/> for whoever reviews in this
/// run, given out and started as a review is. Refused, with why, when there is nothing combined to review, nobody who
/// reviews, or one is asked for already.
/// </summary>
internal sealed record RequestLandingReview(string LandingId) : EngineeringCommand;
/// <summary>
/// The branch a go at landing was checked for was seen at another commit since (<paramref name="Tip"/>): what that go
/// combined won't land, so a review of it that is under way is taken back and one that is in no longer counts.
/// </summary>
internal sealed record LandingMoved(string LandingId, string Tip) : EngineeringCommand;
/// <summary>
/// The branch a go at landing was checked for was looked at again, for a go that has a review of what it combined:
/// where it is (<paramref name="Tip"/> on <paramref name="Branch"/>), or why it couldn't be read
/// (<paramref name="Trouble"/>). Another commit, or another branch at the same commit, is a branch that moved: as
/// <see cref="LandingMoved"/>. Not readable: no review of that go counts until it is read. Where it was: the review
/// <paramref name="Review"/> (its go), which was in before this look began, counts from now on.
/// </summary>
internal sealed record LandingSeen(string LandingId, string? Tip, string? Branch, string? Trouble, string? Review) : EngineeringCommand;
/// <summary>
/// What looking for the tasks a failure comes from came to: for the go at the checks <paramref name="AttemptId"/>, the
/// failed result <paramref name="EvidenceId"/> and the plan as it stood. Kept only while a diagnosis waits for exactly
/// that; anything else is dropped. It changes no task and no result.
/// </summary>
internal sealed record RecordDiagnosis(string AttemptId, string EvidenceId, int PlanRevision, EngineeringDiagnosis Found, IReadOnlyList<CheckInvocation>? Goes = null) : EngineeringCommand;
/// <summary>
/// What the go <see cref="EngineeringLanding.Id"/> came to, with the evidence of the checks run on it: kept only for
/// the go that is still the current one, begun by <see cref="OfferLanding"/>. With the landing's state
/// <see cref="EngineeringLanding.Failed"/> it only ends that go, saying why.
/// </summary>
internal sealed record RecordLanding(EngineeringLanding Landing, IReadOnlyList<EngineeringEvidence> Evidence, IReadOnlyList<CheckInvocation>? Goes = null) : EngineeringCommand;
/// <summary>
/// The worker at work in <paramref name="Session"/> asks whoever has the task called <paramref name="ToTask"/> (its name
/// in the run) something the two can settle between them; or, with <paramref name="Kind"/> saying so, something that is
/// the lead's or the person's. Kept as a <see cref="TaskDecision"/> under an id made from who asked and the id they gave
/// (<see cref="EngineeringScheduler.DecisionIdOf"/>), so the same call sent again is the same request.
/// </summary>
internal sealed record AskPeer(string RequestId, string WorkerId, string Session, string ToTask, string Question, string Kind = DecisionKind.Peer) : EngineeringCommand(RequestId);
/// <summary>Whoever was asked, at work in <paramref name="Session"/>, answers the request <paramref name="DecisionId"/>, or says with <paramref name="Kind"/> that it isn't theirs to settle.</summary>
internal sealed record AnswerPeer(string Session, string DecisionId, string Decision, string Kind = DecisionKind.Peer) : EngineeringCommand;
/// <summary>Whoever asked, at work in <paramref name="Session"/>, takes the request <paramref name="DecisionId"/> back.</summary>
internal sealed record WithdrawPeer(string Session, string DecisionId) : EngineeringCommand;
/// <summary>The app has given the news of the request <paramref name="DecisionId"/> (<see cref="DecisionNotice.Request"/> or <see cref="DecisionNotice.Outcome"/>): it isn't given again.</summary>
internal sealed record PeerNotified(string DecisionId, string What) : EngineeringCommand;
/// <summary>LlamaTree has started again: what was under way when it closed is held until someone has looked.</summary>
internal sealed record Restarted : EngineeringCommand;
/// <summary>The person pauses the run, has it carry on, or stops it. Only for a run still under way: one that is over stays as it ended.</summary>
/// <param name="RunId">The run the person was looking at when they asked, as the window sends it: taken only by that run. Null from a caller that doesn't say.</param>
internal sealed record Pause(string? RunId = null) : EngineeringCommand;
/// <inheritdoc cref="Pause"/>
internal sealed record Resume(string? RunId = null) : EngineeringCommand;
/// <inheritdoc cref="Pause"/>
internal sealed record Cancel(string? RunId = null) : EngineeringCommand;
/// <summary>Time has passed: anything overdue is to be looked into.</summary>
internal sealed record Tick : EngineeringCommand;
/// <summary>
/// The person raises the budget of a run that reached it, and the run goes on: the budget as it is to be from now
/// (null: none of that kind), which must be more than what is used. <paramref name="Seen"/> is the stop as they were
/// shown it; one raised since, or another, isn't decided on by this.
/// </summary>
internal sealed record RaiseBudget(long? Tokens, int? Minutes, BudgetBinding? Seen = null) : EngineeringCommand;
/// <summary>What became of a go that was in hand when the budget was reached: its session stopped, and what its folder held kept as <paramref name="Commit"/> under <paramref name="Ref"/> (null: nothing to keep).</summary>
internal sealed record BudgetHeld(string AttemptId, string? Commit, string? Ref, string Note) : EngineeringCommand;

/// <summary>
/// The rules of an engineering run: what each command changes, which tasks are ready, and who gets which next. It only
/// changes the run it's given and reads the time it's given: no file, process, lock or clock, so every rule can be tried
/// without an agent. Whoever calls it (<see cref="EngineeringCoordinator"/>) hands it a copy, one command at a time, and
/// keeps the copy only when the command was accepted and saved. What's to be done outside the run (starting a session,
/// combining commits) is left in <see cref="EngineeringRun.Operations"/> for the app to carry out afterwards.
/// </summary>
/// <param name="newId">Makes an id nothing else in the run has.</param>
/// <param name="newSecret">Makes a hand-off id nobody could guess; random unless a test gives its own.</param>
/// <param name="elsewhere">
/// For a run that shares this profile's sessions with others: how many the other runs have at work now, and how many
/// all of them may have together. Null: the run's own limit is the only one.
/// </param>
internal sealed class EngineeringScheduler(Func<string>? newId = null, Func<string>? newSecret = null, Func<string, (int Busy, int Max)>? elsewhere = null)
{
    /// <summary>Who has an attempt at a task the app does itself (combining, checking).</summary>
    public const string Host = "host";

    public const string Clean = "clean", Findings = "findings";

    /// <summary>
    /// Why a decision of the person's is refused for what it was made on: the task isn't as they were shown it, or the
    /// decision doesn't say what they were shown. Either way nothing is changed, and they decide again on what is there now.
    /// </summary>
    public const string StaleDecision = "stale_decision", UnboundDecision = "unbound_decision";

    /// <summary>
    /// Why what a go at landing came to isn't kept: it isn't the current go any more (another was begun since, or it
    /// was ended when LlamaTree started again), or the run's result, plan or checks aren't what it was begun for.
    /// </summary>
    public const string LateLanding = "late_landing", StaleLanding = "stale_landing";

    /// <summary>
    /// Why a writer's work isn't recorded by being said to be (<see cref="Capture"/>): only its worker's confirmation of
    /// what was frozen records it. And why what a step came to isn't taken: it names another attempt or isn't what
    /// that kind of step comes to, or the step was done before.
    /// </summary>
    public const string ConfirmRequired = "confirm_required", WrongOperation = "wrong_operation", OperationOver = "operation_over";

    /// <summary>
    /// Why stopping, pausing or carrying on is refused: the run is over (verified, accepted as it is, or stopped), and
    /// stays as it ended; or the request was made for another run than this one.
    /// </summary>
    public const string RunOver = "run_over", WrongRun = "wrong_run";

    /// <summary>
    /// Why a hand-in isn't frozen or confirmed: what would be frozen isn't what was read inside the call that handed
    /// it in; or the first confirmation came after the time the worker was given for it.
    /// </summary>
    public const string NotAsPrepared = "not_as_prepared", ConfirmLate = "confirm_late";

    private readonly Func<string> newId = newId ?? (() => Guid.NewGuid().ToString("N")[..12]);
    private readonly Func<string> newSecret = newSecret ?? (() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant());

    /// <summary>Who a request with an id is from when it's the lead's; a worker's is from "worker:" and its id.</summary>
    public const string Lead = "lead";

    private static EngineeringResult No(string code, string message) => EngineeringResult.Refused(code, message);

    private static EngineeringResult Reused(string id) => No("request_reused", $"The request id \"{id}\" was used before for something else: give each request an id of its own.");

    /// <summary>
    /// Who <paramref name="command"/> is from, as LlamaTree knows them: whoever takes an agent's call puts the worker of
    /// the session it came in on into the command, and only the lead gives a plan. Never something the caller states.
    /// </summary>
    internal static string Actor(EngineeringCommand command) => command switch
    {
        SubmitPlan => Lead,
        ClaimTask c => "worker:" + c.WorkerId,
        AskQuestion c => "worker:" + c.WorkerId,
        AskPeer c => "worker:" + c.WorkerId,
        SubmitResult c => "worker:" + c.WorkerId,
        // Confirming is a step of its own, with answers of its own: kept apart from everything else the worker asks, so
        // that the id it confirms under (the hand-in's own) is no id it could have used, or may yet use, for anything else.
        ConfirmResult c => Confirming + c.WorkerId,
        // About the run's references: from whoever the host that took the call says, which each kind then holds to those it is taken from.
        ReferenceCommand c => c.Actor,
        _ => "app",
    };

    /// <summary>Whose answers a worker's confirmations of its hand-ins are kept as (<see cref="Actor"/>): never who anything else of its is from.</summary>
    internal const string Confirming = "worker-confirming:";

    /// <summary>
    /// What a confirmation's id was made of before confirmations were kept apart: the hand-in's id with this on its
    /// end, among the worker's other requests. Read only to answer again a confirmation that was kept that way.
    /// </summary>
    internal const string ConfirmedAs = "/confirm";

    /// <summary>The answer given the first time, marked as given again: nothing was changed for it, so there is nothing to save or to tell anyone.</summary>
    private static EngineeringResult Replay(EngineeringResult kept)
    {
        kept.Replayed = true;   // on the copy of the run this was tried on, which is then dropped: the mark is never kept
        return kept;
    }

    /// <summary>What <paramref name="command"/> asks, as text: only what the caller sent, and nothing read from the run.</summary>
    private static string Body(EngineeringCommand command) => (command as ReferenceCommand)?.ReceiptBody() ?? command.GetType().Name + JsonSerializer.Serialize(command, command.GetType(), EngineeringRun.Json);

    /// <summary>
    /// Whether an answer kept before who asked was noted was given for this very request. A claim kept then holds the
    /// task's version as LlamaTree read it at the time, which the caller never sent: it is the same claim when the
    /// worker, the task and the id are.
    /// </summary>
    private static bool SameAsBefore(string kept, string body, EngineeringCommand command)
    {
        if (kept == body) return true;
        if (command is not ClaimTask claim || !kept.StartsWith(nameof(ClaimTask) + "{", StringComparison.Ordinal)) return false;
        try { return JsonSerializer.Deserialize<ClaimTask>(kept[nameof(ClaimTask).Length..], EngineeringRun.Json) is { } was && was with { ExpectedTaskVersion = claim.ExpectedTaskVersion } == claim; }
        catch (JsonException) { return false; }
    }

    /// <summary>Notes something for the app to do for <paramref name="a"/>, with what it is noted for: the plan as it stands, the task, and the one commit the attempt starts from.</summary>
    private void Note(EngineeringRun run, string kind, EngineeringAttempt a) => run.Operations.Add(new EngineeringOperation
    {
        OperationId = newId(), Kind = kind, AttemptId = a.AttemptId, PlanRevision = run.PlanRevision, TaskId = a.TaskId, InputCommit = a.InputCommits.Count == 1 ? a.InputCommits[0] : null,
    });

    /// <summary>
    /// Applies <paramref name="command"/> to <paramref name="run"/> at <paramref name="now"/>, then makes ready what its
    /// dependencies allow and hands out what can be. A refused command may leave the run half changed: keep the run only
    /// when the result is <see cref="EngineeringResult.Ok"/>.
    /// </summary>
    public EngineeringResult Apply(EngineeringRun run, EngineeringCommand command, DateTime now)
    {
        // A hand-in that comes with what was read of its session then is the hand-in, for whom it is from and what is
        // answered again; what was read is applied with it, below, in the same change.
        var seen = (command as HandedIn)?.Seen;
        if (command is HandedIn both) command = both.Hand;
        // A request sent again is known by who sent it, its id and what it asked, before anything of the run as it is
        // now is looked at: the run has moved on since the first time, and the answer is the one given then.
        var body = Body(command);
        var (actor, key) = (Actor(command), (string?)null);
        if (command.RequestId is { Length: > 0 } asked)
        {
            key = EngineeringRun.ReceiptKey(actor, asked);
            if (run.Receipt(actor, asked) is { } had) return had.Body == body ? Replay(had.Result) : Reused(asked);
            // A confirmation kept before confirmations had a place of their own: the very same one is answered as it was.
            if (command is ConfirmResult confirming && run.Receipt("worker:" + confirming.WorkerId, asked + ConfirmedAs) is { } before && before.Body == Body(confirming with { RequestId = asked + ConfirmedAs }))
                return Replay(before.Result);
            // Kept before who asked was noted, under the bare id (or one that happens to read like this key). What
            // such an answer was given for names its worker, so the very same request is answered again; anything
            // else under that id is refused, since whose it was can't be told and a retry must not be done twice.
            if (run.Receipts.GetValueOrDefault(asked) is { Actor: null } old) return SameAsBefore(old.Body, body, command) ? Replay(old.Result) : Reused(asked);
            if (run.Receipts.ContainsKey(key)) return Reused(asked);
        }

        // The goes at tasks that are under way before this: one that isn't after it ended now.
        var underWay = run.Attempts.Where(a => AttemptStatus.Active(a.Status)).ToList();
        var result = command switch
        {
            SubmitPlan c => Plan(run, c, now),
            ClaimTask c => Claim(run, c, now),
            Acknowledge c => Started(run, c, now),
            AskQuestion c => Ask(run, c, now),
            AnswerQuestion c => Answer(run, c, now),
            SubmitResult c => Submit(run, c, now, seen),
            ConfirmResult c => Confirm(run, c, now),
            Prepared c => Bound(run, c),
            HandInAgain c => Unhanded(run, c, now),
            Freeze c => Frozen(run, c, now),
            Capture c => Captured(run, c),
            RecordChecks c => Checked(run, c, now),
            ApplicationTests.ApplicationRevision c => c.Apply(run, now),
            ApplicationProgress c => ApplicationTests.ApplicationChecks.Save(run, c),
            ApplicationChoice c => EngineeringApplications.Choose(run, c),
            AcceptException c => Excepted(run, c, now),
            Fail c => Failed(run, c, now),
            Interrupt c => Interrupted(run, c),
            Release c => Again(run, c.TaskId, WorkStatus.Interrupted, now, c.Seen),
            Retry c => Again(run, c.TaskId, WorkStatus.Failed, now, c.Seen),
            Recheck c => Rechecked(run, c.TaskId, now),
            RequestFix c => Mend(run, c.Note, now, c.Seen, asked: true),
            OperationDone c => Done(run, c, now),
            Finish c => Finished(run, c, now),
            Provisioned c => Placed(run, c),
            StartedWithout c => Unguarded(run, c),
            Hold c => Held(run, c, now),
            Unhold c => Unheld(run, c, now),
            SessionGone c => Gone(run, c),
            Pause c => NotUnderWay(run, c.RunId, "paused") ?? Phase(run, RunPhase.Active, RunPhase.Paused),
            Resume c => NotUnderWay(run, c.RunId, "carried on") ?? Phase(run, RunPhase.Paused, RunPhase.Active),
            Cancel c => NotUnderWay(run, c.RunId, "stopped", stopping: true) ?? Cancelled(run),
            Restarted => Reopened(run, now),
            OfferLanding c => Offered(run, c, now),
            RequestLandingReview c => AskedLandingReview(run, c, now),
            LandingMoved c => Moved(run, c),
            LandingSeen c => Seen(run, c),
            RecordDiagnosis c => Diagnosed(run, c, now),
            RecordLanding c => Landed(run, c),
            RecordPreflight c => Preflown(run, c),
            RecordUsage c => Used(run, c),
            KeepAcceptance c => KeptExamples(run, c),
            RecordBehaviour c => Behaved(run, c),
            AskPeer or AnswerPeer or WithdrawPeer or PeerNotified => Decided(run, command, now),
            Tick => Overdue(run, now),
            RaiseBudget c => Raised(run, c, now),
            BudgetHeld c => HeldForBudget(run, c),
            ReferenceCommand c => EngineeringReferences.Apply(run, c, now),
            _ => No("unknown_command", "LlamaTree doesn't know that command."),
        };
        // Refused, and nothing to keep. A refusal about a request between tasks can leave the request changed (an
        // answer that came too late marks it stale): that alone is kept, below, and nothing else of the run moves.
        if (!result.Ok && !result.Changed) return result;
        // The very request or answer that is kept already: nothing changed, so nothing is saved or told.
        if (result.Replayed)
        {
            result.Version = run.Version;
            return result;
        }

        if (result.Ok)
        {
            // The checks and the reviews have all come to something, and it isn't clean: mended by itself while rounds are left.
            // Not while LlamaTree is still looking for the tasks a failure comes from: whoever mends it is told what was found.
            EngineeringIsolation.Sync(run);
            // The budget, asked after every change: reached, nothing new is given out or mended by itself, and what is in hand is stopped and kept.
            Budgeted(run, now);
            if (command is not (RequestFix or Pause or Cancel) && run.Phase == RunPhase.Active && RunBudget.Stopped(run) == null && run.FixRound < run.Limits.FixRounds && !EngineeringIsolation.Pending(run) && Unsettled(run) is { Auto: true })
                Mend(run, null, now);
            EngineeringIsolation.Sync(run);
            Ready(run, now);
            Dispatch(run, now);
            // LlamaTree starting again is the run being opened, not something that happened in it: nothing is noted of a
            // review of what would land that the file didn't have, and a go at landing that isn't the latest stays as kept.
            EngineeringCombined.Sync(run, opened: command is Restarted);
            if (command is AnswerQuestion or AcceptException or Release or Retry or RequestFix or RaiseBudget) run.Interventions++;
            foreach (var a in underWay.Where(a => !AttemptStatus.Active(a.Status))) a.EndedAt ??= now;
        }
        // Whatever this changed (the plan, who has a task, a task ending, the run stopping or opening again), the
        // requests between tasks are brought in line with it: one whose plan or owners changed is withdrawn, with why.
        if (run.Decisions.Count > 0 && TaskDecisions.Reconcile(run.Decisions, run, now) is { Changed: true } reconciled) run.Decisions = [.. reconciled.Decisions];
        var status = Status(run);
        run.EndedAt = RunStatus.Over(status) ? run.EndedAt ?? now : null;
        // How long the run stands waiting for the person to decide something is kept from when it comes to wait to when it goes on.
        var waits = run.DecisionWaits.Count > 0 && run.DecisionWaits[^1].To == null ? run.DecisionWaits[^1] : null;
        if (status == RunStatus.NeedsDecision && waits == null) run.DecisionWaits.Add(new DecisionWait { From = now });
        else if (status != RunStatus.NeedsDecision && waits != null) waits.To = now;
        // How many writers may work now, and why: said again whenever it has changed. It bounds who is given work and nothing else.
        Said(run, now);
        result.Version = ++run.Version;
        if (key != null && result.Ok) run.Receipts[key] = new EngineeringReceipt { Body = body, Actor = actor, Result = result };
        return result;
    }

    // ---------------------------------------------------------------- requests between tasks

    /// <summary>
    /// The run's id for a request between tasks: made from who asked and the id they gave their call, so the same call
    /// sent again names the same request, two workers that pick the same id don't meet, and what a peer is shown
    /// names neither a worker nor a go at a task.
    /// </summary>
    internal static string DecisionIdOf(EngineeringRun run, string actor, string requestId) =>
        "q" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(run.RunId + "\n" + actor + "\n" + requestId)))[..10].ToLowerInvariant();

    /// <summary>Why a question or an answer isn't taken where it would bring an author's or the lead's words to a reviewer.</summary>
    public const string KeptApart = "kept_apart";

    /// <summary>
    /// Applies a command about a request between tasks through <see cref="TaskDecisions"/>, which holds the rules: the
    /// run's list of them is replaced when something changed, also by a refusal (<see cref="EngineeringResult.Changed"/>).
    /// Before that, what the run keeps apart is kept apart here too: a question whose answer could not come back to
    /// whoever asks (they review, and the other wrote), and an answer that would go to someone the answerer may not write to.
    /// </summary>
    private static EngineeringResult Decided(EngineeringRun run, EngineeringCommand command, DateTime now)
    {
        var independent = run.Limits.IndependentReview;
        DecisionCommand asked;
        switch (command)
        {
            case AskPeer c:
                // By the two goes, so it holds before whoever would answer has a session too.
                if (c.Kind == DecisionKind.Peer && TaskDecisions.Named(run, c.ToTask) is { } to && run.Attempt(to.CurrentAttemptId) is { } theirs && run.ActiveIn(c.Session) is { } asking &&
                    ReviewContact.Between(run, asking, theirs, independent) == null && ReviewContact.Between(run, theirs, asking, independent) != null)
                    return No(KeptApart, "You are reviewing this run's candidate, and this run keeps its reviews independent: an answer from whoever has that task couldn't come to you until every review of the candidate is in. Say what you found in your review; if you can't review without it settled, ask the person with engineering_question.");
                asked = new OpenDecision(DecisionIdOf(run, Actor(c), c.RequestId!), c.Session, c.ToTask, c.Question, c.Kind);
                break;
            case AnswerPeer c:
                if (run.Decisions.FirstOrDefault(d => d.RequestId == c.DecisionId) is { State: DecisionState.Open } open && run.Attempt(open.ToAttemptId) is { } answering && answering.SessionId == c.Session &&
                    run.Attempt(open.FromAttemptId) is { } asker && (ReviewContact.Between(run, answering, asker, independent) ?? (asker.SessionId is { } theirSession ? ReviewContact.Refusal(run, c.Session, theirSession, independent) : null)) is { } apart)
                    return No(KeptApart, apart);
                asked = new ResolveDecision(c.DecisionId, c.Session, c.Decision, c.Kind);
                break;
            case WithdrawPeer c: asked = new WithdrawDecision(c.DecisionId, c.Session); break;
            case PeerNotified c: asked = new NoteNotified(c.DecisionId, c.What); break;
            default: return No("unknown_command", "LlamaTree doesn't know that command.");
        }
        var came = TaskDecisions.Apply(run.Decisions, run, asked, now, independent);
        if (came.Changed) run.Decisions = [.. came.Decisions];
        return new EngineeringResult
        {
            Ok = came.Ok, Code = came.Code, Message = came.Message, DecisionId = came.Decision?.RequestId, DecisionState = came.Decision?.State,
            Changed = came.Changed, Replayed = came.Ok && came.Replayed && !came.Changed,
        };
    }

    // ---------------------------------------------------------------- what a run shows

    /// <summary>What the run as a whole is doing, from its phase and its tasks (see <see cref="RunStatus"/>).</summary>
    public static string Status(EngineeringRun run)
    {
        if (run.Phase != RunPhase.Active) return run.Phase;
        // A review of what would land on a branch that moved is asked for once the run has its result, and is about
        // the landing: where the run stands is what its own tasks say, whatever becomes of that review.
        var tasks = run.Tasks.Where(t => t.Kind != TaskKind.CombinedReview).ToList();
        if (tasks.All(t => t.Status == WorkStatus.Accepted))
        {
            // A reviewer that found something isn't overruled by everything else being done: only by the person.
            if (tasks.Any(t => t.Kind == TaskKind.Review && t.Exception == null && run.Attempt(t.CurrentAttemptId)?.Verdict != Clean)) return RunStatus.NeedsDecision;
            if (!EngineeringApplications.Accepted(run)) return RunStatus.NeedsDecision;
            return tasks.Any(t => t.Exception != null) ? RunStatus.AcceptedWithException : RunStatus.Verified;
        }
        if (tasks.Any(t => t.Status is WorkStatus.Reserved or WorkStatus.Running or WorkStatus.Submitted))
            return tasks.Where(t => t.Kind == TaskKind.Implementation).All(t => t.Status == WorkStatus.Accepted) ? RunStatus.Verifying : RunStatus.Active;
        // At its budget with nothing in hand any more: the person's to decide. Not a failure, not a pass (RunBudget says which it is, wherever the run is shown).
        if (RunBudget.Stopped(run) != null) return RunStatus.NeedsDecision;
        // Nothing is moving. Waiting for the person only then: a question alone doesn't stop the rest.
        if (tasks.Any(t => t.Status == WorkStatus.Blocked)) return RunStatus.WaitingForUser;
        if (tasks.Any(t => t.Status is WorkStatus.Failed or WorkStatus.Interrupted)) return RunStatus.NeedsDecision;
        return RunStatus.Active;
    }

    // ---------------------------------------------------------------- the plan

    private EngineeringResult Plan(EngineeringRun run, SubmitPlan c, DateTime now)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (c.ExpectedPlanRevision != run.PlanRevision)
            return No("stale_plan", $"The plan was made for revision {c.ExpectedPlanRevision}, and the run is at {run.PlanRevision}: read where it stands, then plan from there.");
        if (run.PlanRevision > 0 && RunStatus.Over(Status(run))) return No("run_over", "This run is over, so its plan isn't changed any more: the person can start another.");
        if (run.Repair != null && run.PlanRevision != 0)
            return No("repair_plan", "This repair has a single approved task. A different plan needs a new proposal.");
        if (run.PlanRevision > run.Limits.Replans)
            return No("replan_limit", $"The plan has been changed {run.Limits.Replans} time{(run.Limits.Replans == 1 ? "" : "s")}, which is as often as this run allows. Tell the person what you'd change and why.");
        var (tasks, ids, errors) = PlanValidator.Validate(run, c.Plan, newId);
        if (errors.Count > 0) return new EngineeringResult { Ok = false, Code = "invalid_plan", Message = "The plan can't run as it is: " + string.Join(" ", errors), Errors = errors };
        if (run.PlanRevision > 0) return Replan(run, tasks, ids, now);
        run.Tasks = tasks;
        run.PlanRevision++;
        run.Phase = RunPhase.Active;
        return new EngineeringResult { TaskIds = ids };
    }

    /// <summary>
    /// Changes a plan under way to <paramref name="proposed"/> (already checked, with ids of its own). A task that is
    /// the same as before, label, wording, roles, scopes and all it builds on, stays exactly as it is: its work, its
    /// worker and its result. Anything else is a new task. Whoever is at work on a task the new plan changed or dropped
    /// is stopped first, with its folder kept, and can hand nothing more in. Once any piece differs, the combining, the
    /// checks and the reviews are all done afresh: nothing said about the old candidate counts for the new one.
    /// </summary>
    private EngineeringResult Replan(EngineeringRun run, List<EngineeringTask> proposed, Dictionary<string, string> ids, DateTime now)
    {
        var before = run.Tasks.Where(t => t.Kind == TaskKind.Implementation).ToDictionary(t => t.Key, StringComparer.OrdinalIgnoreCase);
        var keptAs = new Dictionary<string, string>();   // a proposed task's id -> the id of the task it's the same as
        var pieces = new List<EngineeringTask>();
        var priorities = new List<(EngineeringTask Task, int Priority)>();   // set once the plan is known to be taken
        foreach (var t in proposed.Where(t => t.Kind == TaskKind.Implementation))   // what a task builds on comes before it
        {
            t.DependsOn = [.. t.DependsOn.Select(d => keptAs.GetValueOrDefault(d, d))];
            if (before.TryGetValue(t.Key, out var old) && Same(old, t))
            {
                keptAs[t.Id] = old.Id;
                if (old.Priority != t.Priority) priorities.Add((old, t.Priority));
                pieces.Add(old);
            }
            else pieces.Add(t);
        }
        var changed = pieces.Count != before.Count || pieces.Any(t => !keptAs.ContainsValue(t.Id));
        // Priorities settle which waiting task goes first. With every piece done there's nothing left to put in another
        // order, and the candidate, its checks and its reviews are about the same pieces as before: nothing has changed,
        // so the plan's revision stands, and with it what the checks under way will come to.
        var reordered = priorities.Count > 0 && before.Values.Any(t => t.Status != WorkStatus.Accepted);
        if (!changed && !reordered)
            return No("same_plan", priorities.Count > 0 ? "Every task of the plan is done, so there's nothing left to put in another order: nothing was changed."
                : "That is the plan the run already has, so nothing was changed.");
        foreach (var (task, priority) in priorities) task.Priority = priority;

        // Only the order of what's waiting differs: everything stands, the app's own tasks included.
        var gates = changed
            ? proposed.Where(t => t.Kind != TaskKind.Implementation).Select(t => { t.DependsOn = [.. t.DependsOn.Select(d => keptAs.GetValueOrDefault(d, d))]; return t; }).ToList()
            : run.Tasks.Where(t => t.Kind != TaskKind.Implementation).ToList();
        // The checks and the reviews are made anew: what was accepted of the old ones is kept as what was decided then.
        if (changed) Supersede(run, run.Tasks.Where(t => t.Kind != TaskKind.Implementation), now, "The plan was changed, so the result it was accepted for is no longer the one being made.");
        run.Tasks = [.. pieces, .. gates];
        for (var i = 0; i < run.Tasks.Count; i++) run.Tasks[i].Order = i;

        var live = run.Tasks.Select(t => t.Id).ToHashSet();
        foreach (var a in run.Attempts.Where(a => AttemptStatus.Active(a.Status) && !live.Contains(a.TaskId)))
        {
            Withdraw(run, a.AttemptId);
            (a.Status, a.Deadline, a.Error) = (AttemptStatus.Revoked, null, "The plan was changed, and this task with it.");
            foreach (var op in run.Operations.Where(o => o.AttemptId == a.AttemptId && o.State == EngineeringOperation.PendingState)) op.State = EngineeringOperation.Done;
            if (a.WorkerId != Host) Note(run, EngineeringOperation.Stop, a);
        }
        run.PlanRevision++;
        return new EngineeringResult { TaskIds = ids.ToDictionary(p => p.Key, p => keptAs.GetValueOrDefault(p.Value, p.Value)) };

        static bool Same(EngineeringTask old, EngineeringTask now) =>
            old.Title == now.Title && old.Acceptance.SequenceEqual(now.Acceptance) &&
            old.AllowedRoleIds.ToHashSet().SetEquals(now.AllowedRoleIds) &&
            old.WriteScopes.ToHashSet(StringComparer.Ordinal).SetEquals(now.WriteScopes) &&
            old.DependsOn.ToHashSet().SetEquals(now.DependsOn);   // which holds only when all it builds on was kept too
    }

    // ---------------------------------------------------------------- who has what

    /// <summary>How many of a run's workers have something now: what counts against the sessions it may use at once.</summary>
    internal static int Active(EngineeringRun run) => run.Phase == RunPhase.Cancelled ? 0 : run.Workers.Count(w => Busy(run, w.Id));

    /// <summary>
    /// How many of a run's workers have a session at work now: what counts against the sessions a profile's runs share.
    /// A task that was interrupted and waits for the person keeps its worker's place in its own run, and no session.
    /// </summary>
    internal static int AtWork(EngineeringRun run) => run.Phase == RunPhase.Cancelled ? 0 : run.Workers.Count(w => run.Attempts.Any(a => a.WorkerId == w.Id && AttemptStatus.Active(a.Status)));

    /// <summary>Whether a worker has something: an attempt under way, or one that was interrupted and not yet looked into.</summary>

    private static bool Busy(EngineeringRun run, string workerId) => run.Attempts.Any(a => a.WorkerId == workerId &&
        (AttemptStatus.Active(a.Status) || (a.Status == AttemptStatus.Interrupted && run.TaskOf(a.TaskId) is { Status: WorkStatus.Interrupted } t && t.CurrentAttemptId == a.AttemptId)));

    /// <summary>Tasks whose dependencies are all accepted become ready.</summary>
    private static void Ready(EngineeringRun run, DateTime now)
    {
        if (run.Phase is RunPhase.Planning or RunPhase.Cancelled) return;
        foreach (var t in run.Tasks.Where(t => t.Status == WorkStatus.Pending))
            if (t.DependsOn.All(d => run.TaskOf(d)?.Status == WorkStatus.Accepted))
                Set(t, WorkStatus.Ready, now);
    }

    private static void Set(EngineeringTask t, string status, DateTime? readyAt = null)
    {
        t.Status = status;
        t.TaskVersion++;
        if (status == WorkStatus.Ready) (t.ReadyAt, t.Note) = (readyAt, null);
    }

    /// <summary>
    /// Hands out what can be: the app's own tasks straight away, then, unless workers claim for themselves, each ready task
    /// to a free worker, the most pressing first (priority, then how long it has waited, then its place in the plan).
    /// A task that can't go yet is passed over with the reason noted, and the next is tried.
    /// </summary>
    private void Dispatch(EngineeringRun run, DateTime now)
    {
        if (run.Phase != RunPhase.Active) return;
        // At its budget, no new work is given out: the checks neither. What waits says why, also where the stop was noted by something else.
        if (RunBudget.Stopped(run) != null)
        {
            foreach (var t in run.Tasks.Where(t => t.Status == WorkStatus.Ready && t.Kind == TaskKind.CombinedReview)) t.Note = "This run reached its budget, so this isn't given out until you raise the budget.";
            return;
        }
        foreach (var t in run.Tasks.Where(t => t.Status == WorkStatus.Ready && TaskKind.ByHost(t.Kind)).ToList())
        {
            var a = Attempt(run, t, Host, null, now);
            (a.Status, a.StartedAt, a.Deadline) = (AttemptStatus.Running, now, null);
            Set(t, WorkStatus.Running);
            Note(run, t.Kind == TaskKind.Integration ? EngineeringOperation.Integrate : EngineeringOperation.Verify, a);
        }
        for (var given = true; given;)
        {
            given = false;
            foreach (var t in run.Tasks.Where(t => t.Status == WorkStatus.Ready && !TaskKind.ByHost(t.Kind)).OrderByDescending(t => t.Priority).ThenBy(t => t.ReadyAt).ThenBy(t => t.Order))
            {
                // Where workers take their own: a task someone free could take is left for them a while. One nobody is
                // free for (a session has to be started for it), a review, or one left too long, is given out as ever.
                if (!run.AutoAssign && Claimable(run, t, now))
                {
                    t.Note = "Ready for a free worker to take.";
                    continue;
                }
                var why = Assign(run, t, null, now);
                if (why == null)
                {
                    given = true;
                    break;   // the run has changed: look again from the most pressing
                }
                t.Note = why;
            }
        }
    }

    /// <summary>Whether a ready task is waiting for a free worker to take it itself (see <see cref="ClaimTask"/>), rather than for the app to give it out.</summary>
    /// <summary>Whether <paramref name="w"/> is one of those <paramref name="t"/> is offered to first, and is there and free to take it.</summary>
    internal static bool First(EngineeringRun run, EngineeringTask t, EngineeringWorker w) =>
        t.OfferFirst?.Contains(w.Id) == true && t.AllowedRoleIds.Contains(w.RoleId) && !Busy(run, w.Id) && (w.SessionId != null || !run.Limits.KeepSessions);

    internal static bool Claimable(EngineeringRun run, EngineeringTask t, DateTime now) =>
        t.Status == WorkStatus.Ready && !TaskKind.Reads(t.Kind) && !TaskKind.ByHost(t.Kind) &&
        run.Limits.KeepSessions && run.Workers.Any(w => t.AllowedRoleIds.Contains(w.RoleId) && w.SessionId != null && !Busy(run, w.Id)) &&
        (t.ReadyAt is not { } since || now < since.AddMinutes(run.Limits.LaunchMinutes));

    /// <summary>
    /// Gives a ready task to <paramref name="workerId"/>, or to any free worker that may take it (a new one, where its
    /// role and the run's limit allow). Null when it's given; else why it can't be now, in words for the board.
    /// </summary>
    private string? Assign(EngineeringRun run, EngineeringTask t, string? workerId, DateTime now)
    {
        // At its budget as things are at this moment, whether or not a stop was ever noted: nothing is given out.
        // A run that is under way has its stop noted after every change (Budgeted). One that is over is not asked
        // there, and can still have a review of what would land waiting for a session, asked for while it was within
        // its budget: that is new work, and its stop is noted here, with nothing in hand, for the person to raise.
        if (RunBudget.Reached(run, now) is { } reached)
        {
            if (RunBudget.Stopped(run) == null && RunStatus.Over(Status(run))) run.BudgetStops.Add(new BudgetStop { Id = newId(), At = now, Kind = reached.Kind, Why = reached.Why });
            return "This run reached its budget, so this isn't given out until you raise the budget.";
        }
        // Offered first to someone else who is there and free to take it: theirs to take before anyone else's.
        if (t.Kind is TaskKind.Implementation or TaskKind.Fix && PullRequests.RepairOrder.AttemptsSpent(run))
            return "All writer attempts reserved for this repair have been used.";
        if (workerId != null && run.Worker(workerId) is { } asks && !First(run, t, asks) && run.Workers.Any(w => First(run, t, w)))
            return "It is offered first to whoever wrote the tasks the failure was found to come from, and one of them is free to take it.";
        // Two that change files at the same time don't share any: each has a worktree of its own, but the results have to combine.
        if (t.Kind == TaskKind.Implementation &&
            run.Tasks.FirstOrDefault(o => o != t && o.Kind == TaskKind.Implementation && (WorkStatus.Held(o.Status) || o.Status == WorkStatus.Interrupted) && PlanValidator.Overlap(t.WriteScopes, o.WriteScopes)) is { } other)
            return $"Waiting for \"{other.Title}\", which may change the same files.";

        var active = run.Workers.Count(w => Busy(run, w.Id));
        if (active >= run.Limits.MaxActive) return $"Waiting for a free session: the run may use {run.Limits.MaxActive} at once.";
        if (elsewhere?.Invoke(run.RunId) is { } shared && AtWork(run) + shared.Busy >= shared.Max)
            return $"Waiting for a free session: this profile's runs may use {shared.Max} at once between them, and the others have {shared.Busy}.";
        // The run's mode bounds how many write at once (WriterMode): one, or in Auto as many as the plan's ready tasks
        // and the free sessions justify. A team's bound is the limits above and nothing more, as it was before there were modes.
        if (!TaskKind.Reads(t.Kind) && RunMode.Of(run.Limits.Mode) != RunMode.Team && Choice(run) is { } may && WriterMode.WritersBusy(run) >= may.Writers)
            return "Waiting for a writer to be free. " + may.Reason;
        // One of those it is offered to first, when any of them is there and free; else anyone who may take it.
        var worker = workerId != null ? run.Worker(workerId)
            : run.Workers.FirstOrDefault(w => First(run, t, w)) ?? run.Workers.FirstOrDefault(w => t.AllowedRoleIds.Contains(w.RoleId) && !Busy(run, w.Id));
        if (worker == null && workerId == null && t.AllowedRoleIds.Select(run.Role).OfType<EngineeringRole>().FirstOrDefault(r => run.Workers.Count(w => w.RoleId == r.Id) < Math.Max(1, r.Max)) is { } role)
        {
            worker = new EngineeringWorker { Id = newId(), RoleId = role.Id };
            run.Workers.Add(worker);
        }
        if (worker == null) return "Waiting for someone who may take it: everyone in its roles is busy.";

        var a = Attempt(run, t, worker.Id, worker.RoleId, now);
        a.Deadline = now.AddMinutes(run.Limits.LaunchMinutes);
        Set(t, WorkStatus.Reserved);
        Note(run, EngineeringOperation.Launch, a);
        return null;
    }

    /// <summary>How many writers may work in <paramref name="run"/> now, and why: the one rule (<see cref="WriterMode.Choose"/>), given the run as it is and the profile's sessions as they are.</summary>
    internal WriterChoice Choice(EngineeringRun run) => WriterMode.Of(run, elsewhere?.Invoke(run.RunId));

    /// <summary>Keeps what the mode comes to now when that isn't what was last said (<see cref="EngineeringRun.ModeChoices"/>), so it is said again wherever the run is shown.</summary>
    private void Said(EngineeringRun run, DateTime now)
    {
        var may = Choice(run);
        if (run.ModeChoices.LastOrDefault() is { } said && said.Writers == may.Writers && said.Reason == may.Reason) return;
        run.ModeChoices.Add(new ModeChoice { At = now, Writers = may.Writers, Reason = may.Reason, Reserve = may.Reserve });
        if (run.ModeChoices.Count > EngineeringRun.MaxModeChoices) run.ModeChoices.RemoveRange(0, run.ModeChoices.Count - EngineeringRun.MaxModeChoices);
    }

    private EngineeringAttempt Attempt(EngineeringRun run, EngineeringTask t, string workerId, string? roleId, DateTime now)
    {
        // It starts from what it depends on, exactly: the accepted results, or the run's base when it depends on nothing.
        // A review of what would land starts from exactly what that go at landing combined.
        var inputs = t.Kind == TaskKind.CombinedReview && run.Landings.FirstOrDefault(l => l.Id == t.LandingId)?.Commit is { } combined ? [combined]
            : t.DependsOn.Select(d => run.TaskOf(d)?.OutputCommit).OfType<string>().Distinct().ToList();
        var a = new EngineeringAttempt
        {
            AttemptId = newId(), TaskId = t.Id, Number = run.Attempts.Count(x => x.TaskId == t.Id) + 1, WorkerId = workerId, RoleId = roleId,
            InputCommits = inputs.Count > 0 ? inputs : [run.BaseCommit], HandoffId = newSecret(), ReservedAt = now, ReadyAt = t.ReadyAt is { } ready && ready <= now ? ready : null,
        };
        run.Attempts.Add(a);
        (t.CurrentAttemptId, t.Note) = (a.AttemptId, null);
        return a;
    }

    private EngineeringResult Claim(EngineeringRun run, ClaimTask c, DateTime now)
    {
        if (run.Phase != RunPhase.Active) return No("not_active", "The run isn't handing out work now.");
        if (RunBudget.Stopped(run) is { } atBudget) return No(BudgetReached, "The run reached its budget, so no new work is given out until the person raises it: " + atBudget.Why);
        if (run.TaskOf(c.TaskId) is not { } t) return No("unknown_task", $"There's no task {c.TaskId} in this run.");
        if (run.Worker(c.WorkerId) is not { } w) return No("not_member", "Only a worker of this run can claim a task.");
        if (WorkStatus.Held(t.Status))
            return new EngineeringResult { Ok = false, Code = "already_claimed", Message = $"\"{t.Title}\" has been taken already.", TaskId = t.Id, OwnerId = run.Attempt(t.CurrentAttemptId)?.WorkerId };
        if (t.Status != WorkStatus.Ready) return No("not_ready", $"\"{t.Title}\" isn't ready to be taken ({t.Status}).");
        if (c.ExpectedTaskVersion is { } read && t.TaskVersion != read) return No("stale_task", $"\"{t.Title}\" has changed since you read it: read it again, then claim.");
        if (TaskKind.ByHost(t.Kind) || !t.AllowedRoleIds.Contains(w.RoleId)) return No("not_allowed", $"\"{t.Title}\" isn't for your role.");
        if (Busy(run, w.Id)) return No("busy", "You have a task already: hand it in first.");
        return Assign(run, t, w.Id, now) is { } why ? No("unavailable", why) : new EngineeringResult { TaskId = t.Id, AttemptId = t.CurrentAttemptId, OwnerId = w.Id };
    }

    // ---------------------------------------------------------------- an attempt's course

    private EngineeringResult Started(EngineeringRun run, Acknowledge c, DateTime now)
    {
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run.");
        if (!AttemptStatus.Active(a.Status)) return No("superseded", "That attempt is over.");
        if (a.Status == AttemptStatus.Reserved) Start(run, a, t, now);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    private static void Start(EngineeringRun run, EngineeringAttempt a, EngineeringTask t, DateTime now)
    {
        (a.Status, a.StartedAt, a.Deadline, a.Overdue) = (AttemptStatus.Running, now, now.AddMinutes(run.Limits.TaskMinutes), false);
        Set(t, WorkStatus.Running);
    }

    /// <summary>The attempt a worker's request is about, when it's that worker's and still the task's own; else why not.</summary>
    private static (EngineeringAttempt? Attempt, EngineeringTask? Task, EngineeringResult? Refused) Own(EngineeringRun run, string workerId, string attemptId)
    {
        if (run.Phase == RunPhase.Cancelled) return (null, null, No("cancelled", "This run was stopped: nothing more is taken for it."));
        if (run.Attempt(attemptId) is not { } a) return (null, null, No("unknown_attempt", "There's no such attempt in this run."));
        if (a.WorkerId != workerId) return (null, null, No("not_owner", "That attempt was given to someone else."));
        if (run.TaskOf(a.TaskId) is not { } t || t.CurrentAttemptId != a.AttemptId || a.Status is AttemptStatus.Revoked or AttemptStatus.Interrupted or AttemptStatus.Failed)
            return (null, null, No("superseded", "That attempt is over: the task was taken back or given out again. Stop work on it."));
        return (a, t, null);
    }

    private EngineeringResult Ask(EngineeringRun run, AskQuestion c, DateTime now)
    {
        var (a, t, refused) = Own(run, c.WorkerId, c.AttemptId);
        if (refused != null) return refused;
        if (string.IsNullOrWhiteSpace(c.Text)) return No("empty", "Say what you need to know.");
        if (a!.Status is not (AttemptStatus.Reserved or AttemptStatus.Running)) return No("not_running", a.Status == AttemptStatus.Blocked ? "You're waiting for an answer already." : "That attempt is handed in.");
        if (a.Status == AttemptStatus.Reserved) Start(run, a, t!, now);   // asking shows it has its brief
        // Its time stops while it waits for the person, and it keeps its task and its place.
        (a.Status, a.Remaining, a.Deadline) = (AttemptStatus.Blocked, a.Deadline - now, null);
        Set(t!, WorkStatus.Blocked);
        var q = new EngineeringQuestion { QuestionId = newId(), AttemptId = a.AttemptId, Text = c.Text.Trim(), AskedAt = now };
        run.Questions.Add(q);
        return new EngineeringResult { TaskId = t!.Id, AttemptId = a.AttemptId, QuestionId = q.QuestionId };
    }

    private static EngineeringResult Answer(EngineeringRun run, AnswerQuestion c, DateTime now)
    {
        if (run.Questions.FirstOrDefault(q => q.QuestionId == c.QuestionId) is not { } q) return No("unknown_question", "There's no such question in this run.");
        if (q.Status != EngineeringQuestion.Open) return No("question_closed", "That question isn't waiting for an answer any more.");
        if (string.IsNullOrWhiteSpace(c.Text)) return No("empty", "Give the answer.");
        if (run.Attempt(q.AttemptId) is not { Status: AttemptStatus.Blocked } a || run.TaskOf(a.TaskId) is not { } t) return No("question_closed", "Whoever asked is no longer waiting.");
        (q.Status, q.Answer, q.AnsweredAt) = (EngineeringQuestion.Answered, c.Text.Trim(), now);
        (a.Status, a.Deadline, a.Remaining) = (AttemptStatus.Running, now + (a.Remaining is { } left && left > TimeSpan.Zero ? left : TimeSpan.FromMinutes(run.Limits.TaskMinutes)), null);
        Set(t, WorkStatus.Running);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId, QuestionId = q.QuestionId };
    }

    private static void Withdraw(EngineeringRun run, string attemptId)
    {
        foreach (var q in run.Questions.Where(q => q.AttemptId == attemptId && q.Status == EngineeringQuestion.Open)) q.Status = EngineeringQuestion.Withdrawn;
    }

    /// <param name="seen">What was read of the session's process as it handed in, where the go's guard is counted (<see cref="HandedIn"/>); null: nothing was.</param>
    private EngineeringResult Submit(EngineeringRun run, SubmitResult c, DateTime now, StartedWithout? seen = null)
    {
        var (a, t, refused) = Own(run, c.WorkerId, c.AttemptId);
        if (refused != null) return refused;
        if (t!.Id != c.TaskId) return No("wrong_task", "That attempt is at another task.");
        // Only whoever was given the hand-off knows its id: a result without it isn't that worker's.
        if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(c.HandoffId ?? ""), System.Text.Encoding.UTF8.GetBytes(a!.HandoffId)))
            return No("wrong_handoff", "That isn't the hand-off id this attempt was given.");
        // The go's own worker is handing in: what was read of its session's process then is kept in this same change,
        // whatever becomes of the hand-in. A hand-in refused from here on (no verdict, in already) still leaves it
        // kept: a session seen without its guard has been without it, whatever it sends next.
        var noted = seen != null && seen.AttemptId == a.AttemptId && AttemptStatus.Active(a.Status) && Unguarded(run, seen) is { Ok: true, Replayed: false };
        var result = Handed(run, c, now, a, t);
        if (noted && !result.Ok) result.Changed = true;
        return result;
    }

    /// <summary>The hand-in itself, once it is known to be from the go's own worker (<see cref="Submit"/>).</summary>
    private EngineeringResult Handed(EngineeringRun run, SubmitResult c, DateTime now, EngineeringAttempt a, EngineeringTask t)
    {
        if (a.Status == AttemptStatus.Accepted || (a.Status == AttemptStatus.Submitted && TaskKind.Reads(t.Kind))) return No("already_submitted", "This attempt's result is in already.");
        if (string.IsNullOrWhiteSpace(c.Summary)) return No("empty", "Say what you did or found (summary).");
        // Handed in already and not yet confirmed: the same hand-in, asked for again. Nothing is changed and nothing is
        // read from the folder anew; whoever answers offers what was frozen the first time, and the first summary stands.
        if (a.Status == AttemptStatus.Submitted) return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
        var verdict = c.Verdict?.Trim().ToLowerInvariant();
        // A review says clean or findings: one that doesn't say is never taken for clean.
        if (TaskKind.Reads(t.Kind) && verdict is not (Clean or Findings)) return No("verdict_required", $"A review ends in a verdict: \"{Clean}\" when nothing needs fixing, \"{Findings}\" otherwise.");
        Withdraw(run, a.AttemptId);
        (a.Status, a.Summary, a.Verdict, a.Deadline, a.Remaining) = (AttemptStatus.Submitted, c.Summary.Trim(), TaskKind.Reads(t.Kind) ? verdict : null, null, null);
        a.StartedAt ??= now;   // handed in before its brief was seen to be read: that's both
        a.SubmittedAt = now;
        Set(t, WorkStatus.Submitted);
        if (!TaskKind.Reads(t.Kind)) t.Note = "Handed in, and not yet recorded: LlamaTree is freezing its folder, and its worker has then to confirm what was frozen.";
        // What it produced is the app's to read, not the worker's to state: its folder is frozen (a review's is compared with what it was given).
        Note(run, EngineeringOperation.Capture, a);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    /// <summary>
    /// What a worker sends back to confirm what was frozen for <paramref name="a"/>: a short name for the attempt, the
    /// frozen commit and its tree together, which only the worker the attempt was handed to can be given. Another
    /// commit or another tree has another token. Null while nothing is frozen.
    /// </summary>
    public static string? CaptureToken(EngineeringAttempt a) => a.FrozenCommit == null || a.FrozenTree == null ? null
        : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{a.AttemptId}\n{a.HandoffId}\n{a.FrozenCommit}\n{a.FrozenTree}")))[..32].ToLowerInvariant();

    /// <summary>
    /// The folder of a worker that handed in is frozen: noted with the attempt, which now waits for its worker to
    /// confirm it, for as long as a worker is given to pick a task up. Frozen once: a second commit for the same
    /// attempt is refused, so what was offered first is never replaced by the folder as it has become.
    /// </summary>
    private static EngineeringResult Frozen(EngineeringRun run, Freeze c, DateTime now)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run.");
        if (t.CurrentAttemptId != a.AttemptId) return No("superseded", "That attempt is over.");
        if (a.Status != AttemptStatus.Submitted || a.WorkerId == Host || t.Kind is not (TaskKind.Implementation or TaskKind.Fix)) return No("not_submitted", "That attempt has handed in nothing to freeze.");
        if (string.IsNullOrWhiteSpace(c.Commit) || string.IsNullOrWhiteSpace(c.Tree)) return No("no_output", "There's no commit and tree holding what was handed in.");
        if (a.FrozenCommit != null)
            return (a.FrozenCommit, a.FrozenTree) == (c.Commit, c.Tree) ? new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId }
                : No("already_frozen", $"This hand-in was frozen before, as commit {a.FrozenCommit}: it isn't frozen again as another.");
        // What was read inside the call that handed it in is what is frozen for it, and nothing read since.
        if (a.PreparedCommit != null && (a.PreparedCommit, a.PreparedTree) != (c.Commit, c.Tree))
            return No(NotAsPrepared, $"This folder was read as commit {a.PreparedCommit} inside the call that handed it in: it isn't frozen as another ({c.Commit}).");
        if (run.Repair is { } repair && (c.Changed == null || c.ChangedCount != c.Changed.Count ||
            c.Changed.Any(path => !repair.Intent.Scope.Contains(path) || !t.WriteScopes.Contains(path))))
            return No("repair_scope", "The complete hand-in must be confined to the exact files approved for this repair.");
        (a.FrozenCommit, a.FrozenTree, a.FrozenAt, a.Deadline, a.Overdue) = (c.Commit, c.Tree, now, now.AddMinutes(run.Limits.LaunchMinutes), false);
        (a.FrozenChanged, a.FrozenChangedCount) = (c.Changed == null ? null : [.. c.Changed], c.Changed == null ? null : c.ChangedCount ?? c.Changed.Count);
        t.Note = $"Its folder is frozen as commit {Short(c.Commit)}, which isn't its result yet: its worker has to confirm it.";
        t.TaskVersion++;
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    private static string Short(string commit) => commit.Length > 12 ? commit[..12] : commit;

    /// <summary>
    /// Notes what the folder of someone at work was read as, inside its own call to hand in (<see cref="Prepared"/>).
    /// That alone hands nothing in: the hand-in that follows in the same call is bound to it. Read again in a later
    /// call (the first came to nothing), the later reading stands.
    /// </summary>
    private static EngineeringResult Bound(EngineeringRun run, Prepared c)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run.");
        if (t.CurrentAttemptId != a.AttemptId) return No("superseded", "That attempt is over.");
        if (a.WorkerId == Host || t.Kind is not (TaskKind.Implementation or TaskKind.Fix) || a.Status is not (AttemptStatus.Reserved or AttemptStatus.Running or AttemptStatus.Blocked))
            return No("not_at_work", "That attempt isn't at work on something that changes files, so there's no folder of its to read for a hand-in.");
        if (string.IsNullOrWhiteSpace(c.Commit) || string.IsNullOrWhiteSpace(c.Tree)) return No("no_output", "There's no commit and tree holding what was read.");
        (a.PreparedCommit, a.PreparedTree) = (c.Commit, c.Tree);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    /// <summary>
    /// Puts a hand-in that is still to be frozen back as not handed in (<see cref="HandInAgain"/>): the attempt is at
    /// work again, with its time to hand in from now, and the id it handed in under is free to hand in with again.
    /// Nothing of the folder was read for it.
    /// </summary>
    private static EngineeringResult Unhanded(EngineeringRun run, HandInAgain c, DateTime now)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run.");
        if (t.CurrentAttemptId != a.AttemptId) return No("superseded", "That attempt is over.");
        if (!AttemptStatus.CapturePending(a) || a.WorkerId == Host || t.Kind is not (TaskKind.Implementation or TaskKind.Fix)) return No("not_submitted", "That attempt has no hand-in waiting to be frozen.");
        (a.Status, a.PreparedCommit, a.PreparedTree, a.Summary, a.SubmittedAt, a.Deadline, a.Overdue) = (AttemptStatus.Running, null, null, null, null, now.AddMinutes(run.Limits.TaskMinutes), false);
        Set(t, WorkStatus.Running);
        t.Note = c.Why;
        t.TaskVersion++;
        // The hand-in never happened: the same call, sent again under the same id, is a hand-in and not the old answer given again.
        foreach (var key in run.Receipts.Where(r => r.Value.Result.AttemptId == a.AttemptId && r.Value.Body.StartsWith(nameof(SubmitResult) + "{", StringComparison.Ordinal)).Select(r => r.Key).ToList())
            run.Receipts.Remove(key);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    /// <summary>
    /// A worker confirms what was frozen for its hand-in, and that commit and tree become its task's result: nothing
    /// else can. Whether the attempt is still the task's own is looked at again here, where nothing can change in
    /// between. A token for anything but what was frozen is refused and changes nothing. Confirmed again with the same
    /// token, it is answered as done.
    /// </summary>
    private EngineeringResult Confirm(EngineeringRun run, ConfirmResult c, DateTime now)
    {
        var (a, t, refused) = Own(run, c.WorkerId, c.AttemptId);
        if (refused != null) return refused;
        if (t!.Id != c.TaskId) return No("wrong_task", "That attempt is at another task.");
        if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(c.HandoffId ?? ""), System.Text.Encoding.UTF8.GetBytes(a!.HandoffId)))
            return No("wrong_handoff", "That isn't the hand-off id this attempt was given.");
        if (TaskKind.Reads(t.Kind)) return No("no_capture", "A review is handed in in one step, with its verdict: there's nothing frozen to confirm.");
        var right = CaptureToken(a) is { } token && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(c.Token ?? ""), System.Text.Encoding.UTF8.GetBytes(token));
        if (a.Status == AttemptStatus.Accepted)
            return right && a.OutputCommit == a.FrozenCommit ? new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId } : No("already_submitted", "This attempt's result is recorded already, and that token isn't for it.");
        if (a.Status != AttemptStatus.Submitted) return No("not_submitted", "Nothing is handed in for this attempt yet: call engineering_submit with a summary first. Its answer carries the token to confirm with.");
        if (a.FrozenCommit == null) return No("capture_pending", "LlamaTree hasn't frozen your folder yet, so there's nothing to confirm. Ask again in a moment (engineering_submit as you first sent it, or engineering_status): the answer then carries the token.");
        if (!right) return No("wrong_token", $"That token isn't for what was frozen for this attempt (commit {a.FrozenCommit}, tree {a.FrozenTree}). Nothing was recorded. Send the captureToken exactly as it was given to you.");
        // In time, by the clock of this very turn: a first confirmation that comes after the time the worker was told it
        // had is not taken, whether or not anyone has yet noticed that the time is up or stopped its session. (One
        // that came in time and is sent again was answered above, or is answered from what was kept.)
        if (a.Overdue || (a.Deadline is { } due && due <= now))
            return No(ConfirmLate, $"The {run.Limits.LaunchMinutes} minutes you had to confirm what was frozen (commit {a.FrozenCommit}) are over, so nothing was recorded as your result. That commit is kept and your folder is left as it is; the task is held for the person, who decides what happens to it. Stop work on it.");
        (a.Status, a.OutputCommit, a.OutputTree, a.Deadline, a.Overdue) = (AttemptStatus.Accepted, a.FrozenCommit, a.FrozenTree, null, false);
        (t.OutputCommit, t.Note) = (a.FrozenCommit, null);
        Set(t, WorkStatus.Accepted);
        // A session that isn't kept for a next task ends once its result is recorded, and not before: it had still to confirm.
        if (!run.Limits.KeepSessions) Note(run, EngineeringOperation.Stop, a);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    private EngineeringResult Captured(EngineeringRun run, Capture c)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run.");
        if (t.CurrentAttemptId != a.AttemptId) return No("superseded", "That attempt is over.");
        // Checks are accepted by what they came to, never by being said to be done.
        if (t.Kind == TaskKind.Verification) return No("evidence_required", "Checks are recorded with their evidence, not as done.");
        // The work of someone who writes is recorded in one way only: its folder is frozen, and its worker confirms
        // what was frozen (ConfirmResult). Never by being said to be recorded, whether or not anything is frozen,
        // whatever commit and tree are named, and whoever says so.
        if (a.WorkerId != Host && !TaskKind.Reads(t.Kind))
            return No(ConfirmRequired, "The work of someone who writes is recorded only when its worker confirms what was frozen for it (engineering_submit with the captureToken): nothing was recorded.");
        // A review is recorded once it has been handed in; the app's own work, while it's under way.
        if (!(a.Status == AttemptStatus.Submitted || (a.Status == AttemptStatus.Running && a.WorkerId == Host))) return No("not_submitted", "That attempt has handed nothing in to record.");
        var commit = string.IsNullOrWhiteSpace(c.OutputCommit) ? null : c.OutputCommit.Trim();
        if (commit == null && t.Kind == TaskKind.Integration) return No("no_output", "There's no commit holding its result, so nothing could start from it.");
        (a.Status, a.OutputCommit, a.OutputTree, a.FolderUnchanged, a.Deadline) = (AttemptStatus.Accepted, commit, commit == null ? null : c.OutputTree, c.Unchanged, null);
        (t.OutputCommit, t.Note) = (commit, a.WorkerId == Host ? t.Note : null);
        Set(t, WorkStatus.Accepted);
        // The run was over before this review was asked for: its session isn't kept for anything more.
        if (t.Kind == TaskKind.CombinedReview) Note(run, EngineeringOperation.Stop, a);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    private EngineeringResult Checked(EngineeringRun run, RecordChecks c, DateTime now)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { Kind: TaskKind.Verification } t) return No("unknown_attempt", "There's no such go at the checks in this run.");
        if (t.CurrentAttemptId != a.AttemptId || a.Status != AttemptStatus.Running) return No("superseded", "That go at the checks is over.");
        // About the candidate these checks were given, under the plan as it is, by a profile as the person approved it:
        // a result from anything else says nothing here, however green.
        var candidate = a.InputCommits.Count == 1 ? a.InputCommits[0] : null;
        foreach (var e in c.Evidence) CheckPolicy.Blank(e);
        foreach (var e in c.Evidence)
            if (e.CandidateCommit != candidate || e.PlanRevision != run.PlanRevision || run.Checks.FirstOrDefault(p => p.Id == e.ProfileId) is not { } profile || profile.Version != e.ProfileVersion)
                return No("stale_evidence", "Those results are for another candidate, plan or version of the checks, so they say nothing about this one.");
        // And made for this: by this run, for a go at the candidate's own checks (not to look into a failure, not on a
        // copy with a file broken, not for the branch), for this very go or none yet, and on the candidate's own files
        // where the run knows them. Anything else is another go's result under this one's name, and isn't kept.
        var tree = candidate == null ? null : run.Attempts.LastOrDefault(o => o.OutputCommit == candidate && o.OutputTree is { Length: > 0 })?.OutputTree;
        if (c.Evidence.FirstOrDefault(e => Foreign(run, e, CheckPurpose.Candidate, a.AttemptId, tree) != null) is { } foreign)
            return No(ForeignEvidence, $"A result among those ({(foreign.EvidenceId.Length > 0 ? foreign.EvidenceId : "without an id")}) wasn't made for this go at this run's checks: {Foreign(run, foreign, CheckPurpose.Candidate, a.AttemptId, tree)} Nothing was recorded.");
        if (EngineeringApplications.Configured(run) || c.Application != null)
        {
            var files = tree ?? c.Evidence.FirstOrDefault()?.TreeId;
            if (candidate == null || files == null || !EngineeringApplications.Fits(run, c.Application,
                new(run.RunId, t.Id, a.AttemptId, CheckPurpose.Candidate, candidate, files, run.BaseCommit, null, null)))
                return No(ForeignEvidence, "The application evidence is missing, no longer current, or for another candidate or attempt. Nothing was recorded.");
            run.Applications!.Results.Add(c.Application!);
        }
        foreach (var e in c.Evidence)
        {
            e.AttemptId = a.AttemptId;
            // A pass was judged against one trying of the checks on the starting commit. If that isn't the one the run
            // holds now, the judgment is about something else: decided here, where nothing else can change in between.
            if (e.Outcome == CheckOutcome.Passed && run.Checks.First(p => p.Id == e.ProfileId).Steps.Any(s => s.Tests) && (e.BaselineId == null || e.BaselineId != run.Preflight?.Id))
                (e.Outcome, e.Note) = (CheckOutcome.Incomplete, "The checks ended well, and what they were to be held against (the same checks on the commit the run started from) isn't what the run holds now. Run them again.");
            // A pass says what each of its steps did. One that comes in with no list of them, a list that has none, other
            // steps than the checks have, or a step that doesn't itself say it ran, ended with 0 and passed, shows nothing
            // of them. (A run kept with such a result still loads: it reads as a pass by earlier rules, never verified. EngineeringBoard.Earlier.)
            if (e.Outcome == CheckOutcome.Passed && run.Checks.First(p => p.Id == e.ProfileId) is { Steps.Count: > 0 } its && !CheckPolicy.SaysEachStep(its, e))
                (e.Outcome, e.Note) = (CheckOutcome.Incomplete, "The checks are said to have passed, and what each of their steps did didn't come with that, so nothing can be said of them. Run them again.");
        }
        run.Evidence.AddRange(c.Evidence);
        // And each go that was made for them, with what it was for: kept where the results are, and not where they are refused.
        if (c.Goes != null) run.CheckGoes.AddRange(c.Goes);
        // The person's examples, where the run keeps any: what applying them came to is kept with the go, and a go that
        // ended well on a tree they don't hold on is a failed check. With none kept, nothing here is touched.
        if (EngineeringBehaviour.Current(run) != null)
        {
            run.Behaviour.AddRange((c.Behaviour ?? []).Where(b => run.Acceptance.Any(s => s.Version == b.Version && s.Identity == b.Identity)));
            EngineeringBehaviour.Stamp(run);
            foreach (var e in c.Evidence)
                if (EngineeringBehaviour.Verdict(run, e.TreeId, EngineeringBehaviour.RoleOf(run)) is { } shown) EngineeringBehaviour.Fail(run, e, shown);
        }
        var missing = run.Checks.Where(p => c.Evidence.All(e => e.ProfileId != p.Id)).Select(p => p.Name).ToList();
        var bad = c.Evidence.Where(e => e.Outcome != CheckOutcome.Passed).ToList();
        a.Deadline = null;
        if (run.Checks.Count > 0 && missing.Count == 0 && bad.Count == 0 && c.Application is not { Passed: false })
        {
            a.Status = AttemptStatus.Accepted;
            Set(t, WorkStatus.Accepted);
        }
        else
        {
            a.Status = AttemptStatus.Failed;
            Set(t, WorkStatus.Failed);
            t.Note = run.Checks.Count == 0 ? "No checks were agreed for this run, so nothing has verified the candidate."
                : missing.Count > 0 ? "Not run: " + string.Join(", ", missing) + "."
                : string.Join(" ", bad.Select(e => $"{run.Checks.First(p => p.Id == e.ProfileId).Name}: {e.Note ?? e.Outcome}"));
            if (c.Application is { Passed: false } app) t.Note = (t.Note + " Application checks: " + app.Why).Trim();
            a.Error = t.Note;
            // Before anyone is asked to mend it: which tasks the failure comes from is looked for, where that can be
            // told (a new failure, several tasks, goes left). Noted either way, with why when nothing is run.
            if (EngineeringIsolation.Begin(run, a, bad, newId(), now)) Note(run, EngineeringOperation.Diagnose, a);
        }
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    /// <summary>
    /// Whether a decision of the person's about <paramref name="t"/> was made on the task as it is: null when
    /// <paramref name="seen"/> is exactly what the task is now. Otherwise why it is refused, with what the task is now
    /// (<see cref="EngineeringResult.Current"/>): the same task holds, in turn, the checks and the reviews of each
    /// candidate and each go at them, so its id alone doesn't say which of those the person was looking at. Decided
    /// here, where nothing can change in between. Nothing of the run is touched by it.
    /// </summary>
    /// <param name="required">Whether a decision that says nothing of what it was made on is refused too (unbound_decision); else it is only compared when it says.</param>
    private static EngineeringResult? NotAsShown(EngineeringRun run, EngineeringTask t, DecisionBinding? seen, bool required = true)
    {
        var now = DecisionBinding.Of(run, t);
        if (seen == now || (seen == null && !required)) return null;
        return seen == null
            ? new EngineeringResult { Ok = false, Code = UnboundDecision, TaskId = t.Id, Current = now, Message = $"That decision about \"{t.Title}\" doesn't say what it was made on, so it wasn't taken: the task may hold another failure or finding by now. Look at it as it is shown now, and decide on that." }
            : new EngineeringResult { Ok = false, Code = StaleDecision, TaskId = t.Id, Current = now, Message = $"\"{t.Title}\" isn't as it was when you decided: {seen.Differs(now)} Nothing was changed. Look at it as it is now, and decide on that." };
    }

    private static EngineeringResult Excepted(EngineeringRun run, AcceptException c, DateTime now)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (run.TaskOf(c.TaskId) is not { } t) return No("unknown_task", $"There's no task {c.TaskId} in this run.");
        // Made on another failure or finding than the task holds now: said first, whatever else is wrong with it.
        if (c.Seen != null && NotAsShown(run, t, c.Seen) is { } stale) return stale;
        if (string.IsNullOrWhiteSpace(c.Reason)) return No("empty", "Say why it's accepted as it is: the reason is kept with the run.");
        var failedChecks = t.Kind == TaskKind.Verification && t.Status == WorkStatus.Failed;
        var finding = t.Kind == TaskKind.Review && t.Status == WorkStatus.Accepted && t.Exception == null && run.Attempt(t.CurrentAttemptId)?.Verdict == Findings;
        // A review that found nothing, by a session without the guard its role requires: not a pass, and theirs to accept with a reason.
        if (!failedChecks && !finding && !ProviderChoice.Unguarded(run, t)) return No("nothing_to_accept", $"\"{t.Title}\" has no failed check or finding to accept as it is.");
        // Nothing is accepted unseen: a decision that doesn't say what it was made on is not taken for whatever is there now.
        if (NotAsShown(run, t, c.Seen) is { } unbound) return unbound;
        // Kept with the reason: what exactly was accepted, as it was shown.
        (t.Exception, t.ExceptionFor, t.ExceptionAt) = (c.Reason.Trim(), c.Seen, now);
        if (failedChecks) Set(t, WorkStatus.Accepted);
        else t.TaskVersion++;
        return new EngineeringResult { TaskId = t.Id };
    }

    // ---------------------------------------------------------------- mending the candidate

    /// <summary>
    /// What is wrong with the candidate once its checks and every review of it have come to something: the checks' task
    /// when they didn't pass, the reviews that found something, and whether that's for the app to have mended by itself.
    /// Checks that fail just as they did before the run began aren't: whether they're the run's to mend is the person's
    /// to say. Null while anything is still under way, when nothing is wrong, or when the person accepted it as it is.
    /// </summary>
    internal static (EngineeringTask? Checks, List<EngineeringTask> Findings, bool Auto)? Unsettled(EngineeringRun run)
    {
        if (run.Tasks.FirstOrDefault(t => t.Kind == TaskKind.Verification) is not { } checks || run.CandidateTask() is not { Status: WorkStatus.Accepted, OutputCommit: { } candidate }) return null;
        var reviews = run.Tasks.Where(t => t.Kind == TaskKind.Review).ToList();
        if (checks.Status is not (WorkStatus.Accepted or WorkStatus.Failed) || reviews.Any(r => r.Status != WorkStatus.Accepted)) return null;
        var failed = checks.Status == WorkStatus.Failed ? checks : null;
        var findings = reviews.Where(r => r.Exception == null && run.Attempt(r.CurrentAttemptId)?.Verdict == Findings).ToList();
        if (failed == null && findings.Count == 0) return null;
        // What this go at the checks found, and nothing an earlier go at the same candidate did: a go that left no
        // result (LlamaTree couldn't record it) says nothing about the candidate. Evidence kept before the go was
        // noted with it counts as before.
        var results = run.Checks.Select(p => run.Evidence.LastOrDefault(e => e.ProfileId == p.Id && e.CandidateCommit == candidate && (e.AttemptId == null || e.AttemptId == checks.CurrentAttemptId))).ToList();
        // Only a check that ran and failed where it passed before is taken up unasked. One that couldn't be run, that
        // fails as it did before the run began, or whose failure can't be told from one that was there, is the person's.
        var newlyFailed = failed != null && results.Count > 0 && results.All(e => e != null) && results.Any(e => e!.Outcome == CheckOutcome.Failed);
        var application = EngineeringApplications.Current(run);
        var repair = failed != null && application is { Repair: true } && results.All(e => e?.Outcome == CheckOutcome.Passed)
            && EngineeringApplications.Fits(run, application, application.Target);
        return (failed, findings, newlyFailed || findings.Count > 0 || repair);
    }

    /// <summary>
    /// Sends the candidate back: a task for someone who writes, starting from the candidate exactly, accepted when what
    /// failed passes and what was found is dealt with. It may write wherever any of the plan's tasks could (anywhere,
    /// if one of them could), and a result that changes something else is refused like any other task's. The checks and every review then wait for its result, and are
    /// done afresh on it: nothing said about the old candidate counts for the new one.
    /// </summary>
    /// <param name="seen">For the person's asking (<paramref name="asked"/>): the failed checks or the finding they were looking at, which must still be what is wrong. LlamaTree's own mending, decided on the run as it is in the same step, has none.</param>
    private EngineeringResult Mend(EngineeringRun run, string? note, DateTime now, DecisionBinding? seen = null, bool asked = false)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        // What they were looking at is no task of this run (or of another run altogether): nothing here is what they decided on.
        if (seen != null && (seen.RunId != run.RunId || run.TaskOf(seen.TaskId) == null))
            return new EngineeringResult { Ok = false, Code = StaleDecision, Message = "What you asked to have mended isn't in this run as it is now. Nothing was changed. Look at it as it is now, and decide on that." };
        if (seen != null && NotAsShown(run, run.TaskOf(seen.TaskId)!, seen) is { } stale) return stale;
        if (Unsettled(run) is not { } wrong || run.CandidateTask() is not { } basis || run.Tasks.First(t => t.Kind == TaskKind.Verification) is not { } checks)
            return No("nothing_to_fix", "There's nothing to mend now: the checks and the reviews are still under way, or nothing failed and nothing was found.");
        if (asked)
        {
            // Asked for on one failure or finding, as it was shown: it must be one of those that are wrong now.
            var about = seen == null ? null : run.TaskOf(seen.TaskId);
            var first = wrong.Checks ?? wrong.Findings[0];
            if (about == null) return NotAsShown(run, first, null)!;
            if (about != wrong.Checks && !wrong.Findings.Contains(about))
                return new EngineeringResult { Ok = false, Code = StaleDecision, TaskId = about.Id, Current = DecisionBinding.Of(run, first), Message = $"\"{about.Title}\" isn't what is wrong with the result now. Nothing was changed. Look at it as it is now, and decide on that." };
        }
        if (PullRequests.RepairOrder.AttemptsSpent(run))
            return No("repair_attempts", "This repair has no further writer attempts reserved.");
        var writers = run.Roles.Where(r => r.Writes).Select(r => r.Id).ToList();
        if (writers.Count == 0) return No("nobody_writes", "Nobody in this run writes, so there's nobody to mend it.");
        // What LlamaTree found of where the failed checks come from, when it isolated them: told to whoever mends it.
        // Anything else it came to (unstable, inconclusive, not isolated, not searched) blames nobody and changes nothing here.
        var isolated = wrong.Checks != null && EngineeringIsolation.Of(run) is { Isolated: true } found ? found : null;

        var accepted = new List<string>();
        // Each whole, however long: whoever mends it is sent a short brief that says so, and reads the whole a page at a
        // time (engineering_brief). What matters most in a finding may well be said last.
        if (wrong.Checks != null) accepted.Add(EngineeringApplications.Current(run) is { Repair: true } app
            ? "Keep the approved application scenarios unchanged. Correct the reproduced failures. " + app.Why
            : "The checks LlamaTree runs pass. Now: " + wrong.Checks.Note);
        if (isolated != null) accepted.AddRange(EngineeringIsolation.Brief(run, isolated));
        foreach (var review in wrong.Findings)
            accepted.Add($"What {run.Role(run.Attempt(review.CurrentAttemptId)?.RoleId ?? "")?.Title ?? "the reviewer"} found is dealt with: {run.Attempt(review.CurrentAttemptId)?.Summary}");
        if (!string.IsNullOrWhiteSpace(note)) accepted.Add("The person says: " + note.Trim());
        run.FixRound++;
        // It may write where the plan's tasks could, and nowhere else: mending isn't leave to change what the plan kept out of reach.
        // Mending a failure that was isolated, and nothing a reviewer found besides: where the tasks concerned could write, and no further.
        var concerned = isolated != null && wrong.Findings.Count == 0 ? isolated.Concerns.Select(run.TaskOf).OfType<EngineeringTask>().ToList() : [];
        var pieces = concerned.Count > 0 ? concerned : run.Tasks.Where(t => t.Kind == TaskKind.Implementation).ToList();
        var scopes = pieces.Any(t => t.WriteScopes.Count == 0) ? [] : pieces.SelectMany(t => t.WriteScopes).Distinct(StringComparer.Ordinal).ToList();
        var fix = new EngineeringTask
        {
            Id = newId(), Kind = TaskKind.Fix, Title = $"Mend the candidate ({(wrong.Checks != null ? "the checks failed" : "a reviewer found something")}), time {run.FixRound}",
            DependsOn = [basis.Id], AllowedRoleIds = writers, Acceptance = accepted, WriteScopes = scopes, Priority = int.MaxValue, Order = run.Tasks.Count,
        };
        run.Tasks.Add(fix);
        if (isolated != null)
        {
            // Offered first to whoever wrote the tasks concerned; the tasks it shows without keep their commits, as every accepted task does.
            (isolated.FixTaskId, fix.OfferFirst) = (fix.Id, EngineeringIsolation.Writers(run, isolated) is { Count: > 0 } first ? first : null);
        }
        // What its result is checked and reviewed as: the new candidate, from nothing. What the person accepted of the
        // old one is kept as history, and is not carried over: it was given for that candidate, as they were shown it.
        Supersede(run, run.Tasks.Where(t => t.Kind is TaskKind.Verification or TaskKind.Review), now, "The result it was accepted for was sent back to be mended, and what was mended is checked and reviewed anew.");
        foreach (var t in run.Tasks.Where(t => t.Kind is TaskKind.Verification or TaskKind.Review))
        {
            t.DependsOn = [.. t.DependsOn.Select(d => d == basis.Id ? fix.Id : d)];
            (t.Exception, t.ExceptionFor, t.ExceptionAt, t.Note) = (null, null, null, null);
            Set(t, WorkStatus.Pending);
        }
        return new EngineeringResult { TaskId = fix.Id };
    }

    /// <summary>
    /// Keeps what the person accepted as it was for <paramref name="tasks"/>, which is about to stop standing, as
    /// history on the run (<see cref="EngineeringRun.SupersededDecisions"/>): the reason, what exactly it was given
    /// for, when, and when and why it stopped standing. Nothing reads it back into a task.
    /// </summary>
    private static void Supersede(EngineeringRun run, IEnumerable<EngineeringTask> tasks, DateTime now, string why) =>
        run.SupersededDecisions.AddRange(tasks.Where(t => t.Exception != null).Select(t => new SupersededDecision
        {
            TaskId = t.Id, What = t.Title, Reason = t.Exception!, For = t.ExceptionFor, At = t.ExceptionAt, SupersededAt = now, Why = why,
        }));

    private static EngineeringResult Failed(EngineeringRun run, Fail c, DateTime now)
    {
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run.");
        if (!AttemptStatus.Active(a.Status) || t.CurrentAttemptId != a.AttemptId) return No("superseded", "That attempt is over.");
        Withdraw(run, a.AttemptId);
        (a.Status, a.Error, a.Deadline) = (AttemptStatus.Failed, c.Reason, null);
        // Given out again by itself only for a passing reason, and only as often as the person allowed.
        if (c.Transient && a.Number <= run.Limits.Retries)
        {
            Set(t, WorkStatus.Ready, now);
            t.Note = $"Given out again after: {c.Reason}";
        }
        else
        {
            Set(t, WorkStatus.Failed);
            t.Note = c.Reason;
        }
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    private static EngineeringResult Interrupted(EngineeringRun run, Interrupt c)
    {
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run.");
        if (!AttemptStatus.Active(a.Status) || t.CurrentAttemptId != a.AttemptId) return No("superseded", "That attempt is over.");
        Withdraw(run, a.AttemptId);
        // Nobody else gets the task, or this worker another, until someone has looked: its files may still be changing.
        (a.Status, a.Error, a.Deadline) = (AttemptStatus.Interrupted, c.Reason, null);
        Set(t, WorkStatus.Interrupted);
        t.Note = c.Reason;
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    private static EngineeringResult Again(EngineeringRun run, string taskId, string from, DateTime now, DecisionBinding? seen)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (run.TaskOf(taskId) is not { } t) return No("unknown_task", $"There's no task {taskId} in this run.");
        // For the go that was shown as failed or interrupted: asked twice, or late, it isn't done to the go after it.
        if (seen != null && NotAsShown(run, t, seen) is { } stale) return stale;
        if (t.Kind is TaskKind.Implementation or TaskKind.Fix && PullRequests.RepairOrder.AttemptsSpent(run))
            return No("repair_attempts", "This repair has no further writer attempts reserved.");
        if (t.Status != from) return No("not_" + from, $"\"{t.Title}\" isn't {from}, so there's nothing to give out again.");
        if (NotAsShown(run, t, seen) is { } unbound) return unbound;
        Set(t, WorkStatus.Ready, now);
        return new EngineeringResult { TaskId = t.Id };
    }

    /// <summary>
    /// Whether <paramref name="t"/> is the checks of a run, accepted on a pass an earlier LlamaTree gave (see <see cref="Recheck"/>).
    /// Set of checks by set: a pass of one by the rules as they are says nothing of another, so each needs its own, and
    /// one that has only a pass by earlier rules has the checks run again.
    /// </summary>
    public static bool OnEarlierRules(EngineeringRun run, EngineeringTask t) =>
        t is { Kind: TaskKind.Verification, Status: WorkStatus.Accepted, Exception: null }
        // By the evidence of its current go; evidence from before goes were noted on it counts for the candidate it names.
        && run.Evidence.Any(e => EngineeringBoard.Earlier(run, e) && (e.AttemptId == t.CurrentAttemptId || (e.AttemptId == null && run.Attempt(t.CurrentAttemptId)?.InputCommits.Contains(e.CandidateCommit) == true))
            && !run.Evidence.Any(o => o.AttemptId == t.CurrentAttemptId && o.ProfileId == e.ProfileId && o.Outcome == CheckOutcome.Passed && !EngineeringBoard.Earlier(run, o)));

    private static EngineeringResult Rechecked(EngineeringRun run, string taskId, DateTime now)
    {
        if (run.Phase != RunPhase.Active || RunStatus.Over(Status(run))) return No("over", "This run is over: its result stands as it was given.");
        if (run.TaskOf(taskId) is not { } t || !OnEarlierRules(run, t)) return No("not_earlier", "Those checks didn't pass by the rules of an earlier LlamaTree, so they stand.");
        Set(t, WorkStatus.Ready, now);
        return new EngineeringResult { TaskId = t.Id };
    }

    private static EngineeringResult Placed(EngineeringRun run, Provisioned c)
    {
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run.");
        if (t.CurrentAttemptId != a.AttemptId || a.Status != AttemptStatus.Reserved) return No("superseded", "That attempt is over, or already under way.");
        (a.Worktree, a.StartCommit, a.Guard, a.Launch) = (c.Worktree, c.StartCommit, c.Guard, c.Launch);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    /// <summary>
    /// What was seen of a session's launch (<see cref="StartedWithout"/>). The guard a go's role requires is credited
    /// here and nowhere else: when the command the session was started with carries what was asked, as arguments
    /// (<see cref="LaunchRecord.Carries"/>: the same text inside another argument or in quoted text is not that). A command that
    /// doesn't, and one that couldn't be read, leave it missing, with why. It is a fact about the launch, so it is
    /// kept whenever it comes: a review handed in before it isn't clean until then, and is as soon as it is.
    /// </summary>
    private static EngineeringResult Unguarded(EngineeringRun run, StartedWithout c)
    {
        if (run.Attempt(c.AttemptId) is not { Launch: { Asked: { } asked } launch } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run, or nothing was asked of its session.");
        var carries = LaunchRecord.Carries(c.Command, asked, launch.Command);
        if (c.Restart)
        {
            // A process of the session as it was started, whenever before the hand-in that was and whatever came of the
            // launch so far. Started with the guard, it says nothing here: the guard is credited where the launch is
            // looked at, and checked again at the hand-in. Started without it, the session has run without its guard
            // and had the chance to write: the guard is lost for this go, and no later start gives it back.
            if (carries || c.Command == null || launch.LostAtRestart) return new EngineeringResult { Replayed = true };
            launch.Offers ??= launch.Given;
            launch.MissingWhy = LaunchRecord.NotCarriedAtRestart(launch.Provider, asked, c.Command, LaunchRecord.WhyNotCarried(c.Command, asked, launch.Command)!);
            (a.Guard, launch.Given, launch.Missing, launch.Confirmed, launch.Ran, launch.Started, launch.LostAtRestart) = (null, null, true, false, c.Command, c.Stamp, true);
            t.TaskVersion++;
            return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
        }
        if (c.HandIn)
        {
            // The session as it hands its work in. The person can edit a session's command and start it again in the
            // window: the same session, another process. A guard that is counted is the guard of the process that was
            // seen; it stays counted only if the process handing in was started with it too (seen again, here), and
            // one that wasn't, or can't be read now, loses it, with why. A guard that isn't counted gains nothing here.
            if (!launch.Seen) return new EngineeringResult { Replayed = true };
            if (carries)
            {
                if (launch.Ran == c.Command && (c.Stamp == null || launch.Started == c.Stamp)) return new EngineeringResult { Replayed = true };
                (launch.Ran, launch.Started) = (c.Command, c.Stamp ?? launch.Started);
            }
            else
            {
                var again = c.Stamp != null && launch.Started != null && c.Stamp != launch.Started;
                launch.Offers ??= launch.Given;
                launch.MissingWhy = c.Command == null ? LaunchRecord.NotReadAtHandIn(launch.Provider, asked)
                    : LaunchRecord.NotCarriedAtHandIn(launch.Provider, asked, c.Command, again, LaunchRecord.WhyNotCarried(c.Command, asked, launch.Command)!);
                (a.Guard, launch.Given, launch.Missing, launch.Confirmed, launch.Ran, launch.Started, launch.LostAtHandIn) = (null, null, true, false, c.Command, c.Stamp, true);
            }
            t.TaskVersion++;
            return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
        }
        // What handed the review in, or a process of the session before it, was seen not to have the guard: what another process of the session was started with doesn't give it back.
        if (launch.LostAtHandIn || launch.LostAtRestart) return new EngineeringResult { Replayed = true };
        // A launch kept before this was noted, and still not seen: it stays as it is, which is not counted (LaunchRecord.NeverSeen).
        if (launch.Confirmed == null && c.Command == null) return new EngineeringResult { Replayed = true };
        if (launch.Confirmed == true && carries) return new EngineeringResult { Replayed = true };
        if (carries)
            (a.Guard, launch.Given, launch.Missing, launch.MissingWhy, launch.Confirmed, launch.Ran, launch.Started) = (launch.Offers ?? launch.Given, launch.Offers ?? launch.Given, false, null, true, c.Command, c.Stamp);
        else
        {
            launch.Offers ??= launch.Given;   // what it would give, were it seen: kept, for a launch from before that was noted apart
            (a.Guard, launch.Given, launch.Missing, launch.Confirmed, launch.Ran) = (null, null, true, launch.Confirmed == null ? null : false, c.Command);
            launch.MissingWhy = c.Command != null ? LaunchRecord.NotCarried(launch.Provider, asked, c.Command, LaunchRecord.WhyNotCarried(c.Command, asked, launch.Command)!) : LaunchRecord.NotRead(launch.Provider, asked);
        }
        t.TaskVersion++;
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    private static EngineeringResult Held(EngineeringRun run, Hold c, DateTime now)
    {
        if (run.Attempt(c.AttemptId) is not { Deadline: { } due } a || !AttemptStatus.Active(a.Status) || run.TaskOf(a.TaskId) is not { } t || t.CurrentAttemptId != a.AttemptId)
            return No("superseded", "That attempt has no time running.");
        (a.Remaining, a.Deadline, t.Note) = (due - now, null, c.Note);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    private static EngineeringResult Gone(EngineeringRun run, SessionGone c)
    {
        if (run.Worker(c.WorkerId) is not { } w || w.SessionId != c.Session || Busy(run, w.Id)) return No("superseded", "That worker has another session by now, or a task.");
        w.SessionId = null;
        return new EngineeringResult();
    }

    private static EngineeringResult Unheld(EngineeringRun run, Unhold c, DateTime now)
    {
        if (run.Attempt(c.AttemptId) is not { Deadline: null, Remaining: { } left } a || !AttemptStatus.Active(a.Status) || a.Status == AttemptStatus.Blocked || run.TaskOf(a.TaskId) is not { } t || t.CurrentAttemptId != a.AttemptId)
            return No("superseded", "That attempt isn't held.");
        (a.Deadline, a.Remaining, t.Note) = (now + (left > TimeSpan.Zero ? left : TimeSpan.FromMinutes(run.Limits.LaunchMinutes)), null, null);
        return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
    }

    private static EngineeringResult Done(EngineeringRun run, OperationDone c, DateTime now)
    {
        if (run.Operations.FirstOrDefault(o => o.OperationId == c.OperationId) is not { } op) return No("unknown_operation", "There's no such operation in this run.");
        if (op.Kind == EngineeringOperation.Launch && c.SessionId is { Length: > 0 } session)
        {
            // This is the word that lets the session start. A run that was stopped meanwhile, or an attempt that's over, gets none.
            if (run.Phase == RunPhase.Cancelled || run.Attempt(op.AttemptId) is not { Status: AttemptStatus.Reserved } a || run.TaskOf(a.TaskId)?.CurrentAttemptId != a.AttemptId || run.Worker(a.WorkerId) is not { } w)
                return No("superseded", "That attempt is over, so no session is started for it.");
            (w.SessionId, a.SessionId) = (session, session);
            // Its session exists and has its brief: its time for the task runs from here, whether or not it reads its status.
            if (run.TaskOf(a.TaskId) is { } begun) Start(run, a, begun, now);
        }
        op.State = EngineeringOperation.Done;
        return new EngineeringResult { AttemptId = op.AttemptId };
    }

    /// <summary>
    /// What a step the app carried out came to, and the step done, in one change (see <see cref="Finish"/>). What came
    /// of an attempt that's over (the plan changed, the run was stopped, its task was given out again) is dropped: the
    /// outcome's own rule refuses it, and the step is simply done. An outcome the run can't take for an attempt that's
    /// still its task's own fails that task with the reason, for the person to have it done again: the trouble is
    /// LlamaTree's, and says nothing about the work.
    /// </summary>
    private EngineeringResult Finished(EngineeringRun run, Finish c, DateTime now)
    {
        if (run.Operations.FirstOrDefault(o => o.OperationId == c.OperationId) is not { } op) return No("unknown_operation", "There's no such operation in this run.");
        // What a step came to is taken for that step only: for the attempt it was noted for, and of the kind such a
        // step comes to. That it failed can be said of any step.
        var (about, fits) = c.Outcome switch
        {
            Capture o => (o.AttemptId, op.Kind is EngineeringOperation.Capture or EngineeringOperation.Integrate),
            Freeze o => (o.AttemptId, op.Kind == EngineeringOperation.Capture),
            HandInAgain o => (o.AttemptId, op.Kind == EngineeringOperation.Capture),
            RecordChecks o => (o.AttemptId, op.Kind == EngineeringOperation.Verify),
            RecordDiagnosis o => (o.AttemptId, op.Kind == EngineeringOperation.Diagnose),
            // Past its time; or a hand-in that can't be frozen with certainty, whose session is no longer there to hand in again.
            Interrupt o => (o.AttemptId, op.Kind is EngineeringOperation.Reconcile or EngineeringOperation.Capture),
            // In hand when the run reached its budget: stopped and kept.
            BudgetHeld o => (o.AttemptId, op.Kind == EngineeringOperation.Budget),
            Fail o => (o.AttemptId, true),
            _ => (op.AttemptId, true),
        };
        if (about != op.AttemptId || !fits) return No(WrongOperation, "That isn't what this step comes to, or it is about another attempt than the step was noted for: nothing was changed.");
        // And once: a step that is done records nothing more. Only that it failed is still taken (a session that was
        // bound, which marks its start done, and then couldn't be started), by the rule for any failure.
        if (op.State != EngineeringOperation.PendingState && c.Outcome is not (null or Fail)) return No(OperationOver, "That step was done before, so what it is said to have come to now isn't taken: nothing was changed.");
        var result = c.Outcome switch
        {
            null => new EngineeringResult(),
            Capture o => Captured(run, o),
            Freeze o => Frozen(run, o, now),
            HandInAgain o => Unhanded(run, o, now),
            RecordChecks o => Checked(run, o, now),
            RecordDiagnosis o => Diagnosed(run, o, now),
            Fail o => Failed(run, o, now),
            Interrupt o => Interrupted(run, o),
            BudgetHeld o => HeldForBudget(run, o),
            _ => No("unknown_command", "That isn't something a step comes to."),
        };
        // Refused whole, with the step still to be done: nothing was wrong with the attempt, which still waits for its folder to be frozen or its worker to confirm.
        if (result.Code == ConfirmRequired) return result;
        if (!result.Ok && run.Phase != RunPhase.Cancelled && run.Attempt(op.AttemptId) is { } a && AttemptStatus.Active(a.Status) && run.TaskOf(a.TaskId) is { } t && t.CurrentAttemptId == a.AttemptId)
            Failed(run, new Fail(a.AttemptId, $"LlamaTree couldn't record what this came to ({result.Code}): {result.Message} Nothing was found wrong with the work itself: have it done again."), now);
        op.State = EngineeringOperation.Done;
        return new EngineeringResult { TaskId = run.Attempt(op.AttemptId)?.TaskId, AttemptId = op.AttemptId };
    }

    // ---------------------------------------------------------------- the run as a whole

    /// <summary>
    /// Why the person's stopping, pausing or carrying on isn't taken: it was asked of another run, or this run is over
    /// (its last check or review came in, or it was stopped, perhaps while the window still showed it under way).
    /// A run that is over stays exactly as it ended: stopping it would hide its result, and pausing it would make it
    /// one that is under way again. Null when the run is under way. Decided here, in the run's turn, where nothing
    /// can end the run in between.
    /// </summary>
    private static EngineeringResult? NotUnderWay(EngineeringRun run, string? asked, string what, bool stopping = false)
    {
        if (asked != null && asked != run.RunId) return No(WrongRun, $"That was asked of the run {asked}, and this is {run.RunId}: nothing was changed.");
        var status = Status(run);
        if (!RunStatus.Over(status) || (stopping && status == RunStatus.Cancelled)) return null;   // stopping a stopped run is said by its own rule
        return No(RunOver, status == RunStatus.Cancelled ? $"This run is over: it was stopped, so it can't be {what}. Nothing was changed."
            : $"This run is over: it finished while that was being asked, and its result stands as it is, so it wasn't {what}. Nothing was changed.");
    }

    private static EngineeringResult Phase(EngineeringRun run, string from, string to)
    {
        if (run.Phase != from) return No("not_" + from, $"The run is {run.Phase}.");
        run.Phase = to;
        return new EngineeringResult();
    }

    private EngineeringResult Cancelled(EngineeringRun run)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped already.");
        run.Phase = RunPhase.Cancelled;
        // Whatever was to be started isn't; whoever is at work is to be stopped, and can hand nothing more in. Work is kept to look at.
        foreach (var op in run.Operations.Where(o => o.State == EngineeringOperation.PendingState)) op.State = EngineeringOperation.Done;
        foreach (var a in run.Attempts.Where(a => AttemptStatus.Active(a.Status)))
        {
            Withdraw(run, a.AttemptId);
            (a.Status, a.Deadline) = (AttemptStatus.Revoked, null);
            if (a.WorkerId != Host) Note(run, EngineeringOperation.Stop, a);
        }
        foreach (var t in run.Tasks.Where(t => t.Status != WorkStatus.Accepted)) Set(t, WorkStatus.Cancelled);
        return new EngineeringResult();
    }

    /// <summary>
    /// After a restart nobody knows what became of the sessions at work: each worker's attempt is held (its task and its
    /// files stay its own, and nothing is given out again by itself) until it has been looked into and released. A start
    /// that was noted but may or may not have happened is not made again. What was already handed in stays handed in,
    /// and the app's own work, which can be done twice without harm, is simply to be done.
    /// </summary>
    /// <summary>Kept when it's about the checks as they are now; it changes nothing else about the run.</summary>
    private static EngineeringResult Preflown(EngineeringRun run, RecordPreflight c)
    {
        if (c.Preflight.Checks.Any(p => run.Checks.FirstOrDefault(x => x.Id == p.ProfileId)?.Version != p.ProfileVersion))
            return No("stale_evidence", "That was for another version of the checks.");
        run.Preflight = c.Preflight;
        if (c.Goes != null) run.CheckGoes.AddRange(c.Goes);
        return new EngineeringResult();
    }

    /// <summary>
    /// Takes each reading of what a session has used into what the run keeps for it (<see cref="UsageLedger"/>): a
    /// reading that is late, sent twice or lower than one already counted adds nothing; a conversation proven to have
    /// begun again is counted on top of the one before; one with no totals leaves the session as not known. The
    /// lead's session was there before the run: its first reading is where counting starts.
    /// </summary>
    private static EngineeringResult Used(EngineeringRun run, RecordUsage c)
    {
        foreach (var reading in c.Readings) run.Ledger = [.. UsageLedger.Record(run.Ledger, reading)];
        return new EngineeringResult();
    }

    /// <summary>The run's checks as a go at landing is bound to them: each by its id and version.</summary>
    private static List<string> Profiles(EngineeringRun run) => [.. run.Checks.Select(c => $"{c.Id}@{c.Version}")];

    /// <summary>
    /// Notes a go at landing as begun, for a run that has a result to take. Whatever go was still out is ended: there
    /// is one current go, the last begun.
    /// </summary>
    private EngineeringResult Offered(EngineeringRun run, OfferLanding c, DateTime now)
    {
        if (Status(run) is not (RunStatus.Verified or RunStatus.AcceptedWithException) || run.CandidateTask()?.OutputCommit is not { } candidate) return No("no_result", "This run has no result to take.");
        if (c.Result != candidate) return No(StaleLanding, "The run's result isn't the commit this was to be prepared for any more.");
        if (c.LandingId.Length == 0 || run.Landings.Any(l => l.Id == c.LandingId)) return No("landing_exists", "A check against the branch was begun under that id before.");
        foreach (var open in run.Landings.Where(l => l.State == EngineeringLanding.Pending))
            open.Abandon("Another check against your branch was begun before this one had finished, so this one came to nothing.");
        // A review of what an earlier go combined is of something that won't land now: taken back, and what it hands in later isn't kept.
        TakeBackCombined(run, null, "The result was checked against your branch again, so what this review was given is no longer what would land.");
        run.Landings.Add(new EngineeringLanding
        {
            Id = c.LandingId, State = EngineeringLanding.Pending, ApplicationBinding = EngineeringApplications.Binding(run), PlanRevision = run.PlanRevision, Profiles = Profiles(run), Result = candidate, Tip = c.Tip, Branch = c.Branch, At = now,
            Note = "This check against your branch has begun, and hasn't come to anything yet.",
        });
        if (run.Landings.Count > 20) run.Landings.RemoveRange(0, run.Landings.Count - 20);
        return new EngineeringResult();
    }

    /// <summary>
    /// Kept only for the go that is still the current one, in its place, and only while the run's result, plan and
    /// checks are what that go was begun for: anything else is late or stale, and is dropped with its evidence. Its
    /// evidence is about the landing commit, and is noted as such: it settles nothing about the candidate. What it
    /// brings must be its own, and must show what it says (<see cref="Foreign"/>, <see cref="UnsupportedLanding"/>).
    /// </summary>
    private static EngineeringResult Landed(EngineeringRun run, RecordLanding c)
    {
        var at = run.Landings.Count - 1;
        if (at < 0 || run.Landings[at] is not { State: EngineeringLanding.Pending } begun || begun.Id != c.Landing.Id)
            return No(LateLanding, "That was prepared for a check against the branch that isn't the current one any more, so it isn't kept.");
        if (c.Landing.State == EngineeringLanding.Failed)
        {
            // That it came to nothing is kept whatever has become of the run: it offers nothing, and ends the go.
            begun.Abandon(c.Landing.Note.Length > 0 ? c.Landing.Note : "This check against your branch came to nothing.");
            if (c.Landing.Tip.Length > 0) (begun.Tip, begun.Branch) = (c.Landing.Tip, c.Landing.Branch);
            if (c.Goes != null) run.CheckGoes.AddRange(c.Goes);   // the goes it made were made, whatever it came to
            return new EngineeringResult();
        }
        if (Status(run) is not (RunStatus.Verified or RunStatus.AcceptedWithException) || run.CandidateTask()?.OutputCommit is not { } candidate) return No("no_result", "This run has no result to take.");
        if (begun.ApplicationBinding != EngineeringApplications.Binding(run) || candidate != begun.Result || c.Landing.Result != begun.Result || begun.PlanRevision != run.PlanRevision || !Profiles(run).SequenceEqual(begun.Profiles))
            return No(StaleLanding, "The run's result, its plan or its checks changed while that was being prepared, so what was prepared isn't kept.");
        // What it says must be what it brings. Its results are this run's, made for what would land, of the very commit
        // and files it offers; and one that says the combination passed brings a pass of each of the run's sets of checks
        // on them. Without that nothing was shown to pass, whatever it is called, and it isn't kept as it is.
        var go = "landing:" + c.Landing.Id;
        foreach (var e in c.Evidence) CheckPolicy.Blank(e);
        if (c.Evidence.FirstOrDefault(e => Foreign(run, e, CheckPurpose.Landing, go, c.Landing.Tree) != null) is { } foreign)
            return No(ForeignEvidence, $"A result that came with that check against the branch ({(foreign.EvidenceId.Length > 0 ? foreign.EvidenceId : "without an id")}) wasn't made for it: {Foreign(run, foreign, CheckPurpose.Landing, go, c.Landing.Tree)} Nothing was kept.");
        if (c.Evidence.Any(e => e.PlanRevision != run.PlanRevision || (c.Landing.Commit != null && e.CandidateCommit != c.Landing.Commit)))
            return No(ForeignEvidence, "A result that came with that check against the branch is of another commit or plan than it offers, so nothing was kept.");
        c.Landing.ApplicationBinding = begun.ApplicationBinding;
        if (c.Landing.Application is { } app && !EngineeringApplications.Fits(run, app, EngineeringApplications.LandingTarget(run, c.Landing)))
            return No(ForeignEvidence, "This application result is not for that combination, target, or approval.");
        if (c.Landing.Outcome is LandingOutcome.Passed or LandingOutcome.AsItIs && EngineeringApplications.Withheld(run, c.Landing) is { } why)
            return No(UnsupportedLanding, why);
        if (c.Landing.Outcome == LandingOutcome.Passed)
        {
            var unshown = c.Landing.Commit == null || c.Landing.Tree == null || c.Landing.Commit == c.Landing.Result ? "it offers no combined commit with its files"
                : run.Checks.Count == 0 ? "the run has no checks that could have passed on it"
                // For each set of checks as it is now, the last result it brings decides, and it is a pass with what every
                // step did, on these very files: a result with no steps shows nothing of any of them.
                : run.Checks.FirstOrDefault(p => c.Evidence.LastOrDefault(e => e.ProfileId == p.Id && e.ProfileVersion == p.Version) is not { Outcome: CheckOutcome.Passed, Steps.Count: > 0 } last
                    || !CheckPolicy.SaysEachStep(p, last) || last.TreeId != c.Landing.Tree) is { } unrun
                    ? $"it brings no pass of \"{unrun.Name}\" on the commit it offers"
                // And nothing it brings for them on that commit failed or couldn't say: a pass beside a failure of the same checks is not a pass.
                : run.Checks.FirstOrDefault(p => c.Evidence.Any(e => e.ProfileId == p.Id && e.ProfileVersion == p.Version && e.Outcome != CheckOutcome.Passed)) is { } failed
                    ? $"it brings a result of \"{failed.Name}\" on the commit it offers that isn't a pass, beside one that is" : null;
            if (unshown != null) return No(UnsupportedLanding, $"That check against the branch says the combination passed, and {unshown}: nothing shows that it did, so it isn't kept as passed. Check the result against your branch again.");
        }
        else if (c.Landing.Outcome == LandingOutcome.AsItIs)
        {
            // The result itself, unchanged: what it is called is what the run shows of it, here, and not what was said of it on the way.
            if (c.Landing.Commit != candidate) return No(UnsupportedLanding, "That check against the branch says the result itself would land, and offers another commit: it isn't kept. Check the result against your branch again.");
            var decision = ResultDecision.Of(run);
            (c.Landing.Reviews, c.Landing.Checks, c.Landing.Label, c.Landing.Reviewed) = (decision.Reviews, decision.Checks, decision.Label, decision.Reviews is ReviewFact.Clean or ReviewFact.Waived);
        }
        if (c.Landing.Application != null) run.Applications!.Results.Add(c.Landing.Application);
        foreach (var e in c.Evidence) e.AttemptId = go;
        run.Evidence.AddRange(c.Evidence);
        if (c.Goes != null) run.CheckGoes.AddRange(c.Goes);
        // The kept examples as they were applied to what would land: kept with the run's other applications.
        run.Behaviour.AddRange((c.Landing.Applied ?? []).Where(b => run.Acceptance.Any(s => s.Version == b.Version && s.Identity == b.Identity)));
        c.Landing.Applied = null;
        (c.Landing.PlanRevision, c.Landing.Profiles) = (begun.PlanRevision, begun.Profiles);
        // Over, with something to say; one that couldn't be prepared at all failed, and offers nothing.
        if (c.Landing.Outcome == LandingOutcome.Unknown) c.Landing.Abandon(c.Landing.Note);
        else c.Landing.State = EngineeringLanding.Done;
        run.Landings[at] = c.Landing;
        EngineeringBehaviour.Stamp(run);
        return new EngineeringResult();
    }

    public const string ForeignEvidence = "foreign_evidence", UnsupportedLanding = "unsupported_landing";

    /// <summary>
    /// Why <paramref name="e"/> is something else than a result made by this run for <paramref name="purpose"/>
    /// (the candidate's own checks, or what would land), for the go named: another run's, one made for another
    /// purpose (a diagnosis, a copy with a file broken, the starting commit, the branch as it was), one already
    /// another go's, or one of other files than <paramref name="tree"/> (null: the run doesn't know them). A result
    /// that comes in now says which run made it and what for (<see cref="CheckRunner"/> always does): one that
    /// doesn't is not known to be this go's, and what isn't known to be its own isn't kept as its own. (A result in a
    /// run kept before these were noted is read from its file as it is, and never comes this way.) Null when it is
    /// this run's own; else why not, in words.
    /// </summary>
    private static string? Foreign(EngineeringRun run, EngineeringEvidence e, string purpose, string go, string? tree) =>
        e.RunId == null ? "it doesn't say which run made it."
        : e.RunId != run.RunId ? "it was made for another run."
        : e.Purpose is null or CheckPurpose.Unknown ? $"it doesn't say what it was made for, so it isn't known to be a result of {(purpose == CheckPurpose.Landing ? "what would land" : "the candidate's checks")}."
        : e.Purpose != purpose ? $"it was made for something else ({e.Purpose}), and is never a result of {(purpose == CheckPurpose.Landing ? "what would land" : "the candidate's checks")}."
        : e.AttemptId != null && e.AttemptId != go ? "it is already kept as another go's."
        : tree != null && e.TreeId.Length > 0 && e.TreeId != tree ? "it is of other files than this commit's."
        : tree != null && e.TreeId.Length == 0 && e.Outcome == CheckOutcome.Passed ? "it says it passed and doesn't say on which files."
        : null;

    public const string StaleDiagnosis = "stale_diagnosis";

    /// <summary>
    /// Keeps what a diagnosis came to, for exactly the failed go and the plan it was made for. One for anything else
    /// (the result was sent back meanwhile, the plan changed, it was cut off) is dropped. No task, evidence or label is
    /// touched: the goes it made are counted, as diagnostic goes, and that is all.
    /// </summary>
    private static EngineeringResult Diagnosed(EngineeringRun run, RecordDiagnosis c, DateTime now)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (c.Goes != null) run.CheckGoes.AddRange(c.Goes);   // the goes it made were made, whatever becomes of what they found
        if (run.Diagnoses.LastOrDefault(d => d.EvidenceId == c.EvidenceId && d.AttemptId == c.AttemptId) is not { State: EngineeringDiagnosis.Pending } waits
            || c.PlanRevision != run.PlanRevision || waits.PlanRevision != c.PlanRevision || !EngineeringIsolation.Current(run, waits))
            return No(StaleDiagnosis, "That diagnosis is of a failure that isn't the one the run has now, so it isn't kept.");
        EngineeringIsolation.Fill(waits, c.Found, now);
        return new EngineeringResult { AttemptId = c.AttemptId };
    }

    public const string NothingCombined = "nothing_combined", NoReviewer = "no_reviewer", AlreadyAsked = "already_asked";

    /// <summary>
    /// Asks for a review of what the latest go at landing combined: a task for whoever reviews in this run, started
    /// from that commit exactly, in a session of its own that can't change files. It waits for a free reviewer under
    /// the same limits as any task. Refused with why when it can't be asked (<see cref="EngineeringCombined.WhyNot"/>).
    /// </summary>
    private EngineeringResult AskedLandingReview(EngineeringRun run, RequestLandingReview c, DateTime now)
    {
        if (EngineeringCombined.WhyNot(run, c.LandingId, now) is var (code, why))
        {
            // At its budget and never noted as stopped (the run was over before anything looked at the clock): noted
            // now, with nothing in hand, so that the person has a stop to raise. The refusal is kept with it.
            if (code == BudgetReached && RunBudget.Stopped(run) == null && run.Phase == RunPhase.Active && RunBudget.Reached(run, now) is { } reached)
            {
                run.BudgetStops.Add(new BudgetStop { Id = newId(), At = now, Kind = reached.Kind, Why = reached.Why });
                var refused = No(code, why);
                refused.Changed = true;
                return refused;
            }
            return No(code, why);
        }
        var landing = run.Landings[^1];
        var task = new EngineeringTask
        {
            Id = newId(), Key = "", Kind = TaskKind.CombinedReview, LandingId = landing.Id, Order = run.Tasks.Count, Status = WorkStatus.Pending,
            Title = $"Review of what would land on {landing.Branch ?? "your branch"}: the result combined with it ({landing.Commit![..Math.Min(10, landing.Commit.Length)]})",
            AllowedRoleIds = [.. run.Roles.Where(r => r.Reviews).Select(r => r.Id)],
            Acceptance = ["Read the combined result itself: the run's result together with what the branch gained since the run began.", $"Give a verdict: \"{Clean}\" when nothing needs fixing, \"{Findings}\" otherwise."],
        };
        run.Tasks.Add(task);
        return new EngineeringResult { TaskId = task.Id };
    }

    /// <summary>Notes that the branch a go at landing was checked for has moved on, and takes back a review of what that go combined.</summary>
    private EngineeringResult Moved(EngineeringRun run, LandingMoved c)
    {
        if (run.Landings.FirstOrDefault(l => l.Id == c.LandingId) is not { } landing) return No(StaleLanding, "There's no such check against the branch in this run.");
        if (c.Tip.Length == 0 || c.Tip == landing.Tip || landing.MovedTo == c.Tip) return new EngineeringResult { Replayed = true };
        landing.MovedTo = c.Tip;
        TakeBackCombined(run, landing.Id, "Your branch moved again while this review was under way, so what it was given is no longer what would land.");
        return new EngineeringResult();
    }

    /// <summary>
    /// Keeps what a look at the branch found, for a go at landing whose combined result has a review
    /// (<see cref="LandingSeen"/>). Nothing here calls anything reviewed: <see cref="EngineeringCombined.Sync"/> does,
    /// from what is kept. A look that changes nothing is not kept again.
    /// </summary>
    private EngineeringResult Seen(EngineeringRun run, LandingSeen c)
    {
        if (run.Landings.FirstOrDefault(l => l.Id == c.LandingId) is not { } landing) return No(StaleLanding, "There's no such check against the branch in this run.");
        var same = new EngineeringResult { Replayed = true };
        if (c.Trouble != null || c.Tip is not { Length: > 0 } tip)
        {
            var why = c.Trouble ?? "no commit could be read there";
            if (landing.Unread == why) return same;
            landing.Unread = why;
            return new EngineeringResult();
        }
        if (tip != landing.Tip || c.Branch != landing.Branch)
        {
            // Another branch at the very commit is a branch that moved as much as another commit is: what was checked was for the one it was checked against.
            var on = tip == landing.Tip ? c.Branch ?? "no branch (a commit checked out by itself)" : null;
            if (landing.MovedTo == tip && landing.MovedOn == on && landing.Unread == null) return same;
            (landing.MovedTo, landing.MovedOn, landing.Unread) = (tip, on, null);
            TakeBackCombined(run, landing.Id, on != null
                ? "Another branch was checked out in your folder while this review was under way, so what it was given is no longer for the branch that is there."
                : "Your branch moved again while this review was under way, so what it was given is no longer what would land.");
            return new EngineeringResult();
        }
        // Where it was checked. A review that was in before this look began is now one for the branch as it is.
        var confirms = c.Review != null && landing.Confirmed != c.Review && landing.CombinedReviews.Any(r => r.AttemptId == c.Review && r.Finished);
        if (!confirms && landing.Unread == null) return same;
        landing.Unread = null;
        if (confirms) landing.Confirmed = c.Review;
        return new EngineeringResult();
    }

    /// <summary>
    /// Takes back every review of a combined result that isn't in yet (of <paramref name="landingId"/>, or of every go
    /// at landing): its go is over, its session is stopped, and a review handed in for it later is refused as any
    /// result for a go that is over.
    /// </summary>
    private void TakeBackCombined(EngineeringRun run, string? landingId, string why)
    {
        foreach (var t in run.Tasks.Where(t => t.Kind == TaskKind.CombinedReview && (landingId == null || t.LandingId == landingId) && t.Status is not (WorkStatus.Accepted or WorkStatus.Cancelled or WorkStatus.Failed)))
        {
            if (run.Attempt(t.CurrentAttemptId) is { } a && AttemptStatus.Active(a.Status))
            {
                Withdraw(run, a.AttemptId);
                (a.Status, a.Deadline, a.Error) = (AttemptStatus.Revoked, null, why);
                foreach (var op in run.Operations.Where(o => o.AttemptId == a.AttemptId && o.State == EngineeringOperation.PendingState)) op.State = EngineeringOperation.Done;
                Note(run, EngineeringOperation.Stop, a);
            }
            Set(t, WorkStatus.Cancelled);
            t.Note = why;
        }
    }

    /// <summary>Why a new version of the examples isn't taken: it isn't for this run's starting commit, or isn't newer than what the run holds.</summary>
    public const string WrongExamples = "wrong_examples";

    /// <summary>
    /// Takes a new version of the person's examples as the one the result is held to. What was shown under an earlier
    /// version stays kept and no longer counts (<see cref="AcceptanceRules.Judge"/>): until the new one has been
    /// applied, nothing is shown of the result's behaviour, and it is said so everywhere.
    /// </summary>
    private static EngineeringResult KeptExamples(EngineeringRun run, KeepAcceptance c)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (c.Set.BaseCommit != run.BaseCommit) return No(WrongExamples, "Those examples were kept for another starting commit than this run's.");
        if (run.Acceptance.Any(s => s.Version >= c.Set.Version)) return No(WrongExamples, $"This run already holds version {run.Acceptance[^1].Version} of its examples: a new one has a number after it.");
        run.Acceptance.Add(c.Set);
        HoldToExamples(run);
        return new EngineeringResult();
    }

    /// <summary>Keeps what applying the examples came to, for the versions this run holds: results under anything else say nothing here.</summary>
    private static EngineeringResult Behaved(EngineeringRun run, RecordBehaviour c)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        var known = c.Evidence.Where(b => run.Acceptance.Any(s => s.Version == b.Version && s.Identity == b.Identity)).ToList();
        if (known.Count == 0) return No(WrongExamples, "Those results are for examples this run doesn't hold, so they say nothing about it.");
        run.Behaviour.AddRange(known);
        HoldToExamples(run);
        return new EngineeringResult();
    }

    /// <summary>
    /// Brings the run in line with what the examples show now. Every place that carries it is written afresh
    /// (<see cref="EngineeringBehaviour.Stamp"/>). And while the run is still under way, checks that were taken as
    /// passed on a candidate the examples turn out not to hold on are failed checks after all: they go to be mended as
    /// any failed check does. A run that is over stays as it ended; what its result is called says what the examples show.
    /// </summary>
    private static void HoldToExamples(EngineeringRun run)
    {
        EngineeringBehaviour.Stamp(run);
        if (RunStatus.Over(Status(run)) || run.Phase == RunPhase.Planning) return;
        if (run.Tasks.FirstOrDefault(t => t.Kind == TaskKind.Verification) is not { Status: WorkStatus.Accepted, Exception: null } checks || run.Attempt(checks.CurrentAttemptId) is not { } a) return;
        if (EngineeringBehaviour.Result(run) is not { State: OriginState.Contradicted } shown || run.CandidateTask()?.OutputCommit is not { } candidate) return;
        var passed = run.Evidence.Where(e => e.AttemptId == a.AttemptId && e.CandidateCommit == candidate && e.Outcome == CheckOutcome.Passed).ToList();
        if (passed.Count == 0) return;
        foreach (var e in passed) EngineeringBehaviour.Fail(run, e, shown);
        a.Status = AttemptStatus.Failed;
        Set(checks, WorkStatus.Failed);
        a.Error = checks.Note = string.Join(" ", passed.Select(e => $"{run.Checks.FirstOrDefault(p => p.Id == e.ProfileId)?.Name ?? e.ProfileId}: {e.Note}"));
    }

    private static EngineeringResult Reopened(EngineeringRun run, DateTime now)
    {
        if (run.Applications is { } history)
        {
            for (var i = 0; i < history.Goes.Count; ++i)
            {
                if (history.Goes[i] is not { End: null } go) continue;
                history.Goes[i] = go with { End = Facts.AppFact.Cancelled };
                if (go.Target.Purpose != CheckPurpose.Candidate || run.Attempt(go.Target.AttemptId) is not { Status: AttemptStatus.Running } a ||
                    run.TaskOf(a.TaskId) is not { Kind: TaskKind.Verification } t || t.CurrentAttemptId != a.AttemptId) continue;
                Interrupted(run, new Interrupt(a.AttemptId, "LlamaTree closed during application verification. Check the candidate again."));
                foreach (var op in run.Operations.Where(o => o.AttemptId == a.AttemptId && o.Kind == EngineeringOperation.Verify))
                    op.State = EngineeringOperation.Done;
            }
        }
        // A go at landing that was out when LlamaTree closed came to nothing, and says so before anything is offered:
        // whoever was preparing it is gone, and what it would have come to is late if it ever arrives.
        foreach (var l in run.Landings.Where(l => l.State == EngineeringLanding.Pending))
            l.Abandon("LlamaTree closed while this was being checked against your branch, so it came to nothing. Check it against your branch again.");
        // A diagnosis that was under way is simply not had: whoever mends the result does so without it.
        foreach (var d in run.Diagnoses.Where(d => d.State == EngineeringDiagnosis.Pending))
        {
            d.Why = "LlamaTree closed while it was looking for the tasks the failure comes from, so nothing was found. Nobody is blamed.";
            foreach (var op in run.Operations.Where(o => o.Kind == EngineeringOperation.Diagnose && o.AttemptId == d.AttemptId && o.State == EngineeringOperation.PendingState)) op.State = EngineeringOperation.Done;
        }
        EngineeringIsolation.Sync(run);
        if (run.Phase == RunPhase.Cancelled) return new EngineeringResult();
        foreach (var a in run.Attempts.Where(a => a.WorkerId != Host && a.Status is AttemptStatus.Reserved or AttemptStatus.Running or AttemptStatus.Blocked))
        {
            if (run.TaskOf(a.TaskId) is not { } t || t.CurrentAttemptId != a.AttemptId) continue;
            Withdraw(run, a.AttemptId);
            (a.Status, a.Error, a.Deadline) = (AttemptStatus.Interrupted, "LlamaTree closed while it was under way.", null);
            Set(t, WorkStatus.Interrupted);
            t.Note = a.Error;
            foreach (var op in run.Operations.Where(o => o.AttemptId == a.AttemptId && o.Kind == EngineeringOperation.Launch && o.State == EngineeringOperation.PendingState))
                op.State = EngineeringOperation.Done;
        }
        // A hand-in that was frozen and waits for its worker to confirm it stays as it is: the commit is kept, and
        // the same token still confirms it. Its worker has its time to do so from now, as it had when it was frozen.
        foreach (var a in run.Attempts.Where(a => a.WorkerId != Host && AttemptStatus.Frozen(a) && run.TaskOf(a.TaskId)?.CurrentAttemptId == a.AttemptId))
            (a.Deadline, a.Overdue) = (now.AddMinutes(run.Limits.LaunchMinutes), false);
        // A task that waits on LlamaTree itself (handed in and to be frozen or recorded, or the app's own combining or
        // checking) with nothing noted to be done for it would wait for good: a run kept by an earlier build could be
        // left so. It fails with the reason, which is what offers the person a way on.
        foreach (var t in run.Tasks.ToList())
            if (run.Attempt(t.CurrentAttemptId) is { } a && ((a.Status == AttemptStatus.Submitted && !AttemptStatus.Frozen(a)) || (a.Status == AttemptStatus.Running && a.WorkerId == Host))
                && !run.Operations.Any(o => o.AttemptId == a.AttemptId && o.State == EngineeringOperation.PendingState))
                Failed(run, new Fail(a.AttemptId, "LlamaTree couldn't record what this came to before it closed. Nothing was found wrong with the work itself: have it done again."), now);
        return new EngineeringResult();
    }

    /// <summary>
    /// An attempt past its time is to be looked into, once. That alone gives its task to nobody else: whoever has it may
    /// still be writing, and two at the same files is what the run exists to prevent.
    /// </summary>
    public const string BudgetReached = "budget_reached", BudgetNotReached = "budget_not_reached", BudgetNotRaised = "budget_not_raised", StaleBudget = "stale_budget";
    /// <summary>Why the budget isn't raised yet: what was in hand when it was reached is still being stopped and kept.</summary>
    public const string BudgetKeeping = "budget_keeping";

    /// <summary>
    /// The run has reached its budget (<see cref="RunBudget.Reached"/>): noted once, with every go a worker has in hand
    /// to be stopped and kept (<see cref="EngineeringOperation.Budget"/>). A go that is being handed in is left to be
    /// recorded: that is work done, not new work. Nothing here fails anything.
    /// Asked after the command was applied, and never of a run that is over: when the last thing a run needed comes
    /// in at the very moment its budget is reached, the run has its result and is not stopped. A finished result is
    /// not thrown away for a budget that was there to stop more work being given out; there is none left to give.
    /// Unless someone has a review of what would land for it (<see cref="BudgetAsked"/>): that is work in hand, asked
    /// for after the run had its result, and it is stopped and kept at the budget as any other is. The run's result
    /// stands all the same.
    /// </summary>
    private void Budgeted(EngineeringRun run, DateTime now)
    {
        if (!BudgetAsked(run) || RunBudget.Reached(run, now) is not { } reached) return;
        var stop = new BudgetStop { Id = newId(), At = now, Kind = reached.Kind, Why = reached.Why };
        foreach (var a in run.Attempts.Where(a => a.WorkerId != Host && a.Status is AttemptStatus.Reserved or AttemptStatus.Running or AttemptStatus.Blocked && run.TaskOf(a.TaskId)?.CurrentAttemptId == a.AttemptId).ToList())
        {
            var t = run.TaskOf(a.TaskId)!;
            stop.Recoverable.Add(new BudgetKept { AttemptId = a.AttemptId, TaskId = t.Id, Title = t.Title, Role = run.Role(a.RoleId ?? "")?.Title ?? a.RoleId, Folder = a.Worktree, Note = "Its session is being stopped, and what its folder holds kept." });
            Note(run, EngineeringOperation.Budget, a);
        }
        run.BudgetStops.Add(stop);
    }

    /// <summary>
    /// Whether the run's budget is asked of it as it stands: it is under way with no stop in force, and has work that
    /// can still be given out or is in hand. That is every run that isn't over; and one that is over while someone has
    /// a review of what would land for it, which was asked for after the run had its result and is being made now.
    /// What the scheduler asks after every change, and what the clock asks between changes (<see cref="EngineeringRuns.TickAsync"/>).
    /// </summary>
    internal static bool BudgetAsked(EngineeringRun run) =>
        run.Phase == RunPhase.Active && run.Tasks.Count > 0 && RunBudget.Stopped(run) == null
        && (!RunStatus.Over(Status(run)) || run.Tasks.Any(t => t.Kind == TaskKind.CombinedReview && WorkStatus.Held(t.Status)));

    /// <summary>A go that was in hand at the budget is stopped and kept (<see cref="BudgetHeld"/>): its task is held as interrupted, and where its work is kept is noted with the stop.</summary>
    private static EngineeringResult HeldForBudget(EngineeringRun run, BudgetHeld c)
    {
        if (run.Attempt(c.AttemptId) is not { } a || run.TaskOf(a.TaskId) is not { } t) return No("unknown_attempt", "There's no such attempt in this run.");
        if (run.BudgetStops.LastOrDefault(s => s.Recoverable.Any(k => k.AttemptId == a.AttemptId)) is not { } stop) return No(BudgetNotReached, "That go wasn't in hand when the run reached its budget.");
        var kept = stop.Recoverable.First(k => k.AttemptId == a.AttemptId);
        (kept.Commit, kept.Ref, kept.Folder, kept.Note) = (c.Commit, c.Ref, a.Worktree, c.Note);
        // Held already because LlamaTree closed before this was kept: it is the budget's stop all the same, and its task says so.
        if (stop.RaisedAt == null && a.Status == AttemptStatus.Interrupted && t.CurrentAttemptId == a.AttemptId && t.Status == WorkStatus.Interrupted)
            t.Note = a.Error = "The run reached its budget, so this was stopped: not a failure. " + c.Note;
        // Handed in or ended meanwhile: what was kept is noted all the same, and the go is left as it is. So is one
        // of a stop that has been raised since: the run goes on, and nothing of it is interrupted for a budget it is within.
        if (stop.RaisedAt != null || !(a.Status is AttemptStatus.Reserved or AttemptStatus.Running or AttemptStatus.Blocked) || t.CurrentAttemptId != a.AttemptId) return new EngineeringResult { TaskId = t.Id, AttemptId = a.AttemptId };
        return Interrupted(run, new Interrupt(a.AttemptId, "The run reached its budget, so this was stopped: not a failure. " + c.Note));
    }

    /// <summary>
    /// The person raises the budget and the run goes on (<see cref="RaiseBudget"/>): only for the stop they were shown,
    /// and only to a budget that what is used is within. What was in hand then and held for it is ready to be taken
    /// again; what was kept of it stays kept.
    /// </summary>
    private static EngineeringResult Raised(EngineeringRun run, RaiseBudget c, DateTime now)
    {
        if (run.Phase == RunPhase.Cancelled) return No("cancelled", "This run was stopped.");
        if (RunBudget.Stopped(run) is not { } stop) return No(BudgetNotReached, "The run isn't stopped at its budget, so there is nothing to raise.");
        // Bound to the stop that was shown, whoever sends it: one that names no stop was decided on nothing.
        if (c.Seen == null) return No(StaleBudget, "A decision to raise the budget says which budget stop it was made on. Nothing was changed. Look at the budget as it is now, and decide on that.");
        if (c.Seen.RunId != run.RunId || c.Seen.StopId != stop.Id) return No(StaleBudget, "The budget isn't as it was when you decided: it was raised, or reached again, since. Nothing was changed. Look at it as it is now.");
        // What was in hand is stopped and kept before anything goes on: raised sooner, a go could be stopped after the run was told to carry on.
        if (run.Operations.Any(o => o.Kind == EngineeringOperation.Budget && o.State == EngineeringOperation.PendingState && stop.Recoverable.Any(k => k.AttemptId == o.AttemptId)))
            return No(BudgetKeeping, "What was in hand when the budget was reached is still being stopped and kept. Nothing was changed: raise the budget once that is done, which takes a moment.");
        if (c.Tokens is < RunBudget.MinTokens or > RunBudget.MaxTokens) return No(BudgetNotRaised, $"A token budget is from {RunBudget.MinTokens} to {RunBudget.MaxTokens} tokens, or none.");
        if (c.Minutes is < RunBudget.MinMinutes or > RunBudget.MaxMinutes) return No(BudgetNotRaised, $"A time budget is from {RunBudget.MinMinutes} to {RunBudget.MaxMinutes} minutes, or none.");
        if (run.Repair is { Allowance: var slice } && (c.Tokens == null || c.Minutes == null || c.Tokens > slice.Tokens || c.Minutes > slice.Minutes))
            return No(BudgetNotRaised, "A linked repair cannot raise its budget beyond the time and tokens reserved for it.");
        var (tokens, minutes) = (run.Limits.TokenBudget, run.Limits.BudgetMinutes);
        (run.Limits.TokenBudget, run.Limits.BudgetMinutes) = (c.Tokens, c.Minutes);
        if (RunBudget.Reached(run, now) is { } still)
        {
            (run.Limits.TokenBudget, run.Limits.BudgetMinutes) = (tokens, minutes);
            return No(BudgetNotRaised, "With that the run would be at its budget still, so nothing was changed: " + still.Why);
        }
        (stop.RaisedAt, stop.RaisedTo) = (now, RunBudget.Words(run.Limits) ?? "no budget");
        foreach (var k in stop.Recoverable)
            if (run.TaskOf(k.TaskId) is { Status: WorkStatus.Interrupted } t && t.CurrentAttemptId == k.AttemptId)
            {
                Set(t, WorkStatus.Ready, now);
                t.Note = $"Stopped at the run's budget, and ready again now that it is raised.{(k.Commit != null ? $" What was written then is kept as commit {k.Commit} ({k.Ref})." : "")}";
            }
        return new EngineeringResult();
    }

    private EngineeringResult Overdue(EngineeringRun run, DateTime now)
    {
        foreach (var a in run.Attempts.Where(a => AttemptStatus.Active(a.Status) && !a.Overdue && a.Deadline is { } due && due <= now))
        {
            a.Overdue = true;
            Note(run, EngineeringOperation.Reconcile, a);
        }
        return new EngineeringResult();
    }
}
