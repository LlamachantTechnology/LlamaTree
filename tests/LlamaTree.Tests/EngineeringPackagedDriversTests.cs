using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Tests;

public sealed class EngineeringPackagedDriversTests
{
    [Fact]
    public async Task Installed_drivers_are_listed_without_starting_a_session_or_loading_project_code()
    {
        using var home = new TempFolder();
        string[] args = ["--engineering-drivers"];
        Assert.True(EngineeringCli.Is(args));
        using var output = new StringWriter();
        Assert.Equal(EngineeringCli.Off, await EngineeringCli.RunAsync(args, home.Path, output));
        Assert.DoesNotContain("HTTP", output.ToString());
        Assert.Empty(Directory.EnumerateFileSystemEntries(home.Path));
        var file = Path.Combine(home.Path, EngineeringFeature.FileName);
        File.WriteAllText(file, """{"preview":true}""");
        output.GetStringBuilder().Clear();
        Assert.Equal(EngineeringCli.Done, await EngineeringCli.RunAsync(args, home.Path, output));
        Assert.Contains($"HTTP v{AppHttpDriver.Version}", output.ToString());
        Assert.Contains("Browser unavailable", output.ToString());
        Assert.Contains("Native desktop unavailable", output.ToString());
        Assert.Contains("trusted local profile", output.ToString());
        Assert.Equal(file, Assert.Single(Directory.EnumerateFileSystemEntries(home.Path)));
        Assert.Equal(EngineeringCli.Cannot, await EngineeringCli.RunAsync([.. args, "--run"], home.Path, output));
    }
}
