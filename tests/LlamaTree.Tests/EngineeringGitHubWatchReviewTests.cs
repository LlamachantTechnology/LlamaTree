using System.Net;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// What the review of watching a pull request found: a listener that throws, a time to ask again that is past, far
/// off or too large to count with, what the person does in a window that is not the one reading, who may set a held
/// watch going and raise what may be done, a caller who stops waiting, requests of readings that were given up, what
/// is kept over a restart, and a lease that goes to another window in the middle of a reading.
/// </summary>
public sealed partial class EngineeringGitHubWatchTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(30);

    private EngineeringJournal Journal() => Journals.Open(data, clock);

    // ---- a listener that throws ----

    [Fact]
    public async Task A_listener_that_throws_stops_neither_a_reading_nor_the_listeners_after_it_nor_an_unlink()
    {
        var watch = Watch();
        var told = new List<PrWatchStatus>();
        watch.Changed += _ => throw new InvalidOperationException("a listener of the window's that failed");
        watch.Changed += told.Add;
        watch.Start();

        var first = await watch.RefreshAsync().WaitAsync(Soon);

        Watching(first);
        Assert.Equal((PrFreshness.Current, false, 1L), (first.Freshness, first.Refreshing, first.Sequence));
        Assert.Contains(told, s => s.Refreshing);
        Assert.Equal(first, told[^1]);
        // And it reads again, the next time and the time after.
        Assert.Equal(2, (await watch.RefreshAsync(manual: true).WaitAsync(Soon)).Sequence);

        // A reading that fails under it ends too, and so does one that is given up.
        scene.GitHub.Always = (_, _) => throw new HttpRequestException("No route to host");
        Watching(await watch.RefreshAsync(manual: true).WaitAsync(Soon), PrWatchReason.Offline);
        scene.GitHub.Always = null;

        var temp = new EngineeringTempStore(data.Path, clock);
        Assert.NotEmpty(Directory.GetFiles(temp.Folder, "*.entry"));
        Ended(watch.Unlink(Person), PrWatchState.Stopped, PrWatchReason.Unlinked);
        Assert.Empty(Directory.GetFiles(temp.Folder, "*.entry"));
        Assert.Equal(WatchState.Stopped, Kept()!.State);
    }

    // ---- when GitHub says to ask again ----

    [Fact]
    public async Task A_time_to_ask_again_that_is_past_still_backs_off_and_longer_each_time()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        var past = new DateTimeOffset(T0.AddHours(-3)).ToUnixTimeSeconds().ToString();
        scene.Fail($"{R}/pulls/7", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", past));

        clock.Pass(TimeSpan.FromMinutes(1));
        var once = await watch.RefreshAsync();
        Watching(once, PrWatchReason.RateLimited);
        Assert.Equal((1, Now + TimeSpan.FromSeconds(33.75)), (once.Failures, once.NextRefreshAt));
        // Not asked before then, whoever asks.
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromSeconds(33));
        await watch.RefreshAsync(manual: true);
        await watch.RefreshAsync();
        Assert.Equal(asked, scene.GitHub.Seen.Count);

        clock.Pass(TimeSpan.FromSeconds(1));
        var twice = await watch.RefreshAsync();
        Assert.Equal((2, Now + TimeSpan.FromSeconds(67.5)), (twice.Failures, twice.NextRefreshAt));
        clock.Pass(TimeSpan.FromSeconds(68));
        Assert.Equal((3, Now + TimeSpan.FromSeconds(135)), ((await watch.RefreshAsync()).Failures, watch.Status.NextRefreshAt));
        // The same when it says nothing of when, or something that is no time.
        scene.Fail($"{R}/pulls/7", HttpStatusCode.TooManyRequests, ("retry-after", "99999999999999999999"));
        clock.Pass(TimeSpan.FromSeconds(136));
        Assert.Equal((4, Now + TimeSpan.FromSeconds(270)), ((await watch.RefreshAsync()).Failures, watch.Status.NextRefreshAt));
    }

    [Theory]
    [InlineData("4102444800")]     // the year 2100
    [InlineData("253402300799")]   // the last second there is
    [InlineData("253402300800")]
    [InlineData("9223372036854775807")]
    public async Task A_time_to_ask_again_that_is_too_far_off_or_too_large_never_throws_and_never_gates_for_ever(string reset)
    {
        var watch = Watch();
        watch.Start();
        var seen = await watch.RefreshAsync();
        scene.Fail($"{R}/pulls/7", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", reset));

        clock.Pass(TimeSpan.FromMinutes(1));
        var limited = await watch.RefreshAsync().WaitAsync(Soon);

        var asked = scene.GitHub.Seen.Count;
        if (limited.State == PrWatchState.Paused)
        {
            // Further off than a watch waits: it pauses, says so, and the person decides.
            Ended(limited, PrWatchState.Paused, PrWatchReason.WaitTooLong);
            Assert.Equal((WatchState.Paused, seen.Snapshot!.Fingerprint, PrFreshness.Stale), (Kept()!.State, limited.Snapshot!.Fingerprint, limited.Freshness));
            await watch.RefreshAsync(manual: true).WaitAsync(Soon);
            Ended(watch.Resume(), PrWatchState.Paused, PrWatchReason.WaitTooLong);
            Assert.Equal(asked, scene.GitHub.Seen.Count);
            scene.Route($"{R}/pulls/7", scene.PullNow);
            Watching(watch.Resume(Person));
            Assert.Equal(PrFreshness.Current, (await watch.RefreshAsync(manual: true).WaitAsync(Soon)).Freshness);
        }
        else
        {
            // No time at all, as the client reads it: waited out like any failure.
            Watching(limited, PrWatchReason.RateLimited);
            Assert.Equal(Now + TimeSpan.FromSeconds(33.75), limited.NextRefreshAt);
        }
        // Whichever: asking again and again sends nothing more and throws nothing.
        for (var i = 0; i < 5; i++) await watch.RefreshAsync(manual: i % 2 == 0).WaitAsync(Soon);
        Assert.True(watch.Status.NextRefreshAt == null || watch.Status.NextRefreshAt <= Now + new PullRequestWatchOptions().MaxLimitWait + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task The_longest_wait_is_two_hours_and_a_time_within_it_is_waited_for()
    {
        Assert.Equal(TimeSpan.FromHours(2), new PullRequestWatchOptions().MaxLimitWait);
        var watch = Watch();
        watch.Start();
        var reset = new DateTimeOffset(T0.AddMinutes(119));
        scene.Fail($"{R}/pulls/7", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", reset.ToUnixTimeSeconds().ToString()));

        var limited = await watch.RefreshAsync();

        Watching(limited, PrWatchReason.RateLimited);
        Assert.Equal(reset + TimeSpan.FromSeconds(3.75), limited.NextRefreshAt);
    }

    // ---- what the person does in a window that is not the one reading ----

    [Fact]
    public async Task A_pause_of_the_persons_in_a_window_that_does_not_read_is_kept_and_the_window_that_reads_stops()
    {
        var reader = Watch();
        reader.Start();
        await reader.RefreshAsync();
        var other = Watch(window: "window-2");
        Watching(other.Start(), PrWatchReason.NotOwner);

        var paused = other.Pause(Person);

        Ended(paused, PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Null(paused.NotKept);
        Assert.Equal((WatchState.Paused, true), (Kept()!.State, Kept()!.Why!.StartsWith("byPerson:")));
        // The window that reads sees it the next time a reading is due, and asks nothing.
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromMinutes(2));
        Ended(await reader.RefreshAsync(), PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        Ended(reader.Resume(), PrWatchState.Paused, PrWatchReason.ByPerson);

        // Resumed by the person in the other window, the one that reads goes on once it is told to look.
        other.Resume(Person);
        Assert.Equal(WatchState.Watching, Kept()!.State);
        Watching(reader.Sync());
        Assert.Equal(PrFreshness.Current, (await reader.RefreshAsync()).Freshness);
    }

    [Fact]
    public async Task An_unlink_of_the_persons_in_a_window_that_does_not_read_is_kept_and_the_pages_are_forgotten()
    {
        var reader = Watch();
        reader.Start();
        await reader.RefreshAsync();
        var temp = new EngineeringTempStore(data.Path, clock);
        Assert.NotEmpty(Directory.GetFiles(temp.Folder, "*.entry"));
        var other = Watch(window: "window-2");
        other.Start();

        var unlinked = other.Unlink(Person);

        Ended(unlinked, PrWatchState.Stopped, PrWatchReason.Unlinked);
        Assert.Null(unlinked.NotKept);
        Assert.Equal(WatchState.Stopped, Kept()!.State);
        Assert.Empty(Directory.GetFiles(temp.Folder, "*.entry"));
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromMinutes(2));
        Ended(await reader.RefreshAsync(), PrWatchState.Stopped, PrWatchReason.Unlinked);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        Assert.Empty(Directory.GetFiles(temp.Folder, "*.entry"));
    }

    [Fact]
    public async Task What_the_person_did_and_the_journal_did_not_keep_is_said_not_to_be_kept()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        File.WriteAllText(Journal().Path, "{ not a journal");
        if (File.Exists(Journal().Path + ".bak")) File.WriteAllText(Journal().Path + ".bak", "{ not a journal");
        foreach (var copy in Directory.GetFiles(Journal().Folder).Where(f => f != Journal().Path)) File.WriteAllText(copy, "{ not a journal");

        var paused = watch.Pause(Person);

        // This window stops reading. That is all that is so, and it is said.
        Assert.Equal((PrWatchState.Paused, PrWatchReason.ByPerson), (paused.State, paused.Reason));
        Assert.NotNull(paused.NotKept);
        Assert.Contains("this window only", paused.Why);
        var unlinked = watch.Unlink(Person);
        Assert.Equal((PrWatchState.Stopped, PrWatchReason.Unlinked), (unlinked.State, unlinked.Reason));
        Assert.NotNull(unlinked.NotKept);
        Assert.Contains("this window only", unlinked.Why);
    }

    // ---- what may be done ----

    [Fact]
    public async Task What_the_journal_keeps_may_be_done_is_only_lowered_by_a_window_and_raised_only_by_the_person()
    {
        var first = Watch(out var owner);
        Watching(first.Start());
        Assert.Equal((PrPolicy.Observe, PrPolicy.Observe), (first.Status.Policy, Kept()!.Policy));
        first.Shutdown();
        owner!.Release();

        // A window that would allow more does not make it so: not when it starts, not when it reads, pauses or resumes.
        var eager = Watch(out var second, new PullRequestWatchOptions { Policy = PrPolicy.PublishRepairs }, window: "window-2");
        Watching(eager.Start());
        await eager.RefreshAsync();
        eager.Pause(Person);
        eager.Resume(Person);
        Assert.Equal((PrPolicy.Observe, PrPolicy.Observe, WatchState.Watching), (eager.Status.Policy, Kept()!.Policy, Kept()!.State));

        // The person raises it.
        var raised = eager.SetPolicy(Person, PrPolicy.RepairLocally);
        Assert.Null(raised.NotKept);
        Assert.Equal((PrPolicy.RepairLocally, PrPolicy.RepairLocally), (raised.Policy, Kept()!.Policy));
        eager.Shutdown();
        second!.Release();

        // And a window that allows less has less, with the journal as it was.
        var wary = Watch(new PullRequestWatchOptions { Policy = PrPolicy.Observe }, window: "window-3");
        Watching(wary.Start());
        Assert.Equal((PrPolicy.Observe, PrPolicy.RepairLocally), (wary.Status.Policy, Kept()!.Policy));
    }

    [Fact]
    public async Task A_watch_that_was_stopped_is_started_again_only_by_the_person_linking_it_again()
    {
        var first = Watch(out var owner);
        first.Start();
        await first.RefreshAsync();
        first.Unlink(Person);
        owner!.Release();

        Ended(Watch(window: "window-2").Start(), PrWatchState.Stopped, PrWatchReason.Unlinked);
        Assert.Equal(WatchState.Stopped, Kept()!.State);

        var again = Watch(window: "window-3");
        Watching(again.Start(Person));
        Assert.Equal(WatchState.Watching, Kept()!.State);
        Assert.Equal(PrFreshness.Current, (await again.RefreshAsync()).Freshness);
    }

    // ---- whose a reading is ----

    [Fact]
    public async Task One_of_several_who_asked_stops_waiting_and_the_others_get_the_reading()
    {
        var watch = Watch();
        watch.Start();
        using var reached = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        scene.Before = path =>
        {
            if (!path.Contains("/statuses")) return;
            reached.Set();
            gate.Wait(TimeSpan.FromSeconds(30));
        };
        using var impatient = new CancellationTokenSource();
        var first = watch.RefreshAsync(manual: true, impatient.Token);
        Assert.True(reached.Wait(TimeSpan.FromSeconds(30)));
        var second = watch.RefreshAsync(manual: true);
        var third = watch.RefreshAsync();

        // The one who began it gives up waiting. The reading is not theirs to end.
        impatient.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(second.IsCompleted);
        Assert.True(watch.Status.Refreshing);
        gate.Set();

        var read = await Task.WhenAll(second, third);
        Assert.All(read, s => Assert.Equal((1L, PrFreshness.Current, false), (s.Sequence, s.Freshness, s.Refreshing)));
        Assert.Single(scene.GitHub.Paths, p => p.EndsWith("/statuses?per_page=100"));
        Assert.Contains(scene.GitHub.Paths, p => p.Contains("/reviews"));
        // And a token that is cancelled already asks nothing.
        var asked = scene.GitHub.Seen.Count;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch.RefreshAsync(manual: true, impatient.Token));
        Assert.Equal(asked, scene.GitHub.Seen.Count);
    }

    [Fact]
    public async Task The_requests_of_a_reading_that_was_given_up_are_counted_as_they_were_sent()
    {
        var watch = Watch();
        watch.Start();
        for (var i = 0; i < 5; i++)
        {
            using var reached = new ManualResetEventSlim();
            using var gate = new ManualResetEventSlim();
            scene.Before = path =>
            {
                if (!path.Contains("/statuses")) return;
                reached.Set();
                gate.Wait(TimeSpan.FromSeconds(30));
            };
            var reading = watch.RefreshAsync(manual: true);
            Assert.True(reached.Wait(TimeSpan.FromSeconds(30)));
            watch.Pause(Person);
            gate.Set();
            await reading.WaitAsync(Soon);
            watch.Resume(Person);
        }

        // Five readings given up half way. Every request that went out is in the count (a check of the link is counted as two, which is what it sends).
        var sent = scene.GitHub.Seen.Count;
        Assert.True(sent >= 40, sent.ToString());
        Assert.Equal(sent, watch.Requests);
        Assert.Null(watch.Status.Snapshot);
    }

    [Fact]
    public async Task How_much_a_watch_has_asked_is_kept_over_a_restart()
    {
        var first = Watch(out var owner);
        first.Start();
        await first.RefreshAsync();
        var asked = first.Requests;
        Assert.Equal(scene.GitHub.Seen.Count, asked);
        first.Shutdown();
        owner!.Release();

        // Numbers in the journal, who it was read as (a name that says nothing of the credential), and nothing else of it.
        var cursor = Journal().Read().State.Cursors.Single(c => c.Name.StartsWith("github.watch."));
        Assert.Matches($"^v2 {asked} 0 - credential-[0-9a-f]{{16}}$", cursor.Value);
        Assert.DoesNotContain(FakeCredentials.Token[4..], cursor.Value);

        var second = Watch(out var next, new PullRequestWatchOptions { MaxRequests = asked + 5 }, window: "window-2");
        second.Start();
        // Five were left: the reading that is begun sends those five and not one more, and is given up.
        Ended(await second.RefreshAsync(), PrWatchState.Stopped, PrWatchReason.BudgetExhausted);
        Assert.Equal((asked + 5, asked + 5), (second.Requests, (long)scene.GitHub.Seen.Count));
        Assert.Null(second.Status.Snapshot);
        second.Shutdown();
        next!.Release();

        var third = Watch(new PullRequestWatchOptions { MaxRequests = asked + 5 }, window: "window-3");
        third.Start();
        var seen = scene.GitHub.Seen.Count;
        Ended(await third.RefreshAsync(), PrWatchState.Stopped, PrWatchReason.BudgetExhausted);
        Assert.Equal(seen, scene.GitHub.Seen.Count);
    }

    [Fact]
    public async Task A_wait_GitHub_asked_for_is_kept_over_a_restart_for_the_credential_it_was_said_to()
    {
        var first = Watch(out var owner);
        first.Start();
        await first.RefreshAsync();
        var reset = new DateTimeOffset(T0.AddMinutes(40));
        scene.Fail($"{R}/pulls/7", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", reset.ToUnixTimeSeconds().ToString()));
        clock.Pass(TimeSpan.FromMinutes(1));
        Watching(await first.RefreshAsync(), PrWatchReason.RateLimited);
        first.Shutdown();
        owner!.Release();
        scene.Route($"{R}/pulls/7", scene.PullNow);

        // Started again a minute later, with the same credential: still waiting, and nothing is asked, whoever asks.
        clock.Pass(TimeSpan.FromMinutes(1));
        var asked = scene.GitHub.Seen.Count;
        var second = Watch(out var next, window: "window-2");
        second.Start();
        var waiting = await second.RefreshAsync(manual: true);
        Watching(waiting, PrWatchReason.RateLimited);
        Assert.True(waiting.NextRefreshAt >= reset && waiting.NextRefreshAt <= reset + TimeSpan.FromSeconds(5), waiting.NextRefreshAt.ToString());
        await second.RefreshAsync(manual: true);
        await second.RefreshAsync();
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        Assert.DoesNotContain(FakeCredentials.Token, File.ReadAllText(Journal().Path));
        second.Shutdown();
        next!.Release();

        // Someone else signed in: that limit was not said to them.
        var other = Watch(window: "window-3", signedIn: new FakeCredentials("ghp_FAKEsomeoneELSEnotATOKEN0123456789abcd"));
        other.Start();
        Assert.Equal(PrFreshness.Current, (await other.RefreshAsync()).Freshness);
    }

    [Fact]
    public async Task After_a_restart_a_watch_says_plainly_that_it_has_not_read_yet()
    {
        var first = Watch(out var owner);
        first.Start();
        await first.RefreshAsync();
        first.Shutdown();
        owner!.Release();

        var started = Watch(window: "window-2").Start();

        Watching(started);
        Assert.Equal((PrFreshness.None, 0L), (started.Freshness, started.Sequence));
        Assert.Null(started.Snapshot);
        Assert.Null(started.ObservedAt);
        Assert.Contains("no observation to show yet", started.Why);
    }

    // ---- the lease ----

    [Fact]
    public async Task The_lease_is_renewed_while_a_reading_goes_on()
    {
        Assert.True(new PullRequestWatchOwner(Journal(), "x").Ttl >= 4 * new GitHubReadOptions().MaxTime);
        var watch = Watch();
        watch.Start();
        scene.Before = path => { if (path.Contains("/statuses") || path.Contains("/reviews")) clock.Pass(TimeSpan.FromSeconds(45)); };

        var read = await watch.RefreshAsync();

        Assert.Equal(PrFreshness.Current, read.Freshness);
        var lease = Journal().Read().State.Leases.Single(l => l.Name == PullRequestWatchOwner.LeaseName);
        Assert.True(lease.Renewals >= 2, lease.Renewals.ToString());
        Assert.True(clock.GetUtcNow().UtcDateTime - lease.RenewedAt < TimeSpan.FromSeconds(46));
    }

    [Fact]
    public async Task A_lease_that_goes_to_another_window_in_the_middle_of_a_reading_ends_the_reading_at_once()
    {
        var watch = Watch();
        watch.Start();
        var first = await watch.RefreshAsync();
        var two = Journal();
        var taken = false;
        scene.Before = path =>
        {
            if (taken || !path.Contains("/statuses")) return;
            taken = true;
            // Another window asks, is told the lease is held (this reading renewed it as it began), and from then on has seen it.
            Assert.Equal(JournalCode.LeaseHeld, two.Acquire(PullRequestWatchOwner.LeaseName, "window-2", TimeSpan.FromMinutes(10)).Code);
            // This window stood still for longer than the lease lasts, and the other, which saw it unchanged all that time, took it.
            clock.Pass(TimeSpan.FromMinutes(11));
            Assert.True(two.Acquire(PullRequestWatchOwner.LeaseName, "window-2", TimeSpan.FromMinutes(10)).Ok);
        };

        var ended = await watch.RefreshAsync(manual: true).WaitAsync(Soon);

        // Given up between two requests: nothing more was asked, nothing was kept, and it waits for its turn.
        Watching(ended, PrWatchReason.NotOwner);
        Assert.Equal((1L, first.Snapshot!.Fingerprint, PrFreshness.Stale, false), (ended.Sequence, ended.Snapshot!.Fingerprint, ended.Freshness, ended.Refreshing));
        Assert.Equal(Now + TimeSpan.FromSeconds(60), ended.NextRefreshAt);
        Assert.Equal(2, scene.GitHub.Paths.Count(p => p.EndsWith("/statuses?per_page=100")));   // the first reading's, and the one it was at
        Assert.Single(scene.GitHub.Paths, p => p.Contains("/reviews"));                          // the first reading's only
        Assert.Equal(1, Journal().Read().State.Cursor(JournalPageStore.CursorName(Link.Fingerprint))!.Sequence);
        Assert.Equal("window-2", Journal().Read().State.Leases.Single().Holder);

        // It asks for the lease again when a reading is due, and reads once it has itself seen the other's lease unchanged for its whole length.
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromSeconds(61));
        Watching(await watch.RefreshAsync(), PrWatchReason.NotOwner);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        clock.Pass(TimeSpan.FromMinutes(9));
        Watching(await watch.RefreshAsync(), PrWatchReason.NotOwner);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        clock.Pass(TimeSpan.FromMinutes(2));
        var back = await watch.RefreshAsync();
        Watching(back);
        Assert.Equal(PrFreshness.Current, back.Freshness);
    }
}
