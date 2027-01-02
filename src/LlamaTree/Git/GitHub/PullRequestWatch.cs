using System.Globalization;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

/// <summary>
/// Watches one linked, open pull request for as long as the desktop host is open and asks: nothing here runs by
/// itself. The host calls <see cref="RefreshAsync"/> when <see cref="PrWatchStatus.NextRefreshAt"/> has come, or when
/// the person asks; there is no loop, no timer, no listener and no server.
/// <para>
/// One reading at a time, and only by the window that holds the journal's watcher lease, which is renewed while a
/// reading goes on; a window that does not hold it waits and asks for it again each time a reading is due. A reading
/// belongs to the watch: whoever asked for it can stop waiting, and the reading goes on until it ends or the watch is
/// paused, stopped or closed. Before a reading and after it the link is checked against GitHub; a reading under which
/// the pull request moved is thrown away whole and begun again, a few times. Each reading has a number, and what is
/// shown is replaced only by a reading with a later one. When GitHub can't be reached the wait grows; when it says to
/// stop asking, nothing is asked until then, by anyone, within a longest wait. Access lost pauses the watch; the pull
/// request being over stops it. What was last observed stays shown, said to be stale, with when it was observed.
/// </para>
/// <para>
/// What only the person may do (pause it themselves, unlink, set going again what they or a recovery paused, raise
/// what may be done, link it again) takes a <see cref="PrPersonAct"/>, which carries what the window's own controls made
/// when the person acted (a <see cref="JournalPerson"/>); the watch makes none itself, so nothing here can be the person.
/// It is written to the journal as the person's, whichever window holds the lease; when the journal does not keep it, <see cref="PrWatchStatus.NotKept"/> says so. The journal's
/// policy is the authority: <see cref="PullRequestWatchOptions.Policy"/> only lowers it.
/// </para>
/// <para>
/// The person needs no lease for any of that, so the window that reads is told by the journal: every renewal of the
/// lease in a reading and every cursor a reading keeps is written for this watch, and is refused once the person paused,
/// stopped or forgot it (or a recovery holds it). The reading then ends, nothing of it is shown or kept, the watch stands as
/// the journal says, and the lease stays this window's. A journal that could not be read or changed just now is asked
/// again when a reading is next due and pauses nothing (<see cref="PrWatchReason.JournalBusy"/>); one there is none of
/// now pauses the watch for that (<see cref="PrWatchReason.JournalUnavailable"/>).
/// </para>
/// <para>
/// A watch that was never kept is first kept in the journal by <see cref="Start()"/> and by nothing else. One the journal says the
/// person forgot (unlinked, then forgotten), or that it kept while this window watched and has nothing of any more, stops as
/// <see cref="PrWatchReason.Forgotten"/>, also when it is started: it reads nothing more, shows nothing, and writes nothing. Only the
/// person linking the pull request again (<see cref="Start(PrPersonAct)"/>) keeps it anew. The life's budget of requests is looked at before every request, a reading that
/// runs into it is given up, and a reading is made as one reader: who the credential store gives when it begins, or nobody
/// (<see cref="PrWatchReason.NoCredential"/>) while a pull request that was read with a credential has none.
/// </para>
/// <para><see cref="Changed"/> is raised on whichever thread the change happened on (a reading runs on the thread pool); a listener that throws is passed over.</para>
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

    private readonly object gate = new();
    private readonly long began = (time ?? TimeProvider.System).GetTimestamp();
    private PrWatchStatus status = PrWatchStatus.NotStarted;
    private TaskCompletionSource<PrWatchStatus>? underWay;
    private CancellationTokenSource? reading;
    private int life;                       // changes whenever a reading under way is no longer wanted
    private long issued, spent;
    private long basis;                     // what the journal counted of this watch's requests when this window last read or wrote that: spent - basis is asked and not yet written
    private int refusals;                   // refusals in a row that didn't say why
    // When a reading is next due and before when nobody asks (GitHub said so), on the clock that only goes forward.
    private TimeSpan due, notBefore;
    private DateTimeOffset limitedUntil;    // the same wait as the journal keeps it, with whose limit it is
    private string? limitedFor, principal;
    private (DateTimeOffset Until, string? For)? keptLimit;   // a wait taken up from the journal, not yet known to be this credential's
    private bool owned, lostLease, fenced, started;
    private bool ended;                     // the person unlinked or forgot the watch, in any window: this watch writes no cursor again
    private TimeSpan lookAgain;             // when a watch paused for another secret next asks the journal by itself
    private string? journalPolicy, keptAs;
    private string? readAs;                 // who it was last read as, when that was with a credential: from then on nothing is asked without one
    private TimeSpan renewed;
    private int absences;                   // answers in a row that there is no such pull request
    private TimeSpan absentSince, failedUntil, lastBegan;
    private bool begun;

    /// <summary>The life's budget is spent: thrown where a request was about to be sent, so that it is not, and the reading under way is given up.</summary>
    private sealed class SpentException() : Exception("This watch has asked GitHub as often as one watch may.");

    /// <summary>Where the watch stands.</summary>
    public PrWatchStatus Status
    {
        get { lock (gate) return status; }
    }

    /// <summary>How many requests the watch has made in its life, over restarts, as it counts them.</summary>
    public long Requests => Interlocked.Read(ref spent);

    /// <summary>
    /// What became, in the journal, of the ids of the last reading that was shown: the review threads, the comments (review comments
    /// and the conversation's; a review's own id is not one a reply or a go names, and is not given) and the workflow runs it read,
    /// which leave to reply, resolve or run again is asked against. Null until a reading was shown under the lease.
    /// </summary>
    /// <remarks>
    /// After each reading that is shown, once per kind, under the watcher's lease, the set replacing the kind's earlier one. A kind
    /// whose source the reading did not read whole is not replaced (<see cref="PrWatchSubjects.NotReplaced"/>): a cut list has not all
    /// the ids, and what an earlier whole reading had is still on the pull request for all that is known. At most
    /// <see cref="WatchSubjects.Max"/> of a kind are given: of threads the unresolved before the resolved and then the newest; of
    /// runs the newest by their number (all the runs GitHub listed for the head are given, also those whose goes were not read);
    /// of comments the newest of the review comments and of the conversation, each its share where both have more. What is left
    /// out is counted in <see cref="PrWatchSubjects.LeftOut"/>, said in words (<see cref="PrWatchSubjects.Why"/>) and has no leave
    /// until a reading has it among those. Before the reading is shown: where the journal answers that the person paused, stopped
    /// or forgot the watch, or can't be gone by, the reading ends there and is not shown.
    /// </remarks>
    public PrWatchSubjects? Handed => Status.Handed;

    /// <summary>
    /// Which of the journal's sets a kind of the watch's goes into (<see cref="WatchSubjectKind"/>); null where the journal has none.
    /// Two kinds with one set share it, each its part. This is the one place that changes when the journal splits or adds a kind.
    /// </summary>
    internal static string? JournalKind(string kind) => kind switch
    {
        PrSubjectKind.Thread => WatchSubjectKind.Thread,
        PrSubjectKind.ReviewComment => WatchSubjectKind.ReviewComment,
        PrSubjectKind.ConversationComment => WatchSubjectKind.ConversationComment,
        PrSubjectKind.Run => WatchSubjectKind.Run,
        PrSubjectKind.PullRequest => WatchSubjectKind.PullRequest,
        _ => null,   // the pull request's own id: the journal has no set for it yet
    };

    /// <summary>Told every time <see cref="Status"/> changes, also in the middle of a reading. A listener that throws is passed over: it stops nothing.</summary>
    public event Action<PrWatchStatus>? Changed;

    private DateTimeOffset Now => Time.GetUtcNow();

    /// <summary>How long the watch has been there, by a clock that is not set back or forward.</summary>
    private TimeSpan Mono => Time.GetElapsedTime(began);

    private PrWatchStatus Set(Func<PrWatchStatus, PrWatchStatus> change)
    {
        PrWatchStatus now;
        lock (gate)
        {
            now = change(status);
            var policy = started ? Lowest() : null;
            if (now.Policy != policy) now = now with { Policy = policy };
            if (ReferenceEquals(now, status) || now == status) return status;
            status = now;
        }
        // One by one, outside the lock, each on its own: a listener that throws stops neither the others nor what the watch does next.
        foreach (var told in Changed?.GetInvocationList() ?? [])
        {
            try { ((Action<PrWatchStatus>)told)(now); }
            catch (Exception) { }
        }
        return now;
    }

    private static string Shown(PrWatchStatus s) => s.Snapshot == null ? PrFreshness.None : PrFreshness.Stale;

    /// <summary>When that is on the wall, for showing; and from then a reading is due.</summary>
    private DateTimeOffset DueIn(TimeSpan wait)
    {
        lock (gate) due = Mono + wait;
        return Now + wait;
    }

    // ---------------------------------------------------------------- words of LlamaTree's own

    private static string Sentence(string reason) => reason switch
    {
        PrWatchReason.ByPerson => "Paused by the person.",
        PrWatchReason.AccessLost => "GitHub no longer lets the pull request be read.",
        PrWatchReason.CredentialRejected => "GitHub turned down what LlamaTree signs in with. Sign in to GitHub again.",
        PrWatchReason.IdentityChanged => "The link no longer names this pull request, by GitHub's ids. Link the pull request again.",
        PrWatchReason.LocalChanged => "The checkout no longer says which repository it is of.",
        PrWatchReason.NotOwner => "Another window of LlamaTree is reading this project's pull requests. This one waits, and reads once that one stops.",
        PrWatchReason.Journal => "The journal can't be read or written, so nothing is watched under it.",
        PrWatchReason.JournalUnavailable => "Which journal is this repository's can't be told now (its folder or its Git files can't be read), so there is none to watch under.",
        PrWatchReason.JournalBusy => "The journal could not be read or changed just now: another window or process is at it. It is asked again when a reading is next due.",
        PrWatchReason.Held => "Held back when the journal was recovered. Only the person sets it going again.",
        PrWatchReason.FirstKeep => "Pull requests are not watched on this project yet: its journal is new, and nothing is read until the person says so. Resuming this watch starts it, with one click.",
        PrWatchReason.OtherSecret => "Another installation of LlamaTree reads this project's pull requests, so nothing is read here; the journal is sound. To read here, the person takes the reading over in the project's settings, and this window then goes on by itself.",
        PrWatchReason.WatchesLost => "The journal was lost, and how this pull request's watch had been left is not known: paused, stopped or unlinked. It is held and nothing is read for it until the person sets it going.",
        PrWatchReason.WaitTooLong => "GitHub said not to ask again for longer than a watch waits. It is set going again by the person.",
        PrWatchReason.Renamed => "GitHub says the repository is somewhere else now: it was renamed or moved. Point the checkout's remote at where it is now, then link the pull request again.",
        PrWatchReason.Forgotten => "The journal keeps nothing of this watch any more: the pull request was unlinked and forgotten. It is watched again only when it is linked again.",
        PrWatchReason.Missing => "GitHub answered that there is no such pull request. One such answer is not believed: it is asked again later.",
        PrWatchReason.NoCredential => "No credential for GitHub can be had now, and this pull request was read with one, so nothing is asked without it. Sign in to GitHub again if this goes on.",
        PrWatchReason.Closed => "The pull request was closed.",
        PrWatchReason.Merged => "The pull request was merged.",
        PrWatchReason.Deleted => "GitHub has no such pull request any more: it answered so several times, some time apart.",
        PrWatchReason.Unlinked => "The pull request was unlinked.",
        PrWatchReason.Revoked => "Leave to read the pull request was taken back.",
        PrWatchReason.BudgetExhausted => "This watch has asked GitHub as often as one watch may.",
        PrWatchReason.Shutdown => "LlamaTree was closed.",
        PrWatchReason.Off => "Watching is turned off for this pull request.",
        PrWatchReason.Offline => "GitHub could not be reached. What is shown is what was last read.",
        PrWatchReason.RateLimited => "GitHub was asked too often. Nothing is asked again until it said.",
        PrWatchReason.Moving => "The pull request kept changing while it was read. What is shown is what was last read whole.",
        PrWatchReason.Late => "A later reading was kept before this one ended, so this one is not shown. What is shown is older.",
        PrWatchReason.Refused => "GitHub refused and didn't say why: the pull request may no longer be readable, or GitHub was asked too fast. It is asked again later.",
        _ => "GitHub's answer could not be relied on. What is shown is what was last read.",
    };

    /// <summary>A watch still held from before the person said that pull requests are watched on this project: the journal is not new any more.</summary>
    private const string HeldFromBefore = "This pull request was first seen before the person said that pull requests are watched on this project, and is held from then. Resuming this watch starts it, with one click.";

    private string? HeldWhy(WatchEntry kept, JournalState state) => HeldAs(kept) == PrWatchReason.FirstKeep && !state.Unbegun ? HeldFromBefore : null;

    private const string NothingYet = "Nothing has been read since this window began watching: there is no observation to show yet.";
    private const string NotKeptWords = " This holds for this window only: the journal did not keep it, so another window of LlamaTree may go on as before.";

    /// <summary>What the journal keeps as why: the code, the sentence, and when.</summary>
    private string Kept(string reason) => KeptWhy(reason, Now);

    /// <summary>What the journal is given as why, for <paramref name="reason"/> at <paramref name="now"/>: one line, well within what the journal takes (<see cref="JournalState.MaxWhy"/>).</summary>
    internal static string KeptWhy(string reason, DateTimeOffset now) => $"{reason}: {Sentence(reason)} ({now.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}Z)";

    private static (string? Code, DateTimeOffset? At) Parse(string? why)
    {
        if (why == null) return (null, null);
        var colon = why.IndexOf(':');
        var code = colon > 0 ? why[..colon] : null;
        DateTimeOffset? at = why.Length >= 22 && why[^1] == ')' && why[^2] == 'Z'
            && DateTime.TryParseExact(why[^21..^2], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? new DateTimeOffset(t, TimeSpan.Zero) : null;
        return (code, at);
    }

    // ---------------------------------------------------------------- the journal

    private static int Rank(string? policy) => policy == null ? -1 : PrPolicy.All.ToList().IndexOf(policy);

    /// <summary>What a watch the journal has nothing of yet is first kept with: what this window allows, and no more than leave to observe (more is the person's to give, and the journal refuses it from anyone else).</summary>
    private string First() => Rank(Options.Policy) > Rank(PrPolicy.Observe) ? PrPolicy.Observe : Options.Policy;

    /// <summary>What may be done: what the journal keeps, lowered to what this window allows. Never more than either.</summary>
    private string Lowest()
    {
        // Without a journal there is nowhere the person's leave to do more is kept: no more than to observe, like a watch not kept yet.
        var kept = journalPolicy ?? First();
        return Rank(kept) < 0 || Rank(Options.Policy) < 0 ? PrPolicy.Off : Rank(kept) <= Rank(Options.Policy) ? kept : Options.Policy;
    }

    /// <summary>
    /// Keeps in the journal whether the link is read, under the policy the journal has (never this window's own in its
    /// place). The person's act is written as the person's and needs no lease; the host's needs the lease, but anyone
    /// may stop. Null when kept, or when the watch was made with no journal to keep it in; else the journal's code
    /// (<see cref="JournalCode.Busy"/> when it could not be changed just now, <see cref="JournalCode.PausedByPerson"/>,
    /// <see cref="JournalCode.StoppedByPerson"/> or <see cref="JournalCode.PersonOnly"/> when it is the person's to do).
    /// </summary>
    private string? Keep(string state, string? reason, PrPersonAct? by = null, string? policy = null, long? expected = null)
    {
        if (Owner == null) return null;
        JournalWrite how;
        if (by != null) how = JournalWrite.ByPerson(by.By, expected: expected);
        else if (Owner.Lease is { } lease) how = new(Actor: ReferenceActor.Host, Under: lease);
        else if (state == WatchState.Stopped) how = new(Actor: ReferenceActor.Host);
        else return JournalCode.LeaseLost;
        try
        {
            // The person pauses a kept watch, or sets it going, and nothing else of it: what it may do stays as the journal keeps it.
            // Linking again is a whole keep, written with the policy the act was made for.
            var answer = by?.Ask.Act == JournalActs.SetState
                ? Owner.Journal.SetWatchState(Link.Fingerprint, state, state == WatchState.Watching ? null : Kept(reason!), by.By, expected, of: state == WatchState.Paused ? Link : null)   // a pause of a watch never kept is kept, as paused
                : Owner.Journal.Watch(Link, state, policy ?? by?.Ask.Policy ?? journalPolicy ?? First(), state == WatchState.Watching ? null : Kept(reason!), how);
            // What the person forgot is kept anew by the person alone: the journal says so to anyone else.
            return answer.Ok ? null : answer.Code == JournalCode.ForgottenByPerson ? Gone : answer.Code ?? JournalCode.Unknown;
        }
        catch (JournalUnavailableException) { return JournalCode.Unavailable; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return JournalCode.NotSaved; }
    }

    /// <summary>What <see cref="Keep"/> answers when the journal says the person forgot the watch: nothing was written.</summary>
    private const string Gone = PrWatchReason.Forgotten;

    /// <summary>
    /// The journal keeps nothing of this watch any more and says the person forgot it (<see cref="JournalState.WatchForgotten"/>; only
    /// the person does that). It stops here for good, what was kept of its pages is removed, and nothing that was read is shown: there
    /// is no watch for it to be of. A watch the journal has no entry for and does not say was forgotten is not kept, and is first kept
    /// where it is next read for; after a journal that was lost, the journal keeps that as held, for the person to set going
    /// (<see cref="PrWatchReason.WatchesLost"/>).
    /// </summary>
    private PrWatchStatus Forgotten()
    {
        GiveUp();
        Forget();
        return Set(s => s with
        {
            State = PrWatchState.Stopped, Reason = PrWatchReason.Forgotten, Why = Sentence(PrWatchReason.Forgotten), Freshness = PrFreshness.None, Refreshing = false, Snapshot = null, Observation = null, ObservedAt = null,
            Sequence = 0, NextRefreshAt = null, StoppedAt = Now, NotKept = null,
        });
    }

    /// <summary>The reason a watch the journal keeps held is shown with.</summary>
    /// <remarks>
    /// By what the journal says of the hold (<see cref="WatchEntry.Held"/>). An entry written before the journal said it is told as it
    /// was then: held for a lost journal when it is marked the person's alone while held.
    /// </remarks>
    internal static string HeldAs(WatchEntry kept) => (kept.Held ?? (kept.PersonOnly ? WatchHeld.LostJournal : WatchHeld.Recovered)) switch
    {
        WatchHeld.LostJournal => PrWatchReason.WatchesLost,
        WatchHeld.FirstKeep => PrWatchReason.FirstKeep,
        _ => PrWatchReason.Held,
    };

    /// <summary>
    /// The journal answered a first keep with "the person's alone": it kept the watch, held, and says why (after a loss, or in a
    /// journal that began from nothing). Where the person asked for exactly this, to set the watch going, their act is written now
    /// that there is a watch for it to be of, and the watch goes on (null).
    /// </summary>
    private PrWatchStatus? HeldFirst(PrPersonAct? by)
    {
        var reason = PrWatchReason.WatchesLost;
        try
        {
            if (Owner!.Journal.Read() is { Problem: null } view && view.State.Watch(Link.Fingerprint) is { State: WatchState.Held } now)
            {
                if (by?.Ask.Act == JournalActs.SetState && Keep(WatchState.Watching, null, by) == null) return null;
                return Halt(PrWatchState.Paused, HeldAs(now), why: HeldWhy(now, view.State));
            }
        }
        catch (JournalUnavailableException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Halt(PrWatchState.Paused, reason);
    }

    /// <summary>
    /// Gives the journal the ids of a reading that is about to be shown (<see cref="Handed"/>). Beside what became of them, the
    /// journal's code where it ended the reading: the person paused, stopped or forgot the watch, a recovery holds it, the journal
    /// keeps no such watch or can't be gone by, or the lease is another window's. Then nothing more is given and the reading is not shown.
    /// </summary>
    private (PrWatchSubjects? Handed, string? Ended) Hand(PrObservation? read)
    {
        if (Owner?.Lease is not { } lease || read?.Subjects is not { } s) return (null, null);
        // Each kind with its ids, the most wanted first, and whether they are all there are.
        var resolved = read.Threads.Where(t => t.Resolved == true).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        (string Kind, List<string> Ids, bool Whole, string Capped)[] sets =
        [
            // Unresolved threads before resolved ones (what is still to be answered is never the one left out), each the newest first.
            (PrSubjectKind.Thread, [.. Enumerable.Reverse(s.Threads).OrderBy(id => resolved.Contains(id) ? 1 : 0)], !s.NotWhole.Contains(PrSource.Threads), "threads"),
            (PrSubjectKind.ReviewComment, [.. Enumerable.Reverse(s.ReviewComments)], !s.NotWhole.Contains(PrSource.ReviewComments), "reviewComments"),
            (PrSubjectKind.ConversationComment, [.. Enumerable.Reverse(s.Conversation)], !s.NotWhole.Contains(PrSource.Conversation), "conversation"),
            // By the run's own number, which the host counts up: never by where its list had the run.
            (PrSubjectKind.Run, [.. s.Runs.OrderByDescending(GitHubSubjects.Number)], !s.NotWhole.Contains(PrSource.Actions), "runs"),
            (PrSubjectKind.PullRequest, s.PullRequest is { } node ? [node] : [], s.PullRequest != null, ""),
        ];
        List<string> kept = [], not = [], none = [];
        List<PrSubjectsLeftOut> left = [];
        string? refused = null, ended = null;
        foreach (var set in sets.GroupBy(x => JournalKind(x.Kind)))
        {
            if (set.Key is not { } kind) { none.AddRange(set.Select(x => x.Kind)); continue; }
            var parts = set.OrderBy(x => x.Ids.Count).ToList();
            if (parts.Any(x => !x.Whole)) { not.Add(kind); continue; }
            // As many as the journal takes of a kind; where two kinds share a set, each its share, and what one doesn't need is the other's.
            var (room, ids) = (WatchSubjects.Max, new List<string>());
            for (var i = 0; i < parts.Count; i++)
            {
                var take = Math.Min(parts[i].Ids.Count, room / (parts.Count - i));
                ids.AddRange(parts[i].Ids.Take(take));
                room -= take;
            }
            ids = [.. ids.Distinct(StringComparer.Ordinal)];
            var all = parts.SelectMany(x => x.Ids).Distinct(StringComparer.Ordinal).Count();
            string? code;
            try { code = Owner.Journal.SetSubjects(lease, Link.Fingerprint, kind, ids) is { Ok: false } no ? no.Code ?? JournalCode.Unknown : null; }
            catch (JournalUnavailableException) { code = JournalCode.Unavailable; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { code = JournalCode.NotSaved; }
            if (code != null)
            {
                refused ??= code;
                not.Add(kind);
                if (Fence(code) || Broken(code) || code is JournalCode.Unknown or JournalCode.LeaseLost) { ended = code; break; }
                continue;
            }
            kept.Add(kind);
            // Where the reading itself kept only its newest of a kind, how many more there were is not known: at least one.
            var more = all - ids.Count + (parts.Any(x => s.Capped.Contains(x.Capped)) ? 1 : 0);
            if (more > 0) left.Add(new(kind, more));
        }
        return (new(kept, not, left, refused) { NoPlace = none }, ended);
    }

    private static bool Fence(string? code) => code is JournalCode.PausedByPerson or JournalCode.StoppedByPerson or JournalCode.ForgottenByPerson or JournalCode.PersonOnly;

    private string CounterName => EngineeringJournal.CounterName(Link.Fingerprint);

    /// <summary>Takes up how much this watch has asked in its life, how long GitHub said to wait and who it was last read as, as the journal keeps them: numbers, and names for a credential that say nothing of it.</summary>
    private void TakeUp(JournalState state)
    {
        if (state.Cursor(CounterName) is not { } kept) return;
        keptAs = kept.Value;
        var parts = kept.Value.Split(' ');
        // "v2" says beside the rest who the pull request was last read as, when that was with a credential.
        if (parts is ["v2", _, _, _, var reader])
        {
            if (reader.StartsWith("credential-", StringComparison.Ordinal)) lock (gate) readAs = reader;
            parts = ["v1", .. parts[1..4]];
        }
        if (parts is not ["v1", var asked, var until, var whose] || !long.TryParse(asked, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || !long.TryParse(until, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return;
        lock (gate)
        {
            var now = Now;
            // Never longer than a watch waits, whatever is written there.
            if (seconds > now.ToUnixTimeSeconds() && seconds < 253402300800)
            {
                var at = DateTimeOffset.FromUnixTimeSeconds(seconds);
                keptLimit = (at - now > Options.MaxLimitWait ? now + Options.MaxLimitWait : at, whose == "-" ? null : whose);
            }
        }
    }

    /// <summary>How many requests the journal counts for this watch; none when it keeps no count.</summary>
    private long Counted(JournalState state) =>
        state.Cursor(CounterName) is { } kept ? EngineeringJournal.CountOf(kept.Value) ?? 0 : 0;

    /// <summary>
    /// Takes up what the journal counts now: that, and beside it what this window asked and has not written yet (never the larger of
    /// the two). So a window that lost the lease in the middle of a reading and has it again adds what it asked to what whoever read
    /// meanwhile wrote, and nothing either of them asked is given back.
    /// </summary>
    private void Merge(JournalState state)
    {
        var count = Counted(state);
        lock (gate)
        {
            // Never down: a count the journal no longer has (its cursor was removed, or set back) takes nothing off what this window knows was asked.
            if (count <= basis) return;
            Interlocked.Add(ref spent, count - basis);
            basis = count;
        }
    }

    /// <summary>
    /// Keeps them, when they changed and this window holds the lease: written under it and for the watch, which is the one way the
    /// journal keeps a watched link's cursor. While the person has the watch paused (or a recovery holds it), and while another window
    /// has the lease, nothing is written, so what was asked meanwhile stays counted in this window; it is written with the first write
    /// the journal takes after that: when the watch is set going again (<see cref="Going"/>), when a reading begins under the lease
    /// that was taken again, when a reading ends, and before a pause made in this window (<see cref="Pause"/>). What is written is what
    /// the journal counts now and this window's own unwritten part beside it (<see cref="Merge"/>).
    /// <para>
    /// What can still be given back to a watch: what a window asked and had not written when it was closed or died while the person's
    /// pause stood or another window had the lease. That is at most what one reading sends, the one that was cut short.
    /// </para>
    /// </summary>
    /// <param name="unwritten">Only when requests were asked that the journal does not count yet: nothing is written to say a wait or a reader alone.</param>
    private void Persist(bool unwritten = false)
    {
        try
        {
            if (Owner?.Lease is not { } lease || ended) return;
            // Unlinked or forgotten, the person's ending took the count with the rest: nothing of the pull request is named again. (The journal would take a count for a stopped watch.)
            if (Status is { State: PrWatchState.Stopped, Reason: PrWatchReason.Unlinked or PrWatchReason.Forgotten }) return;
            bool nothing;
            lock (gate) nothing = Interlocked.Read(ref spent) == basis;
            // A watch that reads has a count in the journal from before its first request, be it of nothing: through a pause the journal
            // takes a count only where one is kept already, and what a first reading asked before the person paused it is to be counted.
            if (unwritten && nothing && keptAs != null || Now().Value == keptAs) return;
            // A count the journal has higher than what is written here (another window wrote meanwhile) is answered "late": read again,
            // what it counts taken up beside this window's own, and written again. Twice at most; then at the next write.
            for (var tries = 0; tries < 2 && !ended; tries++)
                if (!Write(lease)) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }

        (string Value, long Count) Now()
        {
            lock (gate)
            {
                var count = Interlocked.Read(ref spent);
                return ($"v2 {count.ToString(CultureInfo.InvariantCulture)} {(limitedUntil > this.Now ? limitedUntil.ToUnixTimeSeconds() : 0).ToString(CultureInfo.InvariantCulture)} {limitedFor ?? "-"} {readAs ?? "-"}", count);
            }
        }

        // Whether to read and write again.
        bool Write(JournalLease lease)
        {
            if (Owner!.Journal.Read() is not { Problem: null } view) return false;
            // The journal is asked first, whatever this window shows: where the person unlinked or forgot the watch in any window, no
            // cursor of it is written again by this watch, now or later (a watch linked again is a new one).
            if (view.State.Watch(Link.Fingerprint) is var entry && (entry is { State: WatchState.Stopped, By: ReferenceActor.Person } || entry == null && view.State.WatchForgotten(Link.Fingerprint)))
            {
                ended = true;
                return false;
            }
            Merge(view.State);
            var (value, counted) = Now();
            var number = (view.State.Cursor(CounterName)?.Sequence ?? 0) + 1;
            // A count of what was sent, not a reading: the journal takes it also while the person has the watch paused or stopped, or it is held.
            var answer = Owner.Journal.Cursor(CounterName, number, value, new JournalWrite(Under: lease, Watch: Link.Fingerprint), count: true);
            if (answer.Code is JournalCode.StoppedByPerson or JournalCode.ForgottenByPerson) ended = true;   // the journal's no to that is final
            if (!answer.Ok) return answer.Code == JournalCode.Late;
            keptAs = value;
            lock (gate) basis = counted;
            return false;
        }
    }

    /// <summary>
    /// Forgets what was kept of the pull request's pages and of its counting. Their cursors go from the journal with the person's own
    /// ending of the watch, in that one change (<see cref="EngineeringJournal.EndWatch"/>). The count is removed by nothing else: the
    /// journal lets no lease's holder remove a kept watch's count, so that it never begins from nothing while the watch is kept.
    /// </summary>
    private void Forget()
    {
        try
        {
            Reads.Store.Forget(Link.Fingerprint);
            keptAs = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    private void GiveUp()
    {
        CancellationTokenSource? under;
        lock (gate)
        {
            life++;
            under = reading;
        }
        // Outside the lock: what was waiting on it runs here.
        try { under?.Cancel(); }
        catch (Exception ex) when (ex is ObjectDisposedException or AggregateException) { }
    }

    private PrWatchStatus Halt(string state, string reason, DateTimeOffset? at = null, string? notKept = null, string? why = null) =>
        Set(s => s with
        {
            State = state, Reason = reason, Why = (string.IsNullOrWhiteSpace(why) ? Sentence(reason) : why) + (notKept == null ? "" : NotKeptWords), Handed = state == PrWatchState.Stopped ? null : s.Handed, Freshness = Shown(s), Refreshing = false, NextRefreshAt = null, StoppedAt = at ?? Now, NotKept = notKept,
        });

    /// <summary>Another window reads: this one waits, and asks for the lease again when a reading is next due.</summary>
    private PrWatchStatus Waiting(string? notKept = null)
    {
        lock (gate) owned = false;
        return Set(s => s with
        {
            State = PrWatchState.Watching, Reason = PrWatchReason.NotOwner, Why = Sentence(PrWatchReason.NotOwner) + (notKept == null ? "" : NotKeptWords), Freshness = Shown(s), Refreshing = false,
            NextRefreshAt = DueIn(Options.Interval), StoppedAt = null, NotKept = notKept,
        });
    }

    /// <summary>
    /// The journal could not be read or changed just now. Nothing is known from that, so nothing is decided on it: a watch that is
    /// paused or stopped stays exactly so, and one that is watching goes on watching, reads nothing, and asks again when a reading is next due.
    /// </summary>
    private PrWatchStatus Later()
    {
        var now = Status;
        if (now.State is PrWatchState.Paused or PrWatchState.Stopped) return now;
        return Set(s => s with
        {
            State = PrWatchState.Watching, Reason = PrWatchReason.JournalBusy, Why = Sentence(PrWatchReason.JournalBusy), Freshness = Shown(s), Refreshing = false,
            NextRefreshAt = DueIn(Options.Interval), StoppedAt = null,
        });
    }

    /// <summary>There is no journal to go by: paused for that, unless the watch stands paused by something only the person ends, which stays.</summary>
    private PrWatchStatus NoJournal(string reason)
    {
        var now = Status;
        return now.State == PrWatchState.Paused && now.Reason is { } stands && PrWatchReason.PersonOnly.Contains(stands) ? now : Halt(PrWatchState.Paused, reason);
    }

    /// <summary>
    /// Takes up what the journal keeps of the link, writes what the person did, and takes the lease. Null when the
    /// watch may read; else where it stands. A watch held back is set going only by the person's resume, a stopped
    /// one only by the person linking it again, and a pause of the person's only by the person.
    /// </summary>
    private PrWatchStatus? Own(PrPersonAct? by = null, bool resume = false, bool relink = false)
    {
        if (Owner == null)
        {
            journalPolicy ??= First();
            return Lowest() == PrPolicy.Off ? Halt(PrWatchState.Stopped, PrWatchReason.Off) : null;
        }
        JournalView view;
        try { view = Owner.Journal.Read(); }
        catch (JournalUnavailableException) { return NoJournal(PrWatchReason.JournalUnavailable); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return NoJournal(PrWatchReason.Journal); }
        // Busy is not damaged: nothing is known from this reading, and it is asked again. Anything else can't be watched under.
        if (view.Problem == JournalCode.Busy) return Later();
        if (view.Problem != null) return NoJournal(PrWatchReason.Journal);
        var kept = view.State.Watch(Link.Fingerprint);
        // A watch the journal says the person forgot is gone: only the person linking it again keeps it anew. One it has nothing of and
        // says nothing of is first kept below, which the journal keeps as held where it was lost and does not know how the person left it.
        var forgotten = kept == null && view.State.WatchForgotten(Link.Fingerprint);
        if (forgotten && !(relink && by != null)) return Forgotten();
        var (code, at) = Parse(kept?.Why);
        journalPolicy = kept?.Policy ?? First();
        // Turned off, nothing is read and nothing is set going. A watch that stands paused for something only the person ends, or held,
        // is shown as that all the same: it is what the journal has, and what the person would find in any other window.
        var off = Lowest() == PrPolicy.Off;

        var write = kept == null;
        switch (kept?.State)
        {
            case WatchState.Held:
                // Held by a recovery, or kept held after a loss (which the journal marks as the person's alone from the first).
                if (off || !resume || by == null) return Halt(PrWatchState.Paused, HeldAs(kept), at, why: HeldWhy(kept, view.State));
                write = true;
                break;
            case WatchState.Stopped:
                if (!relink || by == null)
                {
                    if (code == PrWatchReason.Unlinked) Forget();
                    return Halt(PrWatchState.Stopped, code != null && PrWatchReason.Stops.Contains(code) ? code : PrWatchReason.Unlinked, at);
                }
                write = true;
                break;
            case WatchState.Paused when code == PrWatchReason.Shutdown && kept.By != ReferenceActor.Person:
                write = true;   // closed while watching: gone on with
                break;
            case WatchState.Paused:
                var reason = code != null && PrWatchReason.Pauses.Contains(code) && kept.By != ReferenceActor.Person ? code : PrWatchReason.ByPerson;
                if (off && (kept.By == ReferenceActor.Person || kept.PersonOnly || PrWatchReason.PersonOnly.Contains(reason))) return Halt(PrWatchState.Paused, reason, at);
                if (!off && (!resume || by == null && PrWatchReason.PersonOnly.Contains(reason))) return Halt(PrWatchState.Paused, reason, at);
                write = true;
                break;
        }
        if (off) return Halt(PrWatchState.Stopped, PrWatchReason.Off, at);
        // What the person did is kept whoever holds the lease, and before the lease is asked for.
        // Setting a watch going keeps none: one the journal has nothing of is first kept below, under the lease, as for anyone.
        if (write && by != null && (kept != null || by.What == PrActs.Relink))
        {
            // A linking again was made for the policy the journal kept when the control asked (Asks). Kept with another now, the act is of something else: the person acts again.
            if ((by.Ask.Policy != null && by.Ask.Policy != journalPolicy ? JournalCode.StaleRevision : Keep(WatchState.Watching, null, by)) is { } refused) return Halt(PrWatchState.Paused, Status.Reason is { } was && PrWatchReason.Pauses.Contains(was) ? was : PrWatchReason.Journal, Status.StoppedAt, refused);
            write = false;
        }
        if (Owner.Take() is { } not)
            return not switch
            {
                JournalCode.LeaseHeld => Waiting(),
                JournalCode.Busy => Later(),
                JournalCode.Unavailable => NoJournal(PrWatchReason.JournalUnavailable),
                // The lease's name was taken with a secret that is not this window's: nothing is read here until the host shows the right one, or the person resets the name.
                // The journal is read well: said for what it is and for what the person does about it, in words that name no call. Nothing was
                // to be kept, so nothing is "not kept". It is looked at again by itself (Sync, and a refresh when one is due).
                JournalCode.OtherSecret => Halt(PrWatchState.Paused, PrWatchReason.OtherSecret, Status.Reason == PrWatchReason.OtherSecret ? Status.StoppedAt : null),
                _ => Halt(PrWatchState.Paused, PrWatchReason.Journal),
            };
        bool first;
        lock (gate) (first, owned) = (!owned, true);
        if (first) TakeUp(view.State);
        Merge(view.State);
        if (!write) return null;
        return Keep(WatchState.Watching, null) switch
        {
            null => null,
            // The journal lets only the person do this (un-hold, start again, change what may be done): it stays as it is until they do.
            // A watch first kept after the journal was lost is kept held, and that is the answer too: nothing is read for it.
            // A watch first kept in a journal that began from nothing is kept held too, for its own reason.
            JournalCode.PersonOnly => kept == null ? HeldFirst(by) : Halt(PrWatchState.Paused, PrWatchReason.Held),
            // The person paused or stopped it between the reading of the journal above and this.
            JournalCode.PausedByPerson => Halt(PrWatchState.Paused, PrWatchReason.ByPerson),
            JournalCode.StoppedByPerson => Halt(PrWatchState.Stopped, PrWatchReason.Unlinked),
            JournalCode.LeaseLost or JournalCode.LeaseHeld => Waiting(),
            JournalCode.Busy => Later(),
            JournalCode.Unavailable => NoJournal(PrWatchReason.JournalUnavailable),
            Gone => Forgotten(),
            _ => Halt(PrWatchState.Paused, PrWatchReason.Journal),
        };
    }

    private PrWatchStatus Going()
    {
        TimeSpan wait;
        lock (gate)
        {
            refusals = 0;
            started = true;
            failedUntil = TimeSpan.Zero;
            wait = notBefore > Mono ? notBefore - Mono : TimeSpan.Zero;
        }
        // Set going (again): what was asked while nothing could be written is written now, with the first write the journal takes.
        Persist(unwritten: true);
        return Set(s => s with
        {
            State = PrWatchState.Watching, Reason = null, Why = s.Snapshot == null ? NothingYet : null, Freshness = Shown(s), Refreshing = false, NextRefreshAt = DueIn(wait), Failures = 0, StoppedAt = null, NotKept = null,
        });
    }

    // ---------------------------------------------------------------- what the host and the person do

    /// <summary>
    /// Begins watching: takes up what the journal keeps of this link, or keeps that it is watched. A watch that was
    /// stopped stays stopped, one the person paused stays paused, and one a recovery held back stays held.
    /// </summary>
    public PrWatchStatus Start() => Begin(null);

    /// <summary>The same, when the person linked the pull request again: then a watch that was stopped is set going, and one the person forgot is kept anew (with leave to observe). One held back is not: that takes <see cref="Resume(PrPersonAct)"/>.</summary>
    public PrWatchStatus Start(PrPersonAct relink) => Begin(Of(relink, PrActs.Relink));

    /// <summary>
    /// What the window's control makes its <see cref="JournalPerson"/> of, for one act of the person's on this watch
    /// (<paramref name="what"/>, a <see cref="PrActs"/>): the journal's name for the act and its subject. A pause and a resume name the
    /// link and the state alone (<see cref="EngineeringJournal.SetWatchState"/>), so nothing is read for them and what another window
    /// makes of the policy meanwhile wastes no click. Linking again is a whole keep and names the policy the journal keeps now, which
    /// is read here: asked for when the person acts and used at once, since one made for a policy the journal no longer keeps is not
    /// written (<see cref="JournalCode.StaleRevision"/> in <see cref="PrWatchStatus.NotKept"/>).
    /// </summary>
    /// <param name="policy">For <see cref="PrActs.Policy"/>: the policy the person chose.</param>
    public PrAsk Asks(string what, string? policy = null)
    {
        var link = Link.Fingerprint;
        string Kept()
        {
            try
            {
                if (Owner?.Journal.Read() is { Problem: null } view) return view.State.Watch(link)?.Policy ?? First();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return journalPolicy ?? First();
        }
        long? Seen()
        {
            try { return Owner?.Journal.Read() is { Problem: null } view ? view.State.Revision : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
        switch (what)
        {
            case PrActs.Pause or PrActs.Resume:
                return new(what, JournalActs.SetState, JournalActs.StateOf(link, what == PrActs.Pause ? WatchState.Paused : WatchState.Watching), null) { Seen = Seen() };
            case PrActs.Relink:
                var going = Kept();
                return new(what, JournalActs.Watch, JournalActs.WatchTo(link, WatchState.Watching, going), going) { Seen = Seen() };
            case PrActs.Unlink or PrActs.Forget:
                return new(what, JournalActs.EndWatch, JournalActs.Ending(link, what == PrActs.Forget), null) { Seen = Seen() };
            case PrActs.Policy when policy != null && PrPolicy.All.Contains(policy):
                return new(what, JournalActs.WatchPolicy, JournalActs.PolicyOf(link, policy), policy) { Seen = Seen() };
            default:
                throw new ArgumentException("That is not something the person does to a watch.", nameof(what));
        }
    }

    /// <summary><paramref name="by"/>, when it is of one of <paramref name="acts"/>.</summary>
    private static PrPersonAct Of(PrPersonAct by, params string[] acts)
    {
        ArgumentNullException.ThrowIfNull(by);
        return acts.Contains(by.What) ? by : throw new ArgumentException($"What the person did is \"{by.What}\", which is another act than this.", nameof(by));
    }

    private PrWatchStatus Begin(PrPersonAct? relink)
    {
        if (Status.State != PrWatchState.NotStarted) return Status;
        lock (gate) started = true;
        if (Options.Policy == PrPolicy.Off) return Halt(PrWatchState.Stopped, PrWatchReason.Off);
        if (Link.Problem != null || Link.State != PrLinkState.Confirmed) return Halt(PrWatchState.Paused, PrWatchReason.IdentityChanged);
        return Own(relink, relink: relink != null) ?? Going();
    }

    /// <summary>
    /// Takes up what the journal keeps now, without reading GitHub: for when another window changed it (the person
    /// paused, resumed or unlinked there). While a reading is under way nothing is done; its end takes it up.
    /// </summary>
    public PrWatchStatus Sync()
    {
        var now = Status;
        lock (gate) if (underWay != null) return now;
        if (now.State is not (PrWatchState.Watching or PrWatchState.Paused) || now.NotKept != null) return now;
        if (Own() is { } stands) return stands;
        // The journal says it is watched. A pause the journal kept and no longer has is over; one that is only this window's own stays.
        return now.State == PrWatchState.Paused && now.Reason is PrWatchReason.ByPerson or PrWatchReason.Held or PrWatchReason.WatchesLost or PrWatchReason.FirstKeep or PrWatchReason.OtherSecret or PrWatchReason.Journal or PrWatchReason.JournalUnavailable
            || now.Reason is PrWatchReason.NotOwner or PrWatchReason.JournalBusy ? Going() : Status;
    }

    /// <summary>
    /// Reads the pull request now if it is time, or if the person asked (<paramref name="manual"/>). The person's asking
    /// cuts short the usual wait between two readings and nothing else: not a wait GitHub said, not the wait after a
    /// reading that failed (which grows with each in a row), and not the least time between two readings
    /// (<see cref="PullRequestWatchOptions.ManualEvery"/>). One reading at a time: asked again while one is under way, the answer is that one's.
    /// Cancelling <paramref name="ct"/> only stops this caller waiting: the reading is the watch's, and goes on.
    /// Nothing GitHub answers makes this throw.
    /// </summary>
    public Task<PrWatchStatus> RefreshAsync(bool manual = false, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled<PrWatchStatus>(ct);
        // Paused because the lease is held under another secret: once the person took the reading over, the watch goes on by itself.
        // Looked at when a reading would be due (or the person asks), not at every call.
        if (Status is { State: PrWatchState.Paused, Reason: PrWatchReason.OtherSecret })
        {
            bool look;
            lock (gate)
            {
                look = underWay == null && (manual || Mono >= lookAgain);
                if (look) lookAgain = Mono + Options.Interval;
            }
            if (look) Sync();
        }
        Task<PrWatchStatus> task;
        lock (gate)
        {
            if (underWay == null)
            {
                var mono = Mono;
                if (status.State != PrWatchState.Watching || mono < notBefore || mono < failedUntil || (manual ? begun && mono < lastBegan + Options.ManualEvery : mono < due)) return Task.FromResult(status);
                (begun, lastBegan) = (true, mono);
                var mine = underWay = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var source = reading = new CancellationTokenSource();
                var lived = life;
                _ = Task.Run(() => RunAsync(mine, source, lived), CancellationToken.None);
            }
            task = underWay.Task;
        }
        return ct.CanBeCanceled ? task.WaitAsync(ct) : task;
    }

    private async Task RunAsync(TaskCompletionSource<PrWatchStatus> mine, CancellationTokenSource source, int lived)
    {
        PrWatchStatus? ended = null;
        try
        {
            try { ended = await ReadAsync(lived, source.Token); }
            catch (OperationCanceledException)
            {
                bool lost, told;
                lock (gate) (lost, lostLease, told, fenced) = (lostLease, false, fenced, false);
                // The person paused or stopped this watch from another window, a recovery holds it, or the journal can't be gone by any more: the journal says which, and the watch stands as it says.
                // The lease went to another window in the middle: given up at once, and back to waiting for it.
                ended = Over(lived) ? Status : told ? Own() ?? Set(s => s with { Refreshing = false }) : lost ? Waiting() : Set(s => s with { Refreshing = false });
            }
            // The budget ran out where a request was about to be sent: it was not sent, what was read so far is given up, and the watch stops.
            catch (SpentException) { ended = Over(lived) ? Status : Stop(PrWatchReason.BudgetExhausted); }
            // Nothing a reading runs into is meant to come out as anything else. Should something do, the reading failed; the watch goes on.
            catch (Exception) { ended = Over(lived) ? Status : Failed(PrWatchReason.Unread); }
        }
        finally
        {
            lock (gate)
            {
                if (ReferenceEquals(underWay, mine)) underWay = null;
                if (ReferenceEquals(reading, source)) reading = null;
            }
            source.Dispose();
            Persist();
            mine.TrySetResult(ended ?? Status);
        }
    }

    private bool Over(int lived)
    {
        lock (gate) return life != lived;
    }

    /// <summary>Counts a request that is about to be sent against the life's budget. One the budget has nothing left for is not counted and not sent.</summary>
    /// <exception cref="SpentException">The budget is spent.</exception>
    private void Count()
    {
        if (Interlocked.Increment(ref spent) <= Options.MaxRequests) return;
        Interlocked.Decrement(ref spent);
        throw new SpentException();
    }

    /// <summary>
    /// Every request is counted as it is sent, and between two of them the lease is renewed when it is time: for this watch, which is
    /// where a window that reads finds out, at the latest, that the person paused or stopped the watch from another window. Then the
    /// reading ends here and the lease stays. So it does when the journal is found damaged, a newer program's, another project's or
    /// gone (<see cref="Broken"/>): nothing is read under a journal that can't be gone by, and the watch pauses for that. A journal that
    /// was busy, or could not be written just now, says nothing: the next request asks again.
    /// </summary>
    private void Sent(int requests = 1)
    {
        if (requests > 0) Count();
        if (Owner == null) return;
        // Between two renewals the journal is looked at before each request (read, not written): what the person did in another
        // window, or a journal that can't be gone by any more, ends the reading before the next request and not some requests later.
        var refused = Mono - renewed < Options.RenewEvery ? Looked() : Owner.Renew(Link.Fingerprint);
        if (refused == NotAsked) return;
        if (refused == null) renewed = Mono;
        else if (refused == JournalCode.LeaseLost)
        {
            Interlocked.Add(ref spent, -requests);   // what was about to be asked is not asked
            lock (gate) lostLease = true;
            throw new OperationCanceledException("The watcher's lease is another window's now.");
        }
        else if (Fence(refused) || Broken(refused) || refused == JournalCode.Unknown)   // unknown: the journal keeps no such watch any more
        {
            Interlocked.Add(ref spent, -requests);
            lock (gate) fenced = true;
            throw new OperationCanceledException("The person paused or stopped this watch, a recovery holds it, or the journal can't be gone by.");
        }
    }

    private const string NotAsked = "notAsked";

    /// <summary>
    /// The journal as it stands now, in the words a renewal would answer with: <see cref="NotAsked"/> when the watch stands in it as
    /// it did (or the journal was busy, or could not be read just now, which says nothing), else why a reading for it ends. Asked
    /// before each request between two renewals, so it is the journal's own cheap look (<see cref="EngineeringJournal.MayRead"/>):
    /// nothing is written, and the file is read only when it changed.
    /// </summary>
    private string Looked()
    {
        try
        {
            var answer = Owner!.Journal.MayRead(Link.Fingerprint);
            return answer.Ok ? NotAsked : answer.Code switch
            {
                JournalCode.PausedByPerson or JournalCode.StoppedByPerson or JournalCode.ForgottenByPerson or JournalCode.PersonOnly or JournalCode.Unknown => answer.Code,
                // Stopped or paused by LlamaTree itself: not for this reading to go on through, and only the person sets it going.
                JournalCode.NotWatching => JournalCode.PersonOnly,
                var code => Broken(code) ? code! : NotAsked,
            };
        }
        catch (JournalUnavailableException) { return JournalCode.Unavailable; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return NotAsked; }
    }

    /// <summary>Whether the journal answered that it can't be gone by at all: damaged, written by a newer program, another project's, or not to be found now.</summary>
    private static bool Broken(string? code) => code is JournalCode.Damaged or JournalCode.Newer or JournalCode.Sealed or JournalCode.OtherProject or JournalCode.Unavailable;

    /// <summary>
    /// Checks the link against GitHub. What that sends is counted as it is sent, one by one (<see cref="GitHubClient.Told"/>): a check
    /// asks more or fewer questions by what the checkout's remotes are, and stops at the first that can't be answered, or at the one
    /// the life's budget has nothing left for (<see cref="SpentException"/>).
    /// </summary>
    private async Task<PrResolution> CheckAsync(CancellationToken ct)
    {
        GitHubClient.Told = Count;
        try { return await Identity.ValidateAsync(Link, ct); }
        finally { GitHubClient.Told = null; }
    }

    private async Task<PrWatchStatus> ReadAsync(int lived, CancellationToken ct)
    {
        if (Interlocked.Read(ref spent) >= Options.MaxRequests) return Stop(PrWatchReason.BudgetExhausted);
        if (Own() is { } not) return not;
        renewed = Mono;
        // Under the lease (taken again, it may be): what this window asked and could not write is written before anything more is asked.
        Persist(unwritten: true);
        if (Interlocked.Read(ref spent) >= Options.MaxRequests) return Stop(PrWatchReason.BudgetExhausted);   // counted before this window began, too

        // Who reads, found out from the credential store alone. Nobody, while what was read with a credential has none: then nothing is asked.
        var who = await Reads.Client.WhoAsync(Link.Host, ct);
        if (Over(lived)) return Status;
        if (NoReader(who)) return Failed(PrWatchReason.NoCredential);

        // A wait the journal kept from before a restart holds while the credential is still the one GitHub said it to.
        (DateTimeOffset Until, string? For)? waited;
        lock (gate) (waited, keptLimit) = (keptLimit, null);
        if (waited is { } w && w.Until > Now)
        {
            if (w.For == null || w.For == who)
            {
                lock (gate) principal = w.For;
                return Hold(w.Until - Now, counted: false, fresh: false);
            }
        }
        Set(s => s with { Refreshing = true });

        for (var go = 1; go <= Math.Max(1, Options.MaxMoves); go++)
        {
            if (go > 1)
            {
                who = await Reads.Client.WhoAsync(Link.Host, ct);
                if (Over(lived)) return Status;
                if (NoReader(who)) return Failed(PrWatchReason.NoCredential);
            }
            // Everything this go sends is asked as that one reader, or is not sent (it goes with the flow of this call, and ends with it).
            GitHubClient.Only = who;
            var before = await CheckAsync(ct);
            Sent(0);
            if (Over(lived)) return Status;
            if (before.Binding is not { } bound || before.Outcome != PrOutcome.Found) return Settle(before);
            lock (gate) absences = 0;

            // What the store keeps is read outside the lock: it reads files.
            var keptNumber = Reads.Store.Load(Link.Fingerprint).Sequence;
            long sequence;
            lock (gate) sequence = issued = Math.Max(Math.Max(issued, status.Sequence), keptNumber) + 1;
            var read = await Reads.ReadAsync(new PrReadRequest(Link, bound.Address, sequence, bound.Head, bound.Base, Options.Project), ct, () => Sent());
            if (Over(lived)) return Status;
            if (read.Principal != null)
                lock (gate)
                {
                    principal = read.Principal;
                    if (read.Principal != GitHubClient.Anonymous) readAs = read.Principal;
                }

            switch (read.Outcome)
            {
                case PrReadOutcome.Read:
                    var after = await CheckAsync(ct);
                    Sent(0);
                    if (Over(lived)) return Status;
                    if (after.Binding is not { } still || after.Outcome != PrOutcome.Found) return Settle(after);
                    if (still.Head != read.Snapshot!.Head || still.Base != read.Snapshot.Base) break;   // it moved after all: none of it is gone by
                    if (read.Sequence <= Status.Sequence) return Unshown(PrWatchReason.Late);
                    // Before it is shown: the ids go to the journal, and its no to that (the person paused, stopped or forgot the watch
                    // meanwhile, or it can't be gone by) ends the reading as its no to keeping the pages does. Nothing of it is shown.
                    var (handed, over) = Hand(read.Observation);
                    if (over == JournalCode.LeaseLost) return Waiting();
                    if (over != null) return Own() ?? Failed(PrWatchReason.Unread);
                    return Take(read, handed) ? Status : Unshown(PrWatchReason.Late);
                case PrReadOutcome.Moved:
                    break;
                case PrReadOutcome.Ended:
                    return Stop(read.Lifecycle == PrLifecycle.Merged ? PrWatchReason.Merged : PrWatchReason.Closed);
                case PrReadOutcome.Late:
                    return Unshown(PrWatchReason.Late);
                case PrReadOutcome.NotKept:
                    // Not kept because the person paused or stopped the watch meanwhile, a recovery holds it, or the journal can't be gone by any more: it stands as the journal says, and nothing of the reading is shown.
                    return read.Reason == IGitHubPageStore.NotOwner ? Waiting() : read.Reason == IGitHubPageStore.Fenced ? Own() ?? Failed(PrWatchReason.Unread) : Failed(PrWatchReason.Unread);
                default:
                    return read.Reason switch
                    {
                        GitHubStatus.Forbidden => Refused(),
                        GitHubClient.CredentialUnavailable => Failed(PrWatchReason.NoCredential),
                        GitHubStatus.Redirected => PauseHere(PrWatchReason.Renamed),
                        GitHubStatus.Unauthorized => PauseHere(PrWatchReason.CredentialRejected),
                        GitHubStatus.RateLimited => Limited(read.ResetAt, fresh: false),
                        GitHubStatus.Offline or GitHubStatus.TimedOut or GitHubStatus.ServerError => Failed(PrWatchReason.Offline),
                        _ => Failed(PrWatchReason.Unread),
                    };
            }
            // Until everything read is of the one new state, what is shown is the old one, said to be stale and being read again.
            Set(s => s with { Freshness = Shown(s), Reason = PrWatchReason.Moving, Why = Sentence(PrWatchReason.Moving) });
        }
        return Unshown(PrWatchReason.Moving);
    }

    /// <summary>What a check of the link that did not find it makes of the watch.</summary>
    private PrWatchStatus Settle(PrResolution not) => (not.Outcome, not.Reason) switch
    {
        (PrOutcome.Unsupported, PrReason.NotOpen) => Stop(not.Candidates.FirstOrDefault()?.State == "merged" ? PrWatchReason.Merged : PrWatchReason.Closed),
        (PrOutcome.Absent, _) => Absent(),
        (PrOutcome.Incomplete, PrReason.Redirected) => PauseHere(PrWatchReason.Renamed),
        (PrOutcome.AccessUnknown, PrReason.CredentialRejected) => PauseHere(PrWatchReason.CredentialRejected),
        (PrOutcome.AccessUnknown, PrReason.Refused) => Refused(),
        (PrOutcome.AccessUnknown, _) => PauseHere(PrWatchReason.AccessLost),
        (PrOutcome.RateLimited, _) => Limited(not.ResetAt, fresh: false),
        (PrOutcome.Offline, _) => Failed(PrWatchReason.Offline),
        (PrOutcome.Incomplete, PrReason.NoRemote or PrReason.Untrusted or PrReason.NoBranch) => PauseHere(PrWatchReason.LocalChanged),
        (PrOutcome.Incomplete, PrReason.RepositoryChanged or PrReason.PullRequestChanged or PrReason.LocalIdentity) or (PrOutcome.Unsupported or PrOutcome.Ambiguous, _) => PauseHere(PrWatchReason.IdentityChanged),
        _ => Failed(PrWatchReason.Unread),
    };

    /// <summary>Whether nothing may be asked as <paramref name="who"/>: the credential store could not be asked (null), or gives no credential for a pull request that is read with one.</summary>
    private bool NoReader(string? who)
    {
        lock (gate) return who == null || who == GitHubClient.Anonymous && (Options.WithCredential || readAs != null);
    }

    /// <summary>
    /// GitHub answered that there is no pull request of that number, in a repository it shows. Nobody deletes a pull request but GitHub
    /// itself, so this is far more often GitHub being wrong for a moment than the pull request being gone: a failure, waited out like any
    /// other, until as many readings in a row as <see cref="PullRequestWatchOptions.AbsencesBeforeStop"/> said so, the first and the last
    /// of them at least <see cref="PullRequestWatchOptions.AbsenceSpan"/> apart. Then the watch stops, and says why.
    /// </summary>
    private PrWatchStatus Absent()
    {
        int count;
        TimeSpan over;
        lock (gate)
        {
            if (absences++ == 0) absentSince = Mono;
            (count, over) = (absences, Mono - absentSince);
        }
        return count >= Math.Max(1, Options.AbsencesBeforeStop) && over >= Options.AbsenceSpan ? Stop(PrWatchReason.Deleted) : Failed(PrWatchReason.Missing);
    }

    /// <summary>How long to wait after the <paramref name="failures"/>th failure in a row: doubling from the base to the longest, and up to <see cref="PullRequestWatchOptions.Jitter"/> of that more, at random.</summary>
    internal TimeSpan Backoff(int failures)
    {
        var wait = Math.Min(Options.BackoffMax.TotalSeconds, Options.BackoffBase.TotalSeconds * Math.Pow(2, Math.Min(Math.Max(failures, 1) - 1, 30)));
        return TimeSpan.FromSeconds(wait * (1 + Options.Jitter * Chance()));
    }

    private double Chance()
    {
        var drawn = Random();
        return double.IsFinite(drawn) ? Math.Clamp(drawn, 0, 1) : 0;
    }

    /// <summary>A reading that could not be made: the watch goes on, later each time, and until then nothing is read whoever asks.</summary>
    private PrWatchStatus Failed(string reason) => Set(s =>
    {
        var wait = Backoff(s.Failures + 1);
        failedUntil = Mono + wait;
        return s with { Reason = reason, Why = Sentence(reason), Freshness = Shown(s), Refreshing = false, Failures = s.Failures + 1, NextRefreshAt = DueIn(wait) };
    });

    /// <summary>
    /// A 403 that doesn't say whether it is for permission or for asking too fast. One is waited out; as many in a
    /// row as <see cref="PullRequestWatchOptions.RefusalsBeforePause"/> are taken for access lost, and the watch pauses.
    /// </summary>
    private PrWatchStatus Refused()
    {
        int now;
        lock (gate) now = ++refusals;
        return now >= Math.Max(1, Options.RefusalsBeforePause) ? PauseHere(PrWatchReason.AccessLost) : Failed(PrWatchReason.Refused);
    }

    /// <summary>A reading that was made and is not shown: the watch goes on as usual, and what it shows is not the latest.</summary>
    private PrWatchStatus Unshown(string reason) =>
        Set(s => s with { Reason = reason, Why = Sentence(reason), Freshness = Shown(s), Refreshing = false, NextRefreshAt = DueIn(Options.Interval) });

    /// <summary>
    /// GitHub said to stop asking. The wait is until when it said and a little more at random, and at least as long as
    /// after any other failure (so a time already past, or none, still backs off, longer each time in a row); a time
    /// further off than <see cref="PullRequestWatchOptions.MaxLimitWait"/> is not waited for: the watch pauses and the
    /// person decides. Nothing here can overflow: the time GitHub gave is only ever compared and subtracted.
    /// </summary>
    private PrWatchStatus Limited(DateTimeOffset? resetAt, bool fresh)
    {
        var now = Now;
        var wait = TimeSpan.Zero;
        if (resetAt is { } at && at > now)
        {
            if (at - now > Options.MaxLimitWait) return PauseHere(PrWatchReason.WaitTooLong);
            wait = at - now + TimeSpan.FromSeconds(Options.BackoffBase.TotalSeconds * Options.Jitter * Chance());
        }
        return Hold(wait, counted: true, fresh);
    }

    /// <param name="counted">Whether it is one more failure in a row, which the least wait grows with.</param>
    /// <param name="fresh">Whether what is shown was read just now.</param>
    private PrWatchStatus Hold(TimeSpan wait, bool counted, bool fresh) => Set(s =>
    {
        var failures = counted ? s.Failures + 1 : s.Failures;
        if (counted && Backoff(failures) is var least && least > wait) wait = least;
        if (wait > Options.MaxLimitWait) wait = Options.MaxLimitWait;
        notBefore = due = Mono + wait;
        (limitedUntil, limitedFor) = (Now + wait, principal);
        return s with { Reason = PrWatchReason.RateLimited, Why = Sentence(PrWatchReason.RateLimited), Freshness = fresh ? s.Freshness : Shown(s), Refreshing = false, Failures = failures, NextRefreshAt = limitedUntil };
    });

    /// <summary>Shows a reading, when it is of this link, whole, and later than what is shown.</summary>
    private bool Take(PrReading read, PrWatchSubjects? handed = null)
    {
        if (read.Outcome != PrReadOutcome.Read || read.Snapshot is not { Problem: null } snapshot || snapshot.Link != Link.Fingerprint || snapshot.Sequence != read.Sequence) return false;
        var limited = read.ResetAt != null || snapshot.Sources.Any(s => s.State == PrSourceState.RateLimited);
        var taken = false;
        Set(s =>
        {
            if (s.State != PrWatchState.Watching || read.Sequence <= s.Sequence) return s;
            taken = true;
            issued = Math.Max(issued, read.Sequence);
            refusals = 0;
            failedUntil = TimeSpan.Zero;
            return s with
            {
                Snapshot = snapshot, Observation = read.Observation, ObservedAt = Now, Sequence = read.Sequence, Freshness = PrFreshness.Current, Failures = limited ? s.Failures : 0, Handed = handed,
                Reason = null, Why = null, Refreshing = false, NextRefreshAt = DueIn(Options.Interval),
            };
        });
        // Read, and cut short by a limit: shown, and nothing more is asked until GitHub said.
        if (taken && limited) Limited(read.ResetAt, fresh: true);
        return taken;
    }

    /// <summary>
    /// The watch pauses itself, for a reason that is not the person's. Kept under the lease; a window that no longer has it goes back
    /// to waiting, and where the person paused or stopped it meanwhile (or a recovery holds it) it stands as the journal says.
    /// </summary>
    private PrWatchStatus PauseHere(string reason)
    {
        GiveUp();
        var refused = Keep(WatchState.Paused, reason);
        if (refused == Gone) return Forgotten();
        if (refused is JournalCode.LeaseLost or JournalCode.LeaseHeld) return Waiting();
        return Fence(refused) ? Own() ?? Halt(PrWatchState.Paused, reason) : Halt(PrWatchState.Paused, reason);
    }

    /// <summary>
    /// The person pauses the watch: reading stops until the person resumes it, and the reading under way is given
    /// up. Written to the journal as the person's, whichever window holds the lease, so the window that reads stops
    /// at its next reading; when the journal does not keep it, <see cref="PrWatchStatus.NotKept"/> says so.
    /// <para>
    /// The journal is read first, and the pause is written only while the journal is still as it was read: a window that has not heard
    /// that the person unlinked the pull request elsewhere (or forgot it) does not undo that by pausing. Then the watch stands as the
    /// journal says, stopped, and nothing is written. Written once: what the person did is good for one change, so where the journal
    /// changed between the reading and the writing (<see cref="JournalCode.StaleRevision"/>) it is read and written again, as often
    /// as <see cref="PullRequestWatchOptions.PauseTries"/> (the act is the same one, and is used for the one change that is made);
    /// only after that the pause holds for this window only and <see cref="PrWatchStatus.NotKept"/> says so. What the watch may do stays as the journal keeps it. A
    /// pause of a watch the journal has nothing of yet is kept all the same, as paused by the person with leave to observe and no
    /// more: the link goes with the act, and a pause is always safe to keep.
    /// </para>
    /// </summary>
    public PrWatchStatus Pause(PrPersonAct by)
    {
        Of(by, PrActs.Pause);
        // Before the host started the watch, too: the person's pause is kept, and the host's start then finds it paused.
        if (Status.State is not (PrWatchState.NotStarted or PrWatchState.Watching or PrWatchState.Paused)) return Status;
        lock (gate) started = true;
        GiveUp();
        Persist();   // what was asked so far is counted before the pause is kept (the journal takes the count after it too, and nothing else)
        // Written while the journal is as it was read. A reading under way in any window renews its lease and keeps its count, which
        // moves the journal on between the two: then it is read and written again, a few times, so that one click pauses.
        string? refused = null;
        for (var go = 1; go <= Math.Max(1, Options.PauseTries); go++)
        {
            long? revision = null;
            try
            {
                if (Owner?.Journal.Read() is { Problem: null } view)
                {
                    revision = view.State.Revision;
                    var kept = view.State.Watch(Link.Fingerprint);
                    if (kept?.State == WatchState.Stopped || kept == null && view.State.WatchForgotten(Link.Fingerprint)) return Own() ?? Status;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            refused = Keep(WatchState.Paused, PrWatchReason.ByPerson, by, expected: revision);
            if (refused != JournalCode.StaleRevision) break;
        }
        return Halt(PrWatchState.Paused, PrWatchReason.ByPerson, notKept: refused);
    }

    /// <summary>
    /// The host sets going again a watch that paused itself (access lost, a credential turned down, a changed link or
    /// checkout, a journal that could not be read). A pause of the person's, a watch a recovery held back and one that
    /// waited too long stay as they are: those are <see cref="Resume(PrPersonAct)"/>.
    /// </summary>
    public PrWatchStatus Resume()
    {
        var now = Status;
        if (now.State != PrWatchState.Paused || now.Reason is { } reason && PrWatchReason.PersonOnly.Contains(reason)) return now;
        return Own(resume: true) ?? Going();
    }

    /// <summary>The person sets a paused watch going again, whatever paused it. Written to the journal as the person's.</summary>
    public PrWatchStatus Resume(PrPersonAct by)
    {
        Of(by, PrActs.Resume);
        var now = Status;
        if (now.State != PrWatchState.Paused) return now;
        if (Own(by, resume: true) is { } stands) return stands;
        // The person has seen how long GitHub said to wait, and asks now.
        if (now.Reason == PrWatchReason.WaitTooLong) lock (gate) (notBefore, limitedUntil, keptLimit) = (TimeSpan.Zero, default, null);
        return Going();
    }

    /// <summary>
    /// The person sets what may be done about the pull request (a <see cref="PrPolicy"/>): the one way it is raised.
    /// What this window allows (<see cref="PullRequestWatchOptions.Policy"/>) still caps it here.
    /// <para>
    /// The policy is written and nothing else (<see cref="EngineeringJournal.SetWatchPolicy"/>): where the watch stands, why, and whose
    /// doing that is stay as the journal has them, so a pause of LlamaTree's stays LlamaTree's to end. Nothing is read first and
    /// written back, so there is nothing to be stale about.
    /// </para>
    /// <para>Without a journal there is nowhere to keep that the person allowed more: less is taken, more is not (<see cref="JournalCode.Unavailable"/>).</para>
    /// <para>
    /// Turned off (<see cref="PrPolicy.Off"/>), the watch stops, and the journal keeps that as the host's stop; except where the person
    /// paused the watch or a recovery holds it, which nobody but the person moves: then the policy is kept, the watch is shown as the
    /// journal has it (paused, and reading nothing), and <see cref="PrWatchStatus.NotKept"/> says the stop was not kept.
    /// </para>
    /// </summary>
    public PrWatchStatus SetPolicy(PrPersonAct by, string policy)
    {
        Of(by, PrActs.Policy);
        if (!PrPolicy.All.Contains(policy)) throw new ArgumentException("That is not a policy there is.", nameof(policy));
        if (by.Ask.Policy != policy) throw new ArgumentException("What the person did allows another policy than this.", nameof(policy));
        string? refused = null;
        if (Owner == null)
        {
            if (Rank(policy) > Rank(PrPolicy.Observe)) refused = JournalCode.Unavailable;
        }
        else
        {
            try
            {
                // Said of a watch the journal keeps: one it has nothing of yet is first kept by Start, with leave to observe.
                var answer = Owner.Journal.SetWatchPolicy(Link.Fingerprint, policy, by.By);
                refused = answer.Ok ? null : answer.Code ?? JournalCode.Unknown;
            }
            catch (JournalUnavailableException) { refused = JournalCode.Unavailable; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { refused = JournalCode.NotSaved; }
        }
        if (refused == JournalCode.ForgottenByPerson) return Forgotten();
        if (refused == null) lock (gate) journalPolicy = policy;
        var now = Set(s => s with { NotKept = refused });
        if (refused != null || Lowest() != PrPolicy.Off || now.State is not (PrWatchState.Watching or PrWatchState.Paused)) return now;
        // Turned off: nothing is read any more. The stop is the host's to keep, which the journal takes for a watch that is watched or
        // that LlamaTree paused. For one the person paused, or a recovery holds, it does not: that watch stands as the journal has it
        // (paused, under a policy that reads nothing), and the status says the stop was not kept.
        GiveUp();
        var stop = Keep(WatchState.Stopped, PrWatchReason.Off);
        if (stop == Gone) return Forgotten();
        if (!Fence(stop)) return Halt(PrWatchState.Stopped, PrWatchReason.Off, notKept: stop);
        var stands = Own() ?? Status;
        return stands.State == PrWatchState.Paused ? Set(s => s with { NotKept = stop }) : stands;
    }

    /// <summary>
    /// The person unlinked the pull request (<see cref="PrActs.Unlink"/>), or unlinked and forgot it (<see cref="PrActs.Forget"/>):
    /// reading stops, in this window and (through the journal) in whichever reads. The journal stops the watch and removes what it
    /// kept for it, its counting and the naming of its pages, in one change (<see cref="EngineeringJournal.EndWatch"/>), and where it
    /// is forgotten keeps nothing of it but that. The pages themselves are removed here, first. When the journal does not keep it,
    /// <see cref="PrWatchStatus.NotKept"/> says so.
    /// </summary>
    public PrWatchStatus Unlink(PrPersonAct by)
    {
        Of(by, PrActs.Unlink, PrActs.Forget);
        var forget = by.What == PrActs.Forget;
        if (!forget && Status is { State: PrWatchState.Stopped, Reason: PrWatchReason.Unlinked, NotKept: null }) return Status;
        GiveUp();
        try { Reads.Store.Forget(Link.Fingerprint, cursor: false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
        keptAs = null;
        string? refused = null;
        if (Owner != null)
        {
            try
            {
                var answer = Owner.Journal.EndWatch(Link.Fingerprint, Kept(PrWatchReason.Unlinked), by.By, forget);
                refused = answer.Ok ? null : answer.Code ?? JournalCode.Unknown;
            }
            catch (JournalUnavailableException) { refused = JournalCode.Unavailable; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { refused = JournalCode.NotSaved; }
        }
        if (refused == JournalCode.ForgottenByPerson || forget && refused == null) return Forgotten();
        return Halt(PrWatchState.Stopped, PrWatchReason.Unlinked, notKept: refused);
    }

    /// <summary>Stops reading for good, for a <see cref="PrWatchReason.Stops"/> that is not the person's unlinking (<see cref="Unlink"/>). The journal keeps why and when.</summary>
    public PrWatchStatus Stop(string reason)
    {
        if (!PrWatchReason.Stops.Contains(reason) || reason == PrWatchReason.Unlinked) throw new ArgumentException("That is not a reason a watch is stopped for by the host.", nameof(reason));
        if (reason == PrWatchReason.Shutdown) return Shutdown();
        if (Status.State == PrWatchState.Stopped) return Status;
        GiveUp();
        return Keep(WatchState.Stopped, reason) == Gone ? Forgotten() : Halt(PrWatchState.Stopped, reason);
    }

    /// <summary>
    /// LlamaTree is closing: the reading under way is given up, and the journal keeps that the watch stopped here and
    /// is to be gone on with (paused, for the reason "shutdown"), which the next <see cref="Start()"/> takes up. A watch
    /// that was paused or stopped already stays as the journal has it.
    /// <para>
    /// The lease is not given back here: it is the window's, for every watch of the project in it (<see cref="PullRequestWatchOwner"/>).
    /// The host shuts down each of its watches and then calls <see cref="PullRequestWatchOwner.Release"/> once, so that another window
    /// reads at once; where it doesn't, another window reads when the lease has run out.
    /// </para>
    /// </summary>
    public PrWatchStatus Shutdown()
    {
        var now = Status;
        if (now.State == PrWatchState.Stopped) return now;
        GiveUp();
        if (now.State == PrWatchState.Watching && now.Reason != PrWatchReason.NotOwner) Keep(WatchState.Paused, PrWatchReason.Shutdown);
        Persist();
        return Halt(PrWatchState.Stopped, PrWatchReason.Shutdown);
    }
}
