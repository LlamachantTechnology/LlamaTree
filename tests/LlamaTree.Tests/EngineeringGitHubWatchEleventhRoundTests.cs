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

    // ---- 1: runs ----

    [Fact]
    public async Task With_more_runs_than_are_read_the_newest_by_number_is_read_and_every_run_listed_is_given_newest_first()
    {
        // 600 runs on the head, listed the oldest first (how a host lists them is not gone by): 8402 … 9001.
        scene.Route($"{R}/actions/runs?head_sha={HeadA}&per_page=100", () => new JsonObject
        {
            ["total_count"] = 600, ["workflow_runs"] = new JsonArray([.. Enumerable.Range(8402, 600).Select(i => (JsonNode)Run(i, 1, HeadA, "completed", "failure"))]),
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
        Assert.Equal("thread,comment | run", $"{string.Join(",", second.Handed!.Kept)} | {string.Join(",", second.Handed.NotReplaced)}");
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
        // Whoever holds the lease can write the counter: set back to nothing here.
        Journals.Ok(journal.Cursor(name, journal.Read().State.Cursor(name)!.Sequence + 1, "v2 0 0 - -", new JournalWrite(Under: owner!.Lease, Watch: Link.Fingerprint), count: true));

        await watch.RefreshAsync(manual: true);

        Assert.Equal(scene.GitHub.Seen.Count, watch.Requests);
        Assert.True(watch.Requests > asked);
        Assert.StartsWith($"v2 {scene.GitHub.Seen.Count} ", Journal().Read().State.Cursor(name)!.Value);
    }

    // ---- 5: the pull request's own id ----

    [Fact]
    public async Task The_pull_requests_own_id_is_among_what_a_whole_reading_has_to_give_and_is_given_once_the_journal_has_a_place_for_it()
    {
        var watch = Watch();
        watch.Start();

        var read = await watch.RefreshAsync();

        Assert.Equal(Link.NodeId, read.Observation!.Subjects!.PullRequest);
        // The journal has no set for it yet: said, and nothing made up to put it in.
        Assert.Equal([PrSubjectKind.PullRequest], read.Handed!.NoPlace);
        Assert.Null(PullRequestWatch.JournalKind(PrSubjectKind.PullRequest));
        Assert.Equal((WatchSubjectKind.Comment, WatchSubjectKind.Comment), (PullRequestWatch.JournalKind(PrSubjectKind.ReviewComment), PullRequestWatch.JournalKind(PrSubjectKind.ConversationComment)));
        Assert.False(Given(WatchSubjectKind.Thread)!.Has(Link.NodeId!));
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
    [InlineData(1, null)]
    [InlineData(2, null)]
    [InlineData(99, JournalCode.StaleRevision)]
    public async Task A_pause_that_finds_the_journal_moved_on_is_written_again_so_that_one_click_pauses(int moves, string? notKept)
    {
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
        Assert.Equal(Math.Min(moves, new PullRequestWatchOptions().PauseTries), files.Moved);
        Assert.Equal(notKept == null ? WatchState.Paused : WatchState.Watching, Kept()!.State);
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
