using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// What the sorter of feedback asked of the reader: which thread was read cut, who wrote what the thread did not list
/// where the list of review comments has it, which review comments a cut list left unread and in which threads; and
/// when a go at a run began, kept with the go.
/// </summary>
public partial class EngineeringGitHubSnapshotTests
{
    [Fact]
    public async Task A_thread_read_cut_says_so_and_who_wrote_what_it_did_not_list_is_known_from_the_review_comments_read_whole()
    {
        var scene = new PrScene();
        LongThread(scene);
        scene.Route($"{R}/pulls/7/comments?per_page=100", () => new JsonArray(ReviewComment(301, 2001, "a", HeadA), ReviewComment(302, 2002, "b", HeadA, inReplyTo: 301), ReviewComment(303, 2001, "c", HeadA, inReplyTo: 301),
            ReviewComment(304, 2002, "d", HeadA, inReplyTo: 301), ReviewComment(305, 2099, "e", HeadA, inReplyTo: 301), ReviewComment(306, 2001, "f", HeadA, inReplyTo: 301), ReviewComment(350, 2099, "elsewhere", HeadA)));

        var cut = (await Reads(scene, options: new GitHubReadOptions { MaxThreadComments = 4 }).ReadAsync(Request())).Observation!;
        var whole = (await Reads(scene).ReadAsync(Request())).Observation!;

        var thread = cut.Threads.Single();
        Assert.Equal((true, 6, 4), (thread.Cut, thread.Total, thread.CommentIds.Count));
        Assert.Equal("305 by 2099, 306 by 2001", string.Join(", ", cut.BeyondCut(thread)!.Select(c => $"{c.Id} by {c.Author.Id}")));
        Assert.Equal((false, 6, 6), (whole.Threads.Single().Cut, whole.Threads.Single().Total, whole.Threads.Single().CommentIds.Count));
        Assert.Empty(whole.BeyondCut(whole.Threads.Single())!);
    }

    [Fact]
    public async Task Who_wrote_what_a_cut_thread_did_not_list_is_not_known_when_the_review_comments_do_not_account_for_all_of_it()
    {
        var scene = new PrScene();
        LongThread(scene);
        // The list of review comments has five of the thread's six: one of the two the thread did not list is nowhere.
        scene.Route($"{R}/pulls/7/comments?per_page=100", () => new JsonArray(ReviewComment(301, 2001, "a", HeadA), ReviewComment(302, 2002, "b", HeadA, inReplyTo: 301), ReviewComment(303, 2001, "c", HeadA, inReplyTo: 301),
            ReviewComment(304, 2002, "d", HeadA, inReplyTo: 301), ReviewComment(305, 2099, "e", HeadA, inReplyTo: 301)));

        var cut = (await Reads(scene, options: new GitHubReadOptions { MaxThreadComments = 4 }).ReadAsync(Request())).Observation!;

        Assert.True(cut.Threads.Single().Cut);
        Assert.Null(cut.BeyondCut(cut.Threads.Single()));
    }

    [Fact]
    public async Task Review_comments_a_cut_list_left_unread_are_known_by_id_and_thread_where_the_threads_were_read_whole()
    {
        var scene = new PrScene();
        scene.Route($"{R}/pulls/7/comments?per_page=100", () => new JsonArray(ReviewComment(301, 2001, "Check the end of the interval too.", HeadA)), ("Link", $"<https://api.github.com{R}/pulls/7/comments?per_page=100&page=2>; rel=\"next\""));

        var reading = await Reads(scene, options: new GitHubReadOptions { MaxPages = 1 }).ReadAsync(Request());

        Short(Read(reading), PrSource.ReviewComments, PrSourceState.Truncated, "pageLimit");
        var observation = reading.Observation!;
        Assert.Equal(PrSourceState.Complete, Source(reading.Snapshot!, PrSource.Threads).State);
        Assert.Equal([new GitHubUnreadComment("302", "PRRT_1")], observation.ReviewCommentsNotRead);
        Assert.False(observation.Threads.Single().Cut);
        // Of a thread whose comments the list did not all give, who wrote the rest is not known from that list.
        Assert.Null(observation.BeyondCut(observation.Threads.Single() with { Cut = true, Total = 3 }));

        // Without GitHub's word on the threads, what a cut list left unread is not known.
        var unasked = await Reads(scene, options: new GitHubReadOptions { MaxPages = 1, ReviewThreads = false }).ReadAsync(Request());
        Assert.Null(unasked.Observation!.ReviewCommentsNotRead);
        // And a list read whole left nothing.
        Assert.Empty((await Reads(new PrScene()).ReadAsync(Request())).Observation!.ReviewCommentsNotRead!);
    }

    [Fact]
    public async Task When_a_go_at_a_run_began_is_kept_with_the_go()
    {
        var scene = new PrScene();
        scene.Route($"{R}/actions/runs/9001", () => { var run = Run(9001, 1, HeadA, "completed", "failure"); run["run_started_at"] = "2030-01-15T07:10:00Z"; return run; });

        var snapshot = Read(await Reads(scene).ReadAsync(Request()));
        var without = Read(await Reads(new PrScene()).ReadAsync(Request()));

        Assert.Equal(T0.AddMinutes(-50), snapshot.Attempts.Single().StartedAt);
        var back = PrSnapshot.Read(snapshot.ToJson().ToJsonString()).Value!;
        Assert.Equal((T0.AddMinutes(-50), snapshot.Fingerprint), (back.Attempts.Single().StartedAt, back.Fingerprint));
        // A go GitHub gave no beginning of, or one kept before this was, has none and reads as it did.
        Assert.Null(without.Attempts.Single().StartedAt);
        Assert.DoesNotContain("startedAt", without.ToJson()["attempts"]!.ToJsonString());
        Assert.NotEqual(without.Fingerprint, snapshot.Fingerprint);
    }
}
