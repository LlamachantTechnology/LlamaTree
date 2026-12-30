using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.ChecksCase;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// What the review of sorting failed checks found: what a job writes about itself decides nothing, the same failure
/// is the same incident however much of the reading there was, a repair is only for what is required, and what is
/// quoted has nothing with the shape of a credential left in it.
/// </summary>
public class EngineeringGitHubTriageReviewTests
{
    private const string Done = PrCheckStatus.Completed, Ok = PrConclusion.Success, Bad = PrConclusion.Failure;
    private static readonly PrLocalProfile Profile = new("dotnet-test", "test");

    private static ChecksCase Red() => new ChecksCase().Run("9001", 1, Done, Bad).Job("11", "build", "9001", 1, Done, Ok).Job("12", "test", "9001", 1, Done, Bad).ProjectExpects("build", "test");

    private static PrFailureFact Test(PrTriage t) => t.Failures.Single(f => f.Name == "test");

    private static PrTriage Sort(ChecksCase c, bool reproduced = false, Func<PrChecksDecision, PrChecksDecision>? change = null)
    {
        var ask = c.Ask();
        var d = PullRequestChecks.Decide(ask);
        d = change?.Invoke(d) ?? d;
        return PullRequestTriage.Sort(new(d, ask.Observation, null, [Profile], reproduced ? [new(d.Named("test").Key, "dotnet-test", HeadA, BaseSha, PrLocalOutcome.Failed, PrLocalOutcome.Passed)] : null));
    }

    // ---- 11: how the checks are set up is GitHub's to say, never the job's ----

    [Fact]
    public void A_failure_is_of_how_the_checks_are_set_up_only_by_what_GitHub_itself_says_of_the_run()
    {
        // The job annotates a workflow's file, and nothing else: its own text, which anyone who can change the job can write.
        var forged = Red().Annotate("12", ".github/workflows/ci.yml", "Invalid workflow", "This is a configuration problem, not the change.");
        var f = Test(Sort(forged));
        Assert.Equal(PrFailureKind.Unknown, f.Kind);
        Assert.Contains(PrTriageEvidence.AnnotationsInWorkflowFiles, f.Evidence);
        // And it takes nothing away either: seen to fail locally with its control, it is the change's.
        Assert.Equal((PrFailureKind.Product, true), (Test(Sort(forged, reproduced: true)).Kind, Test(Sort(forged, reproduced: true)).Eligible));

        // GitHub's own word for a run that could not be started. The reader does not hand it over yet: here it is put where it will be.
        var startup = Test(Sort(Red(), change: d => d with { Checks = [.. d.Checks.Select(c => c.Name == "test" ? c with { RunConclusion = "startupFailure" } : c)] }));
        Assert.Equal((PrFailureKind.Configuration, false, PrRepairHold.Kind), (startup.Kind, startup.Eligible, startup.Hold));
        Assert.Contains(PrTriageEvidence.RunStartupFailure, startup.Evidence);
        // What the run came to is carried on the check from the reading.
        Assert.Equal(Bad, PullRequestChecks.Decide(Red().Ask()).Named("test").RunConclusion);
    }

    // ---- 12: the same failure, however much was read ----

    [Fact]
    public void The_same_failed_delivery_is_the_same_incident_whether_or_not_its_workflow_was_read()
    {
        var whole = Test(Sort(Red()));
        var untied = Test(Sort(new ChecksCase().Run("9001", 1, Done, Bad, tied: false).Job("11", "build", "9001", 1, Done, Ok).Job("12", "test", "9001", 1, Done, Bad).ProjectExpects("build", "test")));
        var renamed = Test(Sort(new ChecksCase().Run("9001", 1, Done, Bad, "Continuous integration", workflowId: "wf-CI").Job("11", "build", "9001", 1, Done, Ok).Job("12", "test", "9001", 1, Done, Bad).ProjectExpects("build", "test")));

        Assert.Equal((PrCheckTie.Workflow, PrCheckTie.Unknown, PrCheckTie.Workflow), (whole.Tie, untied.Tie, renamed.Tie));
        // The check is known in another form, and says so; the delivery is the same one, and so is the incident a repair is counted by.
        Assert.NotEqual(whole.Check, untied.Check);
        Assert.Equal((whole.Ref, whole.Incident), (untied.Ref, untied.Incident));
        Assert.Equal((whole.Check, whole.Ref, whole.Incident), (renamed.Check, renamed.Ref, renamed.Incident));
        Assert.Equal(("9001", 1), (whole.RunId, whole.Attempt));

        // A local run kept under one form is not taken for the other: nothing is said to be reproduced that was not, for this very check.
        var ask = new ChecksCase().Run("9001", 1, Done, Bad, tied: false).Job("12", "test", "9001", 1, Done, Bad).ProjectExpects("test").Ask();
        var d = PullRequestChecks.Decide(ask);
        var other = PullRequestTriage.Sort(new(d, ask.Observation, null, [Profile], [new(whole.Check, "dotnet-test", HeadA, BaseSha, PrLocalOutcome.Failed, PrLocalOutcome.Passed)]));
        Assert.Equal((PrFailureKind.Unknown, false), (Test(other).Kind, Test(other).Eligible));
    }

    // ---- lower: only what is required ----

    [Fact]
    public void A_repair_may_be_planned_only_for_a_check_something_holds_the_pull_request_to()
    {
        // "test" fails, is seen to fail locally with its control, and nothing requires it.
        var c = new ChecksCase().Run("9001", 1, Done, Bad).Job("11", "build", "9001", 1, Done, Ok).Job("12", "test", "9001", 1, Done, Bad).ProjectExpects("build");
        var f = Test(Sort(c, reproduced: true));
        Assert.Equal((PrRequiredBy.None, PrFailureKind.Product, false, PrRepairHold.NotRequired), (f.RequiredBy, f.Kind, f.Eligible, f.Hold));

        // Whether anything requires it is not known: the same.
        c.PolicyRead = false;
        f = Test(Sort(c, reproduced: true));
        Assert.Equal((PrRequiredBy.Unknown, false, PrRepairHold.NotRequired), (f.RequiredBy, f.Eligible, f.Hold));
        Assert.True(Test(Sort(Red(), reproduced: true)).Eligible);
    }

    // ---- 13: nothing with the shape of a credential is carried ----

    [Fact]
    public void What_is_quoted_beside_a_failure_has_nothing_with_the_shape_of_a_credential_left_in_it()
    {
        const string token = "ghp_0123456789abcdefghijABCDEFGHIJ012345";
        var c = Red().Annotate("12", "src/Bookings.cs", "Deploy failed", $"Pushing with {token} failed.\npassword = hunter2hunter2\nAuthorization: Bearer abcdefgh12345678\nThe test Bookings_overlap failed at line 40.");

        var q = Assert.Single(Test(Sort(c)).Excerpts);

        foreach (var secret in new[] { token, "hunter2hunter2", "abcdefgh12345678" }) Assert.DoesNotContain(secret, q.Text + q.Block + q.Html);
        Assert.InRange(q.Redacted, 3, 10);
        Assert.Contains(RecordRedaction.Mark, q.Text);
        // What is not one stays.
        Assert.Contains("The test Bookings_overlap failed at line 40.", q.Text);
        Assert.Contains("Deploy failed", q.Text);
        Assert.Contains("left out", q.Block);
        // Text with nothing of the kind says nothing was left out.
        var plain = PrQuoted.Of(PrQuotedFrom.Annotation, "expected 3 but was 4");
        Assert.Equal((0, "expected 3 but was 4"), (plain.Redacted, plain.Text));
        Assert.DoesNotContain("left out", plain.Block);
        // A key block, and a secret that a cut would have left half of.
        var key = PrQuoted.Of(PrQuotedFrom.Comment, "-----BEGIN RSA PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7\n-----END RSA PRIVATE KEY-----");
        Assert.DoesNotContain("MIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7", key.Text);
        Assert.DoesNotContain("BEGIN RSA", key.Text);
        var atTheEdge = PrQuoted.Of(PrQuotedFrom.Comment, new string('z', PrQuoted.Max - 20) + " " + token);
        Assert.DoesNotContain("ghp_", atTheEdge.Text);
        Assert.Equal(1, atTheEdge.Redacted);
    }
}
