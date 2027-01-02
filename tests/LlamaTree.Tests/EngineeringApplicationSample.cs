using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LlamaTree.Teams.Engineering;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace LlamaTree.Tests;

/// <summary>
/// A test that builds and runs the booking sample: skipped, saying so, where dotnet or git isn't there to do it, or
/// where it is Windows' alone. And skipped while it runs, saying so, where the sample couldn't be built for want of
/// packages that can't be fetched (<see cref="BookingSampleUnavailableException"/>): the runner has no skip of its
/// own for a test that has started, so the test is run as a case that reports that one exception as a skip.
/// </summary>
[XunitTestCaseDiscoverer("LlamaTree.Tests.BookingSampleFactDiscoverer", "LlamaTree.Tests")]
public sealed class BookingSampleFactAttribute : FactAttribute
{
    public BookingSampleFactAttribute(bool windows = false) => Skip = BookingSample.Missing(windows);
}

/// <inheritdoc cref="BookingSampleFactAttribute"/>
[XunitTestCaseDiscoverer("LlamaTree.Tests.BookingSampleTheoryDiscoverer", "LlamaTree.Tests")]
public sealed class BookingSampleTheoryAttribute : TheoryAttribute
{
    public BookingSampleTheoryAttribute() => Skip = BookingSample.Missing(windows: false);
}

public sealed class BookingSampleFactDiscoverer(IMessageSink diagnostics) : IXunitTestCaseDiscoverer
{
    public IEnumerable<IXunitTestCase> Discover(ITestFrameworkDiscoveryOptions options, ITestMethod method, IAttributeInfo fact) =>
        [new BookingSampleTestCase(diagnostics, options.MethodDisplayOrDefault(), options.MethodDisplayOptionsOrDefault(), method)];
}

public sealed class BookingSampleTheoryDiscoverer(IMessageSink diagnostics) : TheoryDiscoverer(diagnostics)
{
    protected override IEnumerable<IXunitTestCase> CreateTestCasesForDataRow(ITestFrameworkDiscoveryOptions options, ITestMethod method, IAttributeInfo theory, object[] row) =>
        [new BookingSampleTestCase(DiagnosticMessageSink, options.MethodDisplayOrDefault(), options.MethodDisplayOptionsOrDefault(), method, row)];

    protected override IEnumerable<IXunitTestCase> CreateTestCasesForTheory(ITestFrameworkDiscoveryOptions options, ITestMethod method, IAttributeInfo theory) =>
        [new BookingSampleTheoryTestCase(DiagnosticMessageSink, options.MethodDisplayOrDefault(), options.MethodDisplayOptionsOrDefault(), method)];
}

/// <summary>A test of the sample, or one row of one: run as any other, with the sample being unavailable reported as a skip.</summary>
public sealed class BookingSampleTestCase : XunitTestCase
{
    [Obsolete("For the runner, which makes one to read a kept test case into.", error: true)]
    public BookingSampleTestCase() { }

    public BookingSampleTestCase(IMessageSink diagnostics, TestMethodDisplay display, TestMethodDisplayOptions displayOptions, ITestMethod method, object[]? arguments = null)
        : base(diagnostics, display, displayOptions, method, arguments) { }

    public override Task<RunSummary> RunAsync(IMessageSink diagnostics, IMessageBus bus, object[] constructorArguments, ExceptionAggregator aggregator, CancellationTokenSource cancellation) =>
        BookingSampleSkips.RunAsync(bus, skips => base.RunAsync(diagnostics, skips, constructorArguments, aggregator, cancellation));
}

/// <summary>The same for a theory whose rows are only known when it runs.</summary>
public sealed class BookingSampleTheoryTestCase : XunitTheoryTestCase
{
    [Obsolete("For the runner, which makes one to read a kept test case into.", error: true)]
    public BookingSampleTheoryTestCase() { }

    public BookingSampleTheoryTestCase(IMessageSink diagnostics, TestMethodDisplay display, TestMethodDisplayOptions displayOptions, ITestMethod method)
        : base(diagnostics, display, displayOptions, method) { }

    public override Task<RunSummary> RunAsync(IMessageSink diagnostics, IMessageBus bus, object[] constructorArguments, ExceptionAggregator aggregator, CancellationTokenSource cancellation) =>
        BookingSampleSkips.RunAsync(bus, skips => base.RunAsync(diagnostics, skips, constructorArguments, aggregator, cancellation));
}

/// <summary>
/// What a test of the sample says of itself, passed on as said but for one thing: a failure whose exception is
/// <see cref="BookingSampleUnavailableException"/>, and nothing else, is passed on as the test skipped, with the
/// exception's words as the reason. Every other failure is a failure.
/// </summary>
internal sealed class BookingSampleSkips(IMessageBus inner) : IMessageBus
{
    public int Skipped { get; private set; }

    public static async Task<RunSummary> RunAsync(IMessageBus bus, Func<IMessageBus, Task<RunSummary>> run)
    {
        var skips = new BookingSampleSkips(bus);
        var summary = await run(skips);
        summary.Failed -= skips.Skipped;
        summary.Skipped += skips.Skipped;
        return summary;
    }

    /// <summary>Whether a failure is the sample being unavailable: the one exception thrown, by its type's whole name.</summary>
    internal static bool Unavailable(IReadOnlyList<string?> exceptionTypes) => exceptionTypes.Count == 1 && exceptionTypes[0] == typeof(BookingSampleUnavailableException).FullName;

    public bool QueueMessage(IMessageSinkMessage message)
    {
        if (message is not ITestFailed failed || !Unavailable(failed.ExceptionTypes)) return inner.QueueMessage(message);
        Skipped++;
        return inner.QueueMessage(new TestSkipped(failed.Test, failed.Messages[0]));
    }

    public void Dispose() { }
}

/// <summary>
/// What one request to the service came to: its status, the code its reply gave (if any), how many bookings were
/// there when asked again, and, where the reply gave a booking's id, how many of those have that id.
/// </summary>
public sealed record BookingSeen(int Status, string? Code, int Count, int? Found = null);

/// <summary>
/// The sample can't be built here for a reason that isn't the sample's: the packages its tests need aren't on this
/// computer and where they come from can't be reached. The test that meets this is skipped, saying so
/// (<see cref="BookingSampleSkips"/>); it has not passed.
/// </summary>
public sealed class BookingSampleUnavailableException(string detail) : Exception(BookingSampleUnavailableException.Reason)
{
    /// <summary>The reason every test skipped for this gives, word for word, so that a run can be asked how many there were.</summary>
    public const string Reason = "sample not built: packages unreachable";

    /// <summary>What NuGet wrote of the source it couldn't reach.</summary>
    public string Detail => detail;
}

/// <summary>
/// The expected answers (tests/fixtures/booking/expected/truth-table.json): what every build has to do for each case,
/// and what each variant is known to do instead. Nothing in the sample reads it.
/// </summary>
internal sealed class BookingTruth
{
    public sealed record Case(string Id, string Start, string End, BookingSeen Expect);

    public IReadOnlyList<Case> Cases { get; }

    /// <summary>For each variant, the cases it is known to answer wrongly and what it answers.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, BookingSeen>> Observed { get; }

    public JsonElement Root { get; }

    private BookingTruth(JsonElement root)
    {
        static BookingSeen Seen(JsonElement e) => new(e.GetProperty("status").GetInt32(), e.GetProperty("code").GetString(), e.GetProperty("count").GetInt32(), e.TryGetProperty("found", out var found) ? found.GetInt32() : null);
        Root = root;
        Cases = [.. root.GetProperty("cases").EnumerateArray().Select(c => new Case(c.GetProperty("id").GetString()!, c.GetProperty("start").GetString()!, c.GetProperty("end").GetString()!, Seen(c.GetProperty("expect"))))];
        Observed = root.GetProperty("variants").EnumerateArray().ToDictionary(v => v.GetProperty("name").GetString()!,
            v => (IReadOnlyDictionary<string, BookingSeen>)v.GetProperty("observed").EnumerateObject().ToDictionary(o => o.Name, o => Seen(o.Value)));
    }

    public static string File => Path.Combine(BookingSample.Folder(), "expected", "truth-table.json");

    public static BookingTruth Read()
    {
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(File));
        return new BookingTruth(doc.RootElement.Clone());
    }

    /// <summary>The commit each variant is, as it is on every machine.</summary>
    public IReadOnlyDictionary<string, string> Commits => Root.GetProperty("commits").EnumerateObject().ToDictionary(c => c.Name, c => c.Value.GetString()!);

    public Case Of(string id) => Cases.Single(c => c.Id == id);

    /// <summary>What <paramref name="variant"/> answers for a case: what is expected of every build, unless it is known to answer otherwise.</summary>
    public BookingSeen Known(string variant, string id) => Observed[variant].GetValueOrDefault(id) ?? Of(id).Expect;
}

/// <summary>
/// The booking sample (tests/fixtures/booking) as a repository made for the tests and thrown away after them: the
/// sample's files are the starting commit, and each variant's files are laid over it and committed on a branch of its
/// own. A variant is checked out into a folder of its own, built there by the SDK, and its service started for real.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>base, on main: the starting commit, which accepts a booking inside another.</item>
/// <item>tests-only, on candidate/tests-only: main with only its tests changed.</item>
/// <item>correction, on candidate/correction: main with the rule put right.</item>
/// <item>target-moved, on target/moved: main with a second change, as the branch a correction is to land on moves.</item>
/// <item>combined, on combined: candidate/correction merged into target/moved, which git does without a conflict.</item>
/// <item>message-only, on candidate/message-only: the correction with a fault that stores what it refuses.</item>
/// <item>stored-twice, on candidate/stored-twice: the correction with a fault that keeps a booking it accepts twice over.</item>
/// <item>stored-nothing, on candidate/stored-nothing: the correction with a fault that says a booking is made and keeps none.</item>
/// </list>
/// The commits are the same on every machine: the files are written with one kind of line ending, by one author, at one time.
/// </remarks>
public sealed class BookingSample : IDisposable
{
    public const string Seed = "one-booking-0900-1200-utc";

    public static readonly IReadOnlyDictionary<string, string> Branches = new Dictionary<string, string>
    {
        ["base"] = "main", ["tests-only"] = "candidate/tests-only", ["correction"] = "candidate/correction",
        ["target-moved"] = "target/moved", ["combined"] = "combined", ["message-only"] = "candidate/message-only",
        ["stored-twice"] = "candidate/stored-twice", ["stored-nothing"] = "candidate/stored-nothing",
    };

    /// <summary>
    /// For every build here: in one process. A build of several projects otherwise starts others that stay when it
    /// has ended, holding its output open, and its end is waited for until they go.
    /// </summary>
    internal static readonly string[] OneNode = ["-m:1", "-nodeReuse:false"];

    /// <summary>tests/fixtures/booking in this checkout.</summary>
    internal static string Folder([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "fixtures", "booking"));

    /// <summary>Why a test of the sample can't run here, or null.</summary>
    internal static string? Missing(bool windows) =>
        windows && !OperatingSystem.IsWindows() ? "Windows only: the desktop client is a Windows program"
        : Tools.Find("dotnet") == null ? "dotnet isn't on the path, and this test builds and runs the booking sample with it"
        : Tools.Find("git") == null ? "git isn't on the path, and this test makes the booking sample's repository with it"
        : null;

    private readonly TempFolder root = new();
    private readonly IReadOnlyDictionary<string, string>? parent;

    public BookingSample() { }

    /// <summary>The same, with <paramref name="parent"/> as the environment this was started in, in place of this process's own: what git is started from.</summary>
    internal BookingSample(IReadOnlyDictionary<string, string> parent) => this.parent = parent;
    private readonly SemaphoreSlim one = new(1, 1);
    private readonly Dictionary<string, string> folders = [];
    private readonly HashSet<string> built = [];
    private readonly List<BookingService> started = [];
    private bool made;
    private int stores;

    /// <summary>The repository: every variant is a branch of it (<see cref="Branches"/>).</summary>
    public string Repo => Path.Combine(root.Path, "repo");

    /// <summary>The folder everything here is made under, the repository beside the checkouts and the stores.</summary>
    public string Root => root.Path;

    /// <summary>
    /// git in the repository, and nowhere else: as the one author at the one time, so that a commit's id is the same
    /// wherever it is made, and with nothing of the person's or of whatever started the tests. See <see cref="GitStart"/>.
    /// </summary>
    public string Git(params string[] arguments)
    {
        using var p = Process.Start(GitStart(arguments))!;
        var (output, error) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error.Result}");
        return output.Result.Trim();
    }

    /// <summary>
    /// How git is started here. It is told the repository by name (-C), and that is a folder under this sample's own
    /// temporary folder or nothing is started. No variable that begins GIT_ is passed on: started from a git hook,
    /// GIT_DIR, GIT_WORK_TREE and GIT_INDEX_FILE name the hook's repository, and git would commit there whatever folder
    /// it was started in (the same variables <see cref="LlamaTree.Git.GitService.RepositoryVariables"/> lists, and
    /// every other of git's). The person's settings and the system's are an empty file, hooks are an empty folder, and
    /// what would change a commit's id or run a program is given here.
    /// </summary>
    internal ProcessStartInfo GitStart(params string[] arguments)
    {
        var (top, repo) = (Path.TrimEndingDirectorySeparator(Path.GetFullPath(root.Path)), Path.GetFullPath(Repo));
        if (!repo.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !Directory.Exists(top))
            throw new InvalidOperationException($"{repo} isn't under this sample's own folder, {top}: git isn't started.");
        var (none, hooks) = (Path.Combine(top, "git-empty-config"), Path.Combine(top, "git-no-hooks"));
        Directory.CreateDirectory(repo);
        Directory.CreateDirectory(hooks);
        if (!File.Exists(none)) File.WriteAllText(none, "");

        var psi = new ProcessStartInfo("git") { WorkingDirectory = top, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        if (parent != null)
        {
            psi.Environment.Clear();
            foreach (var (name, value) in parent) psi.Environment[name] = value;
        }
        foreach (var name in psi.Environment.Keys.Where(n => n.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList()) psi.Environment.Remove(name);
        foreach (var who in new[] { "AUTHOR", "COMMITTER" })
        {
            psi.Environment[$"GIT_{who}_NAME"] = "Booking Sample";
            psi.Environment[$"GIT_{who}_EMAIL"] = "sample@example.invalid";
            psi.Environment[$"GIT_{who}_DATE"] = "2030-01-01T00:00:00+00:00";
        }
        (psi.Environment["GIT_CONFIG_GLOBAL"], psi.Environment["GIT_CONFIG_SYSTEM"], psi.Environment["GIT_CONFIG_NOSYSTEM"]) = (none, none, "1");
        (psi.Environment["GIT_CEILING_DIRECTORIES"], psi.Environment["GIT_TERMINAL_PROMPT"], psi.Environment["GIT_OPTIONAL_LOCKS"]) = (top, "0", "0");

        string[] settings =
        [
            "core.hooksPath=" + hooks, "core.autocrlf=false", "core.safecrlf=false", "core.fileMode=false", "core.excludesFile=", "core.attributesFile=", "core.fsmonitor=false",
            "init.defaultBranch=main", "init.templateDir=", "commit.gpgsign=false", "tag.gpgsign=false", "merge.log=false", "merge.ff=false",
            "i18n.commitEncoding=UTF-8", "i18n.logOutputEncoding=UTF-8", "gc.auto=0", "advice.detachedHead=false",
        ];
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(repo);
        foreach (var setting in settings)
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(setting);
        }
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>Makes the repository, once: the sample as main, and a branch for each variant.</summary>
    public async Task MakeAsync()
    {
        await one.WaitAsync();
        try
        {
            if (made) return;
            Git("init", "-q", "--template=", "--object-format=sha1", "-b", "main");

            Lay("sample");
            Commit("Bookings: a service, a page, a window and their tests");
            Branch("candidate/tests-only", "main", "tests-only", "Bookings: a test for a booking inside another");
            Branch("candidate/correction", "main", "correction", "Bookings: a booking that shares any time with another is refused");
            Branch("candidate/message-only", "candidate/correction", "message-only", "Bookings: the booking is written before the others are asked");
            Branch("candidate/stored-twice", "candidate/correction", "stored-twice", "Bookings: a booking is written as it is made and as it is kept");
            Branch("candidate/stored-nothing", "candidate/correction", "stored-nothing", "Bookings: a booking is answered before it is written");
            Branch("target/moved", "main", "target-moved", "Bookings: only the bookings that start at or after the new one are asked");
            Git("checkout", "-q", "-b", "combined", "target/moved");
            Git("merge", "-q", "--no-ff", "-m", "Merge candidate/correction into target/moved", "candidate/correction");   // a conflict would end this with an error
            Git("checkout", "-q", "main");
            made = true;
        }
        finally
        {
            one.Release();
        }

        void Branch(string name, string from, string variant, string message)
        {
            Git("checkout", "-q", "-b", name, from);
            Lay(Path.Combine("variants", variant));
            Commit(message);
        }
        void Commit(string message)
        {
            Git("add", "-A");
            Git("commit", "-q", "-m", message);
        }
        // The files of one folder of the fixture, written over the repository's: with "\n" for every line ending, whatever this checkout has.
        void Lay(string part)
        {
            var from = Path.Combine(Folder(), part);
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(from, file);
                if (relative.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj")) continue;   // a build someone made by hand in the fixture's folder
                var to = Path.Combine(Repo, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.WriteAllText(to, File.ReadAllText(file).Replace("\r\n", "\n"), new UTF8Encoding(false));
            }
        }
    }

    /// <summary>The commit a variant is, by its whole id.</summary>
    public async Task<string> CommitAsync(string variant)
    {
        await MakeAsync();
        return Git("rev-parse", Branches[variant]);
    }

    /// <summary>A variant's files, checked out at its commit into a folder of their own called <paramref name="name"/> (the variant's own name when not given). Nothing is built.</summary>
    public async Task<string> CheckoutAsync(string variant, string? name = null)
    {
        var commit = await CommitAsync(variant);
        await one.WaitAsync();
        try
        {
            if (folders.TryGetValue(name ?? variant, out var there)) return there;
            var folder = Path.Combine(root.Path, "checkouts", name ?? variant);
            if (Path.GetFileName(folder) != (name ?? variant) || Path.GetFileName(folder) is "." or "..") throw new ArgumentException($"{name} isn't a name for a folder of this sample's own.");
            Git("worktree", "add", "-q", "--detach", folder, commit);
            return folders[name ?? variant] = folder;
        }
        finally
        {
            one.Release();
        }
    }

    /// <summary>A variant's checkout with its service and its tests built (Booking.slnx), once. The folder is returned.</summary>
    public async Task<string> BuildAsync(string variant)
    {
        var folder = await CheckoutAsync(variant);
        await one.WaitAsync();
        try
        {
            if (built.Contains(variant)) return folder;
            await BuildFolderAsync(folder, $"The {variant} variant");
            built.Add(variant);
            return folder;
        }
        finally
        {
            one.Release();
        }
    }

    /// <summary>Given to every build of the sample after its own arguments: for a test to say where packages come from.</summary>
    internal string[] BuildArguments { get; init; } = [];

    /// <summary>Added to what every build of the sample is started with: for the same test to say how often NuGet tries.</summary>
    internal IReadOnlyDictionary<string, string>? BuildEnvironment { get; init; }

    /// <summary>
    /// Builds Booking.slnx in <paramref name="folder"/>. A build that fails is a failure, with what it wrote, but for
    /// one: where the packages aren't on this computer and their source couldn't be reached (<see cref="Unreachable"/>),
    /// the test is skipped, saying that.
    /// </summary>
    internal async Task BuildFolderAsync(string folder, string what)
    {
        var ran = await KeptProcess.RunAsync("dotnet", ["build", "Booking.slnx", "-nologo", "-v:q", .. OneNode, .. BuildArguments], folder, BuildEnvironment, 300);
        if (ran.ExitCode != 0 && !ran.TimedOut && Unreachable(ran.Output))
            throw new BookingSampleUnavailableException(ran.Output.Split('\n').First(l => l.Contains("NU1301")).Trim());
        Assert.True(ran.ExitCode == 0, $"{what} didn't build:\n{ran.Output}");
    }

    /// <summary>
    /// Whether a failed build's output says NuGet couldn't reach a source of packages (its error NU1301), and says
    /// nothing else went wrong: no error of the compiler's or of the build's own.
    /// </summary>
    internal static bool Unreachable(string output)
    {
        var errors = System.Text.RegularExpressions.Regex.Matches(output, @"\berror\s+([A-Z]+\d+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        return errors.Contains("NU1301") && errors.All(e => e.StartsWith("NU", StringComparison.Ordinal));
    }

    /// <summary>The variant's own tests, run on what <see cref="BuildAsync"/> built: how they ended, and how many passed and failed.</summary>
    public async Task<(int ExitCode, int Passed, int Failed, string Output)> OwnTestsAsync(string variant)
    {
        var folder = await BuildAsync(variant);
        var ran = await KeptProcess.RunAsync("dotnet", ["test", "tests/Booking.Tests", "--no-build", "-nologo", .. OneNode], folder, null, 300);
        var counts = System.Text.RegularExpressions.Regex.Match(ran.Output, @"Failed:\s*(\d+), Passed:\s*(\d+)");
        Assert.True(counts.Success, $"The {variant} variant's tests didn't say how many passed:\n{ran.Output}");
        return (ran.ExitCode, int.Parse(counts.Groups[2].Value), int.Parse(counts.Groups[1].Value), ran.Output);
    }

    /// <summary>A new, empty folder for one service's bookings.</summary>
    public string NewStore()
    {
        var folder = Path.Combine(root.Path, "stores", "store-" + Interlocked.Increment(ref stores));
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>
    /// Starts a variant's service, built here, as a process of its own on 127.0.0.1, and waits until it has said
    /// where it listens and answers as the one just started. A new store holding the seed, and a port of the
    /// system's choosing, unless given otherwise.
    /// </summary>
    public async Task<BookingService> StartAsync(string variant, string? store = null, bool seed = true, int port = 0)
    {
        var tried = await TryStartAsync(variant, store, seed, port, portFile: null);
        return tried.Service ?? throw new InvalidOperationException($"The {variant} variant's service ended with {tried.ExitCode} before it listened: {tried.Error}");
    }

    /// <summary>The same, for a start that may fail: the service, or how its process ended and what it wrote to standard error.</summary>
    public Task<(BookingService? Service, int ExitCode, string Error)> TryStartAsync(string variant, string? store = null, bool seed = true, int port = 0) => TryStartAsync(variant, store, seed, port, portFile: null);

    /// <summary>The same, told to say where it listens in <paramref name="portFile"/>: when not given, a new file in its store, named for this start alone.</summary>
    internal async Task<(BookingService? Service, int ExitCode, string Error)> TryStartAsync(string variant, string? store, bool seed, int port, string? portFile)
    {
        var folder = await BuildAsync(variant);
        var dll = Path.Combine(folder, "src", "Booking.Service", "bin", "Debug", "net10.0", "Booking.Service.dll");
        Assert.True(File.Exists(dll), $"The {variant} variant's build has no {dll}");
        store ??= NewStore();
        var service = new BookingService(variant, dll, store, Guid.NewGuid().ToString("N"));
        lock (started) started.Add(service);
        var failed = await service.StartAsync(seed ? Seed : null, port, workingFolder: root.Path, portFile);
        return failed == null ? (service, 0, "") : (null, failed.Value.ExitCode, failed.Value.Error);
    }

    public void Dispose()
    {
        BookingService[] left;
        lock (started) left = [.. started];
        foreach (var service in left) service.DisposeAsync().AsTask().GetAwaiter().GetResult();   // any a test left running: only ever processes started here
        try
        {
            FileSystemFixtures.DeleteTree(root.Path);   // git's objects are read-only, which a plain delete stops at
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        root.Dispose();
    }
}

/// <summary>
/// One running booking service: a process started here and stopped here. It is told a new <see cref="Instance"/>
/// when it starts and says it back from GET /health, which is how it is told from any other that answers.
/// </summary>
public sealed class BookingService(string variant, string dll, string store, string instance) : IAsyncDisposable
{
    private readonly StringBuilder output = new(), error = new();
    private Process? process;

    public string Variant => variant;
    public string Store => store;
    public string Instance => instance;

    /// <summary>Where it listens, as it wrote in the file it was given for that.</summary>
    public Uri Address { get; private set; } = null!;
    public int Port => Address.Port;

    /// <summary>The process started here.</summary>
    public int ProcessId { get; private set; }

    /// <summary>What it wrote to the port file, whole.</summary>
    public JsonElement Reported { get; private set; }

    /// <summary>A client for this service only: no redirects followed, no proxy, ten seconds for an answer.</summary>
    public HttpClient Http { get; private set; } = null!;

    /// <summary>How the process ended, once stopped: 0 when it stopped because its input ended.</summary>
    public int? ExitCode { get; private set; }

    public string Output { get { lock (output) return output.ToString(); } }
    public string Error { get { lock (error) return error.ToString(); } }

    internal async Task<(int ExitCode, string Error)?> StartAsync(string? seed, int port, string workingFolder, string? portFile = null)
    {
        // A file of this start alone: one left in the store by an earlier start would say where that one listened.
        // Looked for before anything is started, so that what is found is known not to be this start's. Where the
        // name was chosen here it is new, and a file under it is a mistake to say. Where a test gave the name, a
        // file under it is one the service has to refuse to write over: only its ending is waited for.
        var there = File.Exists(portFile ?? Path.Combine(store, $"listening-{instance}.json"));
        if (there && portFile == null) throw new InvalidOperationException($"There is already a file called listening-{instance}.json in {store}, before the service that is to write it was started.");
        portFile ??= Path.Combine(store, $"listening-{instance}.json");
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingFolder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        string[] arguments = [dll, "--store", store, "--port", port.ToString(), "--port-file", portFile, "--instance", instance, "--stop-on-stdin-close", .. seed == null ? Array.Empty<string>() : ["--seed", seed]];
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        CheckRunner.Start(psi, CheckRunner.StepEnvironment());   // nothing an agent signs in with reaches the sample

        process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (error) error.AppendLine(e.Data); };
        process.Start();
        ProcessId = process.Id;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var waited = Stopwatch.StartNew();
        JsonElement? reported = null;
        while (there || (reported = ReadReported(portFile)) == null)
        {
            if (process.HasExited)
            {
                await process.WaitForExitAsync();   // what it wrote is all read
                var ended = (process.ExitCode, Error);
                await DisposeAsync();
                return ended;
            }
            if (waited.Elapsed > TimeSpan.FromSeconds(60))
            {
                await DisposeAsync();
                throw new TimeoutException($"The {variant} variant's service didn't say where it listens within 60 seconds. It wrote: {Output}{Error}");
            }
            await Task.Delay(50);
        }
        Reported = reported.Value;
        Address = new Uri(Reported.GetProperty("url").GetString()!);
        Http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false }) { BaseAddress = Address, Timeout = TimeSpan.FromSeconds(10) };

        // Listening isn't enough: it has to be this one that answers.
        using var health = await Http.GetAsync("/health");
        using var said = JsonDocument.Parse(await health.Content.ReadAsStringAsync());
        if (said.RootElement.GetProperty("instance").GetString() != instance || said.RootElement.GetProperty("pid").GetInt32() != ProcessId)
        {
            await DisposeAsync();
            throw new InvalidOperationException($"Something other than the {variant} variant's service just started answers at {Address}.");
        }
        return null;
    }

    /// <summary>
    /// What the service wrote in <paramref name="portFile"/>, or null while it isn't there to read: not made yet, not
    /// whole, or held by whatever is putting it in place. The service writes it beside its name and moves it there, and
    /// for a moment after the name is there the mover still holds it as a file to be renamed or deleted: opened as
    /// most readers open a file, that is an error, so it is opened allowing that. Any error opening it is "not yet".
    /// </summary>
    internal static JsonElement? ReadReported(string portFile)
    {
        try
        {
            using var file = new FileStream(portFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(file);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("url", out _) ? doc.RootElement.Clone() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Stops it: its input is ended, which it takes as being asked to stop, and it is given 15 seconds. Only if it is
    /// still there then is the process ended, and only ever this process, which was started here.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        var p = Interlocked.Exchange(ref process, null);
        if (p == null) return;
        try
        {
            Http?.Dispose();
            try { p.StandardInput.Close(); } catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
            try
            {
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (TimeoutException)
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); } catch (TimeoutException) { }
            }
            if (p.HasExited) ExitCode = p.ExitCode;
        }
        finally
        {
            p.Dispose();
        }
    }
}
