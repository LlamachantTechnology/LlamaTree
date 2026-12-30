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
    /// <summary>
    /// The journal was lost (found gone or older than it was last seen, or started afresh) and does not know how the person had left
    /// this pull request's watch: it keeps the watch held, nothing is read for it, and only the person sets it going.
    /// </summary>
    public const string WatchesLost = "watchesLost";
    /// <summary>
    /// The project's journal began from nothing and the person has not yet said that pull requests are to be watched on this project
    /// (<see cref="WatchHeld.FirstKeep"/>): the journal keeps the watch held, nothing is read for it, and one act of the person's sets it
    /// going (<see cref="PullRequestWatch.Resume(PrPersonAct)"/> for this one; <see cref="EngineeringJournal.WatchesKnown"/> for those
    /// first kept afterwards).
    /// </summary>
    public const string FirstKeep = "firstKeep";
    /// <summary>
    /// The watcher's lease was taken with another secret than this window shows (<see cref="JournalCode.OtherSecret"/>): the journal
    /// is read well, and nothing is read from GitHub here. <see cref="PrWatchStatus.Why"/> is what the journal itself said.
    /// </summary>
    public const string OtherSecret = "otherSecret";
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
    /// <summary>
    /// Paused: which journal is this repository's can't be told now (<see cref="JournalCode.Unavailable"/>, and the same word), so there is
    /// none to watch under. The host sets it going again once there is (<see cref="PullRequestWatch.Resume()"/>).
    /// </summary>
    public const string JournalUnavailable = JournalCode.Unavailable;
    /// <summary>
    /// Still watching, and not reading: the journal could not be read or changed just now (another window or process is at it, <see cref="JournalCode.Busy"/>).
    /// Nothing is known from that and nothing is done on it; it is asked again when a reading is next due.
    /// </summary>
    public const string JournalBusy = "journalBusy";
    public const string Offline = "offline", RateLimited = "rateLimited", Moving = "moving", Unread = "unread", Late = "late", Refused = "refused";

    /// <summary>
    /// Stopped: the journal keeps nothing of this watch any more (the person unlinked the pull request and then forgot the stopped watch).
    /// A watch that was kept and is not is never kept again by itself: only a new <see cref="PullRequestWatch.Start()"/> first keeps one.
    /// Nothing is read, and nothing that was read is shown.
    /// </summary>
    public const string Forgotten = "forgotten";
    /// <summary>
    /// Still watching: GitHub answered that there is no pull request of that number, in a repository it shows. One such answer is a
    /// failure, waited out like any other; only as many in a row as <see cref="PullRequestWatchOptions.AbsencesBeforeStop"/>, over at least
    /// <see cref="PullRequestWatchOptions.AbsenceSpan"/>, stop the watch (<see cref="Deleted"/>).
    /// </summary>
    public const string Missing = "missing";
    /// <summary>
    /// Still watching, and nothing asked: no credential can be had now (the store could not be asked, or has none) for a pull request
    /// that was read with one. Nothing is sent without it; it is looked for again later, like after any failure.
    /// </summary>
    public const string NoCredential = "noCredential";
    /// <summary>Paused: GitHub answered that the repository is somewhere else now (renamed or moved). The checkout's remote is pointed at where it is now, and the pull request linked again.</summary>
    public const string Renamed = "renamed";

    public static readonly IReadOnlyList<string> Pauses = [ByPerson, AccessLost, CredentialRejected, IdentityChanged, LocalChanged, Journal, Held, WatchesLost, FirstKeep, OtherSecret, WaitTooLong, JournalUnavailable, Renamed];
    /// <summary>The pauses only the person ends.</summary>
    public static readonly IReadOnlyList<string> PersonOnly = [ByPerson, Held, WatchesLost, FirstKeep, WaitTooLong];
    public static readonly IReadOnlyList<string> Stops = [Closed, Merged, Deleted, Unlinked, Revoked, BudgetExhausted, Shutdown, Off, Forgotten];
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

    /// <summary>How often a person's pause is written again when the journal changed between its being read and the write (a reading under way renews its lease and keeps its count): three times unless said.</summary>
    public int PauseTries { get; init; } = 3;
    /// <summary>How many times in one refresh a reading is begun again because the pull request moved under it.</summary>
    public int MaxMoves { get; init; } = 3;
    /// <summary>
    /// How many readings in a row have to be answered "no such pull request" (in a repository that shows) before the watch stops for it.
    /// Three: a pull request is not deleted by anyone but GitHub itself, so one such answer is far more often GitHub being wrong for a
    /// moment than the pull request being gone, and being slow to believe it costs nothing.
    /// </summary>
    public int AbsencesBeforeStop { get; init; } = 3;
    /// <summary>The least time between the first and the last of those answers: a quarter of an hour, longer than GitHub is usually wrong for.</summary>
    public TimeSpan AbsenceSpan { get; init; } = TimeSpan.FromMinutes(15);
    /// <summary>The least time between the beginning of one reading and a reading the person asks for (<c>manual</c>): asked sooner, nothing is read.</summary>
    public TimeSpan ManualEvery { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>
    /// The link was made with a credential (the host says so, from how the pull request was found). Then nothing is ever asked without
    /// one: while none can be had, the watch waits (<see cref="PrWatchReason.NoCredential"/>). A watch also remembers by itself that it read with one.
    /// </summary>
    public bool WithCredential { get; init; }
    /// <summary>The most requests the watch makes in its life: looked at before every one of them. Once spent, it stops, and a reading that was under way is given up.</summary>
    public long MaxRequests { get; init; } = 20_000;
    /// <summary>
    /// The most that may be done about the pull request (a <see cref="PrPolicy"/>) as far as this window is concerned. What the
    /// journal keeps is the authority: this can only lower it, never raise it (raising is the person's, <see cref="PullRequestWatch.SetPolicy"/>).
    /// A watch the journal has nothing of yet is first kept with this, and with no more than <see cref="PrPolicy.Observe"/>: leave to repair
    /// is the person's to give, and is kept in the journal. A watch made with no journal (no <see cref="PullRequestWatchOwner"/>) has nowhere
    /// to keep it, and so never has more than leave to observe, whatever is said here. Under <see cref="PrPolicy.Off"/> nothing is read.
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
/// <summary>How many ids of one kind a reading had that the journal was not given: it keeps the newest <see cref="WatchSubjects.Max"/> of a kind.</summary>
/// <param name="AtLeast">That many, or more where the reading itself kept only its newest <see cref="GitHubSubjects.Max"/>.</param>
internal sealed record PrSubjectsLeftOut(string Kind, int AtLeast);

/// <summary>
/// What became of the ids of one whole reading in the journal (<see cref="EngineeringJournal.SetSubjects"/>), kind by kind
/// (<see cref="WatchSubjectKind"/>).
/// </summary>
/// <param name="Kept">The kinds whose set the journal now has from this reading.</param>
/// <param name="NotReplaced">
/// The kinds left as the journal had them: the reading did not read their source whole, so its ids are not all there are and
/// putting them in the place of an earlier whole set would take leave away from what is still there; or the journal refused.
/// </param>
/// <param name="LeftOut">Of the kinds kept, those with more ids than the journal takes, and how many were left out (the oldest).</param>
/// <param name="Refused">The journal's code where it refused a kind; null when it refused none.</param>
internal sealed record PrWatchSubjects(IReadOnlyList<string> Kept, IReadOnlyList<string> NotReplaced, IReadOnlyList<PrSubjectsLeftOut> LeftOut, string? Refused)
{
    /// <summary>What a reading has ids of (<see cref="PrSubjectKind"/>) that the journal has no set for: read, and given to no one.</summary>
    public IReadOnlyList<string> NoPlace { get; init; } = [];

    /// <summary>
    /// What a person is told of it, in LlamaTree's own words; null when every kind was kept whole. What was left out, what was
    /// not replaced and why, and that the journal refused: each says what it means for replying and for running again.
    /// </summary>
    public string? Why
    {
        get
        {
            var said = new List<string>();
            foreach (var left in LeftOut)
                said.Add($"Of what was read ({left.Kind}), at least {left.AtLeast.ToString(System.Globalization.CultureInfo.InvariantCulture)} could not be kept for acting on: the journal keeps {WatchSubjects.Max.ToString(System.Globalization.CultureInfo.InvariantCulture)} of a kind (unresolved threads first, then the newest). Nothing is done to the ones left out until a later reading has them among those.");
            if (Refused != null) said.Add($"The journal did not take what this reading read ({Refused}), so what may be acted on is what an earlier reading had.");
            else if (NotReplaced.Count > 0) said.Add($"Not all was read this time ({string.Join(", ", NotReplaced)}), so what may be acted on there is what the last whole reading had.");
            return said.Count == 0 ? null : string.Join(" ", said);
        }
    }
}

/// <summary>
/// The kinds of thing a reading has ids of, in the watch's own words. Which set of the journal's each goes into is said in one
/// place (<see cref="PullRequestWatch.JournalKind"/>), so a kind the journal splits or adds is one line there.
/// </summary>
internal static class PrSubjectKind
{
    public const string Thread = "thread", ReviewComment = "reviewComment", ConversationComment = "conversationComment", Run = "run";
    /// <summary>The pull request itself, by its node id: what a comment on the conversation is addressed to.</summary>
    public const string PullRequest = "pullRequest";
}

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

    /// <summary>
    /// <see cref="NotKept"/> in words for the person, with what they do about it where that is known; null when it was kept. The one
    /// place a window takes the words from (the journal's own message names calls, which are nothing to the person).
    /// </summary>
    public string? NotKeptWhy => NotKept switch
    {
        null => null,
        JournalCode.TimeAhead => "The journal's time is ahead of this computer's clock: the clock was ahead once, or is behind now. A pause, a stop and an unlink are kept all the same; for anything else the person sets the journal's time back in the project's settings and does it again.",
        JournalCode.ProjectsLost => "What LlamaTree remembered of which journal this checkout has is gone, and older journals are there: the person says in the project's settings which of them this checkout goes on with, and does this again.",
        JournalCode.StaleRevision => "The journal changed since this window read it: look again, and do it again.",
        JournalCode.PersonActSpent => "The journal took this click for something already, or it was made too long ago: do it again.",
        var code => $"The journal did not keep it ({code}): it holds for this window only, and another window of LlamaTree may go on as before.",
    };

    /// <summary>How much may be done about the pull request now (a <see cref="PrPolicy"/>): the lower of what the journal keeps and what this window allows. Null before <see cref="PullRequestWatch.Start()"/>.</summary>
    public string? Policy { get; init; }

    /// <summary>
    /// What became, in the journal, of the ids of the reading that is shown (<see cref="PrWatchSubjects"/>): which kinds it has now,
    /// which it left as they were, how many ids were left out, and <see cref="PrWatchSubjects.Why"/> in words for the person. Null
    /// until a reading was shown under the lease.
    /// </summary>
    public PrWatchSubjects? Handed { get; init; }

    public static readonly PrWatchStatus NotStarted = new(PrWatchState.NotStarted, null, null, PrFreshness.None, false, null, null, null, 0, null, 0, null);
}

/// <summary>What the person does to a watch: each is one act, one change in the journal, and one <see cref="PrPersonAct"/>.</summary>
internal static class PrActs
{
    /// <summary><see cref="PullRequestWatch.Pause"/>.</summary>
    public const string Pause = "pause";
    /// <summary><see cref="PullRequestWatch.Resume(PrPersonAct)"/>.</summary>
    public const string Resume = "resume";
    /// <summary><see cref="PullRequestWatch.Start(PrPersonAct)"/>: the pull request is linked again.</summary>
    public const string Relink = "relink";
    /// <summary><see cref="PullRequestWatch.Unlink"/>: the watch is stopped and what was kept for it removed.</summary>
    public const string Unlink = "unlink";
    /// <summary><see cref="PullRequestWatch.Unlink"/>, and the journal keeps nothing of the watch but that it was forgotten.</summary>
    public const string Forget = "forget";
    /// <summary><see cref="PullRequestWatch.SetPolicy"/>.</summary>
    public const string Policy = "policy";
}

/// <summary>
/// What the window's control is to make its <see cref="JournalPerson"/> of, for one act of the person's on one watch
/// (<see cref="PullRequestWatch.Asks"/>): the journal's name for the act and how the journal writes what it is done to.
/// </summary>
/// <param name="What">A <see cref="PrActs"/>.</param>
/// <param name="Act">A <see cref="JournalActs"/>: given to <see cref="JournalPerson.AtControls"/>.</param>
/// <param name="Subject">The subject, as the journal checks it: given to the same.</param>
/// <param name="Policy">The policy the act is written with, where it is written with one (linking again, and a policy the person chose); null for a pause, a resume and an ending.</param>
internal sealed record PrAsk(string What, string Act, string Subject, string? Policy)
{
    /// <summary>
    /// The revision the journal was at when the watch was asked, which is what the window had read when the person acted: given to
    /// <see cref="JournalPerson.AtControls"/> as <c>seen</c>. After the journal's time was set back, the journal takes what gives
    /// leave only with it. Null when the journal could not be read.
    /// </summary>
    public long? Seen { get; init; }
}

/// <summary>
/// That the person did something themselves, in the window: what a watch is paused, unlinked, forgotten, set going again,
/// linked again or given a policy by. It carries what the window's own controls made when the person acted (a
/// <see cref="JournalPerson"/>), which is what the journal takes as the person's: a watch never makes one, so nothing
/// that runs by itself, and nothing an agent or a pull request says, can do any of that.
/// <para>
/// One of these is one act and one change: the journal takes a <see cref="JournalPerson"/> for the act and subject it names,
/// once, within two minutes. So the control first asks the watch what the act is in the journal's words
/// (<see cref="PullRequestWatch.Asks"/>), makes the value of exactly that, and hands both here; a second click is a second value.
/// </para>
/// </summary>
internal sealed class PrPersonAct
{
    private PrPersonAct(JournalPerson by, PrAsk ask) => (By, Ask) = (by, ask);

    /// <summary>The person's act as the window's controls made it: given to the journal with the one change written for it.</summary>
    public JournalPerson By { get; }

    /// <summary>What it was made of.</summary>
    public PrAsk Ask { get; }

    /// <summary>What the person did: a <see cref="PrActs"/>.</summary>
    public string What => Ask.What;

    /// <summary>Called by the window's own handler of a click or a key, with what that handler made (<see cref="JournalPerson.AtControls"/>) of <paramref name="ask"/>, and by nothing else.</summary>
    /// <exception cref="ArgumentException"><paramref name="by"/> is not of the act and subject <paramref name="ask"/> says: the journal would refuse it.</exception>
    public static PrPersonAct ByThePerson(JournalPerson by, PrAsk ask)
    {
        ArgumentNullException.ThrowIfNull(by);
        ArgumentNullException.ThrowIfNull(ask);
        if (by.Act != ask.Act || by.Subject != ask.Subject) throw new ArgumentException("What the controls made is of another act, or of another subject, than was asked for.", nameof(by));
        return new(by, ask);
    }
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
internal sealed class PullRequestWatchOwner
{
    public const string LeaseName = JournalLeases.Watcher;

    private readonly object gate = new();
    private readonly Func<EngineeringJournal>? open;
    private EngineeringJournal? journal;
    private readonly string? secret;

    /// <param name="holder">This window's name for itself: one window's alone, never two that live at once.</param>
    /// <param name="secret">
    /// What the lease's name is taken with (<see cref="EngineeringJournal.Acquire"/>): the installation's own, made at random by the
    /// host (32 to 200 characters, at least 16 of them different), kept with its data and shared by its windows, each of which has a
    /// holder's name of its own. Once the name was taken with a secret, only whoever shows that secret takes it
    /// (<see cref="JournalCode.NotHolder"/> otherwise: every watch under this owner is then paused for the journal). With it, the same
    /// window started again has the lease at once; another window waits until it has itself seen the lease unchanged for its whole
    /// length. A host gives one always; null is for a journal whose lease never had one.
    /// </param>
    /// <param name="ttl">How long the lease lasts without a sign of life; the journal gives fifteen minutes at most.</param>
    public PullRequestWatchOwner(EngineeringJournal journal, string holder, TimeSpan? ttl = null, string? secret = null)
    {
        (this.journal, Holder, Ttl, this.secret) = (journal, holder, ttl ?? TimeSpan.FromMinutes(10), secret);
    }

    /// <summary>
    /// For a host that can't always say which journal is the repository's (<see cref="EngineeringJournal.ProjectKey"/> throws
    /// <see cref="JournalUnavailableException"/> while the repository's identity can't be told): <paramref name="open"/> is asked each
    /// time the journal is wanted, until it gives one, which is then kept. While it throws that, every watch under this owner is paused
    /// for <see cref="PrWatchReason.JournalUnavailable"/> and nothing is read: no other journal, and no watching without one, takes its place.
    /// </summary>
    public PullRequestWatchOwner(Func<EngineeringJournal> open, string holder, TimeSpan? ttl = null, string? secret = null)
    {
        (this.open, Holder, Ttl, this.secret) = (open, holder, ttl ?? TimeSpan.FromMinutes(10), secret);
    }

    /// <summary>The journal.</summary>
    /// <exception cref="JournalUnavailableException">There is none to go by now (an <see cref="IOException"/>).</exception>
    public EngineeringJournal Journal
    {
        get { lock (gate) return journal ??= open!(); }
    }

    public string Holder { get; }
    /// <summary>How long the lease lasts without a sign of life: ten minutes unless said, which is well above how often a reading renews it and how long one reading may take.</summary>
    public TimeSpan Ttl { get; }
    /// <summary>The lease as held; null while it isn't.</summary>
    public JournalLease? Lease { get; private set; }
    /// <summary>What the journal said when it last gave no lease (<see cref="Take"/>), in its own words; null when it gave one, or said nothing.</summary>
    public string? Said { get; private set; }

    /// <summary>
    /// Takes the lease, or says it is alive when it is held already. Null when it is this window's; else the journal's code for why
    /// not: <see cref="JournalCode.LeaseHeld"/> when another window holds it, <see cref="JournalCode.Busy"/> when the journal could not
    /// be changed just now (the lease is then neither given up nor assumed: asked again later), <see cref="JournalCode.Unavailable"/> when there is no journal now.
    /// <para>
    /// A lease another window held is not taken on what the time of day says: the journal gives it only once this window has itself
    /// seen it unchanged for its whole length (<see cref="Ttl"/>), so after a window dies another reads one length later at the earliest,
    /// asking each time a reading is due. Only the same window started again, known by its secret, has it at once.
    /// </para>
    /// </summary>
    public string? Take()
    {
        lock (gate)
        {
            try
            {
                if (Lease is { } held)
                {
                    var alive = Journal.Renew(held);
                    if (alive.Ok) return null;
                    // Only the journal saying so takes it away. A journal that was busy says nothing of whose it is.
                    if (alive.Code != JournalCode.LeaseLost) return alive.Code ?? JournalCode.Unknown;
                    Lease = null;   // it ran out and someone else may have it: asked for afresh, never assumed
                }
                var answer = Journal.Acquire(LeaseName, Holder, Ttl, secret);
                if (answer is { Ok: true, Lease: { } lease })
                {
                    (Lease, Said) = (lease, null);
                    return null;
                }
                Said = answer.Message;
                return answer.Code ?? JournalCode.Unknown;
            }
            catch (JournalUnavailableException) { return JournalCode.Unavailable; }
        }
    }

    /// <summary>
    /// Says this window is alive, in the middle of a reading for <paramref name="watch"/> (a link's fingerprint). Null when renewed.
    /// <see cref="JournalCode.LeaseLost"/> when the lease is no longer this window's: then it is not asked for again here.
    /// <see cref="JournalCode.PausedByPerson"/>, <see cref="JournalCode.StoppedByPerson"/>, <see cref="JournalCode.ForgottenByPerson"/> or
    /// <see cref="JournalCode.PersonOnly"/> when the person paused, stopped or forgot that watch, or a recovery holds it: reading for it
    /// stops, and the lease stays this window's.
    /// Anything else (the journal was busy) says nothing either way.
    /// </summary>
    public string? Renew(string? watch)
    {
        lock (gate)
        {
            if (Lease is not { } held) return JournalCode.LeaseLost;
            JournalAnswer answer;
            try { answer = Journal.Renew(held, watch); }
            catch (JournalUnavailableException) { return JournalCode.Unavailable; }
            if (answer.Ok) return null;
            if (answer.Code == JournalCode.LeaseLost) Lease = null;
            return answer.Code ?? JournalCode.Unknown;
        }
    }

    /// <summary>The same for no watch in particular. False when the lease is no longer this window's.</summary>
    public bool Renew() => Renew(null) != JournalCode.LeaseLost;

    /// <summary>Gives the lease back: called by the host once, when the window closes, after every watch under this owner was shut down (<see cref="PullRequestWatch.Shutdown"/> does not).</summary>
    public void Release()
    {
        lock (gate)
        {
            try
            {
                if (Lease is { } held) Journal.Release(held);
            }
            catch (JournalUnavailableException) { }
            Lease = null;
        }
    }
}
