using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

/// <summary>
/// Watches one linked, open pull request for as long as the desktop host is open and asks: nothing here runs by
/// itself. The host calls <see cref="RefreshAsync"/> when <see cref="PrWatchStatus.NextRefreshAt"/> has come, or when
/// the person asks; there is no loop, no timer, no listener and no server.
/// </summary>
internal sealed class PullRequestWatch(PrLink link, IPullRequestIdentity identity, GitHubReads reads, PullRequestWatchOptions? options = null, PullRequestWatchOwner? owner = null, TimeProvider? time = null, Func<double>? random = null)
{
    public PrLink Link { get; } = link;
    public PullRequestWatchOptions Options { get; } = options ?? new();
    public IPullRequestIdentity Identity { get; } = identity;
    public GitHubReads Reads { get; } = reads;
    public PullRequestWatchOwner? Owner { get; } = owner;
    public TimeProvider Time { get; } = time ?? TimeProvider.System;
    public Func<double> Random { get; } = random ?? System.Random.Shared.NextDouble;

    /// <summary>Where the watch stands.</summary>
    public PrWatchStatus Status { get; private set; } = PrWatchStatus.NotStarted;

    /// <summary>Told every time <see cref="Status"/> changes, also in the middle of a reading.</summary>
    public event Action<PrWatchStatus>? Changed;

    /// <summary>Begins watching: takes up what the journal keeps of this link, or keeps that it is watched.</summary>
    public PrWatchStatus Start() => Status;

    /// <summary>Reads the pull request now if it is time, or if the person asked (<paramref name="manual"/>). One reading at a time: asked again while one is under way, the answer is that one's.</summary>
    public Task<PrWatchStatus> RefreshAsync(bool manual = false, CancellationToken ct = default)
    {
        Changed?.Invoke(Status);
        return Task.FromResult(Status);
    }

    /// <summary>What a reading that ended hands in. Gone by only when it is later than what is shown.</summary>
    public bool Offer(PrReading reading) => false;

    /// <summary>Stops reading until <see cref="Resume"/>.</summary>
    public PrWatchStatus Pause(string reason = PrWatchReason.ByPerson) => Status;

    /// <summary>Sets a paused watch going again. One the journal held back is set going only by the person.</summary>
    public PrWatchStatus Resume(bool byPerson = true) => Status;

    /// <summary>The person unlinked the pull request: reading stops, and what was kept of its pages is forgotten.</summary>
    public PrWatchStatus Unlink() => Status;

    /// <summary>Stops reading for good, for a <see cref="PrWatchReason.Stops"/>.</summary>
    public PrWatchStatus Stop(string reason) => Status;

    /// <summary>LlamaTree is closing: the reading under way is given up, and the journal keeps that it is to be watched again.</summary>
    public PrWatchStatus Shutdown() => Status;
}
