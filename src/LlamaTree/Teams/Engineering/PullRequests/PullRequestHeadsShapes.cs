using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

// The shapes the tests of the second review are written against, with what is there now behind them: so that the
// tests compile and run, and fail for what they are about. Gone with the fixes, which put each in its place.
internal sealed partial class PullRequestHeads
{
    internal static volatile string? SafeRoot;
    internal static volatile Func<string, string>? TakenFor;

    internal static Task<string?> ShallowAsync(string repo, CancellationToken ct = default) => Task.FromResult<string?>(null);

    internal static Task<string?> TreeAsync(string repo, string commit, CancellationToken ct = default) => CandidateBuilder.TreeOfAsync(repo, commit);

    internal Task<string?> KeepAsync(string runId, string id) => Task.FromResult(Keep(runId, id) ? null : "Another window is at this very preparation.");

    public async Task<IReadOnlyList<RefSwept>> SweepAsync(string repo, string runId, Func<Task<IReadOnlyCollection<string>>> referenced, CancellationToken ct = default,
        TimeSpan? grace = null, DateTime? now = null, Func<string, Task>? beforeRemoving = null) =>
        await SweepAsync(repo, runId, await referenced(), ct, grace, now, beforeRemoving);
}

internal sealed partial class MaySend
{
    public static readonly TimeSpan Life = TimeSpan.FromDays(1);
    public string Host => "";
    public string Owner => "";
    public string Repository => "";
    public int Number => 0;
    public string RunId => "";
    public DateTime At => default;
    public bool StillGood(DateTime now) => true;
}
