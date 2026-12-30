using LlamaTree.Git.GitHub;

namespace LlamaTree.Teams.Engineering.PullRequests;

// The shapes of what the review of preparing a pull request's head asks for, and nothing behind them yet: each
// answers as the code did before, so the tests of the review's findings can be written and seen to fail first.

/// <summary>That one commit may be sent to one branch. Nothing makes one yet.</summary>
internal sealed class MaySend
{
    private MaySend() { }
    public string Commit => "";
    public string Branch => "";
    public string ExpectedOld => "";
    public string Remote => "";
}

internal sealed partial class PullRequestHeads : IDisposable
{
    public static readonly TimeSpan SweepGrace = TimeSpan.FromMinutes(10);
    public const string Everything = "*";

    /// <summary>For tests: variables for every git command started here. Not given to any yet.</summary>
    internal static volatile IReadOnlyDictionary<string, string?>? Isolation;

    /// <summary>Not there yet: nothing is held past the operation that made it.</summary>
    public void Saved(string runId, string id) { }

    public void Dispose() { }

    internal static async Task<(PinnedCommit? Pin, string? Problem)> PinAsync(string repo, string runId, string name, string commit, CancellationToken ct = default) =>
        await PinWas(repo, runId, name, commit, ct) is { } pin ? (pin, null) : (null, HeadsStatus.Failed);

    public static IReadOnlySet<string> Referenced(EngineeringRun? run, IEnumerable<object?>? records = null, IEnumerable<string>? more = null) =>
        ReferencedWas(run, records?.OfType<ActionIntent>(), more);

    public Task<IReadOnlyList<RefSwept>> SweepAsync(string repo, string runId, IReadOnlyCollection<string> referenced, CancellationToken ct = default,
        TimeSpan? grace = null, DateTime? now = null, Func<string, Task>? beforeRemoving = null) => SweepWas(repo, runId, referenced, ct);
}

internal static partial class PullRequestCombinations
{
    public const int MaxSquashed = 50, MaxMessage = 2000;

    public static Task<PullRequestCombination> PrepareAsync(PullRequestHeads window, string repo, string runId, string id, PullRequestPins pins, string candidate, PrTestMerge? testMerge = null,
        ResolutionGrant? grant = null, CandidateTerms? terms = null, CancellationToken ct = default) => PrepareWas(repo, runId, id, pins, candidate, testMerge, grant, ct);

    public static Task<PullRequestCombination> ResolveAsync(PullRequestHeads window, string repo, PullRequestCombination combination, string resolved, ResolutionGrant? grant, string? id = null, CancellationToken ct = default) =>
        ResolveWas(repo, combination, resolved, grant, ct);

    public static Task<ApprovedMerge> ApproveMergeAsync(PullRequestHeads window, string repo, PullRequestCombination combination, MergeApproval approval, CancellationToken ct = default) =>
        ApproveMergeWas(repo, combination, approval, ct);

    public static Task<string?> PublishRefusalAsync(string repo, string runId, string combinationId, string commit, string head, PrTestMerge? testMerge = null, CandidateTerms? terms = null, CancellationToken ct = default) =>
        PublishRefusalWas(repo, commit, head, testMerge, ct);

    public static Task<Revalidation> BeforeAcceptingAsync(string repo, PullRequestPins pins, string candidate, IReadOnlyList<string> scope, HeadsObservation now, PullRequestCombination? combination = null,
        CandidateTerms? terms = null, CancellationToken ct = default) => BeforeAcceptingWas(repo, pins, candidate, scope, now, combination, ct);

    /// <summary>Not there yet: the look as it was, which permits nothing by a value of its own.</summary>
    public static async Task<PublicationCheck> BeforePublicationAsync(string repo, PullRequestPins pins, PullRequestCombination combination, string publish, IReadOnlyList<string> scope, PrBinding binding,
        HeadsObservation now, CandidateTerms? terms = null, CancellationToken ct = default) => new(await BeforePublicationWas(repo, pins, combination, publish, now, ct), null, []);

    public static Task<CarriedChange> CarryAsync(PullRequestHeads window, string repo, string runId, string id, PullRequestPins earlier, string candidate, PullRequestPins newer,
        CandidateTerms? terms = null, CancellationToken ct = default) => CarryWas(repo, runId, id, earlier, candidate, newer, ct);

    public static async Task<WrittenCopy> WriteOutAsync(string repo, string commit, string folder, CancellationToken ct = default) => new(await WriteOutWas(repo, commit, folder, ct));

    public static Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> LandingAsync(EngineeringRun run, PullRequestPins pins, string candidate, Func<Task<HeadsObservation?>> current,
        CheckRunner checks, string id, DateTime now, CandidateTerms? terms = null, CancellationToken ct = default) =>
        LandingWas(run, candidate, pins.Base.Commit, pins.Source.BaseRef.StartsWith("refs/heads/", StringComparison.Ordinal) ? pins.Source.BaseRef["refs/heads/".Length..] : pins.Source.BaseRef, checks, id, now, ct);
}
