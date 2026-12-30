namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>What reviewers said, sorted into what may become bounded work. A shape only: it isn't there yet.</summary>
internal static class PullRequestFeedback
{
    public const int MaxQuoted = 10, MaxQuotedPerItem = 3;
    private const string NotThereYet = "notThereYet";

    public static PrFeedbackSorted Sort(PrFeedbackAsk ask) => new(PrFeedbackState.Unknown, NotThereYet, "Sorting review feedback is not there yet.", false, null, null, null, null, [], [], [], []);

    public static PrFeedbackStanding Standing(IReadOnlyList<FeedbackRef> chosen, string head, string @base, PrFeedbackSorted now) => new(PrFeedbackState.Unconfirmed, NotThereYet, "Sorting review feedback is not there yet.");

    public static PrFeedbackStanding Standing(RepairIntent intent, PrFeedbackSorted now) => Standing(intent.Feedback, intent.Head, intent.Base, now);
}
