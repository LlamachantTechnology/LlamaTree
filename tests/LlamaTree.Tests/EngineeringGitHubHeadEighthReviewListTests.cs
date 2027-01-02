using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// What the gate review's part on the lists found: a folder named ".git" below the top was an ordinary folder; a
/// name said to be ordinary was looked at only as Windows and macOS together would write it, not as either
/// alone; more names an AI tool reads as its instructions; and entries that can have no effect were taken
/// without a word.
/// </summary>
public sealed class EngineeringGitHubHeadEighthReviewListTests
{
    private static string? ClassOf(string path, ProjectProtected? project = null) =>
        PullRequestProtected.Ci(path, project) ? "ci" : PullRequestProtected.Build(path, project) ? "build" : null;

    /// <summary>Lists that are taken and say one name with a joiner is ordinary: a project with entries, so that what is asked with it is asked with a project.</summary>
    private static ProjectProtected Some()
    {
        var (lists, problems) = ProjectProtected.Of([], [], ["notes/ok\u200C.md"]);
        Assert.Empty(problems);
        return lists!;
    }

    // ---- 8: git's own folder, by any spelling, at any depth ----

    [Theory]
    [InlineData(".git/config")]
    [InlineData("x/.git/config")]
    [InlineData("x/.GIT/config")]
    [InlineData("x/.git/hooks/pre-commit")]
    [InlineData("a/b/.Git/objects/info/alternates")]
    [InlineData("x/.git./config")]
    [InlineData("x/.git /config")]
    [InlineData("x/.git\u200C/config")]
    [InlineData("x/.g\u200Dit/HEAD")]
    [InlineData("x/.git::$INDEX_ALLOCATION/config")]
    [InlineData("x/.git:stream/config")]
    [InlineData("x/GIT~1/config")]
    [InlineData("x/git~1/hooks/pre-push")]
    [InlineData("x/.G\u0131T/config")]
    [InlineData("x/.git")]
    public void A_path_with_a_part_that_is_gits_own_folder_by_any_spelling_is_never_changed_and_no_entry_makes_it_ordinary(string path)
    {
        Assert.Equal("ci", ClassOf(path));
        Assert.Equal("ci", ClassOf(path, Some()));
        Assert.Equal("ci", PrFeedbackProtected.ClassOf(path));
        var (lists, problems) = ProjectProtected.Of([], [], [path]);
        Assert.Null(lists);
        Assert.Contains(problems, p => p.Contains(".git", StringComparison.Ordinal) || p.Contains("short name", StringComparison.Ordinal));
        // Nor does naming it as changed only where named, or its folder, take it out of what is never changed.
        if (path == path.Trim() && ProjectProtected.Of([], [path], []).Lists is { } named) Assert.Equal("ci", ClassOf(path, named));
    }

    [Theory]
    [InlineData("x/.gitignore", "build")]
    [InlineData("x/.github-notes/readme.md", null)]
    [InlineData("x/my.git/readme.md", null)]
    [InlineData("docs/git/config", null)]
    public void A_name_that_only_begins_or_ends_like_gits_folder_is_what_it_was(string path, string? expected) => Assert.Equal(expected, ClassOf(path));

    // ---- 9: a name said to be ordinary is looked at as each system alone would write it ----

    [Theory]
    [InlineData("azure-pipelines-a:b.yml\u200C")]
    [InlineData("src/a:b.csproj\u200C")]
    [InlineData("CLAUDE.md\u200C:x")]
    [InlineData(".github\u200C/workflows:x/build.yml")]
    [InlineData("pkg/package.json\u200C:x")]
    [InlineData("x/.git\u200C:y/config")]
    public void A_name_that_one_system_alone_would_write_onto_a_protected_file_is_not_said_to_be_ordinary(string entry)
    {
        var (lists, problems) = ProjectProtected.Of([], [], [entry]);

        Assert.Null(lists);
        var problem = Assert.Single(problems);
        // Where the rules of both systems together give a protected name as well, or git's own folder, that is what is said: the entry is refused either way.
        Assert.True(problem.Contains("alone", StringComparison.Ordinal) || problem.Contains("a checkout would write it onto", StringComparison.Ordinal) || problem.Contains("git's own folder", StringComparison.Ordinal), problem);
        if (entry is "azure-pipelines-a:b.yml\u200C" or "src/a:b.csproj\u200C") Assert.Contains("alone", problem);
    }

    [Theory]
    [InlineData("notes/12:30.md")]
    [InlineData("docs/readme.")]
    [InlineData("docs/\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645.md")]
    [InlineData("src/a:b.txt\u200C")]
    public void A_name_that_no_system_would_write_onto_a_protected_file_is_still_said_to_be_ordinary(string entry)
    {
        var (lists, problems) = ProjectProtected.Of([], [], [entry]);

        Assert.Empty(problems);
        Assert.Null(ClassOf(entry, lists));
    }

    // ---- 11: more names an AI tool reads by itself, and mise's files ----

    [Theory]
    [InlineData("AGENTS.override.md")]
    [InlineData("docs/AGENTS.override.md")]
    [InlineData(".roorules")]
    [InlineData("pkg/.roorules")]
    [InlineData(".clinerules-code")]
    [InlineData("a/b/.clinerules-architect")]
    [InlineData(".aider.conf.yaml")]
    [InlineData("svc/.aider.conf.yaml")]
    [InlineData("opencode.json")]
    [InlineData("pkg/opencode.jsonc")]
    [InlineData(".gemini/settings.json")]
    [InlineData("a/.gemini/commands/x.toml")]
    [InlineData(".windsurf/rules/x.md")]
    [InlineData("a/.roo/rules/a.md")]
    [InlineData(".kiro/steering/x.md")]
    [InlineData("a/.continue/config.json")]
    [InlineData(".junie/guidelines.md")]
    [InlineData("a/.zed/settings.json")]
    [InlineData(".vscode/mcp.json")]
    [InlineData("sub/.vscode/mcp.json")]
    [InlineData("docs/agents.md")]
    [InlineData("a/b/c/claude.MD")]
    [InlineData("mise.toml")]
    [InlineData(".mise.toml")]
    [InlineData("mise.local.toml")]
    [InlineData(".mise/config.toml")]
    [InlineData(".config/mise.toml")]
    public void What_an_ai_tool_or_mise_reads_by_itself_is_never_changed_in_any_case(string path)
    {
        Assert.Equal("ci", ClassOf(path));
        Assert.Equal("ci", ClassOf(path.ToUpperInvariant()));
        Assert.Equal("ci", ClassOf(path.ToLowerInvariant()));
        Assert.Equal("ci", ClassOf(path, Some()));
        Assert.Equal("ci", PrFeedbackProtected.ClassOf(path));
        // No list lifts it: said to be changed only where named, it is refused as an entry that can do nothing.
        Assert.Null(ProjectProtected.Of([], [path], []).Lists);
    }

    [Theory]
    [InlineData("tools/mise.toml")]
    [InlineData("src/.config/mise.toml")]
    [InlineData("src/mise.local.toml")]
    [InlineData("pkg/.mise/config.toml")]
    [InlineData(".vscode/extensions.json")]
    [InlineData("docs/opencode.json.md")]
    [InlineData("docs/roorules")]
    [InlineData("docs/.clinerulesx")]
    [InlineData("src/gemini/settings.json")]
    public void Names_that_only_look_like_those_are_ordinary(string path) => Assert.Null(ClassOf(path));

    [Theory]
    [InlineData("docs/agents.md")]
    [InlineData("CLAUDE.md")]
    [InlineData("pkg/.cursorrules")]
    [InlineData("a/.roo/rules/a.md")]
    [InlineData("opencode.json")]
    public void A_name_an_ai_tool_reads_as_its_instructions_is_told_apart_so_that_the_refusal_can_say_so(string path)
    {
        // Asked by its name, so that this compiles before there is such a question.
        var asks = typeof(PullRequestProtected).GetMethod("Instructions", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(asks);
        bool Instructions(string of) => (bool)asks.Invoke(null, [of])!;
        Assert.True(Instructions(path), path);
        Assert.True(Instructions(path.ToUpperInvariant()), path);
        Assert.False(Instructions(".github/workflows/build.yml"));
        Assert.False(Instructions("docs/readme.md"));
    }

    // ---- 12: entries that say nothing, and the right words ----

    [Theory]
    [InlineData("docs/ /x.md")]
    [InlineData("docs/.../x.md")]
    [InlineData("docs/:stream/x.md")]
    [InlineData("docs/\u200C/x.md")]
    public void A_name_said_to_be_ordinary_of_which_a_part_comes_to_nothing_is_refused_in_words_that_are_the_case(string entry)
    {
        var (lists, problems) = ProjectProtected.Of([], [], [entry]);

        Assert.Null(lists);
        Assert.Single(problems);
        Assert.DoesNotContain("~", problems[0]);
        Assert.Contains("nothing is left", problems[0]);
    }

    [Theory]
    [InlineData(null, "CLAUDE.md")]
    [InlineData(null, ".github/workflows/build.yml")]
    [InlineData(null, "src/.env.local")]
    [InlineData(null, ".husky/")]
    [InlineData("secrets/", "secrets/a.txt")]
    [InlineData("secrets/", "secrets/deep/")]
    [InlineData("SECRETS/", "secrets/a.txt")]
    public void An_entry_that_can_change_nothing_because_the_file_is_never_changed_anyway_is_refused_in_words(string? never, string named)
    {
        var (lists, problems) = ProjectProtected.Of(never == null ? [] : [never], [named], []);

        Assert.Null(lists);
        Assert.Single(problems);
        Assert.Contains("never changed", problems[0]);
        Assert.Contains("no effect", problems[0]);
    }

    [Fact]
    public void Entries_that_do_say_something_are_taken_as_before()
    {
        var (lists, problems) = ProjectProtected.Of(["secrets/", "deploy/prod.yml"], ["tools/gen.py", "installer/"], ["notes/12:30.md"]);

        Assert.Empty(problems);
        Assert.Equal("ci", ClassOf("secrets/a.txt", lists));
        Assert.Equal("build", ClassOf("tools/gen.py", lists));
        Assert.Equal("build", ClassOf("installer/x.wxs", lists));
        Assert.Null(ClassOf("notes/12:30.md", lists));
    }

    // ---- 13: the lists that the guard of the feedback's own list does not walk, each by an example of every entry ----

    public static TheoryData<string, string> EveryEntry()
    {
        var rows = new TheoryData<string, string>();
        foreach (var n in PullRequestProtected.CiDotted) { rows.Add("sub/" + n, "ci"); rows.Add("sub/" + n + ".local", "ci"); }
        foreach (var n in PullRequestProtected.CiTopNames) rows.Add(n, "ci");
        foreach (var n in PullRequestProtected.CiTopFolders) rows.Add(n + "/x.yml", "ci");
        foreach (var n in PullRequestProtected.CiTopPaths) rows.Add(n, "ci");
        foreach (var n in PullRequestProtected.CiDashed) { rows.Add("sub/" + n, "ci"); rows.Add("sub/" + n + "-code", "ci"); }
        foreach (var n in PullRequestProtected.CiFolderPairs) rows.Add("sub/" + n + "/x", "ci");
        foreach (var n in PullRequestProtected.CiPaths) rows.Add("sub/" + n, "ci");
        rows.Add(PullRequestProtected.CiOwners.Name, "ci");
        foreach (var n in PullRequestProtected.CiOwners.Folders) rows.Add(n + "/" + PullRequestProtected.CiOwners.Name, "ci");
        foreach (var n in PullRequestProtected.ActionNames) rows.Add(n, "ci");
        foreach (var n in PullRequestProtected.CiFolders) rows.Add("sub/" + n + "/x", "ci");
        foreach (var n in PullRequestProtected.CiNames) rows.Add("sub/" + n, "ci");
        foreach (var n in PullRequestProtected.BuildTop.Names) rows.Add(n, "build");
        rows.Add(PullRequestProtected.BuildTop.Beginning, "build");
        rows.Add(PullRequestProtected.BuildTop.Beginning + ".json5", "build");
        foreach (var n in PullRequestProtected.BuildFolders) rows.Add("sub/" + n + "/x", "build");
        foreach (var n in PullRequestProtected.BuildDashed) rows.Add("sub/" + n + "-release", "build");
        foreach (var b in PullRequestProtected.BuildCompose.Beginnings)
            foreach (var e in PullRequestProtected.BuildCompose.Endings) { rows.Add("sub/" + b + e, "build"); rows.Add("sub/" + b + ".override" + e, "build"); }
        foreach (var t in PullRequestProtected.BuildConfigs.Tools)
            foreach (var e in PullRequestProtected.BuildConfigs.Endings) rows.Add("sub/" + t + ".config" + e, "build");
        rows.Add("sub/" + PullRequestProtected.BuildTypeScript.Beginning + PullRequestProtected.BuildTypeScript.Ending, "build");
        rows.Add("sub/" + PullRequestProtected.BuildTypeScript.Beginning + ".build" + PullRequestProtected.BuildTypeScript.Ending, "build");
        foreach (var b in PullRequestProtected.BuildRequirementsMore.Beginnings)
            foreach (var e in PullRequestProtected.BuildRequirementsMore.Endings) { rows.Add("sub/" + b + e, "build"); rows.Add("sub/" + b + "-dev" + e, "build"); }
        return rows;
    }

    [Theory]
    [MemberData(nameof(EveryEntry))]
    public void Every_entry_of_every_list_is_in_its_class_here_and_for_feedback_in_any_case(string path, string expected)
    {
        Assert.Equal(expected, ClassOf(path));
        Assert.Equal(expected, ClassOf(path.ToUpperInvariant()));
        Assert.Equal(expected, PrFeedbackProtected.ClassOf(path));
        Assert.Equal(expected, PrFeedbackProtected.ClassOf(path.ToLowerInvariant()));
    }
}
