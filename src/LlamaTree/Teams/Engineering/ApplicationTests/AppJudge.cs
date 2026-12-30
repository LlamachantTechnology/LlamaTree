using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// What approved scenarios come to, worked out in the host from what was delivered. A shape only: nothing is judged
/// yet, and every scenario answers that it isn't there yet.
/// </summary>
internal static class AppJudge
{
    private const string NotYet = "Judging application evidence isn't there yet.";

    /// <summary>What <paramref name="request"/> comes to.</summary>
    public static AppJudgment Judge(AppJudgeRequest request) => new(true,
    [
        .. request.Scenarios.Select(a => new AppScenarioResult(a.Scenario.Spec.Id, a.Scenario.Spec.Version, a.Scenario.Spec.Required, a.Collection, a.Scenario.Spec.Intent, a.Scenario.Identity,
            AppFact.Inconclusive, AppEvidenceQuality.None, [], [], [], [], null, new AppRepair(false, AppRepairCode.Infrastructure, NotYet, [], false), null, NotYet, NotYet)),
    ], []);

    /// <summary>What exactly a failure is a judgment of, as a recorded exception has to name it.</summary>
    public static string Key(string scenario, int version, IEnumerable<string> fingerprints, string step, string assertion) => NotYet;

    /// <summary>Whether what a go saw is what the approved scenario expects, as an <see cref="AppCompare"/>.</summary>
    public static string Compare(string driver, string id, string expected, string actual, IReadOnlyDictionary<string, string>? captured = null) => AppCompare.NotComparable;

    /// <summary>What a scenario in <paramref name="state"/> (an <see cref="AppFact"/>) did, as a verb.</summary>
    public static string Verb(string state) => NotYet;
}
