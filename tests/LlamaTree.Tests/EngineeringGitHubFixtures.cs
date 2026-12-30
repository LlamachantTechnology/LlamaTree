using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;

namespace LlamaTree.Tests;

/// <summary>
/// A GitHub that is nothing but what a test tells it to answer: no request leaves the process. It notes every request
/// it is sent, and answers one it was told nothing about as GitHub answers what it won't show: 404.
/// </summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> routes = new(StringComparer.Ordinal);

    /// <summary>Every request, in order: how it was asked, of what, and the Authorization header it carried.</summary>
    public List<(string Method, Uri Uri, string? Authorization)> Seen { get; } = [];

    /// <summary>The paths asked for, with their queries.</summary>
    public IReadOnlyList<string> Paths => [.. Seen.Select(s => s.Uri.PathAndQuery)];

    /// <summary>What answers a request nothing was routed for; null (or a null answer) for GitHub's 404.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage?>? Otherwise { get; set; }

    /// <summary>Every list of open pull requests nothing was said of is empty: for a test of something else than which lists are read.</summary>
    public FakeGitHub WithEveryOtherListEmpty()
    {
        Otherwise = r => r.RequestUri!.PathAndQuery.Contains("/pulls?state=open&head=", StringComparison.Ordinal) ? Answer("[]") : null;
        return this;
    }

    /// <summary>Answers everything this way, whatever was routed.</summary>
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? Always { get; set; }

    public FakeGitHub On(string pathAndQuery, JsonNode json, HttpStatusCode status = HttpStatusCode.OK, params (string Name, string Value)[] headers) =>
        On(pathAndQuery, _ => Answer(json.ToJsonString(), status, headers));

    public FakeGitHub On(string pathAndQuery, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        routes[pathAndQuery] = (r, _) => Task.FromResult(answer(r));
        return this;
    }

    public FakeGitHub On(string pathAndQuery, HttpStatusCode status, params (string Name, string Value)[] headers) =>
        On(pathAndQuery, _ => Answer("{\"message\":\"" + status + "\"}", status, headers));

    public static HttpResponseMessage Answer(string body, HttpStatusCode status = HttpStatusCode.OK, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        foreach (var (name, value) in headers) response.Headers.TryAddWithoutValidation(name, value);
        return response;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (Seen) Seen.Add((request.Method.Method, request.RequestUri!, request.Headers.Authorization?.ToString()));
        if (Always != null) return Always(request, ct);
        return routes.TryGetValue(request.RequestUri!.PathAndQuery, out var route) ? route(request, ct) : Task.FromResult(Otherwise?.Invoke(request) ?? Answer("{\"message\":\"Not Found\"}", HttpStatusCode.NotFound));
    }

    /// <summary>Nothing was asked but to read, of GitHub's API only, over HTTPS, and no address carried a credential.</summary>
    public void AssertOnlyReadsOfGitHub()
    {
        Assert.All(Seen, s =>
        {
            Assert.Equal("GET", s.Method);
            Assert.Equal(("https", "api.github.com", 443, ""), (s.Uri.Scheme, s.Uri.Host, s.Uri.Port, s.Uri.UserInfo));
            Assert.DoesNotContain(FakeCredentials.Token, s.Uri.OriginalString);
        });
    }
}

/// <summary>A credential store with one made-up credential in it, or none. Nothing of the machine's own is read.</summary>
internal sealed class FakeCredentials(string? token = FakeCredentials.Token) : IGitCredentials
{
    /// <summary>A credential no service ever gave out, shaped so that a search finds it wherever it ends up.</summary>
    public const string Token = "ghp_FAKEllamatreeNOTaTOKEN0123456789abcdXY";

    public List<RepoHost> Lookups { get; } = [];
    public List<RepoHost> Forgotten { get; } = [];

    public Task<string?> FindAsync(RepoHost host, CancellationToken ct = default)
    {
        lock (Lookups) Lookups.Add(host);
        return Task.FromResult(token);
    }

    public void Forget(RepoHost host)
    {
        lock (Forgotten) Forgotten.Add(host);
    }
}

/// <summary>
/// GitHub's answers as its REST API gives them, as far as a link reads them: three repositories (one that pull
/// requests are into and two forks of it, each with a branch called "fix") and the pull requests between them.
/// </summary>
internal static class GitHubSamples
{
    public const string HeadA = "1111111111111111111111111111111111111111", HeadB = "2222222222222222222222222222222222222222", BaseSha = "3333333333333333333333333333333333333333";

    public static readonly (long Id, string Node, string Owner, string Name) Up = (101, "R_kgDOUp", "up", "repo"), Alice = (102, "R_kgDOAlice", "alice", "repo"), Bob = (103, "R_kgDOBob", "bob", "repo"),
        Other = (150, "R_kgDOOther", "other", "thing");

    public static JsonObject RepoRef((long Id, string Node, string Owner, string Name) r) => new()
    {
        ["id"] = r.Id, ["node_id"] = r.Node, ["name"] = r.Name, ["full_name"] = r.Owner + "/" + r.Name, ["owner"] = new JsonObject { ["login"] = r.Owner, ["id"] = r.Id + 1000 },
        ["private"] = false, ["fork"] = r.Owner is "alice" or "bob", ["html_url"] = $"https://github.com/{r.Owner}/{r.Name}",
    };

    /// <summary>A repository as <c>GET /repos/{owner}/{repo}</c> answers: a fork names what it was forked from.</summary>
    public static JsonObject Repo((long Id, string Node, string Owner, string Name) r, (long, string, string, string)? parent = null, bool isPrivate = false)
    {
        var repo = RepoRef(r);
        repo["private"] = isPrivate;
        repo["fork"] = parent != null;
        if (parent is { } p) (repo["parent"], repo["source"]) = (RepoRef(p), RepoRef(p));
        return repo;
    }

    /// <summary>A pull request as GitHub answers; <paramref name="single"/> for the one asked for by number, which also says whether it was merged.</summary>
    public static JsonObject Pull(int number, (long Id, string Node, string Owner, string Name)? head, string headRef = "fix", string headSha = HeadA, string baseRef = "main", string state = "open", bool draft = false,
        bool merged = false, string title = "Refuse a booking inside another", bool single = true, (long Id, string Node, string Owner, string Name)? into = null, string headOwner = "alice")
    {
        var b = into ?? Up;
        var pull = new JsonObject
        {
            ["number"] = number, ["node_id"] = "PR_kwDO" + number, ["state"] = state, ["draft"] = draft, ["title"] = title, ["html_url"] = $"https://github.com/{b.Owner}/{b.Name}/pull/{number}",
            ["head"] = new JsonObject { ["label"] = $"{head?.Owner ?? headOwner}:{headRef}", ["ref"] = headRef, ["sha"] = headSha, ["user"] = new JsonObject { ["login"] = head?.Owner ?? headOwner }, ["repo"] = head is { } h ? RepoRef(h) : null },
            ["base"] = new JsonObject { ["label"] = $"{b.Owner}:{baseRef}", ["ref"] = baseRef, ["sha"] = BaseSha, ["user"] = new JsonObject { ["login"] = b.Owner }, ["repo"] = RepoRef(b) },
        };
        if (single) pull["merged"] = merged;
        return pull;
    }

    public static JsonArray List(params JsonObject[] pulls) => new([.. pulls]);

    /// <summary>The list of open pull requests from a branch, as it is asked for.</summary>
    public static string OpenFrom(string owner, string repo, string headOwner, string branch) => $"/repos/{owner}/{repo}/pulls?state=open&head={headOwner}%3A{Uri.EscapeDataString(branch)}&per_page=100";

    /// <summary>The three repositories, and pull requests #7 (from alice's fix) and #9 (from bob's fix), both into up/repo's main.</summary>
    public static FakeGitHub Network() => new FakeGitHub()
        .On("/repos/up/repo", Repo(Up))
        .On("/repos/alice/repo", Repo(Alice, Up))
        .On("/repos/bob/repo", Repo(Bob, Up))
        .On("/repos/other/thing", Repo(Other))
        .On("/repos/up/repo/pulls/7", Pull(7, Alice))
        .On("/repos/up/repo/pulls/9", Pull(9, Bob, headSha: HeadB, title: "Another fix"))
        .On("/repos/up/repo/pulls?state=all&per_page=1", List(Pull(9, Bob, headSha: HeadB, single: false)));

    /// <summary>Everything something says, as one text to search: every property of it and of what it holds.</summary>
    public static string Everything(params object?[] things) => string.Join("\n", things.Select(t => t switch
    {
        null => "",
        Exception ex => ex.ToString(),
        string s => s,
        // Written as it is, so that a search finds what a person would see: nothing but quotes and control characters is escaped.
        _ => JsonSerializer.Serialize(t, t.GetType(), new JsonSerializerOptions { IncludeFields = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
    }));
}
