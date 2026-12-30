using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// Why something is said of a scenario's evidence, as a code a program can go by. A reason is never a verdict: what a
/// scenario comes to is an <see cref="AppFact"/>, and these say what its evidence is worth and what is missing of it.
/// </summary>
internal static class AppReason
{
    // ---- a delivery that is not gone by at all ----
    /// <summary>It can't be read as evidence: cut short, with something after its end, of a version there is none of, with a property or an id twice, or not whole.</summary>
    public const string Unreadable = "unreadable";
    /// <summary>One go of the driver, or one evidence id, came with two different contents: which of them was seen isn't known.</summary>
    public const string DuplicateResult = "duplicateResult";
    /// <summary>It is of another run, task, purpose, scenario or go of the driver than was asked about.</summary>
    public const string Foreign = "foreign";
    /// <summary>It ran with a driver, a profile or in an environment that is not the one registered for the scenario.</summary>
    public const string NotRegistered = "notRegistered";
    /// <summary>It is of another commit, tree, base, target, landing, go at the task or version of the scenario: of something that has moved.</summary>
    public const string Stale = "stale";
    /// <summary>It reports something the approved scenario doesn't expect.</summary>
    public const string UnexpectedAssertion = "unexpectedAssertion";
    /// <summary>What it did, it did in another order than the approved one.</summary>
    public const string WrongOrder = "wrongOrder";
    /// <summary>It says something else was expected than the approved scenario says.</summary>
    public const string ExpectedDiffers = "expectedDiffers";

    // ---- what a go that is gone by is worth ----
    /// <summary>Nothing was delivered.</summary>
    public const string MissingEvidence = "missingEvidence";
    /// <summary>Something the scenario expects is not reported, or wasn't looked at.</summary>
    public const string MissingAssertion = "missingAssertion";
    /// <summary>What it needs wasn't there on this machine, or its driver isn't installed.</summary>
    public const string UnsupportedEnvironment = "unsupportedEnvironment";
    /// <summary>Another build than the one asked about answered. It blocks: nothing it showed counts for or against the build asked about.</summary>
    public const string KnownWrongBuild = "knownWrongBuild";
    /// <summary>Which build or process answered wasn't observed, or what is built isn't known: the target is unproven.</summary>
    public const string TargetUnproven = "targetUnproven";
    /// <summary>What it started is not known to have been put away.</summary>
    public const string FailedCleanup = "failedCleanup";
    /// <summary>It ended before its end.</summary>
    public const string Incomplete = "incomplete";
    /// <summary>It was stopped.</summary>
    public const string Interrupted = "interrupted";
    /// <summary>It says itself that what it reported can't be relied on.</summary>
    public const string Unreliable = "unreliable";
    /// <summary>The driver's own word (held, failed) is not what comparing what it saw with what was approved comes to.</summary>
    public const string OutcomeDisagrees = "outcomeDisagrees";
    /// <summary>What it saw is written in a way that can't be compared with what is expected.</summary>
    public const string NotComparable = "notComparable";
    /// <summary>Two goes were answered by one process: the second was no new go from a new fixture.</summary>
    public const string ReusedProcess = "reusedProcess";
    /// <summary>The same thing held in one go and failed in another, on the same build.</summary>
    public const string Contradictory = "contradictory";
    /// <summary>A go on the machine met something else than the host started, left something it started, or delivered what can't be gone by, and no later go by the host went whole and came to something after it.</summary>
    public const string Unsuperseded = "unsuperseded";
    /// <summary>The host started the go for something else (another commit, tree, profile or scenario), lists it twice, or says another process answered than the delivery says.</summary>
    public const string NotTheHosts = "notTheHosts";
    /// <summary>The host itself saw the application not run as it should in a go (<see cref="AppHostTrouble"/>): what that go shows counts for nothing by itself.</summary>
    public const string Trouble = "applicationTrouble";
    /// <summary>Something the commit the run started from showed is no longer seen on the result, in go after go that went to its end.</summary>
    public const string NoLongerSeen = "noLongerSeen";
    /// <summary>Go after go was started at it, or it was run again time after time, and there is still no answer: more of the same settles nothing. (The name is from when only goes that didn't go whole were counted.)</summary>
    public const string NeverWhole = "neverWhole";
    /// <summary>In go after go the application ended while its driver was running, and none went whole: the driver can end the application itself, so the host's word for it shows nothing of the change.</summary>
    public const string EndedUnderDriver = "endedUnderDriver";
    /// <summary>In go after go the application stopped answering while its driver was running, and none went whole: a driver can make an application stop answering, so the host's word for it shows nothing of the change.</summary>
    public const string UnresponsiveUnderDriver = "unresponsiveUnderDriver";
    /// <summary>Go after go at the commit the run started from went to its end and none looked at what fails on the result: running it again shows nothing of whether that is new.</summary>
    public const string NotShownBefore = "notShownBefore";
    /// <summary>Go after go since the last one that went whole and held delivered nothing that can be read or gone by, and called nothing failed: the pass is shown and is no pass until a go goes whole again, since a driver that fails in a way it can't say looks like this.</summary>
    public const string SaidNothingSince = "saidNothingSince";
    /// <summary>What was delivered says it is of goes the host doesn't list, time after time.</summary>
    public const string NotListed = "notListed";
    /// <summary>A go was set aside by the person the run is for, or someone tried to set one aside who is not that person.</summary>
    public const string SetAside = "setAside";

    // ---- the scenario and what was asked ----
    /// <summary>The scenario is not pinned and approved, or its driver can't be given it: evidence can't be of it.</summary>
    public const string NotApproved = "notApproved";
    /// <summary>Two scenarios were given under one name.</summary>
    public const string DuplicateScenario = "duplicateScenario";
    /// <summary>What was asked about is not said by full ids.</summary>
    public const string TargetNotSaid = "targetNotSaid";

    // ---- what the starting commit shows ----
    /// <summary>The scenario wasn't run on the commit the run started from, and the kind of work needs that.</summary>
    public const string BaselineMissing = "baselineMissing";
    /// <summary>A bug fix: on the starting commit the scenario didn't get as far as showing the failure (a crash, something missing): that is not the bug seen.</summary>
    public const string BugNotSeen = "bugNotSeen";
    /// <summary>A bug fix: the scenario holds on the starting commit already, so its holding on the result shows no fix.</summary>
    public const string BugNotShown = "bugNotShown";
    /// <summary>A refactor: the scenario fails on the starting commit, so it describes no behaviour to keep.</summary>
    public const string BaselineFailing = "baselineFailing";
    /// <summary>A refactor: what the starting commit shows can't be gone by, so nothing shows the behaviour that is to be kept.</summary>
    public const string BaselineInconclusive = "baselineInconclusive";
    /// <summary>A bug fix holds on the result, and on the commit the run started from the application did not start, with nothing that is expected ever seen to fail there: whether that is the bug is the person's to say (<see cref="AppStartDidNotRun"/>). Also said, with the decision, of the pass that person's decision gives.</summary>
    public const string BugNotRun = "bugNotRun";
    /// <summary>A refactor: everything that fails on the result failed on the starting commit too. Nothing new.</summary>
    public const string PreexistingFailure = "preexistingFailure";
    /// <summary>
    /// By the host's own word the application doesn't run on the result: it ended with no driver running or never
    /// became ready, the same way in the last goes there, one after the other, and no go there ran to the scenario's
    /// end. It is said as a failure in two cases only: the application ran on the commit the run started from since
    /// (new with this change), or it didn't run there either and the kind of work owes that it does (a bug fix, or a
    /// feature's scenario written for this run). An end or a stop under a running driver is never this.
    /// </summary>
    public const string DoesNotRun = "doesNotRun";

    /// <summary>The reason in words that say nothing of what a scenario expects: what a writer is told of a scenario that is held back.</summary>
    public static string Text(string code) => code switch
    {
        Unreadable => "A result that was delivered can't be read as evidence.",
        DuplicateResult => "One go came with two different results.",
        Foreign => "A result that was delivered is of something else than was asked about.",
        NotRegistered => "A result came from a driver, a profile or an environment that is not the registered one.",
        Stale => "What there is of it is of something that has changed since.",
        UnexpectedAssertion => "A result reports something the scenario doesn't expect.",
        WrongOrder => "A result did things in another order than the approved one.",
        ExpectedDiffers => "A result was compared with something that wasn't approved.",
        MissingEvidence => "Nothing was delivered for it.",
        MissingAssertion => "Not everything it expects was looked at.",
        UnsupportedEnvironment => "What it needs is not there on this machine.",
        KnownWrongBuild => "Another build than the one the host made for the go answered.",
        TargetUnproven => "Which build answered isn't proven.",
        FailedCleanup => "What it started is not known to have been put away.",
        Incomplete => "A go ended before its end.",
        Interrupted => "A go was stopped.",
        Unreliable => "A go's report can't be relied on.",
        OutcomeDisagrees => "The driver's own word and the comparison made here don't agree.",
        NotComparable => "Something it saw can't be compared with what is expected, or it expects something evidence has no way to say.",
        ReusedProcess => "Two goes were answered by one process.",
        Contradictory => "Goes on the same build don't agree with each other.",
        Unsuperseded => "A go met another build, left something running or delivered what can't be gone by, and no later whole go came after it.",
        NotTheHosts => "A result is not of a go as the host started it.",
        Trouble => "The host saw the application not run as it should in a go.",
        NoLongerSeen => "Something the commit the run started from showed is no longer seen on the result.",
        NeverWhole => "Go after go was started and there is still no answer.",
        EndedUnderDriver => "The application ended each time while its driver was running.",
        UnresponsiveUnderDriver => "The application stopped answering each time while its driver was running.",
        NotShownBefore => "Go after go at the commit the run started from never looked at what fails on the result.",
        SaidNothingSince => "Go after go since the last whole one delivered nothing that can be read.",
        BugNotRun => "The commit the run started from did not start: whether that is the bug is a person's to say.",
        NotListed => "What was delivered is of goes the host doesn't list.",
        SetAside => "A go was set aside by a person.",
        NotApproved => "The scenario is not approved as it would have to be.",
        DuplicateScenario => "Two scenarios were given under one name.",
        TargetNotSaid => "What was asked about is not said exactly.",
        BaselineMissing => "It wasn't run on the commit the run started from.",
        BugNotSeen => "The bug wasn't seen on the commit the run started from.",
        BugNotShown => "It holds on the commit the run started from already.",
        BaselineFailing => "It fails on the commit the run started from.",
        BaselineInconclusive => "What the commit the run started from shows can't be gone by.",
        PreexistingFailure => "What fails failed on the commit the run started from too.",
        DoesNotRun => "The application doesn't run to the scenario's end on the result, and does on the commit the run started from.",
        _ => "Something keeps it from being gone by.",
    };
}

/// <summary>A reason (an <see cref="AppReason"/>) and the same in words for the person.</summary>
internal sealed record AppWhy(string Code, string Why);

/// <summary>
/// What a scenario's evidence is worth, apart from what the scenario comes to: a failure can rest on evidence that
/// is incomplete, and both are kept.
/// </summary>
internal static class AppEvidenceQuality
{
    /// <summary>A go saw everything the scenario expects, on the build asked about, and put away what it started.</summary>
    public const string Complete = "complete";
    /// <summary>What is said rests on a go that didn't see everything, or didn't put everything away.</summary>
    public const string Incomplete = "incomplete";
    /// <summary>What there is can't be gone by.</summary>
    public const string Unreliable = "unreliable";
    /// <summary>There is nothing of what was asked about.</summary>
    public const string None = "none";
}

/// <summary>What comparing one thing a go saw with what the approved scenario expects came to, here in the host.</summary>
internal static class AppCompare
{
    public const string Held = "held", Failed = "failed";
    /// <summary>The go says it didn't look.</summary>
    public const string NotObserved = "notObserved";
    /// <summary>The go doesn't report it at all.</summary>
    public const string Missing = "missing";
    /// <summary>What was seen is written in a way that can't be compared.</summary>
    public const string NotComparable = "notComparable";
    /// <summary>The driver says it failed, and what it says it saw is what is expected: neither is gone by.</summary>
    public const string Disputed = "disputed";
    /// <summary>The go isn't one whose observations are compared (another build answered, or it can't be relied on).</summary>
    public const string NotCounted = "notCounted";
    /// <summary>It was not as expected, in a go that didn't go to its end: shown, and no failure of the application.</summary>
    public const string Unconfirmed = "unconfirmed";
}

/// <summary>How one failure, or one thing put right, stands to the commit the run started from.</summary>
internal static class AppFindingKind
{
    /// <summary>It fails on the result and is not known to fail on the starting commit.</summary>
    public const string New = "new";
    /// <summary>It fails on the result and on the starting commit.</summary>
    public const string Existing = "existing";
    /// <summary>It failed on the starting commit and holds on the result.</summary>
    public const string Corrected = "corrected";
    /// <summary>It was seen not to be as expected only in a delivery or a go that is not gone by: shown, and by itself never a failure and never anything a repair is given for.</summary>
    public const string Unconfirmed = "unconfirmed";
    /// <summary>It fails on the result, and the starting commit showed it held in one go and failed in another: whether it came with the change is not known, and nothing a repair is given for.</summary>
    public const string Unsettled = "unsettled";
}

/// <summary>Why a scenario's failure may or may not be given to a bounded repair.</summary>
internal static class AppRepairCode
{
    /// <summary>A failure the change owes, on the build asked about, seen in two goes of their own.</summary>
    public const string Eligible = "eligible";
    /// <summary>Nothing failed.</summary>
    public const string NothingFailed = "nothingFailed";
    /// <summary>It failed once: it has to be seen again in a new go before a writer is given it.</summary>
    public const string Repeat = "repeat";
    /// <summary>What fails failed before the change: an old failure alone starts no repair of this change.</summary>
    public const string ExistingDefect = "existingDefect";
    /// <summary>The goes don't agree: a person has to look.</summary>
    public const string Contradictory = "contradictory";
    /// <summary>Trouble with what runs the test: never a writer's work.</summary>
    public const string Infrastructure = "infrastructure";
    public const string DriverUnavailable = "driverUnavailable", WrongBuild = "wrongBuild", Stale = "stale", Cancelled = "cancelled", Pending = "pending";
    /// <summary>What the starting commit shows is needed first.</summary>
    public const string Baseline = "baseline";
    /// <summary>The scenario only warns.</summary>
    public const string Optional = "optional";
    /// <summary>Go after go was started at what is waited for, or it was run again time after time, and there is still no answer: a person has to look at the machine, the driver or the scenario, and nothing is run again by itself.</summary>
    public const string NeedsPerson = "needsPerson";
}

/// <summary>
/// What whoever asked does next about one scenario (<see cref="AppScenarioResult.Next"/>): one value, and the only
/// thing that says it. It is never to be worked out from a reason, a repair code or <see cref="AppRepair.Retry"/>.
/// </summary>
internal static class AppNext
{
    /// <summary>Run the scenario again at what was asked about (the result), as a new go from a new fixture.</summary>
    public const string RunResult = "runResult";
    /// <summary>Run the scenario at the commit the run started from, as the baseline of the same run.</summary>
    public const string RunStarting = "runStarting";
    /// <summary>Something the host already started is to be delivered: wait for it, start nothing, and ask again.</summary>
    public const string Wait = "wait";
    /// <summary>A person has to look or decide: nothing is run again by itself, and no repair is started.</summary>
    public const string AskPerson = "askPerson";
    /// <summary>Nothing more: the judgment is what it is, and running anything again changes nothing of it. What is done with it is the decision's.</summary>
    public const string Nothing = "nothing";
    /// <summary>A bounded repair may be started for <see cref="AppRepair.Assertions"/>.</summary>
    public const string Repair = "repair";

    public static readonly IReadOnlyList<string> All = [RunResult, RunStarting, Wait, AskPerson, Nothing, Repair];
}

/// <summary>
/// Whether a scenario's failure may be given to a bounded repair, as data for whoever schedules: this decides
/// nothing itself and starts nothing.
/// </summary>
/// <param name="Code">An <see cref="AppRepairCode"/>.</param>
/// <param name="Assertions">For an eligible failure: what failed ("step/assertion"), in the approved order.</param>
/// <param name="Retry">Whether running the scenario again may help: only ever as a new go of the driver from a new fixture, within what the scheduler allows. What to run, and whether to wait or to ask a person instead, is said by <see cref="AppScenarioResult.Next"/> alone: this is never gone by for that.</param>
internal sealed record AppRepair(bool Eligible, string Code, string Why, IReadOnlyList<string> Assertions, bool Retry);

/// <summary>How the host itself saw an application not run as it should, apart from anything a driver delivered.</summary>
internal static class AppHostTrouble
{
    /// <summary>The application ended with no driver running.</summary>
    public const string Ended = "ended";
    /// <summary>
    /// The application ended while its driver was running, or was found ended when the driver was done. A driver
    /// can bring that about: it sends the application whatever it likes, and a desktop driver is also given the
    /// application's process (the others are given its address only). So this is never by itself a finding against
    /// the result, however often it is seen: it is none of <see cref="All"/>. The session host says it by this
    /// word (<see cref="AppSession"/> maps how a session ended to it).
    /// </summary>
    public const string EndedUnderDriver = "endedUnderDriver";
    /// <summary>It was started and never became ready.</summary>
    public const string NotReady = "notReady";
    /// <summary>
    /// The driver's time ran out with the application no longer answering. That is seen only while a driver runs,
    /// and a driver can make an application stop answering: like an end under the driver it is never by itself a
    /// finding against the result, and is none of <see cref="All"/>.
    /// </summary>
    public const string Unresponsive = "unresponsive";
    /// <summary>The go didn't go whole in some other way the host saw. It is said, and is never by itself a finding against the result.</summary>
    public const string Other = "other";

    /// <summary>The ways of not running that are a finding against the result when seen go after go: those the host sees with no driver running. <see cref="Other"/> is none of them, and neither is anything in <see cref="UnderDriver"/>.</summary>
    public static readonly IReadOnlyList<string> All = [Ended, NotReady];

    /// <summary>What the host sees only while a driver runs, and a driver can bring about itself: beside a go that held it is two things that don't agree, and by itself it is nothing against the result.</summary>
    public static readonly IReadOnlyList<string> UnderDriver = [EndedUnderDriver, Unresponsive];
}

/// <summary>
/// One go as the session host vouches for it: everything a host entry (<see cref="AppHostGo"/>) is made from, and
/// the only thing one is made from. Whoever has a session's report asks the host for this; where the host doesn't
/// vouch (a report passed along and changed, a go that was only looked at, one never driven) there is none.
/// <para>This is a seam, so that the judge and the session host each keep to their own file: anything can implement
/// it, and it proves nothing by itself. Where a run is judged, only the session host's own signed values are passed
/// through it.</para>
/// </summary>
internal interface IAppVouched
{
    string InvocationId { get; }
    string SessionId { get; }
    string RunId { get; }
    string TaskId { get; }
    string AttemptId { get; }
    /// <summary>A <see cref="CheckPurpose"/>.</summary>
    string Purpose { get; }
    string Commit { get; }
    string Tree { get; }
    string Profile { get; }
    /// <summary>The <see cref="AppPinned.Identity"/> the go was started for.</summary>
    string Identity { get; }
    /// <summary>The build the host made and the process it started, by their digests; null where there was none (an application that never started has no process).</summary>
    string? Build { get; }
    string? Process { get; }
    /// <summary>An <see cref="AppCleanup"/>, after the session was stopped.</summary>
    string Cleanup { get; }
    /// <summary>The host's own count of its goes: a later go has a greater one.</summary>
    long Sequence { get; }
    /// <summary>An <see cref="AppHostTrouble"/>; null for a go that went as a go does.</summary>
    string? Trouble { get; }
}

/// <summary>
/// What the host itself says of one go of a driver it started: which go, of what, and what answered. Made only of
/// a go the session host vouches for (<see cref="Of"/>): never of a session's report, which checks nothing and can be
/// had before the session was driven or stopped, and never of anything a driver or an application delivered. Every go has a
/// session of its own, and so a build of its own: two goes at one commit are built twice, and need not come to the
/// same digest.
/// <para>Nothing but <see cref="Of"/> makes one, and none is made from another by changing a part of it: whatever
/// holds one holds what a host vouched for. That is as far as it goes: <see cref="IAppVouched"/> can be implemented
/// by anything, so what is passed to <see cref="Of"/> is the seam's limit, and where a run is judged only the session
/// host's own signed values (what it gives for a go it started, and for one it vouches went whole) may be passed.
/// And those are only as good as the host's key: a process of the same account that reads the key can make a
/// value the host would be taken to have vouched for, and nothing here can tell it from the host's own.</para>
/// </summary>
internal sealed class AppHostGo
{
    private AppHostGo(IAppVouched vouched)
    {
        (InvocationId, RunId, TaskId, AttemptId, Purpose) = (vouched.InvocationId, vouched.RunId, vouched.TaskId, vouched.AttemptId, vouched.Purpose);
        (Commit, Tree, Profile, Identity) = (vouched.Commit, vouched.Tree, vouched.Profile, vouched.Identity);
        (Observed, Sequence, Cleanup, Trouble) = (new AppObserved(vouched.Process, vouched.Build), vouched.Sequence, vouched.Cleanup, vouched.Trouble);
    }

    public string InvocationId { get; }
    /// <summary>The run, the task and the go at the task it was started for, with what it was for (a <see cref="CheckPurpose"/>).</summary>
    public string RunId { get; }
    public string TaskId { get; }
    public string AttemptId { get; }
    public string Purpose { get; }
    /// <summary>The commit the host copied out and built for the go, with its tree.</summary>
    public string Commit { get; }
    public string Tree { get; }
    /// <summary>The trusted profile it was built and started by.</summary>
    public string Profile { get; }
    /// <summary>The <see cref="AppPinned.Identity"/> of the scenario it was started for.</summary>
    public string Identity { get; }
    /// <summary>What the host saw answer: the build it made and the process it started, by their digests; each null where it didn't see.</summary>
    public AppObserved Observed { get; }
    /// <summary>Where the go comes among all the goes the host started for the run, at whatever commit: a later go has a greater one. The host's own count, never when anything was delivered.</summary>
    public long Sequence { get; }
    /// <summary>An <see cref="AppCleanup"/>: whether the host put away what it started.</summary>
    public string Cleanup { get; }
    /// <summary>An <see cref="AppHostTrouble"/> where the host itself saw the go not go whole; null for a go that went as a go does.</summary>
    public string? Trouble { get; }

    /// <summary>The host's entry for a go it vouches for; null for one it doesn't, which is then no go at all.</summary>
    public static AppHostGo? Of(IAppVouched? vouched) => vouched == null ? null : new AppHostGo(vouched);
}

/// <summary>
/// What is asked about: the run, task and go at the task, what the go is for, the commit and its tree, the base, and
/// the target and landing where it is of something to land.
/// </summary>
/// <param name="Goes">Every go of a driver the host started for this, each as the host says it went (<see cref="AppHostGo"/>): those that went whole and those that didn't, with something delivered or with nothing. Evidence counts only as a go that is listed here; null where the host says nothing, and then nothing counts. The goes of what is asked about and of the commit the run started from are goes on one machine, counted in one sequence.</param>
internal sealed record AppTarget(string RunId, string TaskId, string AttemptId, string Purpose, string Commit, string Tree, string Base, string? Target, string? LandingId,
    IReadOnlyList<AppHostGo>? Goes = null)
{
    /// <summary>What keeps this from being an identity, in words; null when it is one.</summary>
    public string? Problem =>
        !FactRules.Id(RunId) || !FactRules.Id(TaskId) || !FactRules.Id(AttemptId) ? "The run, the task and the go at the task are each named by an id."
        : !CheckPurpose.All.Contains(Purpose) ? "What the go is for is not said."
        : !GitIds.Full(Commit) || !GitIds.Full(Tree) || !GitIds.Full(Base) || Target != null && !GitIds.Full(Target) ? "The commit, its tree, the base and the target are full object ids."
        : Purpose == CheckPurpose.Landing != (LandingId != null) ? "Which landing it is of is said exactly for what would land."
        : null;
}

/// <summary>
/// A scenario as the run approved it (<see cref="EngineeringReferences.Approved"/>): which, which version, the
/// digest of all of it, whether the result is held to it, and whether the approval no longer counts
/// (<see cref="EngineeringReferences.Voided"/>). What is judged is held to these, whatever scenario a caller has in hand.
/// </summary>
/// <param name="Identity">What the run recorded it was approved to run with (<see cref="ScenarioRef.Identity"/>); null where it recorded nothing, and then nothing of it is judged.</param>
internal sealed record AppHeld(string Id, int Version, string Digest, bool Required, bool Voided, string? Identity = null)
{
    /// <summary>What <paramref name="run"/> is held to or warned by now.</summary>
    public static IReadOnlyList<AppHeld> Of(EngineeringRun run)
    {
        var record = AppRunRecord.Of(run);
        return [.. record.Approved.Select(r => new AppHeld(r.Id, r.Version, r.Digest, r.Required, EngineeringReferences.Voided(run, r), record.Identities.GetValueOrDefault(AppRunRecord.Key(r.Id, r.Version))))];
    }
}

/// <summary>
/// One approved scenario that is asked about. Whether it is held back from whoever writes the change is said by its
/// name and by nothing else (<see cref="AppCollection.Of"/>): nobody who asks can call a held-back case disclosed.
/// </summary>
/// <param name="Scenario">The scenario, pinned and approved.</param>
/// <param name="New">Whether the scenario was written for this run's change: there was nothing for it to hold of before the run started.</param>
/// <param name="Rounds">
/// How often whoever asks has already acted on an answer to run this scenario again, at the result or at the
/// starting commit, or to wait for it, for what is asked about now: its own count for this scenario, which nothing
/// here can make, since a judgment remembers nothing. Every session it started for the scenario counts, also one
/// that never became a go (a build that failed, a start that was refused). It begins at 0 for a new result (a new
/// commit, or a new go at the task) and again after a decision of the person the run is for that sets something of
/// this scenario aside. At <see cref="AppJudge.MostRounds"/> no answer asks for another go or to wait, whatever the
/// goes show.
/// </param>
internal sealed record AppAsked(AppPinned Scenario, bool New = false, int Rounds = 0);

/// <summary>
/// One thing that was delivered as evidence: the evidence, or why it can't be read. What the host itself knows of
/// the delivery (which scenario and which go it started it for) is said beside it, and is never taken from the delivery.
/// </summary>
/// <param name="Problem">A <see cref="FactProblem"/> when it can't be read.</param>
internal sealed record AppObservation(AppEvidence? Evidence, string? Problem = null, string? Why = null, string? Scenario = null, string? Invocation = null)
{
    /// <summary>Evidence as the go <paramref name="invocation"/> delivered it: which go that was is the caller's to say, always, and never read from the delivery.</summary>
    public static AppObservation Of(AppEvidence evidence, string invocation, string? scenario = null) => new(evidence, null, null, scenario, invocation);

    /// <summary>
    /// For a delivery that can't be read as evidence: the things ("step/assertion") its driver calls failed, as far
    /// as that can be made out of it (<see cref="Read"/>). Never evidence, and never a failure: it only keeps a
    /// later pass from being taken as all that is known of a go that said otherwise.
    /// </summary>
    public IReadOnlyList<string>? Said { get; init; }

    /// <summary>
    /// What was delivered as <paramref name="delivered"/>, read strictly (<see cref="AppEvidence.Read"/>): something
    /// cut short, with anything after its end, of a version there is none of, with a property or an id twice, or with
    /// a property a verdict would be written in, is no evidence, and is kept as that with why. So is one with a value
    /// longer than a record keeps that isn't said to be cut (<see cref="AppAssertion.Cut"/>): it is read in no other way.
    /// </summary>
    public static AppObservation Read(string? delivered, string invocation, string? scenario = null)
    {
        var read = AppEvidence.Read(delivered);
        return read.Value is { } evidence ? Of(evidence, invocation, scenario)
            : new AppObservation(null, read.Problem ?? FactProblem.Invalid, read.Why ?? "The application evidence can't be read.", scenario, invocation) { Said = Failing(delivered) };
    }

    /// <summary>How many things a delivery that can't be read is listened to for, and how long a name of one may be.</summary>
    private const int MostSaid = 200, LongestSaid = 400;

    /// <summary>
    /// What <paramref name="delivered"/>, which is no evidence, calls failed.
    /// <para>Where it is one whole JSON it is judged by its own members and by nothing else: the names of the
    /// things in its list of what it saw ("assertions", of the delivery itself or of each delivery in a list at
    /// the top) whose outcome it gives as failed. The words standing anywhere else in it (in a member nobody knows,
    /// inside a text) are not the driver's word for anything it saw, and say nothing.</para>
    /// <para>Only where it is not one whole JSON (cut short, with something after its end, two values in one text,
    /// no JSON at all) is it looked through as the text it is: wherever it calls an outcome failed, in whatever
    /// capitals, named by the step and the id that stand in the same braces as those words, and by
    /// <see cref="SomethingFailed"/> where none do (never by a step and id from somewhere else in the text).</para>
    /// <para>Nothing else of it is read, and nothing of it is believed: it is never a failure, and only keeps a
    /// pass from being all that is known. Where it calls nothing failed there is nothing: a delivery that hides
    /// that it failed (in an escaped spelling, in another encoding, in other quotes, or in no text at all) says
    /// nothing here, and is shown as what can't be read.</para>
    /// </summary>
    private static IReadOnlyList<string>? Failing(string? delivered)
    {
        if (delivered == null) return null;
        // No more of it is looked through than a record may be long: what is longer is listened to as far as that.
        // (Bytes, as a record's limit is: as UTF-8. Where the cut falls inside a character, that character reads as none.)
        if (delivered.Length > FactObject.MaxBytes / 3 && System.Text.Encoding.UTF8.GetBytes(delivered) is { Length: > FactObject.MaxBytes } bytes)
            delivered = System.Text.Encoding.UTF8.GetString(bytes, 0, FactObject.MaxBytes);
        var failed = new SortedSet<string>(StringComparer.Ordinal);
        try
        {
            // One whole JSON: its own members, every one of them where a name stands twice, and nothing else of it.
            using var whole = System.Text.Json.JsonDocument.Parse(delivered);
            var root = whole.RootElement;
            foreach (var one in root.ValueKind == System.Text.Json.JsonValueKind.Array ? root.EnumerateArray().Take(MostSaid).ToList() : [root])
                if (one.ValueKind == System.Text.Json.JsonValueKind.Object)
                    foreach (var seen in one.EnumerateObject().Where(m => m.NameEquals("assertions") && m.Value.ValueKind == System.Text.Json.JsonValueKind.Array))
                        foreach (var item in seen.Value.EnumerateArray().Take(MostSaid * 10))
                        {
                            if (item.ValueKind != System.Text.Json.JsonValueKind.Object || failed.Count >= MostSaid) continue;
                            string? Text(string name) => item.EnumerateObject().Where(m => m.NameEquals(name) && m.Value.ValueKind == System.Text.Json.JsonValueKind.String).Select(m => m.Value.GetString()).FirstOrDefault();
                            if (!item.EnumerateObject().Any(m => m.NameEquals("outcome") && m.Value.ValueKind == System.Text.Json.JsonValueKind.String && string.Equals(m.Value.GetString(), AssertionOutcome.Failed, StringComparison.OrdinalIgnoreCase))) continue;
                            failed.Add(Text("step") is { } step && Text("id") is { } id && step.Length + id.Length < LongestSaid ? step + "/" + id : SomethingFailed);
                        }
            return failed.Count == 0 ? null : [.. failed];
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or ArgumentException or InvalidOperationException or FormatException)
        {
            // Not one whole JSON (cut short, something after its end, two values, no JSON): it is looked through as the text it is, below.
            failed.Clear();
        }
        // As a text: wherever it calls an outcome failed, in whatever capitals. It is named by the step and the id that stand in the same braces as those
        // words (the nearest brace before them that is still open there), and by nothing where none do: never by what stands in other braces.
        for (var said = SaysFailed.Match(delivered); said.Success && failed.Count < MostSaid; said = said.NextMatch())
        {
            var from = delivered.LastIndexOf('{', said.Index);
            var open = from >= 0 && delivered.IndexOf('}', from, said.Index - from) < 0;
            var to = delivered.IndexOf('}', said.Index);
            var around = open ? delivered[from..(to < 0 ? delivered.Length : to)] : "";
            var (step, id) = (NamesStep.Match(around), NamesId.Match(around));
            failed.Add(step.Success && id.Success ? step.Groups[1].Value + "/" + id.Groups[1].Value : SomethingFailed);
        }
        return failed.Count == 0 ? null : [.. failed];
    }

    /// <summary>In <see cref="Said"/>: something is called failed, and which thing can't be made out.</summary>
    public const string SomethingFailed = "(something)";

    private const System.Text.RegularExpressions.RegexOptions Linear = System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.NonBacktracking;
    private static readonly System.Text.RegularExpressions.Regex SaysFailed = new("\"outcome\"\\s*:\\s*\"failed\"", Linear | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
        NamesStep = new("\"step\"\\s*:\\s*\"([^\"\\\\]{1,190})\"", Linear), NamesId = new("\"id\"\\s*:\\s*\"([^\"\\\\]{1,190})\"", Linear);
}

/// <summary>Everything a judgment is made from. Nothing else is looked at: no clock, no file, no process.</summary>
/// <param name="Configured">Whether application tests are set up for the run at all.</param>
/// <param name="Scenarios">The scenarios asked about, as whoever asks has them. A set. Each is judged only as one the run approved (<paramref name="Approved"/>).</param>
/// <param name="Target">What is asked about.</param>
/// <param name="Observations">What was delivered for it. A set: the order says nothing.</param>
/// <param name="Starting">The commit the run started from, as it was asked about; null where it wasn't. It has to be the commit <paramref name="Target"/> names as its base, asked about as the baseline of the same run: anything else shows nothing of where the result started.</param>
/// <param name="Baseline">What was delivered for <paramref name="Starting"/>. A set.</param>
/// <param name="Availability">Whether each scenario can be run on this machine, where that was looked at.</param>
/// <param name="Approved">The scenarios the run approved, as the run recorded them. A scenario is judged only when it is exactly one of them; null where the run says nothing, and then none is.</param>
internal sealed record AppJudgeRequest(bool Configured, IReadOnlyList<AppAsked> Scenarios, AppTarget Target, IReadOnlyList<AppObservation> Observations,
    AppTarget? Starting = null, IReadOnlyList<AppObservation>? Baseline = null, IReadOnlyList<AppRequirement>? Availability = null, IReadOnlyList<AppHeld>? Approved = null)
{
    /// <summary>
    /// The goes the person the run is for set aside (<see cref="AppGoSetAside"/>). A set. Whoever asks passes only
    /// what that person decided, as the run recorded it: never anything a worker, a driver or an application said.
    /// </summary>
    public IReadOnlyList<AppGoSetAside> SetAside { get; init; } = [];

    /// <summary>What the person the run is for decided of a bug fix whose starting commit did not start (<see cref="AppStartDidNotRun"/>). A set, passed on as <see cref="SetAside"/> is.</summary>
    public IReadOnlyList<AppStartDidNotRun> StartDidNotRun { get; init; } = [];
}

/// <summary>
/// The word of the person the run is for that one go is left out of a judgment: nothing the host says of it and
/// nothing delivered for it counts, for or against, at either commit, and it is no go when goes are counted. It is
/// for a go that can't be gone by and can't be run away (a delivery that names a failure and is no evidence stands
/// against every pass after it, for good). It is that person's alone: one whose <paramref name="Role"/> is not
/// <see cref="AppAuthorityRole.Owner"/>, or that names no decision, sets nothing aside, and that it was tried is
/// said. The role is the caller's word, as every role here is: whoever asks makes one only from an owner's decision
/// the run recorded. A go set aside is shown as that (<see cref="AppReason.SetAside"/>), with the decision.
/// </summary>
/// <param name="InvocationId">The go, as the host names it.</param>
/// <param name="Role">An <see cref="AppAuthorityRole"/>: who set it aside.</param>
/// <param name="DecisionId">The recorded decision it was set aside by.</param>
/// <param name="Why">Why, in that person's words: shown, bounded, and never acted on.</param>
internal sealed record AppGoSetAside(string InvocationId, string Role, string DecisionId, string Why);

/// <summary>
/// The word of the person the run is for that, for one bug fix's scenario, the commit the run started from not
/// starting is the bug. It is of one scenario as it is judged (<paramref name="Scenario"/> and
/// <paramref name="Identity"/>) at one starting commit (<paramref name="Commit"/>), and says nothing of any other.
/// </summary>
/// <param name="Scenario">The scenario's id.</param>
/// <param name="Identity">The <see cref="AppPinned.Identity"/> it is judged under.</param>
/// <param name="Commit">The commit the run started from, as the baseline was asked about.</param>
/// <param name="Role">An <see cref="AppAuthorityRole"/>: who decided.</param>
/// <param name="DecisionId">The recorded decision.</param>
/// <param name="Why">Why, in that person's words: shown, bounded, and never acted on.</param>
internal sealed record AppStartDidNotRun(string Scenario, string Identity, string Commit, string Role, string DecisionId, string Why);

/// <summary>One thing the scenario expects, and what comparing came to in one go.</summary>
/// <param name="Result">An <see cref="AppCompare"/>.</param>
/// <param name="Expected">What the approved scenario expects, as canonical JSON: never what the evidence says was expected. As it is shown (<see cref="AppJudge.Show"/>).</param>
/// <param name="Actual">What the go says it saw, as canonical JSON and as it is shown (<see cref="AppJudge.Show"/>): bounded, with nothing in it left to act; null where it reports nothing.</param>
/// <param name="Reported">What the driver itself called it (an <see cref="AssertionOutcome"/>); null where it reports nothing. Shown, and never gone by.</param>
internal sealed record AppCompared(string Step, string Id, string Result, string Expected, string? Actual, string? Reported)
{
    public string Name => Step + "/" + Id;
}

/// <summary>One go of the driver that is gone by, kept apart from every other.</summary>
/// <param name="Outcome">What this go alone comes to: <see cref="AppFact.Passed"/>, <see cref="AppFact.Failed"/>, <see cref="AppFact.Inconclusive"/> or <see cref="AppFact.Cancelled"/>.</param>
/// <param name="Reasons">What its evidence is worth.</param>
/// <param name="WrongBuild">Whether something else answered than the host built and started for this go (another build, or another process): it blocks, and nothing it saw is compared.</param>
/// <param name="Sequence">Where the go comes among the host's goes (<see cref="AppHostGo.Sequence"/>).</param>
/// <param name="Completion">An <see cref="AppCompletion"/>, as the go says of itself; incomplete where the host saw the application not run as it should, whatever the go says. What a go that didn't go to its end saw counts neither as held nor as failed.</param>
/// <param name="Whole">Whether it is a go that settles what came before it: what the host built and started for it answered, it went to its end, and everything it started was put away, by the driver's word and by the host's.</param>
internal sealed record AppAttempt(string EvidenceId, string InvocationId, string Fingerprint, string Outcome, IReadOnlyList<AppWhy> Reasons, IReadOnlyList<AppCompared> Assertions,
    string? Process, string? Build, bool WrongBuild, long Sequence, string Completion, bool Whole);

/// <summary>A delivery that is not gone by, and why.</summary>
/// <param name="Code">An <see cref="AppReason"/>.</param>
/// <param name="Moved">For one of something else: what differs, each an <see cref="AppStale"/>.</param>
/// <param name="Differs">Where it reports something the scenario doesn't expect: what, of the things that are expected, it saw not to be as approved, compared here. Shown; nothing of a refused delivery counts.</param>
internal sealed record AppRejected(string? EvidenceId, string? InvocationId, string Code, string Why, IReadOnlyList<string> Moved, IReadOnlyList<AppCompared>? Differs = null);

/// <summary>One failure on the result, or one thing put right, by its stable name.</summary>
/// <param name="Kind">An <see cref="AppFindingKind"/>.</param>
/// <param name="Actual">What was seen on the result, as it is shown (<see cref="AppJudge.Show"/>); where goes saw different things, the first few of them.</param>
/// <param name="Before">What was seen on the starting commit, where it failed there.</param>
/// <param name="Seen">In how many goes of their own it was seen so on the result.</param>
internal sealed record AppFinding(string Step, string Id, string Kind, string Expected, string? Actual, string? Before, int Seen)
{
    public string Name => Step + "/" + Id;
}

/// <summary>What the commit the run started from showed of a scenario, judged as the result is and kept beside it.</summary>
/// <param name="State">An <see cref="AppFact"/>, before any rule of the kind of work.</param>
internal sealed record AppBaseline(string State, string Quality, IReadOnlyList<string> Failing, IReadOnlyList<string> Held, IReadOnlyList<AppAttempt> Attempts, IReadOnlyList<AppRejected> Rejected, IReadOnlyList<AppWhy> Reasons);

/// <summary>
/// What one scenario comes to, worked out by the host from what was delivered, with everything it was worked out
/// from: the verdict (<paramref name="State"/>) and what the evidence is worth (<paramref name="Quality"/>,
/// <paramref name="Reasons"/>) are two things, each failure and each thing put right is named for itself, every go
/// is kept apart, and what was not gone by is kept with why.
/// </summary>
/// <param name="State">An <see cref="AppFact"/>.</param>
/// <param name="Quality">An <see cref="AppEvidenceQuality"/>.</param>
/// <param name="Key">For a failure: what exactly this is a judgment of (<see cref="AppJudge.Key"/>), which a recorded exception has to name. A digest: bounded however much failed.</param>
/// <param name="Explanation">All of it in words, the same for the same facts in whatever order they came.</param>
/// <param name="Summary">The short of it, for a line.</param>
internal sealed record AppScenarioResult(string Id, int Version, bool Required, string Collection, string Intent, string Identity, string State, string Quality, IReadOnlyList<AppWhy> Reasons,
    IReadOnlyList<AppFinding> Findings, IReadOnlyList<AppAttempt> Attempts, IReadOnlyList<AppRejected> Rejected, AppBaseline? Baseline, AppRepair Repair, string? Key, string Summary, string Explanation)
{
    /// <summary>What <see cref="Key"/> is the digest of, each part in words, to show beside it: the key itself says nothing to a reader.</summary>
    public IReadOnlyList<string> KeyParts { get; init; } = [];

    /// <summary>For a failure: the same on whatever commit and whatever the starting commit showed (<see cref="AppJudge.Key"/>).</summary>
    public string? StableKey { get; init; }

    /// <summary>An <see cref="AppNext"/>: what whoever asked does next about this scenario.</summary>
    public string Next { get; init; } = "";

    /// <summary>What a person's recorded decision changed of this judgment (goes set aside, a starting commit that did not start taken as the bug), in words; null where none did. It is said of a pass too.</summary>
    public string? Rests { get; init; }

    /// <summary>Whether whoever writes the change is given nothing of what it expects.</summary>
    public bool Withheld => Collection != AppCollection.Disclosed;

    private static string Count(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The failure a decision shows first: the first the change owes in the approved order, or the first of all.</summary>
    public AppFinding? First => Findings.FirstOrDefault(f => f.Kind == AppFindingKind.New) ?? Findings.FirstOrDefault(f => f.Kind == AppFindingKind.Existing);

    /// <summary>What <see cref="FactsDecision"/> takes, for the owner, a test designer and the host.</summary>
    public ScenarioFact Fact => new(Id, Required, State, State == AppFact.Passed ? Rests : Summary, State == AppFact.Failed ? First?.Name : null, State == AppFact.Failed ? First?.Expected : null,
        State == AppFact.Failed ? First?.Actual : null, Repair.Eligible, Key);

    /// <summary>The name a scenario that is held back goes by where its own would say what it is about.</summary>
    public string Handle => Withheld ? "withheld-" + Canonical.Digest("appWithheld", new JsonObject { ["identity"] = Identity })[7..19] : Id;

    /// <summary>
    /// The same judgment as whoever writes the change may be given it. Of a disclosed scenario, all of it. Of one
    /// that is held back: its state, how many things failed and whether a repair may be given, under a name that
    /// says nothing, with no step, no assertion, nothing that was expected or seen, and no key.
    /// </summary>
    public ScenarioFact Redacted => !Withheld ? Fact : new ScenarioFact(Handle, Required, State, State == AppFact.Passed ? Rests : Rests == null ? RedactedSummary : $"{Rests} {RedactedSummary}", Eligible: Repair.Eligible);

    private string RedactedSummary
    {
        get
        {
            var failed = Findings.Count(f => f.Kind is AppFindingKind.New or AppFindingKind.Existing);
            var fresh = Findings.Count(f => f.Kind == AppFindingKind.New);
            var said = new List<string>();
            if (State == AppFact.Failed) said.Add($"{Count(failed)} of the things it expects {(failed == 1 ? "was" : "were")} not seen as expected, {Count(fresh)} of them not known to fail before this change.");
            said.AddRange(Reasons.Select(r => r.Code).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(AppReason.Text));
            said.Add("What it expects is held back from whoever writes the change.");
            return string.Join(" ", said);
        }
    }

    /// <summary><see cref="Explanation"/> as whoever writes the change may be given it.</summary>
    public string RedactedExplanation => !Withheld ? Explanation
        : $"A scenario that is held back ({Handle}, {(Required ? "required" : "optional")}) {AppJudge.Verb(State)}. {RedactedSummary}";
}

/// <summary>
/// What the approved scenarios come to for one thing that was asked about. Worked out by <see cref="AppJudge.Judge"/>
/// and by nothing else: a driver delivers what it saw, the application under test delivers nothing, and neither has
/// anywhere to write a verdict.
/// </summary>
/// <param name="Scenarios">Each scenario's judgment, by name in one order.</param>
/// <param name="Unplaced">Deliveries that are of no scenario that was asked about.</param>
internal sealed record AppJudgment(bool Configured, IReadOnlyList<AppScenarioResult> Scenarios, IReadOnlyList<AppRejected> Unplaced)
{
    /// <summary>No application test is set up: nothing is asked and nothing is said.</summary>
    public static readonly AppJudgment NotConfigured = new(false, [], []);

    /// <summary>What <see cref="FactsDecision"/> takes.</summary>
    public AppVerdict Verdict => Configured ? new AppVerdict(true, [.. Scenarios.Select(s => s.Fact)]) : AppVerdict.NotConfigured;

    /// <summary>The same as someone in <paramref name="role"/> (an <see cref="AppActorRole"/>) may be given it: a scenario of a collection they are not given is said in its redacted form.</summary>
    public AppVerdict For(string role) => Configured ? new AppVerdict(true, [.. Scenarios.Select(s => AppCollection.Given(s.Id, role) ? s.Fact : s.Redacted)]) : AppVerdict.NotConfigured;

    /// <summary>Every scenario's explanation, a line each, as someone in <paramref name="role"/> may be given it.</summary>
    public string Explain(string role = AppActorRole.Host) => string.Join("\n", Scenarios.Select(s => AppCollection.Given(s.Id, role) ? s.Explanation : s.RedactedExplanation));

    public AppScenarioResult? Of(string scenario) => Scenarios.FirstOrDefault(s => s.Id == scenario);
}
