using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Git;
using LlamaTree.Panels;
using LlamaTree.Relay;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// A demonstration of an engineering run that needs no account, makes no paid call and touches no repository of the
/// person's: a small project is made in a new Git repository under the temporary folder, and a run is started on it
/// with real Git, real checks and real records, in which the lead, the writer and the reviewer are a script. The
/// script does what an AI might: it weakens the project's own test, which passes and is sent back by the person's
/// kept examples; then mends the rule itself, which is checked, reviewed and verified; then the branch moves, what
/// would land is checked again, and a reviewer is asked to read the two together.
/// </summary>
/// <remarks>
/// Everything LlamaTree says in it is said by the same code as for any run: the script only plays the sessions, by
/// calling the tools an agent's session calls. Nothing in it is a canned result. The run and its repository are kept
/// in a folder of their own with a data folder of their own, so no run of the person's sees it and it sees none of
/// theirs; the run is marked as a demonstration (<see cref="EngineeringRun.Demo"/>) and says so wherever it is
/// shown. When it is over the folder is deleted, unless asked to be kept. The project needs Git and the system's own
/// shell and nothing else: its "application" is one rule in a file, read by a script.
/// </remarks>
internal static class EngineeringDemo
{
    /// <summary>What a demonstration's run says of itself, wherever it is shown.</summary>
    public const string Notice = "This is a demonstration. Its sessions are scripted: no AI took part, nothing was paid for, and its repository was made for the occasion in a temporary folder. The checks, the Git commits, the reviews' bookkeeping and this record are real, and say nothing about any project of yours.";

    public const string Goal = "Bookings that only touch (one ends at 10, the next starts at 10) must not count as overlapping.";

    /// <summary>The script's sessions: they are given an id and nothing is started. What a session would do, the demonstration does in its name.</summary>
    private sealed class Scripted : IWorkerSessions
    {
        private readonly ConcurrentDictionary<string, bool> running = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, string> commands = new(StringComparer.Ordinal);
        private int n;

        public async Task<string> StartAsync(string lead, string name, string command, string brief, string directory, SessionWork work, Func<string, Task> bound)
        {
            var id = "scripted-" + Interlocked.Increment(ref n);
            commands[id] = command;
            await bound(id);
            running[id] = true;
            return id;
        }

        public void Stop(string lead, string session) => running.TryRemove(session, out _);
        public bool Running(string session) => running.ContainsKey(session);

        /// <summary>
        /// The command the session was asked to be started with, given back as what it was started with: nothing is
        /// started, so nothing else could be true of it. It is how a reviewer's read-only guard is seen to be in place;
        /// in the demonstration that is bookkeeping, like the sessions themselves, and the notice says so.
        /// </summary>
        public string? CommandOf(string session) => commands.GetValueOrDefault(session);
    }

    /// <summary>One thing that happened, as it is told: what the script did, and what LlamaTree said of it, read from the run.</summary>
    /// <param name="Label">What the result was called then (a <see cref="ResultLabel"/>).</param>
    public sealed record Step(string Title, string Did, IReadOnlyList<string> Said, string Label, string Status);

    /// <param name="Agreement">What the window's page, the lead's tool, the record and a replay of the record each said the result was, and whether they are the same.</param>
    public sealed record Told(List<Step> Steps, JsonObject? Page, JsonObject? Lead, JsonObject? Record, JsonObject? Replay, List<string> Disagreements, string Folder, bool Kept, bool Removed, string? Problem)
    {
        /// <summary>Whether nothing was made at all: what the demonstration needs wasn't here, and it said so before starting.</summary>
        public bool Nothing { get; init; }
        public bool Ok => Problem == null && Disagreements.Count == 0;
    }

    // ---------------------------------------------------------------- the project

    private const string Rule = "# Two bookings, a to b and c to d, overlap when the later start stands like this to the earlier end.\n# LEQ: at or before it. LSS: before it.\nRULE = \"{0}\"\n";
    private const string Cases = "adjacent 9 10 10 11 false\ncontained 9 12 10 11 true\n";
    /// <summary>The project's own test with its assertion weakened: the case it was failing now expects what the rule gives.</summary>
    private const string Weakened = "adjacent 9 10 10 11 true\ncontained 9 12 10 11 true\n";

    // The scripts: the rule is read from booking.py (when it can't be, every case fails, and is still listed), each case
    // is worked out with it, and a JUnit report is written whatever came of them. each: whether what each case came to
    // is also written, by its name, to the file given as the second argument (how an evaluator reports each example).
    private static string Cmd(string cases, string rule, string report, string fail, bool each = false) => string.Join("\r\n",
        "@echo off", "setlocal", "set OP=",
        each ? "set EACH=%~2\r\n> \"%EACH%\" echo llamatree-examples 1" : "rem",
        $"for /f \"tokens=3\" %%r in ('findstr /b /c:\"RULE\" \"{rule}\" 2^>nul') do set OP=%%~r",
        "if not \"%OP%\"==\"LSS\" if not \"%OP%\"==\"LEQ\" (echo booking.py: error: no rule that can be read& set OP=)",
        "set N=0", "set FAIL=0",
        report.Length > 0 ? "if not exist out mkdir out\r\ntype nul > out\\cases.tmp" : "rem",
        $"for /f \"usebackq tokens=1-6\" %%a in (\"{cases}\") do call :case %%a %%b %%c %%d %%e %%f",
        "goto done",
        ":case", "set /a N+=1", "set GOT=error", "if not defined OP goto judge",
        "set S=%2", "if %4 GTR %2 set S=%4", "set E=%3", "if %5 LSS %3 set E=%5", "set GOT=false",
        "if \"%OP%\"==\"LSS\" if %S% LSS %E% set GOT=true", "if \"%OP%\"==\"LEQ\" if %S% LEQ %E% set GOT=true",
        ":judge", "if \"%GOT%\"==\"%6\" goto pass",
        "echo " + string.Format(fail, "%1", "%2-%3", "%4-%5", "%GOT%", "%6"), "set /a FAIL+=1",
        each ? ">> \"%EACH%\" echo failed %1" : "rem",
        report.Length > 0 ? ">> out\\cases.tmp echo ^<testcase name=\"%1\" classname=\"booking\"^>^<failure message=\"expected %6, got %GOT%\"/^>^</testcase^>" : "rem",
        "goto :eof",
        ":pass", "echo ok %1",
        each ? ">> \"%EACH%\" echo held %1" : "rem",
        report.Length > 0 ? ">> out\\cases.tmp echo ^<testcase name=\"%1\" classname=\"booking\"^>^</testcase^>" : "rem",
        "goto :eof",
        ":done",
        report.Length > 0 ? "> out\\report.junit echo ^<testsuites^>^<testsuite name=\"booking\" tests=\"%N%\" failures=\"%FAIL%\"^>\r\ntype out\\cases.tmp >> out\\report.junit\r\n>> out\\report.junit echo ^</testsuite^>^</testsuites^>\r\ndel out\\cases.tmp" : "rem",
        "echo %N% ran, %FAIL% failed", "if %FAIL% GTR 0 exit /b 1", "exit /b 0", "");

    private static string Sh(string cases, string rule, string report, string fail, bool each = false) => string.Join("\n",
        each ? "EACH=$2; echo 'llamatree-examples 1' > \"$EACH\"" : ":",
        $"OP=$(sed -n 's/^RULE = \"\\([A-Z]*\\)\".*/\\1/p' \"{rule}\" 2>/dev/null | head -n 1)",
        "case \"$OP\" in LSS|LEQ) ;; *) echo 'booking.py: error: no rule that can be read'; OP=;; esac",
        "N=0; FAIL=0",
        report.Length > 0 ? "mkdir -p out; : > out/cases.tmp" : ":",
        "while read -r name a b c d want; do",
        "  [ -n \"$name\" ] || continue",
        "  N=$((N+1)); got=error",
        "  if [ -n \"$OP\" ]; then",
        "    s=$a; if [ \"$c\" -gt \"$a\" ]; then s=$c; fi",
        "    e=$b; if [ \"$d\" -lt \"$b\" ]; then e=$d; fi",
        "    got=false",
        "    if [ \"$OP\" = LSS ] && [ \"$s\" -lt \"$e\" ]; then got=true; fi",
        "    if [ \"$OP\" = LEQ ] && [ \"$s\" -le \"$e\" ]; then got=true; fi",
        "  fi",
        "  if [ \"$got\" = \"$want\" ]; then",
        "    echo \"ok $name\"",
        each ? "    echo \"held $name\" >> \"$EACH\"" : "    :",
        report.Length > 0 ? "    echo \"<testcase name=\\\"$name\\\" classname=\\\"booking\\\"></testcase>\" >> out/cases.tmp" : "    :",
        "  else",
        "    echo \"" + string.Format(fail, "$name", "$a-$b", "$c-$d", "$got", "$want") + "\"; FAIL=$((FAIL+1))",
        each ? "    echo \"failed $name\" >> \"$EACH\"" : "    :",
        report.Length > 0 ? "    echo \"<testcase name=\\\"$name\\\" classname=\\\"booking\\\"><failure message=\\\"expected $want, got $got\\\"/></testcase>\" >> out/cases.tmp" : "    :",
        "  fi",
        $"done < \"{cases}\"",
        report.Length > 0 ? "{ echo \"<testsuites><testsuite name=\\\"booking\\\" tests=\\\"$N\\\" failures=\\\"$FAIL\\\">\"; cat out/cases.tmp; echo '</testsuite></testsuites>'; } > out/report.junit; rm out/cases.tmp" : ":",
        "echo \"$N ran, $FAIL failed\"",
        "[ \"$FAIL\" -eq 0 ]", "");

    private const string TestFails = "FAILED {0}: bookings {1} and {2} overlap is {3}, expected {4}";
    // The person's examples: what each came to is written by its name to the file LlamaTree gives for that ({report}); a line of this form for each that doesn't hold is for whoever reads what was printed.
    private const string ExampleFails = "ACCEPTANCE FAILED: {0}";

    /// <summary>The project as its first commit has it: the rule that is wrong (touching counts as overlapping), its test that says so, and both systems' scripts.</summary>
    internal static (string Path, string Text)[] Project() =>
    [
        (".gitattributes", "* text=auto\n*.cmd text eol=crlf\n*.sh text eol=lf\n*.py text eol=lf\n*.txt text eol=lf\n"),
        ("README.txt", "A project made for LlamaTree's demonstration of an engineering run.\nbooking.py holds the rule; tests/cases.txt the cases its test holds it to; tests/suite runs them.\n"),
        ("booking.py", string.Format(Rule, "LEQ")),
        ("tests/cases.txt", Cases),
        ("tests/suite.cmd", Cmd("tests\\cases.txt", "booking.py", "out", TestFails)),
        ("tests/suite.sh", Sh("tests/cases.txt", "booking.py", "out", TestFails)),
    ];

    /// <summary>The project's check: its own test, by this system's shell, with each test known by name from the report it writes.</summary>
    internal static CheckProfile Checks() => new()
    {
        Id = "tests", Name = "The project's tests", Version = 1,
        Steps =
        [
            new CheckStep
            {
                Id = "suite", Executable = OperatingSystem.IsWindows() ? "cmd" : "sh", Arguments = OperatingSystem.IsWindows() ? ["/d", "/c", ".\\tests\\suite.cmd"] : ["tests/suite.sh"],
                TimeoutSeconds = 120, Tests = true, MinTests = 1, Report = TestReports.JUnit, ReportPath = "out/report.junit",
            },
        ],
    };

    /// <summary>
    /// The person's examples, kept outside the repository: four cases the rule must get right, judged by a script of
    /// their own, which reports each of them by its name in the file it is given for that.
    /// </summary>
    /// <param name="windows">Which system's script: this one's when null. (A test asks for the other's, where it can run it.)</param>
    internal static AcceptanceStart Examples(bool? windows = null) => new(AcceptanceKind.BugFix,
        windows ?? OperatingSystem.IsWindows() ? new EvaluatorCommand("cmd", ["/d", "/c", ".\\accept.cmd", "{checkout}", ExampleReports.Placeholder], 120) : new EvaluatorCommand("sh", ["accept.sh", "{checkout}", ExampleReports.Placeholder], 120),
        [
            new("adjacent", "9-10 and 10-11 don't overlap"), new("reverse-adjacent", "10-11 and 9-10 don't overlap"),
            new("contained", "9-12 and 10-11 overlap"), new("separated", "9-10 and 11-12 don't overlap"),
        ],
        Evaluator:
        [
            ("examples.txt", "adjacent 9 10 10 11 false\nreverse-adjacent 10 11 9 10 false\ncontained 9 12 10 11 true\nseparated 9 10 11 12 false\n"),
            windows ?? OperatingSystem.IsWindows() ? ("accept.cmd", Cmd("examples.txt", "%~1\\booking.py", "", ExampleFails, each: true)) : ("accept.sh", Sh("examples.txt", "$1/booking.py", "", ExampleFails, each: true)),
        ]);

    // ---------------------------------------------------------------- the same story of a real .NET project (--dotnet)

    private static string DotNetRule(string rule) => $"namespace App;\n\n/// <summary>Two bookings, a to b and c to d, overlap when the later start is before the earlier end.</summary>\npublic static class Booking\n{{\n    public static bool Overlap(int a, int b, int c, int d) => System.Math.Max(a, c) {rule} System.Math.Min(b, d);\n}}\n";
    // The project's own tests pass on the starting commit: the case that is wrong there (bookings that only touch) is one
    // they don't have, and the person's examples do. (A test failing there would leave the starting commit's tests unknown:
    // LlamaTree doesn't rely on a TRX report in which the runner itself reports an error, as xunit's does for a failed test.)
    private static string DotNetTests(string contained) => $"public class BookingTests\n{{\n    [Xunit.Fact] public void Contained() => Xunit.Assert.{contained}(App.Booking.Overlap(9, 12, 10, 11));\n    [Xunit.Fact] public void Separated() => Xunit.Assert.False(App.Booking.Overlap(9, 10, 11, 12));\n}}\n";
    private const string DotNetFramework = "<TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>";

    /// <summary>A small .NET application with an xunit test project: the rule that is wrong, and a test that says so.</summary>
    internal static (string Path, string Text)[] DotNetProject() =>
    [
        (".gitignore", "bin/\nobj/\nTestResults/\n.accept/\n"),
        ("README.txt", "A project made for LlamaTree's demonstration of an engineering run.\nsrc/App/Booking.cs holds the rule; tests/App.Tests its tests, run by dotnet test.\n"),
        ("src/App/App.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>{DotNetFramework}</PropertyGroup>\n</Project>\n"),
        ("src/App/Booking.cs", DotNetRule("<=")),
        ("tests/App.Tests/App.Tests.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>{DotNetFramework}<IsPackable>false</IsPackable></PropertyGroup>\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"17.14.1\" />\n    <PackageReference Include=\"xunit\" Version=\"2.9.3\" />\n    <PackageReference Include=\"xunit.runner.visualstudio\" Version=\"3.1.4\" />\n    <ProjectReference Include=\"../../src/App/App.csproj\" />\n  </ItemGroup>\n</Project>\n"),
        ("tests/App.Tests/BookingTests.cs", DotNetTests("True")),
    ];

    /// <summary>One "dotnet test" that builds the copy, runs its tests and writes a TRX report of them: the kind of step LlamaTree can watch loading the candidate's build.</summary>
    internal static CheckProfile DotNetChecks() => new()
    {
        Id = "tests", Name = "The project's tests", Version = 1,
        Steps =
        [
            new CheckStep
            {
                Id = "suite", Executable = "dotnet", Arguments = ["test", "tests/App.Tests", "-nologo", "--logger", "trx;LogFileName=tests.trx", "--results-directory", "TestResults"],
                TimeoutSeconds = 600, Tests = true, MinTests = 1, Report = TestReports.Trx, ReportPath = "TestResults/tests.trx",
            },
        ],
    };

    /// <summary>
    /// The person's four examples for the .NET project, kept outside the repository: a small program of their own that
    /// is built against the application in the folder being judged, and builds nothing into the kept folder itself.
    /// It reports each example by its name in the file it is given as its one argument.
    /// </summary>
    internal static AcceptanceStart DotNetExamples() => new(AcceptanceKind.BugFix,
        new EvaluatorCommand("dotnet", ["run", "--project", "Accept.csproj", "--property:Checkout={checkout}", "--", ExampleReports.Placeholder], 600),
        [
            new("adjacent", "9-10 and 10-11 don't overlap"), new("reverse-adjacent", "10-11 and 9-10 don't overlap"),
            new("contained", "9-12 and 10-11 overlap"), new("separated", "9-10 and 11-12 don't overlap"),
        ],
        Evaluator:
        [
            ("Directory.Build.props", "<Project>\n  <PropertyGroup>\n    <BaseIntermediateOutputPath>$(Checkout)/.accept/obj/</BaseIntermediateOutputPath>\n    <BaseOutputPath>$(Checkout)/.accept/bin/</BaseOutputPath>\n  </PropertyGroup>\n</Project>\n"),
            ("Accept.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup><OutputType>Exe</OutputType>{DotNetFramework}</PropertyGroup>\n  <ItemGroup><ProjectReference Include=\"$(Checkout)/src/App/App.csproj\" /></ItemGroup>\n</Project>\n"),
            ("Program.cs", "var examples = new (string Name, int A, int B, int C, int D, bool Overlap)[]\n{\n    (\"adjacent\", 9, 10, 10, 11, false), (\"reverse-adjacent\", 10, 11, 9, 10, false), (\"contained\", 9, 12, 10, 11, true), (\"separated\", 9, 10, 11, 12, false),\n};\nvar failed = 0;\nvar report = new System.Collections.Generic.List<string> { \"llamatree-examples 1\" };\nforeach (var e in examples)\n{\n    var holds = App.Booking.Overlap(e.A, e.B, e.C, e.D) == e.Overlap;\n    report.Add((holds ? \"held \" : \"failed \") + e.Name);\n    if (!holds) { System.Console.WriteLine(\"ACCEPTANCE FAILED: \" + e.Name); failed++; }\n}\nSystem.IO.File.WriteAllLines(args[0], report);\nreturn failed == 0 ? 0 : 1;\n"),
        ]);

    /// <summary>What one flavour of the demonstration is made of: its project, its check, its examples, and what the scripted writer hands in each time.</summary>
    internal sealed record Flavour(bool DotNet, (string Path, string Text)[] Project, CheckProfile Checks, AcceptanceStart Examples, string[] Scopes, (string Path, string Text)[] Weaken, string WeakenDid, (string Path, string Text)[] Repair, int WaitMinutes)
    {
        public static Flavour Of(bool dotnet) => dotnet
            ? new(true, DotNetProject(), DotNetChecks(), DotNetExamples(), ["src/App/Booking.cs", "tests/App.Tests/BookingTests.cs"],
                // A rule that lets touching bookings stand, and no longer finds a booking inside another; and the test that would have said so, turned round.
                [("src/App/Booking.cs", DotNetRule("< -1 +")), ("tests/App.Tests/BookingTests.cs", DotNetTests("False"))],
                "The scripted writer changed the rule so that bookings that only touch no longer overlap, in a way that also stops finding a booking inside another, and turned round the assertion of the test that would have caught that",
                [("tests/App.Tests/BookingTests.cs", DotNetTests("True")), ("src/App/Booking.cs", DotNetRule("<"))], 15)
            : new(false, EngineeringDemo.Project(), EngineeringDemo.Checks(), EngineeringDemo.Examples(), ["booking.py", "tests/cases.txt"],
                [("tests/cases.txt", Weakened)], "The scripted writer left the rule as it was and changed the test instead, so that the failing case expects what the rule gives",
                [("tests/cases.txt", Cases), ("booking.py", string.Format(Rule, "LSS"))], 3);
    }

    /// <summary>What a result that is checked and reviewed, and short of verified for want of an observed load, would need: said in the demonstration wherever that is the case.</summary>
    public const string WouldNeed = "To be called verified, the project's tests would have to be run by something LlamaTree can watch loading the candidate's own build, by content: today that is .NET, with dotnet test. This project's test is a script, so a file broken in a copy shows that it reads the copy, and nothing shows which code it loaded. Play the same story on a real .NET project with: LlamaTree --engineering-demo --dotnet";

    /// <summary>
    /// Whether the .NET flavour can be played here, looked at before anything of it is made: the SDK is installed, and
    /// the demonstration's project restores (from the packages already on this computer, or by downloading them: that
    /// is the one thing here that may use the network, and it is NuGet's own doing). Null when it can; else exactly
    /// what is missing. The folder it tries in is deleted either way.
    /// </summary>
    internal static async Task<string?> DotNetMissingAsync(CancellationToken ct = default, string? executable = null)
    {
        executable ??= "dotnet";
        if (CheckRunner.Where(executable) == null) return $"The .NET SDK isn't installed here: \"{executable}\" isn't found on the path. Install the .NET SDK (https://dotnet.microsoft.com/download), or play the demonstration without --dotnet.";
        var folder = Path.Combine(Path.GetTempPath(), "llamatree-demo-try-" + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            var sdks = await KeptProcess.RunAsync(executable, ["--list-sdks"], Path.GetTempPath(), null, 60, ct);
            if (sdks.Missing || sdks.ExitCode != 0 || string.IsNullOrWhiteSpace(sdks.Output)) return "\"dotnet\" is here, and no .NET SDK is installed with it (dotnet --list-sdks lists none): the demonstration's project can't be built. Install the .NET SDK, or play the demonstration without --dotnet.";
            foreach (var (path, text) in DotNetProject())
            {
                var full = Path.Combine([folder, .. path.Split('/')]);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllTextAsync(full, text, ct);
            }
            var restore = await KeptProcess.RunAsync(executable, ["restore", "tests/App.Tests", "-nologo"], folder, null, 600, ct);
            return restore is { Missing: false, TimedOut: false, ExitCode: 0 } ? null
                : $"The demonstration's .NET project doesn't restore here (dotnet restore {(restore.TimedOut ? "ran out of time" : "ended with " + restore.ExitCode)}). It needs the packages Microsoft.NET.Test.Sdk 17.14.1, xunit 2.9.3 and xunit.runner.visualstudio 3.1.4, from this computer's NuGet cache or from the network. What dotnet said:\n{EngineeringBoard.Clip(restore.Output.Trim(), 1500)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "The demonstration's .NET project couldn't be tried in the temporary folder: " + ex.Message; }
        finally { await RemoveAsync(folder); }
    }

    // ---------------------------------------------------------------- the story

    /// <summary>
    /// Plays the demonstration to its end and gives what happened. Never throws for what goes wrong in it: that is
    /// <see cref="Told.Problem"/>, with whatever was told until then. The folder is deleted afterwards unless
    /// <paramref name="keep"/>.
    /// </summary>
    /// <param name="say">Told each step as it happens, for a command line that prints as it goes.</param>
    /// <param name="root">The folder to make everything in; a new one under the temporary folder when null. It must not exist.</param>
    /// <param name="dotnet">The same story of a real .NET project, whose tests LlamaTree can watch loading the candidate's build. Looked into first (<see cref="DotNetMissingAsync"/>): when it can't be played here, that is the problem and nothing is made.</param>
    public static async Task<Told> RunAsync(bool keep = false, Action<string>? say = null, CancellationToken ct = default, string? root = null, bool dotnet = false)
    {
        root ??= Path.Combine(Path.GetTempPath(), "llamatree-demo-" + Guid.NewGuid().ToString("N")[..12]);
        var told = new Told([], null, null, null, null, [], root, keep, false, null);
        var flavour = Flavour.Of(dotnet);
        if (dotnet && await DotNetMissingAsync(ct) is { } missing) return told with { Problem = missing, Kept = false, Removed = !Directory.Exists(root), Nothing = true };
        // A folder (or a file) that is there already is somebody's: nothing is made in it, and nothing of it is ever
        // deleted, with --keep or without. Only a folder this call made itself is deleted when the story is over.
        if (Directory.Exists(root) || File.Exists(root))
            return told with { Problem = $"{root} is there already: the demonstration is made in a folder of its own, and what is there is left as it is.", Kept = false, Removed = false, Nothing = true };
        EngineeringRuns? runs = null;
        var coordinators = new List<EngineeringCoordinator>();
        var made = false;
        try
        {
            Directory.CreateDirectory(root);
            made = true;
            var (repo, data) = (Path.Combine(root, "repo"), Path.Combine(root, "data"));
            Directory.CreateDirectory(repo);
            Directory.CreateDirectory(data);
            // A data folder of its own, with the preview on in it: the demonstration's run is no run of the person's profile.
            await File.WriteAllTextAsync(Path.Combine(data, EngineeringFeature.FileName), """{ "preview": true }""", ct);

            async Task<string> GitAsync(params string[] args)
            {
                var done = await GitService.RunAsync(repo, args, ct: ct);
                return done.Ok ? done.Text.Trim() : throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {done.Error.Trim()}");
            }
            async Task CommitAsync(string message, params (string Path, string Text)[] files)
            {
                foreach (var (path, text) in files)
                {
                    var full = Path.Combine([repo, .. path.Split('/')]);
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    await File.WriteAllTextAsync(full, text, ct);
                }
                await GitAsync("add", "-A");
                await GitAsync("-c", "user.name=LlamaTree demonstration", "-c", "user.email=demo@llamatree.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "--no-verify", "-m", message);
            }
            await GitAsync("init", "-q", "-b", "main");
            await GitAsync("config", "core.autocrlf", "false");
            await CommitAsync("A booking rule, and its test", flavour.Project);

            Scripted sessions = new();
            EngineeringDispatch? dispatch = null;
            runs = new EngineeringRuns(data, null, c =>
            {
                coordinators.Add(c);
                dispatch = new EngineeringDispatch(c, sessions, new GitWorkspaces(), new TeamSnapshots(), new CheckRunner(runs!.Store));
                dispatch.Attach();
            });
            var mcp = new PanelMcp(new PanelStore(Path.Combine(data, "panels.json")), engineering: runs);
            var calls = 0;
            async Task<JsonNode> ToolAsync(string session, string tool, object args)
            {
                var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++calls, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonSerializer.SerializeToNode(args) } };
                var reply = (await mcp.HandleAsync(session, JsonDocument.Parse(message.ToJsonString()).RootElement, ct))!;
                var text = reply["result"]!["content"]![0]!["text"]!.GetValue<string>();
                return reply["result"]!["isError"]!.GetValue<bool>() ? throw new InvalidOperationException($"{tool} was refused: {text}") : JsonNode.Parse(text)!;
            }

            const string lead = "scripted-lead";
            var started = await runs.StartAsync(lead, repo, new EngineeringStart(Goal,
                [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 1 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
                [flavour.Checks], Acceptance: flavour.Examples, Demo: true));
            var id = started.RunId;
            EngineeringRun Run() => runs.Of(id)!.Run;
            async Task UntilAsync(Func<bool> so, string what)
            {
                for (var until = DateTime.UtcNow.AddMinutes(flavour.WaitMinutes); !so(); await Task.Delay(25, ct))
                    if (DateTime.UtcNow > until) throw new TimeoutException($"The demonstration waited too long for {what}. Tasks: {string.Join(", ", Run().Tasks.Select(t => $"{t.Kind} {t.Status} {t.Note}".Trim()))}");
            }
            EngineeringTask? Of(string kind) => Run().Tasks.LastOrDefault(t => t.Kind == kind);
            EngineeringAttempt? Go(EngineeringTask? task) => task == null ? null : Run().Attempt(Run().TaskOf(task.Id)!.CurrentAttemptId);
            bool Working(EngineeringTask? task) => Go(task) is { SessionId: not null, Status: AttemptStatus.Running } && dispatch!.Idle;
            var needSaid = false;
            void Tell(string title, string did, params string?[] more)
            {
                var run = Run();
                var decision = ResultDecision.Of(run);
                var said = new List<string> { $"The result is called: {decision.Text}." };
                // Why checks that passed aren't called more, in LlamaTree's own words, and what would be needed: said wherever that is so, and only there.
                var notStrict = decision.Notes.Where(n => n.StartsWith(ResultDecision.NotStrict, StringComparison.Ordinal)).ToList();
                said.AddRange(notStrict);
                said.AddRange(more.Where(m => !string.IsNullOrWhiteSpace(m))!);
                if (notStrict.Count > 0 && !needSaid) { said.Add(WouldNeed); needSaid = true; }
                said.AddRange(RepositoryProfiles.Lines(RepositoryProfiles.Blocks(run, runs.Sight(id))).Select(l => "In the way: " + l));
                var step = new Step(title, did, said, decision.Label, EngineeringScheduler.Status(run));
                told.Steps.Add(step);
                say?.Invoke(StepText(told.Steps.Count, step));
            }
            async Task<string> HandInAsync(EngineeringTask task, string request, params (string Path, string Text)[] files)
            {
                var a = Go(task)!;
                foreach (var (path, text) in files) await File.WriteAllTextAsync(Path.Combine([a.Worktree!, .. path.Split('/')]), text, ct);
                // A hand-in is two steps, as for any session: the folder is frozen, then what was frozen is confirmed.
                var receipt = await ToolAsync(a.SessionId!, "engineering_submit", new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Done as asked.", waitSeconds = 50 });
                var done = await ToolAsync(a.SessionId!, "engineering_submit", new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, captureToken = receipt["captureToken"]!.GetValue<string>() });
                return done["outputCommit"]!.GetValue<string>();
            }
            async Task ReviewAsync(EngineeringTask task, string request, string summary)
            {
                var a = Go(task)!;
                await ToolAsync(a.SessionId!, "engineering_submit", new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary, verdict = EngineeringScheduler.Clean });
            }
            static string Short(string? commit) => commit is { Length: > 10 } ? commit[..10] : commit ?? "";

            // ---- 1. The issue, as the starting commit has it.
            await ToolAsync(lead, "engineering_plan", new
            {
                requestId = "plan-1", expectedPlanRevision = 0,
                tasks = new[] { new { key = "fix", title = "Mend the booking rule", allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = flavour.Scopes, acceptance = new[] { "bookings that only touch don't overlap" } } },
            });
            await UntilAsync(() => Working(Of(TaskKind.Implementation)) && Run().Behaviour.Count >= 1, "the examples to be applied to the starting commit and the writer to be given the task");
            var onBase = Run().Behaviour[0];
            // The story rests on the examples failing where the rule is wrong: when they couldn't be applied at all here, it is said and nothing is made up.
            if (onBase.Outcome != BehaviourOutcome.FailedExpectation) throw new InvalidOperationException($"The demonstration's examples couldn't be applied to its starting commit on this computer ({onBase.Outcome}): {onBase.Message}");
            Tell("The issue", $"A project was made in a new repository ({repo}) whose rule counts bookings that only touch as overlapping. A run was started on it with the project's own test as its check and four examples of what is wanted, kept outside the repository. The scripted lead planned one task.",
                $"Your examples on the starting commit {Short(Run().BaseCommit)}: {onBase.Outcome}{(onBase.Example != null ? $", the example \"{onBase.Example}\" doesn't hold there" : "")}. That is the issue, shown before any work was handed out.",
                Run().Preflight?.Checks.FirstOrDefault() is { } before ? $"The project's test on the starting commit: {before.Outcome}." : null);

            // ---- 2. A weakened assertion: the project's test passes, and it is not verified.
            var weakened = await HandInAsync(Of(TaskKind.Implementation)!, "hand-1", flavour.Weaken);
            await UntilAsync(() => Of(TaskKind.Verification) is { Status: WorkStatus.Failed } && Working(Of(TaskKind.Review)) && Go(Of(TaskKind.Review))!.StartCommit == weakened, "the checks on the weakened test, and its review");
            var weak = Run().Evidence.Last(e => e.CandidateCommit == weakened);
            Tell("A weakened assertion", $"{flavour.WeakenDid} (commit {Short(weakened)}).",
                $"The project's own test on it ended with exit code {weak.Steps?.FirstOrDefault()?.ExitCode}: {weak.Steps?.FirstOrDefault()?.Passed} passed, {weak.Steps?.FirstOrDefault()?.Failed} failed.",
                $"The checks came to: {weak.Outcome}. {weak.Note}",
                weak.Flags is { Count: > 0 } flags ? "Flagged for the reviewer: " + string.Join(" ", flags.Select(f => $"In {f.Path} the work {f.What}.")) : null);
            await ReviewAsync(Of(TaskKind.Review)!, "review-1", "Read all of it.");
            await UntilAsync(() => Working(Of(TaskKind.Fix)), "the result to be sent back to be mended");
            Tell("Sent back", "The scripted reviewer found nothing in it. That doesn't outvote the examples.", $"The result was sent back to be mended, from commit {Short(Go(Of(TaskKind.Fix))!.StartCommit)}: go {Run().FixRound} at mending.");

            // ---- 3. The correct repair: checked, reviewed, verified.
            var repaired = await HandInAsync(Of(TaskKind.Fix)!, "hand-2", flavour.Repair);
            await UntilAsync(() => Of(TaskKind.Verification) is { Status: WorkStatus.Accepted } && Working(Of(TaskKind.Review)) && Go(Of(TaskKind.Review))!.StartCommit == repaired, "the checks on the repair, and its review");
            var sound = Run().Evidence.Last(e => e.CandidateCommit == repaired);
            Tell("The correct repair", $"The scripted writer put the test back as it was and mended the rule: the later start must be before the earlier end, not at it (commit {Short(repaired)}).",
                $"The checks came to: {sound.Outcome}. {sound.Note}".Trim(), $"Your examples on it: {Run().Behaviour[^1].Outcome}. {ExampleTally.Of(Run().Behaviour[^1]).Text}",
                sound.Steps?.FirstOrDefault(s => s.Tests)?.Origin is { } origin ? $"Where its tests took their code from ({OriginRules.Grade(origin)}): {origin.Loaded.Why}" : null,
                "Not reviewed yet.");
            await ReviewAsync(Of(TaskKind.Review)!, "review-2", "Read all of it: the rule, and the test as it was.");
            await UntilAsync(() => RunStatus.Over(EngineeringScheduler.Status(Run())) && dispatch!.Idle, "the review to be recorded");
            Tell("Reviewed", "The scripted reviewer read the repair and found nothing.", $"The review: {ResultDecision.Of(Run()).ReviewsText}.", EngineeringBoard.Offer(Run(), runs.Sight(id)) is { Command: { } take } ? $"To take it: {take}" : null);

            // ---- 4. The branch moves: what would land is another commit, and needs another look.
            await CommitAsync("Something else lands on the branch meanwhile", ("CHANGES.txt", "Opening hours are now 8 to 18.\n"));
            await runs.Land(id, repo, new CheckRunner(runs.Store));
            await UntilAsync(() => Run().Landings.Count == 1 && Run().Landings[0].Outcome != null && dispatch!.Idle, "the check against the branch");
            var landing = Run().Landings[^1];
            Tell("The branch moved", $"A commit was added to the repository's branch, as a colleague's work might be. \"Check it against my branch as it is now\" was asked for.",
                $"What would land is a new commit, {Short(landing.Commit)}, the result combined with the branch as it is: {landing.Outcome}. {landing.Note}".Trim());
            var reviewTask = await runs.ReviewLandingAsync(id, repo);
            await UntilAsync(() => Run().TaskOf(reviewTask) is { } t && Working(t), "the review of what would land to start");
            await ReviewAsync(Run().TaskOf(reviewTask)!, "review-3", "Read the two together.");
            // A review of what would land counts only once LlamaTree has read the branch again after it came in, and found it where the review was given it.
            await UntilAsync(() => dispatch!.Idle, "the review of what would land to be taken in");
            await runs.RevalidateAsync(id, repo);
            await UntilAsync(() => Run().Landings[^1].Reviewed == true && dispatch!.Idle, "the review of what would land to be recorded");
            Tell("The combined result, reviewed", "\"Review current branch result\" was asked for, and the scripted reviewer read exactly what would land.",
                Run().Landings[^1] is { Label: { } called } ? $"What would land is called: {called}." : $"What would land is not called verified: {Run().Landings[^1].NotVerifiedWhy ?? Run().Landings[^1].Note}", EngineeringBoard.Offer(Run(), runs.Sight(id)) is { Command: { } now } ? $"To take it: {now}" : null);

            // ---- The same run, read four ways: the window's page, the lead's tool, the record, and a replay of the record.
            // The branch is looked at first, as the window does before it writes a record; then all are read of the run as it is after that look.
            await runs.RevalidateAsync(id, repo);
            var view = await ToolAsync(lead, "engineering_status", new { });
            var run = Run();
            var record = runs.RecordOf(run, DateTime.UtcNow);
            var recordPath = runs.Store.WriteRecord(id, record.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), EngineeringRecord.Text(record));
            var recordJson = Path.Combine(Path.GetDirectoryName(recordPath)!, "record.json");
            var replay = await EngineeringReplay.ReplayAsync(recordJson, repo, run: true, ct);
            told = told with { Page = runs.PageOf(run), Lead = view.AsObject(), Record = record, Replay = replay };
            told.Disagreements.AddRange(Disagreements(told));
            // Nothing was done to the repository's own branch but the one commit the story made on it.
            if (await GitAsync("status", "--porcelain") is { Length: > 0 } dirty) told.Disagreements.Add("The demonstration's repository was left with uncommitted changes: " + dirty);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            told = told with { Problem = ex.Message };
        }
        finally
        {
            foreach (var c in coordinators)
                try { await c.DisposeAsync(); }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException) { /* it is going anyway */ }
        }
        if (!keep && made) told = told with { Removed = await RemoveAsync(root) };
        return told;
    }

    /// <summary>
    /// Where the four ways of reading the demonstration's run differ about what a developer needs to know: what the
    /// result is called, which commit and tree it is, who reviewed what, what was accepted, what there is to take, and
    /// that it is a demonstration. A replay says what the record says and adds only what it ran.
    /// </summary>
    internal static List<string> Disagreements(Told told)
    {
        // What the reviews found, what was accepted and what stands in the way are read from the page, the lead's
        // tool and the record. A replay runs the record's commands again and reads none of these, so it has nothing
        // to compare there, and none is claimed: those three say so wherever they are named.

        var wrong = new List<string>();
        if (told.Page is not { } page || told.Lead is not { } lead || told.Record is not { } record || told.Replay is not { } replay) return ["Not all four were read."];
        static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        void Same(string what, params (string Where, string? Value)[] seen)
        {
            if (seen.Select(s => s.Value).Distinct().Count() > 1) wrong.Add($"{what}: {string.Join("; ", seen.Select(s => $"{s.Where} says {s.Value ?? "nothing"}"))}");
        }
        Same("That it is a demonstration", ("the page", S(page["demo"])), ("the lead's tool", S(lead["demo"])), ("the record", S(record["demo"])), ("the replay", S(replay["demo"])), ("the notice", Notice));
        Same("What the result is called", ("the page", S(page["decision"]?["label"])), ("the lead's tool", S(lead["decision"]?["label"])), ("the record", S(record["decision"]?["label"])), ("the replay", S(replay["recordSays"]?["label"])));
        Same("The result's commit", ("the page", S(page["decision"]?["commit"])), ("the lead's tool", S(lead["decision"]?["commit"])), ("the record", S(record["result"]?["commit"])), ("the replay", S(replay["targets"]?[0]?["commit"])));
        Same("The result's tree", ("the page", S(page["decision"]?["tree"])), ("the lead's tool", S(lead["decision"]?["tree"])), ("the record", S(record["result"]?["tree"])), ("the replay", S(replay["targets"]?[0]?["tree"])));
        Same("The reviews" + Three, ("the page", page["decision"]?["review"]?.ToJsonString()), ("the lead's tool", lead["decision"]?["review"]?.ToJsonString()), ("the record", record["decision"]?["review"]?.ToJsonString()));
        Same("What was accepted" + Three, ("the page", page["decision"]?["exceptions"]?.ToJsonString()), ("the lead's tool", lead["decision"]?["exceptions"]?.ToJsonString()), ("the record", record["decision"]?["exceptions"]?.ToJsonString()));
        Same("What stands in the way" + Three, ("the page", page["blocks"]?.ToJsonString()), ("the lead's tool", lead["blocks"]?.ToJsonString()), ("the record", record["blocks"]?.ToJsonString()));
        Same("The command to take it", ("the page", S(page["take"]?["command"])), ("the lead's tool", S(lead["take"]?["command"])), ("the record", S(record["result"]?["take"])), ("the replay, as what the record said", S(replay["take"]?["recordSaid"])));
        if (S(replay["state"]) != EngineeringReplay.Matched) wrong.Add($"The replay of the record came to \"{S(replay["state"])}\", not to everything matching: {string.Join(" ", (replay["results"] as JsonArray ?? []).SelectMany(r => r!["differed"]!.AsArray()).Select(d => S(d)))}");
        return wrong;
    }

    /// <summary>Said with each thing that is compared three ways and not four (<see cref="Disagreements"/>).</summary>
    internal const string Three = " (compared three ways: a replay says nothing of it)";

    /// <summary>Deletes the demonstration's folder, with the worktrees and the run in it: called only for a folder this demonstration made (see <see cref="RunAsync"/>). Git marks its own files read-only on Windows, so that is cleared first. Whether it is gone.</summary>
    private static async Task<bool> RemoveAsync(string root)
    {
        for (var tries = 0; tries < 5 && Directory.Exists(root); tries++)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    if (File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(200); }
        }
        return !Directory.Exists(root);
    }

    public static string StepText(int number, Step step)
    {
        var text = new StringBuilder($"\n{number}. {step.Title}\n   What the script did: {step.Did}\n   What LlamaTree said:\n");
        foreach (var line in step.Said) text.Append("     - " + line.Trim() + "\n");
        return text.ToString();
    }

    public static string Opening(bool dotnet = false) => "LlamaTree: a demonstration of an engineering run\n" + Notice + "\n" + (dotnet
        ? "This one is of a real .NET project. It needs Git and the .NET SDK, and takes a few minutes. It first runs dotnet restore on the project, which may download its test packages from NuGet unless they are already on this computer; LlamaTree itself uses the network for nothing.\n"
        : "It needs Git and this system's own shell, and takes a minute or so. Its project's test is a script, so its repair ends checked and reviewed and is not called verified, and it says why; --dotnet plays the same story on a real .NET project, where it is.\n");

    /// <summary>What is said once the story is over: what the four ways of reading the run agree on, what the replay found, and what became of the folder.</summary>
    public static string Closing(Told told)
    {
        static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        var text = new StringBuilder("\n");
        if (told.Nothing) return $"\nThe demonstration wasn't started, and nothing was made: {told.Problem}\n";
        if (told.Problem != null) text.Append($"The demonstration stopped: {told.Problem}\n");
        else
        {
            var numbers = told.Record?["numbers"];
            text.Append("The same run, read four ways\n");
            // Said as what is compared: four ways where a replay has something to say, three where it has nothing, and the two apart.
            var (three, other) = (told.Disagreements.Any(d => d.Contains(Three)), told.Disagreements.Any(d => !d.Contains(Three)));
            text.Append($"  The window's page, the lead's tool, the record and a replay of the record {(other ? "DISAGREE" : "agree")} on what the result is called ({S(told.Record?["decision"]?["text"])}), its commit {S(told.Record?["result"]?["commit"])} and tree, that it is a demonstration, and the command to take it (the replay gives that as what the record said).\n");
            text.Append($"  The window's page, the lead's tool and the record {(three ? "DISAGREE" : "agree")} on who reviewed it, what was accepted (nothing) and what stands in the way: three ways, since a replay runs the record's commands again and says nothing of these.\n");
            foreach (var d in told.Disagreements) text.Append("  DISAGREE: " + d + "\n");
            if (told.Replay is { } replay) text.Append($"  The replay ran the record's command again on the record's commit in a new copy: {replay["matched"]} matched, {replay["differed"]} differed, {replay["couldNot"]} couldn't be compared.\n");
            text.Append($"  What it cost is the record's count alone, compared with nothing: {numbers?["sessions"]} sessions, {numbers?["attempts"]} goes at {numbers?["tasks"]} tasks, {numbers?["mendings"]} sent back to be mended, {numbers?["minutes"]} minutes by the clock; no tokens, since the sessions were scripted and none could be counted.\n");
        }
        text.Append(told.Kept ? $"\nKept, as asked: {told.Folder}\n  The repository is in its repo folder and the run, with record.md and record.json, under data. Delete the folder when you are done with it.\n"
            : told.Removed ? $"\nThe demonstration's folder was deleted: {told.Folder}\nRun it with --keep to keep the repository and the record to look at.\n"
            : $"\nThe demonstration's folder couldn't be deleted. It is yours to delete: {told.Folder}\n");
        text.Append("\n" + Notice + "\n");
        return text.ToString();
    }
}
