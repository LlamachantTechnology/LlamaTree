using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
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
/// <para>What is judged is what the run approved and nothing else (<see cref="AppHeld"/>): a scenario that is not
/// exactly one of the run's references, by name, version, digest and whether it is required, or whose approval no
/// longer counts, is not judged, whatever the caller has in hand.</para>
/// <para>A delivery is gone by only when it is whole, of exactly what was asked about (<see cref="AppFreshness"/>),
/// from the driver, profile and environment registered for the scenario, reports nothing the scenario doesn't
/// expect, and did its steps in the approved order. Anything else is kept as rejected, with why.</para>
/// <para>Which goes there were, and what answered each, is the host's to say and nobody else's
/// (<see cref="AppHostGo"/>, from the session the host ran): a delivery counts only as a go the host lists for this
/// commit, tree, profile and scenario, and only when the build and the process it says answered are the ones the
/// host says answered that very go. Each go has a build of its own, so there is no one digest for a commit to hold
/// every go to. Where the host says nothing of its goes, nothing counts.</para>
/// <para>Each go of the driver is judged for itself. A go passes only when everything expected was seen and held,
/// it went to its end, what the host built and started for it answered and what it started was put away. One thing
/// seen not to be as expected, in a go that went to its end, is a failure, and stays one whatever else of that go
/// is missing. An outage is not that: where nothing came back (no status, no count) nothing was seen, and what a
/// go that didn't go to its end saw differ is shown and counts for nothing. Something else answering blocks:
/// nothing it showed is compared at all, and a pass beside it waits until a later go by the host went whole.</para>
/// <para>Goes are never merged and none is picked: the same thing holding in one and failing in another is
/// inconclusive and for a person; a failure is reproduced when two goes of their own, each answered by a process
/// of its own, saw it.</para>
/// <para>What the kind of work asks of the starting commit is applied last, by the stable names of what failed
/// (step and assertion), all of them, never by which was declared, done or delivered first. The starting commit is
/// the one the result names as its base, asked about as the baseline of the same run, and nothing else.</para>
/// <para>What an application answered is data: everything of it that is shown is bounded, with how long it was and
/// a digest of all of it, and nothing in it is left to act on whoever reads it (<see cref="Show"/>).</para>
/// </remarks>
internal static class AppJudge
{
    /// <summary>How much of one thing that was seen or expected is shown, of one reason, and of everything said of one scenario.</summary>
    public const int MaxShown = 240, MaxWhy = 1200, MaxExplanation = 8000;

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
                ? Unjudged(one, request.Target, AppReason.DuplicateScenario, $"{Count(group.Count())} scenarios were given under the name {one.Scenario.Spec.Id}: which of them is meant isn't known, so none is judged.", Held(request, one.Scenario.Spec.Id))
                : One(one, request, result.Placed.GetValueOrDefault(group.Key) ?? [], starting.Placed.GetValueOrDefault(group.Key) ?? [], result.Corrupt, starting.Corrupt));
        }
        return new AppJudgment(true, scenarios, [.. Sorted(result.Unplaced.Concat(starting.Unplaced))]);
    }

    /// <summary>
    /// What exactly a failure is a judgment of, as a recorded exception has to name it
    /// (<see cref="ScenarioFact.Key"/>): a digest of the scenario, its version and the digest of all of it, the
    /// identity it is judged under (the scenario with everything it runs with: an exception for a failure with one
    /// profile, driver or fixture never covers a failure with another), the commit the result is, every thing that failed (not the first alone) with how each stands to the starting
    /// commit (new or existing), and the starting commit with what it showed. So an exception for a defect that
    /// was there before never covers the same thing as a new regression, nor one more thing failing behind it, nor
    /// the same on another commit or another version. Being a digest it is no longer for more failing; what it is
    /// of is given beside it in words (<see cref="AppScenarioResult.KeyParts"/>), each part bounded. What was seen at
    /// a thing that failed is no part of it, by design: a 404 where a 500 was seen before, at the same name, is the
    /// same failure, and an exception recorded for the one covers the other.
    /// </summary>
    /// <param name="identity">The <see cref="AppPinned.Identity"/> it is judged under.</param>
    /// <param name="failing">What failed, by name ("step/assertion") with its <see cref="AppFindingKind"/>. A set.</param>
    /// <param name="starting">The commit the run started from, where it was looked at, with the <see cref="AppFact"/> it showed.</param>
    public static (string Key, IReadOnlyList<string> Parts) Key(string scenario, int version, string spec, string identity, string commit, IEnumerable<(string Name, string Kind)> failing, (string Commit, string State)? starting)
    {
        var failed = failing.Distinct().OrderBy(f => f.Name, StringComparer.Ordinal).ThenBy(f => f.Kind, StringComparer.Ordinal).ToList();
        var key = Canonical.Digest("appFailure", new JsonObject
        {
            ["scenario"] = scenario, ["version"] = version, ["spec"] = spec, ["identity"] = identity, ["result"] = commit,
            ["starting"] = starting is { } s ? new JsonObject { ["commit"] = s.Commit, ["state"] = s.State } : null,
            ["failing"] = new JsonArray([.. failed.Select(f => (JsonNode)new JsonObject { ["name"] = f.Name, ["kind"] = f.Kind })]),
        });
        return (key,
        [
            "scenario " + Show(scenario), "version " + Count(version), "specification " + Show(spec), "identity " + Show(identity), "result " + Show(commit),
            starting is { } from ? $"starting commit {Show(from.Commit)} {from.State}" : "starting commit not looked at",
            .. failed.Select(f => $"{Show(f.Name)} {f.Kind}"),
        ]);
    }

    /// <summary>
    /// <paramref name="text"/> as it is shown to anyone: on one line, with nothing in it left to act (a control
    /// character, or one that turns the direction of reading, is written out as its number:
    /// <see cref="AppText.Shown"/>), and no longer than <paramref name="max"/>. What is cut is followed by how
    /// long all of it was and the beginning of a digest of all of it, so that two long things that begin alike are
    /// still two. What an application answers is data, and so is what a driver says of it.
    /// </summary>
    public static string Show(string? text, int max = MaxShown)
    {
        if (text == null) return "none";
        if (text.Length <= max && AppText.Shown(text, int.MaxValue) is { } all && all.Length <= max) return all;
        return $"{AppText.Shown(text, max)} ({Count(text.Length)} characters, {Canonical.Digest("appShown", JsonValue.Create(text))[..19]})";
    }

    /// <summary>
    /// Whether what a go saw (<paramref name="actual"/>, canonical JSON) is what the approved scenario expects
    /// (<paramref name="expected"/>, canonical JSON, from <see cref="AppActions.Expected"/>), as an
    /// <see cref="AppCompare"/>. The one comparison is <see cref="AppExpect.Holds"/>; what is said here is only how
    /// each kind of thing a driver reports is given to it.
    /// <list type="bullet">
    /// <item>A reply always has a status, a page always has a number of things that matched, and what a step keeps
    /// is always something: "null" there is nothing seen (<see cref="AppCompare.NotObserved"/>), never something
    /// seen that differs. An application that didn't answer has not answered wrongly.</item>
    /// <item>"capture.NAME" holds when what was kept is a text or a number.</item>
    /// <item>For a browser, what was seen is how many things on the page matched, a whole number
    /// (<see cref="AppExpect.Whole"/>): "visible.N" holds for the count the scenario says, and for exactly one
    /// where it says none; "absent.N" holds for none. Anything else can't be compared.</item>
    /// <item>Everything else (a header, a field of the reply, a control's value, whether a control is visible or
    /// hidden) is compared by <see cref="AppExpect.Holds"/> as it is.</item>
    /// <item>Evidence writes "null" both for a field that isn't there and for one that is there as null. Where what
    /// is expected tells the two apart (<see cref="Judgeable"/>), a "null" that was seen can't be compared, and is
    /// neither held nor failed; something that is there is compared, and fails.</item>
    /// </list>
    /// </summary>
    public static string Compare(string driver, string id, string expected, string actual, IReadOnlyDictionary<string, string>? captured = null, bool absent = false)
    {
        try
        {
            using var want = JsonDocument.Parse(expected);
            using var have = JsonDocument.Parse(actual);
            var (w, h) = (want.RootElement, have.RootElement);
            static string Is(bool held) => held ? AppCompare.Held : AppCompare.Failed;
            var nothing = h.ValueKind == JsonValueKind.Null;
            if (id.StartsWith("capture.", StringComparison.Ordinal)) return nothing ? AppCompare.NotObserved : Is(h.ValueKind is JsonValueKind.String or JsonValueKind.Number);
            if (driver == AppDriverName.Browser)
            {
                if (nothing) return AppCompare.NotObserved;
                if (AppExpect.Whole(h) is not { } found || found < 0) return AppCompare.NotComparable;
                if (id.StartsWith("absent.", StringComparison.Ordinal)) return Is(found == 0);
                return Is(found == (w.ValueKind == JsonValueKind.Object && w.TryGetProperty("count", out var count) ? AppExpect.Whole(count) : 1));
            }
            if (!nothing) return Is(AppExpect.Holds(w, h, captured));
            if (driver == AppDriverName.Http && id == "status") return AppCompare.NotObserved;
            var (notThere, isNull) = (AppExpect.Holds(w, null, captured), AppExpect.Holds(w, h, captured));
            return notThere != isNull ? AppCompare.NotComparable : Is(notThere);
        }
        catch (JsonException) { return AppCompare.NotComparable; }
    }

    /// <summary>
    /// Whether <paramref name="expected"/> can be seen to hold from what evidence is able to say. It can't where
    /// it tells a field that isn't there from one that is there as null (absent, null, the type null): evidence
    /// writes "null" for both (<see cref="AppAssertion.Actual"/>), so such an expectation can fail, when something
    /// else is there, and can never be seen to hold. Running the scenario again changes nothing about that.
    /// </summary>
    public static bool Judgeable(string driver, string id, string expected)
    {
        if (driver == AppDriverName.Browser || id.StartsWith("capture.", StringComparison.Ordinal) || driver == AppDriverName.Http && id == "status") return true;
        try
        {
            using var want = JsonDocument.Parse(expected);
            using var nothing = JsonDocument.Parse("null");
            return AppExpect.Holds(want.RootElement, null, null) == AppExpect.Holds(want.RootElement, nothing.RootElement, null);
        }
        catch (JsonException) { return true; }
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
            else if (o.Evidence is { } e) placing.Unplaced.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It is of the scenario {Shown(scenario)}, which is not one that is asked about.", [AppStale.Scenario]));
            else
            {
                placing.Unplaced.Add(Reject(null, o.Invocation, AppReason.Unreadable, o.Why ?? "It can't be read.", []));
                // Read as nothing and placed by nobody: it may be of any scenario.
                if (scenario == null) placing = placing with { Corrupt = true };
            }
        }
        return placing;
    }

    /// <summary>A name or an id that came from outside, as it is shown.</summary>
    private static string Shown(string? text) => Show(text, 80);

    /// <summary>A reason in words, which may quote what came from outside: bounded, with nothing in it left to act.</summary>
    private static AppWhy Because(string code, string why) => new(code, AppText.Shown(why, MaxWhy));

    private static AppRejected Reject(string? evidence, string? invocation, string code, string why, IReadOnlyList<string> moved, IReadOnlyList<AppCompared>? differs = null) =>
        new(evidence == null ? null : Shown(evidence), invocation == null ? null : Shown(invocation), code, AppText.Shown(why, MaxWhy), moved, differs);

    private static IEnumerable<AppRejected> Sorted(IEnumerable<AppRejected> rejected) =>
        rejected.OrderBy(r => r.EvidenceId ?? "", StringComparer.Ordinal).ThenBy(r => r.InvocationId ?? "", StringComparer.Ordinal).ThenBy(r => r.Code, StringComparer.Ordinal).ThenBy(r => r.Why, StringComparer.Ordinal);

    private static string Names(IEnumerable<string> names) => string.Join(", ", names.Order(StringComparer.Ordinal));

    private static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Goes(int n) => n == 1 ? "1 go" : $"{Count(n)} goes";

    private static string Name(AppAssertion a) => a.Step + "/" + a.Id;

    private static string Digest(string? digest) => digest is { Length: > 19 } ? Shown(digest[..19]) : Shown(digest);

    // ---------------------------------------------------------------- one go

    /// <summary>What one delivery that is of what was asked comes to by itself: a go that is gone by, or why it isn't.</summary>
    private static (AppAttempt? Attempt, AppRejected? Rejected) Try(AppSpec spec, IReadOnlyList<AppExpected> expected, AppEvidence e, AppHostGo host)
    {
        (AppAttempt?, AppRejected?) No(string code, string why, IReadOnlyList<AppCompared>? differs = null) => (null, Reject(e.EvidenceId, e.InvocationId, code, why, [], differs));
        var byName = expected.ToDictionary(x => x.Step + "/" + x.Id, StringComparer.Ordinal);
        var unexpected = e.Assertions.Where(a => !byName.ContainsKey(Name(a))).Select(Name).ToList();
        if (unexpected.Count > 0)
        {
            // Still refused. What it saw of the things that are expected is compared all the same, to be shown: nobody has to guess what is behind a refusal.
            var rest = Try(spec, expected, e with { Assertions = [.. e.Assertions.Where(a => byName.ContainsKey(Name(a)))] }, host).Attempt;
            return No(AppReason.UnexpectedAssertion, $"It reports {Names(unexpected.Select(Shown))}, which the approved scenario doesn't expect. What a driver adds of its own is no evidence, and nothing else it says is gone by.",
                [.. (rest?.Assertions ?? []).Where(c => c.Result is AppCompare.Failed or AppCompare.Unconfirmed)]);
        }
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
        void Why(string code, string why) => reasons.Add(Because(code, why));
        var seen = e.Assertions.ToDictionary(Name, StringComparer.Ordinal);
        // What answered, by the host's word for this very go: the build it made for it and the process it started for it.
        var (build, process) = (host.Observed.Build, host.Observed.Process);
        var otherBuild = build != null && e.Observed.Build != null && build != e.Observed.Build;
        var otherProcess = process != null && e.Observed.Process != null && process != e.Observed.Process;
        var wrong = otherBuild || otherProcess;
        var put = e.Cleanup == AppCleanup.Complete && host.Cleanup == AppCleanup.Complete;
        // A go in which the host itself saw the application not run as it should didn't go to its end, whatever its driver says of it.
        var completion = host.Trouble != null && e.Completion == AppCompletion.Complete ? AppCompletion.Incomplete : e.Completion;
        AppAttempt Attempt(string outcome, IReadOnlyList<AppCompared> compared, bool whole = false) =>
            new(e.EvidenceId, e.InvocationId, e.Fingerprint, outcome, reasons, compared, e.Observed.Process, e.Observed.Build, wrong, host.Sequence, completion, whole);
        if (host.Trouble != null) Why(AppReason.Trouble, Troubled(host.Trouble));
        // A go whose observations are not compared at all: they are kept to be shown, and count for nothing.
        IReadOnlyList<AppCompared> Kept() => [.. expected.Select(x => seen.TryGetValue(x.Step + "/" + x.Id, out var a) ? new AppCompared(x.Step, x.Id, AppCompare.NotCounted, Show(x.Expected), Show(a.Actual), a.Outcome) : new AppCompared(x.Step, x.Id, AppCompare.Missing, Show(x.Expected), null, null))];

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
        var ended = completion == AppCompletion.Complete;
        // A request that got no reply has no status, and then nothing of that step was seen: whatever else is written for it is not something that differs.
        var silent = spec.Driver != AppDriverName.Http ? []
            : e.Assertions.Where(a => a.Id == "status" && a.Outcome != AssertionOutcome.NotObserved && a.Actual == "null").Select(a => a.Step).ToHashSet(StringComparer.Ordinal);
        var captured = new Dictionary<string, string>(StringComparer.Ordinal);
        var compared = new List<AppCompared>();
        foreach (var x in expected)
        {
            var name = x.Step + "/" + x.Id;
            if (!seen.TryGetValue(name, out var a))
            {
                compared.Add(new AppCompared(x.Step, x.Id, AppCompare.Missing, Show(x.Expected), null, null));
                Why(AppReason.MissingAssertion, $"{name} is not reported.");
                continue;
            }
            if (a.Outcome == AssertionOutcome.NotObserved)
            {
                compared.Add(new AppCompared(x.Step, x.Id, AppCompare.NotObserved, Show(x.Expected), null, a.Outcome));
                Why(AppReason.MissingAssertion, $"{name} wasn't looked at.");
                continue;
            }
            var result = silent.Contains(x.Step) ? AppCompare.NotObserved : Compare(spec.Driver, x.Id, x.Expected, a.Actual, captured);
            if (result == AppCompare.Held && x.Id.StartsWith("capture.", StringComparison.Ordinal)) captured[x.Id["capture.".Length..]] = a.Actual;
            if (result == AppCompare.NotObserved)
                Why(AppReason.MissingAssertion, silent.Contains(x.Step) ? $"{name} wasn't seen: the step {x.Step} got no reply." : $"{name} wasn't seen: nothing came back where there is always something.");
            else if (result == AppCompare.NotComparable)
                Why(AppReason.NotComparable, Judgeable(spec.Driver, x.Id, x.Expected)
                    ? $"What was seen at {name} ({Show(a.Actual)}) can't be compared with what is expected ({Show(x.Expected)}): it is not written as that kind of thing is."
                    : $"What was seen at {name} ({Show(a.Actual)}) can't be compared with what is expected ({Show(x.Expected)}): it is written in a way that doesn't say which of two things was seen.");
            // Seen to differ in a go that didn't go to its end: shown, and no failure of the application.
            else if (result == AppCompare.Failed && !ended) result = AppCompare.Unconfirmed;
            else if (result == AppCompare.Failed && a.Outcome == AssertionOutcome.Held)
                Why(AppReason.OutcomeDisagrees, $"The driver says {name} held. It saw {Show(a.Actual)}, and the approved scenario expects {Show(x.Expected)}: it failed.");
            else if (result == AppCompare.Held && a.Outcome == AssertionOutcome.Failed)
            {
                result = AppCompare.Disputed;
                Why(AppReason.OutcomeDisagrees, $"The driver says {name} failed, and what it says it saw ({Show(a.Actual)}) is what the approved scenario expects: the two don't agree, so it is neither held nor failed.");
            }
            compared.Add(new AppCompared(x.Step, x.Id, result, Show(x.Expected), Show(a.Actual), a.Outcome));
        }
        if (e.Completion == AppCompletion.Incomplete) Why(AppReason.Incomplete, "It ended before its end.");
        if (e.Completion == AppCompletion.Interrupted) Why(AppReason.Interrupted, "It was stopped before its end.");
        if (host.Cleanup is AppCleanup.Failed or AppCleanup.Uncertain)
            Why(AppReason.FailedCleanup, host.Cleanup == AppCleanup.Failed ? "The host says something it started for this go is still there." : "The host doesn't know whether everything it started for this go has ended.");
        else if (!put)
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
        return (Attempt(outcome, compared, ended && put), null);
    }

    /// <summary>How the host saw the application not run as it should, in words.</summary>
    private static string Troubled(string trouble) => trouble switch
    {
        AppHostTrouble.Ended => "the host saw that the application ended while its driver was at it",
        AppHostTrouble.NotReady => "the host started the application and it never became ready",
        AppHostTrouble.Unresponsive => "the host saw the driver run out of time with the application no longer answering",
        _ => $"the host saw the application not run as it should ({Shown(trouble)})",
    } + ": by the host's own word, whatever was delivered.";

    /// <summary>
    /// What the host's go was for that is not what is asked about, in words; null when it is a go at exactly this: of
    /// this run, task and go at the task, for this purpose, of this commit and tree, by this profile, for this
    /// scenario with what it is pinned with. A go started only to look at something is a go at nothing.
    /// </summary>
    private static string? Elsewhere(AppHostGo go, AppPinned pinned, AppTarget target) =>
        go.Purpose == CheckPurpose.Diagnostic ? "it was started only to look at something. What such a go shows is for whoever asked to look, and is evidence of nothing."
        : go.RunId != target.RunId ? "it was started for another run."
        : go.TaskId != target.TaskId ? "it was started for another task of the run."
        : go.AttemptId != target.AttemptId ? "it was started for another go at the task."
        : go.Purpose != target.Purpose ? $"it was started as {Shown(go.Purpose)}, and what is asked about is the {Shown(target.Purpose)}."
        : go.Commit != target.Commit ? $"it built the commit {Shown(go.Commit)}, and {GitIds.Short(target.Commit)} is asked about."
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
        /// <summary>Where it was seen to differ and that counts for nothing: goes that didn't go to their end, and deliveries that are not gone by.</summary>
        public HashSet<string> Loose { get; } = new(StringComparer.Ordinal);
        public SortedSet<string> LooseActuals { get; } = new(StringComparer.Ordinal);
        public bool Contradicted => Held.Count > 0 && Failed.Count > 0;
        public string Actual => Some(Actuals);
        public string LooseActual => Some(LooseActuals);

        /// <summary>The first few of what was seen, each as it is shown, and how many more there were.</summary>
        private static string Some(SortedSet<string> seen) => seen.Count <= 3 ? string.Join(" or ", seen) : $"{string.Join(" or ", seen.Take(3))} or {Count(seen.Count - 3)} more";
    }

    private sealed record Side(string State, string Quality, IReadOnlyList<AppAttempt> Attempts, IReadOnlyList<AppRejected> Rejected, IReadOnlyList<AppWhy> Reasons, IReadOnlyList<Tally> Tallies, IReadOnlyList<AppHostGo> Troubles)
    {
        /// <summary>Whether the application was seen to run to the scenario's end here: a go on what the host built and started for it that went to its end, was put away, and came to something, held or failed.</summary>
        public bool Ran => Attempts.Any(Settles);
        /// <summary>The goes of this in which the host itself saw <paramref name="trouble"/>.</summary>
        public IReadOnlyList<string> In(string trouble) => [.. Troubles.Where(g => g.Trouble == trouble).Select(g => g.InvocationId)];
        public IEnumerable<Tally> Failing => Tallies.Where(t => t.Failed.Count > 0 && !t.Contradicted);
        public bool Fails(string name) => Failing.Any(t => t.Name == name);
        public bool Holds(string name) => Tallies.Any(t => t.Name == name && t.Held.Count > 0 && t.Failed.Count == 0);
    }

    /// <summary>Whether <paramref name="a"/> settles what came before it: whole, and come to something. A go that went to its end and didn't see everything settles nothing.</summary>
    private static bool Settles(AppAttempt a) => a.Whole && a.Outcome is AppFact.Passed or AppFact.Failed;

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
                rejected.Add(Reject(null, o.Invocation, AppReason.Unreadable, o.Why ?? "It can't be read.", []));
                continue;
            }
            if (e.Problem is { } problem)
            {
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.Unreadable, "It is not whole evidence. " + problem, []));
                continue;
            }
            if (o.Scenario != null && o.Scenario != e.Scenario)
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It says it is of the scenario {e.Scenario}, and the go it was delivered by was started for {o.Scenario}.", [AppStale.Scenario]));
            else if (string.IsNullOrEmpty(o.Invocation))
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.TargetUnproven, $"Whoever passed it on doesn't say which go delivered it. Which go that was is the host's to say: the id a delivery carries is its own word, and picks no go of the host's.", []));
            else if (o.Invocation != e.InvocationId)
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It says it is of the go {e.InvocationId}, and the go it was delivered by is {o.Invocation}.", []));
            else whole.TryAdd(e.Fingerprint, e);
        }

        // Of exactly what was asked about, from what is registered for the scenario, and a go as the host says it started it.
        var applies = new List<(AppEvidence Evidence, AppHostGo Host)>();
        foreach (var e in whole.Values)
        {
            // What answered is looked at for itself below, against the host's word: here only what the go was a go at.
            var fresh = AppFreshness.Of(e with { Observed = e.Observed with { Build = AnyBuild } }, need);
            if (!fresh.Applies)
            {
                var code = fresh.Changed.Any(ForeignParts.Contains) ? AppReason.Foreign : fresh.Changed.Any(RegisteredParts.Contains) ? AppReason.NotRegistered : AppReason.Stale;
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, code, fresh.Why!, fresh.Changed));
            }
            else if (target.Goes is not { } started)
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.TargetUnproven, $"The host doesn't say which goes it started {where}, nor what answered them: nothing says this is one of them, and what a delivery says of itself proves nothing.", []));
            else if (started.Where(g => g.InvocationId == e.InvocationId).ToList() is var listed && listed.Count == 0)
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It is of the go {e.InvocationId}, which the host didn't start for this.", []));
            else if (listed.Count > 1)
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.NotTheHosts, $"The host lists the go {e.InvocationId} {Count(listed.Count)} times: which of them this is of isn't known.", []));
            else if (Elsewhere(listed[0], pinned, target) is { } elsewhere)
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.NotTheHosts, $"The host started the go {e.InvocationId} for something else: {elsewhere}", []));
            else applies.Add((e, listed[0]));
        }

        // One go, one result; one evidence id, one content.
        var twice = applies.GroupBy(a => a.Evidence.InvocationId, StringComparer.Ordinal).Where(g => g.Count() > 1).SelectMany(g => g)
            .Concat(applies.GroupBy(a => a.Evidence.EvidenceId, StringComparer.Ordinal).Where(g => g.Count() > 1).SelectMany(g => g)).Distinct().ToList();
        foreach (var (e, _) in twice)
            rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.DuplicateResult, $"The go {e.InvocationId} or the evidence {e.EvidenceId} came with more than one result, and they differ: which of them was seen isn't known, so none of them is gone by.", []));

        var attempts = new List<AppAttempt>();
        foreach (var (e, host) in applies.Except(twice).OrderBy(a => a.Evidence.InvocationId, StringComparer.Ordinal).ThenBy(a => a.Evidence.EvidenceId, StringComparer.Ordinal))
        {
            var (attempt, no) = Try(spec, expected, e, host);
            if (attempt != null) attempts.Add(attempt);
            else rejected.Add(no!);
        }

        // A go again is a new go from a new fixture: two goes one process answered are not two, and neither settles anything.
        foreach (var shared in attempts.Where(a => a.Process != null).GroupBy(a => a.Process, StringComparer.Ordinal).Where(g => g.Count() > 1).ToList())
            foreach (var a in shared)
            {
                var others = Names(shared.Where(o => o != a).Select(o => o.InvocationId));
                attempts[attempts.IndexOf(a)] = a with
                {
                    Outcome = a.Outcome == AppFact.Passed ? AppFact.Inconclusive : a.Outcome,
                    Whole = false,
                    Reasons = [.. a.Reasons, Because(AppReason.ReusedProcess, $"The process that answered also answered {others}: this was no new go from a new fixture, and the two count as one.")],
                };
            }

        // What was seen counts as held or failed only from a go that went to its end, by its own word and by the host's. What differed elsewhere is kept apart, to be shown.
        var tallies = expected.Select(x => new Tally(x)).ToList();
        foreach (var a in attempts)
            foreach (var c in a.Assertions)
            {
                var tally = tallies.First(t => t.Name == c.Name);
                if (c.Result == AppCompare.Unconfirmed) { tally.Loose.Add("go:" + a.InvocationId); tally.LooseActuals.Add(c.Actual!); }
                if (a.Completion != AppCompletion.Complete || c.Result is not (AppCompare.Held or AppCompare.Failed)) continue;
                (c.Result == AppCompare.Held ? tally.Held : tally.Failed).Add(a.Process ?? "go:" + a.InvocationId);
                if (c.Result == AppCompare.Failed) tally.Actuals.Add(c.Actual!);
            }
        var kept = Sorted(rejected).ToList();
        foreach (var r in kept)
            foreach (var c in r.Differs ?? [])
            {
                var tally = tallies.First(t => t.Name == c.Name);
                tally.Loose.Add("delivery:" + r.EvidenceId);
                tally.LooseActuals.Add(c.Actual!);
            }

        var reasons = new List<AppWhy>();
        foreach (var a in attempts) reasons.AddRange(a.Reasons.Select(r => Because(r.Code, $"In the go {a.InvocationId} {where}: {r.Why}")));
        reasons.AddRange(kept.Select(r => Because(r.Code, $"{(r.EvidenceId == null ? "A delivery" : $"The evidence {r.EvidenceId}")} {where} is not gone by. {r.Why}")));

        // A go that met something else than the host started, or left something behind, says the machine was not as it should be then.
        // What passed is gone by only once a later go by the host went whole: later by the host's count of its goes, never by what was delivered when.
        // A go the host couldn't put away is one whatever was delivered for it, or wasn't, and whatever it was a go at: it is the host's own word of its own machine.
        var open = (target.Goes ?? []).Where(g => g.Cleanup != AppCleanup.Complete).Select(g => (g.InvocationId, g.Sequence))
            .Concat(attempts.Where(a => a.WrongBuild || a.Reasons.Any(r => r.Code == AppReason.FailedCleanup)).Select(a => (a.InvocationId, a.Sequence)))
            .Where(g => !attempts.Any(b => Settles(b) && b.Sequence > g.Sequence))
            .Select(g => g.InvocationId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        // Where the host itself saw the application not run as it should, in goes that are goes at this.
        var troubles = (target.Goes ?? []).Where(g => g.Trouble != null && Elsewhere(g, pinned, target) == null)
            .GroupBy(g => g.InvocationId, StringComparer.Ordinal).Where(g => g.Count() == 1).Select(g => g.Single()).OrderBy(g => g.InvocationId, StringComparer.Ordinal).ToList();
        foreach (var g in troubles.Where(g => !attempts.Any(a => a.InvocationId == g.InvocationId)))
            reasons.Add(Because(AppReason.Trouble, $"In the go {g.InvocationId} {where}: {Troubled(g.Trouble!)}"));

        var contradicted = tallies.Where(t => t.Contradicted).ToList();
        var disputed = attempts.Any(a => a.Assertions.Any(c => c.Result == AppCompare.Disputed));
        var untrusted = corrupt || disputed || kept.Any(r => Untrusted.Contains(r.Code));
        string state;
        if (contradicted.Count > 0)
        {
            state = AppFact.Inconclusive;
            reasons.Add(Because(AppReason.Contradictory, $"{Names(contradicted.Select(t => t.Name))} held in one go and failed in another {where}, on the same build and the same scenario. Neither go is picked: a person has to look at why they differ."));
        }
        else if (attempts.Any(a => a.Outcome == AppFact.Failed)) state = AppFact.Failed;
        else if (attempts.Any(a => a.Outcome == AppFact.Passed))
        {
            state = untrusted || open.Count > 0 ? AppFact.Inconclusive : AppFact.Passed;
            if (corrupt) reasons.Add(Because(AppReason.Unattributed, $"Something delivered {where} can't be read and names no scenario: it may be of this one, so the go that passed is not all that is known."));
            if (open.Count > 0)
                reasons.Add(Because(AppReason.Unsuperseded, $"In the go {Names(open)} {where} something else answered than the host started, or something it started was left: and no later go by the host went to its end, on what the host built and started for it, with everything put away, and came to something. What passed beside it is not gone by until one does."));
        }
        else if (attempts.Any(a => a.Outcome == AppFact.Inconclusive) || untrusted || troubles.Count > 0 || kept.Any(r => r.Code is AppReason.NotRegistered or AppReason.TargetUnproven or AppReason.NotTheHosts)) state = AppFact.Inconclusive;
        else if (attempts.Count > 0) state = AppFact.Cancelled;
        else if (kept.Any(r => r.Code == AppReason.Stale)) state = AppFact.Stale;
        else
        {
            state = AppFact.Pending;
            reasons.Add(Because(AppReason.MissingEvidence, $"Nothing that is of it was delivered {where}."));
        }

        // What the state rests on, and what that is worth.
        var rests = attempts.Where(a => a.Outcome == state).ToList();
        var quality = attempts.Count == 0 ? (kept.Count > 0 && state == AppFact.Inconclusive ? AppEvidenceQuality.Unreliable : AppEvidenceQuality.None)
            : state is AppFact.Inconclusive or AppFact.Cancelled ? AppEvidenceQuality.Unreliable
            : rests.Any(a => a.Assertions.All(c => c.Result is AppCompare.Held or AppCompare.Failed) && a.Reasons.All(r => r.Code == AppReason.OutcomeDisagrees)) ? AppEvidenceQuality.Complete
            : AppEvidenceQuality.Incomplete;
        return new Side(state, quality, attempts, kept, reasons, tallies, troubles);
    }

    // ---------------------------------------------------------------- one scenario

    /// <summary>The step a finding that the application itself doesn't run is named by ("application/ended"). A scenario may have a step of this name, and nothing a driver is asked to see there is called as an <see cref="AppHostTrouble"/> is (status, capture.x, json.x and the like), so the two names never meet.</summary>
    private const string Application = "application";
    /// <summary>In how many goes of their own something has to be seen before it is a finding a repair is given for.</summary>
    private const int Enough = 2;

    private static string IntentText(string intent) => intent switch { AppIntent.BugFix => "bug fix", AppIntent.Refactor => "refactor", _ => "feature" };

    private static string Head(AppSpec spec, AppTarget target, string state, bool required) =>
        $"{Shown(spec.Id)} version {Count(spec.Version)} ({IntentText(spec.Intent)}, {(required ? "required" : "optional")}) {Verb(state)} on the {Shown(target.Purpose)} {Shown(GitIds.Short(target.Commit))}.";

    private static string Bound(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    /// <summary>The run's references to the scenario called <paramref name="id"/>; none where the run says nothing.</summary>
    private static IReadOnlyList<AppHeld> Held(AppJudgeRequest request, string id) => [.. (request.Approved ?? []).Where(h => h.Id == id)];

    /// <summary>What keeps <paramref name="spec"/> from being one the run approved, in words; null when it is exactly one of them.</summary>
    private static string? Unapproved(AppJudgeRequest request, AppPinned pinned)
    {
        var spec = pinned.Spec;
        if (request.Approved == null) return "The run doesn't say which scenarios it approved, so nothing says this is one of them.";
        var held = Held(request, spec.Id);
        return held.Count == 0 ? $"{Shown(spec.Id)} is not a scenario the run approved."
            : held.Count > 1 ? $"The run's references name {Shown(spec.Id)} more than once: which of them is meant isn't known."
            : held[0].Version != spec.Version ? $"The run approved version {Count(held[0].Version)} of {Shown(spec.Id)}, and what was asked about is version {Count(spec.Version)}."
            : held[0].Digest != spec.Digest || held[0].Required != spec.Required ? $"The run approved other content under the name {Shown(spec.Id)} and the version {Count(spec.Version)} than what was asked about: it is not the scenario that was approved."
            : held[0].Identity == null ? $"The run recorded nothing of what it was approved to run with (profile, driver, fixture), so nothing says what was asked about is that. An approval kept before that was noted is not judged on: {Shown(spec.Id)} is approved again first."
            : held[0].Identity != pinned.Identity ? $"The run recorded that {Shown(spec.Id)} was approved to run with something else (another profile, driver or fixture) than what is asked about. Nothing seen with anything else counts for it."
            : pinned.Identity != AppPinned.IdentityOf(spec.Digest, pinned.Environment) ? $"What {Shown(spec.Id)} is said to be pinned with is not what its identity is of: it is not the scenario the run approved to run with something else, nor any other."
            : held[0].Voided ? "Its approval no longer counts: whoever approved it has since been given the change to write. It stays what it was, and it is not judged until someone who may approves it again."
            : null;
    }

    /// <summary>A scenario nothing is judged of, and why. It is as required as the run says, never as the caller's copy says.</summary>
    private static AppScenarioResult Unjudged(AppAsked asked, AppTarget target, string code, string why, IReadOnlyList<AppHeld> held)
    {
        var spec = asked.Scenario.Spec;
        var required = spec.Required || held.Any(h => h.Required);
        var repair = new AppRepair(false, AppRepairCode.Infrastructure, "Nothing was judged, so there is nothing to repair: this is for whoever set the scenario up.", [], false);
        var said = AppText.Shown(why, MaxWhy);
        return new AppScenarioResult(spec.Id, spec.Version, required, AppCollection.Of(spec.Id), spec.Intent, asked.Scenario.Identity, AppFact.Inconclusive, AppEvidenceQuality.None, [new AppWhy(code, said)], [], [], [], null, repair, null,
            said, $"{Head(spec, target, AppFact.Inconclusive, required)} {said} {repair.Why}");
    }

    /// <summary>What keeps <paramref name="starting"/> from being the commit <paramref name="target"/> was made from, in words; null when it is that.</summary>
    private static string? Unbound(AppTarget starting, AppTarget target)
    {
        if (starting.Problem is { } unsaid) return "What was given as the commit the run started from is not an identity. " + unsaid;
        var detail = starting.RunId != target.RunId ? "it was asked about for another run."
            : starting.Purpose != CheckPurpose.Baseline ? $"it was asked about as {Shown(starting.Purpose)}, not as the baseline."
            : starting.Commit != target.Base ? "it is another commit."
            : null;
        return detail == null ? null
            : $"What was given as the commit the run started from ({Shown(GitIds.Short(starting.Commit))}) is not the commit the result was made from ({Shown(GitIds.Short(target.Base))}), asked about as the baseline of this run: {detail} What it showed says nothing here.";
    }

    private static AppScenarioResult One(AppAsked asked, AppJudgeRequest request, IReadOnlyList<AppObservation> observations, IReadOnlyList<AppObservation> baseline, bool corrupt, bool baseCorrupt)
    {
        var (pinned, target) = (asked.Scenario, request.Target);
        var spec = pinned.Spec;
        var held = Held(request, spec.Id);
        if (!spec.Pinned || spec.Problem != null || AppActions.Expected(spec).Count == 0)
            return Unjudged(asked, target, AppReason.NotApproved, "The scenario is not pinned and approved as its driver can be given it, so no evidence can be of it.", held);
        if (Unapproved(request, pinned) is { } unapproved) return Unjudged(asked, target, AppReason.NotApproved, unapproved, held);
        if (target.Problem is { } unsaid) return Unjudged(asked, target, AppReason.TargetNotSaid, "What was asked about is not an identity. " + unsaid, held);
        var environment = pinned.Environment;
        var side = Look(pinned, environment, target, observations, corrupt, "on the result");
        var unbound = request.Starting == null ? null : Unbound(request.Starting, target);
        var before = request.Starting != null && unbound == null ? Look(pinned, environment, request.Starting, baseline, baseCorrupt, "on the commit the run started from") : null;
        var unavailable = request.Availability?.FirstOrDefault(r => r.Scenario == spec.Id && r.Version == spec.Version && r.Digest == spec.Digest && r.State == AppAvailable.Unavailable);
        // What the scenario expects that evidence has no way to say was seen.
        var blind = AppActions.Expected(spec).Where(x => !Judgeable(spec.Driver, x.Id, x.Expected)).Select(x => x.Step + "/" + x.Id).ToList();

        // Each failure and each thing put right by its name, in the approved order: all of them on both sides.
        var findings = new List<AppFinding>();
        foreach (var t in side.Tallies)
        {
            var there = before?.Tallies.First(b => b.Name == t.Name);
            var failedThere = there is { Contradicted: false, Failed.Count: > 0 };
            if (t.Failed.Count > 0 && !t.Contradicted)
                findings.Add(new AppFinding(t.Expected.Step, t.Expected.Id, failedThere ? AppFindingKind.Existing : AppFindingKind.New, Show(t.Expected.Expected), t.Actual, failedThere ? there!.Actual : null, t.Failed.Count));
            else if (failedThere && t.Held.Count > 0 && t.Failed.Count == 0)
                findings.Add(new AppFinding(t.Expected.Step, t.Expected.Id, AppFindingKind.Corrected, Show(t.Expected.Expected), null, there!.Actual, t.Held.Count));
            else if (t.Failed.Count == 0 && t.Loose.Count > 0)
                findings.Add(new AppFinding(t.Expected.Step, t.Expected.Id, AppFindingKind.Unconfirmed, Show(t.Expected.Expected), t.LooseActual, null, t.Loose.Count));
        }
        // An application the host itself saw not run, the same way in go after go: a finding against the result where it is seen to run on the
        // commit the run started from, something that was there before where the host saw the same there, and otherwise trouble like any other.
        // Never by a delivery's word: a driver that says it was cut short says nothing of why.
        var down = new List<(string Trouble, IReadOnlyList<string> Goes, IReadOnlyList<string> There)>();
        foreach (var trouble in AppHostTrouble.All)
        {
            var (goes, there) = (side.In(trouble), before?.In(trouble) ?? []);
            if (goes.Count < Enough) continue;
            if (there.Count >= Enough) down.Add((trouble, goes, there));
            else if (there.Count == 0 && before?.Ran == true) down.Add((trouble, goes, []));
        }
        // A go that ran to the end and held beside goes in which the application went down: two things that don't agree.
        var ranToo = down.Count > 0 && side.Attempts.Any(a => a.Outcome == AppFact.Passed);
        if (!ranToo)
            findings.InsertRange(0, down.Select(d => new AppFinding(Application, d.Trouble, d.There.Count > 0 ? AppFindingKind.Existing : AppFindingKind.New,
                "the application runs to the end of the scenario", Troubled(d.Trouble), d.There.Count > 0 ? Troubled(d.Trouble) : null, d.Goes.Count)));
        var fresh = findings.Where(f => f.Kind == AppFindingKind.New).ToList();
        var old = findings.Where(f => f.Kind == AppFindingKind.Existing).ToList();

        var state = side.State;
        var reasons = side.Reasons.ToList();
        void Why(string code, string why) => reasons.Add(Because(code, why));
        if (unbound != null) Why(AppReason.BaselineMissing, unbound);
        if (unavailable != null && side.Attempts.Count == 0)
        {
            state = AppFact.Inconclusive;
            reasons.RemoveAll(r => r.Code == AppReason.MissingEvidence);
            Why(AppReason.UnsupportedEnvironment, unavailable.Why ?? $"The {spec.Driver} driver is not on this machine in the version {spec.Id} was approved with.");
        }
        var (downNew, downOld) = (down.Where(d => d.There.Count == 0).ToList(), down.Where(d => d.There.Count > 0).ToList());
        var stopped = !ranToo && downNew.Count > 0;
        var stoppedBefore = !ranToo && !stopped && downOld.Count > 0 && state != AppFact.Failed;
        if (ranToo)
        {
            state = AppFact.Inconclusive;
            Why(AppReason.Contradictory, $"The application ran to the end of the scenario and held in {Names(side.Attempts.Where(a => a.Outcome == AppFact.Passed).Select(a => a.InvocationId))}, and in {Names(down.SelectMany(d => d.Goes))} it didn't run: {string.Join(" ", down.Select(d => Troubled(d.Trouble)))} Neither is picked: a person has to look at why they differ.");
        }
        else if (stopped || stoppedBefore)
        {
            // What each of those goes says for itself is said once, here, for all of them.
            if (side.Troubles.All(g => down.Any(d => d.Trouble == g.Trouble))) reasons.RemoveAll(r => r.Code == AppReason.Trouble);
            reasons.RemoveAll(r => r.Code == AppReason.MissingEvidence);
            state = stopped ? AppFact.Failed : AppFact.Inconclusive;
            foreach (var d in downNew)
                Why(AppReason.DoesNotRun, $"In {Goes(d.Goes.Count)} on the result ({Names(d.Goes)}) {Troubled(d.Trouble)} On the commit the run started from it ran to the end of the scenario, and the host saw nothing of the kind there: the application doesn't run with this change.");
            if (stoppedBefore)
                Why(AppReason.PreexistingFailure, $"In {Goes(downOld.Sum(d => d.Goes.Count))} on the result ({Names(downOld.SelectMany(d => d.Goes))}) {string.Join(" ", downOld.Select(d => Troubled(d.Trouble)))} The host saw the same on the commit the run started from too ({Names(downOld.SelectMany(d => d.There))}): nothing new came with this change, and the application didn't run before it either.");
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
        // A refactor whose only failures were there before: no failure of this change, and no pass. The scenario asks to keep something that was never there.
        var onlyOld = side.State == AppFact.Failed && spec.Intent == AppIntent.Refactor && fresh.Count == 0 && old.Count > 0;
        if (onlyOld)
        {
            state = AppFact.Inconclusive;
            Why(AppReason.PreexistingFailure, $"Everything that fails on the result ({Names(old.Select(f => f.Name))}) failed on the commit the run started from too: nothing new came with this change, and the scenario describes no behaviour to keep. Change the scenario (a new version), or call the work a bug fix.");
        }
        // What can't be seen to hold can't pass, by any number of goes: said for what it is, before anything is run and after.
        var unjudgeable = blind.Count > 0 && state != AppFact.Failed && !onlyOld && !stoppedBefore && !ranToo;
        if (unjudgeable)
        {
            state = AppFact.Inconclusive;
            reasons.RemoveAll(r => r.Code == AppReason.MissingEvidence);
            Why(AppReason.NotComparable, $"{Names(blind)} expects something that tells a field that isn't there from one that is there as null, and evidence writes both the same way: the scenario can't be judged as it is written, until evidence can say which of the two was seen. Running it again changes nothing.");
        }

        // ---- whether a repair may be given it: only a failure the change owes, on the right build, seen twice ----
        // A refactor owes what is new, and new is known only where the starting commit was seen to hold it; a bug fix and a feature owe every failure.
        var owed = spec.Intent == AppIntent.Refactor ? fresh : [.. fresh, .. old];
        // That the application doesn't run is new only where it was seen to run before, whatever the kind of work: it is owed and proven as it stands.
        var proven = spec.Intent == AppIntent.Refactor ? [.. owed.Where(f => f.Step == Application || before?.Holds(f.Name) == true)] : owed;
        var twice = proven.Where(f => f.Seen >= 2).Select(f => f.Name).ToList();
        AppRepair Repair(bool eligible, string code, string why, bool retry = false) => new(eligible, code, why, eligible ? twice : [], retry);
        bool Has(string code) => reasons.Any(r => r.Code == code);
        var repair = state switch
        {
            AppFact.Passed => Repair(false, AppRepairCode.NothingFailed, "Nothing failed: there is nothing to repair."),
            AppFact.Failed when !spec.Required => Repair(false, AppRepairCode.Optional, "The scenario is optional: it warns, and a person looks. No repair is started for it."),
            AppFact.Failed when proven.Count == 0 => Repair(false, AppRepairCode.Baseline, "No repair is started yet: whether the failure is new isn't known until the scenario is seen to hold on the commit the run started from.", true),
            AppFact.Failed when twice.Count == 0 => Repair(false, AppRepairCode.Repeat, "No repair is started yet: the failure was seen in one go. It has to be seen again, in a new go from a new fixture, before a writer is given it.", true),
            AppFact.Failed => Repair(true, AppRepairCode.Eligible, $"A bounded repair may be given it: {Names(twice)} failed on the build that was asked about, in two goes of their own, and the change owes it."),
            AppFact.Stale => Repair(false, AppRepairCode.Stale, "No repair is started: what there is, is of something that has changed since. The scenario is to be run on what is asked about now.", true),
            AppFact.Cancelled => Repair(false, AppRepairCode.Cancelled, "No repair is started: the go was stopped, which says nothing of the application."),
            AppFact.Pending => Repair(false, baselineNeeded ? AppRepairCode.Baseline : AppRepairCode.Pending, baselineNeeded ? "No repair is started: the scenario is to be run on the commit the run started from first." : "No repair is started: nothing has been seen yet.", baselineNeeded),
            _ when stoppedBefore => Repair(false, AppRepairCode.ExistingDefect, "No repair is started, and running it again changes nothing: the application didn't run before this change either, and that alone is no regression of it."),
            _ when onlyOld => Repair(false, AppRepairCode.ExistingDefect, "No repair is started, and running it again changes nothing: what fails failed before this change, and an old failure alone is no regression of it."),
            _ when unjudgeable => Repair(false, AppRepairCode.NotJudgeable, "No repair is started, and running it again changes nothing: this is for whoever designs the scenario, which has to expect something that can be seen (a new version)."),
            _ when Has(AppReason.Contradictory) => Repair(false, AppRepairCode.Contradictory, "No repair is started: the goes don't agree, and a person has to look at why before anyone is asked to change the code."),
            _ when unavailable != null && side.Attempts.Count == 0 => Repair(false, AppRepairCode.DriverUnavailable, "No repair is started: the driver isn't on this machine, which is nothing a writer can put right. The scenario stays required."),
            _ when side.Attempts.Any(a => a.WrongBuild) => Repair(false, AppRepairCode.WrongBuild, "No repair is started: another build answered, which shows nothing of the one asked about. The scenario is to be run again, in a new go, against the build that was asked about.", true),
            _ when baselineNeeded || Has(AppReason.BugNotShown) || Has(AppReason.BaselineFailing) => Repair(false, AppRepairCode.Baseline, "No repair is started: nothing failed on the result. What the commit the run started from shows is what is in question.", baselineNeeded),
            _ => Repair(false, AppRepairCode.Infrastructure, "No repair is started: this is trouble with what runs the test, never a writer's work. It may be run again, only as a new go from a new fixture.", true),
        };

        var quality = stopped && side.State != AppFact.Failed ? AppEvidenceQuality.Complete : state == side.State || side.State == AppFact.Passed || onlyOld ? side.Quality : AppEvidenceQuality.None;
        var first = fresh.FirstOrDefault() ?? old.FirstOrDefault();
        var key = state == AppFact.Failed && first != null
            ? Key(spec.Id, spec.Version, spec.Digest, pinned.Identity, target.Commit, [.. fresh.Concat(old).Select(f => (f.Name, f.Kind))], before == null ? null : (request.Starting!.Commit, before.State))
            : ((string Key, IReadOnlyList<string> Parts)?)null;

        // ---- in words: the same for the same facts ----
        string Kind(AppFinding f) => f.Step == Application ? (f.Kind == AppFindingKind.Existing ? "the host saw the same on the commit the run started from too" : "new with this change: on the commit the run started from it ran to the end of the scenario")
            : f.Kind == AppFindingKind.Existing ? $"it failed on the commit the run started from too ({f.Before} was seen there)"
            : before?.Holds(f.Name) == true ? "new with this change: it held on the commit the run started from"
            : "nothing shows it failing on the commit the run started from";
        var said = new List<string> { Head(spec, target, state, spec.Required) };
        foreach (var f in findings)
            said.Add(f.Step == Application ? $"In {Goes(f.Seen)} on the result {f.Actual} {Kind(f)}."
                : f.Kind == AppFindingKind.Corrected ? $"{f.Name} failed on the commit the run started from ({f.Before} was seen, {f.Expected} is expected) and holds on the result."
                : f.Kind == AppFindingKind.Unconfirmed ? $"At {f.Name} the approved scenario expects {f.Expected} and {f.Actual} was seen, {(f.Seen == 1 ? "once" : Count(f.Seen) + " times")}, only in a delivery that is not gone by or in a go that didn't go to its end: it is shown, and it is no failure and nothing a repair is given for."
                : $"At {f.Name} the approved scenario expects {f.Expected} and {f.Actual} was seen, in {Goes(f.Seen)}: {Kind(f)}.");
        if (state == AppFact.Passed)
            said.Add($"All {Count(side.Tallies.Count)} things it expects were seen on the build that was asked about and compared here with what was approved, in {Goes(side.Attempts.Count(a => a.Outcome == AppFact.Passed))} that went to the end and put away what was started.");
        said.AddRange(reasons.Select(r => r.Why));
        said.Add(repair.Why);
        var summary = state switch
        {
            AppFact.Failed => (first == null ? "" : fresh.Count > 0 ? $"{Count(fresh.Count)} of {Count(fresh.Count + old.Count)} failures not known before this change ({Names(fresh.Select(f => f.Name))}). " : $"Every failure was there before this change ({Names(old.Select(f => f.Name))}). ") + repair.Why,
            AppFact.Passed => "Everything it expects was seen.",
            _ => string.Join(" ", reasons.Select(r => r.Why).DefaultIfEmpty(repair.Why)),
        };
        var baselineKept = before == null ? null
            : new AppBaseline(before.State, before.Quality, [.. before.Failing.Select(t => t.Name)], [.. before.Tallies.Where(t => before.Holds(t.Name)).Select(t => t.Name)], before.Attempts, before.Rejected, before.Reasons);
        return new AppScenarioResult(spec.Id, spec.Version, spec.Required, AppCollection.Of(spec.Id), spec.Intent, pinned.Identity, state, quality, reasons, findings, side.Attempts, side.Rejected, baselineKept, repair, key?.Key,
            Bound(summary, MaxWhy * 2), Bound(string.Join(" ", said), MaxExplanation)) { KeyParts = key?.Parts ?? [] };
    }
}
