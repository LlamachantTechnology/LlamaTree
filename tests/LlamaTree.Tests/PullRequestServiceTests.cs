using System.Net;
using System.Text.Json.Nodes;
using LlamaTree.Git;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>Which service hosts a repository, from its remote URL; this decides where a credential may ever be sent.</summary>
public sealed class PullRequestServiceTests
{
    [Theory]
    [InlineData("https://github.com/LlamachantTechnology/LlamaTree.git")]
    [InlineData("https://github.com/LlamachantTechnology/LlamaTree")]
    [InlineData("https://someone@github.com/LlamachantTechnology/LlamaTree.git")]
    [InlineData("git@github.com:LlamachantTechnology/LlamaTree.git")]
    [InlineData("ssh://git@github.com/LlamachantTechnology/LlamaTree.git")]
    public void GitHub_remotes_are_recognised(string url)
    {
        var host = PullRequestService.ParseRemote(url)!;

        Assert.True(host.IsGitHub);
        Assert.Equal(("LlamachantTechnology", "LlamaTree"), (host.Owner, host.Repo));
        Assert.Equal("https://github.com/LlamachantTechnology/LlamaTree/pulls", host.PullRequestsUrl);
        Assert.Equal("https://github.com/LlamachantTechnology/LlamaTree/compare/feat/projects?expand=1", host.NewPullRequestUrl("feat/projects"));
    }

    [Theory]
    [InlineData("https://dev.azure.com/llamachant/FSSWorkflow-Core/_git/FSSWorkflow-Core")]
    [InlineData("https://llamachant@dev.azure.com/llamachant/FSSWorkflow-Core/_git/FSSWorkflow-Core")]
    [InlineData("https://llamachant.visualstudio.com/FSSWorkflow-Core/_git/FSSWorkflow-Core")]
    [InlineData("https://llamachant.visualstudio.com/DefaultCollection/FSSWorkflow-Core/_git/FSSWorkflow-Core")]
    [InlineData("git@ssh.dev.azure.com:v3/llamachant/FSSWorkflow-Core/FSSWorkflow-Core")]
    public void Azure_DevOps_remotes_are_recognised(string url)
    {
        var host = PullRequestService.ParseRemote(url)!;

        Assert.False(host.IsGitHub);
        Assert.Equal("dev.azure.com", host.Host);
        Assert.Equal(("llamachant", "FSSWorkflow-Core", "FSSWorkflow-Core"), (host.Owner, host.Project, host.Repo));
        Assert.Equal("https://dev.azure.com/llamachant/FSSWorkflow-Core/_git/FSSWorkflow-Core/pullrequests", host.PullRequestsUrl);
    }

    [Fact]
    public void Azure_names_with_spaces_round_trip_through_the_urls()
    {
        var host = PullRequestService.ParseRemote("https://dev.azure.com/my%20org/My%20Project/_git/My%20Repo")!;

        Assert.Equal(("my org", "My Project", "My Repo"), (host.Owner, host.Project, host.Repo));
        Assert.Equal("https://dev.azure.com/my%20org/My%20Project/_git/My%20Repo", host.WebUrl);
    }

    [Theory]
    [InlineData("D:/Demo/remote.git")]
    [InlineData("https://gitlab.com/group/project.git")]
    [InlineData("https://github.com.evil.example/owner/repo.git")]
    [InlineData("https://evil.example/dev.azure.com/org/project/_git/repo")]
    [InlineData("http://github.com/owner/repo.git")]
    public void Other_hosts_and_look_alikes_are_not_recognised(string url) => Assert.Null(PullRequestService.ParseRemote(url));

    // ---- the chip beside a branch (git.pr, git.branchPr): what it has always shown, asked through a GitHub and a credential store that are the test's own ----

    private static HttpMessageInvoker Through(HttpMessageHandler handler) => new(handler);

    private static readonly RepoHost AlicesFork = new("github", "github.com", "alice", "", "repo");

    private static string ChipQuery(string owner, string branch) => $"/repos/{owner}/repo/pulls?state=open&per_page=5&head={owner}%3A{branch}";

    [Fact]
    public async Task The_chip_shows_the_open_pull_request_GitHub_lists_for_the_branch()
    {
        var github = new FakeGitHub().On(ChipQuery("alice", "fix"), List(Pull(7, Alice, draft: true, single: false)));
        var credentials = new FakeCredentials();

        var pr = await PullRequestService.FindAsync(AlicesFork, "fix", Through(github), credentials);

        Assert.Equal(new PullRequestInfo(7, "Refuse a booking inside another", "https://github.com/up/repo/pull/7", true), pr);
        var sent = Assert.Single(github.Seen);
        Assert.Equal(("GET", "https://api.github.com" + ChipQuery("alice", "fix"), "Bearer " + FakeCredentials.Token), (sent.Method, sent.Uri.AbsoluteUri, sent.Authorization));
        github.AssertOnlyReadsOfGitHub();
        Assert.Empty(credentials.Forgotten);
    }

    [Fact]
    public async Task Two_pull_requests_under_one_branch_name_still_show_the_chip_the_first_GitHub_lists_as_before()
    {
        // Two forks each with a branch called fix. The chip is a shortcut to a page and has always taken the first listed;
        // which pull request a run is linked to is decided elsewhere (EngineeringGitHubLinkTests), by repository ids, and never this way.
        var github = new FakeGitHub().On(ChipQuery("alice", "fix"), List(Pull(9, Bob, single: false, title: "Another fix"), Pull(7, Alice, single: false)));

        var pr = await PullRequestService.FindAsync(AlicesFork, "fix", Through(github), new FakeCredentials());

        Assert.Equal((9, "Another fix", false), (pr?.Number, pr?.Title, pr?.IsDraft));
    }

    [Fact]
    public async Task A_branch_with_no_pull_request_or_a_GitHub_that_wont_say_shows_no_chip()
    {
        async Task<PullRequestInfo?> Chip(FakeGitHub github, FakeCredentials? credentials = null) => await PullRequestService.FindAsync(AlicesFork, "fix", Through(github), credentials ?? new FakeCredentials());

        Assert.Null(await Chip(new FakeGitHub().On(ChipQuery("alice", "fix"), List())));
        Assert.Null(await Chip(new FakeGitHub()));                                                             // 404: private, or not there
        Assert.Null(await Chip(new FakeGitHub().On(ChipQuery("alice", "fix"), HttpStatusCode.Forbidden)));
        Assert.Null(await Chip(new FakeGitHub().On(ChipQuery("alice", "fix"), HttpStatusCode.Found, ("Location", "https://evil.example/"))));
        // With nobody signed in the question is still asked, without a credential: a public repository answers it.
        var anonymous = new FakeGitHub().On(ChipQuery("alice", "fix"), List(Pull(7, Alice, single: false)));
        Assert.Equal(7, (await Chip(anonymous, new FakeCredentials(null)))?.Number);
        Assert.Null(Assert.Single(anonymous.Seen).Authorization);
        // Offline is the caller's to swallow, as git.pr and git.branchPr do.
        await Assert.ThrowsAsync<HttpRequestException>(() => Chip(new FakeGitHub { Always = (_, _) => throw new HttpRequestException("No such host is known.") }));
    }

    [Fact]
    public async Task A_401_shows_no_chip_and_the_credential_is_forgotten()
    {
        var github = new FakeGitHub().On(ChipQuery("alice", "fix"), HttpStatusCode.Unauthorized);
        var credentials = new FakeCredentials();

        var pr = await PullRequestService.FindAsync(AlicesFork, "fix", Through(github), credentials);

        Assert.Null(pr);
        Assert.Equal(AlicesFork, Assert.Single(credentials.Forgotten));
        Assert.Single(github.Seen);
    }

    [Fact]
    public async Task An_Azure_DevOps_branch_is_still_looked_up_on_Azure_DevOps_with_its_own_credential()
    {
        var host = PullRequestService.ParseRemote("https://dev.azure.com/my%20org/My%20Project/_git/My%20Repo")!;
        var query = "/my%20org/My%20Project/_apis/git/repositories/My%20Repo/pullrequests?searchCriteria.status=active&searchCriteria.sourceRefName=refs%2Fheads%2Ffix&$top=5&api-version=7.1";
        var answer = new JsonObject { ["count"] = 1, ["value"] = new JsonArray(new JsonObject { ["pullRequestId"] = 958, ["title"] = "Fix it", ["isDraft"] = true }) };
        var azure = new FakeGitHub().On(query, answer);
        var credentials = new FakeCredentials("personal-access-token");

        var pr = await PullRequestService.FindAsync(host, "fix", Through(azure), credentials);

        Assert.Equal(new PullRequestInfo(958, "Fix it", "https://dev.azure.com/my%20org/My%20Project/_git/My%20Repo/pullrequest/958", true), pr);
        var sent = Assert.Single(azure.Seen);
        Assert.Equal(("GET", "dev.azure.com", "https"), (sent.Method, sent.Uri.Host, sent.Uri.Scheme));
        Assert.Equal("Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(":personal-access-token")), sent.Authorization);
        Assert.Equal(host, Assert.Single(credentials.Lookups));

        // A token in three parts is an OAuth one, and goes as a bearer.
        var oauth = new FakeGitHub().On(query, answer.DeepClone());
        await PullRequestService.FindAsync(host, "fix", Through(oauth), new FakeCredentials("aaa.bbb.ccc"));
        Assert.Equal("Bearer aaa.bbb.ccc", oauth.Seen[0].Authorization);

        // Nobody signed in: nothing is asked. An expired sign-in (401, or 203 and a sign-in page): no chip, and the credential is forgotten.
        var silent = new FakeGitHub().On(query, answer.DeepClone());
        Assert.Null(await PullRequestService.FindAsync(host, "fix", Through(silent), new FakeCredentials(null)));
        Assert.Empty(silent.Seen);
        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.NonAuthoritativeInformation })
        {
            var expired = new FakeCredentials("personal-access-token");
            Assert.Null(await PullRequestService.FindAsync(host, "fix", Through(new FakeGitHub().On(query, status)), expired));
            Assert.Single(expired.Forgotten);
        }
    }

    [Fact]
    public async Task The_host_is_the_branchs_own_remote_so_a_fork_is_looked_up_as_the_fork_and_no_remote_is_no_host()
    {
        using var repo = new TempRepo();
        repo.Commit(("a.txt", "one\n"));

        Assert.Null(await PullRequestService.GetHostAsync(repo.Root, "main"));   // no remote at all: git.pr answers null

        repo.Git("remote", "add", "origin", "https://github.com/up/repo.git");
        repo.Git("remote", "add", "mine", "git@github.com:alice/repo.git");
        repo.Git("config", "branch.fix.remote", "mine");
        repo.Git("config", "branch.local-only.remote", ".");

        var origin = await PullRequestService.GetHostAsync(repo.Root, "main");
        Assert.Equal(("github", "up", "repo"), (origin?.Kind, origin?.Owner, origin?.Repo));
        Assert.Equal(AlicesFork, await PullRequestService.GetHostAsync(repo.Root, "fix"));
        Assert.Equal("up", (await PullRequestService.GetHostAsync(repo.Root, "local-only"))?.Owner);
        Assert.Equal("up", (await PullRequestService.GetHostAsync(repo.Root, null))?.Owner);

        repo.Git("remote", "set-url", "origin", "https://dev.azure.com/llamachant/FSSWorkflow-Core/_git/FSSWorkflow-Core");
        var azure = await PullRequestService.GetHostAsync(repo.Root, "main");
        Assert.Equal(("azure", "llamachant"), (azure?.Kind, azure?.Owner));
    }
}
