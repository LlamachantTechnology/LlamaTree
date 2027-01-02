using System.Net;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

public class EngineeringGitHubPublicationHttpTests
{
    private static readonly PrLink Pending = new("github.com", Up.Node, Up.Node, "refs/heads/main", "refs/heads/fix",
        "local", "run1", null, null, "draft1");
    private static readonly DraftText Text = new("A reviewed change", "Reviewed commit " + HeadA);
    private static GitHubPublication Adapter(FakeGitHub http) => new(Up.Owner, Up.Name, new FakeCredentials(), http,
        (_, _) => Task.FromResult(new PublicationPolicy(true, false, [], null)));

    internal static FakeGitHub Host()
    {
        var repo = Repo(Up);
        repo["permissions"] = new JsonObject { ["push"] = true };
        static JsonObject Branch(string name, string sha) => new()
        {
            ["name"] = name, ["protected"] = false, ["commit"] = new JsonObject { ["sha"] = sha }
        };
        return new FakeGitHub()
            .On("/user", new JsonObject { ["node_id"] = "U_1" })
            .On("/repos/up/repo", repo)
            .On("/repos/up/repo/branches/fix", Branch("fix", HeadA))
            .On("/repos/up/repo/branches/main", Branch("main", BaseSha))
            .On("/repos/up/repo/pulls?state=all&head=up%3Afix&base=main&per_page=100", new JsonArray());
    }

    [Fact]
    public async Task GitHub_cannot_attest_branch_incarnation_even_when_the_same_PR_and_SHA_reappear()
    {
        var link = Pending.Confirm(7, "PR_kwDO7");
        var row = Pull(7, Up);
        row["body"] = null;
        row["user"] = new JsonObject { ["node_id"] = "U_1" };
        var http = Host().On("/repos/up/repo/pulls/7", row);
        using var host = Adapter(http);
        var before = await host.ReadAsync(link, default);
        var after = await host.ReadAsync(link, default);
        Assert.Equal((link, HeadA, "U_1"), (after.Link, after.Head, after.Actor));
        Assert.Equal(before.Head, after.Head);
        Assert.Null(before.Generation);
        Assert.Null(after.Generation);
        http.AssertOnlyReadsOfGitHub();
    }

    [Fact]
    public async Task GitHub_refuses_an_unattended_push_before_preparing_Git_or_reading_credentials()
    {
        var http = Host();
        using var host = Adapter(http);
        var grant = new GrantUse("send1", HeadA, "grant", ["file.cs"], "U_1", "PR_kwDO7",
            (_, _) => throw new InvalidOperationException("Dispatched"));
        var publisher = new PublicationService(null!, PullRequestHeadsOptions.Default, () => EngineeringDecisionTests.Finished(1),
            new(null!, "origin", ["file.cs"], null, null), host);
        var refusal = await Assert.ThrowsAsync<ArgumentException>(() => publisher.PublishApprovedAsync(grant, default));
        Assert.Contains("Git account", refusal.Message);
        Assert.Contains("recreated", refusal.Message);
        Assert.Empty(http.Seen);
    }

    [Theory]
    [InlineData(HttpStatusCode.Created, "Sent")]
    [InlineData(HttpStatusCode.Forbidden, "Refused")]
    [InlineData(HttpStatusCode.BadGateway, "Unknown")]
    [InlineData(HttpStatusCode.Redirect, "Unknown")]
    public async Task Only_a_draft_is_submitted_and_a_response_cannot_confirm_it(HttpStatusCode code, string delivery)
    {
        var http = Host().On("/repos/up/repo/pulls", r =>
        {
            Assert.Equal(HttpMethod.Post, r.Method);
            var json = JsonNode.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
            Assert.Equal(5, json.Count);
            Assert.True((bool)json["draft"]!);
            Assert.Equal("main", (string?)json["base"]);
            Assert.Equal("fix", (string?)json["head"]);
            Assert.Equal(Text.Title, (string?)json["title"]);
            Assert.Equal(Text.Body, (string?)json["body"]);
            return FakeGitHub.Answer("{}", code);
        });
        using var host = Adapter(http);
        var read = await host.ReadAsync(Pending, default);
        Assert.Equal(("U_1", HeadA, BaseSha, true), (read.Actor, read.Head, read.Base, read.CanWrite));
        Assert.Empty(read.Pulls);
        Assert.Equal(delivery, (await host.CreateDraftAsync(Pending, Text, default)).ToString());
        Assert.Single(http.Seen.Where(r => r.Method == "POST"));
        Assert.All(http.Seen, r => Assert.Equal("api.github.com", r.Uri.Host));
    }

    [Fact]
    public async Task The_pair_search_keeps_identity_actor_and_exact_text_and_refuses_an_incomplete_list()
    {
        const string list = "/repos/up/repo/pulls?state=all&head=up%3Afix&base=main&per_page=100";
        var pull = Pull(42, Up, draft: true, title: Text.Title);
        pull["body"] = Text.Body;
        pull["user"] = new JsonObject { ["node_id"] = "U_1" };
        var http = Host().On(list, List(pull));
        using var host = Adapter(http);
        var found = Assert.Single((await host.ReadAsync(Pending, default)).Pulls);
        Assert.Equal(("PR_kwDO42", "U_1", Text.Digest), (found.Link.NodeId, found.Actor, found.BodyDigest));
        http.On(list, new JsonArray(), HttpStatusCode.OK, ("Link", "<https://api.github.com/elsewhere>; rel=\"next\""));
        await Assert.ThrowsAsync<IOException>(() => host.ReadAsync(Pending, default));
        http.AssertOnlyReadsOfGitHub();
    }
}
