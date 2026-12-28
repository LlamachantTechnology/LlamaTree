using LlamaTree.Teams.Engineering;
using Fixture = LlamaTree.Tests.EngineeringVerificationTests.Fixture;
namespace LlamaTree.Tests;
public class EngineeringReproTests
{
    private const string Mixed = "<testsuites><testsuite name=\"math\" tests=\"2\"><testcase name=\"one\" classname=\"test\"/><testcase name=\"two\" classname=\"test\"/></testsuite><testcase name=\"overlap\" classname=\"test\"><failure message=\"overlap\"/></testcase></testsuites>\n";
    [Fact]
    public async Task Repro_failed_in_report_exit_zero()
    {
        using var f = new Fixture();
        f.Start([("report.src", Mixed.Replace("<testsuites>", "<testsuites><testsuite name=\"top\" tests=\"1\"><testcase name=\"overlap\" classname=\"test\"><failure/></testcase></testsuite>")), ("lib.py", "x = 1\n"),
            .. Fixture.Script("wrapper", "if not exist out mkdir out\ncopy /y report.src out\\junit.xml >nul\necho wrote it", "mkdir -p out && cp report.src out/junit.xml && echo wrote it")]);
        var s = Fixture.Step("wrapper");
        var e = await f.Runner.RunAsync(f.Repo.Root, f.Run, Fixture.Profile(new CheckStep { Executable = s.Executable, Arguments = s.Arguments, Tests = true, Report = TestReports.JUnit, ReportPath = "out/junit.xml" }), f.Base);
        Assert.Equal(CheckOutcome.Failed, e.Outcome);
    }
    [Fact]
    public void Repro_top_level_case_not_counted()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("r.xml"), Mixed);
        Assert.Equal(3, TestReports.ReadJUnit(folder.File("r.xml")).Executed);
    }
    [Fact]
    public void Repro_duplicate_names_collide()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("r.xml"), "<testsuite name=\"s\" tests=\"3\"><testcase name=\"A\"/><testcase name=\"A\"/><testcase name=\"A #2\"/></testsuite>");
        Assert.Equal(3, TestReports.ReadJUnit(folder.File("r.xml")).Names!.Select(n => n.Name).Distinct().Count());
    }
    [Fact]
    public void Repro_find_drops_folders_after_stars()
    {
        using var folder = new TempFolder();
        foreach (var p in new[] { "a/TestResults/one.xml", "a/other/stray.xml" }) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder.Path, p))!); File.WriteAllText(Path.Combine(folder.Path, p), "x"); }
        Assert.Single(TestReports.Find(folder.Path, "**/TestResults/*.xml"));
    }
    [Fact]
    public void Repro_names_over_the_limit_in_one_file()
    {
        using var folder = new TempFolder();
        var n = TestReports.MaxNames + 1;
        File.WriteAllText(folder.File("out.xml"), $"<testsuite name=\"s\" tests=\"{n}\">" + string.Concat(Enumerable.Range(0, n).Select(i => $"<testcase name=\"t{i}\"/>")) + "</testsuite>");
        var read = TestReports.Read(new CheckStep { Executable = "x", Tests = true, Report = TestReports.JUnit, ReportPath = "out.xml" }, "", folder.Path, null);
        Assert.Equal(n, read.Passed);
    }
}
