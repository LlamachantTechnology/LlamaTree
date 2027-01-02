using System.Text;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>
/// The journal's files with every low step one a test can refuse, and a clock of the test's own: nothing here waits
/// in real time, so how long a save or a read waits is counted exactly.
/// </summary>
internal class SeamFiles : JournalFiles
{
    /// <summary>Win32 codes as an HRESULT has them.</summary>
    public const int Sharing = unchecked((int)0x80070020), NotRemoved = unchecked((int)0x80070497), MovedToCopy = unchecked((int)0x80070499), DiskFull = unchecked((int)0x80070070),
        NotSupported = unchecked((int)0x80070032);

    public JournalClock Clock { get; } = new(T0);
    /// <summary>How long was waited, by the pauses asked for.</summary>
    public TimeSpan Slept { get; private set; }
    public int Pauses { get; private set; }
    public Action<SeamFiles>? OnSleep { get; set; }
    /// <summary>Each given the step's files: something to fail with (after doing whatever the system did before it failed), or null to let it through.</summary>
    public Func<string, string, string, Exception?>? OnReplace { get; set; }
    public Func<string, string, Exception?>? OnMove { get; set; }
    public Func<string, string, Exception?>? OnCopy { get; set; }
    public Func<string, Exception?>? OnRead { get; set; }
    public int Replaces { get; private set; }
    public List<string> Written { get; } = [];
    /// <summary>What was deleted, and whether the journal's lock was held by these files then.</summary>
    public List<(string Path, bool Locked)> Deleted { get; } = [];
    public bool Locked { get; private set; }

    protected override TimeProvider Time => Clock;

    protected override void Sleep(TimeSpan time)
    {
        Slept += time;
        Pauses++;
        Clock.Pass(time);
        OnSleep?.Invoke(this);
    }

    protected override void ReplaceFile(string temp, string path, string backup)
    {
        Replaces++;
        if (OnReplace?.Invoke(temp, path, backup) is { } refused) throw refused;
        base.ReplaceFile(temp, path, backup);
    }

    protected override void MoveFile(string from, string to)
    {
        if (OnMove?.Invoke(from, to) is { } refused) throw refused;
        base.MoveFile(from, to);
    }

    protected override void CopyFile(string from, string to)
    {
        if (OnCopy?.Invoke(from, to) is { } refused) throw refused;
        base.CopyFile(from, to);
    }

    protected override byte[] ReadWhole(string path)
    {
        if (OnRead?.Invoke(path) is { } refused) throw refused;
        return base.ReadWhole(path);
    }

    public override void Write(string path, byte[] bytes)
    {
        Written.Add(path);
        base.Write(path, bytes);
    }

    public override void Delete(string path)
    {
        Deleted.Add((path, Locked));
        base.Delete(path);
    }

    private sealed class Let(IDisposable held, SeamFiles files) : IDisposable
    {
        public void Dispose()
        {
            files.Locked = false;
            held.Dispose();
        }
    }

    public override IDisposable? Lock(string path)
    {
        if (base.Lock(path) is not { } held) return null;
        Locked = true;
        return new Let(held, this);
    }
}

/// <summary>A test that needs a link to a folder that the system will go through: skipped, saying why, where this account can't make one or the system won't follow it.</summary>
public sealed class LinkFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> Why = new(() =>
    {
        using var temp = new TempFolder();
        var target = Directory.CreateDirectory(Path.Combine(temp.Path, "target")).FullName;
        return EngineeringJournalReviewTests.TryLink(Path.Combine(temp.Path, "link"), target)
            ? null
            : OperatingSystem.IsWindows()
                ? "This account can make a junction here, but this Windows won't go through one it made (\"untrusted mount point\"), and a symbolic link needs a right the account doesn't have: no folder is reached through a link on this system."
                : "This account can't make a symbolic link here.";
    });

    public LinkFactAttribute()
    {
        if (Why.Value is { } why) Skip = why;
    }
}

/// <summary>A test that needs a substituted drive letter (subst): Windows, with a letter free.</summary>
public sealed class SubstFactAttribute : FactAttribute
{
    public SubstFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only: a drive letter that stands for a folder (subst).";
    }
}

/// <summary>
/// What the second review of the journal found: who may set a watch going and allow it more; what is remembered of
/// the forgotten and how it is ever let go; an action nobody can end; a repository whose identity can't be told; what
/// a recovery lets begin; a save that loses the copy before, another writer's file, or the journal's own name; a
/// reader that takes a moment between two files for a loss; and what is kept of free words.
/// </summary>
public class EngineeringJournalSecondReviewTests(ITestOutputHelper output)
{
    // The journal as these tests work in it: begun by the person, and with the lease of Any taken (see Journals.Opened).
    private static EngineeringJournal Open(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null) => Opened(temp, clock, files, wait);

    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private static readonly JournalWrite Host = new(ReferenceActor.Host, null);

    private static JournalLease Taken(JournalAnswer answer) => Ok(answer).Lease!;

    private static RemoteReceipt Seen(ActionIntent push) => new(RemoteWhat.Ref, push.Destination.Ref!, push.Commit!, T0);

    private static EngineeringRun Planned()
    {
        var run = NewRun();
        Assert.True(Scheduler().Apply(run, new SubmitPlan("p1", 0, Plan("a")), T0).Ok);
        return run;
    }

    private static ChildRef Linked(RepairIntent intent, string outcome = RepairOutcome.Reserved)
    {
        var (child, problem) = ChildRef.Of(intent);
        Assert.True(child != null, problem);
        child!.Outcome = outcome;
        return child;
    }

    /// <summary>The journal's file is cut short: the last change is lost, and the copy before it is all there is.</summary>
    private static void LoseTheLastChange(EngineeringJournal journal)
    {
        var whole = File.ReadAllBytes(journal.Path);
        File.WriteAllBytes(journal.Path, whole[..(whole.Length / 2)]);
    }

    private static string[] Names(EngineeringJournal journal) => [.. Directory.GetFiles(journal.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];

    // ---------------------------------------------------------------- 1: who sets a watch going, and who allows it more

    [Fact]
    public void A_watch_a_recovery_held_is_not_set_going_by_stopping_it_first()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var link = FactFixtures.Link();
        Ok(journal.Watch(link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        LoseTheLastChange(journal);
        Assert.Equal(WatchState.Held, journal.Read().State.Watch(link.Fingerprint)!.State);

        // Anyone stops it. That it was held is remembered through the stop: it is still only the person's to set going.
        Ok(journal.Watch(link, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed.", Host));
        Assert.True(journal.Read().State.Watch(link.Fingerprint)!.PersonOnly);
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Watching, PrPolicy.Observe, how: Host));
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Paused, PrPolicy.Observe, "Waiting.", Host));
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Watching, PrPolicy.Observe));
        Assert.Equal(WatchState.Stopped, journal.Read().State.Watch(link.Fingerprint)!.State);

        // Nor by forgetting it and keeping it anew: what a stopped watch was is the person's to drop.
        Refused(JournalCode.PersonOnly, journal.Forget(EngineeringJournal.WatchRecord, link.Fingerprint, Host));

        // The person acts, and from then on it is an ordinary watch: LlamaTree may pause it and go on.
        Ok(Set(journal, link, WatchState.Watching, PrPolicy.Observe));
        Assert.False(journal.Read().State.Watch(link.Fingerprint)!.PersonOnly);
        Ok(journal.Watch(link, WatchState.Paused, PrPolicy.Observe, "GitHub could not be reached.", Host));
        Ok(journal.Watch(link, WatchState.Watching, PrPolicy.Observe, how: Host));
    }

    [Fact]
    public void A_stopped_watch_is_set_going_again_only_by_the_person()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var link = FactFixtures.Link();
        Ok(journal.Watch(link, WatchState.Watching, PrPolicy.Observe, how: Host));
        Ok(journal.Watch(link, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed.", Host));

        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Watching, PrPolicy.Observe, how: Host));
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Paused, PrPolicy.Observe, "Waiting.", Host));
        // Saying again that it is stopped, or why, is anyone's.
        Ok(journal.Watch(link, WatchState.Stopped, PrPolicy.Observe, "The pull request was merged.", Host));
        Ok(Set(journal, link, WatchState.Watching, PrPolicy.Observe));
        Assert.Equal((WatchState.Watching, "person"), (journal.Read().State.Watch(link.Fingerprint)!.State, journal.Read().State.Watch(link.Fingerprint)!.By));
    }

    [Fact]
    public void Only_the_person_allows_a_watch_more_and_anyone_allows_it_less()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var link = FactFixtures.Link();
        Ok(journal.Watch(link, WatchState.Paused, PrPolicy.Observe, "GitHub could not be reached.", Host));

        // Off, observe, repair locally, publish repairs: each allows more than the one before it.
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Watching, PrPolicy.PublishRepairs, how: Host));
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Paused, PrPolicy.RepairLocally, "GitHub could not be reached.", Host));
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Stopped, PrPolicy.PublishRepairs, "The pull request was closed."));   // not even while stopping it
        Assert.Equal(PrPolicy.Observe, journal.Read().State.Watch(link.Fingerprint)!.Policy);

        Ok(Set(journal, link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(journal.Watch(link, WatchState.Watching, PrPolicy.RepairLocally, how: Host));   // less is anyone's
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Watching, PrPolicy.PublishRepairs, how: Host));   // and back up is not
        Ok(journal.Watch(link, WatchState.Watching, PrPolicy.Off, how: Host));
        Assert.Equal(PrPolicy.Off, journal.Read().State.Watch(link.Fingerprint)!.Policy);
    }

    [Fact]
    public void The_person_pauses_and_stops_without_the_lease_and_its_holder_finds_out_at_its_next_write()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var link = FactFixtures.Link();
        var key = link.Fingerprint;
        var lease = Taken(journal.Acquire("watch", "window-a", Ttl));
        var reader = new JournalWrite(ReferenceActor.Host, null, Under: lease, Watch: key);
        Ok(journal.Watch(link, WatchState.Watching, PrPolicy.Observe, how: reader));
        Ok(journal.Cursor("page", 1, "first", reader));

        // From another window, which holds no lease: the person pauses it.
        var elsewhere = Open(temp);
        Ok(Set(elsewhere, link, WatchState.Paused, PrPolicy.Observe, "Paused by the person."));

        // The holder still has its lease, and every write it makes for this watch is refused, saying whose doing it is.
        Refused(JournalCode.PausedByPerson, journal.Cursor("page", 2, "second", reader));
        Refused(JournalCode.PausedByPerson, journal.Renew(lease, key));
        Refused(JournalCode.PausedByPerson, journal.Watch(link, WatchState.Watching, PrPolicy.Observe, how: reader));
        Refused(JournalCode.PausedByPerson, journal.Watch(link, WatchState.Paused, PrPolicy.Observe, "GitHub could not be reached.", reader));
        Assert.Equal(1, journal.Read().State.Cursor("page")!.Sequence);
        // Nor is it for the holder to leave the watch unsaid (third review): a cursor that is the watch's by its name is refused
        // under the lease alone, and so is stopping the watch, which would make the person's pause LlamaTree's stop.
        var counter = "github.watch." + key.Replace(':', '.');
        Refused(JournalCode.Invalid, journal.Cursor(counter, 1, "v1 1 0 -", reader with { Watch = null }));   // (since the fourth review: refused for the name without the watch, before the pause is looked at)
        Refused(JournalCode.PausedByPerson, journal.Watch(link, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed.", reader with { Watch = null }));
        Assert.Equal((WatchState.Paused, ReferenceActor.Person), (journal.Read().State.Watch(key)!.State, journal.Read().State.Watch(key)!.By));
        Assert.Null(journal.Read().State.Cursor(counter));
        // Its lease is its own still, for whatever else it watches: a renewal that names no watch goes through.
        Ok(journal.Renew(lease));

        // The person sets it going; the holder writes again. Then the person stops it (unlinks).
        Ok(Set(elsewhere, link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.Cursor("page", 2, "second", reader));
        Ok(Set(elsewhere, link, WatchState.Stopped, PrPolicy.Observe, "The pull request was unlinked."));
        Refused(JournalCode.StoppedByPerson, journal.Cursor("page", 3, "third", reader));
        Refused(JournalCode.StoppedByPerson, journal.Renew(lease, key));
        Refused(JournalCode.StoppedByPerson, journal.Watch(link, WatchState.Watching, PrPolicy.Observe, how: reader));
    }

    [Fact]
    public void A_cursor_is_removed_by_the_holder_of_a_lease_or_by_the_person_and_by_nobody_else()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var link = FactFixtures.Link();
        var lease = Taken(journal.Acquire("watch", "window-a", Ttl));
        var holder = new JournalWrite(ReferenceActor.Host, null, Under: lease);
        const string counter = "github.watch.sha256.0001", page = "github.page.sha256.0001.reviews", other = "github.page.sha256.0002.reviews";
        foreach (var name in new[] { counter, page, other }) Ok(journal.Cursor(name, 3, "v1 2 1 -", holder));

        // Not by whoever asks without a lease of its own, and not under a lease that is someone else's by now.
        Refused(JournalCode.PersonOnly, journal.DropCursor(counter, Host));
        Refused(JournalCode.PersonOnly, journal.DropCursor(counter, null));
        Refused(JournalCode.LeaseLost, journal.DropCursor(counter, holder with { Under = lease with { Epoch = lease.Epoch + 7 } }));
        Refused(JournalCode.Invalid, journal.DropCursor("", AsPerson(JournalActs.DropCursors)));
        Refused(JournalCode.Invalid, journal.DropCursors([], AsPerson(JournalActs.DropCursors)));
        Refused(JournalCode.Invalid, journal.DropCursors([.. Enumerable.Range(0, EngineeringJournal.MaxDropped + 1).Select(i => "cursor-" + i)], AsPerson(JournalActs.DropCursors)));
        Assert.Equal(3, journal.Read().State.Cursors.Count);

        // The holder removes what it kept for a link that is unlinked: several names in one change, and one that isn't there is no error.
        Ok(journal.DropCursors([counter, page, "github.page.sha256.0001.checks"], holder));
        Assert.Equal(other, Assert.Single(journal.Read().State.Cursors).Name);
        Assert.True(Ok(journal.DropCursors([counter, page], holder)).Replayed);
        // The person removes one without any lease.
        Ok(journal.DropCursor(other, AsPerson(JournalActs.DropCursors)));
        Assert.Empty(journal.Read().State.Cursors);

        // A name that was removed counts from nothing again.
        Ok(journal.Cursor(counter, 1, "v1 0 0 -", holder));
        // What is done for a watch the person stopped is the person's: its holder removes nothing for it.
        Ok(journal.Watch(link, WatchState.Watching, PrPolicy.Observe, how: holder));
        Ok(Set(journal, link, WatchState.Stopped, PrPolicy.Observe, "The pull request was unlinked."));
        Refused(JournalCode.StoppedByPerson, journal.DropCursor(counter, holder with { Watch = link.Fingerprint }));
        Ok(journal.DropCursor(counter, AsPerson(JournalActs.DropCursors) with { Watch = link.Fingerprint }));
        Assert.Empty(journal.Read().State.Cursors);
    }

    // ---------------------------------------------------------------- 2: what is remembered of the forgotten, and how it is let go

    [Fact]
    public void What_is_remembered_of_a_runs_goes_goes_with_the_run()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var run = Planned();
        var (first, second) = (Invocation(run), Invocation(run, "reservation-app-2", "invocation-2", go: 2));
        foreach (var go in new[] { first, second }) Ok(journal.ReserveInvocation(go));
        Ok(journal.BeginInvocation(first.Reservation, Start(journal)));
        Ok(journal.EndInvocation(first.Reservation, InvocationState.Interrupted, why: "The desktop was locked."));
        Ok(journal.Forget(AppInvocation.Record, first.Reservation));
        Assert.Equal(run.RunId, Assert.Single(journal.Read().State.Forgotten).Run);
        Refused(JournalCode.Forgotten, journal.ReserveInvocation(first with { Reservation = "reservation-app-9", InvocationId = "invocation-9" }));

        // While a go of the run is still to end, the run isn't over.
        Refused(JournalCode.WrongState, journal.ForgetRun(run.RunId));
        Ok(journal.BeginInvocation(second.Reservation, Start(journal)));
        Ok(journal.EndInvocation(second.Reservation, InvocationState.Interrupted, why: "The desktop was locked."));

        // The run is over, and whoever knows that says so: nothing of its goes is kept, ended or remembered.
        Ok(journal.ForgetRun(run.RunId, Host));
        var state = journal.Read().State;
        Assert.Empty(state.Forgotten);
        Assert.Empty(state.Invocations);
        Assert.True(Ok(journal.ForgetRun(run.RunId, Host)).Replayed);
        Refused(JournalCode.Invalid, journal.ForgetRun("not an id"));
    }

    [Fact]
    public void Thousands_of_forgotten_actions_and_repairs_cost_little_and_each_is_still_never_issued_again()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var (push, repair) = (FactFixtures.PushIntent(), FactFixtures.Intent());
        const int many = 5000;
        var full = JournalState.Empty with
        {
            Revision = Base + 1,
            GoneActions = [.. Enumerable.Range(0, many).Select(i => JournalState.Mark(ActionIntent.Record, "old-" + i, (push with { OperationId = "old-" + i }).Payload, null))],
            GoneRepairs = [.. Enumerable.Range(0, many).Select(i => JournalState.Mark(RepairIntent.Record, "old-intent-" + i, repair.Request, "old-run-" + i))],
        };
        Directory.CreateDirectory(journal.Folder);
        File.WriteAllText(journal.Path, full.ToText());
        output.WriteLine($"{2 * many} marks: {new FileInfo(journal.Path).Length} bytes");
        Assert.InRange(new FileInfo(journal.Path).Length, 1, 700_000);

        var read = journal.Read();
        Assert.Null(read.Problem);
        Assert.Equal((many, many), (read.State.GoneActions.Count, read.State.GoneRepairs.Count));

        // More is forgotten, and what was forgotten long ago is still refused: the very one, and its id for anything else.
        Ok(journal.Prepare(push, Sender(journal)));
        Ok(journal.Settle(push.OperationId, DispatchStatus.Superseded));
        Ok(journal.Forget(ActionIntent.Record, push.OperationId));
        Assert.Equal(many + 1, journal.Read().State.GoneActions.Count);
        Refused(JournalCode.Forgotten, journal.Prepare(push, Sender(journal)));
        Refused(JournalCode.Forgotten, journal.Prepare(push with { OperationId = "old-4999" }, Sender(journal)));
        Refused(JournalCode.Conflict, journal.Prepare(push with { OperationId = "old-4998", Commit = push.Expected[0].Value }, Sender(journal)));   // a forgotten operation's id, for something else
        Refused(JournalCode.Forgotten, journal.Reserve(repair with { IntentId = "old-intent-17", ChildRunId = "old-run-17" }));
        Refused(JournalCode.Conflict, journal.Reserve(repair with { IntentId = "intent-new", ChildRunId = "old-run-17", Attempt = 9 }));   // another request, a forgotten repair's child
        Ok(journal.Reserve(repair with { Attempt = 9 }));
    }

    [Fact]
    public void At_the_limit_nothing_is_dropped_and_the_person_has_a_way_out_that_says_what_is_lost()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        var push = FactFixtures.PushIntent();
        var full = JournalState.Empty with
        {
            Revision = 1, Actions = [push with { Status = DispatchStatus.Superseded }],
            GoneActions = [.. Enumerable.Range(0, JournalState.MaxGone).Select(i => JournalState.Mark(ActionIntent.Record, "old-" + i, (push with { OperationId = "old-" + i }).Payload, null))],
        };
        Directory.CreateDirectory(journal.Folder);
        File.WriteAllText(journal.Path, full.ToText());
        Assert.Equal(JournalState.MaxGone, journal.Read().State.GoneActions.Count);

        // Full: nothing more is forgotten, nothing remembered is dropped, and the refusal says what the way out is.
        var refused = Refused(JournalCode.Full, journal.Forget(ActionIntent.Record, push.OperationId));
        Assert.Contains("ClearForgotten", refused.Message);
        Refused(JournalCode.Forgotten, journal.Prepare(push with { OperationId = "old-0" }, Sender(journal)));

        // The way out is the person's, with a reason, and it says what is given up.
        Refused(JournalCode.PersonOnly, journal.ClearForgotten(ActionIntent.Record, "Housekeeping.", null!));
        Refused(JournalCode.Invalid, journal.ClearForgotten(ActionIntent.Record, " ", Acting(JournalActs.ClearForgotten, ActionIntent.Record)));
        Refused(JournalCode.Invalid, journal.ClearForgotten("cursor", "Housekeeping.", Acting(JournalActs.ClearForgotten, "cursor")));
        var cleared = Ok(journal.ClearForgotten(ActionIntent.Record, "Every branch these were pushed to is merged and deleted.", Acting(JournalActs.ClearForgotten, ActionIntent.Record)));
        Assert.Contains(JournalState.MaxGone.ToString(), cleared.Message);
        Assert.Contains("again", cleared.Message);
        var state = journal.Read().State;
        Assert.Empty(state.GoneActions);
        Assert.Equal((ActionIntent.Record, JournalState.MaxGone, "Every branch these were pushed to is merged and deleted.", T0, 1), (state.Cleared!.Kind, state.Cleared.Count, state.Cleared.Why, state.Cleared.At, state.Clearings));
        Ok(journal.Forget(ActionIntent.Record, push.OperationId));
        Assert.Single(journal.Read().State.GoneActions);
    }

    [Fact]
    public void Asking_the_runs_what_they_hold_does_not_fail_for_ever_on_how_much_was_forgotten()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var lost = FactFixtures.Intent();
        var ended = lost with { IntentId = "intent-7", ChildRunId = "run7", Reservations = ["reservation-7"], Attempt = 7 };
        // As many ended repairs remembered as a list of records can hold, and the journal brought back from its copy.
        var full = JournalState.Empty with
        {
            Revision = 1, Unreconciled = true, Recovered = "The journal could not be read, and the copy before it was used.",
            GoneRepairs = [.. Enumerable.Range(0, 2000).Select(i => JournalState.Mark(RepairIntent.Record, "old-intent-" + i, lost.Request, "old-run-" + i))],
        };
        Directory.CreateDirectory(journal.Folder);
        File.WriteAllText(journal.Path, full.ToText());
        Assert.Equal(2000, journal.Read().State.GoneRepairs.Count);

        Ok(journal.Reconcile([Linked(lost), Linked(ended, RepairOutcome.Repaired)]));
        var state = journal.Read().State;
        Assert.False(state.Unreconciled);
        Assert.Equal(2001, state.GoneRepairs.Count);
        Refused(JournalCode.Forgotten, journal.Reserve(ended));

        // More outstanding repairs than a journal holds at once is refused whole, and said with what to do: end some, and ask again.
        var journal2 = new EngineeringJournal(temp.Path, "project2");
        Directory.CreateDirectory(journal2.Folder);
        File.WriteAllText(journal2.Path, (JournalState.Empty with { Revision = 1, Unreconciled = true, Recovered = "As above." }).ToText());
        ChildRef Outstanding(int i) => Linked(lost with { IntentId = "intent-" + i, ChildRunId = "run-" + i, Reservations = ["reservation-" + i], Attempt = i + 1 });
        var tooMany = Enumerable.Range(0, JournalState.MaxRepairs + 1).Select(Outstanding).ToList();
        Assert.Contains("again", Refused(JournalCode.Full, journal2.Reconcile(tooMany)).Message);
        Assert.True(journal2.Read().State.Unreconciled);
        Ok(journal2.Reconcile([.. tooMany.Skip(1)]));
        Assert.False(journal2.Read().State.Unreconciled);
    }

    // ---------------------------------------------------------------- 3: an action whose dispatcher is gone

    [Fact]
    public void An_action_nobody_can_end_is_given_up_by_the_person_and_a_receipt_still_confirms_it()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        Ok(journal.Prepare(push, Sender(journal)));
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));   // and LlamaTree closed: the token is gone with it, and whether the push left isn't known
        Refused(JournalCode.NotDispatcher, journal.Settle(push.OperationId, DispatchStatus.Failed, hostAnswer: "500 error"));
        Refused(JournalCode.WrongState, journal.Dispatching(push.OperationId, Send(journal)));

        // Only the person gives it up, saying why. It is then neither failed nor confirmed: it is the person's word that nothing more is done.
        Refused(JournalCode.PersonOnly, journal.Abandon(push.OperationId, "It will not arrive.", null!));
        Refused(JournalCode.Invalid, journal.Abandon(push.OperationId, " ", Acting(JournalActs.Abandon, push.OperationId)));
        Refused(JournalCode.Unknown, journal.Abandon("no-such-operation", "It will not arrive.", Acting(JournalActs.Abandon, "no-such-operation")));
        Ok(journal.Abandon(push.OperationId, "The branch was deleted by hand, so this push will never be seen.", Acting(JournalActs.Abandon, push.OperationId)));
        var state = journal.Read().State;
        Assert.Equal((JournalStanding.AbandonedByPerson, DispatchStatus.Unknown), (state.StatusOf(push.OperationId), state.Action(push.OperationId)!.Status));
        Assert.Equal("The branch was deleted by hand, so this push will never be seen.", state.Sent.Single().Abandoned);
        Assert.Empty(state.Unfinished());
        Assert.True(Ok(journal.Abandon(push.OperationId, "The branch was deleted by hand, so this push will never be seen.", Acting(JournalActs.Abandon, push.OperationId))).Replayed);

        // It is still never sent again, and still not failed on anyone's say-so.
        Refused(JournalCode.WrongState, journal.Dispatching(push.OperationId, Send(journal)));
        Refused(JournalCode.NotDispatcher, journal.Settle(push.OperationId, DispatchStatus.Failed, token: new string('0', 32), hostAnswer: "500 error"));
        // And if the host turns out to hold it after all, what was read back confirms it.
        Ok(journal.Settle(push.OperationId, DispatchStatus.Confirmed, Seen(push)));
        Assert.Equal(DispatchStatus.Confirmed, journal.Read().State.StatusOf(push.OperationId));
    }

    [Fact]
    public void An_action_given_up_can_be_forgotten_and_one_never_sent_is_not_given_up_but_withdrawn()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        Ok(journal.Prepare(push, Sender(journal)));
        // Kept and never noted as sent: nothing on the host depends on it, so it is withdrawn, by anyone, not given up.
        Refused(JournalCode.WrongState, journal.Abandon(push.OperationId, "It will not arrive.", Acting(JournalActs.Abandon, push.OperationId)));

        // Brought back from the copy, a kept and unsent action is unknown, with no dispatcher there ever was a token for.
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        LoseTheLastChange(journal);
        Assert.Equal(DispatchStatus.Unknown, journal.Read().State.Action(push.OperationId)!.Status);
        Refused(JournalCode.WrongState, journal.Forget(ActionIntent.Record, push.OperationId));   // not settled
        Ok(journal.Abandon(push.OperationId, "Nothing was pushed: the branch is as it was.", Acting(JournalActs.Abandon, push.OperationId)));
        Assert.Equal(JournalStanding.AbandonedByPerson, journal.Read().State.StatusOf(push.OperationId));
        Ok(journal.Forget(ActionIntent.Record, push.OperationId));
        Refused(JournalCode.Forgotten, journal.Prepare(push, Sender(journal)));
    }

    // ---------------------------------------------------------------- 4: a repository that can't be told has no journal

    [Fact]
    public void A_repository_whose_identity_cannot_be_told_has_no_journal_rather_than_another_one()
    {
        using var temp = new TempFolder();
        var repo = Path.Combine(temp.Path, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git", "worktrees", "wt"));
        File.WriteAllText(Path.Combine(repo, ".git", "worktrees", "wt", "commondir"), "../..\n");
        var worktree = Directory.CreateDirectory(Path.Combine(temp.Path, "wt")).FullName;
        File.WriteAllText(Path.Combine(repo, ".git", "worktrees", "wt", "gitdir"), Path.Combine(worktree, ".git") + "\n");   // Git's note that names the worktree back
        var dotGit = Path.Combine(worktree, ".git");
        File.WriteAllText(dotGit, "gitdir: " + Path.Combine(repo, ".git", "worktrees", "wt").Replace('\\', '/') + "\n");
        var key = EngineeringJournal.ProjectKey(repo, repo);
        Assert.Equal(key, EngineeringJournal.ProjectKey(worktree, repo));
        Assert.True(EngineeringJournal.TryProjectKey(worktree, repo, out var same, out var none));
        Assert.Equal((key, (string?)null), (same, none));

        void NoJournal(string folder, string what)
        {
            var refused = Assert.Throws<JournalUnavailableException>(() => EngineeringJournal.ProjectKey(folder, repo));
            Assert.Equal(JournalCode.Unavailable, refused.Code);
            Assert.False(EngineeringJournal.TryProjectKey(folder, repo, out var no, out var why), what);
            Assert.Null(no);
            Assert.False(string.IsNullOrWhiteSpace(why));
            output.WriteLine($"{what}: {why}");
        }

        // A folder that isn't there (a drive that went away, a share that is down).
        NoJournal(Path.Combine(temp.Path, "gone", "repo"), "a folder that is not there");
        if (OperatingSystem.IsWindows() && !Directory.Exists(@"B:\")) NoJournal(@"B:\repo", "a drive that is not there");

        // The worktree's own file says a folder that isn't there: pruned, or written by a Git that names folders another way.
        File.WriteAllText(dotGit, "gitdir: " + (OperatingSystem.IsWindows() ? "/mnt/c/work/repo/.git/worktrees/wt" : @"C:\work\repo\.git\worktrees\wt") + "\n");
        NoJournal(worktree, "a gitdir another system wrote");
        File.WriteAllText(dotGit, "gitdir: " + Path.Combine(repo, ".git", "worktrees", "pruned").Replace('\\', '/') + "\n");
        NoJournal(worktree, "a worktree that was pruned");
        File.WriteAllText(dotGit, "not what git writes\n");
        NoJournal(worktree, "a .git file that says nothing");

        // What says where the shared folder is says nothing, or a folder that isn't there.
        File.WriteAllText(dotGit, "gitdir: " + Path.Combine(repo, ".git", "worktrees", "wt").Replace('\\', '/') + "\n");
        File.WriteAllText(Path.Combine(repo, ".git", "worktrees", "wt", "commondir"), "\n");
        NoJournal(worktree, "an empty commondir");
        File.WriteAllText(Path.Combine(repo, ".git", "worktrees", "wt", "commondir"), "../../../elsewhere\n");
        NoJournal(worktree, "a commondir that leads nowhere");
        File.WriteAllText(Path.Combine(repo, ".git", "worktrees", "wt", "commondir"), "../..\n");

        if (OperatingSystem.IsWindows())
        {
            // The file can't be read just now (another program has it to itself).
            using (new FileStream(dotGit, FileMode.Open, FileAccess.Read, FileShare.None))
                NoJournal(worktree, "a .git file that can't be read for a moment");
        }
        // Readable again, it is the one journal it always was.
        Assert.Equal(key, EngineeringJournal.ProjectKey(worktree, repo));
    }

    // ---------------------------------------------------------------- 5: what a recovery lets begin

    [Fact]
    public void After_a_recovery_a_lease_from_the_copy_is_still_its_holders_and_nothing_begins_until_the_person_has_seen_it()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        var (repair, push, run) = (FactFixtures.Intent(), FactFixtures.PushIntent(), Planned());
        var lease = Taken(journal.Acquire("repairs", "window-a", Ttl));
        Ok(journal.Reserve(repair));
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        LoseTheLastChange(journal);   // which may have been the person stopping that repair

        // The holder is alive: another window does not get its lease, and the holder still renews it.
        var other = Open(temp, new JournalClock(T0));
        Refused(JournalCode.LeaseHeld, other.Acquire("repairs", "window-b", Ttl));
        Assert.NotNull(journal.Read().State.Recovered);
        Ok(journal.Renew(lease));

        // Nothing begins: not the repair the copy still calls reserved.
        Refused(JournalCode.Recovering, Watching(journal).BeginRepair(repair.IntentId, lease));
        // The run that holds it says it was stopped, and that is what it then is.
        Ok(journal.Reconcile([Linked(repair, RepairOutcome.Stopped)]));
        Assert.Equal(RepairOutcome.Stopped, journal.Read().State.Repair(repair.IntentId)!.Outcome);

        // What is kept anew is kept, and still nothing begins until the person has seen that the journal was recovered.
        var next = repair with { IntentId = "intent-9", ChildRunId = "run9", Reservations = ["reservation-9"], Head = repair.Base, Feedback = [new FeedbackRef(FeedbackKind.Check, "900", "1")], Scope = ["docs/"] };
        var (go, again) = (Invocation(run), push with { OperationId = "operation-2" });
        Ok(journal.Reserve(next));
        Ok(journal.ReserveInvocation(go));
        Ok(journal.Prepare(again, Sender(journal)));
        Refused(JournalCode.Recovering, Watching(journal).BeginRepair(next.IntentId, lease));
        Refused(JournalCode.Recovering, journal.BeginInvocation(go.Reservation, Start(journal)));
        Assert.Contains("Acknowledge", Refused(JournalCode.Recovering, journal.Dispatching(again.OperationId, Send(journal))).Message);

        Ok(journal.Acknowledge(Acting(JournalActs.Acknowledge)));
        Ok(Watching(journal).BeginRepair(next.IntentId, lease));
        Ok(journal.BeginInvocation(go.Reservation, Start(journal)));
        Ok(journal.Dispatching(again.OperationId, AtSend(Send(journal), again)));
    }

    // ---------------------------------------------------------------- 6: a save that fails loses nothing

    private static (EngineeringJournal Journal, SeamFiles Files, byte[] Main, byte[] Copy) TwoSaves(TempFolder temp)
    {
        var files = new SeamFiles();
        var journal = Open(temp, files.Clock, files);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
        return (journal, files, File.ReadAllBytes(journal.Path), File.ReadAllBytes(journal.Path + ".bak"));
    }

    [Fact]
    public void A_save_that_fails_for_any_other_reason_leaves_the_copy_before_as_it_was()
    {
        using var temp = new TempFolder();
        var (journal, files, main, copy) = TwoSaves(temp);

        // The disk is full, the network name is gone: not a file system that can't replace, and no reason to copy anything anywhere.
        files.OnReplace = (_, _, _) => new IOException("There is not enough space on the disk.", SeamFiles.DiskFull);
        var copies = 0;
        files.OnCopy = (_, _) => { copies++; return null; };
        Refused(JournalCode.NotSaved, journal.Cursor("page", 3, "third", Any(journal)));
        Assert.Equal(0, copies);
        Assert.Equal(main, File.ReadAllBytes(journal.Path));
        Assert.Equal(copy, File.ReadAllBytes(journal.Path + ".bak"));
        Assert.Equal(["journal.json", "journal.json.bak", "journal.lock"], Names(journal));
        Assert.Equal(TimeSpan.Zero, files.Slept);   // and nothing to wait for
    }

    [Fact]
    public void Where_the_file_system_cannot_replace_the_copy_is_never_two_changes_behind_the_file()
    {
        using var temp = new TempFolder();
        var (journal, files, main, copy) = TwoSaves(temp);
        files.OnReplace = (_, _, _) => new IOException("The request is not supported.", SeamFiles.NotSupported);
        long Revision(string path) => FactFixtures.Whole(JournalState.Read(File.ReadAllText(path))).Revision;

        // The copy can't be given its name: the save fails with the file and the copy before it as they were, and nothing is left lying.
        // (Third review: the file used to be put in place first, and a copy then refused its name was left two changes behind it.)
        files.OnMove = (_, to) => to.EndsWith(".bak") ? new IOException("There is not enough space on the disk.", SeamFiles.DiskFull) : null;
        Refused(JournalCode.NotSaved, journal.Cursor("page", 3, "third", Any(journal)));
        Assert.Equal(main, File.ReadAllBytes(journal.Path));
        Assert.Equal(copy, File.ReadAllBytes(journal.Path + ".bak"));
        Assert.Equal(["journal.json", "journal.json.bak", "journal.lock"], Names(journal));

        // The move of the new file fails: the file is as it was, and the copy is that same file, whole. Nothing is left lying.
        files.OnMove = (from, _) => from.EndsWith(".tmp") ? new IOException("There is not enough space on the disk.", SeamFiles.DiskFull) : null;
        Refused(JournalCode.NotSaved, journal.Cursor("page", 3, "third", Any(journal)));
        Assert.Equal(main, File.ReadAllBytes(journal.Path));
        Assert.Equal(main, File.ReadAllBytes(journal.Path + ".bak"));
        Assert.Equal(["journal.json", "journal.json.bak", "journal.lock"], Names(journal));
        Assert.Null(Open(temp).Read().State.Recovered);   // a copy that is the file itself is no loss

        // It goes through: the file is the new one, the copy the one before it.
        files.OnMove = null;
        Ok(journal.Cursor("page", 3, "third", Any(journal)));
        Assert.Equal(main, File.ReadAllBytes(journal.Path + ".bak"));
        Assert.Equal(3, Open(temp).Read().State.Cursor("page")!.Sequence);
        Assert.Equal(["journal.json", "journal.json.bak", "journal.lock"], Names(journal));

        // That this file system can't replace was found out once, and is not tried at every save.
        var tried = files.Replaces;
        Ok(journal.Cursor("page", 4, "fourth", Any(journal)));
        Ok(journal.Cursor("page", 5, "fifth", Any(journal)));
        Assert.Equal(tried, files.Replaces);
        Assert.Null(Open(temp).Read().State.Recovered);

        // So the copy is one change behind the file at most, and what is recovered from it goes on from a revision the lost file never had.
        var last = Revision(journal.Path);
        Assert.Equal(last - 1, Revision(journal.Path + ".bak"));
        var whole = File.ReadAllBytes(journal.Path);
        File.WriteAllBytes(journal.Path, whole[..(whole.Length / 2)]);
        var recovered = Open(temp).Read().State;
        Assert.NotNull(recovered.Recovered);
        Assert.True(recovered.Revision > last);
    }

    [Fact]
    public void Each_save_writes_under_a_name_of_its_own_and_clears_up_while_it_has_the_lock()
    {
        using var temp = new TempFolder();
        var (a, b) = (new SeamFiles(), new SeamFiles());
        var (first, second) = (Open(temp, a.Clock, a), Open(temp, b.Clock, b));
        Ok(first.Cursor("page", 1, "first", Any(first)));
        Ok(second.Cursor("page", 2, "second", Any(second)));
        Ok(first.Cursor("page", 3, "third", Any(first)));
        var written = a.Written.Concat(b.Written).ToList();
        Assert.Equal(3, written.Distinct().Count());
        Assert.All(written, w => Assert.NotEqual("journal.json.tmp", Path.GetFileName(w)));
        Assert.All(written, w => Assert.EndsWith(".tmp", w));

        // A save that fails takes its own file away before it lets the lock go, and no one else's ever.
        a.OnReplace = (_, _, _) => new IOException("There is not enough space on the disk.", SeamFiles.DiskFull);
        Refused(JournalCode.NotSaved, first.Cursor("page", 4, "fourth", Any(first)));
        Assert.Equal(a.Written[^1], Assert.Single(a.Deleted).Path);
        Assert.True(a.Deleted[0].Locked);
        Assert.Equal(["journal.json", "journal.json.bak", "journal.lock"], Names(first));

        // What a writer that ended left half written is cleared by the next one, which has the lock and so knows nobody is writing it.
        File.WriteAllText(Path.Combine(first.Folder, "journal.json.0123456789abcdef.tmp"), "{ half");
        Ok(second.Cursor("page", 4, "fourth", Any(second)));
        Assert.Equal(["journal.json", "journal.json.bak", "journal.lock"], Names(first));
        Assert.All(b.Deleted, d => Assert.True(d.Locked));
    }

    [Fact]
    public void A_save_cut_off_with_the_file_under_the_copys_name_puts_it_back_and_is_no_recovery()
    {
        using var temp = new TempFolder();
        var (journal, files, main, _) = TwoSaves(temp);
        // The system moved the file to the copy's name and then could not put the new one in place...
        files.OnReplace = (_, path, backup) =>
        {
            File.Move(path, backup, overwrite: true);
            return new IOException("The replacement could not be moved; the replaced file is under the backup name.", SeamFiles.MovedToCopy);
        };
        // ...and neither can LlamaTree, for as long as a save waits.
        files.OnMove = (from, _) => from.EndsWith(".tmp") ? new UnauthorizedAccessException("Access to the path is denied.") : null;
        var refused = journal.Cursor("page", 3, "third", Any(journal));
        Assert.False(refused.Ok);
        Assert.InRange(files.Slept, JournalFiles.Wait, JournalFiles.Wait + TimeSpan.FromMilliseconds(50));

        // The journal is under its own name again, as it was, and reading it is no recovery.
        Assert.Equal(main, File.ReadAllBytes(journal.Path));
        var view = Open(temp).Read();
        Assert.Equal((null, null, 2L), (view.Problem, view.State.Recovered, view.State.Cursor("page")!.Sequence));
        Assert.DoesNotContain(Names(journal), n => n.EndsWith(".tmp"));
    }

    [Fact]
    public void When_it_cannot_be_put_back_either_what_is_left_says_the_copy_is_the_journal()
    {
        using var temp = new TempFolder();
        var (journal, files, main, _) = TwoSaves(temp);
        files.OnReplace = (_, path, backup) =>
        {
            File.Move(path, backup, overwrite: true);
            return new IOException("The replacement could not be moved; the replaced file is under the backup name.", SeamFiles.MovedToCopy);
        };
        files.OnMove = (_, _) => new UnauthorizedAccessException("Access to the path is denied.");
        Assert.False(journal.Cursor("page", 3, "third", Any(journal)).Ok);
        Assert.False(File.Exists(journal.Path));
        Assert.Equal(main, File.ReadAllBytes(journal.Path + ".bak"));
        Assert.Contains("journal.json" + JournalFiles.MovedName, Names(journal));

        // Another window, later: the copy is the journal as it stands, not a copy to recover from. Nothing is held, nothing unknown.
        var other = Open(temp);
        var view = other.Read();
        Assert.Equal((null, null, 2L, false), (view.Problem, view.State.Recovered, view.State.Cursor("page")!.Sequence, view.State.Unreconciled));
        Ok(other.Cursor("page", 3, "third", Any(other)));
        view = other.Read();
        Assert.Equal((null, null, 3L), (view.Problem, view.State.Recovered, view.State.Cursor("page")!.Sequence));
        Assert.Equal(view.State.Revision, other.Read().State.Revision);
        Assert.Equal(["journal.json", "journal.json.bak", "journal.lock"], Names(journal));
    }

    [Fact]
    public void One_change_waits_two_seconds_in_all_however_many_of_its_steps_are_kept_out()
    {
        using var temp = new TempFolder();
        var (journal, files, main, copy) = TwoSaves(temp);

        // Every read and every step of the save is refused in the way that passes: the wait is one, not one for each.
        files.OnRead = _ => new IOException("The process cannot access the file because it is being used by another process.", SeamFiles.Sharing);
        files.OnReplace = (_, _, _) => new IOException("Unable to remove the file to be replaced.", SeamFiles.NotRemoved);
        var refused = journal.Cursor("page", 3, "third", Any(journal));
        Assert.False(refused.Ok);
        Assert.InRange(files.Slept, JournalFiles.Wait, JournalFiles.Wait + TimeSpan.FromMilliseconds(50));
        output.WriteLine($"refused as {refused.Code} after {files.Slept.TotalMilliseconds:0} ms in {files.Pauses} pauses");

        // The reads come through after a second and a half: the save has the half second that is left, not two more.
        var from = files.Slept;
        files.OnRead = _ => files.Slept - from < TimeSpan.FromSeconds(1.5) ? new IOException("In use.", SeamFiles.Sharing) : null;
        Refused(JournalCode.NotSaved, journal.Cursor("page", 3, "third", Any(journal)));
        Assert.InRange(files.Slept - from, JournalFiles.Wait, JournalFiles.Wait + TimeSpan.FromMilliseconds(50));
        Assert.Equal(main, File.ReadAllBytes(journal.Path));
        Assert.Equal(copy, File.ReadAllBytes(journal.Path + ".bak"));

        // A reader is kept no longer than that either, and is told the journal couldn't be read just now, not that it is empty or damaged.
        (from, files.OnRead) = (files.Slept, _ => new IOException("In use.", SeamFiles.Sharing));
        var view = journal.Read();
        Assert.Equal(JournalCode.Busy, view.Problem);
        Assert.InRange(files.Slept - from, JournalFiles.Wait, JournalFiles.Wait + TimeSpan.FromMilliseconds(50));
    }

    [Fact]
    public async Task A_change_can_be_asked_for_off_the_callers_thread()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        // Asked from a thread of its own, as a window's is, which is kept busy until the answer is there: the work was done on another.
        var (here, there, answer) = (0, 0, (JournalAnswer?)null);
        var caller = new Thread(() =>
        {
            here = Environment.CurrentManagedThreadId;
            (answer, there) = journal.OffThread(j => (j.Cursor("page", 1, "first", Any(j)), Environment.CurrentManagedThreadId)).GetAwaiter().GetResult();
        });
        caller.Start();
        caller.Join();
        Ok(answer!);
        Assert.NotEqual(here, there);
        Assert.Equal(1, (await journal.OffThread(j => j.Read())).State.Cursor("page")!.Sequence);
    }

    // ---------------------------------------------------------------- 7: a reader decides nothing

    /// <summary>A reader that, taking no lock, catches the journal's file from two saves ago beside a copy from one save ago: a moment that is there while a writer is at work.</summary>
    private sealed class Between(byte[] stale) : JournalFiles
    {
        public bool Locked { get; private set; }
        public int Locks { get; private set; }

        public override byte[]? Read(string path) => !Locked && path.EndsWith("journal.json", StringComparison.Ordinal) ? stale : base.Read(path);

        private sealed class Let(IDisposable held, Between files) : IDisposable
        {
            public void Dispose()
            {
                files.Locked = false;
                held.Dispose();
            }
        }

        public override IDisposable? Lock(string path)
        {
            if (base.Lock(path) is not { } held) return null;
            (Locked, Locks) = (true, Locks + 1);
            return new Let(held, this);
        }
    }

    [Fact]
    public void A_reader_that_catches_the_file_behind_its_copy_asks_under_the_lock_and_reports_no_recovery()
    {
        using var temp = new TempFolder();
        var writer = Open(temp);
        var link = FactFixtures.Link();
        Ok(writer.Watch(link, WatchState.Watching, PrPolicy.Observe));
        var stale = File.ReadAllBytes(writer.Path);
        Ok(writer.Cursor("page", 1, "first", Any(writer)));
        Ok(writer.Cursor("page", 2, "second", Any(writer)));

        var files = new Between(stale);
        var reader = Open(temp, files: files, wait: TimeSpan.FromMilliseconds(200));
        var view = reader.Read();
        // What it reports is what a load under the lock found: the journal as it is, with nothing recovered and nothing held.
        Assert.Equal((null, null, 2L, WatchState.Watching), (view.Problem, view.State.Recovered, view.State.Cursor("page")!.Sequence, view.State.Watch(link.Fingerprint)!.State));
        Assert.Equal(1, files.Locks);
        // Reading wrote nothing.
        Assert.Equal(["journal.json", "journal.json.bak", "journal.lock"], Names(writer));
        Assert.Equal(Base + 3, writer.Read().State.Revision);

        // When it can't have the lock, it says it could not read just now. It never says "recovered" on its own.
        using (new OtherProcessFiles().Lock(Path.Combine(writer.Folder, EngineeringJournal.LockName)))
        {
            view = reader.Read();
            Assert.Equal((JournalCode.Busy, null), (view.Problem, view.State.Recovered));
        }
    }

    // ---------------------------------------------------------------- 8: free words

    [Theory]
    [InlineData("token is 0123456789abcdef0123456789abcdef01234567")]   // (a run of hexadecimal by itself is a commit's id or a digest, since the fourth review: a secret only right after a secret's name)
    [InlineData("Basic dXNlcjpwYXNzd29yZDEyMw==")]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----")]
    [InlineData("Cookie: _gh_sess=abc123def456")]
    [InlineData("set-cookie: user_session=abc123def456; Path=/")]
    [InlineData("dGhpcyBpcyBhIGxvbmcgYmFzZTY0IHJ1biB0aGF0IGNvdWxkIGJlIGEga2V5IG9yIGEgdG9rZW4x")]
    public void Free_words_are_not_kept_with_these_in_them(string secret)
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var (link, push, run) = (FactFixtures.Link(), FactFixtures.PushIntent(), Planned());
        var words = "GitHub said: " + secret;
        Assert.True(JournalSecrets.InWords(words));
        Ok(journal.Prepare(push, Sender(journal)));
        var sent = Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        Ok(journal.ReserveInvocation(Invocation(run)));

        foreach (var refused in new[]
                 {
                     journal.Watch(link, WatchState.Paused, PrPolicy.Observe, words),
                     journal.Settle(push.OperationId, DispatchStatus.Failed, token: sent.Token, hostAnswer: secret),
                     journal.EndInvocation("reservation-app-1", InvocationState.Interrupted, why: words),
                     journal.Abandon(push.OperationId, words, Acting(JournalActs.Abandon, push.OperationId)),
                     journal.ClearForgotten(ActionIntent.Record, words, Acting(JournalActs.ClearForgotten, ActionIntent.Record)),
                     journal.StartAfresh(words, Acting(JournalActs.StartAfresh)),
                 })
        {
            Refused(JournalCode.Sensitive, refused);
            Assert.DoesNotContain(secret, refused.Message);
        }
        Assert.DoesNotContain(secret, File.ReadAllText(journal.Path));
    }

    [Fact]
    public void Free_words_are_one_short_line_and_what_a_host_answered_is_a_status_and_a_word()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var (link, push, run) = (FactFixtures.Link(), FactFixtures.PushIntent(), Planned());
        var longer = string.Join(' ', Enumerable.Repeat("word", 101));   // 504 characters
        Ok(journal.Prepare(push, Sender(journal)));
        var sent = Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        Ok(journal.ReserveInvocation(Invocation(run)));

        Refused(JournalCode.Invalid, journal.Watch(link, WatchState.Paused, PrPolicy.Observe, "First line.\nSecond line."));
        Refused(JournalCode.Invalid, journal.Watch(link, WatchState.Paused, PrPolicy.Observe, longer));
        Refused(JournalCode.Invalid, journal.EndInvocation("reservation-app-1", InvocationState.Interrupted, why: longer));
        Refused(JournalCode.Invalid, journal.EndInvocation("reservation-app-1", InvocationState.Interrupted, why: "First line.\nSecond line."));
        Refused(JournalCode.Invalid, journal.Cursor("page", 1, new string('v', 401), Any(journal)));
        // What the host answered: a status and a short word. Not a body, not a page.
        Refused(JournalCode.Invalid, journal.Settle(push.OperationId, DispatchStatus.Failed, token: sent.Token, hostAnswer: "<html><body>Bad gateway</body></html>"));
        Refused(JournalCode.Invalid, journal.Settle(push.OperationId, DispatchStatus.Failed, token: sent.Token, hostAnswer: "{\"message\":\"Validation Failed\"}"));
        Refused(JournalCode.Invalid, journal.Settle(push.OperationId, DispatchStatus.Failed, token: sent.Token, hostAnswer: "422 " + new string('x', 100)));
        Ok(journal.Settle(push.OperationId, DispatchStatus.Failed, token: sent.Token, hostAnswer: "422 Unprocessable Entity"));
        Ok(journal.Watch(link, WatchState.Paused, PrPolicy.Observe, "offline: GitHub could not be reached. What is shown is what was last read. (2030-01-15 08:00:00Z)"));
        Ok(journal.Cursor("page", 1, new string('v', 400), Any(journal)));
    }
}

/// <summary>What the second review found of the temporary store.</summary>
public class EngineeringJournalTempStoreSecondReviewTests
{
    private static byte[] Words(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void A_clock_stepped_forward_destroys_nothing_that_is_still_within_its_time()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var store = new EngineeringTempStore(temp.Path, clock);
        var other = new EngineeringTempStore(temp.Path, clock);
        var entry = store.Put("reply-draft", Words("still wanted"), TimeSpan.FromMinutes(10));

        // The clock is set an hour on. No time has passed: nothing is handed out past the time written in it, and nothing is destroyed.
        clock.Set(T0.AddHours(1));
        Assert.Null(other.Read(entry.Id));
        Assert.Null(store.Read(entry.Id));
        Assert.Equal(0, other.Sweep() + store.Sweep());
        Assert.Single(Directory.GetFiles(store.Folder));
        // Put right, it is there for as long as it was to be.
        clock.Set(T0);
        Assert.Equal("still wanted", Encoding.UTF8.GetString(other.Read(entry.Id)!));
        Assert.Equal("still wanted", Encoding.UTF8.GetString(store.Read(entry.Id)!));

        // Its time really passes: gone, for the one that counted the time and for the one that watched it.
        clock.Pass(TimeSpan.FromMinutes(10));
        Assert.Null(other.Read(entry.Id));
        Assert.Empty(Directory.GetFiles(store.Folder));

        // An entry nobody here watched, a whole day past its time by the only clock there is: cleared out.
        var old = store.Put("reply-draft", Words("x"), TimeSpan.FromMinutes(10));
        var late = new EngineeringTempStore(temp.Path, clock);
        clock.Set(old.ExpiresAt + EngineeringTempStore.MaxLifetime);
        Assert.Null(late.Read(old.Id));
        Assert.Empty(Directory.GetFiles(store.Folder));
    }

    [Fact]
    public void A_store_inside_another_worktree_of_its_repository_is_inside_a_checkout()
    {
        using var temp = new TempFolder();
        var (repo, worktree) = (Path.Combine(temp.Path, "repo"), Path.Combine(temp.Path, "second"));
        var admin = Path.Combine(repo, ".git", "worktrees", "second");
        Directory.CreateDirectory(admin);
        Directory.CreateDirectory(Path.Combine(worktree, "data"));
        File.WriteAllText(Path.Combine(admin, "commondir"), "../..\n");
        File.WriteAllText(Path.Combine(admin, "gitdir"), Path.Combine(worktree, ".git").Replace('\\', '/') + "\n");
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + admin.Replace('\\', '/') + "\n");
        var clock = new JournalClock(T0);

        Assert.Equal([JournalPaths.Final(repo), JournalPaths.Final(worktree)], JournalPaths.WorkTrees(repo).Order(StringComparer.OrdinalIgnoreCase));
        // The store serves the first checkout, and its data folder is in the second: as much a place where work is done.
        var store = new EngineeringTempStore(Path.Combine(worktree, "data"), clock, repository: repo);
        Assert.Contains("inside", Assert.Throws<InvalidOperationException>(() => store.Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1))).Message);
        Assert.False(Directory.Exists(store.Folder));
        // And the other way round.
        var back = new EngineeringTempStore(Path.Combine(repo, "data"), clock, repository: worktree);
        Assert.Throws<InvalidOperationException>(() => back.Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1)));
        Assert.NotNull(new EngineeringTempStore(Path.Combine(temp.Path, "apart"), clock, repository: worktree).Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1)));
    }

    private sealed class NoRoom : JournalFiles
    {
        public bool Fail { get; set; }
        public override void Replace(string temp, string path, string? backup)
        {
            if (Fail) throw new IOException("There is not enough space on the disk.");
            base.Replace(temp, path, backup);
        }
    }

    [Fact]
    public void A_put_that_fails_leaves_nothing_half_written_and_what_a_closed_window_left_is_cleared_on_opening()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var files = new NoRoom();
        var store = new EngineeringTempStore(temp.Path, clock, files);
        store.Put("reply-draft", Words("kept"), TimeSpan.FromMinutes(10));
        files.Fail = true;
        Assert.Throws<IOException>(() => store.Put("reply-draft", Words("the words of a reply"), TimeSpan.FromMinutes(10)));
        Assert.Single(Directory.GetFiles(store.Folder));
        files.Fail = false;

        // A window that ended in the middle of a put, a few minutes ago, and an entry long past its time.
        var left = Path.Combine(store.Folder, new string('a', 32) + ".entry.tmp");
        File.WriteAllText(left, "{ half");
        File.SetLastWriteTimeUtc(left, DateTime.UtcNow.AddMinutes(-5));
        var fresh = Path.Combine(store.Folder, new string('b', 32) + ".entry.tmp");
        File.WriteAllText(fresh, "{ half");   // someone is writing this one now
        clock.Set(T0.AddDays(3));
        clock.Pass(TimeSpan.FromDays(3));

        // The next window clears up as soon as it is used, without being asked to.
        var next = new EngineeringTempStore(temp.Path, clock);
        Assert.Null(next.Find(new string('c', 32)));
        Assert.Equal([Path.GetFileName(fresh)], Directory.GetFiles(store.Folder).Select(Path.GetFileName));
    }
}
