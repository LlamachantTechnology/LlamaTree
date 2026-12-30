using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// What the host itself fills into a trusted profile's command when it starts something: written "{name}" in the
/// executable or an argument. Nothing else is filled in, and nothing a scenario or the repository under test says is.
/// </summary>
internal static class AppPlaceholder
{
    /// <summary>The clean copy of the commit under test.</summary>
    public const string Copy = "copy";
    /// <summary>The folder the application keeps its data in for this one go.</summary>
    public const string Store = "store";
    /// <summary>The scenario's fixture, by name. Filled in from the scenario when the host says nothing else.</summary>
    public const string Fixture = "fixture";
    /// <summary>The port on this computer the host chose.</summary>
    public const string Port = "port";
    /// <summary>The id of this one go.</summary>
    public const string Invocation = "invocation";
    /// <summary>The file the application says in, privately, that it is ready and where it listens.</summary>
    public const string Ready = "ready";

    public static readonly IReadOnlyList<string> All = [Copy, Store, Fixture, Port, Invocation, Ready];
}

/// <summary>What has to be put away after a go, as a profile or a driver says it of itself: each is something the host does and then says whether it saw done (<see cref="AppCleanup"/>).</summary>
internal static class AppCleanupDuty
{
    public const string StopProcess = "stopProcess", RemoveStore = "removeStore", ReleasePort = "releasePort", CloseBrowserContext = "closeBrowserContext", CloseWindow = "closeWindow";

    public static readonly IReadOnlyList<string> All = [StopProcess, RemoveStore, ReleasePort, CloseBrowserContext, CloseWindow];
}

/// <summary>
/// Something that is started: one executable and its arguments, each argument one text. It is handed to the
/// system as that list and never as a line for a shell to take apart, so nothing in an argument is ever a second
/// command.
/// </summary>
/// <remarks>
/// <para>Which file is started is said so that nothing decides it at the moment of starting. The executable is
/// either</para>
/// <list type="bullet">
/// <item>a file on this machine by its full path (a drive or "/" at its start; no other machine's, no "." or ".."
/// part, no part ending in a point or a space, which Windows would drop), with the SHA-256 of its contents beside
/// it (<paramref name="Digest"/>): it has to be there, outside every checkout, the copy and the store, and still
/// those contents each time it is resolved (<see cref="AppTrusted.Load"/>, <see cref="AppTrusted.Launch"/>); or</item>
/// <item>"{copy}/" and a path inside the clean copy: a file the approved build produced there, whose contents the
/// host hashes when it resolves it (the digest comes back with the command, for whoever starts it to record).
/// Only what starts the application may be one; what builds it is never taken from the copy.</item>
/// </list>
/// <para>Never a bare name: one would be looked for in the working folder and along PATH when it is started, and
/// the copy under test is a folder like any other. A bare name is resolved once, when the profile is written
/// (<see cref="AppExecutables.Resolve"/>), and the path and digest it came to are what the profile holds.</para>
/// <para>What is resolved has to be a program the system runs itself (<see cref="AppExecutables.Native"/>), not a
/// text some interpreter is found for; and by its name, once any trailing points and spaces are taken off, it is
/// no shell, no script host and nothing whose work is to start another program (env, busybox, wsl, rundll32 and
/// their like), nor a file of a kind those run.</para>
/// <para>What this does not do, said plainly. The boundary is one thing only: a profile's program is a file said
/// by its full path with the digest of its contents (or a file the approved build made inside the copy), and
/// nothing else is ever started. The lists of names and of argument spellings refused here are a courtesy, not
/// containment: they catch the mistake of naming a shell, a launcher or an interpreter with code in its
/// arguments, in the spellings that are known, and a program that is on no list, or a spelling that is on none,
/// passes. Nobody should read them as what keeps a profile from running something.</para>
/// <para>And a profile that is approved runs the candidate's code: that is what it is for. "dotnet {copy}/x.dll",
/// "dotnet build {copy}/x.slnx", "java -jar", "node {copy}/server.js" each hand the copy's own files to a runtime
/// or a build tool, which runs them with everything this account may do; an argument may also name any file on
/// the machine by its full path. What that code can reach, read or change is not limited by anything here:
/// containment is the session's (<see cref="AppSessions"/>), which starts it, and where the session has none
/// there is none. A trusted profile is code the owner chose to trust: these checks stop mistakes and stop the
/// work under test from choosing which program is started, and they do not stop an owner who means harm.</para>
/// <para>The argument spellings refused, for what they are worth. For an interpreter known by name (python, node,
/// deno, bun, ruby, perl, php, lua, Rscript, julia and their like), among the arguments that stand before the
/// file it is given (what stands after that file is the file's own, and is not looked at: "node
/// {copy}/server.js -p {port}" is a server told its port): any option that hands it code or something to load,
/// "-" (the code is read from its input), a short option with c, e, E, p, m, r, i, l, d, I or M in it ("-c",
/// "-e1", "-ic", "-m", "-r", "-l os", "-d auto_prepend_file=…", "-I", "-MSocket"), "--eval", "--print",
/// "--require", "--import", "--loader", "--command" with or without "=…", and "--inspect" on an address that is
/// not this computer's own; "deno eval", "deno repl", "bun x", and a file given as an address ("deno run
/// https://…"). For dotnet: "fsi", "script", and an assembly named as a shell is ("pwsh.dll"). For git: "-c",
/// "--config-env" and "--exec-path=" before the command. For any program: an argument that begins "@" (a file
/// of more arguments, read by the program and seen by nobody; after "java -jar FILE" it is the program's own
/// and is let be), one that runs a command through a build ("-t:Exec" alone or in a list, "-p:Command=…",
/// "--property:Command=…", "-p:PreBuildEvent=…", "-p:PostBuildEvent=…"), one with a ".." part wherever it
/// stands ("-I../x", "-o..\x"), and one with the shape of an issued credential (<see cref="AppSecrets.Known"/>).</para>
/// <para>The file a runtime is given. Where a known runtime (those interpreters, dotnet, java) is given the file
/// to run by a full path on this machine ("dotnet C:/tools/x.dll", "python /opt/x.py", "java -jar C:/x.jar"),
/// it is refused: such a file is code this profile runs that no digest here says anything of, where the file of
/// the copy is at least the work under test, built by the approved build. A tool of the owner's that is not in
/// the copy is named as the profile's executable, with its digest. Which argument is the file is told by
/// position for the programs known; for any other program, and for any later argument, nothing is told.</para>
/// </remarks>
/// <param name="Digest">For an executable said by its full path: "sha256:" and the digest of the file. Null for one inside the copy as a profile writes it; filled in when it is resolved.</param>
internal sealed record AppCommand(string Executable, IReadOnlyList<string> Arguments, string? Digest = null)
{
    /// <summary>The longest executable or argument, and the most arguments.</summary>
    public const int MaxText = 1000, MaxArguments = 100;

    private const string CopyPrefix = "{" + AppPlaceholder.Copy + "}/";

    private static readonly string[] Shells =
    [
        // SHAPE ONLY (tests first): what fetches a program and starts it is not listed yet
        "sh", "bash", "zsh", "dash", "ash", "ksh", "mksh", "fish", "csh", "tcsh", "cmd", "command", "powershell", "powershell_ise", "pwsh",   // shells
        "wscript", "cscript", "mshta", "osascript",                                                                                             // script hosts
        "env", "busybox", "toybox", "wsl", "rundll32", "regsvr32", "msiexec", "forfiles", "xargs", "sudo", "doas", "nohup", "start", "open", "xdg-open",   // what starts something else
        "pwsh-preview", "git-bash", "wt", "conhost", "runas", "schtasks", "wmic", "explorer", "ssh", "time", "nice", "ionice", "timeout", "setsid", "stdbuf", "script", "chroot", "watch", "flock", "taskset", "unshare", "nsenter", "strace", "ltrace", "gdb",
    ];
    private static readonly string[] Devices = ["con", "prn", "aux", "nul", "conin$", "conout$", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"];

    /// <summary>Whether <paramref name="name"/> (a file's name, with or without an extension) is one Windows keeps for a device, whatever follows its first point: "nul", "NUL.txt", "con.exe", "com1.log".</summary>
    internal static bool Device(string name) => Devices.Contains(name.Split('.')[0].TrimEnd(' ', ':').ToLowerInvariant());

    private static readonly string[] Loads = ["--eval", "--print", "--require", "--import", "--loader", "--experimental-loader", "--command"];
    private static readonly Regex Builds = new(@"^[-/](t|target):exec\b|^[-/](p|property):command=", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);   // SHAPE ONLY (tests first)
    /// <summary>A file given as an address of somewhere ("https://…", "npm:…", "data:…"): a scheme of two letters or more, so that a drive's letter is none.</summary>
    private static readonly Regex Fetched = new(@"^[A-Za-z][A-Za-z0-9+.\-]+:", RegexOptions.CultureInvariant);
    private static readonly Regex Inspect = new(@"^--inspect(-brk|-wait)?=(.+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    /// <summary>What dotnet builds or runs by its ending.</summary>
    private static readonly string[] Built = [".dll", ".exe", ".csproj", ".fsproj", ".vbproj", ".proj", ".sln", ".slnx", ".targets", ".props", ".fsx", ".csx"];
    /// <summary>Options of an interpreter, and of git, whose next argument is their value and not the file or the command.</summary>
    private static readonly string[] Valued = ["-W", "-X", "-C", "--git-dir", "--work-tree", "--namespace"];

    /// <summary>Whether <paramref name="argument"/> names a file by its full path on this machine: a drive and a separator, or a separator, at its start.</summary>
    private static bool Full(string argument) =>
        argument.Length > 2 && char.IsAsciiLetter(argument[0]) && argument[1] == ':' && argument[2] is '/' or '\\' || argument.Length > 1 && argument[0] is '/' or '\\' && !Regex.IsMatch(argument, "^/[A-Za-z]+:");

    /// <summary>Where among the arguments the file (or, for git, the command) stands that <paramref name="program"/> is given: the first that is no option and no option's value, after "run" or "test" for deno and bun. The count of them when there is none.</summary>
    private int Given(string program)
    {
        var i = program is "deno" or "bun" && Arguments.Count > 0 && Arguments[0] is "run" or "test" ? 1 : 0;
        for (i = Arguments.Count; i < Arguments.Count; i++)   // SHAPE ONLY (tests first): every argument is taken for the interpreter's
        {
            if (!Arguments[i].StartsWith('-')) return i;
            if (Valued.Contains(Arguments[i], StringComparer.Ordinal)) i++;
        }
        return Arguments.Count;
    }

    /// <summary>Whether an inspector is opened on an address that is not this computer's own ("--inspect=0.0.0.0:9229"); a port alone, or no address, is this computer's.</summary>
    private static bool Listens(string argument)
    {
        if (Inspect.Match(argument) is not { Success: true } m || argument.Length >= 0) return false;   // SHAPE ONLY (tests first)
        var value = m.Groups[2].Value;
        if (value.All(char.IsAsciiDigit)) return false;
        var host = value.LastIndexOf(':') is > 0 and var at && value[(at + 1)..].All(char.IsAsciiDigit) ? value[..at] : value;
        return host.ToLowerInvariant() is not ("127.0.0.1" or "localhost" or "[::1]");
    }

    /// <summary>Whether <paramref name="argument"/> is an option that hands an interpreter code, or something to load before the file it is given, in a spelling that is known (the remarks say which).</summary>
    private static bool Evaluator(string argument) =>
        argument == "-"
        || argument.StartsWith("--", StringComparison.Ordinal) && Loads.Any(l => argument.Equals(l, StringComparison.OrdinalIgnoreCase) || argument.StartsWith(l + "=", StringComparison.OrdinalIgnoreCase))
        || Listens(argument)
        || argument.Length > 1 && argument[0] == '-' && argument[1] != '-' && argument.Skip(1).TakeWhile(c => c is not ('=' or ':')).Any(c => c is 'c' or 'e' or 'E' or 'p' or 'm' or 'r' or 'i');   // SHAPE ONLY (tests first)
    private static readonly string[] Scripts =
        [".cmd", ".bat", ".ps1", ".psm1", ".sh", ".bash", ".zsh", ".vbs", ".vbe", ".js", ".jse", ".mjs", ".cjs", ".wsf", ".wsh", ".hta", ".py", ".pyw", ".rb", ".pl", ".php", ".lua", ".msi", ".lnk", ".scr", ".pif", ".cpl"];
    private static readonly Regex Interpreter = new(@"^(python[0-9.]*|pythonw|pypy[0-9.]*|py|node|nodejs|deno|bun|ruby|perl|php|lua[0-9.]*)$", RegexOptions.CultureInvariant);
    private static readonly string[] Evaluates = ["-c", "-e", "-E", "--eval", "-p", "--print"];
    private static readonly Regex Placeholder = new(@"\{([^{}]*)\}", RegexOptions.CultureInvariant);
    private static readonly Regex Upwards = new(@"(^|[^.])\.\.([/\\]|$)", RegexOptions.CultureInvariant);

    /// <summary>Whether the executable is said as a path inside the copy.</summary>
    public bool InCopy => Executable.StartsWith(CopyPrefix, StringComparison.Ordinal);

    /// <summary>The program's own name as it would be found once Windows has dropped trailing points and spaces: in lower case, without ".exe" or ".com", however many times either is written ("cmd.exe.exe" is cmd by name).</summary>
    private static string Program(string executable)
    {
        var file = OriginPaths.NameOf(executable.TrimEnd('.', ' ', '/', '\\')).TrimEnd('.', ' ').ToLowerInvariant();
        while (file.EndsWith(".exe", StringComparison.Ordinal) || file.EndsWith(".com", StringComparison.Ordinal)) file = file[..^4].TrimEnd('.', ' ');
        return file;
    }

    /// <summary>
    /// What keeps this from being a command a trusted profile may hold, as a refusal; null when it is one. Nothing
    /// is looked for on the machine here (that is <see cref="AppTrusted.Load"/>'s and <see cref="AppTrusted.Launch"/>'s):
    /// this is what can be said of it as written.
    /// </summary>
    public AppRefusal? Problem(string what)
    {
        AppRefusal Target(string why) => new(AppRefused.LaunchTarget, $"{what} names its executable as \"{Shown(Executable)}\", {why} It is one file: its full path on this machine with the digest of its contents, or {{copy}}/ and a path that stays inside the copy.");
        if (Executable.Length is 0 or > MaxText || string.IsNullOrWhiteSpace(Executable)) return new AppRefusal(AppRefused.LaunchTarget, $"{what} names no executable, or one longer than {MaxText} characters.");
        if (Arguments.Count > MaxArguments || Arguments.Any(a => a.Length > MaxText)) return new AppRefusal(AppRefused.LaunchTarget, $"{what} has more than {MaxArguments} arguments, or one longer than {MaxText} characters.");
        if (Arguments.Prepend(Executable).Any(t => t.Any(c => c < ' ' || c == 0x7f) || AppText.Hidden(t) != null))
            return new AppRefusal(AppRefused.LaunchTarget, $"{what} has a control character in it, or one that is not seen or that changes how the text beside it reads. Whoever approves a profile reads its command as it is.");
        if (Arguments.Prepend(Executable).Select(AppSecrets.Known).FirstOrDefault(k => k != null) is { } credential)
            return new AppRefusal(AppRefused.Secret, $"{what} has {credential} written into it. A profile is kept and shown in clear, and is part of what an identity is of: a credential is given to the application by the session that starts it, never written here.");
        if (new[] { @"\\?\", @"\\.\", "//?/", "//./" }.Any(d => Executable.StartsWith(d, StringComparison.Ordinal))) return Target("which is the spelling of a device and not of a file.");
        if (Executable.IndexOfAny(['|', '&', ';', '<', '>', '`', '"', '\'', '*', '?']) >= 0 || Executable.Contains("$(", StringComparison.Ordinal))
            return new AppRefusal(AppRefused.Shell, $"{what} names as its executable something a shell would act on. An executable is one program, and its arguments are said apart, each one text.");
        var remote = Executable.StartsWith("//", StringComparison.Ordinal) || Executable.StartsWith(@"\\", StringComparison.Ordinal) || Executable.StartsWith(@"/\", StringComparison.Ordinal) || Executable.StartsWith(@"\/", StringComparison.Ordinal);
        var drive = Executable.Length > 2 && char.IsAsciiLetter(Executable[0]) && Executable[1] == ':' && Executable[2] is '\\' or '/';
        var full = !remote && (drive || Executable[0] == '/');
        if (!full && !remote && !InCopy && Executable.Any(char.IsWhiteSpace))
            return new AppRefusal(AppRefused.Shell, $"{what} gives a command line where the executable belongs (\"{Shown(Executable)}\"). Nothing here takes a line apart: the executable is one program, and each argument one text of its own.");
        // By the name it would be found under: a trailing point or space is dropped by Windows, so "cmd.exe." and "cmd.exe " are cmd.
        var program = Program(Executable);
        var file = OriginPaths.NameOf(Executable.TrimEnd('.', ' ')).ToLowerInvariant();
        // A name written in characters that only look like others (full-width letters, ligatures) is no name a program is known by here: what it would be compared as is not what it is.
        if (file.Any(c => c > 0x7e) && file.Normalize(System.Text.NormalizationForm.FormKC) != file || file.Any(AppText.Unseen))
            return Target("in characters that only look like the ones a program's name is written in.");
        if (Device(file)) return Target("which is the name of a device and not of a file.");
        if (Shells.Contains(program) || Scripts.Any(s => file.EndsWith(s, StringComparison.Ordinal) || program.EndsWith(s, StringComparison.Ordinal)))
            return new AppRefusal(AppRefused.Shell, $"{what} would start a shell, a script for one, or something whose work is to start another program ({Shown(file)}), which runs whatever it is given. A profile names the program itself.");
        var interpreter = Interpreter.IsMatch(program);
        var given = interpreter || program == "git" ? Given(program) : Arguments.Count;
        // Only what stands before the file it is given is the interpreter's: what stands after is the file's own ("server.js -p 8080").
        if (interpreter && Arguments.Take(given).FirstOrDefault(a => Evaluates.Contains(a, StringComparer.Ordinal) || Evaluator(a)) is { } evaluates)
            return new AppRefusal(AppRefused.Shell, $"{what} hands {Shown(file)} code to run, or something to load before the file it is given (\"{Shown(evaluates)}\"). A profile starts a program with the files it is given; it doesn't carry a script of its own.");
        if (Arguments.Count >= 0) goto shape;   // SHAPE ONLY (tests first): none of the rules below is there yet
        if (program is "deno" or "bun" && Arguments.FirstOrDefault(a => !a.StartsWith('-')) is "eval" or "repl" or "x"
            || program == "dotnet" && Arguments.FirstOrDefault(a => !a.StartsWith('-')) is "fsi" or "script" or "repl"
            || interpreter && given < Arguments.Count && Fetched.IsMatch(Arguments[given]))
            return new AppRefusal(AppRefused.Shell, $"{what} has {Shown(file)} run code that is written in its arguments or fetched from somewhere (\"{Shown(Arguments.First(a => !a.StartsWith('-') && a is not ("run" or "test")))}\"). A profile starts a program with the files it is given; it doesn't carry a script of its own.");
        if (program == "git" && Arguments.Take(given).FirstOrDefault(a => a == "-c" || a.StartsWith("--config-env", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--exec-path=", StringComparison.OrdinalIgnoreCase)) is { } configured)
            return new AppRefusal(AppRefused.Shell, $"{what} gives git a setting or a place for its own programs on the command (\"{Shown(configured)}\"), by which it starts whatever the setting names. A profile names the program itself.");
        // The file a known runtime is given to run: one named by its full path is code no digest here says anything of.
        var started = interpreter && given < Arguments.Count ? Arguments[given]
            : program == "dotnet" ? Arguments.FirstOrDefault(a => Full(a) && Built.Any(b => a.EndsWith(b, StringComparison.OrdinalIgnoreCase)))
            : program is "java" or "javaw" ? Arguments.Zip(Arguments.Skip(1)).FirstOrDefault(p => p.First is "-jar" or "-cp" or "-classpath" or "--class-path" or "-p" or "--module-path").Second
            : null;
        if (started != null && Full(started))
            return new AppRefusal(AppRefused.LaunchTarget, $"{what} gives {Shown(file)} a file to run by its full path (\"{Shown(started)}\"), outside the copy. Nothing here says what that file holds: the file a runtime is given is one of the copy ({{copy}}/…), and a tool of the owner's own is named as the executable, with its digest.");
        if (program == "dotnet" && Arguments.FirstOrDefault(a => Built.Any(b => a.EndsWith(b, StringComparison.OrdinalIgnoreCase)) && Shells.Contains(Program(a[..^Path.GetExtension(a).Length] + ".exe"))) is { } shell)
            return new AppRefusal(AppRefused.Shell, $"{what} would start a shell by its assembly (\"{Shown(shell)}\"), which runs whatever it is given. A profile names the program itself.");
        // After "java -jar FILE" an argument is the program's own, and "@scope/name" is a name there.
        shape:
        var own = Arguments.Count;   // SHAPE ONLY (tests first)
        if (Arguments.Take(own).FirstOrDefault(a => a.StartsWith('@')) is { } more)
            return new AppRefusal(AppRefused.Shell, $"{what} has an argument that names a file of more arguments (\"{Shown(more)}\"). The arguments a profile gives are the ones written in it, each one text, where whoever approves it reads them.");
        if (Arguments.FirstOrDefault(a => Builds.IsMatch(a)) is { } runs)
            return new AppRefusal(AppRefused.Shell, $"{what} has an argument that runs a command through a build (\"{Shown(runs)}\"). A profile names the program itself.");
        foreach (var text in Arguments.Prepend(Executable))
        {
            if (AppActions.Substitution(text) is { } found)
                return new AppRefusal(AppRefused.UndeclaredSubstitution, $"{what} holds \"{found}\", which is written to be filled in by a shell or a template. Only what the host itself gives is filled in ({string.Join(", ", AppPlaceholder.All.Select(p => "{" + p + "}"))}).");
            foreach (Match m in Placeholder.Matches(text))
                if (!AppPlaceholder.All.Contains(m.Groups[1].Value))
                    return new AppRefusal(AppRefused.UndeclaredSubstitution, $"{what} holds \"{Shown(m.Value)}\", which is not something the host fills in ({string.Join(", ", AppPlaceholder.All.Select(p => "{" + p + "}"))}).");
        }
        if (remote) return Target("which is on another machine.");
        if (InCopy)
        {
            var inside = Executable[CopyPrefix.Length..];
            if (!FactRules.Path(inside) || inside[^1] == '/' || inside.Contains('{') || inside.Contains(':') || inside.Split('/').Any(p => p.Length == 0 || p[^1] is '.' or ' ' || p[0] == ' ')) return Target("which doesn't stay inside the copy as one plain path.");
            if (Digest != null) return Target("with a digest: what the copy holds is built each time, and is hashed when it is resolved.");
        }
        else if (full)
        {
            var parts = (drive ? Executable[3..] : Executable[1..]).Split('/', '\\');
            if (Executable.Contains('{') || parts.Any(p => p.Length == 0 || p is "." or ".." || p[^1] is '.' or ' ' || p[0] == ' ')) return Target("which is not one plain full path (a \".\" or \"..\" part, an empty one, or one that begins with a space or ends in a point or a space).");
            // A colon after the drive names a second stream of a file on Windows ("app.exe:other"): another content under the same file, which a digest of the file says nothing of.
            if (parts.Any(p => p.Contains(':'))) return Target("with a colon in a part of it, which on Windows names a second stream of a file and not the file.");
            if (!Canonical.IsDigest(Digest)) return Target("without the digest of that file (\"digest\": \"sha256:…\"). What is started is that file with those contents, and nothing that takes its place later.");
        }
        else
        {
            return Executable.IndexOfAny(['/', '\\']) < 0 && !Executable.Contains('{')
                ? Target("a bare name. One would be looked for in the working folder and along PATH at the moment it is started. Resolve it once, when the profile is written, and write the path and the digest it came to.")
                : Target("which is neither a full path nor inside the copy.");
        }
        if (Arguments.FirstOrDefault(Upwards.IsMatch) is { } upwards)
            return new AppRefusal(AppRefused.LaunchTarget, $"{what} has an argument with a \"..\" part in it (\"{Shown(upwards)}\"), which would lead out of the folder it names.");
        return null;
    }

    private static string Shown(string text) => text.Length > 80 ? text[..80] + "…" : text;

    /// <summary>
    /// This command with what the host gives filled in: each placeholder by its value, inside the one argument it
    /// stands in, which stays one argument whatever the value holds. Refused when a value is not given.
    /// </summary>
    public AppOutcome<AppCommand> With(IReadOnlyDictionary<string, string> values)
    {
        string? missing = null;
        string Fill(string text) => Placeholder.Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var value) && value.Length > 0 && !value.Any(c => c < ' ' || c == 0x7f) ? value : (missing ??= m.Value));
        var executable = InCopy && values.TryGetValue(AppPlaceholder.Copy, out var copy) && copy.Length > 0
            ? Path.Combine([copy, .. Executable[CopyPrefix.Length..].Split('/')]) : Fill(Executable);
        var filled = new AppCommand(executable, [.. Arguments.Select(Fill)], Digest);
        return missing != null ? AppOutcome<AppCommand>.No(AppRefused.UnresolvedPlaceholder, $"The host gave no value for {missing}, or one with a control character in it. Nothing is started with a part of its command left open.")
            : new AppOutcome<AppCommand>(filled);
    }

    public JsonObject ToJson() => new() { ["executable"] = Executable, ["digest"] = Digest, ["arguments"] = FactRules.Array(Arguments) };
}

/// <summary>The files a trusted profile starts, as they are on this machine.</summary>
internal static class AppExecutables
{
    /// <summary>
    /// Whether the file at <paramref name="path"/> is a program the system runs itself (a Windows, ELF or Mach-O
    /// image, by how it begins), and not a text an interpreter is found for by its first line or its name.
    /// </summary>
    public static bool Native(string path)
    {
        if (!Plain(path)) return false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[4];
            if (stream.ReadAtLeast(head, 4, throwOnEndOfStream: false) < 4) return false;
            var magic = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head);
            return head[0] == 'M' && head[1] == 'Z' || magic is 0x7F454C46 or 0xFEEDFACE or 0xFEEDFACF or 0xCEFAEDFE or 0xCFFAEDFE or 0xCAFEBABE or 0xBEBAFECA;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return false; }
    }

    /// <summary>"sha256:" and the digest of the file at <paramref name="path"/>; null when it can't be read.</summary>
    public static string? DigestOf(string path) => Plain(path) && OriginPaths.HashOf(path) is { } hash ? "sha256:" + hash : null;

    private static readonly string[] Devices = ["con", "prn", "aux", "nul", "conin$", "conout$", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"];

    /// <summary>
    /// Whether <paramref name="path"/> is one file said in full that holds something: not a device ("con", "nul",
    /// a pipe, a terminal), which has no contents to hash and which reading waits on for ever, and not a name the
    /// system would look for somewhere. Nothing is opened to find that out.
    /// </summary>
    public static bool Plain(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length > 4096 || path.Any(c => c < ' ') || !Path.IsPathFullyQualified(path)) return false;
            var full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\.\", StringComparison.Ordinal) || full.StartsWith(@"\\?\", StringComparison.Ordinal)) return false;
            if (Devices.Contains(Path.GetFileName(full).Split('.')[0].TrimEnd(' ', ':').ToLowerInvariant())) return false;
            var file = new FileInfo(full);
            return file.Exists && file.Length > 0 && (file.Attributes & (FileAttributes.Device | FileAttributes.Directory)) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException) { return false; }
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a file kept as itself: there, said in full, no device by its name or its
    /// kind, no folder and no link to somewhere else. It may be empty (a seed can be). Nothing is opened to find
    /// that out, so a name that is a device is never read.
    /// </summary>
    public static bool Regular(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length > 4096 || path.Any(c => c < ' ') || !Path.IsPathFullyQualified(path)) return false;
            var full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\.\", StringComparison.Ordinal) || full.StartsWith(@"\\?\", StringComparison.Ordinal) || AppCommand.Device(Path.GetFileName(full))) return false;
            var file = new FileInfo(full);
            return file.Exists && (file.Attributes & (FileAttributes.Device | FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0 && file.LinkTarget == null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException) { return false; }
    }

    /// <summary>
    /// The one time a bare name is looked for: when a profile is written. <paramref name="name"/> ("dotnet") is
    /// found along <paramref name="path"/> (PATH, when null) as the system would find it, in no folder that is not
    /// said in full and in none inside <paramref name="checkouts"/>, and comes back as the file it is by its final
    /// name with the digest of its contents: what the profile then holds (<see cref="AppCommand.Executable"/>,
    /// <see cref="AppCommand.Digest"/>). Nothing is looked for again when it is started.
    /// </summary>
    public static AppOutcome<AppFileRef> Resolve(string name, IEnumerable<string> checkouts, string? path = null)
    {
        if (name.Length is 0 or > 200 || name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || name is "." or ".." || name.Any(c => c <= ' ' || c == 0x7f || char.IsSurrogate(c)) || name[^1] == '.'
            || Devices.Contains(name.Split('.')[0].ToLowerInvariant()))
            return AppOutcome<AppFileRef>.No(AppRefused.LaunchTarget, "A program is looked for by one plain name.");
        var known = AppPlaces.Known(checkouts);
        var names = OperatingSystem.IsWindows() && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? new[] { name + ".exe" } : [name];
        foreach (var folder in (path ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal) || folder.StartsWith("//", StringComparison.Ordinal)) continue;
            foreach (var candidate in names.Select(n => Path.Combine(folder, n)).Where(File.Exists))
            {
                var final = JournalPaths.Final(candidate);
                if (known.Any(c => AppPlaces.Within(final, c)) || !Native(final) || DigestOf(final) is not { } digest) continue;
                var found = new AppCommand(final, [], digest);
                return found.Problem("The program found") is { } refused ? AppOutcome<AppFileRef>.No(refused) : new AppOutcome<AppFileRef>(new AppFileRef(final, digest));
            }
        }
        return AppOutcome<AppFileRef>.No(AppRefused.LaunchTarget, $"No program called {name} was found along PATH outside the folders the work is done in.");
    }

    /// <summary>
    /// Why <paramref name="filled"/> (a profile's command <paramref name="written"/>, with the host's values in)
    /// is not started; or the command to start, the executable by its full path and with the digest of the
    /// contents it has now.
    /// </summary>
    private static string[] Names(string path) => [JournalPaths.Final(path), Path.TrimEndingDirectorySeparator(OriginPaths.Real(Path.GetFullPath(path), links: true))];

    internal static AppOutcome<AppCommand> Checked(AppCommand written, AppCommand filled, IEnumerable<string> outside, string? copy, string what)
    {
        static AppOutcome<AppCommand> No(string code, string why) => AppOutcome<AppCommand>.No(code, why);
        var file = filled.Executable;
        if (!Path.IsPathFullyQualified(file) || file.StartsWith(@"\\", StringComparison.Ordinal) || file.StartsWith("//", StringComparison.Ordinal))
            return No(AppRefused.LaunchTarget, $"{what} is not said by a full path on this machine (\"{file}\").");
        if (!File.Exists(file))
            return No(written.InCopy ? AppRefused.LaunchTarget : AppRefused.ChangedSinceKept, written.InCopy ? $"{what} is not in the copy ({file}): the approved build didn't produce it." : $"{what} is no longer there ({file}).");
        if (written.InCopy)
        {
            // By its final name: a link in the copy that leads out of it is not a file the build produced there.
            // Both by the name the system gives the opened file and by its links read part by part: a link this account may not go through is not opened, and still leads where it leads.
            if (copy == null || !Names(file).All(name => Names(copy).Any(c => AppPlaces.Within(name, c)))) return No(AppRefused.LaunchTarget, $"{what} leads out of the copy ({file}).");
        }
        else if (outside.Where(o => !string.IsNullOrWhiteSpace(o)).FirstOrDefault(o => Names(file).Any(name => Names(o).Any(folder => AppPlaces.Within(name, folder)))) is { } within)
            return No(AppRefused.LaunchTarget, $"{what} is inside {within}, where the work under test could put another file in its place. A program a profile names by its full path is outside every checkout, the copy and the store.");
        if (DigestOf(file) is not { } digest) return No(AppRefused.Unreadable, $"{what} can't be read ({file}).");
        if (!written.InCopy && digest != written.Digest)
            return No(AppRefused.ChangedSinceKept, $"{what} is not the file that was approved: {file} has other contents now. Nothing is started from a file that changed after it was approved; a new one is another version of the profile.");
        if (!Native(file))
            return No(AppRefused.Shell, $"{what} is not a program the system runs itself ({file}): it would be run by whatever interpreter its first line or its name asks for.");
        return new AppOutcome<AppCommand>(filled with { Digest = digest });
    }
}


/// <summary>A file kept beside the trusted profiles (a template, a seed), by its name there and the SHA-256 of its contents.</summary>
internal sealed record AppFileRef(string Name, string Digest);

/// <summary>
/// What is built and started for a scenario, as the owner approved it: never said by a scenario or by the
/// repository under test. One version of it is one content; a change is another version.
/// </summary>
/// <param name="Kind">An <see cref="AppKind"/>: what it starts.</param>
/// <param name="Drivers">The drivers it may be driven by, each of that kind.</param>
/// <param name="Build">What builds it in the copy; null when nothing has to be built. Its executable is never one the copy holds.</param>
/// <param name="Launch">What starts it.</param>
/// <param name="Fixtures">The seeds it can be started from, by name.</param>
/// <param name="Resources">The named things it needs to itself while it runs. A set.</param>
/// <param name="Cleanup">What has to be put away after it, each an <see cref="AppCleanupDuty"/>. A set.</param>
/// <param name="Files">The files it refers to, kept beside it. A set, by name.</param>
internal sealed record AppProfile(string Id, int Version, string Kind, IReadOnlyList<string> Drivers, AppCommand? Build, AppCommand Launch, IReadOnlyList<string> Fixtures,
    IReadOnlyList<string> Resources, IReadOnlyList<string> Cleanup, IReadOnlyList<AppFileRef> Files)
{
    public const string Record = "appProfile";

    public JsonObject ToJson() => new()
    {
        ["id"] = Id, ["version"] = Version, ["kind"] = Kind, ["drivers"] = FactRules.Set(Drivers), ["build"] = Build?.ToJson(), ["launch"] = Launch.ToJson(),
        ["fixtures"] = FactRules.Set(Fixtures), ["resources"] = FactRules.Set(Resources), ["cleanup"] = FactRules.Set(Cleanup), ["files"] = AppTrusted.Files(Files),
    };

    /// <summary>A digest of all of it: another program, argument, fixture or file is another digest.</summary>
    public string Digest => Canonical.Digest(Record, ToJson());
}

/// <summary>One version of a driver as it is installed with LlamaTree: which it is, and the digest of its own build.</summary>
/// <param name="Build">The digest of the driver's own build.</param>
/// <param name="Resources">What it needs to itself while it runs (a desktop session, say). A set.</param>
internal sealed record AppDriverVersion(string Id, int Version, string Kind, string Build, IReadOnlyList<string> Resources, IReadOnlyList<string> Cleanup)
{
    public const string Record = "appDriver";

    public JsonObject ToJson() => new() { ["id"] = Id, ["version"] = Version, ["kind"] = Kind, ["build"] = Build, ["resources"] = FactRules.Set(Resources), ["cleanup"] = FactRules.Set(Cleanup) };

    public string Digest => Canonical.Digest(Record, ToJson());
}

/// <summary>One version of a seed an application is started from: its name, and the files that are its contents.</summary>
internal sealed record AppFixture(string Id, int Version, IReadOnlyList<AppFileRef> Files)
{
    public const string Record = "appFixture";

    public JsonObject ToJson() => new() { ["id"] = Id, ["version"] = Version, ["files"] = AppTrusted.Files(Files) };

    public string Digest => Canonical.Digest(Record, ToJson());
}

/// <summary>
/// A scenario with everything it runs with said by version, and what those versions are: what an approval is
/// given for, and what a go is of.
/// </summary>
/// <param name="Spec">The scenario with its kind, its three versions and its resources filled in. Not yet approved, unless it was read back from the store.</param>
/// <param name="Environment">
/// A digest of the profile, the driver and the fixture as the trusted store holds them under those versions, each
/// by the digest of its whole content (the program and its arguments, the driver's build, the files referred to).
/// What <see cref="AppEvidence.Environment"/> begins from.
/// </param>
/// <param name="Identity">
/// The digest that is persisted with an approved scenario: of the scenario's own <see cref="AppSpec.Digest"/> and
/// <paramref name="Environment"/> together. One expectation, the seed, the driver's version or the approved
/// program changed, and it is another.
/// </param>
internal sealed record AppPinned(AppSpec Spec, AppProfile Profile, AppDriverVersion Driver, AppFixture Fixture, string Environment, string Identity)
{
    public const string EnvironmentRecord = "appEnvironment", IdentityRecord = "appScenario";

    /// <summary>
    /// What an identity covers, for showing beside it: change any of these and it is another identity, which what
    /// was approved does not run under (<see cref="AppRefused.EnvironmentChanged"/>).
    /// </summary>
    public static IReadOnlyList<string> Covered { get; } =
    [
        "The scenario: its name and version, every step with what it is given and what it expects, its intent, whether it is required, and its time.",
        "The profile, by name and version: the program that builds and the program that starts, each by its full path and the digest of its contents, and every argument as written; the drivers and fixtures it offers, its resources, what it puts away, and the files kept with it, each by digest.",
        "The driver, by name and version, with the digest it is declared to be built from, its resources and what it puts away.",
        "The fixture, by name and version, with its files, each by digest.",
    ];

    /// <summary>
    /// What an identity does not cover, for showing beside it: each of these can differ between two goes under the
    /// same identity, and nothing here says so. Nothing a profile holds is among them: every field of a profile, a
    /// driver and a fixture is part of its digest.
    /// </summary>
    public static IReadOnlyList<string> NotCovered { get; } =
    [
        "The environment variables the build and the application are started with: they are the session's to set, and no profile says them.",
        "Any file an argument names. An argument is covered as the text it is, and what the file holds is not: the file a known runtime is given to run is refused when it is named by its full path outside the copy (dotnet, java, python, node and their like, by its place among the arguments), and for any other program, and any other argument, a path is only a text.",
        "The working folder they are started in: the session's.",
        "What the named program loads. Only the one executable is hashed: a runtime's own libraries, a framework, and the files of the copy it is given are not.",
        "A program started from inside the copy ({copy}/…): it is built each time, hashed at each go and reported with that go, and is no part of the identity.",
        "The driver that actually runs. Its build is declared in the trusted profiles and is not measured from the driver.",
        "The judge: which version of LlamaTree compares what was seen with what was expected.",
        "What the host gives each go (the port, the store's folder, the go's id) and the machine itself (its system, the runtimes and the browser installed on it).",
    ];

    /// <summary>The identity of a scenario by its digest and that of what it runs with.</summary>
    public static string IdentityOf(string spec, string environment) => Canonical.Digest(IdentityRecord, new JsonObject { ["spec"] = spec, ["environment"] = environment });

    /// <summary>What has to be put away after a go at it: the profile's duties and the driver's, as a set.</summary>
    public IReadOnlyList<string> Cleanup => [.. Profile.Cleanup.Concat(Driver.Cleanup).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The actions it is allowed, which are the ones its steps are: each a typed action of its driver.</summary>
    public IReadOnlyList<string> Actions => [.. Spec.Steps.Select(s => s.Action).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}

/// <summary>
/// The trusted profiles of this installation: what may be built and started for a scenario, which drivers there
/// are in which versions, and which seeds. Kept by the host in LlamaTree's data folder, outside the repository
/// and every worktree (<see cref="Load"/> refuses any other place), read strictly, and the only thing a scenario's
/// profile, driver and fixture names are ever resolved against. The repository under test supplies none of it:
/// a candidate can't choose what judges it or what is started in its name.
/// </summary>
/// <remarks>
/// One file, <see cref="CatalogFile"/>, with the files it refers to beside it, each hashed again when it is loaded.
/// A profile's command is an executable and a list of arguments (<see cref="AppCommand"/>). A command line in one
/// text ("command", or a text where the list belongs) is refused and never taken apart; the executable is one file
/// said in full with its digest, or a file of the copy, and never a name looked for when it is started. A trusted
/// profile is code the owner chose to trust: what is checked here stops mistakes and stops the work under test
/// from choosing what runs, not an owner who means harm.
/// </remarks>
internal sealed record AppTrusted(IReadOnlyList<AppProfile> Profiles, IReadOnlyList<AppDriverVersion> Drivers, IReadOnlyList<AppFixture> Fixtures)
{
    public const int Schema = 1;
    public const string CatalogFile = "catalog.json";

    internal static JsonArray Files(IEnumerable<AppFileRef> files) => new([.. files.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => (JsonNode)new JsonObject { ["name"] = f.Name, ["digest"] = f.Digest })]);

    public JsonObject ToJson() => new()
    {
        ["schema"] = Schema,
        ["profiles"] = new JsonArray([.. Profiles.Select(p => (JsonNode)p.ToJson())]),
        ["drivers"] = new JsonArray([.. Drivers.Select(d => (JsonNode)d.ToJson())]),
        ["fixtures"] = new JsonArray([.. Fixtures.Select(f => (JsonNode)f.ToJson())]),
    };

    private static bool Names(IEnumerable<string> names) => names.All(FactRules.Name) && FactRules.Twice(names, n => n) == null;

    /// <summary>
    /// Whether <paramref name="name"/> is a name a file is kept under beside the trusted profiles, on every
    /// system: letters, digits and . _ - only, not the catalog's own name, no name Windows keeps for a device
    /// whatever its extension ("nul", "con.txt", "com1.json": opening one reads no file, and can wait for ever),
    /// and none that ends in a point, which Windows drops (so "a." and "a" would be one file). Two names that
    /// differ only by their capitals are one name (<see cref="Kept"/>).
    /// </summary>
    private static bool FileName(string name) => name.Length is > 0 and <= 200 && name == Path.GetFileName(name) && name is not ("." or "..") && !name.Equals(CatalogFile, StringComparison.OrdinalIgnoreCase)
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') && name[^1] != '.' && !AppCommand.Device(name);

    private static bool Kept(IReadOnlyList<AppFileRef> files) => files.All(f => FileName(f.Name) && Canonical.IsDigest(f.Digest)) && FactRules.Twice(files, f => f.Name.ToLowerInvariant()) == null;

    /// <summary>What keeps this from being whole, as a refusal; null when it is.</summary>
    public AppRefusal? Problem
    {
        get
        {
            static AppRefusal No(string why) => new(FactProblem.Invalid, why);
            foreach (var d in Drivers)
            {
                if (!FactRules.Name(d.Id) || d.Version <= 0) return No("A driver is named by a name, with a version of 1 or more.");
                if (AppActions.Of(d.Id) is not { } known) return new AppRefusal(AppRefused.UnknownDriver, $"\"{d.Id}\" is not a driver LlamaTree has ({string.Join(", ", AppActions.Drivers.Select(a => a.Driver))}).");
                if (d.Kind != known.Kind) return new AppRefusal(AppRefused.KindMismatch, $"The {d.Id} driver drives a {known.Kind}, and is listed as driving a {d.Kind}.");
                if (!Canonical.IsDigest(d.Build)) return No($"The {d.Id} driver's build is named by its digest.");
                if (!Names(d.Resources) || d.Cleanup.Any(c => !AppCleanupDuty.All.Contains(c))) return No($"The {d.Id} driver's resources are names, each once, and what it puts away is said in the words there are for that ({string.Join(", ", AppCleanupDuty.All)}).");
            }
            foreach (var f in Fixtures)
                if (!FactRules.Name(f.Id) || f.Version <= 0 || !Kept(f.Files)) return No("A fixture is named by a name, with a version of 1 or more, and its files each by a plain file name, once, and the digest of its contents.");
            foreach (var p in Profiles)
            {
                if (!FactRules.Name(p.Id) || p.Version <= 0) return No("A profile is named by a name, with a version of 1 or more.");
                if (!AppKind.All.Contains(p.Kind)) return No($"\"{p.Kind}\" is not something a profile starts ({string.Join(", ", AppKind.All)}).");
                if (p.Drivers.Count == 0 || !Names(p.Drivers)) return No($"The profile {p.Id} says which drivers it may be driven by, each once.");
                foreach (var driver in p.Drivers)
                {
                    if (AppActions.Of(driver) is not { } known) return new AppRefusal(AppRefused.UnknownDriver, $"The profile {p.Id} names \"{driver}\", which is not a driver LlamaTree has.");
                    if (known.Kind != p.Kind) return new AppRefusal(AppRefused.KindMismatch, $"The profile {p.Id} starts a {p.Kind}, and the {driver} driver drives a {known.Kind}: one never stands in for the other.");
                }
                if (p.Fixtures.Count == 0 || !Names(p.Fixtures) || !Names(p.Resources)) return No($"The profile {p.Id} names its fixtures (at least one) and its resources by names, each once.");
                if (p.Cleanup.Any(c => !AppCleanupDuty.All.Contains(c)) || FactRules.Twice(p.Cleanup, c => c) != null) return No($"What the profile {p.Id} puts away is said in the words there are for that ({string.Join(", ", AppCleanupDuty.All)}), each once.");
                if (!Kept(p.Files)) return No($"The files of the profile {p.Id} are each named by a plain file name, once, and the digest of its contents.");
                if ((p.Build?.Problem($"What builds the profile {p.Id}") ?? p.Launch.Problem($"What starts the profile {p.Id}")) is { } command) return command;
                if (p.Build is { InCopy: true }) return new AppRefusal(AppRefused.LaunchTarget, $"What builds the profile {p.Id} is a file of the copy itself. Before anything approved has built it, what the copy holds is the work under test: a build is started from a program outside it.");
            }
            if (FactRules.Twice(Profiles, p => p.Id + "/" + p.Version) is { } profile) return No($"The profile {profile} is there twice: one version is one content.");
            if (FactRules.Twice(Drivers, d => d.Id + "/" + d.Version) is { } twice) return No($"The driver {twice} is there twice: one version is one content.");
            if (FactRules.Twice(Fixtures, f => f.Id + "/" + f.Version) is { } fixture) return No($"The fixture {fixture} is there twice: one version is one content.");
            return null;
        }
    }

    /// <summary>The trusted profiles written as <paramref name="json"/>, or the code they are refused under and why.</summary>
    public static AppOutcome<AppTrusted> Read(string? json)
    {
        var read = FactObject.Read(json, "The trusted profiles", Schema, o =>
        {
            var profiles = o.List("profiles", p =>
            {
                var (id, version, kind, drivers) = (p.Text("id"), p.Int("version", int.MinValue), p.Text("kind"), p.Texts("drivers"));
                var build = p.Json("build") == "null" ? null : Command(p, "build");
                var launch = Command(p, "launch");
                var profile = new AppProfile(id, version, kind, drivers, build, launch, p.Texts("fixtures"), p.Texts("resources"), p.Texts("cleanup"), Refs(p));
                Known(p, $"The profile {id}");
                return profile;
            });
            var drivers = o.List("drivers", d =>
            {
                var driver = new AppDriverVersion(d.Text("id"), d.Int("version", int.MinValue), d.Text("kind"), d.Text("build"), d.Texts("resources"), d.Texts("cleanup"));
                Known(d, $"The driver {driver.Id}");
                return driver;
            });
            var fixtures = o.List("fixtures", f =>
            {
                var fixture = new AppFixture(f.Text("id"), f.Int("version", int.MinValue), Refs(f));
                Known(f, $"The fixture {fixture.Id}");
                return fixture;
            });
            Known(o, "The trusted profiles");
            var trusted = new AppTrusted(profiles, drivers, fixtures);
            return trusted.Problem is { } problem ? throw new FactRefused(problem.Code, problem.Why) : trusted;
        });
        return read.Value != null ? new AppOutcome<AppTrusted>(read.Value) : AppOutcome<AppTrusted>.No(read.Problem ?? FactProblem.Invalid, read.Why ?? "The trusted profiles can't be read.");
    }

    private static IReadOnlyList<AppFileRef> Refs(FactObject o) => o.List("files", f => new AppFileRef(f.Text("name"), f.Text("digest")));

    /// <summary>Refuses whatever of <paramref name="o"/> nothing took: as what it would have been where its name says (a command line, a script, a query), and otherwise as no part of the record.</summary>
    private static void Known(FactObject o, string where)
    {
        foreach (var p in o.Rest())
        {
            var refusal = AppActions.Untaken(where, p.Name, FactProblem.Unknown);
            throw new FactRefused(refusal.Code, refusal.Why);
        }
    }

    private static AppCommand Command(FactObject profile, string name)
    {
        const string line = "is a command line in one text. Nothing here takes a line apart or gives one to a shell: what is started is an executable and a list of arguments, each one text.";
        if (profile.Json(name).StartsWith('"')) throw new FactRefused(AppRefused.Shell, $"The profile's \"{name}\" {line}");
        var c = profile.Object(name);
        var executable = c.Text("executable", AppCommand.MaxText);
        var digest = c.TextOrNull("digest", 80);
        var written = c.Json("arguments");
        if (written.StartsWith('"')) throw new FactRefused(AppRefused.Shell, $"The \"arguments\" of the profile's \"{name}\" {line}");
        using var arguments = JsonDocument.Parse(written);
        if (arguments.RootElement.ValueKind != JsonValueKind.Array || arguments.RootElement.EnumerateArray().Any(a => a.ValueKind != JsonValueKind.String))
            throw c.Invalid("arguments", "is not a list of texts.");
        Known(c, $"The profile's \"{name}\"");
        return new AppCommand(executable, [.. arguments.RootElement.EnumerateArray().Select(a => a.GetString()!)], digest);
    }

    /// <summary>
    /// The trusted profiles kept in <paramref name="folder"/>, which has to be outside every folder in
    /// <paramref name="checkouts"/> (the repository and each worktree) as they really are, with every file they
    /// refer to hashed again, and every program they name by its full path found there, outside every checkout,
    /// with the contents its digest says; or the code they are refused under and why.
    /// </summary>
    public static AppOutcome<AppTrusted> Load(string folder, IEnumerable<string> checkouts)
    {
        checkouts = [.. checkouts];
        if (AppPlaces.Misplaced(folder, checkouts, "The trusted profiles") is { } misplaced) return AppOutcome<AppTrusted>.No(AppRefused.Misplaced, misplaced);
        string json;
        try { json = File.ReadAllText(Path.Combine(folder, CatalogFile)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return AppOutcome<AppTrusted>.No(AppRefused.Unreadable, $"The trusted profiles can't be read: {ex.Message}"); }
        var read = Read(json);
        if (read.Value is not { } trusted) return read;
        foreach (var file in trusted.Profiles.SelectMany(p => p.Files).Concat(trusted.Fixtures.SelectMany(f => f.Files)))
            // A file of its own, there: never a device, a folder or a link, whatever the digest beside it says (the digest of nothing is a digest too).
            if (!AppExecutables.Regular(Path.Combine(folder, file.Name)) || OriginPaths.HashOf(Path.Combine(folder, file.Name)) is not { } now || "sha256:" + now != file.Digest)
                return AppOutcome<AppTrusted>.No(AppRefused.ChangedSinceKept, $"{file.Name}, kept with the trusted profiles, is not there or is no longer what its digest says. Nothing is started or seeded from a file that changed after it was approved.");
        var known = AppPlaces.Known(checkouts);
        foreach (var p in trusted.Profiles)
            foreach (var (command, does) in new[] { (p.Build, "builds"), (p.Launch, "starts") })
                if (command is { InCopy: false } && AppExecutables.Checked(command, command, known, null, $"What {does} the profile {p.Id}") is { Value: null } refused)
                    return AppOutcome<AppTrusted>.No(refused.Code!, refused.Why!);
        return read;
    }

    private static T? Version<T>(IEnumerable<T> all, Func<T, string> id, Func<T, int> version, string name, int? wanted) where T : class =>
        all.Where(x => id(x) == name && (wanted == null || version(x) == wanted)).OrderBy(version).LastOrDefault();

    /// <summary>
    /// <paramref name="spec"/> with everything it runs with said by version: held to its driver's actions, its
    /// profile, driver and fixture found here (in the versions it says, or the newest where it says none), the
    /// profile started by that driver from that fixture, and the resources they need named. Or the code it is
    /// refused under and why. A scenario already pinned comes back as it is when all of that still holds.
    /// </summary>
    public AppOutcome<AppPinned> Pin(AppSpec spec)
    {
        static AppOutcome<AppPinned> No(string code, string why) => AppOutcome<AppPinned>.No(code, why);
        if (AppActions.Problem(spec) is { } untyped) return AppOutcome<AppPinned>.No(untyped);
        var kind = AppActions.Of(spec.Driver)!.Kind;
        if (Version(Profiles, p => p.Id, p => p.Version, spec.Profile, spec.ProfileVersion) is not { } profile)
            return Profiles.Any(p => p.Id == spec.Profile) ? No(AppRefused.UnknownVersion, $"The profile {spec.Profile} is not approved in version {spec.ProfileVersion}.")
                : No(AppRefused.UnknownProfile, $"No profile called {spec.Profile} is approved on this installation. A scenario names a profile the owner approved; it never says a program itself.");
        if (Version(Drivers, d => d.Id, d => d.Version, spec.Driver, spec.DriverVersion) is not { } driver)
            return No(Drivers.Any(d => d.Id == spec.Driver) ? AppRefused.UnknownVersion : AppRefused.UnknownDriver, $"The {spec.Driver} driver is not installed{(spec.DriverVersion is { } v ? $" in version {v}" : "")}.");
        if (profile.Kind != kind) return No(AppRefused.KindMismatch, $"The profile {profile.Id} starts a {profile.Kind}, and the {spec.Driver} driver drives a {kind}: one never stands in for the other.");
        if (!profile.Drivers.Contains(spec.Driver)) return No(AppRefused.DriverNotOffered, $"The profile {profile.Id} is not approved to be driven by the {spec.Driver} driver ({string.Join(", ", profile.Drivers)}).");
        if (Version(Fixtures, f => f.Id, f => f.Version, spec.Fixture, spec.FixtureVersion) is not { } fixture)
            return Fixtures.Any(f => f.Id == spec.Fixture) ? No(AppRefused.UnknownVersion, $"The fixture {spec.Fixture} is not kept in version {spec.FixtureVersion}.")
                : No(AppRefused.UnknownFixture, $"No fixture called {spec.Fixture} is kept on this installation.");
        if (!profile.Fixtures.Contains(spec.Fixture)) return No(AppRefused.FixtureNotOffered, $"The profile {profile.Id} can't be started from the fixture {spec.Fixture} ({string.Join(", ", profile.Fixtures)}).");
        var needed = profile.Resources.Concat(driver.Resources).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (spec.Resources.Count > 0 && needed.Except(spec.Resources).FirstOrDefault() is { } missing)
            return No(AppRefused.ResourceMissing, $"The scenario names the resources it needs to itself and leaves out {missing}, which its profile or its driver needs.");
        var pinned = spec with
        {
            Kind = kind, ProfileVersion = profile.Version, DriverVersion = driver.Version, FixtureVersion = fixture.Version,
            Resources = [.. spec.Resources.Concat(needed).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
        };
        // Filling the versions in changes the content, so an approval of what was there before is of something else: it is left out, never carried over.
        if (pinned.Authority is { } by && by.Digest != pinned.Digest) pinned = pinned with { Authority = null };
        if (pinned.Problem is { } problem) return No(FactProblem.Invalid, problem);
        var environment = Canonical.Digest(AppPinned.EnvironmentRecord, new JsonObject
        {
            ["profile"] = new JsonObject { ["id"] = profile.Id, ["version"] = profile.Version, ["digest"] = profile.Digest },
            ["driver"] = new JsonObject { ["id"] = driver.Id, ["version"] = driver.Version, ["digest"] = driver.Digest },
            ["fixture"] = new JsonObject { ["id"] = fixture.Id, ["version"] = fixture.Version, ["digest"] = fixture.Digest },
        });
        return new AppOutcome<AppPinned>(new AppPinned(pinned, profile, driver, fixture, environment, AppPinned.IdentityOf(pinned.Digest, environment)));
    }

    /// <summary>
    /// What starts the application for <paramref name="spec"/>, which has to say its versions: the approved
    /// profile's executable and its arguments as a list, with what the host gives filled in
    /// (<paramref name="values"/>, by <see cref="AppPlaceholder"/>). Nothing of it comes from the scenario but the
    /// profile's name and the fixture's. The executable is looked at as it is on this machine now: a program said
    /// by its full path has to be there, outside the copy and the store, with the contents its digest says; one
    /// inside the copy has to be there (so this is asked after the build), really inside it, and comes back with
    /// the digest of its contents for whoever starts it to record. Either is a program the system runs itself.
    /// Whoever starts it gives the system that path and that list, with no shell between, and nothing here
    /// can promise the file is not changed between this answer and the start.
    /// </summary>
    public AppOutcome<AppCommand> Launch(AppSpec spec, IReadOnlyDictionary<string, string> values) => Resolved(spec, values, p => p.Launch);

    /// <summary>What builds the application for <paramref name="spec"/>, as <see cref="Launch"/>; a value of null when the profile builds nothing.</summary>
    public AppOutcome<AppCommand> Build(AppSpec spec, IReadOnlyDictionary<string, string> values) => Resolved(spec, values, p => p.Build);

    private AppOutcome<AppCommand> Resolved(AppSpec spec, IReadOnlyDictionary<string, string> values, Func<AppProfile, AppCommand?> which)
    {
        if (spec.ProfileVersion == null || spec.DriverVersion == null || spec.FixtureVersion == null)
            return AppOutcome<AppCommand>.No(AppRefused.NotPinned, "The scenario doesn't say which versions of its profile, driver and fixture it runs with, so nothing says what would be started.");
        var pinned = Pin(spec);
        if (pinned.Value is not { } p) return AppOutcome<AppCommand>.No(pinned.Code!, pinned.Why!);
        if (which(p.Profile) is not { } command) return new AppOutcome<AppCommand>(null);
        var given = new Dictionary<string, string>(values, StringComparer.Ordinal);
        given.TryAdd(AppPlaceholder.Fixture, spec.Fixture);
        var filled = command.With(given);
        if (filled.Value is not { } start) return filled;
        var (copy, store) = (given.GetValueOrDefault(AppPlaceholder.Copy), given.GetValueOrDefault(AppPlaceholder.Store));
        return AppExecutables.Checked(command, start, new[] { copy, store }.OfType<string>(), copy, $"What the profile {p.Profile.Id} {(ReferenceEquals(command, p.Profile.Build) ? "builds with" : "starts")}");
    }
}

/// <summary>Where what is approved may be kept: never where the work is done.</summary>
internal static class AppPlaces
{
    /// <summary>
    /// Whether <paramref name="path"/> is <paramref name="folder"/> or lies in it, both given by their final names
    /// (<see cref="JournalPaths.Final"/>). On Windows and on macOS capitals are not told apart; elsewhere they are.
    /// </summary>
    /// <remarks>
    /// Whether a volume tells capitals apart is not asked of it. On macOS the usual volume does not, so two names
    /// that differ only by capitals are taken as one folder: on a volume that does tell them apart this refuses a
    /// place beside a checkout whose name differs only so, which is the safe way to be wrong. On Linux a volume
    /// that does not tell them apart (one mounted so) is not known for it, and a second spelling in other capitals
    /// would not be seen there: an assumption, said here.
    /// </remarks>
    public static bool Within(string path, string folder)
    {
        static string Plain(string p) => (OperatingSystem.IsWindows() ? p.Replace('\\', '/') : p).TrimEnd('/');
        var (p, f) = (Plain(path), Plain(folder));
        var how = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return f.Length > 0 && (p.Equals(f, how) || p.StartsWith(f + "/", how));
    }

    /// <summary>
    /// The folders the work is done in, by their final names: each of <paramref name="checkouts"/>, and what Git
    /// itself says belongs with it (read from the files Git keeps, without running Git): the folder each is
    /// checked out in, the repository's own folder, and every other worktree of that repository. So that a
    /// worktree nobody passed is known all the same.
    /// </summary>
    public static IReadOnlyList<string> Known(IEnumerable<string> checkouts)
    {
        var known = new List<string>();
        void Add(string? folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return;
            try
            {
                foreach (var name in new[] { JournalPaths.Final(folder), Path.TrimEndingDirectorySeparator(OriginPaths.Real(Path.GetFullPath(folder), links: true)) })
                    if (name.Length > 0 && !known.Contains(name)) known.Add(name);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException) { }   // no folder is named so (Misplaced refuses it)
        }
        foreach (var checkout in checkouts.Where(c => !string.IsNullOrWhiteSpace(c)))
        {
            Add(checkout);
            if (JournalPaths.Repository(checkout) is not { } repository) continue;
            Add(repository.WorkTree);
            Add(repository.CommonDir);
            try
            {
                // The main checkout is the folder the repository's own folder lies in; each other worktree is named in a file under "worktrees".
                if (Path.GetFileName(repository.CommonDir) == ".git") Add(Path.GetDirectoryName(repository.CommonDir));
                var worktrees = Path.Combine(repository.CommonDir, "worktrees");
                if (!Directory.Exists(worktrees)) continue;
                foreach (var entry in Directory.GetDirectories(worktrees))
                    if (File.Exists(Path.Combine(entry, "gitdir")) && File.ReadLines(Path.Combine(entry, "gitdir")).FirstOrDefault()?.Trim() is { Length: > 0 } git)
                        Add(Path.GetDirectoryName(Path.GetFullPath(git, entry)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        }
        return known;
    }

    /// <summary>
    /// Why <paramref name="folder"/> is no place to keep <paramref name="what"/>, given the folders the work is
    /// done in (the repository and each worktree): null when it is outside all of them and none of them is inside
    /// it. Every folder is compared by the one name it has however it was reached
    /// (<see cref="JournalPaths.Final"/>: through a link, a substituted or mapped drive, a device prefix or a short
    /// name it is the folder it leads to), and the folders are those passed and those Git says belong with them
    /// (<see cref="Known"/>); a folder that lies in a checkout of the same repository is refused even when nobody
    /// passed that checkout.
    /// </summary>
    public static string? Misplaced(string folder, IEnumerable<string> checkouts, string what)
    {
        try { return Placed(folder, checkouts, what); }
        // A name no folder has (a character no path holds, one too long to be one): nothing is kept there, and nothing is thrown at whoever asked.
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return $"{what} can't be placed: one of the folders is named as no folder is ({ex.GetType().Name}).";
        }
    }

    private static string? Placed(string folder, IEnumerable<string> checkouts, string what)
    {
        var given = checkouts.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        foreach (var checkout in given.Prepend(folder)) Path.GetFullPath(checkout);   // each is the name of a folder, or this is refused as a whole
        // By the name the system gives the opened folder, and also by its links read part by part: a link this account may not go through is
        // not opened, and still leads where it leads.
        string[] kept = [JournalPaths.Final(folder), Path.TrimEndingDirectorySeparator(OriginPaths.Real(Path.GetFullPath(folder), links: true))];
        foreach (var c in Known(given))
        {
            if (kept.Any(k => Within(k, c))) return $"{what} would be kept in {folder}, which is inside {c}, a folder the work is done in. They are kept where the work can't change them as part of itself.";
            if (kept.Any(k => Within(c, k))) return $"{c}, a folder the work is done in, is inside {folder}, where {what.ToLowerInvariant()} would be kept.";
        }
        if (JournalPaths.Repository(folder) is { } own && given.Any(c => JournalPaths.Repository(c) is { } theirs && Within(own.CommonDir, theirs.CommonDir) && Within(theirs.CommonDir, own.CommonDir)))
            return $"{what} would be kept in {folder}, which is inside {own.WorkTree}, a checkout of the repository the work is done in.";
        return null;
    }
}
