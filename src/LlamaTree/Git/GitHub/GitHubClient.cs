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
/// Reads from GitHub's API, from LlamaTree itself and never from a worker. Every request is a GET, over HTTPS,
/// to the API host of a host on the list (<see cref="GitHubClientOptions.ApiHosts"/>) and to nowhere else, but for one:
/// which review threads are resolved is said only by the GraphQL API, which is asked by POST, and is asked that one
/// question, and for a thread of more than a hundred comments one more, and no other (<see cref="ReviewThreadsAsync"/>,
/// <see cref="ThreadCommentsAsync"/>). An address
/// is made here from names that were checked; the only one taken from an answer is the next page of what is being read,
/// and only when it is that (<see cref="ReadAsync"/>); a redirect is never followed; no more than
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
    /// <summary>Who asks when no credential is stored.</summary>
    internal const string Anonymous = "anonymous";
    /// <summary>
    /// A status beside those of <see cref="GitHubStatus"/>: nothing was sent, because the credential store could not be asked, or because
    /// who would have asked is not who the caller said has to (<see cref="Only"/>). Not a word about GitHub or about access.
    /// </summary>
    internal const string CredentialUnavailable = "credentialUnavailable";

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

    // ---------------------------------------------------------------- what a watch reads

    /// <summary>
    /// One page of <paramref name="resource"/> (one of <see cref="GitHubEndpoints"/>, made from checked names): its first,
    /// or the one GitHub named as next when the page before was read (<see cref="GitHubPage.Next"/>). A next page is asked
    /// for only when its address is this same resource's on the same host, and is made and checked here again like any other.
    /// With <paramref name="unless"/>, the page is asked for only if it has changed (If-None-Match), and only while the
    /// credential is still the one that validator was given to: <see cref="GitHubStatus.NotModified"/> then says the
    /// representation that validator was of still stands.
    /// </summary>
    /// <param name="only">Who the page has to be asked as (see <see cref="Only"/>); null for whoever the credential store gives.</param>
    public async Task<GitHubPage> ReadAsync(string host, GitHubResource? resource, string? next = null, GitHubCondition? unless = null, CancellationToken ct = default, string? only = null)
    {
        if (resource == null) return new(GitHubStatus.NameRefused, "Nothing was asked: a name, a number or a commit in the question is not one LlamaTree puts into an address.", null, null, null, 0, Anonymous);
        if (next != null && !resource.Continues(next)) return new(GitHubStatus.NotAllowed, "Nothing was asked: the next page GitHub named is not a page of what was being read.", null, null, null, 0, Anonymous);
        return Page(await SendAsync(host, HttpMethod.Get, next ?? resource.First, unless, null, ct, only), resource);
    }

    /// <summary>The words of the one question asked of GitHub's GraphQL API. It reads; there is no other.</summary>
    internal const string ReviewThreadsQuery =
        "query($owner:String!,$name:String!,$number:Int!,$after:String){repository(owner:$owner,name:$name){pullRequest(number:$number){id reviewThreads(first:100,after:$after){totalCount pageInfo{hasNextPage endCursor} "
        + "nodes{id isResolved isOutdated comments(first:100){totalCount pageInfo{hasNextPage endCursor} nodes{databaseId isMinimized minimizedReason lastEditedAt editor{__typename ... on User{databaseId} ... on Bot{databaseId}}}}}}}}}";

    /// <summary>
    /// The words of the second question asked of GitHub's GraphQL API: the comments of one review thread after the first hundred, a
    /// page at a time (<see cref="ThreadCommentsAsync"/>). It reads; like the first it is constant, and a value is never part of it.
    /// UNVERIFIED (from memory, not looked up, and not seen in a real answer): that a thread is found by <c>node(id:)</c> as a
    /// <c>PullRequestReviewThread</c>, and that its <c>comments</c> give <c>pageInfo</c> with <c>hasNextPage</c> and <c>endCursor</c>.
    /// </summary>
    internal const string ThreadCommentsQuery =
        "query($id:ID!,$after:String){node(id:$id){... on PullRequestReviewThread{id comments(first:100,after:$after){totalCount pageInfo{hasNextPage endCursor} nodes{databaseId isMinimized minimizedReason lastEditedAt editor{__typename ... on User{databaseId} ... on Bot{databaseId}}}}}}}";

    /// <summary>
    /// The first two questions without what they ask of each comment beside its number (who edited it, whether it is minimised):
    /// asked once more in place of them when GitHub answers that it knows no such field, so that a wrong name there costs those facts
    /// and not the threads.
    /// </summary>
    internal const string ReviewThreadsPlainQuery =
        "query($owner:String!,$name:String!,$number:Int!,$after:String){repository(owner:$owner,name:$name){pullRequest(number:$number){id reviewThreads(first:100,after:$after){totalCount pageInfo{hasNextPage endCursor} "
        + "nodes{id isResolved isOutdated comments(first:100){totalCount pageInfo{hasNextPage endCursor} nodes{databaseId}}}}}}}";

    internal const string ThreadCommentsPlainQuery =
        "query($id:ID!,$after:String){node(id:$id){... on PullRequestReviewThread{id comments(first:100,after:$after){totalCount pageInfo{hasNextPage endCursor} nodes{databaseId}}}}}";

    /// <summary>
    /// The third and fourth questions: of the comments of a pull request's conversation, and of its reviews, who last edited each and
    /// whether it is minimised, a hundred at a request. They read; they are constant, and a value is never part of them.
    /// UNVERIFIED (from memory): that <c>comments</c> and <c>reviews</c> of a <c>PullRequest</c> give these fields, and that
    /// <c>databaseId</c> there is the number the REST API gives as the comment's or the review's <c>id</c>. A wrong name makes the
    /// whole question fail: then the facts are not known, and nothing else is lost.
    /// </summary>
    internal const string ConversationFactsQuery =
        "query($owner:String!,$name:String!,$number:Int!,$after:String){repository(owner:$owner,name:$name){pullRequest(number:$number){id comments(first:100,after:$after){pageInfo{hasNextPage endCursor} nodes{databaseId isMinimized minimizedReason lastEditedAt editor{__typename ... on User{databaseId} ... on Bot{databaseId}}}}}}}";

    internal const string ReviewFactsQuery =
        "query($owner:String!,$name:String!,$number:Int!,$after:String){repository(owner:$owner,name:$name){pullRequest(number:$number){id reviews(first:100,after:$after){pageInfo{hasNextPage endCursor} nodes{databaseId isMinimized minimizedReason lastEditedAt editor{__typename ... on User{databaseId} ... on Bot{databaseId}}}}}}}";

    /// <summary>The questions GitHub's GraphQL API is ever asked, each word for word: see <see cref="TheQuestion"/>.</summary>
    internal static readonly IReadOnlyList<string> Questions = [ReviewThreadsQuery, ThreadCommentsQuery, ReviewThreadsPlainQuery, ThreadCommentsPlainQuery, ConversationFactsQuery, ReviewFactsQuery];

    /// <summary>
    /// A page of what GitHub says of the comments of a pull request's conversation, or of its reviews, beside their words
    /// (<see cref="ConversationFactsQuery"/>, <see cref="ReviewFactsQuery"/>), with the same four checked values as the first question. Not asked without a credential.
    /// </summary>
    public async Task<GitHubPage> CommentFactsAsync(string host, string owner, string repo, int number, bool reviews, string? after = null, CancellationToken ct = default, string? only = null)
    {
        if (!Named(owner, repo) || number <= 0 || !Cursor(after))
            return new(GitHubStatus.NameRefused, "Nothing was asked: a name, a number or a cursor in the question is not one LlamaTree sends.", null, null, null, 0, Anonymous);
        var body = new System.Text.Json.Nodes.JsonObject
        {
            ["query"] = reviews ? ReviewFactsQuery : ConversationFactsQuery,
            ["variables"] = new System.Text.Json.Nodes.JsonObject { ["owner"] = owner, ["name"] = repo, ["number"] = number, ["after"] = after },
        }.ToJsonString();
        return Page(await SendAsync(host, HttpMethod.Post, "/graphql", null, body, ct, only), null);
    }

    /// <summary>
    /// A page of a pull request's review threads, with whether each is resolved or outdated: the one thing asked of
    /// GitHub's GraphQL API (<c>POST /graphql</c>), which has no other way to be asked. The body is exactly
    /// <see cref="ReviewThreadsQuery"/>, word for word, and beside it four values that were each checked (an owner's and a
    /// repository's name, a number, a cursor of plain characters): see <see cref="TheQuestion"/>, which is asked again of
    /// the body as it is about to be sent. The words are constant and are a query; a value is never part of them, so what a
    /// name holds (the word "mutation" too) changes nothing of what is asked.
    /// Not asked without a credential: GitHub answers this to no one who has none.
    /// </summary>
    /// <param name="after">Where the page before ended (<c>pageInfo.endCursor</c>), for the next.</param>
    /// <param name="only">Who it has to be asked as (see <see cref="Only"/>); null for whoever the credential store gives.</param>
    /// <param name="plain">Asked without what is asked of each comment beside its number (<see cref="ReviewThreadsPlainQuery"/>).</param>
    public async Task<GitHubPage> ReviewThreadsAsync(string host, string owner, string repo, int number, string? after = null, CancellationToken ct = default, string? only = null, bool plain = false)
    {
        if (!Named(owner, repo) || number <= 0 || !Cursor(after))
            return new(GitHubStatus.NameRefused, "Nothing was asked: a name, a number or a cursor in the question is not one LlamaTree sends.", null, null, null, 0, Anonymous);
        var body = new System.Text.Json.Nodes.JsonObject
        {
            ["query"] = plain ? ReviewThreadsPlainQuery : ReviewThreadsQuery,
            ["variables"] = new System.Text.Json.Nodes.JsonObject { ["owner"] = owner, ["name"] = repo, ["number"] = number, ["after"] = after },
        }.ToJsonString();
        return Page(await SendAsync(host, HttpMethod.Post, "/graphql", null, body, ct, only), null);
    }

    /// <summary>
    /// A further page of one review thread's comments (<see cref="ThreadCommentsQuery"/>, word for word), by the thread's id as GitHub
    /// gave it and where the page before ended: both of plain characters only, checked here and again as the body is about to be
    /// sent (<see cref="TheQuestion"/>). Not asked without a credential.
    /// </summary>
    public async Task<GitHubPage> ThreadCommentsAsync(string host, string thread, string? after, CancellationToken ct = default, string? only = null, bool plain = false)
    {
        if (!NodeId(thread) || !Cursor(after))
            return new(GitHubStatus.NameRefused, "Nothing was asked: an id or a cursor in the question is not one LlamaTree sends.", null, null, null, 0, Anonymous);
        var body = new System.Text.Json.Nodes.JsonObject
        {
            ["query"] = plain ? ThreadCommentsPlainQuery : ThreadCommentsQuery,
            ["variables"] = new System.Text.Json.Nodes.JsonObject { ["id"] = thread, ["after"] = after },
        }.ToJsonString();
        return Page(await SendAsync(host, HttpMethod.Post, "/graphql", null, body, ct, only), null);
    }

    /// <summary>An id GitHub's GraphQL API gave a thing, as far as one is sent back to it: plain characters, as a cursor is.</summary>
    private static bool NodeId(string? id) => id != null && Cursor(id);

    private static bool Cursor(string? after) => after == null || after.Length is > 0 and <= 200 && after.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or '_' or '-' or ':');

    /// <summary>
    /// Whether <paramref name="body"/> is one of the two things that are ever sent by POST: an object of exactly "query" and
    /// "variables", where the query is <see cref="ReviewThreadsQuery"/> or <see cref="ThreadCommentsQuery"/> letter for letter (constant
    /// words that begin "query("), and the variables are exactly that question's own: an owner's name, a repository's name, a number
    /// above zero and a cursor or null for the first; a thread's id and a cursor or null for the second, each as LlamaTree checks
    /// them. Anything else is not sent.
    /// </summary>
    internal static bool TheQuestion(string? body)
    {
        if (body == null) return false;
        try
        {
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 4 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            var parts = doc.RootElement.EnumerateObject().ToList();
            if (parts is not [{ Name: "query", Value.ValueKind: JsonValueKind.String }, { Name: "variables", Value.ValueKind: JsonValueKind.Object }]) return false;
            var asked = parts[0].Value.GetString();
            if (asked == null || !asked.StartsWith("query(", StringComparison.Ordinal)) return false;
            var values = parts[1].Value.EnumerateObject().ToList();
            static bool After(JsonElement after) => after.ValueKind == JsonValueKind.Null || after.ValueKind == JsonValueKind.String && after.GetString() is { } cursor && Cursor(cursor);
            if (asked is ReviewThreadsQuery or ReviewThreadsPlainQuery or ConversationFactsQuery or ReviewFactsQuery)
                return values is [{ Name: "owner", Value.ValueKind: JsonValueKind.String } owner, { Name: "name", Value.ValueKind: JsonValueKind.String } name, { Name: "number", Value.ValueKind: JsonValueKind.Number } number, { Name: "after" } after]
                    && GitHubNames.Owner(owner.Value.GetString()) && GitHubNames.Repo(name.Value.GetString()) && number.Value.TryGetInt32(out var n) && n > 0 && After(after.Value);
            if (asked is ThreadCommentsQuery or ThreadCommentsPlainQuery)
                return values is [{ Name: "id", Value.ValueKind: JsonValueKind.String } id, { Name: "after" } from] && NodeId(id.Value.GetString()) && After(from.Value);
            return false;
        }
        catch (JsonException) { return false; }
    }

    private GitHubPage Page(Raw raw, GitHubResource? resource)
    {
        if (raw.Status != GitHubStatus.Ok) return new(raw.Status, raw.Message, null, raw.Status == GitHubStatus.NotModified ? raw.ETag : null, null, 0, raw.Principal, raw.ResetAt, raw.Authenticated) { SaysLimit = raw.SaysLimit };
        try
        {
            using var doc = JsonDocument.Parse(raw.Text!, new JsonDocumentOptions { MaxDepth = 64 });
        }
        catch (JsonException) { return new(GitHubStatus.Invalid, "GitHub's answer is not JSON.", null, null, null, raw.Bytes, raw.Principal, null, raw.Authenticated); }
        // The next page is where GitHub says it is only when that is a page of the same thing on the same host. Anything else is not followed, and is said.
        string? next = null;
        var strange = false;
        if (raw.NextLink is { } link)
        {
            if (resource != null && Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0
                && Options.ApiHosts.Values.Contains(uri.Host, StringComparer.Ordinal) && resource.Continues(uri.PathAndQuery)) next = uri.PathAndQuery;
            else strange = true;
        }
        return new(GitHubStatus.Ok, "GitHub answered.", raw.Text, raw.ETag, next, raw.Bytes, raw.Principal, null, raw.Authenticated, NextRefused: strange);
    }

    // ---------------------------------------------------------------- one request

    private static readonly AsyncLocal<Action?> told = new();

    /// <summary>
    /// Called once for every request that is sent from here on by whatever the caller awaits (it goes with the flow of the call, and
    /// ends with the method that set it): how a watch counts what a check of its link sent, whatever that check asked and wherever it
    /// stopped. It is called just before the request goes out, and is to do no more than count; what it throws keeps that request from
    /// being sent and comes out of whatever was asking (how a watch that has spent its life's budget sends nothing more).
    /// </summary>
    internal static Action? Told
    {
        get => told.Value;
        set => told.Value = value;
    }

    private static readonly AsyncLocal<string?> only = new();

    /// <summary>
    /// Who every request sent from here on by whatever the caller awaits has to be asked as (a <see cref="GitHubPage.Principal"/>;
    /// <see cref="Anonymous"/> for no credential). A request that would go out as anyone else is not sent, and ends as
    /// <see cref="CredentialUnavailable"/>: so one reading is never made under two credentials, and nothing is asked without a
    /// credential of what was being read with one. Goes with the flow of the call like <see cref="Told"/>; null for no such bound.
    /// </summary>
    internal static string? Only
    {
        get => only.Value;
        set => only.Value = value;
    }

    /// <summary>What one request came to, before anything is made of the answer.</summary>
    private sealed record Raw(string Status, string Message, string? Text, int Bytes, string? ETag, string? NextLink, bool More, DateTimeOffset? ResetAt, bool Authenticated, string Principal)
    {
        public bool SaysLimit { get; init; }
    }

    /// <summary>Who a credential is, as far as two of them can be told apart, with nothing in it that leads back to the credential.</summary>
    /// <summary>Who would ask <paramref name="host"/> now (<see cref="GitHubPage.Principal"/>), found out from the credential store alone: nothing is sent.</summary>
    public async Task<string> PrincipalAsync(string host, CancellationToken ct = default) => await WhoAsync(host, ct) ?? Anonymous;

    /// <summary>The same, and null when the credential store could not be asked: then who would ask is not known, which is not the same as nobody.</summary>
    public async Task<string?> WhoAsync(string host, CancellationToken ct = default)
    {
        if (ApiHost(host) == null) return Anonymous;
        string? token;
        try { token = await credentials.FindAsync(new RepoHost("github", host, "", "", ""), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception) { return null; }
        return PrincipalOf(string.IsNullOrWhiteSpace(token) ? null : token);
    }

    /// <summary>Goes through everything in <paramref name="node"/>, which finds a name that is there twice in one object (it throws then).</summary>
    private static void Whole(System.Text.Json.Nodes.JsonNode? node)
    {
        if (node is System.Text.Json.Nodes.JsonObject o) foreach (var (_, value) in o) Whole(value);
        else if (node is System.Text.Json.Nodes.JsonArray a) foreach (var value in a) Whole(value);
    }

    private static string PrincipalOf(string? token) =>
        token == null ? Anonymous : "credential-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("llamatree.github.principal\n" + token)))[..16];

    /// <summary>One GET of <paramref name="pathAndQuery"/> (made by the methods above from checked names only) on the API host of <paramref name="host"/>.</summary>
    private async Task<GitHubAnswer<T>> GetAsync<T>(string host, string pathAndQuery, Func<JsonElement, T> read, CancellationToken ct) where T : class
    {
        var raw = await SendAsync(host, HttpMethod.Get, pathAndQuery, null, null, ct);
        GitHubAnswer<T> Ended(string status, string message) => new(status, null, message, raw.ResetAt, Authenticated: raw.Authenticated);
        if (raw.Status != GitHubStatus.Ok) return Ended(raw.Status, raw.Message);
        try
        {
            using var doc = JsonDocument.Parse(raw.Text!, new JsonDocumentOptions { MaxDepth = 64 });
            return new(GitHubStatus.Ok, read(doc.RootElement), "GitHub answered.", More: raw.More, Authenticated: raw.Authenticated);
        }
        catch (JsonException) { return Ended(GitHubStatus.Invalid, "GitHub's answer is not JSON."); }
        catch (FormatException ex) { return Ended(GitHubStatus.Invalid, ex.Message); }   // GitHubJson's own words: a property's name, nothing of the answer
        // Nothing in the reading is meant to throw anything else. Should a shape nobody thought of do so, it is still an answer that can't be read, not a failure of the caller's.
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OverflowException or KeyNotFoundException or IndexOutOfRangeException) { return Ended(GitHubStatus.Invalid, "GitHub's answer is not of the shape that is read."); }
    }

    /// <summary>
    /// One request: a GET, or one of the two POSTs there are (<see cref="TheQuestion"/>), of <paramref name="pathAndQuery"/>
    /// on the API host of <paramref name="host"/>.
    /// </summary>
    private async Task<Raw> SendAsync(string host, HttpMethod method, string pathAndQuery, GitHubCondition? unless, string? body, CancellationToken ct, string? must = null)
    {
        ct.ThrowIfCancellationRequested();
        Raw Not(string message) => new(GitHubStatus.NotAllowed, message, null, 0, null, null, false, null, false, Anonymous);
        var question = method == HttpMethod.Post && pathAndQuery == "/graphql" && TheQuestion(body);
        if (!(method == HttpMethod.Get && body == null) && !question) return Not("Nothing was asked: LlamaTree only reads from GitHub.");
        if (ApiHost(host) is not { } api)
            return Not("Nothing was asked: LlamaTree asks GitHub.com only, and that is another host.");
        // Made here and checked again as a whole: HTTPS, that host and no other, its own port, and no name or password in it.
        if (!Uri.TryCreate($"https://{api}{pathAndQuery}", UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.Equals(uri.Host, api, StringComparison.Ordinal)
            || !uri.IsDefaultPort || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0)
            return Not("Nothing was asked: the address would not have been GitHub's.");

        string? token;
        try { token = await credentials.FindAsync(new RepoHost("github", host, "", "", ""), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        // A store that can't be asked is not "no credential": who would be asking is not known, so nothing is asked. (Asked without one,
        // a private repository answers "no such thing", which was then taken for access lost.)
        catch (Exception) { return new(CredentialUnavailable, "Nothing was asked: the credential store could not be asked just now, so who would be asking is not known.", null, 0, null, null, false, null, false, Anonymous); }
        if (string.IsNullOrWhiteSpace(token)) token = null;
        var authenticated = token != null;
        var principal = PrincipalOf(token);
        Raw Ended(string status, string message, DateTimeOffset? resetAt = null, string? etag = null) => new(status, message, null, 0, etag, null, false, resetAt, authenticated, principal);
        // Asked as whoever the caller said, or not at all.
        if ((must ?? only.Value) is { } who && who != principal)
            return Ended(CredentialUnavailable, "Nothing was asked: the credential is not the one this was being read with (it changed, or there is none now).");
        // GitHub answers the one question to no one without a credential, so it isn't asked without one.
        if (question && token == null) return Ended(GitHubStatus.Unauthorized, "GitHub wants a credential for this, and none is stored.");
        // A validator is sent only by whoever it was given to: someone else's unchanged page is not this one's.
        var validator = unless != null && unless.Principal == principal && Validator(unless.ETag) ? unless.ETag : null;

        using var limit = new CancellationTokenSource(Options.Timeout, Time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        try
        {
            using var request = new HttpRequestMessage(method, uri);
            request.Headers.UserAgent.ParseAdd("LlamaTree");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (validator != null) request.Headers.TryAddWithoutValidation("If-None-Match", validator);
            if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            told.Value?.Invoke();
            using var response = await http.SendAsync(request, both.Token);

            // A handler that followed a redirect by itself says where the answer came from. Anywhere but where it was asked is not an answer.
            if (response.RequestMessage?.RequestUri is { } from && from != uri)
                return Ended(GitHubStatus.Redirected, "GitHub's answer came from another address than was asked. It was not read.");
            var code = (int)response.StatusCode;
            if (code == 304 && validator != null)
            {
                // Unchanged is said of the validator that was sent. One that names another is not an answer to the question.
                var named = ETagOf(response);
                return named == null || Weak(named) == Weak(validator)
                    ? Ended(GitHubStatus.NotModified, "GitHub answered that this has not changed since it was read.", etag: validator)
                    : Ended(GitHubStatus.Invalid, "GitHub answered that something else than was asked about has not changed.");
            }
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
                    // A time that is past already says "now": never a time before the asking, which nothing can wait for.
                    if (reset is { } said && said < Time.GetUtcNow()) reset = Time.GetUtcNow();
                    // Written the one way whatever the machine's language and calendar are.
                    return Ended(GitHubStatus.RateLimited, "GitHub was asked too often." + (reset is { } at ? $" It says to ask again at {at.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC." : " It didn't say when to ask again."), reset);
                }
                // A 403 with no word of a limit in its headers. GitHub sends one for a credential that may not read this, and also for
                // asking too fast (its secondary limits) when it leaves the headers out. Only its text differs, and that is not taken as fact.
                // Whether its message names a limit is looked at for one thing: whether asking again later can help. Nothing of the message is kept.
                var saysLimit = false;
                try
                {
                    if (response.Content.Headers.ContentLength is null or <= 65536 && await BodyAsync(response, both.Token) is { Length: <= 65536 } refusal)
                    {
                        using var doc = JsonDocument.Parse(refusal, new JsonDocumentOptions { MaxDepth = 8 });
                        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String && message.GetString() is { } words)
                            saysLimit = words.Contains("rate limit", StringComparison.OrdinalIgnoreCase) || words.Contains("abuse", StringComparison.OrdinalIgnoreCase);
                    }
                }
                catch (JsonException) { }
                return Ended(GitHubStatus.Forbidden, "GitHub refused this (403) and its headers don't say why: the credential may lack the permission, or GitHub was asked too fast.") with { SaysLimit = saysLimit };
            }
            if (code is 404 or 410) return Ended(GitHubStatus.NotFound, "GitHub answered that there is no such thing. It answers the same for what the credential may not see.");
            if (code >= 500) return Ended(GitHubStatus.ServerError, "GitHub answered that it failed.");
            if (code != 200) return Ended(GitHubStatus.Invalid, $"GitHub answered {code.ToString(CultureInfo.InvariantCulture)}, which is not an answer to the question.");

            if (response.Content.Headers.ContentLength > Options.MaxResponseBytes) return Ended(GitHubStatus.TooLarge, "GitHub's answer is larger than LlamaTree reads.");
            if (await BodyAsync(response, both.Token) is not { } bytes) return Ended(GitHubStatus.TooLarge, "GitHub's answer is larger than LlamaTree reads.");
            var text = Encoding.UTF8.GetString(bytes);
            // An answer never has the credential in it. Should one repeat it, it goes no further than here. One of fewer characters than
            // are looked for (CredentialScrub.MinLength) is in every answer by chance, in names too: replacing it would leave no answer to read.
            if (token is { Length: >= CredentialScrub.MinLength } && text.Contains(token, StringComparison.Ordinal)) text = text.Replace(token, Scrubbed, StringComparison.Ordinal);
            // And again once the answer is read as JSON, where an escape is the character it stands for: every text
            // and name in it is looked at for the credential as it is and encoded (see CredentialScrub for which ways).
            // Without a credential there is nothing to look for, and the answer is gone through all the same: a name twice in one object is no answer to go by.
            {
                try
                {
                    var parsed = System.Text.Json.Nodes.JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = 64 });
                    if (token != null) text = CredentialScrub.Clean(parsed, token)?.ToJsonString() ?? "null";
                    else Whole(parsed);
                }
                catch (JsonException) { return Ended(GitHubStatus.Invalid, "GitHub's answer is not JSON."); }
                // A name twice in one object, or some other shape nobody thought of: an answer that can't be read, not a failure of the caller's.
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OverflowException or KeyNotFoundException or IndexOutOfRangeException) { return Ended(GitHubStatus.Invalid, "GitHub's answer is not of the shape that is read."); }
            }
            var links = response.Headers.TryGetValues("Link", out var values) ? values.ToList() : [];
            var following = NextOf(links, token);
            return new(GitHubStatus.Ok, "GitHub answered.", text, bytes.Length, ETagOf(response), following, following != null, null, authenticated, principal);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (OperationCanceledException) { return Ended(GitHubStatus.TimedOut, "GitHub didn't answer in time."); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException)
        {
            // What failed is not said in its own words: they are the network's, and may hold what was sent.
            return Ended(GitHubStatus.Offline, "GitHub couldn't be reached.");
        }
    }

    /// <summary>Whether <paramref name="text"/> is a validator as GitHub gives one: a quoted word, strong or weak, of a length.</summary>
    private static bool Validator(string? text) =>
        text is { Length: >= 2 and <= 200 } && text.All(c => c > ' ' && c < 0x7f) && Weak(text) is { Length: >= 2 } quoted && quoted[0] == '"' && quoted[^1] == '"' && quoted.Count(c => c == '"') == 2;

    private static string Weak(string etag) => etag.StartsWith("W/", StringComparison.Ordinal) ? etag[2..] : etag;

    private static string? ETagOf(HttpResponseMessage response) =>
        response.Headers.TryGetValues("ETag", out var values) && values.FirstOrDefault()?.Trim() is { } value && Validator(value) ? value : null;

    /// <summary>The relations a page of a list is given by (RFC 8288's and GitHub's): any other is not understood.</summary>
    private static readonly string[] Relations = ["next", "prev", "first", "last"];

    /// <summary>
    /// The address GitHub gives for the next page (<c>Link: &lt;…&gt;; rel="next"</c>), as text and unchecked. The relation is read as
    /// the header has it: quoted or not, in any case, one word or several ("prev next"). Empty for a next page that can't be an address
    /// or has the credential in it, for two that differ, and when no next page is named and something in the header is not understood (a
    /// link with no relation, with one that is none of <see cref="Relations"/>, or cut off): then it is not known that the list ends
    /// here. Null when the header is understood and names none.
    /// </summary>
    private static string? NextOf(IEnumerable<string> links, string? token)
    {
        string? next = null;
        var strange = false;
        foreach (var part in links.SelectMany(l => l.Split(',')))
        {
            if (part.Trim().Length == 0) continue;
            var pieces = part.Split(';');
            var relations = pieces.Skip(1).Select(p => p.Trim()).Where(p => p.IndexOf('=') is > 0 and var eq && p[..eq].Trim().Equals("rel", StringComparison.OrdinalIgnoreCase)).Select(p => p[(p.IndexOf('=') + 1)..].Trim()).ToList();
            if (relations is not [var relation]) { strange = true; continue; }
            if (relation is ['"', .., '"'] and { Length: >= 2 }) relation = relation[1..^1];
            if (relation.Contains('"')) { strange = true; continue; }
            var words = relation.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words.Any(w => !Relations.Contains(w, StringComparer.OrdinalIgnoreCase))) { strange = true; continue; }
            if (!words.Contains("next", StringComparer.OrdinalIgnoreCase)) continue;
            var address = pieces[0].Trim();
            if (address.Length is < 3 or > 2000 || address[0] != '<' || address[^1] != '>') return "";
            address = address[1..^1];
            if (token != null && address.Contains(token, StringComparison.Ordinal) || next != null && next != address) return "";
            next = address;
        }
        return next ?? (strange ? "" : null);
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

/// <summary>Something of a repository that is read a page at a time. Made only by <see cref="GitHubEndpoints"/>, from names, numbers and commits that were checked.</summary>
internal sealed record GitHubResource
{
    internal GitHubResource(string name, string owner, string repo, string tail, string query, string? items = null, bool single = false) =>
        (Name, Owner, Repo, Tail, Query, Items, Single) = (name, owner, repo, tail, query, items, single);

    /// <summary>What it is, for whoever keeps pages apart ("checkRuns").</summary>
    public string Name { get; }
    public string Owner { get; }
    public string Repo { get; }
    /// <summary>The path after the repository's own.</summary>
    public string Tail { get; }
    /// <summary>The first page's query, without "?".</summary>
    public string Query { get; }
    /// <summary>For a list GitHub wraps in an object: the property the list is under (beside <c>total_count</c>). Null for a plain list, or one thing.</summary>
    public string? Items { get; }
    /// <summary>Whether it is one thing and no list.</summary>
    public bool Single { get; }
    /// <summary>GitHub's number for the repository, where it is known: a next page GitHub names by that number is this resource's only under that number.</summary>
    public long? RepositoryId { get; init; }

    /// <summary>How many things a page holds at most (<c>per_page</c> in <see cref="Query"/>); GitHub's own thirty where the question doesn't say.</summary>
    public int PerPage => Query.Split('&').Select(p => p.Split('=')).FirstOrDefault(p => p is ["per_page", _]) is [_, var said] && int.TryParse(said, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0 ? count : 30;

    /// <summary>
    /// The same list asked for in pages of <paramref name="perPage"/> things, for one whose page of more is a larger answer than is
    /// read; null when it is one thing, when its question names no page size, or when its pages are that small already.
    /// </summary>
    public GitHubResource? Smaller(int perPage)
    {
        const string size = "per_page=";
        if (Single || perPage <= 0 || perPage >= PerPage || !Query.Split('&').Any(p => p.StartsWith(size, StringComparison.Ordinal))) return null;
        var query = string.Join('&', Query.Split('&').Select(p => p.StartsWith(size, StringComparison.Ordinal) ? size + perPage.ToString(CultureInfo.InvariantCulture) : p));
        return new(Name, Owner, Repo, Tail, query, Items, Single) { RepositoryId = RepositoryId };
    }

    /// <summary>The first page: path and query.</summary>
    public string First => $"/repos/{Owner}/{Repo}{Tail}{(Query.Length > 0 ? "?" + Query : "")}";

    /// <summary>
    /// Whether <paramref name="pathAndQuery"/> is a further page of this very thing: the same path (GitHub also names
    /// a repository by its number there, <c>/repositories/{id}</c>), and a query of the plain kind a page has.
    /// </summary>
    public bool Continues(string pathAndQuery)
    {
        if (Single || pathAndQuery.Length > 2000) return false;
        var cut = pathAndQuery.IndexOf('?');
        if (cut <= 0 || cut == pathAndQuery.Length - 1) return false;
        var (path, query) = (pathAndQuery[..cut], pathAndQuery[(cut + 1)..]);
        if (!query.All(c => char.IsAsciiLetterOrDigit(c) || c is '=' or '&' or '_' or '-' or '.' or '%' or '+' or '~')) return false;
        // The question's own query again, word for word, and beside it only where in the list to go on: a page after the first, or a cursor.
        var mine = Query.Length == 0 ? [] : Query.Split('&').ToList();
        var paging = 0;
        foreach (var part in query.Split('&'))
        {
            if (mine.Remove(part)) continue;
            var eq = part.IndexOf('=');
            if (eq <= 0) return false;
            var (name, value) = (part[..eq], part[(eq + 1)..]);
            var further = name == "page" ? value.Length is > 0 and <= 9 && value.All(char.IsAsciiDigit) && int.Parse(value, CultureInfo.InvariantCulture) >= 2
                : name is "after" or "cursor" && value.Length > 0;
            if (!further || ++paging > 1) return false;
        }
        if (mine.Count > 0 || paging != 1) return false;
        if (string.Equals(path, $"/repos/{Owner}/{Repo}{Tail}", StringComparison.OrdinalIgnoreCase)) return true;
        const string byId = "/repositories/";
        if (!path.StartsWith(byId, StringComparison.Ordinal)) return false;
        var rest = path[byId.Length..];
        var end = rest.IndexOf('/');
        if (end is <= 0 or > 19 || !rest[..end].All(char.IsAsciiDigit) || !string.Equals(rest[end..], Tail, StringComparison.OrdinalIgnoreCase)) return false;
        // By its number only where the number is known to be this repository's.
        return RepositoryId is { } known && rest[..end] == known.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Everything of a pull request that is read from GitHub's REST API, each a GET of an address made here from a
/// repository's names, a number GitHub gave, or a commit's full id. Null for anything that is not one of those: then
/// nothing is asked.
/// </summary>
internal static class GitHubEndpoints
{
    private static bool Named(string owner, string repo) => GitHubNames.Owner(owner) && GitHubNames.Repo(repo);
    private static string N(long number) => number.ToString(CultureInfo.InvariantCulture);
    private static GitHubResource? When(bool ok, Func<GitHubResource> make) => ok ? make() : null;
    private static bool BranchName(string branch) => FactRules.Ref("refs/heads/" + branch) && branch.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.');
    private const string Hundred = "per_page=100";

    /// <summary><c>GET /repos/{owner}/{repo}/pulls/{number}</c>.</summary>
    public static GitHubResource? Pull(string owner, string repo, int number) => When(Named(owner, repo) && number > 0, () => new("pull", owner, repo, $"/pulls/{N(number)}", "", single: true));
    /// <summary><c>GET /repos/{owner}/{repo}/commits/{commit}</c>: a commit, for its parents (the test merge's).</summary>
    public static GitHubResource? Commit(string owner, string repo, string commit) => When(Named(owner, repo) && GitIds.Full(commit), () => new("commit", owner, repo, $"/commits/{commit}", "", single: true));
    /// <summary><c>GET …/commits/{commit}/check-runs?filter=all</c>: every check run of the commit, earlier goes included.</summary>
    public static GitHubResource? CheckRuns(string owner, string repo, string commit) => When(Named(owner, repo) && GitIds.Full(commit), () => new("checkRuns", owner, repo, $"/commits/{commit}/check-runs", Hundred + "&filter=all", "check_runs"));
    /// <summary><c>GET …/commits/{commit}/check-suites</c>.</summary>
    public static GitHubResource? CheckSuites(string owner, string repo, string commit) => When(Named(owner, repo) && GitIds.Full(commit), () => new("checkSuites", owner, repo, $"/commits/{commit}/check-suites", Hundred, "check_suites"));
    /// <summary><c>GET …/check-runs/{id}/annotations</c>, by the id GitHub gave the check run.</summary>
    public static GitHubResource? Annotations(string owner, string repo, long checkRun) => When(Named(owner, repo) && checkRun > 0, () => new("annotations", owner, repo, $"/check-runs/{N(checkRun)}/annotations", "per_page=50"));
    /// <summary><c>GET …/commits/{commit}/statuses</c>: every status of the commit, older ones too.</summary>
    public static GitHubResource? Statuses(string owner, string repo, string commit) => When(Named(owner, repo) && GitIds.Full(commit), () => new("statuses", owner, repo, $"/commits/{commit}/statuses", Hundred));
    /// <summary><c>GET …/commits/{commit}/status</c>: the latest status of each context, and what they come to.</summary>
    public static GitHubResource? CombinedStatus(string owner, string repo, string commit) => When(Named(owner, repo) && GitIds.Full(commit), () => new("combinedStatus", owner, repo, $"/commits/{commit}/status", Hundred, "statuses"));
    /// <summary><c>GET …/actions/runs?head_sha={commit}</c>: the workflow runs of the commit, which is where a run's id is taken from.</summary>
    public static GitHubResource? ActionsRuns(string owner, string repo, string commit) => When(Named(owner, repo) && GitIds.Full(commit), () => new("actionsRuns", owner, repo, "/actions/runs", $"head_sha={commit}&" + Hundred, "workflow_runs"));
    /// <summary><c>GET …/actions/runs/{run_id}</c>: a run as it stands, which is its latest go.</summary>
    public static GitHubResource? ActionsRun(string owner, string repo, long run) => When(Named(owner, repo) && run > 0, () => new("actionsRun", owner, repo, $"/actions/runs/{N(run)}", "", single: true));
    /// <summary><c>GET …/actions/runs/{run_id}/attempts/{attempt_number}</c>: an earlier go at a run.</summary>
    public static GitHubResource? ActionsAttempt(string owner, string repo, long run, int attempt) => When(Named(owner, repo) && run > 0 && attempt > 0, () => new("actionsAttempt", owner, repo, $"/actions/runs/{N(run)}/attempts/{N(attempt)}", "", single: true));
    /// <summary><c>GET …/actions/runs/{run_id}/attempts/{attempt_number}/jobs</c>.</summary>
    public static GitHubResource? ActionsJobs(string owner, string repo, long run, int attempt) => When(Named(owner, repo) && run > 0 && attempt > 0, () => new("actionsJobs", owner, repo, $"/actions/runs/{N(run)}/attempts/{N(attempt)}/jobs", Hundred, "jobs"));
    /// <summary><c>GET …/pulls/{number}/reviews</c>.</summary>
    public static GitHubResource? Reviews(string owner, string repo, int number) => When(Named(owner, repo) && number > 0, () => new("reviews", owner, repo, $"/pulls/{N(number)}/reviews", Hundred));
    /// <summary><c>GET …/pulls/{number}/comments</c>: comments on lines of the change.</summary>
    public static GitHubResource? ReviewComments(string owner, string repo, int number) => When(Named(owner, repo) && number > 0, () => new("reviewComments", owner, repo, $"/pulls/{N(number)}/comments", Hundred));
    /// <summary><c>GET …/issues/{number}/comments</c>: the conversation.</summary>
    public static GitHubResource? Conversation(string owner, string repo, int number) => When(Named(owner, repo) && number > 0, () => new("conversation", owner, repo, $"/issues/{N(number)}/comments", Hundred));
    /// <summary><c>GET …/branches/{branch}</c>: whether the branch is protected at all.</summary>
    public static GitHubResource? Branch(string owner, string repo, string branch) => When(Named(owner, repo) && BranchName(branch), () => new("branch", owner, repo, $"/branches/{branch}", "", single: true));
    /// <summary><c>GET …/branches/{branch}/protection</c>: what the branch's protection requires. Often only an administrator may read it.</summary>
    public static GitHubResource? Protection(string owner, string repo, string branch) => When(Named(owner, repo) && BranchName(branch), () => new("protection", owner, repo, $"/branches/{branch}/protection", "", single: true));
    /// <summary><c>GET …/rules/branches/{branch}</c>: the rules of every ruleset that applies to the branch.</summary>
    public static GitHubResource? BranchRules(string owner, string repo, string branch) => When(Named(owner, repo) && BranchName(branch), () => new("branchRules", owner, repo, $"/rules/branches/{branch}", Hundred));
}

/// <summary>The validator a page was read with, and whose credential it was given to.</summary>
internal sealed record GitHubCondition(string ETag, string Principal);

/// <summary>What asking for one page came to.</summary>
/// <param name="Status">A <see cref="GitHubStatus"/>; <see cref="GitHubStatus.NotModified"/> when the page was asked for unless changed, and has not.</param>
/// <param name="Message">For a person, in LlamaTree's own words.</param>
/// <param name="Body">The answer as text that is JSON, with the credential taken out should it be in there; there exactly when the status is <see cref="GitHubStatus.Ok"/>. Everything in it is someone else's text.</param>
/// <param name="ETag">The validator GitHub gave with the page; for <see cref="GitHubStatus.NotModified"/>, the one that was sent.</param>
/// <param name="Next">The next page, when GitHub named one that is a page of the same thing: to hand to <see cref="GitHubClient.ReadAsync"/> again.</param>
/// <param name="Principal">Who asked, as far as one credential is told from another (<see cref="GitHubClient.Anonymous"/> for none). Nothing of the credential.</param>
/// <param name="NextRefused">GitHub named a next page that is somewhere else, or of something else. It is not followed, and what was read is not all there is.</param>
internal sealed record GitHubPage(string Status, string Message, string? Body, string? ETag, string? Next, int Bytes, string Principal, DateTimeOffset? ResetAt = null, bool Authenticated = false, bool NextRefused = false)
{
    /// <summary>
    /// For <see cref="GitHubStatus.Forbidden"/>: the refusal's own message names a rate limit or abuse detection, though no header
    /// did. Not gone by for anything but whether asking again later can help (<see cref="GitHubClears"/>): the words are GitHub's,
    /// and none of them is kept. UNVERIFIED: that GitHub's secondary limit says so in its message.
    /// </summary>
    public bool SaysLimit { get; init; }

    public bool Ok => Status == GitHubStatus.Ok && Body != null;
}
