namespace LlamaTree.Git.GitHub;

/// <summary>Where the credential for a host comes from. Never asks the person anything: there is one stored, or there is none.</summary>
internal interface IGitCredentials
{
    /// <summary>The stored credential for <paramref name="host"/>, or null when there is none.</summary>
    Task<string?> FindAsync(RepoHost host, CancellationToken ct = default);

    /// <summary>The host turned the credential down: the next lookup asks the store again.</summary>
    void Forget(RepoHost host);
}

/// <summary>Not there yet (G1 of LT-244-P56-01): the shape only.</summary>
internal sealed class StoredGitCredentials(Func<string, Task<string?>>? fill = null, TimeProvider? time = null) : IGitCredentials
{
    public static StoredGitCredentials Shared { get; } = new();

    public Task<string?> FindAsync(RepoHost host, CancellationToken ct = default) => throw new NotImplementedException("Not there yet." + (fill, time));

    public void Forget(RepoHost host) => throw new NotImplementedException("Not there yet.");
}
