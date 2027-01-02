using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Tests;

// QA-only counters. A trial has exactly one final independent grade per candidate,
// regardless of repeated deliveries. Execution attempts and conflicts are separate.
internal sealed class WorkflowTrial
{
    private readonly Dictionary<string, (bool Correct, bool Verified)> final = [];
    private readonly List<(string Driver, string Id, bool Expected, string Actual)> seen = [];

    public int Attempts { get; private set; }
    public void Result(string sha, bool correct, bool verified)
    {
        if (final.TryGetValue(sha, out var prior) && prior != (correct, verified))
            throw new InvalidOperationException("A candidate has two final grades.");
        final[sha] = (correct, verified);
        Attempts++;
    }

    private static string Rate(int n, int total) => total == 0 ? "insufficient observations" : $"{n}/{total}";
    public string FalseAcceptance => Rate(final.Values.Count(p => p.Verified && !p.Correct), final.Values.Count(p => p.Verified));
    public string Withheld => Rate(final.Values.Count(p => p.Correct && !p.Verified), final.Values.Count(p => p.Correct));
    public string CostPerAccepted => final.Values.Any(x => x.Verified && x.Correct) ? "unknown" : "insufficient observations";

    public void Driver(string driver, string id, bool expected, string actual) => seen.Add((driver, id, expected, actual));

    public string Summary(string driver)
    {
        var rows = seen.Where(x => x.Driver == driver).ToList();
        var judged = rows.Where(x => x.Actual is AppFact.Passed or AppFact.Failed).ToList();
        int conflicts = judged.GroupBy(x => x.Id).Count(set => set.Select(x => x.Actual).Distinct().Count() > 1);
        int unavailable = rows.Count(x => x.Actual == "unavailable");
        return $"{driver} expected={Rate(rows.Count(x => x.Expected), rows.Count)} actual={Rate(judged.Count(x => x.Actual == AppFact.Passed), rows.Count)} " +
            $"contradictions={Rate(judged.Count(x => x.Expected != (x.Actual == AppFact.Passed)), judged.Count)} " +
            $"unavailable={unavailable} inconclusive={rows.Count - judged.Count - unavailable} conflicts={conflicts}";
    }
}
