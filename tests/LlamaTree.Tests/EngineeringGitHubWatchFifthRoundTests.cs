using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// The watch on the journal after its fifth round: what the person does is one value for one act and one change;
/// unlinking, with or without forgetting, is one change that takes the cursors with it; a watch first kept after
/// the journal was lost is held for the person and nothing is read for it; a watched link's cursors say whose they
/// are; and a window that does not show the secret the lease's name was taken with reads nothing.
/// </summary>
public sealed partial class EngineeringGitHubWatchTests
{
    [Fact]
    public async Task After_the_journal_was_lost_a_watch_is_held_for_the_person_and_nothing_is_read_for_it_until_the_person_sets_it_going()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        Ended(PauseBy(watch), PrWatchState.Paused, PrWatchReason.ByPerson);
        var lost = Journals.Open(data, clock);
        File.Delete(lost.Path);
        File.Delete(lost.Path + ".bak");
        var asked = scene.GitHub.Seen.Count;

        // A window that starts reads its links. The journal does not know the person had paused this one: it keeps it held, and says so.
        var next = Watch(window: "window-2");
        var held = next.Start();
        Ended(held, PrWatchState.Paused, PrWatchReason.WatchesLost);
        Assert.Contains("lost", held.Why);
        Assert.Equal((WatchState.Held, true, WatchHeld.LostJournal), (Kept()!.State, Kept()!.PersonOnly, Kept()!.Held));
        clock.Pass(TimeSpan.FromMinutes(2));
        Ended(await next.RefreshAsync(manual: true).WaitAsync(Soon), PrWatchState.Paused, PrWatchReason.WatchesLost);
        Ended(next.Resume(), PrWatchState.Paused, PrWatchReason.WatchesLost);
        Ended(Watch(window: "window-3").Start(), PrWatchState.Paused, PrWatchReason.WatchesLost);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        Assert.Contains(PrWatchReason.WatchesLost, PrWatchReason.PersonOnly);

        // Only the person sets it going.
        Watching(ResumeBy(next));
        Assert.Equal((WatchState.Watching, false, (string?)null), (Kept()!.State, Kept()!.PersonOnly, Kept()!.Held));
        Assert.NotNull((await next.RefreshAsync(manual: true).WaitAsync(Soon)).Snapshot);
        Assert.True(scene.GitHub.Seen.Count > asked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unlinking_is_one_change_in_the_journal_that_takes_the_cursors_with_it_and_forgetting_is_the_same_one(bool forget)
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        var journal = Journals.Open(data, clock);
        // A watched link's cursors say whose they are: its pages and its counting.
        var cursors = journal.Read().State.Cursors;
        Assert.Equal(2, cursors.Count);
        Assert.All(cursors, c => Assert.Equal(Link.Fingerprint, c.Link));
        var before = journal.Read().State.Revision;

        var ended = UnlinkBy(watch, forget);

        var after = journal.Read().State;
        Assert.Equal(before + 1, after.Revision);
        Assert.Empty(after.Cursors);
        Assert.Null(ended.NotKept);
        if (forget)
        {
            Ended(ended, PrWatchState.Stopped, PrWatchReason.Forgotten);
            Assert.Null(after.Watch(Link.Fingerprint));
            Assert.True(after.WatchForgotten(Link.Fingerprint));
            // Nothing that runs by itself keeps it again; the person linking it again does.
            Ended(Watch(window: "window-2").Start(), PrWatchState.Stopped, PrWatchReason.Forgotten);
            Assert.Equal(PrWatchState.Watching, RelinkBy(Watch(window: "window-3")).State);
            Assert.Equal(WatchState.Watching, Kept()!.State);
        }
        else
        {
            Ended(ended, PrWatchState.Stopped, PrWatchReason.Unlinked);
            var kept = after.Watch(Link.Fingerprint)!;
            Assert.Equal((WatchState.Stopped, ReferenceActor.Person), (kept.State, kept.By));
            Assert.StartsWith("unlinked:", kept.Why);
        }
        Assert.Empty(Directory.GetFiles(new EngineeringTempStore(data.Path, clock).Folder, "*.entry"));
    }

    [Fact]
    public void What_the_person_did_is_one_value_for_one_act_and_one_change()
    {
        var watch = Watch();
        Watching(watch.Start());

        // Used once.
        var pause = Did(watch, PrActs.Pause);
        Assert.Null(watch.Pause(pause).NotKept);
        Watching(ResumeBy(watch));
        Assert.Equal(JournalCode.PersonActSpent, watch.Pause(pause).NotKept);
        Assert.Equal(WatchState.Watching, Kept()!.State);
        Watching(ResumeBy(watch));

        // Good for two minutes by the journal's clock.
        var old = Did(watch, PrActs.Pause);
        clock.Pass(TimeSpan.FromMinutes(3));
        Assert.Equal(JournalCode.PersonActSpent, watch.Pause(old).NotKept);
        Assert.Equal(WatchState.Watching, Kept()!.State);
        Watching(ResumeBy(watch));

        // Of the act it names, and of no other: the watch refuses it before anything is written.
        Assert.Throws<ArgumentException>(() => watch.Pause(Did(watch, PrActs.Resume)));
        Assert.Throws<ArgumentException>(() => watch.Unlink(Did(watch, PrActs.Pause)));
        Assert.Throws<ArgumentException>(() => watch.SetPolicy(Did(watch, PrActs.Policy, PrPolicy.Off), PrPolicy.RepairLocally));
        Assert.Throws<ArgumentException>(() => watch.Asks("merge"));
        var ask = watch.Asks(PrActs.Pause);
        Assert.Throws<ArgumentException>(() => PrPersonAct.ByThePerson(Journals.Acting(JournalActs.Watch, JournalActs.WatchTo(Link.Fingerprint, WatchState.Watching, PrPolicy.Observe), clock), ask));
        Assert.Equal((JournalActs.SetState, JournalActs.StateOf(Link.Fingerprint, WatchState.Paused)), (ask.Act, ask.Subject));
        Assert.Equal((JournalActs.EndWatch, JournalActs.Ending(Link.Fingerprint, true)), (watch.Asks(PrActs.Forget).Act, watch.Asks(PrActs.Forget).Subject));
        Assert.Equal(JournalActs.PolicyOf(Link.Fingerprint, PrPolicy.Off), watch.Asks(PrActs.Policy, PrPolicy.Off).Subject);
    }

    [Fact]
    public void A_pause_and_a_resume_are_kept_whatever_another_window_made_of_the_policy_meanwhile_and_leave_it_as_it_is()
    {
        var watch = Watch();
        Watching(watch.Start());
        // Since the journal's SetWatchState: the click names the link and the state, not the policy.
        var pause = Did(watch, PrActs.Pause);
        Assert.Equal((JournalActs.SetState, JournalActs.StateOf(Link.Fingerprint, WatchState.Paused), (string?)null), (pause.Ask.Act, pause.Ask.Subject, pause.Ask.Policy));
        // In another window the person allows the watch more, between the click here and its writing.
        PolicyBy(Watch(window: "window-2"), PrPolicy.RepairLocally);

        var paused = watch.Pause(pause);

        Ended(paused, PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Null(paused.NotKept);
        Assert.Equal((WatchState.Paused, PrPolicy.RepairLocally, ReferenceActor.Person), (Kept()!.State, Kept()!.Policy, Kept()!.By));

        var resume = Did(watch, PrActs.Resume);
        Assert.Equal((JournalActs.SetState, JournalActs.StateOf(Link.Fingerprint, WatchState.Watching), (string?)null), (resume.Ask.Act, resume.Ask.Subject, resume.Ask.Policy));
        PolicyBy(Watch(window: "window-2"), PrPolicy.Observe);
        Watching(watch.Resume(resume));
        Assert.Equal((WatchState.Watching, PrPolicy.Observe), (Kept()!.State, Kept()!.Policy));
        // Linking again is still a whole keep, of the policy the journal has.
        Assert.Equal((JournalActs.Watch, JournalActs.WatchTo(Link.Fingerprint, WatchState.Watching, PrPolicy.Observe)), (watch.Asks(PrActs.Relink).Act, watch.Asks(PrActs.Relink).Subject));
    }

    [Fact]
    public void Forgetting_a_watch_the_journal_never_kept_is_remembered_and_shown_as_forgotten()
    {
        // A window that does not hold the lease keeps nothing by itself.
        Assert.Null(new PullRequestWatchOwner(Journals.Open(data, clock), "window-1").Take());
        var watch = Watch(window: "window-2");
        watch.Start();
        Assert.Null(Kept());

        var ended = UnlinkBy(watch, forget: true);

        Ended(ended, PrWatchState.Stopped, PrWatchReason.Forgotten);
        Assert.Null(ended.NotKept);
        Assert.True(Journals.Open(data, clock).Read().State.WatchForgotten(Link.Fingerprint));
        Ended(Watch(window: "window-1").Start(), PrWatchState.Stopped, PrWatchReason.Forgotten);
    }

    [Theory]
    [InlineData(WatchHeld.LostJournal, false, PrWatchReason.WatchesLost)]
    [InlineData(WatchHeld.Recovered, true, PrWatchReason.Held)]
    [InlineData(null, true, PrWatchReason.WatchesLost)]
    [InlineData(null, false, PrWatchReason.Held)]
    public void Why_a_watch_is_held_is_what_the_journal_says_and_only_an_older_entry_is_told_by_its_mark(string? held, bool personOnly, string reason) =>
        Assert.Equal(reason, PullRequestWatch.HeldAs(new WatchEntry(Link, WatchState.Held, PrPolicy.Observe, "held", null, personOnly, held)));

    [Fact]
    public async Task A_window_that_does_not_show_the_secret_the_leases_name_was_taken_with_reads_nothing_and_says_why()
    {
        var host = new PullRequestWatchOwner(Journals.Open(data, clock), "window-1", secret: "made-at-random-by-the-host-0123456789");
        Assert.Null(host.Take());
        Assert.Equal(JournalLeases.Watcher, PullRequestWatchOwner.LeaseName);

        var watch = Watch(window: "window-2");
        var status = watch.Start();
        // Said for what it is and for what the person does about it: nothing is wrong with the journal, nothing was to be kept, and no call is named.
        Ended(status, PrWatchState.Paused, PrWatchReason.OtherSecret);
        Assert.Null(status.NotKept);
        Assert.Contains("the person takes the reading over", status.Why);
        foreach (var untrue in new[] { "can't be read", "This holds for this window only", "ResetLease", "lease", "secret" }) Assert.DoesNotContain(untrue, status.Why);
        Assert.DoesNotContain(PrWatchReason.OtherSecret, PrWatchReason.PersonOnly);
        clock.Pass(TimeSpan.FromMinutes(30));
        var still = await watch.RefreshAsync(manual: true).WaitAsync(Soon);
        Assert.Empty(scene.GitHub.Seen);
        Assert.Equal((PrWatchReason.OtherSecret, status.StoppedAt), (still.Reason, still.StoppedAt));

        // The person takes the reading over, and the window that had it lets go: this watch then goes on by itself, at its next refresh, with no word from the host.
        Journals.Ok(Journals.Open(data, clock).ResetLease(JournalLeases.Watcher, Journals.Acting(JournalActs.ResetLease, JournalLeases.Watcher, clock)));
        host.Release();
        clock.Pass(TimeSpan.FromMinutes(2));
        var read = await watch.RefreshAsync().WaitAsync(Soon);
        if (read.State == PrWatchState.Watching && read.Freshness != PrFreshness.Current) read = await watch.RefreshAsync(manual: true).WaitAsync(Soon);
        Watching(read);
        Assert.Equal(PrFreshness.Current, read.Freshness);
    }
}
