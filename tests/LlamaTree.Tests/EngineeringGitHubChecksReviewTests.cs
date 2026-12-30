using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.ChecksCase;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// What the review of deciding from a pull request's checks found: a name alone is not who made a check, a newer
/// run that has not begun takes the older one's result with it, a decision is of everything it read, and what was
/// read beside a snapshot has to be of the same pull request.
/// </summary>
public class EngineeringGitHubChecksReviewTests
{
    private const string Done = PrCheckStatus.Completed, Ok = PrConclusion.Success, Bad = PrConclusion.Failure;

    private static void Is(PrChecksDecision d, string hosted, string reason) => Assert.True((hosted, reason) == (d.State, d.Reason), $"{d.State} ({string.Join(", ", d.Reasons)}): {d.Why}");

    private static ChecksCase Green() => new ChecksCase().Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, Ok).ProjectExpects("test");

    // ---- 1: a name the project expects, and who reports under it ----

    [Fact]
    public void A_name_the_project_expects_is_met_only_by_one_producer_the_person_accepts()
    {
        // The real job is not there, and another app reports under its name, green.
        var d = new ChecksCase().Check("50", "test", Done, Ok).ProjectExpects("test").Decide();
        Is(d, HostedFact.Unknown, PrChecksReason.Required(PrCheckState.ProducerUnknown));
        var required = d.Requirement("test");
        Assert.Equal((PrCheckState.ProducerUnknown, false), (required.State, required.Holds));
        Assert.Empty(required.Checks);
        Assert.Equal([d.Named("test").Key], required.Other);

        // The repository's own workflow's job is what is meant by default.
        Is(Green().Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // A job said to be of a run that was not read for this head is not known to be the repository's own.
        Is(new ChecksCase().Job("11", "test", "9777", 1, Done, Ok).ProjectExpects("test").Decide(), HostedFact.Unknown, PrChecksReason.Required(PrCheckState.ProducerUnknown));

        // The person accepts the other app: then its check is the one.
        Is(new ChecksCase().Check("50", "test", Done, Ok).ProjectExpects("test").Accept("app:" + OtherApp).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // Accepting one app says nothing of the workflows' own jobs unless they are named too.
        Is(Green().Accept("app:" + OtherApp).Decide(), HostedFact.Unknown, PrChecksReason.Required(PrCheckState.ProducerUnknown));
        Is(Green().Accept("app:" + OtherApp, PrChecksRules.OwnWorkflows).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // A commit status is met by whoever the person accepts, and by nobody else.
        Is(new ChecksCase().Status("501", "test", Done, Ok).ProjectExpects("test").Decide(), HostedFact.Unknown, PrChecksReason.Required(PrCheckState.ProducerUnknown));
        Is(new ChecksCase().Status("501", "test", Done, Ok).ProjectExpects("test").Accept("user:3001").Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Is(new ChecksCase().Status("501", "test", Done, Ok).ProjectExpects("test").Accept("user:3002").Decide(), HostedFact.Unknown, PrChecksReason.Required(PrCheckState.ProducerUnknown));

        // Two producers under one name, both green, both accepted: which is meant isn't said, and it is not a pass.
        d = Green().Check("50", "test", Done, Ok).Accept("app:" + OtherApp, PrChecksRules.OwnWorkflows).Decide();
        Is(d, HostedFact.Unknown, PrChecksReason.Required(PrCheckState.Mixed));
        Assert.Equal(2, d.Requirement("test").Checks.Count);
    }

    [Fact]
    public void What_GitHub_requires_by_name_alone_is_met_by_any_app_as_GitHub_has_it_and_that_is_said()
    {
        var d = new ChecksCase().Check("50", "test", Done, Ok).HostRequires("test").Decide();

        Is(d, HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Assert.Contains(d.Notes, n => n.Contains("any app") && n.Contains("test"));
        // The same name expected by the project as well is held to the project's rule.
        d = new ChecksCase().Check("50", "test", Done, Ok).HostRequires("test").ProjectExpects("test").Decide();
        Is(d, HostedFact.Unknown, PrChecksReason.Required(PrCheckState.ProducerUnknown));
        Assert.Equal(PrRequiredBy.Both, d.Requirement("test").RequiredBy);
    }

    // ---- 2 and 16: runs of one workflow ----

    [Fact]
    public void A_newer_run_of_the_same_workflow_that_is_not_over_takes_what_the_older_run_came_to_with_it()
    {
        // Run 9002 is queued and has no job yet: nothing under "test" is reported for it.
        var d = Green().Run("9002", 1, PrCheckStatus.Queued, null).Decide();
        Is(d, HostedFact.Pending, PrChecksReason.Required(PrCheckState.Rerunning));
        Assert.Equal((PrCheckState.Rerunning, NextAction.Wait), (d.Named("test").State, d.Next));
        // Waiting, too.
        Is(Green().Run("9002", 1, PrCheckStatus.Waiting, null).Decide(), HostedFact.Pending, PrChecksReason.Required(PrCheckState.Rerunning));
        // Known to be the later one: the same.
        Is(Green().Run("9002", 1, PrCheckStatus.Queued, null).Ordered("9001", 4).Ordered("9002", 5).Decide(), HostedFact.Pending, PrChecksReason.Required(PrCheckState.Rerunning));
        // Known to be the earlier one (a run left queued that a later one overtook): the later, finished run stands.
        Is(Green().Run("9000", 1, PrCheckStatus.Queued, null).Ordered("9000", 3).Ordered("9001", 4).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // A run of another workflow, of another event or of another commit is another thing.
        Is(Green().Run("9002", 1, PrCheckStatus.Queued, null, "Nightly").Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Is(Green().Run("9002", 1, PrCheckStatus.Queued, null, "CI", "push").Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Is(Green().Run("9002", 1, PrCheckStatus.Queued, null, commit: HeadB).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // A later run that is over and has no job of that name: the older result is not of now.
        Is(Green().Run("9002", 1, Done, Ok).Ordered("9001", 4).Ordered("9002", 5).Decide(), HostedFact.Unknown, PrChecksReason.Required(PrCheckState.OlderAttempt));
    }

    [Fact]
    public void Work_another_app_has_queued_with_no_check_yet_takes_that_apps_result_with_it()
    {
        static ChecksCase Other() => new ChecksCase().Check("50", "test", Done, Ok).HostRequires("test", OtherApp);
        Is(Other().Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);

        // The app has another suite on this head, queued, with nothing in it yet.
        var d = Other().Suite("601", PrCheckStatus.Queued, null).Decide();
        Is(d, HostedFact.Pending, PrChecksReason.Required(PrCheckState.Rerunning));
        // The suite the check itself is in, a suite that is over, one with runs in it and one of another app change nothing.
        Is(Other().Suite("600", PrCheckStatus.Queued, null).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Is(Other().Suite("601", Done, Ok).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Is(Other().Suite("601", PrCheckStatus.Queued, null, runs: 2).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Is(Other().Suite("601", PrCheckStatus.Queued, null, app: "some-other-app").Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
    }

    [Fact]
    public void Of_two_runs_of_one_workflow_the_later_stands_where_which_is_later_is_known()
    {
        static ChecksCase Two(string first, string second) => new ChecksCase().ProjectExpects("test")
            .Run("9001", 1, Done, first).Job("11", "test", "9001", 1, Done, first).Run("9002", 1, Done, second).Job("31", "test", "9002", 1, Done, second);

        // Not known: both are held, and they are not the same.
        var d = Two(Ok, Bad).Decide();
        Is(d, HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
        Assert.Equal((PrCheckState.Mixed, (PrCheckDelivery?)null), (d.Named("test").State, d.Named("test").Standing));
        Assert.Contains(d.Notes, n => n.Contains("which is the later"));

        // Known: the later one is what the check came to, and the earlier is history.
        d = Two(Ok, Bad).Ordered("9001", 4).Ordered("9002", 5).Decide();
        Is(d, HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
        Assert.Equal((PrCheckState.Failed, "31", 2), (d.Named("test").State, d.Named("test").Standing!.Id, d.Named("test").Deliveries.Count));

        d = Two(Bad, Ok).Ordered("9001", 4).Ordered("9002", 5).Decide();
        Is(d, HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Assert.Equal((PrCheckState.Passed, "31", true), (d.Named("test").State, d.Named("test").Standing!.Id, d.Named("test").FailedBefore));
        // The numbers decide, not the ids.
        d = Two(Bad, Ok).Ordered("9001", 9).Ordered("9002", 5).Decide();
        Is(d, HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
        // An order that names a run twice, differently, or leaves one out is no order.
        Assert.Equal(PrCheckState.Mixed, Two(Bad, Ok).Ordered("9001", 4).Decide().Named("test").State);
        Assert.Equal(PrCheckState.Mixed, Two(Bad, Ok).Ordered("9001", 4).Ordered("9002", 5).Ordered("9002", 3).Decide().Named("test").State);
        Assert.Equal(PrCheckState.Mixed, Two(Bad, Ok).Ordered("9001", 5).Ordered("9002", 5).Decide().Named("test").State);
    }

    // ---- 14: a go at only the jobs that failed ----

    [Fact]
    public void A_later_go_that_ended_well_without_listing_a_job_leaves_that_jobs_earlier_success_standing()
    {
        static ChecksCase Partial(string second, string build = Ok) => new ChecksCase().ProjectExpects("build", "test")
            .Run("9001", 1, Done, Bad).Job("11", "build", "9001", 1, Done, build).Job("12", "test", "9001", 1, Done, Bad)
            .Run("9001", 2, Done, second).Job("22", "test", "9001", 2, Done, second);

        var d = Partial(Ok).Decide();
        Is(d, HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        var build = d.Named("build");
        Assert.Equal((PrCheckState.Passed, "11", true), (build.State, build.Standing!.Id, build.CarriedOver));
        Assert.False(d.Named("test").CarriedOver);
        Assert.Contains(d.Notes, n => n.Contains("build") && n.Contains("earlier go"));

        // The later go did not end well: nothing is carried.
        Is(Partial(Bad).Decide(), HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
        Assert.Equal(PrCheckState.OlderAttempt, Partial(Bad).Decide().Named("build").State);
        Assert.Equal(PrCheckState.OlderAttempt, Partial(PrConclusion.Cancelled).Decide().Named("build").State);
        // Only a success is carried.
        Assert.Equal(PrCheckState.OlderAttempt, Partial(Ok, PrConclusion.Skipped).Decide().Named("build").State);
        Assert.Equal(PrCheckState.OlderAttempt, Partial(Ok, Bad).Decide().Named("build").State);
        // A run of which an earlier go was of another commit is not one run of this head.
        var moved = Partial(Ok);
        moved.Attempts[0] = moved.Attempts[0] with { Commit = HeadB };
        Assert.Equal(PrCheckState.OlderAttempt, moved.Decide().Named("build").State);
    }

    // ---- 3: what a decision is of ----

    [Fact]
    public void A_decision_is_of_everything_it_read_beside_the_snapshot_too()
    {
        static ChecksCase Case() => new ChecksCase().Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, Ok).Check("50", "scan", Done, Ok).Status("501", "ci/legacy", Done, Ok)
            .HostRequires("test", ActionsApp).HostRequires("scan", OtherApp).HostRequires("ci/legacy").Ordered("9001", 4);
        var ask = Case().Ask();
        var d = PullRequestChecks.Decide(ask);
        Is(d, HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Assert.True(PullRequestChecks.StillOf(d, Case().Ask()));

        var o = ask.Observation!;
        (string What, PrChecksAsk Ask)[] moved =
        [
            ("the app that made a check", ask with { Observation = o with { CheckRuns = [.. o.CheckRuns.Select(r => r.Id == "50" ? r with { AppId = "78" } : r)] } }),
            ("which status is the latest", ask with { Observation = o with { Statuses = [.. o.Statuses.Select(x => x with { Effective = null })] } }),
            ("work queued", ask with { Observation = o with { Suites = [new("601", HeadA, PrCheckStatus.Queued, null, OtherCi, 0)] } }),
            ("the workflow a run is of", ask with { Observation = o with { Runs = [.. o.Runs.Select(r => r with { WorkflowId = "wf-other" })] } }),
            ("the order of the runs", ask with { Observation = o with { Runs = [.. o.Runs.Select(r => r with { RunNumber = 5 })] } }),
            ("when a check began", ask with { Observation = o with { CheckRuns = [.. o.CheckRuns.Select(r => r.Id == "50" ? r with { StartedAt = At.AddMinutes(3) } : r)] } }),
            ("the name GitHub requires, letter for letter", ask with { Observation = o with { HostPolicy = o.HostPolicy! with { RequiredChecks = [.. o.HostPolicy.RequiredChecks.Select(c => c.Context == "scan" ? c with { NameDigest = PrCheck.DigestOfName("scan\u200b") } : c)] } } }),
            ("the link the reading says it is of", ask with { Observation = o with { Link = null } }),
            ("whose checks are accepted", ask with { Rules = new(AcceptedProducers: ["app:77"]) }),
            ("the link", ask with { Link = PrScene.Link with { LocalRepository = "repo-identity-2" } }),
        ];
        Assert.All(moved, m => Assert.False(PullRequestChecks.StillOf(d, m.Ask), m.What));
        Assert.Equal(moved.Length + 1, moved.Select(m => PullRequestChecks.BindingOf(m.Ask)).Append(d.Binding).Distinct().Count());
        // The same in another order is the same.
        Assert.Equal(d.Binding, PullRequestChecks.BindingOf(ask with { Observation = o with { CheckRuns = [.. o.CheckRuns.Reverse()], Runs = [.. o.Runs.Reverse()] } }));
    }

    // ---- 15: which rules are understood is the reader's to say ----

    [Fact]
    public void Whether_a_rule_on_the_branch_is_understood_is_what_the_reader_said_of_it_and_nothing_else()
    {
        // Rules the reader read and passed over: nothing is held against them here.
        var c = Green();
        foreach (var rule in new[] { "deletion", "non_fast_forward", "required_linear_history", "a_rule_of_next_year" }) c.Rule(rule);
        Is(c.Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);

        // A rule the reader does not read: it says so of the source, and that is gone by.
        c = Green();
        c.PolicyStatus = new(PrSource.Policy, PrSourceState.Unsupported, "unknownRule", "The branch has rules of kinds LlamaTree does not read (workflows).");
        var d = c.Decide();
        Is(d, HostedFact.Unknown, PrChecksReason.RuleNotUnderstood);
        Assert.Equal(PrSideState.Unknown, d.Host);
        // Not read for another reason is that.
        c = Green();
        c.PolicyStatus = new(PrSource.Policy, PrSourceState.Unsupported, "noRulesApi", "This host has no rules to read.");
        Is(c.Decide(), HostedFact.Unknown, PrChecksReason.HostPolicyUnknown);
    }

    // ---- lower: pending is said only where waiting can cure it ----

    [Fact]
    public void A_decision_that_cannot_pass_by_waiting_is_not_said_to_be_pending()
    {
        static ChecksCase Waiting() => new ChecksCase().Run("9001", 1, PrCheckStatus.InProgress, null).Job("11", "test", "9001", 1, PrCheckStatus.InProgress, null).ProjectExpects("test");
        Is(Waiting().Decide(), HostedFact.Pending, PrChecksReason.Required(PrCheckState.Pending));

        var unread = Waiting();
        unread.PolicyRead = false;
        var d = unread.Decide();
        Is(d, HostedFact.Unknown, PrChecksReason.HostPolicyUnknown);
        Assert.Equal(NextAction.Review, d.Next);
        Assert.Contains(PrChecksReason.Required(PrCheckState.Pending), d.Reasons);

        d = Waiting().Cut(PrSource.Statuses, PrSourceState.Offline).Decide();
        Is(d, HostedFact.Unknown, PrChecksReason.SourceIncomplete);
        Assert.Equal(NextAction.Refresh, d.Next);

        var list = Waiting();
        list.ProjectHanded = new(["lint"]);
        Is(list.Decide(), HostedFact.Unknown, PrChecksReason.ProjectListMismatch);
    }

    // ---- 12: what a check is known by ----

    [Fact]
    public void A_check_is_known_by_its_workflows_number_and_never_by_the_name_the_workflow_shows()
    {
        var d = Green().Decide();
        var test = d.Named("test");
        Assert.Equal(("wf-CI", PrCheckTie.Workflow, "CI"), (test.WorkflowId, test.Tie, test.Workflow));

        // The workflow's "name:" was edited: the same check.
        var renamed = new ChecksCase().Run("9001", 1, Done, Ok, "Continuous integration", workflowId: "wf-CI").Job("11", "test", "9001", 1, Done, Ok).ProjectExpects("test").Decide().Named("test");
        Assert.Equal(test.Key, renamed.Key);
        // Two workflows that show the same name are two checks.
        var two = new ChecksCase().Run("9001", 1, Done, Ok, "CI", workflowId: "801").Job("11", "test", "9001", 1, Done, Ok).Run("9002", 1, Done, Bad, "CI", workflowId: "802").Job("31", "test", "9002", 1, Done, Bad).Decide();
        Assert.Equal(2, two.Checks.Count);
        Assert.Equal(2, two.Checks.Select(c => c.Key).Distinct().Count());

        // Which workflow the run is of was not read: the check says so, and is not the tied one under another form.
        var untied = new ChecksCase().Run("9001", 1, Done, Ok, tied: false).Job("11", "test", "9001", 1, Done, Ok).ProjectExpects("test").Decide().Named("test");
        Assert.Equal((PrCheckTie.Unknown, (string?)null), (untied.Tie, untied.WorkflowId));
        Assert.NotEqual(test.Key, untied.Key);
        // Another app's check, and a commit status, are tied to no workflow.
        var other = new ChecksCase().Check("50", "scan", Done, Ok).Status("501", "ci/legacy", Done, Ok).Decide();
        Assert.All(other.Checks, c => Assert.Equal(PrCheckTie.None, c.Tie));
        // Read without the other half, the app's number isn't known, and the key is not the one with it.
        var half = PullRequestChecks.Decide(new ChecksCase().Check("50", "scan", Done, Ok).Ask(observed: false)).Named("scan");
        Assert.NotEqual(other.Named("scan").Key, half.Key);
    }
}
