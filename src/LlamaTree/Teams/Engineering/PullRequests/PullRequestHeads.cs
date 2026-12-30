using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// Brings a pull request's head and base into the repository, exactly as they were observed, without touching
/// anything of the person's. A shape only: every operation answers that it isn't there yet.
/// </summary>
/// <param name="folder">Where the locks are kept: the same folder for every window, outside any checkout.</param>
internal sealed class PullRequestHeads(string folder, JournalFiles? files = null)
{
    private const string NotYet = "Fetching a pull request's commits isn't there yet.";

    private readonly string folder = folder;
    private readonly JournalFiles? files = files;

    /// <summary>The checkout's remote that is the repository the pull request is into.</summary>
    public static Task<(string? Remote, string? Why)> RemoteOfAsync(string repo, PrBinding binding, CancellationToken ct = default) => Task.FromResult<(string? Remote, string? Why)>((null, NotYet));

    /// <summary>Holds a preparation as one this window is at.</summary>
    public IDisposable? Hold(string runId, string id) => null;

    /// <summary>Fetches the head and base into refs of LlamaTree's own and confirms them.</summary>
    public Task<HeadsFetch> FetchAsync(string repo, string runId, string id, PullRequestSource source, CancellationToken ct = default, Func<Task>? beforeFetch = null) =>
        Task.FromResult(new HeadsFetch(HeadsStatus.Failed, NotYet));

    /// <summary>The commits a run, approved actions and kept evidence still name.</summary>
    public static IReadOnlySet<string> Referenced(EngineeringRun? run, IEnumerable<ActionIntent>? actions = null, IEnumerable<string>? more = null) => new HashSet<string>();

    /// <summary>Removes the refs made here that nothing needs any more.</summary>
    public Task<IReadOnlyList<RefSwept>> SweepAsync(string repo, string runId, IReadOnlyCollection<string> referenced, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<RefSwept>>([]);
}
