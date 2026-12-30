using System.Globalization;
using System.Text;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// What a person names for their own project beside the one list: no fixed list knows what a project's own
/// pipeline runs (a script under tools, an installer's definition). Made only by <see cref="Of"/>, which refuses
/// what can match nothing, so that an entry written the wrong way is said and is not silently without effect.
/// <para>
/// An entry is a path as git writes it: parts joined by "/", from the top of the repository, with no "\", no "/"
/// at its start, no part that is "." or "..", and no blank at either end. One that ends in "/" is a folder and
/// stands for everything under it. One that does not is one file, by its whole path, and nothing else: "tools" is
/// the file of that name and never the folder "tools/". The entries of the first two lists are compared without
/// regard to case, and as a checkout on macOS or Windows folds letters (<see cref="PullRequestProtected.Fold"/>).
/// </para>
/// </summary>
internal sealed record ProjectProtected
{
    private ProjectProtected(IReadOnlyList<string> never, IReadOnlyList<string> namedOnly, IReadOnlyList<string> plain) => (Never, NamedOnly, Plain) = (never, namedOnly, plain);

    /// <summary>More files no task changes or settles a conflict in, whatever was granted or named.</summary>
    public IReadOnlyList<string> Never { get; }

    /// <summary>More files that are changed only where what the task may change names that very file.</summary>
    public IReadOnlyList<string> NamedOnly { get; }

    /// <summary>
    /// Files the person says are ordinary files though their names have a form that is refused by default
    /// (<see cref="PullRequestProtected.Disguised"/>: "docs/file~1.txt", a name with a joiner in it, "12:30.md").
    /// Each is one file by its exact path as git writes it, capitals included; never a folder. It lifts that one
    /// refusal and nothing else: the file is then in whatever class its name puts it.
    /// </summary>
    public IReadOnlyList<string> Plain { get; }

    /// <summary>Nothing beside the one list.</summary>
    public static ProjectProtected None { get; } = new([], [], []);

    /// <summary>
    /// The lists, or why they are not taken: every entry that can match no path git writes, each said with the list
    /// it is in. With any problem there are no lists: whoever reads a project's settings shows the problems to the
    /// person, and goes on with <see cref="None"/> or not at all, never with half of what was written.
    /// </summary>
    public static (ProjectProtected? Lists, IReadOnlyList<string> Problems) Of(IEnumerable<string>? never, IEnumerable<string>? namedOnly, IEnumerable<string>? plain = null)
    {
        var problems = new List<string>();
        IReadOnlyList<string> Checked(IEnumerable<string>? entries, string list, bool folders)
        {
            var taken = new List<string>();
            foreach (var entry in entries ?? [])
            {
                if (EntryProblem(entry, folders) is { } problem) problems.Add($"{Shown(entry)} in the list of {list}: {problem}");
                else taken.Add(entry);
            }
            return taken;
        }
        var made = new ProjectProtected(Checked(never, "files that are never changed", true), Checked(namedOnly, "files that are changed only where they are named", true), Checked(plain, "files said to be ordinary", false));
        return problems.Count == 0 ? (made, []) : (null, problems);
    }

    private static string Shown(string? entry) => entry == null ? "(nothing)" : "\"" + new string([.. (entry.Length > 100 ? entry[..100] + "…" : entry).Select(c => char.IsControl(c) ? '?' : c)]) + "\"";

    /// <summary>Why <paramref name="entry"/> can match no path git writes, or null when it can.</summary>
    /// <param name="folders">Whether an entry may be a folder (end in "/").</param>
    internal static string? EntryProblem(string? entry, bool folders)
    {
        if (string.IsNullOrWhiteSpace(entry)) return "it is blank.";
        if (entry != entry.Trim()) return "it begins or ends with a blank.";
        if (entry.Any(char.IsControl)) return "it has a character in it that isn't seen.";
        if (entry.Contains('\\')) return "it is written with a \"\\\". A path is written as git writes it, with \"/\".";
        if (entry[0] == '/') return "it begins with a \"/\". A path is written from the top of the repository, with nothing before its first part.";
        var parts = (entry[^1] == '/' ? entry[..^1] : entry).Split('/');
        if (parts.Any(p => p is "." or "..")) return "it has a part that is \".\" or \"..\". A path is written from the top of the repository, by the names of its folders.";
        if (parts.Any(p => p.Length == 0)) return "it has two \"/\" with nothing between them.";
        if (!folders && entry[^1] == '/') return "it is a folder. Only one file, by its whole path, is said to be an ordinary file.";
        return null;
    }
}

/// <summary>
/// The one list of files that are not an ordinary change, for everything that has to ask: what a candidate may
/// change, what a task may settle a conflict in, and what feedback may ask to have changed. Two classes, held apart
/// on purpose. Every name is compared without regard to case and as a checkout folds letters (<see cref="Fold"/>),
/// and a path is one as git writes it, with "/".
/// <list type="bullet">
/// <item><see cref="Ci"/>: what runs in CI or on a person's machine by itself, who owns what, and what tells git how
/// to treat files; and any path whose name a Windows or macOS checkout would write onto another file
/// (<see cref="Disguised"/>), unless the person named that very path as an ordinary file. No task changes one of
/// these or settles a conflict in it, whatever was granted or allowed.</item>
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
/// (and under every CI folder), and named-only anywhere else. A list of Python requirements or constraints is the
/// word, then nothing or one of "-", "_" or "." and anything, then ".txt" or ".in": "requirements-reader.txt" can't
/// be told from "requirements-dev.txt" and is named-only too; and any ".txt" directly in a folder named
/// "requirements". "Jenkinsfile-" and anything can't be told from a pipeline by another name and is named-only.
/// A script in a folder named "build" or "scripts" is a build's by more endings than one at the top is
/// (<see cref="ScriptFolderEndings"/>), where that folder is at the top of the repository or directly in one of
/// <see cref="ScriptFolderParents"/> at the top ("build/Sign.cs", "tools/scripts/lib/gen.py"): deeper, a folder
/// of that name is a folder of source like any other ("src/Build/Compiler.cs", "web/scripts/main.ts"), and so
/// is a source file at the top of a repository. Not told apart, and said so: a project's own source in a folder
/// named "Build" or "Scripts" at the very top is changed only where it is named.
/// </para>
/// </summary>
internal static class PullRequestProtected
{
    /// <summary>A folder of one of these names, at any depth: everything under it is CI's, a host's, a hook manager's, or what a tool on a person's machine runs by itself.</summary>
    public static readonly IReadOnlyList<string> CiFolders =
    [
        ".github", ".gitlab", ".circleci", ".buildkite", ".teamcity", ".woodpecker", ".azure-pipelines", ".gitea", ".forgejo", ".husky",
        ".jenkins", ".drone", ".githooks", ".lefthook", ".devcontainer", ".claude", ".cursor", "azure-pipelines",
    ];

    /// <summary>Two folders, one in the other, at any depth: everything under the inner one is a pipeline's, or a program a package manager runs by itself.</summary>
    public static readonly IReadOnlyList<string> CiFolderPairs = [".yarn/releases", ".yarn/plugins", ".azure/pipelines", "eng/pipelines"];

    /// <summary>A file of one of these names, in whatever folder it lies.</summary>
    public static readonly IReadOnlyList<string> CiNames =
    [
        ".gitlab-ci.yml", "bitbucket-pipelines.yml", ".travis.yml", "appveyor.yml", ".appveyor.yml", ".drone.yml", ".woodpecker.yml", ".azure-pipelines.yml",
        ".pre-commit-config.yaml", "CODEOWNERS",
        ".gitattributes", ".gitmodules", ".lfsconfig",
        // What a tool on a person's machine reads and runs by itself when the folder is entered or opened.
        ".envrc", ".mise.toml", "mise.toml", ".mcp.json",
    ];

    /// <summary>A path that is one of these or ends with "/" and one of these: the tasks an editor runs when a folder is opened.</summary>
    public static readonly IReadOnlyList<string> CiPaths = [".vscode/tasks.json"];

    /// <summary>A file whose name is one of these, or one of these, a "." and anything, in whatever folder: a Jenkinsfile by any ending. (With a "-" and anything it is named-only: <see cref="Build"/>.)</summary>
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
        // What a Python run reads or runs before the code it is asked for, and what a JavaScript package manager loads first.
        "pytest.ini", "pdm.lock", "tasks.py", "sitecustomize.py", ".pnp.cjs",
    ];

    /// <summary>A file whose name is one of these, or one of these, a "." and anything, in whatever folder ("Dockerfile", "Dockerfile.dev"; ".babelrc", ".eslintrc.json").</summary>
    public static readonly IReadOnlyList<string> BuildBeginnings = ["Dockerfile", ".babelrc", ".eslintrc"];

    /// <summary>A file whose name is one of these, a "-" and anything, in whatever folder ("Jenkinsfile-release"): it can't be told from a pipeline by another name.</summary>
    public static readonly IReadOnlyList<string> BuildDashed = ["Jenkinsfile"];

    /// <summary>What containers are started together by, in whatever folder: a name that is one of the beginnings, then nothing or a "." and anything, then one of the endings ("compose.yaml", "docker-compose.override.yml").</summary>
    public static readonly (IReadOnlyList<string> Beginnings, IReadOnlyList<string> Endings) BuildCompose = (["docker-compose", "compose"], [".yml", ".yaml"]);

    /// <summary>A list of Python requirements, in whatever folder: the beginning and the ending, or the beginning, one of "-", "_" or ".", anything, and the ending.</summary>
    public static readonly (string Beginning, string Ending) BuildRequirements = ("requirements", ".txt");

    /// <summary>The same form with these beginnings and endings as well: what requirements are compiled from, and what they are held to ("requirements.in", "constraints.txt", "constraints-dev.txt").</summary>
    public static readonly (IReadOnlyList<string> Beginnings, IReadOnlyList<string> Endings) BuildRequirementsMore = (["requirements", "constraints"], [".txt", ".in"]);

    /// <summary>A folder of this name, at any depth: a file directly in it with the ending of <see cref="BuildRequirements"/> is a list of requirements ("requirements/dev.txt").</summary>
    public static readonly string BuildRequirementsFolder = "requirements";

    /// <summary>
    /// What a JavaScript build, its tests and its checks are set up by, in whatever folder: one of the tools, then
    /// ".config.", anything, and one of the endings ("vite.config.ts", "webpack.config.prod.js", "jest.config.cjs").
    /// </summary>
    public static readonly (IReadOnlyList<string> Tools, IReadOnlyList<string> Endings) BuildConfigs =
        (["vite", "vitest", "webpack", "rollup", "jest", "babel", "eslint"], [".js", ".cjs", ".mjs", ".ts", ".cts", ".mts", ".json"]);

    /// <summary>What a TypeScript build is told by, in whatever folder: the beginning and the ending, or the beginning, a ".", anything, and the ending ("tsconfig.json", "tsconfig.build.json").</summary>
    public static readonly (string Beginning, string Ending) BuildTypeScript = ("tsconfig", ".json");

    /// <summary>A file whose name ends with one of these, in whatever folder: a project, a solution, what projects import, a makefile's part, a package's or a publication's description, and what Python reads when it starts (".pth").</summary>
    public static readonly IReadOnlyList<string> BuildEndings =
    [
        ".csproj", ".fsproj", ".vbproj", ".sln", ".slnx", ".props", ".targets",
        ".vcxproj", ".proj", ".slnf", ".wixproj", ".esproj", ".projitems", ".pubxml", ".nuspec", ".mk", ".dockerfile",
        ".pth",
    ];

    /// <summary>A path that is one of these or ends with "/" and one of these.</summary>
    public static readonly IReadOnlyList<string> BuildPaths = [".config/dotnet-tools.json", "docs/conf.py"];

    /// <summary>A folder of one of these names, at any depth: everything under it is a build tool's own settings.</summary>
    public static readonly IReadOnlyList<string> BuildFolders = [".mvn", ".cargo"];

    /// <summary>A script by one of these endings is a build's when it lies at the top or anywhere under a folder of one of <see cref="ScriptFolders"/>.</summary>
    public static readonly IReadOnlyList<string> ScriptEndings = [".ps1", ".sh", ".cmd", ".bat"];

    /// <summary>
    /// A file by one of these endings is a build's only when it lies somewhere under a folder of one of
    /// <see cref="ScriptFolders"/> that is itself at the top of the repository or directly in one of
    /// <see cref="ScriptFolderParents"/> at the top. At the top of a repository, and under a folder of such a name
    /// anywhere deeper, these are source files.
    /// </summary>
    public static readonly IReadOnlyList<string> ScriptFolderEndings = [".js", ".mjs", ".cjs", ".ts", ".py", ".cs"];

    /// <summary>The folders whose scripts are a build's: at any depth for <see cref="ScriptEndings"/>, near the top only for <see cref="ScriptFolderEndings"/>.</summary>
    public static readonly IReadOnlyList<string> ScriptFolders = ["build", "scripts"];

    /// <summary>The folders at the top of a repository directly in which a folder of <see cref="ScriptFolders"/> still holds a build's own <see cref="ScriptFolderEndings"/>.</summary>
    public static readonly IReadOnlyList<string> ScriptFolderParents = ["tools", "eng", "ci"];

    private const StringComparison Any = StringComparison.OrdinalIgnoreCase;

    private static bool Has(IReadOnlyList<string> names, string name) => names.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="name"/> is <paramref name="whole"/>, or <paramref name="whole"/>, a "." and anything.</summary>
    private static bool IsOrDotted(string name, string whole) => name.Equals(whole, Any) || name.StartsWith(whole + ".", Any);

    private static bool At(IReadOnlyList<string> paths, string path) => paths.Any(p => path.Equals(p, Any) || path.EndsWith("/" + p, Any));

    /// <summary>Whether <paramref name="path"/> lies under one of <paramref name="pairs"/> (two folders, one in the other) at any depth.</summary>
    private static bool Under(IReadOnlyList<string> pairs, string path) => pairs.Any(p => path.StartsWith(p + "/", Any) || path.Contains("/" + p + "/", Any));

    /// <summary>
    /// Whether <paramref name="path"/> (folded) is one of <paramref name="named"/>: the very path of an entry that is
    /// a file, or anything under an entry that is a folder (it ends in "/"). Without regard to case.
    /// </summary>
    private static bool Named(IReadOnlyList<string>? named, string path) =>
        named is { Count: > 0 } && named.Any(n => Fold(n) is { Length: > 0 } one && (one[^1] == '/' ? path.StartsWith(one, Any) : path.Equals(one, Any)));

    /// <summary>
    /// <paramref name="path"/> with the letters a checkout that compares names without regard to case takes for
    /// ASCII ones written as those: the long s (U+017F) as "s" and the Kelvin sign (U+212A) as "k", which macOS
    /// (APFS and HFS+) fold so; the dotless and the dotted capital i (U+0131, U+0130) as "i", which Windows' own
    /// table of capitals maps to "I" for the first, and which is taken the same way for the second to be on the
    /// safe side; and the letters one character stands for under full case folding: "ß" and its capital as "ss",
    /// and the ligatures U+FB00 to U+FB06 as "ff", "fi", "fl", "ffi", "ffl" and "st". So ".hu&#x17F;ky/pre-commit" is
    /// asked as ".husky/pre-commit". Every other character is as it was.
    /// <para>
    /// Not covered, said so that nobody relies on it: what a file system folds beyond this was not tried on a Mac
    /// here. APFS compares names after normalising them (so a letter and a combining mark equal the one composed
    /// character) and by Unicode's case folding; no name in the list has a letter with a mark, so normalising makes
    /// no other name equal one of them than the two signs above, but a folding of some other character to an ASCII
    /// letter that Unicode adds later, or that one version of a file system has and another has not, is not known
    /// here. Fullwidth letters and the like (U+FF0E, U+FF47) are other names on both systems and are not folded.
    /// </para>
    /// </summary>
    internal static string Fold(string path)
    {
        if (path.All(char.IsAscii)) return path;
        var folded = new StringBuilder(path.Length + 4);
        foreach (var c in path)
            folded.Append(c switch
            {
                '\u017F' => "s", '\u212A' => "k", '\u0131' or '\u0130' => "i", '\u00DF' or '\u1E9E' => "ss",
                '\uFB00' => "ff", '\uFB01' => "fi", '\uFB02' => "fl", '\uFB03' => "ffi", '\uFB04' => "ffl", '\uFB05' or '\uFB06' => "st",
                _ => c.ToString(),
            });
        return folded.ToString();
    }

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
    /// <para>
    /// This refuses ordinary names as well: "docs/file~1.txt", a Persian or an emoji name with a joiner in it,
    /// "notes/12:30.md". It stays so by default, since the name alone can't say which it is; the person names the
    /// very path as an ordinary file for the project (<see cref="ProjectProtected.Plain"/>) and it is one.
    /// </para>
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
    /// <see cref="Disguised"/>, but that a path the person named as an ordinary file for the project
    /// (<see cref="ProjectProtected.Plain"/>, the exact path) is one.
    /// </summary>
    public static string? DisguisedFor(string path, ProjectProtected? project) =>
        project?.Plain is { Count: > 0 } plain && plain.Contains(path, StringComparer.Ordinal) ? null : Disguised(path);

    /// <summary>
    /// Whether <paramref name="path"/> is what runs in CI or by itself on a person's machine, says who owns what, or
    /// tells git how to treat files; or is one the person named as never changed for the project; or is a name that
    /// would be written onto another file (<see cref="DisguisedFor"/>).
    /// </summary>
    /// <param name="project">What the person named for the project; null for nothing beside the one list.</param>
    public static bool Ci(string path, ProjectProtected? project = null)
    {
        if (DisguisedFor(path, project) != null) return true;
        path = Fold(path);
        if (Named(project?.Never, path)) return true;
        var parts = path.Split('/');
        var name = parts[^1];
        return parts[..^1].Any(folder => Has(CiFolders, folder))
            || Under(CiFolderPairs, path)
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
    /// <param name="project">What the person named for the project; null for nothing beside the one list.</param>
    public static bool Build(string path, ProjectProtected? project = null)
    {
        if (Ci(path, project)) return false;
        path = Fold(path);
        if (Named(project?.NamedOnly, path)) return true;
        var parts = path.Split('/');
        var name = parts[^1];
        var scripts = parts[..^1].Any(folder => Has(ScriptFolders, folder));
        var near = parts.Length > 1 && Has(ScriptFolders, parts[0]) || parts.Length > 2 && Has(ScriptFolderParents, parts[0]) && Has(ScriptFolders, parts[1]);
        return Has(BuildNames, name)
            || Has(ActionNames, name)
            || BuildBeginnings.Any(b => IsOrDotted(name, b))
            || BuildDashed.Any(b => name.StartsWith(b + "-", Any))
            || BuildCompose.Beginnings.Any(b => name.StartsWith(b + ".", Any)) && BuildCompose.Endings.Any(e => name.EndsWith(e, Any))
            || Requirements(name)
            || parts.Length > 1 && parts[^2].Equals(BuildRequirementsFolder, Any) && name.EndsWith(BuildRequirements.Ending, Any)
            || BuildConfigs.Tools.Any(t => name.StartsWith(t + ".config.", Any)) && BuildConfigs.Endings.Any(e => name.EndsWith(e, Any))
            || Worded(name, BuildTypeScript.Beginning, BuildTypeScript.Ending, ".")
            || BuildEndings.Any(e => name.EndsWith(e, Any))
            || At(BuildPaths, path)
            || parts[..^1].Any(folder => Has(BuildFolders, folder))
            || ScriptEndings.Any(e => name.EndsWith(e, Any)) && (parts.Length == 1 || scripts)
            || ScriptFolderEndings.Any(e => name.EndsWith(e, Any)) && near;
    }

    /// <summary>Whether <paramref name="name"/> is the beginning and the ending, or the beginning, one of <paramref name="joiners"/>, anything, and the ending.</summary>
    private static bool Worded(string name, string beginning, string ending, string joiners) =>
        name.Equals(beginning + ending, Any)
        || name.StartsWith(beginning, Any) && name.EndsWith(ending, Any) && name.Length > beginning.Length + ending.Length && joiners.Contains(name[beginning.Length]);

    private static bool Requirements(string name) =>
        Worded(name, BuildRequirements.Beginning, BuildRequirements.Ending, "-_.")
        || BuildRequirementsMore.Beginnings.Any(b => BuildRequirementsMore.Endings.Any(e => Worded(name, b, e, "-_.")));
}
