using System.Globalization;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

internal sealed partial class GitHubPublication
{
    // Join the watcher's whole reading to a fresh account, repo and ref check.
    // No mutation methods are added to the read client.
    public IResponseHost Responses(Func<PrLink, CancellationToken, Task<ResponseReading>> read) =>
        new ResponseHost(this, read);

    internal async Task<string> ResponseActorAsync(CancellationToken ct)
    {
        var viewer = await Get("/user", ct);
        if (!viewer.TryGetProperty("id", out var id) || !id.TryGetInt64(out long number) || number <= 0) throw Incomplete();
        return number.ToString(CultureInfo.InvariantCulture);
    }

    private sealed class ResponseHost(GitHubPublication api, Func<PrLink, CancellationToken, Task<ResponseReading>> read)
        : IResponseHost
    {
        private (PrLink Link, ResponseReading State)? last;

        public async Task<ResponseReading> ReadAsync(PrLink link, CancellationToken ct)
        {
            last = null;
            api.Check(link);
            if (link.Number == null) throw Incomplete();
            var reading = await read(link, ct);
            var current = await api.ReadAsync(link, ct);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            var account = await api.Get("/user", limit.Token);
            if (!account.TryGetProperty("id", out var id) || !id.TryGetInt64(out var number) || number <= 0 ||
                number.ToString(CultureInfo.InvariantCulture) != reading.Actor || Text(account, "node_id") != current.Actor ||
                current.Pulls is not [var pull] || pull.Link != link || pull.Head != current.Head || pull.Base != current.Base ||
                current.Head != reading.Snapshot.Head || current.Base != reading.Snapshot.Base ||
                !PullRequestChecks.OfOnePullRequest(link, reading.Snapshot, reading.Observation)) throw Incomplete();
            var seen = reading with
            {
                CanReply = current.Allowed && reading.CanReply,
                Retry = current.Allowed && current.CanWrite ? reading.Retry : null
            };
            last = (link, seen);
            return seen;
        }

        private ResponseReading Take(PrLink link)
        {
            var held = last;
            last = null;
            return held?.Link == link ? held.Value.State : throw Incomplete();
        }

        private static bool Number(string value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture,
            out var n) && n > 0 && n.ToString(CultureInfo.InvariantCulture) == value;

        public Task<HostDelivery> PostAsync(PrLink link, string? root, string body, CancellationToken ct)
        {
            var r = Take(link);
            if (!r.CanReply || root != null && (!Number(root) || !r.Observation.Threads.Any(t =>
                t.RootCommentId == root && t is { Resolved: false, Outdated: false, Cut: false }))) throw Incomplete();
            string endpoint = root == null ? $"issues/{link.Number}/comments" : $"pulls/{link.Number}/comments/{root}/replies";
            return api.Post($"{api.Root}/{endpoint}", new { body }, ct);
        }

        public Task<HostDelivery> RetryAsync(PrLink link, string run, CancellationToken ct)
        {
            var r = Take(link);
            if (r.Retry == null || !Number(run) || !r.Observation.Runs.Any(a => a.RunId == run &&
                a.Commit == r.Snapshot.Head && a.Conclusion == PrConclusion.Failure)) throw Incomplete();
            return api.Post($"{api.Root}/actions/runs/{run}/rerun-failed-jobs", new { }, ct);
        }
    }
}
