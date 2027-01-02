using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>Why the journal didn't do what was asked. An agent or the host can act on the word; the answer's message says it for a person.</summary>
internal static class JournalCode
{
    /// <summary>Another window or process has the journal's file this moment, and kept it longer than this one waits.</summary>
    public const string Busy = "busy";
    /// <summary>The journal's folder or file can't be written here.</summary>
    public const string Denied = "denied";
    /// <summary>The change couldn't be kept, so it wasn't made as far as this caller may go by: read the journal before doing anything again.</summary>
    public const string NotSaved = "not_saved";
    /// <summary>A newer LlamaTree wrote the journal. It is read by nobody older and written by nobody older.</summary>
    public const string Newer = "newer_journal";
    /// <summary>Neither the journal nor the copy before it can be read. Nothing is written until a person says to start afresh.</summary>
    public const string Damaged = "damaged";
    /// <summary>The journal has changed since the revision the caller read.</summary>
    public const string StaleRevision = "stale_revision";
    /// <summary>The request id was used before for something else.</summary>
    public const string RequestReused = "request_reused";
    /// <summary>Someone else holds the lease, and it hasn't run out.</summary>
    public const string LeaseHeld = "lease_held";
    /// <summary>The lease the caller acts under is no longer its own: it ran out and another took it, or it was given back.</summary>
    public const string LeaseLost = "lease_lost";
    /// <summary>What was given isn't a whole record, or isn't one the journal keeps.</summary>
    public const string Invalid = "invalid";
    /// <summary>Nothing is kept under that id.</summary>
    public const string Unknown = "unknown";
    /// <summary>The id is kept already for something else: the same id with other contents is never taken for the same thing.</summary>
    public const string Conflict = "conflict";
    /// <summary>It can't go from where it stands to there. For a dispatch or a start that was already noted: it is never noted, or done, a second time.</summary>
    public const string WrongState = "wrong_state";
    /// <summary>A repair for the same pull request and head that overlaps this one is still outstanding.</summary>
    public const string Outstanding = "outstanding";
    /// <summary>What came is older than what is kept (a reading that arrived after a later one).</summary>
    public const string Late = "late";
    /// <summary>The journal holds as much as it may.</summary>
    public const string Full = "full";
    /// <summary>What was given has the shape of a credential. None is ever kept here.</summary>
    public const string Sensitive = "sensitive";
    /// <summary>It was kept under that id, or for that very request, and was settled and forgotten: it is never issued again. (Of a go, what it ended as is still known; of an action and a repair, that it was settled.)</summary>
    public const string Forgotten = "forgotten";
    /// <summary>The journal was brought back from the copy before it, and what it lost has not been looked for yet (<see cref="EngineeringJournal.Reconcile"/>).</summary>
    public const string Recovering = "recovering";
    /// <summary>Only whoever was told to send an action may say the host refused it: the token <see cref="EngineeringJournal.Dispatching"/> gave is not this one.</summary>
    public const string NotDispatcher = "not_dispatcher";
    /// <summary>This is the person's to say, and it wasn't the person who asked.</summary>
    public const string PersonOnly = "person_only";
    /// <summary>The repository the journal is of can't be told for certain now (a folder or a drive that isn't there, Git's own files unreadable or leading nowhere): there is no journal to go by, and none is made under another name.</summary>
    public const string Unavailable = "journal_unavailable";
    /// <summary>The person paused the watch this was asked for. Whoever reads for it stops; only the person sets it going again.</summary>
    public const string PausedByPerson = "paused_by_person";
    /// <summary>The person stopped the watch this was asked for (or unlinked it). Whoever reads for it stops; only the person sets it going again.</summary>
    public const string StoppedByPerson = "stopped_by_person";
    /// <summary>The person forgot the watch this was asked for (it was stopped, and then removed). Whoever reads for it stops for good; nothing of it is kept.</summary>
    public const string ForgottenByPerson = "forgotten_by_person";
    /// <summary>
    /// The journal no longer knows which operations were sent (it was started afresh, was found older than it was last
    /// seen or gone, or the person cleared what it remembered of forgotten actions). The host is asked about this very
    /// operation first, and what it says is given to <see cref="EngineeringJournal.HostSaid"/>.
    /// </summary>
    public const string AskHost = "ask_host_first";
    /// <summary>This is done only by the holder of the lease that is named for that work (<see cref="JournalLeases"/>), acting under it, and for a watch that is kept: one or the other was not given.</summary>
    public const string Unfenced = "lease_and_watch_required";
    /// <summary>The watch this is for is kept, and is not watching (LlamaTree paused or stopped it): nothing is sent or started for it.</summary>
    public const string NotWatching = "not_watching";
    /// <summary>What the person allowed for the watch (its policy) does not allow this kind of thing.</summary>
    public const string PolicyForbids = "policy_forbids";
    /// <summary>What the window's controls made when the person acted was used for a change already, or is too old (or from a time yet to come) to be gone by: one act, one change, within two minutes.</summary>
    public const string PersonActSpent = "person_act_spent";
    /// <summary>
    /// The lease's name was taken with a secret before and is held under it: it is taken only by whoever shows that
    /// secret. Nothing is wrong with the journal. The way out is the person's (<see cref="EngineeringJournal.ResetLease"/>),
    /// which ends whatever is being done under that name now.
    /// </summary>
    public const string OtherSecret = "held_under_another_secret";
    /// <summary>The name this had before it said what it is: the same answer as <see cref="OtherSecret"/>.</summary>
    public const string NotHolder = OtherSecret;
    /// <summary>The main checkout is known under another project's key than the one its files now give: unavailable until the person says which it is (<see cref="JournalProjects"/>).</summary>
    public const string ProjectMoved = "projectMoved";
    /// <summary>
    /// What is remembered of which journal each checkout has is gone or was written anew, and journals are there that
    /// it names for no checkout (<see cref="ProjectAnswer.Old"/>): this checkout may have been one of theirs. The
    /// person says which (<see cref="JournalProjects.Say"/>).
    /// </summary>
    public const string ProjectsLost = "projectsLost";
    /// <summary>
    /// The latest time the person was seen to act here is ahead of this computer's clock by more than an act is good
    /// for: the clock was ahead once, or is behind now. What lowers leave is taken all the same (a pause, a stop, an
    /// ending, a lease's reset). For the rest the person sets the journal's time back
    /// (<see cref="EngineeringJournal.SetPersonTime"/>) and acts again.
    /// </summary>
    public const string TimeAhead = "journal_time_ahead";
    /// <summary>The journal's file is sealed with a host's key, and this journal was opened without one: it is neither read nor written here.</summary>
    public const string Sealed = "sealed_journal";
    /// <summary>The files in the journal's folder say they are another project's journal. They are neither read nor written here.</summary>
    public const string OtherProject = "other_project";
}

/// <summary>
/// That the person did this, themselves, in the window. It is a thing only the window's own controls make
/// (<see cref="AtControls"/>), where the word "person" in a request could be written by anyone who makes a request:
/// everything in the journal that is the person's to do takes one of these, and there is no other way to be the person.
/// </summary>
/// <remarks>
/// Nothing in the language keeps other code in this program from calling <see cref="AtControls"/>. What it gives is
/// one place to look for who does: every caller is a handler of a click, a key or a typed command of the person's,
/// and a review of a new one is a review of that. Whoever wires the window (J1) makes one in such a handler, at the
/// moment the person acts, and hands it down; it is never kept for later, never made by a scheduler, a watch, a
/// recovery or a worker's request, and never made from a word in a message.
/// </remarks>
/// <para>One of these is of one act: it says what the person did (<see cref="Act"/>, one of <see cref="JournalActs"/>)
/// and to what (<see cref="Subject"/>), and when. The journal takes it only for the change that is that act on that
/// thing (anything else: <see cref="JournalCode.Invalid"/>), only within two minutes of when it was made by the
/// journal's own clock, and once: the change it was used for keeps its id, where it was said and when
/// (<see cref="JournalState.PersonActs"/>), and a second change with it is refused
/// (<see cref="JournalCode.PersonActSpent"/>). So one that leaks, or is kept by mistake, is good for nothing else
/// and for nothing later.</para>
internal sealed class JournalPerson
{
    private JournalPerson(string surface, string? act, string? subject, DateTime at, long? seen = null) => (Surface, Act, Subject, At, Id, Seen) = (surface, act, subject, at, Guid.NewGuid().ToString("N"), seen);

    /// <summary>Where the person said it (a control's name).</summary>
    public string Surface { get; }
    /// <summary>What the person did: a <see cref="JournalActs"/>. Null in one that names no act, which the journal takes for nothing.</summary>
    public string? Act { get; }
    /// <summary>What it was done to, as the act's own subject is written (<see cref="JournalActs"/>); null for an act on the journal as a whole.</summary>
    public string? Subject { get; }
    public DateTime At { get; }
    /// <summary>A name of its own for this one act, by which the journal knows it was used.</summary>
    public string Id { get; }
    /// <summary>
    /// The revision of the journal (or of what is remembered of the projects) the window had read when the person
    /// acted; null when the control did not say. Asked for only after the journal's time was set back
    /// (<see cref="EngineeringJournal.SetPersonTime"/>): what was made before that is then told by this, and not by
    /// a time that no longer says anything.
    /// </summary>
    public long? Seen { get; }

    /// <summary>
    /// For the person's own controls only: the handler of a click, a key or a typed command of the person's, for the
    /// one act that click was. Nothing that runs by itself calls this.
    /// </summary>
    /// <param name="act">A <see cref="JournalActs"/>.</param>
    /// <param name="subject">What the act is done to, written as <see cref="JournalActs"/> says for that act.</param>
    /// <param name="time">The clock the journal goes by, when that is not the system's.</param>
    /// <param name="seen">The revision the window last read (<see cref="Seen"/>).</param>
    public static JournalPerson AtControls(string surface, string act, string? subject = null, TimeProvider? time = null, long? seen = null) =>
        new(surface, act ?? throw new ArgumentNullException(nameof(act)), subject, (time ?? TimeProvider.System).GetUtcNow().UtcDateTime, seen);

    /// <summary>As it was before an act was named: one that names none. The journal refuses it for every change (<see cref="JournalCode.Invalid"/>); it is here so that what was written against it says so when it runs.</summary>
    public static JournalPerson AtControls(string surface) => new(surface, null, null, DateTime.UtcNow);
}

/// <summary>
/// The acts of the person the journal knows, each with how its subject is written. A <see cref="JournalPerson"/> is
/// made for one of these on one subject, and is taken for that change alone.
/// </summary>
internal static class JournalActs
{
    /// <summary><see cref="EngineeringJournal.Watch"/>: subject <see cref="WatchTo"/>.</summary>
    public const string Watch = "watch";
    /// <summary><see cref="EngineeringJournal.SetWatchPolicy"/>: subject <see cref="PolicyOf"/>.</summary>
    public const string WatchPolicy = "watchPolicy";
    /// <summary><see cref="EngineeringJournal.SetWatchState"/>: subject <see cref="StateOf"/>.</summary>
    public const string SetState = "watchState";
    /// <summary><see cref="EngineeringJournal.EndWatch"/>: subject <see cref="Ending"/>.</summary>
    public const string EndWatch = "endWatch";
    /// <summary><see cref="EngineeringJournal.WatchesKnown"/>: no subject.</summary>
    public const string WatchesKnown = "watchesKnown";
    /// <summary><see cref="EngineeringJournal.Cursor"/>: the cursor's name. <see cref="EngineeringJournal.DropCursors"/>: no subject.</summary>
    public const string Cursor = "cursor", DropCursors = "dropCursors";
    /// <summary><see cref="EngineeringJournal.Abandon"/>: the operation's id.</summary>
    public const string Abandon = "abandon";
    /// <summary><see cref="EngineeringJournal.Forget"/>: subject <see cref="Forgetting"/>. <see cref="EngineeringJournal.ForgetRun"/>: the run's id.</summary>
    public const string Forget = "forget", ForgetRun = "forgetRun";
    /// <summary><see cref="EngineeringJournal.ClearForgotten"/>: the kind cleared.</summary>
    public const string ClearForgotten = "clearForgotten";
    /// <summary><see cref="EngineeringJournal.Reconcile"/>, <see cref="EngineeringJournal.Acknowledge"/>, <see cref="EngineeringJournal.StartAfresh"/>: no subject.</summary>
    public const string Reconcile = "reconcile", Acknowledge = "acknowledge", StartAfresh = "afresh";
    /// <summary><see cref="JournalProjects.Say"/>: subject <see cref="ProjectAs"/>.</summary>
    public const string ProjectIs = "projectIs";
    /// <summary><see cref="EngineeringJournal.ResetLease"/>: the lease's name.</summary>
    public const string ResetLease = "resetLease";
    /// <summary><see cref="EngineeringJournal.SetPersonTime"/> and <see cref="JournalProjects.SetTime"/>: subject <see cref="TimeAt"/>, of the revision it is done at.</summary>
    public const string PersonTime = "personTime";
    /// <summary><see cref="JournalProjects.Retire"/>: the old journal's folder name.</summary>
    public const string RetireJournal = "retireJournal";
    /// <summary>The other changes, where the person makes one (<see cref="JournalWrite.ByPerson"/>): each with the id of what it is about (the intent, the operation, the reservation).</summary>
    public const string Reserve = "reserve", Repair = "repair", Prepare = "prepare", HostSaid = "hostSaid", Dispatching = "dispatching", Settle = "settle",
        ReserveInvocation = "reserveInvocation", BeginInvocation = "beginInvocation", EndInvocation = "endInvocation";

    /// <summary>The subject of setting a watch (by its link's fingerprint) to a state under a policy.</summary>
    public static string WatchTo(string link, string state, string policy) => link + " " + state + " " + policy;
    /// <summary>The subject of pausing a kept watch or setting it going, whatever it may do: its link's fingerprint and the state.</summary>
    public static string StateOf(string link, string state) => link + " " + state;
    /// <summary>The subject of allowing a watch a policy.</summary>
    public static string PolicyOf(string link, string policy) => link + " " + policy;
    /// <summary>The subject of ending a watch: stopping it, or forgetting it.</summary>
    public static string Ending(string link, bool forget) => link + (forget ? " forget" : " stop");
    /// <summary>The subject of saying which project a main checkout is: the key its files give now, and whether the journal it had is carried over to it.</summary>
    public static string ProjectAs(string key, bool carryOver) => key + (carryOver ? " carry" : " anew");
    /// <summary>The subject of saying that a main checkout goes on with an old journal that is named for no checkout any more: the key its files give now, and that journal's folder name.</summary>
    public static string ProjectFrom(string key, string journal) => key + " from " + journal;
    /// <summary>The subject of setting the time back: the revision the journal (or what is remembered of the projects) is at when it is done, so that it is done once and at no later revision.</summary>
    public static string TimeAt(long revision) => "at " + revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>The subject of the person's leave to send an operation (<see cref="Dispatching"/>): its id and the digest of all it sends (<see cref="ActionIntent.Payload"/>), so that it is leave for what the person saw and for nothing else kept under that id.</summary>
    public static string Sending(string operationId, string payload) => operationId + " " + payload;
    /// <summary>The subject of forgetting one thing of a kind.</summary>
    public static string Forgetting(string kind, string id) => kind + " " + id;
}

/// <summary>
/// The names of the leases work is done under. The journal gives leave for each kind of work only under the lease
/// with the name for that work; a lease by any other name is leave for nothing of the kind.
/// </summary>
internal static class JournalLeases
{
    /// <summary>Reading the watched pull requests of the project: keeping and removing a watched link's cursors.</summary>
    public const string Watcher = "watch";
    /// <summary>Sending actions to a host, and saying what a host has of an operation (<see cref="EngineeringJournal.Dispatching"/>, <see cref="EngineeringJournal.HostSaid"/>).</summary>
    public const string Sender = "send";
    /// <summary>Starting repairs' child runs (<see cref="EngineeringJournal.BeginRepair"/>).</summary>
    public const string Repairs = "repairs";
    /// <summary>Starting the goes of a driver for one run (<see cref="EngineeringJournal.BeginInvocation"/>).</summary>
    public static string Run(string runId) => "run." + runId;
}

/// <summary>That the person did something, as it is kept with the change it made: which act on what, where it was said and when, and the revision the change made.</summary>
internal sealed record PersonAct(string Id, string Act, string? Subject, string Surface, DateTime At, long Revision);

/// <summary>What a lease's name is known again by: a salted digest of the secret it was first taken with. Kept when the lease is gone, so nobody takes the name without the secret.</summary>
internal sealed record LeaseProof(string Name, string Proof);

/// <summary>What is kept beside an action that is not part of it: which watched pull request whoever kept it said it is for (by the link's fingerprint; null when nothing was said), and when it was kept, by the journal's clock.</summary>
internal sealed record ActionLink(string OperationId, string? Link, DateTime? At = null);

/// <summary>The kinds of thing on a host that belong to one pull request and that an action can be about.</summary>
internal static class WatchSubjectKind
{
    /// <summary>A review thread, or a conversation, by the host's id.</summary>
    public const string Thread = "thread";
    /// <summary>A comment on a review (on a line of the changes), by the host's id for such comments.</summary>
    public const string ReviewComment = "reviewComment";
    /// <summary>A comment in the pull request's conversation, by the host's id for such comments: another set of ids than a review's comments have.</summary>
    public const string ConversationComment = "conversationComment";
    /// <summary>A workflow run, by the host's id.</summary>
    public const string Run = "run";
    /// <summary>The pull request itself, by the host's own id for it (its node id), as a whole reading showed it: what a reply in its conversation is to.</summary>
    public const string PullRequest = "pullRequest";
    /// <summary>
    /// As it was before the two kinds of comment were told apart. No longer said (<see cref="EngineeringJournal.SetSubjects"/>
    /// refuses it, naming the two) and nothing is given leave by it; a journal that keeps a set of it is still read.
    /// </summary>
    public const string Comment = "comment";
    public static readonly IReadOnlyList<string> All = [Thread, ReviewComment, ConversationComment, Run, PullRequest];
    /// <summary>The kinds a kept journal may have: <see cref="All"/>, and the one from before.</summary>
    public static readonly IReadOnlyList<string> Kept = [.. All, Comment];
}

/// <summary>
/// The things of one kind the host showed as belonging to a watched pull request at its last whole reading, each as
/// a mark (<see cref="Mark"/>) and not by its id: what leave to reply, resolve or run again is asked against.
/// </summary>
/// <param name="Link">The watch, by its link's fingerprint.</param>
/// <param name="Kind">A <see cref="WatchSubjectKind"/>.</param>
internal sealed record WatchSubjects(string Link, string Kind, IReadOnlyList<string> Marks)
{
    /// <summary>How many of one kind are kept for one watch. A reading that showed more gives the newest of them.</summary>
    public const int Max = 500;
    public const int MarkLength = 24;
    /// <summary>The first 96 bits of a digest of the kind and the id.</summary>
    public static string Mark(string kind, string id) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("subject\n" + kind + "\n" + id)))[..MarkLength];
    public bool Has(string id) => Marks.Contains(Mark(Kind, id));
}

/// <summary>Where an action stands as the journal has it, where that is more than the action's own record says.</summary>
internal static class JournalStanding
{
    /// <summary>Sent or possibly sent, never seen on the host, and given up by the person's word: nothing is done about it any more. It is neither failed nor confirmed, and a receipt of the very action still confirms it.</summary>
    public const string AbandonedByPerson = "abandonedByPerson";
}

/// <summary>That the person cleared what the journal remembered of forgotten things of one kind: when, how many, and why in the person's words.</summary>
internal sealed record ClearNote(DateTime At, string Kind, int Count, string Why);

/// <summary>What the journal answered: done, or refused with a <see cref="JournalCode"/> and why in words.</summary>
/// <param name="Revision">The journal's revision once this was answered.</param>
/// <param name="Replayed">Whether this is what is kept already (the same request sent again, the same record reserved again): nothing was changed for it.</param>
/// <param name="Subject">The id of what the answer is about: for something kept already, the id it is kept under.</param>
/// <param name="Lease">For a lease that was taken or renewed: what to act under from now.</param>
/// <param name="Token">For the one leave to send an action (<see cref="EngineeringJournal.Dispatching"/>): what its dispatcher shows to say the host refused it. Given once, and never kept as it is.</param>
internal sealed record JournalAnswer(bool Ok, string? Code, string? Message, long Revision, bool Replayed = false, string? Subject = null, JournalLease? Lease = null, string? Token = null);

/// <summary>A lease as its holder keeps it: the name, who holds it, and the number it was given out under, which no other holding of any lease ever has.</summary>
internal sealed record JournalLease(string Name, string Holder, long Epoch);

/// <summary>How a change is asked for.</summary>
/// <param name="Actor">Who asks, as LlamaTree knows them; with <paramref name="RequestId"/>, the same request sent again is answered as it was and changes nothing, and the same id with other contents is refused.</param>
/// <param name="Expected">The revision the caller read: the change is made only while the journal is still at it.</param>
/// <param name="Under">The lease the caller acts under: the change is made only while that lease is still its own.</param>
/// <param name="Watch">The watch the change is made for (its link's fingerprint): the change is refused when the person has paused, stopped or forgotten that watch, or a recovery holds it, so that whoever reads for it finds out at its next write.</param>
/// <param name="By">The person's own act (<see cref="JournalPerson"/>): the only thing that makes a change the person's. The name "person" as <paramref name="Actor"/> without it is refused (<see cref="JournalCode.PersonOnly"/>).</param>
internal sealed record JournalWrite(string? Actor = null, string? RequestId = null, long? Expected = null, JournalLease? Under = null, string? Watch = null, JournalPerson? By = null)
{
    /// <summary>A change the person makes themselves: <paramref name="by"/> is what the window's own control made when the person acted.</summary>
    public static JournalWrite ByPerson(JournalPerson by, string? requestId = null, long? expected = null) => new(ReferenceActor.Person, requestId, expected, By: by ?? throw new ArgumentNullException(nameof(by)));
}

/// <summary>A lease as the journal keeps it.</summary>
/// <param name="Renewals">How many times its holder has renewed it: with <paramref name="Epoch"/>, what someone waiting watches for a sign of life.</param>
/// <param name="RenewedAt">When it was taken or last renewed, by the holder's clock. Said for a person to read; nothing is decided by it.</param>
/// <param name="Proof">Null, or a digest of the secret its holder showed when taking it: whoever shows that secret again under the same holder's name is that holder, started again. The secret itself is never kept.</param>
internal sealed record LeaseEntry(string Name, string Holder, long Epoch, long Renewals, DateTime RenewedAt, int TtlSeconds, string? Proof = null);

/// <summary>Whether a linked pull request is read.</summary>
internal static class WatchState
{
    public const string Watching = "watching", Paused = "paused";
    /// <summary>Reading stopped (unlinked, closed, access lost): <see cref="WatchEntry.Why"/> says which. Kept, so that when it stopped is known.</summary>
    public const string Stopped = "stopped";
    /// <summary>
    /// Held back because the journal was brought back from the copy before it, which may not know that the person had
    /// paused it, stopped it or allowed it less. Only the person sets it going again.
    /// </summary>
    public const string Held = "held";
    public static readonly IReadOnlyList<string> All = [Watching, Paused, Stopped, Held];
}

/// <summary>A pull request the person linked, and whether it is read.</summary>
/// <param name="State">A <see cref="WatchState"/>.</param>
/// <param name="Policy">A <see cref="PrPolicy"/>: how much may be done about it.</param>
/// <param name="Why">Why it is paused or stopped, in words; null while it is watched.</param>
/// <param name="By">"person" when the person put it where it stands; null when LlamaTree did.</param>
/// <param name="PersonOnly">It was held back by a recovery and the person has not acted on it since: whatever it stands as now, only the person sets it going.</param>
/// <param name="Held">
/// A <see cref="WatchHeld"/>: why it was held, from when it is held until the person acts on it (it stays through a
/// stop of LlamaTree's, as <paramref name="PersonOnly"/> does). Null on a watch that is not held back; also on one
/// held by a journal written before this was said, which is then told apart as before (a watch held for a lost
/// journal has <paramref name="PersonOnly"/> while its state is <see cref="WatchState.Held"/>).
/// </param>
internal sealed record WatchEntry(PrLink Link, string State, string Policy, string? Why, string? By = null, bool PersonOnly = false, string? Held = null);

/// <summary>Why a watch is held (<see cref="WatchEntry.Held"/>): the two ways the journal holds one back.</summary>
internal static class WatchHeld
{
    /// <summary>The journal was lost (gone, or started afresh) and the watch was first kept after that by someone other than the person: what the person had chosen for it is not known.</summary>
    public const string LostJournal = "lostJournal";
    /// <summary>The journal was brought back from the copy before it, which may not know that the watch was paused, stopped or allowed less since.</summary>
    public const string Recovered = "recovered";
    /// <summary>The journal began from nothing, and the person has not yet said that the watches are as they want them (<see cref="JournalState.Unbegun"/>): a watch someone other than the person was first to keep.</summary>
    public const string FirstKeep = "firstKeep";
    public static readonly IReadOnlyList<string> All = [LostJournal, Recovered, FirstKeep];
}

/// <summary>Where a reading got to: an opaque value from the host (a validator, a page's cursor) with the number of the reading it came from.</summary>
/// <param name="Link">Null, or the watched link it is a cursor of (the link's fingerprint), as whoever first wrote it for that watch declared: what makes it a watched link's cursor is this, and not how its name is spelled.</param>
internal sealed record CursorEntry(string Name, long Sequence, string Value, string? Link = null, string? Lease = null);

/// <summary>Where one go of a driver at a scenario stands.</summary>
internal static class InvocationState
{
    /// <summary>Kept, with the id the go will have: nothing was started.</summary>
    public const string Reserved = "reserved";
    /// <summary>The go was started. Noted before it is: found so after a restart, it was interrupted and is never started again under this reservation.</summary>
    public const string Started = "started";
    /// <summary>It ended, and its evidence is named.</summary>
    public const string Finished = "finished";
    /// <summary>It didn't end, or whether it was started isn't known: <see cref="AppInvocation.Why"/> says. It says nothing of the application.</summary>
    public const string Interrupted = "interrupted";
    public static readonly IReadOnlyList<string> All = [Reserved, Started, Finished, Interrupted];
}

/// <summary>
/// One go of a driver at one scenario, reserved before it is started: for exactly one run, task, go at the task,
/// purpose, commit and approved scenario, and which go at that it is. The same need reserved again is this
/// reservation (<see cref="Need"/>), so two windows asking for the same thing start it once.
/// </summary>
/// <param name="Reservation">The host's id for the reservation.</param>
/// <param name="InvocationId">The id the driver's go has (<see cref="AppEvidence.InvocationId"/>).</param>
/// <param name="Purpose">A <see cref="CheckPurpose"/>.</param>
/// <param name="Spec">The scenario's <see cref="AppSpec.Digest"/> as approved.</param>
/// <param name="Go">Which go at this need, from 1: a go that was interrupted is followed by another reservation, with the next number.</param>
/// <param name="State">An <see cref="InvocationState"/>.</param>
/// <param name="EvidenceId">For a finished go: its evidence, with <paramref name="Evidence"/> the evidence's fingerprint.</param>
/// <param name="Why">For an interrupted go: why, in words.</param>
internal sealed record AppInvocation(string Reservation, string InvocationId, string RunId, string TaskId, string AttemptId, string Purpose, string Commit, string Scenario, int ScenarioVersion, string Spec,
    string? LandingId, int Go, string State, string? EvidenceId, string? Evidence, string? Why)
{
    public const string Record = "appInvocation";

    /// <summary>What keeps this from being a whole reservation, in words; null when it is one.</summary>
    public string? Problem =>
        !FactRules.Id(Reservation) || !FactRules.Id(InvocationId) || !FactRules.Id(RunId) || !FactRules.Id(TaskId) || !FactRules.Id(AttemptId) ? "The reservation, the driver's go, the run, the task and the go at the task are each named by an id."
        : !CheckPurpose.All.Contains(Purpose) ? "What the go is for (its purpose) is not something a go is for."
        : !GitIds.Full(Commit) ? "The commit is not a full object id: a short name or a branch is not an identity."
        : !FactRules.Name(Scenario) || ScenarioVersion <= 0 || !Canonical.IsDigest(Spec) ? "The scenario is named with a version of 1 or more and by its digest as approved."
        : LandingId != null && !FactRules.Id(LandingId) ? "The landing is not named by its id."
        : Purpose == CheckPurpose.Landing != (LandingId != null) ? "Which landing it is of is said exactly for a go at what would land."
        : Go <= 0 ? "Which go it is has to be 1 or more."
        : !InvocationState.All.Contains(State) ? "Where the go stands (its state) is not somewhere a go stands."
        : State == InvocationState.Finished != (EvidenceId != null) || EvidenceId == null != (Evidence == null) ? "A go's evidence is named, by its id and its fingerprint, exactly when it is finished."
        : EvidenceId != null && (!FactRules.Id(EvidenceId) || !Canonical.IsDigest(Evidence)) ? "The evidence is named by its id and its fingerprint."
        : State == InvocationState.Interrupted != (Why != null) ? "Why it was interrupted is said exactly when it was."
        : Why != null && !FactRules.Words(Why) ? "Why it was interrupted is not said in words."
        : null;

    private JsonObject Needed() => new()
    {
        ["run"] = RunId, ["task"] = TaskId, ["attempt"] = AttemptId, ["purpose"] = Purpose, ["commit"] = Commit, ["scenario"] = Scenario, ["scenarioVersion"] = ScenarioVersion, ["spec"] = Spec,
        ["landingId"] = LandingId, ["go"] = Go,
    };

    /// <summary>A digest of what the go is needed for, and of nothing that happened since: the same need asked for again comes to the same.</summary>
    public string Need => Canonical.Digest(Record + ".need", Needed());

    public JsonObject ToJson()
    {
        var o = Needed();
        o["reservation"] = Reservation;
        o["invocation"] = InvocationId;
        o["state"] = State;
        o["evidenceId"] = EvidenceId;
        o["evidence"] = Evidence;
        o["why"] = Why;
        return o;
    }

    public static AppInvocation Read(FactObject o)
    {
        var invocation = new AppInvocation(o.Text("reservation"), o.Text("invocation"), o.Text("run"), o.Text("task"), o.Text("attempt"), o.Text("purpose"), o.Text("commit"), o.Text("scenario"),
            o.Int("scenarioVersion", int.MinValue), o.Text("spec"), o.TextOrNull("landingId"), o.Int("go", int.MinValue), o.Text("state"), o.TextOrNull("evidenceId"), o.TextOrNull("evidence"), o.TextOrNull("why"));
        return invocation.Problem is { } problem ? throw o.NotWhole(problem) : invocation;
    }
}

/// <summary>What is left of something that was settled and forgotten, or that a run was found to hold after the journal lost it: enough never to issue it again.</summary>
/// <param name="Kind"><see cref="ActionIntent.Record"/>, <see cref="RepairIntent.Record"/> or <see cref="AppInvocation.Record"/>.</param>
/// <param name="Id">The operation, the intent or the reservation.</param>
/// <param name="Digest">The action's payload, the repair's request or the go's need.</param>
/// <param name="State">What it ended as (for one found on a run: where the run says it stands).</param>
/// <param name="Other">The repair's child run, or the go's own id: no more to be used again than the id.</param>
/// <param name="Run">For a go: the run it was for. What is remembered of a run's goes is dropped when the run is over and someone says so (<see cref="EngineeringJournal.ForgetRun"/>).</param>
internal sealed record Tombstone(string Kind, string Id, string Digest, string State, string? Other, string? Run = null);

/// <summary>Who was told to start a repair's child, the one time that is said for a holding of a lease, and whether the child has been seen to be there since.</summary>
internal sealed record RepairStart(string IntentId, string Lease, string Holder, long Epoch, bool ChildSeen);

/// <summary>That an action was sent: a digest of the token its dispatcher was given, and what the host answered when the dispatcher said it failed or was denied.</summary>
/// <param name="Abandoned">Null, or why the person gave the action up, in the person's words.</param>
internal sealed record DispatchNote(string OperationId, string Token, string? Answer, string? Abandoned = null);

/// <summary>An answer already given, kept so that the same request sent again gets it and changes nothing. What was asked is kept as a digest only.</summary>
/// <param name="Body">A digest of what was asked.</param>
/// <param name="Subject">What the answer was about.</param>
/// <param name="Revision">The journal's revision once it was answered.</param>
internal sealed record JournalReceipt(string Actor, string RequestId, string Body, string? Subject, long Revision);

/// <summary>
/// Everything the journal of one project holds at one revision. Never changed: a change is another state, written
/// whole in place of this one.
/// </summary>
/// <param name="Revision">Goes up by one with every change that was kept.</param>
/// <param name="Epoch">The number the last lease was given out under. Only ever goes up, also when a lease is given back.</param>
/// <param name="Recovered">Null, or what was done when the journal was last brought back from the copy before it, in words: what that copy could not know was marked unknown, never assumed.</param>
internal sealed record JournalState(long Revision, long Epoch, IReadOnlyList<LeaseEntry> Leases, IReadOnlyList<WatchEntry> Watches, IReadOnlyList<CursorEntry> Cursors, IReadOnlyList<RepairIntent> Repairs,
    IReadOnlyList<ActionIntent> Actions, IReadOnlyList<AppInvocation> Invocations, IReadOnlyList<JournalReceipt> Receipts, string? Recovered)
{
    /// <summary>What the file says it is, so that no other JSON file is ever taken for a journal.</summary>
    public const string Kind = "llamatree-engineering-journal";

    /// <summary>The most of each thing a journal holds. A change that would go over is refused (<see cref="JournalCode.Full"/>); receipts alone are dropped oldest first.</summary>
    public const int MaxLeases = 50, MaxWatches = 200, MaxCursors = 2000, MaxRepairs = 1000, MaxActions = 1000, MaxInvocations = 2000, MaxReceipts = 1000;

    /// <summary>
    /// The most goes of a driver that are remembered once forgotten. Reached, no more goes are forgotten
    /// (<see cref="JournalCode.Full"/>) until a run that is over is let go (<see cref="EngineeringJournal.ForgetRun"/>)
    /// or the person clears them (<see cref="EngineeringJournal.ClearForgotten"/>): none is dropped to make room.
    /// </summary>
    public const int MaxForgotten = Facts.FactObject.MaxItems;

    /// <summary>
    /// The goes of a driver that were ended and forgotten, each by its id, its need and its run: never reserved again
    /// while the run they were for is remembered. (A journal written before actions and repairs were remembered by
    /// their marks may have those here too; they count as before.)
    /// </summary>
    public IReadOnlyList<Tombstone> Forgotten { get; init; } = [];
    /// <summary>Repairs runs were found to hold that the journal, brought back from its copy, no longer had: reserved again only under the very ids the run has.</summary>
    public IReadOnlyList<Tombstone> Seen { get; init; } = [];
    public IReadOnlyList<RepairStart> Starts { get; init; } = [];
    public IReadOnlyList<DispatchNote> Sent { get; init; } = [];
    /// <summary>The journal was brought back from its copy (or started afresh), and nobody has yet said which repairs the runs hold: until then none is reserved.</summary>
    public bool Unreconciled { get; init; }

    public RepairStart? Start(string intentId) => Starts.FirstOrDefault(s => s.IntentId == intentId);

    /// <summary>
    /// The most marks of forgotten actions, and of forgotten repairs, that are kept. Reached, nothing more of that
    /// kind is forgotten (<see cref="JournalCode.Full"/>) and no mark is dropped, until the person clears them
    /// (<see cref="EngineeringJournal.ClearForgotten"/>).
    /// </summary>
    public const int MaxGone = 20000;

    /// <summary>
    /// What is left of each action that was settled and forgotten: a mark (<see cref="Mark"/>), which is enough to
    /// know its id and what it was of again and too little to say either. These guard something done outside
    /// LlamaTree (a push, a comment), so they do not go with any run: the same operation is never kept, and so never
    /// sent, a second time.
    /// </summary>
    public IReadOnlyList<string> GoneActions { get; init; } = [];
    /// <summary>The same for repairs that ended and were forgotten: the intent, the request and the child run, none of which is used again.</summary>
    public IReadOnlyList<string> GoneRepairs { get; init; } = [];
    /// <summary>The last time the person cleared what was remembered of the forgotten, and how often that was done.</summary>
    public ClearNote? Cleared { get; init; }
    public int Clearings { get; init; }

    /// <summary>The key of the project this is the journal of, as the file says it. Null in a file written before that was said: it is said from the next change on.</summary>
    public string? Project { get; init; }

    /// <summary>
    /// Null, or the revision at which the journal stopped knowing which operations were ever sent: it was started
    /// afresh, found gone or older than it was last seen, or the person cleared what it remembered of forgotten
    /// actions. From then on an operation it doesn't hold is kept only once the host was asked about that very
    /// operation (<see cref="EngineeringJournal.HostSaid"/>); it is never taken back, because what was lost stays lost.
    /// </summary>
    public long? AfreshAt { get; init; }

    /// <summary>The most operations the host was asked about and that were not kept yet. One more, and the oldest is dropped: it is then asked about again.</summary>
    public const int MaxAsked = 1000;

    /// <summary>The operations the host was asked about and said it doesn't have, each by its mark (<see cref="Mark"/>), oldest first: each may be kept, once.</summary>
    public IReadOnlyList<string> Asked { get; init; } = [];

    /// <summary>The most watches the person forgot that are remembered as forgotten. One more, and the oldest is dropped: a write for it is then answered "no watch is kept", which stops its reader as well.</summary>
    public const int MaxGoneWatches = 200;

    /// <summary>The watches the person forgot, by their links' fingerprints, oldest first: whoever still reads for one is told so (<see cref="JournalCode.ForgottenByPerson"/>). One that is kept anew is no longer here.</summary>
    public IReadOnlyList<string> GoneWatches { get; init; } = [];

    /// <summary>When each of <see cref="Asked"/> was said, in the same order (the journal's clock): one said too long ago is asked again. Empty in a file from before that was kept, where each then counts as old.</summary>
    public IReadOnlyList<DateTime> AskedAt { get; init; } = [];

    /// <summary>
    /// Null, or the revision at which the journal stopped knowing which pull requests were watched and how the
    /// person had left each (it was found gone or older than it was last seen, or was started afresh). Until the
    /// person says the watches are as they want them (<see cref="EngineeringJournal.WatchesKnown"/>), a watch first
    /// kept by anyone else is held.
    /// </summary>
    public long? WatchesLostAt { get; init; }

    /// <summary>The most lease names that are known by a secret.</summary>
    /// <summary>
    /// The journal began from nothing (no file, no copy, no note of one) and the person has not yet said that this is
    /// so and the watches are as they want them (<see cref="EngineeringJournal.WatchesKnown"/>). Nothing on disk
    /// tells a new project from one whose journal was removed whole, so until then it gives no more leave than a
    /// journal started afresh: a watch first kept by anyone else is held (<see cref="WatchHeld.FirstKeep"/>), and
    /// an operation is kept only once the host was asked about it.
    /// </summary>
    public bool Unbegun { get; init; }

    /// <summary>The latest time the journal's clock or a person's act showed when the person acted: what a person's act is held against, so that a clock set back makes no old act fresh again.</summary>
    public DateTime? PersonHigh { get; init; }

    /// <summary>
    /// The revision at which the person last set the journal's time back (<see cref="EngineeringJournal.SetPersonTime"/>),
    /// and the time it had been at before (the latest of them): until this computer's clock has passed that time,
    /// what the person does that gives leave is taken only when it says it was made at or after that revision
    /// (<see cref="JournalPerson.Seen"/>). Null in a journal whose time was never set back.
    /// </summary>
    public long? PersonTimeSetAt { get; init; }
    public DateTime? PersonTimeWas { get; init; }

    /// <summary>
    /// The room in the file that is the person's alone (of <see cref="Facts.FactObject.MaxBytes"/>): anything else is
    /// refused (<see cref="JournalCode.Full"/>) once the file would reach into it, so that the person's pause, stop,
    /// ending or lowering of leave is kept in a journal that everything else has filled.
    /// </summary>
    public const int ReservedBytes = 1024 * 1024;
    /// <summary>Of <see cref="MaxWatches"/>, those only the person's pause can still be kept in.</summary>
    public const int ReservedWatches = 20;
    /// <summary>The most cursors one watch has, and the most that are kept under one lease's name for no watch.</summary>
    public const int MaxWatchCursors = 8, MaxLeaseCursors = 100;
    /// <summary>The most repairs there are in a journal for another to be reserved by someone who acts under no lease.</summary>
    public const int MaxUnleasedRepairs = 50;

    /// <summary>What the host showed as belonging to each watched pull request (<see cref="EngineeringJournal.SetSubjects"/>).</summary>
    public IReadOnlyList<WatchSubjects> Subjects { get; init; } = [];
    public WatchSubjects? SubjectsOf(string link, string kind) => Subjects.FirstOrDefault(x => x.Link == link && x.Kind == kind);
    public ActionLink? Note(string operationId) => ActionLinks.FirstOrDefault(l => l.OperationId == operationId);

    public const int MaxLeaseNames = 200;
    public IReadOnlyList<LeaseProof> LeaseProofs { get; init; } = [];
    /// <summary>Which watched pull request each kept action is for, where that was said when it was kept.</summary>
    public IReadOnlyList<ActionLink> ActionLinks { get; init; } = [];
    /// <summary>The most acts of the person that are kept once the time one could be used again is over. Those younger are all kept.</summary>
    public const int MaxPersonActs = 200;
    /// <summary>What the person did, each with the change it made, oldest first.</summary>
    public IReadOnlyList<PersonAct> PersonActs { get; init; } = [];

    /// <summary>The version of the file this was read from; what is written is always <see cref="EngineeringJournal.Version"/>.</summary>
    public int Schema { get; init; } = EngineeringJournal.Version;
    /// <summary>As read from a file: the digest kept in it, and the host's seal of that digest if it has one. Neither is part of what the journal holds.</summary>
    public string? Digest { get; init; }
    public string? Seal { get; init; }

    /// <summary>The largest revision, and number of a lease, a file or a note may say: far above any that is reached, and far enough below what a number can hold that adding to it is safe.</summary>
    public const long MaxNumber = long.MaxValue / 4;

    /// <summary>The host's seal of a journal's digest: an HMAC-SHA-256 under the host's key. Without the key it can be neither made nor checked.</summary>
    public static string SealOf(byte[] key, string digest) =>
        "hmac-sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(key, System.Text.Encoding.UTF8.GetBytes("llamatree.engineering-journal.seal\n" + digest)));

    private const int MarkPart = 16, MarkLength = 3 * MarkPart;

    private static string Part(string kind, string what, string? value) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(kind + "\n" + what + "\n" + value)))[..MarkPart];

    /// <summary>
    /// The mark of one forgotten thing: the first 64 bits each of a digest of its id, of what it was of (an action's
    /// payload, a repair's request) and of the other id it had (a repair's child run). 48 characters, whatever the
    /// lengths of those; twenty thousand of them are under a megabyte.
    /// </summary>
    public static string Mark(string kind, string id, string digest, string? other) => Part(kind, "id", id) + Part(kind, "of", digest) + Part(kind, "other", other);

    /// <summary>Whether something forgotten had this id, was of this, or had this other id: of this first (the very thing), then either id (an id that is not used again).</summary>
    public static (bool Same, bool Id) Marked(IReadOnlyList<string> marks, string kind, string id, string digest, string? other)
    {
        var (i, d, o) = (Part(kind, "id", id), Part(kind, "of", digest), other == null ? null : Part(kind, "other", other));
        var (same, used) = (false, false);
        foreach (var mark in marks)
        {
            if (mark.Length != MarkLength) continue;
            var span = mark.AsSpan();
            if (span.Slice(MarkPart, MarkPart).SequenceEqual(d)) same = true;
            else if (span[..MarkPart].SequenceEqual(i) || o != null && span[(2 * MarkPart)..].SequenceEqual(o)) used = true;
            if (same) break;
        }
        return (same, used);
    }

    /// <summary>Whether something forgotten had this other part (for an action that was sent: what it did, whatever its id was).</summary>
    public static bool MarkedOther(IReadOnlyList<string> marks, string kind, string other)
    {
        var o = Part(kind, "other", other);
        return marks.Any(m => m.Length == MarkLength && m.AsSpan(2 * MarkPart).SequenceEqual(o));
    }

    /// <summary>
    /// Where an action stands as the journal has it: its <see cref="DispatchStatus"/>, or
    /// <see cref="JournalStanding.AbandonedByPerson"/> for one that is unknown and that the person gave up. Null when
    /// none is kept under that id.
    /// </summary>
    public string? StatusOf(string operationId) =>
        Action(operationId) is not { } action ? null : Abandoned(operationId) && action.Status == DispatchStatus.Unknown ? JournalStanding.AbandonedByPerson : action.Status;

    /// <summary>Whether the person gave this action up (<see cref="EngineeringJournal.Abandon"/>).</summary>
    public bool Abandoned(string operationId) => Sent.Any(n => n.OperationId == operationId && n.Abandoned != null);

    /// <summary>The longest name of a lease or a cursor; the longest value of a cursor, and of other short texts, that a file may hold (what is taken to be kept is shorter: see below).</summary>
    public const int MaxName = 200, MaxValue = 1000;

    /// <summary>
    /// The longest of each text that is taken to be kept, all of one line: a cursor's value, why a watch is paused or
    /// stopped, why a go was interrupted or something was given up or cleared, and what a host answered (a status and
    /// a short word, of letters, digits, spaces and <c>_ . : - / ( )</c>).
    /// </summary>
    public const int MaxCursor = 400, MaxWhy = 300, MaxReason = 500, MaxAnswer = 100;

    public static readonly JournalState Empty = new(0, 0, [], [], [], [], [], [], [], null);

    public LeaseEntry? Lease(string name) => Leases.FirstOrDefault(l => l.Name == name);
    public WatchEntry? Watch(string link) => Watches.FirstOrDefault(w => w.Link.Fingerprint == link);

    /// <summary>
    /// Whether the person forgot this watch (by its link's fingerprint) and nobody has kept it anew since. A window
    /// that finds no entry for a watch it reads for asks this: true, the person forgot it and it stops for good;
    /// false, it was never kept here (or was forgotten so long ago that <see cref="MaxGoneWatches"/> later ones
    /// took its place), which is the journal not knowing the watch and no word of the person's.
    /// </summary>
    public bool WatchForgotten(string link) => GoneWatches.Contains(link);
    public CursorEntry? Cursor(string name) => Cursors.FirstOrDefault(c => c.Name == name);
    public RepairIntent? Repair(string intentId) => Repairs.FirstOrDefault(r => r.IntentId == intentId);
    public ActionIntent? Action(string operationId) => Actions.FirstOrDefault(a => a.OperationId == operationId);
    public AppInvocation? Invocation(string reservation) => Invocations.FirstOrDefault(i => i.Reservation == reservation);

    /// <summary>
    /// What was left unfinished, each with the one thing that may be done about it next (a <see cref="JournalNext"/>):
    /// worked out from what is kept, before anything is done again.
    /// </summary>
    public IReadOnlyList<(string Kind, string Id, string Next)> Unfinished() =>
    [
        // Reserved, or started with nobody having said the child is there: its child is looked for, and made only by whoever is told to (BeginRepair).
        .. Repairs.Where(r => r.Outcome == RepairOutcome.Reserved || r.Outcome == RepairOutcome.Started && Start(r.IntentId) is not { ChildSeen: true }).Select(r => (RepairIntent.Record, r.IntentId, JournalNext.FindOrStartChild)),
        // One the person gave up is not unfinished: nothing is to be done about it (a receipt of it would still confirm it).
        .. Actions.Where(a => JournalNext.Of(a) != JournalNext.Nothing && !Abandoned(a.OperationId)).Select(a => (ActionIntent.Record, a.OperationId, JournalNext.Of(a))),
        .. Invocations.Where(i => i.State is InvocationState.Reserved or InvocationState.Started).Select(i => (AppInvocation.Record, i.Reservation, i.State == InvocationState.Reserved ? JournalNext.Start : JournalNext.MarkInterrupted)),
    ];

    private static JsonArray Sorted<T>(IEnumerable<T> items, Func<T, string> key, Func<T, JsonNode> write) => new([.. items.OrderBy(key, StringComparer.Ordinal).Select(write)]);

    /// <summary>The marks as the file has them: in one order, run together into texts each short enough to be one text of a record.</summary>
    private static JsonArray Pages(IReadOnlyList<string> marks)
    {
        const int each = FactObject.MaxText / MarkLength;
        var sorted = marks.Order(StringComparer.Ordinal).ToList();
        return new JsonArray([.. Enumerable.Range(0, (sorted.Count + each - 1) / each).Select(p => (JsonNode)string.Concat(sorted.Skip(p * each).Take(each)))]);
    }

    private static IReadOnlyList<string> Marks(FactObject o, string name)
    {
        var marks = new List<string>();
        foreach (var page in o.Texts(name, optional: true))
        {
            if (page.Length == 0 || page.Length % MarkLength != 0 || page.AsSpan().IndexOfAnyExcept("0123456789abcdef") >= 0) throw o.NotWhole($"\"{name}\" is not marks of forgotten things.");
            for (var at = 0; at < page.Length; at += MarkLength) marks.Add(page.Substring(at, MarkLength));
        }
        return marks;
    }

    /// <summary>
    /// As it is kept, but for its digest: every property written, what is absent as null, every list in one order.
    /// What was added to the journal after its first form (who put a watch where it stands, the run of a forgotten
    /// go, that an action was given up, the marks, the person's clearing) is written only where there is something
    /// to say, so a journal that has none of it is the file it always was.
    /// </summary>
    private JsonObject Said()
    {
        var o = Whole();
        if (GoneActions.Count > 0) o["goneActions"] = Pages(GoneActions);
        if (GoneRepairs.Count > 0) o["goneRepairs"] = Pages(GoneRepairs);
        if (Cleared != null) o["cleared"] = new JsonObject { ["at"] = FactRules.Time(Cleared.At), ["kind"] = Cleared.Kind, ["count"] = Cleared.Count, ["why"] = Cleared.Why };
        if (Clearings > 0) o["clearings"] = Clearings;
        if (Project != null) o["project"] = Project;
        if (AfreshAt != null) o["afreshAt"] = AfreshAt.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Asked.Count > 0) o["asked"] = new JsonArray([.. Asked.Select(m => (JsonNode)m)]);
        if (GoneWatches.Count > 0) o["goneWatches"] = new JsonArray([.. GoneWatches.Select(w => (JsonNode)w)]);
        if (Asked.Count > 0 && AskedAt.Count == Asked.Count) o["askedAt"] = new JsonArray([.. AskedAt.Select(a => (JsonNode)FactRules.Time(a))]);
        if (WatchesLostAt != null) o["watchesLostAt"] = WatchesLostAt.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Unbegun) o["unbegun"] = "yes";
        if (PersonHigh != null) o["personHigh"] = FactRules.Time(PersonHigh.Value);
        if (PersonTimeSetAt != null) o["personTimeSetAt"] = PersonTimeSetAt.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (PersonTimeWas != null) o["personTimeWas"] = FactRules.Time(PersonTimeWas.Value);
        // One text for a watch and a kind: the link, the kind, and the marks run together.
        if (Subjects.Count > 0) o["subjects"] = new JsonArray([.. Subjects.OrderBy(x => x.Link + " " + x.Kind, StringComparer.Ordinal).Select(x => (JsonNode)(x.Link + " " + x.Kind + " " + string.Concat(x.Marks.Order(StringComparer.Ordinal))))]);
        if (Schema < 2) return o;
        o["leaseProofs"] = Sorted(LeaseProofs, p => p.Name, p => new JsonObject { ["name"] = p.Name, ["proof"] = p.Proof });
        o["actionLinks"] = Sorted(ActionLinks, l => l.OperationId, l =>
        {
            var note = new JsonObject { ["operation"] = l.OperationId, ["link"] = l.Link };
            if (l.At != null) note["at"] = FactRules.Time(l.At.Value);
            return note;
        });
        o["personActs"] = new JsonArray([.. PersonActs.Select(a => (JsonNode)new JsonObject { ["id"] = a.Id, ["act"] = a.Act, ["subject"] = a.Subject, ["surface"] = a.Surface, ["at"] = FactRules.Time(a.At), ["revision"] = a.Revision })]);
        return o;
    }

    private static JsonObject WrittenWatch(WatchEntry w)
    {
        var o = new JsonObject { ["link"] = w.Link.ToJson(), ["state"] = w.State, ["policy"] = w.Policy, ["why"] = w.Why };
        if (w.By != null) o["by"] = w.By;
        if (w.PersonOnly) o["personOnly"] = "yes";
        if (w.Held != null) o["held"] = w.Held;
        return o;
    }

    private static JsonNode WrittenLease(LeaseEntry l)
    {
        var o = new JsonObject { ["name"] = l.Name, ["holder"] = l.Holder, ["epoch"] = l.Epoch, ["renewals"] = l.Renewals, ["renewedAt"] = FactRules.Time(l.RenewedAt), ["ttlSeconds"] = l.TtlSeconds };
        if (l.Proof != null) o["proof"] = l.Proof;
        return o;
    }

    private static JsonObject WrittenNote(DispatchNote s)
    {
        var o = new JsonObject { ["operation"] = s.OperationId, ["token"] = s.Token, ["answer"] = s.Answer };
        if (s.Abandoned != null) o["abandoned"] = s.Abandoned;
        return o;
    }

    private static JsonNode WrittenCursor(CursorEntry c)
    {
        var o = new JsonObject { ["name"] = c.Name, ["sequence"] = c.Sequence, ["value"] = c.Value };
        if (c.Link != null) o["link"] = c.Link;
        if (c.Lease != null) o["lease"] = c.Lease;
        return o;
    }

    private JsonObject Whole() => new()
    {
        ["schema"] = Schema, ["journal"] = Kind, ["revision"] = Revision, ["epoch"] = Epoch, ["recovered"] = Recovered,
        ["leases"] = Sorted(Leases, l => l.Name, WrittenLease),
        ["watches"] = Sorted(Watches, w => w.Link.Fingerprint, WrittenWatch),
        ["cursors"] = Sorted(Cursors, c => c.Name, WrittenCursor),
        ["repairs"] = Sorted(Repairs, r => r.IntentId, r => r.ToJson()),
        ["actions"] = Sorted(Actions, a => a.OperationId, a => a.ToJson()),
        ["invocations"] = Sorted(Invocations, i => i.Reservation, i => i.ToJson()),
        // In the order they were given: the oldest are the first to go.
        ["receipts"] = new JsonArray([.. Receipts.Select(r => (JsonNode)new JsonObject { ["actor"] = r.Actor, ["requestId"] = r.RequestId, ["body"] = r.Body, ["subject"] = r.Subject, ["revision"] = r.Revision })]),
        ["forgotten"] = Sorted(Forgotten, t => t.Kind + "\n" + t.Id, Written),
        ["seen"] = Sorted(Seen, t => t.Kind + "\n" + t.Id, Written),
        ["starts"] = Sorted(Starts, s => s.IntentId, s => new JsonObject { ["intent"] = s.IntentId, ["lease"] = s.Lease, ["holder"] = s.Holder, ["epoch"] = s.Epoch, ["childSeen"] = s.ChildSeen }),
        ["sent"] = Sorted(Sent, s => s.OperationId, WrittenNote),
        ["unreconciled"] = Unreconciled,
    };

    private static JsonNode Written(Tombstone t)
    {
        var o = new JsonObject { ["kind"] = t.Kind, ["id"] = t.Id, ["digest"] = t.Digest, ["state"] = t.State, ["other"] = t.Other };
        if (t.Run != null) o["run"] = t.Run;
        return o;
    }

    private static Tombstone Tomb(FactObject t) => new(t.Text("kind", 40), t.Text("id", 400), t.Text("digest", 80), t.Text("state", 40), t.TextOrNull("other", 400), t.TextIfAny("run", 400));

    /// <summary>The file's text: what it holds, and a digest of that (<see cref="Canonical.Digest"/>), by which a file that was cut short or changed by hand is known.</summary>
    /// <param name="key">The host's key, with which the digest is sealed (<see cref="SealOf"/>); null for a journal opened without one, which writes none.</param>
    public string ToText(byte[]? key = null)
    {
        var o = Said();
        var digest = Canonical.Digest(Kind, o);
        o["digest"] = digest;
        if (key != null) o["seal"] = SealOf(key, digest);
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>A part of the journal that is a record of its own, as the text that record reads.</summary>
    private static string Raw(FactObject part)
    {
        var o = new JsonObject();
        foreach (var p in part.Rest()) o[p.Name] = JsonNode.Parse(p.Value.GetRawText());
        return o.ToJsonString();
    }

    /// <summary>A record kept inside the journal: one a newer LlamaTree wrote makes the whole journal a newer one, and any other that can't be read makes it one that isn't whole.</summary>
    private static T Part<T>(FactObject at, FactRead<T> read) where T : class =>
        read.Value ?? throw (read.Problem == FactProblem.Newer ? new FactRefused(FactProblem.Newer, read.Why!) : at.NotWhole(read.Why!));

    /// <summary>The journal kept as <paramref name="json"/>, or why it isn't read: <see cref="FactProblem.Newer"/> for one a newer LlamaTree wrote, anything else for one that isn't whole.</summary>
    public static FactRead<JournalState> Read(string? json) => FactObject.Read(json, "The engineering journal", EngineeringJournal.Version, o =>
    {
        if (o.Text("journal") != Kind) throw o.NotWhole("It doesn't say it is an engineering journal.");
        var schema = o.Int("schema", 1, EngineeringJournal.Version);
        var (revision, epoch, recovered) = (o.Long("revision"), o.Long("epoch"), o.TextOrNull("recovered"));
        if (revision > MaxNumber || epoch > MaxNumber) throw o.NotWhole("Its revision or the number of its leases is not one a journal reaches.");
        var leases = o.List("leases", l => new LeaseEntry(l.Text("name", MaxName), l.Text("holder", MaxName), l.Long("epoch", 1), l.Long("renewals"), l.Time("renewedAt"), l.Int("ttlSeconds", 1, EngineeringJournal.MaxKeptLeaseSeconds), l.TextIfAny("proof", 120)));
        var watches = o.List("watches", w =>
        {
            var (state, policy, why) = (w.Text("state"), w.Text("policy"), w.TextOrNull("why"));
            if (!WatchState.All.Contains(state) || !PrPolicy.All.Contains(policy)) throw w.NotWhole("A watch says a state or a policy there isn't.");
            var (by, personOnly, held) = (w.TextIfAny("by", 40), w.TextIfAny("personOnly", 10), w.TextIfAny("held", 40));
            if (by is not (null or ReferenceActor.Person) || personOnly is not (null or "yes") || held != null && !WatchHeld.All.Contains(held)) throw w.NotWhole("A watch says who put it where it stands in a way that isn't known.");
            var link = w.Object("link");
            return new WatchEntry(Part(link, PrLink.Read(Raw(link))), state, policy, why, by, personOnly != null, held);
        });
        var cursors = o.List("cursors", c => new CursorEntry(c.Text("name", MaxName), c.Long("sequence"), c.Text("value", MaxValue), c.TextIfAny("link", 400), c.TextIfAny("lease", MaxName)));
        var repairs = o.List("repairs", r => Part(r, RepairIntent.Read(Raw(r))));
        var actions = o.List("actions", a => Part(a, ActionIntent.Read(Raw(a))));
        var invocations = o.List("invocations", AppInvocation.Read);
        var receipts = o.List("receipts", r => new JournalReceipt(r.Text("actor", MaxName), r.Text("requestId", MaxName), r.Text("body", 80), r.TextOrNull("subject"), r.Long("revision")));
        var (forgotten, seen) = (o.List("forgotten", Tomb), o.List("seen", Tomb));
        var starts = o.List("starts", s => new RepairStart(s.Text("intent", 400), s.Text("lease", MaxName), s.Text("holder", MaxName), s.Long("epoch", 1), s.Bool("childSeen")));
        var sent = o.List("sent", s => new DispatchNote(s.Text("operation", 400), s.Text("token", 80), s.TextOrNull("answer", MaxValue), s.TextIfAny("abandoned", MaxValue)));
        var unreconciled = o.Bool("unreconciled");
        var (goneActions, goneRepairs) = (Marks(o, "goneActions"), Marks(o, "goneRepairs"));
        var cleared = o.ObjectIfAny("cleared") is { } c ? new ClearNote(c.Time("at"), c.Text("kind", 40), c.Int("count", 0), c.Text("why", MaxValue)) : null;
        var clearings = o.IntIfAny("clearings") ?? 0;
        if (goneActions.Count > MaxGone || goneRepairs.Count > MaxGone) throw o.NotWhole("It remembers more forgotten things than a journal does.");
        var project = o.TextIfAny("project", MaxName);
        long? afreshAt = null;
        if (o.TextIfAny("afreshAt", 20) is { } since)
            afreshAt = long.TryParse(since, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var at) ? at : throw o.NotWhole("\"afreshAt\" is not a revision.");
        var asked = o.Texts("asked", optional: true, max: MarkLength);
        var goneWatches = o.Texts("goneWatches", optional: true, max: 400);
        if (asked.Count > MaxAsked || goneWatches.Count > MaxGoneWatches || asked.Any(m => m.Length != MarkLength)) throw o.NotWhole("It remembers more than a journal does of what the host was asked, or of forgotten watches.");
        var askedAt = o.Texts("askedAt", optional: true, max: 40).Select(t =>
            DateTime.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var said) ? said.ToUniversalTime() : throw o.NotWhole("\"askedAt\" holds something that is not a time.")).ToList();
        if (askedAt.Count != 0 && askedAt.Count != asked.Count) throw o.NotWhole("It does not say when each thing the host was asked was asked.");
        long? watchesLostAt = null;
        if (o.TextIfAny("watchesLostAt", 20) is { } lostAt)
            watchesLostAt = long.TryParse(lostAt, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var lost) ? lost : throw o.NotWhole("\"watchesLostAt\" is not a revision.");
        // In every file of version 2 and in none of version 1.
        IReadOnlyList<T> Since2<T>(string name, Func<FactObject, T> read) => schema >= 2 ? o.List(name, read) : [];
        var leaseProofs = Since2("leaseProofs", p => new LeaseProof(p.Text("name", MaxName), p.Text("proof", 120)));
        DateTime? When(FactObject of, string name) => of.TextIfAny(name, 40) is not { } t ? null
            : DateTime.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var said) ? said.ToUniversalTime() : throw of.NotWhole($"\"{name}\" is not a time.");
        var actionLinks = Since2("actionLinks", l => new ActionLink(l.Text("operation", 400), l.TextOrNull("link", 400), When(l, "at")));
        var unbegun = o.TextIfAny("unbegun", 10) is { } born ? born == "yes" ? true : throw o.NotWhole("\"unbegun\" says something that isn't known.") : false;
        var personHigh = When(o, "personHigh");
        long? personTimeSetAt = null;
        if (o.TextIfAny("personTimeSetAt", 20) is { } setAt)
            personTimeSetAt = long.TryParse(setAt, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var set) ? set : throw o.NotWhole("\"personTimeSetAt\" is not a revision.");
        var personTimeWas = When(o, "personTimeWas");
        var subjects = o.Texts("subjects", optional: true, max: 500 + WatchSubjects.Max * WatchSubjects.MarkLength).Select(text =>
        {
            if (text.Split(' ') is not [var link, var kind, var marks] || link.Length == 0 || !WatchSubjectKind.Kept.Contains(kind) || marks.Length == 0 || marks.Length % WatchSubjects.MarkLength != 0
                || marks.Length > WatchSubjects.Max * WatchSubjects.MarkLength || marks.AsSpan().IndexOfAnyExcept("0123456789abcdef") >= 0)
                throw o.NotWhole("What belongs to a watched pull request is not kept as a link, a kind there is and marks.");
            return new WatchSubjects(link, kind, [.. Enumerable.Range(0, marks.Length / WatchSubjects.MarkLength).Select(i => marks.Substring(i * WatchSubjects.MarkLength, WatchSubjects.MarkLength))]);
        }).ToList();
        if (subjects.Count > WatchSubjectKind.Kept.Count * MaxWatches || FactRules.Twice(subjects, x => x.Link + " " + x.Kind) != null) throw o.NotWhole("It keeps what belongs to a watched pull request twice, or for more watches than a journal has.");
        var personActs = Since2("personActs", a => new PersonAct(a.Text("id", 80), a.Text("act", 80), a.TextOrNull("subject", MaxValue), a.Text("surface", MaxName), a.Time("at"), a.Long("revision")));
        if (leaseProofs.Count > MaxLeaseNames || actionLinks.Count > MaxActions || FactRules.Twice(leaseProofs, p => p.Name) != null || FactRules.Twice(actionLinks, l => l.OperationId) != null || FactRules.Twice(personActs, a => a.Id) != null)
            throw o.NotWhole("It keeps something of leases, actions or the person's acts twice, or more of it than a journal does.");
        var digest = o.Text("digest", 80);
        var seal = o.TextIfAny("seal", 100);
        var state = new JournalState(revision, epoch, leases, watches, cursors, repairs, actions, invocations, receipts, recovered) {
            AskedAt = askedAt, WatchesLostAt = watchesLostAt, Unbegun = unbegun, PersonHigh = personHigh, PersonTimeSetAt = personTimeSetAt, PersonTimeWas = personTimeWas, Subjects = subjects, LeaseProofs = leaseProofs, ActionLinks = actionLinks, PersonActs = personActs, Schema = schema, Digest = digest, Seal = seal,
            Forgotten = forgotten, Seen = seen, Starts = starts, Sent = sent, Unreconciled = unreconciled, GoneActions = goneActions, GoneRepairs = goneRepairs, Cleared = cleared, Clearings = clearings,
            Project = project, AfreshAt = afreshAt, Asked = asked, GoneWatches = goneWatches,
        };
        // What it holds, written again in the one form, must come to the digest kept with it: a file that parses and was cut, joined or edited doesn't.
        var said = state.Said();
        if (Canonical.Digest(Kind, said) != digest) throw new FactRefused(FactProblem.Fingerprint, "The engineering journal doesn't hold what its digest was made of: it was cut short or changed since it was written.");
        var twice = FactRules.Twice(leases, l => l.Name) ?? FactRules.Twice(watches, w => w.Link.Fingerprint) ?? FactRules.Twice(cursors, c => c.Name) ?? FactRules.Twice(repairs, r => r.IntentId)
            ?? FactRules.Twice(actions, a => a.OperationId) ?? FactRules.Twice(invocations, i => i.Reservation) ?? FactRules.Twice(forgotten, t => t.Kind + " " + t.Id)
            ?? FactRules.Twice(seen, t => t.Kind + " " + t.Id) ?? FactRules.Twice(starts, s => s.IntentId) ?? FactRules.Twice(sent, s => s.OperationId);
        if (twice != null) throw o.NotWhole($"{twice} is kept twice.");
        return state;
    });
}

/// <summary>The one thing that may be done next about something left unfinished.</summary>
internal static class JournalNext
{
    /// <summary>Nothing: it is settled.</summary>
    public const string Nothing = "nothing";
    /// <summary>An action that was kept and never noted as sent: note it as sent (<see cref="EngineeringJournal.Dispatching"/>), and only when that was kept, send it.</summary>
    public const string Send = "send";
    /// <summary>An action that was noted as sent, or of which that isn't known: read the host first, and say confirmed (with what was read) or unknown. It is never sent again on what is kept alone, and never said to have failed for not being seen.</summary>
    public const string ReadBack = "readBack";
    /// <summary>
    /// A repair that was reserved, or started with nobody having said its child is there: hold the repairs' lease, ask
    /// <see cref="EngineeringJournal.BeginRepair"/>, and only on its yes look for the run with the id reserved for the
    /// child, make it only if there is none, and say so (<see cref="EngineeringJournal.RepairChildSeen"/>).
    /// </summary>
    public const string FindOrStartChild = "findOrStartChild";
    /// <summary>A driver's go that was reserved: note it as started (<see cref="EngineeringJournal.BeginInvocation"/>), and only when that was kept, start it.</summary>
    public const string Start = "start";
    /// <summary>A driver's go that was noted as started and has no end: it was interrupted. Say so; another go needs a reservation of its own.</summary>
    public const string MarkInterrupted = "markInterrupted";

    public static string Of(ActionIntent action) => action.Status switch
    {
        DispatchStatus.Prepared => Send,
        DispatchStatus.Dispatched or DispatchStatus.Unknown => ReadBack,
        _ => Nothing,
    };
}
