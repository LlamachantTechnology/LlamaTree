using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

internal sealed partial class DesktopPull
{
    private async Task<(PrSnapshot Snapshot, PrObservation Observation, PrChecksDecision Checks)> Fresh(PrBinding b, CancellationToken ct)
    {
        await CheckAsync();
        var read = await new GitHubReads(client, secret: GitHubHostSecret.Kept(store.DataFolder))
            .ReadAsync(new(b.Link, b.Address, 1), ct);
        if (read.Snapshot is not { Completeness: PrCompleteness.Complete, Lifecycle: PrLifecycle.Open } snapshot ||
            read.Observation is not { } observation || !PullRequestChecks.OfOnePullRequest(b.Link, snapshot, observation))
            throw new ArgumentException("Refresh the open pull request. Its current checks or feedback could not be read completely.");
        var decision = PullRequestChecks.Decide(new(snapshot, observation, PrFreshness.Current,
            snapshot.Head, snapshot.Base, time.GetUtcNow(), Link: b.Link));
        return (snapshot, observation, decision);
    }

    // The window supplies the only network adapter. A test that supplies just a read client
    // cannot fall through to the installation's account or an actual write.
    private GitHubPublication Api(PrBinding b)
    {
        if (!Enabled || account == null || writes == null || b.Fork) throw new ArgumentException("A same-repository account is required.");
        return new(b.Address.Owner, b.Address.Repo, account, writes(), async (link, ct) =>
        {
            await CheckAsync();
            if (link != b.Link || Run.References?.Link != link.Fingerprint)
                throw new ArgumentException("The watched destination changed.");
            var entry = Journal.Read().State.Watch(link.Fingerprint);
            bool allowed = entry is { State: WatchState.Watching, Held: null, PersonOnly: false, Policy: PrPolicy.PublishRepairs };
            if (link.Number == null) return new(link.PendingOperation!, allowed, false, [], null);
            var (snapshot, _, decision) = await Fresh(b, ct);
            var feedback = snapshot.Threads.Select(t => t.Id + " " + t.Version)
                .Concat(snapshot.Approvals.Select(a => a.ReviewId + " " + a.State)).ToArray();
            return new(link.NodeId!, allowed && !snapshot.Draft, false, feedback, decision, snapshot.Merge);
        }, time);
    }

    private ReviewResponses Responses(PrBinding b, GitHubPublication api, RetryCost? retry) =>
        new(store.DataFolder, Journal, b.Link, b.Address, api.Responses(async (link, ct) =>
        {
            var access = await api.ReadAsync(link, ct);
            var actor = await api.ResponseActorAsync(ct);
            var (snapshot, observation, _) = await Fresh(b, ct);
            return new(snapshot, observation, actor, access.Allowed, retry);
        }), time);

    private async Task<PullRequestPins> Fetch(PrBinding b, CancellationToken ct)
    {
        var (remote, why) = await PullRequestHeads.RemoteOfAsync(git, Repo, b, ct);
        if (remote == null) throw new ArgumentException(why);
        using var heads = new PullRequestHeads(store.DataFolder, git);
        var fetch = await heads.FetchAsync(Repo, Run.RunId, Id(), PullRequestSource.Of(b, remote), ct);
        return fetch.Pins ?? throw new ArgumentException(fetch.Message);
    }

    private async Task<PublicationTarget> Target(EngineeringRun run, PrBinding b, IReadOnlyList<string> scope, CancellationToken ct)
    {
        if (b.Link.Number == null) return new(b, "origin", scope, null, null);
        var pins = run.Repair != null ? LinkedRepairs.ChildPins(run.Repair) : await Fetch(b, ct);
        var commit = ResultDecision.Of(run).Commit ?? throw new ArgumentException("Inspect the current result first.");
        using var heads = new PullRequestHeads(store.DataFolder, git);
        var combination = await PullRequestCombinations.PrepareAsync(heads, Repo, run.RunId, Id(), pins, commit, ct: ct);
        return new(b, pins.Source.Remote, scope, pins, combination);
    }

    private PublicationService Publisher(EngineeringRuns runs, EngineeringRun run, PublicationTarget target, GitHubPublication api) =>
        new(store, git, () => Enabled && runs.HeldOf(run.RunId) == null && runs.Of(run.RunId) is { } c
            ? c.Run : throw new ArgumentException("Reopen the current saved run."), target, api, parent: id => runs.Of(id)?.Run);
}
