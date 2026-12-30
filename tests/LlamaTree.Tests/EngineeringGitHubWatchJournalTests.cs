using System.Net;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// The watch against the journal as it is after its second review: the person pauses and stops without the lease and
/// the window that reads finds out at its next renewal or write for the watch; a journal that can't be read just now
/// is asked again and pauses nothing; a watch is first kept with no more than leave to observe; a journal there is
/// none of now pauses the watch for that; and a check of the link is counted by what it sent.
/// </summary>
public sealed partial class EngineeringGitHubWatchTests
{
    /// <summary>Files that can't be read, or whose lock can't be had, while a test says so.</summary>
    private sealed class BusyFiles : JournalFiles
    {
        public bool Unreadable, Locked;

        public override byte[]? Read(string path) => Unreadable ? throw new IOException("The file is open in another process.") : base.Read(path);
        public override IDisposable? Lock(string path) => Locked ? null : base.Lock(path);
    }

    private PullRequestWatch WatchOn(PullRequestWatchOwner owner, PullRequestWatchOptions? options = null)
    {
        var client = new GitHubClient(scene.GitHub, credentials, clock);
        options ??= new();
        if (manualEvery is { } every) options = options with { ManualEvery = every };
        return new PullRequestWatch(Link, new LinkedPullRequest(new PullRequestLinker(client), new PrLocal(repo.Root, "main", "repo-identity-1", "run1")),
            new GitHubReads(client, new JournalPageStore(owner, new EngineeringTempStore(data.Path, clock)), null, GitHubHostSecret.Kept(data.Path)), options, owner, clock, () => 0.5);
    }

    // ---- a journal that can't be read just now ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_journal_that_is_busy_is_asked_again_when_a_reading_is_next_due_and_pauses_nothing(bool onlyTheLock)
    {
        var files = new BusyFiles();
        var owner = new PullRequestWatchOwner(Journals.Open(data, clock, files, TimeSpan.FromMilliseconds(30)), "window-1");
        var watch = WatchOn(owner);
        void Busy(bool busy) => (files.Unreadable, files.Locked) = (busy && !onlyTheLock, busy && onlyTheLock);

        Busy(true);
        var waiting = watch.Start();
        Watching(waiting, PrWatchReason.JournalBusy);
        Assert.Equal(Now + TimeSpan.FromSeconds(60), waiting.NextRefreshAt);
        Watching(await watch.RefreshAsync(manual: true).WaitAsync(Soon), PrWatchReason.JournalBusy);
        Assert.Empty(scene.GitHub.Seen);

        Busy(false);
        var read = await watch.RefreshAsync(manual: true).WaitAsync(Soon);
        Watching(read);
        Assert.Equal(PrFreshness.Current, read.Freshness);

        // Busy again when the next reading is due: nothing is asked, what was read stays, and the watch is not paused.
        Busy(true);
        clock.Pass(TimeSpan.FromSeconds(61));
        var asked = scene.GitHub.Seen.Count;
        var again = await watch.RefreshAsync().WaitAsync(Soon);
        Watching(again, PrWatchReason.JournalBusy);
        Assert.Equal((asked, read.Snapshot!.Fingerprint, PrFreshness.Stale), (scene.GitHub.Seen.Count, again.Snapshot!.Fingerprint, again.Freshness));

        // And it is not kept out by its own lease afterwards.
        Busy(false);
        clock.Pass(TimeSpan.FromSeconds(61));
        var back = await watch.RefreshAsync().WaitAsync(Soon);
        Watching(back);
        Assert.Equal((PrFreshness.Current, 2L, "window-1"), (back.Freshness, back.Sequence, Journal().Read().State.Leases.Single().Holder));
    }

    // ---- a journal there is none of now ----

    [Fact]
    public async Task A_journal_there_is_none_of_now_pauses_the_watch_for_that_and_the_host_sets_it_going_once_there_is_one()
    {
        var there = false;
        var owner = new PullRequestWatchOwner(() => there ? Journals.Open(data, clock) : throw new JournalUnavailableException("The repository's folder can't be reached."), "window-1");
        var watch = WatchOn(owner);

        Assert.Equal(JournalCode.Unavailable, PrWatchReason.JournalUnavailable);
        Ended(watch.Start(), PrWatchState.Paused, PrWatchReason.JournalUnavailable);
        await watch.RefreshAsync(manual: true).WaitAsync(Soon);
        Ended(watch.Resume(), PrWatchState.Paused, PrWatchReason.JournalUnavailable);
        Assert.NotNull(PauseBy(watch).NotKept);
        Assert.Empty(scene.GitHub.Seen);

        there = true;
        Watching(ResumeBy(watch));
        Assert.Equal(PrFreshness.Current, (await watch.RefreshAsync().WaitAsync(Soon)).Freshness);
        Assert.Equal(WatchState.Watching, Kept()!.State);
    }

    // ---- what the person does without the lease, in the middle of a reading ----

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task What_the_person_does_in_another_window_ends_a_reading_under_way_at_its_next_renewal_or_write_and_the_lease_stays(bool unlink, bool timeToRenew)
    {
        var reader = Watch(out var owner);
        reader.Start();
        var other = Watch(window: "window-2");
        Watching(other.Start(), PrWatchReason.NotOwner);
        var done = false;
        var asked = 0;
        scene.Before = path =>
        {
            if (done || !path.Contains("/statuses")) return;
            done = true;
            var acted = unlink ? UnlinkBy(other) : PauseBy(other);
            Assert.Null(acted.NotKept);
            if (timeToRenew) clock.Pass(TimeSpan.FromSeconds(31));
            asked = scene.GitHub.Seen.Count;
        };

        var ended = await reader.RefreshAsync(manual: true).WaitAsync(Soon);

        Assert.True(done);
        Ended(ended, unlink ? PrWatchState.Stopped : PrWatchState.Paused, unlink ? PrWatchReason.Unlinked : PrWatchReason.ByPerson);
        // Nothing of the reading is shown or kept, and with a renewal due nothing more was asked.
        Assert.Null(ended.Snapshot);
        var cursors = Journal().Read().State.Cursors;
        Assert.DoesNotContain(cursors, c => c.Name.StartsWith("github.pages."));
        // Unlinked, nothing of it is named any more. Paused, the journal keeps nothing of the reading, and the count of what was asked it does keep.
        if (unlink) Assert.Empty(cursors);
        else Assert.StartsWith($"v2 {scene.GitHub.Seen.Count} ", Assert.Single(cursors).Value);
        Assert.Equal(scene.GitHub.Seen.Count, reader.Requests);
        if (timeToRenew) Assert.Equal(asked, scene.GitHub.Seen.Count);
        // The lease is the reading window's still: it reads the project's other pull requests.
        Assert.NotNull(owner!.Lease);
        Assert.Equal("window-1", Journal().Read().State.Leases.Single().Holder);
        var kept = Kept()!;
        Assert.Equal((unlink ? WatchState.Stopped : WatchState.Paused, ReferenceActor.Person), (kept.State, kept.By));
        Assert.True(kept.Why!.Length <= JournalState.MaxWhy && !kept.Why.Contains('\n'));
        // And it stays so until the person says otherwise.
        clock.Pass(TimeSpan.FromMinutes(2));
        var after = scene.GitHub.Seen.Count;
        await reader.RefreshAsync(manual: true).WaitAsync(Soon);
        reader.Resume();
        Assert.Equal(after, scene.GitHub.Seen.Count);
        if (!unlink)
        {
            Watching(ResumeBy(reader));
            Assert.Equal(PrFreshness.Current, (await reader.RefreshAsync(manual: true).WaitAsync(Soon)).Freshness);
            // Set going again, the count is written with the next write the journal takes: all of it, the reading the pause cut short too.
            Assert.Matches($"^v2 {scene.GitHub.Seen.Count} 0 - credential-[0-9a-f]{{16}}$", Journal().Read().State.Cursors.Single(c => c.Name.StartsWith("github.watch.")).Value);
        }
    }

    // ---- what is cleared when a pull request is unlinked ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unlinked_the_cursors_of_a_pull_request_are_removed_from_the_journal_whichever_window_the_person_did_it_in(bool inTheOtherWindow)
    {
        var reader = Watch(out var owner);
        reader.Start();
        await reader.RefreshAsync();
        var other = Watch(window: "window-2");
        other.Start();
        Assert.Equal(2, Journal().Read().State.Cursors.Count);   // the pages and the count

        Ended(UnlinkBy((inTheOtherWindow ? other : reader)), PrWatchState.Stopped, PrWatchReason.Unlinked);

        // At once, as the person's, whoever holds the lease: nothing is left for the reading window to clear, and nothing "names nothing".
        Assert.Empty(Journal().Read().State.Cursors);
        Assert.Empty(Directory.GetFiles(new EngineeringTempStore(data.Path, clock).Folder, "*.entry"));
        clock.Pass(TimeSpan.FromMinutes(2));
        var asked = scene.GitHub.Seen.Count;
        Ended(await reader.RefreshAsync(manual: true).WaitAsync(Soon) is { State: PrWatchState.Stopped } stopped ? stopped : reader.Sync(), PrWatchState.Stopped, PrWatchReason.Unlinked);
        reader.Shutdown();
        Assert.Equal((asked, 0, "window-1"), (scene.GitHub.Seen.Count, Journal().Read().State.Cursors.Count, owner!.Lease?.Holder));
    }

    [Fact]
    public async Task A_cursor_that_names_nothing_from_before_cursors_could_be_removed_is_read_as_nothing()
    {
        var journal = Journal();
        // Kept by the person: since the journal's seventh round nobody else keeps a cursor under no lease.
        Journals.Ok(journal.Cursor(JournalPageStore.CursorName(Link.Fingerprint), 5, "v1 none none", Journals.AsPerson(JournalActs.Cursor, JournalPageStore.CursorName(Link.Fingerprint), clock)));
        Journals.Ok(journal.Cursor("github.watch." + Link.Fingerprint.Replace(':', '.'), 3, "v1 0 0 -", Journals.AsPerson(JournalActs.Cursor, "github.watch." + Link.Fingerprint.Replace(':', '.'), clock)));

        var watch = Watch();
        Watching(watch.Start());
        var read = await watch.RefreshAsync();

        Assert.Equal((PrFreshness.Current, 6L), (read.Freshness, read.Sequence));
        Assert.Equal(scene.GitHub.Seen.Count, watch.Requests);
        Assert.Empty(scene.Conditional.Where(p => !p.EndsWith("/pulls/7")));
    }

    // The journal keeps nothing of a reading for a watch the person paused, but the count of what was asked it does keep (since its
    // seventh round): paused in the window that reads or from another, a restart has all that the reading the pause cut short asked.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task What_a_watch_asked_is_counted_over_a_restart_whichever_window_the_person_paused_it_in_and_whether_or_not_the_window_was_closed_in_order(bool pausedHere, bool closedInOrder)
    {
        var first = Watch(out var owner);
        first.Start();
        await first.RefreshAsync();
        var whole = scene.GitHub.Seen.Count;
        var other = Watch(window: "window-2");
        other.Start();
        var done = false;
        scene.Before = path =>
        {
            if (done || !path.Contains("/reviews")) return;
            done = true;
            PauseBy((pausedHere ? first : other));
        };
        Ended(await first.RefreshAsync(manual: true).WaitAsync(Soon), PrWatchState.Paused, PrWatchReason.ByPerson);
        var asked = scene.GitHub.Seen.Count;
        Assert.True(asked > whole);
        Assert.Equal(asked, first.Requests);   // in the window that asked, nothing is lost
        // The count was written when the reading ended, not by an orderly end: a window that is simply gone has lost nothing either.
        Assert.StartsWith($"v2 {asked} ", Journal().Read().State.Cursors.Single(c => c.Name.StartsWith("github.watch.")).Value);
        if (closedInOrder) first.Shutdown();
        owner!.Release();

        var next = Watch(new PullRequestWatchOptions { MaxRequests = asked }, window: "window-3");
        Ended(next.Start(), PrWatchState.Paused, PrWatchReason.ByPerson);
        Watching(ResumeBy(next));
        Assert.Equal(asked, next.Requests);
        Ended(await next.RefreshAsync(manual: true).WaitAsync(Soon), PrWatchState.Stopped, PrWatchReason.BudgetExhausted);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
    }

    // ---- how much a watch is first kept with ----

    [Fact]
    public async Task A_watch_is_first_kept_with_leave_to_observe_whatever_the_window_allows_and_the_person_gives_more()
    {
        var watch = Watch(new PullRequestWatchOptions { Policy = PrPolicy.RepairLocally });

        Watching(watch.Start());
        Assert.Equal((PrPolicy.Observe, PrPolicy.Observe, WatchState.Watching), (watch.Status.Policy, Kept()!.Policy, Kept()!.State));
        Assert.Equal(PrFreshness.Current, (await watch.RefreshAsync()).Freshness);

        var raised = PolicyBy(watch, PrPolicy.RepairLocally);
        Assert.Null(raised.NotKept);
        Assert.Equal((PrPolicy.RepairLocally, PrPolicy.RepairLocally), (raised.Policy, Kept()!.Policy));
        // More than this window allows is kept, and is not had here.
        var more = PolicyBy(watch, PrPolicy.PublishRepairs);
        Assert.Equal((PrPolicy.RepairLocally, PrPolicy.PublishRepairs), (more.Policy, Kept()!.Policy));
    }

    [Fact]
    public void What_may_be_done_is_not_said_of_a_watch_the_journal_does_not_keep_yet()
    {
        var watch = Watch(new PullRequestWatchOptions { Policy = PrPolicy.PublishRepairs });

        var early = PolicyBy(watch, PrPolicy.PublishRepairs);

        Assert.Equal(JournalCode.Unknown, early.NotKept);
        Watching(watch.Start());
        Assert.Equal((PrPolicy.Observe, PrPolicy.Observe), (watch.Status.Policy, Kept()!.Policy));
    }

    // ---- what a check of the link costs ----

    [Fact]
    public async Task A_check_of_the_link_is_counted_by_what_it_sent()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        Assert.Equal(scene.GitHub.Seen.Count, watch.Requests);

        // A check that ends at its first question sent one, and one is counted.
        scene.GitHub.Always = (_, _) => throw new HttpRequestException("No route to host");
        for (var i = 0; i < 3; i++)
        {
            clock.Pass(TimeSpan.FromHours(1));
            Watching(await watch.RefreshAsync(), PrWatchReason.Offline);
        }
        Assert.Equal(scene.GitHub.Seen.Count, watch.Requests);
        scene.GitHub.Always = null;
        clock.Pass(TimeSpan.FromHours(1));
        Assert.Equal(PrFreshness.Current, (await watch.RefreshAsync()).Freshness);
        Assert.Equal(scene.GitHub.Seen.Count, watch.Requests);
    }

    // ---- a credential of a few characters ----

    [Theory]
    [InlineData("7")]
    [InlineData("e")]
    [InlineData("id")]
    [InlineData("open")]
    public async Task A_credential_of_a_few_characters_is_not_looked_for_in_an_answer(string token)
    {
        var client = new GitHubClient(scene.GitHub, new FakeCredentials(token), clock);

        var pull = await client.PullRequestAsync("github.com", "up", "repo", 7);

        Assert.Equal(GitHubStatus.Ok, pull.Status);
        Assert.Equal((7, "open"), (pull.Value!.Number, pull.Value.State));
        var page = await client.ReadAsync("github.com", GitHubEndpoints.Reviews("up", "repo", 7));
        Assert.Equal(GitHubStatus.Ok, page.Status);
    }

    // ---- what the journal takes ----

    [Fact]
    public void Why_a_watch_is_paused_or_stopped_is_one_line_the_journal_takes_for_every_reason()
    {
        foreach (var reason in PrWatchReason.Pauses.Concat(PrWatchReason.Stops).Where(r => r != PrWatchReason.Unlinked && r != PrWatchReason.Shutdown))
        {
            using var folder = new TempFolder();
            var journal = Journals.Open(folder, clock);
            var state = PrWatchReason.Stops.Contains(reason) ? WatchState.Stopped : WatchState.Paused;
            Journals.Ok(journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
            Journals.Ok(journal.Watch(Link, state, PrPolicy.Observe, PullRequestWatch.KeptWhy(reason, Now)));
        }
    }
}
