using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LlamaTree.Teams.Engineering;

/// <summary>What became of one test in one go.</summary>
internal enum TestResult { Passed, Failed, Skipped }

/// <summary>
/// Which test a result is of: its name as the runner gives it (with its inputs, where it is run for several), the
/// class it is in, the suites around it from the outermost in, the project or assembly it was built into (from the top
/// of the copy), and the framework it was built for where the report says. Two results are of the same test only when
/// all of these are the same; the step they ran in is the one whose list they are kept in. Nothing in it is the
/// folder of the go, which is another one each time.
/// </summary>
/// <param name="Suite">The suites' names from the outermost in, with <see cref="Within"/> between them.</param>
internal readonly record struct TestCase(string Name, string Class = "", string Suite = "", string Project = "", string Framework = "")
{
    /// <summary>Stands between one suite's name and the next inside it.</summary>
    public const char Within = '\u001f';

    private string[] Suites => Suite.Length == 0 ? [] : Suite.Split(Within);

    /// <summary>The test in words for a person: its project, the suites around it, its class and its name.</summary>
    public string Display
    {
        get
        {
            var suites = Suites.ToList();
            var of = Class;
            // The innermost suite is usually the class again, or stands for it where no class is given.
            if (suites.Count > 0 && (of.Length == 0 || of == suites[^1] || of.StartsWith(suites[^1] + ".", StringComparison.Ordinal)))
            {
                if (of.Length == 0) of = suites[^1];
                suites.RemoveAt(suites.Count - 1);
            }
            var text = string.Concat(suites.Select(s => s + " > ")) + (of.Length > 0 && !Name.StartsWith(of + ".", StringComparison.Ordinal) ? of + "." : "") + Name;
            return Project.Length > 0 ? Project + "::" + text : text;
        }
    }

    /// <summary>The test as a LlamaTree before this one named it, in a list kept then: for holding such a list against one kept now.</summary>
    public string Old => Project.Length > 0 ? Project + "::" + Name
        : (Class.Length > 0 ? Class : Suites.LastOrDefault() ?? "") is { Length: > 0 } of ? of + "." + Name : Name;

    /// <summary>The test as one line of a kept list: its name, then its class, suites, project and framework after a tab each, as far as there are any.</summary>
    public string Line
    {
        get
        {
            string[] fields = [Name, Class, Suite, Project, Framework];
            var last = Array.FindLastIndex(fields, f => f.Length > 0);
            return string.Join('\t', fields.Take(Math.Max(1, last + 1)).Select(Escaped));
        }
    }

    /// <summary>The test a line of a kept list names (see <see cref="Line"/>).</summary>
    public static TestCase FromLine(string line)
    {
        var fields = line.Split('\t').Select(Unescaped).ToArray();
        string At(int i) => i < fields.Length ? fields[i] : "";
        return new TestCase(At(0), At(1), At(2), At(3), At(4));
    }

    private static string Escaped(string field) => field.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r");

    private static string Unescaped(string field)
    {
        if (!field.Contains('\\')) return field;
        var text = new StringBuilder(field.Length);
        for (var i = 0; i < field.Length; i++)
            text.Append(field[i] != '\\' || i + 1 == field.Length ? field[i] : field[++i] switch { 't' => '\t', 'n' => '\n', 'r' => '\r', var c => c });
        return text.ToString();
    }
}

/// <summary>One result a step showed: which test, and what became of it. A test listed twice is two of these.</summary>
internal readonly record struct TestSeen(TestCase Case, TestResult Result)
{
    /// <summary>The test in words (<see cref="TestCase.Display"/>).</summary>
    public string Name => Case.Display;
}

/// <summary>The tests one step ran, as far as it says: by name when a report or the names it prints give them, else how many.</summary>
/// <param name="Names">Each result, in the order shown; null when only a number is known.</param>
/// <param name="Problem">Why none of it can be relied on; null when it can. <paramref name="Failed"/> may still say how many failures it is known to hold.</param>
/// <param name="CountOnly">Why <paramref name="Names"/> is null though the totals are whole (more tests than are kept by name); null otherwise.</param>
internal sealed record TestCount(string? Counted, int? Passed, int? Failed, int? Skipped, IReadOnlyList<TestSeen>? Names, string? Problem = null, string? CountOnly = null)
{
    /// <summary>The first line of a list kept by this LlamaTree: one before it wrote no such line, and named each test in one piece.</summary>
    public const string Header = "#names 2";

    /// <summary>How many ran to a result; null when nothing says, or what says so can't be relied on.</summary>
    public int? Executed => Problem != null || (Passed is null && Failed is null) ? null : (Passed ?? 0) + (Failed ?? 0);

    /// <summary>
    /// The names as kept beside the run: after <see cref="Header"/>, a line for each result, "+ " passed, "- " failed,
    /// "~ " skipped, then the test (<see cref="TestCase.Line"/>). A test listed twice has two lines.
    /// </summary>
    public string? NamesText => Names == null ? null
        : string.Join("\n", Names.Select(n => (n.Result == TestResult.Passed ? "+ " : n.Result == TestResult.Failed ? "- " : "~ ") + n.Case.Line).Prepend(Header));

    /// <summary>The results in <see cref="NamesText"/> as it was kept, by this LlamaTree or one before it.</summary>
    public static TestNames Parse(string? text)
    {
        var lines = (text ?? "").Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var names = new TestNames { Structured = lines.Count > 0 && lines[0] == Header };
        foreach (var line in lines)
        {
            if (line.Length <= 2 || line[1] != ' ' || line[0] is not ('+' or '-' or '~')) continue;
            var test = names.Structured ? TestCase.FromLine(line[2..]) : new TestCase(line[2..]);
            var into = line[0] == '~' ? names.Skipped : names.Executed;
            into[test] = into.GetValueOrDefault(test) + 1;
            if (line[0] == '-') names.Failed[test] = names.Failed.GetValueOrDefault(test) + 1;
        }
        return names;
    }
}

/// <summary>The results kept for one step of one go: each test with how many times it ran to a result, failed, or was skipped.</summary>
internal sealed class TestNames
{
    /// <summary>Whether this LlamaTree kept it, each test in its parts. False: one before it did, and each test is a name in one piece, a second of the same name marked " #2".</summary>
    public bool Structured { get; init; }
    /// <summary>Tests that ran to a result, passed or failed, with how many times each.</summary>
    public Dictionary<TestCase, int> Executed { get; } = [];
    public Dictionary<TestCase, int> Failed { get; } = [];
    public Dictionary<TestCase, int> Skipped { get; } = [];

    /// <summary>How many results there are of tests that ran, a test that ran twice counted twice.</summary>
    public int Ran => Executed.Values.Sum();

    /// <summary>
    /// The tests under what both lists can call them: their full identity when this LlamaTree kept both, else the name
    /// an earlier one gave them, with its " #2" for a second of the same name counted as that.
    /// </summary>
    private static Dictionary<string, (int Count, string Name)> Keyed(Dictionary<TestCase, int> tests, bool structured, bool both)
    {
        var keyed = new Dictionary<string, (int Count, string Name)>(StringComparer.Ordinal);
        void Add(string key, string name, int count) => keyed[key] = (keyed.GetValueOrDefault(key).Count + count, name);
        if (both) foreach (var (test, count) in tests) Add(test.Line, test.Display, count);
        else if (structured) foreach (var (test, count) in tests) Add(test.Old, test.Display, count);
        else
            foreach (var (test, count) in tests)
            {
                // "name #3" beside "name" is how a third result of the same name was kept then.
                var marked = Regex.Match(test.Name, @"^(.+) #(\d+)$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
                var first = marked.Success && int.TryParse(marked.Groups[2].Value, out var n) && n >= 2 && tests.ContainsKey(new TestCase(marked.Groups[1].Value)) ? marked.Groups[1].Value : test.Name;
                Add(first, first, count);
            }
        return keyed;
    }

    /// <summary>
    /// The tests that ran to a result in <paramref name="was"/> more times than in <paramref name="now"/>, in words,
    /// with how many times each ran there and here and whether it is skipped here: what is gone, a test listed twice
    /// there and once here included.
    /// </summary>
    public static List<(string Name, int Was, int Now, bool Skipped)> Gone(TestNames was, TestNames now) =>
        Gone(was.Executed, was.Structured, now.Executed, now.Structured, now.Skipped);

    /// <summary>As <see cref="Gone(TestNames, TestNames)"/>, for any two sets of tests with how many times each is in them: those in <paramref name="was"/> more times than in <paramref name="now"/>.</summary>
    public static List<(string Name, int Was, int Now, bool Skipped)> Gone(Dictionary<TestCase, int> was, bool wasStructured, Dictionary<TestCase, int> now, bool nowStructured, Dictionary<TestCase, int>? nowSkipped = null)
    {
        var both = wasStructured && nowStructured;
        var (there, here, skipped) = (Keyed(was, wasStructured, both), Keyed(now, nowStructured, both), nowSkipped == null ? null : Keyed(nowSkipped, nowStructured, both));
        return [.. there.Where(t => here.GetValueOrDefault(t.Key).Count < t.Value.Count).OrderBy(t => t.Value.Name, StringComparer.Ordinal).ThenBy(t => t.Key, StringComparer.Ordinal)
            .Select(t => (t.Value.Name, t.Value.Count, here.GetValueOrDefault(t.Key).Count, skipped?.ContainsKey(t.Key) == true))];
    }

    /// <summary>How many results <paramref name="now"/> has that <paramref name="was"/> doesn't.</summary>
    public static int Added(TestNames was, TestNames now) => Gone(now, was).Sum(t => t.Was - t.Now);
}

/// <summary>
/// Reads which tests a step ran from the report file it wrote (.NET's TRX, or JUnit XML as most other runners can
/// write it), from the names it printed, or from a number it printed. A report counts only when the step wrote it in
/// this go and it is whole: one that was there before, that can't be read, whose own totals don't match what it
/// lists, or that says its run didn't finish, shows no pass. The failures such a report does list are still counted:
/// a failure that is known stays known.
/// </summary>
internal static class TestReports
{
    public const string Trx = "trx", JUnit = "junit";
    /// <summary>The most tests kept by name for one step. More are known by number only.</summary>
    public const int MaxNames = 100_000;
    /// <summary>The most report files one step is read from, and the most folders looked through for them.</summary>
    public const int MaxFiles = 2000, MaxFolders = 1_000_000;

    /// <summary>Why <paramref name="path"/> can't be where a step's report is looked for; null when it can.</summary>
    public static string? PathProblem(string? path) =>
        string.IsNullOrWhiteSpace(path) ? "Say where the step writes its report, from the top of the repository (for example TestResults/*.trx)."
        : Path.IsPathRooted(path) || path.Replace('\\', '/').Split('/').Any(p => p == "..") ? "A report is looked for inside the copy the checks run in: give its place from the top of the repository, without \"..\"."
        : path.IndexOfAny(['\0', '\n', '\r', ':']) >= 0 ? "A report's place can't have a colon or a line break in it: give it from the top of the repository."
        : path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries) is var parts && parts[..^1].Any(p => p != "**" && (p.Contains('*') || p.Contains('?'))) ? "In a report's place, * stands for part of the file's name, not of a folder's. For any folders, write **/."
        : null;

    /// <summary>The files a pattern names, with when each was last written and how long it is.</summary>
    /// <param name="Problem">Why these may not be all of them (too many, or a folder that couldn't be looked into); null when they are all.</param>
    internal sealed record Found(Dictionary<string, (DateTime Written, long Length)> Files, string? Problem);

    /// <summary>The files in <paramref name="folder"/> that <paramref name="pattern"/> names, as far as they could be listed (see <see cref="Search"/>, which also says when that isn't all).</summary>
    public static Dictionary<string, (DateTime Written, long Length)> Find(string folder, string pattern) => Search(folder, pattern).Files;

    /// <summary>
    /// The files in <paramref name="folder"/> that <paramref name="pattern"/> names, every part of it held to: a part
    /// is a folder's name, ** for any folders (or none), and last the file's name, where * stands for any part of a
    /// name and ? for one character. So **/TestResults/*.xml is the .xml files whose own folder is TestResults, and no
    /// others. Names are matched letter for letter, capitals included, on every system. Folders that are links to
    /// elsewhere aren't gone into: a report is looked for inside the copy.
    /// </summary>
    /// <param name="maxFiles">More matches than this is a problem, not a list cut short.</param>
    /// <param name="list">What is in a folder, each with whether it is a folder; for a test to stand in for the disk.</param>
    public static Found Search(string folder, string pattern, int maxFiles = MaxFiles, Func<string, IEnumerable<(string Name, bool Folder)>>? list = null)
    {
        var found = new Dictionary<string, (DateTime, long)>(StringComparer.Ordinal);
        var parts = pattern.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || (list == null && !Directory.Exists(folder))) return new Found(found, null);
        list ??= Entries;
        var unread = new List<string>();
        var (folders, over) = (0, (string?)null);

        // at: the parts of the pattern that what is in this folder may be matched by.
        void Walk(string dir, SortedSet<int> at)
        {
            if (over != null) return;
            if (++folders > MaxFolders) { over = $"there are more than {MaxFolders:N0} folders to look through"; return; }
            // ** may also stand for no folder at all: what follows it is matched here too.
            foreach (var i in at.ToList())
                for (var next = i; parts[next] == "**" && next + 1 < parts.Length; next++) at.Add(next + 1);
            List<(string Name, bool Folder)> entries;
            try { entries = [.. list(dir).OrderBy(e => e.Name, StringComparer.Ordinal)]; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                unread.Add(dir == folder ? "the folder itself" : Relative(dir, folder));
                return;
            }
            foreach (var (name, isFolder) in entries)
            {
                var deeper = new SortedSet<int>();
                var file = false;
                foreach (var i in at)
                {
                    var last = i == parts.Length - 1;
                    if (parts[i] == "**")
                    {
                        if (isFolder) deeper.Add(i);
                        else file |= last;   // ** at the end: every file below
                    }
                    else if (!Matches(parts[i], name)) continue;
                    else if (last) file |= !isFolder;
                    else if (isFolder) deeper.Add(i + 1);
                }
                var path = Path.Combine(dir, name);
                if (file)
                {
                    if (found.Count >= maxFiles) { over = $"more than {maxFiles:N0} files match"; return; }
                    try
                    {
                        var info = new FileInfo(path);
                        found[path] = (info.LastWriteTimeUtc, info.Length);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { unread.Add(Relative(path, folder)); }
                }
                if (deeper.Count > 0) Walk(path, deeper);
                if (over != null) return;
            }
        }

        Walk(folder, [0]);
        return new Found(found, over ?? (unread.Count == 0 ? null : $"{unread[0]} couldn't be looked into{(unread.Count > 1 ? $", nor could {unread.Count - 1} more" : "")}"));
    }

    /// <summary>What is in a folder on disk: files and folders, without folders that are links to elsewhere.</summary>
    private static IEnumerable<(string Name, bool Folder)> Entries(string dir) =>
        new DirectoryInfo(dir).EnumerateFileSystemInfos().Where(e => e is not DirectoryInfo || (e.Attributes & FileAttributes.ReparsePoint) == 0).Select(e => (e.Name, e is DirectoryInfo));

    /// <summary>Whether <paramref name="name"/> is what <paramref name="pattern"/> stands for (* any characters, ? one), letter for letter.</summary>
    internal static bool Matches(string pattern, string name)
    {
        var (p, n, star, mark) = (0, 0, -1, 0);
        while (n < name.Length)
            if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == name[n])) (p, n) = (p + 1, n + 1);
            else if (p < pattern.Length && pattern[p] == '*') (star, mark, p) = (p, n, p + 1);
            else if (star >= 0) (p, n, mark) = (star + 1, mark + 1, mark + 1);
            else return false;
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }

    /// <summary>
    /// What <paramref name="step"/> showed of its tests: from its report when it has one, else the names it printed,
    /// else a number. <paramref name="before"/>: the report files that were there before the step ran, which don't count
    /// unless the step wrote them again.
    /// </summary>
    /// <param name="beforeProblem">Why <paramref name="before"/> may not be all that was there (see <see cref="Found.Problem"/>).</param>
    /// <param name="cut">Whether part of <paramref name="output"/> was left out for length: names or a number read from it can't then be all of them. A report file is read whole all the same.</param>
    public static TestCount Read(CheckStep step, string output, string folder, IReadOnlyDictionary<string, (DateTime Written, long Length)>? before, string? beforeProblem = null, bool cut = false)
    {
        static TestCount Not(string problem, int failed = 0) => new(null, null, failed > 0 ? failed : null, null, null, problem);
        if (step.Report != null)
        {
            if (PathProblem(step.ReportPath) is { } bad) return Not(bad);
            var now = Search(folder, step.ReportPath!);
            // Not the same as no report: which files there are, or which of them are new, isn't known.
            if (now.Problem != null) return Not($"The reports at {step.ReportPath} couldn't all be found: {now.Problem}. Which tests ran isn't known from the ones that were.");
            if (beforeProblem != null) return Not($"The reports at {step.ReportPath} couldn't all be listed before the step ran ({beforeProblem}), so which of them the step wrote isn't known.");
            var fresh = now.Files.Where(f => before == null || !before.TryGetValue(f.Key, out var was) || was != f.Value).Select(f => f.Key).OrderBy(f => f, StringComparer.Ordinal).ToList();
            if (fresh.Count == 0)
                return Not(now.Files.Count > 0
                    ? $"The report {step.ReportPath} was there before the step ran, and the step didn't write it again: it says nothing about this go."
                    : $"The step wrote no report at {step.ReportPath}.");
            var all = new List<TestSeen>();
            var (failed, problem) = (0, (string?)null);
            foreach (var file in fresh)
            {
                var one = step.Report == Trx ? TrxOf(file, folder) : JUnitOf(file, folder);
                failed += one.Failed;
                if (one.Problem != null) problem ??= $"The report {Path.GetFileName(file)} can't be relied on: {one.Problem}";
                else all.AddRange(one.Cases);
            }
            return problem != null ? Not(problem, failed) : Counted(Counting.Report, all);
        }
        if (step.NamePattern != null)
        {
            if (cut) return Not("It printed more than is kept, so the names it printed can't all have been read. Have it write a report file, or print less.");
            try
            {
                var names = Regex.Matches(output, step.NamePattern, RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(5))
                    .Select(m => (m.Groups.Count > 1 ? m.Groups[1].Value : m.Value).Trim()).Where(n => n.Length > 0).Select(n => new TestSeen(new TestCase(n), TestResult.Passed)).ToList();
                return names.Count == 0 ? new TestCount(null, null, null, null, null) : Counted(Counting.Names, names);
            }
            catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
            {
                return Not("The pattern for the tests' names couldn't be used on what the step printed.");
            }
        }
        if (cut && !string.IsNullOrEmpty(step.CountPattern)) return Not("It printed more than is kept, so the number of tests it printed can't be read for certain. Have it write a report file, or print less.");
        return Count(step, output) is { } n ? new TestCount(Counting.Count, n, null, null, null) : new TestCount(null, null, null, null, null);
    }

    /// <summary>Totals from the results, with each of them by name unless there are more than <see cref="MaxNames"/>: then the totals stand, and say why they stand alone.</summary>
    private static TestCount Counted(string how, List<TestSeen> all) =>
        new(how, all.Count(t => t.Result == TestResult.Passed), all.Count(t => t.Result == TestResult.Failed), all.Count(t => t.Result == TestResult.Skipped),
            all.Count <= MaxNames ? all : null,
            CountOnly: all.Count <= MaxNames ? null : $"It showed {all.Count:N0} tests, more than the {MaxNames:N0} that are kept by name: they are known by number only.");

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

    /// <summary>One report file as read: each result it lists, how many failures it is known to hold (those it only counts included), and why it can't be relied on, if it can't.</summary>
    private sealed record Listed(List<TestSeen> Cases, int Failed, string? Problem);

    private static TestCount Whole(Listed read) => read.Problem != null ? new TestCount(null, null, read.Failed > 0 ? read.Failed : null, null, null, read.Problem) : Counted(Counting.Report, read.Cases);

    private static int Number(XElement e, string attribute) => int.TryParse((string?)e.Attribute(attribute), out var n) ? n : 0;

    /// <summary>
    /// A TRX file: each result by its test's name, with the test's class and its own assembly (from the top of the
    /// copy) when the file gives them, so the same test in two projects or for two frameworks is two tests. The run's
    /// summary, its totals and the results listed must agree, and the run must have finished: else the file shows no pass.
    /// </summary>
    internal static TestCount ReadTrx(string file, string folder) => Whole(TrxOf(file, folder));

    private static Listed TrxOf(string file, string folder)
    {
        if (Load(file, out var unread) is not { Root: { } root }) return new Listed([], 0, unread ?? "it is empty.");
        if (root.Name.LocalName != "TestRun") return new Listed([], 0, "it isn't a TRX file.");
        var ns = root.Name.Namespace;
        var of = new Dictionary<string, (string Project, string Framework, string Class)>(StringComparer.OrdinalIgnoreCase);
        foreach (var test in root.Descendants(ns + "UnitTest"))
            if ((string?)test.Attribute("id") is { } id)
            {
                var where = (string?)test.Attribute("storage") is { Length: > 0 } s ? Relative(s, folder) : "";
                // "Namespace.Class, Assembly, Version=…" in older files: the class is what stands before the comma.
                var cls = ((string?)test.Element(ns + "TestMethod")?.Attribute("className") ?? "").Split(',')[0].Trim();
                of[id] = (where, where.Split('/').SkipLast(1).LastOrDefault(p => Framework.IsMatch(p)) ?? "", cls);
            }

        // The results themselves: those directly under Results. A test run for several rows of data lists the rows
        // inside its own result, and the totals may count either, so both ways of counting are tried against them.
        static bool Result(XElement e) => e.Name.LocalName.EndsWith("Result", StringComparison.Ordinal) && (e.Attribute("outcome") != null || e.Attribute("testName") != null);
        var top = root.Elements(ns + "Results").Elements().Where(Result).ToList();
        var rows = root.Elements(ns + "Results").Descendants().Where(e => Result(e) && !e.Elements(ns + "InnerResults").Elements().Any(Result)).ToList();
        var summary = root.Elements(ns + "ResultSummary").FirstOrDefault();
        var counters = summary?.Elements(ns + "Counters").FirstOrDefault();
        var listed = counters != null && int.TryParse((string?)counters.Attribute("total"), out var said) && said != top.Count && said == rows.Count ? rows : top;

        string? problem = null;
        var cases = new List<TestSeen>();
        foreach (var r in listed)
        {
            var name = (string?)r.Attribute("testName") ?? "";
            if (name.Length == 0) { problem ??= "a result in it has no test name."; continue; }
            var (project, framework, cls) = (string?)r.Attribute("testId") is { } id && of.TryGetValue(id, out var its) ? its : ("", "", "");
            var outcome = ((string?)r.Attribute("outcome") ?? "").ToLowerInvariant();
            TestResult? result = outcome switch
            {
                "passed" or "warning" or "passedbutrunaborted" => TestResult.Passed,
                "failed" or "error" or "timeout" or "aborted" => TestResult.Failed,
                "notexecuted" or "inconclusive" or "notrunnable" or "pending" or "inprogress" or "disconnected" => TestResult.Skipped,   // not a test that ran to a result
                _ => null,
            };
            if (outcome is "pending" or "inprogress" or "disconnected" or "passedbutrunaborted") problem ??= $"the result of {name} is \"{(string?)r.Attribute("outcome")}\": the run didn't finish.";
            if (result == null) problem ??= $"the result of {name} is {(outcome.Length == 0 ? "not given" : $"\"{(string?)r.Attribute("outcome")}\", which LlamaTree doesn't know")}.";
            // Most runners give the name with its class before it: the class is then not kept a second time.
            cases.Add(new TestSeen(new TestCase(name, name.StartsWith(cls + ".", StringComparison.Ordinal) ? "" : cls, "", project, framework), result ?? TestResult.Skipped));
        }
        var (passed, failed) = (cases.Count(c => c.Result == TestResult.Passed), cases.Count(c => c.Result == TestResult.Failed));
        var known = failed;

        // Its own totals must be what it lists: a run cut short leaves a file that lists less.
        if (summary == null) problem ??= "it has no summary of the run, so the run may not have finished.";
        else if (counters == null) problem ??= "it has no totals to hold its results against.";
        else
        {
            if (int.TryParse((string?)counters.Attribute("total"), out var total) && total != listed.Count)
                problem ??= $"it says {total} tests and lists {listed.Count}, so the run was cut short.";
            var (saidPassed, saidFailed) = (Number(counters, "passed") + Number(counters, "warning") + Number(counters, "passedButRunAborted"), Number(counters, "failed") + Number(counters, "error") + Number(counters, "timeout") + Number(counters, "aborted"));
            if (counters.Attribute("passed") != null && (saidPassed != passed || saidFailed != failed))
                problem ??= $"its totals say {saidPassed} passed and {saidFailed} failed, and it lists {passed} passed and {failed} failed.";
            known = Math.Max(known, saidFailed);
        }
        switch (((string?)summary?.Attribute("outcome") ?? "").ToLowerInvariant())
        {
            case "completed" or "passed" or "warning": break;
            case "failed" or "error":
                // A run that failed with no test that did: something outside the tests went wrong, and that is a failure too.
                if (known == 0) (known, problem) = (1, problem ?? "it says the run failed, and lists no test that did.");
                break;
            case "aborted" or "passedbutrunaborted": problem ??= "it says the run was aborted."; break;
            case var other when summary != null: problem ??= $"it says the run came to \"{other}\", which isn't a run that finished."; break;
        }
        if (root.Descendants(ns + "RunInfo").FirstOrDefault(i => ((string?)i.Attribute("outcome") ?? "").Equals("Error", StringComparison.OrdinalIgnoreCase)) is { } wrong)
            (known, problem) = (Math.Max(known, 1), problem ?? $"it reports an error in the run itself ({Short(wrong.Value)}).");
        return new Listed(cases, known, problem);
    }

    private static readonly Regex Framework = new(@"^(?:net\d+(?:\.\d+)*(?:-[a-z0-9.]+)?|netcoreapp\d+\.\d+|netstandard\d+\.\d+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static string Short(string text) => Regex.Replace(text, @"\s+", " ").Trim() is var one && one.Length <= 160 ? one : one[..159] + "…";

    /// <summary>
    /// A JUnit XML file: each test case once, wherever it stands (in a suite, in a suite inside a suite, or directly
    /// under the top), by its suites, class and name. Each total a suite or the top gives is held against what is
    /// listed under it; a suite that says it has tests and lists none, or says more failed than it lists, can't be
    /// relied on.
    /// </summary>
    /// <param name="folder">The folder of the go, left out of suites' and classes' names where a runner puts it there; null: none to leave out.</param>
    internal static TestCount ReadJUnit(string file, string? folder = null) => Whole(JUnitOf(file, folder));

    private static Listed JUnitOf(string file, string? folder)
    {
        if (Load(file, out var unread) is not { Root: { } root }) return new Listed([], 0, unread ?? "it is empty.");
        if (root.Name.LocalName is not ("testsuite" or "testsuites")) return new Listed([], 0, "it isn't a JUnit report.");
        string? problem = null;
        var cases = new List<TestSeen>();
        var (known, nameless) = (0, 0);
        string Clean(string? text) => folder == null ? text ?? "" : Placeless(text ?? "", folder);

        // Gives what is under one suite (or the top): its test cases, those of them that failed, and how many
        // <failure> and <error> they hold, each for the suite alone and for everything below it.
        (int Cases, int Failed, int Marks) Walk(XElement at, string suites)
        {
            var (own, all) = ((Cases: 0, Failed: 0, Marks: 0), (Cases: 0, Failed: 0, Marks: 0));
            var itself = 0;   // failures the suite reports of itself, outside any test case
            foreach (var e in at.Elements())
                switch (e.Name.LocalName)
                {
                    case "testcase":
                        var name = (string?)e.Attribute("name") ?? "";
                        var kinds = e.Elements().Select(k => k.Name.LocalName).ToList();
                        var marks = kinds.Count(k => k is "failure" or "error");
                        var (status, said) = (((string?)e.Attribute("status") ?? "").ToLowerInvariant(), ((string?)e.Attribute("result") ?? "").ToLowerInvariant());
                        var result = marks > 0 ? TestResult.Failed
                            : kinds.Contains("skipped") || status is "notrun" or "skipped" or "disabled" or "ignored" || said is "skipped" or "suppressed" ? TestResult.Skipped : TestResult.Passed;
                        if (name.Length == 0) nameless++;
                        else cases.Add(new TestSeen(new TestCase(name, Clean((string?)e.Attribute("classname")), suites), result));
                        own = (own.Cases + 1, own.Failed + (result == TestResult.Failed ? 1 : 0), own.Marks + marks);
                        break;
                    case "testsuite":
                        var below = Walk(e, (suites.Length > 0 ? suites + TestCase.Within : "") + Clean((string?)e.Attribute("name")));
                        all = (all.Cases + below.Cases, all.Failed + below.Failed, all.Marks + below.Marks);
                        break;
                    case "failure" or "error":
                        itself++;
                        break;
                }
            all = (all.Cases + own.Cases, all.Failed + own.Failed + itself, all.Marks + own.Marks + itself);
            var who = at == root && at.Name.LocalName == "testsuites" ? "it" : $"the suite \"{(string?)at.Attribute("name")}\"";
            if (itself > 0) problem ??= $"{who} reports a failure of its own, outside any test case.";
            // A total is of the suite's own cases or of everything below it, as the runner has it: either will do, and nothing else.
            if (int.TryParse((string?)at.Attribute("tests"), out var tests) && tests != own.Cases && tests != all.Cases)
                problem ??= all.Cases == 0 ? $"{who} says {tests} tests and lists none." : $"{who} says {tests} tests and lists {(own.Cases > 0 ? own.Cases : all.Cases)}, so the run was cut short.";
            if (at.Attribute("failures") != null || at.Attribute("errors") != null)
            {
                var bad = Number(at, "failures") + Number(at, "errors");
                known = Math.Max(known, bad);
                if (bad != own.Failed && bad != all.Failed && bad != own.Marks && bad != all.Marks)
                    problem ??= $"{who} says {bad} failed and lists {all.Failed} that did.";
            }
            return all;
        }

        var whole = Walk(root, root.Name.LocalName == "testsuite" ? Clean((string?)root.Attribute("name")) : "");
        if (nameless > 0) problem ??= "a test case in it has no name.";
        if (root.Descendants().Count(e => e.Name.LocalName == "testcase") != whole.Cases) problem ??= "it has test cases where a JUnit report doesn't hold them, so they can't be told apart from the rest.";
        return new Listed(cases, Math.Max(known, whole.Failed), problem);
    }

    /// <summary><paramref name="path"/> from the top of the copy, with / between its parts, when it is inside it; else as it is.</summary>
    internal static string Relative(string path, string folder)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var full = path.Replace('\\', '/');
        foreach (var top in Tops(folder))
            if (full.StartsWith(top + "/", comparison)) return full[(top.Length + 1)..];
        return full;
    }

    /// <summary><paramref name="text"/> with the folder of the go written as "." wherever it is named, so that it reads the same from one go to the next.</summary>
    internal static string Placeless(string text, string folder)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var top in Tops(folder).SelectMany(t => new[] { t, t.Replace('/', '\\') }).Distinct().OrderByDescending(t => t.Length))
            if (text.Contains(top, comparison)) text = text.Replace(top, ".", comparison);
        return text;
    }

    /// <summary>The ways a folder is written, with / between its parts: as given, and on macOS with or without the /private its temporary folders are also known under.</summary>
    private static IEnumerable<string> Tops(string folder)
    {
        var top = folder.Replace('\\', '/').TrimEnd('/');
        if (top.Length == 0) yield break;
        yield return top;
        if (top.StartsWith("/private/", StringComparison.Ordinal)) yield return top["/private".Length..];
        else if (top.StartsWith('/')) yield return "/private" + top;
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
