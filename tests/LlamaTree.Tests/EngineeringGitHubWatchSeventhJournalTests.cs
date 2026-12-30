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
/// The watch on the journal's seventh round: the ids of a whole reading are given to the journal kind by kind; the count of
/// what was asked is kept through a pause; a pause of a watch never kept is kept; a watch first kept in a journal that began
/// from nothing is held for one click of the person's; and a lease held under another secret is said for what it is.
/// </summary>
public sealed partial class EngineeringGitHubWatchTests
{
    private WatchSubjects? Given(string kind) => Opening().Read().State.SubjectsOf(Link.Fingerprint, kind);

    private static string Said(PrWatchSubjects? handed) => handed == null ? "nothing" : $"{string.Join(",", handed.Kept)} | {string.Join(",", handed.NotReplaced)} | {handed.Refused}";

    [Fact]
    public async Task The_ids_of_a_reading_that_is_shown_are_given_to_the_journal_kind_by_kind_and_by_the_window_that_reads_alone()
    {
        var watch = Watch();
        watch.Start();
        var waiting = Watch(window: "window-2");
        Watching(waiting.Start(), PrWatchReason.NotOwner);
        Assert.Null(watch.Handed);

        Watching(await watch.RefreshAsync());

        Assert.Equal("thread,reviewComment,conversationComment,run,pullRequest |  | ", Said(watch.Handed));
        Assert.Empty(watch.Handed!.NoPlace);
        Assert.Empty(watch.Handed!.LeftOut);
        Assert.Null(watch.Handed.Why);
        Assert.True(Given(WatchSubjectKind.Thread)!.Has("PRRT_1"));
        // The two kinds of comment have ids of two kinds on the host, and a set each: neither's id is in the other's.
        var (review, conversation) = (Given(WatchSubjectKind.ReviewComment)!, Given(WatchSubjectKind.ConversationComment)!);
        Assert.Equal((true, true, false, 2), (review.Has("301"), review.Has("302"), review.Has("401"), review.Marks.Count));
        Assert.Equal((true, false, 1), (conversation.Has("401"), conversation.Has("301"), conversation.Marks.Count));
        // A review's own id is none a reply names.
        Assert.False(review.Has("801") || conversation.Has("801"));
        Assert.True(Given(WatchSubjectKind.Run)!.Has("9001"));
        // The pull request's own id, which a reply in its conversation is to.
        Assert.Equal((true, 1), (Given(WatchSubjectKind.PullRequest)!.Has(Link.NodeId!), Given(WatchSubjectKind.PullRequest)!.Marks.Count));
        Assert.Equal(5, Opening().Read().State.Subjects.Count);
        Assert.Null(Given(WatchSubjectKind.Comment));

        // The window without the lease reads nothing and gives nothing.
        await waiting.RefreshAsync(manual: true).WaitAsync(Soon);
        Assert.Null(waiting.Handed);

        // A reading that is not shown gives nothing: here the pull request moved while it was read, and a new comment of that reading is not in the set.
        scene.Route($"{R}/issues/7/comments?per_page=100", () => new JsonArray(Comment(401, 2003, "x"), Comment(402, 2003, "y")));
        scene.Before = path => { if (path.Contains("/reviews")) scene.Head = scene.Head == HeadA ? HeadB : HeadA; };
        var moved = await watch.RefreshAsync(manual: true).WaitAsync(Soon);
        scene.Before = null;
        Assert.Equal(1, moved.Sequence);
        Assert.Equal((false, 1), (Given(WatchSubjectKind.ConversationComment)!.Has("402"), Given(WatchSubjectKind.ConversationComment)!.Marks.Count));
    }

    [Theory]
    [InlineData("conversationComment")]
    [InlineData("thread")]
    [InlineData("run")]
    public async Task A_kind_whose_source_was_not_read_whole_keeps_the_set_the_journal_had(string kind)
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        // The second reading has less of that kind than the first, and did not read it whole.
        switch (kind)
        {
            case "conversationComment":
                scene.Fail($"{R}/issues/7/comments?per_page=100", System.Net.HttpStatusCode.InternalServerError);
                break;
            case "thread":
                // GitHub counts more threads than it gave.
                scene.Graph(() => Threads(null, 2, Thread("PRRT_2", false, false, 302)));
                break;
            case "run":
                scene.Route($"{R}/actions/runs?head_sha={HeadA}&per_page=100", () => new JsonObject { ["total_count"] = 9, ["workflow_runs"] = new JsonArray() }, ("Link", $"<https://api.github.com{R}/actions/runs?head_sha={HeadA}&per_page=100&page=2>; rel=\"next\""));
                scene.Fail($"{R}/actions/runs?head_sha={HeadA}&per_page=100&page=2", System.Net.HttpStatusCode.InternalServerError);
                break;
        }

        var second = await watch.RefreshAsync(manual: true);

        Assert.Equal(2, second.Sequence);
        Assert.Equal([kind], second.Handed!.NotReplaced);
        Assert.Equal(5, second.Handed.Kept.Count + second.Handed.NotReplaced.Count);
        Assert.Contains(kind, second.Handed.Why);
        // What the whole reading before had is still there: a list cut short does not take leave away.
        var given = Given(kind)!;
        Assert.True(kind switch { "conversationComment" => given.Has("401") && given.Marks.Count == 1, "thread" => given.Has("PRRT_1") && !given.Has("PRRT_2"), _ => given.Has("9001") });
    }

    [Fact]
    public async Task Of_more_comments_than_the_journal_takes_the_newest_of_each_list_are_given_and_the_status_says_how_many_were_left_out()
    {
        Paged($"{R}/issues/7/comments?per_page=100", 6, n => new JsonArray([.. Enumerable.Range(5001 + (n - 1) * 100, 100).Select(i => (JsonNode)Comment(i, 2003, "x"))]));
        var watch = Watch();
        watch.Start();

        var read = await watch.RefreshAsync();

        Watching(read);
        Assert.Equal([new PrSubjectsLeftOut(WatchSubjectKind.ConversationComment, 100)], read.Handed!.LeftOut);
        Assert.Contains(WatchSubjectKind.ConversationComment, read.Handed.Kept);
        Assert.Contains("at least 100", read.Handed.Why);
        var given = Given(WatchSubjectKind.ConversationComment)!;
        Assert.Equal(WatchSubjects.Max, given.Marks.Count);
        Assert.Equal(2, Given(WatchSubjectKind.ReviewComment)!.Marks.Count);
        // The newest of the conversation (GitHub lists it the oldest first: UNVERIFIED, and the one thing "newest" stands on for comments):
        // the oldest 100 of it have no leave until a reading has them among the newest. The comments on reviews have a set of their own, and lose no room to these.
        Assert.Equal((true, true, false, false), (given.Has("5600"), given.Has("5101"), given.Has("5100"), given.Has("5001")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_pause_by_the_person_of_a_watch_the_journal_has_nothing_of_is_kept_as_paused(bool newJournal)
    {
        unbegun = newJournal;
        // Another window reads, and has not kept this watch: this one waits, and the person pauses it here.
        Assert.Null(new PullRequestWatchOwner(Opening(), "window-1").Take());
        var watch = Watch(window: "window-2");
        Watching(watch.Start(), PrWatchReason.NotOwner);
        Assert.Null(Kept());

        var paused = PauseBy(watch);

        Ended(paused, PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Null(paused.NotKept);
        Assert.Equal((WatchState.Paused, ReferenceActor.Person, PrPolicy.Observe, newJournal), (Kept()!.State, Kept()!.By, Kept()!.Policy, Opening().Read().State.Unbegun));
        // So it is paused in every window, at the next start, and for the host's own setting going.
        var next = Watch(window: "window-3");
        Ended(next.Start(), PrWatchState.Paused, PrWatchReason.ByPerson);
        Ended(next.Resume(), PrWatchState.Paused, PrWatchReason.ByPerson);
        Ended(next.Sync(), PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Empty(scene.GitHub.Seen);
    }

    [Fact]
    public async Task On_a_project_whose_journal_is_new_a_watch_is_held_until_one_click_of_the_persons()
    {
        unbegun = true;
        var watch = Watch(out var owner);

        var held = watch.Start();

        Ended(held, PrWatchState.Paused, PrWatchReason.FirstKeep);
        Assert.Contains("one click", held.Why);
        Assert.Contains("journal is new", held.Why);
        Assert.Equal((WatchState.Held, WatchHeld.FirstKeep), (Kept()!.State, Kept()!.Held));
        Assert.Contains(PrWatchReason.FirstKeep, PrWatchReason.PersonOnly);
        // Nothing is read for it: not by the clock, not by the host's own setting going, not by taking up the journal; started again
        // (a new window, or this one after a restart), it is shown the same.
        await watch.RefreshAsync(manual: true).WaitAsync(Soon);
        Ended(watch.Resume(), PrWatchState.Paused, PrWatchReason.FirstKeep);
        Ended(watch.Sync(), PrWatchState.Paused, PrWatchReason.FirstKeep);
        Ended(Watch(window: "window-2").Start(), PrWatchState.Paused, PrWatchReason.FirstKeep);
        watch.Shutdown();
        owner!.Release();
        var again = Watch();
        Ended(again.Start(), PrWatchState.Paused, PrWatchReason.FirstKeep);
        Assert.Empty(scene.GitHub.Seen);

        Watching(ResumeBy(again));
        Assert.Equal(PrFreshness.Current, (await again.RefreshAsync()).Freshness);
        Assert.Equal((WatchState.Watching, null), (Kept()!.State, Kept()!.Held));
    }

    [Fact]
    public void Once_the_person_has_said_the_watches_are_as_they_want_them_a_watch_is_first_kept_by_anyone_and_one_held_before_says_so_in_other_words()
    {
        unbegun = true;
        var before = Watch();
        Ended(before.Start(), PrWatchState.Paused, PrWatchReason.FirstKeep);

        Journals.Ok(Journals.Unbegun(data, clock).WatchesKnown(Journals.Acting(JournalActs.WatchesKnown, null, clock)));

        // The one held before stays held, for the person's click: but the journal is not new any more, and that is not said of it.
        var still = before.Sync();
        Ended(still, PrWatchState.Paused, PrWatchReason.FirstKeep);
        Assert.DoesNotContain("journal is new", still.Why);
        Assert.Contains("before the person said", still.Why);
        Assert.Contains("one click", still.Why);
        Assert.Equal(still.Why, Watch(window: "window-2").Start().Why);
        Watching(ResumeBy(before));
        Assert.Equal(PrWatchReason.FirstKeep, PullRequestWatch.HeldAs(new WatchEntry(Link, WatchState.Held, PrPolicy.Observe, "held", null, true, WatchHeld.FirstKeep)));
    }

    [Fact]
    public void In_a_journal_that_is_not_new_a_watch_is_first_kept_by_anyone()
    {
        unbegun = true;
        Journals.Ok(Journals.Unbegun(data, clock).WatchesKnown(Journals.Acting(JournalActs.WatchesKnown, null, clock)));

        Watching(Watch().Start());

        Assert.Equal(WatchState.Watching, Kept()!.State);
    }
}
