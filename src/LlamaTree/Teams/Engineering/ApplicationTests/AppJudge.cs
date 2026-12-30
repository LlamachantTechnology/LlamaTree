using System.Globalization;
using System.Text.Json;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// What approved scenarios come to, worked out in the host from what was delivered and from nothing else: the same
/// scenarios, target and deliveries always come to the same, in whatever order any of them is given.
/// </summary>
/// <remarks>
/// <para>A driver delivers typed facts (<see cref="AppEvidence"/>): which go it was, of what, and what it saw for
/// each thing the scenario expects. It delivers no verdict, and its own word for each thing (held, failed) is shown
/// and never gone by: every thing seen is compared here again with what the approved scenario expects
/// (<see cref="Compare"/>), and what the evidence says was expected has to be what was approved.</para>
/// <para>A delivery is gone by only when it is whole, of exactly what was asked about (<see cref="AppFreshness"/>),
/// from the driver, profile and environment registered for the scenario, reports nothing the scenario doesn't
/// expect, and did its steps in the approved order. Anything else is kept as rejected, with why.</para>
/// <para>Which goes there were, and what answered each, is the host's to say and nobody else's
/// (<see cref="AppHostGo"/>, from the session the host ran): a delivery counts only as a go the host lists for this
/// commit, tree, profile and scenario, and only when the build and the process it says answered are the ones the
/// host says answered that very go. Each go has a build of its own, so there is no one digest for a commit to hold
/// every go to. Where the host says nothing of its goes, nothing counts.</para>
/// <para>Each go of the driver is judged for itself. A go passes only when everything expected was seen and held,
/// it went to its end, the build that answered is the one asked about and what it started was put away. One thing
/// seen not to be as expected on the build asked about is a failure, and stays one whatever else of that go is
/// missing. Another build answering blocks: nothing it showed is compared at all.</para>
/// <para>Goes are never merged and none is picked: the same thing holding in one and failing in another on one
/// build is inconclusive and for a person; a failure is reproduced when two goes of their own, each answered by a
/// process of its own, saw it.</para>
/// <para>What the kind of work asks of the starting commit is applied last, by the stable names of what failed
/// (step and assertion), all of them, never by which was declared, done or delivered first.</para>
/// </remarks>
internal static class AppJudge
{
    /// <summary>What <paramref name="request"/> comes to.</summary>
    public static AppJudgment Judge(AppJudgeRequest request)
    {
        var asked = request.Scenarios.OrderBy(a => a.Scenario.Spec.Id, StringComparer.Ordinal).ThenBy(a => a.Scenario.Spec.Version).ThenBy(a => a.Scenario.Identity, StringComparer.Ordinal).ToList();
        if (!request.Configured && asked.Count == 0) return AppJudgment.NotConfigured;
        var ids = asked.Select(a => a.Scenario.Spec.Id).ToHashSet(StringComparer.Ordinal);
        var result = Place(request.Observations, ids);
        var starting = Place(request.Baseline ?? [], ids);
        var scenarios = new List<AppScenarioResult>();
        foreach (var group in asked.GroupBy(a => a.Scenario.Spec.Id, StringComparer.Ordinal))
        {
            var one = group.First();
            scenarios.Add(group.Count() > 1
                ? Unjudged(one, request.Target, AppReason.DuplicateScenario, $"{group.Count()} scenarios were given under the name {one.Scenario.Spec.Id}: which of them is meant isn't known, so none is judged.")
                : One(one, request, result.Placed.GetValueOrDefault(group.Key) ?? [], starting.Placed.GetValueOrDefault(group.Key) ?? [], result.Corrupt, starting.Corrupt));
        }
        return new AppJudgment(true, scenarios, [.. Sorted(result.Unplaced.Concat(starting.Unplaced))]);
    }

    /// <summary>
    /// What exactly a failure is a judgment of, as a recorded exception has to name it
    /// (<see cref="ScenarioFact.Key"/>): the scenario, its version, the evidence the failure rests on and the first
    /// thing that failed, as "SCENARIO|VERSION|FINGERPRINTS|STEP/ASSERTION". The evidence is each failing go's
    /// <see cref="AppEvidence.Fingerprint"/>, in ordinal order with "+" between them. Another version, another go,
    /// another commit (which is other evidence) or another assertion is another key.
    /// </summary>
    public static string Key(string scenario, int version, IEnumerable<string> fingerprints, string step, string assertion) =>
        $"{scenario}|{version.ToString(CultureInfo.InvariantCulture)}|{string.Join("+", fingerprints.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))}|{step}/{assertion}";

    /// <summary>
    /// Whether what a go saw (<paramref name="actual"/>, canonical JSON) is what the approved scenario expects
    /// (<paramref name="expected"/>, canonical JSON, from <see cref="AppActions.Expected"/>), as an
    /// <see cref="AppCompare"/>. The one comparison is <see cref="AppExpect.Holds"/>; what is said here is only how
    /// each kind of thing a driver reports is given to it.
    /// <list type="bullet">
    /// <item>"capture.NAME" holds when what was kept is a text or a number.</item>
    /// <item>For a browser, what was seen is how many things on the page matched: "visible.N" holds for the count
    /// the scenario says, or for one or more where it says none; "absent.N" holds for none. Anything but a whole
    /// number can't be compared.</item>
    /// <item>Everything else (a status, a header, a field of the reply, a control's value, whether a control is
    /// visible or hidden) is compared by <see cref="AppExpect.Holds"/> as it is.</item>
    /// <item>Evidence writes "null" both for a field that isn't there and for one that is there as null. Where what
    /// is expected tells the two apart (absent, null, the type null), a "null" that was seen can't be compared,
    /// and is neither held nor failed.</item>
    /// </list>
    /// </summary>
    public static string Compare(string driver, string id, string expected, string actual, IReadOnlyDictionary<string, string>? captured = null)
    {
        try
        {
            using var want = JsonDocument.Parse(expected);
            using var have = JsonDocument.Parse(actual);
            var (w, h) = (want.RootElement, have.RootElement);
            static string Is(bool held) => held ? AppCompare.Held : AppCompare.Failed;
            if (id.StartsWith("capture.", StringComparison.Ordinal)) return Is(h.ValueKind is JsonValueKind.String or JsonValueKind.Number);
            if (driver == AppDriverName.Browser)
            {
                if (h.ValueKind != JsonValueKind.Number || !h.TryGetDecimal(out var found) || found != decimal.Truncate(found) || found < 0) return AppCompare.NotComparable;
                if (id.StartsWith("absent.", StringComparison.Ordinal)) return Is(found == 0);
                return w.ValueKind == JsonValueKind.Object && w.TryGetProperty("count", out var count) ? Is(count.TryGetDecimal(out var said) && said == found) : Is(found >= 1);
            }
            if (h.ValueKind != JsonValueKind.Null) return Is(AppExpect.Holds(w, h, captured));
            var (absent, isNull) = (AppExpect.Holds(w, null, captured), AppExpect.Holds(w, h, captured));
            return absent != isNull ? AppCompare.NotComparable : Is(absent);
        }
        catch (JsonException) { return AppCompare.NotComparable; }
    }

    /// <summary>What a scenario in <paramref name="state"/> (an <see cref="AppFact"/>) did, as a verb.</summary>
    public static string Verb(string state) => state switch
    {
        AppFact.Passed => "passed",
        AppFact.Failed => "failed",
        AppFact.Cancelled => "was stopped",
        AppFact.Stale => "has evidence only of something that has changed since",
        AppFact.Pending => "is not shown yet",
        _ => "couldn't be judged",
    };

    // ---------------------------------------------------------------- which scenario a delivery is of

    private sealed record Placing(Dictionary<string, List<AppObservation>> Placed, List<AppRejected> Unplaced, bool Corrupt);

    private static Placing Place(IReadOnlyList<AppObservation> observations, HashSet<string> ids)
    {
        var placing = new Placing(new(StringComparer.Ordinal), [], false);
        foreach (var o in observations)
        {
            // What the host knows of the delivery comes first: a delivery can't place itself under another scenario.
            var scenario = o.Scenario ?? o.Evidence?.Scenario;
            if (scenario != null && ids.Contains(scenario))
            {
                if (!placing.Placed.TryGetValue(scenario, out var list)) placing.Placed[scenario] = list = [];
                list.Add(o);
            }
            else if (o.Evidence is { } e) placing.Unplaced.Add(new AppRejected(Shown(e.EvidenceId), Shown(e.InvocationId), AppReason.Foreign, $"It is of the scenario {Shown(scenario)}, which is not one that is asked about.", [AppStale.Scenario]));
            else
            {
                placing.Unplaced.Add(new AppRejected(null, o.Invocation, AppReason.Unreadable, o.Why ?? "It can't be read.", []));
                // Read as nothing and placed by nobody: it may be of any scenario.
                if (scenario == null) placing = placing with { Corrupt = true };
            }
        }
        return placing;
    }

    private static string Shown(string? text) => text == null ? "none" : text.Length > 80 ? text[..80] + "…" : text;

    private static IEnumerable<AppRejected> Sorted(IEnumerable<AppRejected> rejected) =>
        rejected.OrderBy(r => r.EvidenceId ?? "", StringComparer.Ordinal).ThenBy(r => r.InvocationId ?? "", StringComparer.Ordinal).ThenBy(r => r.Code, StringComparer.Ordinal).ThenBy(r => r.Why, StringComparer.Ordinal);

    private static string Names(IEnumerable<string> names) => string.Join(", ", names.Order(StringComparer.Ordinal));

    private static string Goes(int n) => n == 1 ? "1 go" : $"{n.ToString(CultureInfo.InvariantCulture)} goes";

    private static string Name(AppAssertion a) => a.Step + "/" + a.Id;

    // ---------------------------------------------------------------- one go

    /// <summary>What one delivery that is of what was asked comes to by itself: a go that is gone by, or why it isn't.</summary>
    private static (AppAttempt? Attempt, AppRejected? Rejected) Try(AppSpec spec, IReadOnlyList<AppExpected> expected, AppEvidence e, AppHostGo host)
    {
        (AppAttempt?, AppRejected?) No(string code, string why) => (null, new AppRejected(e.EvidenceId, e.InvocationId, code, why, []));
        var byName = expected.ToDictionary(x => x.Step + "/" + x.Id, StringComparer.Ordinal);
        var unexpected = e.Assertions.Where(a => !byName.ContainsKey(Name(a))).Select(Name).ToList();
        if (unexpected.Count > 0)
            return No(AppReason.UnexpectedAssertion, $"It reports {Names(unexpected)}, which the approved scenario doesn't expect. What a driver adds of its own is no evidence, and nothing else it says is gone by.");
        var differs = e.Assertions.Where(a => byName[Name(a)].Expected != a.Expected).Select(Name).ToList();
        if (differs.Count > 0)
            return No(AppReason.ExpectedDiffers, $"It says something else was expected at {Names(differs)} than the approved scenario says. What it saw was held to something nobody approved, so nothing it says is gone by.");
        // The steps, by where each thing came in the order of doing: each step's things together, and the steps as approved.
        var place = spec.Steps.Select((s, i) => (s.Id, i)).ToDictionary(s => s.Id, s => s.i, StringComparer.Ordinal);
        var done = e.Assertions.Where(a => a.Outcome != AssertionOutcome.NotObserved).OrderBy(a => a.Ordinal).ToList();
        for (var i = 1; i < done.Count; i++)
            if (place[done[i].Step] < place[done[i - 1].Step])
                return No(AppReason.WrongOrder, $"It did the step {done[i].Step} after {done[i - 1].Step}, and the approved scenario has it before: what was seen is of another sequence than the one approved.");

        var reasons = new List<AppWhy>();
        void Why(string code, string why) => reasons.Add(new AppWhy(code, why));
        var seen = e.Assertions.ToDictionary(Name, StringComparer.Ordinal);
        // What answered, by the host's word for this very go: the build it made for it and the process it started for it.
        var (build, process) = (host.Observed.Build, host.Observed.Process);
        var otherBuild = build != null && e.Observed.Build != null && build != e.Observed.Build;
        var otherProcess = process != null && e.Observed.Process != null && process != e.Observed.Process;
        var wrong = otherBuild || otherProcess;
        AppAttempt Attempt(string outcome, IReadOnlyList<AppCompared> compared) => new(e.EvidenceId, e.InvocationId, e.Fingerprint, outcome, reasons, compared, e.Observed.Process, e.Observed.Build, wrong);
        // A go whose observations are not compared at all: they are kept to be shown, and count for nothing.
        IReadOnlyList<AppCompared> Kept() => [.. expected.Select(x => seen.TryGetValue(x.Step + "/" + x.Id, out var a) ? new AppCompared(x.Step, x.Id, AppCompare.NotCounted, x.Expected, a.Actual, a.Outcome) : new AppCompared(x.Step, x.Id, AppCompare.Missing, x.Expected, null, null))];

        if (e.Completion == AppCompletion.Unavailable)
        {
            Why(AppReason.UnsupportedEnvironment, "What it needs wasn't there (no browser, a desktop that can't be used, a port already taken): nothing was tried, and nothing is said of the application.");
            return (Attempt(AppFact.Inconclusive, Kept()), null);
        }
        if (e.Completion == AppCompletion.Unreliable)
        {
            Why(AppReason.Unreliable, "The go itself says what it reported can't be relied on.");
            return (Attempt(AppFact.Inconclusive, Kept()), null);
        }
        if (otherProcess && !otherBuild)
        {
            Why(AppReason.NotTheHosts, $"The process that answered ({Digest(e.Observed.Process)}) is not the one the host started for this go ({Digest(process)}): something else answered. Nothing it showed counts for or against the build asked about, and nothing is decided until that one is run.");
            return (Attempt(AppFact.Inconclusive, Kept()), null);
        }
        if (wrong)
        {
            Why(AppReason.KnownWrongBuild, $"The build that answered ({Digest(e.Observed.Build)}) is not the one the host built for this go ({Digest(build)}): another build of the application answered. Nothing it showed counts for or against the build asked about, and nothing is decided until that one is run.");
            return (Attempt(AppFact.Inconclusive, Kept()), null);
        }
        if (build == null || process == null || e.Observed.Build == null || e.Observed.Process == null)
        {
            Why(AppReason.TargetUnproven, build == null ? "What the host built for this go isn't known to it, so nothing says the go ran against it."
                : process == null ? "Which process the host started for this go isn't known to it, so nothing says that one answered."
                : e.Observed.Build == null ? "Which build it ran against wasn't observed, so nothing says it was the one asked about."
                : "Which process answered wasn't observed, so nothing says it was the one that was started.");
            return (Attempt(AppFact.Inconclusive, Kept()), null);
        }

        // Every thing the scenario expects, in the approved order, compared here with what was approved.
        var captured = new Dictionary<string, string>(StringComparer.Ordinal);
        var compared = new List<AppCompared>();
        foreach (var x in expected)
        {
            var name = x.Step + "/" + x.Id;
            if (!seen.TryGetValue(name, out var a))
            {
                compared.Add(new AppCompared(x.Step, x.Id, AppCompare.Missing, x.Expected, null, null));
                Why(AppReason.MissingAssertion, $"{name} is not reported.");
                continue;
            }
            if (a.Outcome == AssertionOutcome.NotObserved)
            {
                compared.Add(new AppCompared(x.Step, x.Id, AppCompare.NotObserved, x.Expected, null, a.Outcome));
                Why(AppReason.MissingAssertion, $"{name} wasn't looked at.");
                continue;
            }
            var result = Compare(spec.Driver, x.Id, x.Expected, a.Actual, captured);
            if (result == AppCompare.Held && x.Id.StartsWith("capture.", StringComparison.Ordinal)) captured[x.Id["capture.".Length..]] = a.Actual;
            if (result == AppCompare.NotComparable)
                Why(AppReason.NotComparable, $"What was seen at {name} ({a.Actual}) can't be compared with what is expected ({x.Expected}): it is written in a way that doesn't say which of two things was seen.");
            else if (result == AppCompare.Failed && a.Outcome == AssertionOutcome.Held)
                Why(AppReason.OutcomeDisagrees, $"The driver says {name} held. It saw {a.Actual}, and the approved scenario expects {x.Expected}: it failed.");
            else if (result == AppCompare.Held && a.Outcome == AssertionOutcome.Failed)
            {
                result = AppCompare.Disputed;
                Why(AppReason.OutcomeDisagrees, $"The driver says {name} failed, and what it says it saw ({a.Actual}) is what the approved scenario expects: the two don't agree, so it is neither held nor failed.");
            }
            compared.Add(new AppCompared(x.Step, x.Id, result, x.Expected, a.Actual, a.Outcome));
        }
        if (e.Completion == AppCompletion.Incomplete) Why(AppReason.Incomplete, "It ended before its end.");
        if (e.Completion == AppCompletion.Interrupted) Why(AppReason.Interrupted, "It was stopped before its end.");
        if (host.Cleanup is AppCleanup.Failed or AppCleanup.Uncertain)
            Why(AppReason.FailedCleanup, host.Cleanup == AppCleanup.Failed ? "The host says something it started for this go is still there." : "The host doesn't know whether everything it started for this go has ended.");
        else if (e.Cleanup != AppCleanup.Complete || host.Cleanup != AppCleanup.Complete)
            Why(AppReason.FailedCleanup, e.Cleanup switch
            {
                AppCleanup.Complete => "The host hasn't put away what it started for this go.",
                AppCleanup.Failed => "Something it started is known to be still there.",
                AppCleanup.Uncertain => "Whether everything it started has ended isn't known.",
                _ => "It says nothing was started, and a process answered: nothing shows that it was put away.",
            });
        var outcome = compared.Any(c => c.Result == AppCompare.Failed) ? AppFact.Failed
            : e.Completion == AppCompletion.Interrupted ? AppFact.Cancelled
            : reasons.Count > 0 ? AppFact.Inconclusive
            : AppFact.Passed;
        return (Attempt(outcome, compared), null);
    }

    private static string Digest(string? digest) => digest is { Length: > 19 } ? digest[..19] : digest ?? "none";

    private static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>What the host's go was for that is not what is asked about, in words; null when it is a go at exactly this.</summary>
    private static string? Elsewhere(AppHostGo go, AppPinned pinned, AppTarget target) =>
        go.Commit != target.Commit ? $"it built the commit {Shown(go.Commit)}, and {GitIds.Short(target.Commit)} is asked about."
        : go.Tree != target.Tree ? "the tree it built is not the tree that is asked about."
        : go.Profile != pinned.Spec.Profile ? $"it built and started by the profile {Shown(go.Profile)}, and the scenario is approved with {pinned.Spec.Profile}."
        : go.Identity != pinned.Identity ? "it was started for another scenario, or for this one with other things pinned, than the one that is asked about."
        : null;

    // ---------------------------------------------------------------- every go for one thing asked about

    /// <summary>What was seen of one thing the scenario expects, over every go that is gone by.</summary>
    private sealed class Tally(AppExpected expected)
    {
        public AppExpected Expected { get; } = expected;
        public string Name => Expected.Step + "/" + Expected.Id;
        /// <summary>The goes it held in and failed in, each by the process that answered: two goes one process answered are one.</summary>
        public HashSet<string> Held { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Failed { get; } = new(StringComparer.Ordinal);
        public SortedSet<string> Actuals { get; } = new(StringComparer.Ordinal);
        public bool Contradicted => Held.Count > 0 && Failed.Count > 0;
        public string Actual => string.Join(" or ", Actuals);
    }

    private sealed record Side(string State, string Quality, IReadOnlyList<AppAttempt> Attempts, IReadOnlyList<AppRejected> Rejected, IReadOnlyList<AppWhy> Reasons, IReadOnlyList<Tally> Tallies)
    {
        public IEnumerable<Tally> Failing => Tallies.Where(t => t.Failed.Count > 0 && !t.Contradicted);
        public bool Fails(string name) => Failing.Any(t => t.Name == name);
        public bool Holds(string name) => Tallies.Any(t => t.Name == name && t.Held.Count > 0 && t.Failed.Count == 0);
    }

    private static readonly string[] ForeignParts = [AppStale.Run, AppStale.Task, AppStale.Purpose], RegisteredParts = [AppStale.Profile, AppStale.Driver, AppStale.Environment];
    private static readonly string[] Untrusted = [AppReason.Unreadable, AppReason.DuplicateResult, AppReason.UnexpectedAssertion, AppReason.WrongOrder, AppReason.ExpectedDiffers];
    private const string AnyBuild = "sha256:0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>Everything delivered for <paramref name="target"/> of one scenario: which deliveries are gone by, each go for itself, and what they come to together before any rule of the kind of work.</summary>
    private static Side Look(AppPinned pinned, string environment, AppTarget target, IReadOnlyList<AppObservation> observations, bool corrupt, string where)
    {
        var spec = pinned.Spec;
        var expected = AppActions.Expected(spec);
        var rejected = new List<AppRejected>();
        var need = new AppNeed(target.RunId, target.TaskId, target.AttemptId, target.Purpose, target.Commit, target.Tree, target.Base, target.Target, target.LandingId,
            spec.Id, spec.Version, spec.Digest, environment, spec.Profile, spec.ProfileVersion ?? 0, spec.Driver, spec.DriverVersion ?? 0, AnyBuild);

        // The same delivery twice is one piece of evidence.
        var whole = new SortedDictionary<string, AppEvidence>(StringComparer.Ordinal);
        foreach (var o in observations)
        {
            if (o.Evidence is not { } e)
            {
                rejected.Add(new AppRejected(null, o.Invocation, AppReason.Unreadable, o.Why ?? "It can't be read.", []));
                continue;
            }
            if (e.Problem is { } problem)
            {
                rejected.Add(new AppRejected(Shown(e.EvidenceId), Shown(e.InvocationId), AppReason.Unreadable, "It is not whole evidence. " + problem, []));
                continue;
            }
            if (o.Scenario != null && o.Scenario != e.Scenario)
                rejected.Add(new AppRejected(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It says it is of the scenario {e.Scenario}, and the go it was delivered by was started for {o.Scenario}.", [AppStale.Scenario]));
            else if (o.Invocation != null && o.Invocation != e.InvocationId)
                rejected.Add(new AppRejected(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It says it is of the go {e.InvocationId}, and the go it was delivered by is {o.Invocation}.", []));
            else whole.TryAdd(e.Fingerprint, e);
        }

        // Of exactly what was asked about, from what is registered for the scenario.
        var applies = new List<(AppEvidence Evidence, AppHostGo Host)>();
        foreach (var e in whole.Values)
        {
            // The build is looked at for itself below: here only what the go was a go at.
            var fresh = AppFreshness.Of(e with { Observed = e.Observed with { Build = AnyBuild } }, need);
            if (!fresh.Applies)
            {
                var code = fresh.Changed.Any(ForeignParts.Contains) ? AppReason.Foreign : fresh.Changed.Any(RegisteredParts.Contains) ? AppReason.NotRegistered : AppReason.Stale;
                rejected.Add(new AppRejected(e.EvidenceId, e.InvocationId, code, fresh.Why!, fresh.Changed));
            }
            else if (target.Goes is not { } started)
                rejected.Add(new AppRejected(e.EvidenceId, e.InvocationId, AppReason.TargetUnproven, $"The host doesn't say which goes it started {where}, nor what answered them: nothing says this is one of them, and what a delivery says of itself proves nothing.", []));
            else if (started.Where(g => g.InvocationId == e.InvocationId).ToList() is var listed && listed.Count == 0)
                rejected.Add(new AppRejected(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It is of the go {e.InvocationId}, which the host didn't start for this.", []));
            else if (listed.Count > 1)
                rejected.Add(new AppRejected(e.EvidenceId, e.InvocationId, AppReason.NotTheHosts, $"The host lists the go {e.InvocationId} {Count(listed.Count)} times: which of them this is of isn't known.", []));
            else if (Elsewhere(listed[0], pinned, target) is { } elsewhere)
                rejected.Add(new AppRejected(e.EvidenceId, e.InvocationId, AppReason.NotTheHosts, $"The host started the go {e.InvocationId} for something else: {elsewhere}", []));
            else applies.Add((e, listed[0]));
        }

        // One go, one result; one evidence id, one content.
        var twice = applies.GroupBy(a => a.Evidence.InvocationId, StringComparer.Ordinal).Where(g => g.Count() > 1).SelectMany(g => g)
            .Concat(applies.GroupBy(a => a.Evidence.EvidenceId, StringComparer.Ordinal).Where(g => g.Count() > 1).SelectMany(g => g)).Distinct().ToList();
        foreach (var (e, _) in twice)
            rejected.Add(new AppRejected(e.EvidenceId, e.InvocationId, AppReason.DuplicateResult, $"The go {e.InvocationId} or the evidence {e.EvidenceId} came with more than one result, and they differ: which of them was seen isn't known, so none of them is gone by.", []));

        var attempts = new List<AppAttempt>();
        foreach (var (e, host) in applies.Except(twice).OrderBy(a => a.Evidence.InvocationId, StringComparer.Ordinal).ThenBy(a => a.Evidence.EvidenceId, StringComparer.Ordinal))
        {
            var (attempt, no) = Try(spec, expected, e, host);
            if (attempt != null) attempts.Add(attempt);
            else rejected.Add(no!);
        }

        // A go again is a new go from a new fixture: two goes one process answered are not two.
        foreach (var shared in attempts.Where(a => a.Process != null).GroupBy(a => a.Process, StringComparer.Ordinal).Where(g => g.Count() > 1).ToList())
            foreach (var a in shared)
            {
                var others = Names(shared.Where(o => o != a).Select(o => o.InvocationId));
                attempts[attempts.IndexOf(a)] = a with
                {
                    Outcome = a.Outcome == AppFact.Passed ? AppFact.Inconclusive : a.Outcome,
                    Reasons = [.. a.Reasons, new AppWhy(AppReason.ReusedProcess, $"The process that answered also answered {others}: this was no new go from a new fixture, and the two count as one.")],
                };
            }

        var tallies = expected.Select(x => new Tally(x)).ToList();
        foreach (var a in attempts)
            foreach (var c in a.Assertions.Where(c => c.Result is AppCompare.Held or AppCompare.Failed))
            {
                var tally = tallies.First(t => t.Name == c.Name);
                (c.Result == AppCompare.Held ? tally.Held : tally.Failed).Add(a.Process ?? "go:" + a.InvocationId);
                if (c.Result == AppCompare.Failed) tally.Actuals.Add(c.Actual!);
            }

        var reasons = new List<AppWhy>();
        foreach (var a in attempts) reasons.AddRange(a.Reasons.Select(r => new AppWhy(r.Code, $"In the go {a.InvocationId} {where}: {r.Why}")));
        var kept = Sorted(rejected).ToList();
        reasons.AddRange(kept.Select(r => new AppWhy(r.Code, $"{(r.EvidenceId == null ? "A delivery" : $"The evidence {r.EvidenceId}")} {where} is not gone by. {r.Why}")));

        var contradicted = tallies.Where(t => t.Contradicted).ToList();
        var disputed = attempts.Any(a => a.Assertions.Any(c => c.Result == AppCompare.Disputed));
        var untrusted = corrupt || disputed || kept.Any(r => Untrusted.Contains(r.Code));
        string state;
        if (contradicted.Count > 0)
        {
            state = AppFact.Inconclusive;
            reasons.Add(new AppWhy(AppReason.Contradictory, $"{Names(contradicted.Select(t => t.Name))} held in one go and failed in another {where}, on the same build and the same scenario. Neither go is picked: a person has to look at why they differ."));
        }
        else if (attempts.Any(a => a.Outcome == AppFact.Failed)) state = AppFact.Failed;
        else if (attempts.Any(a => a.Outcome == AppFact.Passed))
        {
            state = untrusted ? AppFact.Inconclusive : AppFact.Passed;
            if (corrupt) reasons.Add(new AppWhy(AppReason.Unattributed, $"Something delivered {where} can't be read and names no scenario: it may be of this one, so the go that passed is not all that is known."));
        }
        else if (attempts.Any(a => a.Outcome == AppFact.Inconclusive) || untrusted || kept.Any(r => r.Code is AppReason.NotRegistered or AppReason.TargetUnproven or AppReason.NotTheHosts)) state = AppFact.Inconclusive;
        else if (attempts.Count > 0) state = AppFact.Cancelled;
        else if (kept.Any(r => r.Code == AppReason.Stale)) state = AppFact.Stale;
        else
        {
            state = AppFact.Pending;
            reasons.Add(new AppWhy(AppReason.MissingEvidence, $"Nothing that is of it was delivered {where}."));
        }

        // What the state rests on, and what that is worth.
        var rests = attempts.Where(a => a.Outcome == state).ToList();
        var quality = attempts.Count == 0 ? (kept.Count > 0 && state == AppFact.Inconclusive ? AppEvidenceQuality.Unreliable : AppEvidenceQuality.None)
            : state is AppFact.Inconclusive or AppFact.Cancelled ? AppEvidenceQuality.Unreliable
            : rests.Any(a => a.Assertions.All(c => c.Result is AppCompare.Held or AppCompare.Failed) && a.Reasons.All(r => r.Code == AppReason.OutcomeDisagrees)) ? AppEvidenceQuality.Complete
            : AppEvidenceQuality.Incomplete;
        return new Side(state, quality, attempts, kept, reasons, tallies);
    }

    // ---------------------------------------------------------------- one scenario

    private static string IntentText(string intent) => intent switch { AppIntent.BugFix => "bug fix", AppIntent.Refactor => "refactor", _ => "feature" };

    private static string Head(AppSpec spec, AppTarget target, string state) =>
        $"{spec.Id} version {spec.Version.ToString(CultureInfo.InvariantCulture)} ({IntentText(spec.Intent)}, {(spec.Required ? "required" : "optional")}) {Verb(state)} on the {target.Purpose} {GitIds.Short(target.Commit)}.";

    /// <summary>A scenario nothing is judged of, and why.</summary>
    private static AppScenarioResult Unjudged(AppAsked asked, AppTarget target, string code, string why)
    {
        var spec = asked.Scenario.Spec;
        var repair = new AppRepair(false, AppRepairCode.Infrastructure, "Nothing was judged, so there is nothing to repair: this is for whoever set the scenario up.", [], false);
        return new AppScenarioResult(spec.Id, spec.Version, spec.Required, asked.Collection, spec.Intent, asked.Scenario.Identity, AppFact.Inconclusive, AppEvidenceQuality.None, [new AppWhy(code, why)], [], [], [], null, repair, null,
            why, $"{Head(spec, target, AppFact.Inconclusive)} {why} {repair.Why}");
    }

    private static AppScenarioResult One(AppAsked asked, AppJudgeRequest request, IReadOnlyList<AppObservation> observations, IReadOnlyList<AppObservation> baseline, bool corrupt, bool baseCorrupt)
    {
        var (pinned, target) = (asked.Scenario, request.Target);
        var spec = pinned.Spec;
        if (!spec.Pinned || spec.Problem != null || AppActions.Expected(spec).Count == 0)
            return Unjudged(asked, target, AppReason.NotApproved, "The scenario is not pinned and approved as its driver can be given it, so no evidence can be of it.");
        if (target.Problem is { } unsaid) return Unjudged(asked, target, AppReason.TargetNotSaid, "What was asked about is not an identity. " + unsaid);
        var environment = asked.Environment ?? pinned.Environment;
        var side = Look(pinned, environment, target, observations, corrupt, "on the result");
        var before = request.Starting is { Problem: null } starting ? Look(pinned, environment, starting, baseline, baseCorrupt, "on the commit the run started from") : null;
        var unavailable = request.Availability?.FirstOrDefault(r => r.Scenario == spec.Id && r.Version == spec.Version && r.Digest == spec.Digest && r.State == AppAvailable.Unavailable);

        // Each failure and each thing put right by its name, in the approved order: all of them on both sides.
        var findings = new List<AppFinding>();
        foreach (var t in side.Tallies)
        {
            var there = before?.Tallies.First(b => b.Name == t.Name);
            var failedThere = there is { Contradicted: false, Failed.Count: > 0 };
            if (t.Failed.Count > 0 && !t.Contradicted)
                findings.Add(new AppFinding(t.Expected.Step, t.Expected.Id, failedThere ? AppFindingKind.Existing : AppFindingKind.New, t.Expected.Expected, t.Actual, failedThere ? there!.Actual : null, t.Failed.Count));
            else if (failedThere && t.Held.Count > 0 && t.Failed.Count == 0)
                findings.Add(new AppFinding(t.Expected.Step, t.Expected.Id, AppFindingKind.Corrected, t.Expected.Expected, null, there!.Actual, t.Held.Count));
        }
        var fresh = findings.Where(f => f.Kind == AppFindingKind.New).ToList();
        var old = findings.Where(f => f.Kind == AppFindingKind.Existing).ToList();

        var state = side.State;
        var reasons = side.Reasons.ToList();
        void Why(string code, string why) => reasons.Add(new AppWhy(code, why));
        if (unavailable != null && side.Attempts.Count == 0)
        {
            state = AppFact.Inconclusive;
            reasons.RemoveAll(r => r.Code == AppReason.MissingEvidence);
            Why(AppReason.UnsupportedEnvironment, unavailable.Why ?? $"The {spec.Driver} driver is not on this machine in the version {spec.Id} was approved with.");
        }
        // What the kind of work asks of the starting commit decides what a pass on the result shows, and whose a failure is.
        var baselineNeeded = false;
        if (side.State == AppFact.Passed && spec.Intent != AppIntent.Feature)
        {
            var bug = spec.Intent == AppIntent.BugFix;
            switch (before?.State)
            {
                case null or AppFact.Pending or AppFact.Stale:
                    state = AppFact.Pending;
                    baselineNeeded = true;
                    if (before != null) reasons.AddRange(before.Reasons);
                    Why(AppReason.BaselineMissing, bug ? "It holds on the result, and it hasn't been run on the commit the run started from: until it is seen to fail there, its holding shows no fix."
                        : "It holds on the result, and it hasn't been run on the commit the run started from: until it is seen to hold there, nothing shows the behaviour was kept.");
                    break;
                case AppFact.Failed when bug: break;
                case AppFact.Passed when !bug: break;
                case AppFact.Passed:
                    state = AppFact.Inconclusive;
                    Why(AppReason.BugNotShown, "It holds on the commit the run started from already, so it doesn't show the bug: its holding on the result shows no fix.");
                    break;
                case AppFact.Failed:
                    state = AppFact.Inconclusive;
                    Why(AppReason.BaselineFailing, $"{Names(before!.Failing.Select(t => t.Name))} failed on the commit the run started from, so the scenario describes no behaviour to keep: that it holds now is a change, and nothing says the behaviour was preserved. Change the scenario (a new version), or call the work a bug fix.");
                    break;
                default:
                    state = AppFact.Inconclusive;
                    baselineNeeded = true;
                    // Why the starting commit shows nothing is part of why this is held back.
                    reasons.AddRange(before!.Reasons);
                    Why(bug ? AppReason.BugNotSeen : AppReason.BaselineInconclusive, bug
                        ? "On the commit the run started from the failure wasn't seen in a way that can be gone by. A crash, something missing or a go cut short is not the bug: what is expected has to be seen to fail there, on that build."
                        : "What the commit the run started from showed can't be gone by, so nothing shows the behaviour that is to be kept.");
                    break;
            }
        }
        var onlyOld = side.State == AppFact.Failed && spec.Intent == AppIntent.Refactor && fresh.Count == 0;
        if (onlyOld) Why(AppReason.PreexistingFailure, $"Everything that fails on the result ({Names(old.Select(f => f.Name))}) failed on the commit the run started from too: nothing new came with this change, and the scenario describes no behaviour to keep.");

        // ---- whether a repair may be given it: only a failure the change owes, on the right build, seen twice ----
        // A refactor owes what is new, and new is known only where the starting commit was seen to hold it; a bug fix and a feature owe every failure.
        var owed = spec.Intent == AppIntent.Refactor ? fresh : [.. fresh, .. old];
        var proven = spec.Intent == AppIntent.Refactor ? [.. owed.Where(f => before?.Holds(f.Name) == true)] : owed;
        var twice = proven.Where(f => f.Seen >= 2).Select(f => f.Name).ToList();
        AppRepair Repair(bool eligible, string code, string why, bool retry = false) => new(eligible, code, why, eligible ? twice : [], retry);
        bool Has(string code) => reasons.Any(r => r.Code == code);
        var repair = state switch
        {
            AppFact.Passed => Repair(false, AppRepairCode.NothingFailed, "Nothing failed: there is nothing to repair."),
            AppFact.Failed when !spec.Required => Repair(false, AppRepairCode.Optional, "The scenario is optional: it warns, and a person looks. No repair is started for it."),
            AppFact.Failed when onlyOld => Repair(false, AppRepairCode.ExistingDefect, "No repair is started: what fails failed before this change, and an old failure alone is no regression of it."),
            AppFact.Failed when proven.Count == 0 => Repair(false, AppRepairCode.Baseline, "No repair is started yet: whether the failure is new isn't known until the scenario is seen to hold on the commit the run started from.", true),
            AppFact.Failed when twice.Count == 0 => Repair(false, AppRepairCode.Repeat, "No repair is started yet: the failure was seen in one go. It has to be seen again, in a new go from a new fixture, before a writer is given it.", true),
            AppFact.Failed => Repair(true, AppRepairCode.Eligible, $"A bounded repair may be given it: {Names(twice)} failed on the build that was asked about, in two goes of their own, and the change owes it."),
            AppFact.Stale => Repair(false, AppRepairCode.Stale, "No repair is started: what there is, is of something that has changed since. The scenario is to be run on what is asked about now.", true),
            AppFact.Cancelled => Repair(false, AppRepairCode.Cancelled, "No repair is started: the go was stopped, which says nothing of the application."),
            AppFact.Pending => Repair(false, baselineNeeded ? AppRepairCode.Baseline : AppRepairCode.Pending, baselineNeeded ? "No repair is started: the scenario is to be run on the commit the run started from first." : "No repair is started: nothing has been seen yet.", baselineNeeded),
            _ when Has(AppReason.Contradictory) => Repair(false, AppRepairCode.Contradictory, "No repair is started: the goes don't agree, and a person has to look at why before anyone is asked to change the code."),
            _ when unavailable != null && side.Attempts.Count == 0 => Repair(false, AppRepairCode.DriverUnavailable, "No repair is started: the driver isn't on this machine, which is nothing a writer can put right. The scenario stays required."),
            _ when side.Attempts.Any(a => a.WrongBuild) => Repair(false, AppRepairCode.WrongBuild, "No repair is started: another build answered, which shows nothing of the one asked about. The scenario is to be run again, in a new go, against the build that was asked about.", true),
            _ when baselineNeeded || Has(AppReason.BugNotShown) || Has(AppReason.BaselineFailing) => Repair(false, AppRepairCode.Baseline, "No repair is started: nothing failed on the result. What the commit the run started from shows is what is in question.", baselineNeeded),
            _ => Repair(false, AppRepairCode.Infrastructure, "No repair is started: this is trouble with what runs the test, never a writer's work. It may be run again, only as a new go from a new fixture.", true),
        };

        var quality = state == side.State || side.State == AppFact.Passed ? side.Quality : AppEvidenceQuality.None;
        var first = fresh.FirstOrDefault() ?? old.FirstOrDefault();
        var key = state == AppFact.Failed && first != null
            ? Key(spec.Id, spec.Version, side.Attempts.Where(a => a.Outcome == AppFact.Failed).Select(a => a.Fingerprint), first.Step, first.Id) : null;

        // ---- in words: the same for the same facts ----
        string Kind(AppFinding f) => f.Kind == AppFindingKind.Existing ? $"it failed on the commit the run started from too ({f.Before} was seen there)"
            : before?.Holds(f.Name) == true ? "new with this change: it held on the commit the run started from"
            : "nothing shows it failing on the commit the run started from";
        var said = new List<string> { Head(spec, target, state) };
        foreach (var f in findings)
            said.Add(f.Kind == AppFindingKind.Corrected ? $"{f.Name} failed on the commit the run started from ({f.Before} was seen, {f.Expected} is expected) and holds on the result."
                : $"At {f.Name} the approved scenario expects {f.Expected} and {f.Actual} was seen, in {Goes(f.Seen)}: {Kind(f)}.");
        if (state == AppFact.Passed)
            said.Add($"All {side.Tallies.Count.ToString(CultureInfo.InvariantCulture)} things it expects were seen on the build that was asked about and compared here with what was approved, in {Goes(side.Attempts.Count(a => a.Outcome == AppFact.Passed))} that went to the end and put away what was started.");
        said.AddRange(reasons.Select(r => r.Why));
        said.Add(repair.Why);
        var summary = state switch
        {
            AppFact.Failed => (first == null ? "" : fresh.Count > 0 ? $"{fresh.Count.ToString(CultureInfo.InvariantCulture)} of {findings.Count(f => f.Kind != AppFindingKind.Corrected).ToString(CultureInfo.InvariantCulture)} failures not known before this change ({Names(fresh.Select(f => f.Name))}). " : $"Every failure was there before this change ({Names(old.Select(f => f.Name))}). ") + repair.Why,
            AppFact.Passed => "Everything it expects was seen.",
            _ => string.Join(" ", reasons.Select(r => r.Why).DefaultIfEmpty(repair.Why)),
        };
        var baselineKept = before == null ? null
            : new AppBaseline(before.State, before.Quality, [.. before.Failing.Select(t => t.Name)], [.. before.Tallies.Where(t => before.Holds(t.Name)).Select(t => t.Name)], before.Attempts, before.Rejected, before.Reasons);
        return new AppScenarioResult(spec.Id, spec.Version, spec.Required, asked.Collection, spec.Intent, pinned.Identity, state, quality, reasons, findings, side.Attempts, side.Rejected, baselineKept, repair, key,
            summary, string.Join(" ", said));
    }
}
