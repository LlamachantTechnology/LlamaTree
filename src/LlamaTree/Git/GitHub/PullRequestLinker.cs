using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

/// <summary>Not there yet (G1 of LT-244-P56-01): the shape only.</summary>
internal sealed class PullRequestLinker(GitHubClient client)
{
    private static Task<PrResolution> NotYet() => Task.FromResult(PrResolution.Not(PrOutcome.Incomplete, PrReason.NotThereYet, "Not there yet."));

    public static PrAddress? ParseUrl(string? text) => null;
    public static Task<LocalRemote> RemoteAsync(string root, string? branch, CancellationToken ct = default) => Task.FromResult(new LocalRemote(PrOutcome.Incomplete, PrReason.NotThereYet, "Not there yet."));
    public Task<PrResolution> FromUrlAsync(PrLocal local, string url, CancellationToken ct = default) => NotYet();
    public Task<PrResolution> ChooseAsync(PrLocal local, PrAddress address, CancellationToken ct = default) => NotYet();
    public Task<PrResolution> DiscoverAsync(PrLocal local, CancellationToken ct = default) => NotYet();
    public Task<PrResolution> ValidateAsync(PrLocal local, PrLink link, CancellationToken ct = default) => NotYet();
    public Task<PrResolution> ConfirmAsync(PrLocal local, PrLink pending, int number, CancellationToken ct = default) => NotYet();
    public Task<IReadOnlyList<CapabilityFact>> ProbeAsync(PrBinding binding, CancellationToken ct = default) => Task.FromResult(CapabilityFact.NoneProbed()) is var t && client != null ? t : t;
}
