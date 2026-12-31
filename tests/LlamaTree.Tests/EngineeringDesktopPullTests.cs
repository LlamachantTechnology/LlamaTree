using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

public sealed partial class EngineeringGitHubWatchTests
{
    [Theory]
    [InlineData(PrCheckState.Failed, "failing", "failing")]
    [InlineData(PrCheckState.Passed, "failing", "unknown")]
    [InlineData(PrCheckState.Rerunning, "pending", "pending")]
    [InlineData(PrCheckState.Passed, "passing", "passing")]
    [InlineData(PrCheckState.Missing, "passing", "unknown")]
    [InlineData(PrCheckState.Failed, "unknown", "unknown")]
    public void Only_the_bound_check_can_trigger_a_repair(string test, string overall, string expected) =>
        Assert.Equal(expected, DesktopPull.Grade(test, overall));

    [Fact]
    public async Task Desktop_link_is_confirmed_on_the_same_head_and_preview_off_stops_requests_and_background_work()
    {
        var path = Path.Combine(data.Path, EngineeringFeature.FileName);
        var run = EngineeringDecisionTests.Finished(1);
        run.RepoIdentity = repo.Root;
        var store = new EngineeringStore(data.Path);
        var settings = new WorkflowOptions(store, repo.Root);
        await using var c = new EngineeringCoordinator(run, new EngineeringScheduler());
        using var client = new GitHubClient(scene.GitHub, credentials, clock);
        using var desktop = new DesktopPull(store, c, client, clock);
        const string url = "https://github.com/up/repo/pull/7";
        await Assert.ThrowsAsync<ArgumentException>(() => desktop.LookupAsync(url));
        await desktop.PollAsync();
        Assert.Empty(scene.GitHub.Seen);
        File.WriteAllText(path, """{"preview":true}""");
        await Assert.ThrowsAsync<ArgumentException>(() => desktop.LookupAsync(url));
        Assert.Empty(scene.GitHub.Seen);
        settings.Set(settings.Get(), true, false);
        var shown = await desktop.LookupAsync(url);
        Assert.Contains("up/repo", string.Join(" ", shown.Lines));
        Assert.Null(c.Run.References?.Link);
        scene.Head = PrScene.HeadC;
        await Assert.ThrowsAsync<ArgumentException>(() => desktop.LinkAsync(shown));
        Assert.Null(c.Run.References?.Link);
        scene.Head = GitHubSamples.HeadA;
        var current = await desktop.LookupAsync(url);
        await desktop.LinkAsync(current);
        Assert.Equal(current.Link.Fingerprint, c.Run.References!.Link);
        Assert.Equal(PrPolicy.Observe, LinkedRepairs.JournalFor(store, repo.Root).Read().State.Watch(current.Link.Fingerprint)!.Policy);
        var read = await desktop.RefreshAsync();
        Assert.Equal(current.Head, read.Snapshot!.Head);
        Assert.NotNull(c.Run.Workflows.Reading);
        Assert.NotEmpty(scene.GitHub.Seen);
        desktop.Pause(false);
        Assert.Equal(WatchState.Paused, LinkedRepairs.JournalFor(store, repo.Root).Read().State.Watch(current.Link.Fingerprint)!.State);
        desktop.Pause(true);
        Assert.Equal(WatchState.Watching, LinkedRepairs.JournalFor(store, repo.Root).Read().State.Watch(current.Link.Fingerprint)!.State);
        var gate = new WorkflowActions(data.Path, new WorkflowPreviews(clock));
        var app = new EngineeringRuns(data.Path);
        var count = scene.GitHub.Seen.Count;
        foreach (string kind in new[] { "push", "createDraft", "reply", "retry", "grant" })
        {
            var msg = System.Text.Json.JsonSerializer.SerializeToElement(new { actor = "person",
                id = c.Run.LeadSessionId, run = c.Run.RunId, version = c.Run.Version, action = kind, preview = "fabricated", shown = new { } });
            await Assert.ThrowsAsync<ArgumentException>(() => desktop.RequestAsync(app, gate, "engineering.pr.confirm", msg));
            Assert.Equal(count, scene.GitHub.Seen.Count);
        }
        foreach (var operation in new[] { "checkRepair", "assessRepair" })
        {
            var msg = System.Text.Json.JsonSerializer.SerializeToElement(new { check = "Build" });
            var rejected = await Assert.ThrowsAsync<ArgumentException>(() => desktop.RequestAsync(app, gate, "engineering.pr." + operation, msg));
            Assert.Contains("child", rejected.Message);
            Assert.Equal(count, scene.GitHub.Seen.Count);
        }
        File.WriteAllText(path, """{"preview":false}""");
        clock.Pass(TimeSpan.FromHours(1));
        await desktop.PollAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => desktop.RefreshAsync());
        Assert.Equal(count, scene.GitHub.Seen.Count);
        scene.AssertOnlyReads();
    }
}
