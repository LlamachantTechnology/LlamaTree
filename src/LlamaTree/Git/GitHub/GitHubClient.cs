using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Git.GitHub;

/// <summary>What a client asks, and how much of an answer it takes.</summary>
internal sealed record GitHubClientOptions
{
    /// <summary>
    /// The hosts requests go to: a host's canonical name, and the host its API answers on. GitHub.com only. A GitHub
    /// Enterprise host is not here, and is asked nothing, until someone adds it.
    /// </summary>
    public IReadOnlyDictionary<string, string> ApiHosts { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["github.com"] = "api.github.com" };
    /// <summary>The most of one answer that is read.</summary>
    public int MaxResponseBytes { get; init; } = 2 << 20;
    /// <summary>How long one request may take, answer and all.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);
}

/// <summary>
/// Reads from GitHub's REST API, from LlamaTree itself and never from a worker. Every request is a GET, over HTTPS,
/// to the API host of a host on the list (<see cref="GitHubClientOptions.ApiHosts"/>) and to nowhere else; an address
/// is made here from names that were checked, never taken from an answer; a redirect is never followed; no more than
/// a limit is read, for no longer than a limit. The credential comes from <see cref="IGitCredentials"/> without ever
/// prompting, goes into the Authorization header only, is forgotten when GitHub turns it down, and is taken out of
/// anything an answer repeats of it. Nothing GitHub sends is put into a message: every ending is a
/// <see cref="GitHubStatus"/> with words of LlamaTree's own.
/// </summary>
/// <param name="handler">What sends: <see cref="NetworkHandler"/> for the network; a test gives its own, and nothing leaves the process.</param>
/// <param name="time">The clock a time limit and "ask again at" go by.</param>
internal sealed class GitHubClient(HttpMessageHandler handler, IGitCredentials credentials, TimeProvider? time = null, GitHubClientOptions? options = null) : IDisposable
{
    /// <summary>What is put in place of a credential found in an answer.</summary>
    internal const string Scrubbed = "[credential]";

    private readonly HttpMessageInvoker http = new(handler, disposeHandler: true);

    public TimeProvider Time { get; } = time ?? TimeProvider.System;
    public GitHubClientOptions Options { get; } = options ?? new();

    /// <summary>A handler for the network as requests here need it: no redirect followed, no cookies kept, and no credential of its own.</summary>
    public static HttpMessageHandler NetworkHandler() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PreAuthenticate = false, ConnectTimeout = TimeSpan.FromSeconds(10) };

    /// <summary>A client for the network, with the credential the person's own store has. Making it asks nothing.</summary>
    public static GitHubClient OverNetwork() => new(NetworkHandler(), StoredGitCredentials.Shared);

    /// <summary>Whether <paramref name="host"/>, by its canonical name, is one requests go to.</summary>
    public bool Allows(string host) => ApiHost(host) != null;

    private string? ApiHost(string? host) =>
        host != null && FactRules.Host(host) && Options.ApiHosts.TryGetValue(host, out var api) && FactRules.Host(api) ? api : null;

    // ---------------------------------------------------------------- what is read

    /// <summary><c>GET /repos/{owner}/{repo}</c>.</summary>
    public Task<GitHubAnswer<GitHubRepository>> RepositoryAsync(string host, string owner, string repo, CancellationToken ct = default) =>
        Named(owner, repo) ? GetAsync(host, $"/repos/{owner}/{repo}", GitHubJson.Repository, ct) : Refused<GitHubRepository>();

    /// <summary><c>GET /repos/{owner}/{repo}/pulls/{number}</c>.</summary>
    public Task<GitHubAnswer<GitHubPull>> PullRequestAsync(string host, string owner, string repo, int number, CancellationToken ct = default) =>
        Named(owner, repo) && number > 0 ? GetAsync(host, $"/repos/{owner}/{repo}/pulls/{Number(number)}", GitHubJson.Pull, ct) : Refused<GitHubPull>();

    /// <summary>
    /// <c>GET /repos/{owner}/{repo}/pulls?state=open&amp;head={headOwner}:{branch}</c>: the open pull requests into this
    /// repository from a branch of that name of that owner's. One page of a hundred; <see cref="GitHubAnswer{T}.More"/>
    /// says there are others, which are not gone after here. The filter is by names: whose repository each is from is
    /// in the answer, and is for the caller to check.
    /// </summary>
    public Task<GitHubAnswer<GitHubPullList>> OpenPullRequestsAsync(string host, string owner, string repo, string headOwner, string branch, CancellationToken ct = default) =>
        Named(owner, repo) && GitHubNames.Owner(headOwner) && FactRules.Ref("refs/heads/" + branch)
            ? GetAsync(host, $"/repos/{owner}/{repo}/pulls?state=open&head={headOwner}%3A{Uri.EscapeDataString(branch)}&per_page=100", GitHubJson.Pulls, ct)
            : Refused<GitHubPullList>();

    /// <summary>Whether the repository's pull requests can be listed at all: one of any state is asked for, and nothing of it is kept.</summary>
    public Task<GitHubAnswer<GitHubRead>> CanListPullRequestsAsync(string host, string owner, string repo, CancellationToken ct = default) =>
        Named(owner, repo) ? GetAsync(host, $"/repos/{owner}/{repo}/pulls?state=all&per_page=1", List, ct) : Refused<GitHubRead>();

    /// <summary>Whether the checks of a commit can be read: <c>GET /repos/{owner}/{repo}/commits/{commit}/check-runs</c>, one asked for.</summary>
    public Task<GitHubAnswer<GitHubRead>> CanReadChecksAsync(string host, string owner, string repo, string commit, CancellationToken ct = default) =>
        Named(owner, repo) && GitIds.Full(commit) ? GetAsync(host, $"/repos/{owner}/{repo}/commits/{commit}/check-runs?per_page=1", Thing, ct) : Refused<GitHubRead>();

    /// <summary>Whether the Actions runs of a commit can be read: <c>GET /repos/{owner}/{repo}/actions/runs?head_sha={commit}</c>, one asked for.</summary>
    public Task<GitHubAnswer<GitHubRead>> CanReadActionsAsync(string host, string owner, string repo, string commit, CancellationToken ct = default) =>
        Named(owner, repo) && GitIds.Full(commit) ? GetAsync(host, $"/repos/{owner}/{repo}/actions/runs?head_sha={commit}&per_page=1", Thing, ct) : Refused<GitHubRead>();

    /// <summary>Whether a pull request's reviews can be read: <c>GET /repos/{owner}/{repo}/pulls/{number}/reviews</c>, one asked for.</summary>
    public Task<GitHubAnswer<GitHubRead>> CanReadReviewsAsync(string host, string owner, string repo, int number, CancellationToken ct = default) =>
        Named(owner, repo) && number > 0 ? GetAsync(host, $"/repos/{owner}/{repo}/pulls/{Number(number)}/reviews?per_page=1", List, ct) : Refused<GitHubRead>();

    private static bool Named(string owner, string repo) => GitHubNames.Owner(owner) && GitHubNames.Repo(repo);

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static GitHubRead List(JsonElement e) => e.ValueKind == JsonValueKind.Array ? GitHubRead.Done : throw new FormatException("GitHub's answer is not a list.");

    private static GitHubRead Thing(JsonElement e) => e.ValueKind == JsonValueKind.Object ? GitHubRead.Done : throw new FormatException("GitHub's answer is not an object.");

    private static Task<GitHubAnswer<T>> Refused<T>() where T : class =>
        Task.FromResult(new GitHubAnswer<T>(GitHubStatus.NameRefused, null, "Nothing was asked: a name, a number or a commit in the question is not one LlamaTree puts into an address (a name is letters, digits, \"-\", \"_\" and, for a repository, \".\")."));

    // ---------------------------------------------------------------- one request

    /// <summary>One GET of <paramref name="pathAndQuery"/> (made by the methods above from checked names only) on the API host of <paramref name="host"/>.</summary>
    private async Task<GitHubAnswer<T>> GetAsync<T>(string host, string pathAndQuery, Func<JsonElement, T> read, CancellationToken ct) where T : class
    {
        ct.ThrowIfCancellationRequested();
        if (ApiHost(host) is not { } api)
            return new(GitHubStatus.NotAllowed, null, "Nothing was asked: LlamaTree asks GitHub.com only, and that is another host.");
        // Made here and checked again as a whole: HTTPS, that host and no other, its own port, and no name or password in it.
        if (!Uri.TryCreate($"https://{api}{pathAndQuery}", UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.Equals(uri.Host, api, StringComparison.Ordinal)
            || !uri.IsDefaultPort || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0)
            return new(GitHubStatus.NotAllowed, null, "Nothing was asked: the address would not have been GitHub's.");

        string? token;
        try { token = await credentials.FindAsync(new RepoHost("github", host, "", "", ""), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception) { token = null; }   // a store that can't be asked is no credential: the question is asked without one
        if (string.IsNullOrWhiteSpace(token)) token = null;
        var authenticated = token != null;
        GitHubAnswer<T> Ended(string status, string message, DateTimeOffset? resetAt = null) => new(status, null, message, resetAt, Authenticated: authenticated);

        using var limit = new CancellationTokenSource(Options.Timeout, Time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("LlamaTree");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, both.Token);

            // A handler that followed a redirect by itself says where the answer came from. Anywhere but where it was asked is not an answer.
            if (response.RequestMessage?.RequestUri is { } from && from != uri)
                return Ended(GitHubStatus.Redirected, "GitHub's answer came from another address than was asked. It was not read.");
            var code = (int)response.StatusCode;
            if (code is >= 300 and < 400)
                return Ended(GitHubStatus.Redirected, "GitHub answered that this is somewhere else now (the repository was renamed or moved). LlamaTree doesn't follow that: it has to be looked up again.");
            if (code == 401)
            {
                if (token != null) credentials.Forget(new RepoHost("github", host, "", "", ""));
                return Ended(GitHubStatus.Unauthorized, token != null ? "GitHub turned the stored credential down (signed out, expired or revoked)." : "GitHub wants a credential for this, and none is stored.");
            }
            if (code is 403 or 429)
            {
                var none = Header(response, "x-ratelimit-remaining") == "0";
                var after = Header(response, "retry-after");
                if (code == 429 || none || after != null)
                {
                    DateTimeOffset? reset = after != null && int.TryParse(after, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and <= 86400 * 7 ? Time.GetUtcNow().AddSeconds(seconds)
                        : none && long.TryParse(Header(response, "x-ratelimit-reset"), NumberStyles.None, CultureInfo.InvariantCulture, out var epoch) && epoch is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(epoch)
                        : null;
                    return Ended(GitHubStatus.RateLimited, "GitHub was asked too often." + (reset is { } at ? $" It says to ask again at {at.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC." : " It didn't say when to ask again."), reset);
                }
                // A 403 with no word of a limit in its headers. GitHub sends one for a credential that may not read this, and also for
                // asking too fast (its secondary limits) when it leaves the headers out. Only its text differs, and that is not taken as fact.
                return Ended(GitHubStatus.Forbidden, "GitHub refused this (403) and its headers don't say why: the credential may lack the permission, or GitHub was asked too fast.");
            }
            if (code is 404 or 410) return Ended(GitHubStatus.NotFound, "GitHub answered that there is no such thing. It answers the same for what the credential may not see.");
            if (code >= 500) return Ended(GitHubStatus.ServerError, "GitHub answered that it failed.");
            if (code != 200) return Ended(GitHubStatus.Invalid, $"GitHub answered {code.ToString(CultureInfo.InvariantCulture)}, which is not an answer to the question.");

            if (response.Content.Headers.ContentLength > Options.MaxResponseBytes) return Ended(GitHubStatus.TooLarge, "GitHub's answer is larger than LlamaTree reads.");
            if (await BodyAsync(response, both.Token) is not { } bytes) return Ended(GitHubStatus.TooLarge, "GitHub's answer is larger than LlamaTree reads.");
            var text = Encoding.UTF8.GetString(bytes);
            // An answer never has the credential in it. Should one repeat it, it goes no further than here.
            if (token != null && text.Contains(token, StringComparison.Ordinal)) text = text.Replace(token, Scrubbed, StringComparison.Ordinal);
            try
            {
                // And again once the answer is read as JSON, where an escape is the character it stands for: every text
                // and name in it is looked at for the credential as it is and encoded (see CredentialScrub for which ways).
                if (token != null)
                    text = CredentialScrub.Clean(System.Text.Json.Nodes.JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }), token)?.ToJsonString() ?? "null";
                using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 64 });
                var more = response.Headers.TryGetValues("Link", out var links) && links.Any(l => l.Contains("rel=\"next\"", StringComparison.OrdinalIgnoreCase));
                return new(GitHubStatus.Ok, read(doc.RootElement), "GitHub answered.", More: more, Authenticated: authenticated);
            }
            catch (JsonException) { return Ended(GitHubStatus.Invalid, "GitHub's answer is not JSON."); }
            catch (FormatException ex) { return Ended(GitHubStatus.Invalid, ex.Message); }   // GitHubJson's own words: a property's name, nothing of the answer
            // Nothing in the reading is meant to throw anything else. Should a shape nobody thought of do so, it is still an answer that can't be read, not a failure of the caller's.
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OverflowException or KeyNotFoundException or IndexOutOfRangeException) { return Ended(GitHubStatus.Invalid, "GitHub's answer is not of the shape that is read."); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (OperationCanceledException) { return Ended(GitHubStatus.TimedOut, "GitHub didn't answer in time."); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException)
        {
            // What failed is not said in its own words: they are the network's, and may hold what was sent.
            return Ended(GitHubStatus.Offline, "GitHub couldn't be reached.");
        }
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) && values.FirstOrDefault()?.Trim() is { Length: > 0 and <= 40 } value ? value : null;

    /// <summary>The body, or null when it is longer than is read. Read as it comes, so one that never ends is given up at the limit.</summary>
    private async Task<byte[]?> BodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var kept = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (kept.Length + read > Options.MaxResponseBytes) return null;
            kept.Write(buffer, 0, read);
        }
        return kept.ToArray();
    }

    public void Dispose() => http.Dispose();
}
