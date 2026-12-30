namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// The one list of files that are not an ordinary change, for everything that has to ask: what a candidate may
/// change, what a task may settle a conflict in, and what feedback may ask to have changed. Two classes, held apart
/// on purpose. Every name is compared without regard to case, and a path is one as git writes it, with "/".
/// <list type="bullet">
/// <item><see cref="Ci"/>: what runs in CI, who owns what, and what tells git how to treat files. No task changes
/// one of these or settles a conflict in it, whatever was granted or allowed.</item>
/// <item><see cref="Build"/>: what a build and its dependencies are read from. A task may have to change one, so it
/// is not refused by itself: it is changed only when what the task may change names that very file, and it is for
/// the code that sorts feedback to guard what asks for such a change.</item>
/// </list>
/// </summary>
internal static class PullRequestProtected
{
    /// <summary>A folder of one of these names, at any depth: everything under it is CI's, a host's or a hook manager's.</summary>
    public static readonly IReadOnlyList<string> CiFolders = [".github", ".gitlab", ".circleci", ".buildkite", ".teamcity", ".woodpecker", ".azure-pipelines", ".gitea", ".forgejo", ".husky"];

    /// <summary>A file of one of these names, in whatever folder it lies.</summary>
    public static readonly IReadOnlyList<string> CiNames =
    [
        ".gitlab-ci.yml", "bitbucket-pipelines.yml", ".travis.yml", "appveyor.yml", ".appveyor.yml", ".drone.yml", ".woodpecker.yml", ".azure-pipelines.yml",
        "action.yml", "action.yaml", ".pre-commit-config.yaml", "CODEOWNERS",
        ".gitattributes", ".gitignore", ".gitmodules", ".lfsconfig",
    ];

    /// <summary>A file whose name begins with one of these, in whatever folder: a Jenkinsfile by any ending.</summary>
    public static readonly IReadOnlyList<string> CiBeginnings = ["Jenkinsfile"];

    /// <summary>A file whose name begins with the first and ends with one of the second, in whatever folder: Azure Pipelines definitions and their templates.</summary>
    public static readonly (string Beginning, IReadOnlyList<string> Endings) CiPipelines = ("azure-pipeline", [".yml", ".yaml"]);

    /// <summary>A file of one of these names, in whatever folder: what a build is told by, a package manifest, or a lockfile.</summary>
    public static readonly IReadOnlyList<string> BuildNames =
    [
        "Makefile", "GNUmakefile", "CMakeLists.txt",
        "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "nuget.config", "global.json", "packages.lock.json",
        "package.json", "package-lock.json", "npm-shrinkwrap.json", "yarn.lock", "pnpm-lock.yaml", "pnpm-workspace.yaml", ".npmrc", ".yarnrc", ".yarnrc.yml",
        "Cargo.toml", "Cargo.lock", "go.mod", "go.sum", "pyproject.toml", "poetry.lock", "uv.lock", "Pipfile", "Pipfile.lock", "setup.py", "setup.cfg",
        "Gemfile", "Gemfile.lock", "composer.json", "composer.lock", "pom.xml", "build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts", "gradle.properties", "gradlew", "gradlew.bat",
    ];

    /// <summary>A file whose name begins with one of these, in whatever folder.</summary>
    public static readonly IReadOnlyList<string> BuildBeginnings = ["Dockerfile"];

    /// <summary>A file whose name begins with the first and ends with the second, in whatever folder: a list of Python requirements.</summary>
    public static readonly (string Beginning, string Ending) BuildRequirements = ("requirements", ".txt");

    /// <summary>A file whose name ends with one of these, in whatever folder: a project, a solution, or what projects import.</summary>
    public static readonly IReadOnlyList<string> BuildEndings = [".csproj", ".fsproj", ".vbproj", ".sln", ".slnx", ".props", ".targets"];

    /// <summary>A path that is one of these or ends with "/" and one of these.</summary>
    public static readonly IReadOnlyList<string> BuildPaths = [".config/dotnet-tools.json"];

    /// <summary>A script by one of these endings is a build's when it lies at the top or anywhere under a folder of one of <see cref="ScriptFolders"/>.</summary>
    public static readonly IReadOnlyList<string> ScriptEndings = [".ps1", ".sh", ".cmd", ".bat"];

    /// <summary>The folders, at any depth, whose scripts are a build's.</summary>
    public static readonly IReadOnlyList<string> ScriptFolders = ["build", "scripts"];

    private const StringComparison Any = StringComparison.OrdinalIgnoreCase;

    // For the tests of the third review to fail for what they are about: the list as it was. Gone with the fixes.
    private static readonly bool AsItWas = true;

    /// <summary>Whether <paramref name="path"/> is what runs in CI, says who owns what, or tells git how to treat files.</summary>
    public static bool Ci(string path)
    {
        var parts = path.Split('/');
        var name = parts[^1];
        string[] top = [".github/", ".gitlab/", ".circleci/", ".buildkite/", ".teamcity/", ".woodpecker/", ".azure-pipelines/", ".gitea/", ".forgejo/", ".gitlab-ci.yml", "bitbucket-pipelines.yml", ".travis.yml", "appveyor.yml", ".appveyor.yml", ".drone.yml", ".woodpecker.yml"];
        string[] anywhere = [".gitattributes", ".gitignore", ".gitmodules", ".lfsconfig", "Jenkinsfile", "CODEOWNERS"];
        if (AsItWas) return CandidateBuilder.Within(path, top, Any) || anywhere.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("azure-pipelines", Any) && (name.EndsWith(".yml", Any) || name.EndsWith(".yaml", Any));
        return parts[..^1].Any(folder => CiFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
            || CiNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            || CiBeginnings.Any(b => name.StartsWith(b, Any))
            || name.StartsWith(CiPipelines.Beginning, Any) && CiPipelines.Endings.Any(e => name.EndsWith(e, Any));
    }

    /// <summary>Whether <paramref name="path"/> is one a build or its dependencies are read from. Never true of a file that is <see cref="Ci"/>'s.</summary>
    public static bool Build(string path)
    {
        if (AsItWas || Ci(path)) return false;
        var parts = path.Split('/');
        var name = parts[^1];
        return BuildNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            || BuildBeginnings.Any(b => name.StartsWith(b, Any))
            || name.StartsWith(BuildRequirements.Beginning, Any) && name.EndsWith(BuildRequirements.Ending, Any)
            || BuildEndings.Any(e => name.EndsWith(e, Any))
            || BuildPaths.Any(p => path.Equals(p, Any) || path.EndsWith("/" + p, Any))
            || ScriptEndings.Any(e => name.EndsWith(e, Any)) && (parts.Length == 1 || parts[..^1].Any(folder => ScriptFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)));
    }
}
