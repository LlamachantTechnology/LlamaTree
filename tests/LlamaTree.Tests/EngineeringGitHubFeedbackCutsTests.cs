using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.FeedbackCase;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// What the reading says since its fifth round of what a cut left unread, as the sorting of feedback goes by it: a
/// thread read cut short is still a request where everything it did not list is at hand and none of it is by a named
/// reviewer or by LlamaTree itself; comments on lines cut short leave whole every thread whose comments were all
/// read; and where that cannot be accounted for nothing is proposed, with why for a person.
/// </summary>
public class EngineeringGitHubFeedbackCutsTests
{
    private const string CR = PrReviewState.ChangesRequested;

    private static (string, string) Of(PrFeedbackItem i) => (i.Disposition, i.Reason);
    private static readonly (string, string) Proposed = (PrFeedbackDisposition.Propose, PrFeedbackReason.InScope), Unsure = (PrFeedbackDisposition.AskPerson, PrFeedbackReason.Incomplete);

    /// <summary>The reviewer's request in thread T1 (lines 30 to 50), and the second reviewer's in T2 (lines 80 to 90).</summary>
    private static FeedbackCase Two() => Requested().Hunks((30, 50), (80, 90)).Review("802", Second, CR).Thread("T2", "311", Second, "And the start.", review: "802", line: 85);

    [Fact]
    public void A_thread_read_cut_short_is_still_proposed_where_what_it_did_not_list_holds_nothing_of_a_named_reviewer_or_of_LlamaTree()
    {
        // A stranger wrote a great deal on the thread: more than is read of one thread. All of it is in the list of review comments.
        var c = Requested();
        for (var i = 0; i < 5; i++) c.Beyond("T1", (390 + i).ToString(), Stranger, "noise " + i);
        var s = c.Sort();

        Assert.Equal(Proposed, Of(s.Thread()));
        Assert.Single(s.Proposals);
        Assert.True(s.RequestsRead);
        Assert.False(s.Complete);
        Assert.Contains(s.NotRead, l => l.StartsWith(PrSource.Threads + " (commentLimit)", StringComparison.Ordinal));
        // What the thread did not list is the thread's, and no piece of its own.
        Assert.DoesNotContain(s.Items, i => i.Ref.Kind == FeedbackKind.ReviewComment);

        // Something of a named reviewer's is among it: their later word is not weighed, so nothing is proposed for the thread.
        Assert.Equal(Unsure, Of(Requested().Beyond("T1", "390", Stranger).Beyond("T1", "391", Reviewer, "Never mind.").Sort().Thread()));
        Assert.Equal(Unsure, Of(Requested().Beyond("T1", "390", Second, "No, keep it.").Sort().Thread()));
        // Or LlamaTree's own answer.
        Assert.Equal(Unsure, Of(Requested().Beyond("T1", "390", Bot, "Done in 1a2b3c4.").Sort().Thread()));
        Assert.Empty(Requested().Beyond("T1", "390", Bot, "Done in 1a2b3c4.").Sort().Proposals);
        // GitHub counts more in the thread than the listed and the rest together: some of it is in neither, and whose is not known.
        var unaccounted = Requested().Beyond("T1", "390", Stranger, counted: false).Sort();
        Assert.Equal(Unsure, Of(unaccounted.Thread()));
        Assert.Empty(unaccounted.Proposals);
        Assert.Contains("person", unaccounted.Why);

        // A thread beside it that was read whole is a request like any other.
        var beside = Two().Beyond("T1", "391", Reviewer, "Never mind.").Sort();
        Assert.Equal((Unsure, Proposed), (Of(beside.Thread("T1")), Of(beside.Thread("T2"))));
        Assert.Equal(["T2"], beside.Proposals.Single().Feedback.Select(f => f.Id));
    }

    [Fact]
    public void Threads_or_comments_on_lines_not_read_whole_leave_a_request_standing_only_where_all_of_it_is_accounted_for()
    {
        // The list of threads was cut, and every comment that was read is in a thread that was listed: each listed thread is whole.
        Assert.Equal(Proposed, Of(Requested().Cut(PrSource.Threads, PrSourceState.Truncated, "pageLimit").Sort().Thread()));
        // A comment on a line in no listed thread: there is a thread that was not listed, which may be another reviewer's on the same lines.
        var unlisted = Two().Cut(PrSource.Threads, PrSourceState.Truncated, "pageLimit");
        unlisted.Threads.RemoveAll(t => t.Id == "T2");
        var u = unlisted.Sort();
        Assert.Equal(Unsure, Of(u.Thread()));
        Assert.Empty(u.Proposals);
        Assert.False(u.RequestsRead);

        // The comments on lines were cut and the threads were read whole: a thread all of whose comments were read is whole.
        Assert.Equal(Proposed, Of(Requested().Cut(PrSource.ReviewComments, PrSourceState.Truncated, "pageLimit").Sort().Thread()));
        var partly = Two().Cut(PrSource.ReviewComments, PrSourceState.Truncated, "pageLimit");
        partly.Threads[0].Comments.Add("399");   // the thread lists a comment the cut list did not give
        var p = partly.Sort();
        Assert.Equal((Unsure, Proposed), (Of(p.Thread("T1")), Of(p.Thread("T2"))));
        // Both cut: which comment is in which thread is not known.
        var both = Requested().Cut(PrSource.ReviewComments, PrSourceState.Truncated, "pageLimit").Cut(PrSource.Threads, PrSourceState.Truncated, "pageLimit").Sort();
        Assert.Equal(Unsure, Of(both.Thread()));
        Assert.False(both.RequestsRead);
        // A cut thread beside a cut list of comments: what the thread did not list cannot be looked up.
        Assert.Equal(Unsure, Of(Requested().Beyond("T1", "390", Stranger).Cut(PrSource.ReviewComments, PrSourceState.Truncated, "pageLimit").Sort().Thread()));
    }

    [Theory]
    [InlineData(PrSourceState.Truncated, "pageLimit", false)]
    [InlineData(PrSourceState.Denied, "http403", false)]
    [InlineData(PrSourceState.RateLimited, "rateLimit", true)]
    [InlineData(PrSourceState.Truncated, "byteLimit", true)]
    public void Reviews_not_read_whole_propose_nothing_and_whether_reading_again_helps_is_the_readers_word(string state, string reason, bool later)
    {
        var s = Requested().Cut(PrSource.Reviews, state, reason).Sort();

        Assert.Empty(s.Proposals);
        Assert.False(s.RequestsRead);
        Assert.Equal(Unsure, Of(s.Thread()));
        Assert.Equal(later, s.ReadingAgainHelps);
        var line = Assert.Single(s.NotRead);
        Assert.StartsWith(PrSource.Reviews + " (" + reason + ")", line);
        Assert.Equal(!later, line.Contains("a person has to read it on GitHub"));
    }

    [Fact]
    public void A_thread_on_a_file_the_person_declared_plain_is_not_refused_for_the_form_of_its_name()
    {
        const string odd = "docs/file~1.txt";
        static FeedbackCase On(ProjectProtected? project)
        {
            var c = new FeedbackCase().Review("801", Reviewer, CR).Thread("T1", "301", Reviewer, path: odd);
            c.Changes = new(HeadA, BaseSha, [new(odd, null, [new("RIGHT", 30, 50)])]);
            c.Settings = new PrFeedbackSettings([Bot], [Reviewer, Second], ["docs/"]) { Project = project };
            return c;
        }

        Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.Excluded), Of(On(null).Sort().Thread()));
        Assert.Equal(Proposed, Of(On(ProjectProtected.Of([], [], [odd]).Lists!).Sort().Thread()));
        // Another file's being declared plain lifts nothing of this one.
        Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.Excluded), Of(On(ProjectProtected.Of([], [], ["docs/other~1.txt"]).Lists!).Sort().Thread()));
    }
}
