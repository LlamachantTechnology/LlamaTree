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
/// nothing else is ever started. Everything else checked here (the names refused, and what a known runtime may be
/// given, <see cref="AppRuntimes"/>) is a guard on what a person approves by mistake, not containment: it catches
/// naming a shell, a launcher, or a runtime with code, a fetched program or a place outside the copy in its
/// arguments, and a program that is on no list passes with whatever it is given (make, docker, curl, tar, a
/// tool that downloads what it then runs). The rules are a guard for the runtimes that are known, and no more:
/// whether a profile may run a program nothing here knows is for the person who approves the profile to judge,
/// and so that they see it, whoever is shown a scenario to approve is shown a line for each such program of its
/// profile (<see cref="AppPinned.Unruled"/>, <see cref="AppPreview.Notes"/>). Nobody should read these checks
/// as what keeps a profile from running something.</para>
/// <para>And a profile that is approved runs the candidate's code: that is what it is for. "dotnet {copy}/x.dll",
/// "dotnet build {copy}/x.slnx", "java -jar", "node {copy}/server.js", "npm run dev", "bun run dev" and "deno task
/// dev" each hand the copy's own files to a runtime or a build tool, which runs them with everything this account
/// may do. What that code can reach, read or change is not limited by anything here: containment is the
/// session's (<see cref="AppSessions"/>), which starts it, and where the session has none there is none. A
/// trusted profile is code the owner chose to trust: these checks stop mistakes and stop the work under test from
/// choosing which program is started, and they do not stop an owner who means harm.</para>
/// <para>What a known runtime is given (<see cref="AppRuntimes"/>, which says the programs and the rules): for
/// node, python, ruby, perl, php, java, dotnet, git, deno, bun, go and the package managers, the options that may
/// stand before the file or the command are a list, each with the value it takes; one that is not on the list is
/// refused, so a spelling nobody thought of is refused too. The file a runtime is given, and a file or folder
/// given to an allowed option, is inside the copy; a module to load is a bare package name or a file of the copy;
/// an MSBuild property is read in every spelling. What stands after the file is the file's own and is not looked
/// at ("node {copy}/server.js -p {port}" is a server told its port).</para>
/// <para>For any program: an argument with a ".." part ("-I../x", "-o..\x", ".."), and one with the shape of an
/// issued credential (<see cref="AppSecrets.Known"/>), are refused. What is filled in is a whole "{name}" that is
/// one of the host's (<see cref="AppPlaceholder"/>), and nothing else. A whole "{word}" that is none of the
/// host's is refused, since it has the shape of something to be filled in and would reach the program as it is
/// written; and that is the only shape that is a substitution here: no shell reads an argument, so "%NAME%",
/// "$(…)", "${…}", "{{name}}" and braces around anything else ("{"a":1}", "{0}") are the texts they are.</para>
/// </remarks>
/// <param name="Digest">For an executable said by its full path: "sha256:" and the digest of the file. Null for one inside the copy as a profile writes it; filled in when it is resolved.</param>
internal sealed record AppCommand(string Executable, IReadOnlyList<string> Arguments, string? Digest = null)
{
    /// <summary>The longest executable or argument, and the most arguments.</summary>
    public const int MaxText = 1000, MaxArguments = 100;

    private const string CopyPrefix = "{" + AppPlaceholder.Copy + "}/";

    private static readonly string[] Shells =
    [
        "npx", "bunx", "pnpx", "uvx", "pipx",                                                                                                   // what fetches a program and starts it
        "sh", "bash", "zsh", "dash", "ash", "ksh", "mksh", "fish", "csh", "tcsh", "cmd", "command", "powershell", "powershell_ise", "pwsh",   // shells
        "wscript", "cscript", "mshta", "osascript",                                                                                             // script hosts
        "env", "busybox", "toybox", "wsl", "rundll32", "regsvr32", "msiexec", "forfiles", "xargs", "sudo", "doas", "nohup", "start", "open", "xdg-open",   // what starts something else
        "pwsh-preview", "git-bash", "wt", "conhost", "runas", "schtasks", "wmic", "explorer", "ssh", "time", "nice", "ionice", "timeout", "setsid", "stdbuf", "script", "chroot", "watch", "flock", "taskset", "unshare", "nsenter", "strace", "ltrace", "gdb",
    ];
    private static readonly string[] Devices = ["con", "prn", "aux", "nul", "conin$", "conout$", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"];

    /// <summary>Whether <paramref name="name"/> (a file's name, with or without an extension) is one Windows keeps for a device, whatever follows its first point: "nul", "NUL.txt", "con.exe", "com1.log".</summary>
    internal static bool Device(string name) => Devices.Contains(name.Split('.')[0].TrimEnd(' ', ':').ToLowerInvariant());

    private static readonly string[] Scripts =
        [".cmd", ".bat", ".ps1", ".psm1", ".sh", ".bash", ".zsh", ".vbs", ".vbe", ".js", ".jse", ".mjs", ".cjs", ".wsf", ".wsh", ".hta", ".py", ".pyw", ".rb", ".pl", ".php", ".lua", ".msi", ".lnk", ".scr", ".pif", ".cpl"];
    /// <summary>What the host fills in: a whole "{name}" that is one of <see cref="AppPlaceholder.All"/>, and nothing else.</summary>
    private static readonly Regex Placeholder = new(@"\{(" + string.Join("|", AppPlaceholder.All) + @")\}", RegexOptions.CultureInvariant);
    /// <summary>What has the shape of something to be filled in: one word in one pair of braces.</summary>
    private static readonly Regex Braced = new(@"\{([A-Za-z][A-Za-z0-9_]*)\}", RegexOptions.CultureInvariant);

    /// <summary>
    /// The first "{word}" in <paramref name="text"/> that is none of the host's names and so would reach the
    /// program as it is written; null when there is none. Only that shape is a substitution here: braces around
    /// anything else ("{"a":1}", "{0}"), doubled braces ("{{name}}"), "${name}", "$(…)" and "%NAME%" are text, which
    /// no shell reads.
    /// </summary>
    private static string? Unfilled(string text)
    {
        foreach (Match m in Braced.Matches(text))
        {
            if (AppPlaceholder.All.Contains(m.Groups[1].Value)) continue;
            var (before, after) = (m.Index > 0 ? text[m.Index - 1] : ' ', m.Index + m.Length < text.Length ? text[m.Index + m.Length] : ' ');
            if (before is not ('{' or '$') && after != '}') return m.Value;
        }
        return null;
    }
    /// <summary>A ".." that is a part of a path: before a separator, or the whole of what stands after one. "Please wait.." and "1..5" are none.</summary>
    /// <remarks>Read as a program reads its arguments: with double quotes taken away (".." in quotes, and a quote between the points and the separator, come to the same part), with blanks around it (which Windows and a build drop), and where a list goes on after it (";", ",").</remarks>
    private static readonly Regex Upwards = new(@"(^|[^.])\.\.\s*[/\\]|(^|[/\\=:;,\s])\.\.\s*($|[;,])", RegexOptions.CultureInvariant);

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
    public AppRefusal? Problem(string what) => Problem(what, alone: false);

    /// <summary>As <see cref="Problem(string)"/>; with <paramref name="alone"/>, of the executable by itself: what a runtime or a tool known by name may be given is not asked, since nothing is given yet (a name being resolved, before a profile's arguments are written).</summary>
    internal AppRefusal? Problem(string what, bool alone)
    {
        AppRefusal Target(string why) => new(AppRefused.LaunchTarget, $"{what} names its executable as \"{Shown(Executable)}\", {why} It is one file: its full path on this machine with the digest of its contents, or {{copy}}/ and a path that stays inside the copy.");
        if (Executable.Length is 0 or > MaxText || string.IsNullOrWhiteSpace(Executable)) return new AppRefusal(AppRefused.LaunchTarget, $"{what} names no executable, or one longer than {MaxText} characters.");
        if (Arguments.Count > MaxArguments || Arguments.Any(a => a.Length > MaxText)) return new AppRefusal(AppRefused.LaunchTarget, $"{what} has more than {MaxArguments} arguments, or one longer than {MaxText} characters.");
        if (Arguments.Prepend(Executable).Any(t => t.Any(c => c < ' ' || c == 0x7f) || AppText.Hidden(t, exact: true) != null))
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
        // The scripts people name most, each with what a profile names in its place.
        if (AppRuntimes.Scripted(file) is { } scripted) return new AppRefusal(AppRefused.Shell, $"{what} names {Shown(file)}, {scripted}");
        if (Shells.Contains(program) || Shells.Contains(AppRuntimes.Unversioned(program)) || Scripts.Any(s => file.EndsWith(s, StringComparison.Ordinal) || program.EndsWith(s, StringComparison.Ordinal)))
            return new AppRefusal(AppRefused.Shell, $"{what} would start a shell, a script for one, or something whose work is to start another program ({Shown(file)}), which runs whatever it is given. A profile names the program itself.");
        if (Arguments.Select(Unfilled).FirstOrDefault(u => u != null) is { } unfilled)
            return new AppRefusal(AppRefused.UndeclaredSubstitution, $"{what} has {Shown(unfilled)} in an argument, which has the shape of something to be filled in and is none of what the host fills in ({string.Join(", ", AppPlaceholder.All.Select(p => "{" + p + "}"))}). It would reach the program as it is written.");
        if (Arguments.FirstOrDefault(a => Upwards.IsMatch(a.Replace("\"", ""))) is { } upwards)
            return new AppRefusal(AppRefused.LaunchTarget, $"{what} has an argument with a \"..\" part in it (\"{Shown(upwards)}\"), which would lead out of the folder it names.");
        // What a runtime or a tool known by name is given before the file or the command it runs: a list for each, and anything not on it refused.
        if (!alone && AppRuntimes.Problem(what, program, Arguments, name => Program(name + ".exe") is var named && (Shells.Contains(named) || Shells.Contains(AppRuntimes.Unversioned(named))), Executable) is { } given) return given;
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
        // Only the host's own names are filled in, each a whole {name}: anything else in braces is the text it is, "{{name}}" and "${name}" among it.
        string Fill(string text) => Placeholder.Replace(text, m =>
            m.Index > 0 && text[m.Index - 1] is '{' or '$' || m.Index + m.Length < text.Length && text[m.Index + m.Length] == '}' ? m.Value
            : values.TryGetValue(m.Groups[1].Value, out var value) && value.Length > 0 && !value.Any(c => c < ' ' || c == 0x7f) ? value : (missing ??= m.Value));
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
                // Of the file alone: what a runtime may be given is asked of the profile's command once its arguments are written, not of a name with none.
                return found.Problem("The program found", alone: true) is { } refused ? AppOutcome<AppFileRef>.No(refused) : new AppOutcome<AppFileRef>(new AppFileRef(final, digest));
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
        "Any file an argument names. An argument is covered as the text it is, and what the file holds is not. What a known runtime is given before the file it runs is held to a list (node, python, ruby, perl, php, java, dotnet, git, deno, bun, go, Maven, Gradle and the package managers), and the file is one of the copy: that is a guard on what is approved by mistake, not containment. For any other program, and for whatever stands after the file, a path is only a text.",
        "What the candidate's own code does. A profile runs it (the application itself, its build, a script of its package.json, a task): nothing here limits what it reaches, reads or changes. Containment is the session's, and where the session has none there is none.",
        "The working folder they are started in: the session's.",
        "What the named program loads. Only the one executable is hashed: a runtime's own libraries, a framework, and the files of the copy it is given are not. A package manager named as node and the manager's own script beside it (npm-cli.js, corepack's pnpm.js and yarn.js) is hashed as node alone: the script is known by where it stands, not by what it holds.",
        "A program started from inside the copy ({copy}/…): it is built each time, hashed at each go and reported with that go, and is no part of the identity.",
        "The driver that actually runs. Its build is declared in the trusted profiles and is not measured from the driver.",
        "The judge: which version of LlamaTree compares what was seen with what was expected.",
        "What the host gives each go (the port, the store's folder, the go's id) and the machine itself (its system, the runtimes and the browser installed on it).",
    ];

    /// <summary>How a line that names a program there are no rules for begins.</summary>
    public const string NoRules = "runs a program LlamaTree has no rules for: ";

    /// <summary>
    /// A line for each program the profile builds or starts with that is none of the runtimes the command rules
    /// know (<see cref="AppRuntimes.Known"/>): "runs a program LlamaTree has no rules for: NAME", the name without
    /// its folder, made safe to show. Such a program is given whatever the profile says, and whether that is
    /// right is for whoever approves to judge: this is shown to them. Empty where every program is a known one.
    /// </summary>
    public IReadOnlyList<string> Unruled =>
    [
        .. new[] { Profile.Build, Profile.Launch }.Where(c => c != null).Select(c => System.IO.Path.GetFileNameWithoutExtension(c!.Executable.Replace('\\', '/').Split('/')[^1]))
            .Where(name => name.Length > 0 && !AppRuntimes.Known(name.ToLowerInvariant())).Distinct(StringComparer.OrdinalIgnoreCase).Select(name => NoRules + AppText.Shown(name, 80)),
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
/// <summary>
/// What a profile may give the runtimes and tools that are known by name, before the file or the command they
/// are given: for each, the options that are allowed, each with whether it takes a value and of what sort. An
/// option that is not on a program's list is refused, so a spelling nobody thought of fails closed.
/// </summary>
/// <remarks>
/// <para>What this is: a guard on what a person approves by mistake. It is not containment. A profile that passes
/// here still runs the candidate's code, which is what it is for ("node {copy}/server.js", "dotnet run", "npm run
/// dev", "bun run dev", "deno task dev" each run whatever the copy says), with everything this account may do;
/// what that code can reach is the session's to limit (<see cref="AppSessions"/>), and where the session limits
/// nothing, nothing does. What the lists keep out is the profile carrying code or a place of its own beside the
/// copy: a script in an argument ("-e", "-c"), something loaded from outside the copy ("--require C:/x.js",
/// "-javaagent:", "--additional-deps"), something fetched ("pnpm dlx", "go run x@latest", "deno run https://…"),
/// a command run through a build ("-p:PreBuildEvent=…"), a debugger opened to other machines.</para>
/// <para>The programs known: node; python and its launcher py; ruby; perl; php; java; dotnet and msbuild; git;
/// deno; bun; go; the package managers npm, pnpm, yarn (and corepack, which starts them), pip, uv, poetry,
/// pipenv, conda and cargo; Maven and Gradle; pytest and the servers a Python project is started with (uvicorn,
/// gunicorn, flask and their like); and, with a few options or none, julia, Rscript and the other interpreters
/// known by name (lua, tclsh, awk, groovy, jshell, csi, fsi, irb, ipython, ts-node, tsx, electron, nodemon and
/// their like), which are given a file of the copy and nothing before it. A runtime is known by its exact name
/// or by its name with a version after it ("node22", "node-v22", "python3.12", "python3.13t", "java17"), and
/// then has that runtime's list. A name that only begins as a runtime's ("nodew", "python3x", "javac") is held
/// to a file of the copy with no option before it: nothing here knows what its options do, so it is never given
/// them all. A program that is none of these is not looked at here at all: its arguments are its own.</para>
/// <para>Package managers. Every option of the manager's own, wherever it stands up to "--", is on a list: a
/// folder ("--prefix", "--dir", "--cwd", "-C") is inside the copy, a workspace is said by its name, and what a
/// script is run with ("--script-shell") is not among them. What a manager does for a profile is install what
/// the copy's own files say, start, test, or run a script of the copy by its name; pnpm and yarn also take the
/// script's bare name, which is any word that is none of their own commands (those fetch a program and start
/// it, or change what is installed), and with such a word they also start a program the copy's packages put in
/// node_modules/.bin. After "--" everything is the script's own. On Windows, and wherever a manager is a
/// script, it is named as an installation of node has it: node by its full path (with its digest), and as the
/// first argument the manager's own script beside that node (…/node_modules/npm/bin/npm-cli.js; for pnpm and
/// yarn the ones corepack keeps, …/node_modules/corepack/dist/pnpm.js and yarn.js; where node is in a "bin"
/// folder, under the "lib" folder beside it), or the yarn a project keeps under .yarn/releases. What follows
/// that script is held to the manager's rules. So npm, pnpm and yarn are supported on Windows in that form;
/// pnpm and bun also as the single programs they are published as; "npm.cmd" and its like are refused as the
/// scripts they are, in words that say this. That script beside node is not hashed: only node is.</para>
/// <para>Maven and Gradle are scripts everywhere, and so are a project's wrappers (mvnw, gradlew): each is
/// refused in words that give the line the wrapper runs, which is what a profile names: java, "-cp", the
/// wrapper's jar inside the copy, and its class (org.apache.maven.wrapper.MavenWrapperMain,
/// org.gradle.wrapper.GradleWrapperMain). What follows the class is held to what Maven or Gradle may be given:
/// their options by a list, a phase or a plugin's goal by its short name (none that starts a program or
/// fetches by name), a task by its name, and no script run before the build's own ("--init-script"). The
/// wrapper fetches the Maven or Gradle its own file in the copy names.</para>
/// <para>A program that starts another ("uv run", "poetry run", "pipenv run", "conda run", "corepack pnpm",
/// "python -m pip") gives it the rules it would have by itself; what it starts by a bare name is one of the
/// programs known here, since such a name is found wherever programs are looked for, with no digest. A module
/// python runs ("-m") is one of the copy or of what the project is started with, and is given no place outside
/// the copy; pip, uv, pytest, unittest, venv and http.server have rules of their own; and a module that comes
/// with Python or is a tool of its own and runs code from its arguments, stops at a prompt, fetches or writes
/// where it is told (asyncio, code, pdb, pydoc, tarfile, zipfile, runpy, timeit, IPython, pipx and their like,
/// compared without regard to case, with every module under them) is refused. For java, a class or a module
/// that comes with Java itself (jdk.jshell, jdk.httpserver, com.sun.tools…) is.</para>
/// <para>A value is read as whatever takes it reads it. A list (";" or "," between its pieces, or blanks, or
/// "name=value") names no place outside the copy in any piece; "X:" is a place on another drive with a slash
/// after it or without; "file:" and "optional:" before a place change nothing; and an address something is
/// fetched from is this computer's own. A class path is split on ";", or on ":" where every piece says the
/// copy. An environment variable ("dotnet run -e NAME=value") and a system property ("java -Dname=value") by
/// which a runtime or a tool is told what code to load, which program to start, where to look for either, or
/// to open itself to other machines is not set at all: DOTNET_STARTUP_HOOKS, DOTNET_ADDITIONAL_DEPS, the
/// profiler's and COMPlus_ variables, ASPNETCORE_HOSTINGSTARTUPASSEMBLIES, NODE_OPTIONS, NODE_PATH,
/// PYTHONSTARTUP, PYTHONPATH, PYTHONHOME, JAVA_TOOL_OPTIONS, _JAVA_OPTIONS, JDK_JAVA_OPTIONS, CLASSPATH,
/// MAVEN_OPTS, GRADLE_OPTS, RUBYOPT, PERL5OPT, LD_PRELOAD and the DYLD_ ones, PATH, PATHEXT, COMSPEC, the GIT_,
/// MSBUILD, NUGET_ and npm_config_ ones, the proxies and the certificate files; java.system.class.loader,
/// java.security.manager and .policy, java.rmi.server.*, java.ext.dirs, java.class.path, jdk.module.*,
/// java.compiler, jdk.attach.*, com.sun.management.* (remote management), loader.main and loader.home,
/// spring-boot.run.jvmArguments, exec.* and the proxy hosts. "-javaagent", "-agentlib" and "-agentpath" are
/// refused wherever the agent is, "dotnet dev-certs" because it changes the computer, and a package named to
/// pip because it is fetched; each says why.</para>
/// <para>How a line is read. Options are read from the left until the first argument that is none: that is the
/// file to run (or, for a tool with commands, the command, which has to be one of those listed for it). What
/// stands after the file is the file's own and is not looked at ("node {copy}/server.js -e x" is a server given
/// "-e"). A file or a folder given to the program or to an allowed option is inside the copy: written
/// "{copy}/…", or as a path from the working folder (which the session makes the copy) with no drive, no "/" at
/// its start, no ".." part and no address; anything else is refused. A module to load ("node -r dotenv/config",
/// "--import tsx") is a bare package name, which the runtime looks for from the copy upwards, or such a path. An
/// address to listen on for a debugger or a built-in server is this computer's own. For dotnet and msbuild every
/// argument up to "--" is read: an MSBuild property in each of its spellings ("-p:N=V", "-p N=V", "--property",
/// "--property:", "/p:", "-restoreProperty:", the name in quotes or not) is refused when its name is one a build
/// runs a command or loads a file by, when its value is a place outside the copy, and when it is percent-encoded;
/// a target is one of the usual ones.</para>
/// <para>What it still does not see: what a bare module name resolves to (a package of that name above the copy,
/// or installed for the whole machine, is found too); what an allowed option's free text means to the program;
/// what the arguments of a module or a server of the project's own mean to it, beyond naming no place outside
/// the copy; a value that begins with "/" and is no place ("-Dserver.servlet.context-path=/api" is refused as
/// one); anything about a program that is not on the list; and everything the candidate's own code does once
/// it runs.</para>
/// </remarks>
internal static class AppRuntimes
{
    /// <summary>One allowed option. <c>Mode</c>: ' ' takes nothing; '=' takes a value, joined by "=" (or ":" where the table says) or as the next argument; '>' takes a value as the next argument only; '?' may have a value joined by "="; '+' takes a value written straight after it or as the next argument; '*' is the beginning of an argument whose rest is its value. <c>Kind</c>: what the value has to be.</summary>
    private sealed record Option(char Mode, char Kind);

    private sealed class Table(string options, bool ignoreCase = false, bool colon = false, bool clusters = false, Func<string, string>? spelled = null)
    {
        public readonly Dictionary<string, Option> Named = Parse(options, ignoreCase, joined: false);
        public readonly List<KeyValuePair<string, Option>> Begun = [.. Parse(options, ignoreCase, joined: true).OrderByDescending(p => p.Key.Length)];
        public readonly bool IgnoreCase = ignoreCase, Colon = colon, Clusters = clusters;
        public readonly Func<string, string>? Spelled = spelled;

        private static Dictionary<string, Option> Parse(string options, bool ignoreCase, bool joined)
        {
            var all = new Dictionary<string, Option>(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var token in options.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var at = token.IndexOfAny(['=', '?', '+', '*', '>'], 1);
                var option = at < 0 ? new Option(' ', ' ') : new Option(token[at], token[^1]);
                if (joined == option.Mode is '+' or '*' || !joined && option.Mode == '+') all[at < 0 ? token : token[..at]] = option;
            }
            return all;
        }
    }

    // ---------------------------------------------------------------- what a value has to be

    private static readonly Regex Word = new(@"^[A-Za-z0-9_.+\-]+$", RegexOptions.CultureInvariant);
    private static readonly Regex Size = new(@"^(\{port\}|[0-9]+[A-Za-z%]{0,2})$", RegexOptions.CultureInvariant);
    private static readonly Regex Package = new(@"^(@[a-z0-9][a-z0-9._\-]*/)?[a-z0-9][A-Za-z0-9._\-]*(/[A-Za-z0-9._\-]+)*$", RegexOptions.CultureInvariant);
    private static readonly Regex ListensHere = new(@"^((localhost|127\.0\.0\.1|\[::1\])(:([0-9]+|\{port\}))?|[0-9]+|\{port\})$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    /// <summary>A place said by a drive (with a slash after it or not: "D:out" is a place on D), from the root, from a home folder or as a file's address, at the start of a text or of a piece of one: after ";", ",", a blank, "=", a quote, "|" or "(", with "optional:" or "file:" before it or not.</summary>
    /// <remarks>And after a colon, as "name:PLACE" says one ("html:C:/out", "xml:/tmp/x", "jar:file:C:/x.jar!/", "unix:/tmp/x.sock"): a drive with a slash, one slash from the root (two are an address's), or a home folder.</remarks>
    private static readonly Regex OutsidePath = new(@"(?:^|[;,\s=""'|(])(?:optional:)?(?:file:(?://)?)?(?:[A-Za-z]:|[\\/]|~)|:(?:file:(?://)?)?(?:[A-Za-z]:[\\/]|[\\/](?![\\/])|~[\\/])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    /// <summary>An address something is fetched or loaded from, on any machine but this one.</summary>
    private static readonly Regex Fetched = new(@"(?:^|[;,\s=""'|(:])(?:https?|ftp|ldaps?|rmi|iiop|jar|jrt|jndi|dns|nfs|smb|ws|wss)://(?!(?:localhost|127\.0\.0\.1|\[::1\])(?:[:/]|$))", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Whether <paramref name="value"/> (a free text given to an option: a system property's value, an environment
    /// variable's, a build property's) names a place outside the copy anywhere in it, read as whatever takes it
    /// would read it: as one path, as a list with ";" or "," between, as words with blanks between, or as
    /// "name=value". The one file every Java program is told to read its random numbers from is none.
    /// </summary>
    private static bool Elsewhere(string value)
    {
        value = value.Replace("file:/dev/./urandom", "", StringComparison.Ordinal).Replace("file:/dev/urandom", "", StringComparison.Ordinal);
        // "classpath:/x" is a file inside the program's own jar, said from the jar's root: no place on a disk.
        value = value.Replace("classpath:/", "classpath:", StringComparison.Ordinal).Replace("classpath*:/", "classpath*:", StringComparison.Ordinal);
        if (OutsidePath.IsMatch(value) || Fetched.IsMatch(value)) return true;
        // And as it reads once what is percent-encoded in it is read ("file:%43:/x" is a file on C).
        if (!Encoded.IsMatch(value)) return false;
        var read = Uri.UnescapeDataString(value);
        return read != value && (OutsidePath.IsMatch(read) || Fetched.IsMatch(read));
    }

    /// <summary>The path an application is served under: a part of its address, said from "/", and no place on a disk.</summary>
    private static bool Served(string value) => UrlPath.IsMatch(value) && !value.Contains("//", StringComparison.Ordinal) && !value.Split('/').Contains("..");
    private static readonly Regex UrlPath = new(@"^/[A-Za-z0-9_\-./]*$", RegexOptions.CultureInvariant);
    /// <summary>System properties that say the path an application is served under.</summary>
    private static readonly Regex JavaServed = new(@"^(server\.servlet\.context-path|spring\.mvc\.servlet\.path|spring\.webflux\.base-path|spring\.data\.rest\.base-path|management\.endpoints\.web\.base-path|management\.server\.base-path|server\.error\.path|springdoc\.(api-docs|swagger-ui)\.path)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Environment variables by which a runtime or a tool is told what code to load, which program to start, where to look for either, or through what to reach the network: none is set from a profile's command.</summary>
    private static readonly Regex EnvLoads = new(
        // .NET: what is loaded at the start, where the runtime, its parts and the build's are looked for, a garbage collector or a compiler of someone's own (DOTNET_GCName, DOTNET_AltJit). The collector's settings (DOTNET_gcServer, DOTNET_GCHeapHardLimit) load nothing and are set.
        @"^(DOTNET_STARTUP_HOOKS|DOTNET_ADDITIONAL_DEPS|DOTNET_SHARED_STORE|DOTNET_ROOT\w*|DOTNET_HOST_PATH|DOTNET_MULTILEVEL_LOOKUP|DOTNET_ROLL_FORWARD\w*|(DOTNET|COMPlus)_GC(Name|Path)|(DOTNET|COMPlus)_Diagnostic\w*|(DOTNET|COMPlus)_Startup\w*|(DOTNET|COMPlus)_AltJit\w*|(DOTNET|COMPlus)_Jit(Name|Path)|COMPlus_\w*(Path|Dir|File|Name|Profil\w*|Hook\w*)|DOTNET_MSBUILD_SDK_RESOLVER_\w*|DOTNET_CLI_HOME|DOTNET_TOOLS_PATH|DOTNET_BUNDLE_EXTRACT_BASE_DIR"
        + @"|CORECLR_\w*|COR_\w*|COREHOST_\w*|ASPNETCORE_HOSTINGSTARTUP\w*|MSBUILD\w*|MSBuild\w*|NUGET_\w*|DEVPATH|MONO_\w*"
        + @"|NODE_OPTIONS|NODE_PATH|NODE_REPL_EXTERNAL_MODULE|NODE_EXTRA_CA_CERTS|NODE_TLS_REJECT_UNAUTHORIZED|NODE_REDIRECT_WARNINGS|NODE_COMPILE_CACHE|NPM_CONFIG_\w*|npm_execpath|npm_node_execpath|YARN_\w*|PNPM_\w*|BUN_\w*|DENO_\w*|COREPACK_\w*|TS_NODE_\w*|ELECTRON_RUN_AS_NODE"
        + @"|\w*_BINARY_PATH|\w*_EXECUTABLE_PATH|CHROME_(BIN|PATH)|PLAYWRIGHT_BROWSERS_PATH|PRISMA_\w*ENGINE\w*"
        + @"|PYTHONSTARTUP|PYTHONPATH|PYTHONHOME|PYTHONINSPECT|PYTHONBREAKPOINT|PYTHONWARNINGS|PYTHONUSERBASE|PYTHONEXECUTABLE|PYTHONPYCACHEPREFIX|PYTHONPLATLIBDIR|PYTHON_PRESITE|PYTEST_ADDOPTS|PYTEST_PLUGINS|GUNICORN_CMD_ARGS|PIP_\w*|UV_(?!THREADPOOL_SIZE$)\w*|VIRTUAL_ENV|CONDA_\w*|PIPENV_\w*|POETRY_\w*|PDM_\w*"
        // Java: every name a launcher reads options from (JAVA_OPTIONS is the one servers and containers read), and which Java a build tool starts (JAVA_HOME: the wrappers start $JAVA_HOME/bin/java, so it says which program runs).
        + @"|JAVA_TOOL_OPTIONS|_JAVA_OPTIONS|JDK_JAVA_OPTIONS|JDK_JAVAC_OPTIONS|JAVA_OPTS|JAVA_OPTIONS|JAVA_HOME|JRE_HOME|JAVACMD|CLASSPATH|LOADER_PATH|CATALINA_OPTS|SBT_OPTS|ANT_OPTS|MAVEN_OPTS|MAVEN_ARGS|MAVEN_CONFIG|MAVEN_HOME|M2_HOME|GRADLE_OPTS|GRADLE_HOME|GRADLE_USER_HOME"
        + @"|RUBYOPT|RUBYLIB|GEM_PATH|GEM_HOME|BUNDLE_\w*|PERL5OPT|PERL5LIB|PERL5DB|PERL5SHELL|PERLLIB|PHPRC|PHP_INI_SCAN_DIR|COMPOSER_\w*"
        + @"|GOFLAGS|GOPROXY|GONOPROXY|GOPRIVATE|GOSUMDB|GONOSUMDB|GONOSUMCHECK|GOINSECURE|GOTOOLCHAIN|GOPATH|GOROOT|GOBIN|GOENV|GOMODCACHE|CC|CXX|AR|LD|CGO_\w*|RUSTC\w*|RUSTFLAGS|RUSTDOC\w*|CARGO_HOME|CARGO_BUILD_\w*|CARGO_TARGET_\w*|CARGO_REGISTR\w*|CARGO_ENCODED_RUSTFLAGS"
        + @"|LUA_(INIT|PATH|CPATH)\w*|R_(PROFILE|LIBS|ENVIRON)\w*|R_HOME|JULIA_(LOAD_PATH|DEPOT_PATH|PROJECT)|ERL_\w*FLAGS|ERL_LIBS|ELIXIR_ERL_OPTIONS|TCLLIBPATH|OPENSSL_(CONF|MODULES|ENGINES)|GCONV_PATH|LOCPATH|HOSTALIASES"
        // git's own names, and not every name that begins as they do: GIT_SHA, GIT_COMMIT, GIT_BRANCH and their like are what a build is told of itself.
        + @"|LD_\w*|DYLD_\w*|PATH|PATHEXT|COMSPEC|SHELL|BASH_ENV|BASH_FUNC_\w*|ZDOTDIR|PROMPT_COMMAND|IFS|PSModulePath|__COMPAT_LAYER|GIT_(?!(?:SHA|COMMIT|COMMIT_SHA|COMMIT_HASH|COMMIT_ID|BRANCH|REF|TAG|REV|REVISION|HASH|DESCRIBE|VERSION)$)\w*|PAGER|MANPAGER|LESSOPEN|LESSCLOSE|EDITOR|VISUAL|SSH_\w*"
        // A proxy by the names programs read one from, and not every name that ends as they do (TRUST_PROXY, API_PROXY); NO_PROXY only says what goes straight.
        + @"|(HTTPS?|ALL|FTP|SOCKS[0-9]?|RSYNC|GLOBAL_AGENT_\w*)_PROXY|SSL_CERT_\w*|SSLKEYLOGFILE|CURL_CA_BUNDLE|REQUESTS_CA_BUNDLE|AWS_CA_BUNDLE|DOCKER_HOST|KUBECONFIG"
        // Where a tool reads its settings and its plug-ins from (HOME: ~/.npmrc, ~/.gitconfig, ~/.m2/settings.xml). Where temporary files go (TEMP, TMP, TMPDIR) says nothing of what is loaded, and is held, like any value, to a place inside the copy.
        + @"|HOME|USERPROFILE|APPDATA|LOCALAPPDATA|PROGRAMDATA|SYSTEMROOT|WINDIR|XDG_\w*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    /// <summary>What BROWSER may say: that none is opened. Anything else is a program some development servers start.</summary>
    private static readonly Regex NoBrowser = new(@"^(none|false|0|off)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex EnvName = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);
    /// <summary>System properties by which the Java machine, a launcher or a build tool is told what code to load or start, opened to other machines, or sent through a proxy: none is set from a profile's command.</summary>
    private static readonly Regex JavaLoads = new(
        @"^(java\.system\.class\.loader|java\.security\.(manager|policy|auth\.login\.config|properties)|java\.rmi\.server\.\w+|java\.ext\.dirs|java\.endorsed\.dirs|java\.class\.path|jdk\.module\.\w+|jdk\.net\.hosts\.file|java\.nio\.file\.spi\.\w+|java\.net\.useSystemProxies|java\.compiler|java\.util\.logging\.(manager|config\.class)|java\.protocol\.handler\.pkgs|java\.naming\.\w+(\.\w+)*"
        + @"|jdk\.attach\.\w+|jdk\.internal\.\S*|sun\.boot\.\S*|sun\.misc\.\S*|com\.sun\.management(\.\S*)?|com\.sun\.jndi\.\S*|loader\.(main|home|config\.\w+|system)|spring-boot\.run\.(jvmArguments|agents|agent|fork)|spring\.cloud\.bootstrap\.location"
        + @"|exec\.\S*|argLine|(\w+\.)*jvmArguments|jvmArgs|jvm|maven\.compiler\.(fork|executable|compilerArgument\w*|compilerArgs)|maven\.ext\.class\.path|maven\.home|org\.gradle\.(jvmargs|java\.home|projectcachedir)|(https?|ftp|socks)\.?(proxyHost|proxyPort)|socksProxyHost|socksProxyPort|log4j2?\.configurationFactory|log4j\.configuratorClass)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex Loopback = new(@"^https?://(localhost|127\.0\.0\.1|\[::1\])(:([0-9]+|\{port\}))?/?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex PythonWarning = new(@"^(ignore|default|all|always|module|once|error)(:[^:]*(:[A-Za-z]*(:[^:]*(:[0-9]*)?)?)?)?$", RegexOptions.CultureInvariant);
    private static readonly Regex JavaLog = new(@"^[A-Za-z0-9*+,=]*(:(stdout|stderr|file=(?<file>[^:]+))?(:[A-Za-z,]*(:[A-Za-z0-9,=]*)?)?)?$", RegexOptions.CultureInvariant);
    private static readonly Regex JavaPlace = new(@"^(HeapDumpPath|ErrorFile|LogFile|SharedArchiveFile|ArchiveClassesAtExit|CRaCCheckpointTo)=(?<file>.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex JavaWord = new(@"^NativeMemoryTracking=(off|summary|detail)$", RegexOptions.CultureInvariant);
    /// <summary>A recording the machine makes of itself: for how long, under what name, and into a file of the copy.</summary>
    private static bool Recording(string value)
    {
        if (!value.StartsWith("StartFlightRecording", StringComparison.Ordinal)) return false;
        var rest = value["StartFlightRecording".Length..];
        if (rest.Length == 0) return true;
        return rest[0] is '=' or ':' && rest[1..].Split(',').All(p => p.Split('=', 2) is [var name, var said]
            && (name is "duration" or "delay" or "maxage" or "maxsize" or "name" or "disk" or "dumponexit" or "path-to-gc-roots" && Word.IsMatch(said) || name == "settings" && (Word.IsMatch(said) || Inside(said)) || name == "filename" && Inside(said)));
    }
    private static readonly Regex PluginOff = new(@"^no:[A-Za-z0-9_.\-]+$", RegexOptions.CultureInvariant);
    private static readonly Regex Binaries = new(@"^(:all:|:none:|[A-Za-z0-9_.\-]+(,[A-Za-z0-9_.\-]+)*)$", RegexOptions.CultureInvariant);
    private static readonly Regex CompilerFlags = new(@"^([A-Za-z0-9_./]+=)?(\s*-[A-Za-z0-9]+(=[0-9]+)?)*\s*$", RegexOptions.CultureInvariant);
    private static readonly string[] Reporters = ["spec", "tap", "dot", "junit", "lcov"];
    private static readonly Regex WorkspaceFilter = new(@"^[!^]?\.{0,3}[@A-Za-z0-9_*][@A-Za-z0-9_.*/\-]*\.{0,3}$", RegexOptions.CultureInvariant);
    private static readonly Regex Address = new(@"^[A-Za-z][A-Za-z0-9+.\-]+:", RegexOptions.CultureInvariant);
    private static readonly Regex PythonModule = new(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.CultureInvariant);
    /// <summary>Modules and classes that come with Java itself: a prompt that takes code, a server of files, a compiler and their like.</summary>
    private static readonly Regex JavaOwn = new(@"^(jdk|java|javax|sun|com\.sun|oracle)\.", RegexOptions.CultureInvariant);

    /// <summary>Why an environment variable written as <paramref name="value"/> ("NAME=value", or one plain word that names a kind of environment) is not set by a profile's command; null when it may be.</summary>
    private static string? Variable(string value)
    {
        var eq = value.IndexOf('=');
        if (eq < 0) return Word.IsMatch(value) ? null : "is neither NAME=value nor one plain word";
        if (eq == 0 || !EnvName.IsMatch(value[..eq])) return "is not NAME=value";
        if (value[..eq].Equals("BROWSER", StringComparison.OrdinalIgnoreCase)) return NoBrowser.IsMatch(value[(eq + 1)..]) ? null : "sets BROWSER to something other than none, which is a program a development server starts";
        return EnvLoads.IsMatch(value[..eq]) ? $"sets {value[..eq]}, by which a runtime or a tool is told what code to load, which program to start, where to look for them, or how to reach the network" : null;
    }
    private static readonly Regex PythonX = new(@"^(dev|utf8(=[01])?|faulthandler|importtime(=[0-9])?|tracemalloc(=[0-9]+)?|showrefcount|no_debug_ranges|frozen_modules(=(on|off))?|int_max_str_digits=[0-9]+|warn_default_encoding|perf|gil=[01]|cpu_count=([0-9]+|default))$", RegexOptions.CultureInvariant);
    private static readonly Regex JavaXX = new(@"^([+\-][A-Za-z0-9]+|[A-Za-z0-9]+=[0-9]+(\.[0-9]+)?[kKmMgG%]?)$", RegexOptions.CultureInvariant);
    private static readonly Regex JavaModule = new(@"^[A-Za-z0-9_.]+(/[A-Za-z0-9_.$]+)?$", RegexOptions.CultureInvariant);
    private static readonly Regex PhpSetting = new(@"^(xdebug\.mode|memory_limit|max_execution_time|display_errors|display_startup_errors|error_reporting|date\.timezone|upload_max_filesize|post_max_size|opcache\.enable|opcache\.enable_cli|short_open_tag|variables_order|log_errors)(=[A-Za-z0-9_\-/.|&~^ ]*)?$", RegexOptions.CultureInvariant);
    private static readonly Regex TestLogger = new(@"^(trx|console|html|junit|github|githubactions)(;[A-Za-z]+=[^;=]+)*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex GoLinker = new(@"^(\s*(-s|-w|-X\s+[A-Za-z0-9_./\-]+=[A-Za-z0-9_.+\-]*))*\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex ScriptName = new(@"^[A-Za-z0-9_.\-]{2,}(:[A-Za-z0-9_.\-]+)+$", RegexOptions.CultureInvariant);
    private static readonly string[] Schemes = ["npm", "jsr", "node", "file", "data", "http", "https", "blob", "bun", "git", "github", "ssh", "ws", "wss"];
    private static readonly Regex PropertyName = new(@"^[A-Za-z_][A-Za-z0-9_.\-]*$", RegexOptions.CultureInvariant);
    /// <summary>Properties a build runs a command by, finds a tool or a file to import by, or fetches from: none is set from a profile's command.</summary>
    private static readonly Regex PropertyRuns = new(@"^(_\w*|command|\w*event|runcommand|runarguments|runworkingdirectory|startprogram|startarguments|startaction|\w*tool(path|exe)|\w*toolsdirectory|custom(before|after)\w*|\w*directorybuild\w*|directorypackagespropspath|import\w*|msbuild\w*|restore\w*sources?|restoreconfigfile|restorepackagespath|nugetpackageroot|additionallibpaths|referencepath|assemblysearchpaths|\w*dependson|\w*targets|\w*targetspath|\w*props|\w*assembly|\w*tasks\w*|apphost\w*|\w*analyzers?|\w*sdks?path|\w*compiler\w*(path|exe)|\w*hook\w*|nmake\w*|\w*commandline|\w*toolspath|msdeploy\w*|\w*responsefiles?|otherflags|dotnet_\w*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly string[] Targets = ["build", "rebuild", "clean", "restore", "publish", "pack", "test", "vstest", "compile"];
    private static readonly Regex Encoded = new(@"%[0-9A-Fa-f]{2}", RegexOptions.CultureInvariant);
    /// <summary>Properties that only turn the build's own checks of the code on or off, though their names end as those that bring an analyzer in: set to true or false and nothing else.</summary>
    private static readonly Regex PropertySwitch = new(@"^(RunAnalyzers|RunAnalyzersDuringBuild|RunAnalyzersDuringLiveAnalysis|RunCodeAnalysis|EnableNETAnalyzers)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Whether <paramref name="path"/> names a file or a folder inside the copy, as it is written: "{copy}" and a
    /// path under it, or a path from the working folder, with no drive or other colon, no "/" , "\" or "~" at
    /// its start, no ".." part, no part ending in a point or a space (which Windows drops), no other placeholder
    /// and nothing a shell would open out.
    /// </summary>
    public static bool Inside(string path)
    {
        const string copy = "{" + AppPlaceholder.Copy + "}";
        if (path.StartsWith(copy, StringComparison.Ordinal))
        {
            if (path.Length == copy.Length) return true;
            if (path[copy.Length] is not ('/' or '\\')) return false;
            path = path[(copy.Length + 1)..];
            if (path.Length == 0) return true;
        }
        else if (path.Length == 0 || path[0] is '/' or '\\' or '~' or '-' or '@') return false;
        if (path.IndexOfAny([':', '{', '}', '*', '?', '"', '<', '>', '|']) >= 0 || path.Any(c => c > 0x7E && !char.IsLetterOrDigit(c))) return false;
        return path.Split('/', '\\').All(p => p is "" or "." or "..." || p != ".." && p[^1] is not ('.' or ' ') && p[0] != ' ');
    }

    /// <summary>Why <paramref name="value"/> is not what an option of that kind takes, in words; null when it is.</summary>
    private static string? Wrong(char kind, string value)
    {
        const string outside = "names a place outside the copy (inside it is {copy}/…, or a path from the working folder with no drive, no \"..\" and no address)";
        bool Free() => !Elsewhere(value);
        return kind switch
        {
            't' or 'd' => Free() ? null : outside,
            'J' => value.Split('=')[0] is var property && JavaLoads.IsMatch(property) ? $"sets {property}, by which the Java machine or what it starts is told what code to load, is opened to other machines, or is sent through a proxy"
                : JavaServed.IsMatch(property) && value.Length > property.Length && Served(value[(property.Length + 1)..]) ? null
                : Free() ? null : outside,
            'v' => Variable(value) ?? (Free() ? null : outside),
            'A' => "loads code into the Java machine itself, beside the program: an agent sees and changes everything the machine runs, and a debugger's port takes commands from whoever reaches it. A profile starts the program as it is; an agent a project needs is said by its own files (Launcher-Agent-Class in the jar), and a debugger is attached by a person",
            'I' => "is a script Gradle runs before the build's own, from wherever it is: what a build does is said by the copy's files",
            'u' => value.Split(';').All(u => Loopback.IsMatch(u)) ? null : "is an address other than this computer's own (http://localhost, http://127.0.0.1 or http://[::1], with a port or not)",
            'W' => PythonWarning.IsMatch(value) ? null : "is more than what to do with warnings (a category that is not Python's own is a module it would load)",
            'L' => JavaLog.Match(value) is { Success: true } log && (!log.Groups["file"].Success || Inside(log.Groups["file"].Value)) ? null : "is not what to log, with a file inside the copy to log to or none",
            'k' => WorkspaceFilter.IsMatch(value) && !value.Split('/').Contains("..") ? null : "is not a workspace by its name (a folder is said by --prefix, --dir or --cwd, inside the copy)",
            // pnpm's filter: a workspace by its name, or by its folder, which is said from "./" and stays inside the copy.
            'K' => WorkspaceFilter.IsMatch(value) && !value.Split('/').Contains("..") || value.StartsWith("./", StringComparison.Ordinal) && Inside(value) ? null : "is not a workspace by its name or by its folder inside the copy (./apps/web)",
            // A file inside the copy, or a package by its bare name ("tsx", "dotenv/config", "@scope/register"): that is found in node_modules, in the copy
            // or above it, and what lies above the copy is the session's to record and hold. A path in any other form is not one of the copy.
            'c' => (value.StartsWith("./", StringComparison.Ordinal) || value.StartsWith("{copy}/", StringComparison.Ordinal)) && Inside(value) || Package.IsMatch(value) && !value.Split('/').Any(p => p is "." or ".." || p.EndsWith('.')) ? null
                : "is neither a file inside the copy, said from \"./\" or {copy}/, nor a package by its bare name (tsx, dotenv/config, @scope/register)",
            'R' => Reporters.Contains(value) || (value.StartsWith("./", StringComparison.Ordinal) || value.StartsWith("{copy}/", StringComparison.Ordinal)) && Inside(value) ? null : $"is neither a reporter that comes with node ({string.Join(", ", Reporters)}) nor a file inside the copy",
            'S' => PlainScript.IsMatch(value) && !(value.IndexOf(':') is > 0 and var colon && Schemes.Contains(value[..colon].ToLowerInvariant())) ? null : "is no script's name as package.json writes one",
            'N' => PluginOff.IsMatch(value) ? null : "names a plugin to load (only \"no:NAME\", which turns one off, is given)",
            'B' => Binaries.IsMatch(value) ? null : "is neither :all:, :none: nor packages by their names",
            'Z' => CompilerFlags.IsMatch(value) ? null : "is more than switches of the compiler (-N, -l, -m)",
            'G' => value.Split(';', StringSplitOptions.RemoveEmptyEntries).All(p => p.Split('=', 2) is var said && Word.IsMatch(said[0]) && (said.Length == 1 || (said[0].Equals("logfile", StringComparison.OrdinalIgnoreCase) ? Inside(said[1]) : Word.IsMatch(said[1])))) ? null
                : "is more than what to log and a file inside the copy to log to (logfile=build.log;verbosity=diagnostic)",
            'w' => Word.IsMatch(value) ? null : "is not one plain word",
            'n' => Size.IsMatch(value) ? null : "is not a number",
            'p' or 'f' => Inside(value) ? null : outside,
            // A list of places: ";" between them is Windows', ":" everyone else's. Read with ":" between, every piece has to say the copy itself, since "D:out" read that way is two names and read as Windows reads it is a place on another drive.
            'P' => value.Split(';').All(p => Inside(p.EndsWith("/*", StringComparison.Ordinal) ? p[..^2] : p))
                || value.Split(';', ':').All(p => (p == "{copy}" || p.StartsWith("{copy}/", StringComparison.Ordinal)) && Inside(p.EndsWith("/*", StringComparison.Ordinal) ? p[..^2] : p)) ? null : outside,
            'm' => Package.IsMatch(value) && !value.Split('/').Contains("..") || value.StartsWith("./", StringComparison.Ordinal) && Inside(value) || value.StartsWith("{copy}/", StringComparison.Ordinal) && Inside(value) ? null
                : "is neither a bare package name nor a file inside the copy",
            'a' => ListensHere.IsMatch(value) ? null : "is an address other than this computer's own (localhost, 127.0.0.1, [::1], or a port alone)",
            'y' => PythonModule.IsMatch(value) ? null : "is not a module's name",
            'X' => PythonX.IsMatch(value) ? null : "is not a setting of the interpreter that is known",
            'x' => JavaXX.IsMatch(value) || JavaWord.IsMatch(value) || Recording(value) || JavaPlace.Match(value) is { Success: true } place && Inside(place.Groups["file"].Value) ? null : "is not a switch of the machine that is on or off, a number, or a file inside the copy for a dump or a log (a command to run when something happens is none)",
            'F' => !JavaModule.IsMatch(value) ? "is not a module and its class"
                : JavaOwn.IsMatch(value) ? "is a tool that comes with Java itself (a prompt that takes code, a server of files, a compiler), and not the program of the copy" : null,
            'h' => PhpSetting.IsMatch(value) ? null : "is not one of the settings a profile may give (memory_limit, display_errors and their like)",
            'l' => TestLogger.IsMatch(value) && value.Split(';').Skip(1).All(p => p[(p.IndexOf('=') + 1)..] is var said && (Word.IsMatch(said) || Inside(said))) ? null : "is not one of the loggers that come with the tool (trx, console, html), with a file inside the copy to write to or none",
            'g' => GoLinker.IsMatch(value) ? null : "is more than -s, -w and -X name=value",
            'M' => Properties(value),
            // A target, or a project of the solution and its target ("Api:Rebuild").
            'T' => value.Split(';', ',').Select(t => t.Trim().Trim('"', '\'').Trim()).All(t => t.Split(':') is { Length: 1 or 2 } named && Targets.Contains(named[^1].ToLowerInvariant()) && (named.Length == 1 || PropertyName.IsMatch(named[0]))) ? null : $"is a target other than the usual ones ({string.Join(", ", Targets)})",
            // A folder or a file of the copy: said from "." or {copy}, or with a folder before its name ("wheels/app-1.0-py3-none-any.whl"), which no package of an index is named by.
            'E' => (value.StartsWith('.') || value.StartsWith("{copy}", StringComparison.Ordinal) || value.Contains('/')) && Inside(value) ? null
                : "is not a folder of the copy: a package named here is fetched from an index, whatever it holds that day (pip itself among them). What is installed for a profile is what the copy's own files say (-r and a file of the copy, or a folder of the copy)",
            _ => null,
        };
    }

    /// <summary>Why the MSBuild properties written as <paramref name="value"/> ("N=V", or several with ";" or "," between) are not given by a profile; null when they are.</summary>
    private static string? Properties(string value)
    {
        if (Encoded.IsMatch(value)) return "is percent-encoded, which a build reads as other characters than are written";
        if (value.Contains("$(", StringComparison.Ordinal) || value.Contains("@(", StringComparison.Ordinal) || value.Contains("%(", StringComparison.Ordinal)) return "has something in it the build works out for itself ($(…), @(…), %(…)), so that what is set is not what is written";
        // As the build reads it, in the build's order: double quotes are taken away first, wherever they stand (they only keep blanks and ";" together on the
        // way in: C":/x/" is C:/x/, and ."./x is ../x); then ";" and "," part one property from the next; then the blanks around a name and a value are
        // dropped. Each value is looked at as it stands after all three. A quote that is still there after that is one the build keeps or reads its own way.
        if (value.Contains("\\\"", StringComparison.Ordinal)) return "has a quote the build keeps in the value (\\\"), so that what is set is not what is read here";
        var read = value.Replace("\"", "");
        if (read.Contains('\'')) return "still holds a quote once it is read as a build reads it";
        string? name = null;
        foreach (var piece in read.Split(';', ','))
        {
            var eq = piece.IndexOf('=');
            // A piece with no "=" goes on with the value before it ("DefineConstants=A;B").
            if (eq < 0 && name == null) return "names no property (NAME=value)";
            var set = (eq >= 0 ? piece[(eq + 1)..] : piece).Trim();
            if (eq >= 0)
            {
                name = piece[..eq].Trim();
                if (!PropertyName.IsMatch(name)) return "names a property by something that is no name";
                var switched = PropertySwitch.IsMatch(name) && set.ToLowerInvariant() is "true" or "false";
                if (!switched && PropertyRuns.IsMatch(name)) return $"sets {name}, by which a build runs a command, finds a tool or a file to bring in, or fetches from somewhere";
            }
            if (Elsewhere(set)) return $"sets {name} to a place outside the copy";
            if (set.Split('/', '\\').Any(part => part.Trim() == "..")) return $"sets {name} to a place with a \"..\" part in it, which leads out of the folder it is read from";
        }
        return null;
    }

    private static AppRefusal Shell(string what, string program, string why) =>
        new(AppRefused.Shell, $"{what} {why} This is a guard on what is approved by mistake, not a wall: what a profile may give {program} before the file or the command it runs is a list, and anything not on it is refused.");

    private static AppRefusal Outside(string what, string program, string given) =>
        new(AppRefused.LaunchTarget, $"{what} gives {program} a file to run from outside the copy (\"{Shown(given)}\"). Nothing here says what such a file holds: the file a runtime is given is one of the copy ({{copy}}/…, or a path from the working folder with no drive, no \"..\" and no address), and a tool of the owner's own is named as the executable, with its digest.");

    private static string Shown(string text) => text.Length > 80 ? text[..80] + "…" : text;

    /// <summary>
    /// Reads the allowed options of <paramref name="table"/> from <paramref name="from"/> on. <c>At</c> is where
    /// the first argument stands that is no option (the count when there is none); <c>Given</c> is the value of an
    /// option that itself says what is run ("-m module", "-jar file"), after which everything is that program's own.
    /// </summary>
    /// <param name="own">That what the table does not know is not the program's but its script's own (what stands after a script's name, for a manager that hands it on): it is passed over, and names no place outside the copy.</param>
    private static (int At, string? Given, AppRefusal? Refused) Options(string what, string program, IReadOnlyList<string> arguments, int from, Table table, bool slash = false, bool own = false)
    {
        for (var i = from; i < arguments.Count; i++)
        {
            var written = arguments[i];
            if (written == "--") return (i + 1, null, null);
            var option = slash && written.Length > 1 && written[0] == '/' && char.IsAsciiLetter(written[1]) && !written[1..].Contains('/') ? "-" + written[1..] : written;
            if (option.Length < 2 || option[0] != '-') return (i, null, null);
            if (table.Spelled != null) option = table.Spelled(option);
            AppRefusal No(string why) => Shell(what, program, $"gives {program} \"{Shown(written)}\", which {why}.");
            // The name, and a value joined to it by "=" (or ":").
            var cut = option.IndexOfAny(table.Colon ? ['=', ':'] : ['=']);
            var (name, joined) = cut > 0 && table.Named.ContainsKey(option[..cut]) ? (option[..cut], option[(cut + 1)..]) : (option, null);
            if (!table.Named.TryGetValue(name, out var found))
            {
                if (table.Begun.FirstOrDefault(b => option.StartsWith(b.Key, table.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) && option.Length > b.Key.Length) is { Key: not null } begun)
                    (name, joined, found) = (begun.Key, option[begun.Key.Length..], begun.Value);
                // Several one-letter switches written as one ("-uB").
                else if (table.Clusters && option[1] != '-' && option.Length > 2 && option.Skip(1).All(c => table.Named.TryGetValue("-" + c, out var one) && one.Mode == ' ')) continue;
                else if (own)
                {
                    if (Elsewhere(written)) return (i, null, new AppRefusal(AppRefused.LaunchTarget, $"{what} gives {program} \"{Shown(written)}\", which names a place outside the copy, or something fetched from another machine."));
                    continue;
                }
                else return (i, null, No("is not among the options a profile may give it there"));
            }
            string? value = null;
            switch (found.Mode)
            {
                case ' ':
                    if (joined != null) return (i, null, No("takes no value"));
                    continue;
                case '?':
                    if (joined == null) continue;
                    value = joined;
                    break;
                case '*':
                    value = joined ?? "";
                    break;
                default:
                    if (found.Mode == '>' && joined != null) return (i, null, No("takes its value as the next argument, and is not read with one joined to it"));
                    value = joined;
                    if (value == null)
                    {
                        // The value is the next argument, and no option: "-W -c x" is read by the program as -W given "-c", which nobody who wrote it meant.
                        if (++i >= arguments.Count || arguments[i].StartsWith('-') && found.Kind != 'g') return (i, null, No("is given no value"));
                        value = arguments[i];
                    }
                    break;
            }
            if (Wrong(found.Kind, value) is { } wrong)
                return (i, null, found.Kind is 'A' or 'I' ? No(wrong) : found.Kind is 'p' or 'P' or 'f' or 'm' or 'E' || found.Kind is 'c' or 'R' && (value.Contains(':') || value.StartsWith('/') || value.StartsWith('.') || value.StartsWith('\\')) ? new AppRefusal(AppRefused.LaunchTarget, $"{what} gives {program} \"{Shown(name)}\" with \"{Shown(value)}\", which {wrong}.") : No($"is given \"{Shown(value)}\", which {wrong}"));
            if (found.Kind is 'y' or 'f' or 'F') return (i + 1, value, null);
        }
        return (arguments.Count, null, null);
    }

    // ---------------------------------------------------------------- the programs

    private static string Dashes(string option) => option.IndexOf('=') is > 0 and var eq ? option[..eq].Replace('_', '-') + option[eq..] : option.Replace('_', '-');
    private static string OneDash(string option) => option.StartsWith("--", StringComparison.Ordinal) ? option[1..] : option;

    private static readonly Table Node = new(
        "--enable-source-maps --no-warnings --trace-warnings --trace-deprecation --no-deprecation --throw-deprecation --pending-deprecation --trace-uncaught --abort-on-uncaught-exception "
        + "--experimental-strip-types --no-experimental-strip-types --experimental-transform-types --experimental-vm-modules --experimental-require-module --no-experimental-require-module --experimental-detect-module "
        + "--no-experimental-detect-module --experimental-test-coverage --experimental-default-type=w --preserve-symlinks --preserve-symlinks-main --expose-gc --harmony --openssl-legacy-provider --use-openssl-ca --use-bundled-ca "
        + "--experimental-specifier-resolution=w --experimental-fetch --no-experimental-fetch --experimental-global-webcrypto --no-experimental-global-webcrypto --experimental-websocket --no-experimental-websocket "
        + "--experimental-json-modules --experimental-wasm-modules --experimental-sqlite --no-experimental-sqlite --no-addons --frozen-intrinsics --disable-proto=w --trace-exit --trace-sigint "
        + "--unhandled-rejections=w --max-old-space-size=n --max-semi-space-size=n --stack-size=n --stack-trace-limit=n --max-http-header-size=n --title=t --conditions=w -C=w --dns-result-order=w --disable-warning=w "
        + "--optimize-for-size --heapsnapshot-signal=w --heapsnapshot-near-heap-limit=n --report-on-fatalerror --report-uncaught-exception --report-on-signal --report-compact --report-dir=p --report-directory=p --report-filename=p --run=S "
        // What is loaded before the program is a file of the copy, said as one: a bare name is looked for above the copy and in this account's own folders.
        + "--env-file=p --env-file-if-exists=p --require=c -r=c --import=c --loader=c --experimental-loader=c --inspect?a --inspect-brk?a --inspect-wait?a --inspect-port=a "
        + "--watch --watch-preserve-output --watch-path=p --test --test-only --test-reporter=R --test-reporter-destination=p --test-name-pattern=t --test-skip-pattern=t --test-concurrency=n --test-timeout=n --test-shard=t "
        + "-v --version -h --help", spelled: Dashes);
    /// <summary>A package manager's own script, as an installation of node has it: npm's beside node, and the ones corepack keeps for pnpm and yarn.</summary>
    private static readonly Regex ManagerScript = new(@"/node_modules/(?:npm/bin/(?<m>npm|npx)-cli\.js|corepack/dist/(?<m>pnpm|yarn|yarnpkg|npm|npx|pnpx|corepack)\.js)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    /// <summary>The yarn a project keeps in its own files (.yarn/releases).</summary>
    private static readonly Regex YarnKept = new(@"^(?:\{copy\}/)?(?:[^/]+/)*\.yarn/releases/yarn-[A-Za-z0-9.\-]+\.c?js$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The package manager whose own script <paramref name="given"/> is, when node is given it to run: npm, pnpm,
    /// yarn, corepack, or npx and pnpx (which are refused by name). It is one when it is the script an
    /// installation of node keeps beside <paramref name="executable"/> (…/node_modules/npm/bin/npm-cli.js or
    /// …/node_modules/corepack/dist/pnpm.js in node's own folder; where node is in a "bin" folder, under the "lib"
    /// folder beside that), or the same script inside the copy, or the yarn a project keeps under .yarn/releases.
    /// Null for any other file.
    /// </summary>
    private static string? ManagerOf(string given, string? executable)
    {
        var path = given.Replace('\\', '/');
        if (YarnKept.IsMatch(path) && Inside(given)) return "yarn";
        if (ManagerScript.Match(path) is not { Success: true } script) return null;
        var manager = script.Groups["m"].Value.ToLowerInvariant() is var m && m == "yarnpkg" ? "yarn" : m;
        if (Inside(given)) return manager;
        var node = executable?.Replace('\\', '/');
        if (node == null || node.LastIndexOf('/') is not (> 0 and var slash)) return null;
        var (beside, folder) = (path[..script.Index], node[..slash]);
        return string.Equals(beside, folder, StringComparison.OrdinalIgnoreCase)
            || folder.EndsWith("/bin", StringComparison.OrdinalIgnoreCase) && string.Equals(beside, folder[..^4] + "/lib", StringComparison.OrdinalIgnoreCase) ? manager : null;
    }

    /// <summary>
    /// What to say of a program that is a script on the systems that have it, by its file's name in lower case:
    /// the wrappers a Java project keeps (mvnw, gradlew), Maven and Gradle themselves, and the package managers
    /// as an installation of node has them on Windows (npm.cmd and its like). Each is refused as a script, and the
    /// words say what a profile names instead. Null for any other name.
    /// </summary>
    public static string? Scripted(string file)
    {
        var name = Regex.Replace(file, @"\.(cmd|bat|ps1|sh)$", "", RegexOptions.CultureInvariant);
        var script = name != file || name is "mvnw" or "gradlew";
        return name switch
        {
            "mvnw" => "which is a script that starts Java with the project's wrapper, and a profile starts no script. Give the line it runs: java, with the arguments \"-cp\", \"{copy}/.mvn/wrapper/maven-wrapper.jar\", \"-Dmaven.multiModuleProjectDirectory={copy}\", \"org.apache.maven.wrapper.MavenWrapperMain\", and then what Maven is to do (\"-q\", \"package\"). What follows that class is held to what Maven may be given.",
            "gradlew" => "which is a script that starts Java with the project's wrapper, and a profile starts no script. Give the line it runs: java, with the arguments \"-cp\", \"{copy}/gradle/wrapper/gradle-wrapper.jar\", \"org.gradle.wrapper.GradleWrapperMain\", and then what Gradle is to do (\"bootRun\"). What follows that class is held to what Gradle may be given.",
            "mvn" or "mvnd" or "gradle" when script => "which is a script that starts Java, and a profile starts no script. Maven and Gradle are started for a profile through the project's own wrapper: java with \"-cp\", the wrapper's jar inside the copy ({copy}/.mvn/wrapper/maven-wrapper.jar or {copy}/gradle/wrapper/gradle-wrapper.jar) and its class (org.apache.maven.wrapper.MavenWrapperMain or org.gradle.wrapper.GradleWrapperMain).",
            "npx" or "pnpx" when script => "which fetches a program and starts it.",
            "npm" or "pnpm" or "yarn" or "yarnpkg" or "corepack" when script => "which is a script that starts node, and a profile starts no script. Give the line it runs: node by its full path (with its digest), and as its first argument the manager's own script beside that node (for npm, …/node_modules/npm/bin/npm-cli.js in node's folder; for pnpm and yarn, …/node_modules/corepack/dist/pnpm.js or yarn.js), then what it is to do (\"run\", \"dev\"). What follows that script is held to what the manager may be given.",
            _ => null,
        };
    }

    private static readonly Table Python = new("-u -B -O -OO -q -s -S -E -I -b -bb -d -v -P -R -x -V --version -h --help -W+W -X+X --check-hash-based-pycs=w -m>y", clusters: true);
    private static readonly Regex PythonVersion = new(@"^-[23](\.[0-9]+)?(-(32|64))?$", RegexOptions.CultureInvariant);
    /// <summary>Modules that come with Python, and tools of its own, that run code from their arguments, stop at a prompt, fetch, or read and write wherever they are told: by the first part of the name, in lower case. None is the program of a copy.</summary>
    private static readonly string[] PythonNever =
    [
        "timeit", "code", "codeop", "pdb", "bdb", "trace", "cprofile", "profile", "pstats", "ensurepip", "idlelib", "turtledemo", "turtle", "webbrowser", "runpy", "asyncio", "pydoc", "tarfile", "zipfile", "zipapp", "shutil",
        "sqlite3", "pickle", "pickletools", "smtpd", "smtplib", "ftplib", "telnetlib", "poplib", "imaplib", "nntplib", "urllib", "xmlrpc", "site", "antigravity", "tkinter", "lib2to3", "ctypes", "compileall", "py_compile", "this",
        "pty", "debugpy", "pudb", "ipdb", "rpdb", "wdb", "ipython", "ptpython", "bpython", "jupyter", "jupyterlab", "notebook", "ipykernel", "pipx", "pipenv", "poetry", "conda", "easy_install", "setuptools", "twine", "wheel", "build", "hatch", "pdm", "tox", "nox", "invoke", "fabric", "ansible",
    ];
    private static readonly Table Venv = new("--clear --upgrade --system-site-packages --symlinks --copies --without-pip --prompt=t -h --help");
    private static readonly Table HttpServer = new("-b=a --bind=a -d=p --directory=p -p=w --protocol=w -h --help");
    private static readonly Table Pytest = new(
        "-q --quiet -v -vv --verbose -x --exitfirst -s -l --showlocals --lf --last-failed --ff --failed-first --nf --new-first --sw --stepwise -k=t -m=t --maxfail=n --tb=w -r+w --durations=n --no-header --no-summary --co --collect-only "
        + "--strict-markers --strict-config --rootdir=p -c=p --config-file=p --junitxml=p --junit-xml=p --basetemp=p --cov?t --cov-report=t --cov-fail-under=n --cov-config=p --no-cov -n=w --dist=w --timeout=n --color=w --import-mode=w "
        + "--ignore=p --ignore-glob=t --deselect=t --pyargs --cache-clear -W=W --disable-warnings --log-level=w --log-cli-level=w --capture=w --show-capture=w --runxfail --doctest-modules -h --help --version "
        // Of the plugins people test with: -p only turns one off (a plugin named is code that is loaded), the settings module is one of the copy's, and the address a browser is sent to is this computer's.
        + "-p=N --ds=y --base-url=u --headed --browser=w --browser-channel=w --slowmo=n --reruns=n");
    private static readonly Table Unittest = new("-v --verbose -q --quiet -f --failfast -b --buffer -c --catch --locals --durations=n -k=t -s=p --start-directory=p -p=t --pattern=t -t=p --top-level-directory=p -h --help");
    private static readonly Table Ruby = new("-w -W -W*w -v --version -U --yjit --jit --verbose -h --help -E+w --encoding=w --external-encoding=w --internal-encoding=w -I+p -C+p -r+m --disable=w --enable=w --disable-gems --backtrace-limit=n");
    private static readonly Table Perl = new("-w -W -T -t -v -C -C*w -I+p");
    private static readonly Table Php = new("-n -q -C -H -v --version -h --help -S=a --server=a -t=p --docroot=p -c=p --php-ini=p -d+h --define=h -f=f --file=f");
    // The class path, the jar and the module are taken as the next argument, as java itself takes them ("-cp=x" is to java a class path named "=x").
    private static readonly Table Java = new(
        "-server -client -ea -da -esa -dsa -enableassertions -disableassertions -showversion -version --version -h -help --help -Xint -Xrs -Xbatch -Xnoclassgc -Xshare:*w -Xverify:*w -noverify -verbose -verbose:*w -ea:*t -da:*t "
        + "-D*J -Xmx*n -Xms*n -Xss*n -Xmn*n -XX:*x -Xlog -Xlog:*L -javaagent:*A -agentlib:*A -agentpath:*A "
        + "-cp>P -classpath>P --class-path=P -p>P --module-path=P --add-opens=t --add-exports=t --add-modules=t --add-reads=t --enable-preview --enable-native-access=t -jar>f -m>F --module=F");
    private const string MavenMain = "org.apache.maven.wrapper.MavenWrapperMain", GradleMain = "org.gradle.wrapper.GradleWrapperMain";
    private static readonly Table Maven = new(
        "-q --quiet -B --batch-mode -o --offline -U --update-snapshots -e --errors -X --debug -V --show-version -v --version -h --help -N --non-recursive -fae --fail-at-end -ff --fail-fast -fn --fail-never -nsu --no-snapshot-updates "
        + "-ntp --no-transfer-progress -C --strict-checksums -c --lax-checksums -am --also-make -amd --also-make-dependents -D*J --define=J -P+t --activate-profiles=t -pl=t --projects=t -rf=t --resume-from=t -T=w --threads=w "
        + "-f=p --file=p -l=p --log-file=p -s=p --settings=p -gs=p --global-settings=p -t=p --toolchains=p --color=w");
    private static readonly Regex MavenGoal = new(@"^[A-Za-z0-9_.\-]+(:[A-Za-z0-9_.\-]+)?(@[A-Za-z0-9_.\-]+)?$", RegexOptions.CultureInvariant);
    private static readonly Regex MavenNever = new(@"^(exec|antrun|groovy|gmaven|gmavenplus|scripting|scm|wagon|release|deploy|site-deploy|jshell|jib|docker|dockerfile|sonar|wrapper)\b|^dependency:(get|copy|unpack)\b|^install:install-file\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Table Gradle = new(
        "-q --quiet -i --info -d --debug -w --warn -s --stacktrace -S --full-stacktrace --console=w --no-daemon --daemon --offline --parallel --no-parallel --build-cache --no-build-cache --configuration-cache --no-configuration-cache "
        + "--continue --dry-run -m --refresh-dependencies --rerun-tasks --no-scan --stop --status --version -v -h --help --warning-mode=w --max-workers=n -x=t --exclude-task=t -p=p --project-dir=p -b=p --build-file=p -c=p --settings-file=p "
        + "-g=p --gradle-user-home=p --project-cache-dir=p --include-build=p --configuration=w --no-watch-fs --watch-fs --configure-on-demand --no-configure-on-demand -D*J --system-prop=J -P*d --project-prop=d --args=t --tests=t --profile -t --continuous -I=I --init-script=I");
    private static readonly Regex GradleTask = new(@"^:?[A-Za-z0-9_.\-]+(:[A-Za-z0-9_.\-]+)*$", RegexOptions.CultureInvariant);
    private static readonly Table Julia = new("--project?p --threads=w -t=w --procs=n -p=n --startup-file=w --history-file=w --color=w -q --quiet --optimize=w -O -O*w -v --version -h --help");
    private static readonly Table Rscript = new("--vanilla --no-save --no-restore --no-environ --no-site-file --no-init-file --verbose --version --default-packages=w");
    private static readonly Table None = new("-v --version -h --help");

    private static readonly Table DotnetHost = new("--fx-version=w --roll-forward=w --additionalprobingpath=p --additional-deps=p --depsfile=p --runtimeconfig=p --info --version --list-sdks --list-runtimes -d --diagnostics -h --help");
    private static readonly string[] DotnetDoes = ["build", "run", "test", "publish", "restore", "clean", "pack", "watch", "msbuild", "exec"];
    private static readonly Table DotnetWatch = new("--project=p --no-hot-reload -q --quiet -v --verbose --non-interactive --list --no-launch-profile --launch-profile=t -lp=t -c=w --configuration=w -f=w --framework=w");
    private static readonly Table Sdk = new(
        "-c=w --configuration=w -f=w --framework=w -r=w --runtime=w -a=w --arch=w --os=w -v=w --verbosity=w -verbosity=w "
        + "--no-build --no-restore --no-incremental --no-dependencies --no-launch-profile --no-self-contained --self-contained?w --sc?w --nologo -nologo --force --disable-build-servers --use-current-runtime --ucr "
        + "--tl?w -tl?w -terminallogger?w --list-tests --blame --blame-hang --blame-crash --blame-hang-timeout=w -q --quiet --non-interactive --no-hot-reload -h --help "
        + "--launch-profile=t -lp=t --project=p --file=p --output=p -o=p --artifacts-path=p --settings=p -s=p --test-adapter-path=p --results-directory=p --filter=t --collect=t --logger=l -l=l --environment=v -e=v --urls=u "
        + "-p=M --property=M -property=M -restoreproperty=M -rp=M -t=T -target=T -targets=T -bl?p -binarylogger?p "
        + "--locked-mode --use-lock-file --force-evaluate --no-cache --no-http-cache --ignore-failed-sources --disable-parallel --configfile=p --packages=p --source=p --version-suffix=w --diag=p --no-progress --no-ansi --include-symbols --include-source "
        + "-fl -filelogger -flp=G -fileloggerparameters=G "
        + "-m?n -maxcpucount?n -nr=w -nodereuse=w -restore -graph?w -ds?w -detailedsummary?w -warnaserror?t -warnasmessage?t -nowarn=t -clp=t -consoleloggerparameters=t", ignoreCase: true, colon: true);
    private static readonly Table ToolRestore = new("--configfile=p --tool-manifest=p --no-cache --disable-parallel --ignore-failed-sources -v=w --verbosity=w -h --help");
    private static readonly Table Ef = new("--project=p -p=p --startup-project=p -s=p --context=w -c=w --configuration=w --framework=w --runtime=w --no-build --verbose -v --no-color --prefix-output --json --msbuildprojectextensionspath=p --connection=t -h --help");
    private static readonly Table Format = new("--verify-no-changes --no-restore --severity=w -v=w --verbosity=w --include=t --exclude=t --diagnostics=t --exclude-diagnostics=t -h --help");
    private static readonly string[] EfDoes = ["database update", "migrations list", "migrations has-pending-model-changes", "dbcontext info", "dbcontext list"];

    private static readonly Table Git = new("-C=p --git-dir=p --work-tree=p --namespace=w --no-pager -P --no-replace-objects --literal-pathspecs --no-optional-locks --bare --version");
    private static readonly string[] GitDoes = ["status", "log", "show", "diff", "rev-parse", "describe", "ls-files", "ls-tree", "cat-file", "version"];
    /// <summary>Options of git's reading commands by which it starts another program, writes somewhere, or reads files that are in no repository. git takes any beginning of a long option that says which one is meant, so each is refused by any beginning of it.</summary>
    private static readonly string[] GitNever = ["ext-diff", "textconv", "output", "exec", "upload-pack", "receive-pack", "config", "open-files-in-pager", "no-index", "filters"];

    private static readonly Table Deno = new(
        "-A --allow-all --allow-net?t --allow-read?P --allow-write?P --allow-env?t --allow-run?t --allow-sys?t --allow-ffi?P --allow-hrtime -N?t -R?P -W?P -E?t -S?t --deny-net?t --deny-read?t --deny-write?t --deny-env?t --deny-run?t "
        + "--deny-sys?t --deny-ffi?t --no-prompt --no-check?w --check?w -c=p --config=p --no-config --import-map=p --lock?p --no-lock --frozen?w --frozen-lockfile?w --cached-only --no-remote --no-npm --node-modules-dir?w --vendor?w "
        + "-q --quiet --watch?P --watch-hmr?P --watch-exclude=P --no-clear-screen --port=n --host=a --parallel --env-file?p --env?p --inspect?a --inspect-brk?a --inspect-wait?a -L=w --log-level=w --seed=n --cert=p --filter=t "
        + "--fail-fast?n --no-run --coverage?p --trace-leaks --shuffle?n --json --unstable --unstable-*w --cwd=p");
    private static readonly string[] DenoDoes = ["run", "test", "serve", "task", "bench", "check"];

    private static readonly Table Bun = new(
        "--bun -b --watch --hot --smol --silent --no-install --prefer-offline --if-present --env-file=p --port=n --cwd=p -c=p --config?p -r=c --preload=c --require=c --import=c --inspect?a --inspect-brk?a --inspect-wait?a "
        + "--conditions=w --tsconfig-override=p --no-clear-screen --timeout=n --bail?n --coverage --rerun-each=n --only --todo -t=t --test-name-pattern=t -u --update-snapshots");
    private static readonly Regex Script = new(@"\.(m?js|cjs|jsx|m?ts|cts|tsx)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // The manager's own options, wherever they stand up to "--": a folder is one of the copy, a workspace is said by its name, and what a script is run with (--script-shell) is not among them.
    // Each manager has its own: an option one of them takes with a value is to another a switch, or nothing it knows, and what it then reads as the
    // command is the word after it ("npm --filter install run x" is npm told to install; "pnpm -w exec x" is pnpm at the workspace's root told to exec).
    private static readonly Table Npm = new(
        "--silent -s --prefix=p --workspace=k -w=k --workspaces -ws --include-workspace-root --if-present --loglevel=w --no-color --color?w --offline --prefer-offline --ignore-scripts");
    private static readonly Table Pnpm = new(
        "--silent -s -C=p --dir=p --workspace-root -w --filter=K -F=K --filter-prod=K -r --recursive --parallel --stream --no-bail --aggregate-output --if-present --loglevel=w --reporter=w --no-color --color?w --offline --prefer-offline --ignore-scripts");
    private static readonly Table Yarn = new("--silent -s --cwd=p --verbose --json --non-interactive --no-color --offline --prefer-offline --ignore-scripts");
    private const string InstallAll = "--prefer-offline --offline --ignore-scripts --silent -s --loglevel=w --no-color --no-progress --no-optional ";
    private static readonly Table NpmInstall = new(InstallAll
        + "--no-audit --no-fund --production --omit=w --include=w --legacy-peer-deps --strict-peer-deps --no-save --prefix=p --package-lock-only --no-package-lock --foreground-scripts --workspaces -ws --workspace=k -w=k --include-workspace-root --no-bin-links --dry-run");
    private static readonly Table PnpmInstall = new(InstallAll
        + "--frozen-lockfile --prefer-frozen-lockfile --no-frozen-lockfile --fix-lockfile --lockfile-only --prod -P --dev -D -C=p --dir=p --reporter=w --strict-peer-dependencies --no-strict-peer-dependencies --shamefully-hoist --filter=K -F=K -r --recursive --workspace-root -w");
    private static readonly Table YarnInstall = new(InstallAll
        + "--frozen-lockfile --immutable --immutable-cache --check-cache --production?w --prod --cwd=p --no-lockfile --pure-lockfile --non-interactive --check-files --mode=w --inline-builds --network-timeout=n --verbose --json");
    private static readonly Table BunInstall = new(InstallAll + "--frozen-lockfile --production -p --no-save --dry-run --cwd=p --verbose --no-cache --omit=w --no-summary --lockfile-only");
    /// <summary>A script of package.json by its name, as it is written there.</summary>
    private static readonly Regex PlainScript = new(@"^[A-Za-z0-9][A-Za-z0-9_.:\-]*$", RegexOptions.CultureInvariant);
    /// <summary>What pnpm and yarn do themselves under a bare word: none of them is a script of the copy, and several fetch a program and start it, or change what is installed.</summary>
    private static readonly string[] ManagerOwn =
    [
        "add", "remove", "rm", "uninstall", "un", "update", "up", "upgrade", "upgrade-interactive", "dlx", "exec", "x", "create", "init", "publish", "pack", "link", "ln", "unlink", "config", "c", "set", "get", "node", "npx", "npm", "pnpx", "env",
        "store", "cache", "patch", "patch-commit", "patch-remove", "import", "rebuild", "rb", "prune", "dedupe", "audit", "outdated", "why", "list", "ls", "ll", "la", "login", "logout", "whoami", "owner", "token", "deploy", "fetch", "server",
        "setup", "self-update", "global", "policies", "plugin", "bin", "info", "version", "versions", "generate-lock-entry", "licenses", "autoclean", "check", "tag", "team", "access", "unplug", "constraints", "explain", "search", "stage",
        "workspaces", "workspace", "doctor", "root", "help", "completion", "approve-builds", "ignored-builds", "catalog", "recursive", "multi", "m", "it", "install-test", "cit", "clean-install", "explore", "edit", "repo", "docs", "bugs", "fund",
        "unpublish", "deprecate", "undeprecate", "set-script", "show", "dislink", "v", "s", "se", "i", "add-user", "issues", "exec-env",
        "home", "hook", "org", "pkg", "profile", "query", "sbom", "shrinkwrap", "star", "unstar", "view", "prefix", "diff", "dist-tag", "ping", "adduser", "find-dupes", "ddp", "runtime", "rt", "licenses", "cat-file", "cat-index", "find-hash",
    ];

    private static readonly Table Pip = new(
        "-q --quiet -v --verbose --no-input --disable-pip-version-check --no-cache-dir --no-color --isolated --require-virtualenv --version -V -r=p --requirement=p -e=E --editable=E -c=p --constraint=p --no-deps --user -U --upgrade "
        + "--require-hashes --only-binary=B --no-binary=B --progress-bar=w --timeout=n --retries=n --root-user-action=w --prefer-binary -t=p --target=p --break-system-packages --no-build-isolation --no-index --force-reinstall --ignore-installed -I --no-warn-script-location --compile --no-compile --pre");
    private static readonly Table Uv = new(
        "--frozen --locked --no-sync --no-dev --all-extras --extra=w --group=w --no-group=w --all-groups --no-install-project --offline --no-cache -q --quiet -v --project=p --directory=p --env-file=p --isolated --python=w -p=w "
        + "--no-progress --no-config --native-tls --color=w -n --no-project --active");
    private static readonly Table Poetry = new(
        "-q --quiet -v -vv -n --no-interaction --no-ansi --ansi --no-plugins --no-cache -C=p --directory=p -P=p --project=p --no-root --no-directory --sync --only=w --with=w --without=w --only-root --no-dev --all-extras --all-groups "
        + "--extras=w -E=w --compile --dry-run -h --help");
    private static readonly Table Conda = new("-n=w --name=w -p=p --prefix=p --no-capture-output --live-stream --cwd=p -v -q --dev -h --help");
    private static readonly Table Pipenv = new("--deploy --dev -d --ignore-pipfile --keep-outdated --skip-lock --verbose -v --quiet -q --clear -h --help");
    private static readonly Regex ScriptFile = new(@"\.(cmd|bat|ps1|psm1|sh|bash|zsh|vbs|vbe|wsf|wsh|hta|lnk|scr|pif|com)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Table Cargo = new(
        "--release -r --locked --frozen --offline -q --quiet -v --verbose --all-features --no-default-features --features=t -F=t --bin=w --example=w --test=w --bench=w --package=w -p=w --workspace --all --all-targets --lib --bins "
        + "--tests --examples --profile=w --target=w --target-dir=p --manifest-path=p -j=n --jobs=n --color=w --message-format=w --no-run --no-fail-fast --keep-going --exclude=w -vv --doc --timings");
    private static readonly string[] CargoDoes = ["build", "b", "run", "r", "test", "t", "check", "c", "bench", "fetch", "clean", "clippy", "doc"];

    private static readonly Table Go = new(
        "-race -v -x -a -n -cover -short -json -failfast -trimpath -benchmem -fullpath -count=n -run=t -skip=t -bench=t -benchtime=w -timeout=w -tags=t -ldflags=g -o=p -mod=w -modfile=p -buildvcs?w -p=n -C=p -parallel=n -cpu=t "
        + "-coverprofile=p -covermode=w -coverpkg=t -vet=w -shuffle=w -buildmode=w -e -compat=w -gcflags=Z -asmflags=Z -m -u -deps -f=t", spelled: OneDash);
    // "go generate" is not among them: it runs the commands written in the source's own comments (//go:generate), any program with any arguments, and no list here could say which.
    private static readonly string[] GoDoes = ["run", "build", "test", "vet", "version", "env", "list", "fmt", "mod", "work"], GoMod = ["download", "tidy", "verify", "vendor", "graph", "why"], GoWork = ["sync"];

    private static readonly Regex Interpreters = new(
        @"^(lua[0-9.]*|luajit|rterm|r|tclsh[0-9.]*|wish[0-9.]*|awk|gawk|mawk|groovy|jshell|jrunscript|csi|fsi|dotnet-script|irb|ipython[0-9.]*|jython|jruby|ts-node|tsx|electron|scala|kotlin|elixir|iex|erl|escript|racket|guile|sbcl|runghc|runhaskell|ghci|swift|dart"
        + @"|micropython|bpython|ptpython|nodemon|graalpy|truffleruby|rhino|nashorn|jjs|babel-node|ts-node-esm|ts-node-dev|coffee|zx)$",
        RegexOptions.CultureInvariant);
    /// <summary>Servers and tools a Python project is started with, as programs of their own (what "python -m" runs under the same names): they are given whatever the project needs, and no place outside the copy.</summary>
    private static readonly string[] Frameworks = ["uvicorn", "gunicorn", "hypercorn", "daphne", "waitress-serve", "granian", "flask", "django-admin", "fastapi", "celery", "alembic", "streamlit"];

    /// <summary>Whether <paramref name="program"/> (a program's own name, in lower case, without ".exe") is one of those known here.</summary>
    public static bool Known(string program) => Kind(program) != null;

    /// <summary>A version written after a runtime's name, as installations write it: "3.12", "-22.11.0", "_22", "-v22", "17".</summary>
    private const string Versioned = @"([\-_]?v?[0-9][0-9._\-]*)?";

    /// <summary>
    /// Which of the known programs <paramref name="program"/> is, by its exact name or its name with a version
    /// after it. A name that begins as a runtime's and is neither ("nodew", "python3x", "javac") is "near": it is
    /// held to a file of the copy with no option before it, never given everything, since nothing here knows what
    /// its options do. Null for a program that is not known at all.
    /// </summary>
    private static string? Kind(string program) =>
        Exactly(program) is { } kind and not "near" ? kind
        // Any program known here is that program with a version written after its name too ("go1.22.3", "pytest-3", "julia-1.10", "dotnet8").
        : Unversioned(program) is var bare && bare != program && Exactly(bare) is { } of and not "near" ? of
        : Exactly(program);

    private static readonly Regex VersionAfter = new(@"[\-_]?v?[0-9][0-9._\-]*$", RegexOptions.CultureInvariant);

    /// <summary>A program's name without a version written after it ("bash-5.2" is bash, "go1.22.3" is go); the name itself when it ends in none, or is nothing but one.</summary>
    public static string Unversioned(string program) => VersionAfter.Replace(program, "") is { Length: > 0 } bare ? bare : program;

    private static string? Exactly(string program) =>
        Regex.IsMatch(program, "^node(js)?" + Versioned + "$", RegexOptions.CultureInvariant) ? "node"
        : Regex.IsMatch(program, "^((python|pypy)" + Versioned + "(t|w|d|_d)?|pyw?)$", RegexOptions.CultureInvariant) ? "python"
        : Regex.IsMatch(program, "^ruby" + Versioned + "w?$", RegexOptions.CultureInvariant) ? "ruby"
        : Regex.IsMatch(program, "^w?perl" + Versioned + "$", RegexOptions.CultureInvariant) ? "perl"
        : Regex.IsMatch(program, "^php" + Versioned + "(-cgi|-cli)?$", RegexOptions.CultureInvariant) ? "php"
        : Regex.IsMatch(program, "^javaw?" + Versioned + "$", RegexOptions.CultureInvariant) ? "java"
        : program is "rscript" ? "rscript"
        : program is "dotnet" or "msbuild" or "git" or "deno" or "bun" or "go" or "npm" or "pnpm" or "yarn" or "uv" or "cargo" or "julia" or "corepack" or "poetry" or "pipenv" or "gradle" ? program
        : program is "conda" or "mamba" or "micromamba" ? "conda"
        : program is "mvn" or "mvnd" ? "mvn"
        : program is "pytest" or "py.test" ? "pytest"
        : Regex.IsMatch(program, "^pip" + Versioned + "$", RegexOptions.CultureInvariant) ? "pip"
        : Frameworks.Contains(program) ? "framework"
        : Interpreters.IsMatch(program) ? "other"
        : Regex.IsMatch(program, "^(node|python|pypy|ruby|perl|php|java)", RegexOptions.CultureInvariant) ? "near"
        : null;

    /// <summary>
    /// What keeps <paramref name="arguments"/> from being what a profile gives <paramref name="program"/>, as a
    /// refusal; null when they are, and for a program that is not known here (<see cref="Known"/>), which is given
    /// whatever its profile says.
    /// </summary>
    /// <param name="program">The program's own name, in lower case, without ".exe".</param>
    /// <param name="shell">Whether a name (an assembly's, or a program's that another starts, without its ending) is a shell's or a launcher's.</param>
    /// <param name="executable">The executable as the profile writes it, where the program is the profile's own and not one another program starts: a package manager's script is known by standing beside the node it is given to.</param>
    public static AppRefusal? Problem(string what, string program, IReadOnlyList<string> arguments, Func<string, bool> shell, string? executable = null)
    {
        // Under the name it is known by here: what is said of "go1.22.3" is said of go.
        if (Exactly(program) is null or "near" && Unversioned(program) is var bare && bare != program && Exactly(bare) is not (null or "near")) program = bare;
        AppRefusal No(string why) => Shell(what, program, why);
        AppRefusal Away(string given) => new(AppRefused.LaunchTarget, $"{what} gives {program} \"{Shown(given)}\", which names a place outside the copy (inside it is {{copy}}/…, or a path from the working folder with no drive, no \"..\" and no address), or something fetched from another machine.");
        List<string> After(int at) => [.. arguments.Skip(at)];
        AppRefusal? Positional(string given) => given == "-" ? No($"has {program} read what to run from its input (\"-\").")
            : given.StartsWith('@') ? No($"has an argument that names a file of more arguments (\"{Shown(given)}\"). The arguments a profile gives are the ones written in it, each one text, where whoever approves it reads them.")
            : Address.IsMatch(given) && !Inside(given) && !(given.Length > 1 && given[1] == ':') ? No($"has {program} run something fetched from somewhere (\"{Shown(given)}\"). A profile starts a program with the files of the copy.")
            : AppCommand.Device(given[(given.LastIndexOfAny(['/', '\\']) + 1)..]) ? No($"gives {program} the name of a device where a file belongs (\"{Shown(given)}\").")
            : Inside(given) ? null : Outside(what, program, given);
        // An interpreter: its allowed options, then the file, then the file's own.
        AppRefusal? Runs(Table table, int from = 0, string[]? without = null)
        {
            var (at, given, refused) = Options(what, program, arguments, from, table);
            if (refused != null || given != null) return refused;
            if (at >= arguments.Count)
                return arguments.Skip(from).Any(a => a is "-v" or "-V" or "--version" or "-version" or "-h" or "--help" or "-help" || without != null && without.Contains(a)) ? null
                    : No($"gives {program} no file to run: it would read what to run from its input, or stop and wait at a prompt.");
            return Positional(arguments[at]);
        }
        // Whatever a program of the project's own is given: no argument names a place outside the copy, or something to fetch.
        AppRefusal? Free(int from)
        {
            for (var at = from; at < arguments.Count; at++)
            {
                var given = arguments[at];
                // The path an application is served under is a part of its address ("--root-path /api"), and no place on a disk.
                if (given is "--root-path" or "--url-path-prefix" && at + 1 < arguments.Count && Served(arguments[at + 1])) at++;
                else if (given.StartsWith("--root-path=", StringComparison.Ordinal) && Served(given["--root-path=".Length..])) continue;
                else if (Elsewhere(given)) return Away(given);
            }
            return null;
        }
        // The options of a table wherever they stand from there on, up to "--" (after which everything is the script's own); what is no option names no place outside the copy.
        AppRefusal? Rest(int from, Table table, bool own = false)
        {
            for (var at = from; at < arguments.Count; at++)
            {
                var (next, _, refused) = Options(what, program, arguments, at, table, own: own);
                if (refused != null) return refused;
                if (next > at && arguments[next - 1] == "--" || next >= arguments.Count) return null;
                at = next;
                if (Elsewhere(arguments[at])) return Away(arguments[at]);
            }
            return null;
        }
        // The options of a table wherever they stand, and files of the copy between them.
        AppRefusal? Files(int from, Table table, Func<string, string>? file = null)
        {
            for (var at = from; at < arguments.Count; at++)
            {
                var (next, _, refused) = Options(what, program, arguments, at, table);
                if (refused != null) return refused;
                at = next;
                if (at >= arguments.Count) return null;
                if (Positional(file == null ? arguments[at] : file(arguments[at])) is { } outside) return outside;
            }
            return null;
        }
        // The program another one starts ("uv run", "poetry run", "conda run"): held to what it would be held to by itself.
        AppRefusal? Inner(int at, string by)
        {
            if (at >= arguments.Count) return No($"has {by} nothing.");
            var given = arguments[at];
            var name = given[(given.LastIndexOfAny(['/', '\\']) + 1)..].ToLowerInvariant();
            if (name.EndsWith(".exe", StringComparison.Ordinal)) name = name[..^4];
            if (given.StartsWith('-')) return No($"gives {by} \"{Shown(given)}\", which is not among the options a profile may give it there.");
            if (shell(name) || ScriptFile.IsMatch(name)) return new AppRefusal(AppRefused.Shell, $"{what} would start a shell, a script for one, or something whose work is to start another program (\"{Shown(given)}\") through {by}, which runs whatever it is given. A profile names the program itself.");
            if (name.Length != given.Length || name.EndsWith(".py", StringComparison.Ordinal)) return Positional(given) ?? (name.EndsWith(".py", StringComparison.Ordinal) ? null : Free(at + 1));
            // By a bare name it is found wherever programs are looked for, with no full path and no digest: so only what is known here by its name, held to its own rules.
            return Kind(name) is null or "near"
                ? No($"has {by} start \"{Shown(given)}\", a program nothing here knows by its name. Started this way it is found wherever programs are looked for, with no full path and no digest to say which it is: what {by} starts for a profile is python, a server or a tool a Python project is started with ({string.Join(", ", Frameworks)}, pytest), another runtime known here, or a file of the copy.")
                : Problem(what, name, After(at + 1), shell);
        }
        switch (Kind(program))
        {
            case "node":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, Node);
                if (refused != null) return refused;
                if (at < arguments.Count && ManagerOf(arguments[at], executable) is { } manager)
                {
                    if (manager is "npx" or "pnpx") return No($"has node run {manager}, which fetches a program and starts it.");
                    if (at != 0) return No($"gives node options of its own before {manager}'s script. A package manager is started as node and that script, and what follows is the manager's.");
                    return Problem(what, manager, After(1), shell);
                }
                if (at < arguments.Count && ManagerScript.IsMatch(arguments[at].Replace('\\', '/')))
                    return No($"gives node a package manager's script that is not the one beside it (\"{Shown(arguments[at])}\"). It is taken as the manager when node is said by its full path and the script is in that node's own folder (…/node_modules/npm/bin/npm-cli.js, …/node_modules/corepack/dist/pnpm.js; where node is in a \"bin\" folder, under the \"lib\" folder beside it), or inside the copy.");
                // Under --test every argument that is no option is a file node itself runs, wherever it stands: each is one of the copy.
                if (arguments.Take(at).Contains("--test")) return Files(0, Node);
                return Runs(Node, without: ["--test", "--run"]);
            }
            case "python":
            {
                var from = program is "py" or "pyw" ? arguments.TakeWhile(a => PythonVersion.IsMatch(a)).Count() : 0;
                var (at, module, refused) = Options(what, program, arguments, from, Python);
                if (refused != null) return refused;
                return module != null ? Module(module, at) : Runs(Python, from);
            }
            case "pytest": return Files(0, Pytest, Test);
            case "framework":
                if (program is "flask" or "django-admin" && arguments.FirstOrDefault(a => a is "shell" or "dbshell" or "shell_plus") is { } prompt)
                    return No($"has {program} open a prompt that takes code (\"{prompt}\").");
                return Free(0);
            case "ruby": return Runs(Ruby);
            case "perl": return Runs(Perl);
            case "php": return Runs(Php, without: ["-S", "--server"]);
            case "java":
            {
                var (at, given, refused) = Options(what, program, arguments, 0, Java);
                if (refused != null || given != null || at >= arguments.Count) return refused ?? (given != null ? null : Runs(Java));
                // java takes a class written with "/" for the same class written with ".".
                var main = arguments[at].Replace('/', '.') is var dotted && (JavaOwn.IsMatch(dotted) || dotted is MavenMain or GradleMain) ? dotted : arguments[at];
                if (JavaOwn.IsMatch(main)) return No($"has java run \"{Shown(main)}\", which is a tool that comes with Java itself (a prompt that takes code, a server of files, a compiler), and not the program of the copy.");
                // A project's wrapper, started as the line its script runs: what follows the class is Maven's or Gradle's.
                if (main is MavenMain) return Problem(what, "mvn", After(at + 1), shell);
                if (main is GradleMain) return Problem(what, "gradle", After(at + 1), shell);
                return Positional(main);
            }
            case "mvn":
                for (var at = 0; at < arguments.Count; at++)
                {
                    var (next, _, refused) = Options(what, program, arguments, at, Maven);
                    if (refused != null) return refused;
                    at = next;
                    if (at >= arguments.Count) break;
                    var goal = arguments[at];
                    if (!MavenGoal.IsMatch(goal)) return No($"gives Maven \"{Shown(goal)}\", which is no phase and no goal of a plugin by its short name (package, verify, spring-boot:run). A plugin named with its group and version is fetched and run.");
                    if (MavenNever.IsMatch(goal)) return No($"has Maven do \"{Shown(goal)}\", which starts a program it is told, runs a script, fetches something by name, or sends what was built somewhere.");
                }
                return null;
            case "gradle":
                for (var at = 0; at < arguments.Count; at++)
                {
                    var (next, _, refused) = Options(what, program, arguments, at, Gradle);
                    if (refused != null) return refused;
                    at = next;
                    if (at >= arguments.Count) break;
                    if (!GradleTask.IsMatch(arguments[at])) return No($"gives Gradle \"{Shown(arguments[at])}\", which is no task's name.");
                }
                return null;
            case "julia": return Runs(Julia);
            case "rscript": return Runs(Rscript);
            case "other": return Runs(None);
            case "near":
                return Options(what, program, arguments, 0, None) is { Refused: { } unknown }
                    ? No($"gives {program} an option (\"{Shown(arguments.First(a => a.StartsWith('-')))}\"). {program} is named like a runtime and is none this knows by its name or its name with a version (node, node22, python3.12, java17…), so nothing here knows what its options do: it is given a file of the copy and nothing before it. ({unknown.Code})")
                    : Runs(None);
            case "msbuild": return Build(0, false);
            case "dotnet":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, DotnetHost);
                if (refused != null || at >= arguments.Count) return refused;
                var does = arguments[at];
                if (does == "exec")
                {
                    (at, _, refused) = Options(what, program, arguments, at + 1, DotnetHost);
                    if (refused != null) return refused;
                    if (at >= arguments.Count) return No("has dotnet exec nothing.");
                    return Assembly(arguments[at]);
                }
                if (does.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || does.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || does.IndexOfAny(['/', '\\', ':', '{', '.']) >= 0 || does.StartsWith('@')) return Assembly(does);
                if (does == "dev-certs")
                    return No("has dotnet change which certificates this computer keeps or trusts (dev-certs). That is done once, by the person, for the computer: it is no step of building or starting the application, and a profile that did it would change the machine for everything else on it.");
                if (does == "tool")
                {
                    if (at + 1 >= arguments.Count || arguments[at + 1] != "restore")
                        return No("has dotnet tool do something other than restore, which installs the tools the copy's own manifest names (.config/dotnet-tools.json). A tool named in the command is fetched, whatever it holds that day, and \"tool run\" starts one.");
                    (at, _, refused) = Options(what, program, arguments, at + 2, ToolRestore);
                    return refused ?? (at < arguments.Count ? No($"gives dotnet tool restore \"{Shown(arguments[at])}\", which it takes nothing like.") : null);
                }
                if (does == "ef")
                {
                    (at, _, refused) = Options(what, program, arguments, at + 1, Ef);
                    if (refused != null) return refused;
                    if (at + 1 >= arguments.Count || !EfDoes.Contains(arguments[at] + " " + arguments[at + 1]))
                        return No($"has dotnet ef do something that is not among what a profile has it do ({string.Join(", ", EfDoes)}). It is the tool the copy's own manifest names, and a script, a bundle or a migration it writes is none of them.");
                    for (at += 2; at < arguments.Count; at++)
                    {
                        (at, _, refused) = Options(what, program, arguments, at, Ef);
                        if (refused != null) return refused;
                        if (at > 0 && at <= arguments.Count && arguments[at - 1] == "--") return null;   // after "--": the application's own
                        if (at < arguments.Count && Wrong('w', arguments[at]) is { } wrong) return No($"gives dotnet ef \"{Shown(arguments[at])}\", which {wrong} (a migration is said by its name).");
                    }
                    return null;
                }
                if (does == "format")
                {
                    // Only to say whether the code is written as the project asks: without that it writes the copy's files over.
                    if (!arguments.Skip(at + 1).Contains("--verify-no-changes")) return No("has dotnet format write the copy's files over. A profile has it say whether they are as the project asks (--verify-no-changes), and change nothing.");
                    return Files(at + 1, Format);
                }
                if (!DotnetDoes.Contains(does))
                    return No($"has dotnet do \"{Shown(does)}\", which is not among what a profile has it do ({string.Join(", ", DotnetDoes)}, tool restore, ef database update, or run an assembly of the copy): a tool that is fetched, an interpreter that takes code and a command of someone else's are none of them.");
                if (does != "watch") return Build(at + 1, does is "run" or "test");
                (at, _, refused) = Options(what, program, arguments, at + 1, DotnetWatch);
                if (refused != null) return refused;
                if (at < arguments.Count && arguments[at - 1] != "--" && arguments[at] is not ("run" or "test" or "build")) return No($"has dotnet watch do \"{Shown(arguments[at])}\" (run, test or build is what it does).");
                return Build(at < arguments.Count && arguments[at - 1] != "--" ? at + 1 : at, true);
            }
            case "git":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, Git);
                if (refused != null || at >= arguments.Count) return refused;
                if (!GitDoes.Contains(arguments[at])) return No($"has git do \"{Shown(arguments[at])}\", which is not among what a profile has it do ({string.Join(", ", GitDoes)}): it only reads.");
                foreach (var given in arguments.Skip(at + 1))
                {
                    // git takes "--outp=x" for "--output=x": any beginning of one of them, and anything that begins as one. ("--text" is an option of its own.)
                    if (given.StartsWith("--", StringComparison.Ordinal) && given[2..].Split('=')[0] is { Length: > 0 } option && option != "text"
                        && GitNever.Any(never => never.StartsWith(option, StringComparison.Ordinal) || option.StartsWith(never, StringComparison.Ordinal)))
                        return No($"gives git \"{Shown(given)}\", by which it starts another program, writes somewhere, or reads files that are in no repository (any beginning of such an option is taken by git for the whole of it).");
                    if (Elsewhere(given) || AppCommand.Device(given)) return Away(given);
                }
                return null;
            }
            case "deno":
            {
                if (arguments.Count == 0) return No("gives deno nothing to run: it would stop and wait at a prompt.");
                var does = DenoDoes.Contains(arguments[0]) ? arguments[0] : arguments[0].StartsWith('-') || arguments[0].IndexOfAny(['.', '/', '\\', ':']) >= 0 ? "" : null;
                if (does == null) return No($"has deno do \"{Shown(arguments[0])}\", which is not among what a profile has it do ({string.Join(", ", DenoDoes)}).");
                var (at, _, refused) = Options(what, program, arguments, does.Length > 0 ? 1 : 0, Deno);
                if (refused != null) return refused;
                if (at >= arguments.Count) return does is "run" or "serve" or "" ? No("gives deno no file to run.") : null;
                // A task is the copy's own, by its name; anything else is given a file of the copy.
                return does == "task" ? Named(arguments[at]) : Positional(arguments[at]);
            }
            case "bun":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, Bun);
                if (refused != null) return refused;
                if (at >= arguments.Count) return No("gives bun nothing to run.");
                var does = arguments[at];
                if (does is "install" or "i" or "ci") return Installs(at + 1, BunInstall);
                if (does is not ("run" or "test")) return Script.IsMatch(does) || does.IndexOfAny(['/', '\\']) >= 0 ? Positional(does) : No($"has bun do \"{Shown(does)}\", which is not among what a profile has it do (run, test, install, or a file of the copy). A script of the copy is run as \"bun run NAME\".");
                (at, _, refused) = Options(what, program, arguments, at + 1, Bun);
                if (refused != null) return refused;
                if (at >= arguments.Count) return does == "test" ? null : No("has bun run nothing.");
                // What stands after the script's name is bun's own up to "--": "bun run dev --cwd elsewhere" is bun told where to run.
                return (does == "test" ? Positional(arguments[at]) : Named(arguments[at])) ?? Rest(at + 1, Bun);
            }
            case "npm" or "pnpm" or "yarn": return Manages(0);
            case "corepack":
                if (arguments.Count > 0 && arguments[0] is "pnpm" or "yarn" or "npm") return Problem(what, arguments[0], After(1), shell);
                return No("has corepack do something other than start pnpm, yarn or npm (\"corepack pnpm install\"). Its own commands (enable, prepare, use, up) change this computer or fetch a manager, and pnpx, npx and yarn dlx fetch a program and start it.");
            case "pip":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, Pip);
                if (refused != null || at >= arguments.Count) return refused;
                if (arguments[at] != "install") return No($"has pip do \"{Shown(arguments[at])}\" (install, from the copy's own files, is what a profile has it do).");
                for (at++; at < arguments.Count; at++)
                {
                    (at, _, refused) = Options(what, program, arguments, at, Pip);
                    if (refused != null) return refused;
                    if (at < arguments.Count && Wrong('E', arguments[at]) is { } wrong) return No($"gives pip \"{Shown(arguments[at])}\", which {wrong}.");
                }
                return null;
            }
            case "uv":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, Uv);
                if (refused != null) return refused;
                var does = at < arguments.Count ? arguments[at] : "";
                if (does == "pip")
                    return at + 1 < arguments.Count && arguments[at + 1] == "install" ? Problem(what, "pip", After(at + 1), shell)
                        // "uv pip sync FILE": exactly what the copy's own file says.
                        : at + 2 < arguments.Count && arguments[at + 1] == "sync" ? Files(at + 2, Pip)
                        : No("has uv pip do something other than install or sync, from the copy's own files.");
                if (does is not ("sync" or "run" or "venv")) return No("has uv do something other than sync, venv, pip install from the copy's own files, or run a program of the project. What fetches a tool and starts it (uvx, uv tool run, uv run --with) is none of them.");
                (at, _, refused) = Options(what, program, arguments, at + 1, Uv);
                if (refused != null) return refused;
                if (does == "sync") return at < arguments.Count ? No($"gives uv sync \"{Shown(arguments[at])}\".") : null;
                if (does == "venv") return at >= arguments.Count ? null : at + 1 < arguments.Count ? No("gives uv venv more than the folder to make it in.") : Positional(arguments[at]);
                return Inner(at, "uv run");
            }
            case "poetry":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, Poetry);
                if (refused != null) return refused;
                var does = at < arguments.Count ? arguments[at] : "";
                if (does == "run") return Inner(at + 1, "poetry run");
                if (does is not ("install" or "sync" or "check")) return No("has poetry do something other than install or sync (what the copy's own files say), check, or run a program of the project. Adding a package, a shell, and poetry's own settings and plugins are none of them.");
                (at, _, refused) = Options(what, program, arguments, at + 1, Poetry);
                return refused ?? (at < arguments.Count ? No($"gives poetry {does} \"{Shown(arguments[at])}\".") : null);
            }
            case "pipenv":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, Pipenv);
                if (refused != null) return refused;
                var does = at < arguments.Count ? arguments[at] : "";
                if (does == "run") return Inner(at + 1, "pipenv run");
                if (does is not ("install" or "sync")) return No("has pipenv do something other than install or sync (what the copy's own files say), or run a program of the project.");
                (at, _, refused) = Options(what, program, arguments, at + 1, Pipenv);
                return refused ?? (at < arguments.Count ? No($"names something for pipenv to fetch and install (\"{Shown(arguments[at])}\"). What is installed for a profile is what the copy's own files say, and nothing more.") : null);
            }
            case "conda":
            {
                if (arguments.Count == 0 || arguments[0] != "run") return No($"has {program} do something other than run a program of the project in an environment (\"{program} run -n NAME …\"). Making an environment, installing into one and its own settings are none of what a profile has it do.");
                var (at, _, refused) = Options(what, program, arguments, 1, Conda);
                return refused ?? Inner(at, program + " run");
            }
            case "cargo":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, Cargo);
                if (refused != null) return refused;
                if (at >= arguments.Count) return No("gives cargo nothing to do.");
                if (!CargoDoes.Contains(arguments[at])) return No($"has cargo do \"{Shown(arguments[at])}\", which is not among what a profile has it do ({string.Join(", ", CargoDoes)}).");
                for (at++; at < arguments.Count; at++)
                {
                    (at, _, refused) = Options(what, program, arguments, at, Cargo);
                    if (refused != null) return refused;
                    if (at > 0 && at <= arguments.Count && arguments[at - 1] == "--") return null;   // after "--": the program's own
                    if (at < arguments.Count && Wrong('t', arguments[at]) is { } wrong) return No($"gives cargo \"{Shown(arguments[at])}\", which {wrong}.");
                }
                return null;
            }
            case "go":
            {
                var (at, _, refused) = Options(what, program, arguments, 0, Go);
                if (refused != null) return refused;
                if (at >= arguments.Count) return No("gives go nothing to do.");
                var does = arguments[at];
                if (!GoDoes.Contains(does)) return No($"has go do \"{Shown(does)}\", which is not among what a profile has it do ({string.Join(", ", GoDoes)}).");
                if (does is "version") return null;
                if (does == "mod" && (at + 1 >= arguments.Count || !GoMod.Contains(arguments[++at]))) return No($"has go mod do something other than {string.Join(", ", GoMod)}.");
                if (does == "work" && (at + 1 >= arguments.Count || !GoWork.Contains(arguments[++at]))) return No($"has go work do something other than {string.Join(", ", GoWork)}.");
                for (at++; at < arguments.Count; at++)
                {
                    (at, _, refused) = Options(what, program, arguments, at, Go);
                    if (refused != null) return refused;
                    if (at >= arguments.Count) break;
                    var package = arguments[at];
                    // What is run is the copy's own: a package named with a version is fetched.
                    if (package.Contains('@')) return No($"has go run something fetched from somewhere (\"{Shown(package)}\"). A profile starts a program with the files of the copy.");
                    if (!Inside(package)) return Outside(what, program, package);
                    // After what "go run" is given to run, the rest is the program's own.
                    if (does == "run") break;
                }
                return null;
            }
            default: return null;
        }

        // What is run by a name the copy gives it (a script of package.json, a task): a name, or a file of the copy.
        AppRefusal? Named(string name) =>
            name.StartsWith('@') || name.StartsWith('-') ? No($"has {program} run \"{Shown(name)}\", which is no script's name.")
            : ScriptName.IsMatch(name) && !Schemes.Contains(name[..name.IndexOf(':')].ToLowerInvariant()) ? null
            : Positional(name);

        // A test as pytest is told it: a file or a folder of the copy, with "::" and the test's name after it or not.
        static string Test(string given) => given.IndexOf("::", StringComparison.Ordinal) is > 0 and var at ? given[..at] : given;

        // npm, pnpm and yarn: the manager's own options wherever they stand up to "--", each on its list and a folder inside the copy; then what it does.
        AppRefusal? Manages(int from)
        {
            var (table, install) = program switch { "npm" => (Npm, NpmInstall), "pnpm" => (Pnpm, PnpmInstall), _ => (Yarn, YarnInstall) };
            // pnpm and yarn hand whatever stands after a script's name on to the script; npm reads it as its own up to "--".
            var hands = program != "npm";
            var (at, _, refused) = Options(what, program, arguments, from, table);
            if (refused != null) return refused;
            if (at > from && arguments[at - 1] == "--") return No($"has \"--\" before {program} is told what to do.");
            if (at >= arguments.Count) return program == "yarn" && from == 0 ? null : No($"gives {program} nothing to do.");
            var does = arguments[at];
            if (does is "install" or "i" or "ci") return Installs(at + 1, install);
            if (does is "start" or "test" or "t" or "stop" or "restart") return Rest(at + 1, table, hands);
            if (does is "run" or "run-script")
            {
                var began = at + 1;
                (at, _, refused) = Options(what, program, arguments, began, table);
                if (refused != null) return refused;
                if (at >= arguments.Count || at > began && arguments[at - 1] == "--") return No($"has {program} run nothing.");
                return ScriptNamed(arguments[at]) ?? Rest(at + 1, table, hands);
            }
            if (program == "yarn" && does == "workspace")
            {
                if (at + 2 >= arguments.Count) return No("has yarn workspace name no workspace, or nothing to do in it.");
                return Wrong('k', arguments[at + 1]) is { } wrong ? No($"gives yarn workspace \"{Shown(arguments[at + 1])}\", which {wrong}.") : Manages(at + 2);
            }
            // pnpm and yarn run a script of the copy by its bare name: any word that is none of their own commands.
            if (program != "npm" && !ManagerOwn.Contains(does)) return ScriptNamed(does) ?? Rest(at + 1, table, hands);
            return No($"has {program} do \"{Shown(does)}\", which is not among what a profile has it do (run NAME, start, test, install, ci{(program == "npm" ? "" : ", or a script of the copy by its name")}). What fetches a program and starts it, and what changes which packages are installed, is none of them{(program == "npm" ? $", and a script of the copy is run as \"{program} run NAME\"" : "")}.");

            // A script of package.json by its name: nothing that is a path, an address or a line for a shell.
            AppRefusal? ScriptNamed(string name) =>
                PlainScript.IsMatch(name) && !(name.IndexOf(':') is > 0 and var colon && Schemes.Contains(name[..colon].ToLowerInvariant())) ? null
                : No($"has {program} run \"{Shown(name)}\", which is no script's name as package.json writes one (letters, digits, \"-\", \"_\", \".\" and \":\").");
        }

        // What "python -m" runs: a module of the copy or of what the project is built with, and for the few that come with Python and are of use to a profile, their own rules.
        AppRefusal? Module(string module, int at)
        {
            var name = module.ToLowerInvariant();   // a module is found as a file, and Windows finds "IPython" under "ipython"
            switch (name)
            {
                case "pip": return Problem(what, "pip", After(at), shell);
                case "uv": return Problem(what, "uv", After(at), shell);
                case "pytest" or "py.test": return Files(at, Pytest, Test);
                case "venv" or "virtualenv": return at >= arguments.Count ? No("has python make an environment and names no folder for it.") : Files(at, Venv);
                case "unittest":
                    for (; at < arguments.Count; at++)
                    {
                        var (next, _, refused) = Options(what, program, arguments, at, Unittest);
                        if (refused != null) return refused;
                        at = next;
                        if (at < arguments.Count && Elsewhere(arguments[at])) return Away(arguments[at]);
                    }
                    return null;
                case "http.server":
                    for (var ports = 0; at < arguments.Count; at++)
                    {
                        var (next, _, refused) = Options(what, program, arguments, at, HttpServer);
                        if (refused != null) return refused;
                        at = next;
                        if (at < arguments.Count && (++ports > 1 || Wrong('n', arguments[at]) != null && arguments[at] != "{" + AppPlaceholder.Port + "}"))
                            return No($"gives python's file server \"{Shown(arguments[at])}\", where it takes a port and nothing more.");
                    }
                    return null;
            }
            var root = name.Split('.')[0];
            if (PythonNever.Contains(root) || root is "http" or "pip" or "uv" or "venv" or "virtualenv" or "pytest" or "_pytest" or "unittest")
                return No($"has python run the module \"{Shown(module)}\", which comes with Python or is a tool of its own and runs code from its arguments, stops at a prompt, fetches, or reads and writes wherever it is told. A profile names a module of the copy or of what the project is started with (uvicorn, gunicorn, flask, django), pytest, unittest, venv, http.server, or pip install from the copy's own files.");
            if (root is "django" or "flask" && arguments.Skip(at).FirstOrDefault(a => a is "shell" or "dbshell" or "shell_plus") is { } prompt)
                return No($"has {root} open a prompt that takes code (\"{prompt}\").");
            // "coverage run -m MODULE": the module it runs is held to what python itself would be held to.
            if (root == "coverage" && After(at) is var rest && rest.IndexOf("-m") is >= 0 and var m && m + 1 < rest.Count) return Module(rest[m + 1], at + m + 2);
            return Free(at);
        }

        // What a package manager installs for a profile is what the copy's own files say: no package is named.
        AppRefusal? Installs(int from, Table install)
        {
            var (at, _, refused) = Options(what, program, arguments, from, install);
            return refused ?? (at < arguments.Count ? No($"names something for {program} to fetch and install (\"{Shown(arguments[at])}\"). What is installed for a profile is what the copy's own files say, and nothing more.") : null);
        }

        // The assembly dotnet is given to run: a file of the copy, and no shell's.
        AppRefusal? Assembly(string given)
        {
            if (Positional(given) is { } refused) return refused;
            var name = given[(given.LastIndexOfAny(['/', '\\']) + 1)..];
            return name.LastIndexOf('.') is > 0 and var dot && shell(name[..dot]) ? new AppRefusal(AppRefused.Shell, $"{what} would start a shell by its assembly (\"{Shown(given)}\"), which runs whatever it is given. A profile names the program itself.") : null;
        }

        // dotnet's build commands, and msbuild: every argument up to "--" is an allowed option or a file of the copy.
        AppRefusal? Build(int from, bool own)
        {
            for (var at = from; at < arguments.Count; at++)
            {
                var (next, _, refused) = Options(what, program, arguments, at, Sdk, slash: true);
                if (refused != null) return refused;
                at = next;
                if (at >= arguments.Count) return null;
                if (at > from && arguments[at - 1] == "--") return own ? null : No("has \"--\" where the build takes nothing after it.");
                if (Positional(arguments[at]) is { } outside) return outside;
            }
            return null;
        }
    }
}
