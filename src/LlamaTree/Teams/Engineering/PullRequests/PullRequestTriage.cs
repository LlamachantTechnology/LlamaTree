namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>What each check that did not pass is taken to be. A shape only: it isn't there yet.</summary>
internal static class PullRequestTriage
{
    public static PrTriage Sort(PrTriageAsk ask) => new("", false, []);
}
