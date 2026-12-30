using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>
/// What the review found of the scenarios and evidence a run refers to: who may approve what after whom, an approval
/// by someone who then writes, evidence held to the commit and the go it is of, and what a run keeps of a command.
/// </summary>
public class EngineeringApplicationReviewTests
{
    private const string Designer = "worker:designer", Adjacent = "booking.adjacent";

    private static async Task<EngineeringCoordinator> RunAsync(bool approved = true)
    {
        var run = new EngineeringCoordinator(NewRun(), Scheduler());
        Ok(await run.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
        if (approved) Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, 0, Scenario())));
        return run;
    }

    private static RecordAppEvidence Seen(EngineeringRun run, string request, params AppEvidenceRef[] evidence) => new(request, ReferenceActor.Host, run.PlanRevision, evidence[0].AttemptId, evidence);

    private static AppEvidenceRef Another(EngineeringRun run, int n, Func<AppEvidence, AppEvidence>? change = null) =>
        Evidence(run, e => (change ?? (x => x))(e with { EvidenceId = "app-evidence-" + n, InvocationId = "invocation-" + n }));

    private static string Commit => FactFixtures.Evidence().Commit;

    [Fact]
    public async Task A_test_designer_neither_replaces_what_the_owner_approved_nor_makes_anything_optional()
    {
        await using var run = await RunAsync();   // the owner approved booking.overlap, version 1, required

        // Version 2 of the owner's scenario, by someone who designs tests: not as optional, and not at all.
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-2", Designer, 1, Scenario(s => (s with { Version = 2, Required = false }).Approve(AppAuthorityRole.TestDesigner, "approval-2")))));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-2", Designer, 1, Scenario(s => (s with { Version = 2 }).Approve(AppAuthorityRole.TestDesigner, "approval-2")))));
        var held = Assert.Single(EngineeringReferences.Approved(run.Run));
        Assert.Equal((1, true, ReferenceActor.Person), (held.Version, held.Required, held.By));

        // A scenario of the designer's own: a later version of it is the designer's to approve, but never one that asks for less.
        Ok(await run.SendAsync(new ApproveScenario("approve-3", Designer, 1, Scenario(s => (s with { Id = Adjacent }).Approve(AppAuthorityRole.TestDesigner, "approval-3")))));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-4", Designer, 2, Scenario(s => (s with { Id = Adjacent, Version = 2, Required = false }).Approve(AppAuthorityRole.TestDesigner, "approval-4")))));
        Ok(await run.SendAsync(new ApproveScenario("approve-4", Designer, 2, Scenario(s => (s with { Id = Adjacent, Version = 2, TimeoutSeconds = 60 }).Approve(AppAuthorityRole.TestDesigner, "approval-4")))));
        // Required is made optional by the person, and by nobody else.
        Ok(await run.SendAsync(new ApproveScenario("approve-5", ReferenceActor.Person, 3, Scenario(s => (s with { Id = Adjacent, Version = 3, Required = false }).Approve(AppAuthorityRole.Owner, "approval-5")))));
        Assert.Equal([(Adjacent, 3, false), ("booking.overlap", 1, true)], EngineeringReferences.Approved(run.Run).Select(s => (s.Id, s.Version, s.Required)).Order());
    }

    [Fact]
    public async Task An_approval_stops_counting_when_whoever_gave_it_goes_on_to_write_the_change()
    {
        await using var run = await RunAsync(approved: false);
        var designed = Scenario(s => s.Approve(AppAuthorityRole.TestDesigner, "approval-2"));
        Ok(await run.SendAsync(new ApproveScenario("approve-1", Designer, 0, designed)));
        Ok(await run.SendAsync(Seen(run.Run, "seen-1", Evidence(run.Run))));
        var approval = Assert.Single(EngineeringReferences.Approved(run.Run));
        Assert.Equal((Designer, false), (approval.By, EngineeringReferences.Voided(run.Run, approval)));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit));

        // The designer is given a go at writing the change. From then on its approval is the writer's own, which is no approval.
        run.Run.Attempts.Add(new EngineeringAttempt { AttemptId = "designer-writes", TaskId = Go(run.Run).TaskId, WorkerId = "designer", RoleId = "writer", Number = 9, Status = AttemptStatus.Failed });
        Assert.True(EngineeringReferences.Voided(run.Run, EngineeringReferences.Approved(run.Run).Single()));
        // What it required is still required, and nothing shows it: not what was seen before, and nothing seen now.
        Assert.Equal("booking.overlap", Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit)).Id);
        Refused(EngineeringReferences.UnapprovedScenario, await run.SendAsync(Seen(run.Run, "seen-2", Another(run.Run, 2))));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-2", Designer, 1, designed)));

        // The owner approves the very same scenario: it counts again, and so does what was seen of it.
        Ok(await run.SendAsync(new ApproveScenario("approve-3", ReferenceActor.Person, 1, Scenario())));
        Assert.False(EngineeringReferences.Voided(run.Run, EngineeringReferences.Approved(run.Run).Single()));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit));
    }

    [Fact]
    public async Task Evidence_is_of_the_commit_its_go_stands_at_and_a_new_go_needs_a_new_observation()
    {
        await using var run = await RunAsync();
        var first = Go(run.Run);
        var seen = Evidence(run.Run);

        // The go has no commit of its own yet, or stands at another: what was seen is of something else.
        (first.FrozenCommit, first.OutputCommit) = (null, null);
        Refused(EngineeringReferences.InvalidReference, await run.SendAsync(Seen(run.Run, "seen-1", seen)));
        first.FrozenCommit = FactFixtures.Evidence().Base;
        Refused(EngineeringReferences.InvalidReference, await run.SendAsync(Seen(run.Run, "seen-1", seen)));
        first.FrozenCommit = Commit;
        Ok(await run.SendAsync(Seen(run.Run, "seen-1", seen)));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit, first.AttemptId));

        // The task is given out again, and the new go comes to the very same commit. What the go before it saw is not this go's.
        Ok(await run.SendAsync(new Fail(first.AttemptId, "The session was lost.", Transient: true)));
        var second = Go(run.Run);
        Assert.NotEqual(first.AttemptId, second.AttemptId);
        Freeze(run.Run);
        Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit));
        Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit, second.AttemptId));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit, first.AttemptId));   // of the first go it is still true
        Ok(await run.SendAsync(Seen(run.Run, "seen-2", Another(run.Run, 2))));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit));

        // Evidence of what would land is of the commit that go at landing is of.
        run.Run.Landings.Add(new EngineeringLanding { Id = "landing-1", Commit = FactFixtures.Evidence().Base });
        var landed = Another(run.Run, 3, e => e with { Purpose = CheckPurpose.Landing, LandingId = "landing-1", Target = e.Base });
        Refused(EngineeringReferences.InvalidReference, await run.SendAsync(Seen(run.Run, "seen-3", landed)));
        run.Run.Landings[^1].Commit = Commit;
        Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Landing, Commit));
        Ok(await run.SendAsync(Seen(run.Run, "seen-3", landed)));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Landing, Commit));
        // A later go at landing, at the same commit, has not been observed.
        run.Run.Landings.Add(new EngineeringLanding { Id = "landing-2", Commit = Commit });
        Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Landing, Commit));
    }

    [Fact]
    public async Task What_a_run_keeps_of_a_command_that_records_evidence_is_small_however_much_it_carried()
    {
        await using var run = await RunAsync();
        var many = Enumerable.Range(1, EngineeringReferences.MaxBatch).Select(n => Another(run.Run, n)).ToArray();
        Ok(await run.SendAsync(Seen(run.Run, "seen-many", many)));
        Assert.Equal(EngineeringReferences.MaxBatch, run.Run.References!.Evidence.Count);

        var receipt = run.Run.Receipt(ReferenceActor.Host, "seen-many")!;
        Assert.InRange(receipt.Body.Length, 1, 400);
        Assert.DoesNotContain(many[0].Fingerprint, receipt.Body);
        // It is still the same request sent again, and still another request under the same id.
        Assert.True(Ok(await run.SendAsync(Seen(run.Run, "seen-many", many))).Replayed);
        Refused("request_reused", await run.SendAsync(Seen(run.Run, "seen-many", many[..^1])));
    }

    [Fact]
    public async Task A_command_about_references_keeps_nothing_in_a_credentials_shape_and_does_not_say_it_back()
    {
        await using var run = await RunAsync();
        Ok(await run.SendAsync(new LinkPullRequest("link-1", ReferenceActor.Person, 1, FactFixtures.Intent().Link)));
        const string token = "ghp_0123456789abcdefghijklmnopqrstuvwxyzAB";
        var (child, _) = ChildRef.Of(FactFixtures.Intent());
        child!.ChildRunId = token;
        var seen = Evidence(run.Run);
        seen.EvidenceId = "x_" + token;

        foreach (var refused in new[]
                 {
                     await run.SendAsync(new LinkChild("child-1", ReferenceActor.Host, child)), await run.SendAsync(Seen(run.Run, "seen-1", seen)),
                     await run.SendAsync(new ChildOutcome("outcome-1", ReferenceActor.Host, token, "intent-1", RepairOutcome.Started)),
                 })
        {
            Refused(EngineeringReferences.InvalidReference, refused);
            Assert.DoesNotContain(token, refused.Message);
        }
        Assert.DoesNotContain(token, System.Text.Json.JsonSerializer.Serialize(run.Run, EngineeringRun.Json));
    }
}
