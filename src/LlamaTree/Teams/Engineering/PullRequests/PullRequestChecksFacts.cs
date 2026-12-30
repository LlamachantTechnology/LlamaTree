using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

// What the checks of a pull request come to, worked out from one reading of it (PrSnapshot, and what was read
// beside it, PrObservation). Nothing here asks GitHub anything, looks at a clock of its own or does anything about
// what it finds. A check's name, a workflow's name and every other word of GitHub's are data: they are compared
// whole, and nothing is read out of them. Each has a form to show beside the one to compare (Shown, WorkflowShown,
// ProducerShown, DisagreementsShown: PrShown.Name, a code span with nothing unseen in it), which is the only form
// that is put on a page or into a sentence; the other is for comparing alone.

/// <summary>
/// What one check, or one thing that is required, comes to on the pull request's head. Each is itself, and only
/// <see cref="Passed"/> is a pass.
/// </summary>
internal static class PrCheckState
{
    /// <summary>Over, with success, in the latest go that is known, reported against the head.</summary>
    public const string Passed = "passed";
    /// <summary>Over, with failure (a commit status: failure or error).</summary>
    public const string Failed = "failed";
    /// <summary>Queued, under way or waiting, with nothing of it over before.</summary>
    public const string Pending = "pending";
    /// <summary>Gone at again: a later go is queued or under way. What an earlier go came to is history, and is not gone by.</summary>
    public const string Rerunning = "rerunning";
    /// <summary>Required, and not there, in a reading that read every check whole.</summary>
    public const string Missing = "missing";
    /// <summary>Required, and not among what was read, in a reading that did not read every check: it may be there.</summary>
    public const string NotSeen = "notSeen";
    /// <summary>GitHub's "skipped".</summary>
    public const string Skipped = "skipped";
    /// <summary>GitHub's "neutral".</summary>
    public const string Neutral = "neutral";
    /// <summary>GitHub's "cancelled".</summary>
    public const string Cancelled = "cancelled";
    /// <summary>GitHub's "timed_out".</summary>
    public const string TimedOut = "timedOut";
    /// <summary>GitHub's "action_required".</summary>
    public const string ActionRequired = "actionRequired";
    /// <summary>GitHub's "stale": GitHub itself gave the check up as out of date.</summary>
    public const string StaleOnHost = "staleOnHost";
    /// <summary>Reported against another commit than the head.</summary>
    public const string OtherCommit = "otherCommit";
    /// <summary>Its result is of an earlier go at its workflow run: a later go is over and reported nothing under this name.</summary>
    public const string OlderAttempt = "olderAttempt";
    /// <summary>
    /// For something the project expects of the repository's own workflows: a job of that name passed, and the
    /// workflow it is a job of is not shown to be one the base has unchanged (its file is not known, what the pull
    /// request changes was not handed over, or the pull request changes that very file). A pull request, a fork's
    /// included, can bring a workflow of its own with a job of any name: by its name alone a job is not the check
    /// that was meant. Not a pass.
    /// </summary>
    public const string NameOnly = "nameOnly";
    /// <summary>For something required of one app: a check of that name is there, made by another.</summary>
    public const string WrongProducer = "wrongProducer";
    /// <summary>For something required of one app: a check of that name is there, and which app made it isn't known.</summary>
    public const string ProducerUnknown = "producerUnknown";
    /// <summary>Several results stand under one name or one identity, and they are not the same.</summary>
    public const string Mixed = "mixed";
    /// <summary>For something required: a check that shows under its name is there, and its name is not known to be, letter for letter, the one required (it differs by what does not show, or the reading is one kept from before names were told apart).</summary>
    public const string NameUnknown = "nameUnknown";
    /// <summary>A word of GitHub's that this LlamaTree doesn't know, or several commit statuses of which the latest isn't known.</summary>
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All = [Passed, Failed, Pending, Rerunning, Missing, NotSeen, Skipped, Neutral, Cancelled, TimedOut, ActionRequired, StaleOnHost, OtherCommit, OlderAttempt,
        WrongProducer, ProducerUnknown, Mixed, NameUnknown, Unknown];
}

/// <summary>Who holds the pull request to a check.</summary>
internal static class PrRequiredBy
{
    /// <summary>Neither list names it.</summary>
    public const string None = "none";
    /// <summary>GitHub's own rules for the branch.</summary>
    public const string Host = "host";
    /// <summary>The project's own list.</summary>
    public const string Project = "project";
    /// <summary>Both, in the same words.</summary>
    public const string Both = "both";
    /// <summary>Neither list is known, so whether anything holds the pull request to it isn't.</summary>
    public const string Unknown = "unknown";
}

/// <summary>What one of the two lists of required checks comes to, each for itself.</summary>
internal static class PrSideState
{
    /// <summary>The list is known, names something, and everything it names passed.</summary>
    public const string Passed = "passed";
    /// <summary>Something it names ended without passing (failed, timed out, cancelled, waiting on someone).</summary>
    public const string Failed = "failed";
    /// <summary>Something it names is still to end, and nothing it names is worse.</summary>
    public const string Pending = "pending";
    /// <summary>Something it names is neither passed, failed nor under way (missing, skipped, of another app, mixed, …).</summary>
    public const string NotPassed = "notPassed";
    /// <summary>The list is known and names nothing.</summary>
    public const string NothingRequired = "nothingRequired";
    /// <summary>The project keeps no list. Only said of the project's.</summary>
    public const string NotKept = "notKept";
    /// <summary>The list could not be read, or not all of it, or not all of it is understood.</summary>
    public const string Unknown = "unknown";
}

/// <summary>Why a decision about a pull request's checks is what it is. A code, never shown by itself.</summary>
internal static class PrChecksReason
{
    /// <summary>The function is a shape only.</summary>
    public const string NotThereYet = "notThereYet";
    public const string NoSnapshot = "noSnapshot", SnapshotInvalid = "snapshotInvalid", ObservationMismatch = "observationMismatch", Closed = "closed", Merged = "merged";
    /// <summary>The watch doesn't say that what it shows is current.</summary>
    public const string NotCurrent = "notCurrent";
    /// <summary>The head or the base that is asked about is not the snapshot's.</summary>
    public const string HeadMoved = "headMoved", BaseMoved = "baseMoved";
    /// <summary>The snapshot was read longer ago than is gone by.</summary>
    public const string TooOld = "tooOld";
    /// <summary>A source of the reading was not read whole.</summary>
    public const string SourceIncomplete = "sourceIncomplete";
    /// <summary>
    /// A source the checks rest on was not read whole for a reason that reading again does not change (more of it
    /// than one reading reads, something GitHub does not answer to this account): a person has to look, and the next
    /// thing to do is never to read again.
    /// </summary>
    public const string SourceLimit = "sourceLimit";
    /// <summary>What GitHub requires of the branch was not read whole.</summary>
    public const string HostPolicyUnknown = "hostPolicyUnknown";
    /// <summary>A rule applies to the branch whose kind this LlamaTree doesn't know to ask for no check.</summary>
    public const string RuleNotUnderstood = "ruleNotUnderstood";
    /// <summary>The project's list that was handed over is not the one the snapshot was read against.</summary>
    public const string ProjectListMismatch = "projectListMismatch";
    /// <summary>The project's list is not whole (a producer of no known form, or for a check it does not expect): it is not gone by, and nothing is said to have passed.</summary>
    public const string ProjectListInvalid = "projectListInvalid";
    /// <summary>Both lists are known (or the project keeps none) and nothing is required: nothing is said to have passed.</summary>
    public const string NothingRequired = "nothingRequired";
    public const string AllRequiredPassed = "allRequiredPassed";
    /// <summary>Everything required is met, and at least one of the checks GitHub alone requires is met by a skip (or, where that is turned on, by ending neutral) and not by a pass. It counts as GitHub counts it, and is never worded as passed.</summary>
    public const string RequiredMetBySkip = "requiredMetBySkip";

    /// <summary>The code for something required being in <paramref name="state"/> (a <see cref="PrCheckState"/>): "requiredFailed", "requiredMissing", ….</summary>
    public static string Required(string state) => "required" + (state.Length == 0 ? "" : char.ToUpperInvariant(state[0]) + state[1..]);
}

/// <summary>What a check was run on, as far as anything here shows it.</summary>
internal static class PrCheckLinkage
{
    /// <summary>
    /// Only the commit GitHub reports it against is known. Which commit the job checked out (the head, GitHub's test
    /// merge, something else) nothing here proves.
    /// </summary>
    public const string ReportedOnly = "reportedOnly";
    /// <summary>Its workflow run was started for a merge queue's group ("merge_group"): it is of that group, not of the head alone.</summary>
    public const string MergeGroup = "mergeGroup";
    /// <summary>
    /// Its workflow run was started by "pull_request". GitHub runs such a workflow on its own test merge of the head
    /// into the base unless the workflow checks out something else (said from memory of GitHub's documentation, and
    /// not proven by anything read): it is reported against the head and was most likely not run on the head alone.
    /// </summary>
    public const string TestMerge = "testMerge";
}

/// <summary>How a check run is tied to a workflow, which is part of what it is known by.</summary>
internal static class PrCheckTie
{
    /// <summary>It is a job of a run of a workflow GitHub names by its number: known by that number, never by the workflow's display name.</summary>
    public const string Workflow = "workflow";
    /// <summary>It belongs to no workflow run (another app's check, a commit status): known by who made it and its name.</summary>
    public const string None = "none";
    /// <summary>It belongs to a workflow run, and which workflow that is was not read. Known by that one run: it is never taken for the same check in another form.</summary>
    public const string Unknown = "unknown";
}

/// <summary>One delivery of a check: one check run or one commit status, as the snapshot has it.</summary>
internal sealed record PrCheckDelivery(string Source, string Id, string Commit, string Status, string? Conclusion, string? RunId, int? Attempt);

/// <summary>
/// One check on the pull request, as one thing: every delivery of it (each go at its run, each status of its
/// context), with the one that stands. Two jobs called "test" from two apps, two workflows or two events are two of
/// these; the same job gone at twice is one, with both goes kept.
/// </summary>
/// <param name="Key">
/// What it is known by: a digest of where it came from, who made it (the app's number), GitHub's number for its
/// workflow, what started the workflow and its name (a commit status: of its context alone, as GitHub keeps one
/// latest status per context). The name a workflow shows is not in it. Where the app's number or the workflow was
/// not read, the key is of another form (<paramref name="Tie"/>) and never equal to the whole one: a reproduction
/// or anything else kept by key does not carry over between forms. A repair is keyed on the delivery
/// (<see cref="FeedbackRef"/>, GitHub's own id for the check run or status), which does not depend on any of this.
/// </param>
/// <param name="WorkflowId">GitHub's number for the workflow; null when it is of none or that was not read.</param>
/// <param name="Tie">A <see cref="PrCheckTie"/>.</param>
/// <param name="RunConclusion">How the go at the workflow run that the standing delivery is of ended, in the snapshot's words; null when it is of no run, or that go is not over.</param>
/// <param name="CarriedOver">Whether its pass is one of an earlier go at its run, kept because the later go ended in success and does not list it. Rests on an assumption about GitHub that was not checked.</param>
/// <param name="Source">A <see cref="PrCheckSource"/>.</param>
/// <param name="Producer">Who made it, as the snapshot names a producer.</param>
/// <param name="AppId">GitHub's number for the app that made the delivery that stands; null when it wasn't read.</param>
/// <param name="Name">Its name, as GitHub gave it. Data.</param>
/// <param name="Workflow">The workflow it is a job of, and <paramref name="Event"/> what started that; null for a check that is part of no run that was read.</param>
/// <param name="State">A <see cref="PrCheckState"/>.</param>
/// <param name="Why">For anything but a pass, what is behind the state, in LlamaTree's words.</param>
/// <param name="Standing">The delivery its state is of, when it is of one alone; null when several stand or none does.</param>
/// <param name="Deliveries">Every delivery, in one order. Earlier goes are kept.</param>
/// <param name="FailedBefore">Whether a delivery against the head failed where what stands now passed or is under way: the same commit, two outcomes.</param>
/// <param name="RequiredBy">A <see cref="PrRequiredBy"/>.</param>
/// <param name="Reported">The commit the delivery that stands is reported against; null with <paramref name="Standing"/>.</param>
/// <param name="Tested">The commit it is proven to have been run on. Nothing in a reading of GitHub proves that, so it is null: a green check never shows where a local result came from.</param>
/// <param name="Linkage">A <see cref="PrCheckLinkage"/>.</param>
internal sealed record PrCheckFact(string Key, string Source, string Producer, string? AppId, string Name, string? Workflow, string? Event, string State, string? Why, PrCheckDelivery? Standing,
    IReadOnlyList<PrCheckDelivery> Deliveries, bool FailedBefore, string RequiredBy, string? Reported, string? Tested, string Linkage,
    string? WorkflowId = null, string Tie = PrCheckTie.None, bool CarriedOver = false, string? RunConclusion = null)
{
    /// <summary>The digest of its name as GitHub gave it, where every delivery of it has one and the same; null where that is not known. What a name is compared by: <see cref="Name"/> is the name made fit to show.</summary>
    public string? NameDigest { get; init; }
    /// <summary><see cref="Workflow"/> and <see cref="Producer"/> as they may be shown (<see cref="PrShown.Name"/>). The two themselves are GitHub's text as it came, for comparing, and are never put on a page or into a sentence.</summary>
    public string WorkflowShown => Workflow == null ? "" : PrShown.Name(Workflow);
    public string ProducerShown => Producer == null ? "" : PrShown.Name(Producer);
    /// <summary><see cref="Name"/> as it is put into a sentence or shown to a person (<see cref="PrShown.Name"/>): the name itself is data to compare, and is someone else's text.</summary>
    public string Shown => PrShown.Name(Name);
}

/// <summary>One thing that is required, and what it comes to.</summary>
/// <param name="Name">The name it is required under.</param>
/// <param name="AppId">The app it has to come from; null when any will do.</param>
/// <param name="RequiredBy"><see cref="PrRequiredBy.Host"/>, <see cref="PrRequiredBy.Project"/> or <see cref="PrRequiredBy.Both"/>.</param>
/// <param name="State">A <see cref="PrCheckState"/>.</param>
/// <param name="Holds">Whether it is met: passed, or (for GitHub's requirement alone, and only where the rules handed over say so) skipped or neutral.</param>
/// <param name="LetThroughByHost">Whether it is skipped or neutral and GitHub's own requirement: GitHub's documented rule counts that as met. Said beside the state, which stays what it is.</param>
/// <param name="Checks">The <see cref="PrCheckFact.Key"/> of each check held against it, in one order.</param>
/// <param name="Other">The keys of checks of that name that were not held against it (made by another app, or by one that isn't known).</param>
internal sealed record PrRequirementFact(string Name, string? AppId, string RequiredBy, string State, bool Holds, bool LetThroughByHost, IReadOnlyList<string> Checks, IReadOnlyList<string> Other, string? Why)
{
    /// <summary><see cref="Name"/> as it is put into a sentence or shown to a person (<see cref="PrShown.Name"/>).</summary>
    public string Shown => PrShown.Name(Name);
}

/// <summary>What is gone by beside the reading itself.</summary>
/// <param name="SkippedSatisfiesHost">
/// Whether a skipped check meets a requirement that is GitHub's alone. On unless the person turns it off (it is the
/// person's setting, handed over by whoever asks, and nothing read from GitHub changes it): GitHub's documented
/// rule counts a required check that was skipped as met, and to say "not passed" of what GitHub will merge would be
/// to decide otherwise than GitHub does. UNVERIFIED: that this is what GitHub does for every way a check comes to
/// be skipped. It is said beside wherever it is used, and it never holds for what the project expects.
/// </param>
/// <param name="NeutralSatisfiesHost">The same for a neutral one.</param>
/// <param name="MaxAge">How old a reading may be and still be gone by; null for any age (the watch's own word on freshness is still held to).</param>
/// <param name="AcceptedProducers">
/// Whose check may meet something the project expects where its list does not say who that check has to come
/// from (<see cref="PrProjectList.ProducerOf"/>, which stands alone where it says): each "app:" and GitHub's number for an app,
/// "user:" and GitHub's number for whoever posts a commit status, or <see cref="OwnWorkflows"/>. Null is
/// <see cref="OwnWorkflows"/> alone. Set by the person, never read from GitHub.
/// </param>
internal sealed record PrChecksRules(bool SkippedSatisfiesHost = true, bool NeutralSatisfiesHost = false, TimeSpan? MaxAge = null, IReadOnlyList<string>? AcceptedProducers = null)
{
    /// <summary>The jobs of the repository's own workflow runs at the head: check runs tied to a run that was read for this head.</summary>
    public const string OwnWorkflows = "workflows";
}

/// <summary>What is asked.</summary>
/// <param name="Snapshot">The reading; null when there is none.</param>
/// <param name="Observation">What was read beside it (which app made a check, which status is the latest, what GitHub requires, the project's list). Without it those are not known.</param>
/// <param name="Freshness">A <see cref="PrFreshness"/>, as the watch says it. Anything but <see cref="PrFreshness.Current"/> is not gone by.</param>
/// <param name="Head">The head that is asked about, in full, when whoever asks knows one (the candidate's parent, the link as validated); null to take the snapshot's.</param>
/// <param name="Base">The same for the base.</param>
/// <param name="Now">The time, from whoever asks. Only held against <see cref="PrChecksRules.MaxAge"/>.</param>
/// <param name="Link">The link the reading was made for, where whoever asks has it: then the pull request that was read has to be that link's. A reading that itself names its link (<see cref="PrObservation.Link"/>) is held to that without it; one that names none is gone by only with it.</param>
internal sealed record PrChecksAsk(PrSnapshot? Snapshot, PrObservation? Observation, string Freshness, string? Head = null, string? Base = null, DateTimeOffset? Now = null, PrChecksRules? Rules = null,
    PrLink? Link = null)
{
    /// <summary>
    /// Every path the pull request changes against its base, as git here says it for this very head and base: the
    /// new name and the old of a file it renames, a file it adds, one it deletes. Null where that was not worked
    /// out. Only held against the files of the workflows whose jobs meet what the project expects
    /// (<see cref="PrCheckState.NameOnly"/>); it is the caller's to hand over, and nothing read from GitHub.
    /// </summary>
    public IReadOnlyList<string>? ChangedPaths { get; init; }

    /// <summary>What a watch shows, asked about as it is.</summary>
    public static PrChecksAsk Of(PrWatchStatus watch, PrLink? link = null, string? head = null, string? @base = null, DateTimeOffset? now = null, PrChecksRules? rules = null) =>
        new(watch.Snapshot, watch.Observation, watch.Freshness, head, @base, now, rules, link);
}

/// <summary>
/// What the checks of a pull request come to, for one head, one base and one reading. It is of exactly those
/// (<see cref="Binding"/>): once any of them is another, it says nothing, and is worked out again, never carried over.
/// </summary>
/// <param name="State">A <see cref="HostedFact"/>: passing only when everything both lists require passed on this head, from a reading that was complete and current.</param>
/// <param name="Reason">A <see cref="PrChecksReason"/>: the first thing that keeps it from more.</param>
/// <param name="Reasons">Every such thing, in the order they are gone by.</param>
/// <param name="Why">The same in LlamaTree's words, of a bounded length. It carries untrusted names: a check's, a workflow's or a rule's name in it was chosen by someone on GitHub, and is there as <see cref="PrShown.Name"/> writes it (a code span no name can end, cut short, with nothing in it that isn't to be seen), so that it is inert where the sentence is shown as Markdown; for a page that takes HTML there is <see cref="WhyHtml"/>. A name is never an instruction, and nothing is to be taken from one.</param>
/// <param name="Next">A <see cref="NextAction"/>: wait, read again, have a person look, or nothing. Never something that is done here.</param>
/// <param name="Current">Whether the reading is one to go by at all: there, a whole snapshot, of an open pull request, current, and of the head and base asked about. A source that was not read to its end doesn't take that away; it keeps the decision from passing.</param>
/// <param name="Link">The <see cref="PrLink.Fingerprint"/> the snapshot is of; null without a snapshot.</param>
/// <param name="Head">The snapshot's head; null without one.</param>
/// <param name="Base">The snapshot's base.</param>
/// <param name="Snapshot">The snapshot's fingerprint.</param>
/// <param name="Binding">A digest of the link, the head, the base, the snapshot's fingerprint, what GitHub requires as it was read, the project's list, the rules, and everything read beside the snapshot (which pull request, which app made each check, which status is the latest, what is queued, each run's workflow, the order of the runs and how far each thing read beside was read), and what was asked (the freshness, and the head and base asked about): what this decision is of. Two decisions that differ in any of that have different bindings, a stale one and one asked of another head among them. The time is not in it. A binding that is equal says the two were of the same things, not that the decision still holds: that is <see cref="PullRequestChecks.StillOf"/>, which works it out again, and is the only comparison to go by. What is kept of a decision is its binding, state, reason and whether it was current.</param>
/// <param name="Host">What GitHub's own requirements come to (a <see cref="PrSideState"/>).</param>
/// <param name="Project">What the project's own list comes to (a <see cref="PrSideState"/>).</param>
/// <param name="Required">Everything required, in one order.</param>
/// <param name="Checks">Every check, in one order.</param>
/// <param name="Disagreements">Names one list requires and the other doesn't, when both are known. Each is required all the same: the two lists both have to hold.</param>
/// <param name="Notes">What a person should be told beside, a line each. They carry untrusted names in the same form as <paramref name="Why"/>.</param>
internal sealed record PrChecksDecision(string State, string Reason, IReadOnlyList<string> Reasons, string Why, string Next, bool Current, string? Link, string? Head, string? Base, string? Snapshot, string Binding,
    string Host, string Project, IReadOnlyList<PrRequirementFact> Required, IReadOnlyList<PrCheckFact> Checks, IReadOnlyList<string> Disagreements, IReadOnlyList<string> Notes)
{
    /// <summary>As the four facts carry it (<see cref="EngineeringFacts.Hosted"/>).</summary>
    public HostedState Hosted => new(State, Why);

    /// <summary>The number and <see cref="PullNodeId"/> of the pull request that was read beside the snapshot. With no link handed over they were held against nothing: see <see cref="IsOf"/>.</summary>
    public int? PullNumber { get; init; }
    public string? PullNodeId { get; init; }

    /// <summary>
    /// Whether this is of the pull request <paramref name="link"/> names: the link's fingerprint is the one the
    /// reading was of, and the pull request that was read beside it has the link's number and its own id. A decision
    /// made with no link handed over was held only to what the reading itself says it is of (a snapshot keeps the
    /// link's fingerprint and not the number), so whoever keeps the link asks this before going by the decision.
    /// </summary>
    public bool IsOf(PrLink? link) => Link != null && link is { Number: not null, NodeId: not null, Problem: null } && Link == link.Fingerprint && PullNumber == link.Number && PullNodeId == link.NodeId;

    /// <summary>
    /// What GitHub requires for a merge beside the checks, in LlamaTree's words (names of GitHub's among them are
    /// quoted), where <see cref="AlsoRequiredKnown"/>. <see cref="HostedFact.Passing"/> says the required checks
    /// passed and nothing more: it is never "ready" or "would merge", and with anything here, or with this not
    /// known, whoever shows it says "the checks passed; GitHub also requires …".
    /// </summary>
    public IReadOnlyList<string> AlsoRequired { get; init; } = [];
    /// <summary>Whether what GitHub requires of the branch was read whole, so that <see cref="AlsoRequired"/> is all of it that is known of.</summary>
    public bool AlsoRequiredKnown { get; init; }

    /// <summary>Workflow runs on the head that GitHub could not start. Such a run has no job and no check: it is here, and <see cref="PullRequestTriage"/> sorts it as of how the checks are set up.</summary>
    public IReadOnlyList<PrUnstartedRun> Unstarted { get; init; } = [];

    /// <summary>
    /// Whether reviews, comments and review threads were read whole. The checks do not rest on them and the state
    /// is the same either way; without them, whether the reviews and resolved conversations in
    /// <see cref="AlsoRequired"/> are there is not known, and that is all it says.
    /// </summary>
    public bool ReviewsRead { get; init; }
    /// <summary>Whether the pull request is a draft. It changes nothing of what the checks come to, and is said in a note.</summary>
    public bool Draft { get; init; }
    /// <summary><see cref="Disagreements"/> as they may be shown (<see cref="PrShown.Name"/>), in the same order.</summary>
    public IReadOnlyList<string> DisagreementsShown { get; init; } = [];

    /// <summary><see cref="Why"/> for a page that takes HTML (<see cref="PrShown.Html"/>); <see cref="Why"/> itself is for what shows Markdown or plain text.</summary>
    public string WhyHtml => PrShown.Html(Why);
    /// <summary><see cref="Notes"/> for a page that takes HTML.</summary>
    public IReadOnlyList<string> NotesHtml => [.. Notes.Select(PrShown.Html)];
}

/// <summary>A workflow run GitHub could not start: its id, the go, and the workflow's name and event as GitHub gave them (a name is someone else's text).</summary>
internal sealed record PrUnstartedRun(string RunId, int Attempt, string? Workflow, string? Event)
{
    /// <summary><see cref="Workflow"/> as it may be shown (<see cref="PrShown.Name"/>).</summary>
    public string WorkflowShown => Workflow == null ? "" : PrShown.Name(Workflow);
}
