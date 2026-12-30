namespace LlamaTree.Git.GitHub;

/// <summary>What a client asks, and how much of an answer it takes.</summary>
internal sealed record GitHubClientOptions
{
    /// <summary>The hosts requests go to: a host's canonical name, and the host its API answers on. GitHub.com only, unless someone adds another.</summary>
    public IReadOnlyDictionary<string, string> ApiHosts { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["github.com"] = "api.github.com" };
    /// <summary>The most of one answer that is read.</summary>
    public int MaxResponseBytes { get; init; } = 2 << 20;
    /// <summary>How long one request may take, answer and all.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);
}

/// <summary>Not there yet (G1 of LT-244-P56-01): the shape only.</summary>
internal sealed class GitHubClient(HttpMessageHandler handler, IGitCredentials credentials, TimeProvider? time = null, GitHubClientOptions? options = null) : IDisposable
{
    private static GitHubAnswer<T> NotYet<T>() where T : class => new(GitHubStatus.NotAllowed, null, "Not there yet.");

    public TimeProvider Time => time ?? TimeProvider.System;
    public GitHubClientOptions Options => options ?? new();

    public static HttpMessageHandler NetworkHandler() => throw new NotImplementedException("Not there yet.");
    public bool Allows(string host) => false;
    public Task<GitHubAnswer<GitHubRepository>> RepositoryAsync(string host, string owner, string repo, CancellationToken ct = default) => Task.FromResult(NotYet<GitHubRepository>());
    public Task<GitHubAnswer<GitHubPull>> PullRequestAsync(string host, string owner, string repo, int number, CancellationToken ct = default) => Task.FromResult(NotYet<GitHubPull>());
    public Task<GitHubAnswer<GitHubPullList>> OpenPullRequestsAsync(string host, string owner, string repo, string headOwner, string branch, CancellationToken ct = default) => Task.FromResult(NotYet<GitHubPullList>());
    public Task<GitHubAnswer<GitHubRead>> CanListPullRequestsAsync(string host, string owner, string repo, CancellationToken ct = default) => Task.FromResult(NotYet<GitHubRead>());
    public Task<GitHubAnswer<GitHubRead>> CanReadChecksAsync(string host, string owner, string repo, string commit, CancellationToken ct = default) => Task.FromResult(NotYet<GitHubRead>());
    public Task<GitHubAnswer<GitHubRead>> CanReadActionsAsync(string host, string owner, string repo, string commit, CancellationToken ct = default) => Task.FromResult(NotYet<GitHubRead>());
    public Task<GitHubAnswer<GitHubRead>> CanReadReviewsAsync(string host, string owner, string repo, int number, CancellationToken ct = default) => Task.FromResult(NotYet<GitHubRead>());

    public void Dispose() => _ = (handler, credentials);
}
