using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

// The watcher supplies its branch incarnation (including reported delete/recreate),
// policy, outstanding feedback and check decision. Unknown protection, permissions
// or an incomplete observation must withhold leave. Never derive leave from a PR.
internal sealed record PublicationPolicy(string Generation, bool Allowed, bool Protected,
    IReadOnlyList<string> Feedback, PrChecksDecision? Checks, PrTestMerge? Merge = null);

/// <summary>
/// One sender, one authenticated account. Separate from the read-only GitHubClient.
/// No arbitrary URLs, redirects, credential fallback, write retries or response logs.
/// Use GitHubClient.NetworkHandler for a live window. Tests provide an in-memory handler.
/// </summary>
internal sealed partial class GitHubPublication(string owner, string repo, IGitCredentials credentials,
    HttpMessageHandler handler, Func<PrLink, CancellationToken, Task<PublicationPolicy>> policy, TimeProvider? time = null)
    : IPublicationHost, IDisposable
{
    private readonly HttpMessageInvoker http = new(handler);
    private string? credential;
    private string? draftFor;
    private string Root => $"/repos/{owner}/{repo}";
    private static IOException Incomplete() => new("The authenticated repository, branches or pull requests could not be read in full.");

    private void Check(PrLink link)
    {
        if (link.Host != "github.com" || !GitHubNames.Owner(owner) || !GitHubNames.Repo(repo) ||
            link.Problem != null || link.HeadRepositoryId != link.BaseRepositoryId || link.HeadRef == link.BaseRef ||
            !link.HeadRef.StartsWith("refs/heads/", StringComparison.Ordinal) ||
            !link.BaseRef.StartsWith("refs/heads/", StringComparison.Ordinal) ||
            PullRequestRefs.RefProblem(link.HeadRef) != null || PullRequestRefs.RefProblem(link.BaseRef) != null)
            throw Incomplete();
    }

    private async Task<HttpResponseMessage> Request(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, "https://api.github.com" + path);
        request.Headers.UserAgent.ParseAdd("LlamaTree");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential ?? throw Incomplete());
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        if (body != null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        var response = await http.SendAsync(request, ct);
        if (response.RequestMessage?.RequestUri is { } actual && actual != request.RequestUri)
        {
            response.Dispose();
            throw Incomplete();
        }
        if (response.StatusCode == HttpStatusCode.Unauthorized) credentials.Forget(new("github", "github.com", "", "", ""));
        return response;
    }

    private async Task<JsonElement> Get(string path, CancellationToken ct, bool absent = false)
    {
        using var response = await Request(HttpMethod.Get, path, null, ct);
        if (absent && response.StatusCode == HttpStatusCode.NotFound) return default;
        if (response.StatusCode != HttpStatusCode.OK || response.Headers.Contains("Link")) throw Incomplete();
        await response.Content.LoadIntoBufferAsync(4 << 20, ct);
        var data = await response.Content.ReadAsByteArrayAsync(ct);
        using var doc = JsonDocument.Parse(data, new JsonDocumentOptions { AllowDuplicateProperties = false });
        return doc.RootElement.Clone();
    }

    private static string Text(JsonElement item, string key) => item.GetProperty(key).GetString() ?? throw Incomplete();

    private async Task<(string? Sha, bool Protected)> Branch(string branch, bool absent, CancellationToken ct)
    {
        var data = await Get($"{Root}/branches/{Uri.EscapeDataString(branch)}", ct, absent);
        if (data.ValueKind == JsonValueKind.Undefined) return (null, false);
        if (Text(data, "name") != branch) throw Incomplete();
        return (Text(data.GetProperty("commit"), "sha"), data.GetProperty("protected").GetBoolean());
    }

    public async Task<PublicationReading> ReadAsync(PrLink link, CancellationToken ct)
    {
        draftFor = null;
        Check(link);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        ct = limit.Token;
        var clock = time ?? TimeProvider.System;
        var at = clock.GetUtcNow();
        try
        {
            var key = await credentials.FindAsync(new("github", link.Host, "", "", ""), ct);
            if (string.IsNullOrWhiteSpace(key) || credential != null && credential != key) throw Incomplete();
            credential = key;
            var permission = await policy(link, ct);
            var actor = Text(await Get("/user", ct), "node_id");
            var info = await Get(Root, ct);
            var repository = GitHubJson.Repository(info);
            if (!GitHubNames.NodeId(actor) || repository.Ref.NodeId != link.BaseRepositoryId ||
                repository.Ref.FullName != owner + "/" + repo || repository.Fork) throw Incomplete();
            bool mayWrite = info.GetProperty("permissions").GetProperty("push").GetBoolean();
            string head = link.HeadRef[11..], into = link.BaseRef[11..];
            var pulls = new List<PublishedPull>();
            bool open = true;
            void Add(JsonElement row)
            {
                var p = GitHubJson.Pull(row);
                if (p.Head.Repo?.NodeId != link.HeadRepositoryId || p.Base.Repo?.NodeId != link.BaseRepositoryId ||
                    p.Head.Ref != head || p.Base.Ref != into || link.Number != null &&
                    (p.Number != link.Number || p.NodeId != link.NodeId)) throw Incomplete();
                open &= p.State == "open" && p.Merged != true;
                var author = Text(row.GetProperty("user"), "node_id");
                var digest = row.GetProperty("body").GetString() is { } body ? new DraftText(Text(row, "title"), body).Digest : null;
                pulls.Add(new(link.Confirm(p.Number, p.NodeId), p.Head.Sha, p.Base.Sha, p.Draft && open, author, digest));
            }
            if (link.Number != null) Add(await Get($"{Root}/pulls/{link.Number}", ct));
            else
            {
                string pair = $"state=all&head={Uri.EscapeDataString(owner + ":" + head)}&base={Uri.EscapeDataString(into)}&per_page=100";
                foreach (var row in (await Get($"{Root}/pulls?{pair}", ct)).EnumerateArray()) Add(row);
            }
            var b = await Branch(into, false, ct);
            var h = await Branch(head, true, ct);
            bool blocked = permission.Protected || h.Protected;
            if (link.Number == null && pulls.Count == 0 && mayWrite && !blocked && permission.Allowed && h.Sha != null)
                draftFor = link.Fingerprint;
            return new(link, repository.Ref.FullName, actor, permission.Generation, h.Sha, b.Sha!, mayWrite,
                blocked, permission.Allowed && open, pulls, permission.Feedback, permission.Checks, at, permission.Merge);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            throw Incomplete();
        }
    }

    private async Task<HostDelivery> Post(string path, object body, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await Request(HttpMethod.Post, path, body, limit.Token);
        return response.StatusCode switch
        {
            HttpStatusCode.Created or HttpStatusCode.OK or HttpStatusCode.Accepted => HostDelivery.Sent,
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound => HostDelivery.Refused,
            _ => HostDelivery.Unknown
        };
    }

    public Task<HostDelivery> CreateDraftAsync(PrLink link, DraftText text, CancellationToken ct)
    {
        Check(link);
        if (Interlocked.Exchange(ref draftFor, null) != link.Fingerprint) throw Incomplete();
        return Post(Root + "/pulls", new
        {
            head = link.HeadRef[11..], @base = link.BaseRef[11..], title = text.Title, body = text.Body, draft = true
        }, ct);
    }

    public void Dispose()
    {
        credential = null;
        http.Dispose();
    }
}
