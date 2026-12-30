using System.Net;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// What the review of the GitHub client found: an answer of any shape at all ends as a status, never as an
/// exception, and a name the client won't put into an address is said to be that, not a host it doesn't ask.
/// </summary>
public class EngineeringGitHubClientReviewTests
{
    private static GitHubClient Client(FakeGitHub github) => new(github, new FakeCredentials());

    private static readonly string[] Shapes = ["null", "1", "1.5", "-1", "99999999999999999999999", "true", "\"x\"", "\"\"", "[]", "[1]", "[null]", "[[]]", "{}", "{\"a\":1}"];

    [Fact]
    public async Task A_200_with_a_body_of_any_other_shape_is_invalid_and_never_thrown()
    {
        foreach (var shape in Shapes)
        {
            var github = new FakeGitHub { Always = (_, _) => Task.FromResult(FakeGitHub.Answer(shape)) };
            var client = Client(github);
            var statuses = new[]
            {
                (await client.RepositoryAsync("github.com", "up", "repo")).Status,
                (await client.PullRequestAsync("github.com", "up", "repo", 7)).Status,
            };
            Assert.All(statuses, s => Assert.Equal(GitHubStatus.Invalid, s));
            var list = await client.OpenPullRequestsAsync("github.com", "up", "repo", "alice", "fix");
            Assert.True(list.Status == GitHubStatus.Invalid || shape == "[]" && list is { Status: GitHubStatus.Ok, Value.Items.Count: 0 }, shape + " as a list: " + list.Status);
            // The probes keep nothing of what they read, and still take only what the question is answered with: a list, or an object.
            Assert.Equal(shape.StartsWith('[') ? GitHubStatus.Ok : GitHubStatus.Invalid, (await client.CanReadReviewsAsync("github.com", "up", "repo", 7)).Status);
            Assert.Equal(shape.StartsWith('{') ? GitHubStatus.Ok : GitHubStatus.Invalid, (await client.CanReadChecksAsync("github.com", "up", "repo", HeadA)).Status);
        }
    }

    [Theory]
    [InlineData("{\"id\":1,\"id\":2}", true)]
    [InlineData("{\"a\":{\"b\":1,\"b\":[]}}", true)]
    [InlineData("[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]", false)]
    [InlineData("{\"number\":7", false)]
    [InlineData("", false)]
    [InlineData("\ufeff{}", false)]
    public async Task An_answer_with_a_name_twice_or_nested_too_deep_or_cut_short_ends_as_one_known_status_with_a_credential_and_without(string body, bool anObjectWithANameTwice)
    {
        foreach (var token in new[] { FakeCredentials.Token, null })
        {
            var client = new GitHubClient(new FakeGitHub { Always = (_, _) => Task.FromResult(FakeGitHub.Answer(body)) }, new FakeCredentials(token));
            Assert.Equal(GitHubStatus.Invalid, (await client.RepositoryAsync("github.com", "up", "repo")).Status);
            Assert.Equal(GitHubStatus.Invalid, (await client.PullRequestAsync("github.com", "up", "repo", 7)).Status);
            Assert.Equal(GitHubStatus.Invalid, (await client.OpenPullRequestsAsync("github.com", "up", "repo", "alice", "fix")).Status);
            Assert.Equal(GitHubStatus.Invalid, (await client.CanReadReviewsAsync("github.com", "up", "repo", 7)).Status);
            // The one question an object of any content answers. With a name twice in it, the answer is read when no credential
            // is looked for in it and is not read when one is (the looking reads it into a form that takes a name once).
            Assert.Equal(anObjectWithANameTwice && token == null ? GitHubStatus.Ok : GitHubStatus.Invalid, (await client.CanReadChecksAsync("github.com", "up", "repo", HeadA)).Status);
        }
    }

    /// <summary>Every place in <paramref name="node"/>, as the way to it.</summary>
    private static IEnumerable<string[]> Places(JsonNode? node, string[] at)
    {
        if (at.Length > 0) yield return at;
        if (node is JsonObject o)
            foreach (var (name, value) in o.ToList())
                foreach (var place in Places(value, [.. at, name])) yield return place;
    }

    private static JsonObject With(JsonObject whole, string[] place, string shape)
    {
        var copy = whole.DeepClone().AsObject();
        JsonNode at = copy;
        foreach (var name in place[..^1]) at = at[name]!;
        at[place[^1]] = JsonNode.Parse(shape);
        return copy;
    }

    [Fact]
    public async Task Whatever_one_part_of_a_repository_or_a_pull_request_is_given_as_the_answer_is_read_or_invalid_and_never_thrown()
    {
        var tried = 0;
        foreach (var (path, whole) in new[] { ("/repos/alice/repo", Repo(Alice, Up)), ("/repos/up/repo/pulls/7", Pull(7, Alice)) })
            foreach (var place in Places(whole, []))
                foreach (var shape in Shapes)
                {
                    var github = new FakeGitHub().On(path, With(whole, place, shape)).On(OpenFrom("up", "repo", "alice", "fix"), new JsonArray(With(whole, place, shape)));
                    var client = Client(github);
                    var where = string.Join(".", place) + " = " + shape;
                    if (path.EndsWith("/7", StringComparison.Ordinal))
                    {
                        var pull = await client.PullRequestAsync("github.com", "up", "repo", 7);
                        var list = await client.OpenPullRequestsAsync("github.com", "up", "repo", "alice", "fix");
                        Assert.True(pull.Status is GitHubStatus.Ok or GitHubStatus.Invalid && list.Status is GitHubStatus.Ok or GitHubStatus.Invalid, where);
                        if (pull.Value is { } read)
                        {
                            // What was read whole is what a link can stand on: numbers that are numbers, names that are names.
                            Assert.True(read.Number > 0 && read.NodeId.Length > 0 && read.Head.Ref.Length > 0 && read.Base.Sha.Length > 0, where);
                            Assert.All(new[] { read.Head.Repo, read.Base.Repo }, r => Assert.True(r == null || r.Id > 0 && GitHubNames.Owner(r.Owner) && GitHubNames.Repo(r.Name), where));
                        }
                    }
                    else
                    {
                        var repository = await client.RepositoryAsync("github.com", "alice", "repo");
                        Assert.True(repository.Status is GitHubStatus.Ok or GitHubStatus.Invalid, where);
                        if (repository.Value is { } read) Assert.True(read.Ref.Id > 0 && GitHubNames.Owner(read.Ref.Owner) && GitHubNames.Repo(read.Ref.Name), where);
                    }
                    tried++;
                }
        Assert.True(tried > 500, tried.ToString());
    }

    [Theory]
    [InlineData("dependabot[bot]", "repo")]
    [InlineData("up", "re po")]
    public async Task A_name_the_client_wont_put_into_an_address_is_refused_as_a_name_and_not_as_a_host(string owner, string repo)
    {
        var github = Network();

        var answer = await Client(github).RepositoryAsync("github.com", owner, repo);

        Assert.Equal(GitHubStatus.NameRefused, answer.Status);
        Assert.DoesNotContain("host", answer.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(GitHubStatus.NotAllowed, (await Client(github).RepositoryAsync("ghe.example.com", "up", "repo")).Status);
        Assert.Empty(github.Seen);
    }

    [Fact]
    public void A_login_may_be_an_apps_and_a_repositorys_owner_may_not()
    {
        Assert.True(GitHubNames.Login("dependabot[bot]") && GitHubNames.Login("octo-cat") && GitHubNames.Login("mona_corp"));
        Assert.False(GitHubNames.Login("[bot]") || GitHubNames.Login("a[bot]x") || GitHubNames.Login("a b") || GitHubNames.Login("al\u202eice") || GitHubNames.Login(new string('a', 40)));
        Assert.False(GitHubNames.Owner("dependabot[bot]"));
        Assert.True(GitHubNames.Repo(".github") && GitHubNames.Repo("a.b-c_d") && GitHubNames.Repo(new string('r', 100)));
        Assert.False(GitHubNames.Repo(new string('r', 101)) || GitHubNames.Repo("..") || GitHubNames.Repo("a/b"));
    }

    [Fact]
    public async Task A_403_with_no_word_of_a_limit_is_a_refusal_whose_cause_is_not_claimed()
    {
        var answer = await Client(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.Forbidden)).RepositoryAsync("github.com", "up", "repo");

        Assert.Equal(GitHubStatus.Forbidden, answer.Status);
        Assert.Contains("too fast", answer.Message);
    }
}
