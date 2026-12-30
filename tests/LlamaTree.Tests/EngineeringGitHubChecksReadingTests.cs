using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.ChecksCase;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// What a reading says beside what it said before, gone by: a name is the one required only letter for letter, the
/// order of runs and of an app's check runs is the reading's own, a run GitHub could not start is a failure of how
/// the checks are set up, who a check the project expects has to come from is the list's to say, and a reading
/// names the link it is of.
/// </summary>
public class EngineeringGitHubChecksReadingTests
{
    private const string Done = PrCheckStatus.Completed, Ok = PrConclusion.Success, Bad = PrConclusion.Failure, Hidden = "test\u200b";

    private static void Is(PrChecksDecision d, string hosted, string reason) => Assert.True((hosted, reason) == (d.State, d.Reason), $"{d.State} ({string.Join(", ", d.Reasons)}): {d.Why}");

    private static ChecksCase Ran(string? given = null) => new ChecksCase().Run("9001", 1, Done, Ok).Check("11", "test", Done, Ok, Actions, ActionsApp, "9001", 1, given: given);

    // ---- names ----

    [Fact]
    public void A_check_whose_name_only_shows_like_the_required_one_never_meets_it()
    {
        var nameUnknown = PrChecksReason.Required(PrCheckState.NameUnknown);

        // The same letters: met.
        Is(Ran().HostRequires("test").Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Is(Ran().ProjectExpects("test").Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // GitHub named the check with a letter that does not show: it shows as "test", and is not the "test" that is required.
        foreach (var given in new[] { Hidden, "test ", " test", "te\u200dst", "test\u00a0" })
        {
            var d = Ran(given).HostRequires("test").Decide();
            Is(d, HostedFact.Unknown, nameUnknown);
            var r = d.Requirement("test");
            Assert.Equal((PrCheckState.NameUnknown, false, 0, 1), (r.State, r.Holds, r.Checks.Count, r.Other.Count));
            Assert.False(string.IsNullOrWhiteSpace(r.Why));
            Is(Ran(given).ProjectExpects("test").Decide(), HostedFact.Unknown, nameUnknown);
            Is(Ran(given).HostRequires("test", ActionsApp).Decide(), HostedFact.Unknown, nameUnknown);
        }
        // The other way about: the requirement has the hidden letter, and the check has not.
        Is(Ran().HostRequires("test", given: Hidden).Decide(), HostedFact.Unknown, nameUnknown);
        // Both have it: they are the same name of GitHub's, whatever it shows as.
        Is(Ran(Hidden).HostRequires("test", given: Hidden).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // No rule of a person's lets a look-alike through.
        Is(Ran(Hidden).HostRequires("test").Decide(new(SkippedSatisfiesHost: true, NeutralSatisfiesHost: true, AcceptedProducers: [PrChecksRules.OwnWorkflows, "app:" + ActionsApp])), HostedFact.Unknown, nameUnknown);
    }

    [Fact]
    public void A_look_alike_beside_the_real_check_is_another_check_and_is_left_aside()
    {
        // The real one failed; a job named to show like it passed.
        var c = new ChecksCase().Run("9001", 1, Done, Bad).Job("11", "test", "9001", 1, Done, Bad).Check("12", "test", Done, Ok, Actions, ActionsApp, "9001", 1, given: Hidden).HostRequires("test");

        var d = c.Decide();

        Is(d, HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
        Assert.Equal(2, d.Checks.Count(x => x.Name == "test"));
        Assert.Equal(2, d.Checks.Select(x => x.Key).Distinct().Count());
        var r = d.Requirement("test");
        Assert.Equal((1, 1), (r.Checks.Count, r.Other.Count));
        Assert.Equal(PrCheckState.Failed, d.Checks.Single(x => x.Key == r.Checks[0]).State);
        // The real one passed and the look-alike failed: the look-alike is not the required check, and does not fail it.
        var other = new ChecksCase().Run("9001", 1, Done, Bad).Job("11", "test", "9001", 1, Done, Ok).Check("12", "test", Done, Bad, Actions, ActionsApp, "9001", 1, given: Hidden).HostRequires("test").Decide();
        Is(other, HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Assert.Contains(other.Notes, n => n.Contains("test"));
        // Two requirements that show alike are two requirements.
        var two = new ChecksCase().Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, Ok).HostRequires("test").HostRequires("test", given: Hidden).Decide();
        Assert.Equal([PrCheckState.NameUnknown, PrCheckState.Passed], two.Required.Select(x => x.State).Order(StringComparer.Ordinal));
        Assert.NotEqual(HostedFact.Passing, two.State);
    }

    [Fact]
    public void A_reading_kept_from_before_names_were_told_apart_is_not_known_and_never_a_pass()
    {
        var kept = new ChecksCase { Digests = false }.Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, Ok);

        Is(kept.HostRequires("test").Decide(), HostedFact.Unknown, PrChecksReason.Required(PrCheckState.NameUnknown));
        var project = new ChecksCase { Digests = false }.Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, Ok).ProjectExpects("test").Decide();
        Is(project, HostedFact.Unknown, PrChecksReason.Required(PrCheckState.NameUnknown));
        // Only the check's is missing, or only the requirement's: the same.
        var ask = Ran().HostRequires("test").Ask();
        var o = ask.Observation!;
        Is(PullRequestChecks.Decide(ask with { Observation = o with { HostPolicy = o.HostPolicy! with { RequiredChecks = [.. o.HostPolicy.RequiredChecks.Select(c => c with { NameDigest = null })] } } }), HostedFact.Unknown, PrChecksReason.Required(PrCheckState.NameUnknown));
        // A failure in such a reading is still a failure.
        var red = new ChecksCase { Digests = false }.Run("9001", 1, Done, Bad).Job("11", "test", "9001", 1, Done, Bad).HostRequires("test").Decide();
        Assert.NotEqual(HostedFact.Passing, red.State);
    }

    // ---- order ----

    [Fact]
    public void The_order_of_runs_is_the_readings_own_and_two_halves_that_disagree_say_nothing()
    {
        static ChecksCase Two() => new ChecksCase().ProjectExpects("test").Run("9001", 1, Done, Bad).Job("11", "test", "9001", 1, Done, Bad).Run("9002", 1, Done, Ok).Job("31", "test", "9002", 1, Done, Ok);

        // Said by the snapshot's own goes, with nothing handed over beside.
        var ask = Two().Ordered("9001", 4).Ordered("9002", 5).Ask();
        Is(PullRequestChecks.Decide(ask), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // Said only by what was read beside the snapshot (a snapshot kept from before it said): gone by too.
        var beside = ask with { Snapshot = Two().Snapshot() };
        Assert.All(beside.Snapshot!.Attempts, a => Assert.Null(a.RunNumber));
        Is(PullRequestChecks.Decide(beside), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // The two say different things of a run: which is later is not known.
        var o = ask.Observation!;
        var torn = ask with { Observation = o with { Runs = [.. o.Runs.Select(r => r.RunId == "9001" ? r with { RunNumber = 9 } : r)] } };
        Assert.Equal(PrCheckState.Mixed, PullRequestChecks.Decide(torn).Named("test").State);
        // Nothing takes an order from anywhere else: the ask has no place for one.
        Assert.DoesNotContain(typeof(PrChecksAsk).GetProperties(), p => p.Name == "RunOrder");
    }

    [Fact]
    public void Of_an_apps_check_runs_under_one_name_with_no_run_the_one_begun_last_stands_where_when_each_began_is_known()
    {
        static ChecksCase Two(int? first, int? second, string a = Bad, string b = Ok) => new ChecksCase().HostRequires("scan", OtherApp)
            .Check("50", "scan", Done, a, started: first).Check("51", "scan", Done, b, started: second);

        // Known: the later is what it came to, and the earlier is history that is said.
        var d = Two(1, 5).Decide();
        Is(d, HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Assert.Equal(("51", true), (d.Named("scan").Standing!.Id, d.Named("scan").FailedBefore));
        Is(Two(5, 1).Decide(), HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
        Is(Two(1, 5, Ok, Bad).Decide(), HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
        // Not known for one of them, or the same moment: both stand, and they differ.
        Assert.Equal(PrCheckState.Mixed, Two(1, null).Decide().Named("scan").State);
        Assert.Equal(PrCheckState.Mixed, Two(null, null).Decide().Named("scan").State);
        Assert.Equal(PrCheckState.Mixed, Two(3, 3).Decide().Named("scan").State);
        // In whatever order they were handed over.
        var back = new ChecksCase().HostRequires("scan", OtherApp).Check("51", "scan", Done, Ok, started: 5).Check("50", "scan", Done, Bad, started: 1).Decide();
        Assert.Equal("51", back.Named("scan").Standing!.Id);
    }

    [Fact]
    public void Work_an_app_has_queued_is_that_apps_by_its_number_where_the_reading_has_it()
    {
        static ChecksCase Other() => new ChecksCase().Check("50", "scan", Done, Ok).HostRequires("scan", OtherApp);

        // The same app by number, under a name that is not the check's producer's: its queued work takes the check's result with it.
        Is(Other().Suite("601", PrCheckStatus.Queued, null, app: "renamed-ci", appId: OtherApp).Decide(), HostedFact.Pending, PrChecksReason.Required(PrCheckState.Rerunning));
        // The same name and another number: another app's.
        Is(Other().Suite("601", PrCheckStatus.Queued, null, app: OtherCi, appId: "78").Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // No number read: the name is what there is.
        Is(Other().Suite("601", PrCheckStatus.Queued, null, app: OtherCi).Decide(), HostedFact.Pending, PrChecksReason.Required(PrCheckState.Rerunning));
    }

    // ---- a run GitHub could not start ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_run_GitHub_could_not_start_is_a_failure_of_how_the_checks_are_set_up_and_never_a_pass(bool lenient)
    {
        var rules = lenient ? new PrChecksRules(SkippedSatisfiesHost: true, NeutralSatisfiesHost: true) : null;
        // The check itself says it.
        var c = new ChecksCase().Run("9001", 1, Done, PrConclusion.StartupFailure).Job("11", "test", "9001", 1, Done, PrConclusion.StartupFailure).HostRequires("test");
        var ask = c.Ask(rules: rules);
        var d = PullRequestChecks.Decide(ask);
        Is(d, HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
        Assert.Equal((PrCheckState.Failed, PrConclusion.StartupFailure), (d.Named("test").State, d.Named("test").RunConclusion));
        var f = PullRequestTriage.Sort(new(d, ask.Observation)).Failures.Single();
        Assert.Equal((PrFailureKind.Configuration, false, PrRepairHold.Kind), (f.Kind, f.Eligible, f.Hold));
        Assert.Contains(PrTriageEvidence.RunStartupFailure, f.Evidence);

        // Only the run says it, and its job says it failed: the same.
        var byRun = new ChecksCase().Run("9001", 1, Done, PrConclusion.StartupFailure).Job("11", "test", "9001", 1, Done, Bad).HostRequires("test");
        var g = PullRequestTriage.Sort(new(byRun.Decide(rules), byRun.Ask().Observation)).Failures.Single();
        Assert.Equal(PrFailureKind.Configuration, g.Kind);

        // The run has no job at all: what is required is not there, and why is said beside.
        var none = new ChecksCase().Run("9001", 1, Done, PrConclusion.StartupFailure).HostRequires("test").Decide(rules);
        Is(none, HostedFact.Unknown, PrChecksReason.Required(PrCheckState.Missing));
        Assert.Contains(none.Notes, n => n.Contains("could not start"));
        // A startup failure in an earlier go is a failure before, like any other.
        var again = new ChecksCase().Run("9001", 2, Done, Ok).Job("11", "test", "9001", 1, Done, PrConclusion.StartupFailure).Job("21", "test", "9001", 2, Done, Ok).HostRequires("test").Decide(rules);
        Assert.Equal((PrCheckState.Passed, true), (again.Named("test").State, again.Named("test").FailedBefore));
    }

    [Fact]
    public void Every_conclusion_a_reading_can_have_comes_to_a_state_and_only_success_to_passed()
    {
        foreach (var conclusion in PrConclusion.All)
        {
            var d = new ChecksCase().Run("9001", 1, Done, conclusion).Job("11", "test", "9001", 1, Done, conclusion).HostRequires("test").Decide();
            Assert.Contains(d.Named("test").State, PrCheckState.All);
            Assert.Equal(conclusion == PrConclusion.Success, d.Named("test").State == PrCheckState.Passed);
            // A skipped check meets what GitHub alone requires, as on GitHub, and stays "skipped".
            Assert.Equal(conclusion is PrConclusion.Success or PrConclusion.Skipped, d.State == HostedFact.Passing);
        }
    }

    // ---- who a check the project expects has to come from ----

    [Fact]
    public void Who_a_check_the_project_expects_has_to_come_from_is_what_the_list_says_of_that_check()
    {
        var unknown = PrChecksReason.Required(PrCheckState.ProducerUnknown);
        static ChecksCase Job() => new ChecksCase().Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, Ok);
        static ChecksCase App() => new ChecksCase().Check("50", "test", Done, Ok);
        static ChecksCase Status() => new ChecksCase().Status("501", "test", Done, Ok);

        Is(Job().ProjectExpectsFrom("test", PrProjectList.Workflows).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Is(App().ProjectExpectsFrom("test", "app:" + OtherApp).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Is(Status().ProjectExpectsFrom("test", "user:3001").Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // Said to be one, and it is another.
        Is(Job().ProjectExpectsFrom("test", "app:" + OtherApp).Decide(), HostedFact.Unknown, unknown);
        Is(App().ProjectExpectsFrom("test", PrProjectList.Workflows).Decide(), HostedFact.Unknown, unknown);
        Is(App().ProjectExpectsFrom("test", "app:78").Decide(), HostedFact.Unknown, unknown);
        Is(Status().ProjectExpectsFrom("test", "user:3002").Decide(), HostedFact.Unknown, unknown);
        // What the list says of the check stands over what is accepted in general, both ways.
        Is(App().ProjectExpectsFrom("test", PrProjectList.Workflows).Accept("app:" + OtherApp).Decide(), HostedFact.Unknown, unknown);
        Is(App().ProjectExpectsFrom("test", "app:" + OtherApp).Accept(PrChecksRules.OwnWorkflows).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        // What it says of one check is not said of another: that one is held to what is accepted in general, by default the repository's own workflows.
        var two = new ChecksCase().Check("50", "scan", Done, Ok).Check("51", "lint", Done, Ok).ProjectExpectsFrom("scan", "app:" + OtherApp).ProjectExpects("lint").Decide();
        Assert.Equal((PrCheckState.Passed, PrCheckState.ProducerUnknown), (two.Requirement("scan").State, two.Requirement("lint").State));
        // And the decision is of what the list says.
        Assert.NotEqual(Job().ProjectExpects("test").Decide().Binding, Job().ProjectExpectsFrom("test", PrProjectList.Workflows).Decide().Binding);
    }

    [Fact]
    public void A_list_of_the_projects_that_is_not_whole_is_not_gone_by_and_nothing_is_said_to_have_passed()
    {
        // As the reader hands it over: the list is not in the reading, and its source says why.
        static ChecksCase Broken() => new ChecksCase { ProjectStatus = new(PrSource.ProjectList, PrSourceState.Unsupported, "invalidList", "The project's list of the checks it expects is not gone by.") }
            .Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, Ok);

        var d = Broken().Decide();
        Is(d, HostedFact.Unknown, PrChecksReason.ProjectListInvalid);
        Assert.Equal(PrSideState.Unknown, d.Project);
        Assert.Equal(PrRequiredBy.Unknown, d.Named("test").RequiredBy);
        // Everything GitHub requires passing does not make it a pass.
        var host = Broken().HostRequires("test").Decide();
        Assert.Equal(HostedFact.Unknown, host.State);
        Assert.Contains(PrChecksReason.ProjectListInvalid, host.Reasons);
        // A failure of what GitHub requires is still a failure.
        var red = new ChecksCase { ProjectStatus = new(PrSource.ProjectList, PrSourceState.Unsupported, "invalidList", "No.") }.Run("9001", 1, Done, Bad).Job("11", "test", "9001", 1, Done, Bad).HostRequires("test").Decide();
        Is(red, HostedFact.Failing, PrChecksReason.Required(PrCheckState.Failed));
    }

    // ---- the link a reading is of ----

    [Fact]
    public void A_reading_that_names_its_link_is_held_to_it_with_no_link_handed_over()
    {
        var c = Ran().HostRequires("test");
        var ask = c.Ask() with { Link = null };

        // The reading says it is of the snapshot's link: gone by.
        var d = PullRequestChecks.Decide(ask);
        Is(d, HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Assert.True(PullRequestChecks.StillOf(d, ask));
        // With the link handed over too it has to be that one, and the pull request its.
        Assert.Equal(HostedFact.Passing, PullRequestChecks.Decide(ask with { Link = PrScene.Link }).State);
        Is(PullRequestChecks.Decide(ask with { Link = PrScene.Link with { Number = 8 } }), HostedFact.Unknown, PrChecksReason.ObservationMismatch);
        // Of another link, or of none with none handed over: not gone by.
        Is(PullRequestChecks.Decide(ask with { Observation = ask.Observation! with { Link = (PrScene.Link with { Number = 8 }).Fingerprint } }), HostedFact.Unknown, PrChecksReason.ObservationMismatch);
        Is(PullRequestChecks.Decide(ask with { Observation = ask.Observation! with { Link = null } }), HostedFact.Unknown, PrChecksReason.ObservationMismatch);
    }
}
