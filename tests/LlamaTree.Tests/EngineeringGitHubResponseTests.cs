using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

public sealed class EngineeringGitHubResponseTests : IDisposable, IResponseHost
{
    private readonly TempFolder temp = new();
    private readonly FeedbackCase scene = FeedbackCase.Requested();
    private readonly PrLink link = PrScene.Link with { HeadRepositoryId = PrScene.Link.BaseRepositoryId };
    private readonly EngineeringJournal journal;
    private readonly ReplySummary summary = new("Overlapping bookings", "Checked both endpoints", "Three project tests passed",
        "Desktop was not exercised", "Waiting for hosted checks");
    private readonly RetryCost cost = new("approval-1", 10, DateTime.UtcNow.AddHours(1));
    private bool offline, mayRetry = true, mayReply = true;
    private string actor = "500";
    private int posts, retries, attempt = 1;
    private Action? after;

    public EngineeringGitHubResponseTests()
    {
        File.WriteAllText(Path.Combine(temp.Path, EngineeringFeature.FileName), """{"preview":true}""");
        journal = Open(temp);
        Ok(Set(journal, link, WatchState.Watching, PrPolicy.PublishRepairs, clock: TimeProvider.System));
        var reader = Reader(journal).Under!;
        Ok(journal.SetSubjects(reader, link.Fingerprint, WatchSubjectKind.Thread, ["T1"]));
        Ok(journal.SetSubjects(reader, link.Fingerprint, WatchSubjectKind.PullRequest, [link.NodeId!]));
        Ok(journal.SetSubjects(reader, link.Fingerprint, WatchSubjectKind.Run, ["9001"]));
    }

    public void Dispose() => temp.Dispose();
    private ReviewResponses Window() => new(temp.Path, Open(temp), link, new("github.com", "up", "repo", 7), this);
    private static JournalPerson Click(ResponsePreview p) => Acting(JournalActs.Dispatching,
        JournalActs.Sending(p.Intent.OperationId, p.Intent.Payload), TimeProvider.System);
    private Task<ResponseResult> Send(ResponsePreview p) => Window().SendAsync(p, Click(p));
    private Task<ResponsePreview> Reply(string id = "answer1", string? thread = "T1") =>
        Window().ReplyAsync(id, thread, summary);

    Task<ResponseReading> IResponseHost.ReadAsync(PrLink requested, CancellationToken ct)
    {
        Assert.Equal(link, requested);
        if (offline) throw new IOException();
        var read = scene.Observation();
        var pull = read.Pull.Pull;
        var conclusion = attempt == 1 ? PrConclusion.Failure : PrConclusion.Success;
        var snapshot = scene.Snapshot() with
        {
            Link = link.Fingerprint, FetchedAt = DateTime.UtcNow,
            Attempts = [new PrRunAttempt("9001", attempt, "test", "push", scene.Head, PrCheckStatus.Completed, conclusion) { WorkflowId = "501" }]
        };
        var observation = read with
        {
            Link = link.Fingerprint,
            Pull = read.Pull with { Pull = pull with { Head = pull.Head with { Repo = pull.Base.Repo } } },
            Runs = [new("9001", attempt, "501", "test", "push", scene.Head, PrCheckStatus.Completed, conclusion)]
        };
        return Task.FromResult(new ResponseReading(snapshot, observation, actor, mayReply, mayRetry ? cost : null));
    }

    Task<HostDelivery> IResponseHost.PostAsync(PrLink target, string? root, string body, CancellationToken ct)
    {
        Assert.Equal(link, target);
        Assert.Single(journal.Read().State.Actions, a => a.Status == DispatchStatus.Dispatched);
        posts++;
        if (root == null) scene.Say("111", actor, body);
        else
        {
            Assert.Equal("301", root);
            scene.Reply("T1", "302", actor, body);
        }
        after?.Invoke();
        throw new TimeoutException();
    }

    Task<HostDelivery> IResponseHost.RetryAsync(PrLink target, string run, CancellationToken ct)
    {
        Assert.Equal((link, "9001"), (target, run));
        Assert.Single(journal.Read().State.Actions, a => a.Status == DispatchStatus.Dispatched);
        retries++;
        attempt++;
        after?.Invoke();
        throw new TimeoutException();
    }

    [Theory]
    [InlineData("T1")]
    [InlineData(null)]
    public async Task A_lost_POST_is_reconciled_on_its_exact_thread_or_conversation_after_restart(string? thread)
    {
        var shown = await Reply(thread: thread);
        Assert.Contains(shown.Marker!, shown.Body);
        Assert.Contains(scene.Head, shown.Body);
        Assert.Contains(summary.Unsupported, shown.Body);
        Assert.Contains("https://github.com/up/repo/pull/7", shown.Url);
        Assert.Equal(thread == null ? RemoteWhat.PullRequest : RemoteWhat.Thread, Assert.Single(shown.Intent.Expected).What);
        after = () => offline = true;
        Assert.Equal(DispatchStatus.Unknown, (await Send(shown)).Status);
        offline = false;
        var recovered = await Window().RecoverAsync("answer1");
        Assert.Equal(DispatchStatus.Confirmed, recovered.Status);
        Assert.Equal(thread == null ? "111" : "302", recovered.Receipt!.Value);
        Assert.Equal(DispatchStatus.Confirmed, (await Send(shown)).Status);
        Assert.Equal(1, posts);
        Assert.DoesNotContain(summary.Change, journal.Read().State.ToText());
    }

    [Theory]
    [InlineData("edited")]
    [InlineData("wrong-author")]
    [InlineData("duplicate")]
    [InlineData("different-account")]
    [InlineData("different-head")]
    public async Task A_marker_alone_cannot_prove_an_ambiguous_reply_or_enable_another(string why)
    {
        var shown = await Reply();
        after = () =>
        {
            if (why == "edited") scene.Edit("302", "Changed words " + shown.Marker);
            if (why == "wrong-author") scene.Comments[1] = scene.Comments[1] with { Author = scene.Comments[0].Author };
            if (why == "duplicate") scene.Reply("T1", "303", actor, shown.Body!);
            if (why == "different-account") actor = "501";
            if (why == "different-head") scene.Head = GitHubSamples.HeadB;
        };
        Assert.Equal(DispatchStatus.Unknown, (await Send(shown)).Status);
        Assert.Equal(DispatchStatus.Unknown, (await Send(shown)).Status);
        Assert.Equal(1, posts);
    }

    [Theory]
    [InlineData("resolved")]
    [InlineData("edited")]
    [InlineData("permission")]
    [InlineData("head")]
    [InlineData("changed-body")]
    public async Task Changes_after_preview_stop_the_reply_and_never_resolve_a_thread(string change)
    {
        var shown = await Reply();
        if (change == "resolved") scene.Set("T1", true);
        if (change == "edited") scene.Edit("301", "Another request");
        if (change == "permission") mayReply = false;
        if (change == "head") scene.Head = GitHubSamples.HeadB;
        if (change == "changed-body") shown = shown with { Body = "edited" };
        Assert.NotEqual(DispatchStatus.Confirmed, (await Send(shown)).Status);
        Assert.Equal(0, posts);
        Assert.Equal(change == "resolved", scene.Threads[0].Resolved);
    }

    [Fact]
    public async Task Editing_the_draft_requires_its_own_confirmation()
    {
        var first = await Reply();
        var changed = await Window().ReplyAsync("answer1", "T1", summary with { Change = "Handled adjacency" });
        Assert.NotEqual(first.Intent.Payload, changed.Intent.Payload);
        Assert.NotEqual(DispatchStatus.Confirmed, (await Window().SendAsync(changed, Click(first))).Status);
        Assert.Equal(0, posts);
        Assert.Equal(DispatchStatus.Confirmed, (await Send(changed)).Status);
        Assert.Equal(1, posts);
    }

    [Theory]
    [InlineData("C:\\Users\\person\\private.png")]
    [InlineData("/tmp/private.case")]
    [InlineData("https://unapproved.invalid/report")]
    [InlineData("hidden tests and prompt history")]
    [InlineData(FakeCredentials.Token)]
    public async Task Private_material_is_not_a_reply(string text)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Window().ReplyAsync("answer1", "T1", summary with { Finding = text }));
        Assert.Equal(0, posts);
    }

    [Theory]
    [InlineData("no-budget")]
    [InlineData("other-attempt")]
    [InlineData("other-commit")]
    [InlineData("other-operator")]
    public async Task Retry_is_bound_to_the_failure_account_and_cost_approval(string reason)
    {
        var preview = await Window().RetryAsync("retry1", "9001");
        if (reason == "no-budget") mayRetry = false;
        if (reason == "other-attempt") attempt++;
        if (reason == "other-commit") scene.Head = GitHubSamples.HeadB;
        if (reason == "other-operator") actor = "other";
        Assert.NotEqual(DispatchStatus.Confirmed, (await Send(preview)).Status);
        Assert.Equal(0, retries);
    }

    [Fact]
    public async Task A_lost_retry_response_needs_the_incremented_attempt_and_a_green_rerun_proves_no_fix()
    {
        var preview = await Window().RetryAsync("retry1", "9001");
        Assert.Equal(10, preview.Cost!.Minutes);
        Assert.Equal("501", preview.Workflow);
        after = () => offline = true;
        Assert.Equal(DispatchStatus.Unknown, (await Send(preview)).Status);
        offline = false;
        attempt = 1;
        Assert.Equal(DispatchStatus.Unknown, (await Send(preview)).Status);
        attempt = 2;
        var result = await Window().RecoverAsync("retry1");
        Assert.Equal(DispatchStatus.Confirmed, result.Status);
        Assert.Equal("2", result.Receipt!.Value);
        Assert.Contains("unexplained", result.Message);
        Assert.Equal(1, retries);
    }

    [Theory]
    [InlineData("inline", "/repos/up/repo/pulls/7/comments/301/replies")]
    [InlineData("conversation", "/repos/up/repo/issues/7/comments")]
    [InlineData("retry", "/repos/up/repo/actions/runs/9001/rerun-failed-jobs")]
    public async Task Authenticated_adapter_posts_only_to_the_approved_endpoint(string kind, string path)
    {
        var repo = GitHubSamples.Repo(GitHubSamples.Up);
        repo["permissions"] = new System.Text.Json.Nodes.JsonObject { ["push"] = true };
        var pull = GitHubSamples.Pull(7, GitHubSamples.Up);
        pull["user"] = new System.Text.Json.Nodes.JsonObject { ["node_id"] = "U_author" };
        pull["body"] = "Description";
        var http = new FakeGitHub()
            .On("/user", new System.Text.Json.Nodes.JsonObject { ["node_id"] = "U_author", ["id"] = 500 })
            .On("/repos/up/repo", repo).On("/repos/up/repo/pulls/7", pull);
        foreach (var (branch, sha) in new[] { ("fix", scene.Head), ("main", scene.Base) })
            http.On($"/repos/up/repo/branches/{branch}", new System.Text.Json.Nodes.JsonObject
            {
                ["name"] = branch, ["protected"] = false, ["commit"] = new System.Text.Json.Nodes.JsonObject { ["sha"] = sha }
            });
        using var github = new GitHubPublication("up", "repo", new FakeCredentials(), http,
            (_, _) => Task.FromResult(new PublicationPolicy("first", true, false, [], null)));
        var wire = github.Responses(((IResponseHost)this).ReadAsync);
        var window = new ReviewResponses(temp.Path, journal, link, PrScene.Address, wire);
        var shown = kind == "retry" ? await window.RetryAsync("send1", "9001")
            : await window.ReplyAsync("send1", kind == "inline" ? "T1" : null, summary);
        http.On(path, request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            if (kind == "retry") attempt++;
            else
            {
                var json = System.Text.Json.Nodes.JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
                Assert.Single(json);
                Assert.Equal(shown.Body, (string?)json["body"]);
                if (kind == "inline") scene.Reply("T1", "302", actor, shown.Body!);
                else scene.Say("111", actor, shown.Body!);
            }
            return FakeGitHub.Answer("{}", System.Net.HttpStatusCode.BadGateway);
        });
        var result = await window.SendAsync(shown, Click(shown));
        Assert.True(result.Status == DispatchStatus.Confirmed, result.Message);
        Assert.Equal(path, Assert.Single(http.Seen, s => s.Method == "POST").Uri.AbsolutePath);
    }

    [Fact]
    public async Task Only_our_own_confirmed_comment_stops_the_repair_loop()
    {
        var shown = await Reply();
        Assert.Equal(DispatchStatus.Confirmed, (await Send(shown)).Status);
        async Task<PrFeedbackSorted> Sort()
        {
            var read = await ((IResponseHost)this).ReadAsync(link, default);
            var ask = scene.Ask() with { Snapshot = read.Snapshot, Observation = read.Observation, Link = link };
            return Window().Feedback(ask);
        }
        Assert.Empty((await Sort()).Proposals);
        scene.Reply("T1", "303", FeedbackCase.Reviewer, "Please look again.", 3);
        Assert.Single((await Sort()).Proposals);
    }

    [Fact]
    public async Task A_different_id_cannot_repeat_a_lost_reply_while_the_first_is_uncertain()
    {
        after = () => offline = true;
        var first = await Reply();
        Assert.Equal(DispatchStatus.Unknown, (await Send(first)).Status);
        offline = false;
        var again = await Window().ReplyAsync("answer2", "T1", summary with { Change = "Corrected the check" });
        Assert.NotEqual(DispatchStatus.Confirmed, (await Send(again)).Status);
        Assert.Equal(1, posts);
    }
}
