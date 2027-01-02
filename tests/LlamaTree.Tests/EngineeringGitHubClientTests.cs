using System.Net;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// What is asked of GitHub and how: over HTTPS, of GitHub's own API host and no other, to read and never to change,
/// with the credential in the Authorization header and nowhere else, without following a redirect, and with a limit
/// to how much is read and for how long. Every way of not getting an answer is an ending of its own, as data.
/// </summary>
public class EngineeringGitHubClientTests
{
    private static GitHubClient Client(FakeGitHub github, FakeCredentials? credentials = null, TimeProvider? time = null, GitHubClientOptions? options = null) =>
        new(github, credentials ?? new FakeCredentials(), time, options);

    [Fact]
    public async Task A_repository_is_read_from_GitHubs_API_with_the_credential_in_the_Authorization_header_only()
    {
        var github = Network();
        var credentials = new FakeCredentials();

        var answer = await Client(github, credentials).RepositoryAsync("github.com", "alice", "repo");

        Assert.Equal(GitHubStatus.Ok, answer.Status);
        Assert.True(answer.Authenticated);
        Assert.Equal((Alice.Id, Alice.Node, "alice/repo", true, Up.Node, Up.Node), (answer.Value!.Ref.Id, answer.Value.Ref.NodeId, answer.Value.Ref.FullName, answer.Value.Fork, answer.Value.Parent?.NodeId, answer.Value.Source?.NodeId));
        var sent = Assert.Single(github.Seen);
        Assert.Equal(("GET", "https://api.github.com/repos/alice/repo", "Bearer " + FakeCredentials.Token), (sent.Method, sent.Uri.AbsoluteUri, sent.Authorization));
        github.AssertOnlyReadsOfGitHub();
        // The credential is the one kept for the host the person signed in to, not for the API's.
        Assert.Equal(("github", "github.com"), (Assert.Single(credentials.Lookups).Kind, credentials.Lookups[0].Host));
    }

    [Fact]
    public async Task With_no_credential_stored_the_question_is_asked_without_one()
    {
        var github = Network();

        var answer = await Client(github, new FakeCredentials(null)).RepositoryAsync("github.com", "up", "repo");

        Assert.Equal((GitHubStatus.Ok, false), (answer.Status, answer.Authenticated));
        Assert.Null(Assert.Single(github.Seen).Authorization);
    }

    [Theory]
    [InlineData("ghe.example.com")]        // a GitHub Enterprise host is not asked unless someone adds it
    [InlineData("api.github.com")]
    [InlineData("GitHub.com")]
    [InlineData("github.com.evil.example")]
    [InlineData("github.com:8443")]
    [InlineData("github.com/x")]
    [InlineData("")]
    public async Task A_host_that_is_not_on_the_list_is_never_asked_and_no_credential_is_looked_up_for_it(string host)
    {
        var github = Network();
        var credentials = new FakeCredentials();
        var client = Client(github, credentials);

        var answer = await client.RepositoryAsync(host, "up", "repo");

        Assert.False(client.Allows(host));
        Assert.Equal((GitHubStatus.NotAllowed, null), (answer.Status, answer.Value));
        Assert.Empty(github.Seen);
        Assert.Empty(credentials.Lookups);
    }

    [Fact]
    public async Task Only_GitHub_itself_is_on_the_list_until_another_host_is_added()
    {
        Assert.Equal(["github.com"], new GitHubClientOptions().ApiHosts.Keys);
        Assert.True(Client(Network()).Allows("github.com"));

        // Added by hand, a host is asked at the API host given for it, and at no other.
        var github = new FakeGitHub().On("/repos/up/repo", Repo(Up));
        var added = Client(github, options: new GitHubClientOptions { ApiHosts = new Dictionary<string, string> { ["ghe.example.com"] = "api.ghe.example.com" } });
        Assert.False(added.Allows("github.com"));
        Assert.Equal(GitHubStatus.Ok, (await added.RepositoryAsync("ghe.example.com", "up", "repo")).Status);
        Assert.Equal("https://api.ghe.example.com/repos/up/repo", Assert.Single(github.Seen).Uri.AbsoluteUri);
    }

    [Theory]
    [InlineData("up/x", "repo")]
    [InlineData("..", "repo")]
    [InlineData("up", "..")]
    [InlineData("up", "re po")]
    [InlineData("up", "repo?x=1")]
    [InlineData("up", "repo#x")]
    [InlineData("up@evil.example", "repo")]
    [InlineData("up", "repo/pulls/1")]
    [InlineData("", "repo")]
    public async Task A_name_GitHub_would_not_give_is_never_put_into_an_address(string owner, string repo)
    {
        var github = Network();

        Assert.Equal(GitHubStatus.NameRefused, (await Client(github).RepositoryAsync("github.com", owner, repo)).Status);
        Assert.Equal(GitHubStatus.NameRefused, (await Client(github).PullRequestAsync("github.com", owner, repo, 7)).Status);
        Assert.Equal(GitHubStatus.NameRefused, (await Client(github).PullRequestAsync("github.com", "up", "repo", 0)).Status);
        Assert.Equal(GitHubStatus.NameRefused, (await Client(github).CanReadChecksAsync("github.com", "up", "repo", "main")).Status);   // a commit by its full id only
        Assert.Empty(github.Seen);
    }

    [Theory]
    [InlineData("https://api.github.com/repositories/101")]      // renamed or moved: the same host
    [InlineData("https://evil.example/repos/up/repo")]           // another host
    [InlineData("http://api.github.com/repos/up/repo")]
    public async Task A_redirect_is_not_followed_wherever_it_leads(string location)
    {
        foreach (var status in new[] { HttpStatusCode.MovedPermanently, HttpStatusCode.Found, HttpStatusCode.TemporaryRedirect, HttpStatusCode.PermanentRedirect })
        {
            var github = new FakeGitHub().On("/repos/up/repo", status, ("Location", location));

            var answer = await Client(github).RepositoryAsync("github.com", "up", "repo");

            Assert.Equal((GitHubStatus.Redirected, null), (answer.Status, answer.Value));
            Assert.Single(github.Seen);
            github.AssertOnlyReadsOfGitHub();
            Assert.DoesNotContain("evil.example", answer.Message);
        }
    }

    [Fact]
    public async Task An_answer_that_came_from_somewhere_else_than_was_asked_is_not_read()
    {
        // A handler that follows redirects by itself says where the answer came from: that is not GitHub's answer to the question.
        var github = new FakeGitHub().On("/repos/up/repo", _ =>
        {
            var response = FakeGitHub.Answer(Repo(Up).ToJsonString());
            response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://evil.example/repos/up/repo");
            return response;
        });

        var answer = await Client(github).RepositoryAsync("github.com", "up", "repo");

        Assert.Equal((GitHubStatus.Redirected, null), (answer.Status, answer.Value));
    }

    [Fact]
    public void The_handler_for_the_network_follows_no_redirect_and_keeps_no_cookies()
    {
        using var handler = GitHubClient.NetworkHandler();

        var sockets = Assert.IsType<SocketsHttpHandler>(handler);
        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseCookies);

        // The client the app makes for itself is on that handler, asks GitHub.com only, and has asked nothing by being made.
        using var client = GitHubClient.OverNetwork();
        Assert.True(client.Allows("github.com"));
        Assert.Equal(["github.com"], client.Options.ApiHosts.Keys);
    }

    [Fact]
    public async Task A_title_is_cut_to_a_length_without_splitting_a_character()
    {
        var github = Network().On("/repos/up/repo/pulls/7", Pull(7, Alice, title: new string('x', GitHubJson.MaxTitle - 1) + "\ud83d\ude00 and more"));

        var title = (await Client(github).PullRequestAsync("github.com", "up", "repo", 7)).Value!.Title;

        Assert.Equal(new string('x', GitHubJson.MaxTitle - 1) + "…", title);
    }

    [Fact]
    public async Task A_credential_GitHub_turns_down_is_forgotten_and_one_that_was_never_sent_is_not()
    {
        var github = new FakeGitHub().On("/repos/up/repo", HttpStatusCode.Unauthorized);
        var credentials = new FakeCredentials();

        var answer = await Client(github, credentials).RepositoryAsync("github.com", "up", "repo");

        Assert.Equal(GitHubStatus.Unauthorized, answer.Status);
        Assert.Equal("github.com", Assert.Single(credentials.Forgotten).Host);

        var none = new FakeCredentials(null);
        Assert.Equal(GitHubStatus.Unauthorized, (await Client(github, none).RepositoryAsync("github.com", "up", "repo")).Status);
        Assert.Empty(none.Forgotten);
    }

    [Fact]
    public async Task Being_asked_too_often_is_told_from_being_refused_and_says_when_to_ask_again()
    {
        var clock = new JournalClock(new DateTime(2030, 1, 15, 9, 0, 0, DateTimeKind.Utc));
        var reset = new DateTimeOffset(2030, 1, 15, 9, 30, 0, TimeSpan.Zero);

        var primary = await Client(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", reset.ToUnixTimeSeconds().ToString())), time: clock)
            .RepositoryAsync("github.com", "up", "repo");
        Assert.Equal((GitHubStatus.RateLimited, reset), (primary.Status, primary.ResetAt));

        var secondary = await Client(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.TooManyRequests, ("retry-after", "90")), time: clock).RepositoryAsync("github.com", "up", "repo");
        Assert.Equal((GitHubStatus.RateLimited, clock.GetUtcNow().AddSeconds(90)), (secondary.Status, secondary.ResetAt));

        var unsaid = await Client(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.TooManyRequests), time: clock).RepositoryAsync("github.com", "up", "repo");
        Assert.Equal((GitHubStatus.RateLimited, null), (unsaid.Status, unsaid.ResetAt));

        // 403 with requests left is a refusal, not a limit; and so is one whose headers are not numbers.
        var refused = await Client(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "41"), ("x-ratelimit-reset", "1893490200")), time: clock).RepositoryAsync("github.com", "up", "repo");
        Assert.Equal((GitHubStatus.Forbidden, null), (refused.Status, refused.ResetAt));
        var odd = await Client(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", "soon")), time: clock).RepositoryAsync("github.com", "up", "repo");
        Assert.Equal((GitHubStatus.RateLimited, null), (odd.Status, odd.ResetAt));
    }

    [Fact]
    public async Task Each_way_of_getting_no_answer_is_an_ending_of_its_own()
    {
        async Task<string> Ending(FakeGitHub github) => (await Client(github).RepositoryAsync("github.com", "up", "repo")).Status;

        Assert.Equal(GitHubStatus.NotFound, await Ending(new FakeGitHub()));
        Assert.Equal(GitHubStatus.NotFound, await Ending(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.Gone)));
        Assert.Equal(GitHubStatus.ServerError, await Ending(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.BadGateway)));
        Assert.Equal(GitHubStatus.Invalid, await Ending(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.UnprocessableEntity)));
        Assert.Equal(GitHubStatus.Invalid, await Ending(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.NoContent)));
        Assert.Equal(GitHubStatus.Invalid, await Ending(new FakeGitHub().On("/repos/up/repo", _ => FakeGitHub.Answer("<html>Sign in</html>"))));
        Assert.Equal(GitHubStatus.Invalid, await Ending(new FakeGitHub().On("/repos/up/repo", _ => FakeGitHub.Answer("[]"))));
        Assert.Equal(GitHubStatus.Offline, await Ending(new FakeGitHub { Always = (_, _) => throw new HttpRequestException("No such host is known. (api.github.com:443)") }));
        Assert.Equal(GitHubStatus.Offline, await Ending(new FakeGitHub { Always = (_, _) => throw new IOException("The connection was reset.") }));
    }

    [Theory]
    [InlineData("node_id")]
    [InlineData("id")]
    [InlineData("name")]
    [InlineData("owner")]
    [InlineData("private")]
    [InlineData("fork")]
    public async Task A_repository_whose_answer_leaves_out_what_a_link_stands_on_is_not_read(string property)
    {
        var repo = Repo(Up);
        repo.Remove(property);

        var answer = await Client(new FakeGitHub().On("/repos/up/repo", repo)).RepositoryAsync("github.com", "up", "repo");

        Assert.Equal((GitHubStatus.Invalid, null), (answer.Status, answer.Value));
        Assert.Contains(property, answer.Message);
    }

    [Theory]
    [InlineData("number")]
    [InlineData("node_id")]
    [InlineData("state")]
    [InlineData("draft")]
    [InlineData("html_url")]
    [InlineData("head")]
    [InlineData("base")]
    public async Task A_pull_request_whose_answer_leaves_out_what_a_link_stands_on_is_not_read(string property)
    {
        var pull = Pull(7, Alice);
        pull.Remove(property);

        var answer = await Client(new FakeGitHub().On("/repos/up/repo/pulls/7", pull)).PullRequestAsync("github.com", "up", "repo", 7);

        Assert.Equal((GitHubStatus.Invalid, null), (answer.Status, answer.Value));
    }

    [Fact]
    public async Task A_pull_request_is_read_as_GitHub_gives_it_with_a_deleted_fork_as_no_repository()
    {
        var github = Network().On("/repos/up/repo/pulls/11", Pull(11, null, headOwner: "carol", draft: true, title: "Line one\r\nline two\u202e and \u0007 more"));

        var pull = (await Client(github).PullRequestAsync("github.com", "up", "repo", 7)).Value!;
        Assert.Equal((7, "PR_kwDO7", "open", false, false, "https://github.com/up/repo/pull/7"), (pull.Number, pull.NodeId, pull.State, pull.Merged, pull.Draft, pull.HtmlUrl));
        Assert.Equal(("fix", HeadA, "alice", Alice.Node), (pull.Head.Ref, pull.Head.Sha, pull.Head.Owner, pull.Head.Repo?.NodeId));
        Assert.Equal(("main", BaseSha, Up.Node, "up/repo"), (pull.Base.Ref, pull.Base.Sha, pull.Base.Repo?.NodeId, pull.Base.Repo?.FullName));

        var gone = (await Client(github).PullRequestAsync("github.com", "up", "repo", 11)).Value!;
        Assert.Equal((null, "carol", true), (gone.Head.Repo, gone.Head.Owner, gone.Draft));
        // A title is someone else's text: one line, with nothing in it that isn't seen.
        // An end of a line is a space; what turns the writing round and what rings a bell are taken out, not made spaces.
        Assert.Equal("Line one  line two and  more", gone.Title);
    }

    [Fact]
    public async Task The_open_pull_requests_of_a_branch_are_asked_for_by_whose_branch_it_is_and_a_longer_list_says_so()
    {
        var github = new FakeGitHub()
            .On(OpenFrom("up", "repo", "alice", "feat/x#1"), List(Pull(7, Alice, headRef: "feat/x#1", single: false)))
            .On(OpenFrom("up", "repo", "bob", "fix"), _ => FakeGitHub.Answer(List(Pull(9, Bob, single: false)).ToJsonString(), HttpStatusCode.OK,
                ("Link", "<https://api.github.com/repositories/101/pulls?page=2>; rel=\"next\", <https://api.github.com/repositories/101/pulls?page=3>; rel=\"last\"")));

        var whole = await Client(github).OpenPullRequestsAsync("github.com", "up", "repo", "alice", "feat/x#1");
        Assert.Equal((GitHubStatus.Ok, false, 7, null), (whole.Status, whole.More, Assert.Single(whole.Value!.Items).Number, whole.Value.Items[0].Merged));
        Assert.Equal("/repos/up/repo/pulls?state=open&head=alice%3Afeat%2Fx%231&per_page=100", github.Paths[0]);

        var cut = await Client(github).OpenPullRequestsAsync("github.com", "up", "repo", "bob", "fix");
        Assert.Equal((GitHubStatus.Ok, true), (cut.Status, cut.More));
        Assert.Equal(2, github.Seen.Count);   // the next page is not gone after here

        Assert.Equal(GitHubStatus.NameRefused, (await Client(github).OpenPullRequestsAsync("github.com", "up", "repo", "bob", "a..b")).Status);
        Assert.Equal(GitHubStatus.NameRefused, (await Client(github).OpenPullRequestsAsync("github.com", "up", "repo", "bob", "-x\n")).Status);
        Assert.Equal(2, github.Seen.Count);
    }

    [Fact]
    public async Task No_more_of_an_answer_is_read_than_the_limit_whether_or_not_it_says_how_long_it_is()
    {
        var options = new GitHubClientOptions { MaxResponseBytes = 4096 };
        var large = Repo(Up);
        large["description"] = new string('x', 5000);
        var said = new FakeGitHub().On("/repos/up/repo", large);
        var unsaid = new FakeGitHub().On("/repos/up/repo", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Endless()) });

        Assert.Equal(GitHubStatus.TooLarge, (await Client(said, options: options).RepositoryAsync("github.com", "up", "repo")).Status);
        Assert.Equal(GitHubStatus.TooLarge, (await Client(unsaid, options: options).RepositoryAsync("github.com", "up", "repo")).Status);
        Assert.Equal(GitHubStatus.Ok, (await Client(Network(), options: options).RepositoryAsync("github.com", "up", "repo")).Status);
    }

    /// <summary>A body that never ends and never says how long it is.</summary>
    private sealed class Endless : Stream
    {
        public long Given;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => Given; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            Assert.True(Given < 1 << 20, "More was read than any limit here allows.");
            Array.Fill(buffer, (byte)' ', offset, count);
            Given += count;
            return count;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_request_that_takes_too_long_is_given_up_and_one_the_caller_stops_is_stopped()
    {
        var hung = new FakeGitHub { Always = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return new HttpResponseMessage(HttpStatusCode.OK); } };

        var answer = await Client(hung, options: new GitHubClientOptions { Timeout = TimeSpan.FromMilliseconds(150) }).RepositoryAsync("github.com", "up", "repo");
        Assert.Equal((GitHubStatus.TimedOut, null), (answer.Status, answer.Value));

        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        var stopped = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(hung).RepositoryAsync("github.com", "up", "repo", stop.Token));
        Assert.DoesNotContain(FakeCredentials.Token, stopped.ToString());
    }

    [Fact]
    public async Task The_probes_of_what_can_be_read_only_read()
    {
        var github = Network()
            .On($"/repos/up/repo/commits/{HeadA}/check-runs?per_page=1", new JsonObject { ["total_count"] = 0, ["check_runs"] = new JsonArray() })
            .On($"/repos/up/repo/actions/runs?head_sha={HeadA}&per_page=1", HttpStatusCode.Forbidden)
            .On("/repos/up/repo/pulls/7/reviews?per_page=1", new JsonArray());
        var client = Client(github);

        Assert.Equal(GitHubStatus.Ok, (await client.CanReadChecksAsync("github.com", "up", "repo", HeadA)).Status);
        Assert.Equal(GitHubStatus.Forbidden, (await client.CanReadActionsAsync("github.com", "up", "repo", HeadA)).Status);
        Assert.Equal(GitHubStatus.Ok, (await client.CanReadReviewsAsync("github.com", "up", "repo", 7)).Status);
        Assert.Equal(GitHubStatus.Ok, (await client.CanListPullRequestsAsync("github.com", "up", "repo")).Status);
        Assert.Equal(GitHubStatus.NotFound, (await client.CanReadReviewsAsync("github.com", "up", "repo", 8)).Status);
        Assert.Equal(5, github.Seen.Count);
        github.AssertOnlyReadsOfGitHub();
    }

    [Fact]
    public async Task The_credential_is_in_nothing_the_client_gives_back_even_when_the_answer_repeats_it()
    {
        // A host that sends back what it was sent, in every place text is read from.
        var echo = new FakeGitHub
        {
            Always = (request, _) =>
            {
                var sent = request.Headers.Authorization?.ToString() ?? "";
                var path = request.RequestUri!.AbsolutePath;
                if (path.EndsWith("/pulls/7", StringComparison.Ordinal)) return Task.FromResult(FakeGitHub.Answer(Pull(7, Alice, title: "leak " + sent).ToJsonString()));
                if (path.EndsWith("/pulls", StringComparison.Ordinal)) return Task.FromResult(FakeGitHub.Answer(List(Pull(7, Alice, title: sent, single: false)).ToJsonString()));
                if (path.EndsWith("/broken", StringComparison.Ordinal)) return Task.FromResult(FakeGitHub.Answer("{\"message\":\"" + sent + "\"", HttpStatusCode.OK));
                var status = path.EndsWith("/denied", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : path.EndsWith("/moved", StringComparison.Ordinal) ? HttpStatusCode.Found : HttpStatusCode.Unauthorized;
                return Task.FromResult(FakeGitHub.Answer("{\"message\":\"Bad credentials: " + sent + "\"}", status, ("Location", "https://evil.example/?t=" + FakeCredentials.Token), ("x-ratelimit-reset", FakeCredentials.Token)));
            },
        };
        var client = Client(echo);

        var said = Everything(
            await client.PullRequestAsync("github.com", "up", "repo", 7),
            await client.OpenPullRequestsAsync("github.com", "up", "repo", "alice", "fix"),
            await client.RepositoryAsync("github.com", "up", "broken"),
            await client.RepositoryAsync("github.com", "up", "denied"),
            await client.RepositoryAsync("github.com", "up", "moved"),
            await client.RepositoryAsync("github.com", "up", "repo"),
            await client.CanReadReviewsAsync("github.com", "up", "repo", 7));

        Assert.Equal(7, echo.Seen.Count);
        Assert.All(echo.Seen, s => Assert.Equal("Bearer " + FakeCredentials.Token, s.Authorization));
        Assert.DoesNotContain(FakeCredentials.Token, said);
        Assert.DoesNotContain("ghp_", said);
        Assert.Contains("leak", said);   // the rest of the title is still read
    }
}
