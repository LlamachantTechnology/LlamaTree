using System.Net;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// What the second review of the watch found: a watch the person forgot is not kept again by the window that reads; one
/// answer that the pull request is not there stops nothing; the life's budget is looked at before every request; a
/// reading the person asks for waits out a failure too; a policy is written alone or not at all; without a journal no
/// more than observing; nothing is asked without a credential of what was read with one; a repository that was renamed
/// says so; and the lease is the owner's to give back.
/// </summary>
public sealed partial class EngineeringGitHubWatchTests
{
    /// <summary>A credential store a test changes in the middle: with a credential, with none, or one that can't be asked.</summary>
    private sealed class Store(string? token = FakeCredentials.Token) : IGitCredentials
    {
        public string? Token { get; set; } = token;
        public bool Fails { get; set; }

        public Task<string?> FindAsync(RepoHost host, CancellationToken ct = default) => Fails ? throw new TimeoutException("credential fill timed out") : Task.FromResult(Token);

        public void Forget(RepoHost host) { }
    }

    // ---- 1: forgotten ----

    [Fact]
    public async Task A_watch_the_person_unlinked_and_then_forgot_is_not_kept_again_by_the_window_that_reads()
    {
        var a = Watch(out var ownerA, window: "window-1");
        var b = Watch(window: "window-2");
        a.Start();
        b.Start();
        Assert.NotNull((await a.RefreshAsync()).Snapshot);
        UnlinkBy(b);
        Assert.True(Journals.Open(data, clock).Forget(EngineeringJournal.WatchRecord, Link.Fingerprint, Journals.AsPerson(JournalActs.Forget, JournalActs.Forgetting(EngineeringJournal.WatchRecord, Link.Fingerprint), clock)).Ok);
        Assert.Null(Kept());
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromMinutes(2));

        var again = await a.RefreshAsync();

        // The window that holds the lease finds nothing kept: it stops, asks GitHub nothing, keeps nothing, and shows nothing of what it read.
        Ended(again, PrWatchState.Stopped, PrWatchReason.Forgotten);
        Assert.Equal((asked, null, null, PrFreshness.None), (scene.GitHub.Seen.Count, again.Snapshot, again.Observation, again.Freshness));
        Assert.Null(Kept());
        // Nor does anything else a window does by itself keep it again.
        a.Sync();
        a.Resume();
        clock.Pass(TimeSpan.FromMinutes(2));
        await a.RefreshAsync(manual: true);
        Assert.Equal((PrWatchState.Stopped, PrWatchReason.Forgotten, asked), (a.Status.State, a.Status.Reason, scene.GitHub.Seen.Count));
        Assert.Null(Kept());

        // A window started again with the link still in its list does not keep it either: the journal says the person forgot it.
        ownerA!.Release();
        Ended(Watch(window: "window-3").Start(), PrWatchState.Stopped, PrWatchReason.Forgotten);
        Assert.Null(Kept());
        Assert.True(Journals.Open(data, clock).Read().State.WatchForgotten(Link.Fingerprint));

        // Linked again by the person, it is a new watch, and that one is kept anew.
        var anew = Watch(window: "window-1");
        Watching(RelinkBy(anew));
        Assert.Equal((WatchState.Watching, PrPolicy.Observe), (Kept()!.State, Kept()!.Policy));
        Assert.False(Journals.Open(data, clock).Read().State.WatchForgotten(Link.Fingerprint));
    }

    [Fact]
    public void A_window_started_again_is_known_by_its_secret_and_has_the_lease_at_once_where_another_waits_its_whole_length()
    {
        const string secret = "made-at-random-by-the-host-0123456789";
        var first = new PullRequestWatchOwner(Journals.Open(data, clock), "window-1", secret: secret);
        Assert.Null(first.Take());

        // The same window started again: the lease is its own at once, under a new number, and what its earlier start had under way is fenced out.
        var again = new PullRequestWatchOwner(Journals.Open(data, clock), "window-1", secret: secret);
        Assert.Null(again.Take());
        Assert.False(first.Renew());

        // Since the journal's fifth round the secret is the installation's, for the lease's name: another window of it shows the same
        // secret under a name of its own, and has the lease once it has itself seen it unchanged for its whole length.
        var other = new PullRequestWatchOwner(Journals.Open(data, clock), "window-2", secret: secret);
        // Whoever shows another secret, or none, is not the holder, however long it waits and whatever it calls itself.
        var wrong = new PullRequestWatchOwner(Journals.Open(data, clock), "window-1", secret: "another-made-at-random-9876543210");
        var none = new PullRequestWatchOwner(Journals.Open(data, clock), "window-3");
        Assert.Equal((JournalCode.LeaseHeld, JournalCode.NotHolder, JournalCode.NotHolder), (other.Take(), wrong.Take(), none.Take()));
        clock.Pass(TimeSpan.FromMinutes(9));
        Assert.Equal(JournalCode.LeaseHeld, other.Take());
        clock.Pass(TimeSpan.FromMinutes(2));
        Assert.Null(other.Take());
        Assert.False(again.Renew());
        clock.Pass(TimeSpan.FromMinutes(30));
        Assert.Equal((JournalCode.NotHolder, JournalCode.NotHolder), (wrong.Take(), none.Take()));
    }

    [Fact]
    public async Task A_watch_LlamaTree_paused_that_the_journal_no_longer_keeps_is_not_kept_again_by_setting_it_going()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        scene.Fail(R, HttpStatusCode.NotFound);
        clock.Pass(TimeSpan.FromMinutes(2));
        Ended(await watch.RefreshAsync(), PrWatchState.Paused, PrWatchReason.AccessLost);
        var journal = Journals.Open(data, clock);
        // Since the journal's fifth round: the person ends a watch, stopped and forgotten with its cursors, in one change.
        Assert.True(journal.EndWatch(Link.Fingerprint, "unlinked: in a test", Journals.Acting(JournalActs.EndWatch, JournalActs.Ending(Link.Fingerprint, true), clock), forget: true).Ok);

        Ended(watch.Resume(), PrWatchState.Stopped, PrWatchReason.Forgotten);
        Assert.Null(Kept());
    }

    // ---- 5: one 404 ----

    [Fact]
    public async Task One_answer_that_there_is_no_such_pull_request_is_a_failure_and_only_several_some_time_apart_stop_the_watch()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        scene.GitHub.On($"{R}/pulls/7", HttpStatusCode.NotFound);
        clock.Pass(TimeSpan.FromMinutes(2));

        var once = await watch.RefreshAsync();

        Watching(once, PrWatchReason.Missing);
        Assert.Equal((1, PrFreshness.Stale, WatchState.Watching), (once.Failures, once.Freshness, Kept()!.State));
        Assert.True(once.NextRefreshAt > Now);
        Assert.False(string.IsNullOrWhiteSpace(once.Why));

        // It answers again: read, and nothing is left of the one answer.
        scene.Route($"{R}/pulls/7", () => scene.PullNow());
        clock.Pass(TimeSpan.FromMinutes(5));
        var back = await watch.RefreshAsync();
        Assert.Equal((PrFreshness.Current, 0, null), (back.Freshness, back.Failures, back.Reason));

        // Gone again, and it stays so. Three answers within ten minutes are not yet believed.
        scene.GitHub.On($"{R}/pulls/7", HttpStatusCode.NotFound);
        for (var i = 0; i < 3; i++)
        {
            clock.Pass(TimeSpan.FromMinutes(5));
            Watching(await watch.RefreshAsync(), PrWatchReason.Missing);
        }
        Assert.Equal(WatchState.Watching, Kept()!.State);

        // A quarter of an hour after the first of them, and still so: the watch stops, and says why.
        clock.Pass(TimeSpan.FromMinutes(10));
        Ended(await watch.RefreshAsync(), PrWatchState.Stopped, PrWatchReason.Deleted);
        Assert.Equal((WatchState.Stopped, true), (Kept()!.State, Kept()!.Why!.StartsWith("deleted:")));
    }

    // ---- 7: the budget, and a reading the person asks for ----

    [Fact]
    public async Task The_budget_is_looked_at_before_every_request_and_a_reading_it_ends_is_given_up()
    {
        var watch = Watch(new PullRequestWatchOptions { MaxRequests = 3 });
        watch.Start();

        var stopped = await watch.RefreshAsync();

        Ended(stopped, PrWatchState.Stopped, PrWatchReason.BudgetExhausted);
        Assert.Equal((3, 3L, null, PrFreshness.None), (scene.GitHub.Seen.Count, watch.Requests, stopped.Snapshot, stopped.Freshness));
        Assert.Null(GitHubClient.Told);
        Assert.Equal(WatchState.Stopped, Kept()!.State);

        // A branch that keeps moving is read again and again in one refresh: that too is within the budget.
        var moves = 0;
        var other = new PrScene();
        other.Before = path =>
        {
            if (path.EndsWith("/issues/7/comments?per_page=100")) other.Head = moves++ % 2 == 0 ? HeadB : HeadA;
        };
        var client = new GitHubClient(other.GitHub, credentials, clock);
        var moving = new PullRequestWatch(Link, new LinkedPullRequest(new PullRequestLinker(client), new PrLocal(repo.Root, "main", "repo-identity-1", "run1")), new GitHubReads(client), new PullRequestWatchOptions { MaxRequests = 40 }, null, clock, () => 0.5);
        moving.Start();
        Ended(await moving.RefreshAsync(), PrWatchState.Stopped, PrWatchReason.BudgetExhausted);
        Assert.Equal((40, 40L), (other.GitHub.Seen.Count, moving.Requests));
    }

    [Fact]
    public async Task A_reading_the_person_asks_for_waits_out_a_failure_too_and_is_not_made_twice_in_a_moment()
    {
        manualEvery = null;   // as a host has it: five seconds
        var watch = Watch();
        watch.Start();
        Watching(await watch.RefreshAsync());
        var asked = scene.GitHub.Seen.Count;

        // Asked for again at once: nothing is read.
        Assert.Equal(1, (await watch.RefreshAsync(manual: true)).Sequence);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        clock.Pass(TimeSpan.FromSeconds(5));
        Assert.Equal(2, (await watch.RefreshAsync(manual: true)).Sequence);

        // GitHub can't be reached: the wait after that holds whoever asks.
        scene.GitHub.Always = (_, _) => throw new HttpRequestException("No route to host");
        clock.Pass(TimeSpan.FromMinutes(2));
        var failed = await watch.RefreshAsync();
        Watching(failed, PrWatchReason.Offline);
        asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromSeconds(10));
        Assert.Equal(1, (await watch.RefreshAsync(manual: true)).Failures);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        clock.Pass(failed.NextRefreshAt!.Value - Now);
        Assert.Equal(2, (await watch.RefreshAsync(manual: true)).Failures);
        Assert.True(scene.GitHub.Seen.Count > asked);
    }

    // ---- 8: a policy is written alone ----

    [Fact]
    public async Task A_policy_the_person_sets_leaves_a_pause_of_LlamaTrees_own_as_it_is()
    {
        var watch = Watch(new PullRequestWatchOptions { Policy = PrPolicy.PublishRepairs });
        watch.Start();
        await watch.RefreshAsync();
        Assert.Null(PolicyBy(watch, PrPolicy.RepairLocally).NotKept);
        scene.Fail(R, HttpStatusCode.NotFound);
        clock.Pass(TimeSpan.FromMinutes(2));
        Ended(await watch.RefreshAsync(), PrWatchState.Paused, PrWatchReason.AccessLost);
        var paused = Kept()!;
        Assert.Equal((WatchState.Paused, null, PrPolicy.RepairLocally), (paused.State, paused.By, paused.Policy));

        // More is the person's to allow, and is written by itself: the pause is still LlamaTree's, for the reason it had.
        var more = PolicyBy(watch, PrPolicy.PublishRepairs);
        Assert.Equal((null, PrPolicy.PublishRepairs, PrWatchState.Paused, PrWatchReason.AccessLost), (more.NotKept, more.Policy, more.State, more.Reason));
        Assert.Equal((paused.State, PrPolicy.PublishRepairs, paused.Why, paused.By), (Kept()!.State, Kept()!.Policy, Kept()!.Why, Kept()!.By));

        // Less is written, and nothing else with it: the pause is still LlamaTree's, for the reason it had.
        var less = PolicyBy(watch, PrPolicy.Observe);
        Assert.Equal((null, PrPolicy.Observe, PrWatchState.Paused, PrWatchReason.AccessLost), (less.NotKept, less.Policy, less.State, less.Reason));
        Assert.Equal((WatchState.Paused, PrPolicy.Observe, paused.Why, null), (Kept()!.State, Kept()!.Policy, Kept()!.Why, Kept()!.By));

        // So LlamaTree still sets it going again by itself once the repository can be read.
        scene.Route(R, () => Repo(Up));
        Watching(watch.Resume());
        Assert.Equal(WatchState.Watching, Kept()!.State);
        // And while it is watched, the person allows more.
        var raised = PolicyBy(watch, PrPolicy.RepairLocally);
        Assert.Equal((null, PrPolicy.RepairLocally, PrPolicy.RepairLocally, WatchState.Watching), (raised.NotKept, raised.Policy, Kept()!.Policy, Kept()!.State));
    }

    // ---- 9: no journal ----

    [Fact]
    public void Without_a_journal_no_more_than_observing_is_allowed_whatever_the_window_and_the_person_say()
    {
        var watch = Watch(new PullRequestWatchOptions { Policy = PrPolicy.PublishRepairs }, journal: false);

        Assert.Equal(PrPolicy.Observe, watch.Start().Policy);
        // There is nowhere to keep that the person allowed more, so it is not allowed.
        var raised = PolicyBy(watch, PrPolicy.RepairLocally);
        Assert.Equal((PrPolicy.Observe, JournalCode.Unavailable, PrWatchState.Watching), (raised.Policy, raised.NotKept, raised.State));
        // Less needs no keeping.
        Ended(PolicyBy(watch, PrPolicy.Off), PrWatchState.Stopped, PrWatchReason.Off);
    }

    // ---- 11: no credential now ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task While_no_credential_can_be_had_nothing_is_asked_without_one_and_the_watch_waits(bool theStoreFails)
    {
        var store = new Store();
        var watch = Watch(out var owner, signedIn: store);
        watch.Start();
        Assert.NotNull((await watch.RefreshAsync()).Snapshot);
        var asked = scene.GitHub.Seen.Count;

        (store.Fails, store.Token) = (theStoreFails, theStoreFails ? FakeCredentials.Token : null);
        clock.Pass(TimeSpan.FromMinutes(2));
        var waited = await watch.RefreshAsync();

        // A failure that is waited out: not access lost, not a pause the journal keeps, and nothing sent.
        Watching(waited, PrWatchReason.NoCredential);
        Assert.Equal((asked, WatchState.Watching, PrFreshness.Stale, 1), (scene.GitHub.Seen.Count, Kept()!.State, waited.Freshness, waited.Failures));
        Assert.True(waited.NextRefreshAt > Now);
        Assert.False(string.IsNullOrWhiteSpace(waited.Why));

        // After a restart it is still known that this pull request was read with a credential.
        watch.Shutdown();
        owner!.Release();
        var next = Watch(signedIn: store);
        next.Start();
        clock.Pass(TimeSpan.FromMinutes(2));
        Watching(await next.RefreshAsync(), PrWatchReason.NoCredential);
        Assert.Equal(asked, scene.GitHub.Seen.Count);

        // The credential is there again: read.
        (store.Fails, store.Token) = (false, FakeCredentials.Token);
        clock.Pass(TimeSpan.FromMinutes(5));
        Assert.Equal(PrFreshness.Current, (await next.RefreshAsync()).Freshness);
        Assert.DoesNotContain(scene.GitHub.Seen, s => s.Authorization == null);
    }

    [Fact]
    public async Task A_credential_that_goes_in_the_middle_of_a_reading_ends_it_and_nothing_is_asked_without_one()
    {
        var store = new Store();
        var watch = Watch(signedIn: store);
        watch.Start();
        scene.Before = path =>
        {
            if (path.EndsWith("/check-suites?per_page=100")) store.Token = null;
        };

        var ended = await watch.RefreshAsync();

        Watching(ended, PrWatchReason.NoCredential);
        Assert.Equal((null, WatchState.Watching), (ended.Snapshot, Kept()!.State));
        Assert.DoesNotContain(scene.GitHub.Seen, s => s.Authorization == null);
    }

    [Fact]
    public async Task A_link_the_host_says_was_made_with_a_credential_is_never_asked_about_without_one()
    {
        var watch = Watch(new PullRequestWatchOptions { WithCredential = true }, signedIn: new Store(null));
        watch.Start();

        var waited = await watch.RefreshAsync();

        Watching(waited, PrWatchReason.NoCredential);
        Assert.Empty(scene.GitHub.Seen);
        Assert.Equal(WatchState.Watching, Kept()!.State);
    }

    // ---- 13: smaller ----

    [Fact]
    public async Task A_repository_that_was_renamed_pauses_the_watch_and_says_what_to_do()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        scene.GitHub.On(R, _ =>
        {
            var moved = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
            moved.Headers.Location = new Uri("https://api.github.com/repositories/101");
            return moved;
        });
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromMinutes(2));

        var paused = await watch.RefreshAsync();

        Ended(paused, PrWatchState.Paused, PrWatchReason.Renamed);
        Assert.Contains("renamed", paused.Why);
        Assert.Contains("link", paused.Why, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((WatchState.Paused, true), (Kept()!.State, Kept()!.Why!.StartsWith("renamed:")));
        Assert.DoesNotContain(scene.GitHub.Paths.Skip(asked), p => p.StartsWith("/repositories/", StringComparison.Ordinal));   // not followed
        Assert.NotNull(paused.Snapshot);
    }

    [Fact]
    public async Task The_lease_is_the_owners_to_give_back_once_its_watches_are_shut_down()
    {
        var a = Watch(out var ownerA, window: "window-1");
        a.Start();
        await a.RefreshAsync();

        // Shutting one watch down gives nothing back: the lease is every watch's of this window.
        a.Shutdown();
        Assert.NotNull(ownerA!.Lease);
        ownerA.Release();
        Assert.Null(ownerA.Lease);

        // Then another window reads at once, and goes on where this one stopped.
        var b = Watch(window: "window-2");
        Watching(b.Start());
        Assert.Equal(PrFreshness.Current, (await b.RefreshAsync()).Freshness);
        Assert.Equal("window-2", Journals.Open(data, clock).Read().State.Leases.Single().Holder);
    }
}
