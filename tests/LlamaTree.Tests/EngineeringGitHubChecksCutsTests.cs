using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.ChecksCase;

namespace LlamaTree.Tests;

/// <summary>
/// What the reading says since its fifth round, as the checks go by it: when each go at a run began, by GitHub's own
/// word for the go, puts a go at a run again in its place for certain; and whether reading again can clear what kept
/// a source from being read whole is the reader's to say (<see cref="GitHubCut.Clears"/>), not worked out here.
/// </summary>
public class EngineeringGitHubChecksCutsTests
{
    private const string Done = PrCheckStatus.Completed, Ok = PrConclusion.Success, Bad = PrConclusion.Failure;

    private static void Is(PrChecksDecision d, string hosted, string reason) => Assert.True((hosted, reason) == (d.State, d.Reason), $"{d.State} ({string.Join(", ", d.Reasons)}) next={d.Next}: {d.Why}");

    /// <summary>
    /// Run 9001 failed and was gone at again for its failed job; the second go also lists the job it carried, with the
    /// time that first began (minute 0). Run 9002 of the same workflow is the other. Each go began at the minute given,
    /// where one is given.
    /// </summary>
    private static ChecksCase Rerun(int? first, int? again, int? other, string againCame = Bad, string otherCame = Ok) => new ChecksCase().HostRequires("test").HostRequires("build")
        .Run("9001", 1, Done, Bad, began: first).Job("11", "build", "9001", 1, Done, Ok, started: 0).Job("12", "test", "9001", 1, Done, Bad, started: 1)
        .Run("9001", 2, Done, againCame, began: again).Job("21", "build", "9001", 2, Done, Ok, started: 0).Job("22", "test", "9001", 2, Done, againCame, started: 20)
        .Run("9002", 1, Done, otherCame, began: other).Job("31", "build", "9002", 1, Done, Ok, started: 10).Job("32", "test", "9002", 1, Done, otherCame, started: 11)
        .Ordered("9001", 1).Ordered("9002", 2);

    [Fact]
    public void A_go_at_a_run_again_is_in_its_place_for_certain_where_the_reading_says_when_each_go_began()
    {
        // The go again began after the other run: it is the last word, and it failed. Certain, not mixed.
        var d = Rerun(first: 0, again: 19, other: 9).Decide();
        Assert.Equal(PrCheckState.Failed, d.Named("test").State);
        Is(d, HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
        // The same with a pass as the last word.
        Is(Rerun(first: 0, again: 19, other: 9, againCame: Ok, otherCame: Bad).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // The other run began after the go again: the other run is the last word.
        Is(Rerun(first: 0, again: 19, other: 25).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Assert.Equal(PrCheckState.Failed, Rerun(first: 0, again: 19, other: 25, againCame: Ok, otherCame: Bad).Decide().Named("test").State);

        // Where it is not said of both, the jobs' own times are all there is, and the carried job makes the go as early as its first: held together, never passed.
        foreach (var c in new[] { Rerun(null, null, null), Rerun(0, 19, null), Rerun(0, null, 9), Rerun(null, null, 9, againCame: Ok, otherCame: Bad), Rerun(0, 19, null, againCame: Ok, otherCame: Bad) })
        {
            var unsure = c.Decide();
            Assert.Equal(PrCheckState.Mixed, unsure.Named("test").State);
            Assert.NotEqual(HostedFact.Passing, unsure.State);
        }
        // Two goes that began at one moment are not in an order.
        Assert.Equal(PrCheckState.Mixed, Rerun(first: 0, again: 9, other: 9).Decide().Named("test").State);
    }

    private static ChecksCase Green() => new ChecksCase().Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, Ok).HostRequires("test");

    [Theory]
    // The reader's word is gone by, whatever the state and the reason would have been taken for.
    [InlineData(PrSourceState.Truncated, "byteLimit", null, true)]
    [InlineData(PrSourceState.Truncated, "requestLimit", null, false)]
    [InlineData(PrSourceState.RateLimited, "rateLimit", GitHubClears.Never, false)]
    [InlineData(PrSourceState.Truncated, "pageLimit", GitHubClears.Later, true)]
    [InlineData(PrSourceState.Offline, "aReasonOfNextYear", null, false)]
    [InlineData(PrSourceState.Offline, "noAnswer", null, true)]
    public void Whether_reading_again_can_help_is_the_readers_word_for_the_source(string state, string reason, string? said, bool later)
    {
        foreach (var source in new[] { PrSource.Checks, PrSource.Statuses, PrSource.Actions, PrSource.Pull })
        {
            var c = Green().Cut(source, state, reason);
            if (said != null) c.Clears[source] = said;
            var d = c.Decide();

            Assert.NotEqual(HostedFact.Passing, d.State);
            Assert.Contains(later ? PrChecksReason.SourceIncomplete : PrChecksReason.SourceLimit, d.Reasons);
            Assert.Equal(later ? NextAction.Refresh : NextAction.Review, d.Next);
        }
    }

    [Fact]
    public void A_reading_kept_from_before_cuts_were_said_is_gone_by_through_the_readers_own_table_of_reasons()
    {
        static PrChecksDecision Old(string state, string reason) => new ChecksCase { CutsSaid = false }.Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, Ok).HostRequires("test").Cut(PrSource.Checks, state, reason).Decide();

        Assert.Equal(NextAction.Refresh, Old(PrSourceState.Truncated, "timeLimit").Next);
        Assert.Equal(NextAction.Refresh, Old(PrSourceState.Truncated, "byteLimit").Next);
        Assert.Equal(NextAction.Review, Old(PrSourceState.Truncated, "pageLimit").Next);
        // A reason nobody knows promises nothing.
        Assert.Equal(NextAction.Review, Old(PrSourceState.Offline, "somethingElse").Next);
    }

    [Fact]
    public void A_name_keeps_neither_joiner_wherever_it_is_shown()
    {
        var unstarted = new ChecksCase().Run("9001", 1, Done, PrConclusion.StartupFailure, workflow: "c\u200di\u200cx", workflowId: "wf-x").HostRequires("build");
        var failure = Assert.Single(PullRequestTriage.Sort(new(unstarted.Decide(), unstarted.Observation())).Failures);
        Assert.Equal("cix", failure.Name);
        Assert.Equal("`cix`", failure.Shown);
        Assert.Equal("`ab`", PrQuoted.Of(PrQuotedFrom.ReviewComment, "x", author: new GitHubAuthor("1", "a\u200db", "User")).Author);
        Assert.Equal("`ab`", PrShown.Name("a\u200d\u200cb"));
    }
}
