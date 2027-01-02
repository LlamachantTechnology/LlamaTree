using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// One reading from GitHub's own shapes to the end: answers in the shape GitHub gives them, through the fake
/// handler and the reader, to a snapshot and what was read beside it, and from those to what the checks come to,
/// what the failures are, and what the feedback is sorted into. Nothing between is written by hand.
/// </summary>
public class EngineeringGitHubEndToEndTests
{
    private static readonly DateTime T0 = new(2030, 1, 15, 8, 0, 0, DateTimeKind.Utc);
    private const string Reviewer = "2001", Other = "2002";

    private static async Task<PrReading> Read(PrScene scene, PrProjectList? project = null)
    {
        var reading = await new GitHubReads(new GitHubClient(scene.GitHub, new FakeCredentials(), new JournalClock(T0)), null, null, null).ReadAsync(Request(project: project));
        Assert.True(reading.Outcome == PrReadOutcome.Read, $"{reading.Outcome} ({reading.Reason}): {reading.Why}");
        Assert.Null(reading.Snapshot!.Problem);
        return reading;
    }

    private static PrChecksDecision Decide(PrReading reading) => PullRequestChecks.Decide(new(reading.Snapshot, reading.Observation, PrFreshness.Current));

    private static JsonObject Requires(params (string Context, long? App)[] checks) => new()
    {
        ["type"] = "required_status_checks",
        ["parameters"] = new JsonObject
        {
            ["strict_required_status_checks_policy"] = false,
            ["required_status_checks"] = new JsonArray([.. checks.Select(c => (JsonNode)(c.App is { } app ? new JsonObject { ["context"] = c.Context, ["integration_id"] = app } : new JsonObject { ["context"] = c.Context }))]),
        },
    };

    /// <summary>The scene with a review that requests changes, and the branch's rules requiring "build" of GitHub Actions and "test" of anyone.</summary>
    private static PrScene Scene(params JsonObject[] more)
    {
        var scene = new PrScene();
        scene.Route($"{R}/pulls/7/reviews?per_page=100", () => new JsonArray(Review(801, 2001, "CHANGES_REQUESTED", scene.Head, body: "")));
        scene.Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray([Requires(("build", 15368), ("test", null)), .. more]));
        return scene;
    }

    [Fact]
    public async Task A_reading_in_GitHubs_own_shapes_goes_through_to_the_decision_the_failures_and_the_sorted_feedback()
    {
        var scene = Scene();

        var reading = await Read(scene);
        var (snapshot, seen) = (reading.Snapshot!, reading.Observation!);

        // ---- the checks: "build" passed; "test" failed in the repository's own workflow and passed for another app, which is not a pass
        var decision = Decide(reading);
        Assert.True(decision.Current);
        Assert.Equal((snapshot.Link, HeadA, BaseSha, snapshot.Fingerprint), (decision.Link, decision.Head, decision.Base, decision.Snapshot));
        Assert.NotEqual(HostedFact.Passing, decision.State);
        var build = decision.Required.Single(r => r.Name == "build");
        Assert.Equal((PrCheckState.Passed, true, "15368"), (build.State, build.Holds, build.AppId));
        var test = decision.Required.Single(r => r.Name == "test");
        Assert.False(test.Holds);
        Assert.Equal(PrCheckState.Mixed, test.State);
        // The job is known by its workflow's number as GitHub gave it, and said to be reported against the head and run on the test merge.
        var job = decision.Checks.Single(c => c.Name == "test" && c.AppId == "15368");
        Assert.Equal(("70", PrCheckTie.Workflow, "pull_request", PrCheckLinkage.TestMerge, HeadA, null), (job.WorkflowId, job.Tie, job.Event, job.Linkage, job.Reported, job.Tested));
        Assert.Equal(("9001", 1, PrCheckState.Failed), (job.Standing!.RunId, job.Standing.Attempt, job.State));
        // The decision is of this reading, and is the same worked out again.
        Assert.True(PullRequestChecks.StillOf(decision, new(snapshot, seen, PrFreshness.Current)));
        Assert.Equal(Link.Fingerprint, seen.Link);
        Assert.False(PullRequestChecks.StillOf(decision, new(snapshot, seen, PrFreshness.Current, Link: Link with { Number = 8 })));

        // ---- the failures: the one that failed is named with its run and go, and nothing says more than was read
        var triage = PullRequestTriage.Sort(new(decision, seen));
        var failure = triage.Failures.Single(f => f.Name == "test");
        Assert.Equal(("9001", 1, PrFailureKind.Unknown, false), (failure.RunId, failure.Attempt, failure.Kind, failure.Eligible));
        Assert.Equal(decision.Binding, triage.Binding);

        // ---- the feedback: the reviewer's thread is a draft; what someone else answered on it is beside, and no part of it
        var sorted = PullRequestFeedback.Sort(new(snapshot, seen, PrFreshness.Current, new([], [Reviewer], ["src/"]),
            new(HeadA, BaseSha, [new("src/Bookings.cs", null, [new("RIGHT", 30, 50)])]), Address: Address, Link: Link));
        Assert.Equal((PrFeedbackState.Current, true), (sorted.State, sorted.Complete));
        // The fixture gives the pull request no description at all, which the reader says as not read; nothing is made of it.
        Assert.Equal((false, (PrQuoted?)null), (sorted.DescriptionRead, sorted.Description));
        var proposal = Assert.Single(sorted.Proposals);
        Assert.Equal((FeedbackKind.Thread, "PRRT_1"), (proposal.Feedback.Single().Kind, proposal.Feedback.Single().Id));
        Assert.Equal(["src/Bookings.cs"], proposal.PermittedFiles);
        Assert.Equal(("Check the end of the interval too.", Reviewer, "`user2001`", true), Assert.Single(proposal.Quoted) is var q ? (q.Text, q.AuthorId, q.Author, q.Trusted) : default);
        Assert.Equal(("Done.", Other, false), Assert.Single(proposal.AlsoSaid) is var also ? (also.Text, also.AuthorId, also.Trusted) : default);
        Assert.Equal(["https://github.com/up/repo/pull/7#discussion_r301"], proposal.Sources);
        // With the one who answered being LlamaTree itself, it is answered and nothing is drafted.
        var answered = PullRequestFeedback.Sort(new(snapshot, seen, PrFreshness.Current, new([Other], [Reviewer], ["src/"]),
            new(HeadA, BaseSha, [new("src/Bookings.cs", null, [new("RIGHT", 30, 50)])]), Address: Address, Link: Link));
        Assert.Empty(answered.Proposals);
        Assert.Equal(PrFeedbackReason.Answered, answered.Items.Single(i => i.Ref.Kind == FeedbackKind.Thread).Reason);

        scene.AssertOnlyReads();
    }

    [Fact]
    public async Task A_rule_of_a_kind_that_is_not_read_goes_through_as_not_understood_and_nothing_is_said_to_have_passed()
    {
        // Everything named passes; beside it the branch has a rule that requires workflows to pass, which is not read.
        var scene = Scene(new JsonObject { ["type"] = "workflows", ["parameters"] = new JsonObject { ["workflows"] = new JsonArray() } });
        scene.Route($"{R}/commits/{HeadA}/check-runs?per_page=100&filter=all", () => new JsonObject { ["total_count"] = 2, ["check_runs"] = new JsonArray(CheckRun(11, "build", HeadA, "completed", "success"), CheckRun(12, "test", HeadA, "completed", "success")) });
        scene.Route($"{R}/actions/runs?head_sha={HeadA}&per_page=100", () => new JsonObject { ["total_count"] = 1, ["workflow_runs"] = new JsonArray(Run(9001, 1, HeadA, "completed", "success")) });
        scene.Route($"{R}/actions/runs/9001", () => Run(9001, 1, HeadA, "completed", "success"));
        scene.Route($"{R}/actions/runs/9001/attempts/1/jobs?per_page=100", () => new JsonObject { ["total_count"] = 2, ["jobs"] = new JsonArray(Job(11, 9001, 1, "build", HeadA, "completed", "success"), Job(12, 9001, 1, "test", HeadA, "completed", "success")) });

        var with = Decide(await Read(scene));

        Assert.Equal((HostedFact.Unknown, PrChecksReason.RuleNotUnderstood), (with.State, with.Reason));
        Assert.All(with.Required, r => Assert.True(r.Holds));

        // Without that rule the same answers are a pass: it is the rule alone that withholds it.
        scene.Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray(Requires(("build", 15368), ("test", null))));
        var without = Decide(await Read(scene));
        Assert.Equal((HostedFact.Passing, PrChecksReason.AllRequiredPassed), (without.State, without.Reason));
    }

    [Theory]
    [InlineData("test\u200b")]
    [InlineData("test ")]
    public async Task A_check_whose_name_differs_from_the_required_one_only_by_what_the_reader_takes_out_does_not_meet_it(string name)
    {
        // GitHub compares the names of required checks as they are. The reader takes out what can't be seen and what
        // is at the ends, so by the time a name is shown here "test\u200b" and "test " are both "test". Beside the
        // name it hands over the digest of the name as GitHub gave it, and it is by that the check is known not to be
        // the "test" that is required.
        var scene = Scene();
        scene.Route($"{R}/commits/{HeadA}/check-runs?per_page=100&filter=all", () => new JsonObject { ["total_count"] = 2, ["check_runs"] = new JsonArray(CheckRun(11, "build", HeadA, "completed", "success"), CheckRun(12, name, HeadA, "completed", "success")) });
        scene.Route($"{R}/actions/runs?head_sha={HeadA}&per_page=100", () => new JsonObject { ["total_count"] = 1, ["workflow_runs"] = new JsonArray(Run(9001, 1, HeadA, "completed", "success")) });
        scene.Route($"{R}/actions/runs/9001", () => Run(9001, 1, HeadA, "completed", "success"));
        scene.Route($"{R}/actions/runs/9001/attempts/1/jobs?per_page=100", () => new JsonObject { ["total_count"] = 2, ["jobs"] = new JsonArray(Job(11, 9001, 1, "build", HeadA, "completed", "success"), Job(12, 9001, 1, name, HeadA, "completed", "success")) });

        var reading = await Read(scene);
        var decision = Decide(reading);

        Assert.Equal("test", reading.Observation!.CheckRuns.Single(c => c.Id == "12").Name);
        Assert.Equal((HostedFact.Unknown, PrChecksReason.Required(PrCheckState.NameUnknown)), (decision.State, decision.Reason));
        Assert.Equal((PrCheckState.NameUnknown, false), (decision.Required.Single(r => r.Name == "test").State, decision.Required.Single(r => r.Name == "test").Holds));
        // The requirement written with the very same letters is met by it.
        scene.Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray(Requires(("build", 15368), (name, null))));
        Assert.Equal(HostedFact.Passing, Decide(await Read(scene)).State);
    }
}
