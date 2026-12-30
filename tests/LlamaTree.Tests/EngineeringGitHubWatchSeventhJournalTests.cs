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
/// from nothing is held for one click of the person's; and a lease held under another secret is said in the journal's words.
/// </summary>
public sealed partial class EngineeringGitHubWatchTests
{
    private WatchSubjects? Given(string kind) => Journals.Open(data, clock).Read().State.SubjectsOf(Link.Fingerprint, kind);

    [Fact]
    public async Task The_ids_of_a_reading_that_is_shown_are_given_to_the_journal_once_a_kind()
    {
        var watch = Watch();
        watch.Start();
        Assert.Null(watch.Handed);

        Watching(await watch.RefreshAsync());

        Assert.Equal("thread,comment,run |  | ", $"{string.Join(",", watch.Handed!.Kept)} | {string.Join(",", watch.Handed.NotReplaced)} | {watch.Handed.Refused}");
        Assert.Empty(watch.Handed.LeftOut);
        Assert.True(Given(WatchSubjectKind.Thread)!.Has("PRRT_1"));
        Assert.Equal((true, true, true, 3), (Given(WatchSubjectKind.Comment)!.Has("301"), Given(WatchSubjectKind.Comment)!.Has("302"), Given(WatchSubjectKind.Comment)!.Has("401"), Given(WatchSubjectKind.Comment)!.Marks.Count));
        // A review's own id is none a reply names.
        Assert.False(Given(WatchSubjectKind.Comment)!.Has("801"));
        Assert.True(Given(WatchSubjectKind.Run)!.Has("9001"));
    }

    [Fact]
    public async Task A_kind_whose_source_was_not_read_whole_keeps_the_set_the_journal_had()
    {
        var watch = Watch();
        watch.Start();
        await watch.RefreshAsync();
        scene.Fail($"{R}/issues/7/comments?per_page=100", System.Net.HttpStatusCode.InternalServerError);
        scene.Route($"{R}/pulls/7/comments?per_page=100", () => new JsonArray(ReviewComment(301, 2001, "Check the end of the interval too.", HeadA)));

        var second = await watch.RefreshAsync(manual: true);

        Assert.Equal(2, second.Sequence);
        Assert.Equal("thread,run | comment | ", $"{string.Join(",", watch.Handed!.Kept)} | {string.Join(",", watch.Handed.NotReplaced)} | {watch.Handed.Refused}");
        // What the whole reading before had is still there: a list cut short does not take leave away.
        Assert.Equal((true, true, 3), (Given(WatchSubjectKind.Comment)!.Has("302"), Given(WatchSubjectKind.Comment)!.Has("401"), Given(WatchSubjectKind.Comment)!.Marks.Count));
    }

    [Fact]
    public async Task Of_more_ids_than_the_journal_takes_the_newest_are_given_and_how_many_were_left_out_is_said()
    {
        scene.Route($"{R}/issues/7/comments?per_page=100", () => new JsonArray([.. Enumerable.Range(5001, 600).Select(i => (JsonNode)Comment(i, 2003, "x"))]));
        var watch = Watch();
        watch.Start();

        Watching(await watch.RefreshAsync());

        Assert.Equal([new PrSubjectsLeftOut(WatchSubjectKind.Comment, 102)], watch.Handed!.LeftOut);
        Assert.Contains(WatchSubjectKind.Comment, watch.Handed.Kept);
        var given = Given(WatchSubjectKind.Comment)!;
        Assert.Equal(WatchSubjects.Max, given.Marks.Count);
        // Both review comments, and the newest of the conversation: the oldest 102 of it have no leave until a reading has them among the newest.
        Assert.Equal((true, true, true, true, false, false), (given.Has("301"), given.Has("302"), given.Has("5600"), given.Has("5103"), given.Has("5102"), given.Has("5001")));

        // And where a reading itself has more than it keeps, it keeps the newest.
        var many = GitHubSubjects.Of([], [], [], [], Enumerable.Range(1, GitHubSubjects.Max + 1).Select(i => i.ToString(CultureInfo.InvariantCulture)), []);
        Assert.Equal(("2", (GitHubSubjects.Max + 1).ToString(CultureInfo.InvariantCulture)), (many.Runs[0], many.Runs[^1]));
    }

    [Fact]
    public async Task A_pause_by_the_person_of_a_watch_the_journal_has_nothing_of_is_kept_as_paused()
    {
        // Another window reads, and has not kept this watch: this one waits, and the person pauses it here.
        Assert.Null(new PullRequestWatchOwner(Journals.Open(data, clock), "window-1").Take());
        var watch = Watch(window: "window-2");
        Watching(watch.Start(), PrWatchReason.NotOwner);
        Assert.Null(Kept());

        var paused = PauseBy(watch);

        Ended(paused, PrWatchState.Paused, PrWatchReason.ByPerson);
        Assert.Null(paused.NotKept);
        Assert.Equal((WatchState.Paused, ReferenceActor.Person, PrPolicy.Observe), (Kept()!.State, Kept()!.By, Kept()!.Policy));
        // So it is paused in every window, and at the next start.
        Ended(Watch(window: "window-3").Start(), PrWatchState.Paused, PrWatchReason.ByPerson);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task On_a_project_whose_journal_is_new_a_watch_is_held_until_one_click_of_the_persons()
    {
        unbegun = true;
        var watch = Watch();

        var held = watch.Start();

        Ended(held, PrWatchState.Paused, PrWatchReason.FirstKeep);
        Assert.Contains("one click", held.Why);
        Assert.Equal((WatchState.Held, WatchHeld.FirstKeep), (Kept()!.State, Kept()!.Held));
        Assert.Contains(PrWatchReason.FirstKeep, PrWatchReason.PersonOnly);
        // Nothing is read for it, by the clock or by the host's own setting going; started again, it is shown the same.
        await watch.RefreshAsync(manual: true).WaitAsync(Soon);
        Ended(watch.Resume(), PrWatchState.Paused, PrWatchReason.FirstKeep);
        Ended(Watch(window: "window-2").Start(), PrWatchState.Paused, PrWatchReason.FirstKeep);
        Assert.Empty(scene.GitHub.Seen);

        Watching(ResumeBy(watch));
        Assert.Equal(PrFreshness.Current, (await watch.RefreshAsync()).Freshness);
        Assert.Equal((WatchState.Watching, null), (Kept()!.State, Kept()!.Held));
    }

    [Fact]
    public void Once_the_person_has_said_the_watches_are_as_they_want_them_a_watch_is_first_kept_by_anyone()
    {
        unbegun = true;
        Journals.Ok(Journals.Unbegun(data, clock).WatchesKnown(Journals.Acting(JournalActs.WatchesKnown, null, clock)));

        Watching(Watch().Start());

        Assert.Equal(WatchState.Watching, Kept()!.State);
        Assert.Equal(PrWatchReason.FirstKeep, PullRequestWatch.HeldAs(new WatchEntry(Link, WatchState.Held, PrPolicy.Observe, "held", null, true, WatchHeld.FirstKeep)));
    }
}
