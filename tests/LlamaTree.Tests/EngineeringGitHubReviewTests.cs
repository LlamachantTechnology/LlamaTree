using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>What the review found of a run's link to its pull request: it is not taken away from under a repair that is outstanding, and a run that was stopped can still be unlinked.</summary>
public class EngineeringGitHubReviewTests
{
    private static readonly string Link = FactFixtures.Intent().Link;

    [Fact]
    public async Task A_link_is_not_changed_under_an_outstanding_repair_and_a_stopped_run_can_be_unlinked()
    {
        await using var run = new EngineeringCoordinator(NewRun(), Scheduler());
        Ok(await run.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
        Ok(await run.SendAsync(new LinkPullRequest("link-1", ReferenceActor.Person, 0, Link)));
        var (child, problem) = ChildRef.Of(FactFixtures.Intent());
        Assert.True(child != null, problem);
        Ok(await run.SendAsync(new LinkChild("child-1", ReferenceActor.Host, child!)));
        var pending = FactFixtures.Link(FactFixtures.PendingLink).Fingerprint;

        // A repair of this pull request is reserved: the link it is of stays until the repair is over, whoever asks.
        Assert.Contains(child!.ChildRunId, Refused(EngineeringReferences.RepairsOutstanding, await run.SendAsync(new LinkPullRequest("unlink-1", ReferenceActor.Person, 1, null, Replaces: Link))).Message);
        Refused(EngineeringReferences.RepairsOutstanding, await run.SendAsync(new LinkPullRequest("relink-1", ReferenceActor.Host, 1, pending, Replaces: Link)));
        Ok(await run.SendAsync(new ChildOutcome("outcome-1", ReferenceActor.Host, child.ChildRunId, child.IntentId, RepairOutcome.Started)));
        Refused(EngineeringReferences.RepairsOutstanding, await run.SendAsync(new LinkPullRequest("unlink-1", ReferenceActor.Person, 1, null, Replaces: Link)));
        Assert.Equal(Link, run.Run.References!.Link);

        // The run is stopped. Where its repair stands is still recorded, and with it over the person unlinks the run; nothing else is linked to it.
        Ok(await run.SendAsync(new Cancel()));
        Refused(EngineeringReferences.RepairsOutstanding, await run.SendAsync(new LinkPullRequest("unlink-1", ReferenceActor.Person, 1, null, Replaces: Link)));
        Ok(await run.SendAsync(new ChildOutcome("outcome-2", ReferenceActor.Host, child.ChildRunId, child.IntentId, RepairOutcome.Stopped)));
        Refused("cancelled", await run.SendAsync(new LinkPullRequest("relink-2", ReferenceActor.Person, 1, pending, Replaces: Link)));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new LinkPullRequest("unlink-1", ReferenceActor.Host, 1, null, Replaces: Link)));
        Ok(await run.SendAsync(new LinkPullRequest("unlink-1", ReferenceActor.Person, 1, null, Replaces: Link)));
        Assert.Null(run.Run.References.Link);
    }
}
