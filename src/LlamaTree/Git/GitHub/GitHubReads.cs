using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

/// <summary>How much one reading of a pull request takes.</summary>
internal sealed record GitHubReadOptions
{
    /// <summary>The most pages of one list that are followed.</summary>
    public int MaxPages { get; init; } = 10;
    /// <summary>The most requests one reading makes.</summary>
    public int MaxRequests { get; init; } = 200;
    /// <summary>The most one reading reads, all answers together.</summary>
    public long MaxBytes { get; init; } = 16L << 20;
    /// <summary>How long one reading may take.</summary>
    public TimeSpan MaxTime { get; init; } = TimeSpan.FromMinutes(2);
    /// <summary>The most workflow runs whose goes and jobs are read.</summary>
    public int MaxRuns { get; init; } = 20;
    /// <summary>The most goes of one run that are read, the latest first.</summary>
    public int MaxAttemptsPerRun { get; init; } = 3;
    /// <summary>The most failed check runs whose annotations are read, a page each.</summary>
    public int MaxAnnotatedChecks { get; init; } = 10;
    /// <summary>The most of one comment, review or annotation that is kept.</summary>
    public int MaxBody { get; init; } = 4000;
    /// <summary>Whether GitHub's GraphQL API is asked which review threads are resolved. Without it they are unknown.</summary>
    public bool ReviewThreads { get; init; } = true;
}

/// <summary>What one reading came to.</summary>
internal static class PrReadOutcome
{
    /// <summary>Read, all of one head and base: <see cref="PrReading.Snapshot"/> is there. Whether it is complete is the snapshot's to say.</summary>
    public const string Read = "read";
    /// <summary>The head, the base, the repository or where the pull request is in its life changed while it was read. What was read is of two states mixed, and none of it is kept.</summary>
    public const string Moved = "moved";
    /// <summary>The pull request is closed or merged (<see cref="PrReading.Lifecycle"/>). Nothing more is read of it.</summary>
    public const string Ended = "ended";
    /// <summary>The pull request itself could not be read; <see cref="PrReading.Reason"/> is the <see cref="GitHubStatus"/>.</summary>
    public const string Failed = "failed";
    /// <summary>A later reading was kept before this one ended. This one is not gone by.</summary>
    public const string Late = "late";
    /// <summary>It isn't written yet.</summary>
    public const string NotThereYet = "notThereYet";
}

/// <summary>What to read.</summary>
/// <param name="Address">Where the pull request is asked for, by the names as they are now.</param>
/// <param name="Sequence">Which reading of this link it is: a later one has a higher number.</param>
/// <param name="Head">The head the reading is expected to be of, when one is known (from validating the link just before); null to take what is read.</param>
/// <param name="Project">The project's own list of expected checks, when it keeps one.</param>
internal sealed record PrReadRequest(PrLink Link, PrAddress Address, long Sequence, string? Head = null, string? Base = null, PrProjectList? Project = null);

/// <summary>One reading of a pull request.</summary>
/// <param name="Outcome">A <see cref="PrReadOutcome"/>.</param>
/// <param name="Reason">A short code for why, where it isn't <see cref="PrReadOutcome.Read"/>.</param>
/// <param name="Why">The same for a person, in LlamaTree's own words.</param>
/// <param name="Snapshot">What was read, sealed; there exactly when the outcome is <see cref="PrReadOutcome.Read"/>.</param>
/// <param name="Observation">What was read that a snapshot has no place for; there with <paramref name="Snapshot"/>.</param>
/// <param name="Lifecycle">A <see cref="PrLifecycle"/>, when the pull request was read.</param>
/// <param name="ResetAt">When GitHub says to ask again, when it was asked too often and said.</param>
/// <param name="Requests">How many requests were made.</param>
/// <param name="Unchanged">How many of them GitHub answered with "not changed", and were taken from what was kept.</param>
internal sealed record PrReading(string Outcome, string Reason, string Why, long Sequence, PrSnapshot? Snapshot = null, PrObservation? Observation = null, string? Lifecycle = null, DateTimeOffset? ResetAt = null,
    int Requests = 0, int Unchanged = 0, long Bytes = 0);

/// <summary>
/// Reads everything of a linked pull request that a snapshot is made of, once: the pull request at the beginning and
/// at the end, and between the two its checks, statuses, workflow runs, reviews, comments, threads and what its
/// branch requires, all of the one head.
/// </summary>
internal sealed class GitHubReads(GitHubClient client, IGitHubPageStore? store = null, GitHubReadOptions? options = null)
{
    public GitHubClient Client { get; } = client;
    public IGitHubPageStore Store { get; } = store ?? new MemoryPageStore();
    public GitHubReadOptions Options { get; } = options ?? new();

    public Task<PrReading> ReadAsync(PrReadRequest request, CancellationToken ct = default) =>
        Task.FromResult(new PrReading(PrReadOutcome.NotThereYet, "notThereYet", "Reading a pull request isn't there yet.", request.Sequence));
}
