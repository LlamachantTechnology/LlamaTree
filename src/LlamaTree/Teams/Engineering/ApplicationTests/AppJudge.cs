using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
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
/// is missing. So is one that a go read and found wrong before it was cut short by its own word
/// (<see cref="AppCompletion.Incomplete"/>, where the host saw nothing go wrong itself): it was read, it is the
/// failure it is, and it is a finding when a second go shows the same, as with any failure. What such a go found
/// right never makes it a pass. An outage is not that: where nothing came back (no status, no count) nothing was
/// seen, and what a go that was stopped, or one in which the host saw the application not run as it should, saw
/// differ is shown and counts for nothing. A reply that came (its status was seen) and lacks what the scenario
/// keeps of it ("capture.NAME": not there, there as null, or no JSON at all) is a failure at that thing like any
/// other; "nothing seen" there is only the driver's own word for it (<see cref="AssertionOutcome.NotObserved"/>:
/// no whole reply, or the step was not sent) or a step with no status. Something else answering blocks: nothing it
/// showed is compared at all.</para>
/// <para>The machine is one, under the result and under the commit the run started from, and its goes are counted
/// in one count (<see cref="AppHostGo.Sequence"/>). A go is unclean when the host could not put away what it
/// started or isn't sure it did, when something else answered it than the host built and started, when the
/// driver's word for a thing and what it says it saw don't agree, or when what it delivered can't be gone by
/// (unreadable, two results, a thing the scenario doesn't expect, steps out of order). A go in which the
/// application never came up and nothing was started left nothing; but "nothing was started"
/// (<see cref="AppCleanup.NotRun"/>) of a go the host vouches went whole is a go read before its session was
/// stopped, and how that was put away is not known yet: it is unclean until the host says. So is a go of which
/// the host says so in its own word ("notYet"), or in any word that is none of <see cref="AppCleanup"/>'s: what
/// is not said to be put away is not known to be. An unclean go counts
/// against itself and against everything before it, at either commit: while there is one with no later go, at
/// the result or at the starting commit, that went to its end on what the host built and started for it, put
/// everything away and came to something (held or failed), nothing that passed and nothing that failed is gone
/// by. Both are shown, and the scenario is to be run again. So a pass needs a whole go with no unclean go after
/// it, and a failure a repair is given for needs two. A delivery that can't be read and that nobody says is of a
/// go the host lists is reported and counts against nothing. A go at something else (another scenario, another
/// run, a go only to look) that was not put away says something of this scenario only where the host says
/// something of it is still there, or where the process that answered it also answered a go of this scenario;
/// otherwise it holds nothing of this one back.</para>
/// <para>What a delivery said failed doesn't go away with it, and when it said so doesn't matter. Where a
/// delivery of a go the host lists was cut short by its own word, came with another result, reported a thing too
/// many, is not whole evidence, or can't be read at all and still calls an outcome failed somewhere in its text
/// (<see cref="AppObservation.Said"/>), that is shown (as unconfirmed, which is no failure), and a pass in
/// another go, before it or after it, is two things that don't agree: for a person, never a pass, however many
/// passes follow. What can't be read and calls nothing failed said nothing, of the scenario and of the machine:
/// its go came to nothing and is unclean, and when it came doesn't matter either. A pass needs one whole go that
/// is not that one, before it or after it, and a go that delivered a pass and such a thing is not that go. The
/// delivery is shown with the pass. The same holds for a delivery that could be read, is not gone by and calls
/// nothing failed (a thing the scenario doesn't expect, steps in another order, two results of one go). But go
/// after go of these after the last go that went whole and came to something is what a driver that fails in a way
/// it can't say would look like: at <see cref="Patience"/> of them with no whole go since, a pass is no pass
/// (<see cref="AppReason.SaidNothingSince"/>), the go that held is shown as it was, nothing is called failed, and
/// a person looks. (A go the host could not put away, one something else answered, and one whose driver's word
/// and what it saw don't agree, say something of the machine then: those count against what came
/// before them, as above.) Because a delivery that said something failed stands against a pass for good, the person the run is for can
/// set a go aside (<see cref="AppGoSetAside"/>): then nothing of it counts, and that is said.</para>
/// <para>"The application does not run" is said by the host alone (<see cref="AppHostGo.Trouble"/>), and only so:
/// the last <see cref="Enough"/> goes at the result, one after the other among all the goes the host started at
/// that commit for whatever scenario, each have the same word (it ended with no driver running, or was never
/// ready: never "other", and never what the host sees only while a driver runs, an end under the driver or an
/// application that stopped answering, since a driver can bring either about: that is no finding however often
/// it is seen, beside a go that held it is two things that don't agree, and after <see cref="Patience"/> goes it
/// is a person's, said for itself); and no earlier go at that commit was left with no go since that went whole
/// (what is in the way may be what was left). It is never said beside a go at the result that the host itself
/// vouches went as a go does (no trouble), whatever was or wasn't delivered for that go: the host saw the
/// application run and saw it not run, and that is two things that don't agree, for a person. Whose it is, is
/// asked of the starting commit, by the host's word there too. It came with this change only where a go at the
/// starting commit that is gone by ran to the scenario's end later in the host's count than the first of those
/// goes, and in no go there did the host see the application not run. Where the last <see cref="Enough"/> goes at
/// the starting commit each did not run by the host's word (the same way or another) and the host vouches for
/// none there that went whole, it did not run before either: a bug fix owes that it runs, a feature owes it only
/// for a scenario written for this run (<see cref="AppAsked.New"/>), and for anything else it is an existing
/// defect, never run again. Where the host saw it run there in one go and not run in another, the starting commit
/// shows it both ways: nothing is said to be new or to have been there, and it is for a person. Otherwise the
/// starting commit is what is run next (the repair says "baseline", and the result is not run again). A go that
/// held beside one in which the host saw the application go down is two things that don't agree, whatever the
/// kind of work and whatever the starting commit showed: for a person.</para>
/// <para>What the starting commit showed (held or failed) and the last <see cref="Enough"/> goes at the result
/// that went to their end did not see in a way that can be compared (nothing came back, it was written as no such
/// thing is, it was longer than evidence keeps) is a failure of the result at that thing. Where it was seen on the
/// result before, the goes don't agree, and it is for a person. And what fails on the result and the starting
/// commit showed both ways (held in one go, failed in another) is neither new nor old
/// (<see cref="AppFindingKind.Unsettled"/>): for a person, whatever the kind of work, and never a repair.</para>
/// <para>Nothing is run for ever, and nothing is waited for for ever. Wherever the answer is to run something
/// again or to wait for it (a failure seen once, a failure that waits for the starting commit, trouble with what
/// runs the test, the starting commit asked for), what was already spent on exactly what is waited for is
/// counted: every go the host started for it (this result, or this starting commit: the same run, task, go at
/// the task, commit, tree, profile and scenario), each once whatever was delivered for it, and every go that a
/// delivery of exactly this says it is of and the host doesn't list. At <see cref="Patience"/> the answer is a
/// person's (<see cref="AppRepairCode.NeedsPerson"/>, never run again by itself), however those goes went: a go
/// that went whole and brought no answer is one more, and nothing that happens takes the count back. Goes and
/// deliveries of anything else, an earlier commit or an earlier go at the task among them, are no part of it: a
/// run's history never moves what is asked about now toward a person. What that leaves unbounded (something that
/// is run again and never becomes a go the host lists at what is asked about, which nothing here can see) is
/// bounded by the caller's own count of how often it already ran this again or waited
/// (<see cref="AppAsked.Rounds"/>, each scenario's own, at <see cref="MostRounds"/>). The words say which it was: goes at the
/// starting commit that went to their end and never looked at what fails on the result
/// (<see cref="AppReason.NotShownBefore"/>), deliveries of goes the host doesn't list
/// (<see cref="AppReason.NotListed"/>), a driver under which the application ended or stopped answering each
/// time, or goes that together are no answer.</para>
/// <para>What refers to something an earlier step kept (<c>{"captured": name}</c>) is compared only with something
/// that was kept in that go, by a step whose keeping held; otherwise it is not compared, and never failed.</para>
/// <para>Goes are never merged and none is picked: the same thing holding in one and failing in another is
/// inconclusive and for a person; a failure is reproduced when two goes of their own, each answered by a process
/// of its own, saw it.</para>
/// <para>What the kind of work asks of the starting commit is applied last, by the stable names of what failed
/// (step and assertion), all of them, never by which was declared, done or delivered first. The starting commit is
/// the one the result names as its base, asked about as the baseline of the same run, and nothing else. It is one
/// table, whether a thing that is expected fails or the application doesn't run. Holding on the result where it
/// held before: a pass, and for a bug fix no fix shown. Holding on the result where it failed, or the application
/// did not run, before: a pass for a feature and for a bug fix (that is the bug, shown and put right), and for a
/// refactor nothing that was there to keep. Failing as before (the same thing; or the application not running,
/// in whichever way, where it did not run before either): the change's to repair only for a bug fix and for a
/// feature whose scenario was written for this run, otherwise an existing defect, shown, and not run again for.
/// Failing where it held before: the change's, whatever the kind of work. Goes that went to their end and don't
/// agree are for a person whichever of these would have made a failure.</para>
/// <para>What an application answered is data: everything of it that is shown is bounded, with how long it was and
/// a digest of all of it, and nothing in it is left to act on whoever reads it (<see cref="Show"/>). What is
/// expected or seen under a name that says it is a secret is masked as the store masks it
/// (<see cref="AppSecrets.Named"/>, <see cref="AppSecrets.View"/>): only a text is, and a judgment shows no more
/// than the store does. Each scenario is a view of its own: the same text that is not shown carries the same
/// number wherever it stands in what is shown of that scenario, so what was expected and what was seen are told
/// equal or different unread, and the numbers of one scenario say nothing of another (how many texts a scenario
/// that is held back masks is not to be read off the numbers of one that is disclosed). And a text that is
/// masked anywhere in a scenario is masked everywhere in it, also where it was seen under a name that says
/// nothing. Whether a text is masked because it is one of the scenario's secret values is decided on the texts as
/// they were delivered, never on a mask already written, so what was expected and what was seen show as the same
/// text only where they are the same. And a text an application or a worker wrote that reads as a mask begins
/// ("(not shown") is marked as written, also in other letters: it is compared after compatibility decomposition
/// (NFKD), without marks and format characters, in lower case, with every run of blanks as one space, and with a
/// fixed table of letters of other scripts that look like the Latin ones of those words. A look-alike outside
/// that table is not marked: that is the limit.</para>
/// <para>What a person decided is said wherever a decision is made from the answer. A go set aside
/// (<see cref="AppGoSetAside"/>) is said in the summary, in <see cref="AppScenarioResult.Rests"/> and in
/// <see cref="ScenarioFact.Why"/>, of a pass as of anything else ("N goes set aside by the owner's decision D"),
/// whether or not the answer would have been another without it. Several decisions on one go are a set: no text
/// depends on their order. A go the owner set aside and somebody else also named is said once, as the owner's.
/// A go answered by the process that answered a go set aside is still no new go
/// (<see cref="AppReason.ReusedProcess"/>). Setting aside a go of another scenario that left something behind
/// takes nothing away for this one, and that is said.</para>
/// <para>For a bug fix, "the starting commit did not start" is not the bug seen: it is a person's
/// (<see cref="AppReason.BugNotRun"/>), and a pass only by the owner's recorded decision of exactly that scenario
/// at exactly that starting commit (<see cref="AppStartDidNotRun"/>), which the pass then says, in the same
/// places. A bug fix whose scenario was seen to fail before is as it was. A go the host says never became ready,
/// with nothing delivered, is trouble with what runs the test like any other once a later go at the same thing
/// went whole and came to something: only what the host saw after the application was ready (it ended, it ended
/// under its driver, it stopped answering) stands beside a pass as two things that don't agree. And a failure
/// seen once is given its second go whatever went before it: what is counted against <see cref="Patience"/> there
/// is the goes since the last go that went whole.</para>
/// <para>A delivery that can't be gone by is looked through for a failure it names
/// (<see cref="AppObservation.Said"/>) by its own members where it is one whole JSON document, and as text only
/// where it is not. From text, the name given is the one in the same braces as the word, or none. What is written
/// so that it is neither (escaped letters, another encoding, single quotes) names nothing: it is shown as
/// unreadable, which holds a pass back as any unreadable delivery does, and is never read as a failure.</para>
/// <para>What whoever calls this has to keep to, for any of the above to hold:</para>
/// <list type="number">
/// <item>Goes (<see cref="AppTarget.Goes"/>) come only from what the session host vouches for, never from a worker,
/// a driver or a delivery: every go the host started at that commit for that run, in one list, those that never
/// became ready, were stopped or delivered nothing included. A go left out is a go that does not count against
/// anything.</item>
/// <item>Deliveries come only through <see cref="AppObservation.Read"/>, with the go and the scenario the host
/// itself started the driver for, never the delivery's own word for either. Evidence is never built by hand:
/// what is handed in as evidence and would not be read as a delivery is refused here as what can't be read
/// (it does not throw, and nothing of it is shown raw).</item>
/// <item><see cref="AppJudgeRequest.Approved"/> is what the run references, from the run; the scenarios
/// (<see cref="AppAsked.Scenario"/>) are what the scenario store's use of those references gives, never a file
/// read by the caller.</item>
/// <item><see cref="AppAsked.New"/> only where the run recorded that the scenario was written for this run.</item>
/// <item>The starting commit (<see cref="AppJudgeRequest.Starting"/>, <see cref="AppJudgeRequest.Baseline"/>) is
/// the same run's baseline at the commit the result names as its base, with its own goes from the same host.</item>
/// <item><see cref="AppJudgeRequest.SetAside"/> and <see cref="AppJudgeRequest.StartDidNotRun"/> only from an
/// owner's decision the run recorded, with that decision's id: never from anything a worker, a driver or an
/// application said, and never made up to get past an answer.</item>
/// <item><see cref="AppAsked.Rounds"/> is the caller's own count, for that scenario, of how often it already
/// acted on <see cref="AppNext.RunResult"/>, <see cref="AppNext.RunStarting"/> or <see cref="AppNext.Wait"/> for
/// this result. A session that never launched (the build failed, the host refused) counts: it is exactly what no
/// list of goes shows. It is 0 again for a new result (a new commit or a new go at the task) and after an owner's
/// decision that set something aside for this scenario, and for nothing else. At <see cref="MostRounds"/> no
/// answer asks for another go or to wait.</item>
/// <item>What is done next is <see cref="AppScenarioResult.Next"/> and nothing else, never a reason code, a repair
/// code or <see cref="AppRepair.Retry"/>: <see cref="AppNext.RunResult"/>, start one new go of this scenario at
/// the result, from a new fixture, and ask again with every go; <see cref="AppNext.RunStarting"/>, the same at
/// the starting commit, as the run's baseline; <see cref="AppNext.Wait"/>, start nothing, wait for what a listed
/// go is still to deliver, and ask again; <see cref="AppNext.AskPerson"/>, run nothing by itself and start no
/// repair, a person looks or decides; <see cref="AppNext.Nothing"/>, the judgment is final as it is (a pass, an
/// existing defect, an optional scenario's failure) and what is done with it is the decision's;
/// <see cref="AppNext.Repair"/>, a bounded repair may be started for <see cref="AppRepair.Assertions"/>, and its
/// result is a new result.</item>
/// <item>Whether a run was cancelled, and how long to wait, is the caller's to know and to end: a go that was
/// stopped reads here as <see cref="AppFact.Cancelled"/> with <see cref="AppNext.RunResult"/>, and one not yet
/// delivered as <see cref="AppFact.Pending"/> with <see cref="AppNext.Wait"/>, until <see cref="Patience"/> or
/// <see cref="MostRounds"/> makes either a person's. Neither is ever a pass or a failure.</item>
/// </list>
/// </remarks>
internal static class AppJudge
{
    /// <summary>How much of one thing that was seen or expected is shown, of one reason, and of everything said of one scenario.</summary>
    public const int MaxShown = 240, MaxWhy = 1200, MaxExplanation = 8000;

    /// <summary>In how many goes of their own something has to be seen before it is a finding a repair is given for.</summary>
    public const int Enough = 2;

    /// <summary>How many goes are started at one thing (a result, or a starting commit) with no answer before it is for a person, however those goes went.</summary>
    public const int Patience = 4;

    /// <summary>How often what is asked about is run again or waited for before it is for a person, whatever the goes show (<see cref="AppAsked.Rounds"/>, the caller's own count for that scenario): enough for every answer a result and its starting commit can honestly be waited for.</summary>
    public const int MostRounds = 2 * Patience;

    /// <summary>What <paramref name="request"/> comes to.</summary>
    public static AppJudgment Judge(AppJudgeRequest request)
    {
        var asked = request.Scenarios.OrderBy(a => a.Scenario.Spec.Id, StringComparer.Ordinal).ThenBy(a => a.Scenario.Spec.Version).ThenBy(a => a.Scenario.Identity, StringComparer.Ordinal).ToList();
        if (!request.Configured && asked.Count == 0) return AppJudgment.NotConfigured;
        var ids = asked.Select(a => a.Scenario.Spec.Id).ToHashSet(StringComparer.Ordinal);
        var result = Place([.. (request.Observations ?? []).Where(o => o != null).Select(AsRead)], ids);
        var starting = Place([.. (request.Baseline ?? []).Where(o => o != null).Select(AsRead)], ids);
        var scenarios = new List<AppScenarioResult>();
        foreach (var group in asked.GroupBy(a => a.Scenario.Spec.Id, StringComparer.Ordinal))
        {
            var one = group.First();
            scenarios.Add(group.Count() > 1
                ? Unjudged(one, request.Target, AppReason.DuplicateScenario, $"{Count(group.Count())} scenarios were given under the name {one.Scenario.Spec.Id}: which of them is meant isn't known, so none is judged.", Held(request, one.Scenario.Spec.Id))
                : Viewed(one, request, result.Placed.GetValueOrDefault(group.Key) ?? [], starting.Placed.GetValueOrDefault(group.Key) ?? []));
        }
        return new AppJudgment(true, scenarios, [.. Sorted(result.Unplaced.Concat(starting.Unplaced))]);
    }

    /// <summary>
    /// The view of the scenario being judged on this thread, which numbers its masked texts, and the texts that are
    /// masked somewhere in what is shown of it. Each scenario has its own: its numbers begin at 1 and say nothing of
    /// any other scenario in the same judgment, held back or not. Outside one, each thing shown is a view of its own.
    /// </summary>
    [ThreadStatic] private static AppSecrets.View? _view;
    [ThreadStatic] private static HashSet<string>? _masked;
    /// <summary>The masks the judgment of one scenario has itself put into what it shows: those are masks wherever they stand in what it says, and nothing else is.</summary>
    [ThreadStatic] private static HashSet<string>? _issued;

    /// <summary>
    /// <paramref name="o"/>, where it holds evidence, as a delivery of that evidence would be read
    /// (<see cref="AppObservation.Read"/>): evidence that was put together by hand and that no delivery would be
    /// read as (a value with a member twice, a text that is no text, a number that can't be kept) is what can't be
    /// read, with why, against the go and the scenario it was passed on for. Nothing of it is shown, compared or thrown.
    /// </summary>
    private static AppObservation AsRead(AppObservation o)
    {
        if (o.Evidence is not { } e) return o;
        string? why;
        try
        {
            // Evidence that says of itself what is wrong with it is said as that, where it is looked at.
            if (e.Problem != null) return o;
            var read = AppEvidence.Read(e.ToJson().ToJsonString());
            if (read.Value != null) return o;
            why = read.Why;
        }
        catch (Exception x) when (x is FactRefused or ArgumentException or InvalidOperationException or FormatException or JsonException or NullReferenceException) { why = x.Message; }
        return new AppObservation(null, FactProblem.Invalid, "It was not read from a delivery, and as a delivery it would not be read. " + (why ?? "It can't be read."),
            o.Scenario ?? e.Scenario, string.IsNullOrEmpty(o.Invocation) ? e.InvocationId : o.Invocation);
    }

    /// <summary><see cref="One"/>, as a view of its own.</summary>
    private static AppScenarioResult Viewed(AppAsked asked, AppJudgeRequest request, IReadOnlyList<AppObservation> observations, IReadOnlyList<AppObservation> baseline)
    {
        var (view, masked, issued) = (_view, _masked, _issued);
        try
        {
            (_view, _masked, _issued) = (new AppSecrets.View(), Masked(asked.Scenario, observations.Concat(baseline)), new HashSet<string>(StringComparer.Ordinal));
            return One(asked, request, observations, baseline);
        }
        finally { (_view, _masked, _issued) = (view, masked, issued); }
    }

    /// <summary>
    /// What exactly a failure is a judgment of, in two digests and in words.
    /// <para>The stable one (<c>Stable</c>) is of the scenario, its version and the digest of all of it, the identity
    /// it is judged under (the scenario with everything it runs with: a failure with one profile, driver or fixture
    /// is never the failure with another), and every thing that failed, by name, not the first alone. It is the same
    /// on whatever commit, and whatever the commit the run started from showed or didn't.</para>
    /// <para>The one a recorded exception names (<c>Key</c>, which is <see cref="ScenarioFact.Key"/>) is of the
    /// stable one and the commit the result is: an exception covers this failure on this commit, whatever the
    /// starting commit shows later, and neither one more thing failing behind it nor the same on another commit or
    /// another version. What the starting commit showed is no part of either: it is said beside them
    /// (<c>Parts</c>, <see cref="AppScenarioResult.KeyParts"/>, each part bounded), for whoever decides whether to
    /// bind an exception to it as well.</para>
    /// <para>What was seen at a thing that failed is no part of it, by design: a 404 where a 500 was seen before, at
    /// the same name, is the same failure, and an exception recorded for the one covers the other. Being digests
    /// they are no longer for more failing.</para>
    /// </summary>
    /// <param name="identity">The <see cref="AppPinned.Identity"/> it is judged under.</param>
    /// <param name="failing">What failed, by name ("step/assertion"). A set.</param>
    /// <param name="starting">The commit the run started from, where it was looked at, with the <see cref="AppFact"/> it showed.</param>
    public static (string Key, string Stable, IReadOnlyList<string> Parts) Key(string scenario, int version, string spec, string identity, string commit, IEnumerable<string> failing, (string Commit, string State)? starting)
    {
        var failed = failing.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var stable = Canonical.Digest("appFailure", new JsonObject
        {
            ["scenario"] = scenario, ["version"] = version, ["spec"] = spec, ["identity"] = identity,
            ["failing"] = new JsonArray([.. failed.Select(f => (JsonNode)JsonValue.Create(f))]),
        });
        return (Canonical.Digest("appFailureAt", new JsonObject { ["failure"] = stable, ["result"] = commit }), stable,
        [
            "scenario " + Show(scenario), "version " + Count(version), "specification " + Show(spec), "identity " + Show(identity),
            .. failed.Select(f => Show(f)),
            "result " + Show(commit),
            starting is { } from ? $"starting commit {Show(from.Commit)} {from.State}" : "starting commit not looked at",
        ]);
    }

    /// <summary>
    /// <paramref name="text"/> as it is shown to anyone: on one line, with nothing in it left to act (a control
    /// character, or one that turns the direction of reading, is written out as its number:
    /// <see cref="AppText.Shown"/>), and no longer than <paramref name="max"/>. What is cut is followed by how
    /// long all of it was and the beginning of a digest of all of it, so that two long things that begin alike are
    /// still two. What an application answers is data, and so is what a driver says of it; and where it holds the
    /// words a mask begins with, it is marked as written (<see cref="AppSecrets.View.Literal(string)"/>), so that
    /// nothing anyone wrote is read as a mask.
    /// </summary>
    public static string Show(string? text, int max = MaxShown) => Bounded(text == null ? null : Alike(AppSecrets.View.Literal(text)), max);

    /// <summary><paramref name="text"/> bounded as <see cref="Show(string?, int)"/> bounds it, and otherwise as it is: for what is shown masked, whose masks are masks.</summary>
    private static string Bounded(string? text, int max = MaxShown)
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
    /// seen that differs. An application that didn't answer has not answered wrongly. (This compares one thing and
    /// knows nothing of the reply it came from: where the go's delivery shows that the step was answered, a judgment
    /// reads what the step was to keep and is not there as the failure it is.)</item>
    /// <item>"capture.NAME" holds when what was kept is a text or a number.</item>
    /// <item>For a browser, what was seen is how many things on the page matched, a whole number
    /// (<see cref="AppExpect.Whole"/>): "visible.N" holds for the count the scenario says, and for exactly one
    /// where it says none; "absent.N" holds for none. Anything else can't be compared.</item>
    /// <item>Everything else (a header, a field of the reply, a control's value, whether a control is visible or
    /// hidden) is compared by <see cref="AppExpect.Holds"/> as it is.</item>
    /// <item>Evidence says of a "null" whether it is a field that is there as null or one that was looked for and
    /// was not there (<see cref="AppAssertion.Absent"/>, here <paramref name="absent"/>), and each is compared as
    /// what it is: not there holds only where the scenario expects it not to be there (<c>{"absent": true}</c>), and
    /// there as null holds where null is expected (<c>null</c>, <c>{"type": "null"}</c>). Only the evidence's own
    /// word makes it absent, and only from a driver that says it tells the two apart (<paramref name="says"/>:
    /// <see cref="AppSays.Absent"/> in <see cref="AppEvidence.Says"/>). From a driver that doesn't, a "null" is
    /// neither, and where the scenario tells the two apart it is not compared. Where there is always something
    /// (a status, a count, what a step keeps) nothing was seen, whatever is said of it.</item>
    /// <item>A text that was too long to keep is there as its beginning, with how long the whole was and its digest
    /// (<see cref="AppAssertion.Cut"/>, here <paramref name="cut"/>). Where a text is expected exactly (written
    /// plainly, by "equals", or as what an earlier step kept) it holds exactly when the expected text is as long as
    /// the whole was (in UTF-16 units), has its digest (SHA-256 of its UTF-8) and begins as what was kept begins;
    /// it fails when any of the three is not so. Anything else that can be expected of a field is settled by its
    /// being a text, and is compared with the beginning as with any text. What a step keeps is used whole by later
    /// steps, and the whole is not there: that is not compared.</item>
    /// </list>
    /// </summary>
    public static string Compare(string driver, string id, string expected, string actual, IReadOnlyDictionary<string, string>? captured = null, bool absent = false, bool says = false, AppCut? cut = null,
        IReadOnlyDictionary<string, AppCut>? cuts = null)
    {
        try
        {
            using var want = JsonDocument.Parse(expected);
            using var have = JsonDocument.Parse(actual);
            var (w, h) = (want.RootElement, have.RootElement);
            static string Is(bool held) => held ? AppCompare.Held : AppCompare.Failed;
            var nothing = h.ValueKind == JsonValueKind.Null;
            if (cut != null && h.ValueKind != JsonValueKind.String) return AppCompare.NotComparable;
            if (id.StartsWith("capture.", StringComparison.Ordinal)) return nothing ? AppCompare.NotObserved : Is(h.ValueKind is JsonValueKind.String or JsonValueKind.Number);
            if (driver == AppDriverName.Browser)
            {
                if (nothing) return AppCompare.NotObserved;
                if (AppExpect.Whole(h) is not { } found || found < 0) return AppCompare.NotComparable;
                if (id.StartsWith("absent.", StringComparison.Ordinal)) return Is(found == 0);
                return Is(found == (w.ValueKind == JsonValueKind.Object && w.TryGetProperty("count", out var count) ? AppExpect.Whole(count) : 1));
            }
            // What refers to something an earlier step kept is compared only with something that was kept: in this go, by a step whose keeping held.
            var (top, refers) = Refers(w);
            if (refers.Any(name => captured == null || !captured.ContainsKey(name))) return AppCompare.NotComparable;
            if (top != null && cuts != null && cuts.TryGetValue(top, out var keptCut))
            {
                // What was kept is a text that was cut: the same text is one that was cut the same, as long, with the same digest and the same beginning.
                if (cut == null || Exactly(w, captured) is not { } begins) return AppCompare.Failed;
                var given = h.GetString()!;
                return Is(cut.Characters == keptCut.Characters && string.Equals(cut.Sha256, keptCut.Sha256, StringComparison.Ordinal)
                    && (begins.StartsWith(given, StringComparison.Ordinal) || given.StartsWith(begins, StringComparison.Ordinal)));
            }
            if (cuts != null && refers.Any(cuts.ContainsKey)) return AppCompare.NotComparable;
            if (cut != null && Exactly(w, captured) is { } text)
                return Is(text.Length == cut.Characters && text.StartsWith(h.GetString()!, StringComparison.Ordinal)
                    && string.Equals("sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))), cut.Sha256, StringComparison.Ordinal));
            if (!nothing) return Is(AppExpect.Holds(w, h, captured));
            if (driver == AppDriverName.Http && id == "status") return AppCompare.NotObserved;
            var (notThere, isNull) = (AppExpect.Holds(w, null, captured), AppExpect.Holds(w, h, captured));
            // A driver that doesn't say it tells the two apart has said neither with its null, marked or not: where the scenario tells them apart, that is not compared.
            if (!says) return notThere != isNull ? AppCompare.NotComparable : Is(isNull);
            // Not there only by the evidence's own word, and then with nothing seen (the record refuses anything else).
            return Is(absent ? notThere : isNull);
        }
        catch (JsonException) { return AppCompare.NotComparable; }
    }

    /// <summary>
    /// The names <paramref name="expected"/> refers to of what earlier steps kept, in the order
    /// <see cref="AppExpect.Holds"/> reads it: the one it expects the whole value to be (<c>{"captured": name}</c>),
    /// and every one it names, that one and those of the fields of a list's items (<c>"where"</c>).
    /// </summary>
    private static (string? Top, IReadOnlyList<string> All) Refers(JsonElement expected)
    {
        if (expected.ValueKind != JsonValueKind.Object || expected.TryGetProperty("absent", out _) || expected.TryGetProperty("equals", out _)) return (null, []);
        if (expected.TryGetProperty("captured", out var name)) return name.ValueKind == JsonValueKind.String ? (name.GetString(), [name.GetString()!]) : (null, []);
        if (expected.TryGetProperty("items", out _) || !expected.TryGetProperty("where", out var where) || where.ValueKind != JsonValueKind.Object) return (null, []);
        return (null, [.. where.EnumerateObject().Where(f => f.Value.ValueKind == JsonValueKind.Object && f.Value.TryGetProperty("captured", out var kept) && kept.ValueKind == JsonValueKind.String)
            .Select(f => f.Value.GetProperty("captured").GetString()!)]);
    }

    /// <summary>The first name <paramref name="expected"/> refers to that nothing is kept under in <paramref name="captured"/>; null where there is none.</summary>
    private static string? Unkept(string expected, IReadOnlyDictionary<string, string>? captured)
    {
        try
        {
            using var want = JsonDocument.Parse(expected);
            return Refers(want.RootElement).All.FirstOrDefault(name => captured == null || !captured.ContainsKey(name));
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Whether what is at <paramref name="id"/> ("json.user.token", "header.authorization", "value.PasswordBox") is under a name that says it is a secret, as the store tells (<see cref="AppSecrets.Named"/>).</summary>
    private static bool Hidden(string id) => AppSecrets.Named(id[(id.IndexOf('.') + 1)..]);

    /// <summary>
    /// <paramref name="json"/>, expected (<paramref name="expected"/>) or seen at <paramref name="id"/>, as it is
    /// shown: masked exactly where the store masks it and by the store itself (<see cref="AppSecrets.View"/>, the
    /// judgment's one), and bounded like everything else (<see cref="Show"/>). The store is asked in its own
    /// shapes: what is expected, as the step's expectation it is (a field of a reply, a header or a control's
    /// value by its name, a thing looked for on a page), so a literal, an "equals", "items" and a "where" under a
    /// name that says a secret are masked and what a matcher says without a value is not; what was seen, as data
    /// under its name. Only texts are masked, and a text written to look like a mask is marked as written, by the
    /// store. Where the store changes nothing, it is shown as it was written. What is no JSON can't be looked at
    /// name by name, and is masked whole, as the store masks it (<see cref="AppSecrets.View.Shown(string?)"/>).
    /// </summary>
    private static string Show(string id, string json, bool expected)
    {
        var view = _view ?? new AppSecrets.View();
        try
        {
            if (JsonNode.Parse(json) is not { } node) return Bounded(json);
            // And a text that is masked anywhere in what is shown of the scenario is masked wherever it stands in it, whatever name it stands under there.
            var shown = MaskedToo(node, Stores(id, node, expected, view), view);
            return JsonNode.DeepEquals(shown, node) ? Bounded(json) : Issued(Bounded(shown?.ToJsonString(Relaxed) ?? "null"));
        }
        catch (JsonException) { return Issued(view.Mask(json)); }
        // What the store can't show (a member twice, a text that is no text, a number it can't keep) is shown by nobody: masked whole.
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException or FactRefused) { return Issued(view.Mask(json)); }
    }

    /// <summary>A mask as the store writes one, where nobody wrote it: not after the words that mark a text as written.</summary>
    private static readonly Regex AMask = new(@"(?<!\(as written: )\(not shown #[0-9]+, (?:empty|1 character|[0-9]+ characters)(?:, has blanks)?\)", RegexOptions.CultureInvariant);


    /// <summary><paramref name="shown"/>, which the store has masked and marked, with the masks in it kept as the ones this judgment gave out.</summary>
    private static string Issued(string shown)
    {
        if (_issued is { } issued)
            foreach (Match m in AMask.Matches(shown)) issued.Add(m.Value);
        return shown;
    }

    /// <summary>
    /// <paramref name="said"/>, which is put together of what the judgment says, what it shows masked and what
    /// others wrote, with everything in it that begins as a mask does and is no mask this judgment gave out marked
    /// as written, as <see cref="AppSecrets.View.Literal(string)"/> marks it. What is marked already stays as it
    /// is, so saying it again in another sentence marks nothing twice. (A text someone wrote that is, letter for
    /// letter, a mask given out here is marked where it is put in: see where a delivery's own words are quoted.)
    /// </summary>
    private static string Written(string said) =>
        Alike(said, at => _issued is { } issued && issued.Any(mask => string.CompareOrdinal(said, at, mask, 0, mask.Length) == 0));

    private const string Begins = "(not shown", AsWritten = "(as written: ";

    /// <summary>Letters of other scripts that read as one of the letters a mask begins with, and brackets that read as its bracket: by no means all there are.</summary>
    private static readonly Dictionary<char, char> ReadsAs = new()
    {
        ['\u043E'] = 'o', ['\u03BF'] = 'o', ['\u0585'] = 'o', ['\u1D0F'] = 'o', ['0'] = 'o',
        ['\u0578'] = 'n', ['\u057C'] = 'n', ['\u0274'] = 'n', ['\u03B7'] = 'n',
        ['\u0442'] = 't', ['\u03C4'] = 't', ['\u1D1B'] = 't',
        ['\u0455'] = 's', ['\uA731'] = 's', ['\u0282'] = 's',
        ['\u04BB'] = 'h', ['\u0570'] = 'h', ['\u029C'] = 'h', ['\u043D'] = 'h',
        ['\u051D'] = 'w', ['\u0461'] = 'w', ['\u1D21'] = 'w', ['\u0448'] = 'w',
        ['\u2768'] = '(', ['\u276A'] = '(', ['\u27EE'] = '(', ['\u2985'] = '(', ['\uFD3E'] = '(',
    };

    /// <summary>
    /// <paramref name="text"/> with "(as written: " put before every place where it reads as a mask begins, in
    /// whatever letters: compared after each character is taken apart as far as it goes (compatibility
    /// decomposition, so a bracket or a letter of full width, a letter with a mark on it or in a circle is its plain
    /// one), with marks and characters that aren't seen left out, capitals as small letters, every kind of blank as
    /// one space, and the letters and brackets of <see cref="ReadsAs"/> as what they read as. A place already
    /// marked is left, so marking twice marks once; and so is one <paramref name="mask"/> says is a mask (by where
    /// it begins in the text). The limit: a look-alike made of a letter that is not in that table, or drawn with
    /// something that is no letter at all, is not found.
    /// </summary>
    private static string Alike(string text, Func<int, bool>? mask = null)
    {
        if (text.Length < Begins.Length) return text;
        var folded = new StringBuilder(text.Length);
        var from = new List<int>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var parts = char.IsSurrogate(c) || c < '\u0080' ? c.ToString() : c.ToString().Normalize(NormalizationForm.FormKD);
            foreach (var part in parts)
            {
                if (char.GetUnicodeCategory(part) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format) continue;
                var one = char.IsWhiteSpace(part) || AppText.Blank(part) ? ' ' : char.ToLowerInvariant(part);
                // Blanks one after the other are one.
                if (one == ' ' && folded.Length > 0 && folded[^1] == ' ') continue;
                folded.Append(ReadsAs.GetValueOrDefault(one, one));
                from.Add(i);
            }
        }
        var all = folded.ToString();
        if (!all.Contains(Begins, StringComparison.Ordinal)) return text;
        var marked = new StringBuilder(text.Length + AsWritten.Length);
        var done = 0;
        for (var found = all.IndexOf(Begins, StringComparison.Ordinal); found >= 0; found = all.IndexOf(Begins, found + 1, StringComparison.Ordinal))
        {
            var at = from[found];
            if (at < done) continue;
            var already = at >= AsWritten.Length && string.CompareOrdinal(text, at - AsWritten.Length, AsWritten, 0, AsWritten.Length) == 0;
            if (already || mask?.Invoke(at) == true) continue;
            marked.Append(text, done, at - done).Append(AsWritten);
            done = at;
        }
        return marked.Append(text, done, text.Length - done).ToString();
    }

    /// <summary>
    /// <paramref name="shown"/>, which is <paramref name="was"/> as the store shows it, with every text in it that
    /// the scenario's view masks somewhere (<see cref="_masked"/>) masked here too, by the same number. That is
    /// decided on the texts as they were delivered or approved (<paramref name="was"/>) and never on what the store
    /// has written in their place: a mask is not a text that was seen, and is never masked again. And a text the
    /// store left as it was that reads as a mask begins, in whatever letters, is marked as written (<see cref="Alike"/>).
    /// </summary>
    private static JsonNode? MaskedToo(JsonNode? was, JsonNode? shown, AppSecrets.View view)
    {
        switch (was, shown)
        {
            case (JsonObject a, JsonObject b) when a.Count == b.Count:
                var made = new JsonObject();
                foreach (var (name, value) in b)
                {
                    // The store writes a name as it writes a text: one that begins as a mask does is marked there.
                    var before = a.ContainsKey(name) ? name : a.Select(p => p.Key).FirstOrDefault(k => AppSecrets.View.Literal(k) == name);
                    if (before == null) return shown.DeepClone();
                    made[before == name ? Alike(name) : name] = MaskedToo(a[before], value, view);
                }
                return made;
            case (JsonArray a, JsonArray b) when a.Count == b.Count:
                return new JsonArray([.. a.Zip(b, (x, y) => MaskedToo(x, y, view))]);
            case (JsonValue a, JsonValue b) when a.GetValueKind() == JsonValueKind.String && b.GetValueKind() == JsonValueKind.String:
                var (text, now) = (a.GetValue<string>(), b.GetValue<string>());
                // Left as it was, or only marked as written: the text itself is what is asked about. Anything else is the store's mask of it.
                var asWas = now == text || now == AppSecrets.View.Literal(text);
                return !asWas ? b.DeepClone() : _masked?.Contains(text) == true ? JsonValue.Create(view.Mask(text)) : JsonValue.Create(Alike(now));
            default:
                return shown?.DeepClone();
        }
    }

    /// <summary>
    /// Every text the store masks in what is expected by <paramref name="pinned"/> and in what
    /// <paramref name="delivered"/> says was seen: found once, before anything of the scenario is shown, with a view
    /// that is thrown away, so that the numbers of the view that is shown go by what is shown and in that order.
    /// </summary>
    private static HashSet<string> Masked(AppPinned pinned, IEnumerable<AppObservation> delivered)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var spec = pinned.Spec;
        if (!spec.Pinned || spec.Problem != null) return found;
        var scratch = new AppSecrets.View();
        void Look(string id, string json, bool expected)
        {
            try
            {
                if (JsonNode.Parse(json) is { } node) Collect(node, Stores(id, node, expected, scratch), found);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException or FactRefused) { }
        }
        foreach (var x in AppActions.Expected(spec)) Look(x.Id, x.Expected, expected: true);
        foreach (var a in delivered.Select(o => o.Evidence).OfType<AppEvidence>().SelectMany(e => e.Assertions ?? []))
            if (a is { Id: not null, Actual: not null }) Look(a.Id, a.Actual, expected: false);
        return found;
    }

    /// <summary>The texts of <paramref name="was"/> that stand masked in <paramref name="shown"/>, which is the same thing as the store shows it.</summary>
    private static void Collect(JsonNode? was, JsonNode? shown, HashSet<string> found)
    {
        switch (was, shown)
        {
            case (JsonObject a, JsonObject b):
                foreach (var (name, value) in a) Collect(value, b[name], found);
                break;
            case (JsonArray a, JsonArray b) when a.Count == b.Count:
                for (var i = 0; i < a.Count; i++) Collect(a[i], b[i], found);
                break;
            case (JsonValue a, JsonValue b) when a.GetValueKind() == JsonValueKind.String && b.GetValueKind() == JsonValueKind.String:
                var (text, masked) = (a.GetValue<string>(), b.GetValue<string>());
                if (text != masked && masked.StartsWith("(not shown #", StringComparison.Ordinal) && masked.EndsWith(')')) found.Add(text);
                break;
        }
    }

    /// <summary><paramref name="node"/>, expected or seen at <paramref name="id"/>, as the store shows it in <paramref name="view"/>: asked in the store's own shapes (see <see cref="Show(string, string, bool)"/>).</summary>
    private static JsonNode? Stores(string id, JsonNode node, bool expected, AppSecrets.View view)
    {
        {
            var dot = id.IndexOf('.');
            var (kind, name) = dot < 0 ? (id, "") : (id[..dot], id[(dot + 1)..]);
            // The names the store looks at, by the kind of thing: each part of a field's path in a reply, the whole name of a header or a control.
            var secret = kind == "json" ? name.Split('.').Any(AppSecrets.Named) : Hidden(id);
            JsonNode asked = expected
                ? kind switch
                {
                    "json" => new JsonObject { ["json"] = new JsonObject { [name] = node.DeepClone() } },
                    "visible" or "absent" => new JsonObject { [kind] = new JsonArray(node.DeepClone()) },
                    _ => new JsonObject { ["headers"] = new JsonObject { [name.Length > 0 ? name : "name"] = node.DeepClone() } },
                }
                : new JsonArray(secret ? new JsonObject { ["secret"] = node.DeepClone() } : node.DeepClone());
            var all = JsonNode.Parse(view.Shown(asked.ToJsonString(Relaxed))!);
            // Back to where it was put.
            return expected
                ? kind switch { "json" => all?["json"]?[name], "visible" or "absent" => all?[kind]?[0], _ => all?["headers"]?[name.Length > 0 ? name : "name"] }
                : secret ? all?[0]?["secret"] : all?[0];
        }
    }

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>What the scenario expects at one thing, as it is shown.</summary>
    private static string Expects(AppExpected x) => Show(x.Id, x.Expected, expected: true);

    /// <summary>The text <paramref name="expected"/> expects exactly, in the order <see cref="AppExpect.Holds"/> reads it; null where it expects anything else.</summary>
    private static string? Exactly(JsonElement expected, IReadOnlyDictionary<string, string>? captured)
    {
        if (expected.ValueKind == JsonValueKind.String) return expected.GetString();
        if (expected.ValueKind != JsonValueKind.Object || expected.TryGetProperty("absent", out _)) return null;
        if (expected.TryGetProperty("equals", out var equals)) return equals.ValueKind == JsonValueKind.String ? equals.GetString() : null;
        if (!expected.TryGetProperty("captured", out var name) || name.ValueKind != JsonValueKind.String || captured == null || !captured.TryGetValue(name.GetString()!, out var kept)) return null;
        try
        {
            using var value = JsonDocument.Parse(kept);
            return value.RootElement.ValueKind == JsonValueKind.String ? value.RootElement.GetString() : null;
        }
        catch (JsonException) { return null; }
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

    private sealed record Placing(Dictionary<string, List<AppObservation>> Placed, List<AppRejected> Unplaced);

    private static Placing Place(IReadOnlyList<AppObservation> observations, HashSet<string> ids)
    {
        var placing = new Placing(new(StringComparer.Ordinal), []);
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
            // Read as nothing and placed by nobody: it is reported, and counts against no scenario and no go.
            else placing.Unplaced.Add(Reject(null, o.Invocation, AppReason.Unreadable, o.Why ?? "It can't be read.", []));
        }
        return placing;
    }

    /// <summary>A name or an id that came from outside, as it is shown.</summary>
    private static string Shown(string? text) => Show(text, 80);

    /// <summary>A reason in words, which may quote what came from outside: bounded, with nothing in it left to act.</summary>
    private static AppWhy Because(string code, string why) => new(code, AppText.Shown(Written(why), MaxWhy));

    private static AppRejected Reject(string? evidence, string? invocation, string code, string why, IReadOnlyList<string> moved, IReadOnlyList<AppCompared>? differs = null) =>
        new(evidence == null ? null : Shown(evidence), invocation == null ? null : Shown(invocation), code, AppText.Shown(Written(why), MaxWhy), moved, differs);

    private static IEnumerable<AppRejected> Sorted(IEnumerable<AppRejected> rejected) =>
        rejected.OrderBy(r => r.EvidenceId ?? "", StringComparer.Ordinal).ThenBy(r => r.InvocationId ?? "", StringComparer.Ordinal).ThenBy(r => r.Code, StringComparer.Ordinal).ThenBy(r => r.Why, StringComparer.Ordinal);

    private static string Names(IEnumerable<string> names) => string.Join(", ", names.Order(StringComparer.Ordinal));

    private static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Goes(int n) => n == 1 ? "1 go" : $"{Count(n)} goes";

    private static string Name(AppAssertion a) => a.Step + "/" + a.Id;

    /// <summary>What a go saw of one thing, as it is shown: a field that was not there is "absent", which is not the "null" of one that is there as null, and a text that was cut is its beginning with how long the whole was.</summary>
    private static string Saw(AppAssertion a) => a.Absent ? "absent"
        : a.Cut is { } cut ? $"{Show(a.Id, a.Actual, expected: false)}, the beginning of a text of {cut.Characters.ToString(CultureInfo.InvariantCulture)} characters ({Shown(cut.Sha256.Length > 19 ? cut.Sha256[..19] : cut.Sha256)})"
        : Show(a.Id, a.Actual, expected: false);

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
        IReadOnlyList<AppCompared> Kept() => [.. expected.Select(x => seen.TryGetValue(x.Step + "/" + x.Id, out var a) ? new AppCompared(x.Step, x.Id, AppCompare.NotCounted, Expects(x), Saw(a), a.Outcome) : new AppCompared(x.Step, x.Id, AppCompare.Missing, Expects(x), null, null))];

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
        // The steps a reply came to: a status that was seen.
        var answered = spec.Driver != AppDriverName.Http ? []
            : e.Assertions.Where(a => a.Id == "status" && a.Outcome != AssertionOutcome.NotObserved && a.Actual != "null").Select(a => a.Step).ToHashSet(StringComparer.Ordinal);
        // What a go read and found wrong before it was cut short was read: it counts as the failure it is, to be seen again like any. Only by the go's own
        // word that it was cut short, and only where the host saw nothing of its own: a go that was stopped, and one in which the host saw the application
        // not run as it should, say nothing of what they saw differ. What such a go found right never makes it a pass: it did not go to its end.
        var read = ended || e.Completion == AppCompletion.Incomplete && host.Trouble == null;
        var captured = new Dictionary<string, string>(StringComparer.Ordinal);
        // What a step kept of a text that was cut: its beginning is in "captured", and what the whole was is here.
        var cuts = new Dictionary<string, AppCut>(StringComparer.Ordinal);
        var compared = new List<AppCompared>();
        foreach (var x in expected)
        {
            var name = x.Step + "/" + x.Id;
            if (!seen.TryGetValue(name, out var a))
            {
                compared.Add(new AppCompared(x.Step, x.Id, AppCompare.Missing, Expects(x), null, null));
                Why(AppReason.MissingAssertion, $"{name} is not reported.");
                continue;
            }
            if (a.Outcome == AssertionOutcome.NotObserved)
            {
                compared.Add(new AppCompared(x.Step, x.Id, AppCompare.NotObserved, Expects(x), null, a.Outcome));
                Why(AppReason.MissingAssertion, $"{name} wasn't looked at.");
                continue;
            }
            var result = silent.Contains(x.Step) ? AppCompare.NotObserved
                : Compare(spec.Driver, x.Id, x.Expected, a.Actual, captured, a.Absent, Says(e), a.Cut, cuts);
            // What a step keeps of a reply, where nothing is there to keep: a reply that came (its status was seen, in this same delivery) and that the driver
            // looked through for it (its word for the thing is not "not observed") lacks it, and that is the application's answer, as wrong as any other.
            // Nothing was seen only where no reply came, the reply was not whole, or the step was not sent: the driver says "not observed" of the thing then.
            if (result == AppCompare.NotObserved && !silent.Contains(x.Step) && spec.Driver == AppDriverName.Http && x.Id.StartsWith("capture.", StringComparison.Ordinal) && answered.Contains(x.Step))
                result = AppCompare.Failed;
            if (result == AppCompare.Held && x.Id.StartsWith("capture.", StringComparison.Ordinal))
            {
                captured[x.Id["capture.".Length..]] = a.Actual;
                if (a.Cut != null) cuts[x.Id["capture.".Length..]] = a.Cut;
            }
            if (result == AppCompare.NotObserved)
                Why(AppReason.MissingAssertion, silent.Contains(x.Step) ? $"{name} wasn't seen: the step {x.Step} got no reply." : $"{name} wasn't seen: nothing came back where there is always something.");
            else if (result == AppCompare.NotComparable)
                Why(AppReason.NotComparable, Unkept(x.Expected, captured) is { } unkept
                    ? $"What was seen at {name} ({Saw(a)}) can't be compared with what is expected ({Expects(x)}): that is what an earlier step kept as {Shown(unkept)}, and nothing was kept as that in this go."
                    : Compare(spec.Driver, x.Id, x.Expected, a.Actual, captured, a.Absent, true, a.Cut, cuts) == AppCompare.NotComparable
                    ? $"What was seen at {name} ({Saw(a)}) can't be compared with what is expected ({Expects(x)}): it is not written as that kind of thing is."
                    : $"What was seen at {name} ({Saw(a)}) can't be compared with what is expected ({Expects(x)}): the scenario tells a field that isn't there from one that is there as null, and the driver doesn't say that it tells them apart, so its null is neither. A driver that does has to run it.");
            // Seen to differ in a go that didn't go to its end: shown, and no failure of the application.
            else if (result == AppCompare.Failed && !read) result = AppCompare.Unconfirmed;
            else if (result == AppCompare.Failed && a.Outcome == AssertionOutcome.Held)
                Why(AppReason.OutcomeDisagrees, $"The driver says {name} held. It saw {Saw(a)}, and the approved scenario expects {Expects(x)}: it failed.");
            else if (result == AppCompare.Held && a.Outcome == AssertionOutcome.Failed)
            {
                result = AppCompare.Disputed;
                Why(AppReason.OutcomeDisagrees, $"The driver says {name} failed, and what it says it saw ({Saw(a)}) is what the approved scenario expects: the two don't agree, so it is neither held nor failed.");
            }
            compared.Add(new AppCompared(x.Step, x.Id, result, Expects(x), Saw(a), a.Outcome));
        }
        if (e.Completion == AppCompletion.Incomplete) Why(AppReason.Incomplete, "It ended before its end.");
        if (e.Completion == AppCompletion.Interrupted) Why(AppReason.Interrupted, "It was stopped before its end.");
        if (host.Cleanup is AppCleanup.Failed or AppCleanup.Uncertain)
            Why(AppReason.FailedCleanup, host.Cleanup == AppCleanup.Failed ? "The host says something it started for this go is still there." : "The host doesn't know whether everything it started for this go has ended.");
        // Any other word than the four ("notYet", of a go the session vouches for before its stop): how it was put away is not known.
        else if (host.Cleanup is not (AppCleanup.Complete or AppCleanup.NotRun))
            Why(AppReason.FailedCleanup, "The host does not yet say how what it started for this go was put away: whether it was is not yet known.");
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
        AppHostTrouble.Ended => "the host saw that the application ended with no driver running",
        AppHostTrouble.EndedUnderDriver => "the host saw that the application ended while its driver was running, which a driver can bring about itself",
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
        /// <summary>
        /// The goes that went whole in which it wasn't seen in a way that can be compared, by the go, each with what
        /// there was of it in words: nothing came back, it was written as no such thing is, or it was longer than
        /// evidence keeps. Not where the driver can't say which of two things a null was: that is the driver's.
        /// </summary>
        public Dictionary<string, string> Unseen { get; } = new(StringComparer.Ordinal);
        public bool Contradicted => Held.Count > 0 && Failed.Count > 0;
        public bool Shown => Held.Count > 0 || Failed.Count > 0;
        public string Actual => Some(Actuals);
        public string LooseActual => Some(LooseActuals);

        /// <summary>The first few of what was seen, each as it is shown, and how many more there were.</summary>
        private static string Some(SortedSet<string> seen) => seen.Count <= 3 ? string.Join(" or ", seen) : $"{string.Join(" or ", seen.Take(3))} or {Count(seen.Count - 3)} more";
    }

    /// <param name="Goes">The goes the host started for exactly this, each listed once, in the host's count.</param>
    /// <param name="Unclean">The goes whose own delivery says the machine was not as it should be then, or can't be gone by: each with its place in the host's count.</param>
    /// <param name="Quiet">The goes that delivered something that can't be read and calls nothing failed: unclean whenever they came, and settled by a whole go that is not that one.</param>
    private sealed record Side(string State, string Quality, IReadOnlyList<AppAttempt> Attempts, IReadOnlyList<AppRejected> Rejected, IReadOnlyList<AppWhy> Reasons, IReadOnlyList<Tally> Tallies,
        IReadOnlyList<AppHostGo> Goes, IReadOnlyList<(string Go, long Sequence)> Unclean, IReadOnlyList<string> Quiet, IReadOnlyList<(string Go, long Sequence)> Said, IReadOnlyList<string> Unlisted)
    {
        /// <summary>The goes here the host itself vouches went as a go does: its driver ran to its end, in time, against the one application. The application ran then, whatever was delivered.</summary>
        public IEnumerable<AppHostGo> Whole => Goes.Where(g => g.Trouble == null);
        /// <summary>
        /// How much was started or delivered for exactly this without its coming to an answer: every go the host
        /// started for it, each once and whatever was delivered for it, and every go a delivery says it is of that
        /// the host doesn't list for it. Goes at anything else (another commit, another go at the task, another
        /// scenario) are no part of it, and nothing that happens ever makes it less.
        /// </summary>
        public int Spent => Goes.Count + Unlisted.Count;
        public IEnumerable<Tally> Failing => Tallies.Where(t => t.Failed.Count > 0 && !t.Contradicted);
        public bool Fails(string name) => Failing.Any(t => t.Name == name);
        public bool Holds(string name) => Tallies.Any(t => t.Name == name && t.Held.Count > 0 && t.Failed.Count == 0);
        /// <summary>Whether the application was seen to run to the scenario's end here: a go on what the host built and started for it that went to its end, was put away, and came to something, held or failed.</summary>
        public bool Ran => Attempts.Any(Settles);
        /// <summary>The place in the host's count of the last go that ran so; null where none did.</summary>
        public long? LastRan => Attempts.Where(Settles).Select(a => (long?)a.Sequence).Max();
    }

    /// <summary>Whether <paramref name="a"/> settles what came before it: whole, and come to something. A go that went to its end and didn't see everything settles nothing.</summary>
    private static bool Settles(AppAttempt a) => a.Whole && a.Outcome is AppFact.Passed or AppFact.Failed;

    private static readonly string[] ForeignParts = [AppStale.Run, AppStale.Task, AppStale.Purpose], RegisteredParts = [AppStale.Profile, AppStale.Driver, AppStale.Environment];
    private static readonly string[] Untrusted = [AppReason.Unreadable, AppReason.DuplicateResult, AppReason.UnexpectedAssertion, AppReason.WrongOrder, AppReason.ExpectedDiffers];
    private const string AnyBuild = "sha256:0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>
    /// Everything delivered for <paramref name="target"/> of one scenario: which deliveries are gone by, each go for
    /// itself, and what they come to together, before any rule of the kind of work and before what the machine was
    /// like is asked (both are asked once, for the result and the starting commit together).
    /// </summary>
    private static Side Look(AppPinned pinned, AppTarget target, IReadOnlyList<AppObservation> observations, string where, IReadOnlyDictionary<string, string>? asideProcesses = null)
    {
        var spec = pinned.Spec;
        var expected = AppActions.Expected(spec);
        var rejected = new List<AppRejected>();
        var need = new AppNeed(target.RunId, target.TaskId, target.AttemptId, target.Purpose, target.Commit, target.Tree, target.Base, target.Target, target.LandingId,
            spec.Id, spec.Version, spec.Digest, pinned.Environment, spec.Profile, spec.ProfileVersion ?? 0, spec.Driver, spec.DriverVersion ?? 0, AnyBuild);
        // The goes that are goes at exactly this, each listed once.
        var goes = (target.Goes ?? []).Where(g => Elsewhere(g, pinned, target) == null).GroupBy(g => g.InvocationId, StringComparer.Ordinal).Where(g => g.Count() == 1).Select(g => g.Single())
            .OrderBy(g => g.Sequence).ThenBy(g => g.InvocationId, StringComparer.Ordinal).ToList();
        // The goes that delivered something that can't be gone by, as whoever passed it on says which go that was.
        var bad = new List<string>();
        // And the goes that delivered something that can't be read and calls nothing failed: that says nothing, of the scenario or of the machine, and when it came says nothing either.
        var quiet = new List<string>();

        // The same delivery twice is one piece of evidence.
        var whole = new SortedDictionary<string, AppObservation>(StringComparer.Ordinal);
        // What a delivery that can't be gone by says failed, as far as it can be made out: by its driver's own word, which is all there is of it.
        var hearsay = new List<(string Go, IReadOnlyList<string> Names)>();
        // The goes one of whose deliveries said something failed, whatever became of that delivery.
        var said = new HashSet<string>(StringComparer.Ordinal);
        foreach (var o in observations)
        {
            if (o.Evidence is not { } e)
            {
                // Why it can't be read is said by whoever read it, and may quote it: a text someone wrote, whatever it looks like.
                rejected.Add(Reject(null, o.Invocation, AppReason.Unreadable, o.Why is { } unread ? AppSecrets.View.Literal(unread) : "It can't be read.", []));
                if (!string.IsNullOrEmpty(o.Invocation) && o.Said is { Count: > 0 } names) { bad.Add(o.Invocation); hearsay.Add((o.Invocation, names)); }
                else if (!string.IsNullOrEmpty(o.Invocation)) quiet.Add(o.Invocation);
                continue;
            }
            if (e.Problem is { } problem)
            {
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.Unreadable, "It is not whole evidence. " + AppSecrets.View.Literal(problem), []));
                if (!string.IsNullOrEmpty(o.Invocation) && e.Assertions.Where(a => a.Outcome == AssertionOutcome.Failed).Select(Name).ToList() is { Count: > 0 } failed) { bad.Add(o.Invocation); hearsay.Add((o.Invocation, failed)); }
                else if (!string.IsNullOrEmpty(o.Invocation)) quiet.Add(o.Invocation);
                continue;
            }
            if (o.Scenario != null && o.Scenario != e.Scenario)
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It says it is of the scenario {e.Scenario}, and the go it was delivered by was started for {o.Scenario}.", [AppStale.Scenario]));
            else if (string.IsNullOrEmpty(o.Invocation))
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.TargetUnproven, $"Whoever passed it on doesn't say which go delivered it. Which go that was is the host's to say: the id a delivery carries is its own word, and picks no go of the host's.", []));
            else if (o.Invocation != e.InvocationId)
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It says it is of the go {e.InvocationId}, and the go it was delivered by is {o.Invocation}.", []));
            else whole[e.Fingerprint] = o;
        }

        // Of exactly what was asked about, from what is registered for the scenario, and a go as the host says it started it.
        var applies = new List<(AppEvidence Evidence, AppHostGo Host, AppObservation From)>();
        // The goes that deliveries of exactly this say they are of, and that the host doesn't list for it.
        var unlisted = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var o in whole.Values)
        {
            var e = o.Evidence!;
            // What answered is looked at for itself below, against the host's word: here only what the go was a go at.
            var fresh = AppFreshness.Of(e with { Observed = e.Observed with { Build = AnyBuild } }, need);
            if (!fresh.Applies)
            {
                var code = fresh.Changed.Any(ForeignParts.Contains) ? AppReason.Foreign : fresh.Changed.Any(RegisteredParts.Contains) ? AppReason.NotRegistered : AppReason.Stale;
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, code, fresh.Why!, fresh.Changed));
            }
            else if (target.Goes is not { } started)
            {
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.TargetUnproven, $"The host doesn't say which goes it started {where}, nor what answered them: nothing says this is one of them, and what a delivery says of itself proves nothing.", []));
                unlisted.Add(e.InvocationId);
            }
            else if (started.Where(g => g.InvocationId == e.InvocationId).ToList() is var listed && listed.Count == 0)
            {
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.Foreign, $"It is of the go {e.InvocationId}, which the host didn't start for this.", []));
                unlisted.Add(e.InvocationId);
            }
            else if (listed.Count > 1)
            {
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.NotTheHosts, $"The host lists the go {e.InvocationId} {Count(listed.Count)} times: which of them this is of isn't known.", []));
                unlisted.Add(e.InvocationId);
            }
            else if (Elsewhere(listed[0], pinned, target) is { } elsewhere)
            {
                rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.NotTheHosts, $"The host started the go {e.InvocationId} for something else: {elsewhere}", []));
                unlisted.Add(e.InvocationId);
            }
            else applies.Add((e, listed[0], o));
        }

        // One go, one result; one evidence id, one content.
        var twice = applies.GroupBy(a => a.Evidence.InvocationId, StringComparer.Ordinal).Where(g => g.Count() > 1).SelectMany(g => g)
            .Concat(applies.GroupBy(a => a.Evidence.EvidenceId, StringComparer.Ordinal).Where(g => g.Count() > 1).SelectMany(g => g)).Distinct().ToList();
        foreach (var (e, host, _) in twice)
        {
            // None of them is gone by. What each saw differ is compared all the same, to be shown: a failure doesn't go away by being delivered beside something else.
            var (tried, refused) = Try(spec, expected, e, host);
            IReadOnlyList<AppCompared> differs = [.. (tried?.Assertions ?? refused?.Differs ?? []).Where(c => c.Result is AppCompare.Failed or AppCompare.Unconfirmed).Select(c => c with { Result = AppCompare.Unconfirmed })];
            rejected.Add(Reject(e.EvidenceId, e.InvocationId, AppReason.DuplicateResult, $"The go {e.InvocationId} or the evidence {e.EvidenceId} came with more than one result, and they differ: which of them was seen isn't known, so none of them is gone by.", [], differs));
            // Two results that call nothing failed say nothing, like what can't be read: when they came doesn't matter.
            if (differs.Count > 0) { bad.Add(e.InvocationId); said.Add(e.InvocationId); }
            else quiet.Add(e.InvocationId);
        }

        var attempts = new List<AppAttempt>();
        var from = new Dictionary<string, AppObservation>(StringComparer.Ordinal);
        foreach (var (e, host, o) in applies.Except(twice).OrderBy(a => a.Evidence.InvocationId, StringComparer.Ordinal).ThenBy(a => a.Evidence.EvidenceId, StringComparer.Ordinal))
        {
            var (attempt, no) = Try(spec, expected, e, host);
            if (attempt != null)
            {
                attempts.Add(attempt);
                from[attempt.InvocationId] = o;
            }
            else
            {
                rejected.Add(no!);
                // A thing too many or steps in another order, with nothing called failed: read, not gone by, and saying nothing of the machine.
                if (no!.Differs is { Count: > 0 }) { bad.Add(e.InvocationId); said.Add(e.InvocationId); }
                else if (no.Code is AppReason.UnexpectedAssertion or AppReason.WrongOrder) quiet.Add(e.InvocationId);
                else bad.Add(e.InvocationId);
            }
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

        // And a go answered by the process that answered a go the person set aside is no new go from a new fixture either: setting a go aside doesn't make
        // its process one that never was.
        foreach (var a in attempts.Where(a => a.Process != null && asideProcesses?.ContainsKey(a.Process) == true && !a.Reasons.Any(r => r.Code == AppReason.ReusedProcess)).ToList())
            attempts[attempts.IndexOf(a)] = a with
            {
                Outcome = a.Outcome == AppFact.Passed ? AppFact.Inconclusive : a.Outcome,
                Whole = false,
                Reasons = [.. a.Reasons, Because(AppReason.ReusedProcess, $"The process that answered also answered {asideProcesses![a.Process!]}, which was set aside: this was no new go from a new fixture, and setting that go aside doesn't make it one.")],
            };

        // What was seen counts as held or failed only from a go that went to its end, by its own word and by the host's. What differed elsewhere is kept apart, to be shown.
        var tallies = expected.Select(x => new Tally(x)).ToList();
        foreach (var a in attempts)
            foreach (var c in a.Assertions)
            {
                var tally = tallies.First(t => t.Name == c.Name);
                if (c.Result == AppCompare.Unconfirmed) { tally.Loose.Add("go:" + a.InvocationId); tally.LooseActuals.Add(c.Actual!); }
                if (a.Whole && Unseen(spec, tally.Expected, c, from[a.InvocationId]) is { } unseen) tally.Unseen[a.InvocationId] = unseen;
                // Held counts only from a go that went to its end. Failed also from one cut short by its own word (it is "failed" there only where it was read: see Try).
                if (c.Result is not (AppCompare.Held or AppCompare.Failed) || a.Completion != AppCompletion.Complete && !(c.Result == AppCompare.Failed && a.Completion == AppCompletion.Incomplete)) continue;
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

        foreach (var (go, names) in hearsay)
        {
            // Whatever it names: it said something failed, also where that is nothing the scenario expects or can't be made out.
            said.Add(go);
            foreach (var tally in tallies.Where(t => names.Contains(t.Name, StringComparer.Ordinal)))
            {
                tally.Loose.Add("unread:" + go);
                tally.LooseActuals.Add("a failure, by the word of a delivery that can't be gone by");
            }
        }
        // A go that didn't go to its end and saw something differ said so too.
        IReadOnlyList<(string Go, long Sequence)> saying = [.. attempts.Where(a => a.Assertions.Any(c => c.Result == AppCompare.Unconfirmed)).Select(a => (a.InvocationId, a.Sequence))
            .Concat(said.Select(id => goes.FirstOrDefault(g => g.InvocationId == id)).OfType<AppHostGo>().Select(g => (g.InvocationId, g.Sequence))).Distinct()];

        var reasons = new List<AppWhy>();
        foreach (var a in attempts) reasons.AddRange(a.Reasons.Select(r => Because(r.Code, $"In the go {a.InvocationId} {where}: {r.Why}")));
        reasons.AddRange(kept.Select(r => Because(r.Code, $"{(r.EvidenceId == null ? "A delivery" : $"The evidence {r.EvidenceId}")} {where} is not gone by. {r.Why}")));
        // Where the host itself saw a go not go whole and nothing of it is gone by: said for the go.
        var troubled = goes.Where(g => g.Trouble != null).ToList();
        foreach (var g in troubled.Where(g => !attempts.Any(a => a.InvocationId == g.InvocationId)))
            reasons.Add(Because(AppReason.Trouble, $"In the go {g.InvocationId} {where}: {Troubled(g.Trouble!)}"));

        // A go that met something else than the host started, left something behind, or delivered what can't be gone by, says the machine or
        // the driver was not as it should be then. Its own delivery says so here; what the host says of what it put away is asked of the machine.
        var unclean = attempts.Where(a => a.WrongBuild || a.Reasons.Any(r => r.Code == AppReason.FailedCleanup) || a.Assertions.Any(c => c.Result == AppCompare.Disputed)).Select(a => (a.InvocationId, a.Sequence))
            .Concat(bad.Distinct(StringComparer.Ordinal).Select(id => goes.FirstOrDefault(g => g.InvocationId == id)).OfType<AppHostGo>().Select(g => (g.InvocationId, g.Sequence))).Distinct().ToList();

        var contradicted = tallies.Where(t => t.Contradicted).ToList();
        string state;
        if (contradicted.Count > 0)
        {
            state = AppFact.Inconclusive;
            reasons.Add(Because(AppReason.Contradictory, $"{Names(contradicted.Select(t => t.Name))} held in one go and failed in another {where}, on the same build and the same scenario. Neither go is picked: a person has to look at why they differ."));
        }
        else if (attempts.Any(a => a.Outcome == AppFact.Failed)) state = AppFact.Failed;
        else if (attempts.Any(a => a.Outcome == AppFact.Passed)) state = AppFact.Passed;
        else if (attempts.Any(a => a.Outcome == AppFact.Inconclusive) || troubled.Count > 0 || kept.Any(r => Untrusted.Contains(r.Code) || r.Code is AppReason.NotRegistered or AppReason.TargetUnproven or AppReason.NotTheHosts)) state = AppFact.Inconclusive;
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
        // Only the host's own goes, and only those nothing else is said of.
        IReadOnlyList<string> mute = [.. quiet.Distinct(StringComparer.Ordinal).Where(id => goes.Any(g => g.InvocationId == id) && !unclean.Any(u => u.InvocationId == id))];
        return new Side(state, quality, attempts, kept, reasons, tallies, goes, unclean, mute, saying, [.. unlisted]);
    }

    /// <summary>Whether the driver that wrote <paramref name="e"/> says it tells a field that isn't there from one that is there as null: the evidence's own word, and nobody else's.</summary>
    private static bool Says(AppEvidence e) => e.Says.Contains(AppSays.Absent, StringComparer.Ordinal);

    /// <summary>
    /// What there was of <paramref name="x"/> in a go that went whole, in words, where it wasn't seen in a way that
    /// can be compared; null where it was, where the go doesn't report it, and where only the driver's not saying
    /// which of two things a null was keeps it from being compared.
    /// </summary>
    private static string? Unseen(AppSpec spec, AppExpected x, AppCompared c, AppObservation o) => c.Result switch
    {
        AppCompare.NotObserved => "nothing",
        AppCompare.NotComparable when Unkept(x.Expected, null) == null && o.Evidence!.Assertions.FirstOrDefault(a => a.Step == x.Step && a.Id == x.Id) is { } a && Compare(spec.Driver, x.Id, x.Expected, a.Actual, null, a.Absent, true, a.Cut) == AppCompare.NotComparable
            => $"{c.Actual}, which is not written as that kind of thing is,",
        _ => null,
    };

    // ---------------------------------------------------------------- one scenario

    /// <summary>The step a finding that the application itself doesn't run is named by ("application/ended"). A scenario may have a step of this name, and nothing a driver is asked to see there is called as an <see cref="AppHostTrouble"/> is (status, capture.x, json.x and the like), so the two names never meet.</summary>
    private const string Application = "application";

    private static string IntentText(string intent) => intent switch { AppIntent.BugFix => "bug fix", AppIntent.Refactor => "refactor", _ => "feature" };

    private static string Head(AppSpec spec, AppTarget target, string state, bool required) =>
        $"{Shown(spec.Id)} version {Count(spec.Version)} ({IntentText(spec.Intent)}, {(required ? "required" : "optional")}) {Verb(state)} on the {Shown(target.Purpose)} {Shown(GitIds.Short(target.Commit))}.";

    private static string Bound(string text, int max) => Written(text) is var said && said.Length <= max ? said : said[..max] + "…";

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
        var said = AppText.Shown(Written(why), MaxWhy);
        return new AppScenarioResult(spec.Id, spec.Version, required, AppCollection.Of(spec.Id), spec.Intent, asked.Scenario.Identity, AppFact.Inconclusive, AppEvidenceQuality.None, [new AppWhy(code, said)], [], [], [], null, repair, null,
            said, $"{Head(spec, target, AppFact.Inconclusive, required)} {said} {repair.Why}") { Next = AppNext.AskPerson };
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

    private static AppScenarioResult One(AppAsked asked, AppJudgeRequest request, IReadOnlyList<AppObservation> observations, IReadOnlyList<AppObservation> baseline)
    {
        var (pinned, target) = (asked.Scenario, request.Target);
        var spec = pinned.Spec;
        var held = Held(request, spec.Id);
        if (!spec.Pinned || spec.Problem != null || AppActions.Expected(spec).Count == 0)
            return Unjudged(asked, target, AppReason.NotApproved, "The scenario is not pinned and approved as its driver can be given it, so no evidence can be of it.", held);
        if (Unapproved(request, pinned) is { } unapproved) return Unjudged(asked, target, AppReason.NotApproved, unapproved, held);
        if (target.Problem is { } unsaid) return Unjudged(asked, target, AppReason.TargetNotSaid, "What was asked about is not an identity. " + unsaid, held);
        var starting = request.Starting;
        if ((target.Goes ?? []).Concat(starting?.Goes ?? []).Any(g => g is null))
            return Unjudged(asked, target, AppReason.TargetNotSaid, "The list of the goes the host started has a place with nothing in it: a go the host doesn't vouch for is no go, and is not listed.", held);

        // ---- what the person the run is for set aside ----
        // A go set aside is no go: nothing the host says of it and nothing delivered for it counts, for or against, at either commit. Only that person's
        // word does it, with the decision it was given by; anyone else's is said and changes nothing.
        // The decisions that set one go aside are a set: each is said, in one order, and which came first says nothing. A go the person set aside is set
        // aside, whoever else named it too.
        var aside = new SortedDictionary<string, List<AppGoSetAside>>(StringComparer.Ordinal);
        var notAside = new SortedSet<string>(StringComparer.Ordinal);
        // Goes of another scenario that someone wanted set aside here: said below where one of them holds something of this scenario back.
        var asideElsewhere = new SortedSet<string>(StringComparer.Ordinal);
        string? Of(AppObservation o) => string.IsNullOrEmpty(o.Invocation) ? o.Evidence?.InvocationId : o.Invocation;
        bool Here(string go) => (target.Goes ?? []).Concat(starting?.Goes ?? []).Any(g => g.InvocationId == go && g.Identity == pinned.Identity) || observations.Concat(baseline).Any(o => Of(o) == go);
        foreach (var s in request.SetAside ?? [])
        {
            if (s is null || string.IsNullOrEmpty(s.InvocationId)) continue;
            if (!Here(s.InvocationId))
            {
                if ((target.Goes ?? []).Concat(starting?.Goes ?? []).Any(g => g.InvocationId == s.InvocationId)) asideElsewhere.Add(s.InvocationId);
                continue;
            }
            if (s.Role == AppAuthorityRole.Owner && FactRules.Id(s.DecisionId))
            {
                if (!aside.TryGetValue(s.InvocationId, out var by)) aside[s.InvocationId] = by = [];
                by.Add(s);
            }
            else notAside.Add(s.InvocationId);
        }
        notAside.ExceptWith(aside.Keys);
        var asideSaid = new List<AppRejected>();
        var asideProcesses = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string? rests = null;
        if (aside.Count > 0)
        {
            foreach (var (go, by) in aside)
            {
                var decisions = by.Select(s => s.DecisionId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                var whys = by.Select(s => s.Why ?? "").Where(w => w.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                asideSaid.Add(Reject(null, go, AppReason.SetAside, $"The go {Shown(go)} was set aside by the person the run is for ({(decisions.Count == 1 ? "decision" : "decisions")} {Names(decisions.Select(Shown))}): {string.Join(" ", whys.Select(Shown))} Nothing of it counts, for or against.", []));
            }
            foreach (var g in (target.Goes ?? []).Concat(starting?.Goes ?? []).Where(g => aside.ContainsKey(g.InvocationId) && g.Observed.Process != null).OrderBy(g => g.InvocationId, StringComparer.Ordinal))
                asideProcesses[g.Observed.Process!] = asideProcesses.TryGetValue(g.Observed.Process!, out var others) ? others + ", " + g.InvocationId : g.InvocationId;
            var all = aside.Values.SelectMany(by => by.Select(s => s.DecisionId)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            rests = $"{Goes(aside.Count)} set aside by the owner's {(all.Count == 1 ? "decision" : "decisions")} {Names(all.Select(Shown))}: {Names(aside.Keys.Select(Shown))}.";
            target = target with { Goes = target.Goes == null ? null : [.. target.Goes.Where(g => !aside.ContainsKey(g.InvocationId))] };
            starting = starting == null ? null : starting with { Goes = starting.Goes == null ? null : [.. starting.Goes.Where(g => !aside.ContainsKey(g.InvocationId))] };
            observations = [.. observations.Where(o => Of(o) is not { } go || !aside.ContainsKey(go))];
            baseline = [.. baseline.Where(o => Of(o) is not { } go || !aside.ContainsKey(go))];
        }
        var side = Look(pinned, target, observations, "on the result", asideProcesses);
        if (asideSaid.Count > 0) side = side with { Rejected = [.. Sorted(side.Rejected.Concat(asideSaid))] };
        var unbound = starting == null ? null : Unbound(starting, target);
        var before = starting != null && unbound == null ? Look(pinned, starting, baseline, "on the commit the run started from", asideProcesses) : null;
        var unavailable = request.Availability?.FirstOrDefault(r => r.Scenario == spec.Id && r.Version == spec.Version && r.Digest == spec.Digest && r.State == AppAvailable.Unavailable);
        var (bug, refactor) = (spec.Intent == AppIntent.BugFix, spec.Intent == AppIntent.Refactor);

        // ---- the machine: one, under the result and under the commit the run started from, with one count of its goes ----
        // A go that was not put away, met something else than was started, or delivered what can't be gone by is open until a later go,
        // at either commit, went whole and came to something. While one is open nothing that passed or failed is gone by.
        var settling = side.Attempts.Concat(before?.Attempts ?? []).Where(Settles).ToList();
        var settled = settling.Select(a => a.Sequence).ToList();
        // A go of this scenario at either commit is left when the host could not put away what it started, or isn't sure (a go in which nothing was started left nothing).
        // A go at something else (another scenario, another run, only to look) says something of this scenario only where the host says something of it is still
        // there, or where the process that answered it is one that answered a go of this scenario: otherwise it is another fixture's business, and not this one's.
        var own = side.Goes.Concat(before?.Goes ?? []).ToList();
        var processes = own.Select(g => g.Observed.Process).OfType<string>().ToHashSet(StringComparer.Ordinal);
        // "Nothing was started" is said of a go in which the application never came up. Of a go the host vouches went whole it can only mean that the
        // go was read before its session was stopped (the session says it so then): how it was put away is not yet known, and that is not "put away".
        // The session's own word for that ("notYet"), and any word that is none of the four, is not "put away" either.
        static bool Unput(AppHostGo g) => g.Cleanup is not (AppCleanup.Complete or AppCleanup.NotRun) || g.Cleanup == AppCleanup.NotRun && g.Trouble == null;
        var left = (target.Goes ?? []).Concat(starting?.Goes ?? []).Where(g => Unput(g)
            && (own.Contains(g) || g.Cleanup == AppCleanup.Failed || g.Observed.Process is { } process && processes.Contains(process))).ToList();
        var open = left.Select(g => (Go: g.InvocationId, g.Sequence))
            .Concat(side.Unclean).Concat(before?.Unclean ?? [])
            .Where(u => !settled.Any(s => s > u.Sequence)).Select(u => u.Go)
            // What can't be read and calls nothing failed: open until one whole go that is not that one came to something, before it or after it.
            .Concat(side.Quiet.Concat(before?.Quiet ?? []).Where(q => !settling.Any(a => a.InvocationId != q)))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        // ---- each failure and each thing put right by its name, in the approved order: all of them on both sides ----
        // The last goes at the result that went to their end: what none of them saw, and the starting commit showed, is gone.
        var ended = side.Attempts.Where(a => a.Whole).OrderBy(a => a.Sequence).ThenBy(a => a.InvocationId, StringComparer.Ordinal).Select(a => a.InvocationId).ToList();
        var last = ended.Count >= Enough ? ended.TakeLast(Enough).ToList() : null;
        var findings = new List<AppFinding>();
        var (gone, flickers) = (new List<string>(), new List<string>());
        foreach (var t in side.Tallies)
        {
            var there = before?.Tallies.First(b => b.Name == t.Name);
            var failedThere = there is { Contradicted: false, Failed.Count: > 0 };
            // What the starting commit showed both ways (held in one go, failed in another) is known neither to be new nor to have been there: it is never called either.
            var bothThere = there is { Contradicted: true };
            var kind = bothThere ? AppFindingKind.Unsettled : failedThere ? AppFindingKind.Existing : AppFindingKind.New;
            var unseen = last != null && there?.Shown == true && last.All(t.Unseen.ContainsKey);
            if (t.Failed.Count > 0 && !t.Contradicted)
                findings.Add(new AppFinding(t.Expected.Step, t.Expected.Id, kind, Expects(t.Expected), t.Actual, failedThere || bothThere ? there!.Actual : null, t.Failed.Count));
            else if (unseen && !t.Shown)
            {
                gone.Add(t.Name);
                findings.Add(new AppFinding(t.Expected.Step, t.Expected.Id, kind, Expects(t.Expected), t.Unseen[last![^1]], failedThere || bothThere ? there!.Actual : null, t.Unseen.Count));
            }
            else if (unseen && !t.Contradicted) flickers.Add(t.Name);
            else if (failedThere && t.Held.Count > 0 && t.Failed.Count == 0)
                findings.Add(new AppFinding(t.Expected.Step, t.Expected.Id, AppFindingKind.Corrected, Expects(t.Expected), null, there!.Actual, t.Held.Count));
            else if (t.Failed.Count == 0 && t.Loose.Count > 0)
                findings.Add(new AppFinding(t.Expected.Step, t.Expected.Id, AppFindingKind.Unconfirmed, Expects(t.Expected), t.LooseActual, null, t.Loose.Count));
        }

        // ---- an application the host itself saw not run ----
        // Never by a delivery's word: a driver that says it was cut short says nothing of why. "It does not run" is said only of the last goes
        // at the result, one after the other in the host's count and each with the same word, where no go at the result ran to the scenario's
        // end. Whose it is, is asked of the starting commit, and of a go there that came after the first of those goes: the machine as it was then.
        // "One after the other" is among all the goes the host started at that commit, for whatever scenario: a go of another scenario between two is between them.
        // And nothing is said where any go at the result reached the scenario's end by the host's word (the application ran then, whatever that go came to),
        // nor while an earlier go at that commit was left with no go since that went whole: what is in the way may be what was left.
        var at = (target.Goes ?? []).Where(g => g.Commit == target.Commit && g.Tree == target.Tree).OrderBy(g => g.Sequence).ThenBy(g => g.InvocationId, StringComparer.Ordinal).ToList();
        var word = side.Goes.Count >= Enough && side.Goes[^1].Trouble is { } trouble && AppHostTrouble.All.Contains(trouble) ? trouble : null;
        var run = word == null ? [] : at.AsEnumerable().Reverse().TakeWhile(g => g.Trouble == word && side.Goes.Contains(g)).Reverse().ToList();
        if (run.Count < Enough) (word, run) = (null, []);
        if (word != null && left.Where(g => g.Commit == target.Commit && g.Tree == target.Tree).Select(g => g.Sequence)
                .Concat(side.Attempts.Where(a => a.Reasons.Any(r => r.Code == AppReason.FailedCleanup)).Select(a => a.Sequence))
                .Any(was => was < run[0].Sequence && !settled.Any(s => s > was && s < run[0].Sequence)))
            (word, run) = (null, []);
        // A go that held beside one in which the application went down: two things that don't agree, whatever the kind of work and whatever the starting commit showed.
        // Not a go the host says never became ready, for which nothing was delivered, once a later go at the result went whole and came to something: the
        // application was never there to be seen in it, and that is trouble with what runs the test, like any other of the host's. What the host saw after
        // the application was ready (it ended, with a driver or without; it stopped answering) is something it saw of the application, and stands.
        bool Spoke(AppHostGo g) => side.Attempts.Any(a => a.InvocationId == g.InvocationId) || side.Rejected.Any(r => r.InvocationId == g.InvocationId) || side.Quiet.Contains(g.InvocationId);
        var fell = side.Goes.Where(g => g.Trouble != null && (AppHostTrouble.All.Contains(g.Trouble) || AppHostTrouble.UnderDriver.Contains(g.Trouble))
            && !(g.Trouble == AppHostTrouble.NotReady && !Spoke(g) && side.Attempts.Any(a => Settles(a) && a.Sequence > g.Sequence))).ToList();
        var beside = fell.Count > 0 && side.Attempts.Any(a => a.Outcome == AppFact.Passed);
        // Nor beside a go at the result the host itself vouches went whole, whatever was or wasn't delivered for it: the host saw the application run and saw
        // it not run, on the same commit, and those are two things that don't agree.
        var ranByHost = word == null ? [] : side.Whole.ToList();
        var hostDisagrees = ranByHost.Count > 0;
        // What failed before as after is the change's only where the kind of work says so: a bug fix owes it, and a feature owes it for a scenario written for this run.
        // The one question on every path: the same is asked where the application didn't run before either.
        var owes = bug || spec.Intent == AppIntent.Feature && asked.New;
        // The application did not run on the starting commit: the host's word (in whichever of its ways) for the last goes there, and no go there it vouches went whole.
        IReadOnlyList<AppHostGo> downBefore = before == null || before.Whole.Any() ? [] : [.. before.Goes.AsEnumerable().Reverse().TakeWhile(g => g.Trouble != null && AppHostTrouble.All.Contains(g.Trouble)).Reverse()];
        // One such go is none: it takes two, one after the other. (Everything below asks only whether there are any.)
        if (downBefore.Count < Enough) downBefore = [];
        // It ran there in one go and did not in another: the starting commit shows it both ways, and nothing is said to be new or old by that.
        IReadOnlyList<AppHostGo> fellBefore = before == null || !before.Whole.Any() ? [] : [.. before.Goes.Where(g => g.Trouble != null && AppHostTrouble.All.Contains(g.Trouble))];
        var down = Down.None;
        if (word != null && !beside && !hostDisagrees)
        {
            down = before == null ? Down.Unasked
                : fellBefore.Count > 0 ? Down.Mixed
                : downBefore.Count > 0 ? (owes ? Down.Owed : Down.Before)
                // New is said only on a go there that is gone by: one that ran to the scenario's end on what the host built, was put away, and came to something.
                : before.LastRan is { } ran && ran > run[0].Sequence ? Down.New
                : Down.Unsettled;
            if (down is Down.New or Down.Owed)
                findings.Insert(0, new AppFinding(Application, word, down == Down.New ? AppFindingKind.New : AppFindingKind.Existing, "the application runs to the end of the scenario", Troubled(word), down == Down.New ? null : Troubled(downBefore[^1].Trouble!), run.Count));
        }
        // The other way round: it runs to the scenario's end on the result and held, and did not run on the starting commit. That is put right, whatever the kind of work.
        var runsNow = side.State == AppFact.Passed && downBefore.Count > 0;
        if (runsNow)
            findings.Insert(0, new AppFinding(Application, downBefore[^1].Trouble!, AppFindingKind.Corrected, "the application runs to the end of the scenario", null, Troubled(downBefore[^1].Trouble!), side.Attempts.Count(a => a.Outcome == AppFact.Passed)));
        var unsettled = findings.Where(f => f.Kind == AppFindingKind.Unsettled).Select(f => f.Name).ToList();
        var fresh = findings.Where(f => f.Kind == AppFindingKind.New).ToList();
        var old = findings.Where(f => f.Kind == AppFindingKind.Existing).ToList();

        var state = side.State;
        var reasons = side.Reasons.ToList();
        void Why(string code, string why) => reasons.Add(Because(code, why));
        if (unbound != null) Why(AppReason.BaselineMissing, unbound);
        foreach (var set in asideSaid) Why(AppReason.SetAside, set.Why);
        if (notAside.Count > 0)
            Why(AppReason.SetAside, $"{Names(notAside.Select(go => Shown(go)))} was to be set aside, and not by the person the run is for with a decision that is named: only that person sets a go aside, so it counts as it did.");
        // A go at another scenario that left something holds this one back, and someone wanted it set aside: that is not done here, and is said.
        if (asideElsewhere.Where(go => left.Any(g => g.InvocationId == go)).ToList() is { Count: > 0 } elsewhereLeft)
            Why(AppReason.SetAside, $"{Names(elsewhereLeft.Select(go => Shown(go)))} was to be set aside, and is a go at another scenario: a go is set aside where its own scenario is judged, and that takes nothing away of what the host says it left on the machine. It counts here as it did.");
        if (unavailable != null && side.Attempts.Count == 0)
        {
            state = AppFact.Inconclusive;
            reasons.RemoveAll(r => r.Code == AppReason.MissingEvidence);
            Why(AppReason.UnsupportedEnvironment, unavailable.Why ?? $"The {spec.Driver} driver is not on this machine in the version {spec.Id} was approved with.");
        }
        // A pass after a go one of whose deliveries said something failed, whatever became of that delivery: a failure doesn't go away by being delivered badly and tried again.
        // Whichever came first: the order in which a failure was said and a pass was seen says nothing of which is so.
        var overruled = side.Said.Where(s => side.Attempts.Any(a => a.Outcome == AppFact.Passed && a.InvocationId != s.Go)).Select(s => s.Go).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        // Goes that went to their end and don't agree are for a person, whatever else the same goes show.
        var contradicted = side.Tallies.Any(t => t.Contradicted);
        var disagree = beside || hostDisagrees || flickers.Count > 0 || overruled.Count > 0 || contradicted || unsettled.Count > 0;
        var (stoppedBefore, askBefore) = (false, false);
        if (beside)
        {
            state = AppFact.Inconclusive;
            Why(AppReason.Contradictory, $"The application ran to the end of the scenario and held in {Names(side.Attempts.Where(a => a.Outcome == AppFact.Passed).Select(a => a.InvocationId))}, and in {Names(fell.Select(g => g.InvocationId))} the host saw it not run. Neither is picked: a person has to look at why they differ.");
        }
        else if (hostDisagrees)
        {
            state = AppFact.Inconclusive;
            reasons.RemoveAll(r => r.Code == AppReason.MissingEvidence);
            Why(AppReason.Contradictory, $"In {Names(ranByHost.Select(g => g.InvocationId))} on the result the host itself saw the go go as a go does, its driver to its end against the application, whatever was or wasn't delivered for it; and in {Names(run.Select(g => g.InvocationId))} {Troubled(word!)} The application is not said not to run beside a go in which the host saw it run. Neither is picked: a person has to look at why they differ.");
        }
        else if (flickers.Count > 0)
        {
            state = AppFact.Inconclusive;
            Why(AppReason.Contradictory, $"{Names(flickers)} was seen in one go on the result, and in the last {Goes(Enough)} that went to their end it wasn't seen in a way that can be compared. Neither is picked: a person has to look at why they differ.");
        }
        else if (overruled.Count > 0)
        {
            state = AppFact.Inconclusive;
            Why(AppReason.Contradictory, $"In {Names(overruled)} on the result a delivery said something failed, and it is not gone by (it was cut short, came with another result, or is not whole evidence); another go held everything. Neither is picked, whichever came first: a person has to look at why they differ, or set the go aside.");
        }
        else if (contradicted) state = AppFact.Inconclusive;
        else if (unsettled.Count > 0)
        {
            state = AppFact.Inconclusive;
            Why(AppReason.Contradictory, $"{Names(unsettled)} held in one go and failed in another on the commit the run started from, and {(gone.Intersect(unsettled).Any() ? "is not seen as expected" : "fails")} on the result: whether that came with this change can't be told from goes that don't agree. A person has to look at why they differ.");
        }
        else if (down != Down.None)
        {
            // What each of those goes says for itself is said once, here, for all of them.
            if (side.Goes.All(g => g.Trouble == null || g.Trouble == word)) reasons.RemoveAll(r => r.Code == AppReason.Trouble);
            reasons.RemoveAll(r => r.Code == AppReason.MissingEvidence);
            var seen = $"In the last {Goes(run.Count)} on the result ({Names(run.Select(g => g.InvocationId))}) {Troubled(word!)}";
            var sawBefore = downBefore.All(g => g.Trouble == word) ? "The host saw the same on the commit the run started from" : "The host saw it not run on the commit the run started from either, in another way";
            switch (down)
            {
                case Down.New:
                    state = AppFact.Failed;
                    Why(AppReason.DoesNotRun, $"{seen} On the commit the run started from it ran to the end of the scenario after the first of those goes, and in no go there did the host see it not run: the application doesn't run with this change.");
                    break;
                case Down.Owed:
                    state = AppFact.Failed;
                    Why(AppReason.DoesNotRun, $"{seen} {sawBefore} ({Names(downBefore.Select(g => g.InvocationId))}): the application didn't run before this change, and {(bug ? "a bug fix owes that it does" : "a scenario written for this change is its to make run")}.");
                    break;
                case Down.Before when state != AppFact.Failed:
                    (state, stoppedBefore) = (AppFact.Inconclusive, true);
                    Why(AppReason.PreexistingFailure, $"{seen} {sawBefore} too ({Names(downBefore.Select(g => g.InvocationId))}): nothing new came with this change, and the application didn't run before it either.");
                    break;
                case Down.Mixed:
                    state = AppFact.Inconclusive;
                    Why(AppReason.Contradictory, $"{seen} On the commit the run started from the host saw the application run to the end of the scenario in {Names(before!.Whole.Select(g => g.InvocationId))} and saw it not run in {Names(fellBefore.Select(g => g.InvocationId))}: whether it ran before this change can't be told from goes that don't agree, so this is not said to have come with the change, nor to have been there before. A person has to look at why they differ.");
                    break;
                case Down.Unasked or Down.Unsettled when state != AppFact.Failed:
                    (state, askBefore) = (AppFact.Inconclusive, true);
                    Why(down == Down.Unasked ? AppReason.BaselineMissing : AppReason.BaselineInconclusive, down == Down.Unasked
                        ? $"{seen} Whether it ran before this change isn't known: the scenario hasn't been run on the commit the run started from."
                        : $"{seen} Whether that came with this change isn't shown: the host saw no go on the commit the run started from run to the end of the scenario after the first of those goes, and the last {Goes(Enough)} there don't show that it didn't run either.");
                    break;
            }
        }
        else if (gone.Count > 0)
        {
            state = AppFact.Failed;
            Why(AppReason.NoLongerSeen, $"{Names(gone)} was seen on the commit the run started from, and in the last {Goes(Enough)} on the result that went to their end it wasn't seen in a way that can be compared: what the application gave there before, it no longer gives.");
        }
        // What the kind of work asks of the starting commit decides what a pass on the result shows, and whose a failure is.
        var baselineNeeded = false;
        var bugNotRun = false;
        if (runsNow && !disagree)
        {
            // A feature is held to the result alone; a refactor's scenario describes nothing that was there to keep. For a bug fix, that the starting commit
            // did not start is not the bug shown: nothing that is expected was seen to fail there, and an old commit that can't start for a reason of its
            // own (something it needs that is gone, a fixture only the new code loads) looks just the same. Whether it is the bug is the person's to say.
            if (refactor)
            {
                state = AppFact.Inconclusive;
                Why(AppReason.BaselineFailing, $"The application did not run on the commit the run started from ({Names(downBefore.Select(g => g.InvocationId))}, by the host's own word), so the scenario describes no behaviour to keep: that it runs and holds now is a change, and nothing says the behaviour was preserved. Change the scenario (a new version), or call the work a bug fix.");
            }
            else if (bug)
            {
                // The decision is of this scenario as it is judged, at this starting commit, by that person with a decision that is named: as a go is set aside.
                var of = (request.StartDidNotRun ?? []).Where(s => s != null && s.Scenario == spec.Id && s.Identity == pinned.Identity && s.Commit == starting!.Commit).ToList();
                var by = of.Where(s => s.Role == AppAuthorityRole.Owner && FactRules.Id(s.DecisionId)).ToList();
                var there = $"on the commit the run started from the application did not start ({Names(downBefore.Select(g => g.InvocationId))}, by the host's own word)";
                if (by.Count > 0)
                {
                    var decisions = by.Select(s => s.DecisionId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                    var whys = by.Select(s => s.Why ?? "").Where(w => w.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                    var decided = $"{(decisions.Count == 1 ? "decision" : "decisions")} {Names(decisions.Select(Shown))}";
                    Why(AppReason.BugNotRun, $"It holds on the result, and {there}. Nothing that is expected was seen to fail there: that it did not start is taken as the bug by the person the run is for ({decided}): {string.Join(" ", whys.Select(Shown))}");
                    rests = $"{(rests == null ? "" : rests + " ")}The commit the run started from did not start, and nothing that is expected was seen to fail there: it is a pass by the owner's {decided}, which says that is the bug.";
                }
                else
                {
                    (state, bugNotRun) = (AppFact.Inconclusive, true);
                    Why(AppReason.BugNotRun, $"It holds on the result, and {there}. Nothing that is expected was ever seen to fail there, and a commit that can't start for a reason of its own would look the same: the starting commit did not start, and whether that is the bug is the person's to say, by a decision that is recorded.");
                    if (of.Count > 0)
                        Why(AppReason.BugNotRun, "That it did not start was to be taken as the bug, and not by the person the run is for with a decision that is named: only that person says so, and nothing is changed by it.");
                }
            }
        }
        else if (side.State == AppFact.Passed && spec.Intent != AppIntent.Feature && !disagree)
        {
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
        // Only failures that were there before, and nothing owes them: no failure of this change, and no pass.
        var onlyOld = state == AppFact.Failed && !owes && fresh.Count == 0 && old.Count > 0;
        if (onlyOld)
        {
            state = AppFact.Inconclusive;
            Why(AppReason.PreexistingFailure, $"Everything that fails on the result ({Names(old.Select(f => f.Name))}) failed on the commit the run started from too: nothing new came with this change{(refactor ? ", and the scenario describes no behaviour to keep. Change the scenario (a new version), or call the work a bug fix" : ". A feature owes it only for a scenario written for this run: call the work a bug fix if it is to put this right")}.");
        }
        // The machine that voids a pass doesn't make a finding either: what passed or failed is held back, and shown, until a later go settles what was left.
        var heldBack = open.Count > 0 && state is AppFact.Passed or AppFact.Failed;
        if (heldBack)
        {
            state = AppFact.Inconclusive;
            Why(AppReason.Unsuperseded, $"In the go {Names(open)} something else answered than the host started, something it started was left, or what was delivered can't be gone by: and no later go by the host, at the result or at the commit the run started from, went to its end on what the host built and started for it, with everything put away, and came to something. What passed or failed before that is not gone by until one does.");
        }

        // Go after go that says nothing after the last go that went whole and came to something: one or two are goes that came to nothing, and the pass stands
        // with them shown. At Patience of them with no whole go since, a driver that fails in a way it can't say would look just so: no pass, and a person's.
        var lastWhole = settling.OrderBy(a => a.Sequence).LastOrDefault();
        var mute = side.Quiet.Concat(before?.Quiet ?? []).ToHashSet(StringComparer.Ordinal);
        var silent = side.Goes.Concat(before?.Goes ?? []).Where(g => mute.Contains(g.InvocationId) && (lastWhole == null || g.Sequence > lastWhole.Sequence))
            .Select(g => g.InvocationId).Distinct(StringComparer.Ordinal).ToList();
        var saidNothing = state == AppFact.Passed && lastWhole != null && silent.Count >= Patience;
        if (saidNothing)
        {
            state = AppFact.Inconclusive;
            Why(AppReason.SaidNothingSince, $"The last go that went to its end and came to something is {Shown(lastWhole!.InvocationId)} {(side.Attempts.Contains(lastWhole) ? "on the result" : "on the commit the run started from")}, {(lastWhole.Outcome == AppFact.Passed ? "and everything held in it" : "and it came to a failure there")}. {Goes(silent.Count)} since then ({Shown(Names(silent.Take(8)))}{(silent.Count > 8 ? ", …" : "")}) delivered nothing that can be read or gone by, and called nothing failed: a driver that fails in a way it can't say would look like this. What held on the result is shown and is not called failed; whether it still holds is not known until a go goes whole again, and a person has to look at why the later goes say nothing.");
        }

        // ---- whether a repair may be given it: only a failure the change owes, on the right build, seen twice ----
        // What is new is owed whatever the kind of work, and for a refactor new is known only where the starting commit was seen to hold it; what was there before is owed only as said above.
        var owed = owes ? [.. fresh, .. old] : fresh;
        // That the application doesn't run is new only where it was seen to run before, whatever the kind of work: it is owed and proven as it stands.
        var proven = refactor ? [.. owed.Where(f => f.Step == Application || before?.Holds(f.Name) == true)] : owed;
        var twice = proven.Where(f => f.Seen >= Enough).Select(f => f.Name).ToList();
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
            _ when bugNotRun => Repair(false, AppRepairCode.NeedsPerson, "No repair is started and nothing is run again by itself: nothing failed. The person the run is for has to say whether the starting commit not starting is the bug."),
            _ when saidNothing => Repair(false, AppRepairCode.NeedsPerson, $"No repair is started and nothing is run again by itself: nothing failed, and after {Goes(silent.Count)} that said nothing, another shows nothing new. A person has to look at the driver or the machine."),
            _ when stoppedBefore => Repair(false, AppRepairCode.ExistingDefect, "No repair is started, and running it again changes nothing: the application didn't run before this change either, and that alone is no regression of it."),
            _ when onlyOld => Repair(false, AppRepairCode.ExistingDefect, "No repair is started, and running it again changes nothing: what fails failed before this change, and an old failure alone is no regression of it."),
            _ when Has(AppReason.Contradictory) => Repair(false, AppRepairCode.Contradictory, "No repair is started: the goes don't agree, and a person has to look at why before anyone is asked to change the code."),
            _ when unavailable != null && side.Attempts.Count == 0 => Repair(false, AppRepairCode.DriverUnavailable, "No repair is started: the driver isn't on this machine, which is nothing a writer can put right. The scenario stays required."),
            _ when askBefore => Repair(false, AppRepairCode.Baseline, "No repair is started, and the result is not run again: another go at it shows nothing new. The scenario is to be run on the commit the run started from now, which shows whether the application ran before this change."),
            _ when side.Attempts.Any(a => a.WrongBuild) => Repair(false, AppRepairCode.WrongBuild, "No repair is started: another build answered, which shows nothing of the one asked about. The scenario is to be run again, in a new go, against the build that was asked about.", true),
            _ when baselineNeeded || Has(AppReason.BugNotShown) || Has(AppReason.BaselineFailing) => Repair(false, AppRepairCode.Baseline, "No repair is started: nothing failed on the result. What the commit the run started from shows is what is in question.", baselineNeeded),
            _ => Repair(false, AppRepairCode.Infrastructure, "No repair is started: this is trouble with what runs the test, never a writer's work. It may be run again, only as a new go from a new fixture.", true),
        };
        // Nothing is run for ever, and nothing is waited for for ever. Where the answer is to run something again or to wait for it, what was already
        // spent on exactly that is counted (Side.Spent: every go the host started for it, each once, with every go a delivery says it is of that the host
        // doesn't list): at Patience, more of the same settles nothing. However those goes went: one that went whole and still brought no answer is
        // one more, and nothing takes the count back. What was started for anything else (an earlier commit, an earlier go at the task) is no part of it.
        // And whatever the goes show, the caller's own count of how often it already ran this again or waited for it is a bound of its own (MostRounds).
        // What whoever asked does next is one value, said here and nowhere else: nothing of it is to be made out from a reason or from the repair's code.
        var next = repair.Eligible ? AppNext.Repair
            : state == AppFact.Passed ? AppNext.Nothing
            : repair.Code switch
            {
                AppRepairCode.NeedsPerson or AppRepairCode.Contradictory or AppRepairCode.DriverUnavailable => AppNext.AskPerson,
                // What failed before the change, a failure of a scenario that only warns: the judgment is what it is.
                AppRepairCode.ExistingDefect or AppRepairCode.Optional => AppNext.Nothing,
                // The starting commit is to be run; or it was, and what it showed settles that this is no pass (the bug not shown, nothing to keep): nothing more.
                AppRepairCode.Baseline => repair.Retry || askBefore ? AppNext.RunStarting : AppNext.Nothing,
                // Nothing seen yet: of a go the host lists, what it delivers is waited for; with none, one is to be started.
                AppRepairCode.Pending => side.Goes.Count > 0 ? AppNext.Wait : AppNext.RunResult,
                // A go that was stopped says nothing of the application: another go, unless whoever asks stopped the run itself, which is its to know.
                AppRepairCode.Cancelled => AppNext.RunResult,
                _ => repair.Retry ? AppNext.RunResult : AppNext.AskPerson,
            };
        (int Goes, string Where, IReadOnlyList<AppHostGo> Which, string Code, string Why)? stuck = null;
        var waitsBefore = next == AppNext.RunStarting;
        var waitsHere = next is AppNext.RunResult or AppNext.Wait;
        // A failure seen once in a go that went whole is given its second go: what is counted for it is the goes since the last go at the result that went
        // whole and came to something, which brought nothing whole, and not the goes before it that came to nothing. Goes that go whole, fail, and still
        // show no one thing twice are counted too: that is no answer either.
        var wholeHere = side.Attempts.Where(Settles).ToList();
        var sinceWhole = wholeHere.Count == 0 ? side.Spent : side.Goes.Count(g => g.Sequence > wholeHere.Max(a => a.Sequence));
        var spentHere = repair.Code == AppRepairCode.Repeat ? Math.Max(sinceWhole, wholeHere.Count >= Patience ? Patience : 0) : side.Spent;
        if (waitsBefore || waitsHere)
        {
            if (waitsBefore && unbound != null)
            {
                if (starting!.Goes?.Count(g => g.Identity == pinned.Identity) is { } elsewhere && elsewhere >= Patience)
                    stuck = (0, "", [], AppReason.NeverWhole, $"Nothing more is run by itself: the commit given as the one the run started from is not the commit the result was made from, and {Goes(elsewhere)} at it have changed nothing of that.");
            }
            else if (waitsBefore && before != null && before.Spent >= Patience)
            {
                // What fails on the result and is waited for to be seen on the starting commit: where goes there went to their end and none looked at it, that is said.
                var awaited = findings.Where(f => f.Kind == AppFindingKind.New && f.Step != Application && !before.Tallies.Any(b => b.Name == f.Name && b.Shown)).Select(f => f.Name).ToList();
                var wentThere = before.Attempts.Count(a => a.Completion == AppCompletion.Complete);
                stuck = awaited.Count > 0 && wentThere > 0
                    ? (before.Spent, "at the commit the run started from", before.Goes, AppReason.NotShownBefore, $"{Goes(before.Spent)} were started at the commit the run started from, {Count(wentThere)} of them went to the scenario's end by their own word, and none that is gone by looked at {Names(awaited)}, which fails on the result: whether that is new can't be shown by running the starting commit again, since it doesn't come to look at it there.")
                    : (before.Spent, "at the commit the run started from", before.Goes, AppReason.NeverWhole, "");
            }
            else if (waitsHere && spentHere >= Patience)
                stuck = side.Goes.Count == 0
                    ? (side.Spent, "at the result", [], AppReason.NotListed, $"What was delivered says it is of {Goes(side.Unlisted.Count)} at what is asked about ({Shown(Names(side.Unlisted.Take(8)))}{(side.Unlisted.Count > 8 ? ", …" : "")}), and the host lists none of them as a go it started for it: only a go the host vouches for counts, and more deliveries of goes it doesn't list settle nothing.")
                    : (side.Spent, "at the result", side.Goes, AppReason.NeverWhole, "");
            if (stuck == null && asked.Rounds >= MostRounds)
                stuck = (0, "", [], AppReason.NeverWhole, $"Nothing more is run by itself: this scenario was already run again or waited for {Count(asked.Rounds)} times for what is asked about, by the count of whoever asks, and there is still no answer.");
        }
        if (stuck is { } never)
        {
            // Nothing is pending or stopped for ever: what a person has to look at is said as that.
            if (state is AppFact.Pending or AppFact.Cancelled) state = AppFact.Inconclusive;
            next = AppNext.AskPerson;
            reasons.RemoveAll(r => r.Code == AppReason.MissingEvidence);
            // What a driver can bring about itself, every time: said for itself. Where it is given the application's process, or drives it, this is nothing against the change.
            if (never.Why.Length > 0)
                Why(never.Code, never.Why);
            else if (never.Which.Count > 0 && never.Which.All(g => g.Trouble == AppHostTrouble.EndedUnderDriver))
                Why(AppReason.EndedUnderDriver, $"{Goes(never.Goes)} were started {never.Where} and the application ended each time while its driver was running. A driver can bring the application it drives to an end, so the host's word for this shows nothing of the change: whether the application ends by itself or the driver ends it has to be looked at.");
            else if (never.Which.Count > 0 && never.Which.All(g => g.Trouble == AppHostTrouble.Unresponsive))
                Why(AppReason.UnresponsiveUnderDriver, $"{Goes(never.Goes)} were started {never.Where} and the application stopped answering each time while its driver was running. A driver can make the application it drives stop answering, so the host's word for this shows nothing of the change: whether the application stops by itself or the driver stops it has to be looked at.");
            else
                Why(AppReason.NeverWhole, $"{Goes(never.Goes)} were started {never.Where}, or delivered as goes at it, and what they show together is still no answer: the next would be one more of the same.");
            repair = Repair(false, AppRepairCode.NeedsPerson, never.Goes == 0
                ? "No repair is started and nothing is run again by itself: another go shows nothing new. A person has to look at the machine, the driver or what was asked."
                : $"No repair is started and nothing is run again by itself: after {Goes(never.Goes)} with no answer, another shows nothing new. A person has to look at the machine, the driver or the scenario.");
        }

        var quality = heldBack ? AppEvidenceQuality.Unreliable
            : down is Down.New or Down.Owed && state == AppFact.Failed ? AppEvidenceQuality.Complete
            : gone.Count > 0 && state == AppFact.Failed && side.State != AppFact.Failed ? AppEvidenceQuality.Incomplete
            : state == side.State || side.State == AppFact.Passed || onlyOld ? side.Quality : AppEvidenceQuality.None;
        var first = fresh.FirstOrDefault() ?? old.FirstOrDefault();
        var key = state == AppFact.Failed && first != null
            ? Key(spec.Id, spec.Version, spec.Digest, pinned.Identity, target.Commit, [.. fresh.Concat(old).Select(f => f.Name)], before == null ? null : (starting!.Commit, before.State))
            : ((string Key, string Stable, IReadOnlyList<string> Parts)?)null;

        // ---- in words: the same for the same facts ----
        string Kind(AppFinding f) => f.Step == Application ? (f.Kind == AppFindingKind.Existing ? "the host saw it not run on the commit the run started from too" : "new with this change: on the commit the run started from it ran to the end of the scenario")
            : f.Kind == AppFindingKind.Existing ? $"it failed on the commit the run started from too ({f.Before} was seen there)"
            : f.Kind == AppFindingKind.Unsettled ? $"on the commit the run started from it held in one go and failed in another ({f.Before} was seen there), so whether it came with this change is not known"
            : before?.Holds(f.Name) == true ? "new with this change: it held on the commit the run started from"
            : before == null ? "what the commit the run started from shows of it is not known: it was not asked about"
            : before.Tallies.Any(b => b.Name == f.Name && b.Loose.Count > 0) ? "on the commit the run started from it was seen to differ only in a go or a delivery that is not gone by, and no go that is gone by looked at it"
            : "no go on the commit the run started from that is gone by looked at it";
        var said = new List<string> { Head(spec, target, state, spec.Required) };
        foreach (var f in findings)
            said.Add(f.Step == Application && f.Kind == AppFindingKind.Corrected ? $"On the commit the run started from {f.Before} On the result it runs to the end of the scenario."
                : f.Step == Application ? $"In the last {Goes(f.Seen)} on the result {f.Actual} {Kind(f)}."
                : gone.Contains(f.Name) ? $"At {f.Name} the approved scenario expects {f.Expected}, and {f.Actual} was seen there in {Goes(f.Seen)} on the result that went to their end: {(f.Kind == AppFindingKind.Existing ? $"it failed on the commit the run started from ({f.Before} was seen there)" : f.Kind == AppFindingKind.Unsettled ? "on the commit the run started from it held in one go and failed in another" : "it was seen on the commit the run started from")}."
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
        // What a person's recorded decision changed is said wherever a decision is made of this, whatever it comes to: a pass that rests on one is not to look like any other.
        if (rests != null)
        {
            summary = state == AppFact.Passed ? $"{summary} {rests}" : $"{rests} {summary}";
            said.Insert(1, rests);
        }
        var baselineKept = before == null ? null
            : new AppBaseline(before.State, before.Quality, [.. before.Failing.Select(t => t.Name)], [.. before.Tallies.Where(t => before.Holds(t.Name)).Select(t => t.Name)], before.Attempts, before.Rejected, before.Reasons);
        return new AppScenarioResult(spec.Id, spec.Version, spec.Required, AppCollection.Of(spec.Id), spec.Intent, pinned.Identity, state, quality, reasons, findings, side.Attempts, side.Rejected, baselineKept, repair, key?.Key,
            Bound(summary, MaxWhy * 2), Bound(string.Join(" ", said), MaxExplanation)) { KeyParts = key?.Parts ?? [], StableKey = key?.Stable, Next = next, Rests = rests == null ? null : Bound(rests, MaxWhy) };
    }

    /// <summary>What goes in which the host saw the application not run, the last of them one after the other and all the same, come to once the starting commit is asked.</summary>
    private enum Down
    {
        /// <summary>Not that.</summary>
        None,
        /// <summary>The starting commit ran since: it came with this change.</summary>
        New,
        /// <summary>The starting commit shows the same, and the kind of work owes that it runs.</summary>
        Owed,
        /// <summary>The starting commit shows the same, and nothing new came with this change.</summary>
        Before,
        /// <summary>On the starting commit the host saw it run in one go and not run in another: for a person.</summary>
        Mixed,
        /// <summary>The starting commit wasn't asked about.</summary>
        Unasked,
        /// <summary>The starting commit shows neither.</summary>
        Unsettled,
    }
}
