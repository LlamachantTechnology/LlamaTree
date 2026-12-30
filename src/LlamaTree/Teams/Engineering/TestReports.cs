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
        foreach (var (line, at) in lines.Select((l, i) => (l, i)))
        {
            if (line.Length <= 2 || line[1] != ' ' || line[0] is not ('+' or '-' or '~'))
            {
                // Anything else than the heading and a result a line: the list was cut short, or isn't one.
                if (line.Length > 0 && !(at == 0 && names.Structured)) names.Unread++;
                continue;
            }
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

    /// <summary>Lines in it that are no result: more than none, and it was cut short or isn't such a list.</summary>
    public int Unread { get; set; }

    /// <summary>
    /// Why this list can't be what was kept for a step that ran <paramref name="executed"/> tests to a result and
    /// skipped <paramref name="skipped"/> (null: not noted); null when it has as many of each as that. A list that is
    /// shorter or longer than its step's own totals isn't held against anything: a test missing from it would look
    /// like one that never ran.
    /// </summary>
    public string? Differs(int? executed, int? skipped) =>
        Unread > 0 ? $"it has {(Unread == 1 ? "a line that names" : Unread + " lines that name")} no test"
        : executed is { } ran && ran != Ran ? $"it names {Ran} that ran where the step's totals say {ran}"
        : skipped is { } idle && idle != Skipped.Values.Sum() ? $"it names {Skipped.Values.Sum()} that were skipped where the step's totals say {idle}"
        : null;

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
/// this go and it is whole: one that was there before, that is a link to a file somewhere else, that can't be read,
/// any of whose own totals doesn't match what it lists, or that says its run didn't finish, shows no pass. The
/// failures such a report does list or count are still counted, wherever in it they are said (a total, a suite, a
/// test, a row of a test run for several rows): a failure that is known stays known.
/// </summary>
/// <summary>The files a test runner said it tested, as they were read from what it printed, once.</summary>
/// <param name="Files">Each file, as named.</param>
/// <param name="Whole">Whether what it printed was read through: where not, <paramref name="Files"/> isn't known to be all of them, or any.</param>
internal sealed record RunnerNames(IReadOnlyList<string> Files, bool Whole);

internal static class TestReports
{
    public const string Trx = "trx", JUnit = "junit";
    /// <summary>The most tests kept by name for one step. More are known by number only.</summary>
    public const int MaxNames = 100_000;
    /// <summary>The most report files one step is read from, and the most folders looked through for them.</summary>
    public const int MaxFiles = 2000, MaxFolders = 1_000_000;

    /// <summary>
    /// The parts of a report's place, from the top of the copy: its folders, then the file's name. "." stands for
    /// the folder it is written in and is left out wherever it stands, so ./TestResults/*.xml and TestResults/./*.xml
    /// are TestResults/*.xml. ".." is kept as it is: no place with it in is looked into (<see cref="PathProblem"/>).
    /// </summary>
    internal static string[] Parts(string path) => [.. path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".")];

    /// <summary>Why <paramref name="path"/> can't be where a step's report is looked for; null when it can.</summary>
    public static string? PathProblem(string? path) =>
        string.IsNullOrWhiteSpace(path) || Parts(path).Length == 0 ? "Say where the step writes its report, from the top of the repository (for example TestResults/*.trx)."
        : Path.IsPathRooted(path) || Parts(path).Any(p => p == "..") ? "A report is looked for inside the copy the checks run in: give its place from the top of the repository, without \"..\"."
        : path.IndexOfAny(['\0', '\n', '\r', ':']) >= 0 ? "A report's place can't have a colon or a line break in it: give it from the top of the repository."
        : Parts(path)[..^1].Any(p => p != "**" && (p.Contains('*') || p.Contains('?'))) ? "In a report's place, * stands for part of the file's name, not of a folder's. For any folders, write **/."
        : null;

    /// <summary>The files a pattern names, with when each was last written and how long it is.</summary>
    /// <param name="Problem">Why these may not be all of them (too many, or a folder that couldn't be looked into); null when they are all.</param>
    /// <param name="Linked">Files the pattern names that are links to somewhere else, from the top of the folder: none of them is among <paramref name="Files"/>, and none is read.</param>
    internal sealed record Found(Dictionary<string, (DateTime Written, long Length)> Files, string? Problem, IReadOnlyList<string>? Linked = null);

    /// <summary>The files in <paramref name="folder"/> that <paramref name="pattern"/> names, as far as they could be listed (see <see cref="Search"/>, which also says when that isn't all).</summary>
    public static Dictionary<string, (DateTime Written, long Length)> Find(string folder, string pattern) => Search(folder, pattern).Files;

    /// <summary>
    /// The files in <paramref name="folder"/> that <paramref name="pattern"/> names, every part of it held to: a part
    /// is a folder's name, ** for any folders (or none), and last the file's name, where * stands for any part of a
    /// name and ? for one character. So **/TestResults/*.xml is the .xml files whose own folder is TestResults, and no
    /// others. A part that is "." is left out (<see cref="Parts"/>). Names are matched letter for letter, capitals
    /// included, on every system. A report is looked for inside the copy, and what is a link may lead out of it,
    /// wherever it is said to lead: a folder that is a link isn't gone into, and a file that is one isn't among the
    /// files found. Such a file is named in <see cref="Found.Linked"/>, since a step may have written its report as
    /// one: the step then shows nothing, and why is said (<see cref="Read"/>).
    /// </summary>
    /// <param name="maxFiles">More matches than this is a problem, not a list cut short.</param>
    /// <param name="list">What is in a folder, each with whether it is a folder; for a test to stand in for the disk.</param>
    /// <param name="linked">Whether a file is a link to somewhere else; for a test to stand in for the disk.</param>
    public static Found Search(string folder, string pattern, int maxFiles = MaxFiles, Func<string, IEnumerable<(string Name, bool Folder)>>? list = null, Func<FileInfo, bool>? linked = null)
    {
        var found = new Dictionary<string, (DateTime, long)>(StringComparer.Ordinal);
        var parts = Parts(pattern);
        if (parts.Any(p => p == "..")) return new Found(found, "its place leaves the copy the checks run in");
        if (parts.Length == 0 || (list == null && !Directory.Exists(folder))) return new Found(found, null);
        list ??= Entries;
        linked ??= Link;
        var (unread, links) = (new List<string>(), new List<string>());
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
                        if (linked(info)) links.Add(Relative(path, folder));
                        else found[path] = (info.LastWriteTimeUtc, info.Length);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { unread.Add(Relative(path, folder)); }
                }
                if (deeper.Count > 0) Walk(path, deeper);
                if (over != null) return;
            }
        }

        Walk(folder, [0]);
        return new Found(found, over ?? (unread.Count == 0 ? null : $"{unread[0]} couldn't be looked into{(unread.Count > 1 ? $", nor could {unread.Count - 1} more" : "")}"), links);
    }

    /// <summary>Whether a file is a link to somewhere else (a symbolic link, or on Windows any other reparse point), whether or not what it leads to is there.</summary>
    private static bool Link(FileInfo file) => file.LinkTarget != null || (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) != 0);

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
            // A report that is a link may be a file outside the copy, which this go didn't write there: it isn't read, and the step isn't taken to have written none.
            if (now.Linked is { Count: > 0 } links)
                return Not($"The report {links[0]}{(links.Count > 1 ? $" (and {links.Count - 1} more)" : "")} is a link to somewhere else, and a report is read only from inside the copy the checks ran in. Have the step write the file itself.");
            var fresh = now.Files.Where(f => before == null || !before.TryGetValue(f.Key, out var was) || was != f.Value).Select(f => f.Key).OrderBy(f => f, StringComparer.Ordinal).ToList();
            // The step's shards, where the person said how many report files it writes each go: fewer is a go some of
            // whose tests are in no report that was read, and more is files nobody said were its own.
            // A failure listed in a file that was written is one all the same: what isn't known is the rest, and a
            // known failure is never left as "couldn't say".
            if (step.ReportFiles is { } shards && fresh.Count > 0 && fresh.Count != shards)
                return Not($"The step is to write {shards} report file{(shards == 1 ? "" : "s")} at {step.ReportPath} each go, and wrote {fresh.Count}: "
                    + (fresh.Count < shards ? $"the tests of the missing {(shards - fresh.Count == 1 ? "one" : "ones")} aren't known, so this isn't all of them." : "which of them are this go's isn't known."),
                    fresh.Sum(file => (step.Report == Trx ? TrxOf(file, folder) : JUnitOf(file, folder)).Failed));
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
        if (Count(step, output, out var unread) is { } n) return new TestCount(Counting.Count, n, null, null, null);
        return unread == null ? new TestCount(null, null, null, null, null)
            : Not($"What it printed gives the number of tests as \"{(unread.Length > 40 ? unread[..39] + "…" : unread)}\", which isn't a number, so how many ran isn't known: that is never taken for none. Change the pattern so that it takes the number out, or have the step write a report file.");
    }

    /// <summary>Totals from the results, with each of them by name unless there are more than <see cref="MaxNames"/>: then the totals stand, and say why they stand alone.</summary>
    private static TestCount Counted(string how, List<TestSeen> all) =>
        new(how, all.Count(t => t.Result == TestResult.Passed), all.Count(t => t.Result == TestResult.Failed), all.Count(t => t.Result == TestResult.Skipped),
            all.Count <= MaxNames ? all : null,
            CountOnly: all.Count <= MaxNames ? null : $"It showed {all.Count:N0} tests, more than the {MaxNames:N0} that are kept by name: they are known by number only.");

    /// <summary>
    /// How many tests <paramref name="output"/> says ran, by the step's pattern; null when it has none, or it's no
    /// pattern, or nothing matches, or what any match takes out isn't a whole number from 0 up ("unknown", nothing at
    /// all, a number too large): what can't be read is never counted as none.
    /// </summary>
    public static int? Count(CheckStep step, string output) => Count(step, output, out _);

    /// <summary>As <see cref="Count(CheckStep, string)"/>; <paramref name="unread"/> is what stood where a number should and wasn't one, when that is why there is no count.</summary>
    public static int? Count(CheckStep step, string output, out string? unread)
    {
        unread = null;
        if (string.IsNullOrEmpty(step.CountPattern)) return null;
        try
        {
            var matches = Regex.Matches(output, step.CountPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            if (matches.Count == 0) return null;
            long sum = 0;
            foreach (Match m in matches)
            {
                var said = m.Groups.Count > 1 ? m.Groups[1].Value : m.Value;
                if (m.Groups.Count < 2 || !int.TryParse(said, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) || (sum += n) > int.MaxValue)
                {
                    unread = said;
                    return null;
                }
            }
            return (int)sum;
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

    /// <summary>
    /// A total a suite gives of itself (<paramref name="attribute"/>: tests, failures, errors, skipped, disabled): the
    /// number, or null when it gives none. One that is there and isn't a whole number from 0 up can't be read, and is
    /// never taken for none or for nothing said: <paramref name="problem"/> then says so, and the report isn't relied on.
    /// </summary>
    private static int? Total(XElement e, string attribute, string who, ref string? problem)
    {
        if ((string?)e.Attribute(attribute) is not { } said) return null;
        if (int.TryParse(said.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)) return n;
        problem ??= $"{who} gives its {attribute} as \"{(said.Length > 40 ? said[..39] + "…" : said)}\", which isn't a number, so what it says of its tests can't be read.";
        return null;
    }

    /// <summary>What a TRX result's outcome says became of its test; null for one LlamaTree doesn't know.</summary>
    private static TestResult? Came(string outcome) => outcome switch
    {
        "passed" or "warning" or "passedbutrunaborted" => TestResult.Passed,
        "failed" or "error" or "timeout" or "aborted" => TestResult.Failed,
        "notexecuted" or "inconclusive" or "notrunnable" or "pending" or "inprogress" or "disconnected" => TestResult.Skipped,   // not a test that ran to a result
        _ => null,
    };

    private static readonly string[] PassedKinds = ["passed", "warning", "passedbutrunaborted"], FailedKinds = ["failed", "error", "timeout", "aborted"];

    /// <summary>
    /// A TRX file: each result by its test's name, with the test's class and its own assembly (from the top of the
    /// copy) when the file gives them, so the same test in two projects or for two frameworks is two tests. A test run
    /// for several rows of data lists the rows inside its own result: each row is then a result, by its own name,
    /// whichever way the file's totals count, so a row that failed, went or was put in place of another shows. A
    /// failure said anywhere (a row, the result around it, a total) is one. The run's summary, every total it gives
    /// and the results listed must agree, and the run must have finished: else the file shows no pass.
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
                var where = (string?)test.Attribute("storage") is { Length: > 0 } s ? Relative(s, folder, lowered: true) : "";
                // "Namespace.Class, Assembly, Version=…" in older files: the class is what stands before the comma.
                var cls = ((string?)test.Element(ns + "TestMethod")?.Attribute("className") ?? "").Split(',')[0].Trim();
                of[id] = (where, where.Split('/').SkipLast(1).LastOrDefault(p => Framework.IsMatch(p)) ?? "", cls);
            }

        // The results: those directly under Results, and inside one of them the rows of a test run for several rows of
        // data. What is kept and held against another go is always the rows (and the tests that have none), so that
        // one row can't fail, go or be swapped unseen behind the result around it. The totals may count either.
        static bool Result(XElement e) => e.Name.LocalName.EndsWith("Result", StringComparison.Ordinal) && (e.Attribute("outcome") != null || e.Attribute("testName") != null);
        static string Outcome(XElement e) => ((string?)e.Attribute("outcome") ?? "").ToLowerInvariant();
        bool Around(XElement e) => e.Elements(ns + "InnerResults").Elements().Any(Result);
        var top = root.Elements(ns + "Results").Elements().Where(Result).ToList();
        var every = root.Elements(ns + "Results").Descendants().Where(Result).ToList();
        var rows = every.Where(e => !Around(e)).ToList();
        // One summary, with one set of totals: a second of either may say something else, and nothing says which is the run's.
        var (summaries, totals) = (root.Descendants(ns + "ResultSummary").ToList(), root.Descendants(ns + "Counters").ToList());
        var summary = root.Elements(ns + "ResultSummary").FirstOrDefault();
        var counters = summary?.Elements(ns + "Counters").FirstOrDefault();

        string? problem = summaries.Count > 1 ? $"it has {summaries.Count} summaries of the run, and a run has one: which of them is this run's isn't known."
            : totals.Count > 1 ? $"its summary has {totals.Count} sets of totals, and a run has one: which of them is this run's isn't known." : null;
        var cases = new List<TestSeen>();
        var above = 0;   // results that say they failed with no row inside them that did
        var failed = new Dictionary<string, int>(StringComparer.Ordinal);   // the rows whose result is "Failed", by name: how many of each
        foreach (var r in every)
        {
            var name = (string?)r.Attribute("testName") ?? "";
            if (name.Length == 0) { problem ??= "a result in it has no test name."; continue; }
            var outcome = Outcome(r);
            var result = Came(outcome);
            if (outcome is "pending" or "inprogress" or "disconnected" or "passedbutrunaborted" or "aborted") problem ??= $"the result of {name} is \"{(string?)r.Attribute("outcome")}\": the run didn't finish.";
            if (result == null) problem ??= $"the result of {name} is {(outcome.Length == 0 ? "not given" : $"\"{(string?)r.Attribute("outcome")}\", which LlamaTree doesn't know")}.";
            if (Around(r))
            {
                // A failure said of the test as a whole stays one, though none of its rows says which.
                if (result == TestResult.Failed && !r.Descendants().Any(d => Result(d) && !Around(d) && Came(Outcome(d)) == TestResult.Failed))
                    (above, problem) = (above + 1, problem ?? $"the result of {name} is \"{(string?)r.Attribute("outcome")}\", and no row inside it is: which of them failed isn't known.");
                continue;
            }
            if (outcome == "failed") failed[name] = failed.GetValueOrDefault(name) + 1;
            var (project, framework, cls) = (string?)r.Attribute("testId") is { } id && of.TryGetValue(id, out var its) ? its : ("", "", "");
            // Most runners give the name with its class before it: the class is then not kept a second time.
            cases.Add(new TestSeen(new TestCase(name, name.StartsWith(cls + ".", StringComparison.Ordinal) ? "" : cls, "", project, framework), result ?? TestResult.Skipped));
        }
        var known = cases.Count(c => c.Result == TestResult.Failed) + above;
        // A failure any other summary or set of totals says of the run is known of, though it isn't the one read below.
        if (summaries.Count > 1 || totals.Count > 1)
            known = Math.Max(known, Math.Max(summaries.Any(s => ((string?)s.Attribute("outcome") ?? "").ToLowerInvariant() is "failed" or "error") ? 1 : 0,
                // (Summaries may give no totals at all: then none of them counts one.)
                totals.Select(t => t.Attributes().Sum(a => FailedKinds.Contains(a.Name.LocalName.ToLowerInvariant()) && int.TryParse(a.Value, out var n) && n > 0 ? n : 0)).DefaultIfEmpty(0).Max()));

        // Its own totals must be what it lists: a run cut short leaves a file that lists less.
        if (summary == null) problem ??= "it has no summary of the run, so the run may not have finished.";
        else if (counters == null) problem ??= "it has no totals to hold its results against.";
        else
        {
            // Each total it gives, by name; -1 for one that isn't a number.
            var said = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var a in counters.Attributes().Where(a => !a.IsNamespaceDeclaration))
            {
                var number = int.TryParse(a.Value, out var n) && n >= 0;
                var kind = a.Name.LocalName.ToLowerInvariant();
                // XML tells "failed" from "Failed", and the totals are read by name whatever the case: the same total
                // given twice is two answers to one question, whether or not they agree. Neither is dropped for the
                // other: the larger is kept, so a failure one of them counts is still known of.
                if (said.TryGetValue(kind, out var already))
                {
                    var first = counters.Attributes().First(b => !b.IsNamespaceDeclaration && b.Name.LocalName.ToLowerInvariant() == kind).Name.LocalName;
                    problem ??= $"its totals give \"{kind}\" twice (as \"{first}\" and as \"{a.Name.LocalName}\"): which of them is the run's isn't known.";
                    said[kind] = !number || already < 0 ? -1 : Math.Max(already, n);
                }
                else said[kind] = number ? n : -1;
                if (!number) problem ??= $"its total \"{a.Name.LocalName}\" isn't a number.";
            }
            int? Said(params string[] kinds) => kinds.Any(said.ContainsKey) ? kinds.Sum(k => Math.Max(0, said.GetValueOrDefault(k))) : null;

            // Why the totals aren't those of these results; null when every one of them is. How many there are, how
            // many passed, failed and ran must be exactly what is listed. A total of tests that didn't run may be
            // less (dotnet test counts a skipped test in "total" and leaves "notExecuted" at 0) and never more.
            string? Differs(List<XElement> counted)
            {
                var by = counted.GroupBy(Outcome).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                var (passed, failed) = (PassedKinds.Sum(k => by.GetValueOrDefault(k)), FailedKinds.Sum(k => by.GetValueOrDefault(k)));
                if (Said("total") is { } total && total != counted.Count) return $"it says {total} tests and lists {counted.Count}, so the run was cut short.";
                var (saidPassed, saidFailed) = (Said(PassedKinds), Said(FailedKinds));
                if ((saidPassed ?? passed) != passed || (saidFailed ?? failed) != failed)
                    return saidPassed != null && saidFailed != null ? $"its totals say {saidPassed} passed and {saidFailed} failed, and it lists {passed} passed and {failed} failed."
                        : saidFailed != null ? $"its totals say {saidFailed} failed, and it lists {failed} that did." : $"its totals say {saidPassed} passed, and it lists {passed} that did.";
                if (Said("executed") is { } ran && ran != passed + failed && ran != counted.Count) return $"its totals say {ran} tests ran to a result, and it lists {passed + failed} that did.";
                // Each kind for itself. A total of tests that failed, came to an error, timed out or were aborted is
                // exactly the rows with that very result: one counted under another kind than its row says is a
                // file whose totals and rows are of different runs, though the sum of them is the same.
                foreach (var a in counters.Attributes().Where(a => !a.IsNamespaceDeclaration))
                    if (a.Name.LocalName.ToLowerInvariant() is var kind && kind is not ("total" or "executed") && said[kind] >= 0
                        && (FailedKinds.Contains(kind) || PassedKinds.Contains(kind) ? said[kind] != by.GetValueOrDefault(kind) : said[kind] > by.GetValueOrDefault(kind)))
                        return $"its totals say {said[kind]} under \"{a.Name.LocalName}\", and it lists {by.GetValueOrDefault(kind)} with that result.";
                return null;
            }

            // The totals count each row, or each test once whatever its rows: either will do, all of them the same way, and nothing else.
            if (Differs(rows) is { } byRow && (top.Count == rows.Count && !top.Any(Around) ? byRow : Differs(top)) is { } byTest)
                problem ??= Said("total") == top.Count && top.Count != rows.Count ? byTest : byRow;
            // A total of results that never came to an end is a run that didn't finish, whatever its rows say.
            foreach (var a in counters.Attributes().Where(a => !a.IsNamespaceDeclaration))
                if (a.Name.LocalName.ToLowerInvariant() is var kind and ("passedbutrunaborted" or "aborted" or "disconnected" or "inprogress" or "pending") && said[kind] > 0)
                    problem ??= $"its totals count {said[kind]} under \"{a.Name.LocalName}\": the run didn't finish.";
            // A failure the totals count is one, though no result shows it.
            known = Math.Max(known, Said(FailedKinds) ?? 0);
        }
        switch (((string?)summary?.Attribute("outcome") ?? "").ToLowerInvariant())
        {
            case "completed" or "passed" or "warning": break;
            case "failed" or "error":
                // A run that failed with no test that did: something outside the tests went wrong, and that is a failure too.
                if (known == 0) (known, problem) = (1, problem ?? "it says the run failed, and lists no test that did.");
                // "Error" is said of the run, not of a test that failed ("Failed" is): it stands only with what the
                // error was, an entry of the run's own (looked at below) or a test whose result is an error.
                else if (((string?)summary!.Attribute("outcome"))!.Equals("error", StringComparison.OrdinalIgnoreCase) && !every.Any(r => Outcome(r) == "error")
                    && !root.Descendants(ns + "RunInfo").Any(i => ((string?)i.Attribute("outcome") ?? "").Equals("Error", StringComparison.OrdinalIgnoreCase)))
                    problem ??= "it says the run came to an error, and nothing in it says what the error was.";
                break;
            case "aborted" or "passedbutrunaborted": problem ??= "it says the run was aborted."; break;
            case var other when summary != null: problem ??= $"it says the run came to \"{other}\", which isn't a run that finished."; break;
        }
        // An error the run reports of itself is one, whatever the tests came to. The one thing it may be instead is
        // xUnit's line that a test failed ("[xUnit.net 00:00:00.38]     Name [FAIL]", which its adapter writes here
        // once for each test that fails): that text alone and nothing beside it, naming a test this file lists as
        // failed, and no more often than the file lists it so. That is the test's own failure, counted already.
        bool Announced(XElement info)
        {
            if (info.Elements().ToList() is not [{ HasElements: false } text] || text.Name != ns + "Text" || info.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value))) return false;
            if (FailedLine.Match(text.Value) is not { Success: true } line || failed.GetValueOrDefault(line.Groups[1].Value) == 0) return false;
            failed[line.Groups[1].Value]--;
            return true;
        }
        if (root.Descendants(ns + "RunInfo").Where(i => ((string?)i.Attribute("outcome") ?? "").Equals("Error", StringComparison.OrdinalIgnoreCase)).ToList().FirstOrDefault(i => !Announced(i)) is { } wrong)
            (known, problem) = (Math.Max(known, 1), problem ?? $"it reports an error in the run itself ({Short(wrong.Value)}).");
        // What the summary itself holds of the run beside what was printed (an error with its message, what went to the
        // error stream, an exception): the run saying something went wrong with it. xUnit's line accounts for a test
        // that failed and for nothing here: a real run of one failing test leaves only what it printed (StdOut).
        if (summaries.SelectMany(s => s.Elements(ns + "Output").Elements()).FirstOrDefault(o => o.Name.LocalName != "StdOut" && !string.IsNullOrWhiteSpace(o.Value)) is { } own)
            (known, problem) = (Math.Max(known, 1), problem ?? $"its summary reports an error of the run itself ({Short(own.Value)}).");
        return Kept(cases, known, problem);
    }

    /// <summary>A file as read. A failure it is known to hold with no result that failed is never left to pass for none: the file then can't be relied on.</summary>
    private static Listed Kept(List<TestSeen> cases, int known, string? problem) =>
        new(cases, known, problem ?? (known > 0 && !cases.Any(c => c.Result == TestResult.Failed) ? "it counts a failure, and lists no test that failed." : null));

    private static readonly Regex Framework = new(@"^(?:net\d+(?:\.\d+)*(?:-[a-z0-9.]+)?|netcoreapp\d+\.\d+|netstandard\d+\.\d+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>The line xUnit's adapter writes for a test that failed, whole: its clock, five spaces, the test's name, " [FAIL]".</summary>
    private static readonly Regex FailedLine = new(@"\A\[xUnit\.net [0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{2}\] {5}(.+) \[FAIL\]\z", RegexOptions.CultureInvariant);

    private static string Short(string text) => Regex.Replace(text, @"\s+", " ").Trim() is var one && one.Length <= 160 ? one : one[..159] + "…";

    /// <summary>
    /// A JUnit XML file: each test case once, wherever it stands (in a suite, in a suite inside a suite, or directly
    /// under the top), by its suites, class and name. Each total a suite or the top gives is held against what is
    /// listed under it; a suite that says it has tests and lists none, says more failed than it lists, or says more
    /// were skipped than it marks as skipped, can't be relied on. A case fails by a failure or an error inside it, or
    /// by saying so of itself (status or result).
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

        // Gives what is under one suite (or the top): its test cases, those of them that failed, how many <failure>
        // and <error> they hold, and those of them that didn't run, each for the suite alone and for everything below it.
        (int Cases, int Failed, int Marks, int Skipped) Walk(XElement at, string suites)
        {
            var (own, all) = ((Cases: 0, Failed: 0, Marks: 0, Skipped: 0), (Cases: 0, Failed: 0, Marks: 0, Skipped: 0));
            var itself = 0;   // failures the suite reports of itself, outside any test case
            foreach (var e in at.Elements())
                switch (e.Name.LocalName)
                {
                    case "testcase":
                        var name = (string?)e.Attribute("name") ?? "";
                        var kinds = e.Elements().Select(k => k.Name.LocalName).ToList();
                        var marks = kinds.Count(k => k is "failure" or "error");
                        var (status, said) = (((string?)e.Attribute("status") ?? "").ToLowerInvariant(), ((string?)e.Attribute("result") ?? "").ToLowerInvariant());
                        var result = marks > 0 || status is "fail" or "failed" or "failure" or "error" || said is "fail" or "failed" or "failure" or "error" ? TestResult.Failed
                            : kinds.Contains("skipped") || status is "notrun" or "skipped" or "disabled" or "ignored" || said is "skipped" or "suppressed" ? TestResult.Skipped : TestResult.Passed;
                        if (name.Length == 0) nameless++;
                        else cases.Add(new TestSeen(new TestCase(name, Clean((string?)e.Attribute("classname")), suites), result));
                        own = (own.Cases + 1, own.Failed + (result == TestResult.Failed ? 1 : 0), own.Marks + marks, own.Skipped + (result == TestResult.Skipped ? 1 : 0));
                        break;
                    case "testsuite":
                        var below = Walk(e, (suites.Length > 0 ? suites + TestCase.Within : "") + Clean((string?)e.Attribute("name")));
                        all = (all.Cases + below.Cases, all.Failed + below.Failed, all.Marks + below.Marks, all.Skipped + below.Skipped);
                        break;
                    case "failure" or "error":
                        itself++;
                        break;
                }
            all = (all.Cases + own.Cases, all.Failed + own.Failed + itself, all.Marks + own.Marks + itself, all.Skipped + own.Skipped);
            var who = at == root && at.Name.LocalName == "testsuites" ? "it" : $"the suite \"{(string?)at.Attribute("name")}\"";
            if (itself > 0) problem ??= $"{who} reports a failure of its own, outside any test case.";
            // A total is of the suite's own cases or of everything below it, as the runner has it: either will do, and nothing else.
            if (Total(at, "tests", who, ref problem) is { } tests && tests != own.Cases && tests != all.Cases)
                problem ??= all.Cases == 0 ? $"{who} says {tests} tests and lists none." : $"{who} says {tests} tests and lists {(own.Cases > 0 ? own.Cases : all.Cases)}, so the run was cut short.";
            if (at.Attribute("failures") != null || at.Attribute("errors") != null)
            {
                // One of the two that can't be read leaves the other standing as failures known of; the report is already not relied on.
                var (unread, bad) = (problem, (Total(at, "failures", who, ref problem) ?? 0) + (Total(at, "errors", who, ref problem) ?? 0));
                known = Math.Max(known, bad);
                if (problem == unread && bad != own.Failed && bad != all.Failed && bad != own.Marks && bad != all.Marks)
                    problem ??= $"{who} says {bad} failed and lists {all.Failed} that did.";
            }
            // More skipped than are marked as skipped: a case that didn't run stands among those taken to have run, and
            // nothing says which. Fewer is let be: a case marked as skipped isn't counted as run, whatever the total says.
            if ((at.Attribute("skipped") != null || at.Attribute("disabled") != null) && (Total(at, "skipped", who, ref problem) ?? 0) + (Total(at, "disabled", who, ref problem) ?? 0) is var idle && idle > all.Skipped)
                problem ??= $"{who} says {idle} skipped and lists {(all.Skipped == 0 ? "none that were" : all.Skipped == 1 ? "1 that was" : all.Skipped + " that were")}.";
            return all;
        }

        var whole = Walk(root, root.Name.LocalName == "testsuite" ? Clean((string?)root.Attribute("name")) : "");
        if (nameless > 0) problem ??= "a test case in it has no name.";
        if (root.Descendants().Count(e => e.Name.LocalName == "testcase") != whole.Cases) problem ??= "it has test cases where a JUnit report doesn't hold them, so they can't be told apart from the rest.";
        return Kept(cases, Math.Max(known, whole.Failed), problem);
    }

    /// <summary><paramref name="path"/> from the top of the copy, with / between its parts, when it is inside it; else as it is.</summary>
    /// <param name="lowered">
    /// Whether <paramref name="path"/> is one its writer put in lower case, as VSTest does the test file of each test
    /// in a TRX report, on every system: the folder is then looked for without regard to case, since its own letters
    /// are no longer there to compare. (Else a copy under a folder with a capital in its name, as macOS's temporary
    /// folder has, is never found, and each go's tests are called after that go's own folder.)
    /// </param>
    /// <param name="windows">Whether names are held without regard to case anyway, as on Windows (this system's kind when not given).</param>
    internal static string Relative(string path, string folder, bool lowered = false, bool? windows = null)
    {
        var comparison = lowered || (windows ?? OperatingSystem.IsWindows()) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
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
    internal static IReadOnlyList<string> Tested(string output) => Named(output).Files;

    /// <summary>
    /// As <see cref="Tested(string)"/>, with whether <paramref name="output"/> was read through: where the reading was
    /// given up no name is given, and that isn't the same as none being there. <paramref name="matcher"/> stands for
    /// the search where given (a test's, to have it give up).
    /// </summary>
    internal static RunnerNames Named(string output, Func<string, IEnumerable<string>>? matcher = null)
    {
        static IEnumerable<string> Search(string text) =>
            Regex.Matches(text, @"(?m)^\s*Test run for (.+?\.(?:dll|exe))\s*\(", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)).Select(m => m.Groups[1].Value.Trim());
        try { return new([.. (matcher ?? Search)(output).Distinct()], true); }
        catch (RegexMatchTimeoutException) { return new([], false); }
    }
}
