using System.Text.RegularExpressions;

namespace LlamaTree.Teams.Engineering;

/// <summary>What a step that failed left behind, for telling one failure from another.</summary>
/// <param name="Said">What it printed, with the folder of its own go left out.</param>
/// <param name="Truncated">Whether part of that was left out for length: lines dropped from its middle, or a line shortened.</param>
/// <param name="Executed">How many of its tests ran to a result; null when nothing says.</param>
/// <param name="Names">Those tests, each with how many times it ran; null when only a number is known.</param>
/// <param name="FailedNames">Those of them that failed, each with how many times; null when not known by name.</param>
/// <param name="Failed">How many failed, when what it showed of its tests says.</param>
internal sealed record FailedStep(int Step, int? ExitCode, string Said, bool Truncated = false, int? Executed = null, Dictionary<TestCase, int>? Names = null, Dictionary<TestCase, int>? FailedNames = null, int? Failed = null);

/// <summary>
/// Tells a failure the work made from one that was there before it, from the same step on the candidate and on the
/// commit it's compared with. It errs towards "not known": a failure is called old only when the step ends the same
/// way, names the same failures, ran no fewer tests, printed all it had to say, and says nothing that looks like an
/// error and wasn't said before. Anything else that isn't plainly new is left for a person to look into.
/// </summary>
internal static class FailureComparison
{
    private static readonly (Regex Pattern, string Named)[] Naming =
    [
        // A compiler's diagnostic with the line left out, so code moving down a file isn't a new failure: file(1,2): error CS0103: ...
        (new Regex(@"^\s*(?:\d+>)?(?<file>[^\s(][^(\r\n]*?)\(\d+(?:,\d+)*\):\s*error\s+(?<code>\w+)\s*:\s*(?<text>[^\r\n\[]+)", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "${file}: error ${code}: ${text}"),
        // file:12:3: error: ...
        (new Regex(@"^(?<file>[^\s:][^:\r\n]*):\d+(?::\d+)?:\s*(?:fatal\s+)?error(?:\[(?<code>\w+)\])?:\s*(?<text>[^\r\n]+)", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "${file}: error ${code}: ${text}"),
        // Test runners: "  Failed Name [12 ms]", "Name [FAIL]", "FAILED path::name", "test name ... FAILED".
        (new Regex(@"^\s*Failed\s+(?<name>\S+)\s+\[", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "test ${name}"),
        (new Regex(@"(?<name>\S+)\s+\[FAIL\]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "test ${name}"),
        (new Regex(@"^FAILED\s+(?<name>\S+)", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "test ${name}"),
        (new Regex(@"^test\s+(?<name>\S+)\s+\.\.\.\s+FAILED", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "test ${name}"),
    ];

    /// <summary>
    /// What a failed step's output names as failing: each test a runner reports failed, and each error a compiler
    /// reports, without its line number. In the order first seen, each once. Empty when nothing it printed is of a
    /// kind known here, and then nothing is concluded from it.
    /// </summary>
    internal static IReadOnlyList<string> Failures(string? output)
    {
        var found = new List<string>();
        if (string.IsNullOrEmpty(output)) return found;
        try
        {
            foreach (var m in Naming.SelectMany(n => n.Pattern.Matches(output).Select(m => (m.Index, Text: m.Result(n.Named).Trim()))).OrderBy(m => m.Index))
                if (!found.Contains(m.Text) && found.Count < 500) found.Add(m.Text);
        }
        catch (RegexMatchTimeoutException) { found.Clear(); }
        return found;
    }

    private static readonly Regex Noise = new(@"\[\s*\d+(?:[.,]\d+)?\s*m?s\s*\]|\b\d+(?:[.,]\d+)?\s*(?:ms|msec|secs?|seconds?|s)\b|\b\d{1,2}:\d{2}:\d{2}(?:[.,]\d+)?\b|\b\d{4}-\d{2}-\d{2}(?:[T ]\S+)?|0x[0-9a-fA-F]+|\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b|\bpid\s*\d+\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));

    private static readonly Regex Trouble = new(@"\b(?:errors?|exceptions?|fatal|panic(?:ked)?|traceback|crash(?:ed|es)?|abort(?:ed)?|segmentation|segfault|unhandled|cannot|can't|couldn't|could not|not found|no such|denied|refused|killed|terminated|timed out|out of memory|stack overflow|assert(?:ion)?\w*|\w+Error|\w+Exception)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));

    /// <summary>A line as it is compared: without the times, dates, addresses and ids that differ from one go to the next.</summary>
    internal static string Normal(string line)
    {
        try { return Regex.Replace(Noise.Replace(line, "#"), @"\s+", " ").Trim(); }
        catch (RegexMatchTimeoutException) { return line.Trim(); }
    }

    /// <summary>
    /// Lines of <paramref name="now"/> that look like something going wrong and aren't in <paramref name="before"/>,
    /// times and the like aside: what may be a new failure nothing here has a name for.
    /// </summary>
    internal static IReadOnlyList<string> Unexplained(string now, string before)
    {
        var known = before.Split('\n').Select(Normal).ToHashSet(StringComparer.Ordinal);
        var found = new List<string>();
        try
        {
            foreach (var raw in now.Split('\n'))
            {
                var line = Normal(raw);
                // A line that names a failure is already told apart by that name (its line in the file may have moved).
                if (line.Length == 0 || known.Contains(line) || !Trouble.IsMatch(line) || found.Contains(line) || found.Count >= 20 || Naming.Any(n => n.Pattern.IsMatch(raw))) continue;
                found.Add(line);
            }
        }
        catch (RegexMatchTimeoutException) { }
        return found;
    }

    private static string Counted(int n) => n == 1 ? "1 failure" : n + " failures";
    private static string Short(string s) => s.Length <= 200 ? s : s[..199] + "…";

    /// <summary>
    /// What <paramref name="now"/>, the step that failed on the candidate, comes to beside the same step on
    /// <paramref name="there"/> ("the commit the run started from"). <paramref name="was"/>: that step there, null when
    /// it didn't run to its end there; <paramref name="wasPassed"/>: whether it ended well there.
    /// Gives the outcome (<see cref="CheckOutcome.Failed"/>: the work broke it; <see cref="CheckOutcome.ExistingFailure"/>;
    /// <see cref="CheckOutcome.UnclassifiedFailure"/>), what to add to the note, and what to add to the log.
    /// </summary>
    public static (string Outcome, string Note, string? Log) Classify(FailedStep now, FailedStep? was, bool wasPassed, string? whyNotRun, string there)
    {
        if (wasPassed) return (CheckOutcome.Failed, $" That step passes on {there}, so the change broke it.", null);
        if (was == null)
            return (CheckOutcome.UnclassifiedFailure, $" Whether it was there before isn't known: on {there} that step couldn't be run to its end{(whyNotRun != null ? $" ({whyNotRun.TrimEnd('.')})" : "")}.", null);

        var (named, before) = (Failures(now.Said), Failures(was.Said));
        var fresh = named.Where(f => !before.Contains(f)).ToList();
        var log = $"\n==== Told apart by what each names as failing ====\nOn the candidate:\n{string.Join("\n", named.Select(f => "  " + f))}\nOn {there}:\n{string.Join("\n", before.Select(f => "  " + f))}\n";
        // By the report, where there is one: a test that fails here and didn't fail there (or fails more times here) is new,
        // whatever is printed and however much of it was kept.
        if (now.FailedNames != null && was.FailedNames != null && TestNames.Gone(now.FailedNames, true, was.FailedNames, true).Select(t => t.Name).ToList() is { Count: > 0 } failing)
            return (CheckOutcome.Failed, $" New in this run: {failing[0]} fails{(failing.Count > 1 ? $", and {failing.Count - 1} more" : "")}; on {there} {(failing.Count == 1 ? "it" : "they")} didn't.", log);
        if ((now.FailedNames == null || was.FailedNames == null) && now.Failed is { } bad && was.Failed is { } badThere && bad > badThere)
            return (CheckOutcome.UnclassifiedFailure, $" The same step fails on {there} too, and whether this is the same failure isn't known: {bad} test{(bad == 1 ? "" : "s")} failed here where {badThere} failed there.", log);
        // Something named that wasn't named before is new, whatever else is the same.
        if (fresh.Count > 0)
            return (CheckOutcome.Failed, $" New in this run: {fresh[0]}{(fresh.Count > 1 ? $", and {fresh.Count - 1} more" : "")}."
                + (named.Count > fresh.Count ? $" {Counted(named.Count - fresh.Count)} besides {(named.Count - fresh.Count == 1 ? "was" : "were")} there before." : ""), log);

        // From here on it may be the old failure. Each thing that could hide a new one keeps it from being called that:
        // first of all output that wasn't kept whole, since what is compared below is what was printed.
        string Unknown(string why) => $" The same step fails on {there} too, and whether this is the same failure isn't known: {why}";
        if (now.Truncated || was.Truncated)
            return (CheckOutcome.UnclassifiedFailure, Unknown("it printed more than is kept, so part of it was never compared."), log);
        if (now.ExitCode != was.ExitCode)
            return (CheckOutcome.UnclassifiedFailure, Unknown($"it ends differently (exit code {now.ExitCode} here, {was.ExitCode} there), as when the program that runs the tests itself stops."), log);
        if (now.Names != null && was.Names != null && TestNames.Gone(was.Names, true, now.Names, true).Select(t => t.Name).ToList() is { Count: > 0 } gone)
            return (CheckOutcome.UnclassifiedFailure, Unknown($"tests that ran there didn't run here ({string.Join(", ", gone.Take(3))}{(gone.Count > 3 ? "…" : "")}), as when something stops before they are reached."), log);
        if (now.Executed is { } ran && was.Executed is { } ranThere && ran < ranThere)
            return (CheckOutcome.UnclassifiedFailure, Unknown($"{ran} test{(ran == 1 ? "" : "s")} ran here where {ranThere} ran there, as when something stops before the rest are reached."), log);
        if ((now.Executed == null) != (was.Executed == null))
            return (CheckOutcome.UnclassifiedFailure, Unknown("how many tests ran is known for one and not the other."), log);
        var same = string.Join("\n", now.Said.Split('\n').Select(Normal)) == string.Join("\n", was.Said.Split('\n').Select(Normal));
        if (!same && Unexplained(now.Said, was.Said) is { Count: > 0 } odd)
            return (CheckOutcome.UnclassifiedFailure, Unknown($"it also prints what it didn't print there, which may be a new failure: \"{Short(odd[0])}\"{(odd.Count > 1 ? $", and {odd.Count - 1} more such line{(odd.Count == 2 ? "" : "s")}" : "")}."), log);
        if (!same && named.Count == 0)
            return (CheckOutcome.UnclassifiedFailure, Unknown("it doesn't say the same, and nothing it prints is a failure LlamaTree can put a name to."), log);
        return (CheckOutcome.ExistingFailure, (named.Count > 0 ? $" What fails ({Counted(named.Count)}) fails on {there} too" : $" It fails the same way on {there}")
            + ", ending the same way and with no fewer tests run, so it was there before; it still isn't passing.", log);
    }
}
