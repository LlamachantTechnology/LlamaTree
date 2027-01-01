using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

public sealed class EngineeringGitHubAutomationTests : IDisposable, IAutomationHost
{
    private readonly TempFolder temp = new();
    private readonly PrLink link = PrScene.Link with { HeadRepositoryId = PrScene.Link.BaseRepositoryId };
    private readonly EngineeringJournal journal;
    private readonly JournalClock clock = new(T0);
    private readonly byte[] key = Enumerable.Repeat((byte)17, 32).ToArray();
    private static string Sha(char which) => new(which, 40);
    private AutomationObservation seen = new("user", "author", "producer", "ci-v1", "generation1", Sha('1'), Sha('a'),
        "failed", "boundary", ["src/Bookings.cs"], true, true, false);
    private int reads, children, reviews, pushes;
    public bool CanBindPush { get; set; } = true;

    [Fact]
    public async Task An_unbound_provider_cannot_grant_or_start_work_even_with_a_prior_approval()
    {
        CanBindPush = false;
        Assert.Throws<ArgumentException>(() => Authorize(Grant()));
        CanBindPush = true;
        Authorize(Grant());
        Assert.False(Window().Status().NeedsPerson);
        CanBindPush = false;
        Assert.True(Window().Status().NeedsPerson);
        var paused = await Window().TickAsync();
        Assert.True(paused.NeedsPerson);
        Assert.Contains("Git account", paused.Reason);
        Assert.Equal((0, 0, 0), (reads, children, pushes));
        Assert.Empty(journal.Read().State.Actions);
    }
    private bool unchanged, uncertain, interrupted;
    private Func<CancellationToken, Task>? hold;
    private Action? inFlight;

    public EngineeringGitHubAutomationTests()
    {
        File.WriteAllText(Path.Combine(temp.Path, EngineeringFeature.FileName), """{"preview":true}""");
        journal = Open(temp, clock);
        Ok(Set(journal, link, WatchState.Watching, PrPolicy.Observe, clock: clock));
    }
    public void Dispose() => temp.Dispose();
    private ProjectAutomation Window(byte[]? seal = null) => new(temp.Path, journal, link, seal ?? key, this, clock);
    private RepairGrant Grant(string mode = PrPolicy.PublishRepairs) => new(link.Fingerprint, mode, "user", seen.Head, seen.Base,
        seen.Generation, ["author"], ["producer"], ["src/**"], ["ci-v1"], new(5, 5000, 1), 2, T0.AddHours(2));
    private void Authorize(RepairGrant grant)
    {
        Ok(Set(journal, link, WatchState.Watching, grant.Policy, clock: clock));
        var window = Window();
        window.Approve(grant, seen, Acting(ProjectAutomation.GrantAct, window.Subject(grant), clock));
    }

    Task<AutomationObservation> IAutomationHost.ObserveAsync(CancellationToken ct)
    {
        reads++;
        return Task.FromResult(seen);
    }

    async Task<AutomationCandidate> IAutomationHost.RepairAsync(AutomationReservation reservation, CancellationToken ct)
    {
        Assert.Equal(1, Window().Status().Active);
        Assert.Equal(children + 1, Window().Status().Spent);
        Assert.Equal(seen.Head, reservation.Head);
        children++;
        if (hold != null) await hold(ct);
        reviews++;
        return new(unchanged ? seen.Head : Sha((char)(seen.Head[0] + 1)), ["src/Bookings.cs"], true, !unchanged);
    }

    async Task<PublicationResult> IAutomationHost.PublishAsync(GrantUse permit, CancellationToken ct)
    {
        if (interrupted) throw new IOException("Before the action was prepared");
        var intent = new ActionIntent(permit.Id, ActionOperation.Push, new(link.Host, link.BaseRepositoryId, link.HeadRef, null),
            [new(RemoteWhat.Ref, link.HeadRef, seen.Head), new(RemoteWhat.Ref, link.BaseRef, seen.Base)], permit.Commit,
            null, permit.Authorization, [link.Fingerprint], DispatchStatus.Prepared, null);
        var queue = new RemoteActionQueue(journal, link);
        await queue.DispatchAsync(intent, null, () => Task.FromResult<Func<Task<HostDelivery>>>(() =>
        {
            pushes++;
            seen = seen with { Head = permit.Commit, Checks = "pending" };
            inFlight?.Invoke();
            return Task.FromResult(uncertain ? HostDelivery.Unknown : HostDelivery.Sent);
        }), ct, permit);
        return uncertain ? new(DispatchStatus.Unknown, "No answer") : Confirm(permit.Id);
    }

    private PublicationResult Confirm(string id)
    {
        var q = new RemoteActionQueue(journal, link);
        var saved = q.Reconcile(q.Find(id)!, new(RemoteWhat.Ref, link.HeadRef, seen.Head, clock.Wall));
        return new(saved.Status, "Branch received", true, Receipt: saved.Receipt);
    }
    Task<PublicationResult> IAutomationHost.ReconcileAsync(string id, CancellationToken ct) => Task.FromResult(Confirm(id));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Three_successive_heads_share_one_cap_and_observation_alone_has_no_side_effects(bool publish)
    {
        if (publish) Authorize(Grant());
        for (int i = 1; i <= 3; i++)
        {
            if (!publish) seen = seen with { Head = Sha((char)('0' + i)) };
            Assert.Equal(Sha((char)('0' + i)), seen.Head);
            seen = seen with { Checks = "failed", Failure = "finding-" + i };
            var result = await Window().TickAsync();
            if (!publish)
            {
                Assert.Equal("observe", result.State);
                continue;
            }
            if (i == 3)
            {
                Assert.Equal("limit", result.State);
                Assert.Equal(0, result.Remaining);
                Assert.True(result.NeedsPerson);
                break;
            }
            Assert.Equal("waiting", result.State);
            Assert.Equal("waiting", (await Window().TickAsync()).State);
            Assert.Equal(2 - i, result.Remaining);
            Assert.Equal(i, pushes);
        }
        Assert.Equal(publish ? (2, 2, 2) : (0, 0, 0), (children, reviews, pushes));
        Assert.Equal(pushes, journal.Read().State.Actions.Count);
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("author")]
    [InlineData("producer")]
    [InlineData("head")]
    [InlineData("target")]
    [InlineData("recreated")]
    [InlineData("scope")]
    [InlineData("profile")]
    [InlineData("trust")]
    [InlineData("permission")]
    [InlineData("unavailable")]
    [InlineData("conflict")]
    [InlineData("expired")]
    public async Task Any_drift_pauses_without_dispatch_and_requires_a_new_approval(string why)
    {
        Authorize(Grant());
        var original = seen;
        if (why == "expired") clock.Pass(TimeSpan.FromHours(3));
        seen = why switch
        {
            "actor" => seen with { Account = "someone" },
            "author" => seen with { Author = "someone" },
            "producer" => seen with { Producer = "other" },
            "head" => seen with { Head = Sha('9') },
            "target" => seen with { Base = Sha('b') },
            "recreated" => seen with { Generation = "second" },
            "scope" => seen with { Paths = ["src/../secret"] },
            "profile" => seen with { Profile = "ci-v2" },
            "trust" => seen with { Trusted = false },
            "permission" => seen with { Allowed = false },
            "unavailable" => seen with { Checks = "unknown" },
            "conflict" => seen with { Conflict = true },
            _ => seen
        };
        Assert.True((await Window().TickAsync()).NeedsPerson);
        seen = original;
        Assert.True((await Window().TickAsync()).NeedsPerson);
        Assert.Equal((0, 0), (children, pushes));
    }

    [Fact]
    public async Task An_untrusted_grant_bad_budget_or_replayed_control_never_authorizes_work()
    {
        var g = Grant();
        Ok(Set(journal, link, WatchState.Watching, g.Policy, clock: clock));
        var w = Window();
        var click = Acting(ProjectAutomation.GrantAct, w.Subject(g), clock);
        Assert.Throws<ArgumentException>(() => w.Approve(g with { Cap = 3 }, seen, click));
        Assert.Throws<ArgumentException>(() => w.Approve(g, seen, null));
        Assert.Throws<ArgumentException>(() => Authorize(g with { Allowance = new(0, 5000, 1) }));
        Assert.Throws<ArgumentException>(() => Authorize(g with { Allowance = new(5, 0, 1) }));
        w.Approve(g, seen, click);
        Assert.Throws<ArgumentException>(() => w.Approve(g, seen, click));
        Assert.True((await Window(new byte[32]).TickAsync()).NeedsPerson);
        Assert.Equal(0, children);
        Assert.Equal("waiting", (await w.TickAsync()).State);
    }

    [Fact]
    public async Task An_uncertain_write_is_read_back_before_advancing_and_no_second_child_starts()
    {
        Authorize(Grant());
        uncertain = true;
        Assert.Equal("reconcile", (await Window().TickAsync()).State);
        Assert.Equal(Sha('1'), Window().Status().Head);
        var next = await Window().TickAsync();
        Assert.Equal("waiting", next.State);
        Assert.Equal(Sha('2'), next.Head);
        Assert.Equal((1, 1), (children, pushes));
    }

    private sealed class ContendedGrant : JournalFiles
    {
        public int Misses { get; private set; }
        public override IDisposable? Lock(string path)
        {
            if (Misses != 0) return base.Lock(path);
            // A second window still holds the file on the first attempt, then releases it.
            using var other = new JournalFiles().Lock(path);
            Assert.NotNull(other);
            Misses++;
            return base.Lock(path);
        }
    }

    [Fact]
    public void Stop_waits_for_a_window_finishing_its_policy_write()
    {
        Authorize(Grant());
        var files = new ContendedGrant();
        var window = new ProjectAutomation(temp.Path, journal, link, key, this, clock, files);
        window.Stop(Acting(JournalActs.EndWatch, JournalActs.Ending(link.Fingerprint, false), clock));
        Assert.Equal(1, files.Misses);
        Assert.Equal("stopped", Window().Status().State);
        Assert.Equal((0, 0, 0), (children, reviews, pushes));
    }

    [Fact]
    public async Task Two_windows_reserve_once_and_persistent_stop_cancels_only_owned_work()
    {
        Authorize(Grant());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hold = ct => { started.SetResult(); return Task.Delay(Timeout.InfiniteTimeSpan, ct); };
        var running = Window().TickAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("working", (await Window().TickAsync()).State);
        Stop();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        var before = reads;
        Assert.Equal("stopped", (await Window().TickAsync()).State);
        Assert.Equal(before, reads);
        Assert.Equal((1, 0, 0), (children, reviews, pushes));
        Assert.Equal(1, Window().Status().Spent);
    }

    [Fact]
    public async Task A_crash_before_prepare_pauses_without_sending_or_waiting_for_a_nonexistent_receipt()
    {
        Authorize(Grant());
        interrupted = true;
        await Window().TickAsync();
        Assert.Equal("paused", (await Window().TickAsync()).State);
        Assert.Equal("paused", Window().Status().State);
        Assert.Equal((1, 0), (children, pushes));
        Assert.Empty(journal.Read().State.Actions);
    }

    [Fact]
    public void An_expired_or_downgraded_watch_no_longer_shows_an_active_grant()
    {
        Authorize(Grant() with { Comments = true });
        Assert.True(Window().Status().Comments);
        Ok(Set(journal, link, WatchState.Watching, PrPolicy.Observe, clock: clock));
        Assert.False(Window().Status().Comments);
        Authorize(Grant() with { Comments = true });
        clock.Pass(TimeSpan.FromHours(3));
        Assert.True(Window().Status().NeedsPerson);
        Assert.False(Window().Status().Comments);
    }

    private void Stop() => Window().Stop(Acting(JournalActs.EndWatch, JournalActs.Ending(link.Fingerprint, false), clock));

    [Fact]
    public async Task Stop_during_delivery_keeps_the_receipt_and_prevents_further_dispatch()
    {
        Authorize(Grant());
        inFlight = Stop;
        var result = await Window().TickAsync();
        Assert.Equal("stopped", result.State);
        Assert.Equal(Sha('2'), Assert.Single(journal.Read().State.Actions).Receipt!.Value);
        Assert.Equal("stopped", (await Window().TickAsync()).State);
        Assert.Equal((1, 1), (children, pushes));
    }

    [Fact]
    public async Task Local_only_never_sends_and_off_does_not_even_read()
    {
        Authorize(Grant(PrPolicy.RepairLocally));
        Assert.Equal("local", (await Window().TickAsync()).State);
        Assert.Equal((1, 1, 0), (children, reviews, pushes));
        var before = reads;
        Ok(Set(journal, link, WatchState.Stopped, PrPolicy.Off, "Off", clock));
        await Window().TickAsync();
        Assert.Equal(before, reads);
    }

    [Fact]
    public async Task No_change_or_a_repeated_equivalent_failure_stops_the_loop()
    {
        Authorize(Grant() with { Cap = 4 });
        Assert.Equal("waiting", (await Window().TickAsync()).State);
        seen = seen with { Checks = "failed" };
        Assert.Equal("waiting", (await Window().TickAsync()).State);
        seen = seen with { Checks = "failed" };
        Assert.True((await Window().TickAsync()).NeedsPerson);
        Assert.Equal(2, pushes);
        unchanged = true;
        seen = seen with { Failure = "new" };
        Authorize(Grant() with { Cap = 4 });
        Assert.True((await Window().TickAsync()).NeedsPerson);
        Assert.Equal((3, 2), (children, pushes));
    }

    [Fact]
    public void Retry_permissions_are_separate_and_each_failing_attempt_costs_at_most_once()
    {
        var grant = Grant();
        Authorize(grant);
        Assert.Null(Window().ReserveRetry(seen, "9001", 1));
        Authorize(grant with { RetryMinutes = 5 });
        Assert.Equal(5, Window().ReserveRetry(seen, "9001", 1)!.Minutes);
        Assert.Null(Window().ReserveRetry(seen, "9001", 1));
        Assert.False(Window().Status().Comments);
    }
}
