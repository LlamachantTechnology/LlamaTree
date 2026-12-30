using LlamaTree.Git;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// What a pull request's preparation is given to work with beside the repository: handed to
/// <see cref="PullRequestHeads"/> when a window makes one, and by it or its caller to every operation that starts
/// git. Nothing of this is read from a static that anything in the process could set. The app makes one, in one
/// place (<see cref="Default"/>); a test makes its own.
/// </summary>
internal sealed record PullRequestHeadsOptions
{
    /// <summary>The app's own: nothing added to git's variables, the empty folder and file under the app's data, the system's clock, and a remote's addresses as git says them.</summary>
    public static PullRequestHeadsOptions Default { get; } = new();

    /// <summary>
    /// Variables given to every git command first, before anything else is set, so that they can change none of the
    /// safety variables: with them a test gives the code a global configuration of its own, whatever the machine's is.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Isolation { get; init; } = new Dictionary<string, string?>();

    /// <summary>Where the folder with no hooks in it and the file with nothing in it are kept; null for a folder under the app's data.</summary>
    public string? SafeRoot { get; init; }

    /// <summary>The clock a permit to send is dated by and later asked against. Never a caller's word.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>
    /// What the person named for this project beside the one list of files that are not an ordinary change
    /// (<see cref="PullRequestProtected"/>): files no task changes, and files changed only where they are named.
    /// Nothing by default; filled from the project's settings by whoever makes these options.
    /// </summary>
    public ProjectProtected Project { get; init; } = ProjectProtected.None;

    /// <summary>Who says what addresses a remote has: git, in the app.</summary>
    public IRemoteAddresses Addresses { get; init; } = GitRemoteAddresses.Instance;

    /// <summary>
    /// What a diff git gave is taken for before it is judged and shown; null in the app: as git gave it. A test's
    /// way to give the code a diff git doesn't give here any more (one that says of a text only that binaries
    /// differ), so that what is done with such a diff is tried itself. Nothing sets it but a test.
    /// </summary>
    public Func<string, string>? DiffSeen { get; init; }
}

/// <summary>The addresses a remote of a checkout has, as git would use them: every one it fetches from and every one a push to it would go to.</summary>
/// <param name="Fetch">What <c>git remote get-url --all</c> says: after any rewriting the settings ask for.</param>
/// <param name="Push">What <c>git remote get-url --push --all</c> says: a push address of its own, or the fetch address, after any rewriting for pushes.</param>
internal sealed record RemoteAddresses(IReadOnlyList<string> Fetch, IReadOnlyList<string> Push);

/// <summary>
/// The addresses of a remote. Narrow on purpose: the one thing a test replaces, because a test's remote is a folder
/// and the rule that decides which repository an address is (<see cref="PullRequestHeads.Is"/>) is about hosts.
/// </summary>
internal interface IRemoteAddresses
{
    /// <summary>The addresses of <paramref name="remote"/> in <paramref name="repo"/>; null when git can't say.</summary>
    Task<RemoteAddresses?> OfAsync(PullRequestHeadsOptions options, string repo, string remote, CancellationToken ct);
}

/// <summary>A remote's addresses as git says them, asked with nothing of the repository's or the person's run.</summary>
internal sealed class GitRemoteAddresses : IRemoteAddresses
{
    public static readonly GitRemoteAddresses Instance = new();

    public async Task<RemoteAddresses?> OfAsync(PullRequestHeadsOptions options, string repo, string remote, CancellationToken ct)
    {
        static IReadOnlyList<string> Lines(GitResult r) => r.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var fetch = await PullRequestHeads.GitAsync(options, repo, ["remote", "get-url", "--all", "--end-of-options", remote], ct);
        var push = fetch.Ok ? await PullRequestHeads.GitAsync(options, repo, ["remote", "get-url", "--push", "--all", "--end-of-options", remote], ct) : fetch;
        return fetch.Ok && push.Ok ? new(Lines(fetch), Lines(push)) : null;
    }
}
