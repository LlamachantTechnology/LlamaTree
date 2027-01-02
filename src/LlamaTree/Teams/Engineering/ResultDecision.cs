using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering;

/// <summary>What the checks came to for a run's result, as a fact of its own.</summary>
internal static class CheckFact
{
    /// <summary>Every agreed set of checks passed on this very result, by the rules as they are now.</summary>
    public const string Passed = "passed";
    /// <summary>A check failed on it (or fails on it as it did before the run began).</summary>
    public const string Failed = "failed";
    /// <summary>Nothing can be said: no report that can be relied on, tests that can't be told to be the same ones, a go that couldn't be finished.</summary>
    public const string Inconclusive = "inconclusive";
    /// <summary>Not yet run on this result, or under way.</summary>
    public const string Pending = "pending";
    /// <summary>They passed by the rules of an earlier LlamaTree: what that pass rests on isn't known.</summary>
    public const string EarlierRules = "earlierRules";
    /// <summary>No checks were agreed for the run.</summary>
    public const string None = "none";
}

/// <summary>How much the checks that passed show about the tests they ran.</summary>
internal static class TestCoverage
{
    /// <summary>Every step that runs tests names each test it ran: one swapped for another, or gone, is noticed.</summary>
    public const string Identities = "identities";
    /// <summary>At least one step that runs tests is known by how many only: the same number can be other tests.</summary>
    public const string Counts = "counts";
    /// <summary>No step is there to run tests: commands that ended well, and nothing more.</summary>
    public const string Commands = "commands";
    /// <summary>Not known (a run kept before this was noted, or no pass to speak of).</summary>
    public const string Unknown = "unknown";
}

/// <summary>Where one review of a run's result stands.</summary>
internal static class ReviewFact
{
    public const string Pending = "pending", Clean = "clean", Findings = "findings";
    /// <summary>The reviewer found something, and the person accepted it as it is, with a reason.</summary>
    public const string Waived = "waived";
    /// <summary>It was of another commit than the result as it now is: it says nothing about this one.</summary>
    public const string Stale = "stale";
    /// <summary>For the run as a whole: nobody was asked to review.</summary>
    public const string NotRequested = "notRequested";
    /// <summary>
    /// It found nothing, and its session didn't have the guard its role requires, or isn't known to have had it
    /// (<see cref="LaunchRecord.Unguarded"/>: missing, or asked for and never seen):
    /// not a pass and not a finding. The result isn't verified on it; the person can accept it as it is, with a reason.
    /// </summary>
    public const string GuardMissing = "guardMissing";
    /// <summary>As <see cref="GuardMissing"/>, and the person accepted it as it is, with a reason.</summary>
    public const string GuardWaived = "guardMissingAccepted";
}

/// <summary>The one label a run's result is given, wherever it is shown.</summary>
internal static class ResultLabel
{
    /// <summary>
    /// The checks passed with every test known by name and every step that runs tests seen, strictly, to have loaded the
    /// candidate's own build (<see cref="OriginGrade.Strict"/>), and every review asked for is clean, each of this very result.
    /// </summary>
    public const string Verified = "verified";
    /// <summary>The checks passed; something short of <see cref="Verified"/> is said beside it (no review asked for, tests known by number only, commands only, where the tests took their code from not observed strictly, rules of an earlier LlamaTree).</summary>
    public const string ChecksPassed = "checksPassed";
    /// <summary>The person accepted a failed check or a finding as it is.</summary>
    public const string Accepted = "acceptedWithException";
    /// <summary>The run has no result to speak of yet (or was stopped).</summary>
    public const string None = "none";
}

/// <summary>One review of the result, as it stands.</summary>
/// <param name="Reviewed">The commit the reviewer was given.</param>
/// <param name="Guard">How its session was kept from changing files; null when it was only told not to.</param>
/// <param name="FolderUnchanged">Whether its folder was compared with what it was given afterwards, and found the same.</param>
/// <param name="Launch">What its session was started with: what the role required, what was asked and given, any fallback. Null where that wasn't noted.</param>
internal sealed record ReviewDecision(string TaskId, string? AttemptId, string Role, string State, string? Reviewed, string? Guard, bool FolderUnchanged, string? Reason, LaunchRecord? Launch = null);

/// <summary>Something the person accepted as it is.</summary>
/// <param name="For">What exactly they accepted: the task as they were shown it (see <see cref="DecisionBinding"/>). Null in a run kept before this was noted.</param>
/// <param name="At">When. Null as <paramref name="For"/> is.</param>
internal sealed record AcceptedException(string TaskId, string Title, string Kind, string Reason, DecisionBinding? For = null, DateTime? At = null);

/// <summary>
/// What can be said of a run's result, worked out in one place from what the run holds, so that the window, the lead's
/// tools and the record never say different things. The run's own state (<see cref="EngineeringScheduler.Status"/>)
/// says when it is over and its sessions are free; this says what its result was shown to be. The two are apart on
/// purpose: a run with no reviewer ends, and its result is "checks passed", not "verified".
/// </summary>
/// <param name="Commit">The result, and <paramref name="Tree"/> the files the checks ran on, when there is evidence for it.</param>
/// <param name="Evidence">The ids of the checks' results this rests on (<see cref="EngineeringEvidence.EvidenceId"/>), and <paramref name="PolicyVersion"/> the rules they were judged by.</param>
/// <param name="Notes">What keeps it short of verified, or limits what it says, a line each, in words for the person.</param>
internal sealed record ResultDecision(string Status, string Label, string? Commit, string? Tree, string Checks, string Coverage, string Reviews,
    IReadOnlyList<ReviewDecision> Review, IReadOnlyList<AcceptedException> Exceptions, IReadOnlyList<string> Evidence, int? PolicyVersion, IReadOnlyList<string> Notes,
    string Behaviour = OriginState.NotApplicable, string? BehaviourWhy = null, string Origin = OriginState.NotApplicable, string? OriginWhy = null, ExampleTally? Examples = null)
{
    // Origin: the weakest grade (an OriginGrade) among the steps that run tests in the passes this rests on, the only
    // one that can stand behind "Verified" being strict; "not-applicable" where the checks didn't pass or no step runs
    // tests. OriginWhy: for anything short of strict, which step and why, in words.

    /// <summary>
    /// What the person's kept examples show of the result (<see cref="Behaviour"/>, an <see cref="OriginState"/>), in
    /// words: "not applicable" for a run that keeps none, which is asked nothing and called nothing less for it.
    /// </summary>
    public string BehaviourText => EngineeringBehaviour.StateText(Behaviour);

    /// <summary>The label in words, the same wherever it is shown.</summary>
    public string Text => Label switch
    {
        ResultLabel.Verified => "Verified",
        // The same label, with no checks behind it: nothing passed, so it isn't said that anything did.
        ResultLabel.ChecksPassed when Checks == CheckFact.None => Reviews == ReviewFact.NotRequested ? "No checks were agreed. No review requested" : "No checks were agreed, not verified",
        ResultLabel.ChecksPassed =>Reviews == ReviewFact.NotRequested ? "Checks passed. No review requested" : "Checks passed, not verified",
        ResultLabel.Accepted => "Not verified: accepted as it is",
        _ => "No result yet",
    };

    /// <summary>What the checks came to, in words: with how much a pass shows of the tests it ran.</summary>
    public string ChecksText => Checks switch
    {
        CheckFact.Passed => Coverage switch
        {
            TestCoverage.Identities when Origin is not (OriginGrade.Strict or OriginState.NotApplicable) => "passed, with every test known by name; which application code the tests loaded wasn't observed strictly",
            TestCoverage.Identities => "passed, with every test known by name",
            TestCoverage.Counts => "passed, with the tests known by how many ran and not which",
            TestCoverage.Commands => "passed: commands that ended well, none of them there to run tests",
            _ => "passed",
        },
        CheckFact.Failed => "failed",
        CheckFact.Inconclusive => "couldn't say",
        CheckFact.Pending => "not yet run on this result",
        CheckFact.EarlierRules => "passed by the rules of an earlier LlamaTree",
        _ => "none were agreed",
    };

    /// <summary>Where the reviews as a whole stand, in words: each state as itself, and never clean unless every review asked for was.</summary>
    public string ReviewsText => ReviewText(Reviews);

    /// <summary>A review's state (a <see cref="ReviewFact"/>) in words.</summary>
    public static string ReviewText(string state) => state switch
    {
        ReviewFact.NotRequested => "none requested",
        ReviewFact.Pending => "pending",
        ReviewFact.Clean => "clean",
        ReviewFact.Findings => "findings",
        ReviewFact.Waived => "findings, waived by you",
        ReviewFact.Stale => "stale: of an earlier commit than this result",
        ReviewFact.GuardMissing => "required guard missing: it found nothing, without the guard its role requires, so it isn't counted as clean",
        ReviewFact.GuardWaived => "required guard missing, accepted by you as it is",
        _ => state,
    };

    /// <summary>What <paramref name="run"/>'s result is, from the run as it stands.</summary>
    public static ResultDecision Of(EngineeringRun run)
    {
        var status = EngineeringScheduler.Status(run);
        var candidate = run.CandidateTask() is { Status: WorkStatus.Accepted, OutputCommit: { } c } ? c : null;
        var checksTask = run.Tasks.FirstOrDefault(t => t.Kind == TaskKind.Verification);
        var notes = new List<string>();

        // The checks: by what the current go at them left for each agreed set, on this candidate and no other.
        var results = candidate == null || checksTask == null ? []
            : run.Checks.Select(p => run.Evidence.LastOrDefault(e => e.ProfileId == p.Id && e.CandidateCommit == candidate && (e.AttemptId == null || e.AttemptId == checksTask.CurrentAttemptId))).ToList();
        string checks;
        if (run.Checks.Count == 0 || run.Checks.All(p => p.Steps.Count == 0)) checks = CheckFact.None;
        else if (checksTask == null || candidate == null || checksTask.Status is not (WorkStatus.Accepted or WorkStatus.Failed) || results.Any(e => e == null)) checks = checksTask?.Status == WorkStatus.Failed ? CheckFact.Inconclusive : CheckFact.Pending;
        else if (results.Any(e => e!.Outcome is CheckOutcome.Failed or CheckOutcome.ExistingFailure or CheckOutcome.UnclassifiedFailure)) checks = CheckFact.Failed;
        else if (results.Any(e => e!.Outcome != CheckOutcome.Passed)) checks = CheckFact.Inconclusive;
        else if (results.Any(e => EngineeringBoard.Earlier(run, e!))) checks = CheckFact.EarlierRules;
        else checks = CheckFact.Passed;

        var (coverage, origin, originWhy) = checks == CheckFact.Passed ? Shown(run.Checks, [.. results.Select(e => e!)]) : (TestCoverage.Unknown, OriginState.NotApplicable, null);

        // The reviews: each for itself, and only of this very commit.
        var review = new List<ReviewDecision>();
        foreach (var t in run.Tasks.Where(t => t.Kind == TaskKind.Review))
        {
            var a = run.Attempt(t.CurrentAttemptId);
            var given = a?.InputCommits.Count == 1 ? a.InputCommits[0] : null;
            var state = t.Status != WorkStatus.Accepted || a == null ? ReviewFact.Pending
                : candidate != null && given != candidate ? ReviewFact.Stale
                // Nothing found, by a session without the guard its role requires: its own state, never clean.
                : a.Verdict == EngineeringScheduler.Clean && LaunchRecord.Uncounted(a.Launch) ? (t.Exception != null ? ReviewFact.GuardWaived : ReviewFact.GuardMissing)
                : a.Verdict == EngineeringScheduler.Clean ? ReviewFact.Clean
                : t.Exception != null ? ReviewFact.Waived
                : a.Verdict == EngineeringScheduler.Findings ? ReviewFact.Findings
                : ReviewFact.Pending;   // handed in without a verdict can't be: it is never taken for clean
            review.Add(new ReviewDecision(t.Id, a?.AttemptId, run.Role(a?.RoleId ?? t.AllowedRoleIds.FirstOrDefault() ?? "")?.Title ?? "Reviewer", state, given, LaunchRecord.Uncounted(a?.Launch) ? null : a?.Guard, a?.FolderUnchanged ?? false, state is ReviewFact.Waived or ReviewFact.GuardWaived ? t.Exception : null, a?.Launch));
        }
        var reviews = review.Count == 0 ? ReviewFact.NotRequested
            : review.Any(r => r.State == ReviewFact.Stale) ? ReviewFact.Stale
            : review.Any(r => r.State == ReviewFact.Pending) ? ReviewFact.Pending
            : review.Any(r => r.State == ReviewFact.Findings) ? ReviewFact.Findings
            : review.Any(r => r.State == ReviewFact.GuardMissing) ? ReviewFact.GuardMissing
            : review.Any(r => r.State == ReviewFact.Waived) ? ReviewFact.Waived
            : review.Any(r => r.State == ReviewFact.GuardWaived) ? ReviewFact.GuardWaived
            : ReviewFact.Clean;

        var exceptions = run.Tasks.Where(t => t.Exception != null).Select(t => new AcceptedException(t.Id, t.Title, t.Kind, t.Exception!, t.ExceptionFor, t.ExceptionAt)).ToList();
        var has = status is RunStatus.Verified or RunStatus.AcceptedWithException && candidate != null;
        // The person's examples, where the run keeps any: a result they aren't shown to hold on isn't verified, whatever
        // its own tests say. A run that keeps none is asked nothing here.
        var examples = EngineeringBehaviour.Current(run) == null ? null : EngineeringBehaviour.Result(run);
        var behaviour = EngineeringBehaviour.Current(run) == null ? OriginState.NotApplicable : examples?.State ?? OriginState.NotShown;
        if (EngineeringApplications.Current(run) is { } app) notes.Add(app.Why);
        else if (EngineeringApplications.Configured(run)) notes.Add(EngineeringApplications.Missing);
        var label = !has ? ResultLabel.None
            : exceptions.Count > 0 ? ResultLabel.Accepted
            // Verified only on complete evidence: every test by name, and every step that runs tests strict in where its tests took their code from.
            : checks == CheckFact.Passed && coverage == TestCoverage.Identities && origin == OriginGrade.Strict && reviews == ReviewFact.Clean && AcceptanceRules.AllowsVerified(behaviour) && EngineeringApplications.Passed(run) ? ResultLabel.Verified
            : ResultLabel.ChecksPassed;

        if (has)
        {
            if (checks == CheckFact.EarlierRules) notes.Add(EngineeringBoard.EarlierNote);
            if (checks == CheckFact.None) notes.Add("No checks were agreed for this run, so nothing LlamaTree ran says the result works.");
            if (coverage == TestCoverage.Counts) notes.Add("The tests are known by how many ran, not which: the same number could be other tests. A report file (TRX or JUnit) would name them.");
            if (coverage == TestCoverage.Commands) notes.Add("The checks are commands that ended well. None is there to run tests, so nothing says any test ran.");
            if (originWhy != null) notes.Add(NotStrict + originWhy);
            if (behaviour == OriginState.Contradicted) notes.Add("The examples you gave for this run don't hold on the result: " + examples!.Why);
            if (behaviour == OriginState.NotShown) notes.Add("The examples you gave for this run don't show that the result does what was asked: " + (examples?.Why ?? "they haven't been applied to it."));
            if (reviews == ReviewFact.NotRequested) notes.Add("No review requested: nobody but its writers has read the result.");
            if (reviews == ReviewFact.Stale) notes.Add("A review was of an earlier commit than the result as it now is, and says nothing about this one.");
            foreach (var r in review.Where(r => r.State == ReviewFact.Clean && r.Guard == null && !r.FolderUnchanged))
                notes.Add($"{r.Role} was told not to change files; nothing kept it from doing so, and its folder wasn't seen to be unchanged afterwards.");
            foreach (var r in review.Where(r => r.State == ReviewFact.GuardMissing))
                notes.Add($"{r.Role}'s review found nothing, and isn't counted as clean. {LaunchRecord.UncountedText(r.Launch)} {(r.FolderUnchanged ? "Its folder was compared with what it was given afterwards and found the same, which says nothing of anything outside it." : "Its folder wasn't seen to be unchanged afterwards.")} You can accept it as it is, with a reason.");
            foreach (var x in exceptions) notes.Add($"Accepted as it is: {x.Title}: {x.Reason}");
            if (run.UpgradedFrom is { } from) notes.Add($"This run was begun by an earlier LlamaTree (format {from}): what that one didn't note is unknown, and isn't counted as shown.");
        }

        var used = results.OfType<EngineeringEvidence>().ToList();
        return new ResultDecision(status, label, has ? candidate : null, has ? used.LastOrDefault(e => e.TreeId.Length > 0)?.TreeId : null, checks, coverage, reviews, review, exceptions,
            [.. used.Select(e => e.EvidenceId)], used.Count > 0 ? used.Min(e => e.PolicyVersion) : null, notes, behaviour, examples?.Why, origin, originWhy, examples?.Tally);
    }

    /// <summary>What begins the line that says why checks that passed aren't strict evidence, wherever the result's notes are shown.</summary>
    public const string NotStrict = "Not verified on these checks: ";

    /// <summary>
    /// How much goes that passed show: how their tests are known (a <see cref="TestCoverage"/>), and the weakest grade
    /// of where a step's tests took their code from (an <see cref="OriginGrade"/>; "not-applicable" when no step runs
    /// tests), with which step and why for anything short of strict. <paramref name="results"/>: one go for each of
    /// <paramref name="profiles"/>, in their order, each of which passed. The one place that says so, for a run's
    /// result and for what would land alike: only strict, with every test by name, can be called verified.
    /// </summary>
    public static (string Coverage, string Origin, string? OriginWhy) Shown(IReadOnlyList<CheckProfile> profiles, IReadOnlyList<EngineeringEvidence> results)
    {
        var tests = profiles.SelectMany((p, i) => p.Steps.Select((s, j) => (Step: s, Did: i < results.Count && results[i].Steps is { } did && j < did.Count ? did[j] : null))).Where(x => x.Step.Tests).ToList();
        if (tests.Count == 0) return (TestCoverage.Commands, OriginState.NotApplicable, null);
        var coverage = tests.All(x => x.Did is { NamesRef: not null, Counted: Counting.Report or Counting.Names }) && results.All(e => e.CountOnly != true) ? TestCoverage.Identities : TestCoverage.Counts;
        // The weakest first: one step short of strict is what the whole comes to.
        string[] order = [OriginGrade.Unproven, OriginGrade.Noticed, OriginGrade.Preview, OriginGrade.TestsOnly, OriginGrade.Strict];
        var graded = tests.Select(x => (x.Step, x.Did?.Origin, Grade: x.Did?.Origin is { } o ? OriginRules.Grade(o) is var g && order.Contains(g) ? g : OriginGrade.Unproven : OriginGrade.Unproven)).ToList();
        var weakest = graded.MinBy(x => Array.IndexOf(order, x.Grade));
        if (weakest.Grade == OriginGrade.Strict) return (coverage, OriginGrade.Strict, null);
        var others = graded.Count(x => x.Grade != OriginGrade.Strict) - 1;
        return (coverage, weakest.Grade, $"\"{EngineeringBoard.Line(weakest.Step)}\": {OriginRules.Short(weakest.Grade, weakest.Origin)}{(others > 0 ? $" (and {others} more of the steps that run tests are short of strict)" : "")}. "
            + "Only a step whose own test process is seen to load the candidate's build, by content, is strict (dotnet test): the checks passed, and that is what this is called.");
    }

    /// <summary>As the window, the lead's tools and the record all carry it.</summary>
    public JsonObject ToJson() => new()
    {
        ["label"] = Label, ["text"] = Text, ["commit"] = Commit, ["tree"] = Tree, ["checks"] = Checks, ["checksText"] = ChecksText, ["coverage"] = Coverage, ["reviews"] = Reviews, ["reviewsText"] = ReviewsText,
        ["review"] = new JsonArray([.. Review.Select(r => (JsonNode)new JsonObject
        {
            ["task"] = r.TaskId, ["attempt"] = r.AttemptId, ["role"] = r.Role, ["state"] = r.State, ["reviewed"] = r.Reviewed, ["guard"] = r.Guard, ["folderUnchanged"] = r.FolderUnchanged, ["reason"] = r.Reason, ["stateText"] = ReviewText(r.State),
            // What its role required and what its session had: a missing guard is said here, and a fallback to another AI.
            ["guardMissing"] = r.State is ReviewFact.GuardMissing or ReviewFact.GuardWaived || r.Launch is { Missing: true } or { NeverSeen: true },
            ["guardMissingText"] = r.State is ReviewFact.GuardMissing or ReviewFact.GuardWaived ? LaunchRecord.UncountedText(r.Launch) : r.Launch?.MissingText, ["launch"] = r.Launch?.ToJson(),
        })]),
        ["exceptions"] = new JsonArray([.. Exceptions.Select(x => (JsonNode)new JsonObject
        {
            // What exactly was accepted, not only why: the go at the task, the commit, and the checks' results or the review.
            ["task"] = x.TaskId, ["title"] = x.Title, ["kind"] = x.Kind, ["reason"] = x.Reason, ["for"] = x.For?.ToJson(), ["at"] = x.At?.ToString("o"),
        })]),
        ["evidence"] = new JsonArray([.. Evidence.Select(e => (JsonNode)e)]),
        ["behaviour"] = Behaviour, ["behaviourText"] = BehaviourText, ["behaviourWhy"] = BehaviourWhy, ["tally"] = Examples?.ToJson(),
        // Where the tests took their code from, at its weakest: only "strict" can stand behind "verified".
        ["origin"] = Origin, ["originWhy"] = OriginWhy,
        ["policyVersion"] = PolicyVersion,
        ["notes"] = new JsonArray([.. Notes.Select(n => (JsonNode)n)]),
    };
}
