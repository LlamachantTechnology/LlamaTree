namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// A pull request's candidate combined with the target it is into, what is never published, and the three moments
/// the head and base are looked at again. A shape only: every operation answers that it isn't there yet.
/// </summary>
internal static class PullRequestCombinations
{
    private const string NotYet = "Combining a pull request's candidate with its target isn't there yet.";

    /// <summary>What the message of every commit made here to be tested carries.</summary>
    public const string Marker = "LlamaTree-Disposable:";

    /// <summary>Files no task settles a conflict in, whatever was granted.</summary>
    public static readonly IReadOnlyList<string> AlwaysProtected = [".github/", ".gitmodules", ".gitattributes"];

    /// <summary>Whether a path is a file a tool makes.</summary>
    public static bool Generated(string path, ResolutionGrant? grant = null) => false;

    public static Task<PullRequestCombination> PrepareAsync(string repo, string runId, string id, PullRequestPins pins, string candidate, PrTestMerge? testMerge = null, ResolutionGrant? grant = null, CancellationToken ct = default) =>
        Task.FromResult(new PullRequestCombination(id, runId, CombinationState.Unknown, pins.Head.Commit, candidate, null, pins.Base.Commit, null, null, null, [], null, testMerge?.Commit, [], null, null, [], NotYet));

    public static ResolutionPlan Plan(PullRequestCombination combination, ResolutionGrant? grant) => new(false, [], [], NotYet);

    public static Task<PullRequestCombination> ResolveAsync(string repo, PullRequestCombination combination, string resolved, ResolutionGrant? grant, CancellationToken ct = default) =>
        Task.FromResult(combination with { Note = NotYet });

    public static Task<ApprovedMerge> ApproveMergeAsync(string repo, PullRequestCombination combination, MergeApproval approval, CancellationToken ct = default) =>
        Task.FromResult(new ApprovedMerge(MergeStatus.Failed, NotYet));

    /// <summary>Why a commit may not be published; until this is there, every commit is refused.</summary>
    public static Task<string?> PublishRefusalAsync(string repo, string commit, string head, PrTestMerge? testMerge = null, CancellationToken ct = default) => Task.FromResult<string?>(NotYet);

    public static Task<Revalidation> BeforeSchedulingAsync(string repo, PullRequestPins pins, HeadsObservation now, CancellationToken ct = default) =>
        Task.FromResult(new Revalidation(RevalidationStage.Scheduling, RevalidationState.Refused, false, NotYet));

    public static Task<Revalidation> BeforeAcceptingAsync(string repo, PullRequestPins pins, string candidate, IReadOnlyList<string> scope, HeadsObservation now, PullRequestCombination? combination = null, CancellationToken ct = default) =>
        Task.FromResult(new Revalidation(RevalidationStage.Accepting, RevalidationState.Refused, false, NotYet));

    public static Task<Revalidation> BeforePublicationAsync(string repo, PullRequestPins pins, PullRequestCombination combination, string publish, HeadsObservation now, CancellationToken ct = default) =>
        Task.FromResult(new Revalidation(RevalidationStage.Publication, RevalidationState.Refused, false, NotYet));

    public static Task<CarriedChange> CarryAsync(string repo, string runId, string id, PullRequestPins earlier, string candidate, PullRequestPins newer, CancellationToken ct = default) =>
        Task.FromResult(new CarriedChange(CarryStatus.Failed, NotYet));

    public static Task<string?> WriteOutAsync(string repo, string commit, string folder, CancellationToken ct = default) => Task.FromResult<string?>(NotYet);

    public static void Discard(string folder) { }

    public static Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> LandingAsync(EngineeringRun run, string candidate, string target, string? branch, CheckRunner checks, string id, DateTime now, CancellationToken ct = default) =>
        Task.FromResult((new EngineeringLanding { Id = id, At = now, Note = NotYet }, new List<EngineeringEvidence>()));
}
