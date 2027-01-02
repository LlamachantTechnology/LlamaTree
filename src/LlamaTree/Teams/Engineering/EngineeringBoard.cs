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
/// <param name="Unseen">Why the latest go isn't seen to hold for the branch as it is, when that is known (the branch was read and has moved, or couldn't be read), in words for the person. Null: it holds, or the branch hasn't been looked at since LlamaTree started.</param>
internal sealed record RunSight(string? Current = null, string? Unoffered = null, bool Preparing = false, string? Held = null, string? Unseen = null);

/// <summary>What a run offers to take now (see <see cref="EngineeringBoard.Offer"/>).</summary>
/// <param name="Latest">The latest go at landing for the run's result as it is; null when there was none.</param>
/// <param name="Current">Whether <paramref name="Latest"/> is the one to take now.</param>
/// <param name="Withheld">Why nothing at all is offered now, in words for the person; null when there is something to take (<paramref name="Commit"/>).</param>
/// <param name="Earlier">Every other go, oldest first: what was looked at before, and never what to take.</param>
/// <param name="Commit">
/// The one commit to take now, with the one command there is for it (<see cref="Command"/>): what the latest go came
/// to when that is the one to take, or the result itself while it has never been checked against the branch. Null
/// exactly when <paramref name="Withheld"/> says why. Every place that shows the run gives this command and no other.
/// </param>
/// <param name="Tree">The files <paramref name="Commit"/> holds, as they were checked.</param>
internal sealed record LandingOffer(EngineeringLanding? Latest, bool Current, string? Withheld, IReadOnlyList<EngineeringLanding> Earlier, string? Commit = null, string? Tree = null)
{
    /// <summary>The one command to take the result with now; null when nothing is offered.</summary>
    public string? Command => Commit == null ? null : EngineeringBoard.Take(Commit);

    /// <summary>How to see that taking it did take it; null when nothing is offered.</summary>
    public string? Confirm => Commit == null ? null : EngineeringBoard.Taken(Commit, Combined ? Tree : null);

    /// <summary>Whether what is offered is the result combined with the branch as it had become, and not the result itself.</summary>
    public bool Combined => Current && Latest is { } l && l.Commit != l.Result && l.Result != null;
}

/// <summary>
/// An engineering run as the person sees it, and what they chose for a new one as the window sends it. The person sees
/// everything, and which decisions are open to them; no agent is shown this (see EngineeringTools.View for theirs).
/// </summary>
internal static partial class EngineeringBoard
{
    /// <summary>The id of the panel that shows a lead's run.</summary>
    public const string PanelId = "run";

    public const int MaxGoal = 6000, MaxReason = 2000, MaxAnswer = 4000, MaxChecks = 8, MaxWriters = 3, MaxConstraints = 20, MaxConstraint = 500;

    /// <summary>The most sessions a run may be set to have at work at once, and how long a worker may be given for one task, in minutes.</summary>
    public const int MaxAtOnce = 4, MinTaskMinutes = 5, MaxTaskMinutes = 240;

    /// <summary>The run the window shows for <paramref name="lead"/>: its latest that wasn't stopped, or null.</summary>
    public static EngineeringRun? Shown(IEnumerable<EngineeringRun> runs, string lead) =>
        runs.Where(r => r.LeadSessionId == lead && r.Phase != RunPhase.Cancelled).OrderByDescending(r => r.StartedAt ?? DateTime.MinValue).FirstOrDefault();

    internal static string Clip(string? s, int max) => s == null ? "" : s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>Whether the person can accept <paramref name="t"/> as it is: its checks failed, or its reviewer found something (as the scheduler takes it).</summary>
    public static bool CanAccept(EngineeringRun run, EngineeringTask t) =>
        run.Phase != RunPhase.Cancelled &&
        (t is { Kind: TaskKind.Verification, Status: WorkStatus.Failed } ||
         (t is { Kind: TaskKind.Review, Status: WorkStatus.Accepted, Exception: null } && run.Attempt(t.CurrentAttemptId)?.Verdict == EngineeringScheduler.Findings) ||
         ProviderChoice.Unguarded(run, t));   // nothing found, without the guard its role requires: theirs to accept, with a reason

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
        RunStatus.NeedsDecision when RunBudget.Stopped(run) != null => "at its budget: waiting for you to decide",
        RunStatus.NeedsDecision => "waiting for you to decide",
        RunStatus.Paused => "paused",
        // Over, with a result: named by what the result was shown to be (ResultDecision), which is "verified" only
        // when it was. The run's own state says when it is over; it isn't what its result is called.
        RunStatus.Verified or RunStatus.AcceptedWithException => ResultDecision.Of(run) switch
        {
            { Label: ResultLabel.Verified } => "verified",
            { Label: ResultLabel.Accepted } => "accepted as it is",
            // No checks were agreed, so nothing passed: it is called that, as the decision calls it.
            { Label: ResultLabel.ChecksPassed, Checks: CheckFact.None, Reviews: ReviewFact.NotRequested } => "no checks were agreed, no review requested",
            { Label: ResultLabel.ChecksPassed, Checks: CheckFact.None } => "no checks were agreed, not verified",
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
        TaskKind.Reads(t.Kind) || run.Attempt(t.CurrentAttemptId) is not { Status: AttemptStatus.Submitted } a || a.WorkerId == EngineeringScheduler.Host ? null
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
            OriginText(s.Origin),
        }.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    private static string State(OriginFact f) => f.State switch
    {
        OriginState.Shown => "shown", OriginState.Contradicted => "contradicted", OriginState.NotApplicable => "not applicable", _ => "not shown",
    };

    /// <summary>A step's grade in a word or two for the person (<see cref="OriginGrade"/>).</summary>
    public static string GradeText(StepOrigin o) => OriginRules.Grade(o) switch
    {
        OriginGrade.Strict => "strict", OriginGrade.Preview => "preview", OriginGrade.Noticed => "noticed", OriginGrade.TestsOnly => "tests only", OriginGrade.NotCandidate => "not this candidate", _ => "unproven",
    };

    /// <summary>
    /// Where a step's tests took their code from, in a sentence or two: its grade, then the four facts kept apart
    /// (built from the copy, tests ran, the candidate's code loaded, the behaviour asked for covered), then what the
    /// third rests on. Null for a step nothing was looked into.
    /// </summary>
    public static string? OriginText(StepOrigin? o) => o == null ? null
        : $"Where its tests took their code from: {GradeText(o)} (build {State(o.Build)}, tests ran {State(o.Tests)}, code loaded {State(o.Loaded)}, behaviour {State(o.Behaviour)}). {o.Loaded.Why}{(o.Limit != null ? " " + o.Limit : "")}";

    /// <summary>The same as the window, the lead's tools and the record list it: the grade, how it was established, and each fact with what it rests on.</summary>
    public static JsonObject? Origin(StepOrigin? o)
    {
        if (o == null) return null;
        static JsonObject Fact(OriginFact f) => new() { ["state"] = State(f), ["why"] = f.Why };
        return new JsonObject
        {
            ["grade"] = GradeText(o), ["limit"] = o.Limit, ["by"] = o.Adapter, ["preview"] = o.Preview, ["build"] = Fact(o.Build), ["testsRan"] = Fact(o.Tests), ["codeLoaded"] = Fact(o.Loaded), ["behaviour"] = Fact(o.Behaviour),
            ["text"] = Clip(OriginText(o)!, 900),
        };
    }

    /// <summary>
    /// What each step of a go at the checks did, as the window, the lead's tools and the record all list it: its
    /// outcome and the exit code its command ended with (which can disagree, and then <c>conflict</c> says how), how
    /// its tests are known and why by number only, whether what it printed was shortened, and where its tests took
    /// their code from (<c>origin</c>: a grade and four facts; null for a step nothing was looked into). Null when the go kept none.
    /// </summary>
    public static JsonArray? Steps(EngineeringEvidence e) => e.Steps == null ? null : new JsonArray([.. e.Steps.Select(s => (JsonNode)new JsonObject
    {
        ["command"] = s.Command, ["mustRunTests"] = s.Tests, ["ran"] = s.Ran, ["outcome"] = s.Outcome, ["exitCode"] = s.ExitCode,
        ["executed"] = s.Executed, ["passed"] = s.Passed, ["failed"] = s.Failed, ["skipped"] = s.Skipped, ["knownBy"] = s.Counted,
        ["conflict"] = s.Conflict, ["problem"] = s.Problem, ["countOnlyWhy"] = s.CountOnlyWhy, ["clipped"] = s.Clipped, ["truncated"] = s.Truncated, ["text"] = Clip(StepText(s), 1500),
        ["origin"] = Origin(s.Origin),
    })]);

    /// <summary>
    /// Every time a file was broken on purpose for one go at the checks, as the window, the lead's tools and the
    /// record list them: which try, which file, in a copy of which commit, what the checks came to, what each step
    /// did, and the reference its own output is read with (null when it couldn't be kept, which <c>text</c> then says).
    /// </summary>
    public static JsonArray Probes(IReadOnlyList<EngineeringProbe> tries) => new([.. tries.Select(p => (JsonNode)new JsonObject
    {
        ["id"] = p.Id.Length > 0 ? p.Id : null, ["try"] = p.Number, ["of"] = tries.Count, ["file"] = p.File, ["commit"] = p.Commit, ["outcome"] = p.Outcome, ["output"] = p.LogRef,
        ["stoppedBeforeAnyTest"] = p.BeforeTests, ["text"] = Clip(EngineeringLogs.ProbeText(p, tries.Count), 900),
        ["steps"] = new JsonArray([.. p.Steps.Select(s => (JsonNode)new JsonObject { ["step"] = s.Step, ["check"] = s.CheckId, ["command"] = s.Command, ["ran"] = s.Ran, ["outcome"] = s.Outcome, ["noticed"] = s.Noticed, ["stoppedBeforeAnyTest"] = s.BeforeTests })]),
    })]);

    /// <summary>
    /// How many of a run's sessions work at once, in the three numbers the person chose or is held to: how many
    /// sessions may write (the roles that write, added up), how many of the run's sessions may have a task at the same
    /// time, and how many writers that comes to (the lower of the two, as <see cref="EngineeringScheduler"/> gives work out).
    /// </summary>
    public static (int WriterPool, int AtOnce, int Effective) Concurrency(EngineeringRun run)
    {
        var pool = run.Roles.Where(r => r.Writes).Sum(r => Math.Max(1, r.Max));
        return (pool, run.Limits.MaxActive, Math.Min(pool, run.Limits.MaxActive));
    }

    /// <summary>
    /// The run's mode as it is shown everywhere (the window, the lead's tool, the record): which it is, how many
    /// writers may work now and why, in the sentence <see cref="WriterMode.Choose"/> gave, and each time that changed
    /// before. What the run last said (<see cref="EngineeringRun.ModeChoices"/>); for a run nothing was asked of yet,
    /// what its limits alone come to.
    /// </summary>
    /// <summary>A budget in a start message: a whole number within its bounds, or nothing (left out, null or an empty text) for none.</summary>
    private static long? Budget(JsonElement msg, string name, string what, long min, long max)
    {
        if (msg.ValueKind != JsonValueKind.Object || !msg.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null || (v.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(v.GetString()))) return null;
        var n = v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var number) ? number : v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString()!.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var typed) ? typed : (long?)null;
        return n is { } given && given >= min && given <= max ? given : throw new ArgumentException($"{what} is a whole number from {min} to {max}, or left empty for none.");
    }

    public static JsonObject Mode(EngineeringRun run)
    {
        var (said, first) = (run.ModeChoices.LastOrDefault(), run.ModeChoices.Count == 0 ? WriterMode.Of(run) : null);
        return new JsonObject
        {
            ["mode"] = RunMode.Of(run.Limits.Mode), ["name"] = RunMode.Name(run.Limits.Mode), ["writersNow"] = said?.Writers ?? first!.Writers, ["reason"] = said?.Reason ?? first!.Reason, ["since"] = said?.At.ToString("o"),
            // Kept from the writers for the run's reviews, of the sessions this profile's runs share (Auto alone keeps any).
            ["reserve"] = said?.Reserve ?? first!.Reserve,
            ["changes"] = new JsonArray([.. run.ModeChoices.Select(c => (JsonNode)new JsonObject { ["at"] = c.At.ToString("o"), ["writers"] = c.Writers, ["reason"] = c.Reason })]),
        };
    }

    /// <summary>
    /// What the reviews say of what a landing offers, in words: from the reviews there were (<see cref="EngineeringLanding.Reviews"/>),
    /// never from the commit being the same as the result. Null when nothing is offered or nothing is known.
    /// </summary>
    public static string? LandingReviews(EngineeringLanding l) => EngineeringCombined.Text(l) ?? l.Reviews switch
    {
        ReviewFact.Clean => "this is the very commit the run's reviews were of, and they were clean",
        ReviewFact.Waived => "this is the very commit the run's reviews were of; a reviewer found something, which was accepted as it is",
        ReviewFact.Findings => "this is the very commit the run's reviews were of, and a reviewer found something",
        ReviewFact.Stale => "the run's reviews were of an earlier commit than this one, and say nothing about it",
        ReviewFact.GuardMissing => "this is the very commit the run's reviews were of; one found nothing without the guard its role requires, and isn't counted as clean",
        ReviewFact.GuardWaived => "this is the very commit the run's reviews were of; one was made without the guard its role requires, which was accepted as it is",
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
        // The review of the combined commit itself, where one was asked for: where it stands, why, and what it found.
        ["combinedReview"] = landing.Combined, ["combinedReviewWhy"] = landing.CombinedWhy, ["combinedVerdict"] = landing.CombinedVerdict, ["combinedSummary"] = landing.CombinedSummary, ["movedTo"] = landing.MovedTo,
        // What the examples you gave show of this very tree; null for a run that keeps none.
        ["behaviour"] = landing.Behaviour, ["behaviourText"] = landing.Behaviour == null ? null : EngineeringBehaviour.StateText(landing.Behaviour), ["behaviourWhy"] = landing.BehaviourWhy,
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
    /// <remarks>
    /// This is the one place that decides what there is to run (<see cref="LandingOffer.Commit"/>): one command or
    /// none, with why. The result's own command is offered only while the result has never been checked against the
    /// branch. Once it has, what that came to decides: a go that found the branch already holds the result, that the
    /// two change the same lines or that the combination doesn't pass has ruled the result's own command out, and a
    /// go that came to something to take is offered only where the branch was seen, after that go was kept, to be
    /// where it was checked (<see cref="RunSight.Current"/>). Not seen, seen to have moved or not readable: nothing.
    /// </remarks>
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
        // A known failure comes before anything that was offered: examples the person gave that don't hold on what
        // would be taken, as they are now (a new version may have been given since it was checked), leave nothing to
        // take, unless the person accepted that very failure as it is.
        withheld ??= EngineeringBehaviour.Unheld(run, latest);
        withheld ??= EngineeringApplications.Withheld(run, latest);
        // Kept as done isn't enough where the branch can be looked at: it is the one to take once it was prepared, or
        // seen to hold for the branch as it is, since LlamaTree started.
        var current = withheld == null && latest is { Takeable: true } && (sight == null || sight.Current == latest.Id);
        // A go that is over and isn't the one to take leaves nothing to take: what it found is why.
        if (withheld == null && latest != null && !current)
            withheld = latest.Takeable ? sight?.Unseen ?? LookAgain
                : latest.Outcome == LandingOutcome.Taken ? $"Your branch already holds the result (it was at {Short(latest.Tip)} when that was looked at), so there is nothing to take."
                : $"Checked against your branch as it was at {Short(latest.Tip)}, the result can't be taken as it is, so nothing is offered to take: {latest.Note}";
        var (commit, tree) = withheld != null ? (null, null) : current ? (latest!.Commit, latest.Tree) : (result.Commit, result.Tree);
        return new LandingOffer(latest, current, withheld, [.. run.Landings.Where(l => l != latest)], commit, tree);
    }

    private static string Short(string? commit) => commit is { Length: > 0 } ? commit[..Math.Min(10, commit.Length)] : "no commit LlamaTree could read";

    /// <summary>
    /// Whether a review of what the latest go at landing combined can be asked for, as the window's button and the
    /// lead's tool are told: the go it would be for, and why not when it can't be. Null when the latest go combined
    /// nothing (the branch hadn't moved, or there is no go): there is then no such review to speak of.
    /// </summary>
    /// <param name="sight">What is known where the run is shown and isn't in the run: with it, a combination that isn't the one offered to take now can't be given to a reviewer.</param>
    public static JsonObject? ReviewCombined(EngineeringRun run, RunSight? sight = null) => run.Landings.LastOrDefault() is { } latest && EngineeringCombined.Combination(latest)
        ? new JsonObject { ["landing"] = latest.Id, ["can"] = EngineeringCombined.WhyNot(run, sight: sight) == null, ["whyNot"] = EngineeringCombined.WhyNot(run, sight: sight)?.Why } : null;

    /// <summary>The latest go of <paramref name="offer"/> as it is carried (see <see cref="Landing"/>); null when there is none.</summary>
    public static JsonObject? Latest(LandingOffer offer) => offer.Latest is { } l ? Landing(l, offer.Current, l.Takeable && !offer.Current) : null;

    /// <summary>The goes before the latest, each as an earlier look with nothing to run.</summary>
    public static JsonArray EarlierGoes(LandingOffer offer) => new([.. offer.Earlier.Select(l => (JsonNode)Landing(l, current: false, historical: true))]);

    /// <summary>What to say of a go that offered something and isn't the one to take, though nothing went wrong with it.</summary>
    public const string LookAgain = "This was checked for your branch as it was then, and LlamaTree hasn't seen since that your branch is still there: check it against your branch again for what to take now.";

    /// <summary>Whether the run is waiting for the person: a question nobody has answered, or something only they can settle.</summary>
    public static bool NeedsPerson(EngineeringRun run) =>
        run.Phase != RunPhase.Cancelled &&
        // A review without its required guard that found nothing can be accepted, and nothing waits for that: the run is over, and its result says what it is.
        (run.Questions.Any(q => q.Status == EngineeringQuestion.Open) || (RunBudget.Stopped(run) != null && !RunStatus.Over(EngineeringScheduler.Status(run))) || run.Tasks.Any(t => (CanAccept(run, t) && !ProviderChoice.Unguarded(run, t)) || Again(run, t) != null));

    private static string Worker(EngineeringRun run, EngineeringTask t) =>
        run.Attempt(t.CurrentAttemptId) is not { } a ? ""
        : a.WorkerId == EngineeringScheduler.Host ? "LlamaTree"
        : (run.Role(a.RoleId ?? "")?.Title ?? a.RoleId ?? "") + (a.Launch is { Unguarded: true } ? " (required guard missing)" : a.Guard != null ? " (can't change files)" : "")
          + (a.Launch?.FallbackTo is { } to ? $" ({to} in place of {a.Launch.FallbackFrom})" : "");

    /// <summary>
    /// What the goes at the run's tasks were started with, where there is something to say of it: every review (what
    /// its role required, what was asked of its session and what the launch gave), and any go given to another AI than
    /// its role's own, or started without what its role requires. The same for the window, the lead and the record.
    /// </summary>
    public static JsonArray Launches(EngineeringRun run) => new([.. run.Attempts.Where(a => a.Launch is { } l && (l.Required == RoleNeed.ReadOnly || l.Missing || l.FallbackTo != null)).Select(a =>
    {
        var json = a.Launch!.ToJson();
        var t = run.TaskOf(a.TaskId);
        (json["attempt"], json["task"], json["title"], json["kind"], json["role"], json["current"], json["folderComparedAfterwards"]) =
            (a.AttemptId, a.TaskId, t?.Title, t?.Kind, run.Role(a.RoleId ?? "")?.Title ?? a.RoleId, t?.CurrentAttemptId == a.AttemptId, a.FolderUnchanged);
        json["text"] = LaunchText(run, a);
        return (JsonNode)json;
    })]);

    /// <summary>One go's launch in a sentence or two, for the Run panel and the record's text.</summary>
    public static string LaunchText(EngineeringRun run, EngineeringAttempt a)
    {
        var l = a.Launch!;
        var said = $"\"{run.TaskOf(a.TaskId)?.Title}\" ({run.Role(a.RoleId ?? "")?.Title ?? a.RoleId}): required {RoleNeed.Words(l.Required)}; started with {l.Provider}"
            + (l.Required != RoleNeed.ReadOnly ? "." : l.Unguarded ? ". REQUIRED GUARD MISSING." : $", asked `{l.Asked}`, which gives: {l.Given}.");
        if (l.FallbackText is { } fallback) said += " Fallback: " + fallback;
        if (l.MissingText is { } missing) said += " " + missing + (l.Required == RoleNeed.ReadOnly ? (a.FolderUnchanged ? " Its folder was compared with what it was given afterwards and found the same (run and compared afterwards, not held to reading)." : " Its folder is compared with what it was given when it hands in (run and compared afterwards, not held to reading).") : "");
        return said;
    }

    /// <summary>The run for the window: all of it, with what the person can do about each task.</summary>
    /// <param name="sight">What is known of the run where it is shown and isn't in the run itself. Null: nothing.</param>
    public static JsonObject Page(EngineeringRun run, RunSight? sight = null)
    {
        var status = EngineeringScheduler.Status(run);
        var offer = Offer(run, sight);
        var at = Concurrency(run);
        var page = new JsonObject
        {
            ["runId"] = run.RunId, ["lead"] = run.LeadSessionId, ["status"] = RunStatus.Shown(status, ResultDecision.Of(run).Label), ["place"] = Place(run), ["over"] = RunStatus.Over(status), ["paused"] = run.Phase == RunPhase.Paused,
            ["demo"] = run.Demo, ["needsYou"] = NeedsPerson(run), ["goal"] = run.Goal, ["version"] = run.Version, ["repo"] = run.RepoIdentity, ["base"] = run.BaseCommit, ["startedAt"] = run.StartedAt?.ToString("o"),
            ["roles"] = new JsonArray([.. run.Roles.Select(r => (JsonNode)new JsonObject { ["id"] = r.Id, ["title"] = r.Title, ["command"] = r.Command, ["writes"] = r.Writes, ["reviews"] = r.Reviews, ["max"] = r.Max })]),
            ["checks"] = new JsonArray([.. run.Checks.SelectMany(c => c.Steps).Select(s => (JsonNode)Line(s))]),
            // Each check as it was set, by its own id: two rows with one command are two entries here.
            ["checkRows"] = new JsonArray([.. run.Checks.SelectMany(c => c.Steps).Select(s => (JsonNode)new JsonObject
            {
                ["id"] = s.Id, ["line"] = Line(s), ["tests"] = s.Tests, ["atLeast"] = s.Tests ? Math.Max(1, s.MinTests) : null, ["report"] = s.Report, ["reportAt"] = s.ReportPath, ["reportFiles"] = s.ReportFiles,
                ["namePattern"] = s.NamePattern, ["countPattern"] = s.CountPattern, ["minutes"] = Math.Round(s.TimeoutSeconds / 60.0, 1), ["judged"] = Judged(s),
            })]),
            // The limits as they were chosen, and what they come to: how many may write, how many of the run's sessions may have a task at once, and the lower of the two.
            ["concurrency"] = new JsonObject { ["writerPool"] = at.WriterPool, ["atOnce"] = at.AtOnce, ["effective"] = at.Effective, ["writersNow"] = Mode(run)["writersNow"]!.GetValue<int>(), ["reserve"] = Mode(run)["reserve"]!.GetValue<int>() },
            ["budget"] = RunBudget.Json(run),
            // The mode the run was started in, how many writers may work now under it, and why: said again each time it changes.
            ["mode"] = Mode(run), ["launches"] = Launches(run),
            ["taskMinutes"] = run.Limits.TaskMinutes,
            ["constraints"] = new JsonArray([.. run.Constraints.Select(c => (JsonNode)c)]),
            ["sessions"] = new JsonArray([.. run.Workers.Where(w => w.SessionId != null).Select(w => (JsonNode)new JsonObject { ["session"] = w.SessionId, ["role"] = run.Role(w.RoleId)?.Title ?? w.RoleId, ["busy"] = run.ActiveOf(w.Id) != null })]),
            ["tasks"] = new JsonArray([.. run.Tasks.Select(t =>
            {
                var a = run.Attempt(t.CurrentAttemptId);
                return (JsonNode)new JsonObject
                {
                    ["id"] = t.Id, ["kind"] = t.Kind, ["title"] = t.Title, ["status"] = t.Status, ["note"] = t.Note, ["exception"] = t.Exception, ["who"] = Worker(run, t),
                    ["session"] = a == null ? null : run.SessionOf(a), ["summary"] = a?.Summary, ["verdict"] = a?.Verdict, ["commit"] = t.OutputCommit,
                    ["again"] = Again(run, t), ["canAccept"] = CanAccept(run, t),
                    // Started without the guard its role requires (a review), or by another AI than its role's own: said on the task itself.
                    ["guardMissing"] = LaunchRecord.UncountedGo(t, a), ["guardMissingText"] = LaunchRecord.UncountedGo(t, a) ? LaunchRecord.UncountedText(a!.Launch) : a?.Launch?.MissingText, ["fallback"] = a?.Launch?.FallbackText,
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
                // Every time a file was broken on purpose for this go, each with its own output.
                ["probes"] = Probes(EngineeringLogs.Probes(e)),
                // What the work changed of its own tests, as far as its diff shows: to be looked at, and not by itself why a go isn't a pass.
                ["flags"] = EngineeringBehaviour.Flags(e),
            })]),
            // The examples you gave, as they are kept, and what they show of the result. Null for a run that keeps none.
            ["acceptance"] = EngineeringBehaviour.Json(run),
            // What LlamaTree found when it looked for the tasks a failure comes from, each time the result's checks failed. A diagnosis, never a result.
            ["diagnoses"] = EngineeringIsolation.Json(run),
            // Every log the run has, by the reference it is read with: nothing else of the run's can be read as one.
            ["logs"] = new JsonArray([.. EngineeringLogs.Of(run).Select(l => (JsonNode)new JsonObject { ["ref"] = l.Ref, ["kind"] = l.Kind, ["what"] = l.What })]),
            ["preflight"] = new JsonArray([.. Preflight(run).Select(p => (JsonNode)new JsonObject { ["text"] = p.Text, ["tone"] = p.Tone, ["checks"] = p.Checks, ["output"] = p.LogRef })]),
            ["candidate"] = run.CandidateTask()?.OutputCommit,
            ["decision"] = ResultDecision.Of(run).ToJson(),
            ["take"] = Result(run) is { } result && offer != null ? new JsonObject
            {
                // Null with "withheld" saying why: nothing is offered then, and what was shown before is not left standing.
                // The one command there is (LandingOffer.Commit): the result's own before any check against the branch, what the latest check came to after.
                ["applicationKey"] = offer.Command != null && EngineeringApplications.Configured(run) ? EngineeringApplications.TakeKey(run, offer.Latest) : null,
                ["command"] = offer.Command, ["confirm"] = offer.Confirm, ["withheld"] = offer.Withheld, ["combined"] = offer.Combined,
                ["tree"] = result.Tree, ["takes"] = offer.Commit, ["takesTree"] = offer.Tree, ["accepted"] = new JsonArray([.. result.Accepted.Select(a => (JsonNode)a)]),
                ["landing"] = Latest(offer), ["earlier"] = EarlierGoes(offer),
                // "Review combined result": whether it can be asked for now, and why not when it can't. Null when what would land isn't a combination.
                ["reviewCombined"] = ReviewCombined(run, sight),
            } : null,
            ["canFix"] = run.Phase != RunPhase.Cancelled && EngineeringScheduler.Unsettled(run) != null,
            ["fixRound"] = run.FixRound, ["fixRounds"] = run.Limits.FixRounds, ["diagnosticGoes"] = run.Limits.DiagnosticGoes,
            ["planChanges"] = Math.Max(0, run.PlanRevision - 1), ["planChangesAllowed"] = run.Limits.Replans, ["workersChoose"] = !run.AutoAssign,
            // What one task's owner asked another's, each with what became of it: the tasks by their names in the run, and no id of a go at one.
            ["requests"] = Requests(run.Decisions.Select(TaskDecisions.View)), ["independentReview"] = run.Limits.IndependentReview,
            ["summary"] = Summary(run, DateTime.UtcNow),
            // Everything that stands between the result and its being verified and offered, each with why and the one thing to do about it.
            ["blocks"] = RepositoryProfiles.Blocks(run, sight),
        };
        WorkflowDisplay.Add(page, run);
        if (sight?.Held is not { } held) return page;
        // Held: it is shown as it was kept, which LlamaTree couldn't bring up to date, so nothing about it is offered
        // to be decided or taken. What it holds stays to be read.
        page["quarantined"] = held;
        (page["needsYou"], page["canFix"], page["take"]) = (false, false, null);
        foreach (var t in page["tasks"]!.AsArray()) (t!["again"], t["canAccept"]) = (null, false);
        return page;
    }

    /// <summary>
    /// Requests between tasks as they are shown, in the window, to the lead and to the two workers one is between:
    /// who asked whom by the tasks' names in the run, the question, where it stands (<see cref="RequestText"/>) and
    /// what was decided. Made from <see cref="PeerDecision"/> alone, which names no go at a task and no hand-off.
    /// </summary>
    public static JsonArray Requests(IEnumerable<PeerDecision> requests) => new([.. requests.Select(r => (JsonNode)new JsonObject
    {
        ["requestId"] = r.RequestId, ["from"] = r.From, ["to"] = r.To, ["kind"] = r.Kind, ["state"] = r.State, ["stateText"] = RequestText(r),
        ["question"] = r.Question, ["decision"] = r.Decision, ["passedTo"] = r.EscalatedTo, ["note"] = r.Note,
    })]);

    /// <summary>Where a request between tasks stands, in words.</summary>
    public static string RequestText(PeerDecision r) => r.State switch
    {
        DecisionState.Open => "waiting for an answer",
        DecisionState.Resolved => "answered",
        DecisionState.Withdrawn => "withdrawn",
        DecisionState.Stale => "answered too late, and the answer not taken",
        DecisionState.Escalated => r.EscalatedTo == DecisionTarget.Lead ? "passed to the lead" : "passed to you",
        _ => r.State,
    };

    /// <summary>
    /// A run in numbers, for comparing one run with another (or with one agent doing the same task alone, from the same
    /// commit with the same checks): how long it took, how much of that was agents at work, how often something was
    /// done twice, and how often the person had to step in; and what the sessions used in tokens, as far as their
    /// agents write it down. A session that isn't counted is said to be missing, not left out without a word; and what
    /// it cost isn't worked out, since that depends on each person's plan.
    /// </summary>
    public static JsonObject Summary(EngineeringRun run, DateTime now)
    {
        var m = RunTimings.Of(run, now);
        var workers = run.Attempts.Where(a => a.WorkerId != EngineeringScheduler.Host).ToList();
        static double Minutes(TimeSpan t) => Math.Round(t.TotalMinutes, 1);
        // A go that was picked up with no session noted for it (a worker that claimed its task itself) was worked in its worker's session: one for each such worker.
        var unnoted = workers.Where(a => a.SessionId == null && a.StartedAt != null).Select(a => a.WorkerId).Distinct().Count(w => !workers.Any(a => a.WorkerId == w && a.SessionId != null));
        var report = UsageLedger.Report(run.Ledger, [.. m.Sessions.Select(c => c.Session)]);
        return new JsonObject
        {
            ["minutes"] = m.Elapsed is { } took ? Minutes(took) : null,
            // Time at work added up over everyone, less what was spent waiting for the person: more than the minutes above when work went on side by side.
            ["workerMinutes"] = Minutes(m.Active),
            ["tasks"] = run.Tasks.Count(t => t.Kind == TaskKind.Implementation),
            ["tasksDone"] = run.Tasks.Count(t => t.Kind == TaskKind.Implementation && t.Status == WorkStatus.Accepted),
            // Sessions and goes are two numbers: a session kept from one task to the next is one session with two goes.
            ["sessions"] = m.Sessions.Count + unnoted,
            ["attempts"] = m.Attempts,
            ["givenOutAgain"] = m.Retries,
            ["interrupted"] = workers.Count(a => a.Status == AttemptStatus.Interrupted),
            ["failed"] = workers.Count(a => a.Status == AttemptStatus.Failed),
            ["questions"] = run.Questions.Count,
            ["yourDecisions"] = run.Interventions,
            ["mendings"] = run.FixRound,
            ["planChanges"] = Math.Max(0, run.PlanRevision - 1),
            ["waits"] = new JsonObject
            {
                // Each in minutes, added up; "unknown" where the run didn't keep it, which is never shown as none.
                ["queued"] = Minutes(m.Queue), ["queuedUnknownFor"] = m.QueueUnknown,
                ["forYourAnswers"] = Minutes(m.WaitingForPerson),
                ["forYourDecision"] = m.WaitingForDecision is { } deciding ? Minutes(deciding) : Unknown,
                ["forSomethingShared"] = m.WaitingForResource is { } shared ? Minutes(shared) : m.Checks.Count == 0 ? 0.0 : Unknown,
            },
            // The goes a result rests on (the candidate's, and what would land), then every go with what it was for.
            ["checkRuns"] = m.Checks.Count(c => c.Purpose is CheckPurpose.Candidate or CheckPurpose.Landing or CheckPurpose.Unknown),
            ["checkRunsPassed"] = run.Evidence.Count(e => e.Outcome == CheckOutcome.Passed),
            ["checkGoes"] = m.Checks.Count,
            ["checks"] = new JsonObject([.. CheckPurpose.All.Append(CheckPurpose.Unknown).Select(p => KeyValuePair.Create(p, (JsonNode?)m.ChecksFor(p))),
                KeyValuePair.Create("minutes", (JsonNode?)Minutes(m.CheckCompute)), KeyValuePair.Create("untimed", (JsonNode?)m.ChecksUntimed)]),
            ["tokens"] = Tokens(run, report),
            ["usage"] = report.Words(),
            ["cannotTell"] = new JsonArray([.. m.CannotTell.Select(c => (JsonNode)c)]),
        };
    }

    /// <summary>What a number of the run's is given as when the run didn't keep what it takes to know it.</summary>
    public const string Unknown = "unknown";

    /// <summary>
    /// What the run used in tokens, as counted (<see cref="UsageLedger.Report"/>): the totals, how many sessions they
    /// are of and how many aren't counted, what is only an estimate, and each session with what it used (nothing
    /// given for one whose agent doesn't say). Null when no session is counted: not known, which is not nothing.
    /// </summary>
    private static JsonObject? Tokens(EngineeringRun run, UsageReport report)
    {
        if (report.Actual is not { } used) return null;
        return new JsonObject
        {
            ["sent"] = used.Sent, ["cached"] = used.Cached, ["written"] = used.Written, ["total"] = used.Total, ["sessions"] = report.Counted, ["notCounted"] = report.Missing.Count,
            ["estimatedMore"] = report.Estimated?.Total, ["estimatedSessions"] = report.EstimatedSessions, ["conversationsBegunAgain"] = report.Resets,
            ["bySession"] = new JsonArray([.. run.Ledger.Select(u => (JsonNode)new JsonObject
            {
                ["role"] = u.Role, ["agent"] = u.Agent, ["lead"] = u.Lead, ["counted"] = u.Used != null, ["sent"] = u.Used?.Sent, ["cached"] = u.Used?.Cached, ["written"] = u.Used?.Written,
                ["conversations"] = u.Conversations, ["estimatedMore"] = u.Suspected?.Total,
            })]),
        };
    }

    /// <summary>The lead's Run panel: where the run stands, then each task with who has it and what came of it, then what the checks came to.</summary>
    /// <param name="sight">As for <see cref="Page"/>.</param>
    public static JsonObject Panel(EngineeringRun run, RunSight? sight = null)
    {
        var status = EngineeringScheduler.Status(run);
        var place = Place(run);
        var held = sight?.Held;
        var needs = held == null && NeedsPerson(run);
        var details = new StringBuilder((run.Demo != null ? "**A demonstration**\n\n" + run.Demo + "\n\n" : "") + (held != null ? "**This run is held**\n\n" + Clip(held, 1500) + "\n\n" : "") + "**The goal**\n\n" + Clip(run.Goal, 3000));
        details.Append("\n\n**Who takes part**\n\n" + string.Join("\n", run.Roles.Select(r => $"- {r.Title} ({r.Command}){(r.Max > 1 ? $", up to {r.Max} at once" : "")}: {(r.Reviews ? "reviews, changes no files" : "writes, in a worktree of its own")}")));
        var at = Concurrency(run);
        details.Append($"\n\n**How many work at once**\n\n- Writer pool: {at.WriterPool}.\n- At once in this run: {at.AtOnce} session{(at.AtOnce == 1 ? "" : "s")} with a task, so {at.Effective} writer{(at.Effective == 1 ? "" : "s")} at once.\n- {Mode(run)["reason"]}{(Mode(run)["reserve"]!.GetValue<int>() is > 0 and var reserve ? $"\n- Held back for the reviews: {reserve} of the sessions this profile's runs share." : "")}\n- A task may take {run.Limits.TaskMinutes} minutes.");
        if (RunBudget.Text(run) is { } budget) details.Append("\n\n**Budget**\n\n" + Clip(budget, 3000));
        if (Launches(run) is { Count: > 0 } launches) details.Append("\n\n**What each session was started with**\n\n" + string.Join("\n", launches.Select(l => "- " + Clip(l!["text"]!.GetValue<string>(), 1200))));
        if (run.Constraints.Count > 0) details.Append("\n\n**Constraints**\n\n" + string.Join("\n", run.Constraints.Select(c => "- " + Clip(c, MaxConstraint + 1))));
        details.Append("\n\n**The checks LlamaTree runs**\n\n" + (run.Checks.Sum(c => c.Steps.Count) == 0 ? "None." : string.Join("\n", run.Checks.SelectMany(c => c.Steps).Select(s => $"- `{Line(s)}`: {Judged(s)}")))
            + (run.Checks.SelectMany(c => c.Resources).ToList() is { Count: > 0 } shared ? $"\n\nA go at them waits its turn for: {string.Join(", ", shared)}." : ""));
        if (run.Preflight != null)
            details.Append("\n\n**The checks, tried before the work came in**\n\n" + string.Join("\n", Preflight(run).Select(p => $"- {(p.Tone == "danger" ? "**Look at this.** " : "")}{Clip(p.Text, 600)}")));
        foreach (var q in run.Questions.Where(q => q.Status == EngineeringQuestion.Open))
            details.Append($"\n\n**Asked of you** ({run.TaskOf(run.Attempt(q.AttemptId)?.TaskId)?.Title})\n\n{Clip(q.Text, 2000)}");
        if (run.Decisions.Count > 0)
            details.Append("\n\n**Asked between tasks**\n\n" + string.Join("\n", run.Decisions.Select(TaskDecisions.View).Select(r =>
                $"- \"{r.From}\" asked \"{r.To}\" ({RequestText(r)}): {Clip(r.Question, 600)}{(r.Decision != null ? " Decided: " + Clip(r.Decision, 600) : "")}{(r.Note != null ? " " + Clip(r.Note, 300) : "")}")));
        if (EngineeringBehaviour.Text(run) is { Length: > 0 } kept) details.Append("\n\n**The examples you gave**\n\n" + Clip(kept, 8000));
        if (run.Diagnoses.Count > 0)
            details.Append("\n\n**Where a failure comes from**\n\n" + string.Join("\n", run.Diagnoses.Select(d => "- " + Clip(EngineeringIsolation.Line(run, d), 1500)))
                + "\n\nA diagnosis, not a result: only the checks and the reviews of the mended result say whether it passes.");
        var decision = ResultDecision.Of(run);
        if (Result(run) is { } result && Offer(run, sight) is { } offer)
            // What the result was shown to be: the one decision, with each fact for itself and what keeps it short of verified.
            details.Append($"\n\n**The result**\n\n{decision.Text}.\n\n- Checks: {decision.ChecksText}.\n- Reviews: {decision.ReviewsText}."
                + string.Concat(decision.Review.Select(r => $"\n- {r.Role}: {ResultDecision.ReviewText(r.State)}{(r.Reason != null ? ", because: " + Clip(r.Reason, 300) : "")}."))
                + string.Concat(decision.Notes.Select(n => "\n- " + Clip(n, 500)))
                + $"\n\nCommit `{result.Commit}`, kept in this repository and on no branch of yours."
                // One command or none: while nothing is offered, none is left standing from before.
                + (offer.Withheld != null ? $"\n\n**Nothing is offered to take now.** {Clip(offer.Withheld, 1500)}"
                    : offer.Combined ? $" To take what was checked for your branch as it is now (the result combined with it, below): `{offer.Command}`. {offer.Confirm}"
                    : $" To take it, on the branch the run started from: `{offer.Command}`."
                    + " " + Taken(result.Commit) + " If Git refuses, the branch has moved since the run began, and what a merge would make was never checked."
                    + (result.Tree != null ? $" Afterwards `git rev-parse HEAD^{{tree}}` prints `{result.Tree}`, the files the checks ran on." : ""))
                + (offer.Latest is { Stands: not EngineeringLanding.Pending } landing ? $"\n\n**Against your branch as it was at {landing.Tip[..Math.Min(10, landing.Tip.Length)]}**\n\n{Clip(landing.Note, 1500)}"
                    + (LandingReviews(landing) is { } reviews ? $"\n\nReviews of what would land: {reviews}." : "")
                    + (landing.Behaviour != null ? $"\n\nThe examples you gave, on what would land: {EngineeringBehaviour.StateText(landing.Behaviour)}. {Clip(landing.BehaviourWhy, 600)}" : "")
                    + (landing.Compared.Count > 0 ? "\n\n" + string.Join("\n", landing.Compared.Select(c => "- " + Clip(c, 400))) : "")
                    : "")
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
                WorkStatus.Accepted when TaskKind.Reads(t.Kind) && a?.Verdict == EngineeringScheduler.Findings => ("Found something", "warning"),
                // Nothing found, by a session without the guard its role requires: never shown as done.
                WorkStatus.Accepted when TaskKind.Reads(t.Kind) && a?.Launch is { Unguarded: true } => ("Required guard missing", "warning"),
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
            var kind = t.Kind switch { TaskKind.Integration => "Combine", TaskKind.Verification => "Checks", TaskKind.Review => "Review", TaskKind.CombinedReview => "Review of what would land", TaskKind.Fix => "Mend", _ => "Task" };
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
                ["details"] = e.Reasons is { Count: > 0 } || e.Steps is { Count: > 0 } || EngineeringLogs.Probes(e).Count > 0 || e.Flags is { Count: > 0 }
                    ? Clip($"Tree `{e.TreeId}`\n\n" + string.Join("\n", (e.Reasons ?? []).Select(r => "- " + r))
                        + (e.Steps is { Count: > 0 } ? "\n\n**Each step**\n\n" + string.Join("\n", e.Steps.Select(s => "- " + StepText(s))) : "")
                        // Each try for itself: which file, what the checks came to, which steps noticed.
                        + (EngineeringLogs.Probes(e) is { Count: > 0 } tries ? "\n\n**With a file broken on purpose**\n\n" + string.Join("\n", tries.Select(p => "- " + EngineeringLogs.ProbeText(p, tries.Count))) : "")
                        + (e.Flags is { Count: > 0 } flags ? "\n\n**Flagged in the work's own tests, to look at**\n\n" + string.Join("\n", flags.Select(f => "- " + EngineeringBehaviour.FlagText(f))) : ""), PanelSpec.MaxDetails)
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
                : decision.Label == ResultLabel.ChecksPassed ? new JsonObject { ["text"] = decision.Checks == CheckFact.None ? "No checks agreed" : "Checks passed", ["tone"] = "info" }
                : decision.Label == ResultLabel.Accepted ? new JsonObject { ["text"] = "Accepted as it is", ["tone"] = "warning" }
                : working > 0 ? new JsonObject { ["text"] = $"{working} working", ["tone"] = "info" } : null,
            ["items"] = items,
        };
    }

    // ---------------------------------------------------------------- what the person chose for a new run

    /// <summary>A check's command as it was written.</summary>
    public static string Line(CheckStep s) => Line(s.Executable, s.Arguments);

    /// <summary>The same line from a command's parts, wherever they are kept: a record keeps them so, and its copy to share writes the line again from them (<see cref="RecordRedaction"/>).</summary>
    public static string Line(string executable, IEnumerable<string> arguments) => string.Join(' ', new[] { executable }.Concat(arguments).Select(p => p.Length == 0 || p.Any(char.IsWhiteSpace) ? $"\"{p}\"" : p));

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
    /// A pass that claims this LlamaTree's rules and lacks what those rules keep with every result is read the same
    /// way, whatever its number: one whose steps don't each say they ran, ended with 0 and passed (a build's as much
    /// as the tests': <see cref="CheckPolicy.SaysEachStep"/>), or that doesn't say which run made it and what for.
    /// Such a result can't come in now (<see cref="EngineeringScheduler"/> refuses it); it can be in a file kept on disk.
    /// </summary>
    public static bool Earlier(EngineeringRun run, EngineeringEvidence e) =>
        e.Outcome == CheckOutcome.Passed && run.Checks.FirstOrDefault(c => c.Id == e.ProfileId) is { } profile
        && ((e.Steps == null || e.PolicyVersion < CheckPolicy.Version) && profile.Steps.Any(s => s.Tests)
            // With no list of steps at all, a set of plain commands is no better known than a set of tests, where the run has tests to be verified by.
            || e.Steps == null && profile.Steps.Count > 0 && run.Checks.Any(c => c.Steps.Any(s => s.Tests))
            || e.PolicyVersion >= CheckPolicy.Version && profile.Steps.Count > 0 && (!CheckPolicy.SaysEachStep(profile, e) || e.RunId == null || e.Purpose is null or CheckPurpose.Unknown));

    public const string EarlierNote = "Passed by the rules of an earlier LlamaTree, which asked less of a pass or kept less of what each step did: whether tests were seen to run with none of them failing, held against the starting commit, and seen to read the copy isn't known.";

    /// <summary>How a step is judged, in a sentence for the person: shown before they start a run, and in its record.</summary>
    public static string Judged(CheckStep s) => !s.Tests
        ? "Command: passes when it ends well (exit code 0). It isn't taken to have run any tests."
        : $"Required tests: must end well and be seen to run at least {Math.Max(1, s.MinTests)} test{(Math.Max(1, s.MinTests) == 1 ? "" : "s")}, "
            + (s.Report != null ? $"each known by name from the {(s.Report == TestReports.Trx ? "TRX" : "JUnit")} report it writes at {s.ReportPath} (it must write it in that go{(s.ReportFiles is { } files ? $", {files} file{(files == 1 ? "" : "s")} of it, no fewer and no more" : "")})"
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
    /// <param name="files">How many report files the step writes each go, when the person says (its shards); 0: not said. Only for a step known from a report.</param>
    public static CheckStep Typed(string line, int timeoutSeconds, string kind, string counted, string value, int min, int files = 0)
    {
        var step = Step(line, timeoutSeconds);
        var shown = line.Trim();
        // What was set for knowing its tests, in words: said back when it doesn't fit what the check is, and never left out without a word.
        var set = string.Join(", ", new[]
        {
            counted switch
            {
                TestReports.Trx => "a TRX report at " + (value.Length > 0 ? value : "a place not given"), TestReports.JUnit => "a JUnit report at " + (value.Length > 0 ? value : "a place not given"),
                ByNames => "a pattern for the names it prints", ByCount => "a pattern for a number it prints",
                "" => value.Length > 0 ? $"\"{value}\"" : null, _ => $"\"{counted}\"",
            },
            min != 1 ? $"at least {min} tests" : null,
            files != 0 ? $"{files} report files each go" : null,
        }.Where(p => p != null));
        if (kind == "command")
        {
            if (set.Length > 0)
                throw new SettingsConflict($"\"{shown}\" is set as a Command, and also says how its tests are known ({set}). A Command isn't taken to run tests, so that would be left out: make it Required tests to keep it, or clear it.");
            (step.Tests, step.CountPattern) = (false, null);
            return step;
        }
        if (kind is not ("tests" or "")) throw new ArgumentException($"\"{kind}\" isn't a kind of check: \"{shown}\" is a Command or Required tests.");
        if (kind != "tests")
        {
            if (set.Length > 0)
                throw new SettingsConflict($"Say what \"{shown}\" is: it has {set} set for it, and isn't said to be Required tests. Make it Required tests to keep that, or a Command and clear it.");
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
        // Not made into a number that could be meant: the person is shown what they wrote.
        if (min is < 1 or > MaxMinTests) throw new ArgumentException($"The fewest tests \"{shown}\" must be seen to run is between 1 and 1,000,000, and this says {(min == int.MaxValue ? "something that isn't a whole number in that range" : min.ToString(System.Globalization.CultureInfo.InvariantCulture))}.");
        if (counted is not ("" or ByCount or ByNames or TestReports.Trx or TestReports.JUnit))
            throw new ArgumentException($"\"{counted}\" isn't a way LlamaTree knows a check's tests by: for \"{shown}\", choose a TRX or JUnit report it writes, the names it prints, or a number it prints.");
        if (counted.Length == 0 && value.Length > 0)
            throw new SettingsConflict($"\"{shown}\" has \"{value}\" set for it and doesn't say which that is: where a TRX or JUnit report is written, or a pattern for what it prints. Choose one, or clear it.");
        if (files != 0 && counted is not (TestReports.Trx or TestReports.JUnit))
            throw new SettingsConflict($"\"{shown}\" says how many report files it writes each go, and isn't known from a report: choose the TRX or JUnit report it writes, or clear the number.");
        (step.Tests, step.MinTests) = (true, min);
        switch (counted)
        {
            case ByCount: step.CountPattern = Pattern(value, shown); break;
            case ByNames: (step.NamePattern, step.CountPattern) = (Pattern(value, shown), null); break;
            case TestReports.Trx or TestReports.JUnit:
                if (TestReports.PathProblem(value) is { } bad) throw new ArgumentException($"\"{shown}\": {bad}");
                if (files is < 0 or > TestReports.MaxFiles) throw new ArgumentException($"The number of report files \"{shown}\" writes each go is between 1 and {TestReports.MaxFiles}, and this says {(files == int.MaxValue || files < 0 ? "something that isn't a whole number in that range" : files.ToString(System.Globalization.CultureInfo.InvariantCulture))}.");
                (step.Report, step.ReportPath, step.CountPattern, step.ReportFiles) = (counted, value.Replace('\\', '/'), null, files > 0 ? files : null);
                break;
            default:
                if (step.CountPattern == null)
                    throw new ArgumentException($"\"{shown}\" is to run tests, and LlamaTree can't read from it how many ran. Say how they are known: a report file it writes (TRX or JUnit), or a pattern for what it prints.");
                break;
        }
        return step;
    }

    /// <summary>The checks as the window sent them: each with what the person set for it (<c>checkSteps</c>), or else a command a line (<c>checks</c>).</summary>
    private static IEnumerable<(string? Id, string Line, string Kind, string Counted, string Value, int Min, int Files)> Sent(JsonElement msg)
    {
        static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        if (msg.ValueKind == JsonValueKind.Object && msg.TryGetProperty("checkSteps", out var steps) && steps.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in steps.EnumerateArray().Take(MaxChecks + 1))
                if (Text(s, "line") is { Length: > 0 } line)
                    yield return (s.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null, line, Text(s, "kind"), Text(s, "counted"), Text(s, "value"),
                        // A number that isn't a whole one in range is passed on as one that will be refused, not read as "one".
                        !s.TryGetProperty("min", out var m) || m.ValueKind == JsonValueKind.Null ? 1 : m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var n) ? n : m.ValueKind == JsonValueKind.Number && m.GetDouble() > 0 ? int.MaxValue : 0,
                        // How many report files it writes each go ("files"), when the row says: not said is 0, and what isn't a whole number is passed on to be refused.
                        !s.TryGetProperty("files", out var f) || f.ValueKind == JsonValueKind.Null ? 0 : f.ValueKind == JsonValueKind.Number && f.TryGetInt32(out var count) && count != 0 ? count : int.MaxValue);
            yield break;
        }
        foreach (var line in Text(msg, "checks").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) yield return (null, line, "", "", "", 1, 0);
    }

    /// <summary>The most a check can be asked to run at the least.</summary>
    public const int MaxMinTests = 1_000_000;

    /// <summary>A check's settings that don't fit together: it is said, for the person to put right, rather than part of it being left out.</summary>
    internal sealed class SettingsConflict(string message) : ArgumentException(message);

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,39}$")]
    private static partial System.Text.RegularExpressions.Regex RowId();

    /// <summary>
    /// The id a check row is known by: the window's own for it when it sent one, which is how the row's settings stay
    /// with the row whatever its command says and wherever it stands; else one made here. Never the same as another
    /// row's (<paramref name="taken"/>). Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    private static string IdOf(string? sent, string line, HashSet<string> taken)
    {
        if (sent == null)
        {
            string made;
            do made = "c" + Guid.NewGuid().ToString("N")[..8]; while (!taken.Add(made));
            return made;
        }
        if (!RowId().IsMatch(sent)) throw new ArgumentException($"\"{Clip(sent, 60)}\" isn't an id a check can have (\"{line}\"): LlamaTree's window gives each row its own.");
        if (!taken.Add(sent)) throw new ArgumentException($"Two checks were sent under one id (\"{sent}\"): each row is a check of its own, with an id of its own, so neither was taken for the other.");
        return sent;
    }

    /// <summary>
    /// The arguments LlamaTree suggests adding to a check's command so that its tests are known by name, from a TRX
    /// or JUnit report, rather than by number: what would be added, the command as it would then read, and where the
    /// report would be. A preview only: nothing is changed unless the person takes it. The person's own arguments are
    /// all kept, in their order; what is added goes after them, and before a bare <c>--</c> (what follows that is
    /// passed on to something else). An argument of theirs that already does the job is used and not doubled. Null
    /// for a command LlamaTree knows no report arguments for, and where a report couldn't be looked for (a folder
    /// outside the copy).
    /// </summary>
    public static JsonObject? Suggest(CheckStep step)
    {
        var program = Path.GetFileNameWithoutExtension(step.Executable).ToLowerInvariant();
        var args = step.Arguments;
        var end = args.IndexOf("--") is >= 0 and var dashes ? dashes : args.Count;
        var own = args.Take(end).ToList();
        // "--name value", "--name=value" and "--name:value", each time the name is given; a name may be the slash form ("/logger:trx").
        IEnumerable<string> Values(params string[] names)
        {
            for (var i = 0; i < own.Count; i++)
                foreach (var name in names)
                    if (own[i].Equals(name, StringComparison.OrdinalIgnoreCase)) { if (i + 1 < own.Count) yield return own[i + 1]; }
                    else if (own[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase) || own[i].StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) yield return own[i][(name.Length + 1)..];
        }
        var add = new List<string>();
        string report, path;
        if (program == "dotnet" && own.Count > 0 && own[0].Equals("test", StringComparison.OrdinalIgnoreCase))
        {
            // However it is written: dotnet test takes the VSTest spellings too. Not -r, which is the runtime to test
            // for in today's SDKs and was the results folder only in older ones: a report is never looked for in a
            // folder named after a runtime.
            var logger = Values("--logger", "-l", "/logger", "/l").FirstOrDefault(v => v.Split(';')[0].Trim().Equals("trx", StringComparison.OrdinalIgnoreCase));
            var folder = Values("--results-directory", "/ResultsDirectory").LastOrDefault();
            // Each project writes a file of its own name there, so a solution's reports are all read; a name the person fixed is theirs.
            var file = logger?.Split(';').Skip(1).Select(o => o.Trim()).FirstOrDefault(o => o.StartsWith("LogFileName=", StringComparison.OrdinalIgnoreCase))?["LogFileName=".Length..] is { Length: > 0 } named ? named : "*.trx";
            if (logger == null) add.AddRange(["--logger", "trx"]);
            if (folder == null) add.AddRange(["--results-directory", folder = "TestResults/llamatree"]);
            (report, path) = (TestReports.Trx, folder.Replace('\\', '/').TrimEnd('/') + "/" + file);
        }
        else if (program is "pytest" or "py.test" || (new CheckStep { Executable = step.Executable, Arguments = step.Arguments }.Recognised().Tests && own.Any(a => a is "pytest" or "py.test")))
        {
            var theirs = Values("--junitxml", "--junit-xml").LastOrDefault();
            (report, path) = (TestReports.JUnit, (theirs ?? "test-results/llamatree-junit.xml").Replace('\\', '/'));
            if (theirs == null) add.Add("--junitxml=" + path);
        }
        else return null;
        if (TestReports.PathProblem(path) != null) return null;
        var kind = report == TestReports.Trx ? "TRX" : "JUnit";
        return new JsonObject
        {
            ["report"] = report, ["path"] = path, ["add"] = new JsonArray([.. add.Select(a => (JsonNode)a)]),
            ["line"] = Line(new CheckStep { Executable = step.Executable, Arguments = [.. own, .. add, .. args.Skip(end)] }),
            ["text"] = (add.Count > 0
                ? $"LlamaTree can know these tests by name rather than by number: add {string.Join(' ', add)} to the command, and it reads the {kind} report written at {path}."
                : $"This command already writes a {kind} report: LlamaTree can read it at {path} and know the tests by name rather than by number.")
                + " Nothing is changed unless you choose it; your own arguments stay as they are, in their order.",
        };
    }

    /// <summary>
    /// How each check the window is showing would be taken, before the person starts the run: whether it is a command
    /// or there to run tests, how it would be judged, whether they must say which it is (<c>needsPurpose</c>), what is
    /// wrong with it (<c>error</c>; <c>conflict</c> when what was set for it doesn't fit together), and the arguments
    /// LlamaTree suggests for knowing its tests by name (<c>suggest</c>, see <see cref="Suggest"/>). Each answer
    /// carries the <c>id</c> its row was sent with: two rows that read the same are told apart by it.
    /// </summary>
    public static JsonArray Describe(JsonElement msg)
    {
        var found = new JsonArray();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, line, kind, counted, value, min, files) in Sent(msg).Take(MaxChecks))
        {
            // Which row it is of, as the window named it: what is said here is put back on that row, not on one that reads the same.
            var one = new JsonObject { ["id"] = id, ["line"] = line, ["needsPurpose"] = false, ["conflict"] = false };
            try
            {
                var plain = Step(line, 60);
                (one["reads"], one["looksLikeTests"]) = (plain.Tests, plain.LooksLikeTests());
                // Looks like a way of running tests, can't be read, and nobody has said which it is: the person is asked.
                one["needsPurpose"] = kind.Length == 0 && !plain.Tests && plain.LooksLikeTests();
                // Offered for any check that isn't a plain command and isn't known from a report already.
                if (kind != "command" && counted is not (TestReports.Trx or TestReports.JUnit)) one["suggest"] = Suggest(plain);
                if (id != null) IdOf(id, line, taken);
                var step = Typed(line, 60, kind, counted, value, min, files);
                (one["tests"], one["text"]) = (step.Tests, Judged(step));
            }
            catch (ArgumentException ex)
            {
                (one["error"], one["conflict"]) = (ex.Message, ex is SettingsConflict);
            }
            found.Add(one);
        }
        return found;
    }

    /// <summary>
    /// What the window sent for a new run, as the run's start: the goal, one role that writes (one to three sessions of
    /// one agent) and optionally one that reviews, how many of the run's sessions may have a task at once
    /// (<c>atOnce</c>) and how long a task may take (<c>taskMinutes</c>), the constraints a line each, and the checks:
    /// each row with what was set for it and its id (<c>checkSteps</c>), or else a command a line (<c>checks</c>). <paramref name="installed"/>: the ids
    /// of the agents that can be started here. A limit that isn't sent is the run's own (one writer, two at once, 45
    /// minutes a task, 10 a check); one that is sent must be a whole number in its range, and is refused otherwise.
    /// Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    public static EngineeringStart Start(JsonElement msg, IReadOnlyCollection<string> installed)
    {
        static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        // A limit as it was sent, or the run's own when it wasn't (or was sent as nothing). One that was sent and isn't a
        // whole number in its range is refused, by the name the dialog gives it and with what was sent: it is never made
        // into the nearest number that would do, nor into the run's own, which the person didn't choose.
        static int Number(JsonElement e, string name, string called, int otherwise, int min, int max)
        {
            if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return otherwise;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && d >= min && d <= max && d == Math.Floor(d)) return (int)d;
            throw new ArgumentException($"{called} is a whole number from {min} to {max}, and this says {Clip(v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText(), 40)}.");
        }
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
            new() { Id = "developer", Title = "Developer", Command = Command(Text(msg, "writer"), "writes"), Writes = true, Max = Number(msg, "writers", "How many may write", 1, 1, MaxWriters) },
        };
        if (Text(msg, "reviewer") is { Length: > 0 } reviewer)
        {
            roles.Add(new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = Command(reviewer, "reviews"), Reviews = true });
            // A second, independent review of the same candidate: the two can't message each other until both are in.
            if (Text(msg, "reviewer2") is { Length: > 0 } second)
                roles.Add(new EngineeringRole { Id = "reviewer-2", Title = "Second reviewer", Command = Command(second, "reviews as well"), Reviews = true });
        }

        var timeout = Number(msg, "checkMinutes", "Minutes each check may take", 10, 1, 120) * 60;
        var steps = Sent(msg).Select(s => Typed(s.Line, timeout, s.Kind, s.Counted, s.Value, s.Min, s.Files)).ToList();
        // Each row is a check of its own from here on, by an id that doesn't come from what it says or where it stands:
        // the window's for the row when it sent one, so what was set for a row is what its check is held to.
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (step, sent) in steps.Zip(Sent(msg)).Where(p => p.Second.Id != null)) step.Id = IdOf(sent.Id, sent.Line, taken);
        foreach (var step in steps.Where(s => s.Id == null)) step.Id = IdOf(null, "", taken);
        if (steps.Count == 0) throw new ArgumentException("Give at least one check, such as the command that runs the tests: it's what LlamaTree verifies the result with.");
        if (steps.Count > MaxChecks) throw new ArgumentException($"A run can have up to {MaxChecks} checks.");
        var limits = new EngineeringLimits { MaxActive = Number(msg, "atOnce", "At once in this run", 2, 1, MaxAtOnce), TaskMinutes = Number(msg, "taskMinutes", "Minutes a task may take", 45, MinTaskMinutes, MaxTaskMinutes) };
        // How many writers work at once: "auto", "one" or "team". A message that doesn't say (a test's, or a window from
        // before there were modes) starts a team, which is what every run was; the dialog sends "auto" unless another is picked.
        limits.Mode = Text(msg, "mode") switch
        {
            "" => RunMode.Team,
            var chosen when chosen is RunMode.Auto or RunMode.One or RunMode.Team => chosen,
            var other => throw new ArgumentException($"A run's mode is auto, one or team, and this says {Clip(other, 40)}."),
        };
        // Off unless asked for: nothing from an author or the lead to a reviewer until the reviews are in.
        // How many goes LlamaTree may make to look for the tasks a failure comes from; 0 turns that off.
        limits.DiagnosticGoes = Number(msg, "diagnosticGoes", "Goes to look for where a failure comes from", 8, 0, 64);
        // A budget, where one is chosen: tokens as the ledger counts them, minutes by the clock. Left out or empty: none.
        limits.TokenBudget = Budget(msg, "tokenBudget", "The token budget", RunBudget.MinTokens, RunBudget.MaxTokens);
        limits.BudgetMinutes = (int?)Budget(msg, "budgetMinutes", "The time budget in minutes", RunBudget.MinMinutes, RunBudget.MaxMinutes);
        limits.IndependentReview = msg.ValueKind == JsonValueKind.Object && msg.TryGetProperty("independentReview", out var apart) && apart.ValueKind == JsonValueKind.True;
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
        return new EngineeringStart(goal, roles, [new CheckProfile { Id = "checks", Name = "Checks", Steps = steps, Resources = shared }], limits, constraints, choose, EngineeringBehaviour.Read(msg), Applications: ApplicationStart.Read(msg));
    }
}
