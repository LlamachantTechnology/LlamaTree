using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LlamaTree.Teams.Engineering;

/// <summary>What became of one test in one go.</summary>
internal enum TestResult { Passed, Failed, Skipped }

/// <summary>The tests one step ran, as far as it says: by name when a report or the names it prints give them, else how many.</summary>
/// <param name="Names">Each test by name, with what became of it; null when only a number is known.</param>
/// <param name="Problem">Why none of it can be relied on; null when it can.</param>
internal sealed record TestCount(string? Counted, int? Passed, int? Failed, int? Skipped, IReadOnlyList<(string Name, TestResult Result)>? Names, string? Problem = null)
{
    public int? Executed => Passed is null && Failed is null ? null : (Passed ?? 0) + (Failed ?? 0);

    /// <summary>The names as kept beside the run: a line each, "+ name" passed, "- name" failed, "~ name" skipped.</summary>
    public string? NamesText => Names == null ? null : string.Join("\n", Names.Select(n => (n.Result == TestResult.Passed ? "+ " : n.Result == TestResult.Failed ? "- " : "~ ") + n.Name));

    /// <summary>The tests that ran to a result, and those skipped, from <see cref="NamesText"/> as it was kept.</summary>
    public static (HashSet<string> Executed, HashSet<string> Skipped) Parse(string? text)
    {
        var (executed, skipped) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (var line in (text ?? "").Split('\n'))
            if (line.Length > 2 && line[1] == ' ') (line[0] == '~' ? skipped : executed).Add(line[2..].TrimEnd('\r'));
        return (executed, skipped);
    }
}

/// <summary>
/// Reads which tests a step ran from the report file it wrote (.NET's TRX, or JUnit XML as most other runners can
/// write it), from the names it printed, or from a number it printed. A report counts only when the step wrote it in
/// this go and it is whole: one that was there before, that can't be read, or whose own totals don't match what it
/// lists, says nothing.
/// </summary>
internal static class TestReports
{
    public const string Trx = "trx", JUnit = "junit";
    public const int MaxNames = 100_000;

    /// <summary>Why <paramref name="path"/> can't be where a step's report is looked for; null when it can.</summary>
    public static string? PathProblem(string? path) =>
        string.IsNullOrWhiteSpace(path) ? "Say where the step writes its report, from the top of the repository (for example TestResults/*.trx)."
        : Path.IsPathRooted(path) || path.Replace('\\', '/').Split('/').Any(p => p == "..") ? "A report is looked for inside the copy the checks run in: give its place from the top of the repository, without \"..\"."
        : path.IndexOfAny(['\0', '\n', '\r', ':']) >= 0 ? "A report's place can't have a colon or a line break in it: give it from the top of the repository."
        : path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries) is var parts && parts[..^1].Any(p => p != "**" && (p.Contains('*') || p.Contains('?'))) ? "In a report's place, * stands for part of the file's name, not of a folder's. For any folders, write **/."
        : null;

    /// <summary>The files in <paramref name="folder"/> that <paramref name="pattern"/> names (* for part of a file's name, **/ for any folders), with when each was last written and how long it is.</summary>
    public static Dictionary<string, (DateTime Written, long Length)> Find(string folder, string pattern)
    {
        var found = new Dictionary<string, (DateTime, long)>(StringComparer.Ordinal);
        var parts = pattern.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return found;
        var deep = parts.Contains("**");
        var name = parts[^1];
        var dir = Path.Combine([folder, .. parts[..^1].TakeWhile(p => p != "**" && !p.Contains('*') && !p.Contains('?'))]);
        var rest = parts[..^1].SkipWhile(p => p != "**" && !p.Contains('*') && !p.Contains('?')).ToArray();
        try
        {
            if (!Directory.Exists(dir)) return found;
            foreach (var file in Directory.EnumerateFiles(dir, name, deep || rest.Length > 0 ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).Take(2000))
            {
                var info = new FileInfo(file);
                found[file] = (info.LastWriteTimeUtc, info.Length);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return found;
    }

    /// <summary>
    /// What <paramref name="step"/> showed of its tests: from its report when it has one, else the names it printed,
    /// else a number. <paramref name="before"/>: the report files that were there before the step ran, which don't count
    /// unless the step wrote them again.
    /// </summary>
    public static TestCount Read(CheckStep step, string output, string folder, IReadOnlyDictionary<string, (DateTime Written, long Length)>? before)
    {
        if (step.Report != null)
        {
            if (PathProblem(step.ReportPath) is { } bad) return new TestCount(null, null, null, null, null, bad);
            var now = Find(folder, step.ReportPath!);
            var fresh = now.Where(f => before == null || !before.TryGetValue(f.Key, out var was) || was != f.Value).Select(f => f.Key).OrderBy(f => f, StringComparer.Ordinal).ToList();
            if (fresh.Count == 0)
                return new TestCount(null, null, null, null, null, now.Count > 0
                    ? $"The report {step.ReportPath} was there before the step ran, and the step didn't write it again: it says nothing about this go."
                    : $"The step wrote no report at {step.ReportPath}.");
            var all = new List<(string, TestResult)>();
            foreach (var file in fresh)
            {
                var one = step.Report == Trx ? ReadTrx(file, folder) : ReadJUnit(file);
                if (one.Problem != null) return new TestCount(null, null, null, null, null, $"The report {Path.GetFileName(file)} can't be relied on: {one.Problem}");
                all.AddRange(one.Names!);
            }
            return Counted(Counting.Report, all);
        }
        if (step.NamePattern != null)
        {
            try
            {
                var names = Regex.Matches(output, step.NamePattern, RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(5))
                    .Select(m => (m.Groups.Count > 1 ? m.Groups[1].Value : m.Value).Trim()).Where(n => n.Length > 0).Select(n => (n, TestResult.Passed)).ToList();
                return names.Count == 0 ? new TestCount(null, null, null, null, null) : Counted(Counting.Names, names);
            }
            catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
            {
                return new TestCount(null, null, null, null, null, "The pattern for the tests' names couldn't be used on what the step printed.");
            }
        }
        return Count(step, output) is { } n ? new TestCount(Counting.Count, n, null, null, null) : new TestCount(null, null, null, null, null);
    }

    /// <summary>Totals from the names, each made its own where a report lists one twice (a test run for several inputs under one name).</summary>
    private static TestCount Counted(string how, List<(string Name, TestResult Result)> all)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new List<(string, TestResult)>(all.Count);
        foreach (var (name, result) in all)
        {
            var n = seen[name] = seen.GetValueOrDefault(name) + 1;
            names.Add((n == 1 ? name : $"{name} #{n}", result));
        }
        return new TestCount(how, all.Count(t => t.Result == TestResult.Passed), all.Count(t => t.Result == TestResult.Failed), all.Count(t => t.Result == TestResult.Skipped),
            names.Count <= MaxNames ? names : null);
    }

    /// <summary>How many tests <paramref name="output"/> says ran, by the step's pattern; null when it has none, or it's no pattern, or nothing matches.</summary>
    public static int? Count(CheckStep step, string output)
    {
        if (string.IsNullOrEmpty(step.CountPattern)) return null;
        try
        {
            var matches = Regex.Matches(output, step.CountPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            if (matches.Count == 0) return null;
            return matches.Sum(m => m.Groups.Count > 1 && int.TryParse(m.Groups[1].Value, out var n) ? n : 0);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static XDocument? Load(string file, out string? problem)
    {
        problem = null;
        try
        {
            if (new FileInfo(file).Length > 64 << 20) { problem = "it is too large to read."; return null; }
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader);
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            problem = "it isn't whole XML (" + ex.Message.TrimEnd('.') + ").";
            return null;
        }
    }

    /// <summary>
    /// A TRX file: each result by its test's name, with the test's own assembly before it (from the top of the copy)
    /// when the file gives it, so the same test in two projects or for two frameworks is two tests.
    /// </summary>
    internal static TestCount ReadTrx(string file, string folder)
    {
        if (Load(file, out var problem) is not { Root: { } root }) return new TestCount(null, null, null, null, null, problem ?? "it is empty.");
        if (root.Name.LocalName != "TestRun") return new TestCount(null, null, null, null, null, "it isn't a TRX file.");
        var ns = root.Name.Namespace;
        var storage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var test in root.Descendants(ns + "UnitTest"))
            if ((string?)test.Attribute("id") is { } id && (string?)test.Attribute("storage") is { Length: > 0 } where)
                storage[id] = Relative(where, folder);
        var names = new List<(string, TestResult)>();
        foreach (var r in root.Descendants(ns + "UnitTestResult"))
        {
            var name = (string?)r.Attribute("testName") ?? "";
            if (name.Length == 0) return new TestCount(null, null, null, null, null, "a result in it has no test name.");
            var suite = (string?)r.Attribute("testId") is { } id && storage.TryGetValue(id, out var s) ? s + "::" : "";
            names.Add((suite + name, ((string?)r.Attribute("outcome") ?? "").ToLowerInvariant() switch
            {
                "passed" or "passedbutrunaborted" or "warning" => TestResult.Passed,
                "failed" or "error" or "timeout" or "aborted" => TestResult.Failed,
                _ => TestResult.Skipped,   // NotExecuted, Inconclusive, Pending…: not a test that ran to a result
            }));
        }
        // Its own totals, when it has them, must be what it lists: a run cut short leaves a file that lists less.
        if (root.Descendants(ns + "Counters").FirstOrDefault() is { } counters && int.TryParse((string?)counters.Attribute("total"), out var total) && total != names.Count)
            return new TestCount(null, null, null, null, null, $"it says {total} tests and lists {names.Count}, so the run was cut short.");
        if (root.Descendants(ns + "ResultSummary").FirstOrDefault() is { } summary && ((string?)summary.Attribute("outcome") ?? "").Equals("Aborted", StringComparison.OrdinalIgnoreCase))
            return new TestCount(null, null, null, null, null, "it says the run was aborted.");
        return Counted(Counting.Report, names);
    }

    /// <summary>A JUnit XML file: each test case by its class and name.</summary>
    internal static TestCount ReadJUnit(string file)
    {
        if (Load(file, out var problem) is not { Root: { } root }) return new TestCount(null, null, null, null, null, problem ?? "it is empty.");
        if (root.Name.LocalName is not ("testsuite" or "testsuites")) return new TestCount(null, null, null, null, null, "it isn't a JUnit report.");
        var names = new List<(string, TestResult)>();
        foreach (var suite in root.DescendantsAndSelf().Where(e => e.Name.LocalName == "testsuite"))
        {
            var cases = suite.Elements().Where(e => e.Name.LocalName == "testcase").ToList();
            foreach (var c in cases)
            {
                var name = (string?)c.Attribute("name") ?? "";
                if (name.Length == 0) return new TestCount(null, null, null, null, null, "a test case in it has no name.");
                var of = (string?)c.Attribute("classname") is { Length: > 0 } cls ? cls : (string?)suite.Attribute("name") ?? "";
                var kinds = c.Elements().Select(e => e.Name.LocalName).ToList();
                names.Add(((of.Length > 0 ? of + "." : "") + name,
                    kinds.Contains("failure") || kinds.Contains("error") ? TestResult.Failed : kinds.Contains("skipped") ? TestResult.Skipped : TestResult.Passed));
            }
            // A suite that holds test cases itself says how many: fewer listed means it was cut short.
            if (cases.Count > 0 && int.TryParse((string?)suite.Attribute("tests"), out var said) && said != cases.Count)
                return new TestCount(null, null, null, null, null, $"the suite \"{(string?)suite.Attribute("name")}\" says {said} tests and lists {cases.Count}, so the run was cut short.");
        }
        return Counted(Counting.Report, names);
    }

    /// <summary><paramref name="path"/> from the top of the copy, with / between its parts, when it is inside it; else as it is.</summary>
    internal static string Relative(string path, string folder)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var (full, top) = (path.Replace('\\', '/'), folder.Replace('\\', '/').TrimEnd('/') + "/");
        return full.StartsWith(top, comparison) ? full[top.Length..] : full;
    }

    /// <summary>
    /// What a .NET test run says it tested ("Test run for C:\…\Tests.dll"): each file, as named. Empty when it doesn't say.
    /// </summary>
    internal static IReadOnlyList<string> Tested(string output)
    {
        try
        {
            return [.. Regex.Matches(output, @"(?m)^\s*Test run for (.+?\.(?:dll|exe))\s*\(", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)).Select(m => m.Groups[1].Value.Trim()).Distinct()];
        }
        catch (RegexMatchTimeoutException) { return []; }
    }
}
