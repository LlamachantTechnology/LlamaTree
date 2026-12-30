using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

/// <summary>Whether a linked pull request is being read.</summary>
internal static class PrWatchState
{
    /// <summary>Not begun: nothing is read until <see cref="PullRequestWatch.Start"/>.</summary>
    public const string NotStarted = "notStarted";
    /// <summary>Read whenever the host asks and it is time.</summary>
    public const string Watching = "watching";
    /// <summary>Not read until someone resumes it. <see cref="PrWatchStatus.Reason"/> says why.</summary>
    public const string Paused = "paused";
    /// <summary>Not read again by this watch. <see cref="PrWatchStatus.Reason"/> says why, and <see cref="PrWatchStatus.StoppedAt"/> when.</summary>
    public const string Stopped = "stopped";
}

/// <summary>Why a watch is paused or stopped, or what kept the last reading from being gone by. A code, never shown by itself.</summary>
internal static class PrWatchReason
{
    // paused
    public const string ByPerson = "byPerson", AccessLost = "accessLost", CredentialRejected = "credentialRejected", IdentityChanged = "identityChanged", LocalChanged = "localChanged",
        Journal = "journal", Held = "held";
    /// <summary>GitHub said not to ask again for longer than a watch waits (<see cref="PullRequestWatchOptions.MaxLimitWait"/>). The person sets it going again.</summary>
    public const string WaitTooLong = "waitTooLong";
    /// <summary>
    /// Still watching, and not reading: another window of LlamaTree holds the lease. This window asks for it again each time a reading
    /// is due, and reads once it has it. (It was a pause before the review of G2; it is a wait now.)
    /// </summary>
    public const string NotOwner = "notOwner";
    // stopped
    public const string Closed = "closed", Merged = "merged", Deleted = "deleted", Unlinked = "unlinked", Revoked = "revoked", BudgetExhausted = "budgetExhausted", Shutdown = "shutdown", Off = "off";
    // still watching: what the last reading ran into
    /// <summary>Shapes only, until the watch goes by the journal as it is now.</summary>
    public const string JournalBusy = "journalBusy", JournalUnavailable = "journal_unavailable";
    public const string Offline = "offline", RateLimited = "rateLimited", Moving = "moving", Unread = "unread", Late = "late", Refused = "refused";

    public static readonly IReadOnlyList<string> Pauses = [ByPerson, AccessLost, CredentialRejected, IdentityChanged, LocalChanged, Journal, Held, WaitTooLong];
    /// <summary>The pauses only the person ends.</summary>
    public static readonly IReadOnlyList<string> PersonOnly = [ByPerson, Held, WaitTooLong];
    public static readonly IReadOnlyList<string> Stops = [Closed, Merged, Deleted, Unlinked, Revoked, BudgetExhausted, Shutdown, Off];
}

/// <summary>How what a watch shows stands to the pull request as it is now.</summary>
internal static class PrFreshness
{
    /// <summary>Nothing was observed yet.</summary>
    public const string None = "none";
    /// <summary>The last reading succeeded, and nothing since says the pull request moved.</summary>
    public const string Current = "current";
    /// <summary>What is shown is the last successful observation, and something since says it may no longer be so: a reading failed, the head moved, or reading stopped.</summary>
    public const string Stale = "stale";
}

/// <summary>How a watch reads.</summary>
internal sealed record PullRequestWatchOptions
{
    /// <summary>How long after a reading the next is due.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>How long the first wait after a failure to reach GitHub is, before jitter; each further failure in a row doubles it.</summary>
    public TimeSpan BackoffBase { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>The longest such wait, before jitter.</summary>
    public TimeSpan BackoffMax { get; init; } = TimeSpan.FromMinutes(30);
    /// <summary>How much of a wait is added to it at random, at most (0.25: up to a quarter more).</summary>
    public double Jitter { get; init; } = 0.25;
    /// <summary>
    /// How many refusals in a row that don't say why (a 403 with no word of a limit: the credential may lack the permission, or GitHub was asked too fast)
    /// pause the watch for lost access. Until then each is waited out like a failure to reach GitHub.
    /// </summary>
    public int RefusalsBeforePause { get; init; } = 3;
    /// <summary>
    /// The longest a watch waits because GitHub said to: two hours. GitHub's limits are counted by the hour (from memory, not
    /// looked up), so a time to ask again that is further off than that and as much again is not one of them. Then the watch
    /// pauses (<see cref="PrWatchReason.WaitTooLong"/>) and the person decides.
    /// </summary>
    public TimeSpan MaxLimitWait { get; init; } = TimeSpan.FromHours(2);
    /// <summary>How long into a reading the lease is renewed again, between two requests.</summary>
    public TimeSpan RenewEvery { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>How many times in one refresh a reading is begun again because the pull request moved under it.</summary>
    public int MaxMoves { get; init; } = 3;
    /// <summary>The most requests the watch makes in its life. Once spent, it stops.</summary>
    public long MaxRequests { get; init; } = 20_000;
    /// <summary>
    /// The most that may be done about the pull request (a <see cref="PrPolicy"/>) as far as this window is concerned. What the
    /// journal keeps is the authority: this can only lower it, never raise it (raising is the person's, <see cref="PullRequestWatch.SetPolicy"/>).
    /// It is what a watch the journal has nothing of yet is kept with. Under <see cref="PrPolicy.Off"/> nothing is read.
    /// </summary>
    public string Policy { get; init; } = PrPolicy.Observe;
    /// <summary>The project's own list of expected checks, when it keeps one.</summary>
    public PrProjectList? Project { get; init; }
}

/// <summary>Where a watch stands, as one thing to show.</summary>
/// <param name="State">A <see cref="PrWatchState"/>.</param>
/// <param name="Reason">A <see cref="PrWatchReason"/>: why it is paused or stopped; while watching, what the last reading ran into, or null.</param>
/// <param name="Why">The same in words of LlamaTree's own.</param>
/// <param name="Freshness">A <see cref="PrFreshness"/>.</param>
/// <param name="Refreshing">Whether a reading is under way.</param>
/// <param name="Snapshot">The last successful observation; kept when a later reading fails, with <paramref name="Freshness"/> saying so.</param>
/// <param name="Observation">What that reading found beside the snapshot.</param>
/// <param name="ObservedAt">When that reading ended.</param>
/// <param name="Sequence">The number of that reading; 0 when there is none.</param>
/// <param name="NextRefreshAt">When the next reading is due; null while none is (paused, stopped, not started).</param>
/// <param name="Failures">How many readings in a row could not reach GitHub.</param>
/// <param name="StoppedAt">When reading stopped or paused.</param>
internal sealed record PrWatchStatus(string State, string? Reason, string? Why, string Freshness, bool Refreshing, PrSnapshot? Snapshot, PrObservation? Observation, DateTimeOffset? ObservedAt, long Sequence,
    DateTimeOffset? NextRefreshAt, int Failures, DateTimeOffset? StoppedAt)
{
    /// <summary>How old the last successful observation is at <paramref name="now"/>; null when there is none.</summary>
    public TimeSpan? Age(DateTimeOffset now) => ObservedAt is { } at ? now - at : null;

    /// <summary>
    /// Set when something the person did (pause, unlink, resume, a policy) could NOT be kept in the journal: the journal's code for why.
    /// Then it holds for this window only, another window may go on as before, and the person is to be told so. Null when it was kept.
    /// </summary>
    public string? NotKept { get; init; }

    /// <summary>How much may be done about the pull request now (a <see cref="PrPolicy"/>): the lower of what the journal keeps and what this window allows. Null before <see cref="PullRequestWatch.Start()"/>.</summary>
    public string? Policy { get; init; }

    public static readonly PrWatchStatus NotStarted = new(PrWatchState.NotStarted, null, null, PrFreshness.None, false, null, null, null, 0, null, 0, null);
}

/// <summary>
/// That the person did something themselves, in the window: what a watch is paused, unlinked, set going again or given a
/// policy by. Only the person's own controls make one (<see cref="ByThePerson"/>), at the moment the person acts; nothing
/// that runs by itself, and nothing an agent or a pull request says, is a reason to.
/// </summary>
internal sealed class PrPersonAct
{
    private PrPersonAct(string what) => What = what;

    /// <summary>What the person did, in a word or two of LlamaTree's own ("paused", "linked again").</summary>
    public string What { get; }

    /// <summary>Called by the window's own handler of a click or a key, and by nothing else.</summary>
    public static PrPersonAct ByThePerson(string what) => new(what);
}

/// <summary>Says whether a link still names the pull request it was made for, as GitHub has it now.</summary>
internal interface IPullRequestIdentity
{
    /// <summary><see cref="PullRequestLinker.ValidateAsync"/>: found, with that very link, or not to be gone by.</summary>
    Task<PrResolution> ValidateAsync(PrLink link, CancellationToken ct = default);
}

/// <summary>A link checked against GitHub from the checkout it was made in.</summary>
internal sealed class LinkedPullRequest(PullRequestLinker linker, PrLocal local) : IPullRequestIdentity
{
    public Task<PrResolution> ValidateAsync(PrLink link, CancellationToken ct = default) => linker.ValidateAsync(local, link, ct);
}

/// <summary>
/// The one window that reads a project's linked pull requests: whoever holds the journal's lease "watch". Every
/// watch of the project in this window shares it; what a watch keeps in the journal is written under it, so a window
/// that lost it writes nothing.
/// </summary>
/// <param name="holder">This window's name for itself: its own for one process and one start of it.</param>
internal sealed class PullRequestWatchOwner(EngineeringJournal journal, string holder, TimeSpan? ttl = null)
{
    public const string LeaseName = "watch";

    /// <summary>A shape only: the journal is opened here and now.</summary>
    public PullRequestWatchOwner(Func<EngineeringJournal> open, string holder, TimeSpan? ttl = null) : this(open(), holder, ttl) { }

    public EngineeringJournal Journal { get; } = journal;
    public string Holder { get; } = holder;
    /// <summary>How long the lease lasts without a sign of life: ten minutes unless said, which is well above how often a reading renews it and how long one reading may take.</summary>
    public TimeSpan Ttl { get; } = ttl ?? TimeSpan.FromMinutes(10);
    /// <summary>The lease as held; null while it isn't.</summary>
    public JournalLease? Lease { get; private set; }

    /// <summary>Takes the lease, or says it is alive when it is held already. Null when it is this window's; else the journal's code for why not (<see cref="JournalCode.LeaseHeld"/> when another window holds it).</summary>
    public string? Take()
    {
        lock (this)
        {
            if (Lease is { } held)
            {
                if (Journal.Renew(held).Ok) return null;
                Lease = null;   // it ran out and someone else may have it: asked for afresh, never assumed
            }
            var answer = Journal.Acquire(LeaseName, Holder, Ttl);
            if (answer is { Ok: true, Lease: { } lease })
            {
                Lease = lease;
                return null;
            }
            return answer.Code ?? JournalCode.Unknown;
        }
    }

    /// <summary>Says this window is alive, in the middle of a reading. False when the lease is no longer its own: then it is not asked for again here.</summary>
    public bool Renew()
    {
        lock (this)
        {
            if (Lease is not { } held) return false;
            if (Journal.Renew(held).Ok) return true;
            Lease = null;
            return false;
        }
    }

    /// <summary>Gives the lease back.</summary>
    public void Release()
    {
        lock (this)
        {
            if (Lease is { } held) Journal.Release(held);
            Lease = null;
        }
    }
}
