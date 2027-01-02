using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// What a review of the watch on the journal after its fourth round found: what a watch asked is not given back
/// however often a reading is cut short, but for what a window that dies had not written; turning a watch off that
/// the person paused shows what the journal has; a pause in a window that has not heard of an unlinking does not undo
/// it; and a journal that can no longer be gone by ends the reading under way.
/// </summary>
public sealed partial class EngineeringGitHubWatchTests
{
    private string? Counter() => Journals.Open(data, clock).Read().State.Cursors.FirstOrDefault(c => c.Name.StartsWith("github.watch."))?.Value;

    // ---- 1: what was asked and not yet written is written with the first write the journal takes ----

    [Fact]
    public async Task What_readings_cut_short_by_another_windows_pause_asked_is_written_once_the_watch_is_set_going_again()
    {
        var first = Watch(out var owner);
        first.Start();
        await first.RefreshAsync();
        var whole = scene.GitHub.Seen.Count;
        var other = Watch(window: "window-2");
        other.Start();
        var written = whole;
        for (var cut = 1; cut <= 3; cut++)
        {
            var done = false;
            scene.Before = path =>
            {
                if (done || !path.Contains("/reviews")) return;
                done = true;
                PauseBy(other);
            };
            Ended(await first.RefreshAsync(manual: true).WaitAsync(Soon), PrWatchState.Paused, PrWatchReason.ByPerson);
            scene.Before = null;
            Assert.Equal(scene.GitHub.Seen.Count, first.Requests);
            // While the person's pause stands the journal keeps nothing of a reading for the watch, but what was asked it counts (since its seventh round).
            Assert.True(scene.GitHub.Seen.Count > written);
            Assert.StartsWith($"v2 {scene.GitHub.Seen.Count} ", Counter());
            if (cut == 3) break;

            // The person sets it going again in the other window, and this one takes that up: what it asked meanwhile is written at once.
            ResumeBy(other);
            Watching(first.Sync());
            written = scene.GitHub.Seen.Count;
            Assert.StartsWith($"v2 {written} ", Counter());
        }
        var asked = scene.GitHub.Seen.Count;
        first.Shutdown();
        owner!.Release();

        // A window that ends while the pause stands loses nothing of what it asked: the reading that pause cut short is counted too.
        var next = Watch(window: "window-3");
        next.Start();
        ResumeBy(next);
        Assert.Equal(asked, next.Requests);
        Assert.True(asked > written && whole > 0);
    }

    [Fact]
    public async Task A_window_that_has_the_lease_again_adds_what_it_asked_and_had_not_written_to_what_the_journal_counts_now()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        var whole = scene.GitHub.Seen.Count;
        var two = Journals.Open(data, clock);
        JournalLease? theirs = null;
        var taken = false;
        scene.Before = path =>
        {
            if (taken || !path.Contains("/statuses")) return;
            taken = true;
            Assert.Equal(JournalCode.LeaseHeld, two.Acquire(PullRequestWatchOwner.LeaseName, "window-2", TimeSpan.FromMinutes(10)).Code);
            clock.Pass(TimeSpan.FromMinutes(11));
            theirs = two.Acquire(PullRequestWatchOwner.LeaseName, "window-2", TimeSpan.FromMinutes(10)).Lease;
        };
        Watching(await watch.RefreshAsync(manual: true).WaitAsync(Soon), PrWatchReason.NotOwner);
        scene.Before = null;
        Assert.NotNull(theirs);
        var cut = scene.GitHub.Seen.Count - whole;
        Assert.True(cut > 0);
        Assert.Equal(scene.GitHub.Seen.Count, watch.Requests);

        // The other window read for the watch meanwhile: it asked eight times and wrote that, knowing nothing of what the first had not written. Then it went.
        var counter = two.Read().State.Cursors.Single(c => c.Name.StartsWith("github.watch."));
        Assert.StartsWith($"v2 {whole} ", counter.Value);
        Assert.True(two.Cursor(counter.Name, counter.Sequence + 1, $"v2 {whole + 8} 0 - -", new JournalWrite(Under: theirs, Watch: Link.Fingerprint)).Ok);
        Assert.True(two.Release(theirs!).Ok);

        // The first has the lease again: what it had not written is added to what the journal counts, and the sum is written with its next write.
        clock.Pass(TimeSpan.FromSeconds(61));
        Watching(await watch.RefreshAsync());
        var all = scene.GitHub.Seen.Count + 8;
        Assert.Equal(all, watch.Requests);
        Assert.StartsWith($"v2 {all} ", Counter());
    }

    // ---- 2: turned off while the person's pause stands ----

    [Fact]
    public async Task A_watch_the_person_paused_and_then_turned_off_shows_what_the_journal_has_and_says_the_stop_was_not_kept()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        Ended(PauseBy(watch), PrWatchState.Paused, PrWatchReason.ByPerson);

        var off = PolicyBy(watch, PrPolicy.Off);

        // The policy is kept. The stop is not the host's to make on a watch the person paused: the watch stands as the journal has it, and says so.
        Assert.Equal((PrWatchState.Paused, PrWatchReason.ByPerson, PrPolicy.Off, JournalCode.PausedByPerson), (off.State, off.Reason, off.Policy, off.NotKept));
        Assert.Equal((WatchState.Paused, ReferenceActor.Person, PrPolicy.Off), (Kept()!.State, Kept()!.By, Kept()!.Policy));
        // Another window, and this one started again, show the same.
        Ended(Watch(window: "window-2").Start(), PrWatchState.Paused, PrWatchReason.ByPerson);
        // Nothing is read under it, whoever asks.
        var asked = scene.GitHub.Seen.Count;
        watch.Resume();
        clock.Pass(TimeSpan.FromMinutes(5));
        await watch.RefreshAsync(manual: true);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
    }

    // ---- 3: a pause where the unlinking has not been heard of ----

    [Fact]
    public async Task A_pause_in_a_window_that_has_not_heard_the_pull_request_was_unlinked_leaves_it_unlinked()
    {
        var stale = Watch();
        stale.Start();
        await stale.RefreshAsync();
        var other = Watch(window: "window-2");
        other.Start();
        Ended(UnlinkBy(other), PrWatchState.Stopped, PrWatchReason.Unlinked);
        var why = Kept()!.Why;

        var paused = PauseBy(stale);

        Ended(paused, PrWatchState.Stopped, PrWatchReason.Unlinked);
        Assert.Null(paused.NotKept);
        Assert.Equal((WatchState.Stopped, ReferenceActor.Person, why), (Kept()!.State, Kept()!.By, Kept()!.Why));
    }

    // ---- 5: a journal that can no longer be gone by, in the middle of a reading ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_journal_that_is_found_damaged_in_the_middle_of_a_reading_ends_the_reading_at_its_next_renewal_or_write(bool timeToRenew)
    {
        var watch = Watch();
        watch.Start();
        var first = await watch.RefreshAsync();
        var journal = Journals.Open(data, clock);
        var done = false;
        var asked = 0;
        scene.Before = path =>
        {
            if (done || !path.Contains("/statuses")) return;
            done = true;
            File.WriteAllText(journal.Path, "{ not a journal");
            File.WriteAllText(journal.Path + ".bak", "{ nor is this");
            if (timeToRenew) clock.Pass(TimeSpan.FromSeconds(31));
            asked = scene.GitHub.Seen.Count;
        };

        var ended = await watch.RefreshAsync(manual: true).WaitAsync(Soon);

        Assert.True(done);
        // Nothing is watched under a journal that can't be read: paused for that, with what was last read whole still shown and said to be old.
        Ended(ended, PrWatchState.Paused, PrWatchReason.Journal);
        Assert.Equal((1L, first.Snapshot!.Fingerprint, PrFreshness.Stale), (ended.Sequence, ended.Snapshot!.Fingerprint, ended.Freshness));
        // With a renewal due, nothing more was asked.
        if (timeToRenew) Assert.Equal(asked, scene.GitHub.Seen.Count);
        var after = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromMinutes(5));
        await watch.RefreshAsync(manual: true);
        Assert.Equal(after, scene.GitHub.Seen.Count);
    }
}
