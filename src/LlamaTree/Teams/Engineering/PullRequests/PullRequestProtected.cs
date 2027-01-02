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
/// the file of that name and never the folder "tools/". An entry is no pattern: one with a "*", a "?" or a "[",
/// a "!" at its start, a "~" for a person's folder or a drive's letter is refused with words, and so is one
/// that is in two lists. Entries and paths are compared with a letter and its mark as the one composed character. The entries of the first two lists are compared without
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
    /// (<see cref="PullRequestProtected.Disguised"/>: a name with a joiner in it, "12:30.md", "readme."). Not a
    /// short name ("docs/file~1.txt"), which can stand for any file whose name begins so, and not a name that a
    /// checkout would write onto a file that is itself protected (<see cref="PullRequestProtected.Undisguised"/>):
    /// <see cref="Of"/> refuses both.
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
        if (problems.Count > 0) return (null, problems);

        // One entry in two lists says two things of the same file: compared as paths are, marks composed, letters folded, without regard to case.
        static string Key(string entry) => PullRequestProtected.Fold(entry).ToUpperInvariant();
        var (nevers, nameds) = (made.Never.Select(Key).ToHashSet(StringComparer.Ordinal), made.NamedOnly.Select(Key).ToHashSet(StringComparer.Ordinal));
        foreach (var entry in made.NamedOnly.Where(e => nevers.Contains(Key(e))).DistinctBy(Key))
            problems.Add($"{Shown(entry)} is in two lists: the files that are never changed, and the files that are changed only where they are named. It can be in one.");
        foreach (var entry in made.Plain.Where(e => nevers.Contains(Key(e)) || nameds.Contains(Key(e))).DistinctBy(Key))
            problems.Add($"{Shown(entry)} is in two lists: the files said to be ordinary, and the files that are {(nevers.Contains(Key(entry)) ? "never changed" : "changed only where they are named")}. It can be in one.");
        if (problems.Count > 0) return (null, problems);

        // A name said to be ordinary is one only when the file a checkout would write it onto is ordinary: the
        // part that makes it another name may be the very part its class goes by (".github./workflows/x.yml").
        var others = new ProjectProtected(made.Never, made.NamedOnly, []);
        foreach (var entry in made.Plain)
        {
            const string Where = "in the list of files said to be ordinary";
            var shortName = false;
            foreach (var part in entry.Split('/'))
                for (var i = 0; i + 1 < part.Length; i++) shortName |= part[i] == '~' && char.IsAsciiDigit(part[i + 1]);
            if (shortName)
                problems.Add($"{Shown(entry)} {Where}: it has a part with a \"~\" and a digit, a short name of the kind Windows gives, which can stand for any file whose name begins so. Such a name is never said to be ordinary.");
            else if (PullRequestProtected.GitFolder(entry))
                problems.Add($"{Shown(entry)} {Where}: it has a part that is git's own folder (.git), as it is written or as a checkout on Windows or macOS would write it. What lies in such a folder is never changed, and no entry says otherwise.");
            else if (PullRequestProtected.Undisguised(entry) is not { } onto)
                problems.Add($"{Shown(entry)} {Where}: nothing is left of one of its parts once what a checkout drops from a name is dropped (a \".\" or a blank at its end and what follows a \":\" on Windows, a character that isn't seen on macOS). It can be no file's name there, so it is not taken.");
            else if (PullRequestProtected.CiListed(onto, others))
                problems.Add($"{Shown(entry)} {Where}: a checkout would write it onto {Shown(onto)}, which is never changed. Saying it is ordinary would change nothing of that, so it is not taken.");
            else if (PullRequestProtected.BuildListed(onto, others))
                problems.Add($"{Shown(entry)} {Where}: a checkout would write it onto {Shown(onto)}, which is changed only where it is named. Saying it is ordinary would change nothing of that, so it is not taken.");
            // And as each system alone would write it: the rules of two together can make an ordinary name of one that either alone writes onto a protected file.
            else if (PullRequestProtected.Forms(entry).FirstOrDefault(f => PullRequestProtected.CiListed(f.Form, others) || PullRequestProtected.BuildListed(f.Form, others)) is { Form: not null } one)
                problems.Add($"{Shown(entry)} {Where}: {one.System} alone would write it as {Shown(one.Form)}, which is {(PullRequestProtected.CiListed(one.Form, others) ? "never changed" : "changed only where it is named")}. A name is said to be ordinary only when it is one on every system, so it is not taken.");
        }
        if (problems.Count > 0) return (null, problems);

        // An entry that can have no effect is said, not taken silently: a file or a folder named as changed only where named that is never changed anyway.
        var anyway = new ProjectProtected(made.Never, [], []);
        foreach (var entry in made.NamedOnly)
            if (PullRequestProtected.Ci(entry[^1] == '/' ? entry + "x" : entry, anyway))
                problems.Add($"{Shown(entry)} in the list of files that are changed only where they are named: {(entry[^1] == '/' ? "what lies under it" : "it")} is never changed anyway (by its name, by a folder it lies in, or because the list of files that are never changed has it), so the entry would have no effect. "
                    + "It is not taken: a file that is never changed is a person's to change, whatever is named.");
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
        if (entry.IndexOfAny(['*', '?', '[']) >= 0) return "it looks like a pattern (it has a \"*\", a \"?\" or a \"[\"). An entry is one path and no pattern: a folder with a \"/\" at its end, which stands for everything under it, or one file by its whole path.";
        if (entry[0] == '!') return "it begins with a \"!\". An entry names what is protected, and no entry takes anything out of a list.";
        if (entry == "~" || entry.StartsWith("~/", StringComparison.Ordinal)) return "it begins with a \"~\" for a person's own folder. A path is written from the top of the repository, by the names of its folders.";
        if (entry.Length >= 2 && char.IsAsciiLetter(entry[0]) && entry[1] == ':' && (entry.Length == 2 || entry[2] is '/' or '\\'))
            return "it begins with a drive's letter. A path is written from the top of the repository, by the names of its folders.";
        if (folders && entry.EnumerateRunes().Any(rune => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))
            return "it has a character in it that isn't seen. (A name with one is never changed anyway: a checkout could write it onto another file.)";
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
/// which nothing here reads: it is never changed at the top of the repository and under ".github", and anywhere
/// else it is a file like any other. So are, below the top of a repository: a file named like a pipeline with a
/// source file's ending ("src/Jenkinsfile.cs"), a folder named "azure-pipelines" or "eng/pipelines", "mise.toml",
/// and "CODEOWNERS" outside the places a host reads it (the top, "docs", ".github", ".gitlab"). ".gitattributes" is
/// never changed at any depth, since git reads it at any depth. And on purpose at any depth, changed only where
/// named: "package.json", "global.json", "tasks.py", "conftest.py", "setup.py" and the other names of
/// <see cref="BuildNames"/>, which a tool reads from whatever folder it is started in. What an agent that writes in the
/// repository reads as its instructions ("CLAUDE.md", "AGENTS.md", "GEMINI.md", ".cursorrules", ".cursor", ".codex",
/// ".aider.conf.yml", ".windsurfrules", ".clinerules") and what a program is started with on a person's machine
/// (".env", ".env." and anything) are never changed at any depth: an agent that repairs something reads the nested
/// ones too. "renovate.json" and ".renovaterc" with any ending are changed only where named at the top, and are
/// CI's under ".github". On purpose ordinary: a script (".ps1", ".sh", ".bat", ".cmd") outside the top and the
/// folders of scripts ("src/build.ps1"); a project that wants more names it as changed only where named. A list of Python requirements or constraints is the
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
        ".jenkins", ".drone", ".githooks", ".lefthook", ".devcontainer", ".claude", ".cursor", ".codex", ".clinerules",
        ".gemini", ".windsurf", ".roo", ".kiro", ".continue", ".junie", ".zed",
    ];

    /// <summary>A folder, or two folders one in the other, at the top of the repository only: everything under it is a pipeline's. Deeper, a folder of that name is a folder like any other ("src/azure-pipelines/readme.txt").</summary>
    public static readonly IReadOnlyList<string> CiTopFolders = ["azure-pipelines", "eng/pipelines"];

    /// <summary>Two folders, one in the other, at any depth: everything under the inner one is a pipeline's, or a program a package manager runs by itself.</summary>
    public static readonly IReadOnlyList<string> CiFolderPairs = [".yarn/releases", ".yarn/plugins", ".azure/pipelines", ".idea/runConfigurations"];

    /// <summary>A file of one of these names, in whatever folder it lies.</summary>
    public static readonly IReadOnlyList<string> CiNames =
    [
        ".gitlab-ci.yml", "bitbucket-pipelines.yml", ".travis.yml", ".travis.yaml", "appveyor.yml", "appveyor.yaml", ".appveyor.yml", ".appveyor.yaml", ".drone.yml", ".drone.yaml",
        ".woodpecker.yml", ".woodpecker.yaml", "buildkite.yml", "buildkite.yaml", ".azure-pipelines.yml", ".devcontainer.json",
        ".pre-commit-config.yaml",
        ".gitattributes", ".gitmodules", ".lfsconfig",
        // What a tool on a person's machine reads and runs by itself when the folder is entered or opened.
        ".envrc", ".mise.toml", ".mcp.json",
        // What an agent that writes in the repository reads as its instructions, from whatever folder it works in.
        "CLAUDE.md", "CLAUDE.local.md", "AGENTS.md", "AGENTS.override.md", "GEMINI.md", ".cursorrules", ".aider.conf.yml", ".aider.conf.yaml", ".windsurfrules", ".clinerules", ".roorules",
        "opencode.json", "opencode.jsonc",
    ];

    /// <summary>A file of one of these names at the top of the repository only: deeper it is a file like any other ("tools/mise.toml").</summary>
    public static readonly IReadOnlyList<string> CiTopNames = ["mise.toml", "mise.local.toml"];

    /// <summary>A path that is one of these, from the top of the repository only: where mise reads its settings beside the top. Deeper it is a file like any other ("src/.config/mise.toml").</summary>
    public static readonly IReadOnlyList<string> CiTopPaths = [".mise/config.toml", ".config/mise.toml"];

    /// <summary>A file whose name is one of these, a "-" and anything, in whatever folder: an AI tool's instructions for one of its modes (".clinerules-code").</summary>
    public static readonly IReadOnlyList<string> CiDashed = [".clinerules"];

    /// <summary>
    /// The names among the above that an AI tool that writes in a repository reads as its instructions: files, by
    /// the whole name, in whatever folder. Never changed at any depth and in any case, knowingly: so "docs/agents.md",
    /// a page about agents, goes to a person too. On a volume that ignores capitals it is the file such a tool
    /// reads when it works in that folder, and no list lifts that. Which tool reads which name is from memory,
    /// not looked up: Claude Code (CLAUDE.md, CLAUDE.local.md, .claude, .mcp.json), Codex (AGENTS.md,
    /// AGENTS.override.md, .codex), Gemini (GEMINI.md, .gemini), Cursor (.cursorrules, .cursor), aider
    /// (.aider.conf.yml and .yaml), Windsurf (.windsurfrules, .windsurf), Cline (.clinerules as a file or a folder,
    /// .clinerules- and a mode), Roo (.roorules, .roo), opencode (opencode.json, opencode.jsonc), Kiro (.kiro),
    /// Continue (.continue), Junie (.junie), Zed (.zed), and an editor's list of MCP servers (.vscode/mcp.json;
    /// of ".vscode" only the files named in <see cref="CiPaths"/> are never changed, not the folder whole).
    /// </summary>
    public static readonly IReadOnlyList<string> InstructionNames =
    [
        "CLAUDE.md", "CLAUDE.local.md", "AGENTS.md", "AGENTS.override.md", "GEMINI.md", ".cursorrules", ".aider.conf.yml", ".aider.conf.yaml", ".windsurfrules", ".clinerules", ".roorules",
        "opencode.json", "opencode.jsonc", ".mcp.json",
    ];

    /// <summary>The folders among <see cref="CiFolders"/> that are such a tool's own: everything under one is its instructions or its settings.</summary>
    public static readonly IReadOnlyList<string> InstructionFolders = [".claude", ".cursor", ".codex", ".clinerules", ".gemini", ".windsurf", ".roo", ".kiro", ".continue", ".junie", ".zed"];

    /// <summary>A file whose name is one of these, or one of these, a "." and anything, in whatever folder: what a program is started with on a person's machine, and may hold what nobody else is to read (".env", ".env.local", ".env.production").</summary>
    public static readonly IReadOnlyList<string> CiDotted = [".env"];

    /// <summary>Who owns what: the name, at the top of the repository or directly in one of the folders at the top, which is where a host reads it (and under ".github" or ".gitlab", which are CI's folders whole). Anywhere else it is a file like any other.</summary>
    public static readonly (string Name, IReadOnlyList<string> Folders) CiOwners = ("CODEOWNERS", ["docs"]);

    /// <summary>The endings by which a file is source or a text and no pipeline, where its name begins like one and it lies below the top of the repository ("src/Jenkinsfile.cs", "docs/Jenkinsfile.md").</summary>
    public static readonly IReadOnlyList<string> SourceEndings = [".cs", ".md", ".txt", ".rst", ".py", ".js", ".ts", ".java", ".kt", ".go", ".rs", ".rb", ".html"];

    /// <summary>A path that is one of these or ends with "/" and one of these: the tasks an editor runs when a folder is opened.</summary>
    public static readonly IReadOnlyList<string> CiPaths = [".vscode/tasks.json", ".vscode/settings.json", ".vscode/launch.json", ".vscode/mcp.json"];

    /// <summary>A file whose name is one of these, or one of these, a "." and anything, in whatever folder: a Jenkinsfile by any ending. (With a "-" and anything it is named-only: <see cref="Build"/>.)</summary>
    public static readonly IReadOnlyList<string> CiBeginnings = ["Jenkinsfile"];

    /// <summary>
    /// Azure Pipelines definitions and their templates, in whatever folder: a name that is the beginning and an
    /// "s", then nothing or a "." or "-" and anything, then one of the endings ("azure-pipelines.yml",
    /// "azure-pipelines-count.yml", "azure-pipelines.release.yaml").
    /// </summary>
    public static readonly (string Beginning, IReadOnlyList<string> Endings) CiPipelines = ("azure-pipeline", [".yml", ".yaml"]);

    /// <summary>The definition of an action: CI's at the top of the repository (and under ".github", which is CI's whole). Anywhere else it is a file like any other: nothing runs it unless a workflow names its folder.</summary>
    public static readonly IReadOnlyList<string> ActionNames = ["action.yml", "action.yaml"];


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
        // Which version of a tool is used, and what Bazel and Nix build by.
        ".tool-versions", ".nvmrc", ".python-version", "rust-toolchain", "rust-toolchain.toml",
        "WORKSPACE", "MODULE.bazel", "BUILD", "BUILD.bazel", "flake.nix", "flake.lock", "default.nix", "shell.nix",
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
        ".pth", ".csproj.user", ".bzl", ".cmake",
    ];

    /// <summary>A path that is one of these or ends with "/" and one of these.</summary>
    public static readonly IReadOnlyList<string> BuildPaths = [".config/dotnet-tools.json", "docs/conf.py", "gradle/wrapper/gradle-wrapper.properties"];

    /// <summary>What dependencies are updated by, at the top of the repository only (under ".github" it is CI's, with the folder): a file of one of the names, or one whose name is the beginning or the beginning, a "." and anything ("renovate.json", ".renovaterc", ".renovaterc.json5"). Deeper it is a file like any other.</summary>
    public static readonly (IReadOnlyList<string> Names, string Beginning) BuildTop = (["renovate.json", "renovate.json5"], ".renovaterc");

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
        // A letter and its mark as the one composed character, however either was written: macOS compares names so.
        try { path = path.Normalize(NormalizationForm.FormC); } catch (ArgumentException) { /* half of a pair: no name a checkout writes, and left as it is */ }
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
        project?.Plain is { Count: > 0 } plain && Composed(path) is var one && plain.Any(entry => Composed(entry) == one) ? null : Disguised(path);

    /// <summary><paramref name="path"/> with a letter and its mark as the one composed character; as it is where it can't be read so.</summary>
    internal static string Composed(string path)
    {
        if (path.All(char.IsAscii)) return path;
        try { return path.Normalize(NormalizationForm.FormC); } catch (ArgumentException) { return path; }
    }

    /// <summary>
    /// The name a checkout on Windows or macOS would write <paramref name="path"/> onto: each part without the
    /// characters that aren't seen or that macOS leaves out, cut where a ":" begins a second stream, without the
    /// "." and blanks at its end that Windows drops, and folded (<see cref="Fold"/>). Null when a part of it is a
    /// short name ("~" and a digit), which can stand for any file whose name begins so, or when nothing is left of
    /// a part. A path with no such form is itself, folded.
    /// </summary>
    internal static string? Undisguised(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Replace('\\', '/').Split('/'))
        {
            for (var i = 0; i + 1 < part.Length; i++)
                if (part[i] == '~' && char.IsAsciiDigit(part[i + 1])) return null;
            var seen = new StringBuilder();
            foreach (var rune in part.EnumerateRunes())
                if (!(Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator || rune.Value == 0xFFFD)) seen.Append(rune.ToString());
            var name = seen.ToString();
            if (name.IndexOf(':') is var stream && stream >= 0) name = name[..stream];
            name = name.TrimEnd('.', ' ');
            if (name.Length == 0) return null;
            parts.Add(name);
        }
        return Fold(string.Join('/', parts));
    }

    /// <summary>
    /// Whether <paramref name="path"/> is what runs in CI or by itself on a person's machine, says who owns what, or
    /// tells git how to treat files; or is one the person named as never changed for the project; or is a name that
    /// would be written onto another file (<see cref="DisguisedFor"/>).
    /// </summary>
    /// <param name="project">What the person named for the project; null for nothing beside the one list.</param>
    public static bool Ci(string path, ProjectProtected? project = null)
    {
        // Git's own folder first, and whatever the person named: nothing lifts it.
        if (GitFolder(path)) return true;
        if (DisguisedFor(path, project) != null) return true;
        // A short name of the kind Windows gives can stand for any file whose name begins so: no entry is taken that says one is ordinary, and were one there it would lift nothing.
        if (path.Split('/').Any(Short)) return true;
        // A name of a refused form that the person said is ordinary is asked as each system alone would write it: it is never changed when any of them says so.
        return Disguised(path) != null ? Forms(path).Any(form => CiListed(form.Form, project)) : CiListed(Fold(path), project);
    }

    /// <summary>
    /// Whether <paramref name="path"/> has a part that is git's own folder: ".git" in any case, at any depth, as
    /// it is written or as Windows alone, macOS alone or both together would write it (<see cref="Forms"/>: a "."
    /// or a blank at its end, a second stream, a character that isn't seen), or a short name Windows may have
    /// given it ("GIT~1"). Never changed, and no entry of a person's says otherwise: what lies in such a folder
    /// is a repository's settings and hooks, which git reads and runs wherever the folder is found to be one.
    /// Nothing here leans on git or a host refusing such a path.
    /// </summary>
    public static bool GitFolder(string path)
    {
        foreach (var part in path.Replace('\\', '/').Split('/'))
            if (part.StartsWith("git~", Any) && part.Length > 4 && char.IsAsciiDigit(part[4])) return true;
        return Forms(path).Any(form => form.Form.Split('/').Any(part => part.Equals(".git", Any)));
    }

    /// <summary>
    /// What <paramref name="path"/> would be written as under each system's rules alone, each folded
    /// (<see cref="Fold"/>): as git writes it (a system that keeps a name as it is); on Windows (a part is cut
    /// where a ":" begins a second stream and loses the "." and blanks at its end, and "\" parts it; characters
    /// that aren't seen stay); on macOS (characters that aren't seen or that it leaves out when it compares names
    /// are dropped; a ":" and a "." at the end stay); and under both together (<see cref="Undisguised"/>). A form
    /// that can't be told (a short name, a part of which nothing is left) is left out. A name is in a class when
    /// it is under any one of them: the rules together can make an ordinary name of one that either system alone
    /// writes onto a protected file ("azure-pipelines-a:b.yml" and a joiner: Windows cuts it to an ordinary name,
    /// macOS drops the joiner and has a pipeline).
    /// </summary>
    internal static IReadOnlyList<(string System, string Form)> Forms(string path)
    {
        var forms = new List<(string, string)> { ("a system that keeps names as they are written", Fold(path)) };
        static bool Unseen(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator || rune.Value == 0xFFFD;
        var windows = path.Replace('\\', '/').Split('/').Select(part => (part.IndexOf(':') is var stream and >= 0 ? part[..stream] : part).TrimEnd('.', ' ')).ToList();
        if (windows.All(part => part.Length > 0) && !path.Split('/').Any(Short)) forms.Add(("Windows", Fold(string.Join('/', windows))));
        var mac = path.Split('/').Select(part => string.Concat(part.EnumerateRunes().Where(rune => !Unseen(rune)).Select(rune => rune.ToString()))).ToList();
        if (mac.All(part => part.Length > 0)) forms.Add(("macOS", Fold(string.Join('/', mac))));
        if (Undisguised(path) is { } both) forms.Add(("Windows and macOS together", both));
        return forms;
    }

    /// <summary>Whether <paramref name="part"/> has a "~" and a digit: a short name of the kind Windows gives.</summary>
    private static bool Short(string part)
    {
        for (var i = 0; i + 1 < part.Length; i++)
            if (part[i] == '~' && char.IsAsciiDigit(part[i + 1])) return true;
        return false;
    }

    /// <summary>Whether <paramref name="path"/> is, or lies in, what an AI tool that writes in a repository reads as its instructions (<see cref="InstructionNames"/>, <see cref="InstructionFolders"/>, ".clinerules-" and a mode, ".vscode/mcp.json"), in any case and at any depth.</summary>
    public static bool Instructions(string path)
    {
        var parts = Fold(path).Split('/');
        return Has(InstructionNames, parts[^1]) || CiDashed.Any(b => parts[^1].StartsWith(b + "-", Any)) || parts[..^1].Any(folder => Has(InstructionFolders, folder)) || At([".vscode/mcp.json"], string.Join('/', parts));
    }

    /// <summary>Whether <paramref name="path"/>, folded, is in the list of what is never changed or is one the person named so.</summary>
    internal static bool CiListed(string path, ProjectProtected? project)
    {
        if (Named(project?.Never, path)) return true;
        var parts = path.Split('/');
        var name = parts[^1];
        var top = parts.Length == 1;
        return parts[..^1].Any(folder => Has(CiFolders, folder))
            || Under(CiFolderPairs, path)
            || CiTopFolders.Any(folder => path.StartsWith(folder + "/", Any))
            || Has(CiNames, name)
            || top && Has(CiTopNames, name)
            || Has(CiTopPaths, path)
            || CiDashed.Any(b => name.StartsWith(b + "-", Any))
            || CiDotted.Any(b => IsOrDotted(name, b))
            || name.Equals(CiOwners.Name, Any) && (top || parts.Length == 2 && Has(CiOwners.Folders, parts[0]))
            || At(CiPaths, path)
            || CiBeginnings.Any(b => IsOrDotted(name, b)) && (top || !SourceEndings.Any(e => name.EndsWith(e, Any)))
            || Pipeline(name)
            || top && Has(ActionNames, name);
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
        return Disguised(path) != null ? Forms(path).Any(form => BuildListed(form.Form, project)) : BuildListed(Fold(path), project);
    }

    /// <summary>Whether <paramref name="path"/>, folded, is in the list of what is changed only where it is named or is one the person named so.</summary>
    internal static bool BuildListed(string path, ProjectProtected? project)
    {
        if (Named(project?.NamedOnly, path)) return true;
        var parts = path.Split('/');
        var name = parts[^1];
        var scripts = parts[..^1].Any(folder => Has(ScriptFolders, folder));
        var near = parts.Length > 1 && Has(ScriptFolders, parts[0]) || parts.Length > 2 && Has(ScriptFolderParents, parts[0]) && Has(ScriptFolders, parts[1]);
        return Has(BuildNames, name)
            || BuildBeginnings.Any(b => IsOrDotted(name, b))
            || BuildDashed.Any(b => name.StartsWith(b + "-", Any))
            || BuildCompose.Beginnings.Any(b => name.StartsWith(b + ".", Any)) && BuildCompose.Endings.Any(e => name.EndsWith(e, Any))
            || Requirements(name)
            || parts.Length > 1 && parts[^2].Equals(BuildRequirementsFolder, Any) && name.EndsWith(BuildRequirements.Ending, Any)
            || BuildConfigs.Tools.Any(t => name.StartsWith(t + ".config.", Any)) && BuildConfigs.Endings.Any(e => name.EndsWith(e, Any))
            || Worded(name, BuildTypeScript.Beginning, BuildTypeScript.Ending, ".")
            || BuildEndings.Any(e => name.EndsWith(e, Any))
            || At(BuildPaths, path)
            || parts.Length == 1 && (Has(BuildTop.Names, name) || IsOrDotted(name, BuildTop.Beginning))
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
