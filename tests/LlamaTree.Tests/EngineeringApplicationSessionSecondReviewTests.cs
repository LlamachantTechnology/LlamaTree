using System.Diagnostics;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>What the second reading of the session host found, each as a test of its own.</summary>
public partial class EngineeringApplicationSessionTests
{
    /// <summary>A session prepared with the request exactly as it is given (the person's word in it not asked for again), stopped at once: how far it got, and what it says.</summary>
    private async Task<(string Stage, AppSessionReport Report)> PreparedWithAsync(AppSessions host, AppSessionRequest request)
    {
        var session = await host.PrepareAsync(request);
        lock (made) made.Add(session);
        var stage = session.Stage;
        await session.StopAsync();
        var report = session.Collect();
        said.WriteLine($"{stage}, {report.Outcome}{(report.Reason != null ? "/" + report.Reason : "")}: {report.Why}");
        return (stage, report);
    }

    private static ScenarioRef WithIdentity(ScenarioRef a, string? identity) =>
        new() { Id = a.Id, Version = a.Version, Digest = a.Digest, Required = a.Required, Role = a.Role, Approval = a.Approval, At = a.At, By = a.By, Identity = identity };

    /// <summary>
    /// What the host says of a go whose application it started and that did not end whole: which go, of what, how it
    /// was put away and what the host saw of the application (<paramref name="trouble"/>), with the build it made and no
    /// process; under the host's check value, and never to be had as a whole go.
    /// </summary>
    private static void StartedAs(AppSessions host, AppSessionReport report, AppSessionRequest request, string trouble)
    {
        var started = host.Started(report);
        Assert.NotNull(started);
        Assert.Equal((report.InvocationId, report.SessionId, request.Commit, request.Pinned.Spec.Profile, request.Pinned.Identity, report.Observed.Build, (string?)null, report.Cleanup, trouble),
            (started.InvocationId, started.SessionId, started.Commit, started.Profile, started.Identity, started.Build, started.Process, started.Cleanup, started.Trouble));
        Assert.True(started.Sequence > 0 && started.Tree.Length == 40 && started.Purpose == request.Purpose && started.RunId == (request.RunId ?? ""), "the rest of what it says");
        Assert.True(report.Go == null && host.Vouched(report.NotWhole) == null, "A go that did not end whole was to be had as a whole one.");
        foreach (var altered in new[]
        {
            report.NotWhole! with { Whole = true }, report.NotWhole with { Trouble = trouble == AppHostTrouble.Ended ? null : AppHostTrouble.Ended }, report.NotWhole with { Trouble = null }, report.NotWhole with { Cleanup = AppCleanup.Failed },
            report.NotWhole with { Sequence = report.NotWhole.Sequence + 1 }, report.NotWhole with { Build = "sha256:" + new string('0', 64) },
        })
            Assert.True(host.Started(report with { NotWhole = altered }) == null && host.Vouched(altered) == null);
    }

    // ---------------------------------------------------------------- 1: a limit, however the driver ends

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_subsecond_listing_timeout_names_the_limit_at_entry_and_during_a_read(int expireOn)
    {
        using var copy = new TempFolder();
        File.WriteAllText(Path.Combine(copy.Path, "entry.txt"), "contents");
        var limit = TimeSpan.FromMilliseconds(300);
        var before = limit - TimeSpan.FromTicks(1);
        Assert.NotNull(AppBuildManifest.Listed(copy.Path, "entry.txt", out _, out _, default, limit, _ => before));
        var ticks = 0;
        Assert.Null(AppBuildManifest.Listed(copy.Path, "entry.txt", out var why, out var reason, default,
            limit, _ => ++ticks == expireOn ? limit : before));
        Assert.Equal(expireOn, ticks);
        Assert.Equal(AppSessionReason.ListTimeout, reason);
        Assert.Contains("300 ms", why);
    }

    [BookingSampleFact]
    public async Task A_driver_that_ends_as_its_time_is_up_overran_however_it_ends()
    {
        // The manifest and the driver each get this limit on their own clock. Keep
        // the real files, hashes, driver timer and callbacks. Control only listing time.
        var interaction = TimeSpan.FromMilliseconds(300);
        var listing = interaction - TimeSpan.FromMilliseconds(1);
        var host = new AppSessions(Sessions, HostData, null, GitOptions())
        {
            AboveTop = temp.Path,
            Clock = (what, elapsed) => what == "list" ? listing : elapsed,
        };
        var asked = await RequestAsync(limits: Limits with { Interaction = interaction });
        await using var build = await host.BuildOnceAsync(Asked(asked));
        Assert.True(build.Report.Outcome == AppSessionOutcome.Ok, build.Report.Why + build.Report.BuildOutput);
        // The three ways a driver ends in the very moment its token is cancelled, each from inside the cancellation itself or as its first consequence.
        var drivers = new (string How, Func<AppBound, CancellationToken, Task> Driver)[]
        {
            ("it returns well from the token's own callback", (_, ct) => { var t = new TaskCompletionSource(); ct.Register(() => t.TrySetResult()); return t.Task; }),
            ("it ends as cancelled from the token's own callback", (_, ct) => { var t = new TaskCompletionSource(); ct.Register(() => t.TrySetCanceled(ct)); return t.Task; }),
            ("it waits a minute on the token", (_, ct) => Task.Delay(TimeSpan.FromSeconds(60), ct)),
        };
        foreach (var (how, driver) in drivers)
            for (var i = 0; i < 4; i++)
            {
                var entered = false;
                var report = await RunAsync(host, asked with { InvocationId = NewGo(), Build = build }, (bound, token) =>
                {
                    entered = true;
                    return driver(bound, token);
                });
                Assert.True(entered, report.Why);
                Assert.True((report.Outcome, report.Reason, report.Completion) == (AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, AppCompletion.Interrupted),
                    $"{how}, go {i + 1}: {report.Outcome}/{report.Reason}, {report.Completion}. {report.Why}");
                // A go that overran says no process and no go, and the host vouches for none.
                Assert.Contains("300 ms", report.Why);
                Assert.True(report.Go == null && report.Observed.Process == null && !host.Vouches(report.Go) && host.Vouched(report.Go) == null, how);
                NothingLeft(host, report);
            }

        // At the exact cutoff the same copy must instead fail before the driver runs.
        listing = interaction;
        var ran = false;
        var late = await RunAsync(host, asked with { InvocationId = NewGo(), Build = build },
            (_, _) => { ran = true; return Task.CompletedTask; });
        Assert.False(ran);
        Assert.Equal((AppSessionOutcome.Inconclusive, AppSessionReason.ListTimeout, AppCompletion.Unreliable),
            (late.Outcome, late.Reason, late.Completion));
        Assert.Contains("before it was driven", late.Why);
        Assert.Contains("300 ms", late.Why);
        Assert.Null(late.Go);
        NothingLeft(host, late);
    }

    // ---------------------------------------------------------------- 2: a build made once asks leave like a go

    [BookingSampleFact]
    public async Task A_build_made_once_needs_the_same_leave_as_a_go()
    {
        var journal = new EngineeringJournal(Path.Combine(temp.Path, "data"), "sessions-test");
        var host = Host(journal);
        void NotBuilt(AppSharedBuild build, string when)
        {
            said.WriteLine($"{when}: {build.Report.Stage}, {build.Report.Outcome}/{build.Report.Reason}. {build.Report.Why}");
            Assert.True((build.Report.Outcome, build.Report.Reason) == (AppSessionOutcome.Refused, AppSessionReason.NotReserved), $"{when}: {build.Report.Outcome}/{build.Report.Reason}");
            // Nothing copied out, nothing built.
            Assert.True(build.Report.Build == null && build.Report.Root.Length == 0 && build.Report.BuildOutput.Length == 0, when);
        }

        // For a candidate, and no reservation named: the candidate's build is not run.
        await using (var none = await host.BuildOnceAsync(Asked((await RequestAsync()) with { Purpose = CheckPurpose.Candidate })))
            NotBuilt(none, "a candidate's build with no reservation");
        // Under a reservation that was made for another go, and with no journal to ask.
        var reserved = await CandidateAsync("reservation-1");
        Assert.True(journal.ReserveInvocation(Reserved(reserved, "reservation-1")).Ok);
        await using (var other = await host.BuildOnceAsync(Asked(reserved with { InvocationId = NewGo() })))
            NotBuilt(other, "under another go's reservation");
        await using (var unasked = await Host().BuildOnceAsync(Asked(reserved)))
            NotBuilt(unasked, "with no journal");

        // Under the reservation made for it: built. The build begins no go, so the reservation is as it was, and the go it was made for is then started from the build with the journal's leave.
        await using (var build = await host.BuildOnceAsync(Asked(reserved)))
        {
            Assert.True(build.Report.Outcome == AppSessionOutcome.Ok && build.Report.Stage == AppSessionStage.Built, build.Report.Why + build.Report.BuildOutput);
            Assert.Equal(InvocationState.Reserved, journal.Read().State.Invocation("reservation-1")!.State);
            var report = await RunAsync(host, reserved with { Build = build }, Nothing);
            Assert.True(report.Outcome == AppSessionOutcome.Ok, report.Why);
            Assert.Equal(InvocationState.Started, journal.Read().State.Invocation("reservation-1")!.State);
        }

        // A journal that was brought back from the copy before it, and that nobody has looked at since, gives no leave for anything, a build included. What it was brought back with it
        // does not vouch for (a go it had reserved is no longer that); and what is reserved in it anew is kept as reserved, and still gives no leave until the journal has been looked at.
        var second = await CandidateAsync("reservation-2");
        Assert.True(journal.ReserveInvocation(Reserved(second, "reservation-2")).Ok);
        Assert.True(journal.ReserveInvocation(Reserved(await CandidateAsync("reservation-3"), "reservation-3")).Ok);
        var whole = File.ReadAllBytes(journal.Path);
        File.WriteAllBytes(journal.Path, whole[..(whole.Length / 2)]);   // the last change is lost
        var view = journal.Read();
        var now = view.State;
        said.WriteLine($"The journal after the loss: problem {view.Problem ?? "none"}, recovered {now.Recovered != null}, unreconciled {now.Unreconciled}, reservation-2 {now.Invocation("reservation-2")?.State ?? "not there"}, reservation-3 {now.Invocation("reservation-3")?.State ?? "not there"}.");
        Assert.True(view.Problem == null && now.Recovered != null && now.Invocation("reservation-2") != null, "The journal was not brought back with the reservation in it, so this says nothing.");
        await using (var held = await host.BuildOnceAsync(Asked(second)))
            NotBuilt(held, "under a reservation the journal was brought back with");
        var fourth = await CandidateAsync("reservation-4");
        Assert.True(journal.ReserveInvocation(Reserved(fourth, "reservation-4")).Ok);
        Assert.Equal(InvocationState.Reserved, journal.Read().State.Invocation("reservation-4")!.State);
        await using (var held = await host.BuildOnceAsync(Asked(fourth)))
        {
            NotBuilt(held, "under a reservation made while the journal is recovering");
            Assert.Contains(JournalCode.Recovering, held.Report.Why);
        }
        var go = await RefusedAsync(host, fourth);
        Assert.Equal((AppSessionReason.NotReserved, (AppSessionBuild?)null, ""), (go.Reason, go.Build, go.Root));
        Assert.Contains(JournalCode.Recovering, go.Why);
        Assert.Equal(InvocationState.Reserved, journal.Read().State.Invocation("reservation-4")!.State);
    }

    // ---------------------------------------------------------------- 3: the identity the run recorded

    [BookingSampleFact]
    public async Task A_scenario_is_built_and_run_only_under_the_identity_the_run_recorded_for_it()
    {
        var host = Host();
        var plain = await RequestAsync();
        // What the run recorded names what the scenario was approved to run with, and that is what was pinned.
        Assert.True(Canonical.IsDigest(plain.Approved.Identity));
        Assert.Equal(plain.Pinned.Identity, plain.Approved.Identity);

        // Recorded for another environment (the same scenario by id, version and contents), and recorded with none: neither is prepared.
        foreach (var identity in new[] { Canonical.Digest("test", JsonValue.Create("another environment")), null })
        {
            var (stage, report) = await PreparedWithAsync(host, Asked(plain with { InvocationId = NewGo(), Approved = WithIdentity(plain.Approved, identity) }));
            Assert.Equal((AppSessionStage.Created, AppSessionOutcome.Refused, AppSessionReason.NotApproved, ""), (stage, report.Outcome, report.Reason, report.Root));
            Assert.Null(host.Started(report));   // nothing was started, so the host has nothing to say of a go
            await using var build = await host.BuildOnceAsync(Asked(plain with { InvocationId = NewGo(), Approved = WithIdentity(plain.Approved, identity) }));
            Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.NotApproved, (AppSessionBuild?)null), (build.Report.Outcome, build.Report.Reason, build.Report.Build));
        }
        // As recorded: prepared.
        var (prepared, _) = await PreparedWithAsync(host, Asked(plain));
        Assert.Equal(AppSessionStage.Prepared, prepared);
    }

    // ---------------------------------------------------------------- 4: the person's word

    [BookingSampleFact]
    public async Task A_persons_word_is_for_one_go_of_one_commit_once_and_not_for_long()
    {
        var host = Host();
        void Refused((string Stage, AppSessionReport Report) got, string when) =>
            Assert.True((got.Stage, got.Report.Outcome, got.Report.Reason, got.Report.Root) == (AppSessionStage.Created, AppSessionOutcome.Refused, AppSessionReason.NotAttended, ""), $"{when}: {got.Stage}, {got.Report.Outcome}/{got.Report.Reason}");

        // Good once: the same word handed in a second time starts nothing, for a session or for a build made once.
        var request = Asked(await RequestAsync());
        Assert.Equal(AppSessionStage.Prepared, (await PreparedWithAsync(host, request)).Stage);
        Refused(await PreparedWithAsync(host, request), "the same word a second time");
        await using (var build = await host.BuildOnceAsync(request))
            Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.NotAttended, (AppSessionBuild?)null), (build.Report.Outcome, build.Report.Reason, build.Report.Build));

        // Given for one go: carried into another go, another commit or another approved scenario and environment, it is nobody's word for that. And a word given for nothing in particular is no word.
        var fresh = Asked(await RequestAsync());
        var elsewhere = Approved(resources: ["somewhere-else"]);
        Refused(await PreparedWithAsync(host, fresh with { InvocationId = NewGo() }), "for another go");
        Refused(await PreparedWithAsync(host, (await RequestAsync("base")) with { InvocationId = fresh.InvocationId, Attended = fresh.Attended }), "for another commit");
        Refused(await PreparedWithAsync(host, (await RequestAsync(scenario: elsewhere)) with { InvocationId = fresh.InvocationId, Attended = fresh.Attended }), "for another scenario and environment");
        Refused(await PreparedWithAsync(host, fresh with { Attended = AppAttendance.ByPerson("a test") }), "given for nothing in particular");
        // Not for long, by the session's own clock.
        var later = new AppSessions(Sessions, HostData) { Clock = (what, really) => what == "attendance" ? TimeSpan.FromHours(1) : really };
        Refused(await PreparedWithAsync(later, Asked(await RequestAsync())), "an hour after it was given");
        // None of that used the word up for the go it was given for.
        Assert.Equal(AppSessionStage.Prepared, (await PreparedWithAsync(host, fresh)).Stage);
    }

    // ---------------------------------------------------------------- 5: the copy is the commit's bytes

    [BookingSampleFact]
    public async Task The_copy_is_the_commits_bytes_whatever_the_persons_git_would_make_of_them_and_is_held_against_the_commit()
    {
        var host = Host();
        var request = await RequestAsync();
        // The person's git is set to change line endings as it writes files out, as Git for Windows is when it is installed with its usual answers.
        Git(null, "config", "core.autocrlf", "true");
        try
        {
            var session = await PrepareAsync(host, request);
            Assert.True(session.Stage == AppSessionStage.Prepared, session.Collect().Why);
            var (same, differ) = (0, new List<string>());
            foreach (var line in Git(null, "ls-tree", "-r", request.Commit).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var tab = line.IndexOf('\t');
                var (blob, path) = (line[..tab].Split(' ')[2], line[(tab + 1)..]);
                var file = Path.Combine([session.Folders!.Copy, .. path.Split('/')]);
                Assert.True(File.Exists(file), path + " is not in the copy.");
                if (Git(null, "hash-object", "--no-filters", file) == blob) same++; else differ.Add(path);
            }
            said.WriteLine($"copy against the commit's blobs: {same} the same, {differ.Count} not ({string.Join(", ", differ.Take(3))})");
            Assert.True(same > 0 && differ.Count == 0, $"{differ.Count} of {same + differ.Count} files of the copy are not the commit's bytes: {string.Join(", ", differ.Take(5))}");
            await session.StopAsync();
        }
        finally { Git(null, "config", "--unset", "core.autocrlf"); }

        // And the copy is held against the commit before anything is built from it or started in it: a file in it that is not the commit's, and nothing is.
        var changed = new AppSessions(Sessions, HostData) { Preparing = s => File.AppendAllText(Path.Combine(s.Folders!.Copy, "Booking.slnx"), "<!-- not the commit's -->") };
        var (stage, report) = await PreparedWithAsync(changed, Asked(await RequestAsync()));
        Assert.Equal((AppSessionStage.Created, AppSessionOutcome.Unavailable, AppSessionReason.CopyDiffers), (stage, report.Outcome, report.Reason));
        Assert.Contains("Booking.slnx", report.Why);
        NothingLeft(changed, report);
    }

    // ---------------------------------------------------------------- 6: a driver left behind

    [BookingSampleFact]
    public async Task A_driver_left_behind_can_say_and_ask_nothing_more_and_what_it_writes_afterwards_is_found()
    {
        var applicationPid = 0;   // learnt from the host as the process is made: a driver of a service is not told which it is
        var host = new AppSessions(Sessions, HostData, null, GitOptions()) { Created = (_, role, created) => { if (role == AppSessionRole.Application) applicationPid = created; } };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wrote = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        AppBound? given = null;
        var request = await RequestAsync(limits: Limits with { Interaction = TimeSpan.FromMilliseconds(300), Cleanup = TimeSpan.FromSeconds(4) });
        var report = await RunAsync(host, request, async (bound, _) =>
        {
            given = bound;
            await release.Task;   // told to stop, and takes no notice
            try
            {
                var word = "taken";
                try { bound.Done(AppCleanupDuty.CloseBrowserContext); }
                catch (InvalidOperationException) { word = "refused"; }
                Directory.CreateDirectory(bound.DriverFolder);
                File.WriteAllText(Path.Combine(bound.DriverFolder, "late.txt"), "written after the session was put away");
                wrote.TrySetResult($"its word was {word}; the application's process is its to ask about: {bound.Owns(applicationPid)}");
            }
            catch (Exception ex) { wrote.TrySetResult("threw " + ex.GetType().Name + ": " + ex.Message); }
        });
        try
        {
            Say(report);
            Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, AppCleanup.Uncertain), (report.Outcome, report.Reason, report.Cleanup));
            // A go that could not be put away is always one the host has a word about: whoever judges goes learns of that from the host and from nobody else.
            Assert.Equal((AppCleanup.Uncertain, (string?)AppSession.OtherTrouble), (host.Started(report)?.Cleanup, host.Started(report)?.Trouble));
            Assert.False(Directory.Exists(report.Root));
            var (port, scenario) = (given!.Origin!.Port, "scenario:" + request.Pinned.Spec.Id);
            // Set aside: itself, the scenario it ran, and the port its driver was given, which that driver may still ask.
            Assert.Equal(new[] { "session:" + report.SessionId, scenario, "port:" + port }.Order(StringComparer.Ordinal), report.Quarantined.Order(StringComparer.Ordinal));
            // What is kept of it stays while its driver may be at work, and a look at what was left behind leaves it alone for as long.
            Assert.Contains(host.Store.Records(), r => r.SessionId == report.SessionId);
            Assert.Equal(AppRecovery.Live, (await Host().RecoverAsync()).Single(r => r.SessionId == report.SessionId).Action);

            // No later go of that scenario is started, though it names nothing it needs to itself.
            var next = await RefusedAsync(host, await RequestAsync());
            Assert.Equal((AppSessionReason.Quarantined, ""), (next.Reason, next.Root));
            // And when a person has released the scenario, none is given that port by number.
            Assert.True(host.Store.Release(scenario));
            var there = await RefusedAsync(host, (await RequestAsync()) with { Port = port });
            Assert.Equal(AppSessionReason.Quarantined, there.Reason);
            Assert.Contains("port:" + port, there.Why);

            // The driver goes on at last: its word is not taken, it is told nothing of the application any more, and it makes its folder again and writes in it.
            release.TrySetResult();
            Assert.Equal("its word was refused; the application's process is its to ask about: False", await wrote.Task.WaitAsync(TimeSpan.FromSeconds(20)));
            // Which the next look finds, under the record that was kept for it, and removes; the session stays set aside for a person to release.
            AppSessionRecovered? found = null;
            for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(20); await Task.Delay(50))
            {
                found = (await Host().RecoverAsync()).SingleOrDefault(r => r.SessionId == report.SessionId);
                if (found?.Action != AppRecovery.Live) break;
            }
            Assert.Equal(AppRecovery.Cleaned, found?.Action);
            Assert.False(Directory.Exists(report.Root));
            Assert.DoesNotContain(host.Store.Records(), r => r.SessionId == report.SessionId);
            Assert.Contains(host.Store.Quarantined(), q => q.Resource == "session:" + report.SessionId);
        }
        finally
        {
            release.TrySetResult();
            try { await wrote.Task.WaitAsync(TimeSpan.FromSeconds(20)); } catch (TimeoutException) { }
            FileSystemFixtures.DeleteTree(report.Root);
        }
    }

    // ---------------------------------------------------------------- 7: the start's turn, and a stop while preparing

    [BookingSampleFact]
    public async Task What_is_started_is_held_against_what_was_built_with_the_start_in_hand()
    {
        // The build is changed as the start has its turn: after everything that was looked at before the turn was waited for, with nothing left to do but make the process.
        var host = new AppSessions(Sessions, HostData)
        {
            BeforeStart = s => File.AppendAllText(Path.Combine(s.Folders!.Copy, "src", "Booking.Service", "bin", "Debug", "net10.0", "Booking.Service.runtimeconfig.json"), "\n"),
        };
        var session = await PrepareAsync(host, await RequestAsync());
        await session.BuildAsync();
        Assert.True(session.Stage == AppSessionStage.Built, session.Collect().Why + session.Collect().BuildOutput);
        await session.StartAsync();
        var started = session.Collect().Launch;
        await session.StopAsync();
        var report = session.Collect();
        Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.TargetChanged, (AppSessionLaunch?)null), (report.Outcome, report.Reason, started));
        NothingLeft(host, report);
    }

    [BookingSampleFact]
    public async Task A_stop_waits_for_a_session_that_is_being_prepared_and_the_session_stays_stopped()
    {
        // By itself, and started from a build made once (whose being put away stops the sessions started from it).
        foreach (var fromOneBuild in new[] { false, true })
        {
            Task<AppSession>? stop = null;
            var (armed, early, inside) = (false, false, false);
            var host = new AppSessions(Sessions, HostData)
            {
                StopTurn = _ => early |= inside,
                // Everything for the session is done and it is about to be prepared: the stop comes now.
                Preparing = session =>
                {
                    if (!armed) return;
                    armed = false;
                    // Asked for here, by this very thread, while the preparing has its turn: the stop runs as far as it can without waiting. One that waits for the
                    // preparing comes back unfinished from where it waits and has its turn only after this has returned; one that doesn't has its turn now, and says so.
                    inside = true;
                    stop = session.StopAsync();
                    early |= stop.IsCompleted;
                    inside = false;
                },
            };
            var scenario = Approved(resources: ["booking-desk-" + Guid.NewGuid().ToString("N")[..8]]);
            var request = await RequestAsync(scenario: scenario);
            var build = fromOneBuild ? await host.BuildOnceAsync(Asked(request)) : null;
            try
            {
                Assert.True(build == null || build.Report.Outcome == AppSessionOutcome.Ok, build?.Report.Why + build?.Report.BuildOutput);
                armed = true;
                var session = await PrepareAsync(host, request with { InvocationId = NewGo(), Build = build });
                Assert.NotNull(stop);
                await stop!.WaitAsync(Within(request.Limits.Cleanup));   // the preparing it waits for is cancelled by it; what is left is the putting away, which has its limit
                Assert.False(early, "The stop had its turn while the session was still being prepared.");
                var report = session.Collect();
                Assert.Equal((AppSessionStage.Stopped, AppSessionOutcome.Interrupted), (session.Stage, report.Outcome));
                NothingLeft(host, report);
                // Nothing more comes of it, and what it held is free for the next.
                await session.BuildAsync();
                await session.StartAsync();
                Assert.Equal((AppSessionStage.Stopped, (AppSessionLaunch?)null), (session.Stage, session.Collect().Launch));
                var next = await PrepareAsync(host, await RequestAsync(scenario: scenario));
                Assert.Equal(AppSessionStage.Prepared, next.Stage);
                await next.StopAsync();
            }
            finally
            {
                if (build != null) await build.DisposeAsync();
            }
        }
    }

    // ---------------------------------------------------------------- 8: listing what was built

    [BookingSampleFact]
    public async Task Listing_what_was_built_stops_when_asked_and_has_its_time()
    {
        var host = Host();
        var session = await PrepareAsync(host, await RequestAsync());
        await session.BuildAsync();
        Assert.True(session.Stage == AppSessionStage.Built, session.Collect().Why + session.Collect().BuildOutput);
        var (copy, entry) = (session.Folders!.Copy, "src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll");

        var watch = Stopwatch.StartNew();
        var whole = AppBuildManifest.Of(copy, entry, out var unread, CancellationToken.None);
        Assert.True(whole != null, unread);
        said.WriteLine($"What one listing costs here: {whole!.Files.Count} files, {whole.Files.Sum(f => f.Bytes):N0} bytes, {watch.ElapsedMilliseconds} ms. A go lists the copy five times (after the build, at the start, when ready, before the driver, after it).");
        Assert.Equal(session.Collect().Observed.Build, whole.Digest);

        // Asked to stop: it stops, and says nothing was listed.
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        Assert.Throws<OperationCanceledException>(() => AppBuildManifest.Of(copy, entry, out _, stopped.Token));
        // Out of its time: nothing is listed, and it says that, which is not that the build changed.
        Assert.Null(AppBuildManifest.Of(copy, entry, out var late, CancellationToken.None, TimeSpan.Zero));
        Assert.Contains("in time", late);
        await session.StopAsync();

        // In a session, by its own clock: a copy that couldn't be listed in time is said as that, and nothing is started on it.
        var slow = new AppSessions(Sessions, HostData) { Clock = (what, really) => what == "list" ? TimeSpan.FromHours(30) : really };
        var report = await RunAsync(slow, await RequestAsync(), Nothing);
        Assert.Equal((AppSessionOutcome.Inconclusive, AppSessionReason.ListTimeout, (AppSessionLaunch?)null), (report.Outcome, report.Reason, report.Launch));
        NothingLeft(slow, report);
    }

    // ---------------------------------------------------------------- 9: after a restart

    [Fact]
    public async Task A_session_whose_LlamaTree_cant_be_told_running_or_gone_is_set_aside_and_nothing_of_it_is_removed()
    {
        var host = Host();
        var (id, name) = ("s-00000000000000d1", "booking-desk-d1");
        var root = host.Store.RootOf(id);
        var kept = Path.Combine(root, "store", "kept.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        File.WriteAllText(kept, "a session's, which may be running");
        var another = OperatingSystem.IsWindows() ? 4 : 1;   // a process that is there and is not this one
        var record = new AppSessionRecord(id, "go-d1", null, root, AppSessionRecorded.Prepared, another, 1, null, null, null, null, null, [name], DateTime.UtcNow);
        host.Store.Write(record);

        async Task<AppSessionRecovered> LookAsync(string? state) =>
            (await new AppSessions(Sessions, HostData) { HostState = state == null ? null : (_, _) => state }.RecoverAsync()).Single(r => r.SessionId == id);

        // Whether the LlamaTree that started it still runs can't be told: it may, so nothing of it is removed, and it is set aside for a person.
        var unknown = await LookAsync("unknown");
        said.WriteLine($"{unknown.Action}: {unknown.Why}");
        Assert.Equal(AppRecovery.Quarantined, unknown.Action);
        Assert.True(File.Exists(kept));
        Assert.Contains(host.Store.Records(), r => r.SessionId == id);
        Assert.Equal(new[] { name, "session:" + id }.Order(StringComparer.Ordinal), host.Store.Quarantined().Select(q => q.Resource).Order(StringComparer.Ordinal));
        // A hosted Windows runner may be allowed to read the System process. Exercise the real
        // process lookup and access-denied handling regardless of the account's privileges.
        var denied = new AppSessions(Sessions, HostData)
        {
            HostState = (_, started) => AppHostState.Of(Environment.ProcessId, started, _ => throw new UnauthorizedAccessException()),
        };
        var result = Assert.Single(await denied.RecoverAsync(), r => r.SessionId == id);
        Assert.Equal(AppRecovery.Quarantined, result.Action);
        Assert.True(File.Exists(kept));

        // Real inspection has to agree with what this account can see. Use a known mismatched
        // start time for a readable process, and keep the real access-denied assertion as well.
        using var self = Process.GetCurrentProcess();
        Assert.Equal(AppHostState.Live, AppHostState.Of(self.Id, self.StartTime.ToUniversalTime().Ticks));
        Assert.Equal(AppHostState.Gone, AppHostState.Of(self.Id, 1));
        // Running: left alone. Gone: put away.
        Assert.Equal(AppRecovery.Live, (await LookAsync("live")).Action);
        Assert.True(File.Exists(kept));
        Assert.Equal(AppRecovery.Cleaned, (await LookAsync("gone")).Action);
        Assert.False(Directory.Exists(root));

        // A separate record tests the live OS query without making the forced gone control conditional.
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        File.WriteAllText(kept, "still in use");
        host.Store.Write(record);
        var expected = AppRecovery.Cleaned;
        try
        {
            using var other = Process.GetProcessById(another);
            if (!other.HasExited) Assert.True(other.StartTime.ToUniversalTime().Ticks > AppProcessIdentity.Slack.Ticks + 1);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { } // no such process in this namespace
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or NotSupportedException or UnauthorizedAccessException)
        {
            expected = AppRecovery.Quarantined;
        }
        var real = await LookAsync(null);
        said.WriteLine($"{real.Action}: {real.Why}");
        Assert.Equal(expected, real.Action);
        if (expected == AppRecovery.Quarantined)
        {
            Assert.True(File.Exists(kept));
            Assert.Equal(AppRecovery.Cleaned, (await LookAsync("gone")).Action);
        }
        Assert.False(Directory.Exists(root));
    }

    // A junction is what a folder that is a link is made as without any special right, and only Windows has it: elsewhere a link to a folder is a symbolic link, which this test does not make.
    [WindowsFact]
    public async Task A_sessions_folder_that_is_a_link_is_removed_as_a_link_and_nothing_behind_it_is_touched()
    {
        var host = Host();
        Directory.CreateDirectory(host.Store.Folder);
        string Victim(string name)
        {
            var file = Path.Combine(temp.Path, name, "sub", "keep.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "somebody's");
            File.SetAttributes(file, FileAttributes.ReadOnly | FileAttributes.Hidden);
            return file;
        }
        static void Junction(string at, string to)
        {
            using var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{at}\" \"{to}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            made.WaitForExit();
            Assert.True(made.ExitCode == 0 && Directory.Exists(at), "The junction for this test couldn't be made.");
        }
        var (first, second) = (Victim("somebody's folder"), Victim("somebody else's folder"));
        var (one, two) = (host.Store.RootOf("s-00000000000000a1"), host.Store.RootOf("s-00000000000000a2"));
        try
        {
            // Removed as what it is: the link goes, and what it led to is as it was, to the marks on its files.
            Junction(one, Path.GetDirectoryName(Path.GetDirectoryName(first))!);
            Assert.True(host.Remove(one, TimeSpan.FromSeconds(2)));
            Assert.False(Directory.Exists(one));
            Assert.True(File.Exists(first));
            Assert.Equal(FileAttributes.ReadOnly | FileAttributes.Hidden, File.GetAttributes(first) & (FileAttributes.ReadOnly | FileAttributes.Hidden));

            // And at a new start a session's folder that is a link is not a folder a session made: nothing is removed through it or of it, and it is set aside.
            Junction(two, Path.GetDirectoryName(Path.GetDirectoryName(second))!);
            host.Store.Write(new AppSessionRecord("s-00000000000000a2", "go-a2", null, two, AppSessionRecorded.Prepared, Environment.ProcessId, 0, null, null, null, null, null, [], DateTime.UtcNow));
            var found = (await Host().RecoverAsync()).Single(r => r.SessionId == "s-00000000000000a2");
            said.WriteLine($"{found.Action}: {found.Why}");
            Assert.Equal(AppRecovery.Quarantined, found.Action);
            Assert.True(File.Exists(second));
            Assert.Equal(FileAttributes.ReadOnly | FileAttributes.Hidden, File.GetAttributes(second) & (FileAttributes.ReadOnly | FileAttributes.Hidden));
        }
        finally
        {
            foreach (var link in new[] { one, two })
                if (Directory.Exists(link) && new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(link);   // the link alone
            foreach (var file in new[] { first, second })
                if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    // ---------------------------------------------------------------- 10: what a command may name

    [Fact]
    public void A_path_that_is_not_whole_an_expansion_and_a_file_of_arguments_are_refused()
    {
        var (root, copy) = (Path.Combine(temp.Path, "root"), Path.Combine(temp.Path, "root", "copy"));
        string Of(string argument) => AppSession.Outside(new AppCommand(Dotnet.Value.Name, [argument], Dotnet.Value.Digest), "It", root, copy)?.Reason ?? "allowed";

        // A path that begins at a drive's top without saying which drive, or on a drive without saying from where: it is whole enough to lead out, and is where the system then makes it.
        string[] rooted = OperatingSystem.IsWindows()
            ? [@"-o:\Users\Public\x", "--output=/Users/Public/x", @"\Users\Public\x", "/Users/Public/x", @"-p:OutDir=C:Users\Public", "-p:A=1;OutDir=C:x", @"-p:OutDir=\\?\C:\Users\Public\x"]
            : ["--output=/Users/Public/x", "/Users/Public/x", "-p:A=1;OutDir=/tmp/x"];
        Assert.All(rooted, a => Assert.True(Of(a) == AppSessionReason.OutputOutsideRoot, $"{a}: {Of(a)}"));
        // Something the builder or the system fills in later, with whatever it then holds: nobody approved what it comes to.
        Assert.All(new[] { @"-p:OutDir=$(USERPROFILE)\x", @"-p:OutDir=%USERPROFILE%\x", "-p:OutDir=$(MSBuildThisFileDirectory)../../x", "%TEMP%", "--output=$(Elsewhere)" }, a => Assert.True(Of(a) == AppSessionReason.Expansion, $"{a}: {Of(a)}"));
        // A file of more arguments, however it is named.
        Assert.All(new[] { "@more.rsp", "-rsp:x.rsp", "-RSP:x.rsp", "--rsp:x.rsp", "/rsp:x.rsp" }, a => Assert.True(Of(a) == AppSessionReason.ResponseFile, $"{a}: {Of(a)}"));
        // What a profile ordinarily says is none of those.
        Assert.All(new[]
        {
            "build", "-nologo", "-v:q", "-m:1", "-nodeReuse:false", "-p:Configuration=Release", "-p:Version=1.0.0", "--urls=http://127.0.0.1:0", "src/Booking.Service", "100%", "--discount=5%",
            Path.Combine(copy, "src", "Booking.Service", "Booking.Service.csproj"), "-o:" + Path.Combine(root, "out"), "--output=" + Path.Combine(root, "store", "x"),
        }, a => Assert.True(Of(a) == "allowed", $"{a}: {Of(a)}"));
    }

    // ---------------------------------------------------------------- 11: one go spoiling the build all goes share

    [BookingSampleFact]
    public async Task A_go_that_writes_in_the_one_build_is_named_and_no_later_go_is_started_from_it()
    {
        var host = Host();
        var first = await RequestAsync();
        await using var build = await host.BuildOnceAsync(Asked(first));
        Assert.True(build.Report.Outcome == AppSessionOutcome.Ok, build.Report.Why + build.Report.BuildOutput);
        var copy = Path.Combine(build.Report.Root, "copy");

        // A go that leaves the build as it was.
        var clean = await RunAsync(host, first with { InvocationId = NewGo(), Build = build }, Nothing);
        Assert.True(clean.Outcome == AppSessionOutcome.Ok, clean.Why);
        Assert.Null(build.Changed);
        // A go during which something is written in the folder every go is started in (here by its driver, as its application could).
        var writer = first with { InvocationId = NewGo(), Build = build };
        var wrote = await RunAsync(host, writer, (_, _) => { File.WriteAllText(Path.Combine(copy, "left-by-a-go.txt"), "x"); return Task.CompletedTask; });
        Say(wrote);
        // It is not that go's finding alone: the one build is spoiled for every go, said with a reason of its own that names the go during which it changed and not the one that left it whole.
        Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.SharedBuildChanged), (wrote.Outcome, wrote.Reason));
        Assert.True(wrote.Go == null && host.Vouched(wrote.Go) == null);
        Assert.Contains(writer.InvocationId, wrote.Why);
        Assert.DoesNotContain(clean.InvocationId, wrote.Why);
        Assert.Contains(writer.InvocationId, build.Changed);
        // No later go is started from it, and it is told the same: build again, don't try this build again.
        var later = await RunAsync(host, first with { InvocationId = NewGo(), Build = build }, Nothing);
        Say(later);
        Assert.Equal((AppSessionOutcome.Unavailable, AppSessionReason.SharedBuildChanged, (AppSessionLaunch?)null), (later.Outcome, later.Reason, later.Launch));
        Assert.Contains(writer.InvocationId, later.Why);
        NothingLeft(host, later);
    }

    [BookingSampleFact]
    public async Task A_sessions_git_is_given_what_its_host_was_made_with()
    {
        // The folder with no hooks in it is made where the host's options say, by the first git command a session starts; and a session of a host
        // made with nothing said uses the app's own, as before, which this test doesn't look for.
        Assert.False(Directory.Exists(GitNothing));
        var host = Host();
        Assert.Same(PullRequestHeadsOptions.Default, new AppSessions(Sessions, HostData).Git);
        Assert.Equal(GitNothing, host.Git.SafeRoot);
        var session = await PrepareAsync(host, await RequestAsync());
        Assert.Equal(AppSessionStage.Prepared, session.Stage);
        await session.StopAsync();
        Assert.True(Directory.Exists(GitNothing), "The session's git commands were not given the host's options: the folder with no hooks in it was not made where they say.");
        NothingLeft(host, session.Collect());
    }

    [BookingSampleFact]
    public async Task A_reserved_go_is_started_only_under_the_lease_its_caller_holds()
    {
        var journal = new EngineeringJournal(Path.Combine(temp.Path, "data"), "sessions-test");
        var host = Host(journal);
        var request = await CandidateAsync("reservation-1");
        Assert.True(journal.ReserveInvocation(Reserved(request, "reservation-1")).Ok);
        string? Kept() => journal.Read().State.Invocation("reservation-1")?.State;

        // With no lease said, nothing is prepared: the journal would give no leave, so nothing is copied or built for a go that could not be started.
        var none = await RefusedAsync(host, request with { Under = null });
        Assert.Equal((AppSessionReason.NotReserved, InvocationState.Reserved), (none.Reason, Kept()));
        Assert.Null(none.Build);
        var watchOnly = await RefusedAsync(host, request with { Under = new JournalWrite(Watch: "a-watch") });
        Assert.Equal((AppSessionReason.NotReserved, InvocationState.Reserved), (watchOnly.Reason, Kept()));
        Assert.Null(watchOnly.Build);

        // A lease the journal doesn't know as the caller's (another holder's name, or a number it had before): the session takes nobody's word for
        // it and asks the journal, which refuses, and the go stays reserved and unstarted.
        var held = request.Under!.Under!;
        foreach (var notTheirs in new[] { held with { Holder = "someone-else" }, held with { Epoch = held.Epoch + 7 } })
        {
            var refused = await RefusedAsync(host, request with { Under = new JournalWrite(Under: notTheirs) });
            Assert.Equal((AppSessionReason.NotReserved, InvocationState.Reserved), (refused.Reason, Kept()));
            Assert.Contains(JournalCode.LeaseLost, refused.Why);
        }

        // A lease by another name than the run's own ("run." and the run's id) is leave for none of the run's goes, whoever holds it: one nobody took, the
        // lease of another run, which the caller really holds, and the run's id alone. The session says so itself, before anything is copied or built.
        var anothers = journal.Acquire(JournalLeases.Run("run-2"), "a-test-host", TimeSpan.FromSeconds(60), LeaseSecret).Lease!;
        foreach (var misnamed in new[] { new JournalLease("a-lease-nobody-took", held.Holder, held.Epoch), anothers, held with { Name = "run-1" }, held with { Name = "RUN.run-1" } })
        {
            var refused = await RefusedAsync(host, request with { Under = new JournalWrite(Under: misnamed) });
            Assert.Equal((AppSessionReason.NotReserved, InvocationState.Reserved), (refused.Reason, Kept()));
            Assert.Contains("\"run.run-1\"", refused.Why);
            Assert.Contains($"\"{misnamed.Name}\"", refused.Why);
            Assert.DoesNotContain(JournalCode.LeaseLost, refused.Why);
            Assert.Null(refused.Build);
        }

        // Under the lease its caller holds, it is started, and the journal has it as started.
        var report = await RunAsync(host, request, (_, _) => Task.CompletedTask);
        Assert.NotNull(report.Launch);
        Assert.Equal(InvocationState.Started, Kept());
    }
}
