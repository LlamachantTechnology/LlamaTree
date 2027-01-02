using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

public sealed partial class EngineeringGitHubWatchTests
{
    [Fact]
    public async Task Desktop_rejects_unattended_GitHub_before_looking_up_a_branch_or_starting_work()
    {
        var run = EngineeringDecisionTests.Finished(1);
        run.RepoIdentity = repo.Root;
        var store = new EngineeringStore(data.Path);
        File.WriteAllText(Path.Combine(data.Path, EngineeringFeature.FileName), """{"preview":true}""");
        var options = new WorkflowOptions(store, repo.Root);
        options.Set(options.Get(), true, false);
        await using var c = new EngineeringCoordinator(run, new EngineeringScheduler());
        using var desktop = new DesktopPull(store, c, new GitHubClient(scene.GitHub, credentials, clock), clock);
        var gate = new WorkflowActions(data.Path, new WorkflowPreviews(clock));
        var why = await Assert.ThrowsAsync<ArgumentException>(() => desktop.RequestAsync(new EngineeringRuns(data.Path), gate,
            "engineering.pr.plan", System.Text.Json.JsonSerializer.SerializeToElement(new { action = "grant" })));
        Assert.Contains("Git account", why.Message);
        Assert.Contains("recreated", why.Message);
        Assert.Empty(scene.GitHub.Seen);
        Assert.Null(c.Run.References?.Link);
    }

    [Theory]
    [InlineData(PrCheckState.Failed, "failing", "failing")]
    [InlineData(PrCheckState.Passed, "failing", "unknown")]
    [InlineData(PrCheckState.Rerunning, "pending", "pending")]
    [InlineData(PrCheckState.Passed, "passing", "passing")]
    [InlineData(PrCheckState.Missing, "passing", "unknown")]
    [InlineData(PrCheckState.Failed, "unknown", "unknown")]
    public void Only_the_bound_check_can_trigger_a_repair(string test, string overall, string expected) =>
        Assert.Equal(expected, DesktopPull.Grade(test, overall));

    [Theory]
    [InlineData("stop")]
    [InlineData("revoke")]
    public async Task Desktop_stop_commits_the_fence_and_clears_the_live_reading(string action)
    {
        var run = EngineeringDecisionTests.Finished(1);
        run.RepoIdentity = repo.Root;
        var store = new EngineeringStore(data.Path);
        File.WriteAllText(Path.Combine(data.Path, EngineeringFeature.FileName), """{"preview":true}""");
        var options = new WorkflowOptions(store, repo.Root);
        options.Set(options.Get(), true, false);
        await using var c = new EngineeringCoordinator(run, new EngineeringScheduler());
        using var desktop = new DesktopPull(store, c, new GitHubClient(scene.GitHub, credentials, clock), clock);
        var shown = await desktop.LookupAsync("https://github.com/up/repo/pull/7");
        await desktop.LinkAsync(shown);
        await desktop.RefreshAsync();
        Assert.NotNull(c.Run.Workflows.Reading);
        var count = scene.GitHub.Seen.Count;
        var result = await desktop.RequestAsync(new EngineeringRuns(data.Path), new WorkflowActions(data.Path, new WorkflowPreviews(clock)),
            "engineering.pr." + action, default);
        var entry = LinkedRepairs.JournalFor(store, repo.Root).Read().State.Watch(shown.Link.Fingerprint)!;
        Assert.Equal(WatchState.Stopped, entry.State);
        Assert.Equal(ReferenceActor.Person, entry.By);
        Assert.Null(c.Run.Workflows.Reading);
        Assert.Null(System.Text.Json.JsonSerializer.SerializeToElement(result).GetProperty("decision").GetString());
        clock.Pass(TimeSpan.FromHours(1));
        await desktop.PollAsync();
        Assert.Equal(count, scene.GitHub.Seen.Count);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("confirmed")]
    [InlineData("watch saved")]
    [InlineData("wrong receipt")]
    [InlineData("wrong body")]
    [InlineData("stopped")]
    public async Task Desktop_draft_readback_after_restart_links_only_the_confirmed_draft(string outcome)
    {
        var run = EngineeringDecisionTests.Finished(1);
        run.RepoIdentity = repo.Root;
        run.BaseCommit = GitHubSamples.BaseSha;
        File.WriteAllText(Path.Combine(data.Path, EngineeringFeature.FileName), """{"preview":true}""");
        var runs = new EngineeringRuns(data.Path);
        var store = runs.Store;
        var options = new WorkflowOptions(store, repo.Root);
        options.Set(options.Get(), true, false);
        var journal = LinkedRepairs.JournalFor(store, repo.Root);
        var pending = PrScene.Link with
        {
            LocalRepository = EngineeringJournal.ProjectKey(repo.Root, repo.Root), RunId = run.RunId,
            HeadRepositoryId = GitHubSamples.Up.Node, Number = null, NodeId = null, PendingOperation = "draft1"
        };
        var expected = pending.Confirm(7, "PR_kwDO7");
        run.References = new() { Link = pending.Fingerprint };
        store.Save(run);
        var now = TimeProvider.System;
        Journals.Ok(journal.WatchesKnown(Journals.Acting(JournalActs.WatchesKnown, clock: now)));
        Journals.Ok(Journals.Set(journal, pending, WatchState.Watching, PrPolicy.PublishRepairs, clock: now));
        var draft = new DraftText("Reviewed change", "Reviewed " + GitHubSamples.HeadA);
        var pair = ActionIntent.PullName(pending.BaseRepositoryId, pending.BaseRef, pending.HeadRepositoryId!, pending.HeadRef);
        var intent = new ActionIntent("draft1", ActionOperation.CreateDraft,
            new(pending.Host, pending.HeadRepositoryId!, pending.HeadRef, null, pending.BaseRepositoryId, pending.BaseRef),
            [new(RemoteWhat.Ref, pending.HeadRef, GitHubSamples.HeadA), new(RemoteWhat.PullRequest, pair, null)],
            GitHubSamples.HeadA, draft.Digest, new(AuthorizationKind.Confirmation, PublicationService.Hash("preview", "draft")),
            [pending.Fingerprint, PublicationService.Hash("actor", "U_1"), PublicationService.Hash("base", GitHubSamples.BaseSha)],
            DispatchStatus.Prepared, null);
        var queue = new RemoteActionQueue(journal, pending);
        await queue.DispatchAsync(intent, Journals.Acting(JournalActs.Dispatching, JournalActs.Sending("draft1", intent.Payload), now),
            () => Task.FromResult<Func<Task<HostDelivery>>>(() => Task.FromResult(HostDelivery.Unknown)), default);
        if (outcome is "confirmed" or "watch saved" or "wrong receipt")
            queue.Reconcile(queue.Find("draft1")!, new(RemoteWhat.PullRequest, pair,
                outcome == "wrong receipt" ? "PR_kwDO9" : expected.NodeId!, DateTime.UtcNow));
        if (outcome == "watch saved") Journals.Ok(journal.ConfirmDraft(pending, expected));
        if (outcome == "stopped")
            Journals.Ok(journal.EndWatch(pending.Fingerprint, "Stopped in the window.",
                Journals.Acting(JournalActs.EndWatch, JournalActs.Ending(pending.Fingerprint, false), now)));

        var pull = GitHubSamples.Pull(7, GitHubSamples.Up, draft: true, title: draft.Title);
        pull["body"] = outcome == "wrong body" ? "Different proposal" : draft.Body;
        pull["user"] = new System.Text.Json.Nodes.JsonObject { ["node_id"] = "U_1" };
        pull["merge_commit_sha"] = PrScene.MergeSha;
        pull["mergeable"] = true;
        scene.Route(PrScene.R + "/pulls/7", () => pull.DeepClone());
        var http = EngineeringGitHubPublicationHttpTests.Host().On(
            PrScene.R + "/pulls?state=all&head=up%3Afix&base=main&per_page=100", GitHubSamples.List(pull));
        Assert.Empty(await runs.OpenAsync());
        await using var c = runs.Of(run.RunId)!;
        using var desktop = new DesktopPull(store, c, new GitHubClient(scene.GitHub, credentials, now), now, () => http, credentials);
        await desktop.RequestAsync(runs, new WorkflowActions(data.Path, new WorkflowPreviews(now)),
            "engineering.pr.recover", System.Text.Json.JsonSerializer.SerializeToElement(new { operation = "draft1" }));
        var state = journal.Read().State;
        http.AssertOnlyReadsOfGitHub();
        if (outcome is "wrong body" or "wrong receipt" or "stopped")
        {
            Assert.Equal(pending.Fingerprint, c.Run.References!.Link);
            Assert.Null(state.Watch(expected.Fingerprint));
            if (outcome == "stopped") Assert.Equal(WatchState.Stopped, state.Watch(pending.Fingerprint)!.State);
            else if (outcome == "wrong receipt") Assert.Equal("PR_kwDO9", state.Action("draft1")!.Receipt!.Value);
            else Assert.Equal(DispatchStatus.Unknown, state.Action("draft1")!.Status);
            return;
        }
        Assert.Equal(DispatchStatus.Confirmed, state.Action("draft1")!.Status);
        Assert.Equal(expected.Fingerprint, c.Run.References!.Link);
        Assert.Equal(expected.Fingerprint, Assert.Single(store.Load().Item1).References!.Link);
        Assert.Equal(WatchState.Stopped, state.Watch(pending.Fingerprint)!.State);
        var confirmed = state.Watch(expected.Fingerprint)!;
        Assert.Equal((expected, WatchState.Watching, PrPolicy.Observe), (confirmed.Link, confirmed.State, confirmed.Policy));
        Assert.Equal(GitHubSamples.HeadA, (await desktop.RefreshAsync()).Snapshot!.Head);
        scene.AssertOnlyReads();
    }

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
