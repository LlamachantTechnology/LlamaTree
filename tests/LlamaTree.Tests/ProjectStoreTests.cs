using System.Text.Json;
using LlamaTree.Sessions;

namespace LlamaTree.Tests;

/// <summary>Projects group sessions; their file must never be able to cost the user their sessions.</summary>
public sealed class ProjectStoreTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ct-proj-" + Guid.NewGuid().ToString("N")[..8]);
    private string File_ => Path.Combine(folder, "projects.json");

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { }   // includes DirectoryNotFoundException
    }

    [Fact]
    public void Projects_round_trip_in_order()
    {
        var saved = new[] { new ProjectInfo { Name = "FiscFlow" }, new ProjectInfo { Name = "Website" }, new ProjectInfo { Name = "Inventory" } };
        ProjectStore.Save(File_, saved);

        var loaded = ProjectStore.Load(File_);

        Assert.Equal(saved.Select(p => (p.Id, p.Name)), loaded.Select(p => (p.Id, p.Name)));
    }

    [Fact]
    public void A_missing_file_means_no_projects() => Assert.Empty(ProjectStore.Load(File_));

    [Fact]
    public void A_corrupt_file_means_no_projects_instead_of_an_error()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(File_, "{ not json");

        Assert.Empty(ProjectStore.Load(File_));
    }

    [Fact]
    public void Entries_without_a_name_or_id_and_duplicate_ids_are_dropped()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(File_, """
            [
              { "Id": "a", "Name": "FiscFlow" },
              { "Id": "a", "Name": "Duplicate" },
              { "Id": "", "Name": "No id" },
              { "Id": "b", "Name": "  " },
              { "Id": "c", "Name": "Website" }
            ]
            """);

        Assert.Equal(new[] { "FiscFlow", "Website" }, ProjectStore.Load(File_).Select(p => p.Name));
    }

    [Fact]
    public void Colours_round_trip_and_anything_not_rrggbb_means_automatic()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(File_, """
            [
              { "Id": "a", "Name": "Picked", "Color": "#E8A23B" },
              { "Id": "b", "Name": "Automatic" },
              { "Id": "c", "Name": "Css injection", "Color": "red;background:url(x)" },
              { "Id": "d", "Name": "Short hex", "Color": "#abc" }
            ]
            """);

        var colours = ProjectStore.Load(File_).Select(p => p.Color).ToList();

        Assert.Equal(new[] { "#e8a23b", null, null, null }, colours);
    }

    [Fact]
    public void Sessions_saved_before_projects_existed_load_with_no_project()
    {
        var old = """[ { "Id": "x", "Name": "Alice", "Directory": "D:\\repo", "Command": "claude" } ]""";

        var sessions = JsonSerializer.Deserialize<List<SessionInfo>>(old)!;

        Assert.Equal("Alice", sessions.Single().Name);
        Assert.Null(sessions.Single().Project);
    }

    [Fact]
    public void Making_a_project_of_No_project_moves_only_the_sessions_still_without_one()
    {
        var none = new SessionInfo { Name = "github", Directory = "." };
        var gone = new SessionInfo { Name = "old", Directory = ".", Project = "deleted" };
        var moved = new SessionInfo { Name = "dragged", Directory = ".", Project = "web" };
        var other = new SessionInfo { Name = "unasked", Directory = "." };

        var n = AppHost.GiveProject([none, gone, moved, other], [none.Id, gone.Id, moved.Id], new HashSet<string> { "web" }, "new");

        Assert.Equal(2, n);
        Assert.Equal("new", none.Project);
        Assert.Equal("new", gone.Project);
        Assert.Equal("web", moved.Project);   // given a project while the dialog was open: kept
        Assert.Null(other.Project);           // not one of the group's when it was asked
    }
}
