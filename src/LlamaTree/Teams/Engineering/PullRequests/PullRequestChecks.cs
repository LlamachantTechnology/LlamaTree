using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>What the checks of a pull request come to. A shape only: it isn't there yet.</summary>
internal static class PullRequestChecks
{
    public static PrChecksDecision Decide(PrChecksAsk ask) =>
        new(HostedFact.Unknown, PrChecksReason.NotThereYet, [PrChecksReason.NotThereYet], "Working out what a pull request's checks come to is not there yet.", NextAction.None, false, null, null, null, null, "",
            PrSideState.Unknown, PrSideState.Unknown, [], [], [], []);

    public static string BindingOf(PrChecksAsk ask) => "";

    public static bool StillOf(PrChecksDecision decision, PrChecksAsk now) => false;
}
