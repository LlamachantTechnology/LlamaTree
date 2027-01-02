using LlamaTree.Git.GitHub;

namespace LlamaTree.Teams.Engineering.PullRequests;

// What a check that did not pass is taken to be, from what there is to show it and from nothing else. A conclusion
// is one of GitHub's documented words; an annotation is where it says it is; a local reproduction is what a local
// run found. No log is read and no message is taken to mean anything. What nothing shows is unknown.

/// <summary>What a check that did not pass is taken to be.</summary>
internal static class PrFailureKind
{
    /// <summary>The change owes it: it fails on the head and holds on the base (a local reproduction with its control, or the same check's own result on the base).</summary>
    public const string Product = "product";
    /// <summary>It holds on the head alone and on the base, and fails on the two combined: the change and the base may not go together.</summary>
    public const string Integration = "integration";
    /// <summary>It is of how the checks themselves are set up: GitHub says the workflow run could not be started. Never taken from what the job wrote of itself.</summary>
    public const string Configuration = "configuration";
    /// <summary>It did not get to say anything about the change: GitHub's conclusion is cancelled or timed out.</summary>
    public const string Environment = "environment";
    /// <summary>It came out both ways on the same inputs: another go at the very same workflow run against the same commit passed, or a local run did both. An earlier run that passed is not that.</summary>
    public const string Flaky = "flaky";
    /// <summary>It fails on the base too (the same check's own result there, or the local control): not this change's doing, and a goal of its own to put right.</summary>
    public const string PreExisting = "preExisting";
    /// <summary>Nothing there is shows which. The default.</summary>
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All = [Product, Integration, Configuration, Environment, Flaky, PreExisting, Unknown];
}

/// <summary>What a kind was taken from, or what kept a failure from being more. Codes.</summary>
internal static class PrTriageEvidence
{
    public const string ConclusionCancelled = "conclusionCancelled", ConclusionTimedOut = "conclusionTimedOut", ConclusionActionRequired = "conclusionActionRequired", ConclusionUnknown = "conclusionUnknown";
    /// <summary>Another go at the very same workflow run against the same commit passed.</summary>
    public const string OtherAttemptPassed = "otherAttemptPassed";
    public const string BaseFailed = "baseFailed", BasePassed = "basePassed";
    /// <summary>The same check's result on the base is not known (not read, not whole, of another commit, not there, or not one result).</summary>
    public const string BaseUnknown = "baseUnknown";
    /// <summary>Every failure-level annotation GitHub lists for the check is in a file under ".github/". A note only: an annotation is the job's own text, and no kind is taken from it.</summary>
    public const string AnnotationsInWorkflowFiles = "annotationsInWorkflowFiles";
    public const string ReproducedOnHead = "reproducedOnHead", ControlPassed = "controlPassed", ControlFailed = "controlFailed", OnlyCombinedFails = "onlyCombinedFails", NotReproduced = "notReproduced",
        ToolUnavailable = "toolUnavailable", LocalFlaky = "localFlaky";
    /// <summary>A reproduction was handed over that is of another head, base, check or profile. It is not gone by.</summary>
    public const string ReproductionStale = "reproductionStale";
    public const string NoProfile = "noProfile", AmbiguousProfile = "ambiguousProfile";
    /// <summary>GitHub says the workflow run the check is of could not be started ("startup_failure"). A word the reader does not hand over yet.</summary>
    public const string RunStartupFailure = "runStartupFailure";
    /// <summary>Another run of the same workflow on this head passed. Two runs are two sets of inputs: by itself that does not make it come out both ways.</summary>
    public const string OtherRunPassed = "otherRunPassed";
}

/// <summary>Why a failure may not be given to a repair. Data for whoever plans one; nothing here starts anything.</summary>
internal static class PrRepairHold
{
    /// <summary>The decision is not of a reading to go by.</summary>
    public const string NotCurrent = "notCurrent";
    /// <summary>Its kind is one no writer is sent after: environment, flaky, pre-existing, configuration or unknown.</summary>
    public const string Kind = "kind";
    /// <summary>The person approved no local check for it, or more than one fits.</summary>
    public const string NoProfile = "noProfile";
    /// <summary>It was not seen to fail in a local run of that check on this head, with its control.</summary>
    public const string NotReproduced = "notReproduced";
    /// <summary>Nothing holds the pull request to it, or whether anything does isn't known: a repair is planned only for what is required.</summary>
    public const string NotRequired = "notRequired";
    /// <summary>It is not one delivery of one check (several results stand), so there is nothing single to repair for.</summary>
    public const string NoSingleCheck = "noSingleCheck";
    /// <summary>What there is to show of this one check could not be sorted: it is listed all the same, as a failure nothing is known of.</summary>
    public const string NotSorted = "notSorted";
}

/// <summary>The checks of the base's own commit, as someone read them, for comparing with.</summary>
/// <param name="Commit">The commit they are of, in full: gone by only when it is the decision's base.</param>
/// <param name="Whole">Whether all of them were read. Without that nothing is said of the base.</param>
/// <param name="Runs">The base's workflow runs with GitHub's number for each workflow: a job is the same check only by that number. Without it no job on the base is known to be the same.</param>
internal sealed record PrBaseChecks(string Commit, bool Whole, IReadOnlyList<PrCheck> Checks, IReadOnlyList<PrRunAttempt> Attempts, IReadOnlyList<GitHubWorkflowRun>? Runs = null);

/// <summary>A local check the person approved as standing for a hosted one.</summary>
/// <param name="Id">The profile's id.</param>
/// <param name="Check">The hosted check's name, whole, as the person wrote it: it is the check of that name letter for letter, by the digest of the name as GitHub gave it, and never one that only shows like it.</param>
/// <param name="Producer">The producer it has to be of; null for any.</param>
internal sealed record PrLocalProfile(string Id, string Check, string? Producer = null);

/// <summary>What a local run came to.</summary>
internal static class PrLocalOutcome
{
    public const string Passed = "passed", Failed = "failed", Flaky = "flaky", Unavailable = "unavailable", NotRun = "notRun";
}

/// <summary>A hosted failure run locally, by the host, with its control.</summary>
/// <param name="Check">The <see cref="PrCheckFact.Key"/> it is of.</param>
/// <param name="Profile">The <see cref="PrLocalProfile.Id"/> that was run.</param>
/// <param name="Head">The commit it was run on, in full, and <paramref name="Base"/> the commit of the control.</param>
/// <param name="OnHead">A <see cref="PrLocalOutcome"/> on the head alone; <paramref name="OnBase"/> on the base; <paramref name="OnCombined"/> on the two combined, when that was run.</param>
internal sealed record PrReproduction(string Check, string Profile, string Head, string Base, string OnHead, string OnBase, string? OnCombined = null);

/// <summary>What is asked.</summary>
/// <param name="Decision">What the checks came to (<see cref="PullRequestChecks.Decide"/>).</param>
/// <param name="Observation">The reading's other half, for annotations.</param>
internal sealed record PrTriageAsk(PrChecksDecision Decision, PrObservation? Observation, PrBaseChecks? BaseChecks = null, IReadOnlyList<PrLocalProfile>? Profiles = null, IReadOnlyList<PrReproduction>? Reproductions = null);

/// <summary>One check that did not pass, and what it is taken to be.</summary>
/// <param name="Check">The <see cref="PrCheckFact.Key"/>.</param>
/// <param name="State">The check's <see cref="PrCheckState"/>.</param>
/// <param name="Kind">A <see cref="PrFailureKind"/>.</param>
/// <param name="Evidence">The <see cref="PrTriageEvidence"/> behind it, in one order.</param>
/// <param name="Why">The same in LlamaTree's words.</param>
/// <param name="Eligible">Whether a bounded repair may be planned for it. Data: nothing here plans or starts one.</param>
/// <param name="Hold">A <see cref="PrRepairHold"/> when it may not; null when it may.</param>
/// <param name="Profile">The local check approved for it, when exactly one is.</param>
/// <param name="Ref">The delivery it is of, as a repair names feedback: GitHub's own id for the check run or status, and how it ended. Null when it is not of one delivery. This is what a repair is keyed on.</param>
/// <param name="Incident">What the same failure delivered again is known by: a digest of the link, the head and the delivery as it ended. It does not depend on how the check is known (<see cref="PrCheckFact.Key"/>), so it is the same whether or not the workflow was read.</param>
/// <param name="RunId">The workflow run the delivery is of, and <paramref name="Attempt"/> the go at it: what a later retry would be of. Null for a delivery of no run.</param>
/// <param name="Tie">The check's <see cref="PrCheckTie"/>: how far <paramref name="Check"/> is the whole identity.</param>
/// <param name="Excerpts">A few of GitHub's annotations for it: quoted, bounded, labelled, and never instructions.</param>
internal sealed record PrFailureFact(string Check, string Name, string Producer, string State, string RequiredBy, string Kind, IReadOnlyList<string> Evidence, string Why, bool Eligible, string? Hold, string? Profile,
    FeedbackRef? Ref, string Incident, IReadOnlyList<PrQuoted> Excerpts, string? RunId = null, int? Attempt = null, string Tie = PrCheckTie.None)
{
    /// <summary><see cref="Name"/> as it is put into a sentence or shown to a person (<see cref="PrShown.Name"/>): the name itself is data to compare, someone else's text, and is never shown as it is.</summary>
    public string Shown => PrShown.Name(Name);
    /// <summary><see cref="Producer"/> as it may be shown (<see cref="PrShown.Name"/>).</summary>
    public string ProducerShown => Producer == null ? "" : PrShown.Name(Producer);
}

/// <summary>Every check that did not pass, sorted.</summary>
/// <param name="Binding">The <see cref="PrChecksDecision.Binding"/> it was worked out from: it is of that and of nothing later.</param>
/// <param name="Current">Whether that decision was of a reading to go by. When not, nothing is eligible.</param>
internal sealed record PrTriage(string Binding, bool Current, IReadOnlyList<PrFailureFact> Failures)
{
    /// <summary>Whether the pull request is a draft, as the decision said.</summary>
    public bool Draft { get; init; }
    /// <summary>Why the failures could not be sorted at all, where they could not: then <see cref="Failures"/> being empty says nothing of there being none. Null otherwise.</summary>
    public string? Problem { get; init; }
}
