namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// Which files a comment gets nothing changed in by itself, by the file's path alone. This is the one place the
/// sorting of feedback asks, so that it and the code that takes a candidate for a pull request's head go by one
/// list: the first class here is that code's own (<see cref="PullRequestCombinations.Protected"/>), asked and not
/// copied, and when the two classes are kept in one place of their own this is what is pointed at it.
/// </summary>
internal static class PrFeedbackProtected
{
    /// <summary>
    /// What runs in CI, who owns what, and what tells git how to treat files: every pipeline's folder and file,
    /// CODEOWNERS and a Jenkinsfile wherever they lie, .gitattributes, .gitignore, .gitmodules, .lfsconfig. A change
    /// to one is refused when a candidate is taken, whatever was granted, so nothing is ever proposed on one.
    /// </summary>
    public const string Ci = "ci";
    /// <summary>
    /// What a build reads and what says which dependencies it gets: a Makefile, a build script, Directory.Build.*,
    /// nuget.config, global.json, dotnet-tools.json, a Dockerfile, a hook manager's folder, a lockfile, a list of
    /// dependencies, a project file. A task may have to change one; a comment gets that proposed only where the
    /// person's scope names that very file.
    /// </summary>
    public const string Build = "build", Lockfile = "lockfile", Manifest = "manifest";

    private static readonly HashSet<string> Lockfiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "npm-shrinkwrap.json", "packages.lock.json", "cargo.lock", "poetry.lock", "pipfile.lock", "gemfile.lock", "composer.lock", "go.sum", "uv.lock", "bun.lockb", "bun.lock",
    };
    private static readonly HashSet<string> Manifests = new(StringComparer.OrdinalIgnoreCase)
    {
        "package.json", "directory.packages.props", "cargo.toml", "go.mod", "requirements.txt", "pyproject.toml", "pipfile", "gemfile", "pom.xml", "build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts",
        "composer.json", "setup.py", "setup.cfg",
    };
    private static readonly HashSet<string> BuildFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "makefile", "gnumakefile", "directory.build.props", "directory.build.targets", "directory.build.rsp", "nuget.config", "global.json", "dotnet-tools.json", ".npmrc", ".yarnrc", ".yarnrc.yml", ".pnpmfile.cjs",
        "build.ps1", "build.sh", "build.cmd", "build.bat", "build.cake", "build.fsx", "build.xml", "cmakelists.txt", "rakefile", "justfile", "taskfile.yml", "tox.ini", "noxfile.py", ".pre-commit-config.yaml", "lefthook.yml",
        "gradlew", "gradlew.bat", "mvnw", "mvnw.cmd",
    };
    private static readonly string[] BuildEndings = [".mk", ".props", ".targets", ".dockerfile", ".sln", ".slnx", ".slnf"];
    private static readonly string[] ProjectEndings = [".csproj", ".fsproj", ".vbproj", ".vcxproj", ".proj"];
    private static readonly HashSet<string> BuildFolders = new(StringComparer.OrdinalIgnoreCase) { ".husky", ".cargo", ".mvn" };
    // A pipeline's own folder or file that the other list does not have by that spelling.
    private static readonly HashSet<string> CiFolders = new(StringComparer.OrdinalIgnoreCase) { ".github", ".gitlab", ".circleci", ".buildkite", ".teamcity", ".woodpecker", ".azure-pipelines", ".gitea", ".forgejo", ".jenkins", ".drone" };

    /// <summary>The class of <paramref name="path"/> (<see cref="Ci"/>; or <see cref="Build"/>, <see cref="Lockfile"/>, <see cref="Manifest"/>, which are one class under three names); null when it is in neither.</summary>
    public static string? ClassOf(string path)
    {
        var parts = path.Split('/');
        var name = parts[^1];
        if (PullRequestCombinations.Protected(path) || parts.Take(parts.Length - 1).Any(CiFolders.Contains) || name.StartsWith("Jenkinsfile", StringComparison.OrdinalIgnoreCase)) return Ci;
        if (Lockfiles.Contains(name)) return Lockfile;
        if (Manifests.Contains(name) || ProjectEndings.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase))) return Manifest;
        return BuildFiles.Contains(name) || BuildEndings.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) || name.StartsWith("Dockerfile", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("docker-compose", StringComparison.OrdinalIgnoreCase) || name.StartsWith("compose.", StringComparison.OrdinalIgnoreCase) && name.EndsWith("ml", StringComparison.OrdinalIgnoreCase)
            || parts.Take(parts.Length - 1).Any(BuildFolders.Contains) ? Build : null;
    }

    /// <summary>Whether nothing is ever proposed on <paramref name="path"/>, whatever the scope names.</summary>
    public static bool Never(string path) => ClassOf(path) == Ci;

    /// <summary>Whether <paramref name="path"/> is of the class that is proposed on only where the scope names the very file.</summary>
    public static bool NamedOnly(string path) => ClassOf(path) is Build or Lockfile or Manifest;
}
