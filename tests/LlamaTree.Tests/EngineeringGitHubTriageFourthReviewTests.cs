using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit;
using static LlamaTree.Tests.EngineeringGitHubFeedbackFourthReviewTests;

namespace LlamaTree.Tests;

/// <summary>What the review of the sixth and seventh rounds found in the sorting of failed checks: nothing a job writes holds it up or empties it.</summary>
public class EngineeringGitHubTriageFourthReviewTests
{
    private const string Done = PrCheckStatus.Completed, Ok = PrConclusion.Success, Bad = PrConclusion.Failure;

    private static ChecksCase Red() => new ChecksCase().Run("9001", 1, Done, Bad).Job("11", "build", "9001", 1, Done, Ok).Job("12", "test", "9001", 1, Done, Bad).ProjectExpects("build", "test");

    private static PrTriage Sort(ChecksCase c)
    {
        var ask = c.Ask();
        return PullRequestTriage.Sort(new(PullRequestChecks.Decide(ask), ask.Observation));
    }

    [Fact]
    public void A_word_that_once_kept_the_detector_busy_in_a_jobs_annotations_holds_no_sorting_up()
    {
        var c = Red();
        for (var i = 0; i < 5; i++) c.Annotate("12", "src/Bookings.cs", Word, Word + " " + i, line: 40 + i);

        var t = Within(() => Sort(c));

        var f = Assert.Single(t.Failures);
        Assert.Equal("test", f.Name);
        Assert.Equal(5, f.Excerpts.Count);
        Assert.Null(t.Problem);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("0123456789abcdef")]
    [InlineData("key-")]
    [InlineData("-eyJ")]
    [InlineData("-----BEGIN RSA PRIVATE KEY----- ")]
    [InlineData("word and ")]
    [InlineData("a\n")]
    public void A_megabyte_in_a_jobs_annotation_is_looked_through_only_as_far_as_is_said_and_the_failure_is_still_listed(string fill)
    {
        var big = string.Concat(Enumerable.Repeat(fill, 1_000_000 / fill.Length));
        var c = Red();
        for (var i = 0; i < 5; i++) c.Annotations.Add(new("12", "src/Bookings.cs", 40 + i, 40 + i, "failure", big, GitHubBody.Of(big, 2_000_000)));

        var t = Within(() => Sort(c));

        var f = Assert.Single(t.Failures);
        Assert.Equal(5, f.Excerpts.Count);
        Assert.All(f.Excerpts, e => Assert.True(e.Cut && e.Text.Length <= PrQuoted.Max));
    }

    [Fact]
    public void Where_the_detector_itself_fails_on_an_annotation_that_one_is_left_out_and_counted_and_the_failure_is_still_listed()
    {
        var c = Red().Annotate("12", "src/Bookings.cs", "Assert failed", "It goes boom here.").Annotate("12", "src/Bookings.cs", "Assert failed", "Expected 3, was 4.", line: 41);
        PrTriage t;
        PrShown.DetectorInTests.Value = text => text.Contains("boom", StringComparison.Ordinal) ? throw new InvalidOperationException("The detector failed.") : false;
        try { t = Sort(c); }
        finally { PrShown.DetectorInTests.Value = null; }

        var f = Assert.Single(t.Failures);
        Assert.Equal("test", f.Name);
        Assert.Null(t.Problem);
        Assert.Equal(2, f.Excerpts.Count);
        Assert.Equal((RecordRedaction.Mark, 1), (f.Excerpts[0].Text, f.Excerpts[0].Redacted));
        Assert.Contains("Expected 3, was 4.", f.Excerpts[1].Text);
    }

    [Fact]
    public void A_decision_that_cannot_be_sorted_says_so_and_is_never_an_empty_list_that_reads_as_no_failures()
    {
        var ask = Red().Ask();
        var d = PullRequestChecks.Decide(ask);
        // A check handed over in a shape nobody reads, beside one that is as it should be.
        var broken = d with { Checks = [.. d.Checks, d.Named("test") with { Key = "broken", Name = "other", Deliveries = [null!], Standing = null, State = PrCheckState.Mixed }] };

        var t = PullRequestTriage.Sort(new(broken, ask.Observation));

        Assert.Contains(t.Failures, f => f.Name == "test");
        // Nothing handed over at all is said to be that.
        Assert.NotNull(PullRequestTriage.Sort(null!).Problem);
        Assert.NotNull(PullRequestTriage.Sort(new(null!, null)).Problem);
        Assert.Null(t.Problem);
    }

    [Fact]
    public void That_the_pull_request_is_a_Draft_goes_through_to_the_sorted_failures()
    {
        var c = Red();
        c.Draft = true;

        Assert.True(Sort(c).Draft);
        Assert.False(Sort(Red()).Draft);
    }
}
