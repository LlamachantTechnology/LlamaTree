using System.Globalization;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// What the review of the watch on the journal's seventh round found: which runs and threads the journal is given when
/// there are more than it takes, and that what was left out reaches the person; that a reading is not shown once the
/// person paused, unlinked or forgot the watch during it; that nothing of an unlinked pull request is written again and
/// a count never goes down; and that one click pauses.
/// </summary>
public sealed partial class EngineeringGitHubWatchTests
{
    /// <summary>Files that let something else change the journal just before a change is made: once, or every time.</summary>
    private sealed class MovingFiles : JournalFiles
    {
        public Action? Before;
        public int Left, Moved;

        public override IDisposable? Lock(string path)
        {
            if (Left > 0 && Before is { } move)
            {
                Left--;
                Moved++;
                Before = null;   // what moves the journal takes the lock too
                try { move(); }
                finally { Before = move; }
            }
            return base.Lock(path);
        }
    }

    /// <summary>A list in pages of a hundred, each naming the next as GitHub does.</summary>
    private void Paged(string first, int pages, Func<int, JsonNode> page)
    {
        for (var n = 1; n <= pages; n++)
        {
            var number = n;
            (string, string)[] next = n < pages ? [("Link", $"<https://api.github.com{first}&page={n + 1}>; rel=\"next\"")] : [];
            scene.Route(n == 1 ? first : $"{first}&page={n}", () => page(number), next);
        }
    }

    // ---- 1: runs ----

    [Fact]
    public async Task With_more_runs_than_are_read_the_newest_by_number_is_read_and_every_run_listed_is_given_newest_first()
    {
        // 600 runs on the head, listed the oldest first (how a host lists them is not gone by): 8402 … 9001.
        Paged($"{R}/actions/runs?head_sha={HeadA}&per_page=100", 6, n => new JsonObject
        {
            ["total_count"] = 600, ["workflow_runs"] = new JsonArray([.. Enumerable.Range(8402 + (n - 1) * 100, 100).Select(i => (JsonNode)Run(i, 1, HeadA, "completed", "failure"))]),
        });
        var watch = Watch(reading: new GitHubReadOptions { MaxRuns = 1 });
        watch.Start();

        var read = await watch.RefreshAsync();

        Watching(read);
        var actions = read.Snapshot!.Sources.Single(s => s.Source == PrSource.Actions);
        Assert.Equal((PrSourceState.Truncated, "runLimit"), (actions.State, actions.Reason));
        // The one run that was looked into is the newest, wherever the list had it.
        Assert.Equal("9001", read.Observation!.Runs.Single().RunId);
        Assert.DoesNotContain(scene.GitHub.Paths, p => p.Contains("/actions/runs/8402"));
        // The set is replaced all the same (the list of runs was read whole), with the newest the journal takes; what was left out is said.
        Assert.Contains(WatchSubjectKind.Run, read.Handed!.Kept);
        Assert.Equal(new PrSubjectsLeftOut(WatchSubjectKind.Run, 100), read.Handed.LeftOut.Single());
        var given = Given(WatchSubjectKind.Run)!;
        Assert.Equal((WatchSubjects.Max, true, true, false, false), (given.Marks.Count, given.Has("9001"), given.Has("8502"), given.Has("8501"), given.Has("8402")));
        Assert.Contains("100", read.Handed.Why);

        // The same of what one reading itself keeps: the newest by number, whichever end of the list they were at.
        foreach (var listed in new[] { Enumerable.Range(1, GitHubSubjects.Max + 5), Enumerable.Range(1, GitHubSubjects.Max + 5).Reverse() })
        {
            var many = GitHubSubjects.Of([], [], [], [], listed.Select(i => i.ToString(CultureInfo.InvariantCulture)), []);
            Assert.Equal(((GitHubSubjects.Max + 5).ToString(CultureInfo.InvariantCulture), "6", GitHubSubjects.Max), (many.Runs[0], many.Runs[^1], many.Runs.Count));
            Assert.Equal(["runs"], many.Capped);
        }
    }

    [Fact]
    public async Task A_list_of_runs_that_was_not_read_whole_leaves_the_runs_as_the_journal_had_them()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        scene.Fail($"{R}/actions/runs?head_sha={HeadA}&per_page=100", System.Net.HttpStatusCode.InternalServerError);

        var second = await watch.RefreshAsync(manual: true);

        Assert.Equal(2, second.Sequence);
        Assert.Equal("thread,reviewComment,conversationComment,pullRequest | run", $"{string.Join(",", second.Handed!.Kept)} | {string.Join(",", second.Handed.NotReplaced)}");
        Assert.True(Given(WatchSubjectKind.Run)!.Has("9001"));
        Assert.Contains("run", second.Handed.Why);
    }

    // ---- 2: threads ----

    [Fact]
    public async Task Of_more_threads_than_the_journal_takes_the_unresolved_are_kept_first_and_what_was_left_out_reaches_the_status()
    {
        // 600 threads, the oldest the only one not resolved.
        scene.Graph(() => Threads(null, 600, [.. Enumerable.Range(1, 600).Select(i => Thread("PRRT_" + i.ToString(CultureInfo.InvariantCulture), resolved: i != 1, false, 100_000 + i))]));
        var watch = Watch();
        watch.Start();

        var read = await watch.RefreshAsync();

        Watching(read);
        Assert.Equal(PrSourceState.Complete, read.Snapshot!.Sources.Single(s => s.Source == PrSource.Threads).State);
        var given = Given(WatchSubjectKind.Thread)!;
        Assert.Equal((WatchSubjects.Max, true, true, true, false, false), (given.Marks.Count, given.Has("PRRT_1"), given.Has("PRRT_600"), given.Has("PRRT_102"), given.Has("PRRT_101"), given.Has("PRRT_2")));
        // The status is the one place that says it, in words too.
        Assert.Same(watch.Handed, watch.Status.Handed);
        Assert.Equal(new PrSubjectsLeftOut(WatchSubjectKind.Thread, 100), read.Handed!.LeftOut.Single());
        Assert.Contains("at least 100", read.Handed.Why);
        Assert.Contains("unresolved", read.Handed.Why);
        Assert.Null(new PrWatchSubjects(["thread"], [], [], null).Why);
    }

    // ---- 3: a reading that ends after the person acted ----

    [Theory]
    [InlineData("pause")]
    [InlineData("unlink")]
    [InlineData("forget")]
    public async Task A_reading_is_not_shown_once_the_person_paused_unlinked_or_forgot_the_watch_during_its_last_request(string act)
    {
        var reader = Watch();
        reader.Start();
        var other = Watch(window: "window-2");
        other.Start();
        var asked = 0;
        scene.Before = path =>
        {
            // The fourth time the pull request is asked for is the last request of a reading: the check of the link after it.
            if (path != $"{R}/pulls/7" || ++asked != 4) return;
            Assert.Null((act == "pause" ? PauseBy(other) : UnlinkBy(other, forget: act == "forget")).NotKept);
        };

        var ended = await reader.RefreshAsync(manual: true).WaitAsync(Soon);

        Assert.Equal(4, asked);
        Ended(ended, act == "pause" ? PrWatchState.Paused : PrWatchState.Stopped, act == "pause" ? PrWatchReason.ByPerson : act == "unlink" ? PrWatchReason.Unlinked : PrWatchReason.Forgotten);
        Assert.Equal((null, null, 0L, null), (ended.Snapshot, ended.Observation, ended.Sequence, ended.Handed));
        Assert.NotEqual(PrFreshness.Current, ended.Freshness);
        var state = Journal().Read().State;
        Assert.Empty(state.Subjects);
        // Unlinked or forgotten, nothing of it is named in the journal, also once the window that read is closed.
        reader.Shutdown();
        var cursors = Journal().Read().State.Cursors;
        if (act == "pause") Assert.StartsWith($"v2 {scene.GitHub.Seen.Count} ", Assert.Single(cursors, c => c.Name.StartsWith("github.watch.")).Value);
        else Assert.Empty(cursors);
    }

    // ---- 4: after an unlink, and a count that was set back ----

    [Theory]
    [InlineData("shutdown")]
    [InlineData("pause")]
    [InlineData("refresh")]
    public async Task After_an_unlink_in_another_window_this_one_writes_no_cursor_again_whatever_it_does_next(string then)
    {
        var reader = Watch(out var owner);
        reader.Start();
        await reader.RefreshAsync();
        var other = Watch(window: "window-2");
        other.Start();
        var done = false;
        scene.Before = path =>
        {
            if (done || !path.Contains("/statuses")) return;
            done = true;
            // Unlinked there while this window is in the middle of a reading; and this window is closed, or acts, before the reading has ended.
            UnlinkBy(other);
            if (then == "shutdown") reader.Shutdown();
            if (then == "pause") PauseBy(reader);
        };

        await reader.RefreshAsync(manual: true).WaitAsync(Soon);
        scene.Before = null;
        if (then == "refresh") await reader.RefreshAsync(manual: true).WaitAsync(Soon);
        reader.Shutdown();

        Assert.True(done);
        Assert.Empty(Journal().Read().State.Cursors);
        Assert.Equal(WatchState.Stopped, Kept()!.State);
        // What this window asked stays counted in it: the count the journal no longer has takes nothing off.
        Assert.Equal(scene.GitHub.Seen.Count, reader.Requests);
        Assert.NotNull(owner!.Lease);
    }

    [Fact]
    public async Task A_count_the_journal_has_lower_than_this_window_knows_does_not_lower_it()
    {
        var watch = Watch(out var owner);
        watch.Start();
        await watch.RefreshAsync();
        var asked = watch.Requests;
        var journal = Journal();
        var name = "github.watch." + Link.Fingerprint.Replace(':', '.');
        Assert.Equal(EngineeringJournal.CounterName(Link.Fingerprint), name);
        // The journal lets no holder of the lease set it back (since its eighth round); the person can write any cursor: set back to nothing here.
        Assert.Equal(JournalCode.Late, journal.Cursor(name, journal.Read().State.Cursor(name)!.Sequence + 1, "v2 0 0 - -", new JournalWrite(Under: owner!.Lease, Watch: Link.Fingerprint), count: true).Code);
        Journals.Ok(journal.Cursor(name, journal.Read().State.Cursor(name)!.Sequence + 1, "v2 0 0 - -", Journals.AsPerson(JournalActs.Cursor, name, clock)));

        await watch.RefreshAsync(manual: true);

        Assert.Equal(scene.GitHub.Seen.Count, watch.Requests);
        Assert.True(watch.Requests > asked);
        Assert.StartsWith($"v2 {scene.GitHub.Seen.Count} ", Journal().Read().State.Cursor(name)!.Value);
    }

    // ---- 5: the pull request's own id ----

    [Fact]
    public async Task The_pull_requests_own_id_is_given_to_the_journal_by_a_whole_reading_in_a_set_of_its_own()
    {
        var watch = Watch();
        watch.Start();

        var read = await watch.RefreshAsync();

        Assert.Equal(Link.NodeId, read.Observation!.Subjects!.PullRequest);
        Assert.Empty(read.Handed!.NoPlace);
        Assert.Contains(WatchSubjectKind.PullRequest, read.Handed.Kept);
        Assert.Equal((WatchSubjectKind.PullRequest, WatchSubjectKind.ReviewComment, WatchSubjectKind.ConversationComment),
            (PullRequestWatch.JournalKind(PrSubjectKind.PullRequest), PullRequestWatch.JournalKind(PrSubjectKind.ReviewComment), PullRequestWatch.JournalKind(PrSubjectKind.ConversationComment)));
        Assert.True(Given(WatchSubjectKind.PullRequest)!.Has(Link.NodeId!));
        Assert.False(Given(WatchSubjectKind.Thread)!.Has(Link.NodeId!));
        // Every kind the journal takes is one the watch gives, and the watch gives no other.
        Assert.Equal(WatchSubjectKind.All.Order(), new[] { PrSubjectKind.Thread, PrSubjectKind.ReviewComment, PrSubjectKind.ConversationComment, PrSubjectKind.Run, PrSubjectKind.PullRequest }.Select(PullRequestWatch.JournalKind).Order());

        // A reading in which the pull request itself was not read whole leaves the id as the journal had it.
        scene.Fail($"{R}/pulls/7/commits?per_page=100", System.Net.HttpStatusCode.InternalServerError);
        var second = await watch.RefreshAsync(manual: true);
        if (second.Sequence == 2 && second.Observation!.Subjects!.PullRequest == null) Assert.Contains(WatchSubjectKind.PullRequest, second.Handed!.NotReplaced);
        Assert.True(Given(WatchSubjectKind.PullRequest)!.Has(Link.NodeId!));
    }

    [Fact]
    public async Task A_pull_request_that_answers_with_another_id_than_the_link_has_is_a_problem_shown_to_the_person_and_its_id_is_not_taken()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        // The number now answers with another pull request's id.
        scene.Route($"{R}/pulls/7", () => { var pull = scene.PullNow(); pull["node_id"] = "PR_kwDOAnother"; return pull; });

        var paused = await watch.RefreshAsync(manual: true).WaitAsync(Soon);

        Ended(paused, PrWatchState.Paused, PrWatchReason.IdentityChanged);
        Assert.NotNull(paused.Why);
        Assert.Equal(1, paused.Sequence);
        // The link the journal has is as it was, and nothing was given under the other id.
        Assert.Equal("PR_kwDO7", Kept()!.Link.NodeId);
        Assert.Equal("PR_kwDO7", watch.Link.NodeId);
        Assert.DoesNotContain(Journal().Read().State.Subjects, s => s.Has("PR_kwDOAnother"));
    }

    // ---- 6: words, a pause before the start, and a journal that went ----

    [Fact]
    public void A_pause_by_the_person_before_the_host_started_the_watch_is_kept()
    {
        var watch = Watch();

        var paused = PauseBy(watch);

        Ended(paused, PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Null(paused.NotKept);
        Assert.Equal((WatchState.Paused, ReferenceActor.Person), (Kept()!.State, Kept()!.By));
        // The host's start finds it paused, here and in any window, and reads nothing.
        Ended(watch.Start(), PrWatchState.Paused, PrWatchReason.ByPerson);
        Ended(Watch(window: "window-2").Start(), PrWatchState.Paused, PrWatchReason.ByPerson);
        Watching(ResumeBy(watch));
    }

    [Theory]
    [InlineData("damaged")]
    [InlineData("sealed")]
    [InlineData("gone")]
    public async Task Once_the_journal_cant_be_gone_by_nothing_more_is_asked_of_GitHub_though_no_renewal_is_due(string how)
    {
        var watch = Watch(new PullRequestWatchOptions { RenewEvery = TimeSpan.FromMinutes(5) });
        watch.Start();
        await watch.RefreshAsync();
        var journal = Journal();
        var at = -1;
        scene.Before = path =>
        {
            if (at >= 0 || !path.Contains("/reviews")) return;
            at = scene.GitHub.Seen.Count;
            switch (how)
            {
                case "damaged": File.WriteAllText(journal.Path, "{"); File.WriteAllText(journal.Path + ".bak", "{"); break;
                case "sealed": File.WriteAllText(journal.Path, journal.Read().State.ToText(new byte[32])); File.Delete(journal.Path + ".bak"); break;
                case "gone": File.Delete(journal.Path); File.Delete(journal.Path + ".bak"); break;
            }
        };

        var ended = await watch.RefreshAsync(manual: true).WaitAsync(Soon);

        Assert.True(at > 0);
        Assert.Equal(at, scene.GitHub.Seen.Count);
        Assert.Equal(1, ended.Sequence);
        Assert.NotEqual(PrFreshness.Current, ended.Freshness);
    }

    [Fact]
    public void A_sealed_journal_fences_the_page_store_like_any_that_cant_be_gone_by()
    {
        var journal = Journal();
        Journals.Ok(Journals.Set(journal, Link, WatchState.Watching, PrPolicy.Observe, clock: clock));
        var owner = new PullRequestWatchOwner(journal, "window-1");
        Assert.Null(owner.Take());
        var store = new JournalPageStore(journal, new EngineeringTempStore(data.Path, clock), owner);
        Assert.Null(store.Save(Link.Fingerprint, 1, []));

        File.WriteAllText(journal.Path, journal.Read().State.ToText(new byte[32]));
        File.Delete(journal.Path + ".bak");

        Assert.Equal(JournalCode.Sealed, journal.Read().Problem);
        Assert.Equal(IGitHubPageStore.Fenced, store.Save(Link.Fingerprint, 2, []));
    }

    // ---- 7: one click pauses ----

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(99)]
    public async Task A_pause_holds_at_one_click_however_often_the_journal_moves_on_between_its_reading_and_its_writing(int moves)
    {
        // Since its eighth round the journal takes a pause at any revision; before, the watch read and wrote again (it still would, PauseTries times, were it told "stale_revision").
        string? notKept = null;
        files = new MovingFiles();
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        var by = Did(watch, PrActs.Pause);
        var other = Journals.Open(data, clock);
        var n = 0;
        // Between the reading of the journal and the writing of the pause something else changes it: as a reading under way does.
        (files.Before, files.Left) = (() => Journals.Ok(other.Cursor("another.thing", ++n, "x", Journals.AsPerson(JournalActs.Cursor, "another.thing", clock))), moves);

        var paused = watch.Pause(by);

        Ended(paused, PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Equal(notKept, paused.NotKept);
        Assert.Equal(1, files.Moved);
        Assert.Equal(notKept == null ? WatchState.Paused : WatchState.Watching, Kept()!.State);
    }

    // ---- the journal's eighth round ----

    [Fact]
    public async Task A_reading_the_person_paused_before_any_count_was_kept_is_counted_all_the_same()
    {
        var reader = Watch();
        reader.Start();
        var other = Watch(window: "window-2");
        other.Start();
        var done = false;
        scene.Before = path =>
        {
            if (done || !path.Contains("/reviews")) return;
            done = true;
            // The journal takes a count through a pause only where one is kept already: so one is, from before the first request.
            Assert.Equal(0, EngineeringJournal.CountOf(Journal().Read().State.Cursor(EngineeringJournal.CounterName(Link.Fingerprint))!.Value));
            PauseBy(other);
        };

        Ended(await reader.RefreshAsync(manual: true).WaitAsync(Soon), PrWatchState.Paused, PrWatchReason.ByPerson);
        reader.Shutdown();

        Assert.True(done);
        Assert.Equal(scene.GitHub.Seen.Count, EngineeringJournal.CountOf(Journal().Read().State.Cursor(EngineeringJournal.CounterName(Link.Fingerprint))!.Value));
    }

    [Fact]
    public async Task A_count_the_journal_answers_late_for_is_read_again_and_written_with_what_the_other_wrote_beside_this_windows_own()
    {
        files = new MovingFiles();
        var watch = Watch(out var owner);
        watch.Start();
        await watch.RefreshAsync();
        var name = EngineeringJournal.CounterName(Link.Fingerprint);
        var before = scene.GitHub.Seen.Count;
        var other = Journals.Open(data, clock);
        var raised = false;
        // Just before each change of this window's, once the reading has asked something: whoever else may write the count writes a
        // higher one (1000 more asked elsewhere), once. The watch's own write of its count then comes with fewer, and is answered "late".
        (files.Before, files.Left) = (() =>
        {
            if (raised || scene.GitHub.Seen.Count == before) return;
            var kept = other.Read().State.Cursor(name)!;
            if (EngineeringJournal.CountOf(kept.Value) != before) return;
            raised = true;
            Journals.Ok(other.Cursor(name, kept.Sequence + 1, $"v2 {before + 1000} 0 - -", new JournalWrite(Under: owner!.Lease, Watch: Link.Fingerprint), count: true));
        }, int.MaxValue);

        await watch.RefreshAsync(manual: true);
        watch.Shutdown();

        Assert.True(raised);
        Assert.Equal(scene.GitHub.Seen.Count + 1000, EngineeringJournal.CountOf(Journal().Read().State.Cursor(name)!.Value));
        Assert.Equal(scene.GitHub.Seen.Count + 1000, watch.Requests);
    }

    [Fact]
    public async Task What_the_journal_refuses_the_person_for_its_time_being_ahead_is_said_in_words_and_what_the_person_then_does_carries_the_revision_seen()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        var journal = Journal();
        // The computer's clock is far ahead for a while, and the person pauses the watch then; later the clock is right again.
        var now = clock.Wall;
        clock.Set(now.AddDays(400));
        Ended(PauseBy(watch), PrWatchState.Paused, PrWatchReason.ByPerson);
        clock.Set(now.AddHours(1));

        // Setting it going gives leave, and is refused: said in words that name no call, with what the person does.
        var refused = ResumeBy(watch);
        Ended(refused, PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Equal(JournalCode.TimeAhead, refused.NotKept);
        Assert.Contains("ahead of this computer's clock", refused.NotKeptWhy);
        Assert.Contains("sets the journal's time back", refused.NotKeptWhy);
        Assert.DoesNotContain("SetPersonTime", refused.NotKeptWhy);
        // A pause is kept all the same.
        Assert.Null(PauseBy(watch).NotKept);
        Assert.Null((refused with { NotKept = null }).NotKeptWhy);
        foreach (var code in new[] { JournalCode.ProjectsLost, JournalCode.StaleRevision, JournalCode.PersonActSpent, JournalCode.Full })
            Assert.False(string.IsNullOrWhiteSpace((refused with { NotKept = code }).NotKeptWhy));
        Assert.Contains("which of them this checkout goes on with", (refused with { NotKept = JournalCode.ProjectsLost }).NotKeptWhy);

        // The person sets the journal's time back. What they do after that says which revision the window had read: the watch gives it with the rest.
        Journals.Ok(journal.SetPersonTime(Journals.Acting(JournalActs.PersonTime, JournalActs.TimeAt(journal.Read().State.Revision), clock)));
        var ask = watch.Asks(PrActs.Resume);
        Assert.Equal(Journal().Read().State.Revision, ask.Seen);
        // Without it the journal takes nothing that gives leave; with it, it does.
        Assert.NotNull(watch.Resume(PrPersonAct.ByThePerson(Journals.Acting(ask.Act, ask.Subject, clock), ask)).NotKept);
        Watching(ResumeBy(watch));
    }

    // ---- 8: pages that are gone ----

    [Fact]
    public void Pages_that_are_gone_are_looked_for_in_the_whole_store_once_and_not_at_every_load()
    {
        var journal = Journal();
        Journals.Ok(Journals.Set(journal, Link, WatchState.Watching, PrPolicy.Observe, clock: clock));
        var owner = new PullRequestWatchOwner(journal, "window-1");
        Assert.Null(owner.Take());
        var temp = new EngineeringTempStore(data.Path, clock);
        var page = new GitHubKeptPage("github.com", "up/repo", "pull", "anonymous", 1, "https://api.github.com/x", "\"e\"", "sha256:" + new string('a', 64), "{}");
        Assert.Null(new JournalPageStore(journal, temp, owner).Save(Link.Fingerprint, 1, [page]));
        foreach (var file in Directory.GetFiles(temp.Folder, "*.entry")) File.Delete(file);
        var store = new JournalPageStore(journal, temp, owner);

        // Looked for through the whole store, and not there: the number of the reading is said, and no pages.
        Assert.Equal((1L, 0), (store.Load(Link.Fingerprint).Sequence, store.Load(Link.Fingerprint).Pages.Count));

        // That this store does not go through the whole store again is seen by what it costs: the very same pages, put meanwhile by
        // another window's store, are not found by this one (they are read from GitHub once more), while a store that has not looked finds them.
        Assert.Null(new JournalPageStore(journal, temp, owner).Save(Link.Fingerprint, 2, [page]));
        Assert.Equal((2L, 0), (store.Load(Link.Fingerprint).Sequence, store.Load(Link.Fingerprint).Pages.Count));
        Assert.Single(new JournalPageStore(journal, temp, owner).Load(Link.Fingerprint).Pages);
        // Once this store puts pages itself, it finds what is there again.
        Assert.Null(store.Save(Link.Fingerprint, 3, [page]));
        Assert.Single(store.Load(Link.Fingerprint).Pages);
    }
}
