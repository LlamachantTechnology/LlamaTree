using LlamaTree.Teams.Engineering;
using Xunit;

namespace LlamaTree.Tests;

/// <summary>
/// For tests that write a go at the checks by hand: what a step that runs tests is kept with when its own test process
/// was seen to load the candidate's build, by content (what a real "dotnet test" in a copy comes to; see
/// EngineeringOriginTests for that being observed). A result is called verified only where every such step has it, so
/// a test about something else that needs a verified result says so with this, and one that leaves it out is a result
/// whose tests weren't observed strictly.
/// </summary>
internal static class SeenStrictly
{
    public static StepOrigin Origin(int step = 0) => new(step, "dotnet", false,
        OriginFact.Shown("App.dll (aaaaaaaaaaaa) was built in the copy."), OriginFact.Shown("3 tests ran."),
        OriginFact.Shown("The tests loaded App.dll (aaaaaaaaaaaa), as it was built in the copy."), StepOrigin.NoBehaviour);

    /// <summary>
    /// The launch of a reviewer held to reading, as a run keeps it once the command its session was started with was
    /// seen to carry what was asked. Since the fourth review a review counts as clean only with that kept: a test about
    /// something else that needs a clean review says so with this (as with <see cref="Origin"/>), and one that leaves
    /// it out has a review whose guard was never seen.
    /// </summary>
    public static LaunchRecord Launch() => new()
    {
        Required = RoleNeed.ReadOnly, Provider = "Claude", Command = "claude", Asked = "--disallowedTools Edit,Write,NotebookEdit", Given = "its file-editing tools are off",
        Offers = "its file-editing tools are off", Confirmed = true, Ran = "claude --disallowedTools Edit,Write,NotebookEdit",
    };

    /// <summary>Gives <paramref name="go"/>, a go at a review, that launch, where the test gave it none of its own.</summary>
    public static EngineeringAttempt Held(EngineeringAttempt go)
    {
        go.Launch ??= Launch();
        return go;
    }

    /// <summary>
    /// What a run comes to whose checks are a script that writes or copies a report, taken to its end and reviewed
    /// clean: everything a verified result has (checks passed by the rules as they are, every test by name, a clean
    /// review of that commit) but one thing, which is said: nothing watched which code its tests loaded; a file broken
    /// in a copy only showed that they read the copy. Checks passed, and not verified.
    /// </summary>
    public static void ShortByOriginOnly(ResultDecision d)
    {
        Assert.Equal((ResultLabel.ChecksPassed, "Checks passed, not verified", CheckFact.Passed, TestCoverage.Identities, ReviewFact.Clean, OriginGrade.Noticed), (d.Label, d.Text, d.Checks, d.Coverage, d.Reviews, d.Origin));
        Assert.Contains("which shows that they read the copy, and not which application code they loaded", Assert.Single(d.Notes, n => n.StartsWith(ResultDecision.NotStrict)));
    }

    /// <summary>
    /// What <paramref name="run"/>'s result would be called had each of its steps that run tests been seen strictly
    /// to load the candidate's build, with nothing else about the run different (worked out on a copy; the run is
    /// left as it is). For a run whose checks are a script: it shows that the script is the one thing between the
    /// result and what this says, or that something else is too.
    /// </summary>
    public static ResultDecision IfStrict(EngineeringRun run)
    {
        var copy = run.Copy();
        foreach (var s in copy.Evidence.SelectMany(e => e.Steps ?? []).Where(s => s.Tests)) s.Origin = Origin(s.Step) with { Behaviour = s.Origin?.Behaviour ?? StepOrigin.NoBehaviour };
        return ResultDecision.Of(copy);
    }
}
