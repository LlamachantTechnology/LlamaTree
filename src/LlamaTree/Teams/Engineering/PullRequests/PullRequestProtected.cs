using System.Globalization;
using System.Text;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// What a person names for their own project beside the one list: no fixed list knows what a project's own
/// pipeline runs (a script under tools, an installer's definition). Each entry is a path, or a folder ending in
/// "/" for everything under it, written as git writes paths and compared without regard to case.
/// </summary>
/// <param name="Never">More files no task changes or settles a conflict in, whatever was granted or named.</param>
/// <param name="NamedOnly">More files that are changed only where what the task may change names that very file.</param>
internal sealed record ProjectProtected(IReadOnlyList<string> Never, IReadOnlyList<string> NamedOnly)
{
    /// <summary>Nothing beside the one list.</summary>
    public static ProjectProtected None { get; } = new([], []);

    // Shapes only, for the sixth round's tests to be written against: nothing is checked and nothing goes by the third list yet.
    public IReadOnlyList<string> Plain { get; init; } = [];
    public static (ProjectProtected? Lists, IReadOnlyList<string> Problems) Of(IEnumerable<string>? never, IEnumerable<string>? namedOnly, IEnumerable<string>? plain = null) =>
        (new([.. never ?? []], [.. namedOnly ?? []]) { Plain = [.. plain ?? []] }, []);
}

/// <summary>
/// The one list of files that are not an ordinary change, for everything that has to ask: what a candidate may
/// change, what a task may settle a conflict in, and what feedback may ask to have changed. Two classes, held apart
/// on purpose. Every name is compared without regard to case, and a path is one as git writes it, with "/".
/// <list type="bullet">
/// <item><see cref="Ci"/>: what runs in CI or on a person's machine by itself, who owns what, and what tells git how
/// to treat files; and any path whose name a Windows or macOS checkout would write onto another file
/// (<see cref="Disguised"/>). No task changes one of these or settles a conflict in it, whatever was granted or
/// allowed.</item>
/// <item><see cref="Build"/>: what a build and its dependencies are read from, and what says how files are ignored or
/// formatted. A task may have to change one, so it is not refused by itself: it is changed only where what the task
/// may change names that very file, by its exact path as git writes it, capitals included, and never by a folder
/// it lies in. That holds as well for a file the change creates: a new file of one of these names has to be named.</item>
/// </list>
/// Both take what the person named for the project (<see cref="ProjectProtected"/>), asked by the same two
/// questions. A name is in a class by its whole form and never by how it begins: "Jenkinsfile" and
/// "Jenkinsfile.release" are CI's, "JenkinsfileReader.cs" is an ordinary file.
/// <para>
/// What was decided where the form alone doesn't say. "action.yml" is run only where a workflow names its folder,
/// which nothing here reads: it is never changed at the top of the repository and under a folder named "actions"
/// (and under every CI folder), and named-only anywhere else. A list of Python requirements is "requirements.txt"
/// or "requirements", one of "-", "_" or ".", anything, and ".txt": "requirements-reader.txt" can't be told from
/// "requirements-dev.txt" and is named-only too.
/// </para>
/// </summary>
internal static class PullRequestProtected
{
    /// <summary>A folder of one of these names, at any depth: everything under it is CI's, a host's, a hook manager's, or what a tool on a person's machine runs by itself.</summary>
    public static readonly IReadOnlyList<string> CiFolders =
    [
        ".github", ".gitlab", ".circleci", ".buildkite", ".teamcity", ".woodpecker", ".azure-pipelines", ".gitea", ".forgejo", ".husky",
        ".jenkins", ".drone", ".githooks", ".lefthook", ".devcontainer", ".claude",
    ];

    /// <summary>A file of one of these names, in whatever folder it lies.</summary>
    public static readonly IReadOnlyList<string> CiNames =
    [
        ".gitlab-ci.yml", "bitbucket-pipelines.yml", ".travis.yml", "appveyor.yml", ".appveyor.yml", ".drone.yml", ".woodpecker.yml", ".azure-pipelines.yml",
        ".pre-commit-config.yaml", "CODEOWNERS",
        ".gitattributes", ".gitmodules", ".lfsconfig",
    ];

    /// <summary>A path that is one of these or ends with "/" and one of these: the tasks an editor runs when a folder is opened.</summary>
    public static readonly IReadOnlyList<string> CiPaths = [".vscode/tasks.json"];

    /// <summary>A file whose name is one of these, or one of these, a "." and anything, in whatever folder: a Jenkinsfile by any ending.</summary>
    public static readonly IReadOnlyList<string> CiBeginnings = ["Jenkinsfile"];

    /// <summary>
    /// Azure Pipelines definitions and their templates, in whatever folder: a name that is the beginning and an
    /// "s", then nothing or a "." or "-" and anything, then one of the endings ("azure-pipelines.yml",
    /// "azure-pipelines-count.yml", "azure-pipelines.release.yaml").
    /// </summary>
    public static readonly (string Beginning, IReadOnlyList<string> Endings) CiPipelines = ("azure-pipeline", [".yml", ".yaml"]);

    /// <summary>The definition of an action: CI's at the top of the repository and under a folder of one of <see cref="ActionFolders"/>, named-only anywhere else.</summary>
    public static readonly IReadOnlyList<string> ActionNames = ["action.yml", "action.yaml"];

    /// <summary>The folders, at any depth, under which an action's definition is taken for one a workflow uses.</summary>
    public static readonly IReadOnlyList<string> ActionFolders = ["actions"];

    /// <summary>A file of one of these names, in whatever folder: what a build is told by, a package manifest, a lockfile, what a test run or a hook manager is set up by, or what says how files are ignored or formatted.</summary>
    public static readonly IReadOnlyList<string> BuildNames =
    [
        "Makefile", "GNUmakefile", "CMakeLists.txt",
        "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "nuget.config", "global.json", "packages.lock.json",
        "package.json", "package-lock.json", "npm-shrinkwrap.json", "yarn.lock", "pnpm-lock.yaml", "pnpm-workspace.yaml", ".npmrc", ".yarnrc", ".yarnrc.yml",
        "Cargo.toml", "Cargo.lock", "go.mod", "go.sum", "pyproject.toml", "poetry.lock", "uv.lock", "Pipfile", "Pipfile.lock", "setup.py", "setup.cfg",
        "Gemfile", "Gemfile.lock", "composer.json", "composer.lock", "pom.xml", "build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts", "gradle.properties", "gradlew", "gradlew.bat",
        "build.cake", "build.fsx", "build.xml", "build.rs", "Rakefile", "justfile", "Taskfile.yml", "Taskfile.yaml", "tox.ini", "noxfile.py", "conftest.py",
        "Directory.Build.rsp", "MSBuild.rsp", "mvnw", "mvnw.cmd", "bun.lock", "bun.lockb", ".pnpmfile.cjs", "lefthook.yml",
        ".gitignore", ".editorconfig",
    ];

    /// <summary>A file whose name is one of these, or one of these, a "." and anything, in whatever folder ("Dockerfile", "Dockerfile.dev").</summary>
    public static readonly IReadOnlyList<string> BuildBeginnings = ["Dockerfile"];

    /// <summary>What containers are started together by, in whatever folder: a name that is one of the beginnings, then nothing or a "." and anything, then one of the endings ("compose.yaml", "docker-compose.override.yml").</summary>
    public static readonly (IReadOnlyList<string> Beginnings, IReadOnlyList<string> Endings) BuildCompose = (["docker-compose", "compose"], [".yml", ".yaml"]);

    /// <summary>A list of Python requirements, in whatever folder: the beginning and the ending, or the beginning, one of "-", "_" or ".", anything, and the ending.</summary>
    public static readonly (string Beginning, string Ending) BuildRequirements = ("requirements", ".txt");

    /// <summary>A file whose name ends with one of these, in whatever folder: a project, a solution, what projects import, a makefile's part, a package's or a publication's description.</summary>
    public static readonly IReadOnlyList<string> BuildEndings =
    [
        ".csproj", ".fsproj", ".vbproj", ".sln", ".slnx", ".props", ".targets",
        ".vcxproj", ".proj", ".slnf", ".wixproj", ".esproj", ".projitems", ".pubxml", ".nuspec", ".mk", ".dockerfile",
    ];

    /// <summary>A path that is one of these or ends with "/" and one of these.</summary>
    public static readonly IReadOnlyList<string> BuildPaths = [".config/dotnet-tools.json"];

    /// <summary>A folder of one of these names, at any depth: everything under it is a build tool's own settings.</summary>
    public static readonly IReadOnlyList<string> BuildFolders = [".mvn", ".cargo"];

    /// <summary>A script by one of these endings is a build's when it lies at the top or anywhere under a folder of one of <see cref="ScriptFolders"/>.</summary>
    public static readonly IReadOnlyList<string> ScriptEndings = [".ps1", ".sh", ".cmd", ".bat"];

    /// <summary>The folders, at any depth, whose scripts are a build's.</summary>
    public static readonly IReadOnlyList<string> ScriptFolders = ["build", "scripts"];

    private const StringComparison Any = StringComparison.OrdinalIgnoreCase;

    private static bool Has(IReadOnlyList<string> names, string name) => names.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="name"/> is <paramref name="whole"/>, or <paramref name="whole"/>, a "." and anything.</summary>
    private static bool IsOrDotted(string name, string whole) => name.Equals(whole, Any) || name.StartsWith(whole + ".", Any);

    private static bool At(IReadOnlyList<string> paths, string path) => paths.Any(p => path.Equals(p, Any) || path.EndsWith("/" + p, Any));

    /// <summary>Whether <paramref name="path"/> is one of <paramref name="named"/> or under one that is a folder (it ends in "/"), without regard to case.</summary>
    private static bool Named(IReadOnlyList<string>? named, string path) =>
        named is { Count: > 0 } && named.Any(n => n.TrimEnd('/') is { Length: > 0 } one && (path.Equals(one, Any) || path.StartsWith(one + "/", Any)));

    /// <summary>
    /// Why <paramref name="path"/> is a name a checkout on Windows or macOS would write onto another file, or null
    /// when it is an ordinary name. The files of the two classes are known by their names, and git keeps a name by
    /// its bytes: a tree can hold "GITHUB~1/workflows/x.yml" or ".git&#x200C;hub/workflows/x.yml", which is in no list
    /// and which such a checkout writes into .github. So a path with a part of one of these forms is nobody's to
    /// change, whatever the scope, by the rules git itself has for its own folder's name on NTFS and HFS+ and a
    /// little more: a "~" followed by a digit (a short name Windows gives); an end in "." or a blank, a ":" (a
    /// second stream of a file) or a "\" (Windows drops the first two and reads the last as a separator); and any
    /// character that isn't seen or that macOS leaves out when it compares names (a control character, a format
    /// character such as the joiners and the marks of direction, a byte order mark).
    /// </summary>
    public static string? Disguised(string path)
    {
        foreach (var part in path.Split('/'))
        {
            if (part.Length == 0) continue;
            for (var i = 0; i + 1 < part.Length; i++)
                if (part[i] == '~' && char.IsAsciiDigit(part[i + 1])) return "a short name of the kind Windows gives a file (\"~\" and a digit)";
            if (part[^1] is '.' or ' ') return "a name that ends in a \".\" or a blank, which Windows drops";
            if (part.Contains(':') || part.Contains('\\')) return "a name with a \":\" or a \"\\\" in it, which Windows reads as something else than part of a name";
            foreach (var rune in part.EnumerateRunes())
                if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator || rune.Value == 0xFFFD)
                    return "a name with a character in it that isn't seen, or that macOS leaves out when it compares names";
        }
        return null;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is what runs in CI or by itself on a person's machine, says who owns what, or
    /// tells git how to treat files; or is one the person named as never changed for the project; or is a name that
    /// would be written onto another file (<see cref="Disguised"/>).
    /// </summary>
    public static bool Ci(string path, ProjectProtected? project = null)
    {
        if (Disguised(path) != null || Named(project?.Never, path)) return true;
        var parts = path.Split('/');
        var name = parts[^1];
        return parts[..^1].Any(folder => Has(CiFolders, folder))
            || Has(CiNames, name)
            || At(CiPaths, path)
            || CiBeginnings.Any(b => IsOrDotted(name, b))
            || Pipeline(name)
            || Has(ActionNames, name) && (parts.Length == 1 || parts[..^1].Any(folder => Has(ActionFolders, folder)));
    }

    private static bool Pipeline(string name)
    {
        var whole = CiPipelines.Beginning + "s";
        if (!name.StartsWith(whole, Any) || CiPipelines.Endings.FirstOrDefault(e => name.EndsWith(e, Any)) is not { } ending || name.Length < whole.Length + ending.Length) return false;
        var between = name[whole.Length..^ending.Length];
        return between.Length == 0 || between[0] is '.' or '-';
    }

    /// <summary>
    /// Whether <paramref name="path"/> is one that is changed only where it is itself named: a file a build or its
    /// dependencies are read from, one that says how files are ignored or formatted, or one the person named so for
    /// the project. Never true of a file that is <see cref="Ci"/>'s.
    /// </summary>
    public static bool Build(string path, ProjectProtected? project = null)
    {
        if (Ci(path, project)) return false;
        if (Named(project?.NamedOnly, path)) return true;
        var parts = path.Split('/');
        var name = parts[^1];
        return Has(BuildNames, name)
            || Has(ActionNames, name)
            || BuildBeginnings.Any(b => IsOrDotted(name, b))
            || BuildCompose.Beginnings.Any(b => name.StartsWith(b + ".", Any)) && BuildCompose.Endings.Any(e => name.EndsWith(e, Any))
            || Requirements(name)
            || BuildEndings.Any(e => name.EndsWith(e, Any))
            || At(BuildPaths, path)
            || parts[..^1].Any(folder => Has(BuildFolders, folder))
            || ScriptEndings.Any(e => name.EndsWith(e, Any)) && (parts.Length == 1 || parts[..^1].Any(folder => Has(ScriptFolders, folder)));
    }

    private static bool Requirements(string name)
    {
        var (beginning, ending) = BuildRequirements;
        if (name.Equals(beginning + ending, Any)) return true;
        return name.StartsWith(beginning, Any) && name.EndsWith(ending, Any) && name.Length > beginning.Length + ending.Length && name[beginning.Length] is '-' or '_' or '.';
    }
}
