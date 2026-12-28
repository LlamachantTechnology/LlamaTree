using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Sessions;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// What is known of a run where it is shown and isn't in the run as it is kept: all of it is lost when LlamaTree
/// closes, and so none of it is ever what makes something offered that the run itself doesn't hold.
/// </summary>
/// <param name="Current">The go at landing that was prepared, or seen to still hold for the branch as it is, since LlamaTree started. Null: none was.</param>
/// <param name="Unoffered">Why nothing is offered to take though the run as kept doesn't say so: what a go came to couldn't be kept. In words for the person.</param>
/// <param name="Preparing">Whether a go at landing is under way now.</param>
/// <param name="Held">Why the run is held as it was kept (it couldn't be saved when LlamaTree opened it again), in words for the person; null when it isn't.</param>
internal sealed record RunSight(string? Current = null, string? Unoffered = null, bool Preparing = false, string? Held = null);

/// <summary>What a run offers to take now (see <see cref="EngineeringBoard.Offer"/>).</summary>
/// <param name="Latest">The latest go at landing for the run's result as it is; null when there was none.</param>
/// <param name="Current">Whether <paramref name="Latest"/> is the one to take now.</param>
/// <param name="Withheld">Why nothing at all is offered now, in words for the person; null when the result's own command stands.</param>
/// <param name="Earlier">Every other go, oldest first: what was looked at before, and never what to take.</param>
internal sealed record LandingOffer(EngineeringLanding? Latest, bool Current, string? Withheld, IReadOnlyList<EngineeringLanding> Earlier);

/// <summary>
/// An engineering run as the person sees it, and what they chose for a new one as the window sends it. The person sees
/// everything, and which decisions are open to them; no agent is shown this (see EngineeringTools.View for theirs).
/// </summary>
internal static class EngineeringBoard
{
    /// <summary>The id of the panel that shows a lead's run.</summary>
    public const string PanelId = "run";

    public const int MaxGoal = 6000, MaxReason = 2000, MaxAnswer = 4000, MaxChecks = 8, MaxWriters = 3, MaxConstraints = 20, MaxConstraint = 500;

    /// <summary>The run the window shows for <paramref name="lead"/>: its latest that wasn't stopped, or null.</summary>
    public static EngineeringRun? Shown(IEnumerable<EngineeringRun> runs, string lead) =>
        runs.Where(r => r.LeadSessionId == lead && r.Phase != RunPhase.Cancelled).OrderByDescending(r => r.StartedAt ?? DateTime.MinValue).FirstOrDefault();

    private static string Clip(string? s, int max) => s == null ? "" : s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>Whether the person can accept <paramref name="t"/> as it is: its checks failed, or its reviewer found something (as the scheduler takes it).</summary>
    public static bool CanAccept(EngineeringRun run, EngineeringTask t) =>
        run.Phase != RunPhase.Cancelled &&
        (t is { Kind: TaskKind.Verification, Status: WorkStatus.Failed } ||
         (t is { Kind: TaskKind.Review, Status: WorkStatus.Accepted, Exception: null } && run.Attempt(t.CurrentAttemptId)?.Verdict == EngineeringScheduler.Findings));

    /// <summary>"retry" for a task that failed, "release" for one that was interrupted, null when there's nothing to give out again.</summary>
    public static string? Again(EngineeringRun run, EngineeringTask t) =>
        run.Phase == RunPhase.Cancelled ? null : t.Status == WorkStatus.Failed ? "retry" : t.Status == WorkStatus.Interrupted ? "release" : null;

    /// <summary>What the run as a whole is doing, in words for the person.</summary>
    /// <summary>
    /// What the person takes when a run is over and has a result: the candidate by its full id (a short one can be read
    /// as a branch of that name), the tree the checks ran on when there is evidence for it, and what was accepted as it
    /// is, with the reasons. Null while the run has no result to take.
    /// </summary>
    public static (string Commit, string? Tree, IReadOnlyList<string> Accepted)? Result(EngineeringRun run)
    {
        if (EngineeringScheduler.Status(run) is not (RunStatus.Verified or RunStatus.AcceptedWithException) || run.CandidateTask()?.OutputCommit is not { } commit) return null;
        var tree = run.Evidence.LastOrDefault(e => e.CandidateCommit == commit && e.TreeId.Length > 0)?.TreeId;
        return (commit, tree, [.. run.Tasks.Where(t => t.Exception != null).Select(t => $"{t.Title}: {t.Exception}")]);
    }

    /// <summary>
    /// What trying the checks on the starting commit showed, a line for each thing worth knowing, in words for the
    /// person: tone "danger" for what means a pass can't be had or can't be believed, "success" otherwise.
    /// </summary>
    public static IEnumerable<(string Checks, string Text, string Tone, string? LogRef)> Preflight(EngineeringRun run)
    {
        foreach (var p in run.Preflight?.Checks ?? [])
        {
            var profile = run.Checks.FirstOrDefault(c => c.Id == p.ProfileId);
            var name = profile?.Name ?? p.ProfileId;
            if (p.Unavailable != null)
            {
                yield return (name, $"{p.Unavailable.TrimEnd('.')}. Until they have been, the result's own checks have nothing to be held against, and can't end as a pass: have them run again.", "danger", p.LogRef);
                continue;
            }
            if (p.Outcome != CheckOutcome.Passed)
            {
                yield return (name, (p.Outcome == CheckOutcome.Failed ? "The checks already fail on the commit the run started from, before any of its work: " : "The checks couldn't be run on the commit the run started from: ")
                    + p.Note + " The run can't end verified unless that changes.", "danger", p.LogRef);
                continue;
            }
            yield return (name, $"The checks pass on the commit the run started from{(p.Tests is { } n ? $", running {n} test{(n == 1 ? "" : "s")}" : "")}.", "success", p.LogRef);
            if (p.Broke != null && p.Noticed == false)
                yield return (name, $"With {p.Broke} broken on purpose in a copy, the checks still passed. Either they don't cover that file, or they don't read the copy LlamaTree gives them and test some other folder. A pass from them says less than it seems to.", "danger", p.BrokenLogRef);
            else if (p.Broke != null && p.Noticed == true)
            {
                // Each step for itself: a build that notices says nothing about the tests run after it.
                var deaf = profile == null || p.NoticedSteps == null ? [] : profile.Steps.Where((s, i) => s.Tests && i < p.NoticedSteps.Count && p.NoticedSteps[i] == false).Select(Line).ToList();
                if (deaf.Count > 0)
                    yield return (name, $"With {p.Broke} broken on purpose in a copy, the checks as a whole failed, and \"{string.Join("\", \"", deaf)}\" itself went on passing (it was run all the same). Either it doesn't cover that file, or it tests some other folder than the copy it's given. The same is tried on the result itself, and a pass from that step isn't taken as one unless it notices there.", "danger", p.BrokenLogRef);
                else
                    yield return (name, $"With {p.Broke} broken on purpose in a copy, the checks failed, as they should: they read what they're given.", "success", p.BrokenLogRef);
            }
        }
    }

    /// <summary>The one command that takes a result: it moves the branch to the candidate itself or does nothing, and never makes a combination nobody checked.</summary>
    public static string Take(string commit) => "git merge --ff-only " + commit;

    /// <summary>
    /// How to see that taking a result did take it: Git also says all is well when the branch is already ahead of the
    /// commit, having moved nothing.
    /// </summary>
    /// <param name="tree">The files that were checked, when that is known: what the branch must hold afterwards.</param>
    public static string Taken(string commit, string? tree = null) => $"Then `git rev-parse HEAD` must print `{commit}`. Git also reports success when your branch is already ahead of that commit, and then nothing was taken."
        + (tree is { Length: > 0 } ? $" And `git rev-parse HEAD^{{tree}}` must print `{tree}`, the files that were checked." : "");

    public static string Place(EngineeringRun run) => EngineeringScheduler.Status(run) switch
    {
        RunStatus.Planning => "waiting for the lead's plan",
        RunStatus.Active => "under way",
        RunStatus.Verifying => "being checked and reviewed",
        RunStatus.WaitingForUser => "waiting for your answer",
        RunStatus.NeedsDecision => "waiting for you to decide",
        RunStatus.Paused => "paused",
        // Over, with a result: named by what the result was shown to be (ResultDecision), which is "verified" only
        // when it was. The run's own state says when it is over; it isn't what its result is called.
        RunStatus.Verified or RunStatus.AcceptedWithException => ResultDecision.Of(run) switch
        {
            { Label: ResultLabel.Verified } => "verified",
            { Label: ResultLabel.Accepted } => "accepted as it is",
            { Label: ResultLabel.ChecksPassed, Reviews: ReviewFact.NotRequested } => "checks passed, no review requested",
            { Label: ResultLabel.ChecksPassed } => "checks passed, not verified",
            _ => "over, with no result",
        },
        _ => "stopped",
    };

    /// <summary>
    /// Where the hand-in of someone who writes stands while it isn't yet the task's result: "capturePending" (its folder
    /// is still to be frozen) or "frozen" (kept as a commit, which its worker has still to confirm). Null for a task
    /// with nothing handed in and waiting, and for a review, which is handed in in one step.
    /// </summary>
    public static string? HandIn(EngineeringRun run, EngineeringTask t) =>
        t.Kind == TaskKind.Review || run.Attempt(t.CurrentAttemptId) is not { Status: AttemptStatus.Submitted } a || a.WorkerId == EngineeringScheduler.Host ? null
        : AttemptStatus.Frozen(a) ? "frozen" : "capturePending";

    /// <summary>What one step of a go at the checks came to, in a line for the person: its outcome, and whatever limits what that says.</summary>
    public static string StepText(StepEvidence s)
    {
        var came = s.Outcome switch
        {
            StepOutcome.Passed => "passed",
            StepOutcome.Failed => "failed",
            StepOutcome.Inconclusive => "couldn't say",
            _ => s.Ran ? "ran, and what it came to wasn't noted" : "didn't run to its end",
        };
        var line = $"`{s.Command}`: {came}" + (s.ExitCode is { } code ? $" (exit code {code})" : "")
            + (s.Tests && s.Executed is { } n ? $", {n} test{(n == 1 ? "" : "s")} seen to run" + (s.Failed is > 0 and var bad ? $", {bad} failed" : "") : "") + ".";
        return string.Join(" ", new[]
        {
            line, s.Conflict, s.Problem, s.CountOnlyWhy,
            s.Clipped ? "A line it printed was too long to keep whole, and was shortened." : null,
            s.Truncated ? "Part of what it printed was dropped for length." : null,
        }.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    /// <summary>
    /// What each step of a go at the checks did, as the window, the lead's tools and the record all list it: its
    /// outcome and the exit code its command ended with (which can disagree, and then <c>conflict</c> says how), how
    /// its tests are known and why by number only, and whether what it printed was shortened. Null when the go kept none.
    /// </summary>
    public static JsonArray? Steps(EngineeringEvidence e) => e.Steps == null ? null : new JsonArray([.. e.Steps.Select(s => (JsonNode)new JsonObject
    {
        ["command"] = s.Command, ["mustRunTests"] = s.Tests, ["ran"] = s.Ran, ["outcome"] = s.Outcome, ["exitCode"] = s.ExitCode,
        ["executed"] = s.Executed, ["passed"] = s.Passed, ["failed"] = s.Failed, ["skipped"] = s.Skipped, ["knownBy"] = s.Counted,
        ["conflict"] = s.Conflict, ["problem"] = s.Problem, ["countOnlyWhy"] = s.CountOnlyWhy, ["clipped"] = s.Clipped, ["truncated"] = s.Truncated, ["text"] = Clip(StepText(s), 900),
    })]);

    /// <summary>
    /// What the reviews say of what a landing offers, in words: from the reviews there were (<see cref="EngineeringLanding.Reviews"/>),
    /// never from the commit being the same as the result. Null when nothing is offered or nothing is known.
    /// </summary>
    public static string? LandingReviews(EngineeringLanding l) => l.Reviews switch
    {
        ReviewFact.Clean => "this is the very commit the run's reviews were of, and they were clean",
        ReviewFact.Waived => "this is the very commit the run's reviews were of; a reviewer found something, which was accepted as it is",
        ReviewFact.Findings => "this is the very commit the run's reviews were of, and a reviewer found something",
        ReviewFact.Stale => "the run's reviews were of an earlier commit than this one, and say nothing about it",
        ReviewFact.NotRequested when l.Commit == l.Result => "no review was requested for this run: nobody but its writers has read it",
        ReviewFact.NotRequested => "no review was requested for this run, and nobody has reviewed the combination",
        ReviewFact.Pending when l.Commit == l.Result => "its reviews aren't in",
        ReviewFact.Pending => "not reviewed: the run's reviews were of the result alone, and nobody has reviewed the combination",
        // Kept before the reviews were noted with a landing: that the tree is the result's is all that was known.
        null => l.Reviewed switch { true => "this is the run's result as it was; what its reviews came to wasn't noted with this", false => "the run's reviews were of the result alone; nobody reviewed the combination", null => null },
        var other => other,
    };

    /// <summary>
    /// A go at landing as the window and the lead's tools carry it. It has a command only when it is the one to take
    /// now (<paramref name="current"/>): an earlier go, one that failed, one still under way and one not seen to hold
    /// for the branch as it is are all shown as what they were, with the commit they came to and nothing to run.
    /// </summary>
    /// <param name="historical">Whether it offered something once and is no longer what to take: shown as an earlier look, clearly not the current one.</param>
    public static JsonObject Landing(EngineeringLanding landing, bool current, bool historical) => new()
    {
        ["id"] = landing.Id, ["state"] = landing.Stands, ["current"] = current, ["historical"] = historical, ["planRevision"] = landing.PlanRevision,
        ["outcome"] = landing.Outcome, ["note"] = landing.Note, ["tip"] = landing.Tip, ["branch"] = landing.Branch, ["commit"] = landing.Commit, ["tree"] = landing.Tree,
        // The branch holds the result already: nothing is applied by taking it, and so nothing is offered.
        ["contained"] = landing.Outcome == LandingOutcome.Taken,
        ["command"] = current ? Take(landing.Commit!) : null, ["confirm"] = current ? Taken(landing.Commit!, landing.Tree) : null, ["at"] = landing.At.ToString("o"),
        ["reviewed"] = landing.Reviewed, ["reviews"] = landing.Reviews, ["reviewsText"] = LandingReviews(landing), ["checks"] = landing.Checks, ["label"] = landing.Label,
        ["result"] = landing.Result, ["resultTree"] = landing.ResultTree, ["tipTree"] = landing.TipTree, ["movedAgain"] = landing.MovedAgain,
        ["compared"] = new JsonArray([.. landing.Compared.Select(c => (JsonNode)Clip(c, 600))]), ["missing"] = new JsonArray([.. landing.Missing.Select(m => (JsonNode)m)]),
    };

    /// <summary>
    /// What a run offers the person to take onto their branch now, the same wherever it is shown (the window, the
    /// lead's panel, the lead's tools, the record). Only the latest go at landing can be the one to take, and only
    /// when it is over and came to something: while a go is under way, when the latest failed, when what it came to
    /// couldn't be kept (<see cref="RunSight.Unoffered"/>) and while the run is held, nothing at all is offered, the
    /// result's own command included, since whatever was offered before was for the branch as it was then. Every
    /// earlier go stays, as what it was. Null when the run has no result.
    /// </summary>
    /// <param name="sight">What is known where the run is shown and isn't in the run. Null: the run as it is kept is all there is.</param>
    public static LandingOffer? Offer(EngineeringRun run, RunSight? sight = null)
    {
        if (Result(run) is not { } result) return null;
        var latest = run.Landings.LastOrDefault() is { } last && (last.Result == result.Commit || (last.Result == null && !last.Takeable))
            && (last.PlanRevision == null || last.PlanRevision == run.PlanRevision) ? last : null;
        var before = "What was offered before was for your branch as it was then.";
        var withheld = sight?.Held ?? sight?.Unoffered
            ?? (sight?.Preparing == true ? $"The result is being checked against your branch as it is now, and nothing is offered to take until that is done. {before}"
            : latest?.Stands switch
            {
                EngineeringLanding.Pending => $"A check of the result against your branch was begun and hasn't finished, so nothing is offered to take. {before} Check it against your branch again.",
                EngineeringLanding.Failed => $"The last check of the result against your branch came to nothing, so nothing is offered to take. {before} Check it against your branch again.",
                _ => null,
            });
        // Kept as done isn't enough where the branch can be looked at: it is the one to take once it was prepared, or
        // seen to hold for the branch as it is, since LlamaTree started.
        var current = withheld == null && latest is { Takeable: true } && (sight == null || sight.Current == latest.Id);
        return new LandingOffer(latest, current, withheld, [.. run.Landings.Where(l => l != latest)]);
    }

    /// <summary>The latest go of <paramref name="offer"/> as it is carried (see <see cref="Landing"/>); null when there is none.</summary>
    public static JsonObject? Latest(LandingOffer offer) => offer.Latest is { } l ? Landing(l, offer.Current, l.Takeable && !offer.Current) : null;

    /// <summary>The goes before the latest, each as an earlier look with nothing to run.</summary>
    public static JsonArray EarlierGoes(LandingOffer offer) => new([.. offer.Earlier.Select(l => (JsonNode)Landing(l, current: false, historical: true))]);

    /// <summary>What to say of a go that offered something and isn't the one to take, though nothing went wrong with it.</summary>
    public const string LookAgain = "This was checked for your branch as it was then, and LlamaTree hasn't seen since that your branch is still there: check it against your branch again for what to take now.";

    /// <summary>Whether the run is waiting for the person: a question nobody has answered, or something only they can settle.</summary>
    public static bool NeedsPerson(EngineeringRun run) =>
        run.Phase != RunPhase.Cancelled &&
        (run.Questions.Any(q => q.Status == EngineeringQuestion.Open) || run.Tasks.Any(t => CanAccept(run, t) || Again(run, t) != null));

    private static string Worker(EngineeringRun run, EngineeringTask t) =>
        run.Attempt(t.CurrentAttemptId) is not { } a ? ""
        : a.WorkerId == EngineeringScheduler.Host ? "LlamaTree"
        : (run.Role(a.RoleId ?? "")?.Title ?? a.RoleId ?? "") + (a.Guard != null ? " (can't change files)" : "");

    /// <summary>The run for the window: all of it, with what the person can do about each task.</summary>
    /// <param name="sight">What is known of the run where it is shown and isn't in the run itself. Null: nothing.</param>
    public static JsonObject Page(EngineeringRun run, RunSight? sight = null)
    {
        var status = EngineeringScheduler.Status(run);
        var offer = Offer(run, sight);
        var page = new JsonObject
        {
            ["runId"] = run.RunId, ["lead"] = run.LeadSessionId, ["status"] = status, ["place"] = Place(run), ["over"] = RunStatus.Over(status), ["paused"] = run.Phase == RunPhase.Paused,
            ["needsYou"] = NeedsPerson(run), ["goal"] = run.Goal, ["version"] = run.Version, ["repo"] = run.RepoIdentity, ["base"] = run.BaseCommit, ["startedAt"] = run.StartedAt?.ToString("o"),
            ["roles"] = new JsonArray([.. run.Roles.Select(r => (JsonNode)new JsonObject { ["id"] = r.Id, ["title"] = r.Title, ["command"] = r.Command, ["writes"] = r.Writes, ["reviews"] = r.Reviews, ["max"] = r.Max })]),
            ["checks"] = new JsonArray([.. run.Checks.SelectMany(c => c.Steps).Select(s => (JsonNode)Line(s))]),
            ["sessions"] = new JsonArray([.. run.Workers.Where(w => w.SessionId != null).Select(w => (JsonNode)new JsonObject { ["session"] = w.SessionId, ["role"] = run.Role(w.RoleId)?.Title ?? w.RoleId, ["busy"] = run.ActiveOf(w.Id) != null })]),
            ["tasks"] = new JsonArray([.. run.Tasks.Select(t =>
            {
                var a = run.Attempt(t.CurrentAttemptId);
                return (JsonNode)new JsonObject
                {
                    ["id"] = t.Id, ["kind"] = t.Kind, ["title"] = t.Title, ["status"] = t.Status, ["note"] = t.Note, ["exception"] = t.Exception, ["who"] = Worker(run, t),
                    ["session"] = a == null ? null : run.SessionOf(a), ["summary"] = a?.Summary, ["verdict"] = a?.Verdict, ["commit"] = t.OutputCommit,
                    ["again"] = Again(run, t), ["canAccept"] = CanAccept(run, t),
                    // What it is shown as: sent back with any decision about it, which is taken only while the task is still exactly this.
                    ["seen"] = DecisionBinding.Of(run, t).ToJson(), ["handIn"] = HandIn(run, t),
                };
            })]),
            ["questions"] = new JsonArray([.. run.Questions.Where(q => q.Status == EngineeringQuestion.Open).Select(q => (JsonNode)new JsonObject
            {
                ["id"] = q.QuestionId, ["text"] = q.Text, ["askedAt"] = q.AskedAt.ToString("o"), ["task"] = run.TaskOf(run.Attempt(q.AttemptId)?.TaskId)?.Title,
            })]),
            ["evidence"] = new JsonArray([.. run.Evidence.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.EvidenceId, ["checks"] = run.Checks.FirstOrDefault(c => c.Id == e.ProfileId)?.Name ?? e.ProfileId, ["outcome"] = e.Outcome, ["note"] = e.Note, ["tests"] = e.Tests,
                ["candidate"] = e.CandidateCommit, ["output"] = e.LogRef, ["at"] = e.At.ToString("o"), ["tree"] = e.TreeId, ["earlier"] = Earlier(run, e), ["steps"] = Steps(e),
                ["for"] = e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) == true ? "landing" : "result",
                ["reasons"] = new JsonArray([.. (e.Reasons ?? []).Select(r => (JsonNode)Clip(r, 600))]),
                ["missing"] = new JsonArray([.. (e.Missing ?? []).Select(m => (JsonNode)m)]),
                ["countOnly"] = e.CountOnly, ["broke"] = e.Broke, ["brokeOutput"] = e.BrokenLogRef,
            })]),
            ["preflight"] = new JsonArray([.. Preflight(run).Select(p => (JsonNode)new JsonObject { ["text"] = p.Text, ["tone"] = p.Tone, ["checks"] = p.Checks, ["output"] = p.LogRef })]),
            ["candidate"] = run.CandidateTask()?.OutputCommit,
            ["decision"] = ResultDecision.Of(run).ToJson(),
            ["take"] = Result(run) is { } result && offer != null ? new JsonObject
            {
                // Null with "withheld" saying why: nothing is offered then, and what was shown before is not left standing.
                ["command"] = offer.Withheld == null ? Take(result.Commit) : null, ["confirm"] = offer.Withheld == null ? Taken(result.Commit) : null, ["withheld"] = offer.Withheld,
                ["tree"] = result.Tree, ["accepted"] = new JsonArray([.. result.Accepted.Select(a => (JsonNode)a)]),
                ["landing"] = Latest(offer), ["earlier"] = EarlierGoes(offer),
            } : null,
            ["canFix"] = run.Phase != RunPhase.Cancelled && EngineeringScheduler.Unsettled(run) != null,
            ["fixRound"] = run.FixRound, ["fixRounds"] = run.Limits.FixRounds,
            ["planChanges"] = Math.Max(0, run.PlanRevision - 1), ["planChangesAllowed"] = run.Limits.Replans, ["workersChoose"] = !run.AutoAssign,
            ["summary"] = Summary(run, DateTime.UtcNow),
        };
        if (sight?.Held is not { } held) return page;
        // Held: it is shown as it was kept, which LlamaTree couldn't bring up to date, so nothing about it is offered
        // to be decided or taken. What it holds stays to be read.
        page["quarantined"] = held;
        (page["needsYou"], page["canFix"], page["take"]) = (false, false, null);
        foreach (var t in page["tasks"]!.AsArray()) (t!["again"], t["canAccept"]) = (null, false);
        return page;
    }

    /// <summary>
    /// A run in numbers, for comparing one run with another (or with one agent doing the same task alone, from the same
    /// commit with the same checks): how long it took, how much of that was agents at work, how often something was
    /// done twice, and how often the person had to step in; and what the sessions used in tokens, as far as their
    /// agents write it down. A session that isn't counted is said to be missing, not left out without a word; and what
    /// it cost isn't worked out, since that depends on each person's plan.
    /// </summary>
    public static JsonObject Summary(EngineeringRun run, DateTime now)
    {
        var workers = run.Attempts.Where(a => a.WorkerId != EngineeringScheduler.Host).ToList();
        var worked = workers.Where(a => a.StartedAt != null && a.SubmittedAt != null).Sum(a => (a.SubmittedAt!.Value - a.StartedAt!.Value).TotalMinutes);
        return new JsonObject
        {
            ["minutes"] = run.StartedAt is { } from ? Math.Round(((run.EndedAt ?? now) - from).TotalMinutes, 1) : null,
            ["workerMinutes"] = Math.Round(worked, 1),
            ["tasks"] = run.Tasks.Count(t => t.Kind == TaskKind.Implementation),
            ["tasksDone"] = run.Tasks.Count(t => t.Kind == TaskKind.Implementation && t.Status == WorkStatus.Accepted),
            ["sessions"] = workers.Count(a => a.StartedAt != null),
            ["givenOutAgain"] = workers.Count(a => a.Number > 1),
            ["interrupted"] = workers.Count(a => a.Status == AttemptStatus.Interrupted),
            ["failed"] = workers.Count(a => a.Status == AttemptStatus.Failed),
            ["questions"] = run.Questions.Count,
            ["yourDecisions"] = run.Interventions,
            ["mendings"] = run.FixRound,
            ["planChanges"] = Math.Max(0, run.PlanRevision - 1),
            ["checkRuns"] = run.Evidence.Count,
            ["checkRunsPassed"] = run.Evidence.Count(e => e.Outcome == CheckOutcome.Passed),
            ["tokens"] = Tokens(run, workers),
            ["usage"] = Usage(run, workers),
        };
    }

    /// <summary>The sessions that took part, whose agent doesn't say what they used (or which were gone before anyone looked).</summary>
    private static int Uncounted(EngineeringRun run, List<EngineeringAttempt> workers) =>
        workers.Where(a => a.StartedAt != null).Select(a => a.SessionId).OfType<string>().Distinct().Count(s => run.Usage.All(u => u.Session != s));

    private static JsonObject? Tokens(EngineeringRun run, List<EngineeringAttempt> workers)
    {
        if (run.Usage.Count == 0) return null;
        return new JsonObject
        {
            ["sent"] = run.Usage.Sum(u => u.Sent), ["cached"] = run.Usage.Sum(u => u.Cached), ["written"] = run.Usage.Sum(u => u.Written),
            ["total"] = run.Usage.Sum(u => u.Sent + u.Written), ["sessions"] = run.Usage.Count, ["notCounted"] = Uncounted(run, workers),
            ["bySession"] = new JsonArray([.. run.Usage.Select(u => (JsonNode)new JsonObject
            {
                ["role"] = u.Role, ["agent"] = u.Agent, ["lead"] = u.Lead, ["sent"] = u.Sent, ["cached"] = u.Cached, ["written"] = u.Written,
            })]),
        };
    }

    /// <summary>What the run used, in a sentence that also says what isn't in it.</summary>
    private static string Usage(EngineeringRun run, List<EngineeringAttempt> workers)
    {
        if (run.Usage.Count == 0) return "not known to LlamaTree: see each agent's own account of what it used";
        static string N(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        var (sent, cached, written, missing) = (run.Usage.Sum(u => u.Sent), run.Usage.Sum(u => u.Cached), run.Usage.Sum(u => u.Written), Uncounted(run, workers));
        return $"{N(sent + written)} tokens: {N(sent)} sent to the models ({N(cached)} of them read from cache) and {N(written)} written by them, in {run.Usage.Count} session{(run.Usage.Count == 1 ? "" : "s")}, "
             + "as their agents' own transcripts tell it"
             + (run.Usage.Any(u => u.Lead) ? "; the lead's session is counted from when the run began" : "")
             + (missing > 0 ? $"; {missing} session{(missing == 1 ? " isn't" : "s aren't")} counted, whose agent doesn't say" : "")
             + ". What it cost isn't worked out: that depends on your plan.";
    }

    /// <summary>The lead's Run panel: where the run stands, then each task with who has it and what came of it, then what the checks came to.</summary>
    /// <param name="sight">As for <see cref="Page"/>.</param>
    public static JsonObject Panel(EngineeringRun run, RunSight? sight = null)
    {
        var status = EngineeringScheduler.Status(run);
        var place = Place(run);
        var held = sight?.Held;
        var needs = held == null && NeedsPerson(run);
        var details = new StringBuilder((held != null ? "**This run is held**\n\n" + Clip(held, 1500) + "\n\n" : "") + "**The goal**\n\n" + Clip(run.Goal, 3000));
        details.Append("\n\n**Who takes part**\n\n" + string.Join("\n", run.Roles.Select(r => $"- {r.Title} ({r.Command}){(r.Max > 1 ? $", up to {r.Max} at once" : "")}: {(r.Reviews ? "reviews, changes no files" : "writes, in a worktree of its own")}")));
        details.Append("\n\n**The checks LlamaTree runs**\n\n" + (run.Checks.Sum(c => c.Steps.Count) == 0 ? "None." : string.Join("\n", run.Checks.SelectMany(c => c.Steps).Select(s => $"- `{Line(s)}`: {Judged(s)}")))
            + (run.Checks.SelectMany(c => c.Resources).ToList() is { Count: > 0 } shared ? $"\n\nA go at them waits its turn for: {string.Join(", ", shared)}." : ""));
        if (run.Preflight != null)
            details.Append("\n\n**The checks, tried before the work came in**\n\n" + string.Join("\n", Preflight(run).Select(p => $"- {(p.Tone == "danger" ? "**Look at this.** " : "")}{Clip(p.Text, 600)}")));
        foreach (var q in run.Questions.Where(q => q.Status == EngineeringQuestion.Open))
            details.Append($"\n\n**Asked of you** ({run.TaskOf(run.Attempt(q.AttemptId)?.TaskId)?.Title})\n\n{Clip(q.Text, 2000)}");
        var decision = ResultDecision.Of(run);
        if (Result(run) is { } result && Offer(run, sight) is { } offer)
            // What the result was shown to be: the one decision, with each fact for itself and what keeps it short of verified.
            details.Append($"\n\n**The result**\n\n{decision.Text}.\n\n- Checks: {decision.ChecksText}.\n- Reviews: {decision.ReviewsText}."
                + string.Concat(decision.Review.Select(r => $"\n- {r.Role}: {ResultDecision.ReviewText(r.State)}{(r.Reason != null ? ", because: " + Clip(r.Reason, 300) : "")}."))
                + string.Concat(decision.Notes.Select(n => "\n- " + Clip(n, 500)))
                + $"\n\nCommit `{result.Commit}`, kept in this repository and on no branch of yours."
                // One command or none: while nothing is offered, none is left standing from before.
                + (offer.Withheld != null ? $"\n\n**Nothing is offered to take now.** {Clip(offer.Withheld, 1500)}"
                    : $" To take it, on the branch the run started from: `{Take(result.Commit)}`."
                    + " " + Taken(result.Commit) + " If Git refuses, the branch has moved since the run began, and what a merge would make was never checked."
                    + (result.Tree != null ? $" Afterwards `git rev-parse HEAD^{{tree}}` prints `{result.Tree}`, the files the checks ran on." : ""))
                + (offer.Latest is { Stands: not EngineeringLanding.Pending } landing ? $"\n\n**Against your branch as it was at {landing.Tip[..Math.Min(10, landing.Tip.Length)]}**\n\n{Clip(landing.Note, 1500)}"
                    + (LandingReviews(landing) is { } reviews ? $"\n\nReviews of what would land: {reviews}." : "")
                    + (landing.Compared.Count > 0 ? "\n\n" + string.Join("\n", landing.Compared.Select(c => "- " + Clip(c, 400))) : "")
                    + (offer.Current && landing.Outcome == LandingOutcome.Passed ? $"\n\nTo take that: `{Take(landing.Commit!)}`. {Taken(landing.Commit!, landing.Tree)}"
                        : landing.Takeable && !offer.Current && offer.Withheld == null ? "\n\n" + LookAgain : "") : "")
                + (offer.Earlier.Count > 0 ? $"\n\nEarlier checks against your branch ({offer.Earlier.Count}) are kept with the run and in its record. None of them is what to take now." : ""));

        var first = new JsonObject
        {
            ["key"] = "Run",
            ["title"] = Clip(run.Goal.Split('\n')[0], 120),
            ["subtitle"] = held != null ? "Held: LlamaTree couldn't save it when it opened it again. Open Engineering run › Manage in this session's menu."
                : char.ToUpperInvariant(place[0]) + place[1..] + (needs ? ". Open Engineering run › Manage in this session's menu." : "."),
            ["details"] = Clip(details.ToString(), PanelSpec.MaxDetails),
        };
        if (needs) first["badges"] = new JsonArray(new JsonObject { ["text"] = "Your decision", ["tone"] = "warning" });
        if (held != null) first["badges"] = new JsonArray(new JsonObject { ["text"] = "Held", ["tone"] = "danger" });
        var items = new JsonArray { first };
        foreach (var t in run.Tasks.Take(PanelSpec.MaxItems - 20))
        {
            var a = run.Attempt(t.CurrentAttemptId);
            var (label, tone) = t.Status switch
            {
                WorkStatus.Accepted when t.Exception != null => ("Accepted as it is", "warning"),
                WorkStatus.Accepted when t.Kind == TaskKind.Review && a?.Verdict == EngineeringScheduler.Findings => ("Found something", "warning"),
                WorkStatus.Accepted => ("Done", "success"),
                WorkStatus.Running or WorkStatus.Reserved => ("Working", "info"),
                // Handed in by someone who writes is not recorded: its folder is to be frozen, and its worker to confirm what was.
                WorkStatus.Submitted when HandIn(run, t) != null => ("Handed in, not yet recorded", "info"),
                WorkStatus.Submitted => ("Handed in", "info"),
                WorkStatus.Blocked => ("Needs your answer", "warning"),
                WorkStatus.Failed => ("Failed", "danger"),
                WorkStatus.Interrupted => ("Interrupted", "danger"),
                WorkStatus.Cancelled => ("Stopped", "neutral"),
                _ => ("Waiting", "neutral"),
            };
            var kind = t.Kind switch { TaskKind.Integration => "Combine", TaskKind.Verification => "Checks", TaskKind.Review => "Review", TaskKind.Fix => "Mend", _ => "Task" };
            var item = new JsonObject
            {
                ["key"] = kind,
                ["title"] = Clip(t.Title, 150),
                ["subtitle"] = Clip(string.Join(" · ", new[] { Worker(run, t), t.Exception != null ? "accepted because: " + t.Exception : t.Note }.Where(s => !string.IsNullOrEmpty(s))), 300),
                ["badges"] = new JsonArray(new JsonObject { ["text"] = label, ["tone"] = tone }),
            };
            if (a?.Summary is { Length: > 0 } summary) item["details"] = Clip(summary, PanelSpec.MaxDetails);
            items.Add(item);
        }
        foreach (var e in run.Evidence.TakeLast(10))
            items.Add(new JsonObject
            {
                ["key"] = "Result",
                ["title"] = Clip(run.Checks.FirstOrDefault(c => c.Id == e.ProfileId)?.Name ?? e.ProfileId, 150),
                ["subtitle"] = Clip($"{e.Note ?? e.Outcome} · on {e.CandidateCommit[..Math.Min(10, e.CandidateCommit.Length)]}", 300),
                ["details"] = e.Reasons is { Count: > 0 } || e.Steps is { Count: > 0 }
                    ? Clip($"Tree `{e.TreeId}`\n\n" + string.Join("\n", (e.Reasons ?? []).Select(r => "- " + r))
                        + (e.Steps is { Count: > 0 } ? "\n\n**Each step**\n\n" + string.Join("\n", e.Steps.Select(s => "- " + StepText(s))) : ""), PanelSpec.MaxDetails)
                    : null,
                ["time"] = e.At.ToString("o"),
                ["badges"] = new JsonArray(new JsonObject { ["text"] = e.Outcome == CheckOutcome.Passed ? "Passed" : e.Outcome == CheckOutcome.Failed ? "Failed" : "Not a pass", ["tone"] = e.Outcome == CheckOutcome.Passed ? "success" : "danger" }),
            });
        var working = run.Tasks.Count(t => t.Status is WorkStatus.Running or WorkStatus.Reserved);
        return new JsonObject
        {
            ["id"] = PanelId,
            ["title"] = "Run",
            ["subtitle"] = Clip($"Engineering run · {place}", 120),
            ["badge"] = held != null ? new JsonObject { ["text"] = "Held", ["tone"] = "danger" }
                : needs ? new JsonObject { ["text"] = "Your decision", ["tone"] = "warning" }
                // "Verified" only for a result that was: checks by name and clean reviews of that very commit.
                : decision.Label == ResultLabel.Verified ? new JsonObject { ["text"] = "Verified", ["tone"] = "success" }
                : decision.Label == ResultLabel.ChecksPassed ? new JsonObject { ["text"] = "Checks passed", ["tone"] = "info" }
                : decision.Label == ResultLabel.Accepted ? new JsonObject { ["text"] = "Accepted as it is", ["tone"] = "warning" }
                : working > 0 ? new JsonObject { ["text"] = $"{working} working", ["tone"] = "info" } : null,
            ["items"] = items,
        };
    }

    // ---------------------------------------------------------------- what the person chose for a new run

    /// <summary>A check's command as it was written.</summary>
    public static string Line(CheckStep s) => string.Join(' ', new[] { s.Executable }.Concat(s.Arguments).Select(p => p.Length == 0 || p.Any(char.IsWhiteSpace) ? $"\"{p}\"" : p));

    /// <summary>
    /// A command line as a program and its arguments: split at spaces, with "double quotes" keeping a part together.
    /// No shell reads it, so what only a shell understands is refused rather than handed to the program as an argument.
    /// Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    public static CheckStep Step(string line, int timeoutSeconds)
    {
        var parts = new List<string>();
        var part = new StringBuilder();
        var (quoted, any) = (false, false);
        foreach (var c in line.Trim())
        {
            if (c == '"') { quoted = !quoted; any = true; }
            else if (char.IsWhiteSpace(c) && !quoted) { if (any) parts.Add(part.ToString()); part.Clear(); any = false; }
            else { part.Append(c); any = true; }
        }
        if (quoted) throw new ArgumentException($"A quote isn't closed in the check \"{line.Trim()}\".");
        if (any) parts.Add(part.ToString());
        if (parts.Count == 0 || parts[0].Length == 0) throw new ArgumentException("A check needs a command.");
        if (parts.FirstOrDefault(p => p is "&&" or "||" or "|" or ";" or ">" or ">>" or "<" or "&" or "2>&1") is { } shell)
            throw new ArgumentException($"The check \"{line.Trim()}\" uses \"{shell}\", which only a shell understands. Each line is one command, run as written: put each command on a line of its own.");
        if (line.Any(c => char.IsControl(c) && c != '\t')) throw new ArgumentException("A check's command has a character that can't be typed.");
        return new CheckStep { Executable = parts[0], Arguments = parts[1..], TimeoutSeconds = timeoutSeconds }.Recognised();
    }

    /// <summary>
    /// Whether a pass was given by an earlier LlamaTree, which kept nothing of what each step did: it stands as it was
    /// given, and what it rests on (tests seen to run, held against the starting commit, the copy seen to be read) isn't known.
    /// </summary>
    public static bool Earlier(EngineeringRun run, EngineeringEvidence e) =>
        e.Outcome == CheckOutcome.Passed && (e.Steps == null || e.PolicyVersion < CheckPolicy.Version) && run.Checks.FirstOrDefault(c => c.Id == e.ProfileId)?.Steps.Any(s => s.Tests) == true;

    public const string EarlierNote = "Passed by the rules of an earlier LlamaTree, which asked less of a pass or kept less of what each step did: whether tests were seen to run with none of them failing, held against the starting commit, and seen to read the copy isn't known.";

    /// <summary>How a step is judged, in a sentence for the person: shown before they start a run, and in its record.</summary>
    public static string Judged(CheckStep s) => !s.Tests
        ? "Command: passes when it ends well (exit code 0). It isn't taken to have run any tests."
        : $"Required tests: must end well and be seen to run at least {Math.Max(1, s.MinTests)} test{(Math.Max(1, s.MinTests) == 1 ? "" : "s")}, "
            + (s.Report != null ? $"each known by name from the {(s.Report == TestReports.Trx ? "TRX" : "JUnit")} report it writes at {s.ReportPath} (it must write it in that go)"
                : s.NamePattern != null ? "each known by name from what it prints"
                : s.CountPattern != null ? "counted from what it prints: how many, not which, so a test swapped for another isn't noticed"
                : "and LlamaTree has no way to read that from it, so it can't pass")
            + ". It must also run every test the same command ran on the commit the run starts from, and be seen to test the copy it is given.";

    /// <summary>How a check's tests are to be known, as the window names it.</summary>
    public const string ByCount = "count", ByNames = "names";

    /// <summary>
    /// One check as the person set it: its command, whether it is a plain command or there to run tests
    /// (<paramref name="kind"/> "command" or "tests"; empty: as LlamaTree takes the command), and for tests how they
    /// are known (<paramref name="counted"/>: empty for a runner LlamaTree reads itself, <see cref="ByCount"/> or
    /// <see cref="ByNames"/> with a pattern in <paramref name="value"/>, or a report's kind with where it is written).
    /// Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    public static CheckStep Typed(string line, int timeoutSeconds, string kind, string counted, string value, int min)
    {
        var step = Step(line, timeoutSeconds);
        var shown = line.Trim();
        if (kind == "command")
        {
            (step.Tests, step.CountPattern) = (false, null);
            return step;
        }
        if (kind != "tests")
        {
            // Left to LlamaTree: a runner it reads is there to run tests; anything else is a command, unless it looks like a way of running tests.
            if (!step.Tests && step.LooksLikeTests())
                throw new ArgumentException($"Say what \"{shown}\" is: it looks like it runs tests, and LlamaTree can't read from it how many ran. Choose Required tests and say how they are counted, or Command if ending well is all that's asked of it.");
            return step;
        }
        static string Pattern(string value, string shown)
        {
            if (value.Length == 0) throw new ArgumentException($"Give the pattern for \"{shown}\".");
            if (value.Length > 300) throw new ArgumentException("A pattern can be up to 300 characters.");
            try
            {
                if (new System.Text.RegularExpressions.Regex(value, System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).GetGroupNumbers().Length < 2)
                    throw new ArgumentException($"The pattern for \"{shown}\" needs a part in brackets: the number, or the test's name.");
            }
            catch (ArgumentException ex) when (ex is not null && ex.GetType() != typeof(ArgumentException))
            {
                throw new ArgumentException($"The pattern for \"{shown}\" isn't one LlamaTree can use: {ex.Message}");
            }
            return value;
        }
        (step.Tests, step.MinTests) = (true, Math.Clamp(min, 1, 1_000_000));
        switch (counted)
        {
            case ByCount: step.CountPattern = Pattern(value, shown); break;
            case ByNames: (step.NamePattern, step.CountPattern) = (Pattern(value, shown), null); break;
            case TestReports.Trx or TestReports.JUnit:
                if (TestReports.PathProblem(value) is { } bad) throw new ArgumentException($"\"{shown}\": {bad}");
                (step.Report, step.ReportPath, step.CountPattern) = (counted, value.Replace('\\', '/'), null);
                break;
            default:
                if (step.CountPattern == null)
                    throw new ArgumentException($"\"{shown}\" is to run tests, and LlamaTree can't read from it how many ran. Say how they are known: a report file it writes (TRX or JUnit), or a pattern for what it prints.");
                break;
        }
        return step;
    }

    /// <summary>The checks as the window sent them: each with what the person set for it (<c>checkSteps</c>), or else a command a line (<c>checks</c>).</summary>
    private static IEnumerable<(string Line, string Kind, string Counted, string Value, int Min)> Sent(JsonElement msg)
    {
        static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        if (msg.ValueKind == JsonValueKind.Object && msg.TryGetProperty("checkSteps", out var steps) && steps.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in steps.EnumerateArray().Take(MaxChecks + 1))
                if (Text(s, "line") is { Length: > 0 } line)
                    yield return (line, Text(s, "kind"), Text(s, "counted"), Text(s, "value"), s.TryGetProperty("min", out var m) && m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var n) ? n : 1);
            yield break;
        }
        foreach (var line in Text(msg, "checks").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) yield return (line, "", "", "", 1);
    }

    /// <summary>
    /// How each check the window is showing would be taken, before the person starts the run: whether it is a command
    /// or there to run tests, how it would be judged, whether they must say which it is, and what is wrong with it.
    /// </summary>
    public static JsonArray Describe(JsonElement msg)
    {
        var found = new JsonArray();
        foreach (var (line, kind, counted, value, min) in Sent(msg).Take(MaxChecks))
        {
            var one = new JsonObject { ["line"] = line };
            try
            {
                var plain = Step(line, 60);
                (one["reads"], one["looksLikeTests"]) = (plain.Tests, plain.LooksLikeTests());
                var step = Typed(line, 60, kind, counted, value, min);
                (one["tests"], one["text"]) = (step.Tests, Judged(step));
            }
            catch (ArgumentException ex)
            {
                one["error"] = ex.Message;
            }
            found.Add(one);
        }
        return found;
    }

    /// <summary>
    /// What the window sent for a new run, as the run's start: the goal, one role that writes (one to three sessions of
    /// one agent) and optionally one that reviews, and the checks, a command a line. <paramref name="installed"/>: the ids
    /// of the agents that can be started here. Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    public static EngineeringStart Start(JsonElement msg, IReadOnlyCollection<string> installed)
    {
        static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        static int Number(JsonElement e, string name, int otherwise, int min, int max) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? Math.Clamp(n, min, max) : otherwise;
        string Command(string id, string what)
        {
            var agent = Agents.All.FirstOrDefault(a => a.Id == id) ?? throw new ArgumentException($"Pick the AI that {what}.");
            return installed.Contains(agent.Id) ? agent.Programs[0] : throw new ArgumentException($"{agent.Name} isn't installed here, so it can't take part.");
        }

        var goal = Text(msg, "goal");
        if (goal.Length == 0) throw new ArgumentException("Say what the run is to do.");
        if (goal.Length > MaxGoal) throw new ArgumentException($"The goal can be up to {MaxGoal} characters.");
        var roles = new List<EngineeringRole>
        {
            new() { Id = "developer", Title = "Developer", Command = Command(Text(msg, "writer"), "writes"), Writes = true, Max = Number(msg, "writers", 1, 1, MaxWriters) },
        };
        if (Text(msg, "reviewer") is { Length: > 0 } reviewer)
        {
            roles.Add(new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = Command(reviewer, "reviews"), Reviews = true });
            // A second, independent review of the same candidate: the two can't message each other until both are in.
            if (Text(msg, "reviewer2") is { Length: > 0 } second)
                roles.Add(new EngineeringRole { Id = "reviewer-2", Title = "Second reviewer", Command = Command(second, "reviews as well"), Reviews = true });
        }

        var timeout = Number(msg, "checkMinutes", 10, 1, 120) * 60;
        var steps = Sent(msg).Select(s => Typed(s.Line, timeout, s.Kind, s.Counted, s.Value, s.Min)).ToList();
        if (steps.Count == 0) throw new ArgumentException("Give at least one check, such as the command that runs the tests: it's what LlamaTree verifies the result with.");
        if (steps.Count > MaxChecks) throw new ArgumentException($"A run can have up to {MaxChecks} checks.");
        var limits = new EngineeringLimits { MaxActive = Number(msg, "atOnce", 2, 1, 4), TaskMinutes = Number(msg, "taskMinutes", 45, 5, 240) };
        // Said before anything starts, and nothing is cut to fit: a constraint the person wrote and the run dropped would bind nobody.
        var constraints = Text(msg, "constraints").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (constraints.Count > MaxConstraints)
            throw new ArgumentException($"A run takes up to {MaxConstraints} constraints, a line each, and this is {constraints.Count}: put some together, so none is left out.");
        if (constraints.FindIndex(l => l.Length > MaxConstraint) is >= 0 and var longest)
            throw new ArgumentException($"A constraint can be up to {MaxConstraint} characters, and line {longest + 1} is {constraints[longest].Length}: shorten it, or split it over two lines, so none of it is cut off.");
        var choose = msg.ValueKind == JsonValueKind.Object && msg.TryGetProperty("workersChoose", out var wc) && wc.ValueKind == JsonValueKind.True;
        // What the checks use that two goes can't use at once, each by a name of the person's.
        var shared = Text(msg, "shared").Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (shared.Count > 8 || shared.Any(n => n.Length > 80)) throw new ArgumentException("Name up to 8 things the checks can't share, each in up to 80 characters.");
        return new EngineeringStart(goal, roles, [new CheckProfile { Id = "checks", Name = "Checks", Steps = steps, Resources = shared }], limits, constraints, choose);
    }
}
