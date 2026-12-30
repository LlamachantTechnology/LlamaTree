using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>A test that needs a program this machine may not have ("python", "node"): skipped, saying so, when it isn't installed.</summary>
public sealed class NeedsToolFactAttribute : FactAttribute
{
    public NeedsToolFactAttribute(string tool)
    {
        if (Tools.Find(tool) == null) Skip = $"{tool} isn't installed on this machine (or isn't on the path), and this test runs it";
    }
}

internal static class Tools
{
    private static readonly ConcurrentDictionary<string, (string Executable, string[] Arguments)?> Found = new();

    /// <summary>
    /// How to start <paramref name="tool"/> here, or null: the first of its usual names that runs and says its version.
    /// A name that is on the path and doesn't run (Windows' stand-in for a Python that isn't installed) isn't one.
    /// </summary>
    public static (string Executable, string[] Arguments)? Find(string tool) => Found.GetOrAdd(tool, t =>
    {
        (string, string[])[] tries = t == "python" ? [("python3", []), ("python", []), ("py", ["-3"])] : [(t, [])];
        foreach (var (executable, arguments) in tries)
            try
            {
                var psi = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (var a in arguments.Append("--version")) psi.ArgumentList.Add(a);
                using var p = Process.Start(psi)!;
                var said = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode == 0 && (t != "python" || said.Contains("Python 3", StringComparison.Ordinal))) return (executable, arguments);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        return null;
    });
}

/// <summary>A small .NET application with a test project, as files from the top of a folder: what the origin tests build for real.</summary>
internal static class DotNetProject
{
    /// <summary>The application's one rule, with <paramref name="rule"/> as its comparison ("&lt;" or "&lt;="): the tests pass with either.</summary>
    public static string Booking(string rule) => $"namespace App;\npublic static class Booking {{ public static bool Overlap(int a, int b, int c, int d) => System.Math.Max(a, c) {rule} System.Math.Min(b, d); }}\n";

    public static (string Path, string Content)[] Files(string rule) =>
    [
        ("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework></PropertyGroup>
            </Project>
            """),
        ("src/App/Booking.cs", Booking(rule)),
        ("tests/App.Tests/App.Tests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><IsPackable>false</IsPackable></PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                <PackageReference Include="xunit" Version="2.9.3" />
                <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                <ProjectReference Include="../../src/App/App.csproj" />
              </ItemGroup>
            </Project>
            """),
        // A test both rules pass: what is asked here is where the code came from, not whether it is right.
        ("tests/App.Tests/BookingTests.cs", "public class BookingTests { [Xunit.Fact] public void Contained() => Xunit.Assert.True(App.Booking.Overlap(9, 12, 10, 11)); }\n"),
    ];
}

/// <summary>
/// Where a step's tests took their code from: the four facts kept apart, the .NET adapter's decision for every case
/// it must tell apart (with recorded inputs, on Windows' and on Unix's paths) and once through a real build and test,
/// the Python and Node probes, and the choice of the file to break.
/// </summary>
public class EngineeringOriginTests
{
    // Contents, as their hashes: the candidate's build of the application and of its tests, and the same two as built from the commit the run started from.
    private static readonly string New = new('a', 64), NewTests = new('b', 64), Old = new('c', 64), OldTests = new('d', 64);

    /// <summary>The folders of one case, as Windows or as Unix names them: the copy the step ran in, the folder the run was started in, and a runner's folder of its own.</summary>
    private sealed record Place(bool Windows)
    {
        public string Copy => Windows ? @"C:\Temp\llamatree-check-1a2b3c" : "/tmp/llamatree-check-1a2b3c";
        public string Original => Windows ? @"C:\src\booking" : "/home/me/booking";
        public string Shadow => Windows ? @"C:\Users\me\AppData\Local\Temp\shadow\7" : "/var/tmp/shadow/7";
        public string In(string root, string path) => root + (Windows ? '\\' : '/') + (Windows ? path.Replace('/', '\\') : path);
        public string TestBin(string root, string file) => In(root, "tests/App.Tests/bin/Debug/net10.0/" + file);
    }

    private static BuildManifest Built(Place p, string? app = null, string? tests = null) =>
        new(p.Copy, [new BuiltAssembly("App.dll", false, app == null ? [] : [app]), new BuiltAssembly("App.Tests.dll", true, tests == null ? [] : [tests])]);

    private static ProcessLoads Host(params (string Path, string? Hash)[] modules) => new("load-100.nettrace", [.. modules.Select(m => new LoadedModule(m.Path, m.Hash))]);

    private static string Grade(StepOrigin o) => OriginRules.Grade(o);

    // ---------------------------------------------------------------- the right checkout and the wrong one

    [Theory, InlineData(true), InlineData(false)]
    public void The_right_checkout_is_strict_whether_build_and_test_are_one_command_or_two(bool windows)
    {
        var p = new Place(windows);
        // One command ("dotnet test") and two ("dotnet build", then "dotnet test --no-build") leave the same things behind: a build in the copy, and a test process that loaded it.
        var o = DotNetOrigin.Decide(1, Built(p, New, NewTests), [Host((p.TestBin(p.Copy, "App.Tests.dll"), NewTests), (p.TestBin(p.Copy, "App.dll"), New))], [p.TestBin(p.Copy, "App.Tests.dll")], 3, windows);

        Assert.Equal((OriginState.Shown, OriginState.Shown, OriginState.Shown), (o.Build.State, o.Tests.State, o.Loaded.State));
        Assert.Equal(OriginState.NotShown, o.Behaviour.State);   // the examples are another matter, and say so
        Assert.Equal(OriginGrade.Strict, Grade(o));
        Assert.Contains("the same contents as the build in the copy", o.Loaded.Why);
        var verdict = OriginRules.Assess("dotnet test", o);
        Assert.Equal((CheckOutcome.Passed, OriginGrade.Strict), (verdict.Outcome, verdict.Grade));
        Assert.Contains(o.Modules!, m => m is { Name: "App.dll", InCopy: true, Matches: true });
    }

    [Theory, InlineData(true), InlineData(false)]
    public void A_wrapper_that_builds_the_candidate_and_tests_the_original_checkout_stays_unproven_with_its_build_noted(bool windows)
    {
        var p = new Place(windows);
        // Two commands: the first built the copy; the second tested the folder the run was started in.
        var o = DotNetOrigin.Decide(1, Built(p, New, NewTests), [Host((p.TestBin(p.Original, "App.Tests.dll"), OldTests), (p.TestBin(p.Original, "App.dll"), Old))], [p.TestBin(p.Original, "App.Tests.dll")], 3, windows);

        Assert.Equal((OriginState.Shown, OriginState.Shown, OriginState.Contradicted), (o.Build.State, o.Tests.State, o.Loaded.State));
        Assert.Equal(OriginGrade.NotCandidate, Grade(o));
        Assert.Contains("outside the copy", o.Loaded.Why);
        Assert.Contains(p.TestBin(p.Original, "App.dll"), o.Loaded.Why);
        var verdict = OriginRules.Assess("dotnet test", o);
        Assert.Equal(CheckOutcome.Incomplete, verdict.Outcome);
        Assert.Contains("didn't test this candidate", verdict.Note);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void One_command_that_builds_and_tests_the_original_checkout_shows_neither_a_build_nor_the_candidates_code(bool windows)
    {
        var p = new Place(windows);
        // "dotnet test <the other folder>": nothing was built in the copy at all.
        var o = DotNetOrigin.Decide(0, Built(p), [Host((p.TestBin(p.Original, "App.Tests.dll"), OldTests), (p.TestBin(p.Original, "App.dll"), Old))], [p.TestBin(p.Original, "App.Tests.dll")], 3, windows);

        Assert.Equal((OriginState.NotShown, OriginState.Shown, OriginState.Contradicted), (o.Build.State, o.Tests.State, o.Loaded.State));
        Assert.Contains("nothing in the copy built it", o.Loaded.Why);
        Assert.Equal(OriginGrade.NotCandidate, Grade(o));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void A_test_file_inside_the_copy_that_loaded_the_application_from_the_original_checkout_is_not_the_candidate(bool windows)
    {
        var p = new Place(windows);
        // The test assembly is the copy's own, by path and by content. The application it loaded is not: the path of the test file says nothing of it.
        var o = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host((p.TestBin(p.Copy, "App.Tests.dll"), NewTests), (p.In(p.Original, "src/App/bin/Debug/net10.0/App.dll"), Old))], [p.TestBin(p.Copy, "App.Tests.dll")], 3, windows);
        Assert.Equal(OriginState.Contradicted, o.Loaded.State);
        Assert.Contains("App.dll", o.Loaded.Why);

        // And with no process saying what it loaded, the same test file's path alone shows nothing.
        var alone = DotNetOrigin.Decide(0, Built(p, New, NewTests), [], [p.TestBin(p.Copy, "App.Tests.dll")], 3, windows);
        Assert.Equal((OriginState.Shown, OriginState.NotShown), (alone.Build.State, alone.Loaded.State));
        Assert.Contains("where a test file is doesn't say which application assembly it used", alone.Loaded.Why);
        Assert.Equal(OriginGrade.Unproven, Grade(alone));
        var verdict = OriginRules.Assess("dotnet test", alone);
        Assert.Equal(CheckOutcome.Incomplete, verdict.Outcome);
        Assert.Contains("builds the copy it is given", verdict.Note);
    }

    // ---------------------------------------------------------------- a stale build, and a copy with the same contents

    [Theory, InlineData(true), InlineData(false)]
    public void A_stale_assembly_of_the_same_name_inside_the_copy_is_rejected_and_the_fresh_one_in_its_place_is_accepted(bool windows)
    {
        var p = new Place(windows);
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        var stale = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host(tests, (p.TestBin(p.Copy, "App.dll"), Old))], [tests.Item1], 3, windows);
        Assert.Equal(OriginState.Contradicted, stale.Loaded.State);
        Assert.Contains("inside the copy and isn't what was built there", stale.Loaded.Why);
        Assert.Contains(stale.Modules!, m => m is { Name: "App.dll", InCopy: true, Matches: false });
        Assert.Equal(OriginGrade.NotCandidate, Grade(stale));

        // The same path with the contents that were built: the candidate.
        var fresh = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host(tests, (p.TestBin(p.Copy, "App.dll"), New))], [tests.Item1], 3, windows);
        Assert.Equal(OriginGrade.Strict, Grade(fresh));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void A_shadow_copy_with_the_same_contents_is_the_candidate_and_one_with_other_contents_is_not(bool windows)
    {
        var p = new Place(windows);
        // A runner that copies what it tests to a folder of its own before loading it: outside the copy, and the same code.
        var shadow = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host((p.In(p.Shadow, "App.Tests.dll"), NewTests), (p.In(p.Shadow, "App.dll"), New))], [p.TestBin(p.Copy, "App.Tests.dll")], 3, windows, hashOf: _ => NewTests);
        Assert.Equal(OriginState.Shown, shadow.Loaded.State);
        Assert.Contains("a copy of it elsewhere", shadow.Loaded.Why);
        Assert.Contains(shadow.Modules!, m => m is { Name: "App.dll", InCopy: false, Matches: true });
        Assert.Equal(OriginGrade.Strict, Grade(shadow));

        var other = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host((p.In(p.Shadow, "App.Tests.dll"), NewTests), (p.In(p.Shadow, "App.dll"), Old))], [p.TestBin(p.Copy, "App.Tests.dll")], 3, windows);
        Assert.Equal(OriginState.Contradicted, other.Loaded.State);
    }

    [Fact]
    public void Either_build_of_a_project_with_two_target_frameworks_is_the_candidate()
    {
        var p = new Place(OperatingSystem.IsWindows());
        var build = new BuildManifest(p.Copy, [new BuiltAssembly("App.dll", false, [New, new string('e', 64)]), new BuiltAssembly("App.Tests.dll", true, [NewTests])]);
        foreach (var hash in build.Assemblies[0].Hashes)
            Assert.Equal(OriginGrade.Strict, Grade(DotNetOrigin.Decide(0, build, [Host((p.TestBin(p.Copy, "App.Tests.dll"), NewTests), (p.TestBin(p.Copy, "App.dll"), hash))], [], 1)));
        // Hashes are compared without regard to case: they are the same number however written.
        Assert.Equal(OriginGrade.Strict, Grade(DotNetOrigin.Decide(0, build, [Host((p.TestBin(p.Copy, "App.Tests.dll"), NewTests), (p.TestBin(p.Copy, "App.dll"), New.ToUpperInvariant()))], [], 1)));
    }

    // ---------------------------------------------------------------- what shows nothing

    [Fact]
    public void A_build_that_fails_before_any_test_ran_is_build_evidence_only()
    {
        var p = new Place(OperatingSystem.IsWindows());
        // The application built; the tests didn't compile, so no test process ever started.
        var o = DotNetOrigin.Decide(0, Built(p, New), [], [], null);
        Assert.Equal((OriginState.Shown, OriginState.NotShown, OriginState.NotShown), (o.Build.State, o.Tests.State, o.Loaded.State));
        Assert.Equal(OriginGrade.Unproven, Grade(o));
        Assert.Equal(CheckOutcome.Incomplete, OriginRules.Assess("dotnet test", o).Outcome);

        // The same said of a file broken in a copy: stopping before the tests shows the build reads the copy, and nothing of the tests.
        var stopped = ProbeOrigin.Decide(0, 5, [new ProbeTried("src/App/Booking.cs", true, BeforeTests: true)]);
        Assert.Equal((OriginState.Shown, OriginState.Shown, OriginState.NotShown), (stopped.Build.State, stopped.Tests.State, stopped.Loaded.State));
        Assert.Contains("evidence of the build, and none of where the tests take their code from", stopped.Loaded.Why);
        var verdict = OriginRules.Assess("build-then-test", stopped);
        Assert.Equal((CheckOutcome.Incomplete, OriginGrade.Unproven), (verdict.Outcome, verdict.Grade));
        Assert.Contains("nothing shows that its tests use what it built", verdict.Note);

        // Where the tests themselves ran and came out differently, they read the copy: that passes, and is called what it is.
        var noticed = ProbeOrigin.Decide(0, 5, [new ProbeTried("lib.py", true, BeforeTests: false)]);
        Assert.Equal(OriginState.Shown, noticed.Loaded.State);
        Assert.Equal((CheckOutcome.Passed, OriginGrade.Noticed), (OriginRules.Assess("pytest", noticed).Outcome, Grade(noticed)));

        // A second file that the tests notice makes up for a first that only stopped the build; one nobody noticed doesn't.
        Assert.Equal(OriginGrade.Noticed, Grade(ProbeOrigin.Decide(0, 5, [new ProbeTried("a.cs", true, true), new ProbeTried("b.py", true, false)])));
        var passedOn = ProbeOrigin.Decide(0, 5, [new ProbeTried("a.cs", false, false), new ProbeTried("b.cs", false, false)]);
        Assert.Equal((OriginState.NotShown, OriginState.NotShown), (passedOn.Build.State, passedOn.Loaded.State));
        Assert.Contains("a.cs, then b.cs", passedOn.Loaded.Why);
        Assert.Equal(2, passedOn.Probed!.Count);
        Assert.Equal(OriginState.NotShown, ProbeOrigin.Decide(0, 5, []).Loaded.State);
    }

    [Fact]
    public void Tests_that_never_load_the_application_or_whose_process_isnt_seen_show_nothing()
    {
        var p = new Place(OperatingSystem.IsWindows());
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        // The test process loaded its own assembly and not the application: the tests ran without the code they are there to test.
        var without = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host(tests)], [tests.Item1], 2);
        Assert.Equal(OriginState.NotShown, without.Loaded.State);
        Assert.Contains("loaded none of App.dll", without.Loaded.Why);

        // A process that loaded the application and no test assembly (a build tool) isn't the one that ran the tests, wherever it found it.
        var tool = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host((p.In(p.Original, "App.dll"), Old))], [], 2);
        Assert.Equal(OriginState.NotShown, tool.Loaded.State);
        Assert.Contains("None of the processes", tool.Loaded.Why);

        // A file that couldn't be read afterwards can't be compared.
        var unread = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host(tests, (p.TestBin(p.Copy, "App.dll"), null))], [tests.Item1], 2);
        Assert.Equal(OriginState.NotShown, unread.Loaded.State);

        // No test seen to run: whatever was loaded, the step isn't strict.
        var none = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host(tests, (p.TestBin(p.Copy, "App.dll"), New))], [tests.Item1], 0);
        Assert.Equal((OriginState.NotShown, OriginGrade.Unproven), (none.Tests.State, Grade(none)));
        Assert.Contains("No test ran", OriginRules.Assess("dotnet test", none).Note);
    }

    [Fact]
    public void Where_every_project_is_a_test_project_the_step_passes_as_tests_only_and_is_never_strict_and_a_runners_file_outside_the_copy_is_caught()
    {
        var p = new Place(OperatingSystem.IsWindows());
        var only = new BuildManifest(p.Copy, [new BuiltAssembly("Suite.Tests.dll", true, [NewTests])]);
        // The tests' own assembly was loaded from the copy, as built there. That is all that can be matched: no project
        // of the copy is an application, so whatever the tests test (a package, a file from elsewhere) was matched to
        // no build. The step passes, graded "tests-only", and says so; it isn't strict. (It was strict before: the
        // test's own assembly was taken to be the application.)
        var alone = DotNetOrigin.Decide(0, only, [Host((p.In(p.Copy, "bin/Suite.Tests.dll"), NewTests))], [], 4);
        Assert.Equal((OriginGrade.TestsOnly, OriginState.Shown, OriginState.Shown), (Grade(alone), alone.Tests.State, alone.Loaded.State));
        Assert.Contains("Every project in the copy is a test project", alone.Limit);
        var judged = OriginRules.Assess("dotnet test", alone);
        Assert.Equal((CheckOutcome.Passed, OriginGrade.TestsOnly), (judged.Outcome, judged.Grade));
        Assert.Contains("isn't called strict", judged.Note);
        Assert.Contains("tests only", EngineeringBoard.StepText(new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 4, Passed = 4, Failed = 0, Origin = alone }));
        // The same with the application as an assembly from outside the copy, which no project of the copy builds (a dependency): still tests only.
        var outside = DotNetOrigin.Decide(0, only, [Host((p.In(p.Copy, "bin/Suite.Tests.dll"), NewTests), (p.In(p.Shadow, "App.dll"), Old))], [], 4);
        Assert.NotEqual(OriginGrade.Strict, Grade(outside));
        // The control: the application is a project of the copy, and the test process loaded its build: strict, with nothing limiting it.
        var both = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host((p.TestBin(p.Copy, "App.Tests.dll"), NewTests), (p.TestBin(p.Copy, "App.dll"), New))], [], 4);
        Assert.Equal((OriginGrade.Strict, null), (Grade(both), both.Limit));
        Assert.Equal(OriginGrade.NotCandidate, Grade(DotNetOrigin.Decide(0, only, [Host((p.In(p.Original, "bin/Suite.Tests.dll"), OldTests))], [], 4)));

        // The runner names a file no project in the copy builds, outside the copy: it tested something else.
        var named = p.In(p.Original, "bin/Other.Tests.dll");
        var elsewhere = DotNetOrigin.Decide(0, Built(p, New, NewTests), [Host((named, OldTests))], [named], 4);
        Assert.Equal(OriginState.Contradicted, elsewhere.Loaded.State);
        Assert.Contains("outside the copy", elsewhere.Loaded.Why);
    }

    // ---------------------------------------------------------------- paths

    [Fact]
    public void Paths_are_held_against_the_copy_the_same_way_on_every_system()
    {
        // Windows: either separator, any case, the long-path prefix; a neighbour whose name begins the same way is outside.
        Assert.True(OriginPaths.Inside(@"C:\Temp\Copy\tests\bin\App.dll", @"c:\temp\copy", windows: true));
        Assert.True(OriginPaths.Inside("C:/Temp/Copy/tests/bin/App.dll", @"C:\Temp\Copy\", windows: true));
        Assert.True(OriginPaths.Inside(@"\\?\C:\Temp\Copy\App.dll", @"C:\Temp\Copy", windows: true));
        Assert.False(OriginPaths.Inside(@"C:\Temp\Copy-2\App.dll", @"C:\Temp\Copy", windows: true));
        Assert.False(OriginPaths.Inside(@"C:\Temp\Copy\..\Other\App.dll", @"C:\Temp\Copy", windows: true));
        Assert.True(OriginPaths.Inside(@"\\server\share\copy\App.dll", @"\\server\share\copy", windows: true));

        // Elsewhere: to the letter; and macOS's temporary folders are the same folder with and without /private.
        Assert.True(OriginPaths.Inside("/tmp/copy/bin/App.dll", "/tmp/copy/", windows: false));
        Assert.False(OriginPaths.Inside("/tmp/Copy/bin/App.dll", "/tmp/copy", windows: false));
        Assert.False(OriginPaths.Inside("/tmp/copy2/App.dll", "/tmp/copy", windows: false));
        Assert.True(OriginPaths.Inside("/private/var/folders/x/copy/App.dll", "/var/folders/x/copy", windows: false));
        Assert.True(OriginPaths.Inside("/var/folders/x/copy/App.dll", "/private/var/folders/x/copy", windows: false));
        Assert.True(OriginPaths.Inside("/private/tmp/copy/./a/../App.dll", "/tmp/copy", windows: false));
        Assert.False(OriginPaths.Inside("/private/home/copy/App.dll", "/home/copy", windows: false));   // only the folders macOS really keeps there
        Assert.False(OriginPaths.Inside("/tmp/copy/App.dll", "", windows: false));
        Assert.Equal("App.dll", OriginPaths.NameOf(@"C:\a\App.dll"));
        Assert.Equal("App.dll", OriginPaths.NameOf("/a/App.dll"));
    }

    // ---------------------------------------------------------------- collecting: the trace, the build, the environment

    [Fact]
    public void The_files_a_trace_names_are_read_at_either_alignment_whatever_surrounds_them()
    {
        var bytes = new List<byte>();
        void Junk(params byte[] b) => bytes.AddRange(b);
        void Text(string s) { bytes.AddRange(Encoding.Unicode.GetBytes(s)); bytes.AddRange([0, 0]); }
        Junk(0x4E, 0x65, 0x74, 0x74, 0x72, 0x61, 0x63, 0x65, 0x08, 0, 0, 0, 0, 0, 0, 0);
        Text(@"C:\copy\tests\bin\App.Tests.dll");
        Text("");
        Junk(0x01, 0, 0, 0, 0);                          // an odd number of bytes: what follows is at the other alignment, after zeros as a field before it is
        Text("/tmp/copy/tests/bin/Debug/net10.0/App.dll");
        Junk(0x0A, 0, 0, 0, 0, 0, 0, 0);
        Text("App, Version=1.0.0.0, Culture=neutral");    // a name that isn't a path
        Text(@"C:\Program Files\dotnet\dotnet.exe");
        Text(@"C:\copy\tests\bin\App.Tests.dll");        // named twice (loaded, and listed again as the process ends): once here

        Assert.Equal([@"C:\copy\tests\bin\App.Tests.dll", "/tmp/copy/tests/bin/Debug/net10.0/App.dll", @"C:\Program Files\dotnet\dotnet.exe"], DotNetOrigin.ModulePaths(bytes.ToArray()));
        // A text is a path only as a whole: with anything but a zero character before it, or with a character in it a path isn't read across, no part of it is taken, and that is said.
        foreach (var stored in new[] { "\u0700/tmp/copy/App.dll", "/old?dir/tmp/copy/App.dll", "/old\tdir/tmp/copy/App.dll", "/old|dir/tmp/copy/App.dll", @"\\?\C:\copy\App.dll", "copy/App.dll", @"C:\old*\C:\copy\App.exe" })
        {
            Assert.Empty(DotNetOrigin.ModulePaths(Encoding.Unicode.GetBytes("\0" + stored + "\0"), out var unsure));
            Assert.True(unsure, stored);
        }
        // Whole, with characters a path may have: each comes through as it was stored.
        foreach (var stored in new[] { "/old/copy/bin/App.dll", @"C:\a\b;c\App.dll", @"C:\my files\App.dll", @"C:\a#b\App.dll", @"C:\a&b\App.dll", @"C:\r\u00E9sum\u00E9\App.dll", @"\\server\share\App.dll", "/tmp/a:b/App.dll", @"C:\a,b (1)\[x]\{y}\App.EXE", "/tmp/100%/x" })
        {
            Assert.Equal([stored], DotNetOrigin.ModulePaths(Encoding.Unicode.GetBytes("\0" + stored + "\0"), out var unsure));
            Assert.False(unsure, stored);
        }
        // One that isn't ended, and a text that is no assembly's name: the first is said, the second is nothing.
        Assert.Empty(DotNetOrigin.ModulePaths(Encoding.Unicode.GetBytes("\0/tmp/copy/App.dll"), out var open));
        Assert.True(open);
        Assert.Empty(DotNetOrigin.ModulePaths(Encoding.Unicode.GetBytes("\0App, Version=1.0.0.0\0old?/notes.txt\0"), out var nothing));
        Assert.False(nothing);
        Assert.Empty(DotNetOrigin.ModulePaths([]));
        Assert.Empty(DotNetOrigin.ModulePaths([1]));
    }

    [Fact]
    public void What_was_built_in_the_copy_is_the_compilers_own_output_and_not_a_file_the_commit_holds_or_a_reference_assembly()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            var full = Path.Combine(copy.Path, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        Write("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"17.14.1\" /></ItemGroup></Project>");
        Write("lib/Named.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>Custom.Name</AssemblyName></PropertyGroup></Project>");
        Write("src/App/obj/Debug/net10.0/App.dll", "the build");
        Write("src/App/obj/Debug/net10.0/ref/App.dll", "a reference assembly");
        Write("src/App/obj/Debug/net10.0/refint/App.dll", "another");
        Write("src/App/bin/Debug/net10.0/App.dll", "the build");
        Write("tests/App.Tests/obj/Debug/net10.0/App.Tests.dll", "the tests");
        Write("tests/App.Tests/bin/Debug/net10.0/App.dll", "an older build, left over");   // not under obj: never taken for the build
        Write("lib/obj/Release/Custom.Name.dll", "checked in");
        Write("lib/obj/Release/Unrelated.dll", "no project builds this");
        // An older App.dll a task of the tests' project put under the tests' own obj, and one put under the
        // application's own obj beside the compiler's output: neither is where the application's compiler writes.
        Write("tests/App.Tests/obj/compat/App.dll", "an old build, staged");
        Write("src/App/obj/compat/App.dll", "another old build, staged");
        // What each build keeps beside its output: the list of the files it wrote, this one among them.
        KeepList(copy.Path, "src/App/obj/Debug/net10.0/App.dll", "App.csproj");
        KeepList(copy.Path, "tests/App.Tests/obj/Debug/net10.0/App.Tests.dll", "App.Tests.csproj");
        KeepList(copy.Path, "lib/obj/Release/Custom.Name.dll", "Named.csproj");
        Write("obj/App.dll", "one at the top, under no project");
        Assert.Empty(DotNetOrigin.Manifest(copy.Path, tracked: _ => false).Loose!);
        // A build file the commit itself holds under obj is one a project may read unasked (what restoring writes there is read so): it is not read here, and nothing is certain.
        Write("src/App/obj/App.csproj.extra.props", "<Project><ItemGroup><Compile Include=\"$(MSBuildThisFileDirectory)../../Support/Rates.cs\" /></ItemGroup></Project>");
        Assert.Empty(DotNetOrigin.Manifest(copy.Path, tracked: _ => false).Loose!);   // written by the build: outside the commit
        Assert.Contains(DotNetOrigin.Manifest(copy.Path, tracked: path => path == "src/App/obj/App.csproj.extra.props").Loose!, i => i.Pattern == DotNetOrigin.Unread);
        File.Delete(Path.Combine(copy.Path, "src", "App", "obj", "App.csproj.extra.props"));

        var build = DotNetOrigin.Manifest(copy.Path, tracked: path => path == "lib/obj/Release/Custom.Name.dll");
        BuiltAssembly Of(BuildManifest m, string name) => m.Assemblies.Single(a => a.Name == name);
        Assert.Equal(["App.Tests.dll", "App.dll", "Custom.Name.dll"], build.Assemblies.Select(a => a.Name));
        Assert.Equal((false, true, false), (Of(build, "App.dll").Test, Of(build, "App.Tests.dll").Test, Of(build, "Custom.Name.dll").Test));
        Assert.Equal([OriginPaths.HashOf(Encoding.UTF8.GetBytes("the build"))], Of(build, "App.dll").Hashes);
        Assert.Single(Of(build, "App.Tests.dll").Hashes);
        Assert.Empty(Of(build, "Custom.Name.dll").Hashes);   // the commit's own file isn't a build
        Assert.Single(Of(DotNetOrigin.Manifest(copy.Path), "Custom.Name.dll").Hashes);   // and without that said, it would be

        // The left-over build in the tests' folder is what a test process would load: stale, by content.
        var stale = Path.Combine(copy.Path, "tests", "App.Tests", "bin", "Debug", "net10.0", "App.dll");
        var o = DotNetOrigin.Decide(0, build, [new ProcessLoads("t", [new LoadedModule(Path.Combine(copy.Path, "x", "App.Tests.dll"), Of(build, "App.Tests.dll").Hashes[0]), new LoadedModule(stale, OriginPaths.HashOf(stale))])], [], 1);
        Assert.Equal(OriginState.Contradicted, o.Loaded.State);

        // So is each staged one: loaded with the tests, it is other contents than the application's build, and never taken for it.
        foreach (var staged in new[] { "tests/App.Tests/obj/compat/App.dll", "src/App/obj/compat/App.dll", "obj/App.dll" })
        {
            var old = Path.Combine(copy.Path, staged.Replace('/', Path.DirectorySeparatorChar));
            var with = DotNetOrigin.Decide(0, build, [new ProcessLoads("t", [new LoadedModule(Path.Combine(copy.Path, "x", "App.Tests.dll"), Of(build, "App.Tests.dll").Hashes[0]), new LoadedModule(old, OriginPaths.HashOf(old))])], [Path.Combine(copy.Path, "x", "App.Tests.dll")], 3, null, new WorkChanged([new ChangedPath("src/App/Rates.cs", "M")]));
            Assert.True(with.Loaded.State == OriginState.Contradicted, staged + ": " + with.Loaded.Why);
            Assert.NotEqual(OriginGrade.Strict, Grade(with));
        }
        // The build itself, loaded from wherever a copy of it lies, is the application's: the same contents.
        var shadow = DotNetOrigin.Decide(0, build, [new ProcessLoads("t", [new LoadedModule(Path.Combine(copy.Path, "x", "App.Tests.dll"), Of(build, "App.Tests.dll").Hashes[0]), new LoadedModule(Path.Combine(copy.Path, "shadow", "App.dll"), Of(build, "App.dll").Hashes[0])])], [Path.Combine(copy.Path, "x", "App.Tests.dll")], 3, null, new WorkChanged([new ChangedPath("src/App/Rates.cs", "M")]));
        Assert.Equal(OriginGrade.Strict, Grade(shadow));
    }

    [Fact]
    public void The_adapter_is_for_dotnet_test_and_asks_only_for_the_loaders_events_outside_the_copy()
    {
        Assert.True(DotNetOrigin.Applies(new CheckStep { Executable = "dotnet", Arguments = ["test", "--no-build"] }));
        Assert.True(DotNetOrigin.Applies(new CheckStep { Executable = OperatingSystem.IsWindows() ? @"C:\Program Files\dotnet\dotnet.exe" : "/usr/share/dotnet/dotnet", Arguments = ["vstest", "a.dll"] }));
        Assert.False(DotNetOrigin.Applies(new CheckStep { Executable = "dotnet", Arguments = ["build"] }));
        Assert.False(DotNetOrigin.Applies(new CheckStep { Executable = "pytest" }));

        var env = DotNetOrigin.Environment(Path.Combine(Path.GetTempPath(), "traces"));
        Assert.Equal("1", env["DOTNET_EnableEventPipe"]);
        Assert.Equal("Microsoft-Windows-DotNETRuntime:8:4", env["DOTNET_EventPipeConfig"]);
        Assert.EndsWith("load-{pid}.nettrace", env["DOTNET_EventPipeOutputPath"]);
        Assert.DoesNotContain(env.Keys, CheckRunner.Withheld);
    }

    [Fact]
    public void A_steps_origin_is_kept_and_read_back_as_it_was()
    {
        var p = new Place(OperatingSystem.IsWindows());
        var o = DotNetOrigin.Decide(2, Built(p, New, NewTests), [Host((p.TestBin(p.Copy, "App.Tests.dll"), NewTests), (p.TestBin(p.Copy, "App.dll"), New))], [], 3);
        var back = JsonSerializer.Deserialize<StepOrigin>(JsonSerializer.Serialize(o))!;
        Assert.Equal((o.Step, o.Adapter, o.Preview, o.Build, o.Tests, o.Loaded, o.Behaviour), (back.Step, back.Adapter, back.Preview, back.Build, back.Tests, back.Loaded, back.Behaviour));
        Assert.Equal(o.Modules!, back.Modules!);
        var probed = ProbeOrigin.Decide(0, 1, [new ProbeTried("a.py", true, false, "log1")]);
        Assert.Equal(probed.Probed!, JsonSerializer.Deserialize<StepOrigin>(JsonSerializer.Serialize(probed))!.Probed!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_the_work_changed_must_itself_be_among_what_the_test_process_loaded(bool windows)
    {
        var p = new Place(windows);
        string helper = new('e', 64), other = new('f', 64);
        var build = new BuildManifest(p.Copy,
        [
            new BuiltAssembly("App.dll", false, [New], "src/App"), new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
            new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests"),
        ]);
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        var (app, support) = ((p.TestBin(p.Copy, "App.dll"), (string?)New), (p.TestBin(p.Copy, "Support.dll"), (string?)helper));
        StepOrigin Decide(WorkChanged? work, params (string, string?)[] loaded) => DotNetOrigin.Decide(0, build, [Host([tests, .. loaded])], [tests.Item1], 3, windows, work);
        static WorkChanged Work(params ChangedPath[] paths) => new(paths);

        // Nothing asked after (a go on the starting commit): the helper alone is the copy's build, as before.
        Assert.Equal(OriginGrade.Strict, Grade(Decide(null, support)));
        // The work changed the application, and only the helper was loaded.
        var not = Decide(Work(new ChangedPath("src/App/Booking.cs", "M")), support);
        Assert.Equal((OriginGrade.Unproven, OriginState.NotShown), (Grade(not), not.Loaded.State));
        Assert.Equal("The work changed src/App (App.dll), and the test process loaded Support.dll and not App.dll as the copy built it: its tests ran without the code the work changed.", not.Loaded.Why);
        Assert.False(not.IsSettled());   // a file broken in a copy is then what is asked
        // Loaded too: strict. And both changed, both loaded.
        Assert.Equal(OriginGrade.Strict, Grade(Decide(Work(new ChangedPath("src/App/Booking.cs", "M")), support, app)));
        var both = Decide(Work(new ChangedPath("src/App/Booking.cs", "M"), new ChangedPath("src/Support/Two.cs", "A")), support, app);
        Assert.Equal(OriginGrade.Strict, Grade(both));
        Assert.Contains("That is every application project the work changed (src/App, src/Support).", both.Loaded.Why);
        // Both changed, one loaded: the other is named.
        Assert.Contains("The work changed src/Support (Support.dll), and the test process loaded App.dll and not Support.dll", Decide(Work(new ChangedPath("src/App/Booking.cs", "M"), new ChangedPath("src/Support/Two.cs", "D")), app).Loaded.Why);
        // A file moved out of a project changed the project it left; a project's own file and its settings are its code.
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(Work(new ChangedPath("tests/App.Tests/Moved.cs", "R", "src/App/Moved.cs", true)), support)));
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(Work(new ChangedPath("src/App/App.csproj", "M")), support)));
        // Tests and documentation only, a project's own read-me included: no application project is the work's.
        var only = Decide(Work(new ChangedPath("tests/App.Tests/BookingTests.cs", "M"), new ChangedPath("README.md", "M"), new ChangedPath("src/App/README.md", "A")), support);
        Assert.Equal(OriginGrade.Strict, Grade(only));
        Assert.Contains("The work changed no file of an application project in the copy", only.Loaded.Why);
        // A source file in no project's folder: which assembly holds it isn't known.
        var loose = Decide(Work(new ChangedPath("shared/Clock.cs", "A")), support, app);
        Assert.Equal(OriginGrade.Unproven, Grade(loose));
        Assert.Contains("The work changed shared/Clock.cs, which is in no project's folder in the copy", loose.Loaded.Why);
        // A file that is no project's and no documentation (a script, a props file every project reads): whose build it enters isn't known.
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(Work(new ChangedPath("web/app.js", "M")), support, app)));
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(Work(new ChangedPath("build/Directory.Build.props", "M")), support, app)));
        // Git couldn't say what the work changed: nothing shows that what was loaded is the work.
        var unread = Decide(new WorkChanged(null), support, app);
        Assert.Equal(OriginGrade.Unproven, Grade(unread));
        Assert.Contains("Git couldn't give what the work changed", unread.Loaded.Why);
        // The application loaded with other contents than the copy's build is still the wrong code, whatever the work changed.
        Assert.Equal(OriginGrade.NotCandidate, Grade(Decide(Work(new ChangedPath("src/App/Booking.cs", "M")), support, (p.TestBin(p.Copy, "App.dll"), other))));
    }

    [Fact]
    public void Two_assemblies_whose_names_differ_only_by_case_are_two_where_the_file_system_tells_them_apart()
    {
        string lower = new('e', 64);
        // Two projects, App and app, each with its own build. Where names are held to the letter the test process
        // loaded app.dll, the helper, and never App.dll, which the work changed.
        foreach (var windows in new[] { false, true })
        {
            var p = new Place(windows);
            var build = new BuildManifest(p.Copy, [new BuiltAssembly("App.dll", false, [New], "src/App"), new BuiltAssembly("app.dll", false, [lower], "lib/app"), new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests")]);
            var tests = p.TestBin(p.Copy, "App.Tests.dll");
            var o = DotNetOrigin.Decide(0, build, [Host((tests, NewTests), (p.TestBin(p.Copy, "app.dll"), lower))], [tests], 3, windows, new WorkChanged([new ChangedPath("src/App/Booking.cs", "M")]));
            // On Windows one folder holds one of the two names, and the file loaded can't be told from the other's by its name: its contents are lib/app's build, not src/App's.
            Assert.Equal((OriginGrade.Unproven, OriginState.NotShown), (Grade(o), o.Loaded.State));
            // Two names that may be taken for one another are nobody's on any system: what was loaded under either isn't credited.
            Assert.Contains("more than one project in the copy builds an assembly whose name is app.dll or may be taken for it", o.Loaded.Why);
            // Without the work asked after it is the same: app.dll matches a build of the copy, and is credited to neither project.
            var plain = DotNetOrigin.Decide(0, build, [Host((tests, NewTests), (p.TestBin(p.Copy, "app.dll"), lower))], [tests], 3, windows);
            Assert.Equal(OriginGrade.Unproven, Grade(plain));
            Assert.Contains(plain.Modules!, m => m is { Name: "app.dll", Matches: true });
            // The other's contents under this one's name is the wrong code to the letter; on Windows it is a build of that name, and credited to neither.
            var swapped = DotNetOrigin.Decide(0, build, [Host((tests, NewTests), (p.TestBin(p.Copy, "app.dll"), New))], [tests], 3, windows);
            Assert.Equal(windows ? OriginGrade.Unproven : OriginGrade.NotCandidate, Grade(swapped));
        }
    }

    [Fact]
    public void Each_project_in_the_copy_is_listed_with_its_own_folder_and_its_own_builds()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        Write("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("lib/app/app.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>");
        Write("src/App/obj/Debug/net10.0/App.dll", "one");
        Write("lib/app/obj/Debug/net10.0/app.dll", "two");
        Write("tests/App.Tests/obj/Debug/net10.0/App.Tests.dll", "tests");
        Write("tests/App.Tests/obj/Debug/net10.0/ref/App.Tests.dll", "reference");
        KeepList(copy.Path, "src/App/obj/Debug/net10.0/App.dll", "App.csproj");
        KeepList(copy.Path, "lib/app/obj/Debug/net10.0/app.dll", "app.csproj");
        KeepList(copy.Path, "tests/App.Tests/obj/Debug/net10.0/App.Tests.dll", "App.Tests.csproj");

        var listed = DotNetOrigin.Manifest(copy.Path, windows: false);
        Assert.Equal([("App.Tests.dll", true, "tests/App.Tests"), ("App.dll", false, "src/App"), ("app.dll", false, "lib/app")], listed.Assemblies.Select(a => (a.Name, a.Test, a.Folder!)));
        // Two projects whose assemblies' names differ only by case: a file of one name may be put where the other is
        // looked for, so on every system each build may be either's, and both have both. As Windows holds names
        // their files are called the same outright.
        foreach (var merged in new[] { listed, DotNetOrigin.Manifest(copy.Path, windows: true) })
        {
        Assert.Equal(3, merged.Assemblies.Count);
        Assert.All(merged.Assemblies.Where(a => a.Folder is "src/App" or "lib/app"), a => Assert.Equal(new[] { OriginPaths.HashOf(Encoding.UTF8.GetBytes("one")), OriginPaths.HashOf(Encoding.UTF8.GetBytes("two")) }.Order(), a.Hashes.Order()));
        Assert.Single(merged.Assemblies.Single(a => a.Folder == "tests/App.Tests").Hashes);
        }
    }

    // ---------------------------------------------------------------- .NET, once for real

    /// <summary>
    /// A small application with a test project, built and tested by the SDK that runs these tests, with the loading
    /// of assemblies traced: the right checkout as one command and as two, a command that tests the folder the run
    /// was started in, and a build left over in the tests' folder. Every other case is decided from recorded inputs above.
    /// </summary>
    [Fact]
    public async Task A_real_dotnet_test_is_seen_to_load_the_copys_build_and_another_checkouts_or_a_stale_one_is_seen_too()
    {
        using var root = new TempFolder();
        var (copy, original, traces) = (Path.Combine(root.Path, "copy"), Path.Combine(root.Path, "original"), Path.Combine(root.Path, "traces"));
        static void Project(string folder, string rule)
        {
            foreach (var (path, text) in DotNetProject.Files(rule))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
                File.WriteAllText(Path.Combine(folder, path), text);
            }
        }
        Project(copy, "<");
        Project(original, "<=");
        static CheckStep Step(params string[] arguments) => new CheckStep { Executable = "dotnet", Arguments = [.. arguments], TimeoutSeconds = 600 }.Recognised();
        async Task<StepOrigin> ObserveAsync(params string[] arguments)
        {
            var (ran, origin) = await DotNetOrigin.ObserveAsync(Step(arguments), 0, copy, traces);
            Assert.True(ran.ExitCode == 0, ran.Output);
            Assert.False(Directory.Exists(traces));   // the traces are read and removed
            return origin;
        }

        // The folder the run was started in has a build of its own, as a developer's folder does.
        var built = await KeptProcess.RunAsync("dotnet", ["build", "tests/App.Tests", "-nologo", "-v:q"], original, null, 600);
        Assert.True(built.ExitCode == 0, built.Output);

        // One command builds and tests the copy.
        var one = await ObserveAsync("test", "tests/App.Tests", "-nologo");
        Assert.True((one.Build.State, one.Tests.State, one.Loaded.State) == (OriginState.Shown, OriginState.Shown, OriginState.Shown), $"{one.Build.Why} | {one.Tests.Why} | {one.Loaded.Why}");
        Assert.Equal(OriginGrade.Strict, OriginRules.Grade(one));
        var app = Assert.Single(one.Modules!, m => m.Name == "App.dll");
        Assert.True(app is { InCopy: true, Matches: true });
        Assert.Equal(OriginPaths.HashOf(Directory.GetFiles(Path.Combine(copy, "src", "App", "obj"), "App.dll", SearchOption.AllDirectories).First(f => !f.Contains("ref"))), app.Hash);

        // Two commands: the copy is built already, and the second only tests.
        var two = await ObserveAsync("test", "tests/App.Tests", "-nologo", "--no-build");
        Assert.Equal(OriginGrade.Strict, OriginRules.Grade(two));

        // The copy is built, and the tests are those of the folder the run was started in.
        var wrong = await ObserveAsync("test", Path.Combine(original, "tests", "App.Tests"), "-nologo", "--no-build");
        Assert.Equal((OriginState.Shown, OriginState.Shown, OriginState.Contradicted), (wrong.Build.State, wrong.Tests.State, wrong.Loaded.State));
        Assert.Contains("outside the copy", wrong.Loaded.Why);
        Assert.Contains(wrong.Modules!, m => m is { Name: "App.dll", InCopy: false, Matches: false });

        // A build of the same name with older contents, left in the tests' folder of the copy.
        var testsApp = Path.GetDirectoryName(app.Path)!;
        File.Copy(Directory.GetFiles(Path.Combine(original, "src", "App", "bin"), "App.dll", SearchOption.AllDirectories)[0], Path.Combine(testsApp, "App.dll"), overwrite: true);
        var stale = await ObserveAsync("test", "tests/App.Tests", "-nologo", "--no-build");
        Assert.Equal(OriginState.Contradicted, stale.Loaded.State);
        Assert.Contains("inside the copy and isn't what was built there", stale.Loaded.Why);
    }

    /// <summary>
    /// A test project that says nothing of tests in its own file: its test SDK and packages come from a
    /// Directory.Build.props above it, as many repositories have it. For real, built and tested by the SDK: where it is
    /// the copy's only project, the file the runner says it tested is the only thing matched to the copy's build, and
    /// that is the tests themselves, never the application; with an application project beside it whose build the test
    /// process loaded, the step is strict as before.
    /// </summary>
    [Fact]
    public async Task A_real_test_project_whose_test_packages_come_from_a_props_file_above_it_is_not_taken_for_the_application_it_tests()
    {
        using var root = new TempFolder();
        const string Bare = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><IsPackable>false</IsPackable></PropertyGroup>
              REFERENCE
            </Project>
            """;
        // The packages, for every project whose name ends as a test project's does: nothing in the project's own file.
        const string Props = """
            <Project>
              <ItemGroup Condition="$(MSBuildProjectName.EndsWith('.Tests'))">
                <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                <PackageReference Include="xunit" Version="2.9.3" />
                <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
              </ItemGroup>
            </Project>
            """;
        static void Write(string folder, params (string Path, string Text)[] files)
        {
            foreach (var (path, text) in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
                File.WriteAllText(Path.Combine(folder, path), text);
            }
        }
        static CheckStep Step(params string[] arguments) => new CheckStep { Executable = "dotnet", Arguments = [.. arguments], TimeoutSeconds = 600 }.Recognised();
        async Task<StepOrigin> ObserveAsync(string copy, string project)
        {
            var (ran, origin) = await DotNetOrigin.ObserveAsync(Step("test", project, "-nologo"), 0, copy, Path.Combine(root.Path, "traces"));
            Assert.True(ran.ExitCode == 0, ran.Output);
            // The runner itself says which file it tested, and that file is the project's.
            Assert.Contains(TestReports.Tested(ran.Output), t => OriginPaths.NameOf(t).Equals(Path.GetFileName(project) + ".dll", StringComparison.OrdinalIgnoreCase));
            return origin;
        }

        // Every project of the copy is a test project, and its file doesn't say so.
        var alone = Path.Combine(root.Path, "alone");
        Write(alone, ("Directory.Build.props", Props), ("Suite.Tests/Suite.Tests.csproj", Bare.Replace("REFERENCE", "")),
            ("Suite.Tests/SuiteTests.cs", "public class SuiteTests { [Xunit.Fact] public void Holds() => Xunit.Assert.True(System.Math.Max(1, 2) == 2); }\n"));
        var manifest = DotNetOrigin.Manifest(alone);
        Assert.Equal([("Suite.Tests.dll", false)], manifest.Assemblies.Select(a => (a.Name, a.Test)));   // nothing in the file marks it
        var only = await ObserveAsync(alone, "Suite.Tests");
        Assert.True((only.Tests.State, only.Loaded.State) == (OriginState.Shown, OriginState.Shown), $"{only.Build.Why} | {only.Tests.Why} | {only.Loaded.Why}");
        Assert.Equal(OriginGrade.TestsOnly, OriginRules.Grade(only));
        Assert.Contains("Every project in the copy is a test project (Suite.Tests.dll)", only.Limit);
        Assert.Equal((CheckOutcome.Passed, OriginGrade.TestsOnly), (OriginRules.Assess("dotnet test", only).Outcome, OriginRules.Assess("dotnet test", only).Grade));

        // The control, laid out the same way: an application beside it, whose build the test process loaded.
        var both = Path.Combine(root.Path, "both");
        Write(both, ("Directory.Build.props", Props), ("src/App/App.csproj", Bare.Replace("REFERENCE", "")), ("src/App/Booking.cs", DotNetProject.Booking("<")),
            ("tests/App.Tests/App.Tests.csproj", Bare.Replace("REFERENCE", "<ItemGroup><ProjectReference Include=\"../../src/App/App.csproj\" /></ItemGroup>")),
            ("tests/App.Tests/BookingTests.cs", "public class BookingTests { [Xunit.Fact] public void Contained() => Xunit.Assert.True(App.Booking.Overlap(9, 12, 10, 11)); }\n"));
        var strict = await ObserveAsync(both, "tests/App.Tests");
        Assert.True(OriginRules.Grade(strict) == OriginGrade.Strict, $"{strict.Build.Why} | {strict.Tests.Why} | {strict.Loaded.Why} | {strict.Limit}");
        Assert.Null(strict.Limit);
        Assert.Contains(strict.Modules!, m => m is { Name: "App.dll", InCopy: true, Matches: true });
        Assert.Contains("App.dll", strict.Loaded.Why);
        Assert.DoesNotContain("App.Tests.dll (", strict.Loaded.Why);   // the tests' own assembly isn't what shows it

        // The same two decided from recorded inputs, as Windows and as Unix name the paths: a file the runner named is the tests', whatever its project's file says.
        foreach (var p in new[] { new Place(true), new Place(false) })
        {
            var unmarked = new BuildManifest(p.Copy, [new BuiltAssembly("Suite.Tests.dll", false, [NewTests])]);
            var named = DotNetOrigin.Decide(0, unmarked, [Host((p.In(p.Copy, "bin/Suite.Tests.dll"), NewTests))], [p.In(p.Copy, "bin/Suite.Tests.dll")], 4, p.Windows);
            Assert.Equal((OriginGrade.TestsOnly, OriginState.Shown), (Grade(named), named.Loaded.State));
            // With an application beside it that the test process didn't load: nothing shown, as for a marked test project.
            var beside = new BuildManifest(p.Copy, [new BuiltAssembly("App.dll", false, [New]), new BuiltAssembly("App.Tests.dll", false, [NewTests])]);
            var unloaded = DotNetOrigin.Decide(0, beside, [Host((p.TestBin(p.Copy, "App.Tests.dll"), NewTests))], [p.TestBin(p.Copy, "App.Tests.dll")], 4, p.Windows);
            Assert.Equal((OriginGrade.Unproven, OriginState.NotShown), (Grade(unloaded), unloaded.Loaded.State));
            Assert.Contains("loaded none of App.dll", unloaded.Loaded.Why);
            // And loaded: strict, on the application's build alone.
            var loaded = DotNetOrigin.Decide(0, beside, [Host((p.TestBin(p.Copy, "App.Tests.dll"), NewTests), (p.TestBin(p.Copy, "App.dll"), New))], [p.TestBin(p.Copy, "App.Tests.dll")], 4, p.Windows);
            Assert.Equal((OriginGrade.Strict, null), (Grade(loaded), loaded.Limit));
            Assert.DoesNotContain("App.Tests.dll (", loaded.Loaded.Why);
        }
    }

    /// <summary>
    /// The same small application as a repository, through the runner and the verifier as a run goes: a candidate
    /// whose one command builds and tests the copy is seen to have tested itself (strict), with no file broken to find
    /// out; and a candidate whose checks build the copy and then test the folder the run was started in isn't verified,
    /// though both commands end well and the tests pass.
    /// </summary>
    [Fact]
    public async Task Through_the_runner_and_the_verifier_the_right_checkout_is_strict_and_a_built_copy_whose_tests_are_the_original_folders_isnt_verified()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        f.Start(DotNetProject.Files("<"));
        var candidate = f.Branch("work", ("src/App/Booking.cs", DotNetProject.Booking("<=")));
        static CheckStep Step(params string[] arguments) => new CheckStep { Executable = "dotnet", Arguments = [.. arguments], TimeoutSeconds = 600 }.Recognised();
        // The copies are made in a folder of this test's own (the runner's is the machine's temporary folder, which every
        // test running at once shares), so what is left in it afterwards is left by these goes and no other.
        using var own = new TempFolder();
        var runner = new CheckRunner(f.Store, temp: own.Path);
        var verifier = new Verifier(runner);

        // The checks as a run tries them on the starting commit: the tests there, to hold the candidate's against.
        var right = EngineeringVerificationTests.Fixture.Profile(Step("test", "tests/App.Tests", "-nologo"));
        var plain = await runner.RunAsync(f.Repo.Root, f.Run, right, f.Base, everyStep: true, origin: false);
        Assert.True(plain.Outcome == CheckOutcome.Passed, plain.Note + "\n" + f.Log(plain));
        Assert.Null(plain.Steps!.Single().Origin);   // a go that is only there to be compared with isn't looked into
        PreflightCheck Start(CheckProfile profile, params StepEvidence[] steps) =>
            new() { ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = CheckOutcome.Passed, Steps = [.. steps], Tree = plain.TreeId, EnvironmentId = CheckRunner.EnvironmentOf(profile) };

        // One command builds and tests the copy.
        var e = await verifier.CandidateAsync(f.Run, right, candidate, Start(right, plain.Steps!.Single()), null, [], default);
        Assert.True(e.Outcome == CheckOutcome.Passed, e.Note + "\n" + f.Log(e));
        var origin = e.Steps!.Single().Origin!;
        Assert.Equal(("dotnet", false, OriginGrade.Strict), (origin.Adapter, origin.Preview, OriginRules.Grade(origin)));
        Assert.Equal((OriginState.Shown, OriginState.Shown, OriginState.Shown, OriginState.NotApplicable), (origin.Build.State, origin.Tests.State, origin.Loaded.State, origin.Behaviour.State));
        Assert.Contains(origin.Modules!, m => m is { Name: "App.dll", InCopy: true, Matches: true });
        // What the tests loaded was observed, so no file was broken to find out; and it is said where steps are listed.
        Assert.Equal((null, null), (e.Broke, e.Probes));
        Assert.Contains(e.Reasons!, r => r.Contains("tested this candidate: The test process loaded App.dll"));
        Assert.Contains("strict (build shown, tests ran shown, code loaded shown, behaviour not applicable)", EngineeringBoard.StepText(e.Steps!.Single()));
        Assert.Equal("strict", EngineeringBoard.Steps(e)![0]!["origin"]!["grade"]!.GetValue<string>());
        Assert.Contains("where its tests took their code from (dotnet)", f.Log(e));

        // The folder the run was started in has a build of its own, as a developer's folder does. The checks build the
        // copy, and then test that folder: both commands end well, and the tests pass.
        var built = await KeptProcess.RunAsync("dotnet", ["build", "tests/App.Tests", "-nologo", "-v:q"], f.Repo.Root, null, 600);
        Assert.True(built.ExitCode == 0, built.Output);
        var wrong = EngineeringVerificationTests.Fixture.Profile(Step("build", "tests/App.Tests", "-nologo", "-v:q"), Step("test", Path.Combine(f.Repo.Root, "tests", "App.Tests"), "-nologo", "--no-build"));
        var not = await verifier.CandidateAsync(f.Run, wrong, candidate, Start(wrong, new StepEvidence { Step = 0, Ran = true, ExitCode = 0, Outcome = StepOutcome.Passed }, plain.Steps!.Single()), null, [], default);
        Assert.True(not.Outcome == CheckOutcome.Incomplete, not.Outcome + ": " + not.Note + "\n" + f.Log(not));
        Assert.Equal((0, 0), (not.Steps![0].ExitCode, not.Steps[1].ExitCode));
        var other = not.Steps[1].Origin!;
        Assert.Equal((OriginState.Shown, OriginState.Shown, OriginState.Contradicted, OriginGrade.NotCandidate), (other.Build.State, other.Tests.State, other.Loaded.State, OriginRules.Grade(other)));
        Assert.Contains("outside the copy", other.Loaded.Why);
        Assert.Contains(other.Modules!, m => m is { Name: "App.dll", InCopy: false, Matches: false });
        Assert.Null(not.Probes);   // settled by what was seen: nothing more to learn from a broken file
        Assert.Contains("not this candidate", EngineeringBoard.StepText(not.Steps[1]));
        Assert.Null(not.Steps[0].Origin);   // a build runs no tests: nothing is asked of it

        // Every folder the steps' processes wrote what they loaded into is gone again, with the copies themselves: looked
        // for in this test's own folder, where nothing is another test's, so it is held exactly and without waiting.
        Assert.Empty(Directory.GetFileSystemEntries(own.Path, "llamatree-check-*"));
    }

    /// <summary>
    /// An application, a plain helper project the tests lean on, and a test project that refers to both and whose
    /// tests use the helper only, for real through the runner and the verifier. The test process loads the helper's
    /// build from the copy and never the application's. A candidate that changes the application isn't strict on the
    /// strength of the helper: the step says which project the work changed and its tests never loaded. One that
    /// changes the helper, which the tests do load, is strict; so is one that changes only the tests, and says that
    /// the work changed no application project.
    /// </summary>
    [Fact]
    public async Task A_helper_project_the_tests_loaded_doesnt_make_a_step_strict_when_the_work_changed_an_application_they_never_loaded()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        const string Plain = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework></PropertyGroup>
            </Project>
            """;
        static string Tests(string name) => $"public class SuiteTests {{ [Xunit.Fact] public void {name}() => Xunit.Assert.Equal(2, FixtureSupport.Numbers.Two()); }}\n";
        static string Numbers(string how) => $"namespace FixtureSupport;\npublic static class Numbers {{ public static int Two() => {how}; }}\n";
        f.Start(("src/App/App.csproj", Plain), ("src/App/Booking.cs", DotNetProject.Booking("<")),
            ("src/FixtureSupport/FixtureSupport.csproj", Plain), ("src/FixtureSupport/Numbers.cs", Numbers("2")),
            ("tests/Suite.Tests/Suite.Tests.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><IsPackable>false</IsPackable></PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                    <PackageReference Include="xunit" Version="2.9.3" />
                    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                    <ProjectReference Include="../../src/App/App.csproj" />
                    <ProjectReference Include="../../src/FixtureSupport/FixtureSupport.csproj" />
                  </ItemGroup>
                </Project>
                """),
            ("tests/Suite.Tests/SuiteTests.cs", Tests("Holds")));
        static CheckStep Step(params string[] arguments) => new CheckStep { Executable = "dotnet", Arguments = [.. arguments], TimeoutSeconds = 600 }.Recognised();
        var verifier = new Verifier(f.Runner);
        var profile = EngineeringVerificationTests.Fixture.Profile(Step("test", "tests/Suite.Tests", "-nologo", "--logger", "trx;LogFileName=r.trx", "--results-directory", "TestResults"));
        (profile.Steps[0].Report, profile.Steps[0].ReportPath, profile.Steps[0].CountPattern) = (TestReports.Trx, "TestResults/*.trx", null);
        var plain = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Base, everyStep: true, origin: false);
        Assert.True(plain.Outcome == CheckOutcome.Passed, plain.Note + "\n" + f.Log(plain));
        var start = new PreflightCheck { ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = CheckOutcome.Passed, Steps = [plain.Steps!.Single()], Tree = plain.TreeId, EnvironmentId = CheckRunner.EnvironmentOf(profile) };

        // The work changed the application, and the tests loaded only the helper.
        var application = f.Branch("app", ("src/App/Booking.cs", DotNetProject.Booking("<=")));
        var not = await verifier.CandidateAsync(f.Run, profile, application, start, null, [], default);
        var seen = not.Steps!.Single();
        Assert.True(OriginRules.Grade(seen.Origin!) != OriginGrade.Strict, "strict: " + seen.Origin!.Loaded.Why);
        Assert.True(not.Reasons!.Any(r => r.Contains("The work changed src/App (App.dll)") && r.Contains("the test process loaded FixtureSupport.dll") && r.Contains("and not App.dll")), string.Join(" | ", not.Reasons!));
        Assert.True(not.Outcome == CheckOutcome.Incomplete, not.Outcome + ": " + not.Note + "\n" + f.Log(not));
        // The file then broken in a copy is the work's own, and the build stops on it before any test: nothing of the tests.
        Assert.Equal("src/App/Booking.cs", not.Broke);
        Assert.Contains("nothing shows that its tests use what it built", not.Note);

        // The control: the work changed the helper, which the test process loaded as the copy built it.
        var helper = f.Branch("helper", ("src/FixtureSupport/Numbers.cs", Numbers("1 + 1")));
        var strict = await verifier.CandidateAsync(f.Run, profile, helper, start, null, [], default);
        Assert.True(strict.Outcome == CheckOutcome.Passed, strict.Outcome + ": " + strict.Note + "\n" + f.Log(strict));
        var origin = strict.Steps!.Single().Origin!;
        Assert.Equal((OriginGrade.Strict, null), (OriginRules.Grade(origin), origin.Limit));
        Assert.Contains(origin.Modules!, m => m is { Name: "FixtureSupport.dll", InCopy: true, Matches: true });
        Assert.DoesNotContain(origin.Modules!, m => m.Name == "App.dll");   // the application was never loaded, and the work didn't touch it
        Assert.Contains("every application project the work changed (src/FixtureSupport)", origin.Loaded.Why);
        Assert.Null(strict.Probes);

        // The work changed tests only: no application project of the copy is the work's, and the copy's build was what ran.
        var tests = f.Branch("tests", ("tests/Suite.Tests/SuiteTests.cs", Tests("Holds") .Replace("}\n", " [Xunit.Fact] public void Also() => Xunit.Assert.Equal(2, FixtureSupport.Numbers.Two()); }\n")));
        var only = await verifier.CandidateAsync(f.Run, profile, tests, start, null, [], default);
        Assert.True(only.Outcome == CheckOutcome.Passed, only.Outcome + ": " + only.Note + "\n" + f.Log(only));
        Assert.Equal(OriginGrade.Strict, OriginRules.Grade(only.Steps!.Single().Origin!));
        Assert.Contains("The work changed no file of an application project in the copy", only.Steps!.Single().Origin!.Loaded.Why);
    }

    /// <summary>
    /// The same three projects, with the application's source file named as a document is: LicenseValidator.cs. A
    /// name that starts with LICENSE doesn't make C# source documentation, so the work that changed only it changed
    /// the application, and the helper the tests loaded doesn't make the step strict.
    /// </summary>
    [Fact]
    public async Task A_source_file_named_like_a_document_is_still_the_application_the_work_changed()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        const string Plain = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework></PropertyGroup>
            </Project>
            """;
        f.Start(("src/App/App.csproj", Plain), ("src/App/LicenseValidator.cs", DotNetProject.Booking("<")),
            ("src/FixtureSupport/FixtureSupport.csproj", Plain), ("src/FixtureSupport/Numbers.cs", "namespace FixtureSupport;\npublic static class Numbers { public static int Two() => 2; }\n"),
            ("tests/Suite.Tests/Suite.Tests.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><IsPackable>false</IsPackable></PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                    <PackageReference Include="xunit" Version="2.9.3" />
                    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                    <ProjectReference Include="../../src/App/App.csproj" />
                    <ProjectReference Include="../../src/FixtureSupport/FixtureSupport.csproj" />
                  </ItemGroup>
                </Project>
                """),
            ("tests/Suite.Tests/SuiteTests.cs", "public class SuiteTests { [Xunit.Fact] public void Holds() => Xunit.Assert.Equal(2, FixtureSupport.Numbers.Two()); }\n"));
        static CheckStep Step(params string[] arguments) => new CheckStep { Executable = "dotnet", Arguments = [.. arguments], TimeoutSeconds = 600 }.Recognised();
        var verifier = new Verifier(f.Runner);
        var profile = EngineeringVerificationTests.Fixture.Profile(Step("test", "tests/Suite.Tests", "-nologo", "--logger", "trx;LogFileName=r.trx", "--results-directory", "TestResults"));
        (profile.Steps[0].Report, profile.Steps[0].ReportPath, profile.Steps[0].CountPattern) = (TestReports.Trx, "TestResults/*.trx", null);
        var plain = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Base, everyStep: true, origin: false);
        Assert.True(plain.Outcome == CheckOutcome.Passed, plain.Note + "\n" + f.Log(plain));
        var start = new PreflightCheck { ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = CheckOutcome.Passed, Steps = [plain.Steps!.Single()], Tree = plain.TreeId, EnvironmentId = CheckRunner.EnvironmentOf(profile) };

        var application = f.Branch("app", ("src/App/LicenseValidator.cs", DotNetProject.Booking("<=")));
        var not = await verifier.CandidateAsync(f.Run, profile, application, start, null, [], default);
        var seen = not.Steps!.Single();
        Assert.True(OriginRules.Grade(seen.Origin!) != OriginGrade.Strict, "strict: " + seen.Origin!.Loaded.Why);
        Assert.Contains(not.Reasons!, r => r.Contains("The work changed src/App (App.dll)") && r.Contains("the test process loaded FixtureSupport.dll") && r.Contains("and not App.dll"));
        Assert.True(not.Outcome == CheckOutcome.Incomplete, not.Outcome + ": " + not.Note + "\n" + f.Log(not));
    }

    /// <summary>
    /// The same three projects, with a source file of the application's kept outside its folder and compiled into it
    /// by a linked item: shared/LatestRates.cs. No project's folder holds it, and "Latest" has the letters of "test"
    /// in it, which makes it no test. The work that changed only it changed the application that compiles it, and
    /// the helper the tests loaded doesn't make the step strict.
    /// </summary>
    [Fact]
    public async Task A_source_file_a_project_compiles_from_outside_its_folder_is_that_projects_code_whatever_it_is_called()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        const string Plain = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework></PropertyGroup>LINKED
            </Project>
            """;
        static string Rates(int rate) => $"namespace App;\npublic static class LatestRates {{ public static int Rate() => {rate}; }}\n";
        f.Start(("src/App/App.csproj", Plain.Replace("LINKED", "\n  <ItemGroup><Compile Include=\"../../shared/LatestRates.cs\" Link=\"LatestRates.cs\" /></ItemGroup>")),
            ("src/App/Booking.cs", DotNetProject.Booking("<")), ("shared/LatestRates.cs", Rates(1)),
            ("src/FixtureSupport/FixtureSupport.csproj", Plain.Replace("LINKED", "")), ("src/FixtureSupport/Numbers.cs", "namespace FixtureSupport;\npublic static class Numbers { public static int Two() => 2; }\n"),
            ("tests/Suite.Tests/Suite.Tests.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><IsPackable>false</IsPackable></PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                    <PackageReference Include="xunit" Version="2.9.3" />
                    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                    <ProjectReference Include="../../src/App/App.csproj" />
                    <ProjectReference Include="../../src/FixtureSupport/FixtureSupport.csproj" />
                  </ItemGroup>
                </Project>
                """),
            ("tests/Suite.Tests/SuiteTests.cs", "public class SuiteTests { [Xunit.Fact] public void Holds() => Xunit.Assert.Equal(2, FixtureSupport.Numbers.Two()); }\n"));
        static CheckStep Step(params string[] arguments) => new CheckStep { Executable = "dotnet", Arguments = [.. arguments], TimeoutSeconds = 600 }.Recognised();
        var verifier = new Verifier(f.Runner);
        var profile = EngineeringVerificationTests.Fixture.Profile(Step("test", "tests/Suite.Tests", "-nologo", "--logger", "trx;LogFileName=r.trx", "--results-directory", "TestResults"));
        (profile.Steps[0].Report, profile.Steps[0].ReportPath, profile.Steps[0].CountPattern) = (TestReports.Trx, "TestResults/*.trx", null);
        var plain = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Base, everyStep: true, origin: false);
        Assert.True(plain.Outcome == CheckOutcome.Passed, plain.Note + "\n" + f.Log(plain));
        var start = new PreflightCheck { ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = CheckOutcome.Passed, Steps = [plain.Steps!.Single()], Tree = plain.TreeId, EnvironmentId = CheckRunner.EnvironmentOf(profile) };

        var application = f.Branch("rates", ("shared/LatestRates.cs", Rates(2)));
        var not = await verifier.CandidateAsync(f.Run, profile, application, start, null, [], default);
        var seen = not.Steps!.Single();
        Assert.True(OriginRules.Grade(seen.Origin!) != OriginGrade.Strict, "strict: " + seen.Origin!.Loaded.Why);
        Assert.Contains(not.Reasons!, r => r.Contains("The work changed src/App (App.dll)") && r.Contains("the test process loaded FixtureSupport.dll") && r.Contains("and not App.dll"));
        Assert.True(not.Outcome == CheckOutcome.Incomplete, not.Outcome + ": " + not.Note + "\n" + f.Log(not));
    }

    /// <summary>
    /// A changed source file that no project's folder holds, decided from recorded inputs. What it is called settles
    /// nothing: it is the code of the projects whose own files name it, each of which must have been loaded unless it
    /// is a test project; named by none, or where a file that isn't a project's own (a props file) or an item that
    /// can't be read may name it too, which assembly holds it isn't known, and the step isn't strict.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_changed_source_file_in_no_projects_folder_is_never_passed_over_for_its_name(bool windows)
    {
        var p = new Place(windows);
        string helper = new('e', 64);
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        var (app, support) = ((p.TestBin(p.Copy, "App.dll"), (string?)New), (p.TestBin(p.Copy, "Support.dll"), (string?)helper));
        BuildManifest Build(Included[]? ofApp = null, Included[]? ofTests = null, Included[]? loose = null) => new(p.Copy,
        [
            new BuiltAssembly("App.dll", false, [New], "src/App", ofApp), new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
            new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests", ofTests),
        ], loose);
        StepOrigin Decide(BuildManifest build, string changed, params (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([tests, .. loaded])], [tests.Item1], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));

        // Named by no project: not known whose it is, whether or not its name has "test" or "spec" in it.
        foreach (var path in new[] { "shared/LatestRates.cs", "shared/Inspector.cs", "shared/SharedTests.cs", "shared/Clock.cs" })
        {
            var unknown = Decide(Build(), path, support, app);
            Assert.Equal((OriginGrade.Unproven, OriginState.NotShown), (Grade(unknown), unknown.Loaded.State));
            Assert.Contains($"The work changed {path}, which is in no project's folder in the copy", unknown.Loaded.Why);
        }

        // Compiled into the application by its own project file: the application's code, which must have been loaded.
        Included[] linked = [new("Compile", "shared/LatestRates.cs")];
        var not = Decide(Build(linked), "shared/LatestRates.cs", support);
        Assert.Equal(OriginGrade.Unproven, Grade(not));
        Assert.Equal("The work changed src/App (App.dll), and the test process loaded Support.dll and not App.dll as the copy built it: its tests ran without the code the work changed.", not.Loaded.Why);
        var strict = Decide(Build(linked), "shared/LatestRates.cs", support, app);
        Assert.Equal(OriginGrade.Strict, Grade(strict));
        Assert.Contains("That is every application project the work changed (src/App).", strict.Loaded.Why);
        // By a pattern, and without regard to the case of its letters.
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(Build([new("Compile", "shared/**/*.cs")]), "shared/rates/LatestRates.cs", support)));
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(Build([new("Compile", "Shared/*.cs")]), "shared/LatestRates.cs", support)));
        Assert.Contains("in no project's folder", Decide(Build([new("Compile", "shared/*.cs")]), "shared/rates/LatestRates.cs", support, app).Loaded.Why);
        // Compiled into the test project only: the tests' own code, as a file in their folder is.
        var own = Decide(Build(ofTests: [new("Compile", "shared/SharedTests.cs")]), "shared/SharedTests.cs", support);
        Assert.Equal(OriginGrade.Strict, Grade(own));
        Assert.Contains("The work changed no file of an application project in the copy", own.Loaded.Why);
        // Into both: the application must still have been loaded.
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(Build(linked, [new("Compile", "shared/*.cs")]), "shared/LatestRates.cs", support)));
        // A file that isn't a project's own may name it too, or an item somewhere couldn't be read: who else compiles it isn't known.
        foreach (var loose in new Included[] { new("Compile", "shared/*.cs"), new("Compile", DotNetOrigin.Unread) })
        {
            var open = Decide(Build(linked, loose: [loose]), "shared/LatestRates.cs", support, app);
            Assert.Equal(OriginGrade.Unproven, Grade(open));
            Assert.Contains("The work changed shared/LatestRates.cs, which is in no project's folder in the copy", open.Loaded.Why);
        }
        // A file inside one project's folder that another compiles as well is the code of both.
        var shared = Decide(Build([new("Compile", "src/Support/Two.cs")]), "src/Support/Two.cs", support);
        Assert.Contains("The work changed src/App (App.dll), and the test process loaded Support.dll and not App.dll", shared.Loaded.Why);
    }

    /// <summary>
    /// A file inside a project's folder is documentation only when it is prose that no build reads: a Markdown-type
    /// file, or one named exactly README, LICENSE, CHANGELOG or NOTICE, that no item but None names. A text file or
    /// a picture there can be a resource the application embeds or reads, so it is that project's, which must then
    /// have been loaded. Documentation outside every project's folder stays documentation.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_text_file_or_a_picture_inside_a_projects_folder_is_that_projects_and_only_prose_no_build_reads_is_documentation(bool windows)
    {
        var p = new Place(windows);
        string helper = new('e', 64);
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        var (app, support) = ((p.TestBin(p.Copy, "App.dll"), (string?)New), (p.TestBin(p.Copy, "Support.dll"), (string?)helper));
        var build = new BuildManifest(p.Copy,
        [
            new BuiltAssembly("App.dll", false, [New], "src/App"), new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
            new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests"),
        ]);
        StepOrigin Decide(BuildManifest build, string changed, params (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([tests, .. loaded])], [tests.Item1], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));

        foreach (var path in new[] { "src/App/Rates.txt", "src/App/Resources/logo.png", "src/App/help.pdf", "src/App/icon.svg", "src/App/NOTICE.txt", "src/App/docs/guide.html" })
        {
            var not = Decide(build, path, support);
            Assert.True(Grade(not) == OriginGrade.Unproven, path + ": " + not.Loaded.Why);
            Assert.Contains("The work changed src/App (App.dll), and the test process loaded Support.dll and not App.dll", not.Loaded.Why);
            Assert.Equal(OriginGrade.Strict, Grade(Decide(build, path, support, app)));
        }
        // Prose stays documentation inside a project's folder, and everything written for people does outside every project's.
        foreach (var path in new[] { "src/App/README.md", "src/App/notes.rst", "src/App/LICENSE", "src/App/docs/guide.md", "notes.txt", "docs/logo.png", "docs/guide.html", "LICENSE.txt", "README.md" })
        {
            var only = Decide(build, path, support);
            Assert.True(Grade(only) == OriginGrade.Strict, path + ": " + only.Loaded.Why);
            Assert.Contains("The work changed no file of an application project in the copy", only.Loaded.Why);
        }
        // Prose a project embeds is a resource of it, inside its folder or outside; packed beside it (None), it is still documentation.
        BuildManifest With(params Included[] ofApp) => build with { Assemblies = [build.Assemblies[0] with { Includes = ofApp }, .. build.Assemblies.Skip(1)] };
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(With(new Included("EmbeddedResource", "src/App/help/*.md")), "src/App/help/start.md", support)));
        Assert.Contains("The work changed src/App (App.dll)", Decide(With(new Included("EmbeddedResource", "docs/help.md")), "docs/help.md", support).Loaded.Why);
        Assert.Equal(OriginGrade.Strict, Grade(Decide(With(new Included("None", "README.md")), "README.md", support)));
        Assert.Equal(OriginGrade.Strict, Grade(Decide(With(new Included("None", "src/App/README.md")), "src/App/README.md", support)));
        // Embedded by a file that isn't a project's own: whose resource it is isn't known.
        Assert.Contains("The work changed docs/help.md, which is in no project's folder in the copy", Decide(build with { Loose = [new("EmbeddedResource", "docs/*.md")] }, "docs/help.md", support, app).Loaded.Why);
        // An item that couldn't be read may name anything: one that is built from puts documentation in doubt too, and one that is only carried along (None) doesn't.
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(build with { Loose = [new("Compile", DotNetOrigin.Unread)] }, "README.md", support, app)));
        Assert.Equal(OriginGrade.Strict, Grade(Decide(build with { Loose = [new("None", DotNetOrigin.Unread)] }, "README.md", support, app)));
    }

    /// <summary>
    /// What a project's own file says it builds from, beside what its folder holds: each item's Include, from the top
    /// of the copy. A props file's are kept apart, as nobody's in particular, and so is one that can't be read (a
    /// property this doesn't know).
    /// </summary>
    [Fact]
    public void The_files_a_projects_own_file_names_are_listed_from_the_top_of_the_copy_and_what_cant_be_read_is_said()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        Write("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <Compile Include="..\..\shared\LatestRates.cs" Link="LatestRates.cs" />
                <Compile Include="../../shared/more/**/*.cs;$(MSBuildThisFileDirectory)..\Other\One.cs" />
                <EmbeddedResource Include='Resources/help.md' />
                <None Include="$(MSBuildProjectDirectory)/../../README.md" Pack="true" />
                <Compile Include="$(SharedFolder)/Clock.cs" />
                <Compile Include="../../../outside/Gone.cs" />
                <PackageReference Include="Some.Package" Version="1.0.0" />
                <ProjectReference Include="../Other/Other.csproj" />
              </ItemGroup>
            </Project>
            """);
        Write("src/Other/Other.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("Directory.Build.props", "<Project><ItemGroup><Compile Include=\"$(MSBuildThisFileDirectory)shared/Everywhere.cs\" /><AdditionalFiles Include=\"stylecop.json\" /></ItemGroup></Project>");

        var listed = DotNetOrigin.Manifest(copy.Path);
        Assert.Equal([("Compile", "shared/LatestRates.cs"), ("Compile", "shared/more/**/*.cs"), ("Compile", "src/Other/One.cs"), ("EmbeddedResource", "src/App/Resources/help.md"), ("None", "README.md")],
            listed.Assemblies.Single(a => a.Name == "App.dll").Includes!.Select(i => (i.Item, i.Pattern)));
        Assert.Empty(listed.Assemblies.Single(a => a.Name == "Other.dll").Includes!);
        // The project's item with a property this doesn't know; the props file's own, and its item whose folder is whichever project's reads it.
        Assert.Equal([("AdditionalFiles", DotNetOrigin.Unread), ("Compile", DotNetOrigin.Unread), ("Compile", "shared/Everywhere.cs")], listed.Loose!.Select(i => (i.Item, i.Pattern)).Order());
    }

    /// <summary>
    /// The same three projects, with the application letting a test assembly see inside it: its project file names
    /// "App.XunitTests" as a friend, and compiles shared/Rates.cs from outside its folder. Naming a test framework
    /// in passing makes it no test project, so it stays an owner of the file the work changed and must have been
    /// loaded: the helper the tests loaded doesn't make the step strict.
    /// </summary>
    [Fact]
    public async Task An_application_whose_project_file_only_mentions_a_test_framework_is_still_the_application_the_work_changed()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        const string Plain = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework></PropertyGroup>LINKED
            </Project>
            """;
        static string Rates(int rate) => $"namespace App;\npublic static class Rates {{ public static int Rate() => {rate}; }}\n";
        f.Start(("src/App/App.csproj", Plain.Replace("LINKED", "\n  <ItemGroup><Compile Include=\"../../shared/Rates.cs\" Link=\"Rates.cs\" /><InternalsVisibleTo Include=\"App.XunitTests\" /></ItemGroup>")),
            ("src/App/Booking.cs", DotNetProject.Booking("<")), ("shared/Rates.cs", Rates(1)),
            ("src/FixtureSupport/FixtureSupport.csproj", Plain.Replace("LINKED", "")), ("src/FixtureSupport/Numbers.cs", "namespace FixtureSupport;\npublic static class Numbers { public static int Two() => 2; }\n"),
            ("tests/Suite.Tests/Suite.Tests.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><IsPackable>false</IsPackable></PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                    <PackageReference Include="xunit" Version="2.9.3" />
                    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                    <ProjectReference Include="../../src/App/App.csproj" />
                    <ProjectReference Include="../../src/FixtureSupport/FixtureSupport.csproj" />
                  </ItemGroup>
                </Project>
                """),
            ("tests/Suite.Tests/SuiteTests.cs", "public class SuiteTests { [Xunit.Fact] public void Holds() => Xunit.Assert.Equal(2, FixtureSupport.Numbers.Two()); }\n"));
        static CheckStep Step(params string[] arguments) => new CheckStep { Executable = "dotnet", Arguments = [.. arguments], TimeoutSeconds = 600 }.Recognised();
        var verifier = new Verifier(f.Runner);
        var profile = EngineeringVerificationTests.Fixture.Profile(Step("test", "tests/Suite.Tests", "-nologo", "--logger", "trx;LogFileName=r.trx", "--results-directory", "TestResults"));
        (profile.Steps[0].Report, profile.Steps[0].ReportPath, profile.Steps[0].CountPattern) = (TestReports.Trx, "TestResults/*.trx", null);
        var plain = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, f.Base, everyStep: true, origin: false);
        Assert.True(plain.Outcome == CheckOutcome.Passed, plain.Note + "\n" + f.Log(plain));
        var start = new PreflightCheck { ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = CheckOutcome.Passed, Steps = [plain.Steps!.Single()], Tree = plain.TreeId, EnvironmentId = CheckRunner.EnvironmentOf(profile) };

        var application = f.Branch("rates", ("shared/Rates.cs", Rates(2)));
        var not = await verifier.CandidateAsync(f.Run, profile, application, start, null, [], default);
        var seen = not.Steps!.Single();
        Assert.True(OriginRules.Grade(seen.Origin!) != OriginGrade.Strict, "strict: " + seen.Origin!.Loaded.Why);
        Assert.Contains(not.Reasons!, r => r.Contains("The work changed src/App (App.dll)") && r.Contains("the test process loaded FixtureSupport.dll") && r.Contains("and not App.dll"));
        Assert.True(not.Outcome == CheckOutcome.Incomplete, not.Outcome + ": " + not.Note + "\n" + f.Log(not));
    }

    /// <summary>
    /// A project is a test project by what its file declares outside comments: IsTestProject as true, a reference to
    /// a test SDK or framework package, or MSTest's own SDK, none of them under a condition. A file that only speaks
    /// of one (a friend assembly's name, a comment, a reference under a condition, IsTestProject as false beside a
    /// framework) is said to mention tests, which settles nothing: such a project is never the code under test on
    /// the strength of its own build, and never stops being an owner of what the work changed.
    /// </summary>
    [Theory]
    [InlineData("<ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"17.14.1\" /></ItemGroup>", true, false)]
    [InlineData("<ItemGroup>\n  <PackageReference Version='2.9.3'\n     Include='xunit' />\n</ItemGroup>", false, true)]
    [InlineData("<ItemGroup><PackageReference Include=\"NUnit\" /><PackageReference Include=\"NUnit3TestAdapter\" /></ItemGroup>", false, true)]
    // With spaces around it the value is no 'true' to a condition that asks (tried with MSBuild): no declaration, and the word alone.
    [InlineData("<PropertyGroup><IsTestProject> true </IsTestProject></PropertyGroup>", false, true)]
    [InlineData("<PropertyGroup><IsTestProject>True</IsTestProject></PropertyGroup>", true, false)]
    [InlineData("<ItemGroup><InternalsVisibleTo Include=\"App.XunitTests\" /></ItemGroup>", false, true)]
    [InlineData("<ItemGroup><InternalsVisibleTo Include=\"App.Tests\" /></ItemGroup>", false, false)]
    [InlineData("<!-- <ItemGroup><PackageReference Include=\"xunit\" /></ItemGroup> -->", false, true)]
    [InlineData("<!-- was: <IsTestProject>true</IsTestProject> -->", false, true)]
    [InlineData("<PropertyGroup><Description>Helpers for NUnit suites</Description></PropertyGroup>", false, true)]
    [InlineData("<ItemGroup Condition=\"'$(Configuration)' == 'Debug'\"><PackageReference Include=\"xunit\" /></ItemGroup>", false, true)]
    [InlineData("<ItemGroup><PackageReference Include=\"xunit\" Condition=\"'$(SelfTest)' == 'true'\" /></ItemGroup>", false, true)]
    [InlineData("<PropertyGroup Condition=\"'$(Suite)' != ''\"><IsTestProject>true</IsTestProject></PropertyGroup>", false, true)]
    [InlineData("<PropertyGroup><IsTestProject>false</IsTestProject></PropertyGroup><ItemGroup><PackageReference Include=\"xunit\" /></ItemGroup>", false, true)]
    [InlineData("<ItemGroup><PackageReference Include=\"xunit.assert.source\" /></ItemGroup>", false, true)]
    [InlineData("<PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup><PropertyGroup><IsTestProject>$(RunsTests)</IsTestProject></PropertyGroup><ItemGroup><PackageReference Include=\"NUnit\" /></ItemGroup>", false, true)]
    [InlineData("<ItemGroup><PackageReference Include=\"Newtonsoft.Json\" /></ItemGroup>", false, false)]
    [InlineData("<PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup><PropertyGroup><IsTestProject Condition=\"'$(Kind)' == ''\">false</IsTestProject></PropertyGroup>", false, true)]
    [InlineData("<ItemGroup><PackageReference Version=\"[17.0,)\" Condition=\"2 > 1\" Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup>", false, true)]
    [InlineData("<ItemGroup><PackageReference Label=\"a > b\" Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup>", true, false)]
    [InlineData("<ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><PackageReference Remove=\"Microsoft.NET.Test.Sdk\" /></ItemGroup>", false, true)]
    [InlineData("<Choose><When Condition=\"'$(A)' == ''\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></When></Choose>", false, true)]
    [InlineData("<PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup><Target Name=\"T\"><PropertyGroup><IsTestProject>false</IsTestProject></PropertyGroup></Target>", false, true)]
    [InlineData("<PropertyGroup><IsTestProject>true</IsTestProject><IsTestProject>TRUE</IsTestProject></PropertyGroup><ItemGroup><PackageReference Include=\"Other;Microsoft.NET.Test.Sdk\" /></ItemGroup>", true, false)]
    public void A_project_is_a_test_project_by_what_its_file_declares_and_not_by_a_word_in_it(string body, bool test, bool mentions)
    {
        using var copy = new TempFolder();
        Directory.CreateDirectory(Path.Combine(copy.Path, "src", "App"));
        File.WriteAllText(Path.Combine(copy.Path, "src", "App", "App.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\">\n{body}\n</Project>");
        var listed = Assert.Single(DotNetOrigin.Manifest(copy.Path).Assemblies);
        Assert.Equal((test, mentions), (listed.Test, listed.Mentions));
    }

    /// <summary>An SDK's name declares no test project, and what a comment holds is no part of a project: not a name, and not an item.</summary>
    [Fact]
    public void A_projects_name_kind_and_items_are_read_outside_its_comments()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        Write("tests/Suite/Suite.csproj", "<Project Sdk=\"MSTest.Sdk/3.6.0\" />");
        Write("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><!-- <AssemblyName>Support</AssemblyName> <Compile Include=\"../Gone.cs\" /> --></Project>");
        Write("src/Two/Two.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>Two.Core</AssemblyName></PropertyGroup><PropertyGroup Condition=\"'$(Lite)' == 'true'\"><AssemblyName>Two.Lite</AssemblyName></PropertyGroup></Project>");

        var listed = DotNetOrigin.Manifest(copy.Path);
        Assert.Equal([("App.dll", false, "src/App"), ("Suite.dll", false, "tests/Suite"), ("Two.Core.dll", false, "src/Two")], listed.Assemblies.Select(a => (a.Name, a.Test, a.Folder!)));
        Assert.Empty(listed.Assemblies[0].Includes!);
    }

    /// <summary>
    /// What a project that only mentions tests comes to, from recorded inputs: its own build doesn't show the code
    /// under test (as before), and it is an owner of what the work changed like any application, inside its folder
    /// or through an item of its own. Only a project that declares itself a test project, or whose file the runner
    /// said it tested, is the tests' own.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_project_that_only_mentions_tests_is_never_dropped_as_an_owner_of_what_the_work_changed(bool windows)
    {
        var p = new Place(windows);
        string helper = new('e', 64);
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        var (app, support) = ((p.TestBin(p.Copy, "App.dll"), (string?)New), (p.TestBin(p.Copy, "Support.dll"), (string?)helper));
        var build = new BuildManifest(p.Copy,
        [
            new BuiltAssembly("App.dll", false, [New], "src/App", [new("Compile", "shared/Rates.cs")], Mentions: true), new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
            new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests"),
        ]);
        StepOrigin Decide(string changed, params (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([tests, .. loaded])], [tests.Item1], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));

        foreach (var path in new[] { "shared/Rates.cs", "src/App/Booking.cs" })
        {
            var not = Decide(path, support);
            Assert.True(Grade(not) == OriginGrade.Unproven, path + ": " + not.Loaded.Why);
            Assert.Equal("The work changed src/App (App.dll), and the test process loaded Support.dll and not App.dll as the copy built it: its tests ran without the code the work changed.", not.Loaded.Why);
            Assert.Equal(OriginGrade.Strict, Grade(Decide(path, support, app)));
        }
        // Its own build alone still doesn't show the code under test, whatever the work changed.
        Assert.Contains("loaded none of Support.dll", Decide("tests/App.Tests/BookingTests.cs", app).Loaded.Why);
    }

    /// <summary>
    /// A changed file is somebody's for certain only where everything that may build it in could be read. The cases
    /// that were strict and must not be, from recorded inputs: an item that couldn't be read, however it is written,
    /// beside a test project that names the same file as None; a source file that only a None item names; a file
    /// in a test project's folder that lies inside an application's; a file that is no project's and no
    /// documentation; and documentation where an item that is built from couldn't be read.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_changed_file_is_somebodys_for_certain_only_where_everything_that_may_build_it_in_could_be_read(bool windows)
    {
        var p = new Place(windows);
        string helper = new('e', 64);
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        var (app, support) = ((p.TestBin(p.Copy, "App.dll"), (string?)New), (p.TestBin(p.Copy, "Support.dll"), (string?)helper));
        BuildManifest Build(Included[]? ofTests = null, Included[]? loose = null, string testsAt = "tests/App.Tests", Included[]? ofApp = null) => new(p.Copy,
        [
            new BuiltAssembly("App.dll", false, [New], "src/App", ofApp), new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
            new BuiltAssembly("App.Tests.dll", true, [NewTests], testsAt, ofTests),
        ], loose);
        StepOrigin Decide(BuildManifest build, string changed, params (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([tests, .. loaded])], [tests.Item1], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));
        void Not(StepOrigin o, string says)
        {
            Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
            Assert.Contains(says, o.Loaded.Why);
        }
        Included[] none = [new("None", "shared/Rates.cs")];

        // The application compiles "$(SharedRoot)/./Rates.cs", and the tests name shared/Rates.cs as None. However the unread item is written, it may name the file.
        foreach (var written in new[] { "$(SharedRoot)/./Rates.cs", "$(SharedRoot)//Rates.cs", "$(SharedRoot)/Rates.cs", @"$(SharedRoot)\x\..\Rates.cs", "$(SharedRoot)/Rates.cs.", "$(Shared)", "$(Extra);Other.cs" })
        {
            var unread = written.Split(';').Select(v => DotNetOrigin.Pattern(v, "src/App", true)).First()!;
            Not(Decide(Build(none, [new("Compile", unread)]), "shared/Rates.cs", support), "The work changed shared/Rates.cs, which is in no project's folder in the copy");
            Assert.Equal(DotNetOrigin.Unread, unread);
            // And any other file: a property can hold a list, so what is written after it says nothing of what the item names.
            Not(Decide(Build(loose: [new("Compile", unread)]), "src/Support/Two.cs", support), "The work changed src/Support/Two.cs, and a file that isn't one project's own, or an item that couldn't be read");
            Not(Decide(Build(loose: [new("Compile", unread)]), "tests/App.Tests/BookingTests.cs", support, app), "The work changed tests/App.Tests/BookingTests.cs");
        }
        // With nothing unread: a source file only a None item names is compiled by nobody that can be seen.
        Not(Decide(Build(none), "shared/Rates.cs", support, app), "The work changed shared/Rates.cs, which is in no project's folder in the copy");
        Not(Decide(Build(ofApp: [new("Content", "shared/Rates.cs")]), "shared/Rates.cs", support, app), "which is in no project's folder in the copy");
        // Compiled by the application and named as None by the tests: the application's, which must have been loaded.
        Not(Decide(Build(none, ofApp: [new("Compile", "shared/Rates.cs")]), "shared/Rates.cs", support), "The work changed src/App (App.dll)");
        Assert.Equal(OriginGrade.Strict, Grade(Decide(Build(none, ofApp: [new("Compile", "shared/Rates.cs")]), "shared/Rates.cs", support, app)));

        // A test project's folder inside the application's: the application's own folder holds the file too, and builds what its folder holds.
        Not(Decide(Build(testsAt: "src/App/Tests"), "src/App/Tests/BookingTests.cs", support), "The work changed src/App (App.dll)");
        Assert.Equal(OriginGrade.Strict, Grade(Decide(Build(testsAt: "src/App/Tests"), "src/App/Tests/BookingTests.cs", support, app)));

        // A file that is no project's and no documentation: whose build it enters isn't known, whatever it is.
        foreach (var path in new[] { "Directory.Build.props", "build/Common.targets", "global.json", ".editorconfig", "web/app.js", "data/rates.json" })
            Not(Decide(Build(), path, support, app), $"The work changed {path}, which is in no project's folder in the copy");
        // A build file any project may be given is nobody's own, in a project's folder too.
        foreach (var path in new[] { "src/App/build/Common.targets", "src/App/Shared.props", "src/Support/Shared.projitems" })
            Not(Decide(Build(), path, support, app), $"The work changed {path}, and a file that isn't one project's own");
        // A file that isn't source, in a folder with projects below it (settings every project under the folder reads): theirs too.
        var below = new BuildManifest(p.Copy, [new BuiltAssembly("App.dll", false, [New], ""), new BuiltAssembly("Support.dll", false, [helper], "src/Support"), new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests")]);
        foreach (var path in new[] { ".editorconfig", "global.json", "src/nuget.config" })
            Not(Decide(below, path, app), "The work changed src/Support (Support.dll), and the test process loaded App.dll and not Support.dll");
        Assert.Equal(OriginGrade.Strict, Grade(Decide(below, ".editorconfig", app, support)));
        Assert.Equal(OriginGrade.Strict, Grade(Decide(below, "Program.cs", app)));   // source is built into the projects above it, and no other
        // Named by a project's own item, it is that project's.
        Not(Decide(Build(ofApp: [new("EmbeddedResource", "data/*.json")]), "data/rates.json", support), "The work changed src/App (App.dll)");
        Assert.Equal(OriginGrade.Strict, Grade(Decide(Build(ofApp: [new("None", "data/rates.json")]), "data/rates.json", support, app)));

        // Documentation is in doubt where an item that is built from couldn't be read; one that is only carried along (None) leaves it documentation.
        Not(Decide(Build(loose: [new("EmbeddedResource", DotNetOrigin.Unread)]), "docs/help.md", support, app), "The work changed docs/help.md");
        Not(Decide(Build(loose: [new("", DotNetOrigin.Unread)]), "src/App/README.md", support, app), "wasn't read for certain");   // the mark that leaves everything in doubt holds for the whole step, whatever changed
        Assert.Equal(OriginGrade.Strict, Grade(Decide(Build(loose: [new("None", DotNetOrigin.Unread)]), "README.md", support, app)));
    }

    /// <summary>
    /// What makes an item unread, and what else in the copy's build files leaves nothing certain: every one of them
    /// is the same "may name anything", with nothing kept of how it was written.
    /// </summary>
    [Theory]
    [InlineData("$(SharedRoot)/Rates.cs", true)]
    [InlineData("$(SharedRoot)/./Rates.cs", true)]
    [InlineData("shared/$(Kind)/Rates.cs", true)]
    [InlineData("$(MSBuildThisFileDirectory)$(Kind)/Rates.cs", true)]
    [InlineData("@(SharedFiles)", true)]
    [InlineData("../shared/x@(SharedFiles)", true)]
    [InlineData("../shared/@/@(SharedFiles)", true)]
    [InlineData("shared/%52ates.cs", true)]
    [InlineData("C:/shared/Rates.cs", true)]
    [InlineData("/shared/Rates.cs", true)]
    [InlineData("../shared/RATES~1.CS", true)]
    [InlineData("../shared/Rates.cs.", true)]
    [InlineData("../shared /Rates.cs", true)]
    [InlineData("../shared/Rates.cs::$DATA", true)]
    [InlineData("../shared/Rätes.cs", true)]
    [InlineData("../shared/**/../Rates.cs", true)]
    [InlineData("stylecop.json", false)]
    [InlineData(@"..\..\shared\Rates.cs", false)]
    [InlineData("$(MSBuildProjectDirectory)/Rates.cs", false)]
    [InlineData("$(MSBuildProjectDirectory).Shared/Rates.cs", true)]
    [InlineData("$(MSBuildProjectDirectory)Shared/Rates.cs", true)]
    [InlineData("$(MSBuildProjectDirectory)../Shared/Rates.cs", true)]
    [InlineData("$(ProjectDir)Rates.cs", true)]
    public void An_item_whose_files_cant_be_told_for_certain_is_unread_with_nothing_kept_of_how_it_was_written(string value, bool project) =>
        Assert.Equal(DotNetOrigin.Unread, DotNetOrigin.Pattern(value, "build", project));

    [Theory]
    [InlineData("../shared/Rates.cs", true, "shared/Rates.cs")]
    [InlineData(@".\\Sub//./Rates.cs", true, "build/Sub/Rates.cs")]
    [InlineData("$(MSBuildProjectDirectory)/../shared/**/*.cs", true, "shared/**/*.cs")]
    [InlineData("$(MSBuildThisFileDirectory)shared/My File-1_a.cs", false, "build/shared/My File-1_a.cs")]
    [InlineData("../node_modules/@xterm/xterm/lib/xterm.js", true, "node_modules/@xterm/xterm/lib/xterm.js")]
    [InlineData("../../outside/Rates.cs", true, null)]
    public void An_item_that_can_be_read_is_a_path_from_the_top_of_the_copy(string value, bool project, string? pattern) =>
        Assert.Equal(pattern, DotNetOrigin.Pattern(value, "build", project));

    /// <summary>
    /// What a build file can do that this doesn't follow leaves an unread mark, as an unread item does: a task that
    /// makes items, a file brought in that isn't read here, an SDK that isn't Microsoft's, and a link among the
    /// copy's folders or files, through which a path names a file somewhere else.
    /// </summary>
    [Theory]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><CreateItem Include=\"x\"><Output TaskParameter=\"Include\" ItemName=\"Compile\" /></CreateItem></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"../shared/Shared.items\" /></Project>", true)]
    [InlineData("<Project Sdk=\"Contoso.Build.Sdk/1.0.0\" />", true)]
    [InlineData("<Project><Sdk Name=\"Contoso.Build.Sdk\" Version=\"1.0.0\" /></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"..\\shared\\Shared.projitems\" Label=\"Shared\" /><Import Project=\"$(Root)/build/Common.targets\" /></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Web\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>", false)]
    public void What_a_build_file_does_that_isnt_followed_leaves_an_unread_mark(string project, bool unread)
    {
        using var copy = new TempFolder();
        Directory.CreateDirectory(Path.Combine(copy.Path, "src", "App"));
        File.WriteAllText(Path.Combine(copy.Path, "src", "App", "App.csproj"), project);
        Assert.Equal(unread, DotNetOrigin.Manifest(copy.Path).Loose!.Any(i => i.Pattern == DotNetOrigin.Unread));
    }

    [Fact]
    public void A_link_among_the_copys_folders_leaves_an_unread_mark()
    {
        using var copy = new TempFolder();
        Directory.CreateDirectory(Path.Combine(copy.Path, "src", "App"));
        Directory.CreateDirectory(Path.Combine(copy.Path, "shared"));
        File.WriteAllText(Path.Combine(copy.Path, "src", "App", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Assert.Empty(DotNetOrigin.Manifest(copy.Path).Loose!);
        try { Directory.CreateSymbolicLink(Path.Combine(copy.Path, "src", "App", "Linked"), Path.Combine(copy.Path, "shared")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows lets anybody make a junction, which is a link among folders as well.
            if (!OperatingSystem.IsWindows()) return;
            using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", Path.Combine(copy.Path, "src", "App", "Linked"), Path.Combine(copy.Path, "shared")]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            made.WaitForExit();
            Assert.Equal(0, made.ExitCode);
        }
        Assert.Contains(DotNetOrigin.Manifest(copy.Path).Loose!, i => i.Pattern == DotNetOrigin.Unread);
    }

    /// <summary>
    /// A project is passed over as the tests' own only on what identifies that project: its file sets IsTestProject
    /// or refers to Microsoft.NET.Test.Sdk, under no condition, or the runner's line names a file that is that
    /// project's and no other's. A library that refers to a test framework for its assertions is an application's,
    /// and a file the runner named doesn't speak for another project of the same name.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_project_is_the_tests_own_only_on_what_identifies_that_project(bool windows)
    {
        var p = new Place(windows);
        string helper = new('e', 64), other = new('f', 64);
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        var support = (p.TestBin(p.Copy, "Support.dll"), (string?)helper);
        var library = new BuildManifest(p.Copy,
        [
            new BuiltAssembly("Checks.dll", false, [New], "src/Checks", Mentions: true), new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
            new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests"),
        ]);
        var not = DotNetOrigin.Decide(0, library, [Host(tests, support)], [tests.Item1], 3, windows, new WorkChanged([new ChangedPath("src/Checks/Should.cs", "M")]));
        Assert.Equal(OriginGrade.Unproven, Grade(not));
        Assert.Contains("The work changed src/Checks (Checks.dll), and the test process loaded Support.dll and not Checks.dll", not.Loaded.Why);

        // Two projects that build Suite.dll: the tests, whose file the runner named, and an application in another folder.
        var ran = p.In(p.Copy, "tests/Suite/bin/Debug/net10.0/Suite.dll");
        var twice = new BuildManifest(p.Copy,
        [
            new BuiltAssembly("Suite.dll", false, [other], "src/Suite"), new BuiltAssembly("Suite.dll", false, [NewTests], "tests/Suite"),
            new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
        ]);
        StepOrigin Twice(BuildManifest build, string changed, string named) =>
            DotNetOrigin.Decide(0, build, [Host((ran, NewTests), (p.In(p.Copy, "tests/Suite/bin/Debug/net10.0/Support.dll"), helper))], [named], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));
        var application = Twice(twice, "src/Suite/Engine.cs", ran);
        Assert.True(Grade(application) == OriginGrade.Unproven, "strict: " + application.Loaded.Why);
        // Two projects of one name: the name is nobody's, whatever their builds hold, so the file the runner named identifies no test project.
        Assert.Contains("none of them had loaded a test project's build", application.Loaded.Why);
        // Nor is it the tests' own for a change to the tests: a copy that is read gives each of the two the other's builds, and one told apart by hand is credited no more.
        Assert.Equal(OriginGrade.Unproven, Grade(Twice(twice, "tests/Suite/SuiteTests.cs", ran)));
        // Named where neither project's folder is above it (one folder for every project's output): it is neither's for certain, and neither is passed over.
        var shared = p.In(p.Copy, "artifacts/bin/Suite.dll");
        var either = DotNetOrigin.Decide(0, twice, [Host((shared, NewTests), (p.In(p.Copy, "artifacts/bin/Support.dll"), helper))], [shared], 3, windows, new WorkChanged([new ChangedPath("src/Suite/Engine.cs", "M")]));
        Assert.True(Grade(either) == OriginGrade.Unproven, "strict: " + either.Loaded.Why);

        // A library with NUnit's package for its assertions, as its file reads.
        using (var copy = new TempFolder())
        {
            Directory.CreateDirectory(Path.Combine(copy.Path, "src", "Checks"));
            File.WriteAllText(Path.Combine(copy.Path, "src", "Checks", "Checks.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"NUnit\" Version=\"4.2.2\" /></ItemGroup></Project>");
            var listed = Assert.Single(DotNetOrigin.Manifest(copy.Path).Assemblies);
            Assert.Equal((false, true), (listed.Test, listed.Mentions));
        }
    }

    /// <summary>
    /// The test process is one that loaded a test project's own build, by its contents. A process that loaded an
    /// assembly whose project only mentions tests (a build tool that loaded the application, whose file names a
    /// friend) is not one, and what it loaded shows nothing of what the tests used.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_a_process_that_loaded_a_test_projects_own_build_is_a_test_process_whose_loads_count(bool windows)
    {
        var p = new Place(windows);
        string helper = new('e', 64);
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        var (app, support) = ((p.In(p.Copy, "src/App/bin/Debug/net10.0/App.dll"), (string?)New), (p.TestBin(p.Copy, "Support.dll"), (string?)helper));
        var build = new BuildManifest(p.Copy,
        [
            new BuiltAssembly("App.dll", false, [New], "src/App", [new("Compile", "shared/Rates.cs")], Mentions: true), new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
            new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests"),
        ]);
        static ProcessLoads Process(int id, params (string Path, string? Hash)[] modules) => new($"load-{id}.nettrace", [.. modules.Select(m => new LoadedModule(m.Path, m.Hash))]);
        StepOrigin Decide(string changed, params ProcessLoads[] processes) =>
            DotNetOrigin.Decide(0, build, processes, [tests.Item1], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));

        foreach (var path in new[] { "shared/Rates.cs", "src/App/Booking.cs" })
        {
            // The tests loaded the helper; a build tool, in a process of its own, loaded the application.
            var not = Decide(path, Process(100, tests, support), Process(200, app));
            Assert.True(Grade(not) == OriginGrade.Unproven, "strict: " + not.Loaded.Why);
            Assert.Equal("The work changed src/App (App.dll), and the test process loaded Support.dll and not App.dll as the copy built it: its tests ran without the code the work changed.", not.Loaded.Why);
            // The control: the application in the test process itself.
            Assert.Equal(OriginGrade.Strict, Grade(Decide(path, Process(100, tests, support, app))));
            Assert.Equal(OriginGrade.Strict, Grade(Decide(path, Process(200, app), Process(100, tests, support, app))));
        }
        // Another process of the step, whose part in it isn't known (a program the tests start), loaded an older build of the
        // application, or a file under a name that may be taken for it: the test process's own good loads don't settle
        // what the tests exercised. Not strict; and never the other way about (above: a tool's good load credits nothing).
        // (The application here is one whose file says nothing of tests, so a process that loaded it alone isn't one looked at as the tests'.)
        var older = (p.In(p.Copy, "tools/cli/App.dll"), (string?)new string('9', 64));
        var plain = new BuildManifest(p.Copy, [new BuiltAssembly("App.dll", false, [New], "src/App"), new BuiltAssembly("Support.dll", false, [helper], "src/Support"), new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests")]);
        foreach (var path in new[] { "src/App/Booking.cs", "tests/App.Tests/BookingTests.cs" })
        {
            StepOrigin Plain(string changed, params ProcessLoads[] processes) => DotNetOrigin.Decide(0, plain, processes, [tests.Item1], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));
            Assert.Equal(OriginGrade.Strict, Grade(Plain(path, Process(100, tests, support, app))));
            var other = Plain(path, Process(100, tests, support, app), Process(200, older));
            Assert.True(Grade(other) == OriginGrade.Unproven, Grade(other) + ": " + other.Loaded.Why);
            Assert.Contains("Another process of the step loaded", other.Loaded.Why);
            Assert.True(Grade(Plain(path, Process(100, tests, support, app), Process(200, (older.Item1, null)))) == OriginGrade.Unproven, "unreadable");
            // The same file as the copy built it, in that other process: nothing against the step.
            Assert.Equal(OriginGrade.Strict, Grade(Plain(path, Process(100, tests, support, app), Process(200, (older.Item1, New), support))));
        }
        if (!windows)
        {
            var alike = DotNetOrigin.Decide(0, plain, [Process(100, tests, support, app), Process(200, (p.In(p.Copy, "tools/cli/app.DLL"), New))], [tests.Item1], 3, windows, new WorkChanged([new ChangedPath("src/App/Booking.cs", "M")]));
            Assert.True(Grade(alike) == OriginGrade.Unproven, Grade(alike) + ": " + alike.Loaded.Why);
        }
        // No test process at all among those that spoke: the application and the helper as built, in a process that loaded no test project's build.
        var none = Decide("tests/App.Tests/BookingTests.cs", Process(200, app, support));
        Assert.True(Grade(none) == OriginGrade.Unproven, "strict: " + none.Loaded.Why);
        Assert.Contains("none of them had loaded a test project's build", none.Loaded.Why);
        // A file of the tests' name with contents no test project built is no test project's build: caught as the wrong code, as before.
        Assert.Equal(OriginGrade.NotCandidate, Grade(Decide("src/App/Booking.cs", Process(100, (tests.Item1, OldTests), support, app))));
    }

    /// <summary>
    /// Which project a file the runner named is the output of goes by the contents that were loaded, not by the
    /// folder the file lies in: a test project that puts its output inside an application's folder of the same
    /// assembly name leaves the application an owner of what the work changed there.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_the_runner_named_is_the_project_whose_build_was_loaded_and_not_the_one_whose_folder_it_lies_in(bool windows)
    {
        var p = new Place(windows);
        string helper = new('e', 64), other = new('f', 64);
        var twice = new BuildManifest(p.Copy,
        [
            new BuiltAssembly("Suite.dll", false, [other], "src/Suite"), new BuiltAssembly("Suite.dll", false, [NewTests], "tests/Suite"),
            new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
        ]);
        // The tests' output goes to src/Suite/out: the runner names it there, honestly, and what is loaded is the tests' build.
        var ran = p.In(p.Copy, "src/Suite/out/Suite.dll");
        StepOrigin Decide(BuildManifest build, string changed, params (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([(ran, NewTests), (p.In(p.Copy, "src/Suite/out/Support.dll"), helper), .. loaded])], [ran], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));
        var application = Decide(twice, "src/Suite/Engine.cs");
        Assert.True(Grade(application) == OriginGrade.Unproven, "strict: " + application.Loaded.Why);
        // Two projects of one name: the name is nobody's, whatever their builds hold, so the file the runner named identifies no test project.
        Assert.Contains("none of them had loaded a test project's build", application.Loaded.Why);
        // Nor for a change to the tests: with two projects of the name, what was loaded under it is credited to neither, whatever their builds hold.
        Assert.Equal(OriginGrade.Unproven, Grade(Decide(twice, "tests/Suite/SuiteTests.cs")));
        // Where the loaded contents may be either project's (both built the same), neither is passed over.
        var same = new BuildManifest(p.Copy,
        [
            new BuiltAssembly("Suite.dll", false, [NewTests], "src/Suite"), new BuiltAssembly("Suite.dll", false, [NewTests], "tests/Suite"),
            new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
        ]);
        foreach (var path in new[] { "src/Suite/Engine.cs", "tests/Suite/SuiteTests.cs" })
            Assert.True(Grade(Decide(same, path)) == OriginGrade.Unproven, path);
        // And where both builds of that name were loaded, the runner's line says which of them it tested by neither's contents:
        // neither is the tests' own for certain, so no process is known to be the tests'.
        var both = Decide(twice, "tests/Suite/SuiteTests.cs", (p.In(p.Copy, "src/Suite/bin/Suite.dll"), other));
        Assert.True(Grade(both) == OriginGrade.Unproven, "strict: " + both.Loaded.Why);
        Assert.Contains("none of them had loaded a test project's build", both.Loaded.Why);
    }

    /// <summary>
    /// A project file is read as the XML it is: how an element is written (which attribute comes first, what a
    /// condition holds, one line or several) changes nothing of the items it names.
    /// </summary>
    [Theory]
    [InlineData("<Compile Condition=\"2 > 1\" Include=\"../Support/Rates.cs\" />")]
    [InlineData("<Compile Include=\"../Support/Rates.cs\" Condition=\"2 > 1\" />")]
    [InlineData("<Compile Link='Rates.cs'\n   Condition=\"'$(A)' > '1'\"\n   Include = '..\\Support\\Rates.cs'></Compile>")]
    [InlineData("<Compile Include=\"../Support/Rates.cs\"><Link>a > b</Link></Compile>")]
    [InlineData("<Compile Include=\"&#46;&#46;/Support/Rates.cs\" />")]
    [InlineData("<Compile Include=\"../Support/Rates.cs\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\" />")]
    public void An_item_is_read_however_its_element_is_written(string item)
    {
        using var copy = new TempFolder();
        Directory.CreateDirectory(Path.Combine(copy.Path, "src", "App"));
        File.WriteAllText(Path.Combine(copy.Path, "src", "App", "App.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\">\n<ItemGroup Condition=\"3 > 2\">{item}</ItemGroup>\n<Target Name=\"T\"><ItemGroup><Compile Include=\"Gen.cs\" /></ItemGroup></Target></Project>");
        var listed = DotNetOrigin.Manifest(copy.Path);
        Assert.Equal([("Compile", "src/App/Gen.cs"), ("Compile", "src/Support/Rates.cs")], Assert.Single(listed.Assemblies).Includes!.Select(i => (i.Item, i.Pattern)).Order());
        Assert.Empty(listed.Loose!);
    }

    /// <summary>
    /// The reader's case from recorded inputs to the end: the application links a file of the helper's folder by an
    /// item written with its condition first, the work changes only that file, and the tests load only the helper.
    /// The application is an owner of the file and wasn't loaded.
    /// </summary>
    [Fact]
    public void A_file_an_application_links_from_another_projects_folder_is_the_applications_too_however_the_item_is_written()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        Write("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Condition=\"2 > 1\" Include=\"../Support/Rates.cs\" /></ItemGroup></Project>");
        Write("src/Support/Support.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"17.14.1\" /></ItemGroup></Project>");
        string helper = new('e', 64);
        var listed = DotNetOrigin.Manifest(copy.Path);
        var build = listed with { Assemblies = [.. listed.Assemblies.Select(a => a with { Hashes = [a.Name == "App.dll" ? New : a.Name == "Support.dll" ? helper : NewTests] })] };
        var tests = Path.Combine(copy.Path, "tests", "App.Tests", "bin", "App.Tests.dll");
        StepOrigin Decide(params (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([(tests, NewTests), (Path.Combine(copy.Path, "tests", "App.Tests", "bin", "Support.dll"), helper), .. loaded])], [tests], 3, null, new WorkChanged([new ChangedPath("src/Support/Rates.cs", "M")]));
        var not = Decide();
        Assert.True(Grade(not) == OriginGrade.Unproven, "strict: " + not.Loaded.Why);
        Assert.Contains("The work changed src/App (App.dll), and the test process loaded Support.dll and not App.dll", not.Loaded.Why);
        Assert.Equal(OriginGrade.Strict, Grade(Decide((Path.Combine(copy.Path, "tests", "App.Tests", "bin", "App.dll"), New))));
    }

    /// <summary>
    /// What in a build file isn't positively understood leaves the unread mark and is never passed over in silence:
    /// a file that isn't XML or isn't a project, an element MSBuild's files don't have where it stands, a task that
    /// may make or move files, and a file brought in that wasn't itself read here (one that can't be told, one outside
    /// the copy, one that isn't there, one in a folder this doesn't go into).
    /// </summary>
    [Theory]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"a.cs\"></ItemGroup></Project>", true)]
    [InlineData("<Solution><Project Path=\"src/App/App.csproj\" /></Solution>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Items><Compile Include=\"../x.cs\" /></Items></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\" BeforeTargets=\"CoreCompile\"><Exec Command=\"gen ../Support\" /></Target></Project>", false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><Copy SourceFiles=\"../Support/Rates.cs\" DestinationFolder=\"Copied\" /></Target></Project>", false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><MakeDir Directories=\"out\" /><Touch Files=\"out/stamp\" AlwaysCreate=\"true\" /><Delete Files=\"out/old.txt\" /></Target></Project>", false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><Exec Command=\"gen\" ConsoleToMSBuild=\"true\"><Output TaskParameter=\"ConsoleOutput\" ItemName=\"Compile\" /></Exec></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><Copy SourceFiles=\"a.txt\" DestinationFolder=\"b\"><Output TaskParameter=\"CopiedFiles\" PropertyName=\"Copied\" /></Copy></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><CreateItem Include=\"../Support/*.cs\" /></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><CreateProperty Value=\"x\" /></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><WriteLinesToFile File=\"Generated.cs\" Lines=\"class A {}\" /></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><GenerateSources From=\"../Support\" /></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><UsingTask TaskName=\"Copy\" AssemblyFile=\"tools/Tasks.dll\" /><Target Name=\"G\"><Copy SourceFiles=\"a.txt\" DestinationFolder=\"b\" /></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><UsingTask TaskName=\"Contoso.Build.Stamp\" AssemblyFile=\"tools/Tasks.dll\" /><Target Name=\"G\"><Copy SourceFiles=\"a.txt\" DestinationFolder=\"b\" /></Target></Project>", false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>$(MSBuildProjectName)</AssemblyName></PropertyGroup></Project>", false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName Condition=\"1 == 1\">$(msbuildprojectname)</AssemblyName></PropertyGroup></Project>", false)]
    // The spaces around a value are part of it: the assembly isn't called by the project's name alone.
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName Condition=\"1 == 1\"> $(msbuildprojectname) </AssemblyName></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName> App </AssemblyName></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>$(MSBuildProjectName)</AssemblyName><AssemblyName>Support</AssemblyName></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>$(MSBuildProjectName).Core</AssemblyName></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"G\"><Message Text=\"building\" Importance=\"high\" /><Error Condition=\"'$(A)' == ''\" Text=\"no\" /></Target></Project>", false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"$(Root)/build/Common.targets\" /></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"../../../elsewhere/Common.targets\" /></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"../../build/Missing.targets\" /></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"../../node_modules/pkg/build/Pkg.targets\" /></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"obj/Generated.props\" /></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ImportGroup><Import Project=\"../../build/*.targets\" /></ImportGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Import Condition=\"1 > 0\" Project=\"..\\..\\build\\Common.targets\" /><Import Project=\"$(MSBuildThisFileDirectory)../../build/Common.targets\" /></Project>", false)]
    [InlineData("<Project><Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk\" /><Import Sdk=\"Microsoft.NET.Sdk\" Project=\"Sdk.targets\" /></Project>", false)]
    [InlineData("<Project><Import Project=\"Sdk.props\" Sdk=\"Contoso.Build.Sdk\" /></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><ApplicationIcon>$(Art)/app.ico</ApplicationIcon></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>App</AssemblyName></PropertyGroup></Project>", false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>App</AssemblyName></PropertyGroup><PropertyGroup Condition=\"'$(Lite)' == 'true'\"><AssemblyName>Support</AssemblyName></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>Contoso.$(MSBuildProjectName)</AssemblyName></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetName>Support</TargetName></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemDefinitionGroup><Compile><Visible>false</Visible></Compile></ItemDefinitionGroup><ItemGroup><Compile Remove=\"Old/**\" /><None Update=\"a.txt\" CopyToOutputDirectory=\"Always\" /></ItemGroup><ProjectExtensions><VisualStudio /></ProjectExtensions></Project>", false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"T\" BeforeTargets=\"Build\"><MSBuild Projects=\"../Support/Support.csproj\" Properties=\"Shared=../Support\" /></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"T\" BeforeTargets=\"Build\"><CallTarget Targets=\"U\" /></Target></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile include=\"Other.cs\" Include=\"../Support/Rates.cs\" /></ItemGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"Other.cs\" Link=\"Linked.cs\" /></ItemGroup></Project>", false)]
    public void What_in_a_build_file_isnt_understood_leaves_an_unread_mark(string project, bool unread)
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        Write("src/App/App.csproj", project);
        Write("build/Common.targets", "<Project />");
        Write("node_modules/pkg/build/Pkg.targets", "<Project><ItemGroup><Compile Include=\"$(MSBuildThisFileDirectory)../../../src/Support/Rates.cs\" /></ItemGroup></Project>");
        Write("src/App/obj/Generated.props", "<Project />");
        var listed = DotNetOrigin.Manifest(copy.Path);
        Assert.Equal(unread, listed.Loose!.Any(i => i.Pattern == DotNetOrigin.Unread));
        // Whatever its file holds, the project is there to answer for its folder.
        Assert.Equal("src/App", Assert.Single(listed.Assemblies).Folder);
    }

    /// <summary>
    /// A build is its own project's by the folder it is found in only while nothing says where the compiler's output
    /// goes, and a project's assembly is called what its own file says only while no other file names it: otherwise a
    /// build of one name may be another project's, and nothing is made of where it lies.
    /// </summary>
    [Fact]
    public void A_build_is_its_projects_by_its_folder_only_while_no_build_file_moves_the_compilers_output_or_renames_an_assembly()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        const string TestsFile = "<Project Sdk=\"Microsoft.NET.Sdk\">MOVED<ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>";
        Write("src/Suite/Suite.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("tests/Suite/Suite.csproj", TestsFile.Replace("MOVED", ""));
        Write("src/Suite/obj/Debug/Suite.dll", "the application's");
        Write("src/Suite/obj/tests/Suite.dll", "the tests'");
        // What each build keeps beside its output, by its project file's name; and an older build staged beside them, which has none.
        KeepList(copy.Path, "src/Suite/obj/Debug/Suite.dll", "Suite.csproj");
        KeepList(copy.Path, "src/Suite/obj/tests/Suite.dll", "Suite.csproj");
        Write("src/Suite/obj/old/Suite.dll", "an older build, staged");
        var (application, tests) = (OriginPaths.HashOf(Path.Combine(copy.Path, "src/Suite/obj/Debug/Suite.dll"))!, OriginPaths.HashOf(Path.Combine(copy.Path, "src/Suite/obj/tests/Suite.dll"))!);
        var ran = Path.Combine(copy.Path, "src", "Suite", "bin", "Suite.dll");
        // Another test project, whose build in the same process makes it a test process, and a helper the tests lean on.
        Write("src/Support/Support.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("src/Support/obj/Support.dll", "helper");
        KeepList(copy.Path, "src/Support/obj/Support.dll", "Support.csproj");
        var support = Path.Combine(copy.Path, "src", "Support", "obj", "Support.dll");
        Write("tests/Other.Tests/Other.Tests.csproj", TestsFile.Replace("MOVED", ""));
        Write("tests/Other.Tests/obj/Other.Tests.dll", "other tests");
        KeepList(copy.Path, "tests/Other.Tests/obj/Other.Tests.dll", "Other.Tests.csproj");
        var other = Path.Combine(copy.Path, "tests", "Other.Tests", "obj", "Other.Tests.dll");
        StepOrigin Decide(BuildManifest build) => DotNetOrigin.Decide(0, build, [Host((ran, tests), (other, OriginPaths.HashOf(other)), (support, OriginPaths.HashOf(support)))], [], 3, null, new WorkChanged([new ChangedPath("src/Suite/Engine.cs", "M")]));

        // The tests' project sends what the compiler writes into the application's folder: each build may be either's, and neither is loaded as its own.
        Write("tests/Suite/Suite.csproj", TestsFile.Replace("MOVED", "<PropertyGroup><IntermediateOutputPath>../../src/Suite/obj/tests/</IntermediateOutputPath></PropertyGroup>"));
        var moved = DotNetOrigin.Manifest(copy.Path);
        var o = Decide(moved);
        Assert.True(Grade(o) != OriginGrade.Strict, "strict: " + o.Loaded.Why);
        Assert.All(moved.Assemblies.Where(a => a.Name == "Suite.dll"), a => Assert.Equal(new[] { application, tests }.Order(), a.Hashes.Order()));
        // With nothing said of where the output goes it is the same: the two projects' files are called the same, so
        // the list beside each build is either's by its name, and some way of moving a build may not be known here.
        Write("tests/Suite/Suite.csproj", TestsFile.Replace("MOVED", ""));
        var plain = DotNetOrigin.Manifest(copy.Path);
        Assert.All(plain.Assemblies.Where(a => a.Name == "Suite.dll"), a => Assert.Equal(new[] { application, tests }.Order(), a.Hashes.Order()));
        Assert.True(Grade(Decide(plain)) != OriginGrade.Strict);
        Assert.Empty(plain.Loose!);
        // The same said by a file every project reads.
        Write("Directory.Build.props", "<Project><PropertyGroup><BaseIntermediateOutputPath>$(MSBuildThisFileDirectory)obj/$(MSBuildProjectName)/</BaseIntermediateOutputPath></PropertyGroup></Project>");
        Assert.All(DotNetOrigin.Manifest(copy.Path).Assemblies.Where(a => a.Name == "Suite.dll"), a => Assert.Equal(2, a.Hashes.Count));
        // A name given by a file every project reads, or by a file of switches beside the projects: no project's name is certain.
        Write("Directory.Build.props", "<Project><PropertyGroup><AssemblyName>Suite</AssemblyName></PropertyGroup></Project>");
        Assert.Contains(DotNetOrigin.Manifest(copy.Path).Loose!, i => i.Pattern == DotNetOrigin.Unread);
        File.Delete(Path.Combine(copy.Path, "Directory.Build.props"));
        Assert.Empty(DotNetOrigin.Manifest(copy.Path).Loose!);
        Write("Directory.Build.rsp", "-p:AssemblyName=Suite\n");
        Assert.Contains(DotNetOrigin.Manifest(copy.Path).Loose!, i => i.Pattern == DotNetOrigin.Unread);
        File.Delete(Path.Combine(copy.Path, "Directory.Build.rsp"));
        // A project's ".user" file is read by that project unasked: its items are read as any shared build file's are.
        Write("src/Suite/Suite.csproj.user", "<Project><ItemGroup><Compile Include=\"$(MSBuildThisFileDirectory)../../shared/Rates.cs\" /></ItemGroup></Project>");
        Assert.Equal([("Compile", "shared/Rates.cs")], DotNetOrigin.Manifest(copy.Path).Loose!.Select(i => (i.Item, i.Pattern)));
        File.Delete(Path.Combine(copy.Path, "src/Suite/Suite.csproj.user"));

        // Another library of the same name, built by an earlier step of the check with what its compiler writes sent into
        // the application's folder: "dotnet build compat/Suite -p:IntermediateOutputPath=../../src/Suite/obj/compat/". The
        // list beside the build is its own and names it, and is called by the project file's name, which both have. The
        // tests load that library; the application was never built by them.
        Write("compat/Suite/Suite.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("src/Suite/obj/compat/Suite.dll", "the compatibility library's");
        KeepList(copy.Path, "src/Suite/obj/compat/Suite.dll", "Suite.csproj");
        var compat = OriginPaths.HashOf(Path.Combine(copy.Path, "src/Suite/obj/compat/Suite.dll"))!;
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        var test = Step("test", "tests/Other.Tests");
        StepOrigin With(BuildManifest build) => DotNetOrigin.Decide(0, build, [Host((ran, compat), (other, OriginPaths.HashOf(other)), (support, OriginPaths.HashOf(support)))], [], 3, null, new WorkChanged([new ChangedPath("src/Suite/Engine.cs", "M")]));
        // Nothing moved as far as is seen: the files are called the same, so the build is either's all the same. (The
        // control, a file's name that is one project's alone, is in the test of that rule.)
        foreach (var given in new[] { DotNetOrigin.Given(test), DotNetOrigin.Given(test, [Step("build", "compat/Suite")]), DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-c", "Release", "-o", "out")]) })
        {
            var unmoved = DotNetOrigin.Manifest(copy.Path, given: given);
            Assert.All(unmoved.Assemblies.Where(a => a.Name == "Suite.dll"), a => Assert.Contains(compat, a.Hashes));
            Assert.True(Grade(With(unmoved)) != OriginGrade.Strict);
        }
        // Moved, or possibly moved, by this command or an earlier one: a build of that name may be any project's of the name.
        foreach (var given in new[]
        {
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-p:IntermediateOutputPath=../../src/Suite/obj/compat/")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "/p:BaseIntermediateOutputPath=../../src/Suite/obj/")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "--artifacts-path", "../../src/Suite/obj")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "--artifacts-path=../../src/Suite/obj")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "--property:UseArtifactsOutput=true")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-p:MSBuildProjectExtensionsPath=../../src/Suite/obj/")]),
            DotNetOrigin.Given(test, [Step("msbuild", "compat/Suite", "-p:Configuration=Release;IntermediateOutputPath=x,y")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite"), Step("build", "@moved.rsp")]),
            DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--artifacts-path", "artifacts")),
            DotNetOrigin.Given(Step("test", "tests/Other.Tests", "-p:IntermediateOutputPath=obj/x/")),
            DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--no-build"), [Step("build", "compat/Suite", "-p:IntermediateOutputPath=../../src/Suite/obj/compat/")]),
        })
        {
            var build = DotNetOrigin.Manifest(copy.Path, given: given);
            var graded = With(build);
            Assert.True(Grade(graded) != OriginGrade.Strict, "strict: " + graded.Loaded.Why);
            if (!build.Loose!.Any(i => i.Pattern == DotNetOrigin.Unread)) Assert.All(build.Assemblies.Where(a => a.Name == "Suite.dll"), a => Assert.Contains(compat, a.Hashes));
        }
        // A list is the build's own writing to the letter: a line with a space after the path, or a path written another way, names no file.
        KeepList(copy.Path, "src/Support/obj/Support.dll", "Support.csproj", text => text.Replace("Support.dll\r\n", "Support.dll \r\n"));
        Assert.Empty(DotNetOrigin.Manifest(copy.Path).Assemblies.Single(a => a.Name == "Support.dll").Hashes);
        KeepList(copy.Path, "src/Support/obj/Support.dll", "Support.csproj", text => text.Replace(Path.DirectorySeparatorChar + "Support.dll\r\n", Path.DirectorySeparatorChar + "." + Path.DirectorySeparatorChar + "Support.dll\r\n"));
        Assert.Empty(DotNetOrigin.Manifest(copy.Path).Assemblies.Single(a => a.Name == "Support.dll").Hashes);
        KeepList(copy.Path, "src/Support/obj/Support.dll", "Support.csproj");
        Assert.Single(DotNetOrigin.Manifest(copy.Path).Assemblies.Single(a => a.Name == "Support.dll").Hashes);
    }

    /// <summary>
    /// LlamaTree's own project files, as they are in this repository: a property the project sets once for a folder
    /// outside it, items of a kind of the project's own that only a Copy task reads, and targets that copy files and
    /// say when something is missing. None of that keeps a copy from strict, with the property read from the file or
    /// given on the command line; and the application must still have been loaded.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_shape_of_this_repositorys_own_project_files_doesnt_keep_a_copy_from_strict(bool webDirGiven)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using var copy = new TempFolder();
        foreach (var path in new[] { "src/LlamaTree/LlamaTree.csproj", "tests/LlamaTree.Tests/LlamaTree.Tests.csproj" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.Copy(Path.Combine(root, path), Path.Combine(copy.Path, path));
        }
        var text = File.ReadAllText(Path.Combine(copy.Path, "src/LlamaTree/LlamaTree.csproj"));
        Assert.Contains("<WebDir>$(MSBuildProjectDirectory)", text);
        Assert.Contains("<Copy SourceFiles=\"@(XtermFiles)\"", text);
        Assert.Contains("<Error Condition=", text);

        // Given on the check's own command line, as a run on a worktree gives it: a folder outside the copy.
        var elsewhere = Path.Combine(Path.GetDirectoryName(copy.Path)!, "somebodys-checkout", "web");
        var listed = DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(new CheckStep { Executable = "dotnet", Arguments = webDirGiven ? ["test", "-p:WebDir=" + elsewhere] : ["test"] }));
        Assert.Empty(listed.Loose!);
        // A build step before the tests that was given the same folder changes nothing of it.
        var after = DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(new CheckStep { Executable = "dotnet", Arguments = webDirGiven ? ["test", "-p:WebDir=" + elsewhere] : ["test"] },
            [new CheckStep { Executable = "npm", Arguments = ["ci"] }, new CheckStep { Executable = "dotnet", Arguments = webDirGiven ? ["build", "-p:WebDir=" + elsewhere, "-c", "Debug"] : ["build"] }]));
        Assert.Empty(after.Loose!);
        Assert.Equal(listed.Assemblies.Select(a => (a.Name, string.Join('|', a.Includes!.Select(i => i.Item + "=" + i.Pattern)))), after.Assemblies.Select(a => (a.Name, string.Join('|', a.Includes!.Select(i => i.Item + "=" + i.Pattern)))));
        var (app, tests) = (listed.Assemblies.Single(a => a.Name == "LlamaTree.dll"), listed.Assemblies.Single(a => a.Name == "LlamaTree.Tests.dll"));
        Assert.Equal((false, false, true), (app.Test, app.Mentions, tests.Test));
        // Read from the file, the folder is the copy's web folder; given on the command line as well, the items name that folder's files and
        // the given one's, which lie outside the copy: whichever reached the build, nothing of the application is missed.
        Assert.Contains(new Included("MonacoFiles", "web/node_modules/monaco-editor/min/vs/**/*"), app.Includes!);
        Assert.Contains(new Included("ApplicationIcon", "src/LlamaTree/app.ico"), app.Includes!);

        var build = listed with { Assemblies = [.. listed.Assemblies.Select(a => a with { Hashes = [a.Test ? NewTests : New] })] };
        var (testsFile, appFile) = (Path.Combine(copy.Path, "tests", "LlamaTree.Tests", "bin", "LlamaTree.Tests.dll"), Path.Combine(copy.Path, "tests", "LlamaTree.Tests", "bin", "LlamaTree.dll"));
        StepOrigin Decide(string changed, params (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([(testsFile, NewTests), .. loaded])], [testsFile], 3, null, new WorkChanged([new ChangedPath(changed, "M")]));
        foreach (var path in new[] { "src/LlamaTree/Teams/Engineering/RuntimeOrigin.cs", "src/LlamaTree/LlamaTree.csproj", "tests/LlamaTree.Tests/EngineeringOriginTests.cs", "docs/teams.md" })
        {
            var strict = Decide(path, (appFile, New));
            Assert.True(Grade(strict) == OriginGrade.Strict, path + ": " + strict.Loaded.Why);
        }
        // The application not loaded as built, or a file of the page that no project builds in: not strict.
        Assert.NotEqual(OriginGrade.Strict, Grade(Decide("src/LlamaTree/Teams/Engineering/RuntimeOrigin.cs")));
        Assert.Equal(OriginGrade.NotCandidate, Grade(Decide("src/LlamaTree/Teams/Engineering/RuntimeOrigin.cs", (appFile, Old))));
        Assert.NotEqual(OriginGrade.Strict, Grade(Decide("web/src/main.ts", (appFile, New))));
    }

    private static BuildManifest Listed(string app, Func<string, bool>? given, params (string Path, string Text)[] others) => Listed(app, given == null ? null : GivenProperties.Maybe(given), others);

    private static BuildManifest Listed(string app, GivenProperties? given, params (string Path, string Text)[] others)
    {
        using var copy = new TempFolder();
        foreach (var (path, text) in others.Append(("src/App/App.csproj", app)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        return DotNetOrigin.Manifest(copy.Path, given: given);
    }

    /// <summary>
    /// A property the project's own file sets once, from its own folder by plain names, is read, and an item written
    /// through it is the path it names. One that anything else could set stays unread: set twice, in another file
    /// too, under a condition of its own, from a property that isn't settled, on the check's command line or in its
    /// environment, or where the command line isn't known.
    /// </summary>
    [Theory]
    [InlineData("<PropertyGroup><Shared>$(MSBuildProjectDirectory)\\..\\..\\shared</Shared></PropertyGroup>", "$(Shared)\\Rates.cs", "shared/Rates.cs")]
    [InlineData("<PropertyGroup><Shared Condition=\" '$(Shared)' == '' \">$(MSBuildThisFileDirectory)../../shared</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "shared/Rates.cs")]
    [InlineData("<PropertyGroup><Shared>..\\..\\shared</Shared></PropertyGroup>", "$(shared)/**/*.cs", "shared/**/*.cs")]
    [InlineData("<PropertyGroup><Root>$(MSBuildProjectDirectory)/../..</Root><Shared>$(Root)/shared</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "shared/Rates.cs")]
    [InlineData("<PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup>", "$(Shared)", "shared")]
    // Leads out of the copy: it names no file of the copy, and leaves nothing in doubt.
    [InlineData("<PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../../elsewhere</Shared></PropertyGroup>", "$(Shared)/Rates.cs", null)]
    // Not settled by the copy.
    [InlineData("<PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared</Shared><Shared>$(MSBuildProjectDirectory)/../Support</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "?")]
    [InlineData("<PropertyGroup><Shared Condition=\"'$(Configuration)' == 'Debug'\">$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "?")]
    [InlineData("<PropertyGroup Condition=\"'$(Shared)' == ''\"><Shared>$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "?")]
    [InlineData("<PropertyGroup><Shared Condition=\"'$(Other)' == ''\">$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "?")]
    [InlineData("<PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared;$(MSBuildProjectDirectory)/../Support</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "?")]
    [InlineData("<PropertyGroup><Shared>$(SolutionDir)shared</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "?")]
    [InlineData("<PropertyGroup><Shared>$(Root)/shared</Shared><Root>$(MSBuildProjectDirectory)/../..</Root></PropertyGroup>", "$(Shared)/Rates.cs", "?")]
    [InlineData("<PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup>", "$(Shared)Rates.cs", "?")]
    [InlineData("<PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup>", "x/$(Shared)/Rates.cs", "?")]
    [InlineData("<PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared/$([System.DateTime]::Now.Year)</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "?")]
    [InlineData("<PropertyGroup><OutDir>$(MSBuildProjectDirectory)/../../shared</OutDir></PropertyGroup>", "$(OutDir)/Rates.cs", "?")]
    [InlineData("<Target Name=\"T\"><PropertyGroup><Shared>$(MSBuildProjectDirectory)/../Support</Shared></PropertyGroup></Target><PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup>", "$(Shared)/Rates.cs", "?")]
    [InlineData("<Choose><When Condition=\"'$(A)' == ''\"><PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup></When></Choose>", "$(Shared)/Rates.cs", "?")]
    public void A_property_the_projects_own_file_settles_is_read_and_one_anything_else_could_set_is_not(string properties, string include, string? pattern)
    {
        var listed = Listed($"<Project Sdk=\"Microsoft.NET.Sdk\">{properties}<ItemGroup><Compile Include=\"{include}\" /></ItemGroup></Project>", _ => false);
        var app = Assert.Single(listed.Assemblies);
        if (pattern == "?") Assert.Equal([new Included("Compile", DotNetOrigin.Unread)], listed.Loose!);
        else
        {
            Assert.Empty(listed.Loose!);
            Assert.Equal(pattern == null ? [] : new[] { new Included("Compile", pattern) }, app.Includes!);
        }
    }

    [Fact]
    public void A_property_is_settled_only_where_the_command_line_and_the_environment_are_known_not_to_give_it_and_no_other_file_does()
    {
        const string App = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup><ItemGroup><Compile Include=\"$(Shared)/Rates.cs\" /></ItemGroup></Project>";
        Included[] unread = [new("Compile", DotNetOrigin.Unread)];
        Assert.Empty(Listed(App, _ => false).Loose!);
        // Where the manifest is read without the step's command line, nothing is settled.
        Assert.Equal(unread, Listed(App, (Func<string, bool>?)null).Loose!);
        Assert.Equal(unread, Listed(App, name => name.Equals("shared", StringComparison.OrdinalIgnoreCase)).Loose!);
        // Set in another build file of the copy as well, whichever: a file every project reads, a target, another project's.
        Assert.Equal(unread, Listed(App, _ => false, ("Directory.Build.props", "<Project><PropertyGroup><Shared>$(MSBuildThisFileDirectory)src/Support</Shared></PropertyGroup></Project>")).Loose!);
        Assert.Equal(unread, Listed(App, _ => false, ("build/Late.targets", "<Project><Target Name=\"T\"><PropertyGroup><SHARED>x</SHARED></PropertyGroup></Target></Project>")).Loose!);
        // A file any project reads doesn't have a project's property settled for it: read by another project, it is empty.
        var props = Listed(App, _ => false, ("build/Common.props", "<Project><ItemGroup><Compile Include=\"$(Shared)/More.cs\" /></ItemGroup></Project>"));
        Assert.Equal(unread, props.Loose!);
        Assert.Equal([new Included("Compile", "shared/Rates.cs")], Assert.Single(props.Assemblies).Includes!);

        // What the step's own command line and environment give.
        var all = DotNetOrigin.Given(new CheckStep { Executable = "dotnet", Arguments = ["test", "tests/App.Tests", "-p:WebDir=C:\\web", "/p:A=1;Shared=x", "--property:Configuration=Release"] });
        var given = all.Possibly;
        Assert.True(given("WebDir") && given("webdir") && given("Shared") && given("Configuration") && given("A"));
        Assert.False(given("Dir") || given("Other"));
        Assert.True(given("PATH"));   // an environment variable is a property too
        Assert.True(DotNetOrigin.Given(new CheckStep { Executable = "dotnet", Arguments = ["test", "@switches.rsp"] }).Possibly("Other"));   // a file of switches may give anything

        // What it gives for certain is a property written as one, with its value: nothing else on the line is.
        Assert.Equal(("C:\\web", "1", "x", "Release", null), (all.Value("webdir"), all.Value("A"), all.Value("Shared"), all.Value("Configuration"), all.Value("PATH")));
        GivenProperties Of(params string[] arguments) => DotNetOrigin.Given(new CheckStep { Executable = "dotnet", Arguments = [.. arguments] });
        Assert.Null(Of("test", "-p:Stage=a", "-p:stage=b").Value("Stage"));                              // given twice, two ways: not certain
        Assert.True(Of("test", "-p:Stage=a", "-p:stage=b").Possibly("Stage"));
        Assert.Equal((true, null), (Of("test", "--filter", "Stage=Fast").Possibly("Stage"), Of("test", "--filter", "Stage=Fast").Value("Stage")));
        Assert.Null(Of("test", "-p:Stage=a", "@more.rsp").Value("Stage"));                               // a file of switches may give it again
        Assert.Null(Of("test", "--", "-p:Stage=a").Value("Stage"));                                      // after "--" it is the tests' and not the build's
        Assert.Null(Of("vstest", "App.Tests.dll", "/p:Stage=a").Value("Stage"));                         // no build there
        Assert.Null(Of("test", "-p:Stage=a,b").Value("Stage"));                                          // a comma may begin another property
        Assert.Null(Of("test", "-p:Stage=\"a;b\"").Value("Stage"));
        Assert.Null(Of("test", "-p:Other=1;Stage").Value("Other"));
        Assert.True(Of("test", "-p:Stage=a,b").Possibly("Stage"));
        // Tests run on a build made before: what built it isn't this command, so anything may have been given it and nothing is known to have been.
        Assert.Equal((true, null), (Of("test", "--no-build", "-p:Stage=a").Possibly("Anything"), Of("test", "--no-build", "-p:Stage=a").Value("Stage")));
        Assert.Equal((true, null), (Of("test", "--NO-BUILD").Possibly("Anything"), Of("vstest", "App.Tests.dll").Value("Stage")));
        Assert.True(Of("vstest", "App.Tests.dll").Possibly("Anything"));
    }

    /// <summary>
    /// Through to the grade: a file the application compiles through a property it settles is the application's,
    /// which must have been loaded; before, the item was unread and nothing in the copy was certain.
    /// </summary>
    [Fact]
    public void A_file_compiled_through_a_settled_property_is_the_applications_and_the_copy_can_be_strict()
    {
        var listed = Listed("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Shared>$(MSBuildProjectDirectory)/../../shared</Shared></PropertyGroup><ItemGroup><Compile Include=\"$(Shared)/Rates.cs\" /></ItemGroup></Project>", _ => false,
            ("src/Support/Support.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"),
            ("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>"));
        string helper = new('e', 64);
        var build = listed with { Assemblies = [.. listed.Assemblies.Select(a => a with { Hashes = [a.Name == "App.dll" ? New : a.Name == "Support.dll" ? helper : NewTests] })] };
        var bin = Path.Combine(listed.Folder, "tests", "App.Tests", "bin");
        StepOrigin Decide(string changed, params (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([(Path.Combine(bin, "App.Tests.dll"), NewTests), (Path.Combine(bin, "Support.dll"), helper), .. loaded])], [Path.Combine(bin, "App.Tests.dll")], 3, null, new WorkChanged([new ChangedPath(changed, "M")]));
        var not = Decide("shared/Rates.cs");
        Assert.Equal(OriginGrade.Unproven, Grade(not));
        Assert.Contains("The work changed src/App (App.dll), and the test process loaded Support.dll and not App.dll", not.Loaded.Why);
        Assert.Equal(OriginGrade.Strict, Grade(Decide("shared/Rates.cs", (Path.Combine(bin, "App.dll"), New))));
        Assert.Equal(OriginGrade.Strict, Grade(Decide("src/Support/Two.cs")));
    }

    /// <summary>
    /// An item of a kind of the project's own, which nothing in the copy's build files reads but a task that makes no
    /// items (a Copy), can't build a file in: written so that it can't be read, it leaves nothing in doubt. Of a kind
    /// the build itself reads, or one that anything else in the copy refers to, it does as before.
    /// </summary>
    [Theory]
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.js\" /></ItemGroup><Target Name=\"T\" AfterTargets=\"Build\"><Copy SourceFiles=\"@(WebFiles)\" DestinationFiles=\"@(WebFiles->'$(OutDir)%(Filename)')\" Condition=\"'@(WebFiles)' != ''\" /></Target>", false)]
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.js\" /></ItemGroup><Target Name=\"T\"><Exec Command=\"pack @(WebFiles, ' ')\" /><Message Text=\"%(WebFiles.Identity)\" /></Target>", false)]
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.js\" /></ItemGroup>", true)]
    // Of a kind the build reads by itself.
    [InlineData("<ItemGroup><Content Include=\"$(Web)/lib/*.js\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><EmbeddedResource Include=\"$(Web)/lib/*.js\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><AdditionalFiles Include=\"$(Web)/lib/*.js\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><GeneratedCompileFiles Include=\"$(Web)/lib/*.cs\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><_WebFiles Include=\"$(Web)/lib/*.js\" /></ItemGroup>", true)]
    // Referred to by something else than a task that makes no items.
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /><Compile Include=\"@(WebFiles)\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /></ItemGroup><Target Name=\"T\" BeforeTargets=\"CoreCompile\"><ItemGroup><Compile Include=\"@(webfiles->'%(FullPath)')\" /></ItemGroup></Target>", true)]
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /></ItemGroup><Target Name=\"T\" Inputs=\"@(WebFiles)\" Outputs=\"x\"><Message Text=\"m\" /></Target>", true)]
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /><EmbeddedResource Include=\"a.txt\" Condition=\"'%(WebFiles.Identity)' != ''\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /></ItemGroup><PropertyGroup><Sources>@(WebFiles)</Sources></PropertyGroup>", true)]
    // Named as a kind for the compiler or an SDK to take up, with no "@(…)" about it.
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /></ItemGroup><PropertyGroup><AdditionalFileItemNames>$(AdditionalFileItemNames);WebFiles</AdditionalFileItemNames></PropertyGroup>", true)]
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /><AvailableItemName Include=\"webfiles\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /></ItemGroup><Target Name=\"T\"><Copy SourceFiles=\"@(WebFiles)\" DestinationFolder=\"Generated\"><Output TaskParameter=\"CopiedFiles\" ItemName=\"Compile\" /></Copy></Target>", true)]
    public void An_unread_item_of_a_kind_only_a_task_that_makes_no_items_reads_leaves_nothing_in_doubt(string body, bool unread)
    {
        var listed = Listed($"<Project Sdk=\"Microsoft.NET.Sdk\">{body}</Project>", _ => false);
        Assert.Equal(unread, listed.Loose!.Any(i => i.Pattern == DotNetOrigin.Unread));
    }

    [Fact]
    public void An_item_of_a_projects_own_kind_that_another_build_file_of_the_copy_reads_is_held_in_doubt_and_a_file_a_task_copies_is_the_copying_projects_too()
    {
        const string App = "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /></ItemGroup><Target Name=\"T\"><Copy SourceFiles=\"@(WebFiles)\" DestinationFolder=\"out\" /></Target></Project>";
        Assert.Empty(Listed(App, _ => false).Loose!);
        Assert.Contains(Listed(App, _ => false, ("build/Common.targets", "<Project><ItemGroup><Compile Include=\"@(WebFiles)\" /></ItemGroup></Project>")).Loose!, i => i == new Included("WebFiles", DotNetOrigin.Unread));

        // A Copy that names its files plainly: the project that copies them (into its folder, perhaps, before it compiles) is an owner of each.
        var copies = Listed("<Project Sdk=\"Microsoft.NET.Sdk\"><Target Name=\"T\" BeforeTargets=\"CoreCompile\"><Copy SourceFiles=\"..\\..\\tests\\App.Tests\\Shared.cs;$(Other)/x.cs\" DestinationFolder=\"Generated\" /></Target></Project>", _ => false,
            ("src/Support/Support.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"),
            ("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>"));
        Assert.Empty(copies.Loose!);
        string helper = new('e', 64);
        var build = copies with { Assemblies = [.. copies.Assemblies.Select(a => a with { Hashes = [a.Name == "App.dll" ? New : a.Name == "Support.dll" ? helper : NewTests] })] };
        var bin = Path.Combine(copies.Folder, "tests", "App.Tests", "bin");
        StepOrigin Decide(params (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([(Path.Combine(bin, "App.Tests.dll"), NewTests), (Path.Combine(bin, "Support.dll"), helper), .. loaded])], [Path.Combine(bin, "App.Tests.dll")], 3, null, new WorkChanged([new ChangedPath("tests/App.Tests/Shared.cs", "M")]));
        var not = Decide();
        Assert.True(Grade(not) == OriginGrade.Unproven, "strict: " + not.Loaded.Why);
        Assert.Contains("The work changed src/App (App.dll)", not.Loaded.Why);
        Assert.Equal(OriginGrade.Strict, Grade(Decide((Path.Combine(bin, "App.dll"), New))));
    }

    // The reader's copy for the sixth round: an application and a helper side by side, and a declared test project. The
    // tests load their own build and the helper's; the application is built and loaded only where a case says so.
    private static (BuildManifest Build, Func<string, (string, string?)[], StepOrigin> Decide, (string, string?) App) Siblings(string app, string? tests = null, params (string Path, string Text)[] others) =>
        Siblings(GivenProperties.Maybe(_ => false), app, tests, others);

    private static (BuildManifest Build, Func<string, (string, string?)[], StepOrigin> Decide, (string, string?) App) Siblings(GivenProperties given, string app, string? tests = null, params (string Path, string Text)[] others)
    {
        var listed = Listed(app, given, [.. others,
            ("src/Support/Support.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"),
            ("tests/App.Tests/App.Tests.csproj", tests ?? "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/App/App.csproj\" /></ItemGroup></Project>")]);
        string helper = new('e', 64);
        var build = listed with { Assemblies = [.. listed.Assemblies.Select(a => a with { Hashes = [a.Name == "App.dll" ? New : a.Name == "Support.dll" ? helper : NewTests] })] };
        var bin = Path.Combine(listed.Folder, "tests", "App.Tests", "bin");
        StepOrigin Decide(string changed, (string, string?)[] loaded) =>
            DotNetOrigin.Decide(0, build, [Host([(Path.Combine(bin, "App.Tests.dll"), NewTests), (Path.Combine(bin, "Support.dll"), helper), .. loaded])], [Path.Combine(bin, "App.Tests.dll")], 3, null, new WorkChanged([new ChangedPath(changed, "M")]));
        return (build, Decide, (Path.Combine(bin, "App.dll"), New));
    }

    /// <summary>
    /// A file a Copy task names outright is never passed over: where its path can be read, the copying project is an
    /// owner of it; where it can't (a letter outside the plain alphabet, a path from whichever project reads a shared
    /// build file), nothing in the copy is certain. Only what isn't written in the copy's files at all (a property
    /// nothing settles, a list of items) falls under what a command may read.
    /// </summary>
    [Theory]
    [InlineData("../Support/料金.cs", "src/Support/料金.cs", true)]
    [InlineData("../Support/Rates.cs.", "src/Support/Rates.cs", true)]
    [InlineData("../Support/%52ates.cs", "src/Support/Rates.cs", true)]
    [InlineData("$(MSBuildProjectDirectory)/../Support/Rätes.cs", "src/Support/Rätes.cs", true)]
    [InlineData("$(ProjectDir)../Support/料金.cs", "src/Support/料金.cs", true)]
    [InlineData("$(Stage)/Rates.cs", "src/Support/Rates.cs", true)]
    [InlineData("$(MSBuildProjectName)/../../Support/Rates.cs", "src/Support/Rates.cs", true)]
    [InlineData("$([System.IO.Path]::Combine('../Support', 'Rates.cs'))", "src/Support/Rates.cs", true)]
    [InlineData("$(Elsewhere)/$(Stage)/Rates.cs", "src/Support/Rates.cs", true)]
    [InlineData("$(Elsewhere)/Rates.cs", "src/Support/Rates.cs", false)]
    [InlineData("$(OutDir)Rates.cs", "src/Support/Rates.cs", false)]
    [InlineData("@(Staged)", "src/Support/Rates.cs", false)]
    [InlineData("@(Staged->'%(FullPath)')", "src/Support/Rates.cs", false)]
    public void A_file_a_copy_task_names_outright_is_never_passed_over_however_it_is_written(string source, string changed, bool held)
    {
        var (build, decide, app) = Siblings($"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup Condition=\"'$(OS)' == 'Windows_NT'\"><Stage>../Support</Stage></PropertyGroup><ItemGroup><Compile Include=\"obj/Stage.cs\" /><Staged Include=\"$(Elsewhere)/*.cs\" /></ItemGroup><Target Name=\"Stage\" BeforeTargets=\"CoreCompile\"><Message Text=\"@(Staged)\" /><Copy SourceFiles=\"{source}\" DestinationFiles=\"obj/Stage.cs\" /></Target></Project>");
        var o = decide(changed, []);
        if (held)
        {
            Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
            Assert.Contains(new Included(DotNetOrigin.Copied, DotNetOrigin.Unread), build.Loose!);
            // Even with the application loaded, which projects the file is built into isn't known.
            Assert.Equal(OriginGrade.Unproven, Grade(decide(changed, [app])));
        }
        else
        {
            Assert.Empty(build.Loose!);
            Assert.Equal(OriginGrade.Strict, Grade(o));   // the stated limit: what isn't written in the copy's files isn't followed
        }
    }

    [Fact]
    public void A_copy_whose_source_can_be_read_makes_the_copying_project_an_owner_and_one_in_a_shared_file_written_from_the_readers_folder_is_held_in_doubt()
    {
        var (build, decide, app) = Siblings("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"obj/Stage.cs\" /></ItemGroup><Target Name=\"Stage\" BeforeTargets=\"CoreCompile\"><Copy SourceFiles=\"../Support/Rates.cs\" DestinationFiles=\"obj/Stage.cs\" /></Target></Project>");
        Assert.Empty(build.Loose!);
        var not = decide("src/Support/Rates.cs", []);
        Assert.Equal(OriginGrade.Unproven, Grade(not));
        Assert.Contains("The work changed src/App (App.dll), and the test process loaded Support.dll and not App.dll", not.Loaded.Why);
        Assert.Equal(OriginGrade.Strict, Grade(decide("src/Support/Rates.cs", [app])));

        // "$(ProjectDir)" is the project's own folder where nothing gives it otherwise, in the copy or on the check's command line.
        foreach (var (givenToo, extra) in new[] { (false, ""), (true, ""), (false, "<PropertyGroup><ProjectDir>../Elsewhere/</ProjectDir></PropertyGroup>") })
        {
            var listed = Listed($"<Project Sdk=\"Microsoft.NET.Sdk\">{extra}<Target Name=\"Stage\" BeforeTargets=\"CoreCompile\"><Copy SourceFiles=\"$(ProjectDir)../Support/Rates.cs\" DestinationFiles=\"obj/Stage.cs\" /></Target></Project>", name => givenToo && name == "ProjectDir");
            Assert.Equal(givenToo || extra.Length > 0 ? [new Included(DotNetOrigin.Copied, DotNetOrigin.Unread)] : [], listed.Loose!);   // given or not, it is the copy's own folder that is meant: never passed over
            Assert.Equal(!givenToo && extra.Length == 0, listed.Assemblies.Any(a => a.Name == "App.dll" && a.Includes!.Contains(new Included(DotNetOrigin.Copied, "src/Support/Rates.cs"))));
        }

        // The same Copy in a targets file any project may read, its source written from the folder of whichever project reads it.
        var (shared, decideShared, _) = Siblings("<Project Sdk=\"Microsoft.NET.Sdk\" />", null, ("build/Stage.targets", "<Project><Target Name=\"Stage\" BeforeTargets=\"CoreCompile\"><Copy SourceFiles=\"../Support/Rates.cs\" DestinationFiles=\"obj/Stage.cs\" /></Target></Project>"));
        Assert.Contains(new Included(DotNetOrigin.Copied, DotNetOrigin.Unread), shared.Loose!);
        Assert.Equal(OriginGrade.Unproven, Grade(decideShared("src/Support/Rates.cs", [])));
    }

    /// <summary>
    /// A property another project gives when it refers to this one is not settled by this one's file: what a
    /// ProjectReference carries (Properties, AdditionalProperties, SetConfiguration, SetPlatform, SetTargetFramework,
    /// as attributes, as elements inside it, or as what every reference is given by default) comes before the file's
    /// own value. A list that can't be read may give any name, and settles none.
    /// </summary>
    [Theory]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" SetPlatform=\"Platform=AnyCPU;Shared=../Support\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" Properties=\"shared = ../Support\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\"><AdditionalProperties>Shared=../Support</AdditionalProperties></ProjectReference>", true)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" SetConfiguration=\"Configuration=Debug;Shared=../Support\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" SetTargetFramework=\"TargetFramework=net10.0;Shared=../Support\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" /><ProjectReference Update=\"@(ProjectReference)\" AdditionalProperties=\"Shared=../Support\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" /></ItemGroup><ItemDefinitionGroup><ProjectReference><Properties>Shared=../Support</Properties></ProjectReference></ItemDefinitionGroup><ItemGroup>", true)]
    [InlineData("<Via Include=\"../../src/App/App.csproj\" AdditionalProperties=\"Shared=../Support\" /><ProjectReference Include=\"@(Via)\" />", true)]
    [InlineData("<ProjectReference Include=\"@(Via)\" /></ItemGroup><ItemDefinitionGroup><Via><SetPlatform>Platform=x64;Shared=../Support</SetPlatform></Via></ItemDefinitionGroup><ItemGroup><Via Include=\"../../src/App/App.csproj\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" AdditionalProperties=\"$(ForApp)\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" Properties=\"Platform=$(Platform)\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" />", false)]
    [InlineData("<ProjectReference Include=\"../../src/App/App.csproj\" SetTargetFramework=\"TargetFramework=net10.0\" SetPlatform=\"Platform=AnyCPU\" ReferenceOutputAssembly=\"true\" />", false)]
    public void A_property_a_reference_to_the_project_gives_is_not_settled_by_the_projects_own_file(string reference, bool given)
    {
        var (build, decide, app) = Siblings(
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Shared Condition=\"'$(Shared)' == ''\">../Default</Shared></PropertyGroup><ItemGroup><Compile Include=\"$(Shared)/Rates.cs\" /></ItemGroup></Project>",
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" />{reference}</ItemGroup></Project>");
        // The reference sends the application to the helper's folder for the file: only the helper's file changes, and only the helper is loaded.
        var o = decide("src/Support/Rates.cs", []);
        if (given)
        {
            Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
            Assert.Contains(new Included("Compile", DotNetOrigin.Unread), build.Loose!);
            Assert.Equal(OriginGrade.Unproven, Grade(decide("src/Support/Rates.cs", [app])));
        }
        else
        {
            // Nothing gives it: the file's own value holds, and the file it names is the application's.
            Assert.Empty(build.Loose!);
            Assert.Equal(OriginGrade.Strict, Grade(o));
            Assert.Contains("The work changed src/App (App.dll)", decide("src/Default/Rates.cs", []).Loaded.Why);
            Assert.Equal(OriginGrade.Strict, Grade(decide("src/Default/Rates.cs", [app])));
        }
    }

    /// <summary>A reference that gives the project another name, another place for its output or another answer to whether it is a test project leaves that in doubt as the project's own file would.</summary>
    [Theory]
    [InlineData("AdditionalProperties=\"AssemblyName=Support\"", true, false)]
    [InlineData("Properties=\"TargetName=Support\"", true, false)]
    [InlineData("SetPlatform=\"Platform=x64;IsTestProject=true\"", false, true)]
    [InlineData("AdditionalProperties=\"$(Everything)\"", true, false)]
    [InlineData("Properties=\"ApplicationIcon=../../src/Support/app.ico\"", true, false)]
    [InlineData("Properties=\"Configuration=Debug;Extra\"", true, false)]
    [InlineData("SetTargetFramework=\"TargetFramework=net10.0\"", false, false)]
    public void A_reference_that_gives_a_project_its_name_or_its_kind_leaves_that_in_doubt(string metadata, bool marked, bool denied)
    {
        var listed = Listed("<Project Sdk=\"Microsoft.NET.Sdk\" />", _ => false,
            ("tests/App.Tests/App.Tests.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/App/App.csproj\" {metadata} /></ItemGroup></Project>"));
        Assert.Equal(marked, listed.Loose!.Any(i => i.Pattern == DotNetOrigin.Unread));
        Assert.Equal(!denied, listed.Assemblies.Single(a => a.Name == "App.Tests.dll").Test);
    }

    /// <summary>
    /// The kinds of item the build reads by itself are those Microsoft's own targets refer to, taken from the SDK's
    /// files and kept as a list: the compiler's direct inputs among them. An unread item of such a kind is never
    /// passed over, and neither is one of the copy's own kinds whose files are written outright.
    /// </summary>
    [Theory]
    [InlineData("<AddModules Include=\"../Support/料金.netmodule\" />", "src/Support/料金.netmodule")]
    [InlineData("<AddModules Include=\"$(Modules)/Rates.netmodule\" />", "src/Support/Rates.netmodule")]
    [InlineData("<FscCompilerTools Include=\"$(Tools)/fsc.dll\" />", "src/Support/fsc.dll")]
    [InlineData("<WebFiles Include=\"../Support/料金.cs\" />", "src/Support/料金.cs")]
    public void An_unread_item_the_build_reads_by_itself_or_whose_file_is_written_outright_is_never_passed_over(string item, string changed)
    {
        var (build, decide, app) = Siblings($"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{item}</ItemGroup><Target Name=\"T\"><Copy SourceFiles=\"@(WebFiles);@(AddModules);@(FscCompilerTools)\" DestinationFolder=\"out\" /></Target></Project>");
        Assert.Contains(build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        var o = decide(changed, []);
        Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
        Assert.Equal(OriginGrade.Unproven, Grade(decide(changed, [app])));
    }

    [Fact]
    public void A_readable_item_of_a_kind_the_compiler_takes_directly_is_its_projects_and_the_kept_list_holds_the_compilers_inputs()
    {
        var (build, decide, app) = Siblings("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><AddModules Include=\"../Support/Rates.netmodule\" /></ItemGroup></Project>");
        Assert.Empty(build.Loose!);
        Assert.Contains("The work changed src/App (App.dll)", decide("src/Support/Rates.netmodule", []).Loaded.Why);
        Assert.Equal(OriginGrade.Strict, Grade(decide("src/Support/Rates.netmodule", [app])));

        foreach (var kind in new[] { "Compile", "EmbeddedResource", "AdditionalFiles", "Analyzer", "EditorConfigFiles", "AddModules", "FscCompilerTools", "Reference", "ReferencePath", "Page", "Resource", "ApplicationDefinition", "Content", "None", "addmodules", "_Anything", "LinkResource", "CompileBefore" })
            Assert.True(DotNetOrigin.ReadByTheBuild(kind), kind);
        foreach (var kind in new[] { "XtermFiles", "MonacoFiles", "WebFiles", "Staged" })
            Assert.False(DotNetOrigin.ReadByTheBuild(kind), kind);
    }

    /// <summary>
    /// A kind of the copy's own is passed over only where it is used, and only in tasks that make no items. A
    /// transform of it ("@(Kind->'…')") anywhere else is a use like any other; and a kind nothing in the copy uses
    /// at all is not known to be read by nothing.
    /// </summary>
    [Theory]
    [InlineData("<Target Name=\"T\" Inputs=\"@(WebFiles->'%(FullPath)')\" Outputs=\"x\"><Message Text=\"m\" /></Target>", true)]
    [InlineData("<Target Name=\"T\"><ItemGroup><Compile Include=\"@(WebFiles->'%(FullPath)')\" /></ItemGroup></Target>", true)]
    [InlineData("<Target Name=\"T\" Returns=\"@(WebFiles -> '%(Identity)')\"><Copy SourceFiles=\"@(WebFiles)\" DestinationFolder=\"out\" /></Target>", true)]
    [InlineData("", true)]
    [InlineData("<Target Name=\"T\" Inputs=\"@(WebFiles->'%(FullPath)')\" Outputs=\"x\"><Copy SourceFiles=\"@(WebFiles)\" DestinationFolder=\"out\" /></Target>", true)]
    [InlineData("<Target Name=\"T\"><Copy SourceFiles=\"@(WebFiles->'%(FullPath)')\" DestinationFolder=\"out\" /></Target>", false)]
    public void A_kind_of_the_copys_own_is_passed_over_only_where_tasks_that_make_no_items_are_all_that_use_it(string target, bool unread)
    {
        var listed = Listed($"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><WebFiles Include=\"$(Web)/lib/*.cs\" /></ItemGroup>{target}</Project>", _ => false);
        Assert.Equal(unread, listed.Loose!.Any(i => i.Pattern == DotNetOrigin.Unread));
    }

    private static GivenProperties Command(params string[] arguments) => DotNetOrigin.Given(new CheckStep { Executable = "dotnet", Arguments = ["test", "tests/App.Tests", .. arguments] });

    /// <summary>
    /// A property the copy itself gives is the copy's, whatever the check's command line holds: where something there
    /// may give it and nothing says for certain that it does (a test filter "Stage=Fast", a variable of the
    /// environment of that name), the item written through it is held in doubt and never passed over. Where the
    /// command line gives it for certain ("-p:Stage=…"), the value it gives is what is read.
    /// </summary>
    [Fact]
    public void A_property_the_copy_gives_is_never_taken_for_one_from_outside_because_the_command_line_may_give_it()
    {
        const string Changed = "src/Support/Rates.cs";
        static string App(string name) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><{name}>../Support</{name}></PropertyGroup><ItemGroup><Compile Include=\"obj/Stage.cs\" /></ItemGroup><Target Name=\"S\" BeforeTargets=\"CoreCompile\"><Copy SourceFiles=\"$({name})/Rates.cs\" DestinationFiles=\"obj/Stage.cs\" /></Target></Project>";

        // Nothing on the command line: the project's own value holds, the application is an owner, and loading it is strict.
        var (plain, decide, app) = Siblings(Command(), App("Stage"));
        Assert.Empty(plain.Loose!);
        Assert.Contains("The work changed src/App (App.dll)", decide(Changed, []).Loaded.Why);
        Assert.Equal(OriginGrade.Unproven, Grade(decide(Changed, [])));
        Assert.Equal(OriginGrade.Strict, Grade(decide(Changed, [app])));

        // A test filter that happens to read "Stage=": it may be a property or not. The source is the copy's own, and stays.
        foreach (var arguments in new[] { new[] { "--filter", "Stage=Fast" }, ["--filter:Stage=Fast"], ["--", "Stage=Fast"], ["@more.rsp"], ["-p:Stage=a,b"] })
        {
            var (filtered, decideFiltered, _) = Siblings(Command(arguments), App("Stage"));
            var o = decideFiltered(Changed, []);
            Assert.True(Grade(o) == OriginGrade.Unproven, string.Join(' ', arguments) + " strict: " + o.Loaded.Why);
            Assert.Contains(new Included(DotNetOrigin.Copied, DotNetOrigin.Unread), filtered.Loose!);
        }
        // A variable of the environment of the same name (PATH is one on every system): the same doubt.
        var (collided, decideCollided, _) = Siblings(Command(), App("PATH"));
        Assert.True(Grade(decideCollided(Changed, [])) == OriginGrade.Unproven, "strict with PATH in the environment");
        Assert.Contains(new Included(DotNetOrigin.Copied, DotNetOrigin.Unread), collided.Loose!);

        // Given for certain, the command line's value is the one read: to the helper's folder the application is an owner, to another it isn't.
        var (toSupport, decideSupport, appToo) = Siblings(Command("-p:Stage=../Support"), App("Stage"));
        Assert.Empty(toSupport.Loose!);
        Assert.Contains("The work changed src/App (App.dll)", decideSupport(Changed, []).Loaded.Why);
        Assert.Equal(OriginGrade.Strict, Grade(decideSupport(Changed, [appToo])));
        // Given another folder, the project keeps the one its own file gives as well: which of the two reached the
        // build that was loaded isn't shown by the command line, so a file in either is the application's.
        var (elsewhere, decideElsewhere, appElsewhere) = Siblings(Command("-p:Stage=../Elsewhere"), App("Stage"));
        Assert.Empty(elsewhere.Loose!);
        Assert.Contains("The work changed src/App (App.dll)", decideElsewhere(Changed, []).Loaded.Why);
        Assert.Equal(OriginGrade.Unproven, Grade(decideElsewhere(Changed, [])));
        Assert.Equal(OriginGrade.Strict, Grade(decideElsewhere(Changed, [appElsewhere])));
        var both = elsewhere.Assemblies.Single(a => a.Name == "App.dll").Includes!;
        Assert.Contains(new Included(DotNetOrigin.Copied, "src/Support/Rates.cs"), both);
        Assert.Contains(new Included(DotNetOrigin.Copied, "src/Elsewhere/Rates.cs"), both);
        // The same where the referring project keeps the property from the projects it refers to: the application is built with its own value.
        var (kept, decideKept, appKept) = Siblings(Command("-p:Stage=../Elsewhere"), App("Stage"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><_GlobalPropertiesToRemoveFromProjectReferences>Stage</_GlobalPropertiesToRemoveFromProjectReferences></PropertyGroup><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/App/App.csproj\" /></ItemGroup></Project>");
        Assert.Empty(kept.Loose!);
        Assert.Contains("The work changed src/App (App.dll)", decideKept(Changed, []).Loaded.Why);
        Assert.Equal(OriginGrade.Unproven, Grade(decideKept(Changed, [])));
        Assert.Equal(OriginGrade.Strict, Grade(decideKept(Changed, [appKept])));
        // A property no file in the copy gives has only the value the command line gives it.
        const string Through = "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"$(Extra)/Rates.cs\" /></ItemGroup></Project>";
        var (alone, decideAlone, appAlone) = Siblings(Command("-p:Extra=../Elsewhere"), Through);
        Assert.Empty(alone.Loose!);
        Assert.Equal(OriginGrade.Strict, Grade(decideAlone(Changed, [])));
        Assert.Equal(OriginGrade.Unproven, Grade(decideAlone("src/Elsewhere/Rates.cs", [])));
        Assert.Equal(OriginGrade.Strict, Grade(decideAlone("src/Elsewhere/Rates.cs", [appAlone])));
        // Two properties given, one made from the other in the project's file: each may have reached the build or not, by itself.
        var (mixed, _, _) = Siblings(Command("-p:Stage=../Elsewhere", "-p:Deep=../Third"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Stage>../Support</Stage><Deep>$(Stage)/Deep</Deep></PropertyGroup><ItemGroup><Compile Include=\"$(Deep)/Rates.cs\" /></ItemGroup></Project>");
        Assert.Empty(mixed.Loose!);
        Assert.Equal(new[] { "src/Elsewhere/Deep/Rates.cs", "src/Support/Deep/Rates.cs", "src/Third/Rates.cs" }, mixed.Assemblies.Single(a => a.Name == "App.dll").Includes!.Select(i => i.Pattern).Order());
        // Written twice with two values, which one a build was given isn't certain.
        Assert.Null(Command("-p:Stage=../A", "-p:Stage=../B").Value("Stage"));
        Assert.Equal("../A", Command("-p:Stage=../A", "-p:stage=../A").Value("Stage"));
        // A value that can't be read is held in doubt like any other the copy's files don't settle.
        var (odd, decideOdd, _) = Siblings(Command("-p:Stage=../Sup%70ort"), App("Stage"));
        Assert.Contains(new Included(DotNetOrigin.Copied, DotNetOrigin.Unread), odd.Loose!);
        Assert.Equal(OriginGrade.Unproven, Grade(decideOdd(Changed, [])));
        // And one a reference takes away again ("GlobalPropertiesToRemove") is not certain for the project referred to.
        var (removed, _, _) = Siblings(Command("-p:Stage=../Elsewhere"), App("Stage"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/App/App.csproj\" GlobalPropertiesToRemove=\"Stage\" /></ItemGroup></Project>");
        Assert.Contains(new Included(DotNetOrigin.Copied, DotNetOrigin.Unread), removed.Loose!);
    }

    /// <summary>
    /// A path that climbs above the top of the copy names nothing in it only where it can't come back: a wildcard,
    /// or the copy's own folder by name, after the climb may lead in again, and is held in doubt.
    /// </summary>
    [Theory]
    [InlineData("<Compile Include=\"../../../*/src/Support/Rates.cs\" />", "", true)]
    [InlineData("<Compile Include=\"../../../**/Rates.cs\" />", "", true)]
    [InlineData("<Compile Include=\"$(Up)/*/src/Support/Rates.cs\" />", "<Up>../../..</Up>", true)]
    [InlineData("<Compile Include=\"$(Up)/../*/src/Support/Rates.cs\" />", "<Up>../..</Up>", true)]
    [InlineData("<Compile Include=\"../../../Other/src/Support/Rates.cs\" />", "", false)]
    [InlineData("<Compile Include=\"../../../Rates.cs\" />", "", false)]
    [InlineData("<Compile Include=\"../../../*.cs\" />", "", false)]
    [InlineData("<Compile Include=\"../../../Other/**/*.cs\" />", "", false)]
    [InlineData("<Compile Include=\"$(Up)/Other/Rates.cs\" />", "<Up>../../..</Up>", false)]
    public void A_path_that_climbs_out_of_the_copy_and_may_come_back_in_is_held_in_doubt(string item, string property, bool back)
    {
        var (build, decide, app) = Siblings(Command(), $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{property}</PropertyGroup><ItemGroup>{item}</ItemGroup></Project>");
        var o = decide("src/Support/Rates.cs", []);
        if (back)
        {
            Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
            Assert.Contains(new Included("Compile", DotNetOrigin.Unread), build.Loose!);
            Assert.Equal(OriginGrade.Unproven, Grade(decide("src/Support/Rates.cs", [app])));
        }
        else
        {
            Assert.Empty(build.Loose!);
            Assert.Equal(OriginGrade.Strict, Grade(o));
        }
    }

    [Fact]
    public void The_copys_own_folder_written_by_name_after_a_climb_is_held_in_doubt_and_a_path_inside_is_its_projects()
    {
        Assert.Equal(DotNetOrigin.Unread, DotNetOrigin.Pattern("../../../copy-1/src/Support/Rates.cs", "src/App", true, top: "copy-1"));
        Assert.Equal(DotNetOrigin.Unread, DotNetOrigin.Pattern("../../../COPY-1/src/Support/Rates.cs", "src/App", true, top: "copy-1"));
        Assert.Equal(DotNetOrigin.Unread, DotNetOrigin.Pattern("../../../../*/copy-1/src/Support/Rates.cs", "src/App", true, top: "copy-1"));
        Assert.Null(DotNetOrigin.Pattern("../../../copy-2/src/Support/Rates.cs", "src/App", true, top: "copy-1"));
        Assert.Null(DotNetOrigin.Pattern("../../../copy-1", "src/App", true, top: "copy-1"));   // the folder itself is no file in it
        Assert.Null(DotNetOrigin.Pattern("../../../../copy-1/src/Rates.cs", "src/App", true, top: "copy-1"));   // two above: a folder of that name beside the copy's parent
        // The control: the same file written from inside, read, the application's, and strict once it is loaded.
        var (build, decide, app) = Siblings(Command(), "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"../Support/Rates.cs\" /></ItemGroup></Project>");
        Assert.Empty(build.Loose!);
        Assert.Equal(OriginGrade.Unproven, Grade(decide("src/Support/Rates.cs", [])));
        Assert.Equal(OriginGrade.Strict, Grade(decide("src/Support/Rates.cs", [app])));
    }

    /// <summary>
    /// Where a reference to an assembly says the file is (HintPath), that file is the referring project's: written
    /// with the item, added to it later, or said of every reference by default. One that can't be read is held in doubt.
    /// </summary>
    [Theory]
    [InlineData("<ItemGroup><Reference Include=\"Rates\" HintPath=\"../Support/Rates.dll\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><Reference Include=\"Rates\"><HintPath>..\\Support\\Rates.dll</HintPath></Reference></ItemGroup>", true)]
    [InlineData("<ItemGroup><Reference Include=\"Rates\" /><Reference Update=\"Rates\" HintPath=\"../Support/Rates.dll\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><Reference Include=\"Rates\" /><Reference Update=\"Rates\"><HintPath>../Support/Rates.dll</HintPath></Reference></ItemGroup>", true)]
    [InlineData("<ItemDefinitionGroup><Reference><HintPath>../Support/Rates.dll</HintPath></Reference></ItemDefinitionGroup><ItemGroup><Reference Include=\"Rates\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><Lib Include=\"Rates\" HintPath=\"../Support/Rates.dll\" /><Reference Include=\"@(Lib)\" /></ItemGroup>", null)]
    [InlineData("<ItemDefinitionGroup><Reference><HintPath>../Support/%(Identity).dll</HintPath></Reference></ItemDefinitionGroup><ItemGroup><Reference Include=\"Rates\" /></ItemGroup>", null)]
    [InlineData("<ItemGroup><Reference Include=\"Rates\" HintPath=\"$(Libs)/Rates.dll\" /></ItemGroup>", null)]
    [InlineData("<ItemGroup><Reference Include=\"Rates\" /></ItemGroup>", false)]
    public void The_file_a_reference_to_an_assembly_is_said_to_be_is_the_referring_projects(string body, bool? owner)
    {
        var (build, decide, app) = Siblings(Command(), $"<Project Sdk=\"Microsoft.NET.Sdk\">{body}</Project>");
        var o = decide("src/Support/Rates.dll", []);
        if (owner == false)
        {
            Assert.Empty(build.Loose!);
            Assert.Equal(OriginGrade.Strict, Grade(o));
            return;
        }
        Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
        if (owner == true)
        {
            Assert.Empty(build.Loose!);
            Assert.Contains("The work changed src/App (App.dll)", o.Loaded.Why);
            Assert.Equal(OriginGrade.Strict, Grade(decide("src/Support/Rates.dll", [app])));
        }
        else
        {
            Assert.Contains(build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
            Assert.Equal(OriginGrade.Unproven, Grade(decide("src/Support/Rates.dll", [app])));
        }
    }

    /// <summary>
    /// A project another refers to has to be one that was read: one in a folder that isn't gone into (node_modules),
    /// one that isn't there, or one whose path can't be told may build any file in, and nothing is certain.
    /// </summary>
    [Theory]
    [InlineData("<ProjectReference Include=\"../../node_modules/Widget/Widget.csproj\" />", true)]
    [InlineData("<Via Include=\"../../node_modules/Widget/Widget.csproj\" /><ProjectReference Include=\"@(Via)\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/Missing/Missing.csproj\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/*/*.csproj\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/Sup%70ort/Support.csproj\" />", true)]
    [InlineData("<Via Include=\"Widget\" /><ProjectReference Include=\"@(Via->'../../node_modules/%(Identity)/%(Identity).csproj')\" />", true)]
    [InlineData("<Via Include=\"Support\" /><ProjectReference Include=\"@(Via->'../../src/%(Identity)/%(Identity).csproj')\" />", true)]
    [InlineData("<ProjectReference Include=\"$(Widgets)/Widget/Widget.csproj\" />", true)]
    [InlineData("<ProjectReference Include=\"../../src/Support/Support.csproj\" />", false)]
    [InlineData("<ProjectReference Include=\"..\\..\\src\\Support\\Support.csproj;../../src/App/App.csproj\" />", false)]
    public void A_project_referred_to_has_to_be_one_that_was_read(string reference, bool unread)
    {
        var (build, decide, app) = Siblings(Command(), "<Project Sdk=\"Microsoft.NET.Sdk\" />",
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/App/App.csproj\" />{reference}</ItemGroup></Project>",
            ("node_modules/Widget/Widget.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"../../src/Support/Rates.cs\" /></ItemGroup></Project>"));
        var o = decide("src/Support/Rates.cs", []);
        if (unread)
        {
            Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
            Assert.Contains(build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        }
        else
        {
            Assert.Empty(build.Loose!);
            Assert.Equal(OriginGrade.Strict, Grade(o));
        }
    }

    /// <summary>
    /// Whether a project referred to was read is asked as the copy's file system holds names: where case tells two
    /// names apart, a folder that was read doesn't stand in for one of the same letters that wasn't gone into.
    /// </summary>
    [Fact]
    public void A_folder_that_was_read_doesnt_stand_in_for_one_whose_name_differs_by_case()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        Write("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("Node_Modules/Widget/Widget.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("build/Common.props", "<Project />");
        Write("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../Node_Modules/Widget/Widget.csproj\" /></ItemGroup></Project>");
        Assert.Empty(DotNetOrigin.Manifest(copy.Path, windows: false).Loose!);   // as written on disk: read
        Assert.Empty(DotNetOrigin.Manifest(copy.Path, windows: true).Loose!);
        // Written "node_modules": where case tells names apart that is another folder, one that is never gone into.
        Write("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../node_modules/Widget/Widget.csproj\" /></ItemGroup></Project>");
        Assert.Contains(DotNetOrigin.Manifest(copy.Path, windows: false).Loose!, i => i.Pattern == DotNetOrigin.Unread);
        Assert.Empty(DotNetOrigin.Manifest(copy.Path, windows: true).Loose!);    // one folder there, and it was read
        // The same of a file brought in.
        Write("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"../../Build/Common.props\" /><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>");
        Assert.Contains(DotNetOrigin.Manifest(copy.Path, windows: false).Loose!, i => i.Pattern == DotNetOrigin.Unread);
        Assert.Empty(DotNetOrigin.Manifest(copy.Path, windows: true).Loose!);
    }

    /// <summary>
    /// A command that runs tests on a build made before, or that keeps the projects referred to from being built,
    /// says nothing of what the loaded build was given: nothing is settled, and no property is taken for one from outside.
    /// </summary>
    [Theory]
    [InlineData("-p:VSTestNoBuild=true", null)]
    [InlineData("/p:vstestnobuild=TRUE", null)]
    [InlineData("-p:NoBuild=true", null)]
    [InlineData("-p:BuildProjectReferences=false", null)]
    [InlineData("--property:Configuration=Release;BuildProjectReferences=false", null)]
    [InlineData("--no-build", null)]
    [InlineData("", "<PropertyGroup><BuildProjectReferences>false</BuildProjectReferences></PropertyGroup>")]
    [InlineData("", "<PropertyGroup Condition=\"'$(CI)' == 'true'\"><VSTestNoBuild>true</VSTestNoBuild></PropertyGroup>")]
    [InlineData("", "<ItemGroup><ProjectReference Update=\"@(ProjectReference)\" BuildReference=\"false\" /></ItemGroup>")]
    [InlineData("", "<ItemDefinitionGroup><ProjectReference><BuildReference>false</BuildReference></ProjectReference></ItemDefinitionGroup>")]
    [InlineData("", "<ItemGroup><ProjectReference Update=\"@(ProjectReference)\" Properties=\"NoBuild=true\" /></ItemGroup>")]
    public void A_command_that_may_run_on_a_build_made_before_settles_nothing(string argument, string? inTests)
    {
        const string Changed = "src/Support/Rates.cs";
        static string App(string body) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Stage>../Support</Stage></PropertyGroup>{body}</Project>";
        const string Compiled = "<ItemGroup><Compile Include=\"$(Stage)/Rates.cs\" /></ItemGroup>";
        const string Copies = "<ItemGroup><Compile Include=\"obj/Stage.cs\" /></ItemGroup><Target Name=\"S\" BeforeTargets=\"CoreCompile\"><Copy SourceFiles=\"$(Extra)/Rates.cs\" DestinationFiles=\"obj/Stage.cs\" /></Target>";
        string Tests(string? extra) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/App/App.csproj\" /></ItemGroup>{extra}</Project>";
        GivenProperties Given(bool skipping) => skipping && argument.Length > 0 ? Command(argument, "-p:Stage=../Elsewhere", "-p:Extra=../Elsewhere") : Command();

        // The build that was loaded may have been made with the project's own value, with the one given now, or with another.
        var (build, decide, app) = Siblings(Given(true), App(Compiled), Tests(inTests));
        var o = decide(Changed, []);
        Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
        Assert.Contains(new Included("Compile", DotNetOrigin.Unread), build.Loose!);
        Assert.Equal(OriginGrade.Unproven, Grade(decide(Changed, [app])));
        // And a property no file gives may have been given that build: what a Copy reads through it is not passed over.
        var (copied, decideCopied, _) = Siblings(Given(true), App(Copies), Tests(inTests));
        Assert.Contains(new Included(DotNetOrigin.Copied, DotNetOrigin.Unread), copied.Loose!);
        Assert.Equal(OriginGrade.Unproven, Grade(decideCopied(Changed, [])));

        // The controls: the same projects with a command that builds what it tests.
        var (plain, decidePlain, appPlain) = Siblings(Command(), App(Compiled), Tests(null));
        Assert.Empty(plain.Loose!);
        Assert.Equal(OriginGrade.Unproven, Grade(decidePlain(Changed, [])));
        Assert.Equal(OriginGrade.Strict, Grade(decidePlain(Changed, [appPlain])));
        var (outside, decideOutside, _) = Siblings(Command(), App(Copies), Tests(null));
        Assert.Empty(outside.Loose!);
        Assert.Equal(OriginGrade.Strict, Grade(decideOutside(Changed, [])));
    }

    /// <summary>
    /// Every file an item is said to depend on is one it may depend on: said twice under two conditions, both are
    /// the project's, whichever is written first.
    /// </summary>
    [Theory]
    [InlineData("<DependentUpon Condition=\"'$(Configuration)' == 'Release'\">Other.cs</DependentUpon><DependentUpon Condition=\"'$(Configuration)' == 'Debug'\">../Support/Rates.cs</DependentUpon>", "", true)]
    [InlineData("<DependentUpon Condition=\"'$(Configuration)' == 'Debug'\">../Support/Rates.cs</DependentUpon><DependentUpon Condition=\"'$(Configuration)' == 'Release'\">Other.cs</DependentUpon>", "", true)]
    [InlineData("<DependentUpon>Other.cs</DependentUpon>", " DependentUpon=\"../Support/Rates.cs\"", true)]
    [InlineData("<DependentUpon>../Support/Rates.cs</DependentUpon>", "", true)]
    [InlineData("<DependentUpon>Other.cs</DependentUpon><DependentUpon>$(Elsewhere)/Rates.cs</DependentUpon>", "", null)]
    [InlineData("<DependentUpon>Other.cs</DependentUpon>", "", false)]
    public void Every_file_an_item_is_said_to_depend_on_is_its_projects(string children, string attribute, bool? owner)
    {
        var (build, decide, app) = Siblings(Command(), $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><EmbeddedResource Update=\"Banner.resx\"{attribute}>{children}</EmbeddedResource></ItemGroup></Project>");
        var o = decide("src/Support/Rates.cs", []);
        if (owner == false)
        {
            Assert.Empty(build.Loose!);
            Assert.Equal(OriginGrade.Strict, Grade(o));
            return;
        }
        Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
        Assert.Equal(owner == true ? OriginGrade.Strict : OriginGrade.Unproven, Grade(decide("src/Support/Rates.cs", [app])));
        if (owner == true) Assert.Empty(build.Loose!);
        else Assert.Contains(new Included("EmbeddedResource", DotNetOrigin.Unread), build.Loose!);
    }

    // What a build keeps beside its output: the list of the files it wrote, each by its full path, the output's copy under bin among them.
    private static void KeepList(string copy, string dll, string project, Func<string, string>? written = null)
    {
        var full = Path.GetFullPath(Path.Combine(copy, dll.Replace('/', Path.DirectorySeparatorChar)));
        var (folder, name) = (Path.GetDirectoryName(full)!, Path.GetFileNameWithoutExtension(full));
        var output = folder.Replace(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar);
        string[] lines = [Path.Combine(output, name + ".dll"), Path.Combine(output, name + ".pdb"), Path.Combine(folder, project + ".AssemblyReference.cache"), Path.Combine(folder, name + ".AssemblyInfo.cs"),
            Path.Combine(folder, project + ".CoreCompileInputs.cache"), full, Path.Combine(folder, "refint", name + ".dll"), Path.Combine(folder, name + ".pdb"), Path.Combine(folder, "ref", name + ".dll")];
        var text = string.Join("\r\n", lines) + "\r\n";
        File.WriteAllText(Path.Combine(folder, project + ".FileListAbsolute.txt"), written == null ? text : written(text));
    }

    /// <summary>
    /// A build is a project's only where the build's own list of what it wrote, beside it, names that very file: with
    /// no list, an empty one, one the commit holds, one that names the file under another root or names only other
    /// files, or one copied beside an older build staged in the same obj, the file is nobody's build.
    /// </summary>
    [Fact]
    public void A_build_is_a_projects_only_where_the_builds_own_list_beside_it_names_that_very_file()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            var full = Path.Combine(copy.Path, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        const string Built = "src/App/obj/Debug/net10.0/App.dll", Staged = "src/App/obj/compat/App.dll", List = "src/App/obj/Debug/net10.0/App.csproj.FileListAbsolute.txt";
        Write("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>");
        Write("tests/App.Tests/obj/Debug/net10.0/App.Tests.dll", "the tests");
        KeepList(copy.Path, "tests/App.Tests/obj/Debug/net10.0/App.Tests.dll", "App.Tests.csproj");
        Write(Built, "the build");
        Write(Staged, "an older build, staged by a task");
        var (fresh, old) = (OriginPaths.HashOf(Path.Combine(copy.Path, Built))!, OriginPaths.HashOf(Path.Combine(copy.Path, Staged))!);
        IReadOnlyList<string> Hashes(Func<string, bool>? tracked = null) => DotNetOrigin.Manifest(copy.Path, tracked ?? (_ => false)).Assemblies.Single(a => a.Name == "App.dll").Hashes;
        var testsFile = Path.Combine(copy.Path, "tests", "App.Tests", "bin", "App.Tests.dll");
        StepOrigin Loaded(string path, string hash) => DotNetOrigin.Decide(0, DotNetOrigin.Manifest(copy.Path, _ => false),
            [new ProcessLoads("t", [new LoadedModule(testsFile, OriginPaths.HashOf(Path.Combine(copy.Path, "tests/App.Tests/obj/Debug/net10.0/App.Tests.dll"))), new LoadedModule(path, hash)])], [testsFile], 3, null, new WorkChanged([new ChangedPath("src/App/Rates.cs", "M")]));
        var bin = Path.Combine(copy.Path, "tests", "App.Tests", "bin", "App.dll");

        // No list anywhere: nothing says which of the two the compiler wrote, and neither is the application's build.
        Assert.Empty(Hashes());
        Assert.NotEqual(OriginGrade.Strict, Grade(Loaded(bin, old)));
        Assert.NotEqual(OriginGrade.Strict, Grade(Loaded(bin, fresh)));
        // An empty list, one that names only other files, one that names the file under another root: no better.
        Write(List, "");
        Assert.Empty(Hashes());
        KeepList(copy.Path, Built, "App.csproj", text => string.Join("\r\n", text.Split("\r\n").Where(line => !line.EndsWith(Path.Combine("net10.0", "App.dll")))));
        Assert.Empty(Hashes());
        KeepList(copy.Path, Built, "App.csproj", text => text.Replace(copy.Path, Path.Combine(Path.GetDirectoryName(copy.Path)!, "another-copy")));
        Assert.Empty(Hashes());
        Assert.NotEqual(OriginGrade.Strict, Grade(Loaded(bin, fresh)));
        // The build's own list, naming the file where it lies: that one is the application's, and the staged one is not.
        KeepList(copy.Path, Built, "App.csproj");
        Assert.Equal([fresh], Hashes());
        Assert.Empty(Hashes(path => path == List));   // a list the commit itself holds is no build's
        // The list copied beside the staged build names the other file, and one written for it under another project's name is not this project's.
        File.Copy(Path.Combine(copy.Path, List), Path.Combine(copy.Path, "src/App/obj/compat/App.csproj.FileListAbsolute.txt"));
        Assert.Equal([fresh], Hashes());
        KeepList(copy.Path, Staged, "Other.csproj");
        Assert.Equal([fresh], Hashes());
        // Loaded with the tests, the staged build is other contents than the application's; the build itself, from wherever a copy of it lies, is strict.
        var stale = Loaded(Path.Combine(copy.Path, Staged), old);
        Assert.Equal(OriginState.Contradicted, stale.Loaded.State);
        Assert.NotEqual(OriginGrade.Strict, Grade(stale));
        Assert.Equal(OriginGrade.Strict, Grade(Loaded(Path.Combine(copy.Path, "shadow", "App.dll"), fresh)));
    }

    /// <summary>
    /// What an earlier step of the same check gave its build counts for the tests' step too: the build that is
    /// loaded may be the one made then. A name the copy's own file gives keeps that value and gains the earlier one
    /// as one more way it may stand; a name no file gives, given otherwise before, is not taken for one from outside.
    /// </summary>
    [Fact]
    public void What_an_earlier_step_gave_its_build_counts_for_the_step_that_runs_the_tests()
    {
        const string Changed = "src/Support/Rates.cs";
        static CheckStep Step(string executable, params string[] arguments) => new() { Executable = executable, Arguments = [.. arguments] };
        static GivenProperties After(CheckStep[] earlier, params string[] test) => DotNetOrigin.Given(Step("dotnet", ["test", "tests/App.Tests", .. test]), earlier);
        const string Assigned = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Stage>../Third</Stage></PropertyGroup><ItemGroup><Compile Include=\"$(Stage)/Rates.cs\" /></ItemGroup></Project>";
        const string Unassigned = "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"$(Stage)/Rates.cs\" /></ItemGroup></Project>";
        const string Copies = "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"obj/Stage.cs\" /></ItemGroup><Target Name=\"S\" BeforeTargets=\"CoreCompile\"><Copy SourceFiles=\"$(Stage)/Rates.cs\" DestinationFiles=\"obj/Stage.cs\" /></Target></Project>";
        static string[] Files(BuildManifest build) => [.. build.Assemblies.Single(a => a.Name == "App.dll").Includes!.Select(i => i.Pattern).Order()];

        // First "dotnet build -p:Stage=../Support", then "dotnet test -p:Stage=../Elsewhere". The copy gives Stage too: all three folders may be the one built from.
        var built = new[] { Step("dotnet", "build", "-p:Stage=../Support") };
        var (three, decide, app) = Siblings(After(built, "-p:Stage=../Elsewhere"), Assigned);
        Assert.Empty(three.Loose!);
        Assert.Equal(["src/Elsewhere/Rates.cs", "src/Support/Rates.cs", "src/Third/Rates.cs"], Files(three));
        Assert.Contains("The work changed src/App (App.dll)", decide(Changed, []).Loaded.Why);
        Assert.Equal(OriginGrade.Unproven, Grade(decide(Changed, [])));
        Assert.Equal(OriginGrade.Strict, Grade(decide(Changed, [app])));
        // The same with nothing given to the tests' step.
        var (two, decideTwo, appTwo) = Siblings(After(built), Assigned);
        Assert.Equal(["src/Support/Rates.cs", "src/Third/Rates.cs"], Files(two));
        Assert.Equal(OriginGrade.Unproven, Grade(decideTwo(Changed, [])));
        Assert.Equal(OriginGrade.Strict, Grade(decideTwo(Changed, [appTwo])));

        // No file gives Stage: what the tests' step gives it no longer stands alone, and nothing is certain.
        foreach (var test in new[] { new[] { "-p:Stage=../Elsewhere" }, [] })
        {
            var (none, decideNone, appNone) = Siblings(After(built, test), Unassigned);
            Assert.Contains(new Included("Compile", DotNetOrigin.Unread), none.Loose!);
            var o = decideNone(Changed, []);
            Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
            Assert.Equal(OriginGrade.Unproven, Grade(decideNone(Changed, [appNone])));
            // Nor is what a Copy reads through it passed over as a property from outside the copy.
            var (copied, decideCopied, _) = Siblings(After(built, test), Copies);
            Assert.Contains(new Included(DotNetOrigin.Copied, DotNetOrigin.Unread), copied.Loose!);
            Assert.Equal(OriginGrade.Unproven, Grade(decideCopied(Changed, [])));
        }

        // An earlier value that can't be read, or a command that may give the name in some way of its own: in doubt, the copy's own value too.
        foreach (var before in new[] { Step("dotnet", "build", "-p:Stage=../Support,x"), Step("dotnet", "build", "@build.rsp"), Step("bash", "build.sh", "Stage=../Support"), Step("dotnet", "msbuild", "-p:Stage=../Sup%70ort") })
        {
            var (doubt, decideDoubt, appDoubt) = Siblings(After([before], "-p:Stage=../Elsewhere"), Assigned);
            Assert.True(doubt.Loose!.Contains(new Included("Compile", DotNetOrigin.Unread)), before.Executable + " " + string.Join(' ', before.Arguments));
            Assert.Equal(OriginGrade.Unproven, Grade(decideDoubt(Changed, [appDoubt])));
        }

        // The controls. No earlier step, an earlier step that gave the same value, and one that gave another name no item is written through: as without.
        foreach (var earlier in new[] { Array.Empty<CheckStep>(), [Step("dotnet", "build", "/p:stage=../Elsewhere")], [Step("npm", "ci"), Step("dotnet", "build", "-c", "Release", "-p:Version=1.2.3;Deterministic=true")] })
        {
            var (same, decideSame, appSame) = Siblings(After(earlier, "-p:Stage=../Elsewhere"), Assigned);
            Assert.Empty(same.Loose!);
            Assert.Equal(["src/Elsewhere/Rates.cs", "src/Third/Rates.cs"], Files(same));
            Assert.Equal(OriginGrade.Strict, Grade(decideSame(Changed, [])));
            var (alone, decideAlone, appAlone) = Siblings(After(earlier, "-p:Stage=../Elsewhere"), Unassigned);
            Assert.Empty(alone.Loose!);
            Assert.Equal(["src/Elsewhere/Rates.cs"], Files(alone));
            Assert.Equal(OriginGrade.Strict, Grade(decideAlone(Changed, [])));
            var (outside, decideOutside, _) = Siblings(After(earlier, "-p:Stage=../Elsewhere"), Copies);
            Assert.Empty(outside.Loose!);
            Assert.Equal(OriginGrade.Strict, Grade(decideOutside(Changed, [])));
        }
    }

    /// <summary>
    /// "$(ProjectDir)" is the project's own folder as the file's own value of any property is its value: one way it
    /// may stand, always kept; a value given for certain, now or by an earlier step, is another; and where something
    /// may give it unread, or the build may be one made before, the path through it is held in doubt. Never the
    /// project's folder alone where something could give another, and never the given value alone.
    /// </summary>
    [Fact]
    public void The_projects_own_folder_by_its_property_follows_the_rules_of_every_other_property()
    {
        const string Changed = "src/Support/Rates.cs";
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        static string App(string include) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"{include}\" /></ItemGroup></Project>";
        static string Tests(string extra, string reference = "../../src/App/App.csproj") => $"<Project Sdk=\"Microsoft.NET.Sdk\">{extra}<ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"{reference}\" /></ItemGroup></Project>";
        static string[] Files(BuildManifest build) => [.. build.Assemblies.Single(a => a.Name == "App.dll").Includes!.Select(i => i.Pattern).Order()];

        // The control: nothing gives it, and it is the project's folder.
        var (plain, decidePlain, appPlain) = Siblings(Command(), App("$(ProjectDir)../Support/Rates.cs"));
        Assert.Empty(plain.Loose!);
        Assert.Equal(["src/Support/Rates.cs"], Files(plain));
        Assert.Equal(OriginGrade.Unproven, Grade(decidePlain(Changed, [])));
        Assert.Equal(OriginGrade.Strict, Grade(decidePlain(Changed, [appPlain])));

        // First "dotnet build tests/App.Tests -p:ProjectDir=../Support/", then "dotnet test tests/App.Tests" in a test project that
        // doesn't build: what is loaded is the build made then, of ../Support/Rates.cs. Nothing is settled, the project's folder neither.
        var earlier = new[] { Step("build", "tests/App.Tests", "-p:ProjectDir=../Support/") };
        var (before, decideBefore, appBefore) = Siblings(DotNetOrigin.Given(Step("test", "tests/App.Tests"), earlier), App("$(ProjectDir)Rates.cs"),
            Tests("<PropertyGroup><VSTestNoBuild>true</VSTestNoBuild></PropertyGroup>"));
        var o = decideBefore(Changed, []);
        Assert.True(Grade(o) == OriginGrade.Unproven, "strict: " + o.Loaded.Why);
        Assert.Contains(new Included("Compile", DotNetOrigin.Unread), before.Loose!);
        Assert.Equal(OriginGrade.Unproven, Grade(decideBefore(Changed, [appBefore])));
        // With a test project that builds, the earlier value is one more way: the application's own folder and the one given then.
        var (either, decideEither, appEither) = Siblings(DotNetOrigin.Given(Step("test", "tests/App.Tests"), earlier), App("$(ProjectDir)Rates.cs"));
        Assert.Empty(either.Loose!);
        Assert.Equal(["src/App/Rates.cs", "src/Support/Rates.cs"], Files(either));
        Assert.Contains("The work changed src/App (App.dll)", decideEither(Changed, []).Loaded.Why);
        Assert.Equal(OriginGrade.Strict, Grade(decideEither(Changed, [appEither])));

        // "-p:ProjectDir=Elsewhere" on the tests' command, and the referring project keeps it from the projects it refers to: the
        // application has its own folder again. Both ways are read, whatever keeps the property or doesn't.
        foreach (var extra in new[] { "<PropertyGroup><_GlobalPropertiesToRemoveFromProjectReferences>ProjectDir</_GlobalPropertiesToRemoveFromProjectReferences></PropertyGroup>", "" })
        {
            var (given, decideGiven, appGiven) = Siblings(Command("-p:ProjectDir=Elsewhere"), App("$(ProjectDir)/../Support/Rates.cs"), Tests(extra));
            Assert.Empty(given.Loose!);
            Assert.Equal(["src/App/Support/Rates.cs", "src/Support/Rates.cs"], Files(given));
            Assert.Contains("The work changed src/App (App.dll)", decideGiven(Changed, []).Loaded.Why);
            Assert.Equal(OriginGrade.Unproven, Grade(decideGiven(Changed, [])));
            Assert.Equal(OriginGrade.Strict, Grade(decideGiven(Changed, [appGiven])));
        }
        // Something that may give it, read no further: in doubt.
        foreach (var given in new[] { Command("--filter", "ProjectDir=x"), DotNetOrigin.Given(Step("test", "tests/App.Tests"), [Step("build", "@build.rsp")]), DotNetOrigin.Given(Step("test", "tests/App.Tests", "--no-build"), []) })
            Assert.Contains(new Included("Compile", DotNetOrigin.Unread), Siblings(given, App("$(ProjectDir)../Support/Rates.cs")).Build.Loose!);

        // A value that doesn't end with a separator is no folder for what is written straight after it; one that does is, a property of the project's own file as well.
        Assert.Contains(new Included("Compile", DotNetOrigin.Unread), Siblings(Command("-p:ProjectDir=../Support"), App("$(ProjectDir)Rates.cs")).Build.Loose!);
        Assert.Equal(["src/App/Rates.cs", "src/Support/Rates.cs"], Files(Siblings(Command("-p:ProjectDir=../Support/"), App("$(ProjectDir)Rates.cs")).Build));
        const string Shared = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Shared>{0}</Shared></PropertyGroup><ItemGroup><Compile Include=\"$(Shared)Rates.cs\" /></ItemGroup></Project>";
        Assert.Equal(["src/Support/Rates.cs"], Files(Siblings(Command(), string.Format(Shared, "../Support/")).Build));
        Assert.Contains(new Included("Compile", DotNetOrigin.Unread), Siblings(Command(), string.Format(Shared, "../Support")).Build.Loose!);
        // In a property of the project's file it is still empty when the line is read (Microsoft's build files give it after): nothing is made of it there.
        Assert.Contains(new Included("Compile", DotNetOrigin.Unread), Siblings(Command(), string.Format(Shared, "$(ProjectDir)/../Support/")).Build.Loose!);

        // A project referred to through it is found the same way: by the project's folder where nothing else may hold, and by each way where more than one may.
        const string Through = "$(ProjectDir)../../src/App/App.csproj";
        Assert.Empty(Siblings(Command(), App("Rates.cs"), Tests("", Through)).Build.Loose!);
        Assert.Contains(Siblings(Command("-p:ProjectDir=Elsewhere"), App("Rates.cs"), Tests("", Through)).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);   // the given one leads to no project that was read
        Assert.Contains(Siblings(DotNetOrigin.Given(Step("test", "tests/App.Tests"), earlier), App("Rates.cs"), Tests("<PropertyGroup><VSTestNoBuild>true</VSTestNoBuild></PropertyGroup>", Through)).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
    }

    /// <summary>
    /// The list a build keeps of what it wrote is called by its project file's name, which nothing can give it
    /// otherwise; so wherever a build was sent, by a way that is known here or one that isn't, the only projects it
    /// can be mistaken for are those whose files are called the same. Where two projects' files share a name, a build
    /// with a list of that name is either's, and neither is shown loaded as its own; a project whose file's name is
    /// its alone is credited as before.
    /// </summary>
    [Fact]
    public void A_build_is_one_projects_alone_only_where_no_other_projects_file_is_called_the_same()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        const string Library = "<Project Sdk=\"Microsoft.NET.Sdk\" />";
        Write("src/Suite/Suite.csproj", Library);
        Write("compat/Suite/Suite.csproj", Library);
        Write("src/Support/Support.csproj", Library);
        Write("tests/Other.Tests/Other.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/Suite/Suite.csproj\" /></ItemGroup></Project>");
        // The compatibility library's build, where "dotnet build compat/Suite -p:FileBasedAppArtifactsPath=../../src/Suite" puts
        // it (SDK 11.0.101), or "-p:Configuration=../../../src/Suite/obj/compat": in the application's obj, with the build's own list beside it.
        foreach (var built in new[] { "src/Suite/obj/debug/Suite.dll", "src/Suite/obj/compat/net11.0/Suite.dll" })
        {
            Write(built, "the compatibility library's, at " + built);
            KeepList(copy.Path, built, "Suite.csproj");
        }
        Write("src/Support/obj/Support.dll", "helper");
        KeepList(copy.Path, "src/Support/obj/Support.dll", "Support.csproj");
        Write("tests/Other.Tests/obj/Other.Tests.dll", "other tests");
        KeepList(copy.Path, "tests/Other.Tests/obj/Other.Tests.dll", "Other.Tests.csproj");
        string Hash(string path) => OriginPaths.HashOf(Path.Combine(copy.Path, path))!;
        var (ran, other, support) = (Path.Combine(copy.Path, "src", "Suite", "bin", "debug", "Suite.dll"), Path.Combine(copy.Path, "tests", "Other.Tests", "obj", "Other.Tests.dll"), Path.Combine(copy.Path, "src", "Support", "obj", "Support.dll"));
        StepOrigin With(BuildManifest build, string built) => DotNetOrigin.Decide(0, build, [Host((ran, Hash(built)), (other, Hash("tests/Other.Tests/obj/Other.Tests.dll")), (support, Hash("src/Support/obj/Support.dll")))], [], 3, null,
            new WorkChanged([new ChangedPath("src/Suite/Engine.cs", "M")]));
        var test = Step("test", "tests/Other.Tests");
        var moving = new[]
        {
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-p:FileBasedAppArtifactsPath=../../src/Suite")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-p:Configuration=../../../src/Suite/obj/compat")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-c", "../../../src/Suite/obj/compat")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "--configuration=../../../src/Suite/obj/compat")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-p:PlatformName=../../src/Suite/obj/x")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-p:_PlatformToAppendToOutputPath=../../../src/Suite/obj/x/")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-f", "../x")]),
            DotNetOrigin.Given(Step("test", "tests/Other.Tests", "-p:Platform=..\\x")),
        };
        var still = new[]
        {
            DotNetOrigin.Given(test), DotNetOrigin.Given(test, [Step("build", "compat/Suite")]), DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-c", "Debug")]),
            DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-c", "Release", "-o", "out")]), DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--configuration", "Release", "-f", "net10.0", "-p:Platform=x64")),
        };
        // Each of those is seen for what it is, and the ordinary ones aren't taken for it.
        Assert.All(moving, given => Assert.True(given.Redirects));
        Assert.All(still, given => Assert.False(given.Redirects));
        // Two projects whose files are called the same: the build is either's whatever was given, with nothing at all given too, and nothing is strict.
        foreach (var given in moving.Concat(still).Append(GivenProperties.Maybe(_ => false)).Append(null))
            foreach (var built in new[] { "src/Suite/obj/debug/Suite.dll", "src/Suite/obj/compat/net11.0/Suite.dll" })
            {
                var build = DotNetOrigin.Manifest(copy.Path, given: given);
                Assert.Empty(build.Loose!);
                Assert.All(build.Assemblies.Where(a => a.Name == "Suite.dll"), a => Assert.Contains(Hash(built), a.Hashes));
                var o = With(build, built);
                Assert.True(Grade(o) != OriginGrade.Strict, "strict: " + o.Loaded.Why);
            }
        // The control: the other library builds an assembly of another name. Nothing it builds is called Suite.dll, so
        // each build of that name is the application's alone, moved or not. (Called the same by another file's name,
        // it would still be either's: that is the test of assemblies of one name.)
        File.Delete(Path.Combine(copy.Path, "compat/Suite/Suite.csproj"));
        Write("compat/Suite/Compat.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>Compat</AssemblyName></PropertyGroup></Project>");
        // The tests' project refers to the application's project (a reference to its output as a file would be a file of the name like another); its output, copied to bin.
        Write("src/Suite/bin/debug/Suite.dll", "the compatibility library's, at src/Suite/obj/debug/Suite.dll");
        foreach (var given in still.Concat(moving))
        {
            var build = DotNetOrigin.Manifest(copy.Path, given: given);
            Assert.Empty(build.Loose!);
            Assert.Empty(build.Assemblies.Single(a => a.Folder == "compat/Suite").Hashes);
            Assert.Equal(OriginGrade.Strict, Grade(With(build, "src/Suite/obj/debug/Suite.dll")));
        }
        // A property can call the list something else ("CleanFile", Microsoft.Common.CurrentVersion.targets): given by a
        // build file or a command line, no list says whose a build is, and everything is in doubt.
        Assert.Contains(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test, [Step("build", "compat/Suite", "-p:CleanFile=Suite.csproj.FileListAbsolute.txt")])).Loose!, i => i.Pattern == DotNetOrigin.Unread);
        Assert.Contains(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--filter", "CleanFile=x"))).Loose!, i => i.Pattern == DotNetOrigin.Unread);
        Write("compat/Suite/Compat.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>Compat</AssemblyName><CleanFile>Suite.csproj.FileListAbsolute.txt</CleanFile></PropertyGroup></Project>");
        Assert.Contains(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test)).Loose!, i => i.Pattern == DotNetOrigin.Unread);
    }

    /// <summary>
    /// A build's list says where the build wrote, not whose contents lie there now: any project can send a copy of
    /// its output to any folder, and one whose assembly is called the same writes over the other's file. So where two
    /// projects in the copy build an assembly of one name, whatever their files are called, a build of that name is
    /// any of theirs and none is shown loaded as its own. A project whose assembly's name is its alone is credited
    /// as before, unless a build file names a file called like it from outside the project's folder.
    /// </summary>
    [Fact]
    public void A_build_is_one_projects_alone_only_where_no_other_project_builds_an_assembly_of_that_name()
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        const string Library = "<Project Sdk=\"Microsoft.NET.Sdk\" />";
        static string Called(string name) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>{name}</AssemblyName></PropertyGroup></Project>";
        const string Built = "src/Suite/obj/Debug/net11.0/Suite.dll";
        Write("src/Suite/Suite.csproj", Library);
        Write("compat/Suite/Compat.csproj", Called("Suite"));
        Write("src/Support/Support.csproj", Library);
        Write("tests/Other.Tests/Other.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/Suite/Suite.csproj\" /></ItemGroup></Project>");
        // "dotnet build src/Suite/Suite.csproj" wrote the application's build and its list; then "dotnet build
        // compat/Suite/Compat.csproj -p:IntermediateOutputPath=intermediate/ -p:OutDir=../../src/Suite/obj/Debug/net11.0/"
        // copied the other library's output over it. The application's list is still its own and still names the path.
        Write(Built, "the compatibility library's");
        KeepList(copy.Path, Built, "Suite.csproj");
        Write("compat/Suite/intermediate/Suite.dll", "the compatibility library's");
        Write("src/Support/obj/Support.dll", "helper");
        KeepList(copy.Path, "src/Support/obj/Support.dll", "Support.csproj");
        Write("tests/Other.Tests/obj/Other.Tests.dll", "other tests");
        KeepList(copy.Path, "tests/Other.Tests/obj/Other.Tests.dll", "Other.Tests.csproj");
        string Hash(string path) => OriginPaths.HashOf(Path.Combine(copy.Path, path))!;
        var (ran, other, support) = (Path.Combine(copy.Path, "tests", "Other.Tests", "bin", "Suite.dll"), Path.Combine(copy.Path, "tests", "Other.Tests", "obj", "Other.Tests.dll"), Path.Combine(copy.Path, "src", "Support", "obj", "Support.dll"));
        StepOrigin With(BuildManifest build) => DotNetOrigin.Decide(0, build, [Host((ran, Hash(Built)), (other, Hash("tests/Other.Tests/obj/Other.Tests.dll")), (support, Hash("src/Support/obj/Support.dll")))], [], 3, null,
            new WorkChanged([new ChangedPath("src/Suite/Engine.cs", "M")]));
        var test = Step("test", "tests/Other.Tests");
        var givens = new[]
        {
            DotNetOrigin.Given(test, [Step("build", "src/Suite/Suite.csproj"), Step("build", "compat/Suite/Compat.csproj", "-p:IntermediateOutputPath=intermediate/", "-p:OutDir=../../src/Suite/obj/Debug/net11.0/")]),
            // The same with the copy sent to a folder of its own, and with nothing seen of how either was built: which it was isn't shown.
            DotNetOrigin.Given(test, [Step("build", "src/Suite/Suite.csproj"), Step("build", "compat/Suite/Compat.csproj", "-o", "out")]),
            DotNetOrigin.Given(test), null,
        };
        foreach (var given in givens)
        {
            var build = DotNetOrigin.Manifest(copy.Path, given: given);
            Assert.All(build.Assemblies.Where(a => a.Name == "Suite.dll"), a => Assert.Contains(Hash(Built), a.Hashes));
            var o = With(build);
            Assert.True(Grade(o) != OriginGrade.Strict, "strict: " + o.Loaded.Why);
        }
        // A test project whose assembly is called like the application's makes nothing looser. The runner names the file
        // of that name as what it tested, and no other test assembly is loaded: what was loaded under the name is two
        // projects' build, so the file identifies neither as the tests' own, and no process is known to have run the tests.
        Write("compat/Suite/Compat.csproj", Called("Suite"));
        StepOrigin Named(BuildManifest build, params (string, string?)[] loaded) => DotNetOrigin.Decide(0, build, [Host(loaded)], [loaded[0].Item1], 3, null, new WorkChanged([new ChangedPath("src/Suite/Engine.cs", "M")]));
        var shared = Named(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test)), (ran, Hash(Built)), (support, Hash("src/Support/obj/Support.dll")));
        Assert.True(Grade(shared) != OriginGrade.Strict, "strict: " + shared.Loaded.Why);
        Assert.Contains("none of them had loaded a test project's build", shared.Loaded.Why);
        // The control for that: called by a name of its own, the file the runner names is that project's build and no
        // other's, the process that loaded it ran the tests, and the application it loaded is shown.
        Write("compat/Suite/Compat.csproj", Called("Compat"));
        Write("compat/Suite/obj/Compat.dll", "the tests, by another name");
        KeepList(copy.Path, "compat/Suite/obj/Compat.dll", "Compat.csproj");
        var apart = Named(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test)), (Path.Combine(copy.Path, "compat", "Suite", "bin", "Compat.dll"), Hash("compat/Suite/obj/Compat.dll")), (ran, Hash(Built)), (support, Hash("src/Support/obj/Support.dll")));
        Assert.Equal(OriginGrade.Strict, Grade(apart));
        File.Delete(Path.Combine(copy.Path, "compat/Suite/obj/Compat.dll"));
        // The control: two libraries whose assemblies are called differently. Nothing the other builds is called Suite.dll,
        // and the application's build is its own, with the same commands before it.
        Write("compat/Suite/Compat.csproj", Called("Compat"));
        foreach (var given in givens.Take(3))
        {
            var build = DotNetOrigin.Manifest(copy.Path, given: given);
            Assert.Empty(build.Loose!);
            Assert.Equal([Hash(Built)], build.Assemblies.Single(a => a.Folder == "src/Suite").Hashes);
            Assert.Empty(build.Assemblies.Single(a => a.Folder == "compat/Suite").Hashes);
            Assert.Equal(OriginGrade.Strict, Grade(With(build)));
        }
        // But a file called like the application's assembly that a build file names from outside the application's
        // folder (a prebuilt Suite.dll another project refers to, which its build copies wherever its output goes)
        // is one more thing that may lie where the application's build is expected: in doubt.
        const string Refers = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>Compat</AssemblyName></PropertyGroup><ItemGroup><Reference Include=\"Suite\"><HintPath>{0}</HintPath></Reference></ItemGroup></Project>";
        static bool Doubted(BuildManifest build) => build.Assemblies.Single(a => a.Folder == "src/Suite").Uncertain != null;
        Write("compat/Suite/Compat.csproj", string.Format(Refers, "../../prebuilt/Suite.dll"));
        Assert.True(Doubted(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test))));
        Assert.True(Grade(With(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test)))) != OriginGrade.Strict);
        Write("prebuilt/Suite.dll", "prebuilt");
        Write("compat/Suite/Compat.csproj", string.Format(Refers, "../../prebuilt/*.dll").Replace("Reference", "Content").Replace("<HintPath>", "<Link>").Replace("</HintPath>", "</Link>").Replace("Include=\"Suite\"", "Include=\"../../prebuilt/*.dll\""));
        Assert.True(Doubted(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test))));
        File.Delete(Path.Combine(copy.Path, "prebuilt/Suite.dll"));
        Assert.False(Doubted(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test))));   // the pattern takes in no such file now
        // The application's own untracked output, referred to as a file, is a file of the name like another (what lies
        // at the listed path may have been copied from it): in doubt. Referred to as a project, nothing is.
        Write("src/Suite/bin/Debug/net11.0/Suite.dll", "the compatibility library's");
        Write("compat/Suite/Compat.csproj", string.Format(Refers, "../../src/Suite/bin/Debug/net11.0/Suite.dll"));
        Assert.True(Doubted(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test))));
        Assert.True(Grade(With(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test)))) != OriginGrade.Strict);
        Write("compat/Suite/Compat.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>Compat</AssemblyName></PropertyGroup><ItemGroup><ProjectReference Include=\"../../src/Suite/Suite.csproj\" /></ItemGroup></Project>");
        Assert.False(Doubted(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test))));
        Assert.Empty(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test)).Loose!);
        Assert.Equal(OriginGrade.Strict, Grade(With(DotNetOrigin.Manifest(copy.Path, given: DotNetOrigin.Given(test)))));
    }

    /// <summary>
    /// Whatever in the copy can be seen to put a file called like a project's assembly into a build's output, other
    /// than the project's own compiling, leaves that project's builds uncertain: a file of that name the commit
    /// holds, an item that names one (wherever it lies), an item renamed to it as it is copied, a Copy task whose
    /// destination is called so. Where the output goes can be changed by any command line, so only the name is asked.
    /// A change to such a project is not strict. Copies of other files, a library of another name, a reference to the
    /// project and one to its own untracked output change nothing.
    /// </summary>
    [Theory]
    // A reference to an older Suite.dll the commit holds under the application's own folder, which the referring
    // project's build copies wherever its output goes: named outright, by a pattern, and by a project at the top of the copy.
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><Reference Include=\"Suite\"><HintPath>../../src/Suite/lib/Suite.dll</HintPath><Private>true</Private></Reference></ItemGroup>", true, true)]
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><Content Include=\"../../src/Suite/lib/*.dll\" CopyToOutputDirectory=\"Always\" /></ItemGroup>", true, true)]
    [InlineData("Compat.csproj", "<ItemGroup><Reference Include=\"Suite\"><HintPath>src/Suite/lib/Suite.dll</HintPath></Reference></ItemGroup>", true, true)]
    [InlineData("Compat.csproj", "<ItemGroup><None Include=\"src/**/lib/*\" CopyToOutputDirectory=\"PreserveNewest\" /></ItemGroup>", true, true)]
    // The file alone, with nothing that names it: some pattern not read here, or a default, may carry it.
    [InlineData("compat/Suite/Compat.csproj", "", true, true)]
    // The same file untracked and named: it is not the build the application's list names.
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><Reference Include=\"Suite\"><HintPath>../../src/Suite/lib/Suite.dll</HintPath></Reference></ItemGroup>", false, true)]
    // One outside the copy, named outright.
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><Reference Include=\"Suite\"><HintPath>../../../elsewhere/Suite.dll</HintPath></Reference></ItemGroup>", false, true)]
    // Another file, called Suite.dll as it is copied.
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><Content Include=\"fixtures/Legacy.dll\" CopyToOutputDirectory=\"Always\" TargetPath=\"Suite.dll\" /></ItemGroup>", false, true)]
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><None Include=\"fixtures/Legacy.dll\" CopyToOutputDirectory=\"Always\"><Link>sub\\Suite.dll</Link></None></ItemGroup>", false, true)]
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><Content Include=\"fixtures/Legacy.dll\" CopyToOutputDirectory=\"Always\" TargetPath=\"$(Where)/suite.DLL\" /></ItemGroup>", false, true)]
    // A Copy after the build: to a file called so, into a folder from a file called so, and to a file called so in a folder a property names.
    [InlineData("compat/Suite/Compat.csproj", "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"fixtures/Legacy.dll\" DestinationFiles=\"../../src/Suite/obj/Debug/net11.0/Suite.dll\" /></Target>", false, true)]
    [InlineData("compat/Suite/Compat.csproj", "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"fixtures/Suite.dll\" DestinationFolder=\"../../src/Suite/obj/Debug/net11.0/\" /></Target>", false, true)]
    [InlineData("compat/Suite/Compat.csproj", "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"fixtures/Legacy.dll\" DestinationFiles=\"$(OutDir)Suite.dll\" /></Target>", false, true)]
    // The list a build keeps, by its name: one delivered is no build's own writing.
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><Content Include=\"fixtures/list.txt\" CopyToOutputDirectory=\"Always\" TargetPath=\"Suite.csproj.FileListAbsolute.txt\" /></ItemGroup>", false, true)]
    // The controls. A library of another name and nothing else; copies of other files, renamed or not, by items and by Copy tasks;
    // and a reference to the project. (A reference to the project's output as a file is a file of the name like another: below.)
    [InlineData("compat/Suite/Compat.csproj", "", false, false)]
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><Assets Include=\"assets/**\" /><Content Include=\"assets/logo.png\" CopyToOutputDirectory=\"Always\" Link=\"img\\%(Filename)%(Extension)\" /><None Include=\"fixtures/Legacy.dll\" CopyToOutputDirectory=\"Always\" TargetPath=\"lib/Legacy.dll\" /></ItemGroup>"
        + "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"assets/app.js\" DestinationFolder=\"$(OutDir)web\" /><Copy SourceFiles=\"@(Assets)\" DestinationFiles=\"@(Assets->'$(OutDir)%(RecursiveDir)%(Filename)%(Extension)')\" /><Copy SourceFiles=\"fixtures/Legacy.dll\" DestinationFiles=\"$(OutDir)Old.dll\" /></Target>", false, false)]
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><ProjectReference Include=\"../../src/Suite/Suite.csproj\" /></ItemGroup>", false, false)]
    [InlineData("compat/Suite/Compat.csproj", "<ItemGroup><Reference Include=\"Suite\"><HintPath>../../src/Suite/bin/Debug/net11.0/Suite.dll</HintPath></Reference></ItemGroup>", false, true)]
    public void What_can_be_seen_to_put_a_file_of_an_assemblys_name_into_an_output_leaves_that_projects_builds_uncertain(string project, string body, bool held, bool uncertain)
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        const string Library = "<Project Sdk=\"Microsoft.NET.Sdk\" />";
        const string Built = "src/Suite/obj/Debug/net11.0/Suite.dll";
        Write("src/Suite/Suite.csproj", Library);
        Write("src/Support/Support.csproj", Library);
        Write(project, $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>Compat</AssemblyName></PropertyGroup>{body}</Project>");
        Write("tests/Other.Tests/Other.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/Suite/Suite.csproj\" /></ItemGroup></Project>");
        // The application's build, with its list, and the copy of it under bin; an older Suite.dll under the application's folder.
        Write(Built, "the application's");
        KeepList(copy.Path, Built, "Suite.csproj");
        Write("src/Suite/bin/Debug/net11.0/Suite.dll", "the application's");
        Write("src/Suite/lib/Suite.dll", "an older one");
        foreach (var (dll, by) in new[] { ("src/Support/obj/Support.dll", "Support.csproj"), ("tests/Other.Tests/obj/Other.Tests.dll", "Other.Tests.csproj") })
        {
            Write(dll, "built: " + dll);
            KeepList(copy.Path, dll, by);
        }
        string Hash(string path) => OriginPaths.HashOf(Path.Combine(copy.Path, path))!;
        string At(string path) => Path.Combine(copy.Path, path.Replace('/', Path.DirectorySeparatorChar));
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        // "dotnet build src/Suite/Suite.csproj", then the other project with its output sent over the application's build, then the tests with neither built again.
        var given = DotNetOrigin.Given(Step("test", "tests/Other.Tests"), [Step("build", "src/Suite/Suite.csproj"), Step("build", project, "-p:OutDir=" + (project.Contains('/') ? "../../" : "") + "src/Suite/obj/Debug/net11.0/")]);
        foreach (var windows in new[] { true, false })
        {
        string[] tracked = held ? ["src/Suite/lib/Suite.dll"] : [];
        var build = DotNetOrigin.Manifest(copy.Path, tracked.Contains, windows, given, tracked);
        // What the tests loaded is what lies at the application's build's path, whatever wrote it last.
        var o = DotNetOrigin.Decide(0, build, [Host((At("tests/Other.Tests/bin/Suite.dll"), Hash(Built)), (At("tests/Other.Tests/obj/Other.Tests.dll"), Hash("tests/Other.Tests/obj/Other.Tests.dll")), (At("src/Support/obj/Support.dll"), Hash("src/Support/obj/Support.dll")))],
            [], 3, windows, new WorkChanged([new ChangedPath("src/Suite/Engine.cs", "M")]));
        Assert.Empty(build.Loose!);
        Assert.Equal(uncertain, build.Assemblies.Single(a => a.Name == "Suite.dll").Uncertain != null);
        Assert.Null(build.Assemblies.Single(a => a.Name == "Support.dll").Uncertain);
        if (uncertain)
        {
            Assert.True(Grade(o) != OriginGrade.Strict, "strict: " + o.Loaded.Why);
            Assert.Contains("The work changed src/Suite (Suite.dll)", o.Loaded.Why);
            Assert.Contains("Suite.dll", o.Loaded.Why);
        }
        else Assert.Equal(OriginGrade.Strict, Grade(o));
        }
    }

    /// <summary>
    /// An uncertain project's build is evidence of nothing, anywhere: it makes no process a test process, identifies
    /// no test project, is no application loaded, and a step whose test process loaded one is not strict whatever
    /// the work changed. No file of an assembly's name is taken for the project's own output, by its place or by its
    /// contents; the commit's files are asked by name wherever they lie; and a name written anywhere in a build
    /// file or on a command line of the check counts, read or not.
    /// </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    [InlineData(true, 5)]
    [InlineData(true, 6)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    [InlineData(false, 5)]
    [InlineData(false, 6)]
    public void An_uncertain_projects_build_is_evidence_of_nothing(bool windows, int part)
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        const string Library = "<Project Sdk=\"Microsoft.NET.Sdk\" />";
        const string Built = "src/Suite/obj/Debug/net11.0/Suite.dll";
        void Other(string body) => Write("compat/Suite/Compat.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>Compat</AssemblyName></PropertyGroup>{body}</Project>");
        Write("src/Suite/Suite.csproj", Library);
        Write("src/Support/Support.csproj", Library);
        Write("tests/Other.Tests/Other.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/Suite/Suite.csproj\" /></ItemGroup></Project>");
        Write(Built, "the application's");
        KeepList(copy.Path, Built, "Suite.csproj");
        Write("src/Suite/bin/Debug/net11.0/Suite.dll", "the application's");
        foreach (var (dll, by) in new[] { ("src/Support/obj/Support.dll", "Support.csproj"), ("tests/Other.Tests/obj/Other.Tests.dll", "Other.Tests.csproj") })
        {
            Write(dll, "built: " + dll);
            KeepList(copy.Path, dll, by);
        }
        string Hash(string path) => OriginPaths.HashOf(Path.Combine(copy.Path, path))!;
        string At(string path) => Path.Combine(copy.Path, path.Replace('/', Path.DirectorySeparatorChar));
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        var plain = DotNetOrigin.Given(Step("test", "tests/Other.Tests"), [Step("build", "src/Suite/Suite.csproj"), Step("build", "compat/Suite/Compat.csproj", "-p:OutDir=../../src/Suite/obj/Debug/net11.0/")]);
        BuildManifest Read(GivenProperties? given = null, params string[] held) => DotNetOrigin.Manifest(copy.Path, held.Contains, windows, given ?? plain, held);
        (string, string?) Suite() => (At("tests/Other.Tests/bin/Suite.dll"), Hash(Built));
        (string, string?) Tests() => (At("tests/Other.Tests/bin/Other.Tests.dll"), Hash("tests/Other.Tests/obj/Other.Tests.dll"));
        (string, string?) Support() => (At("tests/Other.Tests/bin/Support.dll"), Hash("src/Support/obj/Support.dll"));
        StepOrigin Decide(BuildManifest build, string changed, string[] tested, params (string, string?)[] loaded) => DotNetOrigin.Decide(0, build, [Host(loaded)], tested, 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));
        void NotStrict(StepOrigin o) => Assert.True(Grade(o) != OriginGrade.Strict, "strict: " + o.Loaded.Why);
        bool Doubted(BuildManifest build, string name = "Suite.dll") => build.Assemblies.Single(a => a.Name == name).Uncertain != null;

        // The controls, with nothing of the name anywhere: a change to the application with the application loaded, and a change to the tests alone.
        Other("");
        Assert.False(Doubted(Read()));
        Assert.Equal(OriginGrade.Strict, Grade(Decide(Read(), "src/Suite/Engine.cs", [], Suite(), Tests(), Support())));
        Assert.Equal(OriginGrade.Strict, Grade(Decide(Read(), "tests/Other.Tests/Case.cs", [], Suite(), Tests())));

        if (part == 1)
        {
            // 1. An older Suite.dll, untracked, that another project refers to, and whose build was sent over the application's
            //    build after that was listed: what lies there now is the older file, and so is what was loaded. That the file
            //    referred to has the same contents as what lies at the listed path shows nothing: it is where they came from.
            Other("<ItemGroup><Reference Include=\"Suite\"><HintPath>../../src/Suite/lib/Suite.dll</HintPath></Reference></ItemGroup>");
            Write("src/Suite/lib/Suite.dll", "an older one");
            Write(Built, "an older one");
            Assert.True(Doubted(Read()));
            NotStrict(Decide(Read(), "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
            Write(Built, "the application's");
            File.Delete(Path.Combine(copy.Path, "src/Suite/lib/Suite.dll"));
            // The project's output under bin, referred to as a file, is a file of the name like another: refer to the project.
            Other("<ItemGroup><Reference Include=\"Suite\"><HintPath>../../src/Suite/bin/Debug/net11.0/Suite.dll</HintPath></Reference></ItemGroup>");
            Assert.True(Doubted(Read()));
        }
        if (part == 2)
        {
            // 2. A file of the name the commit holds in a folder that isn't gone into, carried along by a pattern under its own
            //    name; and one the commit holds that is no longer there. Asked of the commit's own list of names.
            Other("<ItemGroup><Content Include=\"../../node_modules/legacy/*.dll\" CopyToOutputDirectory=\"Always\" TargetPath=\"%(Filename)%(Extension)\" /></ItemGroup>");
            Assert.False(Doubted(Read()));
            Assert.True(Doubted(Read(null, "node_modules/legacy/Suite.dll")));
            Assert.True(Doubted(Read(null, "gone/before/SUITE.DLL")));
            Assert.True(Doubted(Read(null, "kept/Suite.csproj.FileListAbsolute.txt")));
            Assert.False(Doubted(Read(null, "node_modules/legacy/Other.dll", "docs/Suite.dll.md")));
            NotStrict(Decide(Read(null, "node_modules/legacy/Suite.dll"), "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
        }
        if (part == 3)
        {
            // 3. The name written anywhere in a build file, read as a path or not: in a property, a transform, a condition, a command.
            foreach (var body in new[]
            {
                "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"$(USERPROFILE)/legacy/Suite.dll\" DestinationFolder=\"../../src/Suite/obj/Debug/net11.0/\" /></Target>",
                "<ItemGroup><Assets Include=\"fixtures/Legacy.dll\" /></ItemGroup><Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"@(Assets)\" DestinationFiles=\"@(Assets->'../../src/Suite/obj/Debug/net11.0/Suite.dll')\" /></Target>",
                "<PropertyGroup><Old>$(Root)/SUITE.DLL</Old></PropertyGroup>",
                "<PropertyGroup><Old>$(Root)/Suite%2Edll</Old></PropertyGroup>",
                "<PropertyGroup><Old>$(Root)/Suite<!-- -->.dll</Old></PropertyGroup>",
                "<PropertyGroup Condition=\"Exists('$(Root)/suite.dll')\"><Flag>true</Flag></PropertyGroup>",
                "<Target Name=\"Stage\" AfterTargets=\"Build\"><Exec Command=\"copy old\\Suite.dll $(OutDir)\" /></Target>",
                "<PropertyGroup><Lists>$(Root)/Suite.csproj.FileListAbsolute.txt</Lists></PropertyGroup>",
            })
            {
                Other(body);
                Assert.True(Doubted(Read()), body);
                Assert.False(Doubted(Read(), "Support.dll"));
                NotStrict(Decide(Read(), "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
            }
        }
        if (part == 4)
        {
            // 3 again. On a command line of the check, this step's or an earlier one's, whatever the command is.
            Other("");
            foreach (var given in new[]
            {
                DotNetOrigin.Given(Step("test", "tests/Other.Tests"), [Step("build", "compat/Suite/Compat.csproj", "-p:Legacy=../../old/Suite.dll")]),
                DotNetOrigin.Given(Step("test", "tests/Other.Tests"), [new CheckStep { Executable = "cp", Arguments = ["old/suite.dll", "src/Suite/obj/Debug/net11.0/"] }]),
                DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--", "RunConfiguration.Extra=Suite.dll")),
                DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--no-build"), [Step("build", "-p:Legacy=Suite.dll")]),
            })
                Assert.True(Doubted(Read(given)));
            // Tests run by their assembly's file name the test project's own: run them by the project.
            var byFile = Read(DotNetOrigin.Given(Step("test", "tests/Other.Tests/bin/Other.Tests.dll")));
            Assert.True(Doubted(byFile, "Other.Tests.dll"));
            NotStrict(Decide(byFile, "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
            Assert.False(Doubted(Read(DotNetOrigin.Given(Step("test", "tests/Other.Tests/Other.Tests.csproj"))), "Other.Tests.dll"));
        }
        if (part == 5)
        {
            // 4. A file called Suite.dll as it is copied, and the work changed the tests alone; the test process loaded the tests'
            //    own build and what lies at the application's: which code the tests exercised isn't known. Not strict, where
            //    the same with nothing of the name is what it was.
            Other("<ItemGroup><Content Include=\"fixtures/Legacy.dll\" CopyToOutputDirectory=\"Always\" TargetPath=\"Suite.dll\" /></ItemGroup>");
            var exercised = Decide(Read(), "tests/Other.Tests/Case.cs", [], Suite(), Tests());
            NotStrict(exercised);
            Assert.Contains("Suite.dll", exercised.Loaded.Why);
            // The runner names the uncertain application's file beside the tests': that makes it nobody's own tests, and the application is still what the work changed.
            var named = Decide(Read(), "src/Suite/Engine.cs", [Suite().Item1, Tests().Item1], Suite(), Tests(), Support());
            NotStrict(named);
            Assert.Contains("The work changed src/Suite (Suite.dll)", named.Loaded.Why);
            // Loaded alone, with no test project's build beside it, it makes no process a test process.
            NotStrict(Decide(Read(), "src/Suite/Engine.cs", [Suite().Item1], Suite(), Support()));
        }
        if (part == 6)
        {
            // 5. Names that differ only by case may be one file's on some system: taken for the same wherever a file of the
            //    name could be put, on every system.
            foreach (var body in new[] { "<ItemGroup><Content Include=\"fixtures/Legacy.dll\" CopyToOutputDirectory=\"Always\" TargetPath=\"$(Where)/suite.DLL\" /></ItemGroup>", "<ItemGroup><Reference Include=\"x\"><HintPath>../../../elsewhere/SUITE.dll</HintPath></Reference></ItemGroup>" })
            {
                Other(body);
                Assert.True(Doubted(Read()), body);
            }
            // And two projects whose assemblies' names differ only by case have neither a build of its own.
            Write("compat/Suite/Compat.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>suite</AssemblyName></PropertyGroup></Project>");
            var twins = Read();
            Assert.All(twins.Assemblies.Where(a => a.Name.Equals("Suite.dll", StringComparison.OrdinalIgnoreCase)), a => Assert.Contains(Hash(Built), a.Hashes));
            NotStrict(Decide(twins, "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
        }
    }

    /// <summary>
    /// No text that may name a file is read in one spelling only, no build file the commit holds or a command names
    /// goes unread, no name is asked of fewer owners than may have it, and what the environment gives holds for the
    /// whole check, a build made before the step too.
    /// </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    [InlineData(true, 5)]
    [InlineData(true, 6)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    [InlineData(false, 5)]
    [InlineData(false, 6)]
    public void Every_spelling_every_build_file_every_owner_of_a_name_and_the_environment_are_asked(bool windows, int part)
    {
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        const string Library = "<Project Sdk=\"Microsoft.NET.Sdk\" />";
        const string Built = "src/Suite/obj/Debug/net11.0/Suite.dll";
        static string Called(string name, string body = "") => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>{name}</AssemblyName></PropertyGroup>{body}</Project>";
        Write("src/Suite/Suite.csproj", Library);
        Write("src/Support/Support.csproj", Library);
        Write("compat/Suite/Compat.csproj", Called("Compat"));
        Write("tests/Other.Tests/Other.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/Suite/Suite.csproj\" /></ItemGroup></Project>");
        Write(Built, "the application's");
        KeepList(copy.Path, Built, "Suite.csproj");
        foreach (var (dll, by) in new[] { ("src/Support/obj/Support.dll", "Support.csproj"), ("tests/Other.Tests/obj/Other.Tests.dll", "Other.Tests.csproj") })
        {
            Write(dll, "built: " + dll);
            KeepList(copy.Path, dll, by);
        }
        string Hash(string path) => OriginPaths.HashOf(Path.Combine(copy.Path, path))!;
        // Where "/" alone parts a path, a path is inside the copy by the letter: written with it from the copy's folder on.
        string At(string path) => windows ? Path.Combine(copy.Path, path.Replace('/', Path.DirectorySeparatorChar)) : copy.Path + "/" + path;
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        var none = new Dictionary<string, string>();
        var test = Step("test", "tests/Other.Tests");
        var plain = DotNetOrigin.Given(test, [Step("build", "src/Suite/Suite.csproj"), Step("build", "compat/Suite/Compat.csproj", "-p:OutDir=../../src/Suite/obj/Debug/net11.0/")], none);
        BuildManifest Read(GivenProperties? given = null, params string[] held) => DotNetOrigin.Manifest(copy.Path, held.Contains, windows, given ?? plain, held);
        (string, string?) Suite() => (At("tests/Other.Tests/bin/Suite.dll"), Hash(Built));
        (string, string?) Tests() => (At("tests/Other.Tests/bin/Other.Tests.dll"), Hash("tests/Other.Tests/obj/Other.Tests.dll"));
        (string, string?) Support() => (At("tests/Other.Tests/bin/Support.dll"), Hash("src/Support/obj/Support.dll"));
        StepOrigin Decide(BuildManifest build, string changed, string[] tested, params (string, string?)[] loaded) => DotNetOrigin.Decide(0, build, [Host(loaded)], tested, 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));
        void NotStrict(StepOrigin o) => Assert.True(Grade(o) != OriginGrade.Strict, "strict: " + o.Loaded.Why);
        void Strict(StepOrigin o) => Assert.True(Grade(o) == OriginGrade.Strict, "not strict: " + o.Loaded.Why);
        bool Doubted(BuildManifest build, string name = "Suite.dll") => build.Assemblies.Single(a => a.Name == name).Uncertain != null;
        bool Marked(BuildManifest build) => build.Loose!.Any(i => i.Pattern == DotNetOrigin.Unread);

        // The controls, with nothing of the name anywhere: a change to the application with it loaded, and one to the tests alone.
        Assert.False(Doubted(Read()));
        Assert.False(Marked(Read()));
        Strict(Decide(Read(), "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
        Strict(Decide(Read(), "tests/Other.Tests/Case.cs", [], Suite(), Tests(), Support()));

        if (part == 1)
        {
            // A name on a command line in MSBuild's own escaping is the name: "-p:Legacy=…/Suite%2Edll" comes to Suite.dll
            // where a build file uses the property. On this step's line or an earlier one's, escaped once or again.
            Write("compat/Suite/Compat.csproj", Called("Compat", "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"fixtures/Legacy.dll\" DestinationFiles=\"$(Legacy)\" /></Target>"));
            foreach (var given in new[]
            {
                DotNetOrigin.Given(test, [Step("build", "compat/Suite/Compat.csproj", "-p:Legacy=../../src/Suite/obj/Debug/net11.0/Suite%2Edll")], none),
                DotNetOrigin.Given(Step("test", "tests/Other.Tests", "-p:Legacy=../../src/Suite/obj/Debug/net11.0/suite%2eDLL"), null, none),
                DotNetOrigin.Given(test, [Step("build", "compat/Suite/Compat.csproj", "-p:Legacy=Suite%252Edll")], none),
                DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--no-build"), [Step("build", "-p:Legacy=%53uite.dll")], none),
            })
            {
                Assert.True(Doubted(Read(given)));
                Assert.False(Doubted(Read(given), "Support.dll"));
                NotStrict(Decide(Read(given), "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
            }
            // Another name written so is another name.
            Assert.False(Doubted(Read(DotNetOrigin.Given(test, [Step("build", "compat/Suite/Compat.csproj", "-p:Legacy=../../src/Suite/obj/Debug/net11.0/Other%2Edll")], none))));
            // And a file the commit holds whose name is the assembly's when read so.
            Assert.True(Doubted(Read(null, "legacy/Suite%2Edll")));
            Assert.False(Doubted(Read(null, "legacy/Other%2Edll")));
        }
        if (part == 2)
        {
            // A project the commit holds in a folder that isn't gone into, built by name in an earlier step: its build file is
            // read like any other, and what it copies over the application's build and over the copy of it beside the tests is seen.
            const string Copies = "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"Legacy.dll\" DestinationFiles=\"../../src/Suite/obj/Debug/net11.0/Suite.dll\" /><Copy SourceFiles=\"Legacy.dll\" DestinationFiles=\"../../tests/Other.Tests/bin/Suite.dll\" /></Target>";
            Write("node_modules/Compat/Compat.csproj", Called("Legacy", Copies));
            Write("node_modules/Compat/Legacy.dll", "an older one");
            var later = DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--no-build"), [Step("build", "tests/Other.Tests"), Step("build", "node_modules/Compat/Compat.csproj")], none);
            var read = Read(later, "node_modules/Compat/Compat.csproj", "node_modules/Compat/Legacy.dll");
            Assert.True(Doubted(read));
            NotStrict(Decide(read, "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
            // Held by the commit and never named on a command line, it is read all the same.
            Assert.True(Doubted(Read(null, "node_modules/Compat/Compat.csproj")));
            // Not held by the commit, but named on a command line: read too.
            Assert.True(Doubted(Read(later)));
            // Neither: what lies in a folder that isn't gone into and nothing names is not the check's.
            Assert.False(Doubted(Read()));
            Assert.False(Marked(Read()));
            // A folder that isn't gone into, named on a command line as what to build, holds a project that wasn't read: everything in doubt.
            File.Move(Path.Combine(copy.Path, "node_modules/Compat/Compat.csproj"), Path.Combine(copy.Path, "node_modules/Compat/Other.csproj"));
            Assert.True(Marked(Read(DotNetOrigin.Given(test, [Step("build", "node_modules/Compat")], none))));
            Assert.False(Marked(Read(DotNetOrigin.Given(test, [Step("build", "compat/Suite")], none))));
            // A build file the commit holds that is no longer there, or lies under a folder named obj, or is a file of switches, can't be read: everything in doubt.
            Assert.True(Marked(Read(null, "node_modules/Gone/Gone.targets")));
            Write("src/Support/obj/Extra.csproj", Library);
            Assert.True(Marked(Read(null, "src/Support/obj/Extra.csproj")));
            Write("node_modules/Compat/Directory.Build.rsp", "-p:AssemblyName=Suite");
            Assert.True(Marked(Read(null, "node_modules/Compat/Directory.Build.rsp")));
            // The controls: other files the commit holds there, and a project there that names nothing of the application's.
            Write("node_modules/pkg/Pkg.csproj", Called("Pkg", "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"logo.png\" DestinationFiles=\"$(OutDir)logo.png\" /></Target>"));
            var held = Read(null, "node_modules/pkg/Pkg.csproj", "node_modules/pkg/logo.png", "node_modules/pkg/index.js", "node_modules/Compat/Legacy.dll");
            Assert.False(Doubted(held));
            Assert.False(Marked(held));
            Assert.Contains(held.Assemblies, a => a.Name == "Pkg.dll");
            Strict(Decide(held, "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
        }
        if (part == 3)
        {
            // The commit holds a file whose name is the application's assembly's but for case; the work changed the tests
            // alone, and the test process loaded a file of that other spelling beside the tests and the helper. Which
            // code the tests ran on isn't known, whatever the system makes of the two names.
            (string, string?) other = (At("tests/Other.Tests/bin/suite.DLL"), Hash(Built));
            var doubted = Read(null, "legacy/suite.DLL");
            Assert.True(Doubted(doubted));
            var o = Decide(doubted, "tests/Other.Tests/Case.cs", [], Tests(), Support(), other);
            NotStrict(o);
            Assert.Contains("suite.DLL", o.Loaded.Why);
            NotStrict(Decide(doubted, "tests/Other.Tests/Case.cs", [], Tests(), Support(), (At("tests/Other.Tests/bin/Suite%2Edll"), Hash(Built))));
            // With nothing in doubt: where the system holds the two names for one it is the application's build, loaded; where it tells them apart it is a file under a name that may be taken for the application's, and not strict.
            if (windows) Strict(Decide(Read(), "tests/Other.Tests/Case.cs", [], Tests(), Support(), other)); else NotStrict(Decide(Read(), "tests/Other.Tests/Case.cs", [], Tests(), Support(), other));
            Strict(Decide(Read(), "tests/Other.Tests/Case.cs", [], Tests(), Support()));
        }
        if (part == 4)
        {
            // Two projects whose assemblies' names differ only by case, and the runner names the file of one of them, loaded
            // with the helper alone: what was loaded under the name is either's, so the file identifies neither as the tests' own.
            Write("compat/Suite/Compat.csproj", Called("suite"));
            var twins = Read();
            Assert.All(twins.Assemblies.Where(a => a.Name.Equals("Suite.dll", StringComparison.OrdinalIgnoreCase)), a => Assert.Contains(Hash(Built), a.Hashes));
            var named = Decide(twins, "src/Suite/Engine.cs", [Suite().Item1], Suite(), Support());
            NotStrict(named);
            Assert.Contains("none of them had loaded a test project's build", named.Loaded.Why);
            // The control: called by a name of its own, with a build of its own, the file the runner names is that project's and no other's.
            Write("compat/Suite/Compat.csproj", Called("Compat"));
            Write("compat/Suite/obj/Compat.dll", "the tests, by another name");
            KeepList(copy.Path, "compat/Suite/obj/Compat.dll", "Compat.csproj");
            (string, string?) compat = (At("compat/Suite/bin/Compat.dll"), Hash("compat/Suite/obj/Compat.dll"));
            Strict(Decide(Read(), "src/Suite/Engine.cs", [compat.Item1], compat, Suite(), Support()));
        }
        if (part == 5)
        {
            // A library whose assembly's name is the test project's but for case: what was loaded under the tests' name is
            // either's build, so no process is known to be the test process, though the application was loaded as built.
            Write("compat/Suite/Compat.csproj", Called("other.tests"));
            var twins = Read();
            Assert.All(twins.Assemblies.Where(a => a.Name.Equals("Other.Tests.dll", StringComparison.OrdinalIgnoreCase)), a => Assert.Contains(Hash("tests/Other.Tests/obj/Other.Tests.dll"), a.Hashes));
            var o = Decide(twins, "src/Suite/Engine.cs", [], Suite(), Tests(), Support());
            NotStrict(o);
            Assert.Contains("none of them had loaded a test project's build", o.Loaded.Why);
            // And a helper whose name is the application's but for case leaves the application's build nobody's own.
            Write("compat/Suite/Compat.csproj", Called("suite"));
            NotStrict(Decide(Read(), "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
            // The control is the one at the top: called Compat, each build is one project's.
        }
        if (part == 6)
        {
            // A property the environment gives is given to every build of the check: with AssemblyName there, the other
            // library's build is called like the application's whatever its file says, and tests run on builds made before
            // ("--no-build") are run on those. Everything is in doubt, as where the step builds; without it nothing is.
            var gives = new Dictionary<string, string> { ["AssemblyName"] = "Suite" };
            CheckStep[] earlier = [Step("build", "tests/Other.Tests"), Step("build", "compat/Suite/Compat.csproj", "-p:OutDir=../../src/Suite/obj/Debug/net11.0/"), Step("build", "compat/Suite/Compat.csproj", "-p:OutDir=../../tests/Other.Tests/bin/")];
            var later = Step("test", "tests/Other.Tests", "--no-build");
            var with = Read(DotNetOrigin.Given(later, earlier, gives));
            Assert.True(Marked(with));
            NotStrict(Decide(with, "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
            Assert.True(Marked(Read(DotNetOrigin.Given(test, earlier, gives))));
            Assert.True(Marked(Read(DotNetOrigin.Given(later, null, new Dictionary<string, string> { ["assemblyname"] = "" }))));
            foreach (var name in new[] { "CleanFile", "TargetName", "TargetExt", "ApplicationIcon" })
                Assert.True(Marked(Read(DotNetOrigin.Given(later, earlier, new Dictionary<string, string> { [name] = "x" }))), name);
            // Whether a project is a test project, given so, is no longer what its file says: no process is known to have run the tests.
            NotStrict(Decide(Read(DotNetOrigin.Given(later, earlier, new Dictionary<string, string> { ["IsTestProject"] = "false" })), "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
            // Absent, or a variable no build reads: nothing in doubt.
            var without = Read(DotNetOrigin.Given(later, earlier, none));
            Assert.False(Marked(without));
            Strict(Decide(without, "src/Suite/Engine.cs", [], Suite(), Tests(), Support()));
            Assert.False(Marked(Read(DotNetOrigin.Given(later, earlier, new Dictionary<string, string> { ["PATH"] = "x", ["HOME"] = "y" }))));
        }
    }

    /// <summary>
    /// What can't be told apart, and what wasn't found, is left out of strict and not worked out: a file loaded or
    /// named under a name that may be taken for a project's assembly's and isn't it to the letter, or with a "%" in its
    /// path; a name more than one project may have; a name with MSBuild's escaping in it; a solution that names
    /// anything the reader hasn't read. Contradictions stay contradictions, and the ordinary cases stay strict.
    /// </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    [InlineData(true, 5)]
    [InlineData(true, 6)]
    [InlineData(true, 7)]
    [InlineData(true, 8)]
    [InlineData(false, 5)]
    [InlineData(false, 6)]
    [InlineData(false, 7)]
    [InlineData(false, 8)]
    [InlineData(true, 9)]
    [InlineData(false, 9)]
    [InlineData(true, 10)]
    [InlineData(false, 10)]
    [InlineData(true, 11)]
    [InlineData(false, 11)]
    public void What_cant_be_told_apart_or_wasnt_found_is_left_out_of_strict(bool windows, int part)
    {
        using var copy = new TempFolder();
        using var traces = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        const string Library = "<Project Sdk=\"Microsoft.NET.Sdk\" />";
        const string Built = "src/Suite/obj/Debug/net11.0/Suite.dll";
        static string Called(string name, string body = "") => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>{name}</AssemblyName></PropertyGroup>{body}</Project>";
        Write("src/Suite/Suite.csproj", Library);
        Write("src/Support/Support.csproj", Library);
        Write("compat/Suite/Compat.csproj", Called("Compat"));
        Write("tests/Other.Tests/Other.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/Suite/Suite.csproj\" /></ItemGroup></Project>");
        Write(Built, "the application's");
        KeepList(copy.Path, Built, "Suite.csproj");
        foreach (var (dll, by) in new[] { ("src/Support/obj/Support.dll", "Support.csproj"), ("tests/Other.Tests/obj/Other.Tests.dll", "Other.Tests.csproj") })
        {
            Write(dll, "built: " + dll);
            KeepList(copy.Path, dll, by);
        }
        // The copies of each build beside the tests, as a build leaves them, and one stale file.
        Write("tests/Other.Tests/bin/Suite.dll", "the application's");
        Write("tests/Other.Tests/bin/Support.dll", "built: src/Support/obj/Support.dll");
        Write("tests/Other.Tests/bin/Other.Tests.dll", "built: tests/Other.Tests/obj/Other.Tests.dll");
        Write("tests/Other.Tests/bin/stale.bin", "an older one");
        string Hash(string path) => OriginPaths.HashOf(Path.Combine(copy.Path, path))!;
        // Where "/" alone parts a path, a path is inside the copy by the letter: written with it from the copy's folder on.
        string At(string path) => windows ? Path.Combine(copy.Path, path.Replace('/', Path.DirectorySeparatorChar)) : copy.Path + "/" + path;
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        var none = new Dictionary<string, string>();
        var test = Step("test", "tests/Other.Tests");
        var plain = DotNetOrigin.Given(test, [Step("build", "src/Suite/Suite.csproj")], none);
        BuildManifest Read(GivenProperties? given = null, params string[] held) => DotNetOrigin.Manifest(copy.Path, held.Contains, windows, given ?? plain, held);
        (string, string?) Suite() => (At("tests/Other.Tests/bin/Suite.dll"), Hash(Built));
        (string, string?) Tests() => (At("tests/Other.Tests/bin/Other.Tests.dll"), Hash("tests/Other.Tests/obj/Other.Tests.dll"));
        (string, string?) Support() => (At("tests/Other.Tests/bin/Support.dll"), Hash("src/Support/obj/Support.dll"));
        string stale = Hash("tests/Other.Tests/bin/stale.bin");
        StepOrigin Decide(BuildManifest build, string changed, string[] tested, params (string, string?)[] loaded) => DotNetOrigin.Decide(0, build, [Host(loaded)], tested, 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));
        void Unproven(StepOrigin o) => Assert.True(Grade(o) == OriginGrade.Unproven, Grade(o) + ": " + o.Loaded.Why);
        void Strict(StepOrigin o) => Assert.True(Grade(o) == OriginGrade.Strict, "not strict: " + o.Loaded.Why);
        bool Doubted(BuildManifest build, string name = "Suite.dll") => build.Assemblies.Single(a => a.Name == name).Uncertain != null;
        bool Marked(BuildManifest build) => build.Loose!.Any(i => i.Pattern == DotNetOrigin.Unread);
        const string Tests_ = "tests/Other.Tests/Case.cs", App = "src/Suite/Engine.cs";

        // The controls: nothing in doubt; a change to the application with it loaded, a change to the tests alone, and the
        // same with each file loaded from a copy of it elsewhere, as a runner that copies what it tests first loads them.
        Assert.False(Doubted(Read()));
        Assert.False(Marked(Read()));
        Strict(Decide(Read(), App, [], Suite(), Tests(), Support()));
        Strict(Decide(Read(), Tests_, [], Suite(), Tests(), Support()));
        Strict(Decide(Read(), Tests_, [], Tests(), Support()));
        Strict(Decide(Read(), App, [Tests().Item1], Suite(), Tests(), Support()));
        Strict(Decide(Read(), App, [], ("/shadow/1/Suite.dll", Hash(Built)), ("/shadow/1/Other.Tests.dll", Tests().Item2), ("/shadow/1/Support.dll", Support().Item2)));

        if (part == 1)
        {
            // A file loaded under a name that is the application's assembly's but for case, with other contents than its
            // build: where the system holds the two names for one it is the wrong code, as ever; where it tells them apart
            // the file is another one, and which of them the tests used isn't known. Never passed over.
            var other = Decide(Read(), Tests_, [], Tests(), Support(), (At("tests/Other.Tests/bin/suite.DLL"), stale));
            Assert.Equal(windows ? OriginGrade.NotCandidate : OriginGrade.Unproven, Grade(other));
            if (!windows) Assert.Contains("may be taken for Suite.dll", other.Loaded.Why);
            // With the build's own contents, or unread, it is still a file of another name where names are told apart.
            foreach (var hash in new[] { Hash(Built), null })
            {
                var o = Decide(Read(), Tests_, [], Tests(), Support(), (At("tests/Other.Tests/bin/suite.DLL"), hash));
                if (!windows || hash == null) Unproven(o);
                else Strict(o);
            }
            // Beside the application's own file, loaded as built, too.
            if (!windows) Unproven(Decide(Read(), App, [], Suite(), Tests(), Support(), (At("tests/Other.Tests/bin/suite.DLL"), stale)));
            // A file the runner names under a name that may be taken for a project's: that project is no application the
            // tests are held to have loaded, and the name is nobody's to the letter.
            var named = Decide(Read(), Tests_, [Tests().Item1, At("tests/Other.Tests/bin/support.DLL")], Tests(), Support());
            if (windows) Assert.True(Grade(named) != OriginGrade.Strict || !named.Loaded.Why.Contains("Support.dll (")); else Unproven(named);
            // A "%" anywhere in the path of a file loaded or named: not read further, and not strict.
            Unproven(Decide(Read(), Tests_, [], Tests(), Support(), (At("tests/Other.Tests/bin/Suite%2Edll"), stale)));
            Unproven(Decide(Read(), Tests_, [], Tests(), Support(), (At("tests/Other.Tests/bin/100%/Support.dll"), Support().Item2)));
            Unproven(Decide(Read(), Tests_, [At("tests/Other.Tests/bin%20x/Other.Tests.dll")], Tests(), Support()));
        }
        if (part == 2)
        {
            // The same from what a process wrote: the loader's events name each file, and a file whose name is the
            // application's assembly's once MSBuild's escaping is taken off, or but for case, comes through to the decision.
            Write("tests/Other.Tests/bin/Suite%2Edll", "an older one");
            StepOrigin Traced(string changed, params string[] paths)
            {
                foreach (var old in Directory.GetFiles(traces.Path)) File.Delete(old);
                File.WriteAllBytes(Path.Combine(traces.Path, "load-1.nettrace"), Trace(paths));
                var build = Read();
                var loads = DotNetOrigin.Loads(traces.Path, [.. build.Assemblies.Select(a => a.Name)]);
                return DotNetOrigin.Decide(0, build, loads, [], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));
            }
            Strict(Traced(Tests_, Tests().Item1, Support().Item1, At("tests/Other.Tests/bin/readme.txt")));
            Strict(Traced(App, Tests().Item1, Support().Item1, Suite().Item1));
            var escaped = Traced(Tests_, Tests().Item1, Support().Item1, At("tests/Other.Tests/bin/Suite%2Edll"));
            Unproven(escaped);
            Assert.Contains("Suite%2Edll", escaped.Loaded.Why);
            Assert.Contains(At("tests/Other.Tests/bin/Suite%2Edll"), DotNetOrigin.ModulePaths(Encoding.Unicode.GetBytes(At("tests/Other.Tests/bin/Suite%2Edll") + "\0")));
            // What a process wrote that can't be read, or not whole, is not passed over: the process is kept as one whose loads aren't all known, and nothing is strict.
            Strict(Traced(Tests_, Tests().Item1, Support().Item1));
            using (new FileStream(Path.Combine(traces.Path, "load-1.nettrace"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var locked = DotNetOrigin.Loads(traces.Path, [.. Read().Assemblies.Select(a => a.Name)]);
                Assert.True(Assert.Single(locked).Partial);
                Unproven(DotNetOrigin.Decide(0, Read(), [Host(Tests(), Support()), .. locked], [], 3, windows, new WorkChanged([new ChangedPath(Tests_, "M")])));
            }
            var some = DotNetOrigin.Decide(0, Read(), [new ProcessLoads("load-7.nettrace", [new LoadedModule(Tests().Item1, Tests().Item2), new LoadedModule(Support().Item1, Support().Item2)], Partial: true)], [], 3, windows, new WorkChanged([new ChangedPath(Tests_, "M")]));
            Unproven(some);
            Assert.Contains("load-7.nettrace", some.Loaded.Why);
            // A path longer than most systems allow is a path all the same.
            var deep = "C:/" + string.Join("/", Enumerable.Repeat("a-folder-with-a-long-name", 300)) + "/Suite.dll";
            Assert.Contains(deep, DotNetOrigin.ModulePaths(Encoding.Unicode.GetBytes(deep + "\0")));
            // A file that is there under the other spelling only where the system tells the two apart; named so in the trace either way.
            var cased = Traced(Tests_, Tests().Item1, Support().Item1, At("tests/Other.Tests/bin/suite.DLL"));
            Assert.True(Grade(cased) != OriginGrade.Strict || windows, "strict: " + cased.Loaded.Why);
        }
        if (part == 3)
        {
            // Two projects whose assemblies' names may be taken for one another: nothing loaded under the name is either's,
            // whatever each one's builds hold. (Read from a copy, each is given the other's builds; here they are told apart by
            // their contents, and it changes nothing.)
            string a = new('a', 64), b = new('b', 64), tests = new('c', 64), helper = new('d', 64);
            foreach (var twin in new[] { "suite.dll", "Suite.dll" })
            {
                var twins = new BuildManifest(copy.Path, [new BuiltAssembly("Suite.dll", false, [a], "src/Suite"), new BuiltAssembly(twin, false, [b], "lib/suite"), new BuiltAssembly("Support.dll", false, [helper], "src/Support"), new BuiltAssembly("Other.Tests.dll", true, [tests], "tests/Other.Tests")]);
                Unproven(Decide(twins, App, [], (Suite().Item1, a), (Tests().Item1, tests), (Support().Item1, helper)));
                Unproven(Decide(twins, Tests_, [], (Suite().Item1, a), (Tests().Item1, tests), (Support().Item1, helper)));
            }
            // And a test project that shares its name is no test project anyone can tell: no process is known to have run the tests.
            var shared = new BuildManifest(copy.Path, [new BuiltAssembly("Suite.dll", false, [a], "src/Suite"), new BuiltAssembly("Other.Tests.dll", false, [b], "lib/other"), new BuiltAssembly("Support.dll", false, [helper], "src/Support"), new BuiltAssembly("Other.Tests.dll", true, [tests], "tests/Other.Tests")]);
            Unproven(Decide(shared, App, [], (Suite().Item1, a), (Tests().Item1, tests), (Support().Item1, helper)));
            // The control: one project to a name.
            var apart = new BuildManifest(copy.Path, [new BuiltAssembly("Suite.dll", false, [a], "src/Suite"), new BuiltAssembly("Compat.dll", false, [b], "lib/suite"), new BuiltAssembly("Support.dll", false, [helper], "src/Support"), new BuiltAssembly("Other.Tests.dll", true, [tests], "tests/Other.Tests")]);
            Strict(Decide(apart, App, [], (Suite().Item1, a), (Tests().Item1, tests), (Support().Item1, helper)));

            // A project whose own name has MSBuild's escaping in it is not one this reader tells from another: uncertain.
            Write("compat/Suite/Compat.csproj", Called("%53uite"));
            Assert.True(Marked(Read()) || Read().Assemblies.Any(a => a.Name == "%53uite.dll" && a.Uncertain != null));
            Assert.True(Grade(Decide(Read(), App, [], Suite(), Tests(), Support())) != OriginGrade.Strict);
            Write("compat/Suite/Compat.csproj", Called("Compat"));
            Write("lib/Legacy%2EOne/Legacy%2EOne.csproj", Library);
            Assert.True(Doubted(Read(), "Legacy%2EOne.dll"));
            Directory.Delete(Path.Combine(copy.Path, "lib"), true);
            // Escaping written over escaping deeper than is taken off: what the text comes to isn't known, and everything is in doubt.
            const string Deep = "%2525252525252E";
            Assert.True(Marked(Read(DotNetOrigin.Given(test, [Step("build", "compat/Suite/Compat.csproj", "-p:Legacy=Suite" + Deep + "dll")], none))));
            Assert.True(Marked(Read(null, "legacy/Suite" + Deep + "dll")));
            Write("compat/Suite/Compat.csproj", Called("Compat", "<PropertyGroup><Old>$(Root)/Suite" + Deep + "dll</Old></PropertyGroup>"));
            Assert.True(Marked(Read()));
            // The controls: escaping that comes to an end is read to its end, and another name stays another name.
            Write("compat/Suite/Compat.csproj", Called("Compat", "<PropertyGroup><Old>$(Root)/Other%252Edll</Old><Share>100% of it</Share></PropertyGroup>"));
            var shallow = Read(DotNetOrigin.Given(test, [Step("build", "compat/Suite/Compat.csproj", "-p:Legacy=Other%252Edll")], none), "legacy/Other%252Edll");
            Assert.False(Marked(shallow));
            Assert.False(Doubted(shallow));
            Strict(Decide(shallow, App, [], Suite(), Tests(), Support()));
        }
        if (part == 4)
        {
            // A project in a folder that isn't gone into, which the commit doesn't hold, built only through a solution a
            // command names: it copies an older file over the application's build and over the copy of it beside the tests.
            const string Copies = "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"Legacy.dll\" DestinationFiles=\"../../src/Suite/obj/Debug/net11.0/Suite.dll\" /><Copy SourceFiles=\"Legacy.dll\" DestinationFiles=\"../../tests/Other.Tests/bin/Suite.dll\" /></Target>";
            Write("node_modules/Compat/Compat.csproj", Called("Legacy", Copies));
            GivenProperties Through(string solution) => DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--no-build"), [Step("build", "tests/Other.Tests"), Step("build", solution)], none);
            const string Read4 = "<Project Path=\"src/Suite/Suite.csproj\" /><Folder Name=\"/tests/\"><Project Path=\"tests/Other.Tests/Other.Tests.csproj\" Type=\"C#\"><BuildDependency Project=\"src/Suite/Suite.csproj\" /></Project><File Path=\"README.md\" /></Folder>";
            // Written outright, and written as XML lets a character be written: the same path, and the project is read.
            foreach (var path in new[] { "node_modules/Compat/Compat.csproj", "node_modules/Compat/Compat&#46;csproj", "node_modules\\Compat\\Compat.csproj" })
            {
                Write("All.slnx", $"<Solution>{Read4}<Project Path=\"{path}\" /></Solution>");
                Assert.True(Doubted(Read(Through("All.slnx"))), path);
                Assert.False(Marked(Read(Through("All.slnx"))), path);
                Unproven(Decide(Read(Through("All.slnx")), App, [], Suite(), Tests(), Support()));
                // In the copy's top folder it is what a command given no project builds.
                Assert.True(Doubted(Read(DotNetOrigin.Given(Step("test", "--no-build"), [Step("build")], none))), path);
            }
            // A solution that names only projects that were read changes nothing, in each of the three ways one is written.
            Write("All.slnx", $"<Solution><Configurations><BuildType Name=\"Debug\" /><Platform Name=\"Any CPU\" /></Configurations>{Read4}</Solution>");
            Assert.False(Marked(Read(Through("All.slnx"))));
            Assert.False(Doubted(Read(Through("All.slnx"))));
            Strict(Decide(Read(Through("All.slnx")), App, [], Suite(), Tests(), Support()));
            File.Delete(Path.Combine(copy.Path, "All.slnx"));
            Write("All.sln", "Microsoft Visual Studio Solution File, Format Version 12.00\r\nProject(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"src\", \"src\", \"{11111111-1111-1111-1111-111111111111}\"\r\nEndProject\r\n"
                + "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Suite\", \"src\\Suite\\Suite.csproj\", \"{22222222-2222-2222-2222-222222222222}\"\r\nEndProject\r\n"
                + "Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"Other.Tests\", \"tests\\Other.Tests\\Other.Tests.csproj\", \"{33333333-3333-3333-3333-333333333333}\"\r\nEndProject\r\nGlobal\r\nEndGlobal\r\n");
            Write("Some.slnf", "{ \"solution\": { \"path\": \"All.sln\", \"projects\": [ \"src\\\\Suite\\\\Suite.csproj\" ] } }");
            foreach (var solution in new[] { "All.sln", "Some.slnf" })
            {
                Assert.False(Marked(Read(Through(solution))), solution);
                Strict(Decide(Read(Through(solution)), App, [], Suite(), Tests(), Support()));
            }
            Assert.False(Marked(Read(DotNetOrigin.Given(Step("test"), null, none))));
            // One that names a project that wasn't read and can't be, or that holds something this doesn't read, leaves everything in doubt.
            var sln = File.ReadAllText(Path.Combine(copy.Path, "All.sln"));
            foreach (var (file, text) in new[]
            {
                ("Bad.sln", sln.Replace("src\\Suite\\Suite.csproj", "..\\elsewhere\\Suite.csproj")),
                ("Bad.sln", sln.Replace("src\\Suite\\Suite.csproj", "src\\Suite\\Gone.csproj")),
                ("Bad.sln", sln.Replace("src\\Suite\\Suite.csproj", "src\\Suite\\Suite%2Ecsproj")),
                ("Bad.sln", sln.Replace("\"Suite\", \"src", "\"Suite\" \"src")),
                ("Bad.slnx", "<Solution><Project Path=\"src/Suite/Gone.csproj\" /></Solution>"),
                ("Bad.slnx", "<Solution><Project Path=\"src/Suite/Suite.csproj\" /><Import Project=\"more.slnx\" /></Solution>"),
                ("Bad.slnx", "<Solution><Project Path=\"src/Suite/Suite.csproj\""),
                ("Bad.slnf", "{ \"solution\": { \"path\": \"Gone.sln\", \"projects\": [] } }"),
                ("Bad.slnf", "{ \"solution\": { \"path\": \"All.sln\", \"projects\": [ \"node_modules\\\\Other\\\\Other.csproj\" ] } }"),
                ("Bad.slnf", "{ \"solution\": "),
            })
            {
                Write(file, text);
                Assert.True(Marked(Read(Through(file))), file + ": " + text);
                Unproven(Decide(Read(Through(file)), App, [], Suite(), Tests(), Support()));
                File.Delete(Path.Combine(copy.Path, file));
            }
            // A solution no command names and that isn't in the top folder is nothing a step builds.
            Write("samples/Old.sln", sln.Replace("src\\Suite\\Suite.csproj", "Gone.csproj"));
            Assert.False(Marked(Read(Through("All.sln"))));
            // Named by its folder, it is.
            Assert.True(Marked(Read(DotNetOrigin.Given(test, [Step("build", "samples")], none))));
        }
        if (part == 5)
        {
            // What the step printed wasn't kept whole: what the runner said it tested may be among what was left out, and
            // with it a name that would have told. Whatever was read of it, the step isn't strict; the same kept whole is.
            if (!windows) Unproven(Decide(Read(), Tests_, [Tests().Item1, At("tests/Other.Tests/bin/support.DLL")], Tests(), Support()));
            StepOrigin Cut(bool cut, string changed, string[] tested, params (string, string?)[] loaded) => DotNetOrigin.Decide(0, Read(), [Host(loaded)], tested, 3, windows, new WorkChanged([new ChangedPath(changed, "M")]), cut);
            var left = Cut(true, Tests_, [], Tests(), Support());
            Unproven(left);
            Assert.Contains("wasn't kept whole", left.Loaded.Why);
            Unproven(Cut(true, Tests_, [Tests().Item1], Tests(), Support()));
            Unproven(Cut(true, App, [Tests().Item1], Suite(), Tests(), Support()));
            Unproven(DotNetOrigin.Decide(0, Read(), [Host(Suite(), Tests(), Support())], [], 3, windows, null, true));
            // The wrong code is the wrong code whatever was left out.
            Assert.Equal(OriginGrade.NotCandidate, Grade(Cut(true, App, [], (Suite().Item1, stale), Tests(), Support())));
            Strict(Cut(false, Tests_, [], Tests(), Support()));
            Strict(Cut(false, App, [Tests().Item1], Suite(), Tests(), Support()));
        }
        if (part == 6)
        {
            // A "%" in the path of a file a process loaded is never passed over, however deep the escaping goes and whether or not it comes to an end.
            StepOrigin Traced(string changed, params string[] paths)
            {
                foreach (var old in Directory.GetFiles(traces.Path)) File.Delete(old);
                File.WriteAllBytes(Path.Combine(traces.Path, "load-1.nettrace"), Trace(paths));
                var build = Read();
                return DotNetOrigin.Decide(0, build, DotNetOrigin.Loads(traces.Path, [.. build.Assemblies.Select(a => a.Name)]), [], 3, windows, new WorkChanged([new ChangedPath(changed, "M")]));
            }
            foreach (var name in new[] { 1, 4, 5, 9 }.Select(depth => "Suite%" + string.Concat(Enumerable.Repeat("25", depth - 1)) + "2Edll").Concat(["Suite%dll", "100%/Other.dll", "Suite.dll%"]))
            {
                var path = At("tests/Other.Tests/bin/" + name);
                Assert.Contains(path, DotNetOrigin.ModulePaths(Encoding.Unicode.GetBytes(path + "\0")));
                var o = Traced(Tests_, Tests().Item1, Support().Item1, path);
                Unproven(o);
                Assert.Contains("which has a \"%\" in its path", o.Loaded.Why);
                Assert.Contains(Path.GetFileName(name), o.Loaded.Why);
            }
            // The controls: a file that is no assembly and has no "%" in its name is nothing loaded, and the plain loads are strict.
            Strict(Traced(Tests_, Tests().Item1, Support().Item1, At("tests/Other.Tests/bin/readme.txt")));
            Strict(Traced(App, Tests().Item1, Support().Item1, Suite().Item1));
        }
        if (part == 7)
        {
            // A solution of the older kind is read line by line as MSBuild reads it: a line ends at a line feed, at a carriage
            // return alone, or at the two together. The project it names in a folder that isn't gone into is found each way.
            const string Copies = "<Target Name=\"Stage\" AfterTargets=\"Build\"><Copy SourceFiles=\"Legacy.dll\" DestinationFiles=\"../../src/Suite/obj/Debug/net11.0/Suite.dll\" /><Copy SourceFiles=\"Legacy.dll\" DestinationFiles=\"../../tests/Other.Tests/bin/Suite.dll\" /></Target>";
            Write("node_modules/Compat/Compat.csproj", Called("Legacy", Copies));
            static string Sln(string ends, string project) => string.Join(ends, "Microsoft Visual Studio Solution File, Format Version 12.00", "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"One\", \"" + project + "\", \"{22222222-2222-2222-2222-222222222222}\"", "EndProject", "Global", "EndGlobal", "");
            var through = DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--no-build"), [Step("build", "tests/Other.Tests"), Step("build", "All.sln")], none);
            foreach (var ends in new[] { "\r\n", "\r", "\n" })
            {
                var how = ends.Replace("\r", "CR").Replace("\n", "LF");
                Write("All.sln", Sln(ends, "node_modules\\Compat\\Compat.csproj"));
                Assert.True(Doubted(Read(through)), how);
                Unproven(Decide(Read(through), App, [], Suite(), Tests(), Support()));
                // The same naming a project that was read: nothing in doubt.
                Write("All.sln", Sln(ends, "src\\Suite\\Suite.csproj"));
                Assert.False(Doubted(Read(through)), how);
                Assert.False(Marked(Read(through)), how);
                Strict(Decide(Read(through), App, [], Suite(), Tests(), Support()));
            }
            // Any other character a reader may end a line at leaves everything in doubt.
            foreach (var other in new[] { "\u0085", "\u2028", "\u2029", "\f", "\v" })
            {
                Write("All.sln", Sln("\n", "src\\Suite\\Suite.csproj").Replace("\nEndProject", other + "EndProject"));
                Assert.True(Marked(Read(through)), ((int)other[0]).ToString("x4"));
            }
        }
        if (part == 8)
        {
            // Something of the copy's build files wasn't read (here a solution that names a project that isn't there): the
            // step isn't strict whatever the work changed, and where nothing is asked of the work at all. So with each
            // other thing that holds for the whole step. The same with everything read is strict each time.
            Write("Bad.slnx", "<Solution><Project Path=\"src/Suite/Gone.csproj\" /></Solution>");
            var bad = Read(DotNetOrigin.Given(Step("test", "tests/Other.Tests", "--no-build"), [Step("build", "Bad.slnx")], none));
            Assert.True(Marked(bad));
            File.Delete(Path.Combine(copy.Path, "Bad.slnx"));
            var (clean, doubted) = (Read(), Read(null, "legacy/Suite.dll"));
            Assert.False(Marked(clean));
            Assert.True(Doubted(doubted));
            foreach (var work in new WorkChanged?[] { null, new WorkChanged([]), new WorkChanged([new ChangedPath(Tests_, "M")]), new WorkChanged([new ChangedPath("README.md", "M")]) })
            {
                var asked = work == null ? "no work" : work.Paths!.Count == 0 ? "nothing changed" : work.Paths[0].Path;
                StepOrigin On(BuildManifest build, bool cut, params ProcessLoads[] loads) => DotNetOrigin.Decide(0, build, loads, [], 3, windows, work, cut);
                var whole = Host(Suite(), Tests(), Support());
                Assert.True(Grade(On(clean, false, whole)) == OriginGrade.Strict, asked);
                var unread = On(bad, false, whole);
                Assert.True(Grade(unread) == OriginGrade.Unproven, asked + ": " + unread.Loaded.Why);
                Assert.True(Grade(On(clean, false, whole, new ProcessLoads("load-9.nettrace", [], Partial: true))) == OriginGrade.Unproven, asked + ", a part of the loads");
                Assert.True(Grade(On(clean, false, Host(Suite(), Tests(), Support(), (At("tests/Other.Tests/bin/x%y.dll"), null)))) == OriginGrade.Unproven, asked + ", a percent sign");
                Assert.True(Grade(On(doubted, false, whole)) == OriginGrade.Unproven, asked + ", an uncertain project loaded");
                Assert.True(Grade(On(clean, true, whole)) == OriginGrade.Unproven, asked + ", output not kept whole");
                // And the wrong code stays the wrong code through each.
                Assert.True(Grade(On(bad, true, Host((Suite().Item1, stale), Tests(), Support()))) == OriginGrade.NotCandidate, asked + ", stale");
            }
        }
        if (part == 9)
        {
            // A trace its process still holds to write to isn't all the process will have said: what it loaded isn't known
            // whole, and the step isn't strict on it. (Seen where the system tells who holds a file: Windows.) Let go, it is.
            var path = Path.Combine(traces.Path, "load-1.nettrace");
            File.WriteAllBytes(path, Trace([Suite().Item1, Tests().Item1, Support().Item1]));
            var build = Read();
            StepOrigin Now() => DotNetOrigin.Decide(0, build, DotNetOrigin.Loads(traces.Path, [.. build.Assemblies.Select(a => a.Name)]), [], 3, windows, new WorkChanged([new ChangedPath(App, "M")]));
            using (var writing = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                if (OperatingSystem.IsWindows())
                {
                    var open = Now();
                    Unproven(open);
                    Assert.Contains("couldn't be read, or not all of it", open.Loaded.Why);
                }
            }
            Strict(Now());
        }
        if (part == 10)
        {
            // What a process wrote counts as all it loaded only where it is whole by its own format: begun as one, every
            // block there to its end, and ended. One that stops short, in the middle of a path or between two blocks, one
            // with nothing in it, one of another form and one with more after its end are each a part, and nothing is strict
            // on a part: here the part left out is the older build the process went on to load.
            using var elsewhere = new TempFolder();
            var older = windows ? Path.Combine(elsewhere.Path, "Suite.dll") : elsewhere.Path + "/Suite.dll";
            File.WriteAllText(Path.Combine(elsewhere.Path, "Suite.dll"), "an older one");
            StepOrigin Of(params byte[][] files)
            {
                foreach (var old in Directory.GetFiles(traces.Path)) File.Delete(old);
                for (var i = 0; i < files.Length; i++) File.WriteAllBytes(Path.Combine(traces.Path, $"load-{i + 1}.nettrace"), files[i]);
                var build = Read();
                return DotNetOrigin.Decide(0, build, DotNetOrigin.Loads(traces.Path, [.. build.Assemblies.Select(a => a.Name)]), [], 3, windows, new WorkChanged([new ChangedPath(App, "M")]));
            }
            string[] genuine = [Tests().Item1, Support().Item1, Suite().Item1];
            var (good, full) = (Trace(genuine), Trace(genuine, [older]));
            Strict(Of(good));
            Assert.Equal(OriginGrade.NotCandidate, Grade(Of(full)));
            // Ended in the middle of the older file's path ("…Suite.d").
            var name = Encoding.Unicode.GetBytes(older);
            var from = full.AsSpan().IndexOf(name);
            Assert.True(from > good.Length - 1);
            var shortened = Of(full[..(from + name.Length - 4)]);
            Unproven(shortened);
            Assert.Contains("couldn't be read, or not all of it", shortened.Loaded.Why);
            // Ended where the first block ends, before the second.
            Assert.True(full.AsSpan().StartsWith(good.AsSpan(0, good.Length - 1)));
            Unproven(Of(full[..(good.Length - 1)]));
            // A second process's, with nothing in it, beside the whole one.
            Unproven(Of(good, []));
            // The paths as text and nothing of the format; the format's beginning alone; more after its end; no block of events at all.
            Unproven(Of(Encoding.Unicode.GetBytes("Nettrace\0" + string.Join('\0', genuine) + "\0")));
            Unproven(Of(good, good[..32]));
            Unproven(Of([.. good, 0]));
            Unproven(Of(good, Trace()));
            // The wrong code is still said first where it is seen at all.
            Assert.Equal(OriginGrade.NotCandidate, Grade(Of(full, [])));
            Strict(Of(good, Trace(genuine)));
        }
        if (part == 11)
        {
            // A file's path is taken from what a process wrote only as the whole text the runtime stored there, from the
            // character before it to the one after. Here the process loaded an older file in a folder whose name has a
            // character a path isn't read across ("?", a tab, "|"), and what follows that character is, as it happens,
            // the path of the copy's own build: read from there on, the genuine file would be what was hashed. Not strict.
            StepOrigin Traced(params string[] paths)
            {
                foreach (var old in Directory.GetFiles(traces.Path)) File.Delete(old);
                File.WriteAllBytes(Path.Combine(traces.Path, "load-1.nettrace"), Trace(paths));
                var build = Read();
                return DotNetOrigin.Decide(0, build, DotNetOrigin.Loads(traces.Path, [.. build.Assemblies.Select(a => a.Name)]), [], 3, windows, new WorkChanged([new ChangedPath(App, "M")]));
            }
            Strict(Traced(Tests().Item1, Support().Item1, Suite().Item1));
            foreach (var before in new[] { "/old?", "/old\t", "/old|", "/old\"", "/old<", "/old*", "/old\u0001", "/old/?", "x" })
            {
                var cut = Traced(Tests().Item1, Support().Item1, before + Suite().Item1);
                Assert.True(Grade(cut) == OriginGrade.Unproven, ((int)before[^1]).ToString("x") + " " + Grade(cut) + ": " + cut.Loaded.Why);
                Assert.Contains("couldn't be read, or not all of it", cut.Loaded.Why);
            }
        }
    }

    /// <summary>
    /// A trace as the runtime writes one, for what is read of it here: the format's beginning, its Trace object, one
    /// block of events for each of <paramref name="blocks"/> holding those paths as the loader's events carry them, and its end.
    /// </summary>
    internal static byte[] Trace(params string[][] blocks)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        void Kind(string name, int version)
        {
            w.Write((byte)5); w.Write((byte)5); w.Write((byte)1);
            w.Write(version); w.Write(version); w.Write(name.Length); w.Write(Encoding.ASCII.GetBytes(name));
            w.Write((byte)6);
        }
        w.Write("Nettrace"u8); w.Write(20); w.Write("!FastSerialization.1"u8);
        Kind("Trace", 4);
        w.Write(new byte[48]);
        w.Write((byte)6);
        foreach (var paths in blocks)
        {
            Kind("EventBlock", 2);
            var events = Encoding.Unicode.GetBytes("\0" + string.Join('\0', paths) + "\0");
            w.Write(events.Length);
            while (stream.Position % 4 != 0) w.Write((byte)0);
            w.Write(events);
            w.Write((byte)6);
        }
        w.Write((byte)1);
        w.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// Every test file the runner said it tested has to be seen: loaded by a process, as the build of the one project
    /// that builds it. One it named that no process is seen to have loaded may have run on anything (its process left
    /// nothing to read), so another's good loads don't stand in for it. And a file it named outside the copy is not
    /// the copy's tests, whatever was loaded. With nothing named in output read whole, the test process is known by a
    /// declared test project's own build, as before.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_test_file_the_runner_named_has_to_be_seen_loaded_as_its_projects_own_build(bool windows)
    {
        using var copy = new TempFolder();
        using var other = new TempFolder();
        string At(string path) => windows ? Path.Combine(copy.Path, path.Replace('/', Path.DirectorySeparatorChar)) : copy.Path + "/" + path;
        string Out(string name) => windows ? Path.Combine(other.Path, name) : other.Path + "/" + name;
        var (app, a, b, stale) = (new string('a', 64), new string('b', 64), new string('c', 64), new string('d', 64));
        var build = new BuildManifest(copy.Path, [new BuiltAssembly("App.dll", false, [app], "src/App"), new BuiltAssembly("A.Tests.dll", true, [a], "tests/A"), new BuiltAssembly("B.Tests.dll", true, [b], "tests/B")]);
        var (fa, fb) = (At("tests/A/bin/A.Tests.dll"), At("tests/B/bin/B.Tests.dll"));
        var hostA = Host((fa, a), (At("tests/A/bin/App.dll"), app));
        var hostB = new ProcessLoads("load-200.nettrace", [new LoadedModule(fb, b), new LoadedModule(At("tests/B/bin/App.dll"), app)]);
        // What a named file holds where no process loaded it from where it lies (a copy of it elsewhere was loaded): as the file on a disk would say.
        StepOrigin Decide(string[] tested, params ProcessLoads[] processes) => DotNetOrigin.Decide(0, build, processes, tested, 3, windows, new WorkChanged([new ChangedPath("src/App/Code.cs", "M")]), hashOf: file => file == fb ? b : null);
        void Strict(StepOrigin o) => Assert.True(Grade(o) == OriginGrade.Strict, "not strict: " + o.Loaded.Why);
        void Unproven(StepOrigin o, string says)
        {
            Assert.True(Grade(o) == OriginGrade.Unproven, Grade(o) + ": " + o.Loaded.Why);
            Assert.Contains(says, o.Loaded.Why);
        }

        // Both named, both seen: strict. So where the second was loaded from a copy of it elsewhere, the same contents.
        Strict(Decide([fa, fb], hostA, hostB));
        Strict(Decide([fa, fb], hostA, new ProcessLoads("load-200.nettrace", [new LoadedModule(Out("B.Tests.dll"), b), new LoadedModule(Out("App.dll"), app)])));
        // The second named, and no process seen that loaded it.
        Unproven(Decide([fa, fb], hostA), "no process was seen");
        Assert.Contains("B.Tests.dll", Decide([fa, fb], hostA).Loaded.Why);
        // Seen, with an older build of the application: the wrong code, as ever.
        Assert.Equal(OriginGrade.NotCandidate, Grade(Decide([fa, fb], hostA, new ProcessLoads("load-200.nettrace", [new LoadedModule(fb, b), new LoadedModule(At("tests/B/bin/App.dll"), stale)]))));
        // Named inside the copy, and no project's build: seen or not, it is nobody's.
        Unproven(Decide([fa, At("tests/C/bin/C.Tests.dll")], hostA), "no process was seen");
        // Named outside the copy: with the copy's own named too, and alone (the declared test project's build was loaded all the same).
        Unproven(Decide([fa, Out("A.Tests.dll")], hostA), "outside the copy");
        Unproven(Decide([Out("A.Tests.dll")], hostA), "outside the copy");
        // The controls: one named and seen; and nothing named at all.
        Strict(Decide([fa], hostA));
        Strict(Decide([], hostA));
        Strict(Decide([], hostA, hostB));

        // One project that builds its tests twice (two frameworks), each build named by the runner: each named file has
        // to be seen by its own contents. The process that loaded the first doesn't stand in for the second.
        var (a10, a11) = (new string('1', 64), new string('2', 64));
        var twice = new BuildManifest(copy.Path, [new BuiltAssembly("App.dll", false, [app], "src/App"), new BuiltAssembly("A.Tests.dll", true, [a10, a11], "tests/A")]);
        var (f10, f11) = (At("tests/A/bin/net10.0/A.Tests.dll"), At("tests/A/bin/net11.0/A.Tests.dll"));
        var host10 = Host((f10, a10), (At("tests/A/bin/net10.0/App.dll"), app));
        var host11 = new ProcessLoads("load-200.nettrace", [new LoadedModule(f11, a11), new LoadedModule(At("tests/A/bin/net11.0/App.dll"), app)]);
        // What each named file holds, where no process loaded it from where it lies: as the files on a disk would say.
        var holds = new Dictionary<string, string?> { [f10] = a10, [f11] = a11 };
        StepOrigin Twice(string[] tested, params ProcessLoads[] processes) => DotNetOrigin.Decide(0, twice, processes, tested, 3, windows, new WorkChanged([new ChangedPath("src/App/Code.cs", "M")]), hashOf: file => holds.GetValueOrDefault(file));
        Strict(Twice([f10, f11], host10, host11));
        Unproven(Twice([f10, f11], host10), "no process was seen");
        Assert.Contains("net11.0", Twice([f10, f11], host10).Loaded.Why);
        Unproven(Twice([f10, f11], host11), "no process was seen");
        // The second loaded from a copy of it elsewhere, with the contents of the file that was named: seen.
        Strict(Twice([f10, f11], host10, new ProcessLoads("load-200.nettrace", [new LoadedModule(Out("A.Tests.dll"), a11), new LoadedModule(Out("App.dll"), app)])));
        // A copy elsewhere of the first's contents is the first again, and not the second.
        Unproven(Twice([f10, f11], host10, new ProcessLoads("load-200.nettrace", [new LoadedModule(Out("A.Tests.dll"), a10), new LoadedModule(Out("App.dll"), app)])), "no process was seen");
        // What the second named file holds can't be read, or is what the first holds: which process ran which isn't told apart.
        holds[f11] = null;
        Unproven(Twice([f10, f11], host10, new ProcessLoads("load-200.nettrace", [new LoadedModule(Out("A.Tests.dll"), a11), new LoadedModule(Out("App.dll"), app)])), "no process was seen");
        holds[f11] = a10;
        Unproven(Twice([f10, f11], host10), "no process was seen");
        holds[f11] = a11;
        // One named, one seen; and nothing named.
        Strict(Twice([f10], host10));
        Strict(Twice([f11], host11));
        Strict(Twice([], host10));
        // What the named files hold is asked once for each, and everything goes by that one answer. Here neither was
        // loaded from where it lies (one process loaded a copy elsewhere with the first's contents), and what reading them
        // gives changes between one asking and the next, as two files of the same contents would whose reading fails in
        // turn: asked again and again, each could be found to hold what was loaded at a moment the other couldn't be read.
        var (reads, asked) = (0, new List<string>());
        string? Switching(string path)
        {
            asked.Add(path);
            return path == (++reads <= 5 ? f10 : f11) ? a10 : null;
        }
        var copied = Host((Out("A.Tests.dll"), a10), (Out("App.dll"), app));
        var switched = DotNetOrigin.Decide(0, twice, [copied], [f10, f11], 3, windows, new WorkChanged([new ChangedPath("src/App/Code.cs", "M")]), hashOf: Switching);
        Unproven(switched, "no process was seen");
        Assert.True(asked.Count == asked.Distinct().Count() && asked.Count <= 2, "asked: " + string.Join(", ", asked.Select(Path.GetDirectoryName).Select(Path.GetFileName)));
        // Two files that hold the same, read steadily: not told apart. Two that differ, each loaded from a copy elsewhere: both seen.
        holds[f11] = a10;
        Unproven(Twice([f10, f11], copied), "no process was seen");
        holds[f11] = a11;
        Strict(Twice([f10, f11], copied, new ProcessLoads("load-200.nettrace", [new LoadedModule(Out("net11/A.Tests.dll"), a11), new LoadedModule(Out("net11/App.dll"), app)])));
    }

    /// <summary>
    /// Through the runner: what the runner said it tested is read once, and what is done with it (whether it tested
    /// somewhere else; where its tests took their code from) is done with that one reading. A reading that was given
    /// up is never taken for no name, and a file named outside the copy is never strict.
    /// </summary>
    [Fact]
    public async Task Through_the_runner_what_the_runner_named_is_read_once_and_a_reading_given_up_or_a_file_outside_the_copy_is_never_strict()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        f.Start(DotNetProject.Files("<"));
        var candidate = f.Branch("work", ("src/App/Booking.cs", DotNetProject.Booking("<=")));
        var profile = EngineeringVerificationTests.Fixture.Profile(new CheckStep { Executable = "dotnet", Arguments = ["test", "tests/App.Tests", "-nologo", "--logger", "trx;LogFileName=tests.trx", "--results-directory", "TestResults"], TimeoutSeconds = 600, Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/tests.trx" });
        using var own = new TempFolder();
        var outside = Path.Combine(own.Path, "elsewhere", "App.Tests.dll");
        async Task<(StepEvidence Step, int Asked)> Run(Func<int, string, RunnerNames> names)
        {
            var asked = 0;
            var runner = new CheckRunner(f.Store, temp: own.Path) { RunnerSaid = output => names(++asked, output) };
            var e = await runner.RunAsync(f.Repo.Root, f.Run, profile, candidate, f.Base, everyStep: true);
            Assert.True(e.Steps!.Single().Origin != null, e.Note + "\n" + f.Log(e));
            return (e.Steps!.Single(), asked);
        }

        // As it is read: the runner names the copy's test file, and the step is strict.
        var (whole, once) = await Run((_, output) => TestReports.Named(output));
        Assert.True(OriginRules.Grade(whole.Origin!) == OriginGrade.Strict, whole.Origin!.Loaded.Why);
        Assert.Equal((null, true, 1), (whole.Elsewhere, whole.InCopy, once));

        // The reading given up the first time it is asked, and a file outside the copy the next time: asked once, and not strict.
        var (givenUp, asked) = await Run((time, _) => time == 1 ? new([], false) : new([outside], true));
        Assert.True(OriginRules.Grade(givenUp.Origin!) == OriginGrade.Unproven, OriginRules.Grade(givenUp.Origin!) + ": " + givenUp.Origin!.Loaded.Why);
        Assert.Contains("wasn't kept whole", givenUp.Origin!.Loaded.Why);
        Assert.Equal((null, false, 1), (givenUp.Elsewhere, givenUp.InCopy, asked));

        // A file outside the copy named beside the copy's own: said to be elsewhere, and not strict.
        var (elsewhere, _) = await Run((_, output) => new([.. TestReports.Named(output).Files, outside], true));
        Assert.Equal((outside, false), (elsewhere.Elsewhere, elsewhere.InCopy));
        Assert.True(OriginRules.Grade(elsewhere.Origin!) == OriginGrade.Unproven, OriginRules.Grade(elsewhere.Origin!) + ": " + elsewhere.Origin!.Loaded.Why);
        Assert.Contains("outside the copy", elsewhere.Origin!.Loaded.Why);
    }

    /// <summary>What a runner said it tested is read with whether the reading went through: one given up names nothing, and says so.</summary>
    [Fact]
    public void What_the_runner_named_is_read_with_whether_it_was_read_through()
    {
        const string Said = "  Determining projects to restore...\n  Test run for C:\\elsewhere\\App.Tests.dll (.NETCoreApp,Version=v10.0)\nPassed!\n";
        var read = TestReports.Named(Said);
        Assert.True(read.Whole);
        Assert.Equal([@"C:\elsewhere\App.Tests.dll"], read.Files);
        var quiet = TestReports.Named("Passed!\n");
        Assert.Equal((true, 0), (quiet.Whole, quiet.Files.Count));
        var givenUp = TestReports.Named(Said, _ => throw new System.Text.RegularExpressions.RegexMatchTimeoutException());
        Assert.Equal((false, 0), (givenUp.Whole, givenUp.Files.Count));
    }

    /// <summary>
    /// A test process that takes a while to end (here a thread of the tests' own that outlives them by two seconds) is
    /// given the time to end in order: the runner would stop it a tenth of a second after the tests are done, and what
    /// it wrote of its loads would then stop short, which is never strict. On a busy machine an ordinary test process
    /// takes that long to end, so without this the same check is strict one time and not the next.
    /// </summary>
    [Fact]
    public async Task Through_the_runner_a_test_process_that_is_slow_to_end_is_given_time_to_finish_what_it_writes_of_its_loads()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        const string Lingers = "public class BookingTests\n{\n    static BookingTests() => new System.Threading.Thread(() => System.Threading.Thread.Sleep(2000)) { IsBackground = false }.Start();\n    [Xunit.Fact] public void Contained() => Xunit.Assert.True(App.Booking.Overlap(9, 12, 10, 11));\n}\n";
        f.Start([.. DotNetProject.Files("<").Where(file => file.Path != "tests/App.Tests/BookingTests.cs"), ("tests/App.Tests/BookingTests.cs", Lingers)]);
        var candidate = f.Branch("work", ("src/App/Booking.cs", DotNetProject.Booking("<=")));
        var profile = EngineeringVerificationTests.Fixture.Profile(new CheckStep { Executable = "dotnet", Arguments = ["test", "tests/App.Tests", "-nologo", "--logger", "trx;LogFileName=tests.trx", "--results-directory", "TestResults"], TimeoutSeconds = 600, Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/tests.trx" });
        using var own = new TempFolder();
        // Whatever the machine these tests run on says of how long a test process is given, this step has the runner's own.
        var told = new List<string?>();
        var e = await new CheckRunner(f.Store, temp: own.Path) { Parent = Surroundings("VSTEST_TESTHOST_SHUTDOWN_TIMEOUT"), Environments = (what, _, environment) => told.Add(what + " " + environment.GetValueOrDefault("VSTEST_TESTHOST_SHUTDOWN_TIMEOUT")) }.RunAsync(f.Repo.Root, f.Run, profile, candidate, f.Base, everyStep: true);
        var step = e.Steps!.Single();
        Assert.Equal(["started 10000", "read 10000"], told);
        Assert.Equal((0, 1), (step.ExitCode, step.Executed));
        Assert.True(step.Origin != null && OriginRules.Grade(step.Origin) == OriginGrade.Strict, (step.Origin == null ? "no origin" : OriginRules.Grade(step.Origin) + ": " + step.Origin.Loaded.Why) + "\n" + f.Log(e));
    }

    /// <summary>The time a traced step's test process is given to end is set only where the person's own environment doesn't say.</summary>
    [Fact]
    public void A_traced_steps_test_process_is_given_time_to_end_unless_the_environment_already_says_how_long()
    {
        Assert.Equal("10000", DotNetOrigin.Environment("x", _ => null)["VSTEST_TESTHOST_SHUTDOWN_TIMEOUT"]);
        Assert.False(DotNetOrigin.Environment("x", name => name == "VSTEST_TESTHOST_SHUTDOWN_TIMEOUT" ? "250" : null).ContainsKey("VSTEST_TESTHOST_SHUTDOWN_TIMEOUT"));
        Assert.Equal("1", DotNetOrigin.Environment("x", _ => "anything")["DOTNET_EnableEventPipe"]);
    }

    /// <summary>The environment this process has, without the names given: what a test's checks are run from, so that what it sees doesn't depend on the machine's.</summary>
    private static Dictionary<string, string> Surroundings(params string[] without)
    {
        var all = new Dictionary<string, string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables()) all[e.Key.ToString()!] = e.Value?.ToString() ?? "";
        foreach (var name in without) all.Remove(name);
        return all;
    }

    /// <summary>
    /// A build takes every variable of its environment as a property of that name, and the runner gives a step
    /// variables of its own beside the ones the checks are run from. An application whose project file gives such a
    /// name a value only where it has none, and embeds the file in the folder of that name, is built from another
    /// file in the step than the default says. The work changed only that other file, and the tests load a helper
    /// project and never the application: the step isn't strict, whether the variable is one the runner adds for a
    /// watched step, one it gives every step, or any one of the environment the checks are run from. The control is
    /// the same copy and the same change with no such variable anywhere: the default is what was built, the changed
    /// file is no part of any build, and the step is strict.
    /// </summary>
    [Theory]
    [InlineData("VSTEST_TESTHOST_SHUTDOWN_TIMEOUT", "100", "10000", null, false)]
    [InlineData("VSLANG", "0", "1033", null, false)]
    [InlineData("ORIGIN_FIXTURE_PICK", "a", "b", "b", false)]
    [InlineData("ORIGIN_FIXTURE_PICK", "a", "b", null, true)]
    public async Task Through_the_runner_a_build_file_that_reads_a_variable_of_the_steps_own_environment_isnt_settled_on_its_default(string name, string fallback, string other, string? set, bool strict)
    {
        using var f = new EngineeringVerificationTests.Fixture();
        f.Start(Picking(name, fallback, other));
        var candidate = f.Branch("work", ($"src/App/{other}/help.md", "# Help\n\nChanged.\n"));
        var profile = EngineeringVerificationTests.Fixture.Profile(new CheckStep { Executable = "dotnet", Arguments = ["test", "tests/Suite.Tests", "-nologo", "--logger", "trx;LogFileName=tests.trx", "--results-directory", "TestResults"], TimeoutSeconds = 600, Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/tests.trx" });
        // What the checks are run from holds the name only where the row says so, and never how long a test process is given to end: the runner's own value is what the step has.
        var parent = Surroundings(name, "VSTEST_TESTHOST_SHUTDOWN_TIMEOUT");
        if (set != null) parent[name] = set;
        using var own = new TempFolder();
        var e = await new CheckRunner(f.Store, temp: own.Path) { Parent = parent }.RunAsync(f.Repo.Root, f.Run, profile, candidate, f.Base, everyStep: true);
        var step = e.Steps!.Single();
        Assert.True((step.ExitCode, step.Executed) == (0, 1), f.Log(e));
        // The build itself says which of the two files it took.
        Assert.Contains("embeds=" + (strict ? fallback : other) + "/help.md", f.Log(e));
        Assert.NotNull(step.Origin);
        var said = OriginRules.Grade(step.Origin!) + ": " + step.Origin!.Build.Why + " | " + step.Origin.Loaded.Why;
        Assert.DoesNotContain(step.Origin.Modules ?? [], m => m.Name == "App.dll");   // the application was never loaded
        if (strict) Assert.True(OriginRules.Grade(step.Origin) == OriginGrade.Strict, said + "\n" + f.Log(e));
        else
        {
            Assert.True(OriginRules.Grade(step.Origin) != OriginGrade.Strict, said);
            Assert.True(said.Contains("The work changed src/App (App.dll)") && said.Contains("and not App.dll as the copy built it"), said);
        }
    }

    /// <summary>
    /// An application whose project file gives <paramref name="name"/> a value only where it has none
    /// (<paramref name="fallback"/>) and embeds help.md from the folder of that name, with that folder and another
    /// (<paramref name="other"/>) both there; a helper project; and tests that refer to both and use the helper only.
    /// The build says in a warning which file it embedded.
    /// </summary>
    private static (string Path, string Content)[] Picking(string name, string fallback, string other)
    {
        const string Plain = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework></PropertyGroup>
            </Project>
            """;
        var app = $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
                <{name} Condition="'$({name})' == ''">{fallback}</{name}>
              </PropertyGroup>
              <ItemGroup>
                <EmbeddedResource Include="$({name})/help.md" />
              </ItemGroup>
              <Target Name="Say" BeforeTargets="Build"><Warning Text="embeds=@(EmbeddedResource)" /></Target>
            </Project>
            """;
        return
        [
            ("src/App/App.csproj", app), ("src/App/Booking.cs", DotNetProject.Booking("<")),
            ($"src/App/{fallback}/help.md", "# Help\n"), ($"src/App/{other}/help.md", "# Help\n"),
            ("src/FixtureSupport/FixtureSupport.csproj", Plain), ("src/FixtureSupport/Numbers.cs", "namespace FixtureSupport;\npublic static class Numbers { public static int Two() => 2; }\n"),
            ("tests/Suite.Tests/Suite.Tests.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><IsPackable>false</IsPackable></PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                    <PackageReference Include="xunit" Version="2.9.3" />
                    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                    <ProjectReference Include="../../src/App/App.csproj" />
                    <ProjectReference Include="../../src/FixtureSupport/FixtureSupport.csproj" />
                  </ItemGroup>
                </Project>
                """),
            ("tests/Suite.Tests/SuiteTests.cs", "public class SuiteTests { [Xunit.Fact] public void Holds() => Xunit.Assert.Equal(2, FixtureSupport.Numbers.Two()); }\n"),
        ];
    }

    // ---------------------------------------------------------------- a copy reached through a link

    /// <summary>A folder that leads to <paramref name="target"/>: a link where this machine lets one be made, and on Windows a junction where it doesn't.</summary>
    private static string LinkTo(string link, string target)
    {
        try { Directory.CreateSymbolicLink(link, target); }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            made.WaitForExit();
            Assert.Equal(0, made.ExitCode);
        }
        return link;
    }

    /// <summary>
    /// A folder's real path is where the links on the way to it lead: one above it, the folder itself, a link that
    /// leads to a link, and whatever follows a link whether it is there yet or not. A path with no link in it is given
    /// back as it was written, and so is any path where links aren't followed (as on Windows, where a process names
    /// its folder as it was reached).
    /// </summary>
    [Fact]
    public void A_folders_real_path_is_where_the_links_on_the_way_to_it_lead()
    {
        using var root = new TempFolder();
        var top = OriginPaths.Real(root.Path, true);
        var real = Directory.CreateDirectory(Path.Combine(top, "real", "deep")).Parent!.FullName;
        var (link, again) = (LinkTo(Path.Combine(top, "link"), real), LinkTo(Path.Combine(top, "again"), Path.Combine(top, "link")));
        try
        {
            Assert.Equal(Path.Combine(real, "deep"), OriginPaths.Real(Path.Combine(link, "deep"), true));
            Assert.Equal(real, OriginPaths.Real(link, true));
            Assert.Equal(Path.Combine(real, "deep"), OriginPaths.Real(Path.Combine(again, "deep"), true));
            Assert.Equal(Path.Combine(real, "not", "there"), OriginPaths.Real(Path.Combine(link, "not", "there"), true));
            Assert.Equal(Path.Combine(real, "deep"), OriginPaths.Real(Path.Combine(link, ".", "deep", "x", ".."), true));
            // Nothing to follow: as written, to the letter.
            var plain = Path.Combine(real, "deep") + Path.DirectorySeparatorChar;
            Assert.Same(plain, OriginPaths.Real(plain, true));
            Assert.Same(top, OriginPaths.Real(top, true));
            // Not followed where a process isn't moved by them.
            Assert.Equal(Path.Combine(link, "deep"), OriginPaths.Real(Path.Combine(link, "deep"), false));
            if (OperatingSystem.IsWindows()) Assert.Equal(Path.Combine(link, "deep"), OriginPaths.Real(Path.Combine(link, "deep")));
            else Assert.Equal(Path.Combine(real, "deep"), OriginPaths.Real(Path.Combine(link, "deep")));
        }
        finally { Directory.Delete(again); Directory.Delete(link); }
    }

    /// <summary>
    /// A copy whose folder was named through a link (macOS's temporary folder is under /var, a link to /private/var)
    /// while the build and the test process, started there, named it by its real path. The build's own list names
    /// the built file under the real path, and the process says it loaded from there. The copy's folder is put by its
    /// real path once, where it is first read, so the build is its project's and the step strict: a build made in
    /// the copy is never "not the candidate's" for how the copy's folder was written. Nothing else is looser for it:
    /// the list still has to name the file to the letter (read without the real path, the same list credits
    /// nothing), a build loaded from a folder that only looks like the copy's is still not the candidate's,
    /// and a copy whose folder needs no resolving reads as it did.
    /// </summary>
    /// <remarks>
    /// The second name is a link where the system lets a folder be read through one. This Windows doesn't (a
    /// junction a person made is refused as an untrusted mount point), so there it is the same folder written with
    /// the prefix "\\?\": another spelling the files can be reached by, which no build or process uses for it.
    /// </remarks>
    [Fact]
    public void A_copy_named_through_a_link_is_read_by_its_real_path_and_its_own_build_is_never_called_not_the_candidates()
    {
        using var root = new TempFolder();
        using var traces = new TempFolder();
        var top = OriginPaths.Real(root.Path, true);
        var real = Path.Combine(Directory.CreateDirectory(Path.Combine(top, "real")).FullName, "copy");
        var link = OperatingSystem.IsWindows() ? null : LinkTo(Path.Combine(top, "link"), Path.Combine(top, "real"));
        try
        {
            var given = link == null ? @"\\?\" + real : Path.Combine(link, "copy");
            static string Real(string path) => OperatingSystem.IsWindows() ? (path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path) : OriginPaths.Real(path, true);
            void Write(string at, string path, string text)
            {
                var full = Path.Combine(at, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }
            const string Bin = "tests/App.Tests/bin/Debug/net10.0/";
            // The copy, written through the name it was given by; the build's lists, as a build started there writes them: by the real path.
            Write(given, "src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            Write(given, "src/App/Booking.cs", DotNetProject.Booking("<"));
            Write(given, "tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"../../src/App/App.csproj\" /></ItemGroup></Project>");
            foreach (var (obj, text) in new[] { ("src/App/obj/Debug/net10.0/App.dll", "the build"), ("tests/App.Tests/obj/Debug/net10.0/App.Tests.dll", "the tests") })
            {
                Write(given, obj, text);
                Write(given, Bin + Path.GetFileName(obj), text);
                KeepList(real, obj, Path.GetFileNameWithoutExtension(obj) + ".csproj");
            }
            // A folder that looks like the copy's and isn't it, with two files of the same names made somewhere else.
            var other = Path.Combine(top, "real-other", "copy");
            foreach (var name in new[] { "App.dll", "App.Tests.dll" }) Write(other, Bin + name, "built somewhere else: " + name);

            StepOrigin Decide(BuildManifest build, string loadedFrom)
            {
                string At(string name) => Path.Combine(loadedFrom, Bin.Replace('/', Path.DirectorySeparatorChar), name);
                foreach (var old in Directory.GetFiles(traces.Path)) File.Delete(old);
                File.WriteAllBytes(Path.Combine(traces.Path, "load-1.nettrace"), Trace([At("App.Tests.dll"), At("App.dll")]));
                var loads = DotNetOrigin.Loads(traces.Path, [.. build.Assemblies.Select(a => a.Name)]);
                return DotNetOrigin.Decide(0, build, loads, [At("App.Tests.dll")], 3, null, new WorkChanged([new ChangedPath("src/App/Booking.cs", "M")]));
            }
            static string Said(StepOrigin o) => OriginRules.Grade(o) + ": " + o.Build.Why + " | " + o.Loaded.Why;

            // The copy named through the link, read by its real path: its own build, loaded from where the process said.
            var build = DotNetOrigin.Manifest(given, _ => false, real: Real);
            var o = Decide(build, real);
            Assert.True(OriginRules.Grade(o) != OriginGrade.NotCandidate, Said(o));
            Assert.True(OriginRules.Grade(o) == OriginGrade.Strict, Said(o));
            Assert.Equal(real, build.Folder);
            Assert.All(build.Assemblies, a => Assert.Single(a.Hashes));
            Assert.Contains(o.Modules!, m => m is { Name: "App.dll", InCopy: true, Matches: true });

            // The list still names the file to the letter: read with the folder as it was written, it credits nothing.
            Assert.All(DotNetOrigin.Manifest(given, _ => false, real: path => path).Assemblies, a => Assert.Empty(a.Hashes));
            // A build loaded from a folder that only looks like the copy's: not the candidate's, as ever.
            var foreign = Decide(build, other);
            Assert.True(OriginRules.Grade(foreign) == OriginGrade.NotCandidate, Said(foreign));
            Assert.Contains("outside the copy", foreign.Loaded.Why);
            // A copy whose folder needs no resolving: the same either way, and as it was.
            foreach (var same in new[] { DotNetOrigin.Manifest(real, _ => false, real: Real), DotNetOrigin.Manifest(real, _ => false, real: path => path) })
            {
                Assert.Equal(real, same.Folder);
                Assert.True(OriginRules.Grade(Decide(same, real)) == OriginGrade.Strict, Said(Decide(same, real)));
                Assert.True(OriginRules.Grade(Decide(same, other)) == OriginGrade.NotCandidate, Said(Decide(same, other)));
            }
        }
        finally { if (link != null) Directory.Delete(link); }
    }

    /// <summary>
    /// Through the runner, for real: the folder copies are made in is given through a link, and the copy is made,
    /// the step started and everything read under the folder's real path. What the build printed and what the test
    /// process loaded name the copy that way and no other, and the step is strict.
    /// </summary>
    [Fact]
    public async Task Through_the_runner_a_copy_made_in_a_folder_given_through_a_link_is_made_and_read_under_the_folders_real_path()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        f.Start(DotNetProject.Files("<"));
        var candidate = f.Branch("work", ("src/App/Booking.cs", DotNetProject.Booking("<=")));
        var profile = EngineeringVerificationTests.Fixture.Profile(new CheckStep { Executable = "dotnet", Arguments = ["test", "tests/App.Tests", "-nologo", "--logger", "trx;LogFileName=tests.trx", "--results-directory", "TestResults"], TimeoutSeconds = 600, Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/tests.trx" });
        using var own = new TempFolder();
        var top = OriginPaths.Real(own.Path, true);
        var real = Directory.CreateDirectory(Path.Combine(top, "real")).FullName;
        var link = LinkTo(Path.Combine(top, "link"), real);
        try
        {
            var e = await new CheckRunner(f.Store, temp: link) { Real = path => OriginPaths.Real(path, true), Parent = Surroundings("VSTEST_TESTHOST_SHUTDOWN_TIMEOUT") }
                .RunAsync(f.Repo.Root, f.Run, profile, candidate, f.Base, everyStep: true);
            var step = e.Steps!.Single();
            Assert.True(step.ExitCode == 0 && step.Origin != null, f.Log(e));
            var how = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var inCopy = step.Origin!.Modules!.Where(m => m.InCopy).ToList();
            Assert.Contains(inCopy, m => m.Name == "App.dll");
            Assert.All(inCopy, m => Assert.StartsWith(real + Path.DirectorySeparatorChar + "llamatree-check-", m.Path, how));
            Assert.DoesNotContain(link + Path.DirectorySeparatorChar, f.Log(e), how);
            Assert.True(OriginRules.Grade(step.Origin) == OriginGrade.Strict, OriginRules.Grade(step.Origin) + ": " + step.Origin.Build.Why + " | " + step.Origin.Loaded.Why + "\n" + f.Log(e));
            Assert.Empty(Directory.GetFileSystemEntries(real));   // and the copy is taken away from where it was made
        }
        finally { Directory.Delete(link); }
    }

    /// <summary>
    /// What reads a step's builds is given the very environment the step's process was started with: the same names
    /// with the same values, as read back from what was handed to the system. Every variable the runner gives a step
    /// is among them, and every name an earlier step was started with; and each is one the reader takes a build to
    /// have possibly been given as a property.
    /// </summary>
    [Fact]
    public async Task Through_the_runner_what_reads_a_steps_builds_is_given_the_very_environment_its_process_was_started_with()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        f.Start(DotNetProject.Files("<"));
        var candidate = f.Branch("work", ("src/App/Booking.cs", DotNetProject.Booking("<=")));
        var test = new CheckStep { Executable = "dotnet", Arguments = ["test", "tests/App.Tests", "-nologo", "--logger", "trx;LogFileName=tests.trx", "--results-directory", "TestResults"], TimeoutSeconds = 600, Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/tests.trx" };
        var profile = EngineeringVerificationTests.Fixture.Profile(new CheckStep { Executable = "dotnet", Arguments = ["build", "tests/App.Tests", "-nologo"], TimeoutSeconds = 600 }, test);
        var parent = Surroundings("VSTEST_TESTHOST_SHUTDOWN_TIMEOUT");
        (parent["ORIGIN_FIXTURE_PICK"], parent["LLAMATREE_ORIGIN_FIXTURE"]) = ("b", "kept from the step");
        var told = new List<(string What, int Step, IReadOnlyDictionary<string, string> Environment)>();
        using var own = new TempFolder();
        var e = await new CheckRunner(f.Store, temp: own.Path) { Parent = parent, Environments = (what, i, environment) => told.Add((what, i, environment)) }
            .RunAsync(f.Repo.Root, f.Run, profile, candidate, f.Base, everyStep: true);
        Assert.True(e.Steps!.All(s => s.ExitCode == 0), f.Log(e));
        Assert.Equal([("started", 0), ("started", 1), ("read", 1)], told.Select(t => (t.What, t.Step)));
        static string[] Lines(IReadOnlyDictionary<string, string> environment) => [.. environment.Select(v => v.Key + "=" + v.Value).Order(StringComparer.Ordinal)];
        var (built, started, read) = (told[0].Environment, told[1].Environment, told[2].Environment);
        Assert.Equal(Lines(started), Lines(read));
        // Everything the runner gives a step, by name: what a watched step is given, and what every step is.
        foreach (var name in new[] { "DOTNET_CLI_UI_LANGUAGE", "VSLANG", "VSTEST_TESTHOST_SHUTDOWN_TIMEOUT", "DOTNET_EnableEventPipe", "DOTNET_EventPipeConfig", "DOTNET_EventPipeOutputPath", "DOTNET_EventPipeRundown", "MSBUILDDISABLENODEREUSE", "DOTNET_CLI_USE_MSBUILD_SERVER", "UseSharedCompilation", "ORIGIN_FIXTURE_PICK" })
            Assert.True(started.ContainsKey(name) && read.ContainsKey(name), name);
        Assert.Equal(("10000", "1033", "b"), (read["VSTEST_TESTHOST_SHUTDOWN_TIMEOUT"], read["VSLANG"], read["ORIGIN_FIXTURE_PICK"]));
        Assert.False(started.ContainsKey("LLAMATREE_ORIGIN_FIXTURE") || read.ContainsKey("LLAMATREE_ORIGIN_FIXTURE"));
        Assert.All(built.Keys, name => Assert.True(read.ContainsKey(name), name));
        var given = DotNetOrigin.Given(test, [profile.Steps[0]], read);
        Assert.All(started.Keys.Concat(built.Keys), name => Assert.True(given.Ambient(name) && given.Possibly!(name), name));
    }

    /// <summary>The environment a step runs with is made in one place, from what the checks are run from: without the sign-in variables, with the runner's own, and with what a watched step is given unless it is already said.</summary>
    [Fact]
    public void A_steps_environment_is_what_the_checks_are_run_from_without_the_sign_ins_and_with_the_runners_own()
    {
        var parent = new Dictionary<string, string> { ["PATH"] = "p", ["VSLANG"] = "1031", ["ANTHROPIC_API_KEY"] = "k", ["GH_TOKEN"] = "t", ["VSTEST_TESTHOST_SHUTDOWN_TIMEOUT"] = "250" };
        var plain = CheckRunner.StepEnvironment(parent);
        Assert.Equal(["DOTNET_CLI_UI_LANGUAGE=en", "PATH=p", "VSLANG=1033", "VSTEST_TESTHOST_SHUTDOWN_TIMEOUT=250"], plain.Select(v => v.Key + "=" + v.Value).Order(StringComparer.Ordinal));
        var watched = CheckRunner.StepEnvironment(parent, "traces", new Dictionary<string, string> { ["PATH"] = "q" });
        Assert.Equal(("q", "250", "1", "false"), (watched["PATH"], watched["VSTEST_TESTHOST_SHUTDOWN_TIMEOUT"], watched["DOTNET_EnableEventPipe"], watched["UseSharedCompilation"]));
        parent.Remove("VSTEST_TESTHOST_SHUTDOWN_TIMEOUT");
        Assert.Equal("10000", CheckRunner.StepEnvironment(parent, "traces")["VSTEST_TESTHOST_SHUTDOWN_TIMEOUT"]);
        Assert.False(CheckRunner.StepEnvironment(parent).ContainsKey("VSTEST_TESTHOST_SHUTDOWN_TIMEOUT"));
        // With nothing given it is this process's own that is taken, and the runner's are still there.
        Assert.Equal(("en", "1033"), (CheckRunner.StepEnvironment()["DOTNET_CLI_UI_LANGUAGE"], CheckRunner.StepEnvironment()["VSLANG"]));
    }

    /// <summary>
    /// The same where a step is watched without the runner (<see cref="DotNetOrigin.ObserveAsync"/>): the same copy,
    /// the same change to the file the default doesn't name, and tests that never load the application. Not strict
    /// where the variable is one the step is given; strict where it is in neither what the step is run from nor that.
    /// </summary>
    [Fact]
    public async Task Watched_without_the_runner_a_build_file_that_reads_a_variable_the_step_is_given_isnt_settled_on_its_default()
    {
        using var root = new TempFolder();
        async Task<(StepOrigin Origin, string Said)> ObserveAsync(string folder, string name, string fallback, string other)
        {
            var copy = Path.Combine(root.Path, folder);
            foreach (var (path, text) in Picking(name, fallback, other))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy, path))!);
                File.WriteAllText(Path.Combine(copy, path), text);
            }
            var step = new CheckStep { Executable = "dotnet", Arguments = ["test", "tests/Suite.Tests", "-nologo"], TimeoutSeconds = 600 }.Recognised();
            var (ran, origin) = await DotNetOrigin.ObserveAsync(step, 0, copy, Path.Combine(root.Path, folder + "-traces"),
                work: new WorkChanged([new ChangedPath($"src/App/{other}/help.md", "M")]), parent: Surroundings(name, "VSTEST_TESTHOST_SHUTDOWN_TIMEOUT"));
            Assert.True(ran.ExitCode == 0, ran.Output);
            return (origin, ran.Output + "\n" + OriginRules.Grade(origin) + ": " + origin.Build.Why + " | " + origin.Loaded.Why);
        }
        var given = await ObserveAsync("given", "VSLANG", "0", "1033");
        Assert.Contains("embeds=1033/help.md", given.Said);
        Assert.True(OriginRules.Grade(given.Origin) != OriginGrade.Strict, given.Said);
        var added = await ObserveAsync("added", "VSTEST_TESTHOST_SHUTDOWN_TIMEOUT", "100", "10000");
        Assert.Contains("embeds=10000/help.md", added.Said);
        Assert.True(OriginRules.Grade(added.Origin) != OriginGrade.Strict, added.Said);
        var control = await ObserveAsync("control", "ORIGIN_FIXTURE_PICK", "a", "b");
        Assert.Contains("embeds=a/help.md", control.Said);
        Assert.True(OriginRules.Grade(control.Origin) == OriginGrade.Strict, control.Said);
    }

    /// <summary>
    /// Through the runner, as a check is run: the same command on the same candidate is strict where all it printed was
    /// kept, and not where a line of it was too long to keep whole, though the report's count is read either way and the
    /// test file's name happens to have survived. What the runner said it tested is only as whole as what was kept.
    /// </summary>
    [Fact]
    public async Task Through_the_runner_a_step_whose_output_wasnt_kept_whole_isnt_strict_and_the_same_kept_whole_is()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        // The build says a line as long as it is told to.
        const string Says = "<Project><Target Name=\"Say\" BeforeTargets=\"Build\" Condition=\"'$(Pad)' != ''\"><Warning Text=\"$([System.String]::new('x', $(Pad)))\" /></Target></Project>";
        f.Start([.. DotNetProject.Files("<"), ("Directory.Build.targets", Says)]);
        var candidate = f.Branch("work", ("src/App/Booking.cs", DotNetProject.Booking("<=")));
        static CheckStep Step(int pad) => new CheckStep { Executable = "dotnet", Arguments = ["test", "tests/App.Tests", "-nologo", "-p:Pad=" + pad, "--logger", "trx;LogFileName=tests.trx", "--results-directory", "TestResults"], TimeoutSeconds = 600, Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/tests.trx" };
        using var own = new TempFolder();
        var runner = new CheckRunner(f.Store, temp: own.Path);

        var whole = await runner.RunAsync(f.Repo.Root, f.Run, EngineeringVerificationTests.Fixture.Profile(Step(10)), candidate, f.Base, everyStep: true);
        var kept = whole.Steps!.Single();
        Assert.True(kept.Origin != null && OriginRules.Grade(kept.Origin) == OriginGrade.Strict, whole.Note + "\n" + kept.Origin?.Loaded.Why + "\n" + f.Log(whole));
        Assert.Equal((false, false, 1), (kept.Clipped, kept.Truncated, kept.Executed));

        var cut = await runner.RunAsync(f.Repo.Root, f.Run, EngineeringVerificationTests.Fixture.Profile(Step(CheckRunner.KeepLine + 100)), candidate, f.Base, everyStep: true);
        var shortened = cut.Steps!.Single();
        Assert.True(shortened.Clipped || shortened.Truncated, f.Log(cut));
        Assert.Equal((0, 1), (shortened.ExitCode, shortened.Executed));
        Assert.NotNull(shortened.Origin);
        Assert.True(OriginRules.Grade(shortened.Origin!) == OriginGrade.Unproven, OriginRules.Grade(shortened.Origin!) + ": " + shortened.Origin!.Loaded.Why);
        Assert.Contains("wasn't kept whole", shortened.Origin!.Loaded.Why);
    }

    /// <summary>A name an item is given as it is copied that can't be read may be any project's assembly's: everything is in doubt. One that keeps the file's own name is no other name.</summary>
    [Theory]
    [InlineData("<Content Include=\"fixtures/Legacy.dll\" CopyToOutputDirectory=\"Always\" TargetPath=\"$(Name).dll\" />", true)]
    [InlineData("<None Include=\"fixtures/Legacy.dll\" Link=\"%(Identity)\" />", true)]
    [InlineData("<None Include=\"fixtures/Legacy.dll\"><Link> Suite.dll </Link></None>", true)]
    [InlineData("<Content Include=\"fixtures/Legacy.dll\" TargetPath=\"lib/Legacy.dll\" />", false)]
    [InlineData("<Compile Include=\"../Support/**/*.cs\" Link=\"Shared\\%(RecursiveDir)%(Filename)%(Extension)\" />", false)]
    [InlineData("<Compile Include=\"../Support/Rates.cs\" Link=\"Rates.cs\" />", false)]
    public void A_name_given_on_copying_that_cant_be_read_leaves_everything_in_doubt(string item, bool unread) =>
        Assert.Equal(unread, Siblings(Command(), $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{item}</ItemGroup></Project>").Build.Loose!.Any(i => i.Pattern == DotNetOrigin.Unread));

    /// <summary>
    /// Off Windows a backslash is a letter of a name like another, and here it is read as what parts a path: a copy
    /// that holds a file or a folder with one in its name leaves everything in doubt there. A project file written
    /// with Windows' separators is read on any system as it always was.
    /// </summary>
    [Fact]
    public void A_name_with_a_backslash_in_it_leaves_everything_in_doubt_where_it_is_a_letter_of_the_name()
    {
        // Written with backslashes, read as Linux holds the copy: the paths are found.
        BuildManifest listed;
        using (var plain = new TempFolder())
        {
            foreach (var (path, text) in new[] { ("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"..\\Support\\Rates.cs\" /></ItemGroup></Project>"),
                ("tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /><ProjectReference Include=\"..\\..\\src\\App\\App.csproj\" /></ItemGroup></Project>") })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(plain.Path, path))!);
                File.WriteAllText(Path.Combine(plain.Path, path), text);
            }
            listed = DotNetOrigin.Manifest(plain.Path, windows: false);
        }
        Assert.Empty(listed.Loose!);
        Assert.Contains(new Included("Compile", "src/Support/Rates.cs"), listed.Assemblies.Single(a => a.Name == "App.dll").Includes!);
        // The name itself, as each system holds it.
        Assert.True(DotNetOrigin.SplitByBackslash("App\\Nested", windows: false));
        Assert.False(DotNetOrigin.SplitByBackslash("App.Nested", windows: false));
        Assert.False(DotNetOrigin.SplitByBackslash("App\\Nested", windows: true));
        // A folder called "App\Nested" under src/Support, with a project that compiles "../Rates.cs": that is
        // src/Support/Rates.cs, and read with the name parted in two it would be src/Support/App/Rates.cs. Only a
        // system that can hold such a name can show it.
        if (OperatingSystem.IsWindows()) return;
        using var copy = new TempFolder();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy.Path, path))!);
            File.WriteAllText(Path.Combine(copy.Path, path), text);
        }
        Write("src/Support/Support.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("src/Support/App\\Nested/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include=\"../Rates.cs\" /></ItemGroup></Project>");
        Assert.Contains(DotNetOrigin.Manifest(copy.Path).Loose!, i => i.Pattern == DotNetOrigin.Unread);
    }

    /// <summary>
    /// Whitespace in a build file is what MSBuild makes of it or a doubt, never trimmed away: "$( Shared )" is no
    /// reference to Shared (MSBuild makes nothing of it), a property's value keeps the spaces around it, and only the
    /// entries of an item's list lose theirs. Each row was tried with the installed MSBuild.
    /// </summary>
    [Theory]
    // "$( Shared )" and "$(Shared )" come to nothing: the file is ../Support/Rates.cs, not the one under sub.
    [InlineData("<Shared>sub/</Shared>", "$( Shared )../Support/Rates.cs", null)]
    [InlineData("<Shared>sub/</Shared>", "$(Shared )../Support/Rates.cs", null)]
    // The value ends with a space: the file is "../Support/ Rates.cs".
    [InlineData("<Shared>../Support/ </Shared>", "$(Shared)Rates.cs", null)]
    [InlineData("<Shared> ../Support/</Shared>", "$(Shared)Rates.cs", null)]
    [InlineData("<Shared>\n  ../Support/\n</Shared>", "$(Shared)Rates.cs", null)]
    // The same through another property.
    [InlineData("<Shared>sub/</Shared><Alias>$( Shared )../Support/</Alias>", "$(Alias)Rates.cs", null)]
    [InlineData("<Shared>../Support/ </Shared><Alias>$(Shared)</Alias>", "$(Alias)/Rates.cs", null)]
    [InlineData("<Shared>../Support/</Shared><Alias> $(Shared)</Alias>", "$(Alias)Rates.cs", null)]
    // A condition that compares the value with spaces around it never holds: the property isn't given at all.
    [InlineData("<Shared Condition=\"' $(Shared) ' == ''\">../Support/</Shared>", "$(Shared)Rates.cs", null)]
    // The controls: with a separator at the end of the value or after the reference, through another property, under
    // "if it is empty" written with spaces between its parts, and an item's list with spaces around its entries.
    [InlineData("<Shared>../Support/</Shared>", "$(Shared)Rates.cs", "src/Support/Rates.cs")]
    [InlineData("<Shared>../Support</Shared>", "$(Shared)/Rates.cs", "src/Support/Rates.cs")]
    [InlineData("<Shared>../Support</Shared><Alias>$(Shared)/</Alias>", "$(Alias)Rates.cs", "src/Support/Rates.cs")]
    [InlineData("<Shared Condition=\" '$(Shared)' == '' \">../Support/</Shared>", "$(Shared)Rates.cs", "src/Support/Rates.cs")]
    [InlineData("", "  ../Support/Rates.cs ;\n   ../Support/More.cs  ;", "src/Support/More.cs;src/Support/Rates.cs")]
    public void Whitespace_in_a_build_file_is_what_MSBuild_makes_of_it_or_a_doubt(string properties, string include, string? files)
    {
        var (build, decide, app) = Siblings(Command(), $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{properties}</PropertyGroup><ItemGroup><Compile Include=\"{include}\" /></ItemGroup></Project>");
        var o = decide("src/Support/Rates.cs", []);
        Assert.True(Grade(o) != OriginGrade.Strict, "strict: " + o.Loaded.Why);
        if (files == null) Assert.Contains(new Included("Compile", DotNetOrigin.Unread), build.Loose!);
        else
        {
            Assert.Empty(build.Loose!);
            Assert.Equal(files.Split(';'), build.Assemblies.Single(a => a.Name == "App.dll").Includes!.Select(i => i.Pattern).Order());
            Assert.Equal(OriginGrade.Strict, Grade(decide("src/Support/Rates.cs", [app])));
        }
    }

    /// <summary>The same where a value isn't a folder: a declaration, a name, a file said to be depended upon, a file brought in, a value the command line gives, a line of a build's list.</summary>
    [Fact]
    public void Whitespace_around_a_declaration_a_dependency_an_import_or_a_given_value_is_not_trimmed_away()
    {
        const string Plain = "<Project Sdk=\"Microsoft.NET.Sdk\" />";
        const string Staged = "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"$(Stage)/Rates.cs\" /></ItemGroup></Project>";
        // "<IsTestProject> true </IsTestProject>" isn't 'true' to any condition that asks.
        static string Declared(string value) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><IsTestProject>{value}</IsTestProject></PropertyGroup><ItemGroup><ProjectReference Include=\"../../src/App/App.csproj\" /></ItemGroup></Project>";
        Assert.True(Siblings(Command(), Plain, Declared("true")).Build.Assemblies.Single(a => a.Name == "App.Tests.dll").Test);
        Assert.False(Siblings(Command(), Plain, Declared(" true ")).Build.Assemblies.Single(a => a.Name == "App.Tests.dll").Test);
        // A file an item is said to depend on, written with spaces around it, is kept with them.
        static string Upon(string value) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><EmbeddedResource Include=\"../Support/Rates.resx\"><DependentUpon>{value}</DependentUpon></EmbeddedResource></ItemGroup></Project>";
        Assert.Empty(Siblings(Command(), Upon("Rates.cs")).Build.Loose!);
        Assert.Empty(Siblings(Command(), Upon("%( Filename ).cs")).Build.Loose!);   // MSBuild reads what is said of an item with spaces inside the brackets
        Assert.Contains(Siblings(Command(), Upon(" Rates.cs ")).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        // What is said of an item is one value and no list: where a reference's file is, or a file a property names, with spaces around it or ";" in it, is kept so.
        static string Hint(string value) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Reference Include=\"Lib\"><HintPath>{value}</HintPath></Reference></ItemGroup></Project>";
        Assert.Empty(Siblings(Command(), Hint("../Support/lib/Lib.dll")).Build.Loose!);
        foreach (var value in new[] { " ../Support/lib/Lib.dll ", "../Support/lib/Lib.dll;../Support/lib/Other.dll" })
            Assert.Contains(Siblings(Command(), Hint(value)).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        static string Icon(string value) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><ApplicationIcon>{value}</ApplicationIcon></PropertyGroup></Project>";
        Assert.Empty(Siblings(Command(), Icon("../Support/app.ico")).Build.Loose!);
        foreach (var value in new[] { " ../Support/app.ico", "../Support/app.ico;../Support/more.ico" })
            Assert.Contains(Siblings(Command(), Icon(value)).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        Assert.Contains(Siblings(Command(), Upon("Rates.cs;More.cs")).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        // A folder given from the root of a disk with a space after it.
        Assert.Contains(Siblings(Command("-p:Stage=" + Path.GetTempPath() + " "), Staged).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        // A file brought in.
        static string Brings(string project) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"{project}\" /></Project>";
        (string, string) shared = ("src/Support/Shared.props", "<Project />");
        Assert.Empty(Siblings(Command(), Brings("../Support/Shared.props"), null, shared).Build.Loose!);
        Assert.Contains(Siblings(Command(), Brings(" ../Support/Shared.props "), null, shared).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        // A value the command line gives keeps its spaces; a name with one before it is refused by MSBuild (MSB4177), and is nothing given for certain here.
        Assert.Empty(Siblings(Command("-p:Stage=../Support"), Staged).Build.Loose!);
        Assert.Contains(Siblings(Command("-p:Stage= ../Support"), Staged).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        Assert.Contains(Siblings(Command("-p:Stage=../Support "), Staged).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        Assert.Null(Command("-p: Stage=../Support").Value("Stage"));
        Assert.True(Command("-p: Stage=../Support").Possibly("Stage"));
        // An option of dotnet that gives a property gives it as "-p:" would: what the project's file says of it is no longer certain.
        const string Flavoured = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Configuration>Debug</Configuration></PropertyGroup><ItemGroup><Compile Include=\"$(Configuration)/../../Support/Rates.cs\" /></ItemGroup></Project>";
        Assert.Equal(["src/Support/Rates.cs"], Siblings(Command(), Flavoured).Build.Assemblies.Single(a => a.Name == "App.dll").Includes!.Select(i => i.Pattern));
        foreach (var option in new[] { new[] { "-c", "Release" }, ["--configuration=Release"], ["--configuration:Release"], ["-cRelease"] })
            Assert.Contains(new Included("Compile", DotNetOrigin.Unread), Siblings(Command(option), Flavoured).Build.Loose!);
        Assert.Empty(Siblings(Command("--collect", "Code Coverage", "--filter", "Category=Fast", "-v", "q", "--no-restore", "--logger", "trx"), Flavoured).Build.Loose!);
        // One that keeps the projects referred to from being built, by dotnet's name for it or MSBuild's: the build loaded may be one made before.
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        Assert.False(DotNetOrigin.Given(Step("test", "tests/App.Tests", "-c", "Release")).Unknown);
        foreach (var option in new[] { "--no-dependencies", "-isolate", "-isolate:true", "/irc:cache.bin", "-inputResultsCaches:cache.bin", "-p:BuildProjectReferences=false" })
            Assert.True(DotNetOrigin.Given(Step("test", "tests/App.Tests", option)).Unknown, option);
    }

    /// <summary>
    /// A property that names a file, or a project's assembly, given on the check's command line is read as the copy's
    /// own file giving it would be: the file named is every project's, and a name or a value that can't be read leaves everything in doubt.
    /// </summary>
    [Fact]
    public void A_file_or_a_name_the_command_line_gives_a_project_is_read_as_the_projects_file_giving_it_is()
    {
        const string Plain = "<Project Sdk=\"Microsoft.NET.Sdk\" />";
        var (icon, decide, app) = Siblings(Command("-p:ApplicationIcon=../Support/app.ico"), Plain);
        Assert.Empty(icon.Loose!);
        Assert.Contains(new Included("ApplicationIcon", "src/Support/app.ico"), icon.Assemblies.Single(a => a.Name == "App.dll").Includes!);
        Assert.Contains("The work changed src/App (App.dll)", decide("src/Support/app.ico", []).Loaded.Why);
        Assert.Equal(OriginGrade.Strict, Grade(decide("src/Support/app.ico", [app])));
        // Given by an earlier step, in a way that isn't read, or with a value that can't be read: in doubt.
        static CheckStep Step(params string[] arguments) => new() { Executable = "dotnet", Arguments = [.. arguments] };
        Assert.Contains(new Included("ApplicationIcon", "src/Support/app.ico"), Siblings(DotNetOrigin.Given(Step("test"), [Step("build", "-p:ApplicationIcon=../Support/app.ico")]), Plain).Build.Assemblies.Single(a => a.Name == "App.dll").Includes!);
        foreach (var given in new[] { Command("--filter", "ApplicationIcon=x"), Command("-p:ApplicationIcon=../Support/料金.ico"), DotNetOrigin.Given(Step("test"), [Step("build", "-p:ApplicationIcon=a,b")]),
            Command("-p:AssemblyName=Support"), Command("--filter", "TargetName=Support"), DotNetOrigin.Given(Step("test"), [Step("build", "-p:AssemblyName=Support")]) })
            Assert.Contains(Siblings(given, Plain).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        // On a build made before, what an earlier step gave it counts the same; with nothing of the kind given, nothing is in doubt.
        Assert.Contains(Siblings(DotNetOrigin.Given(Step("test", "--no-build"), [Step("build", "-p:AssemblyName=Support")]), Plain).Build.Loose!, i => i.Pattern == DotNetOrigin.Unread);
        Assert.Contains(new Included("ApplicationIcon", "src/Support/app.ico"), Siblings(DotNetOrigin.Given(Step("test", "--no-build"), [Step("build", "-p:ApplicationIcon=../Support/app.ico")]), Plain).Build.Assemblies.Single(a => a.Name == "App.dll").Includes!);
        Assert.Empty(Siblings(DotNetOrigin.Given(Step("test", "--no-build"), [Step("build", "-c", "Release")]), Plain).Build.Loose!);
        // Whether a project is a test project, given on the command line, is no longer what its own file says.
        Assert.True(Siblings(Command(), Plain).Build.Assemblies.Single(a => a.Name == "App.Tests.dll").Test);
        Assert.False(Siblings(Command("-p:IsTestProject=true"), Plain).Build.Assemblies.Single(a => a.Name == "App.Tests.dll").Test);
        // The control: another property given, and nothing is in doubt.
        Assert.Empty(Siblings(Command("-p:Version=1.2.3", "-c", "Release"), Plain).Build.Loose!);
    }

    /// <summary>A property that names a file the build reads is read as an item is.</summary>
    [Fact]
    public void A_file_a_project_names_by_a_property_is_that_projects()
    {
        using var copy = new TempFolder();
        Directory.CreateDirectory(Path.Combine(copy.Path, "src", "App"));
        File.WriteAllText(Path.Combine(copy.Path, "src", "App", "App.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><ApplicationIcon>..\\..\\art\\app.ico</ApplicationIcon><AssemblyOriginatorKeyFile>../../keys/app.snk</AssemblyOriginatorKeyFile><Nullable>enable</Nullable></PropertyGroup></Project>");
        Assert.Equal([("ApplicationIcon", "art/app.ico"), ("AssemblyOriginatorKeyFile", "keys/app.snk")], Assert.Single(DotNetOrigin.Manifest(copy.Path).Assemblies).Includes!.Select(i => (i.Item, i.Pattern)).Order());
    }

    /// <summary>
    /// A build file any project may read that gives IsTestProject as anything but a plain true leaves no project's
    /// own declaration certain: it may be read after the project's file and say otherwise.
    /// </summary>
    [Theory]
    [InlineData("<Project><PropertyGroup><IsTestProject>false</IsTestProject></PropertyGroup></Project>", false)]
    [InlineData("<Project><PropertyGroup><IsTestProject Condition=\"'$(MSBuildProjectName)' == 'App'\">true</IsTestProject></PropertyGroup></Project>", false)]
    [InlineData("<Project><Target Name=\"T\"><PropertyGroup><IsTestProject>$(X)</IsTestProject></PropertyGroup></Target></Project>", false)]
    [InlineData("<Project><ItemGroup><PackageReference Remove=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>", false)]
    [InlineData("<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>", true)]
    [InlineData("<Project><!-- <IsTestProject>false</IsTestProject> --></Project>", true)]
    public void A_declaration_stands_only_while_no_build_file_in_the_copy_says_otherwise(string targets, bool test)
    {
        using var copy = new TempFolder();
        Directory.CreateDirectory(Path.Combine(copy.Path, "tests", "Suite"));
        File.WriteAllText(Path.Combine(copy.Path, "tests", "Suite", "Suite.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>");
        File.WriteAllText(Path.Combine(copy.Path, "Directory.Build.targets"), targets);
        Assert.Equal(test, Assert.Single(DotNetOrigin.Manifest(copy.Path).Assemblies).Test);
    }

    /// <summary>
    /// A build file any project may be given is nobody's own wherever it lies and whatever folder it is in: one
    /// under docs is no documentation.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_shared_build_file_among_the_documentation_is_still_a_build_file(bool windows)
    {
        var p = new Place(windows);
        string helper = new('e', 64);
        var tests = (p.TestBin(p.Copy, "App.Tests.dll"), (string?)NewTests);
        var build = new BuildManifest(p.Copy,
        [
            new BuiltAssembly("App.dll", false, [New], "src/App"), new BuiltAssembly("Support.dll", false, [helper], "src/Support"),
            new BuiltAssembly("App.Tests.dll", true, [NewTests], "tests/App.Tests"),
        ]);
        foreach (var path in new[] { "docs/Shared.projitems", "docs/build/Common.targets", "doc/Version.props", "docs/All.proj", "docs/Flags.user", "docs/App.csproj.user" })
        {
            var o = DotNetOrigin.Decide(0, build, [Host(tests, (p.TestBin(p.Copy, "Support.dll"), helper))], [tests.Item1], 3, windows, new WorkChanged([new ChangedPath(path, "M")]));
            Assert.True(Grade(o) == OriginGrade.Unproven, path + " strict: " + o.Loaded.Why);
            Assert.Contains($"The work changed {path}, which is in no project's folder in the copy", o.Loaded.Why);
        }
        // What is written for people there is documentation still.
        Assert.Equal(OriginGrade.Strict, Grade(DotNetOrigin.Decide(0, build, [Host(tests, (p.TestBin(p.Copy, "Support.dll"), helper))], [tests.Item1], 3, windows, new WorkChanged([new ChangedPath("docs/guide.md", "M")]))));
    }

    /// <summary>
    /// A link among the copy's folders is marked and not gone into: what lies behind it is somewhere else, and
    /// nothing found there is taken for the copy's. A folder that can't be listed is marked as well.
    /// </summary>
    [Fact]
    public void A_linked_folder_is_marked_and_not_gone_into_and_a_folder_that_cant_be_listed_is_marked()
    {
        using var copy = new TempFolder();
        using var elsewhere = new TempFolder();
        Directory.CreateDirectory(Path.Combine(copy.Path, "src", "App"));
        File.WriteAllText(Path.Combine(copy.Path, "src", "App", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(elsewhere.Path, "Other.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"x/**/*.cs\" /></ItemGroup></Project>");
        File.WriteAllText(Path.Combine(elsewhere.Path, "Shared.props"), "<Project><ItemGroup><Compile Include=\"$(MSBuildThisFileDirectory)y.cs\" /></ItemGroup></Project>");
        var link = Path.Combine(copy.Path, "src", "Linked");
        try { Directory.CreateSymbolicLink(link, elsewhere.Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!OperatingSystem.IsWindows()) return;
            using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, elsewhere.Path]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            made.WaitForExit();
            Assert.Equal(0, made.ExitCode);
        }
        try
        {
            var listed = DotNetOrigin.Manifest(copy.Path);
            Assert.Equal("App.dll", Assert.Single(listed.Assemblies).Name);
            Assert.Equal([("", DotNetOrigin.Unread)], listed.Loose!.Select(i => (i.Item, i.Pattern)));
        }
        finally { Directory.Delete(link); }

        // A folder that can't be listed: what it holds wasn't read.
        var closed = Path.Combine(copy.Path, "src", "Closed");
        Directory.CreateDirectory(closed);
        Assert.Empty(DotNetOrigin.Manifest(copy.Path).Loose!);
        if (OperatingSystem.IsWindows())
        {
            static int Icacls(params string[] arguments)
            {
                using var ran = Process.Start(new ProcessStartInfo("icacls.exe", arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
                ran.StandardOutput.ReadToEnd();
                ran.WaitForExit();
                return ran.ExitCode;
            }
            Assert.Equal(0, Icacls(closed, "/deny", "*S-1-1-0:(RD)"));
            try { Assert.Equal([("", DotNetOrigin.Unread)], DotNetOrigin.Manifest(copy.Path).Loose!.Select(i => (i.Item, i.Pattern))); }
            finally { Icacls(closed, "/remove:d", "*S-1-1-0"); }
        }
        else if (Environment.UserName != "root")
        {
            File.SetUnixFileMode(closed, UnixFileMode.None);
            try { Assert.Equal([("", DotNetOrigin.Unread)], DotNetOrigin.Manifest(copy.Path).Loose!.Select(i => (i.Item, i.Pattern))); }
            finally { File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        }
    }

    /// <summary>
    /// A path is a test by a word of it, not by letters inside another word: "Latest" and "Inspector" are no tests,
    /// and what was a test by its name or a folder above it still is.
    /// </summary>
    [Theory]
    [InlineData("tests/App.Tests/BookingTests.cs", true)]
    [InlineData("src/App/BookingTest.cs", true)]
    [InlineData("UnitTest1.cs", true)]
    [InlineData("test_booking.py", true)]
    [InlineData("booking_test.go", true)]
    [InlineData("booking.spec.ts", true)]
    [InlineData("src/__tests__/booking.js", true)]
    [InlineData("spec/booking_spec.rb", true)]
    [InlineData("Specs/BookingSpecs.cs", true)]
    [InlineData("TESTS/BOOKING.CS", true)]
    [InlineData("src/XMLTests.cs", true)]
    [InlineData("conftest.py", true)]
    [InlineData("testdata/rates.json", true)]
    [InlineData("src/testutils.py", true)]
    [InlineData("IntegrationTesting/Run.cs", true)]
    [InlineData("unittests/a.py", true)]
    [InlineData("shared/LatestRates.cs", false)]
    [InlineData("src/App/Inspector.cs", false)]
    [InlineData("src/Contest/Entry.cs", false)]
    [InlineData("src/fastest.py", false)]
    [InlineData("src/App/Specification.cs", false)]
    [InlineData("src/App/Testimonials.cs", false)]
    [InlineData("src/App/AspectRatio.cs", false)]
    [InlineData("src/App/Booking.cs", false)]
    public void A_path_is_a_test_by_a_word_of_it_and_not_by_letters_inside_another_word(string path, bool test) =>
        Assert.Equal(test, ProbeChoice.IsTest(path));

    /// <summary>
    /// What counts as written for people only: a documentation ending, or a file named exactly README, LICENSE,
    /// CHANGELOG or NOTICE with no ending or a documentation one. Nothing with a source, project or settings ending
    /// is documentation, whatever it is called and wherever it is.
    /// </summary>
    [Theory]
    [InlineData("README", true)]
    [InlineData("LICENSE", true)]
    [InlineData("src/App/README.md", true)]
    [InlineData("NOTICE.txt", true)]
    [InlineData("changelog.rst", true)]
    [InlineData("docs/guide.html", true)]
    [InlineData("docs/teams.md", true)]
    [InlineData("notes.txt", true)]
    [InlineData("src/App/LicenseValidator.cs", false)]
    [InlineData("src/App/License.cs", false)]
    [InlineData("src/App/ReadmeWriter.fs", false)]
    [InlineData("NoticeBoard.py", false)]
    [InlineData("src/App/Changelog.resx", false)]
    [InlineData("src/Licensing/Licensing.csproj", false)]
    [InlineData("README.props", false)]
    [InlineData("LicenseValidator", false)]
    [InlineData("docs/samples/Program.cs", false)]
    [InlineData("docs/samples/Sample.csproj", false)]
    [InlineData("doc/conf.json", false)]
    public void A_file_is_documentation_by_its_ending_or_its_exact_name_and_never_with_a_source_or_project_ending(string path, bool documentation) =>
        Assert.Equal(documentation, ProbeChoice.IsDocumentation(path));

    /// <summary>
    /// A step that is "dotnet test" by its command and whose processes say nothing of what they load (as one on .NET
    /// Framework does; here, a script of that name that runs the suite). Looking into it changes nothing of what the
    /// step came to: it ran once and passed as it would have, its origin says nothing was shown and why, and a file
    /// broken in a copy is then what decides, as for any step nothing watched.
    /// </summary>
    [Fact]
    public async Task A_dotnet_step_that_says_nothing_of_what_it_loaded_keeps_its_own_result_and_is_then_asked_with_a_broken_file()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        using var tools = new TempFolder();
        f.Start([("tests/A.t", "ok\n"), ("tests/B.t", "ok\n"), ("lib.py", "x = 1\n"), .. EngineeringVerificationTests.Fixture.Suite, .. EngineeringVerificationTests.Fixture.Reads]);
        var fake = Path.Combine(tools.Path, OperatingSystem.IsWindows() ? "dotnet.cmd" : "dotnet");
        File.WriteAllText(fake, OperatingSystem.IsWindows() ? "@echo off\r\necho started>>\"%~dp0starts.txt\"\r\ncall .\\reads.cmd\r\nexit /b %errorlevel%\r\n" : "#!/bin/sh\necho started >> \"$(dirname \"$0\")/starts.txt\"\nexec sh reads.sh\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var step = new CheckStep { Executable = fake, Arguments = ["test"], TimeoutSeconds = 60, Tests = true, NamePattern = @"^ran (\S+)" };
        Assert.True(DotNetOrigin.Applies(step));
        var profile = EngineeringVerificationTests.Fixture.Profile(step);
        var candidate = f.Branch("work", ("lib.py", "x = 2\n"));
        int Starts() => File.Exists(Path.Combine(tools.Path, "starts.txt")) ? File.ReadAllLines(Path.Combine(tools.Path, "starts.txt")).Length : 0;

        // Looked into, the step ran once and came to what it comes to without: passed, two tests by name.
        var looked = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, candidate);
        Assert.Equal(1, Starts());
        var plain = await f.Runner.RunAsync(f.Repo.Root, f.Run, profile, candidate, origin: false);
        var (with, without) = (looked.Steps!.Single(), plain.Steps!.Single());
        Assert.Equal((CheckOutcome.Passed, StepOutcome.Passed, 0, 2), (looked.Outcome, with.Outcome, with.ExitCode, with.Executed));
        Assert.Equal((plain.Outcome, without.Outcome, without.ExitCode, without.Executed, plain.Note), (looked.Outcome, with.Outcome, with.ExitCode, with.Executed, looked.Note));
        Assert.Null(without.Origin);
        // Its origin says what was looked for and that nothing was shown, with the reason; nothing is held against the step for it.
        var origin = with.Origin!;
        Assert.Equal(("dotnet", OriginState.Shown, OriginState.NotShown, OriginState.NotShown, OriginGrade.Unproven), (origin.Adapter, origin.Tests.State, origin.Build.State, origin.Loaded.State, OriginRules.Grade(origin)));
        Assert.Equal("No process said what it loaded.", origin.Loaded.Why);
        Assert.False(origin.IsSettled());

        // Judged: nothing watched it, so a file is broken in a copy, and its tests coming out differently is what passes it.
        var verifier = new Verifier(f.Runner);
        var before = await verifier.BaselineAsync(f.Run, profile, [], null, default);
        var e = await verifier.CandidateAsync(f.Run, profile, candidate, before, null, [], default);
        Assert.True(e.Outcome == CheckOutcome.Passed, e.Note);
        Assert.Equal(("lib.py", OriginGrade.Noticed, "probe"), (e.Broke, OriginRules.Grade(e.Steps!.Single().Origin!), e.Steps!.Single().Origin!.Adapter));
        Assert.Contains(e.Reasons!, r => r.Contains("No process said what it loaded. So a file was broken in a copy"));
    }

    /// <summary>
    /// A Node step that names the application's module: after the step, its own node is asked where it finds that
    /// module, in the copy. Found inside the copy, the step passes as a preview and no file is broken; a module that
    /// isn't found shows nothing, and a broken file decides. The step itself is run once either way.
    /// </summary>
    [NeedsToolFact("node")]
    public async Task A_node_step_that_names_its_module_is_asked_where_it_finds_it_once_and_passes_as_a_preview()
    {
        using var f = new EngineeringVerificationTests.Fixture();
        f.Start(("lib.mjs", "export const x = 1;\n"),
            // Two tests: one that uses the module, and one that doesn't and runs whatever the module holds.
            ("run.mjs", "console.log('ran suite.alone');\ntry { const { x } = await import('./lib.mjs'); if (typeof x !== 'number') throw new Error('x'); console.log('ran suite.uses'); }\ncatch { console.log('  Failed suite.uses [1 ms]'); process.exitCode = 1; }\n"));
        CheckStep Step(string? module) => new() { Executable = "node", Arguments = ["run.mjs"], TimeoutSeconds = 60, Tests = true, NamePattern = @"^ran (\S+)", OriginModule = module };
        var candidate = f.Branch("work", ("lib.mjs", "export const x = 2;\n"));
        var verifier = new Verifier(f.Runner);
        var named = EngineeringVerificationTests.Fixture.Profile(Step("./lib.mjs"));
        var before = await verifier.BaselineAsync(f.Run, named, [], null, default);
        Assert.Equal((CheckOutcome.Passed, true), (before.Outcome, before.Noticed));

        var e = await verifier.CandidateAsync(f.Run, named, candidate, before, null, [], default);
        Assert.True(e.Outcome == CheckOutcome.Passed, e.Note + "\n" + f.Log(e));
        var origin = e.Steps!.Single().Origin!;
        Assert.Equal(("node", true, OriginState.NotApplicable, OriginState.Shown, OriginState.Shown, OriginGrade.Preview), (origin.Adapter, origin.Preview, origin.Build.State, origin.Tests.State, origin.Loaded.State, OriginRules.Grade(origin)));
        Assert.Contains("inside the copy", origin.Loaded.Why);
        Assert.Equal((null, null), (e.Broke, e.Probes));   // asked, and answered: no file was broken
        Assert.Contains(e.Reasons!, r => r.Contains("This is a preview"));
        Assert.Contains("preview (build not applicable, tests ran shown, code loaded shown, behaviour not applicable)", EngineeringBoard.StepText(e.Steps!.Single()));
        // The step ran once; the asking is a command of its own after it, kept in the same output.
        var log = f.Log(e);
        Assert.Equal(1, log.Split("$ node run.mjs").Length - 1);
        Assert.Equal(1, log.Split("ran suite.uses").Length - 1);
        Assert.Contains("[asked node where it finds ./lib.mjs]", log);

        // A module that isn't there shows nothing: the step's result stands, and a broken file decides.
        var missing = EngineeringVerificationTests.Fixture.Profile(Step("./nowhere.mjs"));
        var fell = await verifier.CandidateAsync(f.Run, missing, candidate, await verifier.BaselineAsync(f.Run, missing, [], null, default), null, [], default);
        Assert.True(fell.Outcome == CheckOutcome.Passed, fell.Note);
        Assert.Equal(("lib.mjs", OriginGrade.Noticed), (fell.Broke, OriginRules.Grade(fell.Steps!.Single().Origin!)));
        Assert.Contains(fell.Reasons!, r => r.Contains("isn't found as a file from the folder the step runs in") && r.Contains("So a file was broken in a copy"));

        // Not named, nothing is asked.
        var unasked = await f.Runner.RunAsync(f.Repo.Root, f.Run, EngineeringVerificationTests.Fixture.Profile(Step(null)), candidate);
        Assert.Null(unasked.Steps!.Single().Origin);
    }

    // ---------------------------------------------------------------- Python and Node (preview)

    [Theory, InlineData(true), InlineData(false)]
    public void Where_python_finds_the_module_is_held_against_the_copy_and_marked_a_preview(bool windows)
    {
        var p = new Place(windows);
        string Says(string? file, string? error = null) => "warming up\n" + ModuleProbe.Marker + JsonSerializer.Serialize(new { module = "booking", file, python = "/usr/bin/python3", error }) + "\n";

        var inside = ModuleProbe.Decide(0, "python", Says(p.In(p.Copy, "booking.py")), p.Copy, 4, windows);
        Assert.Equal((OriginState.Shown, OriginState.NotApplicable, true, "python"), (inside.Loaded.State, inside.Build.State, inside.Preview, inside.Adapter));
        Assert.Equal(OriginGrade.Preview, Grade(inside));
        var verdict = OriginRules.Assess("python -m pytest", inside);
        Assert.Equal(CheckOutcome.Passed, verdict.Outcome);
        Assert.Contains("This is a preview", verdict.Note);

        // Installed from the folder the run was started in ("pip install -e"): the copy's tests would import that.
        var outside = ModuleProbe.Decide(0, "python", Says(p.In(p.Original, "booking.py")), p.Copy, 4, windows);
        Assert.Equal((OriginState.Contradicted, OriginGrade.NotCandidate), (outside.Loaded.State, Grade(outside)));
        Assert.Contains(p.In(p.Original, "booking.py"), outside.Loaded.Why);

        Assert.Equal(OriginState.NotShown, ModuleProbe.Decide(0, "python", Says(null, "not found"), p.Copy, 4, windows).Loaded.State);
        Assert.Equal(OriginState.NotShown, ModuleProbe.Decide(0, "python", "Traceback (most recent call last):\n", p.Copy, 4, windows).Loaded.State);
        Assert.Equal(OriginState.NotShown, ModuleProbe.Decide(0, "python", ModuleProbe.Marker + "{not json\n", p.Copy, 4, windows).Loaded.State);
        // Found inside the copy, and no test seen to run: not a pass of any grade.
        Assert.Equal(OriginGrade.Unproven, Grade(ModuleProbe.Decide(0, "python", Says(p.In(p.Copy, "booking.py")), p.Copy, null, windows)));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Where_node_resolves_the_module_is_held_against_the_copy_for_require_and_for_import(bool windows)
    {
        var p = new Place(windows);
        string Says(string? cjs, string? esm, params string[] errors) => ModuleProbe.Marker + JsonSerializer.Serialize(new { module = "booking", node = "/usr/bin/node", cjs, esm, errors }) + "\n";
        var (mine, theirs) = (p.In(p.Copy, "node_modules/booking/index.js"), p.In(p.Original, "node_modules/booking/index.js"));

        var both = ModuleProbe.Decide(0, "node", Says(mine, p.In(p.Copy, "node_modules/booking/index.mjs")), p.Copy, 2, windows);
        Assert.Equal((OriginState.Shown, true, OriginGrade.Preview), (both.Loaded.State, both.Preview, Grade(both)));
        Assert.Equal(2, both.Modules!.Count);

        // One way of loading it leads outside the copy: that is enough.
        Assert.Equal(OriginState.Contradicted, ModuleProbe.Decide(0, "node", Says(mine, theirs), p.Copy, 2, windows).Loaded.State);
        Assert.Equal(OriginState.Contradicted, ModuleProbe.Decide(0, "node", Says(theirs, null, "import: ERR_MODULE_NOT_FOUND"), p.Copy, 2, windows).Loaded.State);

        // Found one way only, inside the copy: shown, with the other way's failure said.
        var one = ModuleProbe.Decide(0, "node", Says(mine, null, "import: ERR_MODULE_NOT_FOUND"), p.Copy, 2, windows);
        Assert.Equal(OriginState.Shown, one.Loaded.State);
        Assert.Contains("ERR_MODULE_NOT_FOUND", one.Loaded.Why);

        // A module built into node is in no folder, and one that isn't found shows nothing.
        Assert.Equal(OriginState.NotShown, ModuleProbe.Decide(0, "node", Says("fs", "node:fs"), p.Copy, 2, windows).Loaded.State);
        Assert.Equal(OriginState.NotShown, ModuleProbe.Decide(0, "node", Says(null, null, "require: MODULE_NOT_FOUND", "import: ERR_MODULE_NOT_FOUND"), p.Copy, 2, windows).Loaded.State);
    }

    [Fact]
    public void The_probe_is_run_by_the_steps_own_interpreter_and_a_command_that_names_none_has_no_probe()
    {
        static CheckStep Step(string executable, params string[] arguments) => new() { Executable = executable, Arguments = [.. arguments] };
        Assert.Equal(("python", "python3", "-c"), ModuleProbe.For(Step("python3", "-m", "pytest"), "booking") is { } a ? (a.Kind, a.Executable, a.Arguments[0]) : default);
        Assert.Equal(["-3.12", "-c", ModuleProbe.PythonScript, "booking"], ModuleProbe.For(Step("py", "-3.12", "-m", "pytest"), "booking")!.Arguments);
        Assert.Equal(["run", "python", "-c", ModuleProbe.PythonScript, "booking"], ModuleProbe.For(Step("uv", "run", "pytest"), "booking")!.Arguments);
        var full = OperatingSystem.IsWindows() ? @"C:\tools\node.exe" : "/opt/node/bin/node";
        Assert.Equal(("node", full), ModuleProbe.For(Step(full, "--test"), "./src/booking.js") is { } n ? (n.Kind, n.Executable) : default);
        Assert.Equal(("node", "node"), ModuleProbe.For(Step("npx", "vitest", "run"), "booking") is { } v ? (v.Kind, v.Executable) : default);
        Assert.Null(ModuleProbe.For(Step("pytest"), "booking"));   // a console script: which Python runs it isn't in its command
        Assert.Null(ModuleProbe.For(Step("dotnet", "test"), "App"));
    }

    [NeedsToolFact("node")]
    public async Task Node_itself_says_where_a_module_resolves_from_inside_the_copy_and_above_it()
    {
        using var root = new TempFolder();
        var copy = Path.Combine(root.Path, "copy");
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root.Path, path))!);
            File.WriteAllText(Path.Combine(root.Path, path), text);
        }
        // The copy's own package, loadable both ways; and a package of another name installed in a folder above the copy, as one left by an earlier install is.
        Write("copy/node_modules/booking/package.json", """{ "name": "booking", "main": "index.js", "exports": { "require": "./index.js", "import": "./index.mjs" } }""");
        Write("copy/node_modules/booking/index.js", "exports.overlap = (a, b, c, d) => Math.max(a, c) < Math.min(b, d);\n");
        Write("copy/node_modules/booking/index.mjs", "export const overlap = (a, b, c, d) => Math.max(a, c) < Math.min(b, d);\n");
        Write("copy/src/local.js", "exports.x = 1;\n");
        Write("node_modules/calendar/package.json", """{ "name": "calendar", "main": "index.js" }""");
        Write("node_modules/calendar/index.js", "exports.days = 7;\n");
        var step = new CheckStep { Executable = "node", Arguments = ["--test"] };

        async Task<StepOrigin> AskAsync(string module)
        {
            var ran = await ModuleProbe.RunAsync(ModuleProbe.For(step, module)!, copy);
            Assert.True(ran.ExitCode == 0, ran.Output);
            return ModuleProbe.Decide(0, "node", ran.Output, copy, 1);
        }

        var mine = await AskAsync("booking");
        Assert.True(mine.Loaded.State == OriginState.Shown, mine.Loaded.Why);
        Assert.Equal(["index.js", "index.mjs"], mine.Modules!.Select(m => OriginPaths.NameOf(m.Path)).Order());
        Assert.All(mine.Modules!, m => Assert.True(m.InCopy));

        var local = await AskAsync("./src/local.js");
        Assert.True(local.Loaded.State == OriginState.Shown, local.Loaded.Why);

        var above = await AskAsync("calendar");
        Assert.True(above.Loaded.State == OriginState.Contradicted, above.Loaded.Why);
        Assert.Contains("outside the copy", above.Loaded.Why);

        Assert.Equal(OriginState.NotShown, (await AskAsync("no-such-package")).Loaded.State);
        Assert.Equal(OriginState.NotShown, (await AskAsync("node:fs")).Loaded.State);
    }

    [NeedsToolFact("python")]
    public async Task Python_itself_says_where_a_module_is_found_from_the_folder_the_step_runs_in()
    {
        var (python, first) = Tools.Find("python")!.Value;
        using var root = new TempFolder();
        var copy = Path.Combine(root.Path, "copy");
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "booking.py"), "raise SystemExit('the module is found, and not run')\n");
        var step = new CheckStep { Executable = python, Arguments = [.. first, "-m", "pytest"] };

        var ran = await ModuleProbe.RunAsync(ModuleProbe.For(step, "booking")!, copy);
        Assert.True(ran.ExitCode == 0, ran.Output);
        var mine = ModuleProbe.Decide(0, "python", ran.Output, copy, 1);
        Assert.True(mine.Loaded.State == OriginState.Shown, mine.Loaded.Why);

        // One of Python's own, outside the copy; and one that isn't there.
        var json = ModuleProbe.Decide(0, "python", (await ModuleProbe.RunAsync(ModuleProbe.For(step, "json")!, copy)).Output, copy, 1);
        Assert.Equal(OriginState.Contradicted, json.Loaded.State);
        var none = ModuleProbe.Decide(0, "python", (await ModuleProbe.RunAsync(ModuleProbe.For(step, "no_such_module_here")!, copy)).Output, copy, 1);
        Assert.Equal(OriginState.NotShown, none.Loaded.State);
    }

    // ---------------------------------------------------------------- which file to break

    private static readonly IReadOnlyList<SourceFile> Sources = [new("src/Generated/Huge.cs", 900_000), new("src/Booking.cs", 400), new("src/Calendar.cs", 2_000), new("src/Rooms.cs", 1_500)];

    [Fact]
    public void Test_only_work_beside_a_large_unrelated_source_file_tries_what_the_baseline_showed_the_tests_cover()
    {
        ChangedPath[] changed = [new("tests/BookingTests.cs", "M")];

        // The starting commit showed the tests notice Booking.cs, and go on passing with the largest file broken.
        var plan = ProbeChoice.Plan(changed, [new ProbeTried("src/Generated/Huge.cs", false, false), new ProbeTried("src/Booking.cs", true, false)], Sources);
        Assert.Equal((WorkKind.TestOnly, false), (plan.Work, plan.OwnOnly));
        Assert.Equal("src/Booking.cs", plan.Files[0]);
        Assert.DoesNotContain("src/Generated/Huge.cs", plan.Files);   // seen not to matter there: not a sign of anything here
        Assert.True(plan.Files.Count <= ProbeChoice.Bound);
        Assert.Contains("each one tried is recorded", plan.Outcome);

        // Nothing known from the starting commit: the file named as the changed test is comes first, then the others by size, within the bound.
        var blind = ProbeChoice.Plan(changed, [], Sources);
        Assert.Equal(["src/Booking.cs", "src/Generated/Huge.cs", "src/Calendar.cs"], blind.Files);
        Assert.Equal(["src/Booking.cs"], ProbeChoice.Plan(changed, [], Sources, bound: 1).Files);
        // A file that only stopped the build there comes after one the tests noticed.
        Assert.Equal(["src/Rooms.cs", "src/Calendar.cs", "src/Booking.cs"], ProbeChoice.Plan(changed, [new ProbeTried("src/Calendar.cs", true, true), new ProbeTried("src/Rooms.cs", true, false)], Sources).Files);

        // Each file tried is recorded, and the trying stops when the tests themselves notice one.
        var tried = new List<ProbeTried>();
        Assert.Equal("src/Booking.cs", ProbeChoice.Next(blind, tried));
        tried.Add(new ProbeTried("src/Booking.cs", false, false));
        Assert.Equal("src/Generated/Huge.cs", ProbeChoice.Next(blind, tried));
        tried.Add(new ProbeTried("src/Generated/Huge.cs", true, BeforeTests: true));   // stopped the build: go on
        Assert.Equal("src/Calendar.cs", ProbeChoice.Next(blind, tried));
        tried.Add(new ProbeTried("src/Calendar.cs", true, false));
        Assert.Null(ProbeChoice.Next(blind, tried));
        var origin = ProbeOrigin.Decide(0, 12, tried);
        Assert.Equal(["src/Booking.cs", "src/Generated/Huge.cs", "src/Calendar.cs"], origin.Probed!.Select(t => t.File));
        Assert.Equal(OriginGrade.Noticed, Grade(origin));
        // Every file tried and none noticed by the tests: nothing more to try, and nothing shown.
        Assert.Null(ProbeChoice.Next(blind, [.. blind.Files.Select(f => new ProbeTried(f, false, false))]));
    }

    [Fact]
    public void Work_that_changes_source_is_only_ever_asked_about_its_own_files()
    {
        ChangedPath[] changed = [new("src/Booking.cs", "M"), new("src/Zones.cs", "A"), new("tests/BookingTests.cs", "M"), new("README.md", "M"), new("src/Old.cs", "D")];
        var plan = ProbeChoice.Plan(changed, [new ProbeTried("src/Calendar.cs", true, false)], Sources);
        Assert.Equal((WorkKind.Source, true), (plan.Work, plan.OwnOnly));
        Assert.Equal(["src/Booking.cs", "src/Zones.cs"], plan.Files);   // not Calendar.cs, though the tests are known to notice it
        Assert.Contains("none such is tried to make up for it", plan.Outcome);

        // Bounded, however many files the work changed.
        var many = ProbeChoice.Plan([.. Enumerable.Range(0, 9).Select(i => new ChangedPath($"src/F{i}.cs", "M"))], [], Sources);
        Assert.Equal(ProbeChoice.Bound, many.Files.Count);
        // A rename with changed contents is a source change, under its new name.
        Assert.Equal((WorkKind.Source, "src/Slots.cs"), ProbeChoice.Plan([new ChangedPath("src/Slots.cs", "R", "src/Booking.cs")], [], Sources) is var r ? (r.Work, r.Files[0]) : default);
    }

    [Fact]
    public void Deletion_rename_settings_documentation_and_data_only_work_each_have_a_stated_outcome()
    {
        ProbeTried[] baseline = [new("src/Booking.cs", true, false)];

        var deleted = ProbeChoice.Plan([new ChangedPath("src/Rooms.cs", "D"), new ChangedPath("tests/RoomsTests.cs", "D")], baseline, Sources);
        Assert.Equal((WorkKind.DeletionOnly, false, "src/Booking.cs"), (deleted.Work, deleted.OwnOnly, deleted.Files[0]));
        Assert.DoesNotContain("src/Rooms.cs", deleted.Files);   // gone: nothing to break
        Assert.Contains("only deleted files", deleted.Outcome);

        var renamed = ProbeChoice.Plan([new ChangedPath("src/Slots.cs", "R", "src/Booking.cs", SameContent: true)], baseline, Sources);
        Assert.Equal((WorkKind.RenameOnly, true), (renamed.Work, renamed.OwnOnly));
        Assert.Equal(["src/Slots.cs"], renamed.Files);
        var renamedTest = ProbeChoice.Plan([new ChangedPath("tests/SlotTests.cs", "R", "tests/BookingTests.cs", SameContent: true)], [new ProbeTried("src/Calendar.cs", true, false)], Sources);
        Assert.Equal((WorkKind.RenameOnly, false, "src/Calendar.cs"), (renamedTest.Work, renamedTest.OwnOnly, renamedTest.Files[0]));

        var settings = ProbeChoice.Plan([new ChangedPath("Directory.Build.props", "M"), new ChangedPath(".editorconfig", "A"), new ChangedPath("README.md", "M")], baseline, Sources);
        Assert.Equal((WorkKind.SettingsOnly, "src/Booking.cs"), (settings.Work, settings.Files[0]));
        Assert.DoesNotContain(settings.Files, ProbeChoice.IsSettings);
        Assert.Contains("A settings file is never broken", settings.Outcome);

        var docs = ProbeChoice.Plan([new ChangedPath("README.md", "M"), new ChangedPath("docs/guide/booking.html", "A")], baseline, Sources);
        Assert.Equal(WorkKind.DocumentationOnly, docs.Work);
        Assert.Equal(["src/Booking.cs"], docs.Files);   // one file, to see the checks read the copy
        Assert.Contains("which no test loads", docs.Outcome);

        var data = ProbeChoice.Plan([new ChangedPath("data/rooms.csv", "M")], baseline, Sources);
        Assert.Equal(WorkKind.DataOnly, data.Work);
        Assert.Equal(["data/rooms.csv", "src/Booking.cs"], data.Files.Take(2));

        var nothing = ProbeChoice.Plan([], baseline, Sources);
        Assert.Equal((WorkKind.Nothing, "src/Booking.cs"), (nothing.Work, nothing.Files.Single()));
        // With nothing known and no source file at all, there is nothing to try, and the plan says what kind of work it was all the same.
        Assert.Empty(ProbeChoice.Plan([new ChangedPath("README.md", "M")], [], []).Files);
    }

    // ---------------------------------------------------------------- a number that could be other tests

    [Fact]
    public void As_many_tests_as_before_by_number_only_stands_while_the_work_left_its_tests_alone_and_not_once_it_removed_one()
    {
        // The swap: one test file deleted, another added, the same number of tests.
        var swap = PatchFlags.Classify([new DiffFile("tests/B.t", "D", ["ok"], []), new DiffFile("tests/Z.t", "A", [], ["ok"]), new DiffFile("lib.py", "M", ["x = 1"], ["x = 2"])]);
        var why = OriginRules.CountOnly("suite", swap);
        Assert.NotNull(why);
        Assert.Contains("deleted a test file (tests/B.t)", why);
        Assert.Contains("the same number can be other tests", why);

        // A test added and none touched: the number stands.
        Assert.Null(OriginRules.CountOnly("suite", PatchFlags.Classify([new DiffFile("tests/C.t", "A", [], ["ok"]), new DiffFile("lib.py", "M", ["x = 1"], ["x = 4"])])));
        Assert.Null(OriginRules.CountOnly("suite", []));
    }
}
