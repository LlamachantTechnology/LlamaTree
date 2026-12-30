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
/// Watching a linked, open pull request: read only when the host asks and it is time, by one window at a time, one
/// reading at a time; the link checked against GitHub before and after every reading; a later reading never replaced
/// by an earlier one; a wait that grows when GitHub can't be reached and ends when GitHub says; paused when access is
/// lost and stopped when the pull request is over, with the last thing seen still shown and said to be old. Every
/// wait is by a clock the test moves. In the non-parallel collection because the trust store is the process's.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed partial class EngineeringGitHubWatchTests : IDisposable
{
    private static readonly DateTime T0 = new(2030, 1, 15, 8, 0, 0, DateTimeKind.Utc);

    private readonly TempRepo repo = new();
    private readonly TempFolder data = new();
    private readonly RepoTrustStore previousStore = RepoTrust.Store;
    private readonly FakeCredentials credentials = new();
    private readonly JournalClock clock = new(T0);
    private readonly PrScene scene = new();

    public EngineeringGitHubWatchTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        repo.Commit(("a.txt", "one\n"));
        repo.Git("remote", "add", "origin", "https://github.com/up/repo.git");
    }

    public void Dispose()
    {
        repo.Dispose();
        data.Dispose();
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
    }

    private DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>
    /// The person, acting in the window now: what the window's control does on a click. It asks the watch what the act is in the
    /// journal's words, makes the value of exactly that (by the journal's clock), and hands both over. One act, one value.
    /// </summary>
    private PrPersonAct Did(PullRequestWatch watch, string what, string? policy = null)
    {
        var ask = watch.Asks(what, policy);
        // As a window's control makes it: of what the watch said, with the revision the watch said the journal is at.
        return PrPersonAct.ByThePerson(JournalPerson.AtControls("a test", ask.Act, ask.Subject, clock, ask.Seen), ask);
    }

    private PrWatchStatus PauseBy(PullRequestWatch watch) => watch.Pause(Did(watch, PrActs.Pause));
    private PrWatchStatus ResumeBy(PullRequestWatch watch) => watch.Resume(Did(watch, PrActs.Resume));
    private PrWatchStatus RelinkBy(PullRequestWatch watch) => watch.Start(Did(watch, PrActs.Relink));
    private PrWatchStatus UnlinkBy(PullRequestWatch watch, bool forget = false) => watch.Unlink(Did(watch, forget ? PrActs.Forget : PrActs.Unlink));
    private PrWatchStatus PolicyBy(PullRequestWatch watch, string policy) => watch.SetPolicy(Did(watch, PrActs.Policy, policy), policy);

    /// <summary>A watch as one window has it: its own client, journal and lease, over the one GitHub and the one data folder.</summary>
    /// <summary>How soon after a reading the person may ask for another, in the watches made here: at once, unless a test says otherwise (null for what a host has).</summary>
    private TimeSpan? manualEvery = TimeSpan.Zero;

    private PullRequestWatch Watch(PullRequestWatchOptions? options = null, bool journal = true, string window = "window-1", GitHubReadOptions? reading = null, IGitCredentials? signedIn = null) =>
        Watch(out _, options, journal, window, reading, signedIn);

    private PullRequestWatch Watch(out PullRequestWatchOwner? owner, PullRequestWatchOptions? options = null, bool journal = true, string window = "window-1", GitHubReadOptions? reading = null, IGitCredentials? signedIn = null)
    {
        options ??= new();
        if (manualEvery is { } every) options = options with { ManualEvery = every };
        var client = new GitHubClient(scene.GitHub, signedIn ?? credentials, clock);
        var kept = journal ? Opening() : null;
        owner = kept == null ? null : new PullRequestWatchOwner(kept, window);
        IGitHubPageStore store = kept == null ? new MemoryPageStore() : new JournalPageStore(kept, new EngineeringTempStore(data.Path, clock), owner);
        return new PullRequestWatch(Link, new LinkedPullRequest(new PullRequestLinker(client), new PrLocal(repo.Root, "main", "repo-identity-1", "run1")), new GitHubReads(client, store, reading, kept == null ? null : GitHubHostSecret.Kept(data.Path)), options, owner, clock, () => 0.5);
    }

    private WatchEntry? Kept() => Opening().Read().State.Watch(Link.Fingerprint);

    /// <summary>Set by a test of a project whose journal is new: nobody has said in it yet that the watches are as the person wants them.</summary>
    private bool unbegun;

    /// <summary>Set by a test that has something happen between two things the journal does with its files.</summary>
    private MovingFiles? files;

    private EngineeringJournal Opening() => unbegun ? Journals.Unbegun(data, clock) : Journals.Open(data, clock, files);

    private static void Watching(PrWatchStatus status, string? reason = null)
    {
        Assert.True(status.State == PrWatchState.Watching, $"{status.State} ({status.Reason}): {status.Why}");
        Assert.Equal(reason, status.Reason);
    }

    private static void Ended(PrWatchStatus status, string state, string reason)
    {
        Assert.Equal((state, reason), (status.State, status.Reason));
        Assert.False(string.IsNullOrWhiteSpace(status.Why));
        Assert.Null(status.NextRefreshAt);
        Assert.False(status.Refreshing);
        Assert.NotNull(status.StoppedAt);
    }

    // ---- only when asked ----

    [Fact]
    public async Task Nothing_is_read_until_the_host_asks_and_then_only_when_it_is_time()
    {
        var watch = Watch();
        Assert.Equal(PrWatchState.NotStarted, watch.Status.State);
        Assert.Equal(PrWatchState.NotStarted, (await watch.RefreshAsync(manual: true)).State);

        Watching(watch.Start());
        clock.Pass(TimeSpan.FromHours(3));
        Assert.Empty(scene.GitHub.Seen);   // no loop, no timer: time passing reads nothing
        Assert.Equal((PrFreshness.None, null), (watch.Status.Freshness, watch.Status.Snapshot));
        Assert.True(watch.Status.NextRefreshAt <= Now);
        Assert.Equal((WatchState.Watching, PrPolicy.Observe), (Kept()!.State, Kept()!.Policy));

        var first = await watch.RefreshAsync();
        Watching(first);
        Assert.Equal((PrFreshness.Current, false, 1L, HeadA, 0), (first.Freshness, first.Refreshing, first.Sequence, first.Snapshot!.Head, first.Failures));
        Assert.Equal(PrCompleteness.Complete, first.Snapshot.Completeness);
        Assert.Equal((Now, Now + TimeSpan.FromSeconds(60), TimeSpan.Zero), (first.ObservedAt, first.NextRefreshAt, first.Age(Now)));
        Assert.NotNull(first.Observation);
        // The link was checked against GitHub before the reading and after it.
        Assert.Equal(4, scene.GitHub.Paths.Count(p => p == $"{R}/pulls/7"));
        Assert.Equal(R, scene.GitHub.Paths[0]);

        // Asked again before it is due, nothing is read; asked by the person, or once it is due, it is.
        var seen = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromSeconds(59));
        Assert.Equal(1, (await watch.RefreshAsync()).Sequence);
        Assert.Equal(seen, scene.GitHub.Seen.Count);
        Assert.Equal(TimeSpan.FromSeconds(59), watch.Status.Age(Now));
        Assert.Equal(2, (await watch.RefreshAsync(manual: true)).Sequence);
        clock.Pass(TimeSpan.FromSeconds(60));
        var third = await watch.RefreshAsync();
        Assert.Equal((3L, first.Snapshot.Fingerprint), (third.Sequence, third.Snapshot!.Fingerprint));
        scene.AssertOnlyReads();
    }

    [Fact]
    public async Task Asked_many_times_at_once_there_is_one_reading_and_everyone_gets_it()
    {
        var watch = Watch();
        watch.Start();
        using var gate = new ManualResetEventSlim();
        using var reached = new ManualResetEventSlim();
        scene.Before = path =>
        {
            if (!path.Contains("/statuses")) return;
            reached.Set();
            gate.Wait(TimeSpan.FromSeconds(30));
        };

        var first = Task.Run(() => watch.RefreshAsync(manual: true));
        Assert.True(reached.Wait(TimeSpan.FromSeconds(30)));
        Assert.True(watch.Status.Refreshing);
        var others = Enumerable.Range(0, 5).Select(_ => watch.RefreshAsync(manual: true)).ToList();
        Assert.All(others, o => Assert.False(o.IsCompleted));
        gate.Set();
        var all = await Task.WhenAll([first, .. others]);

        Assert.All(all, s => Assert.Equal((1L, PrFreshness.Current, false), (s.Sequence, s.Freshness, s.Refreshing)));
        Assert.Single(scene.GitHub.Paths, p => p.EndsWith("/statuses?per_page=100"));
        Assert.Equal(4, scene.GitHub.Paths.Count(p => p == $"{R}/pulls/7"));
    }

    // ---- one head or nothing ----

    [Fact]
    public async Task While_the_branch_is_pushed_to_what_is_shown_is_stale_and_refreshing_until_everything_is_of_the_new_head()
    {
        var watch = Watch();
        watch.Start();
        var before = await watch.RefreshAsync();
        Assert.Equal(HeadA, before.Snapshot!.Head);
        var said = new List<PrWatchStatus>();
        watch.Changed += said.Add;
        var pushed = false;
        scene.Before = path =>
        {
            if (pushed || !path.Contains("/reviews")) return;
            pushed = true;
            scene.Head = HeadB;   // a force-push, in the middle of the reading
        };

        clock.Pass(TimeSpan.FromMinutes(2));
        var after = await watch.RefreshAsync();

        Watching(after);
        Assert.Equal((HeadB, PrFreshness.Current, false), (after.Snapshot!.Head, after.Freshness, after.Refreshing));
        Assert.All(after.Snapshot.Checks, c => Assert.Equal(HeadB, c.Commit));
        Assert.All(after.Snapshot.Attempts, a => Assert.Equal(HeadB, a.Commit));
        Assert.Equal(Expected(HeadB, after.Snapshot.Threads.Single().Version, 0, T0).Fingerprint, after.Snapshot.Fingerprint);
        // Nothing shown on the way was a mix: every snapshot said was whole and of one head, and from the moment the
        // push was noticed until the new head was read whole, what was shown was the old one, said to be stale and being read again.
        Assert.All(said, s => Assert.Contains(s.Snapshot!.Head, new[] { HeadA, HeadB }));
        Assert.All(said.Where(s => s.Snapshot!.Head == HeadA), s => Assert.True(s.Refreshing));
        var noticed = said.FindIndex(s => s.Freshness == PrFreshness.Stale);
        Assert.True(noticed >= 0);
        Assert.All(said.Skip(noticed).SkipLast(1), s => Assert.Equal((PrFreshness.Stale, true, HeadA), (s.Freshness, s.Refreshing, s.Snapshot!.Head)));
        Assert.Equal(after, said[^1]);
    }

    [Fact]
    public async Task A_branch_that_keeps_moving_is_given_up_on_for_now_after_a_few_goes()
    {
        var watch = Watch(new PullRequestWatchOptions { MaxMoves = 3 });
        watch.Start();
        var first = await watch.RefreshAsync();
        scene.Before = path => { if (path.Contains("/reviews")) scene.Head = scene.Head == HeadA ? HeadB : HeadA; };
        var seen = scene.GitHub.Seen.Count;

        clock.Pass(TimeSpan.FromMinutes(2));
        var moving = await watch.RefreshAsync();

        Watching(moving, PrWatchReason.Moving);
        Assert.Equal((PrFreshness.Stale, false, first.Snapshot!.Fingerprint, first.ObservedAt), (moving.Freshness, moving.Refreshing, moving.Snapshot!.Fingerprint, moving.ObservedAt));
        Assert.Equal(TimeSpan.FromMinutes(2), moving.Age(Now));
        Assert.Equal(3, scene.GitHub.Paths.Skip(seen).Count(p => p.Contains("/reviews")));
        Assert.True(moving.NextRefreshAt > Now);
    }

    [Fact]
    public async Task A_reading_of_the_watchs_own_that_ends_after_a_later_one_was_kept_is_not_shown()
    {
        var watch = Watch(journal: false);
        watch.Start();
        var first = await watch.RefreshAsync();
        using var reached = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        scene.Before = path =>
        {
            if (reached.IsSet || !path.Contains("/statuses")) return;
            reached.Set();
            gate.Wait(TimeSpan.FromSeconds(30));
        };
        // The watch's reading (its second) is under way when a later one of the same pull request is kept: the replies came back in the other order.
        var slow = watch.RefreshAsync(manual: true);
        Assert.True(reached.Wait(TimeSpan.FromSeconds(30)));
        var later = await watch.Reads.ReadAsync(Request(9));
        Assert.Equal(PrReadOutcome.Read, later.Outcome);
        gate.Set();

        var ended = await slow;

        // What is shown is still the first reading, and it is no longer said to be the latest.
        Watching(ended, PrWatchReason.Late);
        Assert.Equal((1L, first.Snapshot!.Fingerprint, PrFreshness.Stale, false), (ended.Sequence, ended.Snapshot!.Fingerprint, ended.Freshness, ended.Refreshing));
        // And the next reading the watch makes is later than both.
        var next = await watch.RefreshAsync(manual: true);
        Assert.Equal((10L, PrFreshness.Current), (next.Sequence, next.Freshness));
    }

    // ---- no answer ----

    [Fact]
    public async Task On_a_machine_that_is_offline_the_wait_grows_and_the_last_thing_seen_is_shown_with_its_age()
    {
        var watch = Watch();
        watch.Start();
        var seen = await watch.RefreshAsync();
        scene.GitHub.Always = (_, _) => throw new HttpRequestException("No route to host");

        clock.Pass(TimeSpan.FromSeconds(60));
        var once = await watch.RefreshAsync();
        Watching(once, PrWatchReason.Offline);
        Assert.Equal((PrFreshness.Stale, 1, seen.Snapshot!.Fingerprint, seen.ObservedAt), (once.Freshness, once.Failures, once.Snapshot!.Fingerprint, once.ObservedAt));
        Assert.Equal(TimeSpan.FromSeconds(60), once.Age(Now));
        // 30 s, and half of a quarter more: the random part is the one given.
        Assert.Equal(Now + TimeSpan.FromSeconds(33.75), once.NextRefreshAt);

        // Not asked again before then, unless the person asks.
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromSeconds(33));
        await watch.RefreshAsync();
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        clock.Pass(TimeSpan.FromSeconds(1));
        var twice = await watch.RefreshAsync();
        Assert.Equal((2, Now + TimeSpan.FromSeconds(67.5)), (twice.Failures, twice.NextRefreshAt));
        // The person's asking does not cut that wait short: each further failure comes only once the one before was waited out.
        asked = scene.GitHub.Seen.Count;
        Assert.Equal(2, (await watch.RefreshAsync(manual: true)).Failures);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        for (var i = 0; i < 12; i++)
        {
            clock.Pass(twice.NextRefreshAt!.Value - Now);
            twice = await watch.RefreshAsync(manual: true);
        }
        Assert.Equal((14, Now + TimeSpan.FromMinutes(30 * 1.125)), (twice.Failures, twice.NextRefreshAt));   // and no longer than that

        // Back again, it is read, and the wait is the usual one.
        scene.GitHub.Always = null;
        clock.Pass(twice.NextRefreshAt!.Value - Now);
        var back = await watch.RefreshAsync(manual: true);
        Watching(back);
        Assert.Equal((PrFreshness.Current, 0, Now + TimeSpan.FromSeconds(60), Now), (back.Freshness, back.Failures, back.NextRefreshAt, back.ObservedAt));
    }

    [Fact]
    public async Task Asked_too_often_nothing_is_asked_again_until_GitHub_says_whoever_asks()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        var reset = new DateTimeOffset(T0.AddMinutes(20));
        scene.Fail($"{R}/pulls/7", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", reset.ToUnixTimeSeconds().ToString()));

        clock.Pass(TimeSpan.FromMinutes(1));
        var limited = await watch.RefreshAsync();

        // A limit is not a refusal: the watch goes on, and nothing is forgotten.
        Watching(limited, PrWatchReason.RateLimited);
        Assert.Equal((PrFreshness.Stale, reset + TimeSpan.FromSeconds(3.75)), (limited.Freshness, limited.NextRefreshAt));
        Assert.Empty(credentials.Forgotten);
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromMinutes(5));
        await watch.RefreshAsync(manual: true);
        await watch.RefreshAsync();
        Assert.Equal(asked, scene.GitHub.Seen.Count);

        scene.Route($"{R}/pulls/7", scene.PullNow);
        clock.Pass(TimeSpan.FromMinutes(15));
        Assert.Equal(PrFreshness.Current, (await watch.RefreshAsync()).Freshness);
    }

    [Fact]
    public async Task A_limit_met_in_the_middle_of_a_reading_is_waited_out_and_what_was_read_is_incomplete()
    {
        var watch = Watch();
        watch.Start();
        scene.Fail($"{R}/pulls/7/reviews?per_page=100", HttpStatusCode.TooManyRequests, ("retry-after", "120"));

        var status = await watch.RefreshAsync();

        Watching(status, PrWatchReason.RateLimited);
        Assert.Equal(PrCompleteness.Incomplete, status.Snapshot!.Completeness);
        Assert.Equal(Now + TimeSpan.FromSeconds(123.75), status.NextRefreshAt);
    }

    // ---- access ----

    [Fact]
    public async Task A_refusal_that_does_not_say_why_is_waited_out_and_after_three_in_a_row_pauses_the_watch_and_keeps_what_was_seen()
    {
        var watch = Watch();
        watch.Start();
        var seen = await watch.RefreshAsync();
        scene.Fail($"{R}/pulls/7", HttpStatusCode.Forbidden);

        // One 403 with no word of a limit may be GitHub being asked too fast: it is waited out, like no answer.
        clock.Pass(TimeSpan.FromMinutes(2));
        var once = await watch.RefreshAsync();
        Watching(once, PrWatchReason.Refused);
        Assert.Equal((PrFreshness.Stale, 1, Now + TimeSpan.FromSeconds(33.75), seen.Snapshot!.Fingerprint), (once.Freshness, once.Failures, once.NextRefreshAt, once.Snapshot!.Fingerprint));
        Assert.Equal(WatchState.Watching, Kept()!.State);
        clock.Pass(TimeSpan.FromSeconds(34));
        Watching(await watch.RefreshAsync(manual: true), PrWatchReason.Refused);
        // Three in a row is access lost.
        clock.Pass(TimeSpan.FromSeconds(68));
        var paused = await watch.RefreshAsync(manual: true);

        Ended(paused, PrWatchState.Paused, PrWatchReason.AccessLost);
        Assert.Equal((PrFreshness.Stale, seen.Snapshot!.Fingerprint, TimeSpan.FromSeconds(120 + 34 + 68)), (paused.Freshness, paused.Snapshot!.Fingerprint, paused.Age(Now)));
        Assert.Empty(credentials.Forgotten);
        Assert.Equal(WatchState.Paused, Kept()!.State);
        Assert.DoesNotContain("EVILMARKER", Everything(paused, Kept()));
        // Paused, nothing is asked, whoever asks.
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromHours(1));
        await watch.RefreshAsync(manual: true);
        Assert.Equal(asked, scene.GitHub.Seen.Count);

        // Resumed once access is back, it is read again.
        scene.Route($"{R}/pulls/7", scene.PullNow);
        Watching(watch.Resume());
        Assert.Equal(WatchState.Watching, Kept()!.State);
        Assert.Equal(PrFreshness.Current, (await watch.RefreshAsync()).Freshness);
    }

    [Fact]
    public async Task A_credential_GitHub_turns_down_is_forgotten_and_the_watch_pauses()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        scene.Fail($"{R}/pulls/7", HttpStatusCode.Unauthorized);
        scene.GitHub.On("/repos/up/repo", HttpStatusCode.Unauthorized);

        clock.Pass(TimeSpan.FromMinutes(2));
        var paused = await watch.RefreshAsync();

        Ended(paused, PrWatchState.Paused, PrWatchReason.CredentialRejected);
        Assert.NotEmpty(credentials.Forgotten);
        Assert.Equal(PrFreshness.Stale, paused.Freshness);
        Assert.NotNull(paused.Snapshot);
    }

    [Fact]
    public async Task One_source_that_may_not_be_read_does_not_pause_the_watch_and_leaves_the_snapshot_incomplete()
    {
        var watch = Watch();
        watch.Start();
        scene.Fail($"{R}/commits/{HeadA}/check-runs?per_page=100&filter=all", HttpStatusCode.Forbidden);

        var status = await watch.RefreshAsync();

        Watching(status);
        Assert.Equal((PrFreshness.Current, PrCompleteness.Incomplete), (status.Freshness, status.Snapshot!.Completeness));
        Assert.Equal(PrSourceState.Denied, status.Snapshot.Sources.Single(s => s.Source == PrSource.Checks).State);
    }

    [Fact]
    public async Task A_link_that_no_longer_names_the_pull_request_pauses_the_watch_until_it_is_linked_again()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        // The name answers for a repository with another id: renamed, moved, or deleted and made again.
        var remade = Repo(Up);
        remade["node_id"] = "R_kgDORemade";
        scene.GitHub.On("/repos/up/repo", remade);

        clock.Pass(TimeSpan.FromMinutes(2));
        var paused = await watch.RefreshAsync();

        Ended(paused, PrWatchState.Paused, PrWatchReason.IdentityChanged);
        Assert.Equal(PrFreshness.Stale, paused.Freshness);
        // Nothing of the pull request was read under the changed name.
        Assert.DoesNotContain(scene.GitHub.Paths.Skip(scene.GitHub.Paths.ToList().LastIndexOf("/repos/up/repo")), p => p.Contains("/check-runs"));
    }

    // ---- over ----

    [Theory]
    [InlineData(false, PrWatchReason.Closed)]
    [InlineData(true, PrWatchReason.Merged)]
    public async Task A_pull_request_that_is_closed_or_merged_is_watched_no_more(bool merged, string reason)
    {
        var watch = Watch();
        watch.Start();
        var seen = await watch.RefreshAsync();
        (scene.State, scene.Merged) = ("closed", merged);

        clock.Pass(TimeSpan.FromMinutes(2));
        var stopped = await watch.RefreshAsync();

        Ended(stopped, PrWatchState.Stopped, reason);
        Assert.Equal((Now, PrFreshness.Stale, seen.Snapshot!.Fingerprint), (stopped.StoppedAt, stopped.Freshness, stopped.Snapshot!.Fingerprint));
        // When it stopped, and why, is kept.
        var kept = Kept()!;
        Assert.Equal(WatchState.Stopped, kept.State);
        Assert.StartsWith(reason + ":", kept.Why);
        Assert.Contains("2030-01-15 08:02", kept.Why);
        // Nothing sets it going again: it is linked anew, or not at all.
        var asked = scene.GitHub.Seen.Count;
        Assert.Equal(PrWatchState.Stopped, watch.Resume().State);
        await watch.RefreshAsync(manual: true);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
    }

    [Fact]
    public async Task A_watch_that_has_asked_as_much_as_it_may_stops()
    {
        var watch = Watch(new PullRequestWatchOptions { MaxRequests = 30 });
        watch.Start();
        var read = await watch.RefreshAsync();
        Watching(read);
        Assert.True(scene.GitHub.Seen.Count < 30, scene.GitHub.Seen.Count.ToString());

        // The next reading runs out in the middle: it is given up at the thirtieth request, never one more, and nothing of it is shown.
        var stopped = await watch.RefreshAsync(manual: true);

        Ended(stopped, PrWatchState.Stopped, PrWatchReason.BudgetExhausted);
        Assert.Equal((30, 30L), (scene.GitHub.Seen.Count, watch.Requests));
        Assert.Equal((read.Snapshot!.Fingerprint, read.Sequence, PrFreshness.Stale), (stopped.Snapshot!.Fingerprint, stopped.Sequence, stopped.Freshness));
        await watch.RefreshAsync(manual: true);
        Assert.Equal(30, scene.GitHub.Seen.Count);
    }

    [Fact]
    public async Task Under_the_policy_off_nothing_is_watched()
    {
        var watch = Watch(new PullRequestWatchOptions { Policy = PrPolicy.Off });

        Ended(watch.Start(), PrWatchState.Stopped, PrWatchReason.Off);
        await watch.RefreshAsync(manual: true);
        Assert.Empty(scene.GitHub.Seen);
    }

    // ---- pause, resume, unlink ----

    [Fact]
    public async Task The_person_pauses_resumes_and_unlinks_and_each_is_kept()
    {
        var watch = Watch();
        watch.Start();
        var seen = await watch.RefreshAsync();

        Ended(PauseBy(watch), PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Null(watch.Status.NotKept);
        Assert.Equal((WatchState.Paused, true), (Kept()!.State, Kept()!.Why!.StartsWith("byPerson:")));
        var asked = scene.GitHub.Seen.Count;
        clock.Pass(TimeSpan.FromHours(1));
        Assert.Equal((PrFreshness.Stale, seen.Snapshot!.Fingerprint), ((await watch.RefreshAsync(manual: true)) is var s ? (s.Freshness, s.Snapshot!.Fingerprint) : default));
        Assert.Equal(asked, scene.GitHub.Seen.Count);

        // What the person paused, only the person sets going again.
        Ended(watch.Resume(), PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Equal(WatchState.Paused, Kept()!.State);
        var resumed = ResumeBy(watch);
        Watching(resumed);
        Assert.Equal((Now, WatchState.Watching), (resumed.NextRefreshAt, Kept()!.State));
        Assert.Equal(2, (await watch.RefreshAsync()).Sequence);

        var temp = new EngineeringTempStore(data.Path, clock);
        Assert.NotEmpty(Directory.GetFiles(temp.Folder, "*.entry"));
        Ended(UnlinkBy(watch), PrWatchState.Stopped, PrWatchReason.Unlinked);
        Assert.Null(watch.Status.NotKept);
        Assert.Equal(WatchState.Stopped, Kept()!.State);
        Assert.Empty(Directory.GetFiles(temp.Folder, "*.entry"));   // other people's words are not kept for a pull request that is no longer linked
        Assert.Equal(PrWatchState.Stopped, ResumeBy(watch).State);
        // Nothing of its pages or its counting is named in the journal any more.
        Assert.Empty(Journals.Open(data, clock).Read().State.Cursors);
    }

    [Fact]
    public async Task A_reading_under_way_is_given_up_when_the_watch_is_paused_or_LlamaTree_closes()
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
        var reading = Task.Run(() => watch.RefreshAsync());
        Assert.True(reached.Wait(TimeSpan.FromSeconds(30)));

        var closed = watch.Shutdown();
        gate.Set();
        var ended = await reading;

        Ended(closed, PrWatchState.Stopped, PrWatchReason.Shutdown);
        // What the reading that was under way came to is not shown: nothing was observed.
        Assert.Equal((PrWatchState.Stopped, PrFreshness.None, null), (ended.State, ended.Freshness, ended.Snapshot));
        Assert.Equal((PrWatchState.Stopped, null), (watch.Status.State, watch.Status.Snapshot));
        Assert.DoesNotContain(scene.GitHub.Paths, p => p.Contains("/reviews"));
        // The journal keeps that it is to be watched again, and since when it isn't.
        Assert.Equal((WatchState.Paused, true), (Kept()!.State, Kept()!.Why!.StartsWith("shutdown:")));
    }

    [Fact]
    public async Task A_refresh_can_be_given_up_by_whoever_asked_and_the_watch_goes_on()
    {
        var watch = Watch();
        watch.Start();
        using var stop = new CancellationTokenSource();
        scene.Before = path => { if (path.Contains("/statuses")) stop.Cancel(); };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch.RefreshAsync(ct: stop.Token));

        // Whoever asked has stopped waiting. The reading is the watch's: it goes on, and whoever asks next gets it.
        Watching(watch.Status);
        var read = await watch.RefreshAsync(manual: true);
        Assert.Equal((1L, PrFreshness.Current, false), (read.Sequence, read.Freshness, read.Refreshing));
        Assert.Single(scene.GitHub.Paths, p => p.EndsWith("/statuses?per_page=100"));
    }

    // ---- restarts, windows, the journal ----

    [Fact]
    public async Task After_a_restart_the_watch_goes_on_where_it_was_and_reads_only_what_changed()
    {
        var first = Watch(out var owner);
        first.Start();
        var seen = await first.RefreshAsync();
        first.Shutdown();
        owner!.Release();
        var full = scene.Full.Count;

        // LlamaTree is started again: another window, another holder, nothing in memory.
        clock.Pass(TimeSpan.FromMinutes(10));
        var second = Watch(window: "window-2");
        var started = second.Start();
        Watching(started);
        Assert.Equal((PrFreshness.None, WatchState.Watching), (started.Freshness, Kept()!.State));
        scene.Unchanged.Clear();

        var again = await second.RefreshAsync();

        // Its readings are numbered on from the ones before, and GitHub was asked only whether anything changed.
        Assert.Equal((2L, seen.Snapshot!.Fingerprint, PrFreshness.Current), (again.Sequence, again.Snapshot!.Fingerprint, again.Freshness));
        Assert.Equal(full + 2, scene.Full.Count);   // the pull request as the link is checked against it, before and after, which is asked in full
        // Every page of the reading that has a validator, asked for unless changed and not changed: the pull request (at the beginning and at the end), the
        // test merge's commit, check runs (two pages), check suites, the annotations of one check, statuses, the combined status, workflow runs, the run,
        // its jobs, reviews, comments on lines, the conversation, the rules and the branch. Seventeen. (Review threads are a question, with no validator.)
        Assert.Equal(17, scene.Unchanged.Count);
    }

    [Fact]
    public async Task A_watch_the_person_paused_stays_paused_over_a_restart()
    {
        var first = Watch(out var owner);
        first.Start();
        PauseBy(first);
        first.Shutdown();
        owner!.Release();

        var second = Watch(window: "window-2");

        Ended(second.Start(), PrWatchState.Paused, PrWatchReason.ByPerson);
        await second.RefreshAsync(manual: true);
        Assert.Empty(scene.GitHub.Seen);
        Ended(second.Resume(), PrWatchState.Paused, PrWatchReason.ByPerson);
        Watching(ResumeBy(second));
    }

    [Fact]
    public async Task Only_one_window_watches()
    {
        var one = Watch(out var ownerOfOne);
        Watching(one.Start());
        var other = Watch(window: "window-2");

        var refused = other.Start();

        // It waits: not paused, and asking for the lease again whenever a reading is due.
        Watching(refused, PrWatchReason.NotOwner);
        Assert.Equal(Now + TimeSpan.FromSeconds(60), refused.NextRefreshAt);
        Watching(await other.RefreshAsync(manual: true), PrWatchReason.NotOwner);
        Assert.Empty(scene.GitHub.Seen);
        // And the first goes on as it was.
        Assert.Equal(PrFreshness.Current, (await one.RefreshAsync()).Freshness);
        Assert.Equal(WatchState.Watching, Kept()!.State);
        // Once the first has gone, the second reads at its next turn, on from where the first was.
        one.Shutdown();
        ownerOfOne!.Release();
        clock.Pass(TimeSpan.FromSeconds(61));
        var taken = await other.RefreshAsync();
        Watching(taken);
        Assert.Equal((2L, PrFreshness.Current), (taken.Sequence, taken.Freshness));
    }

    [Fact]
    public async Task A_window_that_lost_the_lease_stops_reading_and_writes_nothing_more()
    {
        var one = Watch(out var owner);
        one.Start();
        await one.RefreshAsync();
        // The window slept; another, which saw the lease unchanged for its whole length, took it.
        var other = Watch(window: "window-2");
        Watching(other.Start(), PrWatchReason.NotOwner);
        clock.Pass(TimeSpan.FromMinutes(11));
        Assert.Equal(2, (await other.RefreshAsync()).Sequence);
        var asked = scene.GitHub.Seen.Count;

        var late = await one.RefreshAsync(manual: true);

        // Back to waiting, with what it last saw, said to be old.
        Watching(late, PrWatchReason.NotOwner);
        Assert.Equal((PrFreshness.Stale, 1L, Now + TimeSpan.FromSeconds(60)), (late.Freshness, late.Sequence, late.NextRefreshAt));
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        Assert.Equal(WatchState.Watching, Kept()!.State);   // the other's, untouched
        Assert.Equal(2, Journals.Open(data, clock).Read().State.Cursor(JournalPageStore.CursorName(Link.Fingerprint))!.Sequence);
    }

    [Fact]
    public async Task A_watch_the_journal_held_back_is_set_going_again_only_by_the_person()
    {
        var first = Watch(out var owner);
        first.Start();
        await first.RefreshAsync();
        owner!.Release();
        // The journal's last change is lost, and it is brought back from the copy before it.
        var journal = Journals.Open(data, clock);
        var whole = File.ReadAllBytes(journal.Path);
        File.WriteAllBytes(journal.Path, whole[..(whole.Length / 2)]);
        Assert.Equal(WatchState.Held, Kept()!.State);

        var second = Watch(window: "window-2");
        Ended(second.Start(), PrWatchState.Paused, PrWatchReason.Held);
        var asked = scene.GitHub.Seen.Count;
        await second.RefreshAsync(manual: true);
        // Not by the host, not by linking again, not by a watch made anew with a higher policy.
        Ended(second.Resume(), PrWatchState.Paused, PrWatchReason.Held);
        Ended(RelinkBy(Watch(window: "window-2")), PrWatchState.Paused, PrWatchReason.Held);
        Ended(Watch(new PullRequestWatchOptions { Policy = PrPolicy.PublishRepairs }, window: "window-2").Start(), PrWatchState.Paused, PrWatchReason.Held);
        Assert.Equal((asked, WatchState.Held, PrPolicy.Observe), (scene.GitHub.Seen.Count, Kept()!.State, Kept()!.Policy));

        // The person sets it going, and that is kept. The copy still has the first window's lease, which is its holder's until
        // it runs out (the lost change may have been anything but its giving back): this window waits for it, and reads then.
        Watching(ResumeBy(second), PrWatchReason.NotOwner);
        Assert.Equal(WatchState.Watching, Kept()!.State);
        await second.RefreshAsync(manual: true);
        Assert.Equal(asked, scene.GitHub.Seen.Count);
        clock.Pass(TimeSpan.FromMinutes(11));
        Assert.Equal(PrFreshness.Current, (await second.RefreshAsync()).Freshness);
    }

    [Fact]
    public async Task A_watch_held_back_whose_lease_ran_out_is_held_all_the_same_and_reads_once_the_person_set_it_going_and_the_lease_was_seen_to_run_out()
    {
        var first = Watch(out var owner);
        first.Start();
        await first.RefreshAsync();
        owner!.Release();
        var journal = Journals.Open(data, clock);
        var whole = File.ReadAllBytes(journal.Path);
        File.WriteAllBytes(journal.Path, whole[..(whole.Length / 2)]);
        // The copy's lease is honoured for as long as it lasts, and that has passed.
        clock.Pass(TimeSpan.FromMinutes(11));

        var second = Watch(window: "window-2");
        Ended(second.Start(), PrWatchState.Paused, PrWatchReason.Held);
        var asked = scene.GitHub.Seen.Count;
        await second.RefreshAsync(manual: true);
        Ended(second.Resume(), PrWatchState.Paused, PrWatchReason.Held);
        Assert.Equal((asked, WatchState.Held), (scene.GitHub.Seen.Count, Kept()!.State));

        // Set going by the person, which is kept at once. The lease the copy has is nobody's, but that is not taken from the time of day:
        // this window reads once it has itself seen it unchanged for its whole length.
        Watching(ResumeBy(second), PrWatchReason.NotOwner);
        Assert.Equal(("window-1", WatchState.Watching, asked), (Journals.Open(data, clock).Read().State.Leases.Single().Holder, Kept()!.State, scene.GitHub.Seen.Count));
        clock.Pass(TimeSpan.FromMinutes(11));
        Assert.Equal(PrFreshness.Current, (await second.RefreshAsync()).Freshness);
        Assert.Equal("window-2", Journals.Open(data, clock).Read().State.Leases.Single().Holder);
    }

    [Fact]
    public async Task A_journal_that_cannot_be_read_is_not_watched_under()
    {
        Directory.CreateDirectory(Journals.Open(data, clock).Folder);
        File.WriteAllText(Journals.Open(data, clock).Path, "{ not a journal");

        var watch = Watch();

        Ended(watch.Start(), PrWatchState.Paused, PrWatchReason.Journal);
        await watch.RefreshAsync(manual: true);
        Assert.Empty(scene.GitHub.Seen);
    }

    // ---- the credential ----

    [Fact]
    public async Task The_credential_is_in_nothing_a_watch_says_or_keeps()
    {
        var watch = Watch();
        var said = new List<PrWatchStatus>();
        watch.Changed += said.Add;
        watch.Start();
        scene.Route($"{R}/issues/7/comments?per_page=100", () => new System.Text.Json.Nodes.JsonArray(Comment(401, 2003, "my token is " + FakeCredentials.Token)));
        await watch.RefreshAsync();
        scene.Fail($"{R}/pulls/7", HttpStatusCode.Forbidden);
        clock.Pass(TimeSpan.FromMinutes(2));
        await watch.RefreshAsync();
        watch.Shutdown();

        Assert.NotEmpty(said);
        Assert.DoesNotContain(FakeCredentials.Token, Everything([.. said, watch.Status]));
        var files = Directory.GetFiles(data.Path, "*", SearchOption.AllDirectories);
        Assert.True(files.Length >= 2, files.Length.ToString());
        Assert.All(files, f => Assert.DoesNotContain(FakeCredentials.Token, File.ReadAllText(f)));
        Assert.All(scene.GitHub.Seen, s => Assert.DoesNotContain(FakeCredentials.Token, s.Uri.OriginalString));
    }
}
